using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Fitting;

/// <summary>굽은 점 하나의 판정 결과.</summary>
public enum BendStatus
{
    /// <summary>곡관 없음 — 편각이 작아 이음 한 곳에서 꺾는다(강관은 사실상 직선).</summary>
    None = 0,
    /// <summary>정상 — 프로그램이 고른 규격 곡관 하나로 모든 접합부가 허용각 안.</summary>
    Ok = 1,
    /// <summary>수동 지정 — 설계자가 고른 곡관이 접합부 검토를 통과.</summary>
    Manual = 2,
    /// <summary>미해결(⚠) — 곡관 하나로 안 됨 · 확정 수량에서 뺀다.</summary>
    Unresolved = 3,
    /// <summary>제작 곡관 — 설계자가 지정 · 제작 검토 대상(확정 수량과 따로).</summary>
    Fabricate = 4,
    /// <summary>자료 없음 — 그 관종 · 관경의 제품 또는 이음 자료가 없어 판정하지 않는다.</summary>
    NoData = 5,
}

/// <summary>곡관 하나를 굽은 점에 놓은 결과(실제 다리 길이로).</summary>
public sealed class BendFit
{
    public BendProduct Product { get; init; } = null!;
    /// <summary>잔여 편각 r = 편각 − 곡관 각(도) — 설명용. 접합부 판정은 <see cref="Joint"/> 로 한다.</summary>
    public double Residual { get; init; }
    /// <summary>접합부마다의 상대 편각(도 · 앞 · 뒤). 곡관 양쪽 이음에 나눠 걸린다.</summary>
    public double[] Joint { get; init; } = Array.Empty<double>();
    /// <summary>굽은 점에서 앞 접합부까지 · 뒤 접합부까지 직선을 쓰는 길이(m).</summary>
    public double UsePrev { get; init; }
    public double UseNext { get; init; }
    /// <summary>곡관의 꺾인 점 — 굽은 점을 원점 · 앞 직선의 진행 방향을 +x · 꺾이는 쪽을 +y 로 둔 자리(m).</summary>
    public P2 Vertex { get; init; }
    public bool Fits { get; init; }
    public string Why { get; init; } = "";
}

/// <summary>곡관 + 단관 + 곡관으로 나눈 결과.</summary>
public sealed class SplitFit
{
    public BendProduct First { get; init; } = null!;
    public BendProduct Second { get; init; } = null!;
    public double Residual { get; init; }
    /// <summary>접합부 넷(첫 곡관 앞 · 뒤 · 둘째 곡관 앞 · 뒤)의 상대 편각(도).</summary>
    public double[] Joint { get; init; } = Array.Empty<double>();
    /// <summary>단관의 길이(m) — 두 곡관의 접속 끝 사이(Lface). 실제 절단 길이는 이음의 삽입 깊이만큼 다르다(제품 자료를 넣기 전에는 같은 값으로 본다).</summary>
    public double Spool { get; init; }
    /// <summary>두 곡관의 꺾인 점 사이 거리(m) — 평면 중심선에서의 길이(Lgeom).</summary>
    public double Lgeom { get; init; }
    public double UsePrev { get; init; }
    public double UseNext { get; init; }
    public P2 V1 { get; init; }
    public P2 V2 { get; init; }
    public bool Fits { get; init; }
    public string Why { get; init; } = "";
    public string Name => $"{First.Name} + 단관 {Spool:0.##} m + {Second.Name}";
}

/// <summary>굽은 점 하나의 물음.</summary>
public sealed class BendCase
{
    /// <summary>편각 Δ(도 · 왼쪽 +). 앞 직선의 진행 방향에서 뒤 직선의 진행 방향으로 돈 각.</summary>
    public double Deg { get; init; }
    public string Material { get; init; } = "DCIP";
    public int Dn { get; init; } = 300;
    public JointKind Joint { get; init; } = JointKind.KpMechanical;
    /// <summary>굽은 점 앞 · 뒤로 쓸 수 있는 직선 길이(m) — 이웃 굽은 점과 겹치지 않게 부르는 쪽이 준다.</summary>
    public double AvailPrev { get; init; } = double.PositiveInfinity;
    public double AvailNext { get; init; } = double.PositiveInfinity;
    /// <summary>설계자가 손으로 고른 곡관 각(도) — 없으면 프로그램이 고른다.</summary>
    public double? ManualDeg { get; init; }
    /// <summary>설계자가 이 점을 제작 곡관으로 지정.</summary>
    public bool Fabricate { get; init; }
    /// <summary>나눌 때 단관 길이(m) · 0 = 관경별 기본값.</summary>
    public double Spool { get; init; }
    /// <summary>나누는 짝에 90° 곡관을 넣을까 — 기본은 안 넣는다(90° 는 손으로 고를 때만 — JACK 1130).</summary>
    public bool Allow90InSplit { get; init; }
}

