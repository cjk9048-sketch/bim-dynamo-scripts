using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// ★[검토 1205 높음 «같은 관 이름(EPANET 링크 ID)이 둘»] 연동이 분기 자리에서 캐드 선을 자르며 저장 자료에 남긴 «번호_차례»(CutTees)와
/// 관망을 만들 때 Join ② 가 붙이는 «번호_차례»가 겹쳐 치명 «관 이름 겹침»이 나던 것 — 저장 자료가 그 꼴로 남는 모든 길(연동 첫 보내기 뒤 신설 노선 ·
/// 되돌리기 뒤 첫 보내기 · 연동이 아닌 [INP 생성] · [다시 보내기] · 다른 도면 · 자르기가 예외로 빠진 길)은 결국 같은 Join 이라 여기서 잰다.
/// </summary>
public class JoinUidTests
{
    private static RawPipe Pp(string uid, string src, params (double X, double Y)[] v) =>
        new() { Uid = uid, Source = src, DiaMm = 200, Rough = 110, Pts = v.Select(q => new P2(q.X, q.Y)).ToList() };

    private static RawPipe Route(string uid, params (double X, double Y)[] v) { var r = Pp(uid, "ROUTE", v); r.Existing = false; return r; }

    /// <summary>관망을 만들어 관 이름 · 치명 오류(이름 겹침)를 돌려준다.</summary>
    private static (List<HydroPipe> Pipes, List<string> Fatal) Build(RawNet stored, IEnumerable<RawPipe> routes, bool splitStored = true)
    {
        var o = new RepairOptions { SplitStored = splitStored };
        var b = NetRepair.Build(NetRepair.Join(stored, routes, o), o, null, 1.5);
        return (b.Net.Pipes, b.Net.Validate().Where(i => i.Fatal).Select(i => i.Where + ":" + i.Text).ToList());
    }

    private static void Unique(List<HydroPipe> pipes, List<string> fatal)
    {
        Assert.Equal(pipes.Count, pipes.Select(p => p.Id).Distinct().Count());
        Assert.DoesNotContain(fatal, f => f.Contains("관 이름 겹침"));
    }

