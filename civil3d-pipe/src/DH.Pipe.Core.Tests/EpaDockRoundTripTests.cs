using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;
using Xunit.Abstractions;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// ★[검토 1206 보통 3 · L14] 받기의 «지운 관 잘라 내기 + 분기 자리 남기기 + 이름 맞추기(Reconcile)»와 관 위 넣기(나누기 + 이름 맞추기)를
/// 관 자료 수준에서 EpaDockLink 와 같은 규칙으로 흉내 내어 무작위로 섞어 돌리고, 다시 보낸 관망의 이름 · 모양 = EPANET 의 것인지 본다(검토자 재현 071b 를 옮김).
/// 전: 분기 자리가 안 잘린 줄기에서 가지를 지우면 분기 절점과 뒤 토막이 사라짐(359/1612) · 관 위 넣기 뒤 다른 토막 이름이 바뀜(354/1569).
/// </summary>
public class EpaDockRoundTripTests
{
    private readonly ITestOutputHelper _o;
    public EpaDockRoundTripTests(ITestOutputHelper o) => _o = o;
    static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    sealed class Proj
    {
        public List<RawPipe> Pipes = new();
        public List<RawSource> Sources = new();
        public List<P2> Loose = new();
        public NodeBook Book = new();
        public HydroNames Names = new() { Epanet = true };
        public int NextUid = 1;
        public RawNet ToRaw() { var n = new RawNet { NextUid = NextUid }; n.Pipes.AddRange(Pipes); n.Sources.AddRange(Sources); n.EnsureUids(); NextUid = n.NextUid; return n; }
        public RawPipe? RawOf(string id)
        {
            string inner = Names.InnerOf(id, false);
            if (!inner.StartsWith("P")) return null;
            string uid = inner[1..];
            return Pipes.FirstOrDefault(q => q.Uid == uid) ?? (uid.LastIndexOf('_') is int c and > 0 ? Pipes.FirstOrDefault(q => q.Uid == uid[..c]) : null);
        }
    }
    record ELink(string Id, string N1, string N2, List<P2> Pts);
    sealed class ENet { public Dictionary<string, P2> Nodes = new(); public Dictionary<string, ELink> Links = new(); }

    static readonly RepairOptions O = new() { SplitStored = true };

    // 다시 보내기(Prepare 의 Rebuild + 이름 붙이기)
    static ENet Send(Proj p, out bool dup)
    {
        var raw = NetRepair.Join(p.ToRaw(), Array.Empty<RawPipe>(), O);
        var b = NetRepair.Build(raw, O, null, 1.5, p.Book, keepCut: true);
        var pos = b.Net.Nodes.ToDictionary(n => n.Id, n => new P2(n.X, n.Y));
        var loose = new Dictionary<string, P2>();
        var used = new HashSet<string>(b.Net.Nodes.Select(n => n.Id));
        foreach (var q in p.Loose) { string id = "N" + p.Book.At(q, O.Tol); if (!used.Contains(id)) loose[id] = q; }
        var nmap = p.Names.Apply(b.Net, loose.Keys.Where(k => p.Names.Map.ContainsKey(k)).Select(k => p.Names.Map[k]));
        var e = new ENet();
        dup = false;
        foreach (var (inner, id) in nmap) if (!e.Nodes.TryAdd(id, pos[inner])) dup = true;
        var nodeNames = new HashSet<string>(e.Nodes.Keys);
        foreach (var (inner, q) in loose) { string id = p.Names.Ensure(inner, 0, nodeNames); if (!e.Nodes.TryAdd(id, q)) dup = true; }
        for (int k = 0; k < b.Net.Pipes.Count; k++)
        {
            var hp = b.Net.Pipes[k];
            var pts = raw.Pipes[b.PipeOf[k]].Pts.ToList();
            if (!e.Links.TryAdd(hp.Id, new ELink(hp.Id, hp.From, hp.To, pts))) dup = true;
        }
        return e;
    }

