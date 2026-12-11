using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Grading.Core;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1211 «회사 API 로 임상도 받을 수 있어 — 임상도도 반영해서 임목구간은 피해서 작성. 나무가 심어져 있는 곳 아래로 관을 매설하지는 않으니까»]
/// 회사 지도 API 의 임상도(1:5,000 · 중부원점 5186)에서 «나무가 선 땅»(임상 코드 1 ~ 4 — 침엽수 · 활엽수 · 혼효림 · 죽림)의 면을 받는다.
/// 급수관 인입선이 건물처럼 피해 간다(ServiceTree). 주소는 설치 키 파일의 "gisapi"(소스 · 기록에 안 적음) · 회사 망 밖이면 못 받고 그대로 진행.
/// 규약은 부지정지(DH.Grading ForestApi)와 같다: 줄마다 JSON(schema → feature(wkb = base64) → end(next_after)).
/// </summary>
internal static class ForestFetch
{
    private const string Layer = "tb_fgdi_im5000";
    private const int MaxFeatures = 200_000, LimitSec = 120;
    private const double KeepCell = 500;      // 관 · 계량기 둘레 이 칸(이웃 칸 포함) 안의 면만 남긴다

    private static string BaseUrl()
    {
        try
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins", "DH.Grading.bundle", "Contents", "dh.keys.json");
            if (!File.Exists(p)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            string k = doc.RootElement.TryGetProperty("gisapi", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
            return k.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? k.TrimEnd('/') : "";
        }
        catch { return ""; }
    }

    private static bool Origin(int epsg, out double lon0, out double fn)
    {
        (lon0, fn) = epsg switch
        {
            5185 => (125, 600000), 5186 => (127, 600000), 5187 => (129, 600000), 5188 => (131, 600000),
            5180 => (125, 500000), 5181 => (127, 500000), 5183 => (129, 500000), 5184 => (131, 500000),
            _ => (0.0, 0.0),
        };
        return lon0 > 0;
    }

    /// <summary>범위 안의 임목지 면(도면 좌표). 못 받으면 빈 목록 + 까닭(짧게).</summary>
    internal static (List<RoadArea> Areas, string Note) Fetch(double x0, double y0, double x1, double y1, int epsg, IReadOnlyList<P2>? near = null)
    {
        var res = new List<RoadArea>();
        string url = BaseUrl();
        if (url.Length == 0) return (res, "임상도 주소 없음(키 파일)");
        if (!Origin(epsg, out double lon0, out double fn)) return (res, "임상도 — 좌표계 미지원");
        P2 To5186(P2 p) { if (epsg == 5186) return p; var (lon, lat) = KoreaTm.ToLonLat(p.X, p.Y, lon0, fn); var (e, n) = KoreaTm.FromLonLat(lon, lat, 127, 600000); return new P2(e, n); }
        P2 From5186(double e, double n) { if (epsg == 5186) return new P2(e, n); var (lon, lat) = KoreaTm.ToLonLat(e, n, 127, 600000); var (x, y) = KoreaTm.FromLonLat(lon, lat, lon0, fn); return new P2(x, y); }
        var want = new HashSet<(long, long)>();
        if (near != null)
            foreach (var q in near)
            {
                long cx = (long)Math.Floor(q.X / KeepCell), cy = (long)Math.Floor(q.Y / KeepCell);
                for (int ax = -1; ax <= 1; ax++) for (int ay = -1; ay <= 1; ay++) want.Add((cx + ax, cy + ay));
            }
        var corners = new[] { To5186(new P2(x0, y0)), To5186(new P2(x1, y0)), To5186(new P2(x0, y1)), To5186(new P2(x1, y1)) };
        string bbox = string.Join(",", new[] { corners.Min(c => c.X) - 50, corners.Min(c => c.Y) - 50, corners.Max(c => c.X) + 50, corners.Max(c => c.Y) + 50 }.Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(LimitSec));
        string Why(System.Exception ex) => limit.IsCancellationRequested ? $"시간 한도({LimitSec}초) 넘음" : ex is HttpRequestException or OperationCanceledException or IOException ? "회사 망 연결 안 됨" : ex.GetType().Name;
        Stream Get(string path, int sec)
        {
            using var one = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
            one.CancelAfter(TimeSpan.FromSeconds(sec));
            var resp = http.Send(new HttpRequestMessage(HttpMethod.Get, url + path), HttpCompletionOption.ResponseHeadersRead, one.Token);
            if (!resp.IsSuccessStatusCode) { int code = (int)resp.StatusCode; resp.Dispose(); throw new InvalidDataException(code == 403 ? "회사 망 밖" : "HTTP " + code); }
            limit.Token.Register(() => { try { resp.Dispose(); } catch { } });      // 본문을 읽는 중에 한도를 넘어도 끊는다
            return resp.Content.ReadAsStream();
        }
        try
        {
            try { using var h = Get("/health", 3); }
            catch (System.Exception ex) { string n0 = "임상도 못 받음 — " + (ex is InvalidDataException ? ex.Message : Why(ex)); PipeLog.Line("[관망] " + n0); return (res, n0); }
            long count;
            using (var s = Get($"/v1/features/count?layer={Layer}&bbox={bbox}", 30))
            using (var doc = JsonDocument.Parse(s)) count = doc.RootElement.GetProperty("count").GetInt64();
            if (count > MaxFeatures) return (res, $"임상도 — 범위가 너무 넓음({count:N0}면 · {MaxFeatures:N0}면까지)");
            long? after = null; int got = 0, trees = 0, req = 0, bad = 0;
            var seenGid = new HashSet<string>();      // 쪽과 쪽 사이에 겹친 면은 한 번만
            do
            {
                string q = $"/v1/features/wkb?layer={Layer}&bbox={bbox}&count=10000" + (after != null ? "&after=" + after.Value.ToString(CultureInfo.InvariantCulture) : "");
                using var sr = new StreamReader(Get(q, LimitSec));
                req++;
                string[] names = Array.Empty<string>();
                bool ended = false; after = null;
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    using var doc = JsonDocument.Parse(line);
                    var e = doc.RootElement;
                    if (e.TryGetProperty("error", out _)) throw new InvalidDataException("API 오류 줄");
                    string ty = e.TryGetProperty("type", out var tv) ? tv.GetString() ?? "" : "";
                    if (ty == "schema") names = e.GetProperty("fields").EnumerateArray().Select(f => (f.GetProperty("name").GetString() ?? "").ToLowerInvariant()).ToArray();
                    else if (ty == "feature")
                    {
                        got++;
                        if (!e.TryGetProperty("attrs", out var attrs) || attrs.ValueKind != JsonValueKind.Array) { bad++; continue; }
                        string Attr(string name)
                        {
                            int i = Array.IndexOf(names, name);
                            if (i < 0 || i >= attrs.GetArrayLength()) return "";
                            var v = attrs[i];
                            return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "";
                        }
                        if (!IsTrees(Attr("frtp_cd"))) continue;      // 무립목지 · 비산림 · 모름 = 나무 없는 땅
                        string gid = Attr("gid");
                        if (gid.Length > 0 && !seenGid.Add(gid)) continue;
                        List<List<double[]>> polys;
                        try { polys = Polys(Convert.FromBase64String(e.GetProperty("wkb").GetString() ?? "")); }
                        catch (System.Exception ex) when (ex is InvalidDataException or FormatException or KeyNotFoundException) { bad++; continue; }      // 면 하나가 잘못돼도 나머지는 받는다
                        foreach (var poly in polys)
                        {
                            var a = new RoadArea();
                            foreach (var ring in poly)
                            {
                                var pts = new List<P2>(ring.Length / 2);
                                for (int k = 0; k + 1 < ring.Length; k += 2) pts.Add(From5186(ring[k], ring[k + 1]));
                                pts = Thin(pts, 1.0);      // 1:5,000 지도 — 1 m 보다 잘게 둘 까닭이 없다(도면 크기 · 판정 속도)
                                if (pts.Count >= 3) a.Rings.Add(pts);
                            }
                            if (a.Rings.Count == 0) continue;
                            if (near != null && !Touches(a.Rings[0], want)) continue;
                            res.Add(a); trees++;
                        }
                    }
                    else if (ty == "end")
                    {
                        ended = true;
                        after = e.TryGetProperty("next_after", out var na) && na.ValueKind == JsonValueKind.Number && na.TryGetInt64(out long nv) ? nv : null;
                    }
                }
                if (!ended) throw new InvalidDataException("응답이 중간에 끊김");
                BusyBar.Report(Math.Min(got, (int)Math.Max(1, count)), (int)Math.Max(1, count));
                if (req > 200) throw new InvalidDataException("쪽이 너무 많음");
            } while (after != null);
            PipeLog.Line($"[관망] 임상도 받음 — 범위 안 {got:N0}면 · 나무 선 땅 {trees:N0}면(관 · 계량기 둘레) · 요청 {req}번 · {clock.ElapsedMilliseconds:N0} ms · 꼭짓점 {res.Sum(a => a.Rings.Sum(r => r.Count)):N0}" + (bad > 0 ? $" · 못 읽은 면 {bad:N0}" : ""));
            return (res, "");
        }
        catch (System.Exception ex)
        {
            string n = "임상도 못 받음 — " + (ex is InvalidDataException ? ex.Message : Why(ex));
            PipeLog.Line("[관망] " + n);
            return (new List<RoadArea>(), n);
        }
    }

