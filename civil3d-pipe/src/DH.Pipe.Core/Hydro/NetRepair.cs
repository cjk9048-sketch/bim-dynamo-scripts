using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>불러온 관 하나(꺾은선) — 도면의 선 또는 SHP 의 한 조각.</summary>
public sealed class RawPipe
{
    public List<P2> Pts { get; set; } = new();
    /// <summary>관경(mm · 속성에서). 0 = 모름.</summary>
    public double DiaMm { get; set; }
    public double Rough { get; set; } = 110;
    public bool Existing { get; set; } = true;
    /// <summary>원본(SHP 의 줄 번호 · 도면 객체 핸들 · 노선 이름).</summary>
    public string Source { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>여러 조각으로 된 도형(multi-part)에서 나눠 읽은 것인가.</summary>
    public bool FromMulti { get; set; }

    public double Length { get { double l = 0; for (int i = 0; i + 1 < Pts.Count; i++) l += Dist(Pts[i], Pts[i + 1]); return l; } }
    internal static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    public static double DistPublic(P2 a, P2 b) => Dist(a, b);
}

/// <summary>급수 계량기(점) — 수용가번호로 사용량 표와 잇는다. 신설 관의 수요점도 같은 꼴(번호 없이 수요량만).</summary>
public sealed class RawMeter
{
    public P2 At { get; set; }
    public string Key { get; set; } = "";
    /// <summary>수요량(L/s) — 사용량 표에서 찾아 넣거나 직접 넣은 값.</summary>
    public double Demand { get; set; }
    /// <summary>사용량 표에서 못 찾았는가.</summary>
    public bool NoUsage { get; set; }
}

/// <summary>도로(중심선 + 폭) — 급수관은 도로를 따라 놓이므로, 계량기를 «같은 도로의 배수관»에 잇는 데 쓴다.</summary>
public sealed class RoadLine
{
    public List<P2> Pts { get; set; } = new();
    public double Width { get; set; } = 8;
}

/// <summary>공급 점(배수지 · 수원) — 가장 가까운 절점이 수두 고정 점이 된다.</summary>
public sealed class RawSource
{
    public P2 At { get; set; }
    public double Head { get; set; }
    public string Label { get; set; } = "배수지";
}

/// <summary>불러온 관망 자료 한 벌(보정 전 · 후).</summary>
public sealed class RawNet
{
    public List<RawPipe> Pipes { get; } = new();
    public List<RawMeter> Meters { get; } = new();
    public List<RoadLine> Roads { get; } = new();
    public List<RawSource> Sources { get; } = new();
}

/// <summary>검사 종류 — 수자원공사 DrPipe «관망도 검증»의 검사를 본뜬 것(JACK 1202 스샷).</summary>
public enum NetCheck
{
    /// <summary>관 길이가 오차범위 이하.</summary>
    ShortPipe,
    /// <summary>도형이 겹쳐 입력됨.</summary>
    Duplicate,
    /// <summary>여러 조각으로 된 도형(multi-part) — 읽을 때 조각마다 나눴다.</summary>
    MultiPart,
    /// <summary>연결 자리에서 관이 안 나뉨(다른 관의 끝이 이 관의 가운데에 닿음).</summary>
    Unsplit,
    /// <summary>끝이 살짝 떨어짐(닿아야 할 것이 보정범위 안에서 벌어짐).</summary>
    Gap,
    /// <summary>가운데끼리 엇갈림(절점 없는 교차) — 이어진 것인지 사람이 정한다.</summary>
    Cross,
    /// <summary>독립 관로(큰 관망과 떨어진 작은 덩어리).</summary>
    Isolated,
    /// <summary>관경 없음.</summary>
    NoDia,
    /// <summary>계량기가 관에서 너무 멂.</summary>
    MeterFar,
}

public sealed record NetIssue(NetCheck Kind, int Pipe, P2 At, string Text, bool Fixable);

public sealed class RepairOptions
{
    /// <summary>오차범위(m) — 이보다 가까우면 같은 점 · 이보다 짧으면 길이 0.</summary>
    public double Tol { get; set; } = 0.01;
    /// <summary>보정범위(m) — 끝이 이 안에서 벌어져 있으면 붙인다(DrPipe «시설물 및 계량기 보정범위»).</summary>
    public double Gap { get; set; } = 1.0;
    /// <summary>독립 관로로 보는 덩어리의 관 수(이하).</summary>
    public int IsolatedMax { get; set; } = 5;
    /// <summary>계량기를 잇는 거리의 한도(m).</summary>
    public double MeterRange { get; set; } = 100;
    /// <summary>가운데끼리 엇갈린 곳도 잇는다(기본 = 잇지 않음 — 위아래로 지나가는 관일 수 있다).</summary>
    public bool JoinCross { get; set; }
}

/// <summary>
/// ★[JACK 1202 «관망해석은 관의 보정이 중요 — 기존 관망도에서 가져온 관은 여러 오류가 있어 자동으로 해결해야»]
/// 불러온 관망의 검증 · 자동 보정. 검사만(Check) 하거나, 고른 종류를 고친다(Fix). 고치는 차례:
///   겹친 도형 지우기 → 길이 0 지우기 → 벌어진 끝 붙이기 → 연결 자리에서 관 나누기 → (고르면) 엇갈린 곳 잇기 → 독립 관로 지우기.
/// </summary>
public static class NetRepair
{
    // ───────────────────────────────────────── 도형 도우미
    private static (P2 Q, double T, double D, int Seg) Project(RawPipe p, P2 a)
    {
        double best = double.MaxValue, bt = 0, acc = 0, total = p.Length;
        P2 bq = p.Pts[0]; int bseg = 0;
        for (int i = 0; i + 1 < p.Pts.Count; i++)
        {
            P2 s = p.Pts[i], e = p.Pts[i + 1];
            double dx = e.X - s.X, dy = e.Y - s.Y, l2 = dx * dx + dy * dy, l = Math.Sqrt(l2);
            double u = l2 < 1e-18 ? 0 : Math.Clamp(((a.X - s.X) * dx + (a.Y - s.Y) * dy) / l2, 0, 1);
            var q = new P2(s.X + dx * u, s.Y + dy * u);
            double d = RawPipe.Dist(a, q);
            if (d < best) { best = d; bq = q; bt = total > 0 ? (acc + l * u) / total : 0; bseg = i; }
            acc += l;
        }
        return (bq, bt, best, bseg);
    }