    // 받기 ⓔ(도면 선이 아닌 관) — 그 관이 든 저장 토막에서 그 구간을 빼고 남은 조각만
    static List<List<P2>> Remains(List<P2> pts, List<(double A, double B)> gone, double tol)
    {
        double len = ShapeEdit.PathLen(pts);
        var keep = new List<(double A, double B)>(); double at = 0;
        foreach (var (a, b) in gone.Select(x => (Math.Max(0, Math.Min(x.A, x.B)), Math.Min(len, Math.Max(x.A, x.B)))).OrderBy(x => x.Item1))
        { if (a - at > tol) keep.Add((at, a)); at = Math.Max(at, b); }
        if (len - at > tol) keep.Add((at, len));
        return keep.Select(k => ShapeEdit.Sub(pts, k.A, k.B)).ToList();
    }
    static string? Delete(Proj p, ENet cur, ENet want, string id)
    {
        var l = cur.Links[id];
        var host = p.RawOf(id);
        if (host == null) return "관 자료에서 못 찾음";
        double tol2 = 0.02;
        P2 lm = NetRepair.PointAt(new RawPipe { Pts = l.Pts }, 0.5), la = l.Pts[0], lb = l.Pts[^1];
        var m = ShapeEdit.Locate(host.Pts, lm); var a = ShapeEdit.Locate(host.Pts, la); var c = ShapeEdit.Locate(host.Pts, lb);
        if (m.Off > 1.02 || a.Off > 1.02 || c.Off > 1.02) return "자리 못 찾음";
        var rest = Remains(host.Pts, new() { (a.Sta, c.Sta) }, tol2);
        if (rest.Count == 0) { p.Pipes.Remove(host); }
        else
        {
            for (int i = 0; i < rest.Count; i++)
            {
                var part = i == 0 ? host : new RawPipe { DiaMm = host.DiaMm, Rough = host.Rough, Existing = true, Source = host.Source, Parent = host.Parent.Length > 0 ? host.Parent : host.Uid };
                part.Pts = rest[i];
                if (i > 0) p.Pipes.Add(part);
            }
        }
        string inner = p.Names.InnerOf(id, false);
        if (inner != id) p.Names.Forget(inner);
        // ★[검토 1206 보통 3] 지운 관의 끝 절점이 받은 관망에서 아직 관이 붙어 있는데 어느 관 자료 토막의 끝도 아니면 그 자리에서 나눔(PullShape 와 같은 규칙)
        foreach (string nid in new[] { l.N1, l.N2 })
        {
            if (!want.Links.Values.Any(x => x.N1 == nid || x.N2 == nid) || !want.Nodes.TryGetValue(nid, out var q)) continue;
            if (p.Pipes.Any(x => Dist(x.Pts[0], q) <= tol2 || Dist(x.Pts[^1], q) <= tol2)) continue;
            var host2 = p.Pipes.FirstOrDefault(x => { var lc = ShapeEdit.Locate(x.Pts, q); return lc.Off <= tol2 && lc.Sta > tol2 && lc.Sta < ShapeEdit.PathLen(x.Pts) - tol2; });
            if (host2 == null) continue;
            var st = p.ToRaw();
            int idx = st.Pipes.IndexOf(host2);
            if (idx >= 0 && NetRepair.SplitAt(st, idx, q, O.Tol)) { p.Pipes = st.Pipes.ToList(); p.NextUid = Math.Max(p.NextUid, st.NextUid); }
        }
        return null;
    }

    // 이름 맞추기(Reconcile) — 자리로 받은 관망과 짝
    static void Reconcile(Proj p, ENet back)
    {
        var raw = NetRepair.Join(p.ToRaw(), Array.Empty<RawPipe>(), O);
        var built = NetRepair.Build(raw, O, null, 1.5, p.Book, keepCut: true);
        double tol = 0.011;
        string? NodeAt(P2 q) { string? best = null; double bd = tol; foreach (var (id, at) in back.Nodes) { double d = Dist(at, q); if (d <= bd) { bd = d; best = id; } } return best; }
        var nodeName = new Dictionary<string, string>();
        foreach (var n in built.Net.Nodes) if (NodeAt(new P2(n.X, n.Y)) is string bid) nodeName[n.Id] = bid;
        foreach (var q in p.Loose) { string inner = "N" + p.Book.At(q, O.Tol); if (!nodeName.ContainsKey(inner) && NodeAt(q) is string bid) nodeName[inner] = bid; }
        static (string, string) Key(string x, string y) => string.CompareOrdinal(x, y) <= 0 ? (x, y) : (y, x);
        var byEnds = new Dictionary<(string, string), List<string>>();
        foreach (var (id, e) in back.Links) { var k = Key(e.N1, e.N2); if (!byEnds.TryGetValue(k, out var bl)) byEnds[k] = bl = new(); bl.Add(id); }
        var linkName = new Dictionary<string, string>(); var taken = new HashSet<string>();
        for (int k = 0; k < built.Net.Pipes.Count; k++)
        {
            var hp = built.Net.Pipes[k];
            if (!nodeName.TryGetValue(hp.From, out var bf) || !nodeName.TryGetValue(hp.To, out var bt) || !byEnds.TryGetValue(Key(bf, bt), out var cands)) continue;
            var ok = cands.Where(c => !taken.Contains(c)).ToList();
            if (ok.Count == 0) continue;
            string pick = ok[0];
            if (ok.Count > 1) { var mid = NetRepair.PointAt(raw.Pipes[built.PipeOf[k]], 0.5); pick = ok.OrderBy(c => Dist(NetRepair.PointAt(new RawPipe { Pts = back.Links[c].Pts }, 0.5), mid)).First(); }
            taken.Add(pick); linkName[hp.Id] = pick;
        }
        void Name(Dictionary<string, string> want, bool node)
        {
            foreach (var (inner, bid) in want)
            {
                if (p.Names.Of(inner) == bid) continue;
                string holder = p.Names.InnerOf(bid, node);
                if (holder != bid && holder != inner) p.Names.Forget(holder);
                p.Names.Set(inner, bid);
            }
        }
        Name(nodeName, true); Name(linkName, false);
    }

