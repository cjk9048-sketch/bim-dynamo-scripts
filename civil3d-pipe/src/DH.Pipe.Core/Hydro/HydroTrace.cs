namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1204 «노드를 눌렀을 때 급수원을 추적 — 노드를 고르고 Shift 를 누른 채 휠을 올리면 배수지 쪽으로, 내리면 하류 쪽으로 · 그 관로들이 선택된 표시»]
/// 고른 절점에서 물이 흐르는 방향을 따라 관망을 한 칸씩 넓혀 간다(휠 한 칸 = 한 단).
/// <list type="bullet">
/// <item>상류(급수원 쪽): 그 절점으로 물이 «들어오는» 관을 거슬러 간다. 하류: 그 절점에서 물이 «나가는» 관을 따라간다.</item>
/// <item>흐름 방향 = 해석 결과의 유량 부호(+ = From → To · 지금 보는 시각). 유량이 거의 0 인 관은 물이 안 지나가므로 건너지 않는다.</item>
/// <item>해석 결과가 없으면: 급수원(배수지 · 탱크)에서 몇 관 떨어졌는지(가까운 쪽 = 상류)로 방향을 정한다. 닫힌 관(Closed)은 건너지 않는다.</item>
/// <item>배수지 · 탱크에 닿으면 그 너머로는 안 간다(상류 = 급수원을 찾음 · 하류 = 물이 들어가 멈추는 곳).</item>
/// </list>
/// </summary>
public static class HydroTrace
{
    /// <summary>이만큼보다 작은 유량은 «흐르지 않음»(EPANET 의 유량 단위 그대로).</summary>
    public const double FlowEps = 1e-6;

    public sealed class Walk
    {
        public string Origin { get; init; } = "";
        public bool Up { get; init; }
        /// <summary>해석 결과의 유량으로 방향을 정했는가(아니면 급수원 거리).</summary>
        public bool ByFlow { get; init; }
        public int Steps { get; internal set; }
        /// <summary>지난 관(차례대로) · 닿은 절점 · 닿은 급수원(배수지 · 탱크).</summary>
        public List<string> Pipes { get; } = new();
        public HashSet<string> Nodes { get; } = new(StringComparer.Ordinal);
        public List<string> Sources { get; } = new();
        /// <summary>더 갈 곳이 없다.</summary>
        public bool Done { get; internal set; }

        internal readonly HashSet<string> PipeSet = new(StringComparer.Ordinal);
        internal List<string> Frontier = new();
        internal Dictionary<string, List<HydroPipe>> Adj = new(StringComparer.Ordinal);
        internal Dictionary<string, double>? Flow;
        internal Dictionary<string, int>? Dist;
        internal HashSet<string> Source = new(StringComparer.Ordinal);
    }

    /// <summary>추적을 시작한다(아직 한 단도 안 감). <paramref name="flow"/> = 관 이름 → 유량(없으면 null — 급수원 거리로).</summary>
    public static Walk Start(HydroNet net, string origin, bool up, IReadOnlyDictionary<string, double>? flow)
    {
        var w = new Walk { Origin = origin, Up = up, ByFlow = flow != null };
        foreach (var n in net.Nodes) if (n.Kind == HydroNodeKind.Reservoir) w.Source.Add(n.Id);
        foreach (var p in net.Pipes)
        {
            if (p.From.Length == 0 || p.To.Length == 0 || p.From == p.To) continue;
            Add(w.Adj, p.From, p); Add(w.Adj, p.To, p);
        }
        if (flow != null) w.Flow = new Dictionary<string, double>(flow, StringComparer.Ordinal);
        else w.Dist = SourceDistance(net, w);
        w.Nodes.Add(origin);
        w.Frontier.Add(origin);
        return w;
    }

    private static void Add(Dictionary<string, List<HydroPipe>> adj, string node, HydroPipe p)
    {
        if (!adj.TryGetValue(node, out var list)) adj[node] = list = new List<HydroPipe>();
        list.Add(p);
    }

    /// <summary>급수원에서 몇 관 떨어졌나(열린 관만 · 닿지 않는 절점은 없음).</summary>
    private static Dictionary<string, int> SourceDistance(HydroNet net, Walk w)
    {
        var dist = new Dictionary<string, int>(StringComparer.Ordinal);
        var q = new Queue<string>();
        foreach (string s in w.Source) { dist[s] = 0; q.Enqueue(s); }
        while (q.Count > 0)
        {
            string a = q.Dequeue();
            if (!w.Adj.TryGetValue(a, out var list)) continue;
            foreach (var p in list)
            {
                if (IsClosed(p)) continue;
                string b = p.From == a ? p.To : p.From;
                if (dist.ContainsKey(b)) continue;
                dist[b] = dist[a] + 1;
                q.Enqueue(b);
            }
        }
        return dist;
    }

    private static bool IsClosed(HydroPipe p) => string.Equals(p.Status, "Closed", StringComparison.OrdinalIgnoreCase);

    /// <summary>한 단 넓힌다. 새로 지난 관의 수를 돌려준다(0 = 더 갈 곳 없음 → <see cref="Walk.Done"/>).</summary>
    public static int Step(Walk w)
    {
        if (w.Done) return 0;
        var next = new List<string>();
        int added = 0;
        foreach (string a in w.Frontier)
        {
            if (!w.Adj.TryGetValue(a, out var list)) continue;
            foreach (var p in list)
            {
                if (w.PipeSet.Contains(p.Id)) continue;
                string b = p.From == a ? p.To : p.From;
                if (!Goes(w, p, a, b)) continue;
                w.PipeSet.Add(p.Id); w.Pipes.Add(p.Id); added++;
                if (!w.Nodes.Add(b)) continue;
                if (w.Source.Contains(b)) { if (!w.Sources.Contains(b)) w.Sources.Add(b); continue; }      // 급수원 너머로는 안 간다
                next.Add(b);
            }
        }
        w.Frontier = next;
        if (added > 0) w.Steps++;
        if (added == 0 || next.Count == 0) w.Done = true;
        return added;
    }

    /// <summary>끝까지(급수원 · 하류 끝) 한 번에.</summary>
    public static void Run(Walk w, int maxSteps = 100000)
    {
        for (int i = 0; i < maxSteps && !w.Done; i++) Step(w);
    }

    /// <summary>관 p 를 a 에서 b 쪽으로 건너도 되는가(상류 = 물이 b → a 로 · 하류 = a → b 로 흐름).</summary>
    private static bool Goes(Walk w, HydroPipe p, string a, string b)
    {
        if (w.Flow != null)
        {
            if (!w.Flow.TryGetValue(p.Id, out double f) || Math.Abs(f) <= FlowEps) return false;
            bool aToB = p.From == a ? f > 0 : f < 0;      // 물이 a → b 로 흐르는가
            return w.Up ? !aToB : aToB;
        }
        if (IsClosed(p) || w.Dist == null) return false;
        if (!w.Dist.TryGetValue(a, out int da) || !w.Dist.TryGetValue(b, out int db)) return false;
        return w.Up ? db < da : db > da;
    }
}