/// <summary>굽은 점 하나의 판정.</summary>
public sealed class BendVerdict
{
    public BendStatus Status { get; init; }
    /// <summary>쓰기로 한 곡관(정상 · 수동) — 미해결이면 가장 가까운 후보(참고).</summary>
    public BendFit? Chosen { get; init; }
    /// <summary>나누기 후보(통과한 것 먼저).</summary>
    public List<SplitFit> Splits { get; init; } = new();
    /// <summary>이음 한 곳의 허용 굴곡각(도).</summary>
    public double JointLimit { get; init; }
    /// <summary>한 줄 설명(라벨 · 목록에 쓴다).</summary>
    public string Text { get; init; } = "";
    /// <summary>확정 수량에 넣는가(정상 · 수동만).</summary>
    public bool Confirmed => Status is BendStatus.Ok or BendStatus.Manual;
}

/// <summary>
/// 굽은 점의 곡관 판정 엔진(자문 회신 1130을 반영 — JACK 1130 «곡관 실제 치수를 넣은 접합부별 판정 포함»).
///
/// 생각의 틀: 직관 ─(이음)─ 곡관 ─(이음)─ 직관. 곡관은 다리 둘이 «명목 각 β»로 꺾인 굳은 물건이다.
/// 노선의 편각 Δ 와 β 의 차이(잔여 편각 r)는 곡관 양쪽의 이음 둘에 나눠 걸린다 — 한 이음의 각이 아니다.
/// 그래서 «r ≤ 허용각»이 아니라 <b>접합부마다의 상대 편각 ≤ 그 이음의 허용 굴곡각</b>으로 판정한다(여기서는 r 을 두 이음에 똑같이 나눈다).
/// 다리 길이로 접합부의 자리를 풀어, 굽은 점 앞 · 뒤 직선을 얼마나 쓰는지도 함께 본다.
///
/// 나누기 = 곡관 ─ 단관 ─ 곡관: 이음이 넷이고 r 을 넷에 나눈다. 단관 길이는 «접속 끝 사이(Lface)»로 받고, 꺾인 점 사이 거리(Lgeom)는 셈의 결과다.
/// 용접 강관은 이음에서 각을 흡수하지 않는다(허용각 0) — 편각이 규격 각과 맞아야 정상이고, 아니면 미해결(나누기 · 보정 · 손으로 제작 곡관).
/// </summary>
public static class BendJudge
{
    /// <summary>같은 각으로 볼 차이(도) — 셈 끝자리.</summary>
    public const double AngleEps = 0.05;
    /// <summary>이보다 0° · 180° 에 가까운 편각은 풀지 않는다(직선 · 되돌아가는 꼴).</summary>
    public const double MinSolveDeg = 0.5;