    static string Cmp(ENet want, ENet got)
    {
        var bad = new List<string>();
        foreach (var (id, q) in want.Nodes) if (!got.Nodes.TryGetValue(id, out var g) || Dist(g, q) > 0.011) bad.Add("절점 " + id);
        foreach (var id in got.Nodes.Keys) if (!want.Nodes.ContainsKey(id)) bad.Add("새 절점 " + id);
        foreach (var (id, l) in want.Links)
        {
            if (!got.Links.TryGetValue(id, out var g)) { bad.Add("관 없음 " + id); continue; }
            var w = new[] { l.N1, l.N2 }.OrderBy(s => s, StringComparer.Ordinal); var h = new[] { g.N1, g.N2 }.OrderBy(s => s, StringComparer.Ordinal);
            if (!w.SequenceEqual(h)) bad.Add($"관 끝 {id}");
        }
        foreach (var id in got.Links.Keys) if (!want.Links.ContainsKey(id)) bad.Add("새 관 " + id);
        return string.Join(", ", bad.Take(6));
    }

    static string Dump(ENet e) => string.Join(" ", e.Links.OrderBy(k => k.Key).Select(kv => $"{kv.Key}[{kv.Value.N1}-{kv.Value.N2}]")) + " | " + string.Join(" ", e.Nodes.OrderBy(k => k.Key).Select(kv => $"{kv.Key}@{kv.Value.X:0.#},{kv.Value.Y:0.#}"));
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 지우기_넣기_이름바꾸기_섞어_무작위_왕복(bool precut)
    {
        var fails = new int[3]; var tries = new int[3];
        var rnd = new Random(1206);
        int runs = 1500, steps = 0, badRuns = 0, dupRuns = 0, skipped = 0;
        var first = new List<string>();
        for (int r = 0; r < runs; r++)
        {
            var p = new Proj();
            // 줄기(계단) + 가지(줄기 토막 가운데에서) — 모두 도면 선이 아닌 관(SHP)
            double x = 0, y = 0; int k = rnd.Next(2, 6); var trunk = new List<RawPipe>();
            for (int i = 0; i < k; i++)
            {
                var a = new P2(x, y); if (rnd.Next(2) == 0) x += 100; else y += 100;
                var pp = new RawPipe { Pts = new() { a, new(x, y) }, DiaMm = 200, Rough = 110, Existing = true, Source = "SHP:" + i };
                if (rnd.Next(3) == 0) pp.Pts.Reverse();
                trunk.Add(pp); p.Pipes.Add(pp);
            }
            int nb = rnd.Next(1, 4);
            for (int j = 0; j < nb; j++)
            {
                var t = trunk[rnd.Next(trunk.Count)];
                double f = 0.2 + 0.6 * rnd.NextDouble();
                var at = NetRepair.PointAt(t, f);
                var br = new RawPipe { Pts = new() { new(Math.Round(at.X, 3), Math.Round(at.Y, 3)), new(Math.Round(at.X, 3) + 37 + j, Math.Round(at.Y, 3) - 53 - j) }, DiaMm = 150, Rough = 110, Existing = true, Source = "SHP:B" + j };
                br.Pts[0] = at;
                p.Pipes.Add(br);
            }
            p.Sources.Add(new RawSource { At = new P2(0, 0), Head = 100, Label = "R" });
            if (precut)
            {
                // 도면 선 + 자동 분할 켬처럼: 분기 자리에서 저장 관을 실제로 나눔(CutTees — JoinPlan 의 이름)
                var st = p.ToRaw();
                var (plan, book) = NetRepair.JoinPlan(st, Array.Empty<RawPipe>(), O);
                foreach (var (j, spots) in plan.OrderByDescending(kv => kv.Key))
                    foreach (var (at, name) in spots) NetRepair.SplitAt(st, j, at, O.Tol, name);
                p.Pipes = st.Pipes.ToList(); p.NextUid = Math.Max(p.NextUid, st.NextUid);
            }
            var cur = Send(p, out bool dup0);
            if (dup0) { dupRuns++; continue; }
            string why = "";
            for (int s = 0; s < 4 && why.Length == 0; s++)
            {
                int op = rnd.Next(3); tries[op]++;
                var ids = cur.Links.Keys.ToList();
                if (ids.Count == 0) break;
                string id = ids[rnd.Next(ids.Count)];
                ENet want;
                if (op == 0)
                {
                    // EPANET 에서 관 지움 → 받기(잘라 냄 + 홀로 남은 절점은 떨어진 절점) → 이름 맞추기 → 다시 보냄
                    want = new ENet { Nodes = new(cur.Nodes), Links = new(cur.Links) }; want.Links.Remove(id);
                    string? f = Delete(p, cur, want, id);
                    if (f != null) { skipped++; continue; }
                    var linked = new HashSet<string>(want.Links.Values.SelectMany(l => new[] { l.N1, l.N2 }));
                    foreach (var (nid, q) in want.Nodes) if (!linked.Contains(nid) && !p.Loose.Any(l => Dist(l, q) <= 0.011)) p.Loose.Add(q);
                    Reconcile(p, want);
                }
                else if (op == 1)
                {
                    // EPANET 에서 관 이름 바꿈 → 이름 짝만
                    string nw = "X" + r + "_" + s;
                    want = new ENet { Nodes = new(cur.Nodes), Links = new(cur.Links) };
                    var l = want.Links[id]; want.Links.Remove(id); want.Links[nw] = l with { Id = nw };
                    p.Names.Set(p.Names.InnerOf(id, false), nw);
                    Reconcile(p, want);
                }
                else
                {
                    // 관 위 넣기(절점) — 캐드가 나누고 다시 보냄: 이름은 캐드가 매김(견줄 것 = 겹침 · 남은 관 이름 그대로)
                    var host = p.RawOf(id);
                    if (host == null) { skipped++; continue; }
                    var l = cur.Links[id];
                    var at = NetRepair.PointAt(new RawPipe { Pts = l.Pts }, 0.3 + 0.4 * rnd.NextDouble());
                    var stored = p.ToRaw();
                    int idx = stored.Pipes.IndexOf(host);
                    if (!NetRepair.SplitAt(stored, idx, at, O.Tol)) { skipped++; continue; }
                    p.Pipes = stored.Pipes.ToList(); p.NextUid = Math.Max(p.NextUid, stored.NextUid);
                    Reconcile(p, cur);      // ★[검토 1206 L14] 저장 전에 지금 EPANET 관망과 이름 맞추기(EpaDockLink.KeepNames)
                    var after = Send(p, out bool dA);
                    if (dA) { why = "관 위 넣기 뒤 이름 겹침"; break; }
                    foreach (var (lid, ll) in cur.Links) if (lid != id && !after.Links.ContainsKey(lid)) { why = $"관 위 넣기 뒤 다른 관 이름 바뀜 {lid}"; if (first.Count < 2) { _o.WriteLine($"[run {r} 넣기] 나눈 관 {id} @ {at.X:0.#},{at.Y:0.#}"); _o.WriteLine("  cur   " + Dump(cur)); _o.WriteLine("  after " + Dump(after)); } break; }
                    cur = after; steps++;
                    continue;
                }
                steps++;
                var got = Send(p, out bool d);
                if (d) { why = $"이름 겹침(op {op})"; break; }
                string c = Cmp(want, got);
                if (c.Length > 0) { why = $"op {op} {id}: {c}"; if (first.Count < 2) { _o.WriteLine($"[run {r}] 지운/바꾼 {id} · 저장 관 {string.Join(" | ", p.Pipes.Select(q => q.Uid + "/" + q.Parent + ":" + string.Join(">", q.Pts.Select(t => $"{t.X:0.#},{t.Y:0.#}"))))}"); _o.WriteLine("  cur  " + Dump(cur)); _o.WriteLine("  want " + Dump(want)); _o.WriteLine("  got  " + Dump(got)); } break; }
                cur = got;
            }
            if (why.Length > 0) { badRuns++; fails[why.StartsWith("op 0") ? 0 : why.StartsWith("op 1") ? 1 : 2]++; if (first.Count < 8) first.Add($"run {r}: {why}"); }
        }
        foreach (var f in first) _o.WriteLine(f);
        _o.WriteLine($"precut={precut} · 시도(지우기 {tries[0]} · 이름 {tries[1]} · 넣기 {tries[2]}) · 어긋남(지우기 {fails[0]} · 이름 {fails[1]} · 넣기 {fails[2]})");
        _o.WriteLine($"runs {runs} · 단계 {steps} · 어긋난 run {badRuns} · 처음 겹침 {dupRuns} · 건너뜀 {skipped}");
        Assert.Equal(0, badRuns);
    }
}
