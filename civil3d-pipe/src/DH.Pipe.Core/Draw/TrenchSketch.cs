using System.Globalization;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// ★[JACK 1201 «터파기 횡단 작성기 — 값마다 예시 그림에 치수가 보이게 · 층 이름도 그림에»]
/// 터파기 유형 한 벌을 평평한 땅 위의 표준횡단으로 세우고 치수 · 이름을 단다. 단면 자체는 실제 횡단면도와 같은 엔진(<see cref="SectionBuilder"/>)이 만든다.
/// </summary>
public static class TrenchSketch
{
    /// <summary>미리보기 조건.</summary>
    public sealed class Cond
    {
        public double Od { get; set; } = 0.3;
        public double Cover { get; set; } = 1.2;
        /// <summary>유형이 지표를 안 정했을 때(평면 구역을 따름) 그림에 쓸 지표.</summary>
        public SurfaceKind Surface { get; set; } = SurfaceKind.Asphalt;
        /// <summary>풍화암이 시작하는 깊이 · 풍화암 두께(m). null = 전부 토사.</summary>
        public double? SoilThk { get; set; }
        public double? WrThk { get; set; }
    }

    /// <summary>층 띠의 색(위에서 아래로 돌려 쓴다).</summary>
    public static readonly string[] LayerColors = { "#5A5A5A", "#8C8C8C", "#C9B98F", "#E3D9B8", "#B9C4A5", "#D8C3B0", "#A9B7C4" };

    private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>유형 → 구간 공법 + 기준값(미리보기 · 시험이 같은 길로).</summary>
    public static SectionInput Input(TrenchType t, Standards baseStd, Cond c, bool isBase = false)
    {
        var std = baseStd.Clone();
        std.XsecViewLeft = std.XsecViewRight = 0;
        var m = new MethodSpan { Kind = MethodKind.Open };
        if (isBase) t.ApplyTo(std); else t.ApplyTo(m);
        double od = Math.Clamp(c.Od, 0.05, 5), cover = Math.Clamp(c.Cover, 0.1, 15);
        double n = m.IsVertical ? 0 : Math.Max(Math.Max(t.SlopeSoil, t.SlopeWr), 0.3);
        double half = Math.Max(8, (cover + od + 1.5) * n + od + t.Clearance + 5);
        var s = new SectionInput { Ground = Pl.Const(-half, half, 0), Method = m, Std = std, Label = t.Name, SoilThk = c.SoilThk, WrThk = c.WrThk };
        s.Pipes.Add(new SectionPipe { Od = od, Wall = 0, Invert = -(cover + od), Dx = 0, Dn = (int)Math.Round(od * 1000) });
        if (!m.Surface.HasValue && c.Surface != SurfaceKind.Unpaved) s.Zones.Add(new ZoneSpan { X0 = -half, X1 = half, Kind = c.Surface });
        return s;
    }

