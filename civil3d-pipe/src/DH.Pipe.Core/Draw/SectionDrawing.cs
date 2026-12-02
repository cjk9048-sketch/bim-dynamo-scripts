using System.Globalization;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>단면 한 칸의 그림(왼쪽 아래 = (0, 0)).</summary>
public sealed class XsecCell
{
    public DrawList Draw { get; } = new();
    public double W { get; set; }
    public double H { get; set; }
    /// <summary>칸 안에서 «관 중심 · 중심의 지반고»가 놓인 자리 — 장에 놓을 때 칸들을 이 점으로 줄 맞춘다.</summary>
    public double Ax { get; set; }
    public double Ay { get; set; }
}

/// <summary>횡단도 여러 장.</summary>
public sealed class SheetSet
{
    public DrawList Draw { get; } = new();
    public int Sheets { get; set; }
    public int Cells { get; set; }
    public int PerSheet { get; set; }
    public double SheetW { get; set; }
    public double SheetH { get; set; }
    /// <summary>축척의 분모(1:N 의 N).</summary>
    public double Scale { get; set; }
    /// <summary>장마다의 왼쪽 아래(모형 m — 그린 자리 기준 · 도면에 넣을 때 옮긴 만큼 더한다).</summary>
    public List<(double X, double Y)> Origins { get; } = new();
    /// <summary>종단: 장마다의 측점 구간.</summary>
    public List<(double A, double B)> Ranges { get; } = new();
    /// <summary>종단: 장마다 «측점 s 의 모형 x = s + 이 값»(그린 자리 기준).</summary>
    public List<double> StaShift { get; } = new();
    /// <summary>종단: 평면 띠의 아래 · 위(장 왼쪽 아래에서 잰 종이 mm) — 종단 그림 위의 빈 자리. 배치탭이 여기에 직선화 평면을 놓는다.</summary>
    public double PlanB { get; set; }
    public double PlanT { get; set; }
    public List<string> Notes { get; } = new();

    /// <summary>종단 k번 장에서 측점 s 가 놓인 가로 자리(장 왼쪽 아래에서 잰 종이 mm).</summary>
    public double StaPaperX(int k, double s) => (s + StaShift[k] - Origins[k].X) * 1000.0 / Scale;
}

/// <summary>
/// 횡단도 그리기 — ★[JACK 1202 «횡단면도 스타일을 바꿔 · 샘플들 참고»] 참고 과업 A 관로 횡단면도 꼴(샘플에서 잰 값 · 종이 mm):
///   · 관 중심에 폴대(빨강 · 1 m 마다 왼쪽 눈금 4) — 표고 글은 맨 위 · 맨 아래에만(초록 2.5 · 소수 한 자리)
///   · 터파기 위에 «B=1.50m» · 왼쪽에 «H=2.39m» 치수(흰 선 · 양 끝 점 · 글 2.5)
///   · 오른쪽에 표(70 × 44 · 줄 4.4 · 글 2.2 · 테두리 초록 · 안쪽 줄 빨강) — 표의 윗변 = 중심 지반고
///   · 포장 층 이름표 «표층(T=50)»는 층 구성이 바뀌는 칸과 장의 첫 칸에만
///   · 장에는 칸을 격자로(아래 → 위 · 왼 → 오) · 중심선과 지반고로 줄 맞춤
/// 미리보기 창과 도면이 이 그림 목록을 함께 쓴다.
/// </summary>
public static class SectionDrawing
{
    private static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>토적표에 넣을 행(이 노선에 값이 있는 것만 · 순서 고정).</summary>
    public static List<string> TableKeys(IEnumerable<SectionResult> secs)
    {
        var list = secs.ToList();
        var keys = new List<string>();
        foreach (string k in Quantity.EarthTable.AreaOrder) if (list.Any(r => r.A(k) > 1e-9)) keys.Add(k);
        foreach (string k in new[] { Q.CutAsp, Q.CutCon, Q.CutBlk, Q.WallL, Q.WallR, Q.Curb }.Concat(Q.AuxKeys))
            if (list.Any(r => r.L(k) > 1e-9)) keys.Add(k);
        return keys;
    }

