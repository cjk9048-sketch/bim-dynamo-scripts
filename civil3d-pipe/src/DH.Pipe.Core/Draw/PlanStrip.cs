using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Core.Draw;

/// <summary>직선화 평면의 조각 하나 — 매치라인과 매치라인 사이. 이 조각의 시작 → 끝(현)이 종이에서 가로가 된다.</summary>
/// <param name="StaFrom">시작 측점.</param>
/// <param name="StaTo">끝 측점.</param>
/// <param name="Ax">시작 점(세계 좌표).</param>
/// <param name="Ay">시작 점(세계 좌표).</param>
/// <param name="Bx">끝 점(세계 좌표).</param>
/// <param name="By">끝 점(세계 좌표).</param>
/// <param name="RotRad">종이에서 반시계로 돌릴 각(라디안) — 현이 왼쪽 → 오른쪽이 되게.</param>
/// <param name="ChordM">현 길이(m).</param>
/// <param name="ErrM">폭을 맞춘 뒤에도 남는 어긋남(m): 조각 안 측점의 평면 자리 − 종단 자리의 가장 큰 값.</param>
/// <param name="OffMinM">노선이 현에서 벗어난 거리의 가장 작은 값(m · 진행 방향의 왼쪽 +).</param>
/// <param name="OffMaxM">노선이 현에서 벗어난 거리의 가장 큰 값(m · 진행 방향의 왼쪽 +).</param>
public sealed record StripPiece(double StaFrom, double StaTo, double Ax, double Ay, double Bx, double By, double RotRad, double ChordM, double ErrM, double OffMinM, double OffMaxM)
{
    public double LengthM => StaTo - StaFrom;
    /// <summary>폭 맞춤 배율 = 측점 길이 ÷ 현 길이(1 이상 — 굽을수록 크다). 평면 조각을 이만큼 키워야 아래 종단과 폭이 같아진다.</summary>
    public double Stretch => ChordM > 1e-9 ? LengthM / ChordM : 1;
    /// <summary>보는 곳 가운데 = 현의 가운데(세계 좌표). 매치라인에서 노선이 늘 띠의 가운데 높이를 지난다.</summary>
    public double Cx => 0.5 * (Ax + Bx);
    public double Cy => 0.5 * (Ay + By);
}

/// <summary>직선화 평면을 끊는 기준.</summary>
public sealed class StripRule
{
    /// <summary>조각 안에서 평면 측점이 종단 측점과 어긋나도 되는 한도(종이 mm). 매치라인(조각의 양 끝)에서는 늘 0 이다.</summary>
    public double AlignTolMm { get; set; } = 0.5;
    /// <summary>폭 맞춤으로 평면이 커져도 되는 한도(비율 · 0.03 = 3 %).</summary>
    public double MaxStretch { get; set; } = 0.03;
    /// <summary>노선이 띠 가운데에서 벗어나도 되는 한도(띠 높이에 대한 비율).</summary>
    public double MaxOffset { get; set; } = 0.35;
    /// <summary>조각의 가장 좁은 폭(종이 mm) — 이보다 좁은 조각은 만들지 않는다(장 자체가 그보다 짧을 때만 예외).</summary>
    public double MinPieceMm { get; set; } = 25;
    /// <summary>매치라인을 놓을 수 있는 곳의 수 한도(곡선이 잘게 나뉜 노선에서 셈이 길어지지 않게).</summary>
    public int MaxCandidates { get; set; } = 160;
}

/// <summary>
/// 직선화 평면(«평면 및 종단면도»의 위 띠) — 한 장의 측점 구간을 매치라인으로 끊는다.
/// 조각마다 시작 → 끝을 가로로 돌리고 폭을 아래 종단의 그 측점 구간에 맞추면, 평면의 측점이 종단의 측점 바로 위에 온다.
/// 굽은 곳은 끊을수록 곧아지지만 조각이 잘아진다. 차례는 이렇다: ① 좁은 조각(25 mm 미만)은 만들지 않는다 →
/// ② 그 안에서 어긋남 · 늘어남 · 치우침이 한도 안이 되게 끊는다(안 되면 넘는 만큼이 가장 작게) → ③ 조각 수가 가장 적게.
/// 급한 굽이(엘보)나 몇 m 비켜선 곳은 ① 때문에 한도를 못 지킨다 — 그런 곳은 굽이 가운데쯤에 매치라인 하나를 두고 남는 어긋남을 알린다.
/// 매치라인은 노선의 꼭짓점(꺾인 점 · 곡선을 나눈 점)에만 놓는다 — 곧은 구간 가운데는 끊을 까닭이 없다.
/// </summary>
public static class PlanStrip
{
    private const double Bad = 1e6;

