using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1208 «접경지역 — 지역 특성상 서버에도 GL 자료가 없어. QGIS 의 DEM 다운로더처럼 해외 자료는 접경지역도 다 받아지더라. 이 DEM 들을 이용해서 가져오는 방안도 구축»]
/// 해외 DEM 으로 절점 표고를 읽는다 — 공개 지형 타일(AWS «Terrain Tiles» · terrarium PNG · 키 없음 · SRTM 기반 약 30 m 격자 · 전 세계).
///  · 표고 = R × 256 + G + B ÷ 256 − 32768 (m). 확대 단계 12(우리나라 위도에서 한 칸 약 30 m) · 네 칸을 거리 비례로 섞어 읽음.
///  · 나가는 것은 타일 번호(수 km 단위 자리)뿐 — 관망 모양 · 이름은 안 보낸다(JACK 1208 허락).
///  · 받은 타일은 %LOCALAPPDATA%\DHPipe\dem 에 두고 다시 쓴다.
///  · 정밀도: 격자 30 m · 높이 오차 수 m(건물 · 나무가 섞인 표면 높이) — 서버 등고선 · 원지반이 있으면 그쪽이 낫다.
/// 좌표: 새 원점 · 옛 원점(GRS80 — 5185~5188 · 5180~5184)은 여기서 바로 경위도로 풀고(식), Bessel 원점은 서버의 좌표 변환을 쓴다.
/// </summary>
internal static class HydroDem
{
    private const int Zoom = 12;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly Dictionary<(int X, int Y), float[]?> Tiles = new();
    private static readonly Dictionary<(int Epsg, long X, long Y), double> Prepared = new();      // 서버 변환으로 미리 읽어 둔 점(Bessel 원점)
    private static int _downloads, _fails;
    private static bool _net;      // 받기는 Prepare 안에서만(그 밖 — 화면 없는 시험 · 뒤의 표고 읽기 — 은 받아 둔 것만 · 검토 1208)

    private static string Dir()
    {
        string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "dem");
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>GRS80 평면직각좌표(원점 위도 38° · 가산 200,000 / 600,000 또는 500,000) → 경위도(도). 그 밖의 원점은 null.</summary>
    internal static (double Lon, double Lat)? ToLonLat(P2 p, int epsg)
    {
        double lon0, fn;
        switch (epsg)
        {
            case 5185: lon0 = 125; fn = 600000; break;
            case 5186: lon0 = 127; fn = 600000; break;
            case 5187: lon0 = 129; fn = 600000; break;
            case 5188: lon0 = 131; fn = 600000; break;
            case 5180: lon0 = 125; fn = 500000; break;
            case 5181: lon0 = 127; fn = 500000; break;
            case 5183: lon0 = 129; fn = 500000; break;
            case 5184: lon0 = 131; fn = 500000; break;
            default: return null;
        }
        const double a = 6378137.0, f = 1 / 298.257222101, k0 = 1.0, fe = 200000.0, lat0 = 38 * Math.PI / 180;
        double e2 = f * (2 - f), ep2 = e2 / (1 - e2);
        double Arc(double phi) => a * ((1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * phi - (3 * e2 / 8 + 3 * e2 * e2 / 32 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(2 * phi)
            + (15 * e2 * e2 / 256 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(4 * phi) - (35 * e2 * e2 * e2 / 3072) * Math.Sin(6 * phi));
        double m = Arc(lat0) + (p.Y - fn) / k0;
        double mu = m / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        double e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
        double phi1 = mu + (3 * e1 / 2 - 27 * e1 * e1 * e1 / 32) * Math.Sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * e1 * e1 * e1 * e1 / 32) * Math.Sin(4 * mu)
            + (151 * e1 * e1 * e1 / 96) * Math.Sin(6 * mu) + (1097 * e1 * e1 * e1 * e1 / 512) * Math.Sin(8 * mu);
        double s = Math.Sin(phi1), c = Math.Cos(phi1), t = Math.Tan(phi1);
        double n1 = a / Math.Sqrt(1 - e2 * s * s), t1 = t * t, c1 = ep2 * c * c, r1 = a * (1 - e2) / Math.Pow(1 - e2 * s * s, 1.5), d = (p.X - fe) / (n1 * k0);
        double lat = phi1 - (n1 * t / r1) * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * Math.Pow(d, 4) / 24 + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * Math.Pow(d, 6) / 720);
        double lon = lon0 * Math.PI / 180 + (d - (1 + 2 * t1 + c1) * d * d * d / 6 + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * Math.Pow(d, 5) / 120) / c;
        return (lon * 180 / Math.PI, lat * 180 / Math.PI);
    }

    private static string FileOf(int x, int y) => Path.Combine(Dir(), $"{Zoom}_{x}_{y}.png");

    private static float[]? Decode(byte[] bytes)
    {
        try
        {
            var dec = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var src = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            if (w != 256 || h != 256) return null;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);
            var res = new float[w * h];
            for (int i = 0; i < w * h; i++) res[i] = px[i * 4 + 2] * 256f + px[i * 4 + 1] + px[i * 4] / 256f - 32768f;
            return res;
        }
        catch { return null; }
    }

