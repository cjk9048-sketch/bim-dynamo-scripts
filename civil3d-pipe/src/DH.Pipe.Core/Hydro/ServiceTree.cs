using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1210 «도로 이용 급수관 연결 — 도로 경계와 중심선을 모두 가져와 최대한 도로 경계 안에서 따라가 배수관에 붙게 · 기존 급수관이 어느 정도 그려져 있으면
///   그 위치까지 연결 · 계량기 1개당 1:1 이 아니라 도로의 형태를 읽어 나뭇가지가 퍼지듯 · 급수관에서 급수관으로 분기»] (계획서: 계획_도로이용_급수관.html)
/// 급수관은 해석에 넣지 않는다 — 여기서 만드는 것은 ① 그릴 선(나뭇가지) ② 계량기마다 «급수관을 따라 닿은 배수관 자리»(수요를 그 관의 가까운 끝 절점에 싣는다).
///
/// 방법
///  1. 도로 땅(지목 «도» 필지 면 + 중심선의 폭 띠)을 칸(Cell)으로 채운다 — 길은 이 칸으로만 다닌다(도로 경계 안).
///  2. 칸마다 «경계에서 얼마나 안쪽인가»를 잰다. 좁은 길은 가운데가 싸고, 넓은 길은 도로변 띠가 싸고 가운데(횡단)는 비싸다.
///  3. 물이 나오는 곳 = 배수관이 지나는 칸 + 배수관에 닿아 있는 기존 급수관이 지나는 칸.
///  4. 가까운 것부터 차례로 잇는다: 배수관에 안 닿은 기존 급수관(끊긴 것) → 계량기. 하나를 이으면 그 길도 «물이 나오는 곳»이 된다
///     → 다음 것은 이미 놓인 가지에 붙는 것이 싸면 거기에 붙는다(나뭇가지 · 넓은 길을 건너는 자리를 함께 씀).
///  5. 같은 길을 쓰는 구간은 한 줄기로(갈림 자리 사이를 곧게 편다).
/// </summary>
public static class ServiceTree
{
    public sealed class Options
    {
        /// <summary>칸 크기(m).</summary>
        public double Cell { get; set; } = 2.5;
        /// <summary>이 폭(m) 이하는 좁은 길 — 가운데로 간다. 넘으면 도로변.</summary>
        public double NarrowWidth { get; set; } = 10;      // [JACK 1211 «되도록 도로 중앙을 기준으로»] 6 → 10 m — 마을 안길(폭 6 ~ 10 m)도 가운데로(그보다 넓은 길만 도로변)
        /// <summary>넓은 길의 가운데(횡단)를 지나는 값의 배수.</summary>
        public double CrossPenalty { get; set; } = 2.5;
        /// <summary>계량기 · 끊긴 급수관 끝에서 도로까지 곧게 나가는 인입의 한도(m).</summary>
        public double MaxLead { get; set; } = 60;
        /// <summary>계량기가 기존 급수관에서 이 거리(m) 안이면 새로 안 그리고 그 급수관에 붙인다.</summary>
        public double Snap { get; set; } = 5;
        /// <summary>이미 놓인 물길에서 도로를 따라 이보다 먼 곳(값)은 안 잇는다.</summary>
        public double MaxRun { get; set; } = 800;
        /// <summary>인입(사유지를 곧게 가로질러 도로까지)의 값 배수 — 도로를 따라가는 것보다 훨씬 비싸게(가까운 앞 도로로 나가게).</summary>
        public double LeadWeight { get; set; } = 3;
        /// <summary>기존 급수관이 배수관에 «닿았다»고 보는 거리(m).</summary>
        public double Touch { get; set; } = 0.5;
    }

    /// <param name="Links">계량기마다: 닿은 배수관(번호 · 자리 비율) · 길(계량기 → … → 닿은 자리).</param>
    /// <param name="Joins">끊긴 기존 급수관을 배수관(또는 다른 급수관)까지 이어 그린 선.</param>
    /// <param name="Taps">배수관에 붙은 자리(분기점) — 관 번호 · 자리 비율 · 거기 딸린 계량기 수.</param>
    public sealed record Result(List<NetRepair.MeterLink> Links, List<List<P2>> Joins, List<(int Pipe, double T, int Meters)> Taps, List<string> Notes);

    private readonly record struct Tap(int Pipe, double T, P2 At);