    /// <summary>연동 첫 보내기에서 A(0~200)를 분기 B 자리 80 에서 자른 뒤의 저장 자료: 5 [0~80] · 5_1 [80~200](뒤 토막 = 새 선) · B(6).</summary>
    private static RawNet AfterCut()
    {
        var n = new RawNet { NextUid = 10 };
        n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (80, 0)));
        n.Pipes.Add(Pp("5_1", "DWG:A2", (80, 0), (200, 0)));
        n.Pipes.Add(Pp("6", "DWG:B", (80, 0), (80, -50)));
        n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        return n;
    }

    [Fact]
    public void 연동_첫_보내기로_자른_뒤_신설_노선이_닿아도_관_이름이_안_겹친다()
    {
        // 검토 재현: 노선 끝이 5 의 30 에 닿음 → 전: P5[0~30] · P5_1[80~200] · P5_1[30~80] → 치명 «P5_1 관 이름 겹침»
        var (pipes, fatal) = Build(AfterCut(), new[] { Route("R1_0", (30, 0), (30, 50)) });
        Unique(pipes, fatal);
        // 저장 자료의 이름(P5_1 = 80~200)은 그대로 · 새로 나뉜 토막은 꼬리 번호 다음(P5_2)
        Assert.Contains(pipes, p => p.Id == "P5_1");
        Assert.Contains(pipes, p => p.Id == "P5_2");
        Assert.Contains(pipes, p => p.Id == "P5");
    }

    [Fact]
    public void 되돌리기_뒤_자르지_않은_보내기_연동_아닌_보내기_다른_도면도_안_겹친다()
    {
        // 이미 한 번 잘린 A(5 · 5_1) · 그사이 D 의 끝이 5 의 30 에 놓임 — 자르기 없이 Join 이 5 를 나눔(SplitStored = 자동 분할 켬 · 연동과 무관)
        var s = AfterCut();
        s.Pipes.Add(Pp("7", "DWG:D", (30, 0), (30, -40)));
        var (pipes, fatal) = Build(s, Array.Empty<RawPipe>());
        Unique(pipes, fatal);
        Assert.Equal(5, pipes.Count);
    }

    [Fact]
    public void 앞뒤_토막이_함께_나뉘어도_모두_다른_이름()
    {
        // 5 는 30 에서 · 5_1 은 150 에서 나뉨 → 5 · 5_2 · 5_1 · 5_1_1
        var s = AfterCut();
        s.Pipes.Add(Pp("7", "DWG:D", (30, 0), (30, -40)));
        s.Pipes.Add(Pp("8", "DWG:E", (150, 0), (150, 40)));
        var (pipes, fatal) = Build(s, Array.Empty<RawPipe>());
        Unique(pipes, fatal);
        Assert.Contains(pipes, p => p.Id == "P5_2");
        Assert.Contains(pipes, p => p.Id == "P5_1_1");
    }

    [Fact]
    public void 여러_자리에서_나뉘고_일부만_겹치면_겹친_번호만_건너뛰고_늘_같은_이름()
    {
        // 저장 자료에 5 · 5_2 가 있음(5_1 은 지워짐) · 5 가 100 · 200 두 자리에서 나뉨 → 처음 이름 5_1 · 5_2 가운데 5_2 가 겹침 → 5_1 · 5_3
        // ★[검토 1205 보통 2] 겹친 번호만 건너뜀(전: 가장 큰 꼬리 번호 다음부터 5_3 · 5_4) — 몇 자리만 잘라 둔 뒤에도 같은 이름이 되게(아래 시험들)
        RawNet Make()
        {
            var n = new RawNet { NextUid = 20 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (300, 0)));
            n.Pipes.Add(Pp("5_2", "DWG:A9", (300, 0), (400, 0)));
            n.Pipes.Add(Pp("7", "DWG:D", (100, 0), (100, 40)));
            n.Pipes.Add(Pp("8", "DWG:E", (200, 0), (200, 40)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var (a, fa) = Build(Make(), Array.Empty<RawPipe>());
        var (b, _) = Build(Make(), Array.Empty<RawPipe>());
        Unique(a, fa);
        Assert.Equal(new[] { "P5", "P5_1", "P5_2", "P5_3", "P7", "P8" }, a.Select(p => p.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(a.Select(p => p.Id).OrderBy(x => x), b.Select(p => p.Id).OrderBy(x => x));      // 같은 자료면 같은 이름
    }

    [Fact]
    public void 겹치지_않으면_전과_같은_번호_차례()
    {
        // 저장 자료에 꼬리 번호가 없으면 0.69 와 같은 이름(5 · 5_1 · 5_2) — EPANET 에 넣은 값이 같은 이름에 붙게
        var n = new RawNet { NextUid = 20 };
        n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (300, 0)));
        n.Pipes.Add(Pp("7", "DWG:D", (100, 0), (100, 40)));
        n.Pipes.Add(Pp("8", "DWG:E", (200, 0), (200, 40)));
        n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        var (pipes, fatal) = Build(n, Array.Empty<RawPipe>());
        Unique(pipes, fatal);
        Assert.Equal(new[] { "P5", "P5_1", "P5_2", "P7", "P8" }, pipes.Select(p => p.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void 노선끼리_나뉠_때도_저장_자료의_꼬리_번호와_안_겹친다()
    {
        // 노선 R1_0 이 저장 자료의 «R1_0_1» 과 같은 꼬리를 만들 뻔한 경우(이름 공간이 하나라 노선도 같은 규칙)
        var n = AfterCut();
        n.Pipes.Add(Pp("R1_0_1", "DWG:Z", (500, 500), (600, 500)));
        var joined = NetRepair.Join(n, new[] { Route("R1_0", (0, 100), (100, 100)), Route("R2_0", (50, 100), (50, 150)) }, new RepairOptions { SplitStored = true });
        var uids = joined.Pipes.Select(p => p.Uid).ToList();
        Assert.Equal(uids.Count, uids.Distinct().Count());
        Assert.Contains("R1_0_2", uids);      // 노선 R1_0 이 R2_0 자리에서 나뉨 → 저장 자료의 R1_0_1 다음
    }

    // ───────── ★[검토 1205 보통 2] 몇 자리만 자른 뒤의 이름 = 안 자른 관망(Join 만)의 이름
    //   연동의 캐드 선 자르기(CutTees)는 선 끝 곁 · 잠긴 레이어 · 앞서 못 자른 자리 · 노선 끝은 안 자른다 → 남은 자리는 관망을 만들 때 Join 이 나눔.
    //   전: 자르는 자리만의 차례로 번호를 매겨 (a) 두 이름이 서로 바뀌고 (b) P5_2 가 P5_1_1 로 바뀌었다.

    /// <summary>
    /// CutTees 흉내 — Join 이 나눌 자리와 번호(NetRepair.JoinPlan — CutTees 가 쓰는 것)에서, 고른 자리만 저장 관을 실제로 나눈다
    /// (끝 쪽부터 · 뒤 토막 = 새 선 · 부모 = 원래 번호 — NetRepair.SplitAt 이 적음).
    /// </summary>
    private static void CutSome(RawNet stored, IEnumerable<RawPipe> routes, string uid, params P2[] ats)
    {
        var (plan, book) = NetRepair.JoinPlan(stored, routes, new RepairOptions { SplitStored = true });
        int idx = stored.Pipes.FindIndex(q => q.Uid == uid);
        var q0 = stored.Pipes[idx];
        foreach (var at in ats.OrderByDescending(a => RawPipe.DistPublic(q0.Pts[0], a)))
        {
            string? name = plan[idx].Where(m => RawPipe.DistPublic(m.At, at) <= 0.01).Select(m => m.Name).FirstOrDefault() ?? book.Names(q0, 1)?[0];
            Assert.True(NetRepair.SplitAt(stored, idx, at, 0.01, name));
            stored.Pipes[^1].Source = "DWG:NEW" + stored.Pipes.Count;
        }
    }

    /// <summary>관망의 관 이름 → 양 끝 자리(작은 쪽부터 · mm) — 이름이 같은 자리에 붙었는지 견준다.</summary>
    private static SortedDictionary<string, string> Spans(RawNet stored, IEnumerable<RawPipe> routes)
    {
        var o = new RepairOptions { SplitStored = true };
        var b = NetRepair.Build(NetRepair.Join(stored, routes, o), o, null, 1.5);
        var fatal = b.Net.Validate().Where(i => i.Fatal).Select(i => i.Where + ":" + i.Text).ToList();
        Assert.DoesNotContain(fatal, f => f.Contains("관 이름 겹침"));
        Assert.Equal(b.Net.Pipes.Count, b.Net.Pipes.Select(p => p.Id).Distinct().Count());
        var nodes = b.Net.Nodes.ToDictionary(n => n.Id, n => $"{n.X:0.000},{n.Y:0.000}");
        var res = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in b.Net.Pipes) res[p.Id] = string.Join(" ~ ", new[] { nodes[p.From], nodes[p.To] }.OrderBy(s => s, StringComparer.Ordinal));
        return res;
    }

    [Fact]
    public void 노선_끝은_안_자르고_분기만_자른_뒤에도_이름이_그대로_a()
    {
        // 선 5(0~200) · 신설 노선 끝 30 · 도면 가지 120 — 안 자르고 Join 만: P5_1 = [30~120] · P5_2 = [120~200]
        // 전: CutTees 가 120 만 자르며 «5_1» → Join 이 30 에서 «5_2» → 두 이름이 서로 바뀜
        RawNet Make()
        {
            var n = new RawNet { NextUid = 10 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (200, 0)));
            n.Pipes.Add(Pp("6", "DWG:B", (120, 0), (120, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var routes = new[] { Route("R1_0", (30, 0), (30, 50)) };
        var before = Spans(Make(), routes);
        var s = Make();
        CutSome(s, routes, "5", new P2(120, 0));
        Assert.Contains(s.Pipes, q => q.Uid == "5_2" && q.Parent == "5");      // 자른 뒤 토막 = 모든 자리 차례의 번호
        Assert.Equal(before, Spans(s, routes));
        Assert.Equal("0.000,0.000 ~ 30.000,0.000", before["P5"]);
        Assert.Equal("120.000,0.000 ~ 30.000,0.000", before["P5_1"]);
        Assert.Equal("120.000,0.000 ~ 200.000,0.000", before["P5_2"]);
    }

    [Fact]
    public void 선_끝_곁_분기는_안_자르고_나머지만_자른_뒤에도_이름이_그대로_b()
    {
        // 선 5(0~200) · 가지 80 · 선 끝에서 0.05 m 곁의 가지(CutTees 는 안 자름 — 짧은 토막 막기) — 안 자르고 Join 만: P5_1 = [80~199.95] · P5_2 = [199.95~200]
        // 전: CutTees 가 80 만 «5_1» 로 자르고 Join 이 그것을 199.95 에서 «5_1_1» 로 → P5_2 가 P5_1_1 로 바뀜
        RawNet Make()
        {
            var n = new RawNet { NextUid = 10 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (200, 0)));
            n.Pipes.Add(Pp("6", "DWG:B", (80, 0), (80, -50)));
            n.Pipes.Add(Pp("7", "DWG:C", (199.95, 0), (199.95, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var before = Spans(Make(), Array.Empty<RawPipe>());
        var s = Make();
        CutSome(s, Array.Empty<RawPipe>(), "5", new P2(80, 0));
        Assert.Equal(before, Spans(s, Array.Empty<RawPipe>()));
        Assert.True(before.ContainsKey("P5_2") && !before.ContainsKey("P5_1_1"));
    }

    [Fact]
    public void 앞서_잘린_선에_새_분기가_생기고_몇_자리만_잘라도_이름이_그대로()
    {
        // 한 번 잘린 선(5 [0~200] · 5_1 [200~300] — 부모 5) · 5 위에 노선 끝 30 · 가지 120 → 5_1 과 겹치므로 5_2 · 5_3
        // 120 만 자른 뒤(5_3)에도 Join 이 30 을 5_2 로 — 전(가장 큰 꼬리 다음)은 5_4 로 바뀌었다
        RawNet Make()
        {
            var n = new RawNet { NextUid = 10 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (200, 0)));
            var t = Pp("5_1", "DWG:A1", (200, 0), (300, 0)); t.Parent = "5"; n.Pipes.Add(t);
            n.Pipes.Add(Pp("6", "DWG:B", (120, 0), (120, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var routes = new[] { Route("R1_0", (30, 0), (30, 50)) };
        var before = Spans(Make(), routes);
        var s = Make();
        CutSome(s, routes, "5", new P2(120, 0));
        Assert.Equal(before, Spans(s, routes));
        Assert.Equal("120.000,0.000 ~ 30.000,0.000", before["P5_2"]);
        Assert.Equal("120.000,0.000 ~ 200.000,0.000", before["P5_3"]);
    }

    [Fact]
    public void 무작위로_몇_자리만_잘라도_이름이_안_자른_관망과_같고_겹치지_않는다()
    {
        // 선 1~3개(앞서 잘린 꼬리 «바탕_k» 가 붙은 것도) · 도면 가지 · 신설 노선 끝 · 기존 꼬리 이름 꼴(5_1 · 5_1_1 · 5_r)을 섞어
        // 한 토막의 자리 가운데 아무것이나 몇 개만 잘라도(CutTees 흉내) 관망의 이름 → 자리가 안 자른 관망과 같다
        var rnd = new Random(1205);
        int runs = 1500, cutRuns = 0;
        for (int r = 0; r < runs; r++)
        {
            var make = new List<Action<RawNet>>();
            int lines = rnd.Next(1, 4);
            var routes = new List<RawPipe>();
            var targets = new List<(string Uid, List<P2> Spots)>();
            for (int i = 0; i < lines; i++)
            {
                double y = i * 1000, len = 100 + rnd.Next(0, 200);
                string bu = (5 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                int tailK = rnd.NextDouble() < 0.5 ? rnd.Next(1, 4) : 0;                 // 앞서 잘린 꼬리(번호가 엇갈린 것도)
                string extra = rnd.NextDouble() < 0.3 ? bu + "_1_" + rnd.Next(1, 3) : rnd.NextDouble() < 0.3 ? bu + "_r" : "";
                bool onTail = tailK > 0 && rnd.NextDouble() < 0.3;                      // 자리를 꼬리 쪽에(한 선의 한 토막만 — 아래 알림)
                string target = onTail ? bu + "_" + tailK : bu;
                double x0 = onTail ? len : 0, x1 = onTail ? len + 100 : len;
                var spots = new List<P2>();
                var used = new HashSet<int>();
                int br = rnd.Next(1, 5), rc = rnd.Next(0, 3);
                for (int k = 0; k < br + rc; k++)
                {
                    int xi = rnd.Next((int)x0 + 1, (int)x1 - 1);
                    if (!used.Add(xi)) continue;
                    var at = new P2(xi + 0.5, y);
                    spots.Add(at);
                    if (k < br) { string id = "B" + i + "x" + k; make.Add(n => n.Pipes.Add(Pp(id, "DWG:" + id, (at.X, at.Y), (at.X, at.Y - 30)))); }
                    else routes.Add(Route("R" + i + "x" + k, (at.X, at.Y), (at.X, at.Y + 40)));
                }
                make.Add(n =>
                {
                    n.Pipes.Add(Pp(bu, "DWG:L" + bu, (0, y), (len, y)));
                    n.Sources.Add(new RawSource { At = new P2(0, y), Head = 50 });      // 선마다 공급 점(관망에서 빠지는 관이 없게)
                    if (tailK > 0) { var t = Pp(bu + "_" + tailK, "DWG:T" + bu, (len, y), (len + 100, y)); t.Parent = bu; n.Pipes.Add(t); }
                    if (extra.Length > 0) n.Pipes.Add(Pp(extra, "DWG:X" + extra, (5000, y), (5100, y)));
                });
                targets.Add((target, spots));
            }
            RawNet Make()
            {
                var n = new RawNet { NextUid = 100 };
                foreach (var a in make) a(n);
                return n;
            }
            var before = Spans(Make(), routes);
            var s = Make();
            foreach (var (uid, spots) in targets)
            {
                var pick = spots.Where(_ => rnd.NextDouble() < 0.5).ToArray();
                if (pick.Length == 0 || pick.Length == spots.Count) continue;
                CutSome(s, routes, uid, pick);
                cutRuns++;
            }
            Assert.True(before.SequenceEqual(Spans(s, routes)), $"{r}번째: 전 {string.Join(" ", before.Select(kv => kv.Key + "=" + kv.Value))}");
        }
        Assert.True(cutRuns > 500, $"몇 자리만 자른 경우 {cutRuns}");
    }

    /// <summary>CutTees 흉내(한 보내기에 여러 토막) — 계획(JoinPlan)은 한 번만 · 토막마다 끝 쪽부터 고른 자리를 나눈다.</summary>
    private static void CutMany(RawNet stored, IEnumerable<RawPipe> routes, params (string Uid, P2[] Ats)[] jobs)
    {
        var (plan, book) = NetRepair.JoinPlan(stored, routes, new RepairOptions { SplitStored = true });
        var idxOf = jobs.ToDictionary(j => j.Uid, j => stored.Pipes.FindIndex(q => q.Uid == j.Uid));
        foreach (var (uid, ats) in jobs)
        {
            int idx = idxOf[uid];
            var q0 = stored.Pipes[idx];
            foreach (var at in ats.OrderByDescending(a => RawPipe.DistPublic(q0.Pts[0], a)))
            {
                string? name = plan.TryGetValue(idx, out var pl) ? pl.Where(m => RawPipe.DistPublic(m.At, at) <= 0.01).Select(m => m.Name).FirstOrDefault() : null;
                name ??= book.Names(q0, 1)?[0];
                Assert.True(NetRepair.SplitAt(stored, idx, at, 0.01, name));
                stored.Pipes[^1].Source = "DWG:NEW" + stored.Pipes.Count;
            }
        }
    }

    [Fact]
    public void 관_위_넣기로_생긴_숫자_토막_57_부모_5_를_몇_자리만_잘라도_이름이_그대로()
    {
        // ★[검토 1205 N3] 관 위 넣기(HydroOps.SplitOnPipe = 이름 없이 나눔)가 남긴 «57»(부모 5) · 가지 150(자름) · 노선 끝 250(안 자름)
        // 안 자른 관망: P57_1 = [150~250] · P57_2 = [250~300] — 전: 자른 뒤 토막 «57_1» 의 부모가 «5» 라 남은 자리가 «57_1_1»
        RawNet Make()
        {
            var n = new RawNet { NextUid = 100 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (100, 0)));
            var t = Pp("57", "DWG:A7", (100, 0), (300, 0)); t.Parent = "5"; n.Pipes.Add(t);
            n.Pipes.Add(Pp("6", "DWG:B", (150, 0), (150, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var routes = new[] { Route("R1_0", (250, 0), (250, 50)) };
        var before = Spans(Make(), routes);
        var s = Make();
        CutSome(s, routes, "57", new P2(150, 0));
        Assert.Contains(s.Pipes, q => q.Uid == "57_1" && q.Parent == "57");      // 뒤 토막의 부모 = 번호 책의 바탕
        Assert.Equal(before, Spans(s, routes));
        Assert.Equal("250.000,0.000 ~ 300.000,0.000", before["P57_2"]);
    }

    [Fact]
    public void 옛_꼬리_이름_5_1_1_을_몇_자리만_잘라도_이름이_그대로()
    {
        // ★[검토 1205 N3] 0.69 의 꼬리 이름 «5_1_1»(부모 5 — 바탕은 제 번호) · 가지 230(자름) · 노선 끝 260(안 자름)
        RawNet Make()
        {
            var n = new RawNet { NextUid = 100 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (100, 0)));
            var t1 = Pp("5_1", "DWG:A1", (100, 0), (200, 0)); t1.Parent = "5"; n.Pipes.Add(t1);
            var t2 = Pp("5_1_1", "DWG:A2", (200, 0), (300, 0)); t2.Parent = "5"; n.Pipes.Add(t2);
            n.Pipes.Add(Pp("6", "DWG:B", (230, 0), (230, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var routes = new[] { Route("R1_0", (260, 0), (260, 50)) };
        var before = Spans(Make(), routes);
        var s = Make();
        CutSome(s, routes, "5_1_1", new P2(230, 0));
        Assert.Equal(before, Spans(s, routes));
    }

    [Fact]
    public void 한_선의_두_토막이_함께_자리를_받고_몇_자리만_잘라도_이름이_서로_안_바뀐다()
    {
        // ★[검토 1205 N4] 앞서 잘린 선(5 [0~100] · 5_1 [100~200] 부모 5) · 5 위에 가지 30(자름) · 노선 끝 70(안 자름) · 5_1 위에 노선 끝 150(안 자름)
        // 안 자른 관망: P5_2 = [30~70] · P5_3 = [70~100] · P5_4 = [150~200] — 전: 30 을 자른 뒤 P5_3 · P5_4 가 서로 바뀜(자리 사전의 차례로 매김)
        RawNet Make()
        {
            var n = new RawNet { NextUid = 100 };
            n.Pipes.Add(Pp("5", "DWG:A", (0, 0), (100, 0)));
            var t1 = Pp("5_1", "DWG:A1", (100, 0), (200, 0)); t1.Parent = "5"; n.Pipes.Add(t1);
            n.Pipes.Add(Pp("6", "DWG:B", (30, 0), (30, -50)));
            n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
            return n;
        }
        var routes = new[] { Route("R1_0", (150, 0), (150, 50)), Route("R2_0", (70, 0), (70, 50)) };
        var before = Spans(Make(), routes);
        var s = Make();
        CutMany(s, routes, ("5", new[] { new P2(30, 0) }));
        Assert.Equal(before, Spans(s, routes));
        Assert.Equal("100.000,0.000 ~ 70.000,0.000", before["P5_3"]);
        Assert.Equal("150.000,0.000 ~ 200.000,0.000", before["P5_4"]);
    }

    [Fact]
    public void 무작위_한_선의_여러_토막에_섞인_자리를_한_보내기에_몇_자리만_잘라도_이름이_그대로()
    {
        // ★[검토 1205 N4] 검토자 재현(E)과 같은 꼴 — 한 선의 토막 2~3개(5 · 5_1 · 5_2 · 부모 5)마다 도면 가지 · 신설 노선 끝을 섞고,
        //   여러 토막의 가지 몇 개를 한 보내기에(계획 한 번) 자른다 · 바뀜 0 · 겹침 0 이어야(전: 약 20 % 가 서로 바뀜)
        var rnd = new Random(1206);
        int runs = 2000, tried = 0, multi = 0;
        for (int r = 0; r < runs; r++)
        {
            int pieces = rnd.Next(2, 4);
            var make = new List<Action<RawNet>>();
            var routes = new List<RawPipe>();
            var jobs = new List<(string Uid, P2[] Ats)>();
            double x = 0;
            for (int k = 0; k < pieces; k++)
            {
                string uid = k == 0 ? "5" : "5_" + k.ToString(System.Globalization.CultureInfo.InvariantCulture);
                double x0 = x, x1 = x + 100;
                make.Add(n => { var q = Pp(uid, "DWG:A" + uid, (x0, 0), (x1, 0)); if (uid != "5") q.Parent = "5"; n.Pipes.Add(q); });
                var mine = new List<P2>();
                var used = new HashSet<int>();
                int m = rnd.Next(0, 4);
                for (int i = 0; i < m; i++)
                {
                    int xi = rnd.Next((int)x0 + 2, (int)x1 - 2);
                    if (!used.Add(xi)) continue;
                    var at = new P2(xi + 0.5, 0);
                    if (rnd.NextDouble() < 0.5)
                    {
                        string id = "B" + k + "_" + i;
                        make.Add(n => n.Pipes.Add(Pp(id, "DWG:" + id, (at.X, 0), (at.X, -30))));
                        if (rnd.NextDouble() < 0.6) mine.Add(at);
                    }
                    else routes.Add(Route("R" + k + "x" + i, (at.X, 0), (at.X, 40)));
                }
                if (mine.Count > 0) jobs.Add((uid, mine.ToArray()));
                x = x1;
            }
            make.Add(n => n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 }));
            RawNet Make() { var n = new RawNet { NextUid = 100 }; foreach (var a in make) a(n); return n; }
            var before = Spans(Make(), routes);
            if (jobs.Count == 0) continue;
            tried++;
            if (jobs.Count > 1) multi++;
            var s = Make();
            CutMany(s, routes, jobs.ToArray());
            Assert.True(before.SequenceEqual(Spans(s, routes)), $"{r}번째: 전 {string.Join(" ", before.Where(kv => kv.Key.StartsWith("P5")).Select(kv => kv.Key + "=" + kv.Value))}");
        }
        Assert.True(tried > 1000 && multi > 300, $"자른 경우 {tried} · 여러 토막 {multi}");
    }
}