    private static (double X0, double Y0, double X1, double Y1) Box(RawPipe p)
        => (p.Pts.Min(q => q.X), p.Pts.Min(q => q.Y), p.Pts.Max(q => q.X), p.Pts.Max(q => q.Y));

    /// <summary>칸 격자 — 관의 네모가 걸친 칸마다 관 번호를 넣어 둔다(가까운 관만 견주려고).</summary>
    private sealed class Grid
    {
        private readonly Dictionary<(int, int), List<int>> _cells = new();
        private readonly double _size;
        public Grid(IReadOnlyList<RawPipe> pipes, double size)
        {
            _size = size;
            for (int i = 0; i < pipes.Count; i++)
            {
                if (pipes[i].Pts.Count < 2) continue;
                var b = Box(pipes[i]);
                for (int cx = Cell(b.X0); cx <= Cell(b.X1); cx++)
                    for (int cy = Cell(b.Y0); cy <= Cell(b.Y1); cy++)
                        (_cells.TryGetValue((cx, cy), out var l) ? l : _cells[(cx, cy)] = new()).Add(i);
            }
        }
        private int Cell(double v) => (int)Math.Floor(v / _size);
        public IEnumerable<int> Near(P2 p, double r)
        {
            var seen = new HashSet<int>();
            for (int cx = Cell(p.X - r); cx <= Cell(p.X + r); cx++)
                for (int cy = Cell(p.Y - r); cy <= Cell(p.Y + r); cy++)
                    if (_cells.TryGetValue((cx, cy), out var l)) foreach (int i in l) if (seen.Add(i)) yield return i;
        }
        public IEnumerable<int> Near(RawPipe p, double r)
        {
            var b = Box(p);
            var seen = new HashSet<int>();
            for (int cx = Cell(b.X0 - r); cx <= Cell(b.X1 + r); cx++)
                for (int cy = Cell(b.Y0 - r); cy <= Cell(b.Y1 + r); cy++)
                    if (_cells.TryGetValue((cx, cy), out var l)) foreach (int i in l) if (seen.Add(i)) yield return i;
        }
    }

    private static double CellSize(RawNet net) => Math.Clamp(net.Pipes.Count == 0 ? 50 : net.Pipes.Average(p => p.Length) * 2, 20, 500);