    // ───────────────────────────────────────────────────────── 선 위의 가장 가까운 점
    private static (P2 Q, double T, double D) Project(IReadOnlyList<P2> pts, P2 a)
    {
        double total = 0;
        for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.Dist(pts[k], pts[k + 1]);
        double best = double.MaxValue, acc = 0, bt = 0; P2 bq = pts[0];
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double vx = pts[k + 1].X - pts[k].X, vy = pts[k + 1].Y - pts[k].Y, l2 = vx * vx + vy * vy, seg = Math.Sqrt(l2);
            double t = l2 < 1e-18 ? 0 : Math.Clamp(((a.X - pts[k].X) * vx + (a.Y - pts[k].Y) * vy) / l2, 0, 1);
            var q = new P2(pts[k].X + vx * t, pts[k].Y + vy * t);
            double d = RawPipe.Dist(q, a);
            if (d < best) { best = d; bq = q; bt = total > 1e-12 ? (acc + seg * t) / total : 0; }
            acc += seg;
        }
        return (bq, bt, best);
    }

    // ───────────────────────────────────────────────────────── 선 묶음을 칸으로 찾기(가까운 선)
    private sealed class LineIndex
    {
        private readonly List<List<P2>> _lines;
        private readonly Dictionary<(long, long), List<int>> _cells = new();
        private readonly double _size;
        internal LineIndex(List<List<P2>> lines, double size)
        {
            _lines = lines; _size = size;
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (l.Count < 2) continue;
                double x0 = l.Min(p => p.X), x1 = l.Max(p => p.X), y0 = l.Min(p => p.Y), y1 = l.Max(p => p.Y);
                for (long cx = (long)Math.Floor(x0 / size); cx <= (long)Math.Floor(x1 / size); cx++)
                    for (long cy = (long)Math.Floor(y0 / size); cy <= (long)Math.Floor(y1 / size); cy++)
                        (_cells.TryGetValue((cx, cy), out var b) ? b : _cells[(cx, cy)] = new()).Add(i);
            }
        }
        /// <summary>r 안에 든 선들(번호).</summary>
        internal IEnumerable<int> Within(P2 p, double r)
        {
            var seen = new HashSet<int>();
            for (long cx = (long)Math.Floor((p.X - r) / _size); cx <= (long)Math.Floor((p.X + r) / _size); cx++)
                for (long cy = (long)Math.Floor((p.Y - r) / _size); cy <= (long)Math.Floor((p.Y + r) / _size); cy++)
                    if (_cells.TryGetValue((cx, cy), out var b))
                        foreach (int i in b) if (seen.Add(i) && Project(_lines[i], p).D <= r) yield return i;
        }
        /// <summary>r 안에서 가장 가까운 선(없으면 −1) — ok 가 있으면 그 조건에 맞는 선 가운데.</summary>
        internal (int Line, P2 Q, double T, double D) Nearest(P2 p, double r, Func<int, bool>? ok = null)
        {
            int best = -1; P2 bq = p; double bt = 0, bd = r;
            var seen = new HashSet<int>();
            for (long cx = (long)Math.Floor((p.X - r) / _size); cx <= (long)Math.Floor((p.X + r) / _size); cx++)
                for (long cy = (long)Math.Floor((p.Y - r) / _size); cy <= (long)Math.Floor((p.Y + r) / _size); cy++)
                {
                    if (!_cells.TryGetValue((cx, cy), out var b)) continue;
                    foreach (int i in b)
                    {
                        if (!seen.Add(i) || (ok != null && !ok(i))) continue;
                        var pr = Project(_lines[i], p);
                        if (pr.D <= bd) { bd = pr.D; best = i; bq = pr.Q; bt = pr.T; }
                    }
                }
            return (best, bq, bt, bd);
        }
        /// <summary>토막 a → b 가 처음 가로지르는 선(없으면 −1) — U = 토막 위의 자리(0 ~ 1) · T = 그 선 위의 자리(Project 와 같은 비율).</summary>
        internal (int Line, P2 Q, double T, double U) FirstCross(P2 a, P2 b, Func<int, bool>? ok = null)
        {
            int best = -1; P2 bq = a; double bu = double.MaxValue;
            var seen = new HashSet<int>();
            for (long cx = (long)Math.Floor(Math.Min(a.X, b.X) / _size); cx <= (long)Math.Floor(Math.Max(a.X, b.X) / _size); cx++)
                for (long cy = (long)Math.Floor(Math.Min(a.Y, b.Y) / _size); cy <= (long)Math.Floor(Math.Max(a.Y, b.Y) / _size); cy++)
                {
                    if (!_cells.TryGetValue((cx, cy), out var bucket)) continue;
                    foreach (int i in bucket)
                    {
                        if (!seen.Add(i) || (ok != null && !ok(i))) continue;
                        var l = _lines[i];
                        for (int k = 0; k + 1 < l.Count; k++)
                            if (SegCross(a, b, l[k], l[k + 1], out double u, out _) && u < bu) { bu = u; best = i; bq = new P2(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u); }
                    }
                }
            return best < 0 ? (-1, a, 0, 0) : (best, bq, Project(_lines[best], bq).T, bu);
        }
    }

    /// <summary>두 토막이 만나는가 — u = 첫 토막 위 자리 · v = 둘째 토막 위 자리(0 ~ 1). 나란하면 false.</summary>
    private static bool SegCross(P2 p0, P2 p1, P2 a, P2 b, out double u, out double v)
    {
        u = v = 0;
        double rx = p1.X - p0.X, ry = p1.Y - p0.Y, sx = b.X - a.X, sy = b.Y - a.Y;
        double den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-12) return false;
        double qx = a.X - p0.X, qy = a.Y - p0.Y;
        u = (qx * sy - qy * sx) / den; v = (qx * ry - qy * rx) / den;
        return u >= 0 && u <= 1 && v >= 0 && v <= 1;
    }

    // ───────────────────────────────────────────────────────── 기억해 두고 다시 쓰기
    // ★[JACK 1210 «연동하고 관로 추가하는 시간 확인해» — 기록 17:27: 관 하나 추가에 20초 · 그 가운데 16초가 이 계산]
    //   원인: 관망을 다시 만들 때마다(연동 중 선 하나만 그려도) 급수관 나뭇가지를 처음부터 다시 계산했다(계량기 1.1만 · 기존 급수관 1.3만 · 도로 면 2.9만).
    //   고침: 계량기 · 기존 급수관 · 길 자료가 그대로면 앞의 결과를 다시 쓴다. 배수관만 바뀌었으면(관을 그리거나 나눔) 가지는 그대로 두고
    //   «배수관에 닿은 자리»만 지금 배수관에서 다시 찾는다(계량기 1만 개 = 수십 ms). 가지를 새로 그리려면 [급수관 작성하기].
    private static (ulong Side, ulong Mains, Result Res, List<P2> Taps)? _memo;
    /// <summary>기억을 버린다([급수관 작성하기] — 처음부터 다시 계산).</summary>
    public static void Forget() => _memo = null;
    private static ulong Mix(ulong h, double v) { unchecked { h ^= (ulong)BitConverter.DoubleToInt64Bits(Math.Round(v, 3)); h *= 1099511628211UL; return h; } }
    // [독립 검토 1210] 지문은 모든 꼭짓점으로(가운데 꼭짓점만 옮겨도 달라지게)
    private static ulong SideSig(RawNet net, RepairOptions o)
    {
        ulong h = 1469598103934665603UL;
        h = Mix(h, net.Meters.Count); foreach (var m in net.Meters) { h = Mix(h, m.At.X); h = Mix(h, m.At.Y); }
        h = Mix(h, net.Services.Count); foreach (var s in net.Services) { h = Mix(h, s.Pts.Count); foreach (var q in s.Pts) { h = Mix(h, q.X); h = Mix(h, q.Y); } }
        h = Mix(h, net.Roads.Count); foreach (var r in net.Roads) { h = Mix(h, r.Pts.Count); h = Mix(h, r.Width); foreach (var q in r.Pts) { h = Mix(h, q.X); h = Mix(h, q.Y); } }
        h = Mix(h, net.RoadAreas.Count); foreach (var a in net.RoadAreas) foreach (var ring in a.Rings) { h = Mix(h, ring.Count); foreach (var q in ring) { h = Mix(h, q.X); h = Mix(h, q.Y); } }
        // 임목지는 받을 때만 바뀐다 — 꼭짓점 전부가 아니라 면 수 · 고리 수 · 첫 점만(관 하나 넣을 때마다 수십만 점을 다시 섞지 않게 — 독립 검토 1211)
        h = Mix(h, net.Forests.Count); foreach (var a in net.Forests) { h = Mix(h, a.Rings.Count); if (a.Rings.Count > 0 && a.Rings[0].Count > 0) { h = Mix(h, a.Rings[0].Count); h = Mix(h, a.Rings[0][0].X); h = Mix(h, a.Rings[0][0].Y); } }
        h = Mix(h, net.Buildings.Count); foreach (var a in net.Buildings) if (a.Rings.Count > 0) { h = Mix(h, a.Rings[0].Count); foreach (var q in a.Rings[0]) { h = Mix(h, q.X); h = Mix(h, q.Y); } }
        return Mix(h, o.MeterRange);
    }
    private static ulong MainsSig(RawNet net)
    {
        ulong h = 1469598103934665603UL;
        h = Mix(h, net.Pipes.Count);
        foreach (var p in net.Pipes) { h = Mix(h, p.Pts.Count); foreach (var q in p.Pts) { h = Mix(h, q.X); h = Mix(h, q.Y); } }
        return h;
    }
    /// <summary>링크마다 배수관 위의 닿은 점(다시 찾을 때 쓴다 — 길의 끝 점은 급수관 위일 수 있다).</summary>
    private static List<P2> TapPoints(Result res, RawNet net)
    {
        var list = new List<P2>(res.Links.Count);
        foreach (var l in res.Links)
        {
            P2 at = l.Path.Count > 0 ? l.Path[^1] : default;
            if (l.Pipe >= 0 && l.Pipe < net.Pipes.Count && net.Pipes[l.Pipe].Pts.Count >= 2) at = AtT(net.Pipes[l.Pipe].Pts, l.T);
            list.Add(at);
        }
        return list;
    }
    private static P2 AtT(List<P2> pts, double t)
    {
        double total = 0; for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.Dist(pts[k], pts[k + 1]);
        double want = Math.Clamp(t, 0, 1) * total, run = 0;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double d = RawPipe.Dist(pts[k], pts[k + 1]);
            if (run + d >= want && d > 0) { double f = (want - run) / d; return new P2(pts[k].X + (pts[k + 1].X - pts[k].X) * f, pts[k].Y + (pts[k + 1].Y - pts[k].Y) * f); }
            run += d;
        }
        return pts[^1];
    }

    /// <summary>
    /// 급수관 나뭇가지 — 앞의 계산을 다시 쓸 수 있으면 다시 쓴다(위 설명). 관망을 만들 때(NetRepair.Build · LinkMeters)는 이것을 부른다.
    /// </summary>
    public static Result Cached(RawNet net, RepairOptions o)
    {
        ulong side = SideSig(net, o), mains = MainsSig(net);
        if (_memo is { } m && m.Side == side)
        {
            if (m.Mains == mains) return m.Res;
            var moved = Remap(m.Res, m.Taps, net);
            if (moved != null) { _memo = (side, mains, moved, TapPoints(moved, net)); return moved; }
        }
        var res = Build(net, o);
        _memo = (side, mains, res, TapPoints(res, net));
        return res;
    }

    /// <summary>배수관만 바뀜 — 계량기마다 «배수관 위의 닿은 점»을 지금 배수관에서 다시 찾는다(1 m → 30 m → 200 m). 못 찾은 것이 많으면(2 % 넘게) null(처음부터 다시).</summary>
    private static Result? Remap(Result old, List<P2> oldTaps, RawNet net)
    {
        var mains = net.Pipes.Select(p => p.Pts).ToList();
        var ix = new LineIndex(mains, 50);
        var links = new List<NetRepair.MeterLink>(old.Links.Count);
        int lost = 0;
        for (int i = 0; i < old.Links.Count; i++)
        {
            var l = old.Links[i];
            if (l.Meter < 0 || l.Meter >= net.Meters.Count || l.Path.Count < 1) { lost++; continue; }
            P2 tap = i < oldTaps.Count ? oldTaps[i] : l.Path[^1];
            var near = ix.Nearest(tap, 1.0);
            if (near.Line < 0) near = ix.Nearest(tap, 30);      // 닿았던 배수관이 지워짐 — 둘레의 다른 배수관으로
            if (near.Line < 0) { lost++; near = ix.Nearest(tap, 200); }
            if (near.Line < 0) return null;                      // [독립 검토 1210] 계량기를 버리지 않는다 — 처음부터 다시
            links.Add(new NetRepair.MeterLink(l.Meter, near.Line, near.T, l.Distance, l.ByRoad, l.Path));
        }
        if (lost > Math.Max(5, old.Links.Count / 50)) return null;
        var tapCount = new Dictionary<(int, long), (int Pipe, double T, int N)>();
        foreach (var l in links)
        {
            var key = (l.Pipe, (long)Math.Round(l.T * 100000));
            tapCount[key] = tapCount.TryGetValue(key, out var was) ? (was.Pipe, was.T, was.N + 1) : (l.Pipe, l.T, 1);
        }
        return new Result(links, old.Joins, tapCount.Values.Select(v => (v.Pipe, v.T, v.N)).ToList(), old.Notes);
    }

    // ───────────────────────────────────────────────────────── 본체
    public static Result Build(RawNet net, RepairOptions o, Options? opt = null)
    {
        opt ??= new Options();
        var notes = new List<string>();
        var links = new List<NetRepair.MeterLink>();
        var joins = new List<List<P2>>();
        double cell = opt.Cell;
        var mains = net.Pipes.Select(p => p.Pts).ToList();
        var mainIx = new LineIndex(mains, 50);
        var svcLines = net.Services.Where(s => s.Pts.Count >= 2).Select(s => s.Pts).ToList();
        var svcIx = new LineIndex(svcLines, 50);

        // ── 1. 도로 땅을 칸으로
        var idOf = new Dictionary<(int, int), int>();
        var cx = new List<int>(); var cy = new List<int>();
        int Cell(int ix, int iy)
        {
            if (idOf.TryGetValue((ix, iy), out int id)) return id;
            id = cx.Count; idOf[(ix, iy)] = id; cx.Add(ix); cy.Add(iy);
            return id;
        }
        double[] Sub = { 0.25, 0.5, 0.75 };
        // [재검토 1211 중간] 좁은 길이 안 끊기게 넓혀 잡은 칸(가운데가 경계 밖으로 0.9 m 까지)은 «이어 가기»에만 쓰고,
        //   줄기를 펴고 깎는 곧은 선은 «칸 가운데가 길 면 안»인 칸(coreIds)만 지나게 한다 — 편 선이 도로 경계 밖으로 나가지 않게
        var coreIds = new HashSet<int>();
        // 볼 범위 = 계량기 · 기존 급수관의 둘레(+ 물길 한도) — 도시 전체가 한 면으로 오는 도로경계도 이 안만 칸으로 만든다
        double rx0 = double.MaxValue, ry0 = double.MaxValue, rx1 = double.MinValue, ry1 = double.MinValue;
        void Grow(P2 p) { if (p.X < rx0) rx0 = p.X; if (p.X > rx1) rx1 = p.X; if (p.Y < ry0) ry0 = p.Y; if (p.Y > ry1) ry1 = p.Y; }
        foreach (var m in net.Meters) Grow(m.At);
        foreach (var l in svcLines) { Grow(l[0]); Grow(l[^1]); }
        bool any = rx1 >= rx0;
        double margin = Math.Min(opt.MaxRun, 400);
        int vx0 = any ? (int)Math.Floor((rx0 - margin) / cell) : 0, vx1 = any ? (int)Math.Floor((rx1 + margin) / cell) : -1;
        int vy0 = any ? (int)Math.Floor((ry0 - margin) / cell) : 0, vy1 = any ? (int)Math.Floor((ry1 + margin) / cell) : -1;
        foreach (var area in net.RoadAreas)
        {
            var rings = area.Rings.Where(g => g.Count >= 3).ToList();
            if (rings.Count == 0) continue;
            double x0 = rings.Min(g => g.Min(p => p.X)), x1 = rings.Max(g => g.Max(p => p.X)), y0 = rings.Min(g => g.Min(p => p.Y)), y1 = rings.Max(g => g.Max(p => p.Y));
            int ix0 = Math.Max(vx0, (int)Math.Floor(x0 / cell)), ix1 = Math.Min(vx1, (int)Math.Floor(x1 / cell));
            int iy0 = Math.Max(vy0, (int)Math.Floor(y0 / cell)), iy1 = Math.Min(vy1, (int)Math.Floor(y1 / cell));
            if (ix1 < ix0 || iy1 < iy0) continue;
            // 줄마다(가로 줄) 그 줄을 지나는 변과 만나는 자리를 모아 홀짝으로 채운다 — 칸 가운데 높이에서(구멍은 저절로 빠진다)
            //   [독립 검토 1210] 변을 «지나는 줄»마다 미리 나눠 둔다(전: 줄마다 면의 모든 변 — 도시 전체가 한 면이면 변 수십만 × 줄 수천)
            var rows = new List<(P2 A, P2 B)>?[iy1 - iy0 + 1];
            foreach (var ring in rings)
                for (int k = 0, n = ring.Count; k < n; k++)
                {
                    P2 a = ring[k], b = ring[(k + 1) % n];
                    if (a.Y == b.Y) continue;
                    double lo = Math.Min(a.Y, b.Y), hi = Math.Max(a.Y, b.Y);
                    int r0 = Math.Max(iy0, (int)Math.Floor(lo / cell)), r1 = Math.Min(iy1, (int)Math.Floor(hi / cell));
                    for (int iy = r0; iy <= r1; iy++) (rows[iy - iy0] ??= new()).Add((a, b));
                }
            var xs = new List<double>();
            for (int iy = iy0; iy <= iy1; iy++)
            {
                var es = rows[iy - iy0];
                if (es == null) continue;
                // ★[JACK 1211 스샷 «분명 인근 도로가 있는데도 …» — 시험으로 확인: 폭 3 m 쯤의 비스듬한 길은 칸 가운데만 보면 대각선으로만 이어지거나 줄이 통째로 빠져 «못 가는 길»이 됐다]
                //   칸 가운데 한 점이 아니라 칸 안 3 × 3 자리(1/4 · 1/2 · 3/4)를 본다 — 그 가운데 하나라도 길 안이면 길 칸(폭 1.3 m 넘는 길은 끊기지 않는다 · 경계 밖으로는 0.6 m 안)
                foreach (double fy in Sub)
                {
                    double y = (iy + fy) * cell;
                    xs.Clear();
                    foreach (var (a, b) in es)
                    {
                        if ((a.Y > y) == (b.Y > y)) continue;
                        xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                    }
                    xs.Sort();
                    for (int k = 0; k + 1 < xs.Count; k += 2)
                        foreach (double fx in Sub)
                            for (int ix = Math.Max(ix0, (int)Math.Ceiling(xs[k] / cell - fx)); ix <= Math.Min(ix1, (int)Math.Floor(xs[k + 1] / cell - fx)); ix++)
                            {
                                int id = Cell(ix, iy);
                                if (fy == 0.5 && fx == 0.5) coreIds.Add(id);      // 칸 가운데가 길 면 안
                            }
                }
            }
        }
        foreach (var r in net.Roads)
        {
            if (r.Pts.Count < 2) continue;
            double half = Math.Max(r.Width / 2, cell * 0.75);      // [1211] 반지름이 칸의 0.71배보다 작으면 비스듬한 중심선의 칸이 대각선으로만 이어진다 → 0.75배 이상
            for (int k = 0; k + 1 < r.Pts.Count; k++)
            {
                P2 a = r.Pts[k], b = r.Pts[k + 1];
                double len = RawPipe.Dist(a, b);
                int n = Math.Max(1, (int)Math.Ceiling(len / (cell * 0.5)));
                for (int q = 0; q <= n; q++)
                {
                    double px = a.X + (b.X - a.X) * q / n, py = a.Y + (b.Y - a.Y) * q / n;
                    for (int ix = Math.Max(vx0, (int)Math.Floor((px - half) / cell)); ix <= Math.Min(vx1, (int)Math.Floor((px + half) / cell)); ix++)
                        for (int iy = Math.Max(vy0, (int)Math.Floor((py - half) / cell)); iy <= Math.Min(vy1, (int)Math.Floor((py + half) / cell)); iy++)
                        {
                            double ccx = (ix + 0.5) * cell, ccy = (iy + 0.5) * cell;
                            if ((ccx - px) * (ccx - px) + (ccy - py) * (ccy - py) <= half * half + 1e-9) coreIds.Add(Cell(ix, iy));
                        }
                }
            }
        }
        // 대각선으로만 닿은 길 칸 사이를 메운다(옆 칸 하나를 길로) — 아주 좁은 길이 끊기지 않게
        foreach (var (bx, by) in idOf.Keys.ToList())
            foreach (int dy in new[] { 1, -1 })
                if (idOf.ContainsKey((bx + 1, by + dy)) && !idOf.ContainsKey((bx + 1, by)) && !idOf.ContainsKey((bx, by + dy)) && bx + 1 <= vx1 && bx + 1 >= vx0) Cell(bx + 1, by);
        int nn = cx.Count;
        P2 At(int i) => new((cx[i] + 0.5) * cell, (cy[i] + 0.5) * cell);
        int Find(int ix, int iy) => idOf.TryGetValue((ix, iy), out int id) ? id : -1;
        int CellOf(P2 p) => Find((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell));

        // ── 2. 경계에서 안쪽으로 몇 칸인가(1 = 경계 칸) · 둘레에서 가장 깊은 값(= 그 길의 반 폭)
        var depth = new int[nn];
        var queue = new Queue<int>();
        int[] dx4 = { 1, -1, 0, 0 }, dy4 = { 0, 0, 1, -1 };
        for (int i = 0; i < nn; i++)
            for (int d = 0; d < 4; d++)
                if (Find(cx[i] + dx4[d], cy[i] + dy4[d]) < 0) { depth[i] = 1; queue.Enqueue(i); break; }
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            for (int d = 0; d < 4; d++)
            {
                int v = Find(cx[u] + dx4[d], cy[u] + dy4[d]);
                if (v >= 0 && depth[v] == 0) { depth[v] = depth[u] + 1; queue.Enqueue(v); }
            }
        }
        for (int i = 0; i < nn; i++) if (depth[i] == 0) depth[i] = 1;
        int reach = Math.Max(2, (int)Math.Ceiling(opt.NarrowWidth / cell) + 1);
        var factor = new double[nn];
        for (int i = 0; i < nn; i++)
        {
            int deep = depth[i];
            int wideAt = (int)Math.Floor(((opt.NarrowWidth + cell) / cell + 1) / 2) + 1;      // 이 깊이부터는 넓은 길
            for (int ax = -reach; ax <= reach && deep < wideAt; ax++)
                for (int ay = -reach; ay <= reach && deep < wideAt; ay++)
                {
                    int v = Find(cx[i] + ax, cy[i] + ay);
                    if (v >= 0 && depth[v] > deep) deep = depth[v];
                }
            double width = (2 * deep - 1) * cell;      // 가장 깊은 칸까지의 칸 수로 본 폭
            if (width <= opt.NarrowWidth + cell) factor[i] = 1 + 0.4 * (1 - (double)depth[i] / deep);      // 좁은 길 — 가운데가 싸다
            else factor[i] = depth[i] <= 1 ? 1.0 : opt.CrossPenalty;                                          // 넓은 길 — 도로변 띠가 싸고 가운데는 비싸다
        }

        // ── 3. 물이 나오는 곳
        var taps = new List<Tap>();
        var dist = new double[nn]; var parent = new int[nn]; var tapOf = new int[nn]; var rootAt = new P2[nn];
        Array.Fill(dist, double.MaxValue); Array.Fill(parent, -1); Array.Fill(tapOf, -1);
        var pq = new PriorityQueue<int, double>();
        void Seed(P2 p, int tap, double reachM)
        {
            int ix = (int)Math.Floor(p.X / cell), iy = (int)Math.Floor(p.Y / cell);
            for (int ax = -1; ax <= 1; ax++)
                for (int ay = -1; ay <= 1; ay++)
                {
                    int v = Find(ix + ax, iy + ay);
                    if (v < 0) continue;
                    double d = RawPipe.Dist(At(v), p);
                    if (d > reachM || d >= dist[v]) continue;
                    dist[v] = d; parent[v] = -1; tapOf[v] = tap; rootAt[v] = p; pq.Enqueue(v, d);
                }
        }
        void SeedLine(IReadOnlyList<P2> pts, Func<P2, double, int> tapAt)
        {
            double total = 0;
            for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.Dist(pts[k], pts[k + 1]);
            double acc = 0;
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                double len = RawPipe.Dist(pts[k], pts[k + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(len / (cell * 0.5)));
                for (int q = 0; q <= n; q++)
                {
                    var p = new P2(pts[k].X + (pts[k + 1].X - pts[k].X) * q / n, pts[k].Y + (pts[k + 1].Y - pts[k].Y) * q / n);
                    Seed(p, tapAt(p, total > 1e-12 ? (acc + len * q / n) / total : 0), cell * 1.5);
                }
                acc += len;
            }
        }
        void Relax()
        {
            int[] dx8 = { 1, -1, 0, 0, 1, 1, -1, -1 }, dy8 = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (pq.Count > 0)
            {
                pq.TryDequeue(out int u, out double du);
                if (du > dist[u] + 1e-9) continue;
                for (int d = 0; d < 8; d++)
                {
                    int v = Find(cx[u] + dx8[d], cy[u] + dy8[d]);
                    if (v < 0) continue;
                    // 대각선은 두 옆 칸이 모두 도로일 때만(모서리를 스쳐 경계 밖으로 나가지 않게)
                    if (d >= 4 && (Find(cx[u] + dx8[d], cy[u]) < 0 || Find(cx[u], cy[u] + dy8[d]) < 0)) continue;
                    double nd = du + (d < 4 ? cell : cell * 1.41421356) * (factor[u] + factor[v]) / 2;
                    if (nd >= dist[v] - 1e-9 || nd > opt.MaxRun) continue;
                    dist[v] = nd; parent[v] = u; tapOf[v] = tapOf[u]; pq.Enqueue(v, nd);
                }
            }
        }
        // 배수관
        for (int i = 0; i < mains.Count; i++)
        {
            if (mains[i].Count < 2) continue;
            int pipe = i;
            SeedLine(mains[i], (p, t) => { taps.Add(new Tap(pipe, t, p)); return taps.Count - 1; });
        }
        // 기존 급수관: 서로 닿은 것끼리 덩어리 · 배수관에 닿은 덩어리 = 살아 있음(그 닿은 자리가 그 덩어리의 배수관 자리)
        int ns = svcLines.Count;
        var comp = Enumerable.Range(0, ns).ToArray();
        int Root(int a) { while (comp[a] != a) a = comp[a] = comp[comp[a]]; return a; }
        for (int i = 0; i < ns; i++)
            foreach (var e in new[] { svcLines[i][0], svcLines[i][^1] })
            {
                // 끝이 다른 급수관에 닿으면 한 덩어리 — [독립 검토 1210 높음] 끝 둘레의 선만 본다(전: 급수관 수의 제곱 — 2만 개면 몇 분)
                foreach (int j in svcIx.Within(e, opt.Touch))
                    if (j != i && Root(i) != Root(j)) comp[Root(i)] = Root(j);
            }
        var liveTap = new Dictionary<int, int>();      // 덩어리 → 배수관 자리
        for (int i = 0; i < ns; i++)
            foreach (var e in new[] { svcLines[i][0], svcLines[i][^1] })
            {
                var m = mainIx.Nearest(e, opt.Touch);
                if (m.Line < 0) continue;
                int r = Root(i);
                if (!liveTap.ContainsKey(r)) { taps.Add(new Tap(m.Line, m.T, m.Q)); liveTap[r] = taps.Count - 1; }
            }
        for (int i = 0; i < ns; i++)
            if (liveTap.TryGetValue(Root(i), out int tp)) SeedLine(svcLines[i], (_, _) => tp);
        Relax();

        // ── 4. 차례로 잇기
        var used = new bool[nn];
        // 그 칸에서 물까지의 길을 «이미 놓인 것»으로 만든다 → 그 칸들이 새 물길(값 0)
        void Lay(int node)
        {
            int cur = node, guard = 0;
            while (cur >= 0 && guard++ < 1_000_000 && !used[cur])
            {
                used[cur] = true;
                if (dist[cur] > 0) { dist[cur] = 0; pq.Enqueue(cur, 0); }
                cur = parent[cur];
            }
            Relax();
        }
        // ★[JACK 1210 «계량기는 대부분 길 바깥 — 일단 인근 길까지는 최단거리 직선으로 오고 거기서부터 따라가게»]
        //   인입 = 물이 닿는 길의 경계 칸 가운데 «가장 가까운 것»으로 곧게(거리가 한 칸 안에서 같은 것끼리만 물까지의 값으로 고름). 값(Cost) = 차례 매기기용.
        (int Node, double Lead, double Cost) Entry(P2 at)
        {
            // [독립 검토 1210] 점이 길 위(물이 닿는 칸)에 있으면 그 칸에서 바로 — 길 가장자리로 나갔다 돌아오지 않게
            int own = CellOf(at);
            if (own >= 0 && dist[own] != double.MaxValue)
            {
                double d0 = RawPipe.Dist(at, At(own));
                // [JACK 1211 «최소 길이 0.5 m»] 칸 가운데가 0.5 m 안이면 물 쪽 다음 칸으로 — 줄기가 계량기를 꼭짓점으로 지나지 않게
                if (d0 < 0.5 && parent[own] >= 0) { int up = parent[own]; double d1 = RawPipe.Dist(at, At(up)); return (up, d1, d1 * opt.LeadWeight + dist[up]); }
                return (own, d0, d0 * opt.LeadWeight + dist[own]);
            }
            var cand = new List<(int V, double D)>();
            double dmin = double.MaxValue;
            int r = (int)Math.Ceiling(opt.MaxLead / cell);
            int ix = (int)Math.Floor(at.X / cell), iy = (int)Math.Floor(at.Y / cell);
            for (int ring = 0; ring <= r; ring++)
            {
                if ((ring - 1) * cell > dmin + cell) break;      // 더 먼 고리에는 더 가까운 칸이 없다
                for (int ax = -ring; ax <= ring; ax++)
                    for (int ay = -ring; ay <= ring; ay++)
                    {
                        if (Math.Max(Math.Abs(ax), Math.Abs(ay)) != ring) continue;
                        int v = Find(ix + ax, iy + ay);
                        if (v < 0 || dist[v] == double.MaxValue || depth[v] != 1) continue;      // 물이 닿는 길의 경계 칸만
                        double d = RawPipe.Dist(at, At(v));
                        if (d > opt.MaxLead) continue;
                        cand.Add((v, d));
                        if (d < dmin) dmin = d;
                    }
            }
            int best = -1; double bl = 0, bd = double.MaxValue;
            foreach (var (v, d) in cand)
            {
                if (d > dmin + cell * 0.5) continue;
                if (dist[v] < bd - 1e-9 || (Math.Abs(dist[v] - bd) <= 1e-9 && d < bl)) { best = v; bl = d; bd = dist[v]; }
            }
            return (best, bl, best < 0 ? double.MaxValue : bl * opt.LeadWeight + bd);
        }

        // 4-1. 끊긴 기존 급수관 덩어리 — 가장 싸게 닿는 끝에서 물까지
        var floating = Enumerable.Range(0, ns).Where(i => !liveTap.ContainsKey(Root(i))).GroupBy(Root).ToList();
        var joinNode = new List<(int Node, P2 From)>();
        int joined = 0, orphan = 0;
        foreach (var g in floating.OrderBy(g => g.SelectMany(i => new[] { svcLines[i][0], svcLines[i][^1] }).Min(e => Entry(e).Cost)))
        {
            (int Node, double Lead, double Cost) best = (-1, 0, double.MaxValue); P2 from = default;
            foreach (int i in g)
                foreach (var e in new[] { svcLines[i][0], svcLines[i][^1] })
                {
                    var en = Entry(e);
                    if (en.Node >= 0 && en.Cost < best.Cost) { best = en; from = e; }
                }
            // 배수관이 바로 곁(10 m 안 · 길 칸까지보다 가깝거나 비슷)이면 곧게 — 계량기와 같은 규칙
            if (best.Node >= 0)
                foreach (int i in g)
                    foreach (var e in new[] { svcLines[i][0], svcLines[i][^1] })
                    {
                        var m = mainIx.Nearest(e, 10);
                        if (m.Line >= 0 && m.D <= best.Lead + cell * 2) { best = (-1, 0, double.MaxValue); break; }
                    }
            if (best.Node < 0)
            {
                // 도로로 못 닿음(또는 배수관이 바로 곁) — 곧은 거리로 가장 가까운 배수관(보정범위 대신 인입 한도)
                (int Line, P2 Q, double T, double D) near = (-1, default, 0, double.MaxValue); P2 nf = default;
                foreach (int i in g)
                    foreach (var e in new[] { svcLines[i][0], svcLines[i][^1] })
                    {
                        var m = mainIx.Nearest(e, opt.MaxLead);
                        if (m.Line >= 0 && m.D < near.D) { near = m; nf = e; }
                    }
                if (near.Line < 0) { orphan++; continue; }
                taps.Add(new Tap(near.Line, near.T, near.Q)); int tp0 = taps.Count - 1;
                liveTap[g.Key] = tp0; joins.Add(new List<P2> { nf, near.Q }); joined++;
                foreach (int i in g) SeedLine(svcLines[i], (_, _) => tp0);
                Relax();
                continue;
            }
            int tp = tapOf[best.Node];
            liveTap[g.Key] = tp;
            Lay(best.Node);
            joinNode.Add((best.Node, from)); joined++;
            foreach (int i in g) SeedLine(svcLines[i], (_, _) => tp);
            Relax();
        }

        // 4-2. 계량기 — 싼 것부터
        var meterNode = new int[net.Meters.Count];
        Array.Fill(meterNode, -1);
        var direct = new Dictionary<int, NetRepair.MeterLink>();
        var order = new List<(int M, double Cost)>();
        int noRoad = 0, shortCut = 0, farTied = 0, shortBack = 0;
        // 인입선(계량기 → 길 또는 다른 인입선 위의 한 점) — 뒤에 오는 계량기가 붙을 수 있게 칸으로 찾는다
        int nm = net.Meters.Count;
        var leadParent = new int[nm]; Array.Fill(leadParent, -1);
        var mainEnd = new Dictionary<int, (int Pipe, double T)>();      // 배수관에 곧게 붙은 계량기(그 선에 다른 계량기가 가지로 붙을 수 있다)
        var leadT = new double[nm]; var leadTo = new P2[nm]; var hasLead = new bool[nm];
        var inserts = new Dictionary<int, List<double>>();      // 인입선마다 — 다른 계량기가 붙은 자리(0 ~ 1)
        var leadCells = new Dictionary<(long, long), List<int>>();
        const double LeadCell = 20;
        // ★[JACK 1210 «건물 경계도 가져와서 — 계량기에서 가장 가까운 도로까지 이을 때 건물 경계는 침범하지 않게 최단거리로»]
        //   인입선 = 꺾은선(leadPath): 곧은 선이 다른 건물을 지나면 건물을 피해 가장 짧게 돌아간다(제가 든 건물 · 닿을 자리가 든 건물은 지나도 됨).
        //   붙은 자리(T) = 꺾은선 위의 자리(마디 번호 + 마디 안 비율).
        var leadPath = new List<P2>?[nm];
        var offRoad = new HashSet<int>();      // 도로로 못 이은 계량기(보고의 «직선» 수)
        double wx0 = double.MaxValue, wy0 = double.MaxValue, wx1 = double.MinValue, wy1 = double.MinValue;
        foreach (var mt in net.Meters) { wx0 = Math.Min(wx0, mt.At.X); wy0 = Math.Min(wy0, mt.At.Y); wx1 = Math.Max(wx1, mt.At.X); wy1 = Math.Max(wy1, mt.At.Y); }
        var bld = new BuildingIndex(net.Buildings, net.Forests, (wx0 - 340, wy0 - 340, wx1 + 340, wy1 + 340));      // 인입선은 계량기 둘레(300 + 30 m) 안에서만 그린다
        int detours = 0, blocked = 0;
        // ★[JACK 1211 스샷 «인근에 급수관을 그린 게 있는데도 다 가로질러서 생성» · «자동 급수관은 급수관끼리 루프를 형성하거나, 배수관에서 분기했는데 다시 어떤 배수관에 닿아 루프를 형성해서도 안 돼»]
        //   새 인입선이 가는 길에 먼저 놓인 인입선 · 배수관 · (물이 닿는) 기존 급수관을 만나면 — 처음 만난 자리에서 멈추고 거기에 붙는다.
        //   → 선끼리 가로지르지 않고, 인입선마다 붙는 자리가 꼭 하나(끝)라 고리가 생기지 않는다(나무 꼴).
        var svcEnd = new Dictionary<int, int>();      // 기존 급수관에 붙은 계량기 → 그 급수관이 배수관에 닿은 자리(taps 번호)
        int crossCut = 0, roadCut = 0;
        const double CrossEps = 0.05;
        // ★[JACK 1211 «(가까운 분기를 하나로 볼 거리는) 애초에 자동 급수관을 그릴 때 해결해야 할 문제»] 같은 배수관의 가까운 자리(TapMerge 안)에 닿는 인입선들은
        //   먼저 정해진 한 자리(분기점)로 모은다 — 배수관 위에 분기가 몇 십 cm 간격으로 따로 생기지 않게(분기점 밀도 = 배수관에서 처음 갈라진 자리의 수)
        const double TapMerge = 3.0;
        // [JACK 1211 스샷 «여전히 도로를 안 따라오고 … 건너뛰어서 오는 애들»] 60 → 20 m — 길이 닿는 계량기는 길을 따른다(멀리 돌더라도).
        //   길을 버리는 것은 배수관이 «바로 앞»(20 m 안 · 건물에 안 걸림)인데 길로는 3배 넘게 돌 때뿐
        const double ShortcutMax = 20;      // 길을 버리고 가까운 배수관으로 곧게 갈 수 있는 가장 먼 거리(m)
        const double MinStub = 0.5;      // 계량기에서 붙는 자리까지의 가장 짧은 분기관(m)
        const double FarReach = 300;      // 외딴 계량기가 가장 가까운 선을 찾는 한도(m)
        const double DetourRatio = 3.0;      // 길로 가는 길이가 곧은 거리의 이 배수를 넘으면 가까운 배수관으로 곧게
        var tapSpots = new Dictionary<(long, long), List<(int Pipe, double T, P2 Q)>>();
        (int Pipe, double T, P2 Q) TapAt(int pipe, double t, P2 q)
        {
            long cx = (long)Math.Floor(q.X / TapMerge), cy = (long)Math.Floor(q.Y / TapMerge);
            (int Pipe, double T, P2 Q) best = (pipe, t, q); double bd = TapMerge;
            bool found = false;
            for (long ix = cx - 1; ix <= cx + 1; ix++)
                for (long iy = cy - 1; iy <= cy + 1; iy++)
                    if (tapSpots.TryGetValue((ix, iy), out var l))
                        foreach (var sp in l)
                        {
                            double d = RawPipe.Dist(sp.Q, q);
                            if (sp.Pipe == pipe && d < bd) { bd = d; best = sp; found = true; }
                        }
            if (!found) (tapSpots.TryGetValue((cx, cy), out var mine) ? mine : tapSpots[(cx, cy)] = new()).Add(best);
            return best;
        }
        bool SetLead(int m, P2 to)
        {
            P2 a = net.Meters[m].At;
            var path = bld.Route(a, to, out bool hit, out bool failed);
            if (hit) detours++;
            if (failed) blocked++;
            bool turned = false;
            int ownCell = CellOf(a);
            bool startsOnRoad = ownCell >= 0 && dist[ownCell] != double.MaxValue;
            int toCell = CellOf(to);
            if (toCell >= 0 && (dist[toCell] == double.MaxValue || RawPipe.Dist(At(toCell), to) > 1e-6)) toCell = -1;      // 가려던 곳이 길 칸의 가운데일 때만
            double toCost = toCell >= 0 ? dist[toCell] : 0;
            {
                double total = 0; for (int k = 0; k + 1 < path.Count; k++) total += RawPipe.Dist(path[k], path[k + 1]);
                (int Kind, int Id, double T, P2 Q, double S, int Seg) hitAt = (0, -1, 0, default, total - CrossEps, -1);
                double acc = 0;
                for (int k = 0; k + 1 < path.Count; k++)
                {
                    P2 p0 = path[k], p1 = path[k + 1];
                    double len = RawPipe.Dist(p0, p1);
                    if (len < 1e-9) continue;
                    // ① 먼저 놓인 인입선
                    var seenL = new HashSet<int>();
                    for (long ix = (long)Math.Floor(Math.Min(p0.X, p1.X) / LeadCell); ix <= (long)Math.Floor(Math.Max(p0.X, p1.X) / LeadCell); ix++)
                        for (long iy = (long)Math.Floor(Math.Min(p0.Y, p1.Y) / LeadCell); iy <= (long)Math.Floor(Math.Max(p0.Y, p1.Y) / LeadCell); iy++)
                        {
                            if (!leadCells.TryGetValue((ix, iy), out var lc)) continue;
                            foreach (int h in lc)
                            {
                                if (h == m || !seenL.Add(h) || leadPath[h] is not { } lp) continue;
                                for (int j = 0; j + 1 < lp.Count; j++)
                                    if (SegCross(p0, p1, lp[j], lp[j + 1], out double u, out double v))
                                    {
                                        double sAt = acc + u * len;
                                        if (sAt > CrossEps && sAt < hitAt.S) hitAt = (1, h, j + v, new P2(p0.X + (p1.X - p0.X) * u, p0.Y + (p1.Y - p0.Y) * u), sAt, k);
                                    }
                            }
                        }
                    // ② 배수관
                    var mc = mainIx.FirstCross(p0, p1);
                    if (mc.Line >= 0) { double sAt = acc + mc.U * len; if (sAt > CrossEps && sAt < hitAt.S) hitAt = (2, mc.Line, mc.T, mc.Q, sAt, k); }
                    // ③ 물이 닿는 기존 급수관
                    var sc = svcIx.FirstCross(p0, p1, i => liveTap.ContainsKey(Root(i)));
                    if (sc.Line >= 0) { double sAt = acc + sc.U * len; if (sAt > CrossEps && sAt < hitAt.S) hitAt = (3, sc.Line, sc.T, sc.Q, sAt, k); }
                    // ④ 물이 닿는 길 칸 — 길에 들어서면 거기서부터는 길의 줄기를 따른다
                    //    [JACK 1211 스샷 «이런 식으로 만들어진 오류»] 건물을 돌아가는 인입선이 길 위를 줄기와 나란히 달려 가느다란 고리처럼 보였다
                    //    [독립 검토 1211 오후 높음 1] 길 위에서 떠나는 선(길을 버리고 가까운 배수관으로 곧게 가는 계량기)도 이미 그은 줄기를 만나면 멈춘다 —
                    //    제 칸 둘레(두 칸)는 건너뛰고, 그은 줄기(used)에만. (전: 길 위에서 떠나면 길 칸을 아예 안 봐 다른 길의 줄기를 가로지름)
                    {
                        int nq = Math.Max(1, (int)Math.Ceiling(len / (cell * 0.4)));
                        for (int q = 1; q <= nq; q++)
                        {
                            double sAt = acc + len * q / nq;
                            if (sAt >= hitAt.S) break;
                            int v = CellOf(new P2(p0.X + (p1.X - p0.X) * q / nq, p0.Y + (p1.Y - p0.Y) * q / nq));
                            if (v < 0 || dist[v] == double.MaxValue) continue;
                            // [검토 1211 중간 1] 가려던 칸이면 적지 않고 멈춤 — 그 칸 안에서 먼저 만난 배수관 · 인입선 기록을 덮어쓰지 않게
                            if (v == toCell) break;
                            if (startsOnRoad && (!used[v] || sAt < cell * 2)) continue;
                            // [검토 1211 중간 2] 물까지 멀리 돌아가는 칸(먼 농로 · 사도)에는 안 붙는다 — 이미 그은 줄기이거나, 가던 길보다 비싸지 않은 칸만
                            if (!used[v] && dist[v] > (total - sAt) * opt.LeadWeight + toCost + cell * 2) continue;
                            if (sAt > CrossEps) hitAt = (4, v, 0, At(v), sAt, k);
                            break;
                        }
                    }
                    acc += len;
                }
                if (hitAt.Kind != 0)
                {
                    path = path.Take(hitAt.Seg + 1).ToList();
                    if (RawPipe.Dist(path[^1], hitAt.Q) > 1e-9) path.Add(hitAt.Q);
                    if (path.Count < 2) path = new List<P2> { a, hitAt.Q };
                    to = hitAt.Q;
                    turned = true; if (hitAt.Kind == 4) roadCut++; else crossCut++;
                    leadParent[m] = -1; mainEnd.Remove(m); svcEnd.Remove(m); meterNode[m] = -1;
                    if (hitAt.Kind == 4) { meterNode[m] = hitAt.Id; Lay(hitAt.Id); }
                    if (hitAt.Kind == 1)
                    {
                        leadParent[m] = hitAt.Id; leadT[m] = hitAt.T;
                        (inserts.TryGetValue(hitAt.Id, out var insX) ? insX : inserts[hitAt.Id] = new()).Add(hitAt.T);
                    }
                    else if (hitAt.Kind == 2)
                    {
                        var tp = TapAt(hitAt.Id, hitAt.T, hitAt.Q);
                        mainEnd[m] = (tp.Pipe, tp.T);
                        if (RawPipe.Dist(tp.Q, hitAt.Q) > 1e-9) { path[^1] = tp.Q; to = tp.Q; }      // 가까운 분기점으로 끝을 모음
                    }
                    else if (hitAt.Kind == 3) svcEnd[m] = liveTap[Root(hitAt.Id)];
                }
            }
            leadPath[m] = path; leadTo[m] = to; hasLead[m] = true;
            for (int k = 0; k + 1 < path.Count; k++)
            {
                P2 p0 = path[k], p1 = path[k + 1];
                for (long ix = (long)Math.Floor(Math.Min(p0.X, p1.X) / LeadCell); ix <= (long)Math.Floor(Math.Max(p0.X, p1.X) / LeadCell); ix++)
                    for (long iy = (long)Math.Floor(Math.Min(p0.Y, p1.Y) / LeadCell); iy <= (long)Math.Floor(Math.Max(p0.Y, p1.Y) / LeadCell); iy++)
                    {
                        var l = leadCells.TryGetValue((ix, iy), out var had) ? had : leadCells[(ix, iy)] = new();
                        if (l.Count == 0 || l[^1] != m) l.Add(m);
                    }
            }
            return turned;
        }
        static P2 PointAt(List<P2> lp, double t)
        {
            int i = Math.Clamp((int)Math.Floor(t), 0, lp.Count - 2); double f = Math.Clamp(t - i, 0, 1);
            return new P2(lp[i].X + (lp[i + 1].X - lp[i].X) * f, lp[i].Y + (lp[i + 1].Y - lp[i].Y) * f);
        }
        var bent = new HashSet<int>();      // 첫머리를 직각 가지로 바꾼 인입선(한 번만)
        (int M, double T, P2 Q) NearLead(P2 p, double within)
        {
            int best = -1; double bt = 0, bd = within; P2 bq = p;
            if (within <= 0) return (-1, 0, p);
            var seen = new HashSet<int>();
            for (long ix = (long)Math.Floor((p.X - within) / LeadCell); ix <= (long)Math.Floor((p.X + within) / LeadCell); ix++)
                for (long iy = (long)Math.Floor((p.Y - within) / LeadCell); iy <= (long)Math.Floor((p.Y + within) / LeadCell); iy++)
                {
                    if (!leadCells.TryGetValue((ix, iy), out var l)) continue;
                    foreach (int h in l)
                    {
                        if (!seen.Add(h) || leadPath[h] is not { } lp) continue;
                        for (int k = 0; k + 1 < lp.Count; k++)
                        {
                            P2 a = lp[k], b = lp[k + 1];
                            double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
                            if (l2 < 1e-12) continue;
                            double t = Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / l2, 0, 1);
                            var q = new P2(a.X + vx * t, a.Y + vy * t);
                            double d = RawPipe.Dist(p, q);
                            if (d < bd) { bd = d; best = h; bt = k + t; bq = q; }
                        }
                    }
                }
            // ★[JACK 1211 스샷 «버텍스에 위치하게 하지 말고 계량기마다 무조건 끝점에 — 짧더라도 분기관을 꼭 작성 · 최소 길이 0.5 m»]
            //   붙는 자리는 ① 그 선의 계량기(선의 첫 점)에서 MinStub 넘게 떨어지고 ② 이 계량기에서도 MinStub 넘게 떨어진 곳 —
            //   (전: 앞 계량기의 자리 그대로 붙어, 이어진 선이 계량기를 꼭짓점으로 지나갔다)
            if (best >= 0 && leadPath[best] is { } hp && RawPipe.Dist(p, hp[0]) > 0.01)      // 같은 자리에 겹친 계량기(계량기함)는 그 선을 그대로 함께 씀
            {
                double total = 0; for (int k = 0; k + 1 < hp.Count; k++) total += RawPipe.Dist(hp[k], hp[k + 1]);
                double sAt = 0; { int k0 = Math.Clamp((int)Math.Floor(bt), 0, hp.Count - 2); for (int k = 0; k < k0; k++) sAt += RawPipe.Dist(hp[k], hp[k + 1]); sAt += RawPipe.Dist(hp[k0], hp[k0 + 1]) * Math.Clamp(bt - k0, 0, 1); }
                (double T, P2 Q) AtArc(double sv)
                {
                    double acc = 0;
                    for (int k = 0; k + 1 < hp.Count; k++)
                    {
                        double len = RawPipe.Dist(hp[k], hp[k + 1]);
                        if (sv <= acc + len || k == hp.Count - 2) { double f = len < 1e-12 ? 0 : Math.Clamp((sv - acc) / len, 0, 1); return (k + f, new P2(hp[k].X + (hp[k + 1].X - hp[k].X) * f, hp[k].Y + (hp[k + 1].Y - hp[k].Y) * f)); }
                        acc += len;
                    }
                    return (bt, bq);
                }
                // ★[JACK 1211 스샷 «짧은 관(최소 0.5 m) 로직에 걸려 작성되는 애들은 눕지 않고 직각으로 대상 관에 붙게»]
                //   앞 계량기(h)의 선 첫머리에 붙는 경우 — 전: 그 선을 따라 0.5 m 간 자리에 붙여, 앞 계량기의 짧은 관이 지나가는 선과 거의 나란히 누웠다.
                //   이제: 지나가는 선(p → q)이 앞 계량기 곁 0.5 m 를 지나게 하고, 앞 계량기는 그 선에 직각으로(h → q) 붙는다.
                //   앞 계량기의 선을 [h, q, r, …]로 바꾼다(r = 원래 선 위 1 m 쯤 — 먼저 붙은 가지가 있으면 그 자리까지) · 먼저 붙은 가지의 자리 값은 새 꼭짓점 번호로 옮김.
                double far = RawPipe.Dist(p, hp[0]);
                if (sAt < MinStub && total > MinStub + 1e-6 && far >= 0.75)
                {
                    if (bent.Add(best))
                    {
                        // 원래 선 위의 자리 → 가는 길이
                        double ArcOf(double t)
                        {
                            int k0 = Math.Clamp((int)Math.Floor(t), 0, hp.Count - 2); double a = 0;
                            for (int k = 0; k < k0; k++) a += RawPipe.Dist(hp[k], hp[k + 1]);
                            return a + RawPipe.Dist(hp[k0], hp[k0 + 1]) * Math.Clamp(t - k0, 0, 1);
                        }
                        double rArc = Math.Min(total, 2 * MinStub);
                        for (int c = 0; c < nm; c++) if (leadParent[c] == best) rArc = Math.Min(rArc, Math.Max(MinStub, ArcOf(leadT[c])));
                        var (rT, rQ) = AtArc(rArc);
                        int kr = Math.Clamp((int)Math.Floor(rT), 0, hp.Count - 2); double fr = Math.Clamp(rT - kr, 0, 1);
                        if (fr <= 1e-9 && kr > 0) { kr--; fr = 1; }      // 꼭짓점 위 = 앞 토막의 끝으로 봄
                        P2 h0 = hp[0];
                        double ux = (p.X - h0.X) / far, uy = (p.Y - h0.Y) / far, ca = MinStub / far, sa = Math.Sqrt(Math.Max(0, 1 - ca * ca));
                        var q1 = new P2(h0.X + MinStub * (ca * ux - sa * uy), h0.Y + MinStub * (ca * uy + sa * ux));
                        var q2 = new P2(h0.X + MinStub * (ca * ux + sa * uy), h0.Y + MinStub * (ca * uy - sa * ux));
                        P2 qv = RawPipe.Dist(q1, rQ) <= RawPipe.Dist(q2, rQ) ? q1 : q2;      // 원래 선이 가는 쪽
                        double Remap(double t)
                        {
                            if (t <= 1e-9) return 0;      // [독립 검토 1211 높음 (가)] 첫 점(같은 자리의 계량기함)에 붙은 것은 첫 점 그대로 — r 로 보내면 작은 세모 고리가 생긴다
                            int k = Math.Clamp((int)Math.Floor(t), 0, hp.Count - 2); double f = Math.Clamp(t - k, 0, 1);
                            if (k < kr || (k == kr && f <= fr)) return 2;      // r 보다 앞 = r 로
                            if (k == kr) return 2 + (1 - fr < 1e-9 ? 0 : (f - fr) / (1 - fr));
                            return (k - kr) + 2 + f;
                        }
                        for (int c = 0; c < nm; c++) if (leadParent[c] == best) leadT[c] = Remap(leadT[c]);
                        if (inserts.TryGetValue(best, out var insB)) for (int i = 0; i < insB.Count; i++) insB[i] = Remap(insB[i]);
                        var rest = hp.Skip(kr + 1).ToList();
                        hp.Clear(); hp.Add(h0); hp.Add(qv);
                        if (RawPipe.Dist(qv, rQ) > 1e-6) hp.Add(rQ); else hp.Add(new P2(rQ.X, rQ.Y));
                        foreach (var v in rest) hp.Add(v);      // [독립 검토 1211 높음 (나)] 겹친 점도 그대로 둔다 — 빼면 Remap 의 번호와 한 칸 어긋난다(길이 0 토막은 뒤에서 견딤)
                        var cellQ = ((long)Math.Floor(qv.X / LeadCell), (long)Math.Floor(qv.Y / LeadCell));
                        var lq = leadCells.TryGetValue(cellQ, out var hadQ) ? hadQ : leadCells[cellQ] = new();
                        if (!lq.Contains(best)) lq.Add(best);
                    }
                    return (best, 1, hp[1]);
                }
                double want = Math.Max(sAt, Math.Min(MinStub, total));
                var cand = AtArc(want);
                // 선 곁(0.5 m 안)의 계량기는 직각 그대로(짧아도) — 선 바로 위(5 cm 안)에 있을 때만 0.5 m 떨어진 자리로 옮김
                double need = RawPipe.Dist(p, bq) < 0.05 ? MinStub : 0;
                while (want < total && RawPipe.Dist(p, cand.Q) < need) { want = Math.Min(total, want + 0.1); cand = AtArc(want); }
                if (want > sAt + 1e-9) { bt = cand.T; bq = cand.Q; }
            }
            return (best, bt, bq);
        }
        for (int m = 0; m < net.Meters.Count; m++)
        {
            P2 at = net.Meters[m].At;
            // 기존 급수관 곁이면 그 급수관에(새로 안 그림)
            var s = svcIx.Nearest(at, opt.Snap, i => liveTap.ContainsKey(Root(i)));      // 살아 있는(물이 닿는) 급수관 가운데 가장 가까운 것
            if (s.Line >= 0 && liveTap.TryGetValue(Root(s.Line), out int stp))
            {
                var t = taps[stp];
                direct[m] = new NetRepair.MeterLink(m, t.Pipe, t.T, s.D, true, new List<P2> { at, s.Q });
                continue;
            }
            // ★[JACK 1210 스샷 «좁은 공간에 배수관으로 계속 붙는 관은 가장 먼 관 하나를 그리고 그 관에 붙이는 식으로»]
            //   차례 = 붙을 자리(배수관 · 길)까지 먼 계량기부터 — 먼 것이 먼저 선을 긋고, 가까운 것들은 그 선에 가지로 붙는다
            //   (전: 가까운 것부터 → 배수관 바로 앞(10 m 안)의 계량기들이 저마다 배수관에 곧게 붙어 배수관에 분기가 줄줄이 생김)
            {
                var en0 = Entry(at);
                var near0 = mainIx.Nearest(at, Math.Max(o.MeterRange, opt.MaxLead));
                double far0 = Math.Min(near0.Line >= 0 ? near0.D : double.MaxValue, en0.Node >= 0 ? en0.Lead : double.MaxValue);
                order.Add((m, far0 == double.MaxValue ? -1 : far0));
            }
        }
        // [JACK 1211] 도로로 못 잇는 계량기는 맨 뒤에 — 먼저 놓인 줄기 · 인입선을 만나면 거기에 붙게(전: 먼 것부터라 긴 곧은 선이 먼저 놓이고 뒤의 선들이 그것을 가로지름)
        var sorted = order.OrderByDescending(q => q.Cost).Select(q => q.M).ToList();
        // ★[JACK 1211 스샷 «왜 이렇게까지 돌아가는 길로 … 바로 근처에 배수관이 있는데»] 길을 따라 물까지 가는 길이가
        //   가장 가까운 배수관까지 곧은 거리의 DetourRatio 배를 넘으면 길을 버리고 그 배수관 쪽으로 곧게(도로로 못 잇는 계량기와 같은 규칙 —
        //   맨 뒤 차례 · 먼저 놓인 선이 더 가까우면 거기에 · 가는 길에 만난 선에서 멈춤 · 건물은 피함).
        //   길이는 줄기를 놓기 전(지금)의 값으로 잰다 — 줄기가 놓이면 dist 가 0 으로 바뀌어 «새로 그릴 길이»만 남기 때문.
        var detourSet = new HashSet<int>();
        foreach (int m in sorted)
        {
            P2 at = net.Meters[m].At;
            var en = Entry(at);
            if (en.Node < 0) continue;
            var near = mainIx.Nearest(at, Math.Max(o.MeterRange, opt.MaxLead));
            if (near.Line < 0 || (near.D <= 10 && near.D <= en.Lead + 1.0)) continue;      // 바로 앞 배수관에 곧게 붙는 갈래와 같은 조건
            double run = en.Lead; int cur = en.Node, guard = 0;
            while (parent[cur] >= 0 && guard++ < 1_000_000) { run += RawPipe.Dist(At(cur), At(parent[cur])); cur = parent[cur]; }
            run += RawPipe.Dist(At(cur), rootAt[cur]);
            if (run <= near.D * DetourRatio) continue;
            // [재검토 1211] 지름길은 «60 m 안 · 곧은 선이 건물 · 임목지에 안 걸림»일 때만 — 여기서 한 번에 가린다(곧은 선 검사만 · 길 찾기는 안 돌림).
            //   아닌 것은 보통 길 계량기로 제 차례(먼 것부터)에 처리된다(전: 맨 뒤 차례에 남아 다발이 될 수 있었음)
            if (near.D <= ShortcutMax && !bld.Blocked(at, near.Q)) detourSet.Add(m); else shortBack++;
        }
        var lateSet = new HashSet<int>(sorted.Where(m => detourSet.Contains(m) || Entry(net.Meters[m].At).Node < 0));
        foreach (int m in sorted.Where(m => !lateSet.Contains(m)).Concat(sorted.Where(m => lateSet.Contains(m))))
        {
            P2 at = net.Meters[m].At;
            var en = Entry(at);
            var near = mainIx.Nearest(at, Math.Max(o.MeterRange, opt.MaxLead));
            // 배수관이 바로 앞(도로 칸까지보다 가깝고 10 m 안)이면 그 관에 곧게 — 먼저 놓인 선이 더 가까우면 그 선에 가지로
            if (near.Line >= 0 && near.D <= 10 && (en.Node < 0 || near.D <= en.Lead + 1.0))
            {
                var hostD = NearLead(at, near.D * 0.85);
                if (hostD.M >= 0)
                {
                    leadParent[m] = hostD.M; leadT[m] = hostD.T;
                    (inserts.TryGetValue(hostD.M, out var insD) ? insD : inserts[hostD.M] = new()).Add(hostD.T);
                    SetLead(m, hostD.Q);
                    continue;
                }
                var tpD = TapAt(near.Line, near.T, near.Q);
                mainEnd[m] = (tpD.Pipe, tpD.T);
                SetLead(m, tpD.Q);
                continue;
            }
            // [JACK 1211 스샷] 길을 버리고 곧게 가려는 계량기 — 건물을 피해 갈 길이 없으면(막힘) 곧게 긋지 않고 길을 따라 간다(돌더라도 건물을 가로지르지 않게)
            // [JACK 1211 스샷 «도로 경계도 잘 안 지켜졌어 — 다 도로 밖으로»] 지름길은 «곧은 길이 건물에 안 걸리고 ShortcutMax 안»일 때만(detourSet 을 만들 때 가림) —
            //   건물 사이를 누비거나 멀리 가로지르는 선은 길(도로)을 따라 간다
            bool shortcut = en.Node >= 0 && detourSet.Contains(m);
            if (en.Node < 0 || shortcut)
            {
                // [JACK 1211 스샷] 도로로 못 잇는 계량기 — 전에는 가장 가까운 배수관까지 곧은 선을 그어 둘레의 급수관을 다 가로질렀다.
                //   이제 먼저 놓인 인입선이 더 가까우면 그 선에 가지로, 아니면 배수관으로 가되 가는 길에 만나는 선에서 멈춘다(SetLead)
                // ★[JACK 1211 스샷 «안 들어간 수용가도 더러 보여»] 둘레(길 60 m · 배수관 100 m)에 아무것도 없는 외딴 계량기 —
                //   전에는 안 붙이고 «못 붙임»으로만 알렸다. 이제 FarReach 안의 가장 가까운 선(배수관 · 먼저 놓인 인입선)에 붙인다(그보다 멀면 전처럼 못 붙임)
                bool farOne = false;
                if (near.Line < 0) { near = mainIx.Nearest(at, FarReach); farOne = true; }
                var hostN = NearLead(at, near.Line >= 0 ? near.D * 0.85 : FarReach);
                if (near.Line >= 0 || hostN.M >= 0)
                {
                    if (farOne) farTied++; else if (en.Node < 0) noRoad++; else shortCut++;
                    offRoad.Add(m);
                    if (hostN.M >= 0)
                    {
                        leadParent[m] = hostN.M; leadT[m] = hostN.T;
                        (inserts.TryGetValue(hostN.M, out var insN) ? insN : inserts[hostN.M] = new()).Add(hostN.T);
                        SetLead(m, hostN.Q);
                        continue;
                    }
                    var tpN = TapAt(near.Line, near.T, near.Q);
                    mainEnd[m] = (tpN.Pipe, tpN.T);
                    SetLead(m, tpN.Q);
                }
                continue;
            }
            // ★[JACK 1210 스샷 «이런 식으로 다발로 생기는 급수관들이 너무 많아»] 한데 모인 계량기들이 저마다 길까지 곧은 선을 그어 다발이 됐다 →
            //   먼저 놓인 인입선(다른 계량기가 길까지 나간 선)이 길보다 가까우면 그 인입선에 붙는다(급수관에서 급수관으로 분기 — 길 밖에서도 가지를 함께 씀)
            var host = NearLead(at, en.Lead * 0.85);
            if (host.M >= 0)
            {
                leadParent[m] = host.M; leadT[m] = host.T;
                (inserts.TryGetValue(host.M, out var ins) ? ins : inserts[host.M] = new()).Add(host.T);
                SetLead(m, host.Q);
                continue;
            }
            if (SetLead(m, At(en.Node))) continue;      // 가는 길에 다른 선을 만나 거기에 붙음 — 길 칸까지 안 간다
            meterNode[m] = en.Node;
            Lay(en.Node);
        }

        // ── 5. 줄기 정리: 갈림 자리(가지가 둘 이상 모이는 칸 · 들어온 칸 · 뿌리) 사이를 곧게 펴 한 줄기로
        var kids = new int[nn];
        for (int i = 0; i < nn; i++) if (used[i] && parent[i] >= 0) kids[parent[i]]++;
        var isKey = new bool[nn];
        for (int i = 0; i < nn; i++) if (used[i] && (parent[i] < 0 || kids[i] >= 2)) isKey[i] = true;
        foreach (int e in meterNode) if (e >= 0) isKey[e] = true;
        foreach (var (node, _) in joinNode) isKey[node] = true;
        var chain = new Dictionary<int, (List<P2> Pts, int Next)>();
        (List<P2> Pts, int Next) Chain(int key)
        {
            if (chain.TryGetValue(key, out var c)) return c;
            var ids = new List<int> { key };
            int cur = parent[key], guard = 0;
            while (cur >= 0 && guard++ < 1_000_000)
            {
                ids.Add(cur);
                if (isKey[cur]) break;
                cur = parent[cur];
            }
            // ★[JACK 1210 스샷 «급수관이 길을 따라 부드럽게 만들어지지 않고 각지게 계단처럼»] 칸 길(가로 · 세로 · 대각선만)을 «팽팽한 실»로 편다 —
            //   멀리 있는 칸까지 곧은 선이 길 안으로만 지나가면(그리고 원래 길보다 비싼 칸 — 넓은 길의 가운데 — 을 지나지 않으면) 그 사이의 꺾임을 없앤다.
            //   남는 꺾임은 길이 굽는 자리뿐.
            var pts = Smooth(Pull(ids));
            if (cur < 0) pts.Add(rootAt[LastOf(key)]);      // 뿌리 — 배수관(또는 기존 급수관) 위의 닿은 자리
            c = (pts, cur);
            chain[key] = c;
            return c;
        }
        const double PullSlack = 0.3;
        // 꺾인 자리를 둥글게(모서리 깎기 두 번) — 깎은 선이 길 밖으로 나가면 그 줄기는 그대로 둔다. 양 끝(갈림 · 들어온 자리)은 안 움직인다.
        List<P2> Smooth(List<P2> pts)
        {
            if (pts.Count < 3) return pts;
            var cur = pts;
            for (int it = 0; it < 2; it++)
            {
                var next = new List<P2>(cur.Count * 2) { cur[0] };
                for (int k = 1; k + 1 < cur.Count; k++)
                {
                    P2 a = cur[k - 1], v = cur[k], b = cur[k + 1];
                    double l1 = RawPipe.Dist(a, v), l2 = RawPipe.Dist(v, b);
                    if (l1 < 1e-9 || l2 < 1e-9) { next.Add(v); continue; }
                    double cos = ((v.X - a.X) * (b.X - v.X) + (v.Y - a.Y) * (b.Y - v.Y)) / (l1 * l2);
                    if (cos > 0.99) { next.Add(v); continue; }      // 거의 곧음(8° 안) — 그대로
                    double c1 = Math.Min(l1 * 0.25, 4), c2 = Math.Min(l2 * 0.25, 4);      // 깎는 길이: 토막의 1/4 · 4 m 까지
                    next.Add(new P2(v.X + (a.X - v.X) * c1 / l1, v.Y + (a.Y - v.Y) * c1 / l1));
                    next.Add(new P2(v.X + (b.X - v.X) * c2 / l2, v.Y + (b.Y - v.Y) * c2 / l2));
                }
                next.Add(cur[^1]);
                for (int k = 0; k + 1 < next.Count; k++) if (!Clear(next[k], next[k + 1], double.MaxValue)) return cur;
                cur = next;
            }
            return cur;
        }
        bool Clear(P2 a, P2 b, double maxF)
        {
            double len = RawPipe.Dist(a, b);
            int n = Math.Max(1, (int)Math.Ceiling(len / (cell * 0.4)));
            for (int q = 1; q < n; q++)
            {
                int v = CellOf(new P2(a.X + (b.X - a.X) * q / n, a.Y + (b.Y - a.Y) * q / n));
                if (v < 0 || !coreIds.Contains(v) || factor[v] > maxF + 1e-9) return false;
            }
            return true;
        }
        List<P2> Pull(List<int> ids)
        {
            var res = new List<P2> { At(ids[0]) };
            int i = 0, n = ids.Count;
            const int Look = 160;      // 한 번에 건너뛰어 볼 칸 수(약 400 m)
            while (i < n - 1)
            {
                int hi = Math.Min(n - 1, i + Look), j = i + 1;
                // i ~ k 사이 칸의 값 가운데 가장 큰 것(그보다 비싼 칸을 지나는 지름길은 안 됨)
                double maxF = Math.Max(factor[ids[i]], factor[ids[i + 1]]);
                var maxTo = new double[hi - i + 1];
                for (int k = i; k <= hi; k++) { maxF = Math.Max(maxF, factor[ids[k]]); maxTo[k - i] = maxF; }
                // [JACK 1211 스샷 «계단현상으로 그리지 말고 … 부드럽게»] 가운데 칸만 고집하면 굽은 길에서 한 칸씩 꺾인 계단이 남는다 →
                //   조금 더 비싼 칸(가운데에서 살짝 벗어난 칸)은 지나도 되게(PullSlack) — 길 밖 · 넓은 길 가로지르기(값이 크게 다름)는 여전히 안 됨
                for (int k = hi; k > i + 1; k--) if (Clear(At(ids[i]), At(ids[k]), maxTo[k - i] + PullSlack)) { j = k; break; }
                res.Add(At(ids[j]));
                i = j;
            }
            return res;
        }
        int LastOf(int key) { int cur = key, guard = 0; while (parent[cur] >= 0 && guard++ < 1_000_000) cur = parent[cur]; return cur; }
        List<P2> PathFrom(int node)
        {
            var path = new List<P2>();
            int cur = node, guard = 0;
            while (cur >= 0 && guard++ < 100_000)
            {
                var c = Chain(cur);
                foreach (var p in c.Pts) if (path.Count == 0 || RawPipe.Dist(path[^1], p) > 1e-9) path.Add(p);
                if (c.Next < 0) break;
                cur = c.Next;
            }
            if (parent[LastOf(node)] < 0 && (path.Count == 0 || RawPipe.Dist(path[^1], rootAt[LastOf(node)]) > 1e-9)) path.Add(rootAt[LastOf(node)]);
            return path;
        }
        for (int m = 0; m < net.Meters.Count; m++)
        {
            if (direct.TryGetValue(m, out var dl)) { links.Add(dl); continue; }
            if (!hasLead[m]) continue;
            // 인입선을 따라(붙은 자리들을 거쳐) 길에 닿은 계량기까지 올라간 뒤 길의 줄기로
            var path = new List<P2> { net.Meters[m].At };
            void Push(P2 q) { if (RawPipe.Dist(path[^1], q) > 1e-9) path.Add(q); }
            int cur = m; double from = -1; int guardL = 0;
            while (guardL++ < 10000)
            {
                var lp = leadPath[cur] ?? new List<P2> { net.Meters[cur].At, leadTo[cur] };
                var marks = new List<double>();
                for (int k = 1; k < lp.Count; k++) marks.Add(k);      // 꺾인 점 · 끝
                if (inserts.TryGetValue(cur, out var ts)) marks.AddRange(ts);
                foreach (double t1 in marks.Where(v => v > from + 1e-9).Distinct().OrderBy(v => v)) Push(PointAt(lp, t1));
                if (leadParent[cur] < 0) break;
                from = leadT[cur]; cur = leadParent[cur];
            }
            if (mainEnd.TryGetValue(cur, out var me))
            {
                double lenD = 0; for (int k = 0; k + 1 < path.Count; k++) lenD += RawPipe.Dist(path[k], path[k + 1]);
                links.Add(new NetRepair.MeterLink(m, me.Pipe, me.T, lenD, !(offRoad.Contains(m) && cur == m), path));      // [검토 1211 중간 3] 곧은 선으로 배수관에 바로 붙은 것만 «직선»
                continue;
            }
            if (svcEnd.TryGetValue(cur, out int stp2))
            {
                double lenS = 0; for (int k = 0; k + 1 < path.Count; k++) lenS += RawPipe.Dist(path[k], path[k + 1]);
                links.Add(new NetRepair.MeterLink(m, taps[stp2].Pipe, taps[stp2].T, lenS, true, path));
                continue;
            }
            int node = meterNode[cur];
            if (node < 0) continue;
            var t = taps[tapOf[node]];
            foreach (var q in PathFrom(node)) Push(q);
            double len = 0; for (int k = 0; k + 1 < path.Count; k++) len += RawPipe.Dist(path[k], path[k + 1]);
            links.Add(new NetRepair.MeterLink(m, t.Pipe, t.T, len, true, path));
        }
        foreach (var (node, from) in joinNode)
        {
            var path = new List<P2> { from };
            path.AddRange(PathFrom(node));
            joins.Add(path);
        }

        // 배수관에 붙은 자리(분기점)와 딸린 계량기 수
        var tapCount = new Dictionary<(int, long), (int Pipe, double T, int N)>();
        foreach (var l in links)
        {
            var key = (l.Pipe, (long)Math.Round(l.T * 100000));
            tapCount[key] = tapCount.TryGetValue(key, out var was) ? (was.Pipe, was.T, was.N + 1) : (l.Pipe, l.T, 1);
        }
        if (joined > 0) notes.Add($"끊긴 기존 급수관 {joined:N0}덩어리를 물길까지 이어 그림");
        if (detours > 0) notes.Add($"인입선 {detours:N0}개는 {(net.Forests.Count > 0 ? "건물 · 임목지를" : "건물을")} 피해 돌아감" + (blocked > 0 ? $" · {blocked:N0}개는 돌아갈 길을 못 찾아 곧게" : ""));
        if (crossCut > 0) notes.Add($"인입선 {crossCut:N0}개는 가는 길에 만난 급수관 · 배수관에 붙임");
        if (orphan > 0) notes.Add($"끊긴 기존 급수관 {orphan:N0}덩어리는 못 이음(둘레 {opt.MaxLead:0} m 안에 도로 · 배수관 없음)");
        if (shortBack > 0) notes.Add($"계량기 {shortBack:N0}개는 곧게 가면 건물에 걸리거나 멀어 길을 따라 감");
        if (shortCut > 0) notes.Add($"계량기 {shortCut:N0}개는 길로 가면 {DetourRatio:0}배 넘게 돌아가 가까운 배수관 쪽으로 곧게");
        if (farTied > 0) notes.Add($"외딴 계량기 {farTied:N0}개는 {FarReach:0} m 안의 가장 가까운 선에 붙임");
        if (noRoad > 0 && nn > 0) notes.Add($"계량기 {noRoad:N0}개는 도로로 못 이어 가장 가까운 배수관 쪽으로 붙임(가는 길에 만난 선 · 길이 있으면 거기에)");
        int lost = net.Meters.Count - links.Count;
        if (lost > 0) notes.Add($"계량기 {lost:N0}개는 못 붙임(둘레에 도로 · 배수관 없음)");
        return new Result(links, joins, tapCount.Values.Select(v => (v.Pipe, v.T, v.N)).ToList(), notes);
    }

    /// <summary>계단처럼 꺾인 칸 길을 곧게(양 끝은 지킴 · 벗어남 tol 안).</summary>
    private static List<P2> Straighten(List<P2> pts, double tol)
    {
        if (pts.Count <= 2) return pts;
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int A, int B)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            double worst = tol; int at = -1;
            double vx = pts[b].X - pts[a].X, vy = pts[b].Y - pts[a].Y, l2 = vx * vx + vy * vy;
            for (int k = a + 1; k < b; k++)
            {
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((pts[k].X - pts[a].X) * vx + (pts[k].Y - pts[a].Y) * vy) / l2, 0, 1);
                double d = RawPipe.Dist(pts[k], new P2(pts[a].X + vx * t, pts[a].Y + vy * t));
                if (d > worst) { worst = d; at = k; }
            }
            if (at < 0) continue;
            keep[at] = true; stack.Push((a, at)); stack.Push((at, b));
        }
        var res = new List<P2>();
        for (int k = 0; k < pts.Count; k++) if (keep[k]) res.Add(pts[k]);
        return res;
    }

    /// <summary>
    /// ★[JACK 1210] 건물 경계 색인 — 점이 든 건물 · 곧은 선이 건물을 지나는지 · 건물을 피해 가는 가장 짧은 길(1 m 칸 · 뒤에 곧게 폄).
    /// </summary>
    private sealed class BuildingIndex
    {
        private const double CellB = 25, Step = 1.0;
        private readonly List<(List<P2> Ring, double X0, double Y0, double X1, double Y1)> _polys = new();
        private readonly Dictionary<(long, long), List<int>> _cells = new();
        // ★[JACK 1211 «임목구간은 피해서»] 나무가 선 땅(임상도) — 면이 크고 꼭짓점이 많아 1 m 칸마다 한 번만 따져 기억한다(물어본 칸만).
        //   번호 = ForestBase + 차례(건물 번호와 안 겹침). 계량기 · 닿을 자리가 든 면은 건물처럼 지나도 된다.
        private const int ForestBase = 1 << 30;
        //   [독립 검토 1211 높음 2] 산 하나짜리 면은 꼭짓점이 수천 ~ 수만 — 면마다 «가로 띠(Band m) → 그 띠를 지나는 변»을 미리 나눠 두고 점 하나는 제 띠의 변만 본다.
        private const double Band = 4, OwnReach = 5;
        private readonly List<(List<(P2 A, P2 B)>?[] Bands, double X0, double Y0, double X1, double Y1)> _forest = new();
        private int _bFor = -1; private P2 _bAt;      // 닿을 자리가 든 숲 — 그 자리 둘레 OwnReach m 안에서만 지나도 됨(Route 가 채움)
        private readonly Dictionary<(long, long), List<int>> _fcells = new();
        private readonly Dictionary<(long, long), int> _fAt = new();
        private int ForestAt(P2 p)
        {
            if (_forest.Count == 0) return -1;
            var key = ((long)Math.Floor(p.X / Step), (long)Math.Floor(p.Y / Step));
            var c = new P2((key.Item1 + 0.5) * Step, (key.Item2 + 0.5) * Step);
            if (!_fcells.TryGetValue(((long)Math.Floor(c.X / CellB), (long)Math.Floor(c.Y / CellB)), out var l)) return -1;      // 숲이 없는 곳은 기억도 안 함
            if (_fAt.TryGetValue(key, out int got)) return got;
            int res = -1;
            foreach (int id in l)
            {
                var q = _forest[id];
                if (c.X < q.X0 || c.X > q.X1 || c.Y < q.Y0 || c.Y > q.Y1) continue;
                int bi = (int)Math.Floor((c.Y - q.Y0) / Band);
                if (bi < 0 || bi >= q.Bands.Length || q.Bands[bi] is not { } es) continue;
                bool inside = false;      // 모든 고리의 변을 한데 — 구멍 고리 안은 숲이 아님(짝홀)
                foreach (var (ea, eb) in es)
                    if ((ea.Y > c.Y) != (eb.Y > c.Y) && c.X < (eb.X - ea.X) * (c.Y - ea.Y) / (eb.Y - ea.Y) + ea.X) inside = !inside;
                if (inside) { res = ForestBase + id; break; }
            }
            _fAt[key] = res;
            return res;
        }
        public BuildingIndex(IReadOnlyList<RoadArea> buildings, IReadOnlyList<RoadArea>? forests = null, (double X0, double Y0, double X1, double Y1)? window = null)
        {
            foreach (var f in forests ?? Array.Empty<RoadArea>())
            {
                var rings = f.Rings.Where(r => r.Count >= 3).ToList();
                if (rings.Count == 0) continue;
                double x0 = rings.Min(r => r.Min(p => p.X)), x1 = rings.Max(r => r.Max(p => p.X)), y0 = rings.Min(r => r.Min(p => p.Y)), y1 = rings.Max(r => r.Max(p => p.Y));
                // 칸 등록은 계량기 둘레 창 안만(몇 km 짜리 면 하나가 칸 수십만 개를 만들지 않게)
                double cx0 = x0, cy0 = y0, cx1 = x1, cy1 = y1;
                if (window is { } w) { cx0 = Math.Max(x0, w.X0); cy0 = Math.Max(y0, w.Y0); cx1 = Math.Min(x1, w.X1); cy1 = Math.Min(y1, w.Y1); }
                if (cx0 > cx1 || cy0 > cy1) continue;
                var bands = new List<(P2 A, P2 B)>?[(int)Math.Floor((y1 - y0) / Band) + 1];
                foreach (var r in rings)
                    for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                    {
                        if (r[i].Y == r[j].Y) continue;      // 누운 변은 짝홀 셈에 안 들어감
                        int b0 = (int)Math.Floor((Math.Min(r[i].Y, r[j].Y) - y0) / Band), b1 = (int)Math.Floor((Math.Max(r[i].Y, r[j].Y) - y0) / Band);
                        for (int bi = Math.Max(0, b0); bi <= Math.Min(bands.Length - 1, b1); bi++) (bands[bi] ??= new()).Add((r[j], r[i]));
                    }
                int id = _forest.Count; _forest.Add((bands, x0, y0, x1, y1));
                for (long ix = (long)Math.Floor(cx0 / CellB); ix <= (long)Math.Floor(cx1 / CellB); ix++)
                    for (long iy = (long)Math.Floor(cy0 / CellB); iy <= (long)Math.Floor(cy1 / CellB); iy++)
                        (_fcells.TryGetValue((ix, iy), out var l) ? l : _fcells[(ix, iy)] = new()).Add(id);
            }
            foreach (var b in buildings)
            {
                if (b.Rings.Count == 0 || b.Rings[0].Count < 3) continue;
                var r = b.Rings[0];
                double x0 = r.Min(p => p.X), x1 = r.Max(p => p.X), y0 = r.Min(p => p.Y), y1 = r.Max(p => p.Y);
                int id = _polys.Count; _polys.Add((r, x0, y0, x1, y1));
                for (long ix = (long)Math.Floor(x0 / CellB); ix <= (long)Math.Floor(x1 / CellB); ix++)
                    for (long iy = (long)Math.Floor(y0 / CellB); iy <= (long)Math.Floor(y1 / CellB); iy++)
                        (_cells.TryGetValue((ix, iy), out var l) ? l : _cells[(ix, iy)] = new()).Add(id);
            }
        }
        private static bool In(List<P2> r, P2 p)
        {
            bool c = false;
            for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                if ((r[i].Y > p.Y) != (r[j].Y > p.Y) && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) c = !c;
            return c;
        }
        /// <summary>그 점이 든 건물(own 은 빼고) — 없으면 −1.</summary>
        private int Hit(P2 p, HashSet<int>? own)
        {
            if (_cells.TryGetValue(((long)Math.Floor(p.X / CellB), (long)Math.Floor(p.Y / CellB)), out var l))
                foreach (int id in l)
                {
                    var q = _polys[id];
                    if (p.X < q.X0 || p.X > q.X1 || p.Y < q.Y0 || p.Y > q.Y1 || (own != null && own.Contains(id))) continue;
                    if (In(q.Ring, p)) return id;
                }
            int f = ForestAt(p);
            if (f < 0 || (own != null && own.Contains(f))) return -1;
            if (f == _bFor && (p.X - _bAt.X) * (p.X - _bAt.X) + (p.Y - _bAt.Y) * (p.Y - _bAt.Y) <= OwnReach * OwnReach) return -1;
            return f;
        }
        /// <summary>그 점이 든 건물 — wall 이 있으면 벽에서 그 거리 안(벽에 붙은 계량기함)의 건물도.
        /// [독립 검토 1210] 벽 바깥 10 cm 의 계량기가 제 건물을 빙 돌지 않게.</summary>
        private void Owners(P2 p, HashSet<int> own, double wall = 0, bool forest = true)
        {
            int fo = forest ? ForestAt(p) : -1;
            if (fo >= 0) own.Add(fo);
            for (long ix = (long)Math.Floor((p.X - wall) / CellB); ix <= (long)Math.Floor((p.X + wall) / CellB); ix++)
                for (long iy = (long)Math.Floor((p.Y - wall) / CellB); iy <= (long)Math.Floor((p.Y + wall) / CellB); iy++)
                {
                    if (!_cells.TryGetValue((ix, iy), out var l)) continue;
                    foreach (int id in l)
                    {
                        var q = _polys[id];
                        if (p.X < q.X0 - wall || p.X > q.X1 + wall || p.Y < q.Y0 - wall || p.Y > q.Y1 + wall || own.Contains(id)) continue;
                        if (In(q.Ring, p)) { own.Add(id); continue; }
                        if (wall <= 0) continue;
                        var r = q.Ring;
                        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                        {
                            double vx = r[i].X - r[j].X, vy = r[i].Y - r[j].Y, l2 = vx * vx + vy * vy;
                            double t = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - r[j].X) * vx + (p.Y - r[j].Y) * vy) / l2, 0, 1);
                            double dx = p.X - (r[j].X + vx * t), dy = p.Y - (r[j].Y + vy * t);
                            if (dx * dx + dy * dy <= wall * wall) { own.Add(id); break; }
                        }
                    }
                }
        }
        private bool Clear(P2 a, P2 b, HashSet<int> own)
        {
            double len = RawPipe.Dist(a, b);
            int n = Math.Max(1, (int)Math.Ceiling(len / 0.4));
            for (int k = 1; k < n; k++) if (Hit(new P2(a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n), own) >= 0) return false;
            return true;
        }
        /// <summary>a → b 의 곧은 선이 건물 · 임목지(양 끝이 든 것은 빼고)에 걸리는가 — 길 찾기 없이 검사만.</summary>
        public bool Blocked(P2 a, P2 b)
        {
            if ((_polys.Count == 0 && _forest.Count == 0) || RawPipe.Dist(a, b) < 1e-6) return false;
            var own = new HashSet<int>(); Owners(a, own, 0.5); Owners(b, own, 0, forest: false);
            _bFor = ForestAt(b); _bAt = b;
            return !Clear(a, b, own);
        }
        /// <summary>a → b. hit = 곧은 선이 건물에 걸렸음 · failed = 돌아갈 길을 못 찾아 곧게 둠.</summary>
        public List<P2> Route(P2 a, P2 b, out bool hit, out bool failed)
        {
            hit = false; failed = false;
            var straight = new List<P2> { a, b };
            if ((_polys.Count == 0 && _forest.Count == 0) || RawPipe.Dist(a, b) < 1e-6) return straight;
            var own = new HashSet<int>(); Owners(a, own, 0.5); Owners(b, own, 0, forest: false);
            // [독립 검토 1211 중간 4] 계량기가 든 숲은 통째로 지나도 되지만(숲속 집), 닿을 자리가 든 숲은 그 자리 둘레 OwnReach m 만 —
            //   숲 가장자리의 길 칸 · 배수관 자리가 지도 오차로 숲 안에 잡혀도 산을 곧게 가로지르지 않게
            _bFor = ForestAt(b); _bAt = b;
            if (Clear(a, b, own)) return straight;
            hit = true;
            // 둘레 30 m 를 1 m 칸으로 — 건물(제 건물 빼고) 칸은 막힘
            double x0 = Math.Min(a.X, b.X) - 30, y0 = Math.Min(a.Y, b.Y) - 30, x1 = Math.Max(a.X, b.X) + 30, y1 = Math.Max(a.Y, b.Y) + 30;
            int nx = (int)Math.Ceiling((x1 - x0) / Step) + 1, ny = (int)Math.Ceiling((y1 - y0) / Step) + 1;
            // ★[JACK 1211 스샷 «건물 다 가로질러서 작성되는 급수관이 있어»] 긴 인입선(길을 버리고 가까운 배수관으로 곧게 가는 것 · 외딴 계량기 — 100 ~ 300 m)은
            //   찾을 칸 · 꺼내기 한도(9만 칸 · 1만 2천 번)에 걸려 «돌아갈 길 못 찾음 → 곧게»가 됐다 → 한도를 긴 선에 맞게 넓힘
            if ((long)nx * ny > 400_000) { failed = true; return straight; }
            P2 C(int v) => new(x0 + (v % nx) * Step, y0 + (v / nx) * Step);
            int Id(P2 p) => (int)Math.Round((p.Y - y0) / Step) * nx + (int)Math.Round((p.X - x0) / Step);
            var state = new sbyte[nx * ny];      // 0 = 모름 · 1 = 빈 땅 · 2 = 막힘
            bool Free(int v) { if (state[v] == 0) state[v] = (sbyte)(Hit(C(v), own) >= 0 ? 2 : 1); return state[v] == 1; }
            int s = Id(a), g = Id(b);
            if (s == g) return straight;
            state[s] = 1; state[g] = 1;
            int pops = 0;
            var dist = new double[nx * ny]; Array.Fill(dist, double.MaxValue);
            var from = new int[nx * ny]; Array.Fill(from, -1);
            var pq = new PriorityQueue<int, double>();
            dist[s] = 0; pq.Enqueue(s, RawPipe.Dist(a, b));
            P2 gb = C(g);
            while (pq.Count > 0)
            {
                int u = pq.Dequeue();
                if (u == g) break;
                if (++pops > 80_000) break;      // [독립 검토 1210] 꽉 막힌 곳에서 상자를 다 뒤지지 않게(1211: 긴 선에 맞게 1만 2천 → 8만)
                int ux = u % nx, uy = u / nx;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int vx = ux + dx, vy = uy + dy;
                        if (vx < 0 || vy < 0 || vx >= nx || vy >= ny) continue;
                        int v = vy * nx + vx;
                        if (!Free(v)) continue;
                        // 건물 모서리를 대각선으로 스치지 않게 — [독립 검토 1210] 두 옆 칸이 아니라 대각선의 가운데 점으로 본다(비스듬한 1 m 골목도 지나게)
                        if (dx != 0 && dy != 0 && Hit(new P2(x0 + (ux + dx * 0.5) * Step, y0 + (uy + dy * 0.5) * Step), own) >= 0) continue;
                        double nd = dist[u] + (dx != 0 && dy != 0 ? 1.41421356 : 1) * Step;
                        if (nd >= dist[v] - 1e-12) continue;
                        dist[v] = nd; from[v] = u;
                        pq.Enqueue(v, nd + RawPipe.Dist(C(v), gb));
                    }
            }
            if (from[g] < 0 && g != s) { failed = true; return straight; }
            var cells = new List<P2>();
            for (int v = g, guard = 0; v >= 0 && guard++ < nx * ny; v = from[v]) cells.Add(C(v));
            cells.Reverse();
            cells[0] = a; cells[^1] = b;
            // 곧게 폄: 건물에 안 걸리는 한 가장 먼 점까지 한 번에
            var res = new List<P2> { a };
            int i = 0;
            while (i < cells.Count - 1)
            {
                int j = cells.Count - 1;
                while (j > i + 1 && !Clear(cells[i], cells[j], own)) j--;
                res.Add(cells[j]); i = j;
            }
            return res;
        }
    }
}