    /// <param name="plan">평면 노선.</param>
    /// <param name="s0">이 장의 시작 측점.</param>
    /// <param name="s1">끝 측점.</param>
    /// <param name="hScale">종단 가로 축척의 분모(1000 → 종이 1 mm = 1 m).</param>
    /// <param name="bandMm">평면 띠의 높이(종이 mm).</param>
    public static List<StripPiece> Cut(PlanLine plan, double s0, double s1, double hScale, double bandMm, StripRule? rule = null)
    {
        rule ??= new StripRule();
        var res = new List<StripPiece>();
        s0 = Math.Max(0, s0);
        s1 = Math.Min(plan.Length, s1);
        if (s1 - s0 < 1e-6) return res;
        double mm = 1000.0 / Math.Max(1, hScale);                  // 노선 1 m 의 종이 길이(mm)

        // 이 구간의 꼭짓점(양 끝 + 그 사이)
        var st = new List<double> { s0 };
        var pt = new List<P2> { plan.PointAt(s0) };
        for (int i = 0; i < plan.Pts.Count; i++)
        {
            double s = plan.Cum[i];
            if (s <= s0 + 1e-6 || s >= s1 - 1e-6) continue;
            st.Add(s);
            pt.Add(plan.Pts[i]);
        }
        st.Add(s1);
        pt.Add(plan.PointAt(s1));
        int n = st.Count;

        // 매치라인 후보 = 꺾이는 꼭짓점(일직선 위의 점은 뺀다). 한도보다 많으면 솎는다:
        // 크게 꺾이는 곳(5° 이상 — 매치라인이 놓일 자리)을 큰 것부터 한도의 절반까지 남기고, 나머지는 쌓인 꺾임 각이 고르게 되도록 고른다(곡선을 나눌 자리).
        // (작은 꺾임만 솎으면, 크게 꺾이는 꼭짓점이 수천 개인 노선 — 촘촘한 측량선 — 에서 셈이 장마다 수십 초 걸린다 — 1128 검토 보통)
        var turn = new double[n];
        for (int i = 1; i + 1 < n; i++) turn[i] = Math.Abs(TurnDeg(pt[i - 1], pt[i], pt[i + 1]));
        var inner = new List<int>();
        for (int i = 1; i + 1 < n; i++) if (turn[i] >= 1e-6) inner.Add(i);
        int room = Math.Max(2, rule.MaxCandidates - 2);
        if (inner.Count > room)
        {
            var kept = inner.Where(i => turn[i] >= 5.0).OrderByDescending(i => turn[i]).ThenBy(i => i).Take(room / 2).ToHashSet();
            var rest = inner.Where(i => !kept.Contains(i)).ToList();
            int keep = room - kept.Count;
            double total = rest.Sum(i => turn[i]), step = keep > 0 ? total / keep : double.MaxValue, acc = 0;
            foreach (int i in rest)
            {
                acc += turn[i];
                if (acc < step - 1e-12) continue;
                acc -= step;
                kept.Add(i);
            }
            inner = inner.Where(kept.Contains).ToList();
        }
        var cand = new List<int> { 0 };
        cand.AddRange(inner);
        cand.Add(n - 1);
        int m = cand.Count;

        // 가장 값이 작은 나눔(앞에서부터 쌓아 간다)
        var best = new double[m];
        var from = new int[m];
        for (int b = 1; b < m; b++)
        {
            best[b] = double.MaxValue;
            for (int a = 0; a < b; a++)
            {
                double c = best[a] + Cost(st, pt, cand[a], cand[b], mm, bandMm, rule, out _);
                if (c < best[b] - 1e-12) { best[b] = c; from[b] = a; }
            }
        }
        var cuts = new List<int>();
        for (int b = m - 1; b > 0; b = from[b]) cuts.Add(b);
        cuts.Add(0);
        cuts.Reverse();
        for (int k = 0; k + 1 < cuts.Count; k++)
        {
            Cost(st, pt, cand[cuts[k]], cand[cuts[k + 1]], mm, bandMm, rule, out var piece);
            res.Add(piece);
        }
        return res;
    }

