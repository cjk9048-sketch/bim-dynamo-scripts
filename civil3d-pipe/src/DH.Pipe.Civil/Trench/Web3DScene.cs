using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DH.Pipe.Core.Draw;

namespace DH.Pipe.Civil;

/// <summary>
/// 웹 3D 노선도가 읽는 폴더를 채운다: index.html(DLL 안의 것을 꺼냄) · scene.bin(그물) · scene.json(이름표 · 보는 자리 · 위성사진 자리) · sat.jpg.
/// 화면 없이도 돈다(창 그림 도구가 이 폴더를 만들어 브라우저로 찍어 본다).
/// </summary>
internal static class Web3DScene
{
    private const string PageRes = "DH.Pipe.Web3D.index.html";
    private static object? _satOf;
    private static int _satVer;

    /// <summary>DLL 안의 화면 파일을 폴더에 꺼낸다(판이 바뀌면 덮어쓴다).</summary>
    internal static void EnsurePage(string dir)
    {
        Directory.CreateDirectory(dir);
        using var res = typeof(Web3DScene).Assembly.GetManifestResourceStream(PageRes) ?? throw new InvalidOperationException("3D 화면 파일이 DLL 에 없음");
        using var ms = new MemoryStream();
        res.CopyTo(ms);
        byte[] data = ms.ToArray();
        string path = Path.Combine(dir, "index.html");
        if (!File.Exists(path) || new FileInfo(path).Length != data.Length || !File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) File.WriteAllBytes(path, data);
    }

    /// <summary>
    /// ★[JACK 1202 «이름표만 두지 말고 측점 · 터파기 형식 · 연장으로 나눠 체크한 것끼리 조합»] 라벨에 적을 것(측점 · 터파기 형식 · 연장).
    /// 창을 닫았다 열어도 그대로(이 Civil 을 켜 둔 동안).
    /// </summary>
    internal static readonly bool[] Show = { true, true, true };

    /// <summary>장면을 폴더에 쓴다. 터파기가 하나라도 있으면 true.</summary>
    /// <param name="labelOf">이름표의 글(구간 번호 · 시작 측점 · 끝 측점 → 글) — 없으면 «D300 · 토피 1.2 m».</param>
    internal static bool Write(string dir, List<TrenchSlice> slices, Func<int, Color> colorOf, int sel, bool fit, bool fly, PipeSat.Backdrop? pic, Func<int, double, double, string>? labelOf = null)
    {
        EnsurePage(dir);
        var scene = Trench3DMesh.Build(slices, i => { var c = colorOf(i); return (c.R / 255.0, c.G / 255.0, c.B / 255.0); });
        File.WriteAllBytes(Path.Combine(dir, "scene.bin"), Trench3DMesh.ToBinary(scene));

        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append('{');
        sb.Append("\"box\":[").Append(string.Join(",", scene.Box.Select(F))).Append("],");
        var use = slices.Where(q => q.Ground.Count >= 2).ToList();
        double dir0 = use.Count >= 2 ? Math.Atan2(use[^1].Y - use[0].Y, use[^1].X - use[0].X) * 180 / Math.PI : 0;
        sb.Append("\"dir\":").Append(F(dir0)).Append(',');
        sb.Append("\"sel\":").Append(sel).Append(",\"fit\":").Append(fit ? "true" : "false").Append(",\"fly\":").Append(fly ? "true" : "false").Append(',');
        string note = use.Count < 2 ? (slices.Count == 0 ? "노선 없음" : "원지반 없음 → [원지반 가져오기]") : scene.HasTrench ? "" : "터파기 없음 — 종단을 먼저 만들면 여기에 터파기가 보임";
        sb.Append("\"note\":").Append(JsonSerializer.Serialize(note)).Append(',');
        sb.Append("\"show\":[").Append(string.Join(",", Show.Select(q => q ? "true" : "false"))).Append("],");
        sb.Append("\"labels\":[");
        for (int i = 0; i < scene.Labels.Count; i++)
        {
            var l = scene.Labels[i];
            var c = colorOf(l.Span);
            if (i > 0) sb.Append(',');
            sb.Append("{\"x\":").Append(F(l.X)).Append(",\"y\":").Append(F(l.Y)).Append(",\"z\":").Append(F(l.Z)).Append(",\"span\":").Append(l.Span)
              .Append(",\"color\":\"#").Append(c.R.ToString("x2")).Append(c.G.ToString("x2")).Append(c.B.ToString("x2")).Append("\",\"text\":").Append(JsonSerializer.Serialize(labelOf != null ? labelOf(l.Span, l.From, l.To) : l.Text)).Append('}');
        }
        sb.Append("],");
        if (pic != null)
        {
            // 위성사진은 바뀌었을 때만 다시 쓴다(크다) — 주소에 판 번호를 붙여 화면이 새 것을 읽게 한다
            if (!ReferenceEquals(_satOf, pic) || !File.Exists(Path.Combine(dir, "sat.jpg")))
            {
                var enc = new JpegBitmapEncoder { QualityLevel = 92 };
                enc.Frames.Add(BitmapFrame.Create(pic.Image));
                using (var fs = File.Create(Path.Combine(dir, "sat.jpg"))) enc.Save(fs);
                _satOf = pic; _satVer++;
            }
            string P((double X, double Y) q) => "[" + F(q.X - scene.Ox) + "," + F(q.Y - scene.Oy) + "]";
            sb.Append("\"sat\":{\"url\":\"sat.jpg?v=").Append(_satVer).Append("\",\"tl\":").Append(P(pic.TL)).Append(",\"tr\":").Append(P(pic.TR)).Append(",\"bl\":").Append(P(pic.BL)).Append("}");
        }
        else sb.Append("\"sat\":null");
        sb.Append('}');
        File.WriteAllText(Path.Combine(dir, "scene.json"), sb.ToString(), new UTF8Encoding(false));
        return scene.HasTrench;
    }
}