    private static (double X, double Y) Rot(double deg) => (Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180));

    /// <summary>
    /// 사슬(길이 · 그 조각의 방향 각)을 굽은 점의 두 직선 사이에 끼운다 — 앞 접합부는 앞 직선 위(굽은 점에서 s1 앞), 끝 접합부는 뒤 직선 위(s2 뒤).
    /// 조각 벡터의 합 = s1·u + s2·v 를 푼다(u = 앞 방향 · v = 편각 A 만큼 돈 방향).
    /// </summary>
    private static bool Solve(double a, IReadOnlyList<(double Len, double Dir)> chain, out double s1, out double s2)
    {
        s1 = s2 = 0;
        double sinA = Math.Sin(a * Math.PI / 180);
        if (Math.Abs(sinA) < 1e-6) return false;
        double px = 0, py = 0;
        foreach (var (len, dir) in chain) { var (cx, cy) = Rot(dir); px += len * cx; py += len * cy; }
        s2 = py / sinA;
        s1 = px - s2 * Math.Cos(a * Math.PI / 180);
        return true;
    }

    /// <summary>곡관 하나를 놓는다 — 잔여 편각을 앞 · 뒤 이음에 똑같이 나눈다.</summary>
    public static BendFit Single(double absDeg, BendProduct b, double limit, double availPrev, double availNext)
    {
        double r = absDeg - b.Deg, d = r / 2;
        var chain = new[] { (b.LegA, d), (b.LegB, d + b.Deg) };
        if (absDeg < MinSolveDeg || absDeg > 180 - MinSolveDeg || !Solve(absDeg, chain, out double s1, out double s2))
            return new BendFit { Product = b, Residual = r, Joint = new[] { d, d }, Why = "편각이 0° · 180° 에 가까움" };
        var (cx, cy) = Rot(d);
        var vertex = new P2(-s1 + b.LegA * cx, b.LegA * cy);
        string why = "";
        if (Math.Abs(d) > limit + AngleEps) why = limit <= 0 ? $"각 차이 {Math.Abs(r):0.0}°(용접 — 흡수 안 함)" : $"이음 {Math.Abs(d):0.0}° > 허용 {limit:0.#}°";
        else if (s1 <= 0 || s2 <= 0) why = "곡관이 굽은 점을 넘어감";
        else if (s1 > availPrev + 1e-9) why = $"앞 직선 부족(필요 {s1:0.00} · 가용 {availPrev:0.00} m)";
        else if (s2 > availNext + 1e-9) why = $"뒤 직선 부족(필요 {s2:0.00} · 가용 {availNext:0.00} m)";
        return new BendFit { Product = b, Residual = r, Joint = new[] { d, d }, UsePrev = s1, UseNext = s2, Vertex = vertex, Fits = why.Length == 0, Why = why };
    }

    /// <summary>곡관 + 단관 + 곡관 — 잔여 편각을 이음 넷에 똑같이 나눈다.</summary>
    public static SplitFit Split(double absDeg, BendProduct b1, BendProduct b2, double spool, double spoolMin, double limit, double availPrev, double availNext)
    {
        double r = absDeg - b1.Deg - b2.Deg, d = r / 4;
        double t1 = d, t2 = t1 + b1.Deg, t3 = t2 + d, t4 = t3 + d, t5 = t4 + b2.Deg;
        var chain = new[] { (b1.LegA, t1), (b1.LegB, t2), (spool, t3), (b2.LegA, t4), (b2.LegB, t5) };
        var joint = new[] { d, d, d, d };
        if (absDeg < MinSolveDeg || absDeg > 180 - MinSolveDeg || !Solve(absDeg, chain, out double s1, out double s2))
            return new SplitFit { First = b1, Second = b2, Residual = r, Joint = joint, Spool = spool, Why = "편각이 0° · 180° 에 가까움" };
        var (c1x, c1y) = Rot(t1); var (c2x, c2y) = Rot(t2); var (c3x, c3y) = Rot(t3); var (c4x, c4y) = Rot(t4);
        var v1 = new P2(-s1 + b1.LegA * c1x, b1.LegA * c1y);
        var v2 = new P2(v1.X + b1.LegB * c2x + spool * c3x + b2.LegA * c4x, v1.Y + b1.LegB * c2y + spool * c3y + b2.LegA * c4y);
        double lgeom = Math.Sqrt(Math.Pow(v2.X - v1.X, 2) + Math.Pow(v2.Y - v1.Y, 2));
        string why = "";
        if (Math.Abs(d) > limit + AngleEps) why = limit <= 0 ? $"각 차이 {Math.Abs(r):0.0}°(용접 — 흡수 안 함)" : $"이음 {Math.Abs(d):0.0}° > 허용 {limit:0.#}°";
        else if (spool < spoolMin - 1e-9) why = $"단관 {spool:0.##} m < 최소 {spoolMin:0.##} m";
        else if (s1 <= 0 || s2 <= 0) why = "곡관이 굽은 점을 넘어감";
        else if (s1 > availPrev + 1e-9) why = $"앞 직선 부족(필요 {s1:0.00} · 가용 {availPrev:0.00} m)";
        else if (s2 > availNext + 1e-9) why = $"뒤 직선 부족(필요 {s2:0.00} · 가용 {availNext:0.00} m)";
        return new SplitFit
        {
            First = b1, Second = b2, Residual = r, Joint = joint, Spool = spool, Lgeom = lgeom, UsePrev = s1, UseNext = s2, V1 = v1, V2 = v2,
            Fits = why.Length == 0, Why = why,
        };
    }

    /// <summary>굽은 점 하나를 판정한다.</summary>
    public static BendVerdict Evaluate(BendCase c)
    {
        double a = Math.Abs(c.Deg);
        double? lim0 = FittingCatalog.MaxDeflection(c.Joint, c.Dn);
        var products = FittingCatalog.Bends(c.Material, c.Dn);
        if (lim0 == null) return new BendVerdict { Status = BendStatus.NoData, Text = $"이음 자료 없음({FittingCatalog.JointName(c.Joint)} D{c.Dn}) → 판정 안 함" };
        if (products.Count == 0) return new BendVerdict { Status = BendStatus.NoData, JointLimit = lim0.Value, Text = $"곡관 제품 자료 없음({c.Material} D{c.Dn}) → 판정 안 함" };
        double lim = lim0.Value;
        string D(double v) => v.ToString("0.0") + "°";

        if (c.Fabricate)
            return new BendVerdict { Status = BendStatus.Fabricate, JointLimit = lim, Text = $"제작 곡관 {D(a)} — 제작 검토", Splits = Splits(c, a, products, lim) };

        if (c.ManualDeg is double md)
        {
            var mp = products.FirstOrDefault(p => Math.Abs(p.Deg - md) < 1e-6);
            if (mp == null) return new BendVerdict { Status = BendStatus.Unresolved, JointLimit = lim, Text = $"손으로 고른 {md:0.##}° 곡관이 이 관종 · 관경에 없음 → 다시 고르기", Splits = Splits(c, a, products, lim) };
            var mf = Single(a, mp, lim, c.AvailPrev, c.AvailNext);
            return new BendVerdict
            {
                Status = mf.Fits ? BendStatus.Manual : BendStatus.Unresolved, Chosen = mf, JointLimit = lim, Splits = mf.Fits ? new() : Splits(c, a, products, lim),
                Text = mf.Fits ? $"{mp.Name}(수동) · Δ {D(a)} · 이음 {D(Math.Abs(mf.Joint[0]))}×2" : $"{mp.Name}(수동) · Δ {D(a)} — {mf.Why}",
            };
        }

        // 편각이 이음 한 곳의 허용각 안 = 곡관 없이 이음에서 꺾는다(용접 강관은 사실상 직선일 때만)
        if (a <= Math.Max(lim, AngleEps) + 1e-9)
            return new BendVerdict { Status = BendStatus.None, JointLimit = lim, Text = lim > 0 ? $"곡관 없음 · 이음 1곳 {D(a)}" : "직선" };

        // 프로그램이 고를 수 있는 곡관을 가까운 차례로 놓아 본다 — 접합부 · 직선 길이가 다 되는 첫 후보
        BendFit? nearest = null;
        foreach (var p in products.Where(p => p.Auto).OrderBy(p => Math.Abs(a - p.Deg)))
        {
            var f = Single(a, p, lim, c.AvailPrev, c.AvailNext);
            nearest ??= f;
            if (!f.Fits) continue;
            string joint = Math.Abs(f.Joint[0]) < AngleEps ? "" : $" · 이음 {D(Math.Abs(f.Joint[0]))}×2";
            return new BendVerdict { Status = BendStatus.Ok, Chosen = f, JointLimit = lim, Text = $"{p.Name} · Δ {D(a)}{joint}" };
        }
        return new BendVerdict
        {
            Status = BendStatus.Unresolved, Chosen = nearest, JointLimit = lim, Splits = Splits(c, a, products, lim),
            Text = nearest == null ? $"Δ {D(a)} — 고를 곡관 없음" : $"미정 · Δ {D(a)}({nearest.Product.Name}: {nearest.Why})",
        };
    }

    /// <summary>나누기 후보 — 두 곡관 각의 합이 편각에 가까운 차례 · 큰 각을 앞에(기본 제안 차례일 뿐 — 뒤집은 것도 후보에 든다).</summary>
    private static List<SplitFit> Splits(BendCase c, double a, List<BendProduct> products, double lim)
    {
        var (spoolDefault, spoolMin) = FittingCatalog.Spool(c.Dn);
        double spool = c.Spool > 0 ? c.Spool : spoolDefault;
        var res = new List<SplitFit>();
        var pool = products.Where(p => p.Auto || (c.Allow90InSplit && p.Deg == 90)).ToList();
        foreach (var p1 in pool)
            foreach (var p2 in pool)
            {
                res.Add(Split(a, p1, p2, spool, spoolMin, lim, c.AvailPrev, c.AvailNext));
            }
        return res
            .OrderBy(s => s.Fits ? 0 : 1)
            .ThenBy(s => Math.Abs(s.Residual))
            .ThenByDescending(s => s.First.Deg)
            .Take(8).ToList();
    }
}