    /// <summary>
    /// 조각 [i, j] 의 값(1 = 조각 하나) + 벌점. 값이 작을수록 좋다. 벌점의 크기가 차례를 만든다:
    /// 되돌아오는 조각 100만 ≫ 좁은 조각 2000 ~ 5000 ≫ 한도를 넘은 어긋남 · 늘어남 · 치우침(넘은 배수 × 50 · 많이 넘어도 900 을 넘지 않게 눌러 둔다) ≫ 조각 하나 1.
    /// (한도를 넘은 벌점에 위가 없으면 좁은 조각의 벌점보다 커져, «좁은 조각은 만들지 않는다»가 안 지켜진다 — 1128 검토 낮음)
    /// </summary>
    private static double Cost(List<double> st, List<P2> pt, int i, int j, double mm, double bandMm, StripRule rule, out StripPiece piece)
    {
        P2 a = pt[i], b = pt[j];
        double len = st[j] - st[i];
        double dx = b.X - a.X, dy = b.Y - a.Y, chord = Math.Sqrt(dx * dx + dy * dy);
        if (chord < 1e-6 || chord < 0.2 * len)
        {
            // 되돌아오는 노선 — 조각으로 못 편다(다른 나눔이 없을 때만 쓰인다 · 그리는 쪽은 Stretch 가 큰 조각을 그리지 않고 알린다)
            piece = new StripPiece(st[i], st[j], a.X, a.Y, b.X, b.Y, chord < 1e-6 ? 0 : -Math.Atan2(dy, dx), Math.Max(chord, 1e-6), len, 0, 0);
            return Bad;
        }
        double ux = dx / chord, uy = dy / chord, k = len / chord;
        double err = 0, vMin = 0, vMax = 0;
        for (int q = i + 1; q < j; q++)
        {
            double px = pt[q].X - a.X, py = pt[q].Y - a.Y;
            double u = px * ux + py * uy, v = -px * uy + py * ux;          // v = 진행 방향의 왼쪽 +
            err = Math.Max(err, Math.Abs(u * k - (st[q] - st[i])));
            vMin = Math.Min(vMin, v);
            vMax = Math.Max(vMax, v);
        }
        piece = new StripPiece(st[i], st[j], a.X, a.Y, b.X, b.Y, -Math.Atan2(dy, dx), chord, err, vMin, vMax);

        double errMm = err * mm, stretch = k - 1, offMm = Math.Max(-vMin, vMax) * k * mm, wMm = len * mm;
        double offLim = Math.Max(1.0, bandMm * rule.MaxOffset);
        double over = 0;
        if (errMm > rule.AlignTolMm) over += 50.0 * (errMm - rule.AlignTolMm) / rule.AlignTolMm;
        if (stretch > rule.MaxStretch) over += 50.0 * (stretch - rule.MaxStretch) / rule.MaxStretch;
        if (offMm > offLim) over += 50.0 * (offMm - offLim) / offLim;
        double c = 1.0 + 1e-3 * errMm / rule.AlignTolMm + 900.0 * (1.0 - Math.Exp(-over / 300.0));        // 넘을수록 커지되 900 을 넘지 않는다
        if (wMm < rule.MinPieceMm) c += 2000.0 + 3000.0 * (1.0 - wMm / rule.MinPieceMm);
        return c;
    }

    private static double TurnDeg(P2 a, P2 b, P2 c)
    {
        double x1 = b.X - a.X, y1 = b.Y - a.Y, x2 = c.X - b.X, y2 = c.Y - b.Y;
        if (Math.Abs(x1) + Math.Abs(y1) < 1e-12 || Math.Abs(x2) + Math.Abs(y2) < 1e-12) return 0;
        return Math.Atan2(x1 * y2 - y1 * x2, x1 * x2 + y1 * y2) * 180.0 / Math.PI;
    }
}