    /// <summary>단면 한 칸. scale = 축척 분모(100 → 1:100) · 글자 크기는 종이 mm 로 정해 축척을 곱한다.</summary>
    public static XsecCell Cell(SectionResult r, IReadOnlyList<string> tableKeys, double depthLimit, double scale, bool table = true, TableDef? layout = null, bool legend = true)
    {
        double f = scale / 1000.0;                  // 종이 1 mm = 도면 f m
        var d = new DrawList();
        var ground = r.Lines.FirstOrDefault(l => l.Key == "GROUND");
        double pad = Math.Max(1.0, 12 * f);
        double xa, xb;
        if (!double.IsNaN(r.XLeft) && !double.IsNaN(r.XRight)) { xa = r.XLeft - pad; xb = r.XRight + pad; }
        else { double w = Math.Max(3.0, 30 * f); xa = -w; xb = w; }
        // ★[JACK 1201] 그리는 폭 = 매개변수(관 중심에서 왼쪽 · 오른쪽) — 터파기가 더 넓으면 터파기까지
        if (r.ViewLeft > 0) xa = Math.Min(xa, -r.ViewLeft);
        if (r.ViewRight > 0) xb = Math.Max(xb, r.ViewRight);
        xa = Math.Max(xa, r.DomainX0);
        xb = Math.Min(xb, r.DomainX1);
        if (xb - xa < 1e-3) { xa = -3; xb = 3; }
        // 그림 범위에 걸친 현황 시설은 통째로 보이게 범위를 넓힌다(석축 뒤 지반선이 잘리지 않게)
        foreach (var q in r.Features)
        {
            double e0 = q.Poly.Min(p => p.X), e1 = q.Poly.Max(p => p.X);
            if (e1 <= xa || e0 >= xb) continue;
            xa = Math.Max(r.DomainX0, Math.Min(xa, e0 - 0.6));
            xb = Math.Min(r.DomainX1, Math.Max(xb, e1 + 0.6));
        }

        double zmin = double.MaxValue, zmax = double.MinValue;
        Pl? gpl = null;
        if (ground != null && ground.Pts.Count >= 2)
        {
            gpl = Pl.From(ground.Pts.Select(p => (p.X, p.Y))).Clip(xa, xb);
            d.Poly(Lay.Ground, gpl.Points().Select(p => new P2(p.X, p.Y)));
            zmin = gpl.MinY(); zmax = gpl.MaxY();
        }
        foreach (var c in r.Circles) { zmin = Math.Min(zmin, c.Z - c.R); zmax = Math.Max(zmax, c.Z + c.R); }
        // 현황 시설: 그림 범위 안에 든 것만(걸림 · 근접은 늘 범위 안)
        var feats = r.Features.Where(q => q.Poly.Max(p => p.X) > xa && q.Poly.Min(p => p.X) < xb).ToList();
        foreach (var q in feats) foreach (var p in q.Poly) { zmin = Math.Min(zmin, p.Y); zmax = Math.Max(zmax, p.Y); }
        foreach (var l in r.Lines) if (l.Key is "TRENCH" or "SHORE") foreach (var p in l.Pts) { zmin = Math.Min(zmin, p.Y); zmax = Math.Max(zmax, p.Y); }
        if (zmin == double.MaxValue) { zmin = 0; zmax = 1; }
        zmin -= 0.5; zmax += 0.5;
        double gmax = gpl?.MaxY() ?? r.GroundCl;

        // ---- 채움(보호공은 되메우기 위에 덮이게 맨 뒤에)
        // 횡단(유형)이 층을 정한 단면은 층마다 제 재료 무늬로(걸친 측점은 좌우 무늬가 다르다) — 묶음 채움(깨기 · 보조기층)은 겹치므로 뺀다
        bool byLayer = r.Fills.Any(q => q.Key.StartsWith("LAY."));
        foreach (var fill in r.Fills.OrderBy(q => q.Key == Q.Encase ? 1 : 0))
        {
            string pat = fill.Key.StartsWith("LAY.") ? "T:" + TrenchSketch.LayerTex(fill.Key[4..]) : fill.Key switch
            {
                Q.PavAsp or Q.PavCon or Q.PavBlk => byLayer ? "" : "SOLID",
                Q.Subbase => byLayer ? "" : "GRAVEL",
                Q.Bed or Q.Zone => "SAND",
                Q.Encase => "CONC",
                _ => "",
            };
            if (pat == "") continue;
            string layer = pat is "SOLID" or "T:ASP1" or "T:ASP2" or "T:BLOCK" or "T:CONC" ? Lay.Pave : Lay.Hatch;
            foreach (var poly in fill.Polys)
            {
                var it = d.Fill(layer, poly, pat);
                if (fill.Key is Q.Zone or Q.Encase or Q.Bed)
                    foreach (var c in r.Circles) if (c.Key == "PIPE") it.Holes.Add((c.X, c.Z, c.R));
            }
        }
        // 층 경계선(되메우기 조각 테두리)
        foreach (var fill in r.Fills)
        {
            if (fill.Key.StartsWith("LAY.")) { foreach (var poly in fill.Polys) d.Poly(Lay.Pave, poly, true); continue; }
            if (fill.Key is not (Q.Zone or Q.Bed or Q.Upper or Q.Subbase) || (byLayer && fill.Key == Q.Subbase)) continue;
            foreach (var poly in fill.Polys) d.Poly(Lay.Hatch, poly, true);
        }

        // ---- 선
        foreach (var l in r.Lines)
        {
            switch (l.Key)
            {
                case "TRENCH": d.Poly(Lay.Trench, l.Pts); break;
                case "SHORE": case "SHORE2": case "STRUT": d.Poly(Lay.Shore, l.Pts); break;
                case "WATER":
                    d.Poly(Lay.Water, l.Pts);
                    {
                        // 수위 기호(샘플의 블록 꼴): 뒤집은 세모 + 아래로 짧아지는 줄 — 글은 장의 첫 칸에만
                        double wx = l.Pts[0].X + 8 * f, wz = l.Pts[0].Y;
                        d.Poly(Lay.Water, new[] { new P2(wx - 0.9 * f, wz + 1.5 * f), new P2(wx + 0.9 * f, wz + 1.5 * f), new P2(wx, wz) }, true);
                        for (int q = 0; q < 3; q++) d.Line(Lay.Water, wx - (1.6 - 0.55 * q) * f, wz - (0.6 + 0.6 * q) * f, wx + (1.6 - 0.55 * q) * f, wz - (0.6 + 0.6 * q) * f);
                        if (legend) d.Text(Lay.Text, l.Pts[0].X, wz - 5.5 * f, 2.5 * f, "지하수위추정선");
                    }
                    break;
                case "DEPTH":
                    d.Poly(Lay.Depth, l.Pts);
                    d.Text(Lay.Depth, l.Pts[0].X, l.Pts[0].Y + 0.8 * f, 2.0 * f, $"{depthLimit:0.#}m 구분선");
                    break;
                case "STRATA1":
                case "STRATA2":
                case "LAYER":
                    d.Poly(Lay.Strata, l.Pts);
                    d.Text(Lay.Strata, l.Pts[^1].X + 1 * f, l.Pts[^1].Y - 1 * f, 2.0 * f, l.Label.Length > 0 ? l.Label : l.Key == "STRATA2" ? "연암" : "풍화암");   // 오른쪽 끝(왼쪽은 H 치수 자리)
                    break;
            }
        }
        foreach (var c in r.Circles) d.Circle(c.Key == "CASING" ? Lay.Shore : Lay.Pipe, c.X, c.Z, c.R);

        // ---- 현황 시설(표준 모양) + 이름표 — 걸림 = 빨강 · 근접 = 노랑 · 존치 = 회색
        //   이름표는 시설 위로 지시선을 올려 적고, 이웃한 이름표는 높이를 달리해 안 겹치게 한다
        for (int i = 0; i < feats.Count; i++)
        {
            var q = feats[i];
            string lay = q.State == FeatureState.Hit ? Lay.ExistHit : q.State == FeatureState.Near ? Lay.ExistNear : Lay.Exist;
            d.Poly(lay, q.Poly, true);
            if (q.State == FeatureState.Hit) d.Fill(lay, q.Poly, "SOLID");
            double ftop = q.Poly.Max(p => p.Y), cx = 0.5 * (q.Poly.Min(p => p.X) + q.Poly.Max(p => p.X));
            double ly = Math.Max(ftop, zmax - 0.5) + (3 + 4 * (i % 3)) * f;
            d.Line(lay, cx, ftop + 0.5 * f, cx, ly);
            d.Text(lay, cx, ly + 0.8 * f, 2.0 * f, q.Label, 1);
        }

        // ---- 중심 폴대(샘플 꼴): 관 중심에 세운 빨간 선 · 1 m 마다 왼쪽 눈금 · 표고 글은 맨 위 · 맨 아래에만
        double gcl = gpl?.At(0) ?? r.GroundCl;
        bool hasTrench = !double.IsNaN(r.XLeft) && !double.IsNaN(r.XRight) && r.Method != MethodKind.Jacking;
        double low = Math.Min(zmin + 0.5, hasTrench ? r.Bottom : zmin + 0.5);
        double pB = Math.Floor(low - 1 + 1e-9), pT = Math.Max(pB + 4, Math.Ceiling(gmax + 0.5 - 1e-9));
        d.Line(Lay.Pole, 0, pB, 0, pT);
        for (double z = pB; z <= pT + 1e-9; z += 1) d.Line(Lay.Pole, -4 * f, z, 0, z);
        d.Text(Lay.PoleText, -5.5 * f, pT - 1.2 * f, 2.5 * f, pT.ToString("0.0", CultureInfo.InvariantCulture), 2);
        d.Text(Lay.PoleText, -5.5 * f, pB - 1.2 * f, 2.5 * f, pB.ToString("0.0", CultureInfo.InvariantCulture), 2);

        // ---- 치수: 위 = 터파기 폭 «B=» · 왼쪽 = 터파기 깊이 «H=»(흰 선 · 양 끝 점)
        void Dot(double x, double y) => d.Circle(Lay.DimLine, x, y, 0.4 * f);
        double dimY = Math.Max(gmax + 19 * f, pT + 6 * f);
        double topY = dimY + 4 * f;
        if (hasTrench)
        {
            d.Line(Lay.DimLine, r.XLeft, dimY - 4 * f, r.XLeft, dimY);
            d.Line(Lay.DimLine, r.XRight, dimY - 4 * f, r.XRight, dimY);
            d.Line(Lay.DimLine, r.XLeft, dimY, r.XRight, dimY);
            Dot(r.XLeft, dimY); Dot(r.XRight, dimY);
            d.Text(Lay.Text, 0.5 * (r.XLeft + r.XRight), dimY + 1.2 * f, 2.5 * f, "B=" + F2(r.XRight - r.XLeft) + "m", 1);
            double hx = r.XLeft - 16 * f;
            d.Line(Lay.DimLine, hx, gcl, hx + 6 * f, gcl);
            d.Line(Lay.DimLine, hx, r.Bottom, hx + 6 * f, r.Bottom);
            d.Line(Lay.DimLine, hx, r.Bottom, hx, gcl);
            Dot(hx, gcl); Dot(hx, r.Bottom);
            var ht = d.Text(Lay.Text, hx - 1.2 * f, 0.5 * (gcl + r.Bottom), 2.5 * f, "H=" + F2(gcl - r.Bottom) + "m", 1);
            ht.Rot = 90;
            // 경사 터파기는 바닥폭이 윗폭과 다르다 → 바닥 아래에 따로 적는다
            if (r.L(Q.BotWidth) > 0 && Math.Abs(r.L(Q.BotWidth) - (r.XRight - r.XLeft)) > 0.01)
                d.Text(Lay.Text, 6 * f + DrawList.TextWidth("b=0.00m", 2.2 * f) * 0.5, r.Bottom - 4 * f, 2.2 * f, "b=" + F2(r.L(Q.BotWidth)) + "m", 1);
        }

        // ---- 포장 층 이름표(샘플 «표 층(T=50)») — 층 구성이 바뀌는 칸 · 장의 첫 칸에만. 터파기 오른쪽 위에 위 층부터 아래로 적는다
        if (legend && hasTrench && r.Layers.Count > 0)
        {
            var ls = r.Layers.GroupBy(q => q.Name).Select(g => g.First()).OrderBy(q => q.Top).ToList();
            double lx = r.XRight + 6 * f, ly0 = gmax + 6 * f, tx0 = lx + 3 * f;
            double mid = gcl - 0.5 * ls.Sum(q => q.Thk);
            d.Line(Lay.Leader, r.XRight - 4 * f, mid, lx, ly0);
            d.Circle(Lay.Leader, r.XRight - 4 * f, mid, 0.35 * f);
            d.Line(Lay.Leader, lx, ly0, lx, ly0 + 3.75 * f * (ls.Count - 1) + 1.0 * f);
            for (int i = 0; i < ls.Count; i++)
            {
                double y = ly0 + 3.75 * f * (ls.Count - 1 - i) + 1.0 * f;
                d.Line(Lay.Leader, lx, y, tx0 - 0.6 * f, y);
                d.Text(Lay.PoleText, tx0, y - 1.0 * f, 2.5 * f, $"{ls[i].Name}(T={ls[i].Thk * 1000:0})");
            }
            topY = Math.Max(topY, ly0 + 3.75 * f * ls.Count + 2 * f);
        }

        // ---- 알림(단면이 안 맞는 곳)
        double wy = Math.Max(topY, zmax) + (feats.Count > 0 ? 16 : 4) * f;
        foreach (string msg in r.Messages)
        {
            d.Text(Lay.Warn, xa, wy, 2.5 * f, "※ " + msg);
            wy += 4 * f;
        }

        // ---- 토적표(미리보기 창은 표 없이 단면만 크게 — 그때는 측점 · 높이를 왼쪽에 적는다)
        if (table)
        {
            if (layout != null) Table(d, layout, r, xb + 10 * f, gcl, f);
            else SampleTable(d, r, tableKeys, depthLimit, xb + 10 * f, gcl, f);
        }
        else
        {
            double tx = xa - 2 * f, ty = Math.Min(pB, zmin) - 5 * f;
            d.Text(Lay.Text, tx, ty, 3.0 * f, "NO. " + r.Label + "   " + MethodSpan.NameOf(r.Method));
            d.Text(Lay.Text, tx, ty - 4.5 * f, 2.5 * f, "GH " + F2(r.GroundCl) + "   IL " + F2(r.Invert) + (r.Len.ContainsKey(Q.Cover) ? "   토피 " + F2(r.L(Q.Cover)) : ""));
        }

        // ---- 칸 크기에 맞춰 옮김
        var (bx0, by0, bx1, by1) = d.Bounds();
        double m = 4 * f;
        var cell = new XsecCell { W = bx1 - bx0 + 2 * m, H = by1 - by0 + 2 * m, Ax = -bx0 + m, Ay = gcl - by0 + m };
        cell.Draw.Add(d, -bx0 + m, -by0 + m);
        return cell;
    }

