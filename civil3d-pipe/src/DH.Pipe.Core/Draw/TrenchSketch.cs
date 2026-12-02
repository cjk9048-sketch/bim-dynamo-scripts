using System.Globalization;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// ★[JACK 1201 «터파기 횡단 작성기 — 값마다 예시 그림에 치수 · 층 이름도 그림에» → «지시선이 너무 많아 복잡 · 질감을 넣고 · 층 이름은 층 안에 작게 · 치수 값이 겹치지 않게 · 가시설이 치수선인지 헷갈림»]
/// 터파기 유형 한 벌을 평평한 땅 위의 표준횡단으로 세운다. 단면 자체는 실제 횡단면도와 같은 엔진(<see cref="SectionBuilder"/>)이 만든다.
/// 그림: 원지반 · 남는 포장(옅게) 위에 터파기 속을 재료 질감으로 채우고, 이름은 그 재료 안에 적는다(지시선 없음).
/// 치수는 자리를 나눠 겹치지 않게 — 아래 = 바닥폭 · 관 옆 여유, 위 = 윗폭 · 절단 여유, 오른쪽 = 토피 · 깊이, 왼쪽 = 관주위 위 · 관 기초 · 근입.
/// </summary>
public static class TrenchSketch
{
    /// <summary>미리보기 조건.</summary>
    public sealed class Cond
    {
        public double Od { get; set; } = 0.3;
        /// <summary>호칭 구경(mm) — 있으면 그림에 «D300»으로 적는다(없으면 외경 m).</summary>
        public int Dn { get; set; }
        public double Cover { get; set; } = 1.2;
        /// <summary>유형이 지표를 안 정했을 때(기본) 그림에 쓸 지표.</summary>
        public SurfaceKind Surface { get; set; } = SurfaceKind.Asphalt;
        /// <summary>풍화암이 시작하는 깊이 · 풍화암 두께(m). null = 전부 토사.</summary>
        public double? SoilThk { get; set; }
        public double? WrThk { get; set; }
    }

    /// <summary>재료 안에 적는 이름표의 레이어 열쇠(화면에서는 옅은 바탕 위에 작게 그린다).</summary>
    public const string Tag = "이름표";
    /// <summary>가시설 부재의 테두리.</summary>
    public const string Steel = "강재";

    private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>질감 열쇠 — 화면은 «T:종류[:짙기]» 를 무늬 붓으로 바꿔 칠한다.</summary>
    private static string Tex(string kind, double alpha = 1) => alpha >= 0.999 ? "T:" + kind : "T:" + kind + ":" + alpha.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>층 이름 → 질감.</summary>
    public static string LayerTex(string name)
    {
        if (name.Contains("보조") || name.Contains("혼합")) return "GRAVEL";
        if (name.Contains("동상") || name.Contains("선택")) return "FROST";
        if (name.Contains("콘크리트") || name.Contains("CON", StringComparison.OrdinalIgnoreCase)) return "CONC";
        if (name.Contains("블록") || name.Contains("블럭")) return "BLOCK";
        if (name.Contains("모래")) return "SAND";
        if (name.Contains("중간") || name.Contains("기층")) return "ASP2";
        if (name.Contains("표층") || name.Contains("아스") || name.Contains("칼라") || name.Contains("덧씌") || name.Contains("투수")) return "ASP1";
        return "FROST";
    }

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
        bool shore = m.IsVertical;
        double od = pipe.Od, zLow = pipe.OuterBottom, zTopP = pipe.OuterTop, zBot = r.Bottom;
        double B = r.L(Q.BotWidth), xbL = -B / 2, xbR = B / 2, tw = r.L(Q.TopWidth);
        double zt = zTopP + (m.ZoneTop ?? std.ZoneTop);
        double emb = shore ? r.Embed : 0;
        double wt = !shore ? 0 : m.Kind is MethodKind.HPile ? 0.30 : m.Kind is MethodKind.SheetPile ? 0.16 : 0.09;     // 흙막이 벽 두께(그림)
        double size = Math.Max(r.XRight - r.XLeft, -zBot + emb);
        double h = Math.Clamp(size * 0.03, 0.055, 0.30);
        double xL0 = r.XLeft - wt, xR0 = r.XRight + wt;                    // 터파기(벽 포함)의 바깥
        // 땅(바탕)은 터파기 둘레만 잘라 보인다 — 치수는 그 바깥(창 바탕 위)에 놓여 또렷하다
        double xa = xL0 - 1.6 * h, xb = xR0 + 1.6 * h, zFloor = zBot - emb - 1.2 * h;