    public static (DrawList Draw, SectionResult R) Build(TrenchType t, Standards baseStd, Cond c, bool isBase = false)
    {
        var s = Input(t, baseStd, c, isBase);
        var r = SectionBuilder.Build(s);
        var d = new DrawList();
        if (!r.Ok || double.IsNaN(r.XLeft)) { d.Text(Lay.Warn, 0, 0, 0.2, "단면 없음 — " + string.Join(" · ", r.Messages)); return (d, r); }
        var m = s.Method;
        var std = s.Std;
        var pipe = s.Pipes[0];
        double od = pipe.Od, zLow = pipe.OuterBottom, zTopP = pipe.OuterTop, zBot = r.Bottom;
        double B = r.L(Q.BotWidth), xbL = -B / 2, xbR = B / 2, tw = r.L(Q.TopWidth);
        double zt = zTopP + (m.ZoneTop ?? std.ZoneTop);
        double size = Math.Max(r.XRight - r.XLeft, -zBot + r.Embed);
        double h = Math.Clamp(size * 0.032, 0.06, 0.32);
        double pad = 9 * h, xa = r.XLeft - pad, xb = r.XRight + pad;

        // ---- 층(유형이 안 정했으면 미리보기 지표의 기준 두께로 보여 준다)
        var layers = r.Layers.ToList();
        if (layers.Count == 0 && !m.Surface.HasValue)
        {
            double a = 0;
            foreach (var l in PaveLayer.Defaults(c.Surface, std)) { layers.Add(new SectionLayer { Name = l.Name, Thk = l.Thk, Top = a, Vertical = l.Vertical && (m.PaveVertical ?? std.PaveVertical) }); a += l.Thk; }
        }
        double layTotal = layers.Sum(l => l.Thk);

        // ---- 채움: 층(색) → 되메우기 → 보호공
        for (int i = 0; i < layers.Count; i++)
        {
            var l = layers[i];
            // 터파기 밖(남는 포장)도 옅게 이어 그린다 — 층이 어디까지 수직으로 끊기는지 보이게
            d.Line(Lay.Pave, xa, -(l.Top + l.Thk), xb, -(l.Top + l.Thk));
            var fill = r.Fills.FirstOrDefault(q => q.Key == Q.Lay(l.Name));
            if (fill != null) foreach (var poly in fill.Polys) d.Fill(Lay.Pave, poly, LayerColors[i % LayerColors.Length]);
        }
        if (r.Layers.Count == 0)
            foreach (var fill in r.Fills)
            {
                string pat = fill.Key is Q.PavAsp or Q.PavCon or Q.PavBlk ? LayerColors[0] : fill.Key == Q.Subbase ? LayerColors[2] : "";
                if (pat != "") foreach (var poly in fill.Polys) d.Fill(Lay.Pave, poly, pat);
            }
        foreach (string key in new[] { Q.Upper, Q.Zone, Q.Bed, Q.Encase })
            foreach (var fill in r.Fills.Where(q => q.Key == key))
                foreach (var poly in fill.Polys)
                {
                    var it = d.Fill(Lay.Hatch, poly, key == Q.Upper ? "#EDE7DC" : key == Q.Encase ? "CONC" : key == Q.Bed ? "#E6D49A" : "SAND");
                    if (key != Q.Upper) it.Holes.Add((pipe.Dx, pipe.CenterZ, od / 2));
                    d.Poly(Lay.Hatch, poly, true);
                }

        // ---- 선
        d.Line(Lay.Ground, xa, 0, xb, 0);
        foreach (var l in r.Lines)
        {
            switch (l.Key)
            {
                case "TRENCH": d.Poly(Lay.Trench, l.Pts); break;
                case "SHORE": case "SHORE2": case "STRUT": d.Poly(Lay.Shore, l.Pts); break;
                case "STRATA1": case "STRATA2":
                    d.Line(Lay.Strata, xa, l.Pts[0].Y, xb, l.Pts[0].Y);
                    d.Text(Lay.Strata, xa, l.Pts[0].Y + 0.3 * h, h, l.Label);
                    break;
            }
        }
        d.Circle(Lay.Pipe, pipe.Dx, pipe.CenterZ, od / 2);
        d.Line(Lay.Dim, 0, 0.6 * h, 0, 2.6 * h);
        d.Text(Lay.Dim, 0, 2.9 * h, h, "C/L", 1);

        // ---- 치수: 아래(관 옆 여유 · 관 · 바닥폭)
        double y1 = zBot - r.Embed - 2.2 * h, y2 = y1 - 2.6 * h;
        if (xbR - od / 2 > 0.02)
        {
            DimH(d, xbL, -od / 2, y1, F(-od / 2 - xbL), h);
            DimH(d, od / 2, xbR, y1, F(xbR - od / 2), h);
        }
        DimH(d, -od / 2, od / 2, y1, "D " + N(od), h);
        DimH(d, xbL, xbR, y2, "바닥폭 B = " + F(B), h);
        // ---- 치수: 위(윗폭 · 절단 여유)
        double yTop = 5.2 * h;
        DimH(d, -tw / 2, tw / 2, yTop, "윗폭 " + F(tw), h);
        if (-tw / 2 - r.XLeft > 0.02) { DimH(d, r.XLeft, -tw / 2, yTop, F(-tw / 2 - r.XLeft), h); DimH(d, tw / 2, r.XRight, yTop, F(r.XRight - tw / 2), h); }
        // ---- 치수: 오른쪽(토피 · 관주위 위 · 관 기초 · 깊이)
        double c1 = r.XRight + 2.2 * h, c2 = c1 + 2.6 * h, c3 = c2 + 2.6 * h;
        DimV(d, c1, zTopP, 0, "토피 " + F(-zTopP), h);
        if (zLow - zBot > 0.005) DimV(d, c1, zBot, zLow, "관 기초 " + F(zLow - zBot), h);
        if (zt - zTopP > 0.005) DimV(d, c2, zTopP, zt, "관주위 위 " + F(zt - zTopP), h);
        DimV(d, c3, zBot, 0, "터파기 깊이 H = " + F(-zBot), h);
        if (m.IsVertical && r.Embed > 0.05) DimV(d, c1, zBot - r.Embed, zBot, "근입 " + F(r.Embed), h);

        // ---- 구배(벽의 조각마다)
        var trench = r.Lines.FirstOrDefault(l => l.Key == "TRENCH");
        if (trench != null && !m.IsVertical)
        {
            for (int i = 0; i + 1 < trench.Pts.Count; i++)
            {
                var p = trench.Pts[i]; var q = trench.Pts[i + 1];
                double dz = q.Y - p.Y, dx = q.X - p.X;
                if (p.X < 0 || dz < 0.25 || dx < -1e-6) continue;                 // 오른쪽 벽의 올라가는 조각만
                double nn = dx / dz;
                double ang = Math.Atan2(dz, dx) * 180 / Math.PI;
                double mx = (p.X + q.X) / 2, my = (p.Y + q.Y) / 2;
                _ = ang;
                // 벽 가운데의 바깥쪽에 눕히지 않고 적는다(작은 삼각 표시와 함께)
                d.Poly(Lay.Dim, new[] { new P2(mx + 0.5 * h, my - 0.5 * h), new P2(mx + 0.5 * h + nn * 1.2 * h, my - 0.5 * h), new P2(mx + 0.5 * h + nn * 1.2 * h, my + 0.7 * h) });
                d.Text(Lay.Dim, mx + 0.9 * h + nn * 1.2 * h, my - 0.3 * h, h, nn < 0.005 ? "수직" : "1 : " + N(nn));
            }
        }

        // ---- 층 이름(오른쪽에 쌓아 적는다)
        double lx = xb + 0.6 * h, ly = 2.0 * h;
        foreach (var l in layers)
        {
            double zy = -(l.Top + l.Thk / 2);
            d.Poly(Lay.Text, new[] { new P2(c3 + 1.5 * h, zy), new P2(lx - 0.3 * h, ly + 0.4 * h), new P2(lx, ly + 0.4 * h) });
            string lt = $"{l.Name} T={F(l.Thk)}" + (l.Vertical ? " · 수직 절단" : "");
            d.Text(Lay.Text, lx + 0.2 * h, ly, h, lt);
            Reserve(d, lx + 0.2 * h + DrawList.TextWidth(lt, h) * 1.4, ly);
            ly -= 1.7 * h;
        }

        // ---- 이름표(왼쪽에 쌓아 적는다)
        var tags = new List<(double X, double Z, string Text)>();
        double zUp = 0.5 * (zt + -layTotal);
        if (-layTotal - zt > 0.05) tags.Add((-B / 4 - Math.Max(0, tw / 2 - B / 2) * 0.3, zUp, "관상단 되메우기"));
        if (r.Protect != ProtectKind.None)
        {
            double pz = r.Protect == ProtectKind.Slab ? zTopP + SectionBuilder.SlabGap + r.ProtectT / 2 : zLow - r.ProtectT / 2;
            tags.Add((-od / 4, pz, $"{Protect.NameOf(r.Protect)} t={F(r.ProtectT)}"));
        }
        if (r.Protect != ProtectKind.Full && xbR - od / 2 > 0.03) tags.Add((-(od / 2 + (xbR - od / 2) / 2), 0.5 * (zLow + Math.Min(zt, zTopP)) + od * 0.25, "관주위 되메우기(모래)"));
        if (zLow - zBot > 0.03 && r.Protect is ProtectKind.None or ProtectKind.Slab) tags.Add((-B / 4, 0.5 * (zLow + zBot), "모래부설(관 기초)"));
        if (m.IsVertical) tags.Add((xbL, zBot + 0.35 * (0 - zBot), MethodSpan.NameOf(m.Kind)));
        double tx = r.XLeft - 3.0 * h, last = double.MaxValue;
        foreach (var (px, pz, text) in tags.OrderByDescending(q => q.Z))
        {
            double ty = Math.Min(pz, last - 1.7 * h);
            last = ty;
            d.Poly(Lay.Text, new[] { new P2(px, pz), new P2(tx + 0.3 * h, ty + 0.4 * h), new P2(tx, ty + 0.4 * h) });
            d.Text(Lay.Text, tx - 0.2 * h, ty, h, text, 2);
            Reserve(d, tx - 0.2 * h - DrawList.TextWidth(text, h) * 1.4, ty);
        }

        // ---- 제목
        string head = (t.Name.Length > 0 ? t.Name : "기본") + " — " + MethodSpan.NameOf(m.Kind);
        d.Text(Lay.Text, r.XLeft - 3.0 * h, yTop + 3.2 * h, 1.3 * h, head);
        return (d, r);
    }