    /// <summary>임상 코드 — 1 침엽수림 · 2 활엽수림 · 3 혼효림 · 4 죽림 = 나무가 선 땅. 0(무립목지 · 비산림) · 빈칸 · 모름은 아님.</summary>
    internal static bool IsTrees(string frtp) => frtp.Length == 1 && frtp[0] >= '1' && frtp[0] <= '4';

    private static bool Touches(List<P2> ring, HashSet<(long, long)> want)
    {
        double x0 = ring.Min(p => p.X), x1 = ring.Max(p => p.X), y0 = ring.Min(p => p.Y), y1 = ring.Max(p => p.Y);
        long ax = (long)Math.Floor(x0 / KeepCell), bx = (long)Math.Floor(x1 / KeepCell), ay = (long)Math.Floor(y0 / KeepCell), by = (long)Math.Floor(y1 / KeepCell);
        if ((bx - ax + 1) * (by - ay + 1) > want.Count) { foreach (var (cx, cy) in want) if (cx >= ax && cx <= bx && cy >= ay && cy <= by) return true; return false; }
        for (long ix = ax; ix <= bx; ix++) for (long iy = ay; iy <= by; iy++) if (want.Contains((ix, iy))) return true;
        return false;
    }

    /// <summary>꺾은선 줄이기(더글러스 · 포이커 · 되부르지 않음) — 고리의 첫 점 · 끝 점은 남긴다.</summary>
    internal static List<P2> Thin(List<P2> pts, double tol)
    {
        int n = pts.Count;
        if (n < 5) return pts;
        var keep = new bool[n]; keep[0] = keep[n - 1] = true;
        // 닫힌 고리는 첫 점 = 끝 점일 수 있다 — 가운데 점 하나를 먼저 남겨 두 토막으로
        int mid = n / 2; keep[mid] = true;
        var todo = new Stack<(int, int)>(); todo.Push((0, mid)); todo.Push((mid, n - 1));
        while (todo.Count > 0)
        {
            var (i, j) = todo.Pop();
            if (j - i < 2) continue;
            double ax = pts[i].X, ay = pts[i].Y, vx = pts[j].X - ax, vy = pts[j].Y - ay, l2 = vx * vx + vy * vy;
            int far = -1; double fd = tol * tol;
            for (int k = i + 1; k < j; k++)
            {
                double px = pts[k].X - ax, py = pts[k].Y - ay;
                double t = l2 < 1e-12 ? 0 : Math.Clamp((px * vx + py * vy) / l2, 0, 1);
                double dx = px - vx * t, dy = py - vy * t, d = dx * dx + dy * dy;
                if (d > fd) { fd = d; far = k; }
            }
            if (far < 0) continue;
            keep[far] = true; todo.Push((i, far)); todo.Push((far, j));
        }
        var res = new List<P2>(n / 4 + 4);
        for (int k = 0; k < n; k++) if (keep[k]) res.Add(pts[k]);
        return res;
    }

