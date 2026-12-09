using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DH.Grading.Core;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «터파기 구간 설정 팝업의 뷰 창은 희미한 위성지도를 배경으로»]
/// 노선도 배경용 위성 사진 — 노선 범위(도면 좌표 = 한국 평면직각 TM)에 걸친 VWorld 위성 타일을 받아 한 장으로 잇는다.
/// 열쇠는 부지정지 애드인의 설치 키 파일(dh.keys.json)의 것을 읽어 쓴다(값은 기록 · 화면에 적지 않는다).
/// 타일은 PC 에 받아 두고 다시 쓴다(%LocalAppData%\DHPipe\tiles).
/// </summary>
internal static class PipeSat
{
    /// <summary>이은 사진 + 세 구석의 도면 좌표(왼쪽 위 · 오른쪽 위 · 왼쪽 아래).</summary>
    internal sealed class Backdrop
    {
        public BitmapSource Image = null!;
        public (double X, double Y) TL, TR, BL;
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    /// <summary>
    /// 한 번에 받는 타일 수의 한도 — ★[JACK 1202 «위성사진은 최대한 픽셀 높은 것으로»] 30 → 200(가장 세밀한 19단계부터 · 한 변 32장까지 = 8192 점).
    /// </summary>
    private const int MaxTiles = 200;