    /// <summary>타일 한 장 — 기억 → PC 파일 → (Prepare 안에서만) 받기. 못 받은 것은 기억하지 않는다(다음에 다시 시도 · 검토 1208).</summary>
    private static float[]? Tile(int x, int y)
    {
        if (Tiles.TryGetValue((x, y), out var have) && have != null) return have;
        float[]? res = null;
        string file = FileOf(x, y);
        try
        {
            if (File.Exists(file))
            {
                res = Decode(File.ReadAllBytes(file));
                if (res == null) try { File.Delete(file); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 깨진 파일(차단 쪽 · 반쯤 쓴 것)은 지움
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (res != null) Tiles[(x, y)] = res;
        return res;
    }

    /// <summary>필요한 타일을 넷씩 한꺼번에 받는다(파일로) — 처음 두 장이 다 실패하면 그만(막힌 망에서 오래 멈추지 않게).</summary>
    private static void Fetch(IEnumerable<(int X, int Y)> need)
    {
        var todo = need.Distinct().Where(t => !(Tiles.TryGetValue(t, out var h) && h != null) && !File.Exists(FileOf(t.X, t.Y))).ToList();
        if (todo.Count == 0 || !_net) return;
        bool One((int X, int Y) t)
        {
            try
            {
                string url = $"https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{Zoom}/{t.X}/{t.Y}.png";
                byte[] bytes = Http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                var data = Decode(bytes);
                if (data == null) throw new InvalidDataException("그림이 아님");
                lock (Tiles) { Tiles[t] = data; _downloads++; }
                try { File.WriteAllBytes(FileOf(t.X, t.Y), bytes); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                return true;
            }
            catch (Exception ex) { lock (Tiles) { _fails++; if (_fails <= 3) PipeLog.Line("[해외 DEM] 타일 못 받음 — " + (ex.InnerException?.Message ?? ex.Message)); } return false; }
        }
        // 먼저 두 장 — 다 실패면 그만
        var first = todo.Take(2).ToList();
        BusyBar.Count(todo.Count);
        var ok = System.Threading.Tasks.Task.Run(() => first.AsParallel().WithDegreeOfParallelism(2).Select(t => { bool r = One(t); BusyBar.Tick(); return r; }).ToList()).GetAwaiter().GetResult();
        if (!ok.Any(v => v)) { PipeLog.Line($"[해외 DEM] 처음 {first.Count}장 실패 — 나머지 {todo.Count - first.Count}장은 안 받음"); return; }
        var rest = todo.Skip(2).ToList();
        if (rest.Count > 0) System.Threading.Tasks.Task.Run(() => rest.AsParallel().WithDegreeOfParallelism(4).Select(t => { bool r = One(t); BusyBar.Tick(); return r; }).ToList()).GetAwaiter().GetResult();
    }

    private static (int X, int Y) TileOf(double lon, double lat)
    {
        double n = 1 << Zoom;
        return ((int)Math.Floor((lon + 180) / 360 * n), (int)Math.Floor((1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2 * n));
    }

    /// <summary>그 점들이 걸치는 타일(이웃 칸을 섞어 읽으므로 둘레 한 장씩 더).</summary>
    private static IEnumerable<(int, int)> TilesFor(IEnumerable<(double Lon, double Lat)> ll)
    {
        var set = new HashSet<(int, int)>();
        foreach (var (lon, lat) in ll)
        {
            if (lat < -85 || lat > 85) continue;
            double n = 1 << Zoom;
            double gx = (lon + 180) / 360 * n * 256 - 0.5, gy = (1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2 * n * 256 - 0.5;
            foreach (int dx in new[] { 0, 1 }) foreach (int dy in new[] { 0, 1 })
                set.Add(((int)Math.Floor((Math.Floor(gx) + dx) / 256), (int)Math.Floor((Math.Floor(gy) + dy) / 256)));
        }
        return set;
    }

    private static double? Sample(double lon, double lat)
    {
        if (lat < -85 || lat > 85) return null;
        double n = 1 << Zoom;
        double gx = (lon + 180) / 360 * n * 256 - 0.5, gy = (1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2 * n * 256 - 0.5;
        int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
        double fx = gx - x0, fy = gy - y0;
        double? At(int px, int py)
        {
            var t = Tile(Math.DivRem(px, 256, out int ix) is var tx && ix < 0 ? tx - 1 : tx, Math.DivRem(py, 256, out int iy) is var ty && iy < 0 ? ty - 1 : ty);
            if (ix < 0) ix += 256; if (iy < 0) iy += 256;
            if (t == null) return null;
            float v = t[iy * 256 + ix];
            return v < -1000 ? null : v;      // 자료 없는 칸
        }
        double? a = At(x0, y0), b = At(x0 + 1, y0), c = At(x0, y0 + 1), d = At(x0 + 1, y0 + 1);
        if (a == null || b == null || c == null || d == null) return a ?? b ?? c ?? d;
        return a.Value * (1 - fx) * (1 - fy) + b.Value * fx * (1 - fy) + c.Value * (1 - fx) * fy + d.Value * fx * fy;
    }

    private static (int, long, long) Key(P2 p, int epsg) => (epsg, (long)Math.Round(p.X * 100), (long)Math.Round(p.Y * 100));

    /// <summary>그 점들의 표고를 미리 읽어 둔다(타일 받기). 돌려줌 = (읽은 점 수 · 못 읽은 점 수 · 알림 글).</summary>
    internal static (int Ok, int Miss, string Note) Prepare(IReadOnlyList<P2> pts, int epsg)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _downloads = 0; _fails = 0;
        int ok = 0, miss = 0;
        _net = !PipeLog.Headless;
        try
        {
            List<(double Lon, double Lat)?> lls;
            bool direct = ToLonLat(new P2(200000, 600000), epsg) != null;
            if (direct) lls = pts.Select(p => ToLonLat(p, epsg)).ToList();
            else
            {
                // Bessel 원점: 서버의 좌표 변환으로 경위도를 받아 읽어 둔다
                var (ll, note) = GlServer.Transform(pts, epsg, 4326);
                if (ll == null) return (0, pts.Count, "해외 DEM — 이 좌표계는 서버의 좌표 변환이 필요한데 못 받음(" + note + ")");
                lls = ll.Select(q => ((double, double)?)(q.X, q.Y)).ToList();
            }
            Fetch(TilesFor(lls.Where(q => q != null).Select(q => q!.Value)));
            for (int i = 0; i < pts.Count; i++)
            {
                if (lls[i] is { } q && Sample(q.Lon, q.Lat) is double z) { if (!direct) Prepared[Key(pts[i], epsg)] = z; ok++; } else miss++;
            }
        }
        finally { _net = false; }
        PipeLog.Line($"[해외 DEM] 점 {pts.Count:N0}개 · 읽음 {ok:N0} · 못 읽음 {miss:N0} · 새로 받은 타일 {_downloads} · 실패 {_fails} · {sw.ElapsedMilliseconds:N0} ms · 원점 EPSG {epsg}");
        string msg = miss == 0 ? "" : ok == 0 ? "해외 DEM — 표고를 못 읽음(인터넷 · 좌표계 확인)" : $"해외 DEM — 절점 {miss:N0}곳은 표고를 못 읽음";
        return (ok, miss, msg);
    }

    /// <summary>그 자리의 표고(m) — 없으면 null.</summary>
    internal static double? At(P2 p, int epsg)
    {
        if (ToLonLat(p, epsg) is { } ll) return Sample(ll.Lon, ll.Lat);
        return Prepared.TryGetValue(Key(p, epsg), out double z) ? z : null;
    }
}