    /// <summary>WKB(Polygon 3 · MultiPolygon 6 · EWKB · Z/M 은 건너뜀) → 다각형마다 고리들(첫 고리 = 바깥 · 나머지 = 구멍) · 좌표는 x, y 차례로 편 배열.</summary>
    internal static List<List<double[]>> Polys(byte[] b)
    {
        var res = new List<List<double[]>>();
        int o = 0;
        Read(b, ref o, res);
        return res;
    }
    private static void Read(byte[] b, ref int o, List<List<double[]>> res, int depth = 0)
    {
        if (depth > 2) throw new InvalidDataException("WKB 겹이 너무 깊음");
        if (o + 5 > b.Length) throw new InvalidDataException("WKB 잘림");
        bool le = b[o++] == 1;
        uint t = U32(b, ref o, le);
        int dims = 2;
        if ((t & 0x80000000) != 0) dims++;
        if ((t & 0x40000000) != 0) dims++;
        if ((t & 0x20000000) != 0) U32(b, ref o, le);      // SRID
        uint bt = t & 0xFFFF;
        int iso = (int)(bt / 1000);
        dims += iso == 3 ? 2 : iso > 0 ? 1 : 0;
        bt %= 1000;
        if (bt == 3)
        {
            uint nr = U32(b, ref o, le);
            if (nr > (uint)b.Length) throw new InvalidDataException("WKB 고리 수");
            var poly = new List<double[]>();
            for (uint k = 0; k < nr; k++)
            {
                uint np = U32(b, ref o, le);
                if ((long)np * dims * 8 > b.Length - o) throw new InvalidDataException("WKB 점 수");
                var r = new double[np * 2];
                for (uint i = 0; i < np; i++)
                {
                    r[2 * i] = F64(b, ref o, le); r[2 * i + 1] = F64(b, ref o, le);
                    o += 8 * (dims - 2);
                }
                poly.Add(r);
            }
            res.Add(poly);
        }
        else if (bt == 6)
        {
            uint n = U32(b, ref o, le);
            if (n > (uint)b.Length) throw new InvalidDataException("WKB 부분 수");
            for (uint i = 0; i < n; i++) Read(b, ref o, res, depth + 1);
        }
        else throw new InvalidDataException("WKB 형 " + bt + " — 다각형 아님");
    }
    private static uint U32(byte[] b, ref int o, bool le)
    {
        if (o + 4 > b.Length) throw new InvalidDataException("WKB 잘림");
        uint v = le ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o));
        o += 4; return v;
    }
    private static double F64(byte[] b, ref int o, bool le)
    {
        if (o + 8 > b.Length) throw new InvalidDataException("WKB 잘림");
        double v = le ? BinaryPrimitives.ReadDoubleLittleEndian(b.AsSpan(o)) : BinaryPrimitives.ReadDoubleBigEndian(b.AsSpan(o));
        o += 8; return v;
    }

    // ── 도면에 저장(도로 경계 · 건물처럼 관 자료와 따로) ──
    private const string Key = "HYDRO_FOREST";
    private static IntPtr _db; private static List<RoadArea>? _cache;
    internal static List<RoadArea> Load(Database db)
    {
        if (_db == db.UnmanagedObject && _cache != null) return _cache;
        var res = new List<RoadArea>();
        try
        {
            string json = PipeStore.GetText(db, Key);
            if (json.Length > 0)
                foreach (var poly in JsonSerializer.Deserialize<List<List<double[]>>>(json) ?? new())
                {
                    var a = new RoadArea();
                    foreach (var flat in poly)
                    {
                        var ring = new List<P2>(flat.Length / 2);
                        for (int k = 0; k + 1 < flat.Length; k += 2) ring.Add(new P2(flat[k], flat[k + 1]));
                        if (ring.Count >= 3) a.Rings.Add(ring);
                    }
                    if (a.Rings.Count > 0) res.Add(a);
                }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 임상도 읽기 — " + ex.Message); return res; }
        _db = db.UnmanagedObject; _cache = res;
        return res;
    }
    /// <summary>임목지 면을 도면에 저장(구멍 고리 포함 · 좌표는 10 cm 까지 — 1:5,000 지도라 그보다 잘 필요 없음).</summary>
    internal static void Save(Database db, List<RoadArea> areas)
    {
        try
        {
            var flat = areas.Where(a => a.Rings.Count > 0).Select(a => a.Rings.Select(r => r.SelectMany(p => new[] { Math.Round(p.X, 1), Math.Round(p.Y, 1) }).ToArray()).ToList()).ToList();
            PipeStore.SetText(db, Key, flat.Count == 0 ? "" : JsonSerializer.Serialize(flat));
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 임상도 저장 — " + ex.Message); }
        _db = db.UnmanagedObject; _cache = areas;
    }
}