    /// <summary>포장 층 구성의 지문(이름 · 두께) — 앞 칸과 다르면 층 이름표를 다시 적는다.</summary>
    private static string LayerSig(SectionResult r)
        => string.Join("|", r.Layers.GroupBy(q => q.Name).Select(g => g.First()).OrderBy(q => q.Top).Select(q => $"{q.Name}:{q.Thk:0.###}"));

    /// <summary>샘플 표가 이미 담는 항목 — 이 밖의 값(보호공 · 추진 · 흙막이 · 부대공 · 포장 파취 넓이)은 표 아래에 줄을 더해 적는다.</summary>
    private static bool InSample(string k) => k.StartsWith("EXC.") || k is Q.Upper or Q.Zone or Q.Bed or Q.Subbase or Q.CutAsp or Q.CutCon or Q.CutBlk;

    /// <summary>
    /// 샘플 꼴 토적표(참고 과업 A 의 표 블록에서 잰 값 · 종이 mm): 70 × 44 · 줄 4.4 · 글 2.2.
    ///   왼쪽 = 지반고 · 관저고 · 계획고 · 터파기(육상) 토사 · 풍화암 · 연암 · 터파기(수중) 토사 · 풍화암 · 연암
    ///   오른쪽 = 되메우기 관상부 · 관주위 · 파취 및 복구 A.S.P · CON'C · 덧씌우기 · 보도블럭 · 모래부설 · 보조기층 · 동상방지층
    /// 넓이는 0 이어도 «0.00» · 폭(m)은 없으면 빈칸(샘플 그대로). 보통암 · 경암은 연암 줄에 합친다.
    /// 이 노선에 값이 있는 그 밖의 항목은 표 아래에 두 칸씩 줄을 더한다.
    /// </summary>
    public static void SampleTable(DrawList d, SectionResult r, IReadOnlyList<string> tableKeys, double depthLimit, double x0, double top, double f)
    {
        const double RH = 4.4, TH = 2.2;
        var extra = tableKeys.Where(k => !InSample(k)).ToList();
        int more = (extra.Count + 1) / 2;
        double hgt = 44 + more * RH;
        double X(double mm) => x0 + mm * f;
        double Y(double mm) => top - mm * f;
        void HL(double a, double b, double y) => d.Line(Lay.TableLine, X(a), Y(y), X(b), Y(y));
        void VL(double x, double a, double b) => d.Line(Lay.TableLine, X(x), Y(a), X(x), Y(b));
        // 글: 칸 [a, b] 의 가운데 · 줄 번호 row(0 = 제목 줄) 의 가운데(rows 줄에 걸치면 그 가운데)
        void Name(double a, double b, double row, string t) => d.Text(Lay.TableText, X(0.5 * (a + b)), Y(row * RH + 0.5 * RH + 0.5 * TH), TH * f, t, 1);
        void Val(double right, int row, string v, string unit)
        {
            if (v.Length > 0) d.Text(Lay.TableText, X(right - 4.6), Y(row * RH + 0.5 * RH + 0.5 * TH), TH * f, v, 2);
            d.Text(Lay.TableText, X(right - 4.0), Y(row * RH + 0.5 * RH + 0.5 * TH), TH * f, unit);
        }
        string Ar(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        string Ln(double v) => v > 0.004 ? v.ToString("0.00", CultureInfo.InvariantCulture) : "";

        d.Rect(Lay.Table, X(0), Y(hgt), X(70), Y(0));
        HL(0, 70, 4.4); HL(0, 35, 8.8); HL(46, 70, 8.8); HL(0, 70, 13.2); HL(0, 35, 17.6); HL(46, 70, 17.6);
        HL(11, 35, 22); HL(46, 70, 22); HL(11, 35, 26.4); HL(46, 70, 26.4); HL(0, 70, 30.8); HL(11, 70, 35.2); HL(11, 70, 39.6);
        VL(22, 4.4, 44); VL(35, 4.4, 44); VL(57, 4.4, 44); VL(46, 4.4, 30.8); VL(11, 17.6, 44);

        // 제목 줄: 측점(왼쪽) · 공법(오른쪽)
        d.Text(Lay.TableText, X(4.4), Y(0.5 * RH + 0.5 * TH), TH * f, "측 점 : No.   " + r.Label);
        d.Text(Lay.TableText, X(68.5), Y(0.5 * RH + 0.5 * TH), TH * f, MethodSpan.NameOf(r.Method), 2);

        Name(0, 22, 1, "지   반   고"); Val(35, 1, Ar(r.GroundCl), "m");
        Name(0, 22, 2, "관   저   고"); Val(35, 2, Ar(r.Invert), "m");
        Name(0, 22, 3, "계   획   고"); Val(35, 3, "", "m");
        string[] rock = { "토사", "풍화암", "연암" };
        for (int w = 0; w < 2; w++)
        {
            int r0 = 4 + 3 * w;
            Name(0, 11, r0 + 0.5, "터 파 기");
            Name(0, 11, r0 + 1.5, w == 0 ? "(육상)" : "(수중)");
            for (int k = 0; k < 3; k++)
            {
                double v = 0;
                for (int q = k; q < (k == 2 ? Q.RockCount : k + 1); q++) v += TableItems.Number(r, TableItems.Rw(q, w == 1));
                Name(11, 22, r0 + k, rock[k]); Val(35, r0 + k, Ar(v), "㎡");
            }
        }
        Name(35, 46, 1.5, "되메우기");
        Name(46, 57, 1, "관상부"); Val(70, 1, Ar(r.A(Q.Upper)), "㎡");
        Name(46, 57, 2, "관주위"); Val(70, 2, Ar(r.A(Q.Zone)), "㎡");
        Name(35, 46, 3.5, "파 취"); Name(35, 46, 4.5, "및"); Name(35, 46, 5.5, "복 구");
        Name(46, 57, 3, "A.S.P"); Val(70, 3, Ln(r.L(Q.CutAsp)), "m");
        Name(46, 57, 4, "CON'C"); Val(70, 4, Ln(r.L(Q.CutCon)), "m");
        Name(46, 57, 5, "덧씌우기"); Val(70, 5, "", "m");
        Name(46, 57, 6, "보도블럭"); Val(70, 6, Ln(r.L(Q.CutBlk)), "m");
        Name(35, 57, 7, "모  래  부  설"); Val(70, 7, Ar(r.A(Q.Bed)), "㎡");
        Name(35, 57, 8, "보  조  기  층"); Val(70, 8, Ar(r.A(Q.Subbase)), "㎡");
        double frost = 0;
        foreach (var fl in r.Fills)
            if (fl.Key.StartsWith("LAY.") && TrenchSketch.LayerTex(fl.Key[4..]) == "FROST")
                foreach (var poly in fl.Polys)
                {
                    double a2 = 0;
                    for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var q = poly[(i + 1) % poly.Count]; a2 += p.X * q.Y - q.X * p.Y; }
                    frost += Math.Abs(a2) * 0.5;
                }
        Name(35, 57, 9, "동 상 방 지 층"); Val(70, 9, Ar(frost), "㎡");

        // 그 밖의 항목(이 노선에 값이 있는 것): 두 칸씩
        var names = TableItems.All(depthLimit).ToDictionary(i => i.Key);
        for (int i = 0; i < extra.Count; i++)
        {
            int row = 10 + i / 2;
            double a = i % 2 == 0 ? 0 : 35;
            string unit = names.TryGetValue(extra[i], out var it) ? it.Unit : "";
            string nm = (it?.Name ?? Q.NameOf(extra[i], depthLimit)).Replace("흙막이 높이", "흙막이").Replace(" 포장 파취", " 파취");
            double v = TableItems.Number(r, extra[i]);
            Name(a, a + 22, row, nm);
            Val(a + 35, row, unit == "㎡" ? Ar(v) : Ln(v), unit);
        }
        for (int k = 0; k < more; k++)
        {
            HL(0, 70, 44 + k * RH);
            VL(22, 44 + k * RH, 44 + (k + 1) * RH); VL(35, 44 + k * RH, 44 + (k + 1) * RH); VL(57, 44 + k * RH, 44 + (k + 1) * RH);
        }
    }