    /// <summary>끝점 묶기 — 오차범위 안의 끝점은 같은 절점. 돌려줌 = 관마다 (앞 절점, 뒤 절점) · 절점 자리.</summary>
    public static (List<(int A, int B)> Ends, List<P2> Nodes) Nodes(RawNet net, double tol)
    {
        var nodes = new List<P2>();
        var cells = new Dictionary<(long, long), List<int>>();
        double size = Math.Max(tol * 4, 0.05);
        int Find(P2 p)
        {
            long cx = (long)Math.Floor(p.X / size), cy = (long)Math.Floor(p.Y / size);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var l))
                        foreach (int i in l) if (RawPipe.Dist(nodes[i], p) <= tol) return i;
            nodes.Add(p);
            (cells.TryGetValue((cx, cy), out var c) ? c : cells[(cx, cy)] = new()).Add(nodes.Count - 1);
            return nodes.Count - 1;
        }
        var ends = new List<(int, int)>();
        foreach (var p in net.Pipes) ends.Add(p.Pts.Count >= 2 ? (Find(p.Pts[0]), Find(p.Pts[^1])) : (-1, -1));
        return (ends, nodes);
    }

    /// <summary>이어진 덩어리 — 관마다 덩어리 번호 · 덩어리마다 관 수.</summary>
    public static (int[] Comp, List<int> Sizes) Components(RawNet net, double tol)
    {
        var (ends, nodes) = Nodes(net, tol);
        var parent = Enumerable.Range(0, nodes.Count).ToArray();
        int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var (a, b) in ends) if (a >= 0) parent[Root(a)] = Root(b);
        var map = new Dictionary<int, int>();
        var comp = new int[net.Pipes.Count];
        var sizes = new List<int>();
        for (int i = 0; i < net.Pipes.Count; i++)
        {
            if (ends[i].A < 0) { comp[i] = -1; continue; }
            int r = Root(ends[i].A);
            if (!map.TryGetValue(r, out int c)) { c = sizes.Count; map[r] = c; sizes.Add(0); }
            comp[i] = c; sizes[c]++;
        }
        return (comp, sizes);
    }

    // ───────────────────────────────────────── 검사
    public static List<NetIssue> Check(RawNet net, RepairOptions o)
    {
        var res = new List<NetIssue>();
        var pipes = net.Pipes;
        var grid = new Grid(pipes, CellSize(net));
        for (int i = 0; i < pipes.Count; i++)
        {
            var p = pipes[i];
            if (p.Pts.Count < 2 || p.Length <= o.Tol) { res.Add(new(NetCheck.ShortPipe, i, p.Pts.Count > 0 ? p.Pts[0] : default, $"길이 {p.Length:0.###} m", true)); continue; }
            if (p.FromMulti) res.Add(new(NetCheck.MultiPart, i, p.Pts[0], "여러 조각 도형 — 조각마다 나눠 읽음", false));
            if (p.DiaMm < 1) res.Add(new(NetCheck.NoDia, i, Mid(p), "관경 없음", false));
        }
        // 겹친 도형: 양 끝 · 길이 · 가운데가 같다(방향은 어느 쪽이든)
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2) continue;
            foreach (int j in grid.Near(pipes[i].Pts[0], o.Tol))
                if (j > i && Same(pipes[i], pipes[j], o.Tol)) res.Add(new(NetCheck.Duplicate, j, Mid(pipes[j]), $"{i + 1}번 관과 겹침", true));
        }
        // 끝점: 다른 관의 가운데에 닿음(안 나뉨) · 살짝 벌어짐
        var (ends, nodes) = Nodes(net, o.Tol);
        var degree = new int[nodes.Count];
        foreach (var (a, b) in ends) { if (a >= 0) { degree[a]++; degree[b]++; } }
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2 || pipes[i].Length <= o.Tol) continue;
            for (int side = 0; side < 2; side++)
            {
                P2 e = side == 0 ? pipes[i].Pts[0] : pipes[i].Pts[^1];
                int node = side == 0 ? ends[i].A : ends[i].B;
                double bestGap = double.MaxValue; int gapPipe = -1; P2 gapAt = e;
                foreach (int j in grid.Near(e, o.Gap))
                {
                    if (j == i || pipes[j].Pts.Count < 2 || pipes[j].Length <= o.Tol) continue;
                    var pr = Project(pipes[j], e);
                    bool atEnd = RawPipe.Dist(pr.Q, pipes[j].Pts[0]) <= o.Tol || RawPipe.Dist(pr.Q, pipes[j].Pts[^1]) <= o.Tol;
                    if (pr.D <= o.Tol) { if (!atEnd) res.Add(new(NetCheck.Unsplit, j, pr.Q, $"{i + 1}번 관의 끝이 닿는데 안 나뉨", true)); }
                    else if (pr.D <= o.Gap && degree[node] == 1 && pr.D < bestGap) { bestGap = pr.D; gapPipe = j; gapAt = pr.Q; }
                }
                // 벌어진 끝: 어디에도 안 붙은 끝(막힌 끝)이 다른 관 곁에 있을 때만
                if (gapPipe >= 0) res.Add(new(NetCheck.Gap, i, e, $"끝이 {gapPipe + 1}번 관과 {bestGap:0.00} m 떨어짐", true));
            }
        }
        // 가운데끼리 엇갈림
        var crossed = new HashSet<int>();
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2) continue;
            foreach (int j in grid.Near(pipes[i], 0))
            {
                if (j <= i || pipes[j].Pts.Count < 2) continue;
                foreach (var x in Crossings(pipes[i], pipes[j], o.Tol)) { res.Add(new(NetCheck.Cross, i, x, $"{j + 1}번 관과 엇갈림(절점 없음)", o.JoinCross)); crossed.Add(i); crossed.Add(j); }
            }
        }
        // 독립 관로
        var (comp, sizes) = Components(net, o.Tol);
        if (sizes.Count > 1)
        {
            int main = sizes.IndexOf(sizes.Max());
            // 다른 관과 엇갈리는 덩어리는 «이어져야 할 것이 안 이어진 것»일 수 있다 → 저절로 지우지 않는다(목록에만)
            var crossComp = new HashSet<int>(crossed.Where(i => comp[i] >= 0).Select(i => comp[i]));
            for (int i = 0; i < pipes.Count; i++)
                if (comp[i] >= 0 && comp[i] != main && sizes[comp[i]] <= o.IsolatedMax)
                {
                    bool x = crossComp.Contains(comp[i]);
                    res.Add(new(NetCheck.Isolated, i, Mid(pipes[i]), $"독립 관로(관 {sizes[comp[i]]}개 덩어리)" + (x ? " — 다른 관과 엇갈림 · 이을지 확인" : ""), !x));
                }
        }
        // 계량기
        for (int m = 0; m < net.Meters.Count; m++)
        {
            double best = double.MaxValue;
            foreach (int j in grid.Near(net.Meters[m].At, o.MeterRange)) if (pipes[j].Pts.Count >= 2) best = Math.Min(best, Project(pipes[j], net.Meters[m].At).D);
            if (best > o.MeterRange) res.Add(new(NetCheck.MeterFar, -1, net.Meters[m].At, $"계량기 {net.Meters[m].Key} — {o.MeterRange:0} m 안에 관 없음", false));
        }
        return res;
    }

    private static P2 Mid(RawPipe p)
    {
        double half = p.Length / 2, acc = 0;
        for (int i = 0; i + 1 < p.Pts.Count; i++)
        {
            double l = RawPipe.Dist(p.Pts[i], p.Pts[i + 1]);
            if (acc + l >= half && l > 0) { double u = (half - acc) / l; return new P2(p.Pts[i].X + (p.Pts[i + 1].X - p.Pts[i].X) * u, p.Pts[i].Y + (p.Pts[i + 1].Y - p.Pts[i].Y) * u); }
            acc += l;
        }
        return p.Pts.Count > 0 ? p.Pts[0] : default;
    }

    private static bool Same(RawPipe a, RawPipe b, double tol)
    {
        if (b.Pts.Count < 2 || Math.Abs(a.Length - b.Length) > tol * 2) return false;
        bool fwd = RawPipe.Dist(a.Pts[0], b.Pts[0]) <= tol && RawPipe.Dist(a.Pts[^1], b.Pts[^1]) <= tol;
        bool rev = RawPipe.Dist(a.Pts[0], b.Pts[^1]) <= tol && RawPipe.Dist(a.Pts[^1], b.Pts[0]) <= tol;
        return (fwd || rev) && RawPipe.Dist(Mid(a), Mid(b)) <= tol * 2;
    }

    /// <summary>두 관이 가운데끼리 만나는 점들(어느 쪽의 끝점 곁도 아닌 곳).</summary>
    private static List<P2> Crossings(RawPipe a, RawPipe b, double tol)
    {
        var res = new List<P2>();
        for (int i = 0; i + 1 < a.Pts.Count; i++)
            for (int j = 0; j + 1 < b.Pts.Count; j++)
            {
                P2 p = a.Pts[i], r = new(a.Pts[i + 1].X - a.Pts[i].X, a.Pts[i + 1].Y - a.Pts[i].Y), q = b.Pts[j], s = new(b.Pts[j + 1].X - b.Pts[j].X, b.Pts[j + 1].Y - b.Pts[j].Y);
                double den = r.X * s.Y - r.Y * s.X;
                if (Math.Abs(den) < 1e-12) continue;
                double t = ((q.X - p.X) * s.Y - (q.Y - p.Y) * s.X) / den, u = ((q.X - p.X) * r.Y - (q.Y - p.Y) * r.X) / den;
                if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                var x = new P2(p.X + r.X * t, p.Y + r.Y * t);
                bool nearEnd = new[] { a.Pts[0], a.Pts[^1], b.Pts[0], b.Pts[^1] }.Any(e => RawPipe.Dist(e, x) <= tol);
                // 꺾은선의 안쪽 꼭짓점을 함께 쓰는 곳(같은 점에서 꺾임)은 이미 닿은 것으로 보지 않는다 — 절점이 없으므로 엇갈림이다
                if (!nearEnd && !res.Any(e => RawPipe.Dist(e, x) <= tol)) res.Add(x);
            }
        return res;
    }

    /// <summary>관을 그 점에서 둘로 나눈다(점이 끝 곁이면 안 나눈다). 뒤 토막을 목록 끝에 더한다.</summary>
    private static bool Split(RawNet net, int index, P2 at, double tol)
    {
        var p = net.Pipes[index];
        var pr = Project(p, at);
        if (RawPipe.Dist(pr.Q, p.Pts[0]) <= tol || RawPipe.Dist(pr.Q, p.Pts[^1]) <= tol) return false;
        var head = p.Pts.Take(pr.Seg + 1).ToList();
        if (RawPipe.Dist(head[^1], pr.Q) > 1e-9) head.Add(pr.Q); else head[^1] = pr.Q;
        var tail = new List<P2> { pr.Q };
        foreach (var q in p.Pts.Skip(pr.Seg + 1)) if (RawPipe.Dist(tail[^1], q) > 1e-9) tail.Add(q);
        if (head.Count < 2 || tail.Count < 2) return false;
        p.Pts = head;
        net.Pipes.Add(new RawPipe { Pts = tail, DiaMm = p.DiaMm, Rough = p.Rough, Existing = p.Existing, Source = p.Source, Label = p.Label, FromMulti = p.FromMulti });
        return true;
    }

    // ───────────────────────────────────────── 자동 보정
    /// <summary>고른 종류를 고친다. 돌려줌 = 종류마다 고친 수.</summary>
    public static Dictionary<NetCheck, int> Fix(RawNet net, RepairOptions o, IEnumerable<NetCheck>? kinds = null)
    {
        var want = new HashSet<NetCheck>(kinds ?? new[] { NetCheck.Duplicate, NetCheck.ShortPipe, NetCheck.Gap, NetCheck.Unsplit, NetCheck.Cross, NetCheck.Isolated });
        var done = new Dictionary<NetCheck, int>();
        void Count(NetCheck k, int n) { if (n > 0) done[k] = (done.TryGetValue(k, out int v) ? v : 0) + n; }

        if (want.Contains(NetCheck.Duplicate))
        {
            var kill = Check(net, o).Where(i => i.Kind == NetCheck.Duplicate).Select(i => i.Pipe).Distinct().OrderByDescending(i => i).ToList();
            foreach (int i in kill) net.Pipes.RemoveAt(i);
            Count(NetCheck.Duplicate, kill.Count);
        }
        if (want.Contains(NetCheck.ShortPipe))
            Count(NetCheck.ShortPipe, net.Pipes.RemoveAll(p => p.Pts.Count < 2 || p.Length <= o.Tol));
        if (want.Contains(NetCheck.Gap))
        {
            // 벌어진 끝을 가장 가까운 관 위의 점(끝점 곁이면 그 끝점)으로 옮긴다 — 그 뒤 «안 나뉨»이 그 자리에서 관을 나눈다
            int n = 0;
            foreach (var iss in Check(net, o).Where(i => i.Kind == NetCheck.Gap))
            {
                var p = net.Pipes[iss.Pipe];
                bool atStart = RawPipe.Dist(p.Pts[0], iss.At) <= RawPipe.Dist(p.Pts[^1], iss.At);
                P2 e = atStart ? p.Pts[0] : p.Pts[^1];
                double best = double.MaxValue; P2 to = e;
                for (int j = 0; j < net.Pipes.Count; j++)
                {
                    if (j == iss.Pipe || net.Pipes[j].Pts.Count < 2) continue;
                    var pr = Project(net.Pipes[j], e);
                    if (pr.D >= best || pr.D > o.Gap) continue;
                    best = pr.D; to = pr.Q;
                    // 끝점 곁이면 그 끝점으로(작은 토막이 생기지 않게)
                    foreach (var q in new[] { net.Pipes[j].Pts[0], net.Pipes[j].Pts[^1] }) if (RawPipe.Dist(q, pr.Q) <= o.Gap * 0.5 && RawPipe.Dist(q, e) <= o.Gap) to = q;
                }
                if (best > o.Gap) continue;
                if (atStart) p.Pts[0] = to; else p.Pts[^1] = to;
                n++;
            }
            Count(NetCheck.Gap, n);
            net.Pipes.RemoveAll(p => p.Length <= o.Tol);
        }
        if (want.Contains(NetCheck.Unsplit))
        {
            int n = 0;
            for (int pass = 0; pass < 50; pass++)
            {
                var list = Check(net, o).Where(i => i.Kind == NetCheck.Unsplit).ToList();
                if (list.Count == 0) break;
                int before = n;
                // 한 번에 관 하나씩만 나눈다(나누면 번호가 바뀌는 것은 없지만 같은 관의 다음 점은 뒤 토막에 있을 수 있다)
                foreach (var g in list.GroupBy(i => i.Pipe)) if (Split(net, g.Key, g.First().At, o.Tol)) n++;
                if (n == before) break;
            }
            Count(NetCheck.Unsplit, n);
        }
        if (want.Contains(NetCheck.Cross) && o.JoinCross)
        {
            int n = 0;
            for (int pass = 0; pass < 50; pass++)
            {
                var list = Check(net, o).Where(i => i.Kind == NetCheck.Cross).ToList();
                if (list.Count == 0) break;
                var first = list[0];
                int other = -1;
                for (int j = 0; j < net.Pipes.Count; j++) if (j != first.Pipe && net.Pipes[j].Pts.Count >= 2 && Project(net.Pipes[j], first.At).D <= o.Tol) { other = j; break; }
                bool a = Split(net, first.Pipe, first.At, o.Tol), b = other >= 0 && Split(net, other, first.At, o.Tol);
                if (!a && !b) break;
                n++;
            }
            Count(NetCheck.Cross, n);
        }
        if (want.Contains(NetCheck.Isolated))
        {
            var kill = Check(net, o).Where(i => i.Kind == NetCheck.Isolated && i.Fixable).Select(i => i.Pipe).Distinct().OrderByDescending(i => i).ToList();
            foreach (int i in kill) net.Pipes.RemoveAt(i);
            Count(NetCheck.Isolated, kill.Count);
        }
        return done;
    }

    // ───────────────────────────────────────── 수요 배분 · 관망 만들기
    /// <summary>계량기 하나가 붙은 자리.</summary>
    /// <param name="Path">급수관이 지나는 길(계량기 → 도로 → 도로를 따라 → 관). 도로를 못 쓴 것은 계량기 → 관의 곧은 선.</param>
    public sealed record MeterLink(int Meter, int Pipe, double T, double Distance, bool ByRoad, List<P2> Path);

    /// <summary>꺾은선 위에서 비율 t(0 ~ 1)인 점.</summary>
    public static P2 PointAt(RawPipe p, double t)
    {
        double total = p.Length, at = total * Math.Clamp(t, 0, 1), acc = 0;
        for (int k = 0; k + 1 < p.Pts.Count; k++)
        {
            double seg = RawPipe.Dist(p.Pts[k], p.Pts[k + 1]);
            if (acc + seg >= at - 1e-9 && seg > 0) { double u = (at - acc) / seg; return new P2(p.Pts[k].X + (p.Pts[k + 1].X - p.Pts[k].X) * u, p.Pts[k].Y + (p.Pts[k + 1].Y - p.Pts[k].Y) * u); }
            acc += seg;
        }
        return p.Pts[^1];
    }

    /// <summary>꺾은선의 ta ~ tb 사이(비율) 토막 — 그 사이의 꼭짓점을 따라간다(tb &lt; ta 면 거꾸로).</summary>
    private static List<P2> Sub(RawPipe p, double ta, double tb)
    {
        var res = new List<P2> { PointAt(p, ta) };
        double total = p.Length, acc = 0;
        var mids = new List<(double T, P2 P)>();
        for (int k = 0; k + 1 < p.Pts.Count; k++)
        {
            acc += RawPipe.Dist(p.Pts[k], p.Pts[k + 1]);
            if (k + 1 < p.Pts.Count - 1 && total > 0) mids.Add((acc / total, p.Pts[k + 1]));
        }
        double lo = Math.Min(ta, tb), hi = Math.Max(ta, tb);
        var inside = mids.Where(q => q.T > lo + 1e-9 && q.T < hi - 1e-9).Select(q => q.P).ToList();
        if (tb < ta) inside.Reverse();
        res.AddRange(inside);
        res.Add(PointAt(p, tb));
        return res;
    }

    /// <summary>
    /// ★[JACK 1202 «급수관은 도로를 따라 설치된다 — 도로경계를 참고해 따라와서 가장 가까운 배수관의 양 끝 절점에 배분»]
    /// 계량기마다 붙을 배수관을 고른다.
    ///   · 도로가 있으면: 계량기에서 가장 가까운 도로(앞 도로)를 찾고, 그 도로를 따라 놓인 관(도로 폭 안) 가운데 가장 가까운 것.
    ///     계량기에서 도로까지 + 도로를 따라 관 곁까지의 거리로 견준다(뒷집 너머 다른 도로의 관에 붙지 않게).
    ///   · 그런 관이 없거나 도로 자료가 없으면: 곧은 거리로 가장 가까운 관.
    /// </summary>
    public static List<MeterLink> LinkMeters(RawNet net, RepairOptions o)
    {
        var res = new List<MeterLink>();
        var pipes = net.Pipes;
        if (pipes.Count == 0) return res;
        var grid = new Grid(pipes, CellSize(net));
        var roadPipes = net.Roads.Select(r => new RawPipe { Pts = r.Pts }).ToList();
        for (int m = 0; m < net.Meters.Count; m++)
        {
            P2 at = net.Meters[m].At;
            int best = -1; double bestD = double.MaxValue, bestT = 0; bool byRoad = false;
            List<P2> path = new();
            // 앞 도로
            int road = -1; double roadD = double.MaxValue; (P2 Q, double T, double D, int Seg) rp = default;
            for (int r = 0; r < roadPipes.Count; r++)
            {
                if (roadPipes[r].Pts.Count < 2) continue;
                var pr = Project(roadPipes[r], at);
                if (pr.D < roadD) { roadD = pr.D; road = r; rp = pr; }
            }
            if (road >= 0 && roadD <= o.MeterRange)
            {
                double half = net.Roads[road].Width / 2 + 2.0, rlen = roadPipes[road].Length;
                foreach (int j in grid.Near(rp.Q, o.MeterRange))
                {
                    if (pipes[j].Pts.Count < 2) continue;
                    // 그 관에서 계량기에 가장 가까운 점이 앞 도로의 폭 안에 있어야 «그 도로의 관»
                    var pj = Project(pipes[j], at);
                    var onRoad = Project(roadPipes[road], pj.Q);
                    if (onRoad.D > half) continue;
                    double d = roadD + Math.Abs(onRoad.T - rp.T) * rlen + onRoad.D;
                    if (d < bestD)
                    {
                        bestD = d; best = j; bestT = pj.T; byRoad = true;
                        // 길: 계량기 → 앞 도로 → 도로를 따라 → 관
                        path = new List<P2> { at };
                        path.AddRange(Sub(roadPipes[road], rp.T, onRoad.T));
                        path.Add(pj.Q);
                    }
                }
            }
            if (best < 0)
                foreach (int j in grid.Near(at, o.MeterRange))
                {
                    if (pipes[j].Pts.Count < 2) continue;
                    var pj = Project(pipes[j], at);
                    if (pj.D < bestD) { bestD = pj.D; best = j; bestT = pj.T; path = new List<P2> { at, pj.Q }; }
                }
            if (best >= 0 && bestD <= o.MeterRange * (byRoad ? 3 : 1)) res.Add(new MeterLink(m, best, bestT, bestD, byRoad, path));
        }
        return res;
    }

    /// <summary>만든 관망 + 원본과의 짝(관망 관 → 불러온 관 번호 · 절점 → 자리).</summary>
    public sealed class Built
    {
        public HydroNet Net { get; } = new();
        public List<int> PipeOf { get; } = new();
        public List<MeterLink> Links { get; set; } = new();
        public List<string> Notes { get; } = new();
        public double DemandTotal { get; set; }
        public double DemandLost { get; set; }
        /// <summary>공급 점과 이어지지 않아 해석에서 뺀 관(불러온 관 번호) · 그 길이의 합.</summary>
        public List<int> Cut { get; } = new();
        public double CutLength { get; set; }
    }

    /// <summary>
    /// 보정한 자료로 해석용 관망을 만든다.
    ///   · 절점 = 관의 끝점(오차범위 안은 한 점) · 표고 = elevAt(자리) − depth(관 중심 깊이) — 지표면이 없으면 0
    ///   · 수요 = 계량기의 수요량을 붙은 관의 양 끝 절점에 나눔(가까운 쪽에 더 많이 — 관 위의 자리 비율)
    ///   · 공급 점 = 가장 가까운 절점을 수두 고정 점으로
    /// </summary>
    public static Built Build(RawNet raw, RepairOptions o, Func<P2, double?>? elevAt = null, double depth = 1.5)
    {
        var b = new Built();
        var (ends, nodes) = Nodes(raw, o.Tol);
        int noElev = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            double? g = elevAt?.Invoke(nodes[i]);
            if (g == null) noElev++;
            b.Net.Nodes.Add(new HydroNode { Id = "N" + (i + 1), X = nodes[i].X, Y = nodes[i].Y, Elev = (g ?? 0) - (g == null ? 0 : depth), Label = "N" + (i + 1) });
        }
        if (elevAt == null) b.Notes.Add("지표면 없음 → 절점 표고를 0 으로(압력 = 수두)");
        else if (noElev > 0) b.Notes.Add($"지표면 밖 절점 {noElev}곳 → 표고 0");
        int noDia = 0;
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            var p = raw.Pipes[i];
            if (ends[i].A < 0 || ends[i].A == ends[i].B || p.Length <= o.Tol) continue;
            if (p.DiaMm < 1) noDia++;
            b.Net.Pipes.Add(new HydroPipe
            {
                Id = "P" + (i + 1), From = "N" + (ends[i].A + 1), To = "N" + (ends[i].B + 1), Length = p.Length, DiaMm = p.DiaMm, Rough = p.Rough,
                Source = p.Source, Existing = p.Existing, Label = p.Label,
            });
            b.PipeOf.Add(i);
        }
        if (noDia > 0) b.Notes.Add($"관경 없는 관 {noDia}개 → 해석 불가(관경을 넣을 것)");
        // 수요
        b.Links = LinkMeters(raw, o);
        var linked = new HashSet<int>();
        foreach (var l in b.Links)
        {
            double q = raw.Meters[l.Meter].Demand;
            if (ends[l.Pipe].A < 0) continue;
            linked.Add(l.Meter);
            b.Net.Nodes[ends[l.Pipe].A].Demand += q * (1 - l.T);
            b.Net.Nodes[ends[l.Pipe].B].Demand += q * l.T;
            b.DemandTotal += q;
        }
        for (int m = 0; m < raw.Meters.Count; m++) if (!linked.Contains(m)) b.DemandLost += raw.Meters[m].Demand;
        int lost = raw.Meters.Count - linked.Count;
        if (lost > 0) b.Notes.Add($"관에 못 붙인 계량기 {lost}개(수요 {b.DemandLost:0.###} L/s 빠짐)");
        int noUse = raw.Meters.Count(m => m.NoUsage);
        if (noUse > 0) b.Notes.Add($"사용량 표에 없는 계량기 {noUse}개(수요 0)");
        // 공급 점
        foreach (var s in raw.Sources)
        {
            if (nodes.Count == 0) break;
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < nodes.Count; i++) { double d = RawPipe.Dist(nodes[i], s.At); if (d < bd) { bd = d; best = i; } }
            var n = b.Net.Nodes[best];
            n.Kind = HydroNodeKind.Reservoir; n.Head = s.Head; n.Label = s.Label;
            if (n.Demand > 0) { b.Notes.Add($"공급 점 {s.Label} 의 수요 {n.Demand:0.###} L/s 는 뺌"); b.DemandTotal -= n.Demand; n.Demand = 0; }
        }
        // ★[JACK 1202 스샷 «해석을 눌러도 결과를 볼 수 없어» — 끊긴 관이 몇 개만 있어도 해석 전체가 거절됐다]
        //   공급 점과 이어지지 않은 덩어리는 빼고 나머지를 해석한다(뺀 관 · 빠진 수요는 알림 — 고치려면 [검증] · [자동 보정]).
        if (raw.Sources.Count > 0 && b.Net.Pipes.Count > 0)
        {
            var adj = new Dictionary<string, List<string>>();
            foreach (var p in b.Net.Pipes)
            {
                (adj.TryGetValue(p.From, out var a1) ? a1 : adj[p.From] = new()).Add(p.To);
                (adj.TryGetValue(p.To, out var a2) ? a2 : adj[p.To] = new()).Add(p.From);
            }
            var seen = new HashSet<string>();
            var todo = new Stack<string>(b.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir).Select(n => n.Id));
            while (todo.Count > 0) { string id = todo.Pop(); if (!seen.Add(id)) continue; if (adj.TryGetValue(id, out var nb)) foreach (string q in nb) todo.Push(q); }
            double lostQ = 0;
            for (int i = b.Net.Pipes.Count - 1; i >= 0; i--)
            {
                if (seen.Contains(b.Net.Pipes[i].From)) continue;
                b.Cut.Add(b.PipeOf[i]); b.CutLength += b.Net.Pipes[i].Length;
                b.Net.Pipes.RemoveAt(i); b.PipeOf.RemoveAt(i);
            }
            foreach (var n in b.Net.Nodes.Where(n => !seen.Contains(n.Id))) lostQ += n.Demand;
            if (b.Cut.Count > 0)
            {
                b.DemandTotal -= lostQ; b.DemandLost += lostQ;
                b.Notes.Add($"공급 점과 안 이어진 관 {b.Cut.Count:N0}개({b.CutLength:N0} m · 수요 {lostQ:0.###} L/s)는 빼고 해석 → [검증] · [자동 보정]으로 이으면 함께 해석");
            }
        }
        // 관이 하나도 안 붙은 절점은 뺀다
        var used = new HashSet<string>(b.Net.Pipes.SelectMany(p => new[] { p.From, p.To }));
        b.Net.Nodes.RemoveAll(n => !used.Contains(n.Id));
        return b;
    }
}