    /// <summary>글자가 화면에서 어림보다 넓게 그려져도 잘리지 않게 그림 범위에 자리를 잡아 둔다(길이 0 인 선).</summary>
    private static void Reserve(DrawList d, double x, double y) => d.Line(Lay.Hatch, x, y, x, y);

    /// <summary>가로 치수선(양 끝 눈금 + 가운데 위 글).</summary>
    public static void DimH(DrawList d, double x0, double x1, double y, string text, double h)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        d.Line(Lay.Dim, x0, y, x1, y);
        d.Line(Lay.Dim, x0, y - 0.5 * h, x0, y + 0.5 * h);
        d.Line(Lay.Dim, x1, y - 0.5 * h, x1, y + 0.5 * h);
        d.Text(Lay.Dim, (x0 + x1) / 2, y + 0.3 * h, h, text, 1);
    }

    /// <summary>세로 치수선(글은 선 오른쪽에 세워 적는다).</summary>
    public static void DimV(DrawList d, double x, double y0, double y1, string text, double h)
    {
        if (y1 < y0) (y0, y1) = (y1, y0);
        d.Line(Lay.Dim, x, y0, x, y1);
        d.Line(Lay.Dim, x - 0.5 * h, y0, x + 0.5 * h, y0);
        d.Line(Lay.Dim, x - 0.5 * h, y1, x + 0.5 * h, y1);
        d.Text(Lay.Dim, x + 1.3 * h, (y0 + y1) / 2, h, text, 1, 90);
    }
}