    /// <summary>
    /// 토적표 한 개 — 왼쪽 위 = (x0, top). 글 칸은 왼쪽 맞춤 · 값 칸은 오른쪽 맞춤.
    /// 모양(열 · 줄 · 칸)은 <see cref="TableDef"/> 그대로(사용자가 잡은 것 또는 저절로 만든 것).
    /// </summary>
    public static void Table(DrawList d, TableDef t, SectionResult r, double x0, double top, double f)
    {
        t = t.Clone(); t.Fix();
        int n = t.Rows.Count;
        if (n == 0) return;
        double rh = t.RowH * f, w = t.ColW.Sum() * f;
        double th = Math.Min(2.3, t.RowH * 0.5) * f;
        d.Rect(Lay.Table, x0, top - n * rh, x0 + w, top);
        double x = x0;
        for (int c = 0; c < t.Cols - 1; c++) { x += t.ColW[c] * f; d.Line(Lay.Table, x, top - n * rh, x, top); }
        for (int i = 1; i < n; i++) d.Line(Lay.Table, x0, top - i * rh, x0 + w, top - i * rh);
        for (int i = 0; i < n; i++)
        {
            double y = top - (i + 1) * rh + (rh - th) * 0.5, cx = x0;
            for (int c = 0; c < t.Cols; c++)
            {
                var cell = t.Rows[i][c];
                double cw = t.ColW[c] * f;
                if (cell.Key.Length > 0) d.Text(Lay.Text, cx + cw - 1.2 * f, y, th, TableItems.Value(r, cell.Key), 2);
                else if (cell.Text.Length > 0) d.Text(Lay.Text, cx + 1.5 * f, y, th, cell.Text);
                cx += cw;
            }
        }
    }

