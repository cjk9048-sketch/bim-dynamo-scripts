using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1208 «지반고에서는 가져온 SHP 의 좌표계를 기본적으로 인식 — prj 가 없는 SHP 이나 도면이더라도 일단 찾아보고 ·
///   위성지도 단추를 만들어 사용자가 눌러서 좌표계가 맞는지 검토»]
///  · 좌표계 찾기: 상수관은 도로를 따라 묻힌다 → 관망 한가운데의 800 m 네모를 원점 12가지로 차례로 읽어 그 자리의 도로 중심선(VWorld)을 받고,
///    관의 점들이 도로에서 얼마나 떨어졌는지(가운데값)를 잰다. 맞는 원점이면 몇 m · 틀린 원점이면 그 자리는 바다이거나 엉뚱한 동네라 수십 m 이상.
///  · 위성지도: 작성기의 뷰에 보이는 범위를 그 원점으로 경위도로 바꿔 위성 타일(VWorld)을 받아 뷰 바탕에 깐다(도면에는 안 넣는다).
/// </summary>
internal static class HydroGeo
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    internal sealed record Guess(int Epsg, double Med, double Next, bool Sure, string Note);

    private static double SegDist(P2 p, P2 a, P2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        double ex = p.X - a.X - t * dx, ey = p.Y - a.Y - t * dy;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>관망의 점들이 도로에 가장 잘 얹히는 원점. 확실하다 = 가운데값 8 m 이하이고 둘째의 절반 이하(둘째가 없으면 그것만으로).</summary>
    internal static Guess GuessByRoads(HydroProject p)
    {
        var all = new List<P2>();
        foreach (var q in p.Pipes) if (q.Pts.Count >= 2) { all.Add(q.Pts[0]); all.Add(q.Pts[^1]); }
        if (all.Count < 4) return new Guess(0, 0, 0, false, "관이 너무 적음");
        // 한가운데(가운데값 자리)에 가장 가까운 관의 점을 기준으로 800 m 네모
        var xs = all.Select(q => q.X).OrderBy(v => v).ToList(); var ys = all.Select(q => q.Y).OrderBy(v => v).ToList();
        var mid = new P2(xs[xs.Count / 2], ys[ys.Count / 2]);
        var anchor = all.OrderBy(q => (q.X - mid.X) * (q.X - mid.X) + (q.Y - mid.Y) * (q.Y - mid.Y)).First();
        if (anchor.X > 600000 || anchor.Y > 1200000) return new Guess(0, 0, 0, false, "좌표가 UTM-K(5179)로 보임 — 이 좌표계는 여기서 못 다룸 → 도면을 원점 좌표계로 바꿔서");
        if (anchor.X < 0 || anchor.X > 600000 || anchor.Y < -200000 || anchor.Y > 900000) return new Guess(0, 0, 0, false, "좌표가 우리나라 원점 좌표의 범위 밖");
        const double half = 400;
        double x0 = anchor.X - half, y0 = anchor.Y - half, x1 = anchor.X + half, y1 = anchor.Y + half;
        var sample = new List<P2>();
        foreach (var q in p.Pipes)
        {
            for (int i = 0; i < q.Pts.Count; i++)
            {
                var a = q.Pts[i];
                if (a.X >= x0 && a.X <= x1 && a.Y >= y0 && a.Y <= y1) sample.Add(a);
                if (i + 1 < q.Pts.Count) { var m = new P2((a.X + q.Pts[i + 1].X) / 2, (a.Y + q.Pts[i + 1].Y) / 2); if (m.X >= x0 && m.X <= x1 && m.Y >= y0 && m.Y <= y1) sample.Add(m); }
            }
            if (sample.Count > 600) break;
        }
        if (sample.Count < 6) return new Guess(0, 0, 0, false, "한가운데에 관의 점이 너무 적음");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var cands = HydroOps.EpsgChoices.Select(c => c.Epsg).ToArray();
        var med = new double[cands.Length]; var why = new string[cands.Length];
        System.Threading.Tasks.Parallel.For(0, cands.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            med[k] = double.MaxValue; why[k] = "";
            try
            {
                var (roads, note) = HydroOps.FetchRoads(x0 - 60, y0 - 60, x1 + 60, y1 + 60, cands[k]);
                why[k] = note;
                if (roads.Count == 0) return;
                var ds = new List<double>(sample.Count);
                foreach (var s in sample)
                {
                    double best = double.MaxValue;
                    foreach (var r in roads) for (int i = 0; i + 1 < r.Pts.Count; i++) { double d = SegDist(s, r.Pts[i], r.Pts[i + 1]); if (d < best) best = d; }
                    ds.Add(best);
                }
                ds.Sort();
                med[k] = ds[ds.Count / 2];
            }
            catch (Exception ex) { why[k] = ex.Message; }
        });
        var order = Enumerable.Range(0, cands.Length).OrderBy(k => med[k]).ToList();
        int b = order[0];
        PipeLog.Line($"[좌표계 찾기] {sw.ElapsedMilliseconds} ms · 관의 점 {sample.Count}개 — " + string.Join(" · ", order.Take(4).Select(k => $"{cands[k]}: {(med[k] == double.MaxValue ? "도로 없음" : med[k].ToString("0.0", CultureInfo.InvariantCulture) + " m")}")));
        if (med[b] == double.MaxValue)
        {
            string err = why.FirstOrDefault(w => w.Contains("열쇠") || w.Contains("실패") || w.Contains("오류")) ?? "어느 원점에서도 그 자리에 도로가 없음";
            return new Guess(0, 0, 0, false, err);
        }
        double next = order.Count > 1 ? med[order[1]] : double.MaxValue;
        bool sure = med[b] <= 8 && (next == double.MaxValue || next >= med[b] * 2 + 2);
        return new Guess(cands[b], med[b], next, sure, "");
    }

    /// <summary>그 범위(도면 좌표 · 원점 epsg)의 위성 타일 — 뷰에 깔 수 있게 도면 좌표의 네모와 함께. 48장까지(넓으면 낮은 단계).</summary>
    internal static (List<SatBase.Tile> Tiles, string Note) FetchSat(double x0, double y0, double x1, double y1, int epsg)
    {
        var res = new List<SatBase.Tile>();
        string key = HydroOps.MapKey();
        if (key.Length == 0) return (res, "지도 열쇠 없음 → 부지정지 애드인의 키 설치가 필요");
        var (ll, note) = GlServer.Transform(new[] { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) }, epsg, 4326);
        if (ll == null) return (res, note);
        double lon0 = ll.Min(q => q.X), lon1 = ll.Max(q => q.X), lat0 = ll.Min(q => q.Y), lat1 = ll.Max(q => q.Y);
        if (lon0 < 120 || lon1 > 135 || lat0 < 30 || lat1 > 42) return (res, $"이 원점으로는 우리나라 밖(경도 {lon0:0.00} · 위도 {lat0:0.00}) — 좌표계가 틀린 것으로 보임");
        static int Tx(double lon, int z) => (int)Math.Floor((lon + 180) / 360 * (1 << z));
        static int Ty(double lat, int z) => (int)Math.Floor((1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2 * (1 << z));
        int zoom = 18, tx0 = 0, tx1 = 0, ty0 = 0, ty1 = 0;
        for (; zoom >= 7; zoom--)
        {
            tx0 = Tx(lon0, zoom); tx1 = Tx(lon1, zoom); ty0 = Ty(lat1, zoom); ty1 = Ty(lat0, zoom);
            if ((tx1 - tx0 + 1) * (ty1 - ty0 + 1) <= 48) break;
        }
        if (zoom < 7) return (res, "범위가 너무 넓음 → 뷰를 확대하고 다시");      // [검토 1208 ⑧] 단계와 타일 번호가 어긋난 채 깔지 않게
        // 타일 모서리(경위도) → 도면 좌표(한 번에)
        static double Lon(int x, int z) => x / (double)(1 << z) * 360 - 180;
        static double Lat(int y, int z) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / (double)(1 << z)))) * 180 / Math.PI;
        var list = new List<(int X, int Y)>();
        for (int x = tx0; x <= tx1; x++) for (int y = ty0; y <= ty1; y++) list.Add((x, y));
        var corners = new List<P2>();
        foreach (var (x, y) in list)
        {
            corners.Add(new P2(Lon(x, zoom), Lat(y, zoom))); corners.Add(new P2(Lon(x + 1, zoom), Lat(y, zoom)));
            corners.Add(new P2(Lon(x + 1, zoom), Lat(y + 1, zoom))); corners.Add(new P2(Lon(x, zoom), Lat(y + 1, zoom)));
        }
        var (xy, note2) = GlServer.Transform(corners, 4326, epsg);
        if (xy == null) return (res, note2);
        var imgs = new BitmapSource?[list.Count];
        int z0 = zoom;
        System.Threading.Tasks.Parallel.For(0, list.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            // ★[JACK 1210 스샷 «위성지도가 조각조각 끊어지게 보여»] 조각 하나를 못 받으면 그 자리만 흐린 바탕이 비쳐 조각나 보였다 → 세 번까지 다시 받는다
            for (int tryNo = 0; tryNo < 3 && imgs[k] == null; tryNo++)
            {
                try
                {
                    if (tryNo > 0) System.Threading.Thread.Sleep(250 * tryNo);
                    string url = $"https://api.vworld.kr/req/wmts/1.0.0/{Uri.EscapeDataString(key)}/Satellite/{z0}/{list[k].Y}/{list[k].X}.jpeg";
                    byte[] bytes = System.Threading.Tasks.Task.Run(() => Http.GetByteArrayAsync(url)).GetAwaiter().GetResult();
                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = new MemoryStream(bytes); bmp.EndInit();
                    bmp.Freeze();
                    imgs[k] = bmp;
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        });
        for (int k = 0; k < list.Count; k++)
        {
            if (imgs[k] == null) continue;
            var c = xy.Skip(k * 4).Take(4).ToList();
            res.Add(new SatBase.Tile(imgs[k]!, c.Min(q => q.X), c.Min(q => q.Y), c.Max(q => q.X), c.Max(q => q.Y)));
        }
        if (res.Count < list.Count) PipeLog.Line($"[관망] 위성지도 — {list.Count}장 가운데 {list.Count - res.Count}장 못 받음(단계 {zoom})");
        return (res, res.Count == 0 ? "위성지도를 못 받음" : $"위성지도 {res.Count}장(단계 {zoom})" + (res.Count < list.Count ? $" · {list.Count - res.Count}장 수신 실패" : ""));
    }
}