    /// <summary>VWorld 열쇠(없으면 ""). 부지정지 애드인이 설치한 키 파일에서 읽는다.</summary>
    private static string Key()
    {
        try
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins", "DH.Grading.bundle", "Contents", "dh.keys.json");
            if (!File.Exists(p)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            string k = doc.RootElement.TryGetProperty("vworld", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
            return Regex.IsMatch(k, "^[0-9A-Fa-f-]{20,60}$") ? k : "";
        }
        catch { return ""; }
    }

    /// <summary>도면 좌표계 코드(예 KOREA_GRS80_127TM) → 중앙 자오선 · 북쪽 가산. 못 읽으면 중부원점(127° · 600000).</summary>
    internal static (double Lon0, double Fn, string Note) Belt(string code)
    {
        var m = Regex.Match(code ?? "", @"(125|127|129|131)");
        if (!m.Success) return (127, 600000, "도면 좌표계 미지정 → 중부원점으로 봄");
        double lon0 = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        // 옛 원점(가산 500000)은 코드에 «BESSEL · TOKYO» 가 든다 — 그 밖은 2010 원점(600000)
        bool old = Regex.IsMatch(code!, "BESSEL|TOKYO", RegexOptions.IgnoreCase);
        return (lon0, old ? 500000 : 600000, "");
    }

    /// <summary>
    /// 범위의 위성 사진을 받는다(바탕 일꾼에서). 열쇠가 없거나 인터넷이 안 되면 null + 까닭.
    /// </summary>
    internal static async Task<(Backdrop? Pic, string Note)> Load(double minE, double minN, double maxE, double maxN, double lon0, double fn)
    {
        string key = Key();
        if (key.Length == 0) return (null, "위성지도 열쇠 없음(부지정지 애드인 설치 필요)");
        return await Task.Run(async () =>
        {
            try
            {
                double west = double.MaxValue, east = double.MinValue, south = double.MaxValue, north = double.MinValue;
                foreach (var (e, n) in new[] { (minE, minN), (maxE, minN), (minE, maxN), (maxE, maxN) })
                {
                    var (lon, lat) = KoreaTm.ToLonLat(e, n, lon0, fn);
                    west = Math.Min(west, lon); east = Math.Max(east, lon); south = Math.Min(south, lat); north = Math.Max(north, lat);
                }
                if (west < 120 || east > 135 || south < 30 || north > 45) return ((Backdrop?)null, "노선이 우리나라 범위 밖(좌표계 확인)");
                static double Tx(double lon, int z) => (lon + 180.0) / 360.0 * (1 << z);
                static double Ty(double lat, int z) { double r = lat * Math.PI / 180; return (1 - Math.Asinh(Math.Tan(r)) / Math.PI) / 2 * (1 << z); }
                int top = 19;                       // 가장 세밀한 단계부터 — 그 단계의 사진이 없는 곳이면 한 단계씩 내려 다시 받는다
            again:
                int zoom = top, x0 = 0, x1 = 0, y0 = 0, y1 = 0;
                for (; zoom >= 6; zoom--)
                {
                    x0 = (int)Math.Floor(Tx(west, zoom)); x1 = (int)Math.Floor(Tx(east, zoom));
                    y0 = (int)Math.Floor(Ty(north, zoom)); y1 = (int)Math.Floor(Ty(south, zoom));
                    if ((x1 - x0 + 1) * (y1 - y0 + 1) <= MaxTiles && x1 - x0 < 32 && y1 - y0 < 32) break;
                }
                int nx = x1 - x0 + 1, ny = y1 - y0 + 1;
                const int T = 256;
                var pixels = new byte[nx * T * ny * T * 4];
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "tiles");
                Directory.CreateDirectory(dir);
                int got = 0;
                var jobs = new List<Task>();
                for (int ty = y0; ty <= y1; ty++)
                    for (int tx = x0; tx <= x1; tx++)
                    {
                        int cx = tx, cy = ty;
                        jobs.Add(Task.Run(async () =>
                        {
                            try
                            {
                                string file = Path.Combine(dir, $"sat_{zoom}_{cx}_{cy}.jpg");
                                byte[] data;
                                if (File.Exists(file) && new FileInfo(file).Length > 1500) data = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
                                else
                                {
                                    data = await Http.GetByteArrayAsync($"https://api.vworld.kr/req/wmts/1.0.0/{key}/Satellite/{zoom}/{cy}/{cx}.jpeg").ConfigureAwait(false);
                                    if (data.Length > 1500) try { await File.WriteAllBytesAsync(file, data).ConfigureAwait(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                                }
                                if (data.Length <= 1500) return;                      // 작은 응답 = 오류 글(열쇠 · 범위)
                                using var ms = new MemoryStream(data);
                                var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                                var src = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgr32, null, 0);
                                if (src.PixelWidth != T || src.PixelHeight != T) return;
                                var buf = new byte[T * T * 4];
                                src.CopyPixels(buf, T * 4, 0);
                                int ox = (cx - x0) * T, oy = (cy - y0) * T, stride = nx * T * 4;
                                for (int row = 0; row < T; row++) Buffer.BlockCopy(buf, row * T * 4, pixels, (oy + row) * stride + ox * 4, T * 4);
                                Interlocked.Increment(ref got);
                            }
                            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                        }));
                    }
                await Task.WhenAll(jobs).ConfigureAwait(false);
                if (got * 2 < nx * ny && zoom == top && top > 17) { top--; goto again; }
                if (got == 0) return ((Backdrop?)null, "위성지도 못 받음(인터넷 · 열쇠 확인)");
                var img = BitmapSource.Create(nx * T, ny * T, 96, 96, PixelFormats.Bgr32, null, pixels, nx * T * 4);
                img.Freeze();
                (double, double) Corner(double tx, double ty)
                {
                    double n = 1 << zoom, lon = tx / n * 360.0 - 180.0, lat = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * ty / n))) * 180 / Math.PI;
                    var (e, nn) = KoreaTm.FromLonLat(lon, lat, lon0, fn);
                    return (e, nn);
                }
                var pic = new Backdrop { Image = img, TL = Corner(x0, y0), TR = Corner(x1 + 1, y0), BL = Corner(x0, y1 + 1) };
                return (pic, got < nx * ny ? $"위성지도 일부만 받음({got}/{nx * ny})" : "");
            }
            catch (Exception ex)
            {
                PipeLog.Line("[위성지도] 실패 — " + ex.GetType().Name);
                return ((Backdrop?)null, "위성지도 못 받음");
            }
        }).ConfigureAwait(true);
    }
}