        // ---- 층(유형이 안 정했으면 미리보기 지표의 기준 두께로 보여 준다)
        var layers = r.Layers.ToList();
        if (layers.Count == 0 && !m.Surface.HasValue)
        {
            double a = 0;
            foreach (var l in PaveLayer.Defaults(c.Surface, std)) { layers.Add(new SectionLayer { Name = l.Name, Thk = l.Thk, Top = a, Vertical = l.Vertical && (m.PaveVertical ?? std.PaveVertical) }); a += l.Thk; }
        }
        double layTotal = layers.Sum(l => l.Thk);

        // ---- 바탕: 원지반 + 남는 포장(옅게)
        P2[] Box(double x0, double y0, double x1, double y1) => new[] { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) };
        // ★[JACK 1201 «검은 바탕 없이 — 창 크기와 관계없이 빈 곳은 땅으로 · 지표 위는 하늘로»] 배경은 끝없이 넓게 깐다(그림 범위에는 안 넣는다)
        const double Far = 400;
        d.Fill(Lay.Hatch, Box(-Far, 0, Far, Far), "SKY").Backdrop = true;
        d.Fill(Lay.Hatch, Box(-Far, -Far, Far, -layTotal), Tex("NATIVE")).Backdrop = true;
        foreach (var l in layers) d.Fill(Lay.Pave, Box(-Far, -(l.Top + l.Thk), Far, -l.Top), Tex(LayerTex(l.Name), 0.55)).Backdrop = true;
        foreach (var l in layers)
        {
            var edge = new DrawItem { Kind = DrawKind.Line, Layer = Lay.Pave, Backdrop = true, Pts = { new P2(-Far, -(l.Top + l.Thk)), new P2(Far, -(l.Top + l.Thk)) } };
            d.Items.Add(edge);
        }

        // ---- 터파기 속: 되메우기 → 층 → 보호공
        foreach (string key in new[] { Q.Upper, Q.Zone, Q.Bed })
            foreach (var fill in r.Fills.Where(q => q.Key == key))
                foreach (var poly in fill.Polys)
                {
                    var it = d.Fill(Lay.Hatch, poly, Tex(key == Q.Upper ? "SOIL" : key == Q.Bed ? "BED" : "SAND"));
                    if (key != Q.Upper) it.Holes.Add((pipe.Dx, pipe.CenterZ, od / 2));
                    d.Poly(Lay.Hatch, poly, true);
                }
        if (r.Layers.Count > 0)
            foreach (var l in layers)
                foreach (var fill in r.Fills.Where(q => q.Key == Q.Lay(l.Name)))
                    foreach (var poly in fill.Polys) { d.Fill(Lay.Pave, poly, Tex(LayerTex(l.Name))); d.Poly(Lay.Pave, poly, true); }
        else
            foreach (var fill in r.Fills)
            {
                string kind = fill.Key is Q.PavAsp ? "ASP1" : fill.Key is Q.PavCon ? "CONC" : fill.Key is Q.PavBlk ? "BLOCK" : fill.Key == Q.Subbase ? "GRAVEL" : "";
                if (kind != "") foreach (var poly in fill.Polys) { d.Fill(Lay.Pave, poly, Tex(kind)); d.Poly(Lay.Pave, poly, true); }
            }
        foreach (var fill in r.Fills.Where(q => q.Key == Q.Encase))
            foreach (var poly in fill.Polys)
            {
                var it = d.Fill(Lay.Hatch, poly, Tex("CONC"));
                it.Holes.Add((pipe.Dx, pipe.CenterZ, od / 2));
                d.Poly(Steel, poly, true);
            }

        // ---- 선: 지반 · 터파기 · 지층 · 관
        d.Items.Add(new DrawItem { Kind = DrawKind.Line, Layer = Lay.Ground, Backdrop = true, Pts = { new P2(-Far, 0), new P2(Far, 0) } });
        foreach (var l in r.Lines)
        {
            if (l.Key == "TRENCH") d.Poly(Lay.Trench, l.Pts);
            else if (l.Key is "STRATA1" or "STRATA2")
            {
                d.Items.Add(new DrawItem { Kind = DrawKind.Line, Layer = Lay.Strata, Backdrop = true, Pts = { new P2(-Far, l.Pts[0].Y), new P2(Far, l.Pts[0].Y) } });
                d.Text(Lay.Strata, xa + 0.4 * h, l.Pts[0].Y + 0.3 * h, 0.8 * h, l.Label);
            }
        }
        d.Circle(Lay.Pipe, pipe.Dx, pipe.CenterZ, od / 2);
        d.Circle(Lay.Pipe, pipe.Dx, pipe.CenterZ, od / 2 * 0.9);
        d.Line(Lay.Dim, 0, 0.5 * h, 0, 2.2 * h);
        d.Text(Lay.Dim, 0, 2.5 * h, h, "C/L", 1);

        // ---- 가시설: 벽(두께 있는 강재) · 버팀대 · 띠장 — 치수선과 헷갈리지 않게 채운 부재로 그린다
        if (shore)
        {
            double top = 0.25, bot = zBot - emb;
            var struts = r.Lines.Where(l => l.Key == "STRUT").Select(l => l.Pts[0].Y).ToList();
            foreach (int sg in new[] { -1, 1 })
            {
                double xi = sg * B / 2, xo = xi + sg * wt;
                d.Fill(Lay.Hatch, Box(Math.Min(xi, xo), bot, Math.Max(xi, xo), top), Tex("STEEL"));
                d.Poly(Steel, Box(Math.Min(xi, xo), bot, Math.Max(xi, xo), top), true);
                switch (m.Kind)
                {
                    case MethodKind.HPile:
                        // H형강(플랜지 두 줄) + 안쪽 토류판
                        d.Line(Steel, xi + sg * 0.035, bot, xi + sg * 0.035, top);
                        d.Line(Steel, xo - sg * 0.035, bot, xo - sg * 0.035, top);
                        d.Fill(Lay.Hatch, Box(Math.Min(xi, xi + sg * 0.06), zBot, Math.Max(xi, xi + sg * 0.06), 0), Tex("WOOD"));
                        break;
                    case MethodKind.SheetPile:
                    {
                        // 널말뚝의 굽은 꼴
                        var zig = new List<P2>();
                        int k = 0;
                        for (double z = top; z > bot - 1e-9; z -= 0.2, k++) zig.Add(new P2(k % 2 == 0 ? xi + sg * 0.03 : xo - sg * 0.03, Math.Max(z, bot)));
                        d.Poly(Steel, zig);
                        break;
                    }
                    default:
                        // 판넬 이음(0.5 m 마다) — 조립식 · 조절식
                        for (double z = -0.5; z > bot + 0.1; z -= 0.5) d.Line(Steel, Math.Min(xi, xo), z, Math.Max(xi, xo), z);
                        break;
                }
            }
            bool heavy = m.Kind is MethodKind.HPile or MethodKind.SheetPile;
            double sh = heavy ? 0.20 : 0.07;                    // 버팀대 굵기
            for (int i = 0; i < struts.Count; i++)
            {
                double z = struts[i], x0 = xbL, x1 = xbR;
                if (heavy)
                {
                    // 띠장(벽 안쪽의 네모) + 버팀보
                    foreach (int sg in new[] { -1, 1 })
                    {
                        var wale = Box(sg < 0 ? xbL : xbR - 0.22, z - 0.15, sg < 0 ? xbL + 0.22 : xbR, z + 0.15);
                        d.Fill(Lay.Hatch, wale, Tex("STEEL")); d.Poly(Steel, wale, true);
                    }
                    x0 += 0.22; x1 -= 0.22;
                }
                d.Fill(Lay.Hatch, Box(x0, z - sh / 2, x1, z + sh / 2), Tex("STEEL"));
                d.Poly(Steel, Box(x0, z - sh / 2, x1, z + sh / 2), true);
                if (!heavy)
                {
                    // 조절 나사(가운데 굵은 마디) + 양 끝 받침
                    var jack = Box(-0.12, z - sh, 0.12, z + sh);
                    d.Fill(Lay.Hatch, jack, Tex("STEEL")); d.Poly(Steel, jack, true);
                    foreach (int sg in new[] { -1, 1 }) d.Poly(Steel, Box(sg < 0 ? x0 : x1 - 0.04, z - 0.1, sg < 0 ? x0 + 0.04 : x1, z + 0.1), true);
                }
                if (i == 0 && B > 8 * h) d.Text(Tag, B * 0.22, z - sh / 2 - 0.9 * h, 0.7 * h, heavy ? "버팀보 · 띠장" : "버팀대", 1);
            }
            d.Text(Tag, xbL - wt - 0.35 * h, 0.5 * (0 + zBot), 0.8 * h, MethodSpan.NameOf(m.Kind), 1, 90);
        }

        // ---- 이름표: 재료 안에 작게(지시선 없음)
        // ★[JACK 1201 «층 안의 라벨 때문에 가리는 층은 지시선으로 빼서 · 치수 글씨보다는 작게»]
        //   글이 들어갈 만큼 두꺼운 층은 안에, 얇은 층은 왼쪽 위로 지시선을 내어 차례로 적는다
        // ★[JACK 1202 «지시선이 크로스되면 헷갈려»] 위 층의 글이 위에 오게 한다 — 층 순서와 글 순서가 같으면 지시선이 서로 안 엇갈린다
        int thinN = layers.Count(l => l.Thk < 1.25 * h);
        double leadY = 1.6 * h + Math.Max(0, thinN - 1) * 1.35 * h, leadX = xa - 1.0 * h;
        int layerIx = -1;
        foreach (var l in layers)
        {
            layerIx++;
            string lt = $"{l.Name} T={F(l.Thk)}" + (l.Vertical ? " · 수직" : "");
            double zm = -(l.Top + l.Thk / 2);
            if (l.Thk >= 1.25 * h) { d.Text(Tag, 0, zm, 0.72 * h, lt, 1, 0, 1).Key = "Layer:" + layerIx; continue; }
            double sx = Math.Max(r.XLeft + 0.6 * h, -tw / 2 + 0.6 * h);
            d.Poly(Lay.Leader, new[] { new P2(sx, zm), new P2(leadX + 1.2 * h, leadY + 0.3 * h), new P2(leadX, leadY + 0.3 * h) });
            d.Circle(Lay.Leader, sx, zm, 0.12 * h);
            d.Text(Lay.Leader, leadX - 0.3 * h, leadY, 0.78 * h, lt, 2).Key = "Layer:" + layerIx;
            leadY -= 1.35 * h;
        }
        double upTop = -layTotal, upH = upTop - zt;
        // 가시설이면 버팀대와 겹치지 않게 아래쪽(관주위 바로 위)에 적는다
        if (upH > 1.1 * h) d.Text(Tag, 0, zt + (shore ? Math.Min(upH * 0.5, 1.1 * h) : upH / 2), 0.85 * h, "관상단 되메우기", 1, 0, 1);
        double side = xbR - od / 2;                                // 관 옆 폭
        if (r.Protect != ProtectKind.Full)
        {
            if (zt - zTopP > 0.9 * h) d.Text(Tag, 0, zTopP + (zt - zTopP) / 2, Math.Min(0.8 * h, (zt - zTopP) * 0.6), "관주위 되메우기(모래)", 1, 0, 1);
            else if (side > 1.0 * h) d.Text(Tag, -(od / 2 + side / 2), pipe.CenterZ, Math.Min(0.75 * h, side * 0.55), "관주위(모래)", 1, 90, 1);
        }
        if (zLow - zBot > 0.035 && r.Protect is ProtectKind.None or ProtectKind.Slab)
            d.Text(Tag, 0, (zLow + zBot) / 2, Math.Min(0.8 * h, (zLow - zBot) * 0.62), "모래부설(관 기초)", 1, 0, 1);
        if (r.Protect != ProtectKind.None)
        {
            double pz = r.Protect == ProtectKind.Slab ? zTopP + SectionBuilder.SlabGap + r.ProtectT / 2 : zLow - r.ProtectT / 2;
            d.Text(Tag, 0, pz, Math.Min(0.75 * h, r.ProtectT * 0.6), $"{Protect.NameOf(r.Protect)} t={F(r.ProtectT)}", 1, 0, 1).Key = "ProtectT";
        }

        // ---- 치수: 아래(관 옆 여유 · 관 · 바닥폭) — 여유 값은 선 위 · 관경은 선 아래
        double y1 = zFloor - 1.6 * h, y2 = y1 - 3.2 * h;
        if (side > 0.02)
        {
            DimH(d, xbL, -od / 2, y1, F(side), h); d.Items[^1].Key = "Clearance";
            DimH(d, od / 2, xbR, y1, F(side), h); d.Items[^1].Key = "Clearance";
        }
        DimH(d, -od / 2, od / 2, y1, "", h);
        // 구경은 예시 화면의 조건 칸(드롭박스)에서 고른다 → 그림에서는 눌러 고치는 상자가 아니다
        d.Text(Lay.Dim, 0, y1 - 1.35 * h, h, c.Dn > 0 ? "D" + c.Dn : "D " + N(od), 1).Key = c.Dn > 0 ? "" : "Od";
        DimH(d, xbL, xbR, y2, "바닥폭 B = " + F(B), h);
        // ---- 치수: 위(윗폭 · 절단 여유) — 절단 여유 값은 바깥쪽에
        double yTop = 4.4 * h + Math.Max(0, layers.Count(l => l.Thk < 1.25 * h) - 2) * 1.35 * h;
        DimH(d, -tw / 2, tw / 2, yTop, "윗폭 " + F(tw), h);
        double cutE = -tw / 2 - r.XLeft;
        if (cutE > 0.02)
        {
            DimH(d, r.XLeft, -tw / 2, yTop, "", h);
            DimH(d, tw / 2, r.XRight, yTop, "", h);
            d.Text(Lay.Dim, r.XRight + 0.6 * h, yTop - 0.4 * h, h, "절단 여유 " + F(cutE)).Key = "PaveCutExtra";
        }
        // ---- 치수: 오른쪽(토피 · 깊이) — 긴 치수라 글을 세워 적는다
        double cA = xb + 1.6 * h, cB = cA + 3.0 * h;
        DimV(d, cA, zTopP, 0, "토피 " + F(-zTopP), h); d.Items[^1].Key = "Cover";
        DimV(d, cB, zBot, 0, "터파기 깊이 H = " + F(-zBot), h);
        // ---- 치수: 왼쪽(관주위 위 · 관 기초 · 근입) — 짧은 치수라 글을 눕혀 선 왼쪽에, 서로 안 겹치게 민다
        double cL = xa - 1.6 * h, lastY = double.MaxValue;
        var shorts = new List<(double Z0, double Z1, string Text, string Key)>();
        if (zt - zTopP > 0.005) shorts.Add((zTopP, zt, "관 상단 " + F(zt - zTopP), "ZoneTop"));
        if (zLow - zBot > 0.005) shorts.Add((zBot, zLow, "관 하단 " + F(zLow - zBot), r.Protect is ProtectKind.None or ProtectKind.Slab ? "Bedding" : ""));
        if (shore && emb > 0.05) shorts.Add((zBot - emb, zBot, "근입 " + F(emb), "Embed"));
        foreach (var (z0, z1, text, key) in shorts.OrderByDescending(q => q.Z1))
        {
            d.Line(Lay.Dim, cL, z0, cL, z1);
            d.Line(Lay.Dim, cL - 0.5 * h, z0, cL + 0.5 * h, z0);
            d.Line(Lay.Dim, cL - 0.5 * h, z1, cL + 0.5 * h, z1);
            double ty = Math.Min((z0 + z1) / 2 - 0.4 * h, lastY - 1.6 * h);
            lastY = ty;
            d.Text(Lay.Dim, cL - 0.9 * h, ty, h, text, 2).Key = key;
        }

        // ---- 구배(왼쪽 벽 가운데 · 작은 삼각 표시)
        var trench = r.Lines.FirstOrDefault(l => l.Key == "TRENCH");
        if (trench != null && !shore)
        {
            for (int i = 0; i + 1 < trench.Pts.Count; i++)
            {
                var p = trench.Pts[i]; var q = trench.Pts[i + 1];
                double dz = q.Y - p.Y, dx = q.X - p.X;
                if (p.X < 0 || dz < 0.25 || dx < -1e-6) continue;                 // 오른쪽 벽의 올라가는 조각을 왼쪽에 비춰 적는다
                double nn = dx / dz, mx = -(p.X + q.X) / 2, my = (p.Y + q.Y) / 2;
                if (nn < 0.005) { d.Text(Tag, mx + 0.6 * h, my, 0.8 * h, "수직", 1, 90, 1); continue; }
                double tx = mx + 0.5 * h, tri = 1.2 * h;
                d.Poly(Lay.Dim, new[] { new P2(tx, my + tri / 2), new P2(tx, my - tri / 2), new P2(tx + nn * tri, my - tri / 2), new P2(tx, my + tri / 2) });
                d.Text(Tag, tx + Math.Max(nn * tri, 0.2 * h) + 0.4 * h, my, 0.85 * h, "1 : " + N(nn), 0, 0, 1).Key = (c.SoilThk ?? 0) <= 0 && (c.WrThk ?? 0) <= 0 ? "SlopeSoil" : "";      // 지층을 안 준 예시(전부 토사)에서만 — 빈 값끼리의 견줌은 늘 거짓이라 상자가 안 됐다
            }
        }

        // ---- 제목 + 그림 범위(글이 화면에서 어림보다 넓어도 안 잘리게)
        string head = (t.Name.Length > 0 ? t.Name : "기본") + " — " + MethodSpan.NameOf(m.Kind);
        d.Text(Lay.Title, 0, yTop + 3.0 * h, 1.3 * h, head, 1);
        Reserve(d, xa - 12 * h, y2 - 1.0 * h);
        Reserve(d, xb + 9 * h, yTop + 5.0 * h);
        return (d, r);
    }

    /// <summary>그림 범위에 자리를 잡아 둔다(길이 0 인 선).</summary>
    private static void Reserve(DrawList d, double x, double y) => d.Line(Lay.Hatch, x, y, x, y);

    /// <summary>가로 치수선(양 끝 눈금 + 가운데 위 글 · 글이 비면 선만).</summary>
    public static void DimH(DrawList d, double x0, double x1, double y, string text, double h)
    {
        if (x1 < x0) (x0, x1) = (x1, x0);
        d.Line(Lay.Dim, x0, y, x1, y);
        d.Line(Lay.Dim, x0, y - 0.5 * h, x0, y + 0.5 * h);
        d.Line(Lay.Dim, x1, y - 0.5 * h, x1, y + 0.5 * h);
        if (text.Length > 0) d.Text(Lay.Dim, (x0 + x1) / 2, y + 0.3 * h, h, text, 1);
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