    /// <summary>
    /// 횡단도 여러 장. A1(841 × 594 mm) 그림 자리에 칸을 격자로 놓는다 — 샘플처럼 아래 → 위 · 왼 → 오 차례,
    /// 모든 칸을 관 중심(가로) · 중심 지반고(세로)로 줄 맞춘다(칸 크기 = 가장 큰 단면 기준).
    /// </summary>
    public static SheetSet Sheets(IReadOnlyList<SectionResult> secs, IReadOnlyList<string> tableKeys, double depthLimit, double scale, string title, TableDef? layout = null)
    {
        double f = scale / 1000.0;
        var set = new SheetSet { SheetW = SheetGeom.PaperW * f, SheetH = SheetGeom.PaperH * f, Scale = scale };
        // 칸 크기는 이름표가 다 붙은 꼴로 잰다(실제로는 일부 칸에만 붙는다 — 더 작아질 뿐)
        var cells = secs.Select(s => Cell(s, tableKeys, depthLimit, scale, true, layout)).ToList();
        set.Cells = cells.Count;
        if (cells.Count == 0) return set;
        double gap = 6 * f;
        double left = SheetGeom.DrawL * f, bottom = SheetGeom.DrawB * f;
        double uw = SheetGeom.ContentW * f, uh = SheetGeom.ContentH * f;
        double mL = cells.Max(c => c.Ax), mR = cells.Max(c => c.W - c.Ax), mD = cells.Max(c => c.Ay), mU = cells.Max(c => c.H - c.Ay);
        double cw = mL + mR + gap, ch = mD + mU + gap;
        if (cw > uw + 1e-9 || ch > uh + 1e-9) set.Notes.Add($"단면이 용지보다 큼 → 축척 1:{scale:0} 을 키울 것");
        int cols = Math.Max(1, (int)Math.Floor((uw + 1e-9) / cw)), rows = Math.Max(1, (int)Math.Floor((uh + 1e-9) / ch));
        double px = Math.Max(cw, uw / cols), py = Math.Max(ch, uh / rows);       // 남는 자리는 칸 사이에 고르게
        int per = cols * rows;
        set.Sheets = (cells.Count + per - 1) / per;
        set.PerSheet = per;
        for (int k = 0; k < set.Sheets; k++)
        {
            double ox = SheetGeom.OriginX(k, f);
            set.Origins.Add((ox, 0));
            SheetGeom.Decorate(set.Draw, ox, 0, f, $"{title} 횡단면도", $"S = 1:{scale:0}", k, set.Sheets);
        }
        for (int i = 0; i < cells.Count; i++)
        {
            int sh = i / per, n = i % per, col = n / rows, row = n % rows;
            // 층 이름표 · 수위 글: 장의 첫 칸과 층 구성이 앞 칸과 달라진 칸에만
            bool legend = n == 0 || LayerSig(secs[i]) != LayerSig(secs[i - 1]);
            var c = legend ? cells[i] : Cell(secs[i], tableKeys, depthLimit, scale, true, layout, false);
            double ax = SheetGeom.OriginX(sh, f) + left + col * px + 0.5 * (px - (mL + mR)) + mL;
            double ay = bottom + row * py + 0.5 * (py - (mD + mU)) + mD;
            set.Draw.Add(c.Draw, ax - c.Ax, ay - c.Ay);
        }
        return set;
    }
}
