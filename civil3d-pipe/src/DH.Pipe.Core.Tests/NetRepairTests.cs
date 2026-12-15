using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class NetRepairTests
{
    private static RawPipe P(double dia, params (double X, double Y)[] pts) => new() { DiaMm = dia, Pts = pts.Select(q => new P2(q.X, q.Y)).ToList() };

    /// <summary>
    /// 오류가 섞인 관망: 본관(0,0)→(100,0)→(200,0) · 가지 (100,0)→(100,80) 인데
    ///   ① 본관이 가지 자리에서 안 나뉨(한 줄 0~200) ② 가지 끝이 본관에서 0.3 m 떨어짐 ③ 겹친 관 ④ 길이 0 관 ⑤ 멀리 떨어진 독립 관 둘 ⑥ 엇갈리는 관.
    /// </summary>
    private static RawNet Messy()
    {
        var n = new RawNet();
        n.Pipes.Add(P(200, (0, 0), (200, 0)));                       // 0 본관(안 나뉨)
        n.Pipes.Add(P(100, (100, 0.3), (100, 80)));                  // 1 가지(끝이 0.3 m 벌어짐)
        n.Pipes.Add(P(200, (200, 0), (0, 0)));                       // 2 본관과 겹침(거꾸로)
        n.Pipes.Add(P(100, (50, 50), (50, 50.001)));                 // 3 길이 0
        n.Pipes.Add(P(80, (500, 500), (520, 500)));                  // 4 독립
        n.Pipes.Add(P(80, (520, 500), (520, 520)));                  // 5 독립
        n.Pipes.Add(P(150, (150, -40), (150, 40)));                  // 6 본관과 엇갈림(절점 없음)
        n.Pipes.Add(P(100, (200, 0), (300, 0)));                     // 7 본관에 이어진 관
        return n;
    }

    [Fact]
    public void 검증은_DrPipe_의_오류_종류를_찾는다()
    {
        var iss = NetRepair.Check(Messy(), new RepairOptions());
        Assert.Contains(iss, i => i.Kind == NetCheck.Duplicate && i.Pipe == 2);
        Assert.Contains(iss, i => i.Kind == NetCheck.ShortPipe && i.Pipe == 3);
        Assert.Contains(iss, i => i.Kind == NetCheck.Gap && i.Pipe == 1);
        Assert.Contains(iss, i => i.Kind == NetCheck.Cross && Math.Abs(i.At.X - 150) < 1e-6 && Math.Abs(i.At.Y) < 1e-6);
        // 고치기 전에는 벌어진 가지 · 길이 0 관 · 엇갈린 관도 떨어진 덩어리다. 엇갈린 관은 저절로 지울 것이 아니다
        Assert.Equal(new[] { 1, 3, 4, 5, 6 }, iss.Where(i => i.Kind == NetCheck.Isolated).Select(i => i.Pipe).OrderBy(i => i).ToArray());
        Assert.False(iss.Single(i => i.Kind == NetCheck.Isolated && i.Pipe == 6).Fixable);
        Assert.DoesNotContain(iss, i => i.Kind == NetCheck.Isolated && i.Pipe is 0 or 7);
    }

    [Fact]
    public void 자동_보정은_겹침_벌어짐_안_나뉨_독립을_고치고_엇갈림은_그대로_둔다()
    {
        var net = Messy();
        var o = new RepairOptions();
        var done = NetRepair.Fix(net, o);
        Assert.Equal(1, done[NetCheck.Duplicate]);
        Assert.Equal(1, done[NetCheck.ShortPipe]);
        Assert.Equal(1, done[NetCheck.Gap]);
        // [1208] 벌어진 끝 보정이 붙인 자리에서 상대 관까지 나눈다 — «안 나뉨» 보정은 따로 안 남을 수 있다(아래에서 절점 · 길이로 확인)
        Assert.Equal(2, done[NetCheck.Isolated]);
        var left = NetRepair.Check(net, o);
        Assert.DoesNotContain(left, i => i.Kind is NetCheck.Duplicate or NetCheck.ShortPipe or NetCheck.Gap or NetCheck.Unsplit);
        Assert.DoesNotContain(left, i => i.Kind == NetCheck.Isolated && i.Fixable);
        Assert.Contains(left, i => i.Kind == NetCheck.Cross);                              // 위아래로 지나가는 관일 수 있다 — 사람이 정한다
        // 본관이 (100, 0) 에서 나뉘어 가지와 한 절점을 쓴다
        var (ends, nodes) = NetRepair.Nodes(net, o.Tol);
        int at = nodes.FindIndex(q => Math.Abs(q.X - 100) < 1e-6 && Math.Abs(q.Y) < 1e-6);
        Assert.True(at >= 0);
        Assert.Equal(3, ends.Count(e => e.A == at || e.B == at));
        // 길이는 그대로(본관 200 = 100 + 100)
        Assert.Equal(200 + 100 + 80 + 80, net.Pipes.Sum(p => p.Length), 3);
        // 엇갈림도 이으면 (150, 0) 에 절점이 생긴다
        o.JoinCross = true;
        Assert.Equal(1, NetRepair.Fix(net, o, new[] { NetCheck.Cross })[NetCheck.Cross]);
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind == NetCheck.Cross);
    }

    [Fact]
    public void 계량기는_앞_도로의_관에_붙고_수요는_가까운_끝_절점에_실린다()
    {
        // 남북으로 나란한 두 도로(x = 0 · x = 60)에 관이 하나씩. 계량기는 x = 35 — 곧은 거리로는 동쪽 관(25 m)이 가깝지만 앞 도로는 서쪽(대문이 서쪽 길에 난 집).
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (0, 100)));
        net.Pipes.Add(P(100, (60, 0), (60, 100)));
        net.Meters.Add(new RawMeter { At = new P2(35, 25), Key = "A", Demand = 4 });
        var o = new RepairOptions();
        var plain = NetRepair.LinkMeters(net, o).Single();
        Assert.Equal(1, plain.Pipe);                                                        // 도로 자료가 없으면 곧은 거리
        net.Roads.Add(new RoadLine { Pts = new() { new P2(0, -50), new P2(0, 150) }, Width = 8 });
        net.Roads.Add(new RoadLine { Pts = new() { new P2(90, -50), new P2(90, 150) }, Width = 8 });   // 동쪽 도로는 관에서 30 m 떨어져 있다(그 관은 «도로의 관»이 아니다)
        var road = NetRepair.LinkMeters(net, o).Single();
        Assert.Equal(0, road.Pipe);
        Assert.True(road.ByRoad);
        Assert.InRange(road.T, 0.22, 0.28);      // [JACK 1214] 늘 나뭇가지 방식 — 닿는 자리는 길 칸(2.5 m) 가운데
        net.Sources.Add(new RawSource { At = new P2(0, 100), Head = 80 });
        net.Pipes.Add(P(100, (0, 100), (60, 100)));
        var b = NetRepair.Build(net, o, _ => 30.0, depth: 1.5);
        var n0 = b.Net.Nodes.Single(n => Math.Abs(n.X) < 1e-6 && Math.Abs(n.Y) < 1e-6);
        Assert.Equal(4.0, n0.Demand, 6);                                                    // [JACK 1210] 닿은 자리에서 가까운 끝 절점에 통째로(전: 3/4)
        Assert.Equal(28.5, n0.Elev, 6);                                                     // 지반 30 − 깊이 1.5
        var src = b.Net.Nodes.Single(n => n.Kind == HydroNodeKind.Reservoir);
        Assert.Equal(80, src.Head, 6);
        Assert.Equal(0, src.Demand, 6);                                                     // 공급 점에는 수요를 안 싣는다(전: 1/4 이 떨어져 뺌)
        Assert.DoesNotContain(b.Net.Validate(), i => i.Fatal);
    }

    [Fact]
    public void 사용량_표에서_수용가번호로_찾아_L_per_s_로_바꾼다()
    {
        var meters = new List<RawMeter> { new() { Key = "1001" }, new() { Key = "1002.0" }, new() { Key = "9999" } };
        var rows = new List<string[]>
        {
            new[] { "2026년 사용량" },
            new[] { "수용가번호", "성명", "사용량" },
            new[] { "1001", "가", "2,592" },          // ㎥/월 → 2592000 L / 2592000 s = 1 L/s
            new[] { "1002", "나", "1296" },
            new[] { "1002", "나", "3888" },            // 두 달 치 → 평균 2592
        };
        var (found, missing) = NetImport.ApplyUsage(meters, rows, "수용가번호", "사용량", UsageUnit.M3PerMonth, factor: 1.5);
        Assert.Equal((2, 1), (found, missing));
        Assert.Equal(1.5, meters[0].Demand, 9);
        Assert.Equal(1.5, meters[1].Demand, 9);
        Assert.True(meters[2].NoUsage);
        // 달의 날 수로 나눔(JACK 1210) — 2,592 ㎥/월 ÷ 31일 = 83.61 ㎥/일 = 0.9677 L/s · 2월(28일) = 1.0714 L/s
        NetImport.ApplyUsage(meters, rows, "수용가번호", "사용량", UsageUnit.M3PerMonth, daysPerMonth: 31);
        Assert.Equal(2592.0 / 31 / 86.4, meters[0].Demand, 9);
        NetImport.ApplyUsage(meters, rows, "수용가번호", "사용량", UsageUnit.M3PerMonth, daysPerMonth: 28);
        Assert.Equal(2592.0 / 28 / 86.4, meters[0].Demand, 9);
        Assert.Equal(150, NetImport.Number("D150"));
        Assert.Equal(80, NetImport.Number("80mm"));
        Assert.Equal(0, NetImport.Number("미상"));
        Assert.Throws<InvalidOperationException>(() => NetImport.ApplyUsage(meters, rows, "수용가", "사용량", UsageUnit.Lps));
    }

    [Fact]
    public void 급수관은_배수관에서_도로를_따라_나뭇가지처럼_뻗는다()
    {
        // 큰길(y = 0 · x 0 ~ 200)에 배수관. 골목(x = 100 · y 0 ~ 120)에는 관이 없고 집 넷이 골목 양쪽에 있다.
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Roads.Add(new RoadLine { Pts = new() { new P2(0, 0), new P2(200, 0) }, Width = 10 });
        net.Roads.Add(new RoadLine { Pts = new() { new P2(100, 0), new P2(100, 120) }, Width = 6 });
        foreach (var (x, y) in new[] { (92.0, 30.0), (108.0, 60.0), (92.0, 90.0), (108.0, 110.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var links = NetRepair.LinkMeters(net, new RepairOptions());
        Assert.Equal(4, links.Count);
        Assert.All(links, l => { Assert.True(l.ByRoad); Assert.Equal(0, l.Pipe); Assert.InRange(l.T, 0.47, 0.53); });   // 모두 골목 어귀(x = 100)에서 배수관에 닿는다
        // 길: 계량기 → 골목의 점 → 골목을 따라 내려와 → 배수관
        var far = links.Single(l => l.Meter == 3);
        Assert.Equal(new P2(108, 110), far.Path[0]);
        Assert.InRange(far.Path[1].X, 97, 103);      // [JACK 1214] 골목(폭 6 m) 안의 길 칸
        Assert.InRange(far.Path[^1].X, 97, 103);
        Assert.Equal(0, far.Path[^1].Y, 1);
        Assert.True(far.Distance > 110);
        // 줄기는 함께 쓴다: 겹치는 토막을 하나로 치면 골목 길이(110 m)쯤 — 계량기마다 따로였다면 30 + 60 + 90 + 110 = 290 m
        var (trunks, stubs) = NetRepair.ServiceLines(links);
        Assert.Equal(4, stubs.Count);
        double trunkLen = trunks.Sum(t => Math.Sqrt(Math.Pow(t.A.X - t.B.X, 2) + Math.Pow(t.A.Y - t.B.Y, 2)));
        Assert.InRange(trunkLen, 105, 125);
        // 수요는 닿은 자리의 비율로 관의 양 끝에
        net.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        var b = NetRepair.Build(net, new RepairOptions());
        Assert.Equal(4.0, b.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6).Demand, 1);
    }

    // ───────────────────────────── EPANET 모드 1a: 흔들리지 않는 이름 · 저장 안 하는 잇기 · 종단 높이
    private static RawNet Stored()
    {
        // 기존 관 둘이 (100, 0) 에서 만난다. 공급 점은 (0, 0)
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (100, 0)));
        net.Pipes.Add(P(150, (100, 0), (200, 0)));
        net.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        net.EnsureUids();
        return net;
    }

    private static RawPipe Route(string uid, params (double X, double Y)[] pts)
    {
        var r = P(100, pts); r.Existing = false; r.Uid = uid; return r;
    }

    [Fact]
    public void 고유_번호는_관을_지우거나_나눠도_다른_관의_이름을_바꾸지_않는다()
    {
        var net = Stored();
        Assert.Equal(new[] { "1", "2" }, net.Pipes.Select(p => p.Uid));
        net.Pipes.Add(P(100, (50, 0.3), (50, 40)));          // 벌어진 끝 + 안 나뉨 → 보정이 관 1 을 나눈다
        net.EnsureUids();
        NetRepair.Fix(net, new RepairOptions());
        Assert.Contains(net.Pipes, p => p.Uid == "1" && Math.Abs(p.Pts[^1].X - 50) < 1e-6);   // 앞 토막이 원래 번호
        var tail = net.Pipes.Single(p => p.Parent == "1");
        Assert.Equal("4", tail.Uid);                                                           // 뒤 토막 = 새 번호 · 부모 = 1
        Assert.Equal(200, tail.DiaMm);                                                         // 값을 물려받음
        net.Pipes.RemoveAll(p => p.Uid == "3");
        net.Pipes.Add(P(80, (200, 0), (200, 50)));
        net.EnsureUids();
        Assert.Equal("5", net.Pipes[^1].Uid);                                                  // 지운 번호(3)는 다시 쓰지 않는다
        var b = NetRepair.Build(net, new RepairOptions());
        Assert.Contains(b.Net.Pipes, q => q.Id == "P2" && q.DiaMm == 150);
    }

    [Fact]
    public void 노선_잇기는_저장된_기존_관을_건드리지_않고_노선을_옮겨도_이름이_그대로다()
    {
        var stored = Stored();
        var book = new NodeBook();
        var o = new RepairOptions();
        // 노선 R1 이 기존 관 1 의 가운데(40, 0) 곁에서 시작한다(0.4 m 벌어짐 → 붙음)
        var j1 = NetRepair.Join(stored, new[] { Route("R1", (40, 0.4), (40, 60)) }, o);
        Assert.Equal(2, stored.Pipes.Count);                                  // 원본 그대로
        Assert.Equal(2, stored.Pipes[0].Pts.Count);
        var b1 = NetRepair.Build(j1, o, null, 1.5, book);
        Assert.Empty(b1.Cut);                                                 // 모두 이어짐
        Assert.Equal(4, b1.Net.Pipes.Count);                                  // 1 · 1_1 · 2 · R1
        Assert.Contains(b1.Net.Pipes, p => p.Id == "P1" && Math.Abs(p.Length - 40) < 1e-6);
        Assert.Contains(b1.Net.Pipes, p => p.Id == "P1_1" && Math.Abs(p.Length - 60) < 1e-6);
        string end = b1.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6).Id, mid = b1.Net.Nodes.Single(n => Math.Abs(n.X - 100) < 1e-6 && Math.Abs(n.Y) < 1e-6).Id;
        // 노선을 (70, 0) 으로 옮기고 노선 R2 를 하나 더 — 기존 절점의 이름과 관 2 의 이름은 그대로
        var j2 = NetRepair.Join(stored, new[] { Route("R1", (70, 0), (70, 60)), Route("R2", (70, 30), (120, 30)) }, o);
        var b2 = NetRepair.Build(j2, o, null, 1.5, book);
        Assert.Equal(2, stored.Pipes.Count);
        Assert.Equal(end, b2.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6).Id);
        Assert.Equal(mid, b2.Net.Nodes.Single(n => Math.Abs(n.X - 100) < 1e-6 && Math.Abs(n.Y) < 1e-6).Id);
        Assert.Contains(b2.Net.Pipes, p => p.Id == "P2" && p.DiaMm == 150);
        // 노선끼리의 분기(T 자): R2 가 R1 의 가운데(70, 30)에서 갈라진다 → R1 이 나뉘고 R2 도 이어져 해석에 들어간다
        Assert.Empty(b2.Cut);
        Assert.Contains(b2.Net.Pipes, p => p.Id == "PR1_1");
        Assert.Contains(b2.Net.Pipes, p => p.Id == "PR2");
    }

    [Fact]
    public void 도킹_연동은_저장된_관끼리도_T자로_닿으면_나눈다_끄면_안_나눈다()
    {
        // ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할이 되어야해»] 기존 관 1 (0,0)~(100,0) 의 가운데(40,0)에서 새 선(저장된 관)이 시작
        RawNet Net()
        {
            var n = Stored();
            n.Pipes.Add(P(100, (40, 0), (40, 50)));
            n.EnsureUids();
            return n;
        }
        var stored = Net();
        var on = NetRepair.Build(NetRepair.Join(stored, Array.Empty<RawPipe>(), new RepairOptions { SplitStored = true }), new RepairOptions(), null, 1.5);
        Assert.Equal(3, stored.Pipes.Count);                                       // 원본(도면의 선)은 그대로
        Assert.Empty(on.Cut);                                                       // 새 선도 이어져 해석에 들어감
        Assert.Equal(4, on.Net.Pipes.Count);                                        // 1 → 1 · 1_1 로 나뉨 + 2 + 새 선
        Assert.Contains(on.Net.Pipes, p => p.Id == "P1" && Math.Abs(p.Length - 40) < 1e-6);
        Assert.Contains(on.Net.Pipes, p => p.Id == "P1_1" && Math.Abs(p.Length - 60) < 1e-6);
        // 끄면(EPANET 모드의 자동 분할 끔과 같은 뜻) 나누지 않음 → 새 선은 떨어진 덩어리
        var off = NetRepair.Build(NetRepair.Join(Net(), Array.Empty<RawPipe>(), new RepairOptions()), new RepairOptions(), null, 1.5);
        Assert.DoesNotContain(off.Net.Pipes, p => p.Id == "P1_1");
    }

    [Fact]
    public void 연동_알림은_엇갈림과_스냅이_안_걸린_끝만_세고_관망은_안_바꾼다()
    {
        // ★[JACK 1205 교차처리 설계기준 «표시·경고만» · «OSNAP 쪽도 확인»] 기존 관 (0,0)~(100,0)~(200,0) · 공급 점 (0,0)
        var n = Stored();
        n.Pipes.Add(P(100, (150, -30), (150, 30)));        // 가운데끼리 엇갈림 — 상월 · 하월로 봄(안 이음)
        n.Pipes.Add(P(100, (40, 0.3), (40, 50)));          // 끝이 관에서 0.3 m — 스냅이 안 걸림(안 이어짐)
        n.Pipes.Add(P(100, (60, 0), (60, 50)));            // 끝을 관 위에 놓음(스냅) — 분기
        n.Pipes.Add(P(80, (60, 50), (60.5, 50.4)));        // 이어진 짧은 가지 — 막힌 끝이 제 줄기 곁이어도 알림 아님
        n.EnsureUids();
        var o = new RepairOptions { SplitStored = true };
        var joined = NetRepair.Join(n, Array.Empty<RawPipe>(), o);
        var shape = joined.Pipes.Select(p => string.Join(";", p.Pts)).ToList();
        var (cross, loose, touch) = NetRepair.Warnings(joined, o);
        Assert.Empty(touch);
        Assert.Equal(shape, joined.Pipes.Select(p => string.Join(";", p.Pts)).ToList());      // 알리기만 — 관망은 그대로
        var x = Assert.Single(cross);
        Assert.Equal(150, x.X, 6); Assert.Equal(0, x.Y, 6);
        var e = Assert.Single(loose);
        Assert.Equal(40, e.X, 6); Assert.Equal(0.3, e.Y, 6);
    }

    [Fact]
    public void 연동_알림_우회관의_스냅_빠진_끝은_센다_자동_분할을_끄면_닿은_끝은_안_센다()
    {
        // 검토 1205 ④: 한 줄 줄기 (0,0)~(200,0) 에 우회관 (50,0)[스냅] → (50,20) → (150,20) → (150,0.3)[스냅 빠짐]
        //   Join 이 줄기를 (50,0)에서 나누면 뒤 토막 (50,0)~(200,0)이 우회관의 다른 끝 절점에도 닿는다 — 그래도 0.3 m 떨어진 끝은 센다
        var n = new RawNet();
        n.Pipes.Add(P(200, (0, 0), (200, 0)));
        n.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        n.Pipes.Add(P(100, (50, 0), (50, 20), (150, 20), (150, 0.3)));
        n.EnsureUids();
        var o = new RepairOptions { SplitStored = true };
        var det = new List<NetRepair.LooseEnd>();
        var jn = NetRepair.Join(n, Array.Empty<RawPipe>(), o);
        var (_, loose, _) = NetRepair.Warnings(jn, o, detail: det);
        var e = Assert.Single(loose);
        Assert.Equal(150, e.X, 6); Assert.Equal(0.3, e.Y, 6);
        // JACK 1208 «어느 관에서 몇 m»: 가장 가까운 안 이어진 관 = 줄기의 뒤 토막 · 0.3 m · 그 관 위의 자리 (150,0)
        var d1 = Assert.Single(det);
        Assert.Equal(0.3, d1.Dist, 6); Assert.Equal(150, d1.NearAt.X, 6); Assert.Equal(0, d1.NearAt.Y, 6);
        Assert.True(jn.Pipes[d1.NearPipe].Pts.Any(q => Math.Abs(q.X - 200) < 1e-6));
        Assert.Equal(loose, NetRepair.Warnings(jn, o).Loose);      // 자세히 받든 말든 같은 목록
        // 검토 1205 ⑤: 자동 분할 끔(SplitStored 끔) — 관 가운데에 정확히 놓은 끝은 «스냅 빠짐»이 아님(닿았지만 안 나뉜 것)
        var m = Stored();
        m.Pipes.Add(P(100, (40, 0), (40, 50)));
        m.EnsureUids();
        var off = new RepairOptions();
        var (_, loose2, touch2) = NetRepair.Warnings(NetRepair.Join(m, Array.Empty<RawPipe>(), off), off);
        Assert.Empty(loose2);
        var t2 = Assert.Single(touch2);      // 닿았지만 안 나뉨 — 따로 셈(수만 알림)
        Assert.Equal(40, t2.X, 6); Assert.Equal(0, t2.Y, 6);
    }

    [Fact]
    public void 연동_알림_재검토_곁의_관_고리_끝_닫힌_고리_칸_경계()
    {
        // 신6: 자동 분할 끔 · 줄기 곁 0.5 m 에 나란한 관 — 줄기에 닿은 가지 끝은 «안 닿은 끝»이 아님(닿음이 먼저)
        var a = new RawNet();
        a.Pipes.Add(P(200, (0, 0), (200, 0)));
        a.Pipes.Add(P(100, (0, 0), (0, -0.5), (200, -0.5), (200, 0)));
        a.Pipes.Add(P(100, (40, 0), (40, 50)));
        a.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        a.EnsureUids();
        var off = new RepairOptions();
        var (_, la, ta) = NetRepair.Warnings(NetRepair.Join(a, Array.Empty<RawPipe>(), off), off);
        Assert.Empty(la);
        Assert.Single(ta);

        // 신7: 고리 관이 제 시작 절점(0,0)을 0.3 m 놓친 끝 — 센다(짧은 가지만 빼는 규칙)
        var b = new RawNet();
        b.Pipes.Add(P(200, (-100, 0), (0, 0)));
        b.Pipes.Add(P(100, (0, 0), (100, 0), (100, 100), (0, 100), (0, 0.3)));
        b.Sources.Add(new RawSource { At = new P2(-100, 0), Head = 50 });
        b.EnsureUids();
        var on = new RepairOptions { SplitStored = true };
        var (_, lb, _) = NetRepair.Warnings(NetRepair.Join(b, Array.Empty<RawPipe>(), on), on);
        var eb = Assert.Single(lb);
        Assert.Equal(0, eb.X, 6); Assert.Equal(0.3, eb.Y, 6);

        // 신8: 닫힌 고리 관(시점 = 종점)은 가장 먼 꼭짓점에서 둘로 — 해석에서 말없이 빠지지 않음
        var c = new RawNet();
        c.Pipes.Add(P(200, (-100, 0), (0, 0)));
        c.Pipes.Add(P(100, (0, 0), (100, 0), (100, 100), (0, 100), (0, 0)));
        c.Sources.Add(new RawSource { At = new P2(-100, 0), Head = 50 });
        c.EnsureUids();
        var jc = NetRepair.Join(c, Array.Empty<RawPipe>(), on);
        Assert.Equal(3, jc.Pipes.Count);
        Assert.Contains(jc.Pipes, q => Math.Abs(q.Pts[^1].X - 100) < 1e-9 && Math.Abs(q.Pts[^1].Y - 100) < 1e-9);
        var bc = NetRepair.Build(jc, new RepairOptions(), null, 1.5);
        Assert.Equal(3, bc.Net.Pipes.Count);
        Assert.Empty(bc.Cut);
        Assert.Equal(400 + 100, bc.Net.Pipes.Sum(q => q.Length), 6);

        // 재검토 보통 1: 자동 분할 끔 · 노선 없음(EPANET 모드)에서도 닫힌 고리는 둘로 — 말없이 빠지지 않음
        var jOff = NetRepair.Join(c, Array.Empty<RawPipe>(), off);
        var bOff = NetRepair.Build(jOff, new RepairOptions(), null, 1.5);
        Assert.Equal(3, bOff.Net.Pipes.Count);
        Assert.Equal(500, bOff.Net.Pipes.Sum(q => q.Length), 6);
        // 재검토 보통 2: 고리의 뒤 토막도 «기존 관» — 자동 분할 끔이면 앞 · 뒤 어느 반쪽에 닿은 기존 관도 안 나눔(노선이 있어도)
        var r = new RawNet();
        r.Pipes.Add(P(100, (0, 0), (100, 0), (100, 100), (0, 100), (0, 0)));
        r.Pipes.Add(P(100, (50, 100), (50, 150)));       // 뒤 반쪽 가운데에 닿은 기존 관
        r.Pipes.Add(P(100, (50, 0), (50, -50)));         // 앞 반쪽 가운데에 닿은 기존 관
        r.EnsureUids();
        var jr = NetRepair.Join(r, new[] { Route("R9", (500, 500), (600, 500)) }, off);
        Assert.Equal(5, jr.Pipes.Count);                  // 고리 2 + 기존 관 2 + 노선 1 — 기존 관끼리는 안 나눔
        // 재검토 낮음 1: 끝이 다른 관의 끝 곁(1.13 cm — 절점은 따로)이면 «닿음»이 아니라 «안 닿은 끝»
        var e = new RawNet();
        e.Pipes.Add(P(200, (-100, 0), (0, 0)));
        e.Pipes.Add(P(200, (0, 0), (100, 0)));
        e.Pipes.Add(P(100, (0.008, 0.008), (0.008, 50)));
        e.Sources.Add(new RawSource { At = new P2(-100, 0), Head = 50 });
        e.EnsureUids();
        var (_, le, te) = NetRepair.Warnings(NetRepair.Join(e, Array.Empty<RawPipe>(), on), on);
        Assert.Empty(te);
        var ee = Assert.Single(le);
        Assert.Equal(0.008, ee.X, 6); Assert.Equal(0.008, ee.Y, 6);

        // D2: 세 관이 칸 경계(0.01, 0.01) 한 점에서 엇갈림 — 한 곳
        var d = new RawNet();
        d.Pipes.Add(P(100, (-50, 0.01), (50, 0.01)));
        d.Pipes.Add(P(100, (0.01, -50), (0.01, 50)));
        d.Pipes.Add(P(100, (-49.99, -49.99), (50.01, 50.01)));
        d.EnsureUids();
        var (xd, _, _) = NetRepair.Warnings(NetRepair.Join(d, Array.Empty<RawPipe>(), on), on);
        Assert.Single(xd);
    }

    [Fact]
    public void 십자_접합은_지나가는_선을_교차점에서_끊으면_네_관이_한_절점에_모인다()
    {
        // 설계기준 3.1 «십자 접합 — 두 관을 교차점에서 각각 나눠 4 Link 가 공통 Node» = 도면에서 지나가는 선을 교차점에서 끊기(BREAKATPOINT · 교차점 스냅)
        var n = Stored();
        n.Pipes.Add(P(100, (150, -30), (150, 0)));         // 끊은 앞 조각
        n.Pipes.Add(P(100, (150, 0), (150, 30)));          // 끊은 뒤 조각
        n.EnsureUids();
        var o = new RepairOptions { SplitStored = true };
        var joined = NetRepair.Join(n, Array.Empty<RawPipe>(), o);
        var b = NetRepair.Build(joined, new RepairOptions(), null, 1.5);
        var hub = b.Net.Nodes.Single(q => Math.Abs(q.X - 150) < 1e-6 && Math.Abs(q.Y) < 1e-6);
        Assert.Equal(4, b.Net.Pipes.Count(p => p.From == hub.Id || p.To == hub.Id));
        Assert.Empty(b.Cut);
        var (cross, loose, _) = NetRepair.Warnings(joined, o);
        Assert.Empty(cross);
        Assert.Empty(loose);
    }

    [Fact]
    public void 종단이_있는_노선은_절점_표고와_길이를_종단에서_받는다()
    {
        var stored = Stored();
        var r = Route("R1", (100, 0), (100, 80));
        r.ZFrom = 12.0; r.ZTo = 20.0; r.Len = 80.4;
        var r2 = Route("R2", (60, 40), (100, 40));            // R1 의 가운데(100, 40)에서 갈라짐 → 그 자리 높이 = 16
        var net = NetRepair.Join(stored, new[] { r, r2 }, new RepairOptions());
        var b = NetRepair.Build(net, new RepairOptions(), _ => 30.0, 1.5);
        Assert.Equal(12.0, b.Net.Nodes.Single(n => Math.Abs(n.X - 100) < 1e-6 && Math.Abs(n.Y) < 1e-6).Elev, 6);       // 기존 관과 만나는 절점 = 노선 쪽 높이
        Assert.Equal(20.0, b.Net.Nodes.Single(n => Math.Abs(n.Y - 80) < 1e-6).Elev, 6);
        Assert.Equal(16.0, b.Net.Nodes.Single(n => Math.Abs(n.X - 100) < 1e-6 && Math.Abs(n.Y - 40) < 1e-6).Elev, 6);
        Assert.Equal(28.5, b.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6).Elev, 6);                                // 종단 없는 절점 = 지표면 − 깊이
        Assert.Equal(80.4, b.Net.Pipes.Where(p => p.Id.StartsWith("PR1")).Sum(p => p.Length), 6);                       // 종단을 따라 잰 길이를 나눠 가짐
    }

    [Fact]
    public void 가까운_두_절점도_서로_다른_이름을_받는다()
    {
        // 오차범위(1 cm)보다 조금 더 떨어진 두 끝(1.5 cm) — 서로 다른 절점이다. 이름 책이 둘에 같은 번호를 주면 안 된다(다시 만들어도 그대로)
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (50, 0)));
        net.Pipes.Add(P(100, (50.015, 0), (100, 0)));
        net.Pipes.Add(P(100, (50, 0), (50.015, 0)));
        net.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        net.EnsureUids();
        var book = new NodeBook();
        for (int pass = 0; pass < 2; pass++)
        {
            var b = NetRepair.Build(net, new RepairOptions(), null, 1.5, book);
            Assert.Equal(4, b.Net.Nodes.Select(n => n.Id).Distinct().Count());
            Assert.DoesNotContain(b.Net.Validate(), i => i.Fatal && (i.Text.Contains("겹침") || i.Text.Contains("같은 절점")));
        }
        Assert.Equal(4, book.Marks.Count);
    }
    [Fact]
    public void 넷째_검토_이름표_한꺼번에_옮기기_끝이_조금_벌어진_고리()
    {
        // 거울 자리 ↔ 제자리가 맞물린 옮김(−200 → 200 · 200 → −200)도 이름표마다 옮기기 전 자리로 짝을 찾아 한 번만 옮긴다
        var book = new NodeBook();
        int a = book.At(new P2(-200, 0), 0.01), b = book.At(new P2(200, 0), 0.01), c = book.At(new P2(0, 50), 0.01);
        int moved = book.MoveMany(new List<(P2, P2)> { (new P2(-200, 0), new P2(200, 0)), (new P2(200, 0), new P2(-200, 0)) }, 0.01);
        Assert.Equal(2, moved);
        Assert.Equal(a, book.At(new P2(200, 0), 0.01));
        Assert.Equal(b, book.At(new P2(-200, 0), 0.01));
        Assert.Equal(c, book.At(new P2(0, 50), 0.01));
        // 끝 간격 1.5 cm(오차범위 1 cm ~ 2배)인 큰 고리 — 가운데(0, 0.0075)에 먼저 온 본관 끝이 대표가 되어 고리 양 끝이 한 절점으로 묶임 → 그래도 둘로 나눠 해석에
        var r = new RawNet();
        r.Pipes.Add(P(200, (-100, 0.0075), (0, 0.0075)));
        r.Pipes.Add(P(200, (0, 0), (100, 0), (100, 100), (0, 100), (0, 0.015)));
        r.Sources.Add(new RawSource { At = new P2(-100, 0.0075), Head = 50 });
        r.EnsureUids();
        Assert.Equal(2, NetRepair.RingCut(r.Pipes[1], 0.01));
        var j = NetRepair.Join(r, Array.Empty<RawPipe>(), new RepairOptions());
        Assert.Equal(3, j.Pipes.Count);
        var bl = NetRepair.Build(j, new RepairOptions(), null, 1.5);
        Assert.Equal(3, bl.Net.Pipes.Count);
        Assert.InRange(bl.Net.Pipes.Sum(q => q.Length), 499.95, 500.05);      // 끝이 절점 대표 자리로 붙어 cm 만큼 달라짐
        Assert.DoesNotContain(bl.Notes, n => n.Contains("한 절점인 관"));
        // 아주 짧은 고리(길이 ≤ 4·오차범위)는 못 나눔 → 알림
        var s = new RawNet();
        s.Pipes.Add(P(200, (0, 0), (100, 0)));
        s.Pipes.Add(P(200, (100, 0), (100.01, 0), (100.01, 0.01), (100, 0)));
        s.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        s.EnsureUids();
        Assert.Equal(-1, NetRepair.RingCut(s.Pipes[1], 0.01));
        var bs = NetRepair.Build(NetRepair.Join(s, Array.Empty<RawPipe>(), new RepairOptions()), new RepairOptions(), null, 1.5);
        Assert.Contains(bs.Notes, n => n.Contains("한 절점인 관 1개"));
    }
    /// <summary>JACK 1207(스샷) — 다른 관을 넘어가서(상월) 조금 더 나간 끝 · 본관에 붙은 짧은 분기관의 막힌 끝은 «벌어진 끝»이 아니다. 진짜 벌어진 끝은 그대로 잡는다.</summary>
    [Fact]
    public void 넘어간_끝과_짧은_분기관_끝은_벌어진_끝이_아니다()
    {
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, -10), (0, 10)));                               // 0 본관
        net.Pipes.Add(P(100, (2, -10), (2, 10)));                               // 1 곁의 다른 관
        net.Pipes.Add(P(50, (0, 0), (1.5, 0.6), (2.5, 0.6), (2.6, 0)));         // 2 본관에서 나와 1번을 넘어가 0.6 m 곁에서 끝남
        net.Pipes.Add(P(25, (0, 5), (0.7, 5.5)));                               // 3 본관에 붙은 짧은 분기관(막힌 끝이 본관에서 0.7 m)
        net.Pipes.Add(P(100, (2.5, -5), (8, -5)));                              // 4 1번 관에서 0.5 m 벌어진 진짜 끝
        var o = new RepairOptions();
        var gaps = NetRepair.Check(net, o).Where(i => i.Kind == NetCheck.Gap).Select(i => i.Pipe).ToList();
        Assert.Equal(new[] { 4 }, gaps);
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.Equal(2.6, net.Pipes[2].Pts[^1].X, 6);                           // 넘어간 끝은 그대로
        Assert.Equal(0.7, net.Pipes[3].Pts[^1].X, 6);                           // 분기관 끝도 그대로(본관에 포개지지 않음)
        Assert.Equal(2.0, net.Pipes[4].Pts[0].X, 6);                            // 진짜 벌어진 끝만 붙음
    }
    /// <summary>검토 1207 — 나뉜 본관의 옆 토막 · 짧은 관을 거쳐 붙은 막힌 가지(JACK 스샷 P69 실측 꼴) · 덜 붙은 분기관(어느 쪽부터 그렸든) · 곧은 넘침.</summary>
    [Fact]
    public void 가까이_이어진_관_곁의_막힌_끝은_안_잡고_덜_붙은_끝과_곧은_넘침은_잡는다()
    {
        var o = new RepairOptions();
        // ① 본관이 (0,5) · (0,5.8) 에서 나뉨 + 짧은 관(0.28)을 거쳐 붙은 0.26 m 막힌 가지 — 끝은 본관 토막들에서 0.5 m 안
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, -10), (0, 5)));
        net.Pipes.Add(P(100, (0, 5), (0, 5.8)));
        net.Pipes.Add(P(100, (0, 5.8), (0, 20)));
        net.Pipes.Add(P(25, (0, 5), (0.28, 5.02)));
        net.Pipes.Add(P(25, (0.28, 5.02), (0.29, 4.9), (0.43, 4.9)));
        net.Pipes.Add(P(25, (0, 5.8), (-3, 5.8)));
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap);
        Assert.Empty(NetRepair.Warnings(net, o, cross: false).Loose);

        // ② 5 cm 덜 붙은 짧은 분기관 — 덜 붙은 끝만 잡히고, 그린 방향과 상관없이 그 끝만 붙는다
        foreach (bool flip in new[] { false, true })
        {
            var n2 = new RawNet();
            n2.Pipes.Add(P(100, (0, -10), (0, 20)));
            n2.Pipes.Add(flip ? P(25, (0.7, 5.5), (0.05, 5)) : P(25, (0.05, 5), (0.7, 5.5)));
            var g = NetRepair.Check(n2, o).Where(i => i.Kind == NetCheck.Gap).ToList();
            Assert.Single(g);
            Assert.Equal(0.05, g[0].At.X, 6);
            NetRepair.Fix(n2, o, new[] { NetCheck.Gap });
            var br = n2.Pipes[1];
            Assert.Equal(0.0, Math.Min(br.Pts[0].X, br.Pts[^1].X), 6);
            Assert.Equal(0.7, Math.Max(br.Pts[0].X, br.Pts[^1].X), 6);
        }

        // ③ 곧게 0.3 m 넘친 가지 = 벌어진 끝(전처럼 붙임)
        var n3 = new RawNet();
        n3.Pipes.Add(P(100, (0, -10), (0, 20)));
        n3.Pipes.Add(P(50, (5, 3), (-0.3, 3)));
        Assert.Contains(NetRepair.Check(n3, o), i => i.Kind == NetCheck.Gap && i.Pipe == 1);
    }

    // ★[JACK 1208 «넘어간 건 삭제하고 · 모자르면 잇고 끊어줘야»] 실측(관 30,714개 · 벌어진 끝 125건)의 꼴 넷
    [Fact]
    public void 넘어간_끝은_건넌_자리에서_자르고_상대_관을_나눈다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (50, 30), (50, -0.2)));                  // 본관을 0.2 m 넘어감
        var g = Assert.Single(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap);
        Assert.True(g.Fixable); Assert.Contains("넘어감", g.Text);
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.Equal(0, net.Pipes[1].Pts[^1].Y, 9); Assert.Equal(50, net.Pipes[1].Pts[^1].X, 9);      // 넘친 0.2 m 를 버림
        Assert.Equal(3, net.Pipes.Count);                                                             // 본관이 그 자리에서 나뉨
        var (ends, nodes) = NetRepair.Nodes(net, o.Tol);
        int at = nodes.FindIndex(q => Math.Abs(q.X - 50) < 1e-6 && Math.Abs(q.Y) < 1e-6);
        Assert.Equal(3, ends.Count(e => e.A == at || e.B == at));
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind is NetCheck.Gap or NetCheck.Unsplit or NetCheck.Cross);
    }

    [Fact]
    public void 모자란_끝은_곧게_늘려_붙이고_상대_관을_나눈다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (40, 30), (49.7, 0.9)));                 // 비스듬히 내려와 0.9 m 위에서 멈춤 — 곧게 늘리면 (50, 0)
        var g = Assert.Single(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap);
        Assert.True(g.Fixable); Assert.Contains("모자람", g.Text);
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.Equal(50, net.Pipes[1].Pts[^1].X, 6); Assert.Equal(0, net.Pipes[1].Pts[^1].Y, 6);      // 수직으로 떨어뜨린 (49.7, 0) 이 아니라 방향대로
        Assert.Equal(3, net.Pipes.Count);
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind is NetCheck.Gap or NetCheck.Unsplit);
    }

    [Fact]
    public void 곁을_지나는_끝은_확인만_하고_안_고친다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (10, 0.6), (60, 0.6)));                  // 본관과 나란히 0.6 m — 향하지 않음
        var gaps = NetRepair.Check(net, o).Where(i => i.Kind == NetCheck.Gap).ToList();
        Assert.Equal(2, gaps.Count);
        Assert.All(gaps, i => { Assert.False(i.Fixable); Assert.Contains("향하지 않음", i.Text); });
        Assert.False(NetRepair.Fix(net, o, new[] { NetCheck.Gap }).ContainsKey(NetCheck.Gap));
        Assert.Equal(2, net.Pipes.Count);
        Assert.Equal(0.6, net.Pipes[1].Pts[0].Y, 9); Assert.Equal(0.6, net.Pipes[1].Pts[^1].Y, 9);
    }

    [Fact]
    public void 이음점을_조금_지나친_가지는_안_나뉨이_아니라_벌어진_끝이고_그_이음점에_붙는다()
    {
        // 1208 스샷의 자리(그 끝을 0,0 으로 한 실측 모양): 두 본관이 (0.004, 0.017) 에서 이어져 있고 3.65 m 가지의 끝이 그 이음점을 1.7 cm 지나침
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(80, (-15.248, 3.475), (0.004, 0.017)));
        net.Pipes.Add(P(80, (0.004, 0.017), (3.593, -0.797), (19.401, -17.79)));
        net.Pipes.Add(P(80, (0, 0), (2.151, 2.95)));
        var iss = NetRepair.Check(net, o);
        Assert.DoesNotContain(iss, i => i.Kind == NetCheck.Unsplit);                                   // 전: 가지를 1.7 cm 자리에서 나누려 함
        var g = Assert.Single(iss, i => i.Kind == NetCheck.Gap);
        Assert.Equal(2, g.Pipe); Assert.True(g.Fixable);
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.Equal(3, net.Pipes.Count);                                                             // 토막이 안 생김
        Assert.Equal(0.004, net.Pipes[2].Pts[0].X, 9); Assert.Equal(0.017, net.Pipes[2].Pts[0].Y, 9);
        var (ends, nodes) = NetRepair.Nodes(net, o.Tol);
        int at = nodes.FindIndex(q => Math.Abs(q.X - 0.004) < 1e-6 && Math.Abs(q.Y - 0.017) < 1e-6);
        Assert.Equal(3, ends.Count(e => e.A == at || e.B == at));
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind is NetCheck.Gap or NetCheck.Unsplit);
    }

    // ── 독립 검토(1208 · 벌어진 끝 엔진)에서 나온 꼴
    [Fact]
    public void 줄_하나만_고치면_같은_상대_관의_다른_자리는_그대로이고_관이_사라지지_않는다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (20, 30), (20, 0.5)));
        net.Pipes.Add(P(50, (80, 30), (80, 0.5)));
        double len0 = net.Pipes[0].Length;
        Assert.True(NetRepair.FixGapAt(net, o, new P2(20, 0.5)));
        Assert.Equal(4, net.Pipes.Count);                                             // 본관이 (20, 0) 에서만 나뉨
        Assert.Equal(len0, net.Pipes.Where(p => Math.Abs(p.Pts[0].Y) < 1e-9 && Math.Abs(p.Pts[^1].Y) < 1e-9).Sum(p => p.Length), 6);      // 본관 길이 그대로(먼 쪽 토막이 안 사라짐)
        Assert.Equal(0.5, net.Pipes[2].Pts[^1].Y, 9);                                 // 다른 끝은 그대로
        Assert.Single(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap);
        Assert.False(NetRepair.FixGapAt(net, o, new P2(55, 55)));                     // 그 자리에 막힌 끝 없음
    }

    [Fact]
    public void 앞선_보정이_나눈_관의_끝도_자리로_찾아_고친다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (30, 20), (20.4, 20)));                  // 아래 가지의 가운데로 0.4 m 모자람 → 그 가지를 (20, 20) 에서 나눔
        net.Pipes.Add(P(50, (20, 30), (20, 0.5)));                   // 본관에 0.5 m 모자람
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind is NetCheck.Gap or NetCheck.Unsplit);
        Assert.Contains(net.Pipes, p => Math.Abs(p.Pts[^1].X - 20) < 1e-6 && Math.Abs(p.Pts[^1].Y) < 1e-6 || Math.Abs(p.Pts[0].X - 20) < 1e-6 && Math.Abs(p.Pts[0].Y) < 1e-6 && p.Pts[^1].Y > 1);
    }

    [Fact]
    public void 이미_건넌_관이_앞의_나란한_관보다_먼저다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(100, (0, -0.8), (100, -0.8)));
        net.Pipes.Add(P(50, (50, 30), (50, -0.5)));                  // 위 관을 0.5 m 넘어감 · 아래 관에는 0.3 m 모자람
        var g = Assert.Single(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap && i.Pipe == 2);      // (나란한 두 관의 끝끼리 0.8 m 도 따로 잡힌다 — 여기서는 가지의 끝만 본다)
        Assert.Contains("넘어감", g.Text); Assert.Equal(0, g.Other);      // 원인 관 = 건넌 위 관
        Assert.True(NetRepair.FixGapAt(net, o, new P2(50, -0.5)));
        Assert.Equal(0, net.Pipes[2].Pts[^1].Y, 9);
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind == NetCheck.Cross);
    }

    [Fact]
    public void 끝에_겹친_꼭짓점이_있어도_관이_접히지_않는다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (50, 30), (50, -0.3), (50, -0.3)));      // 본관을 0.3 m 넘어감 · 끝 꼭짓점이 겹쳐 있음
        Assert.Contains(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap && i.Fixable && i.Text.Contains("넘어감"));
        NetRepair.Fix(net, o, new[] { NetCheck.Gap });
        Assert.Equal(new[] { 30.0, 0.0 }, net.Pipes[1].Pts.Select(q => Math.Round(q.Y, 9)).ToArray());      // (50,30) → (50,0) 둘뿐 — 내려갔다 되돌아오지 않음
    }

    [Fact]
    public void 막힌_끝_곁의_진짜_T_는_안_나뉨으로_남는다()
    {
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (50, 30), (50, 0.6)));                   // 본관에 0.6 m 모자람
        net.Pipes.Add(P(50, (20, 1.4), (50, 1.4)));                  // 그 가지의 막힌 끝 0.8 m 위 가운데에 닿는 T
        var iss = NetRepair.Check(net, o);
        var g = Assert.Single(iss, i => i.Kind == NetCheck.Gap);
        Assert.Contains("모자람", g.Text);                            // 진짜 T 로 되돌려 자르지 않고 본관으로 늘림
        Assert.Contains(iss, i => i.Kind == NetCheck.Unsplit && i.Pipe == 1);
        Assert.Equal(1, NetRepair.SplitTouchedAt(net, o, new P2(50, 1.4)));
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind == NetCheck.Unsplit);
    }

    [Fact]
    public void 비스듬히_넘어간_끝도_만난_점에서_자른다()
    {
        // JACK 1208(스샷): 비스듬히 건너 1.4 m 더 나간 끝 — 직각 거리는 0.6 m(보정범위 안)라 잡히지만 관을 따라 잰 거리는 보정범위를 넘는다. 직각 방향이 아니라 만난 점으로
        var o = new RepairOptions();
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (100, 0)));
        net.Pipes.Add(P(50, (30, 9), (51.27, -0.6)));                // 기울기 약 24° — (50, 0) 쯤에서 건넘
        var g = Assert.Single(NetRepair.Check(net, o), i => i.Kind == NetCheck.Gap);
        Assert.True(g.Fixable); Assert.Contains("넘어감", g.Text);
        Assert.True(NetRepair.FixGapAt(net, o, new P2(51.27, -0.6)));
        var end = net.Pipes[1].Pts[^1];
        Assert.Equal(0, end.Y, 9);
        Assert.InRange(end.X, 49.9, 50.0);                           // 수직으로 떨어뜨린 (51.27, 0) 이 아님
        Assert.Equal(3, net.Pipes.Count);
    }
    // ★[JACK 1210 «흐름상 끊어진 관로는 오차범위와 관계없이 찾아져야 · 독립 관로 숫자 제한을 없애야»]
    [Fact]
    public void 큰_덩어리도_떨어져_있으면_독립_관로로_뜨고_끊긴_자리를_이을_수_있다()
    {
        var n = new RawNet();
        for (int k = 0; k < 10; k++) n.Pipes.Add(P(200, (k * 100, 0), (k * 100 + 100, 0)));            // 0~9 본관(이어짐)
        n.Pipes.Add(P(100, (500, 0.1), (500, 50)));                                                     // 10 가지 — 본관의 절점 (500, 0) 에서 0.1 m 끊김
        for (int k = 0; k < 7; k++) n.Pipes.Add(P(100, (500, 50 + k * 50), (500, 100 + k * 50)));       // 11~17 그 뒤로 이어진 관(덩어리 = 관 8개 — 지우는 크기 5 초과)
        n.Pipes.Add(P(80, (5000, 5000), (5020, 5000)));                                                 // 18 멀리 떨어진 부스러기
        var o = new RepairOptions { Gap = 0.01 };                                                       // 오차범위를 낮춰 «벌어진 끝»으로는 안 잡히는 때
        var iss = NetRepair.Check(n, o);
        Assert.DoesNotContain(iss, i => i.Kind == NetCheck.Gap);
        var big = iss.Where(i => i.Kind == NetCheck.Isolated && i.Pipe is >= 10 and <= 17).ToList();
        Assert.Equal(8, big.Count);                                                                     // 크기와 관계없이 전부
        Assert.All(big, i => { Assert.False(i.Fixable); Assert.Equal(0.1, i.LinkD, 6); });              // 가까운 것은 저절로 안 지움 — 이을 것
        var far = iss.Single(i => i.Kind == NetCheck.Isolated && i.Pipe == 18);
        Assert.True(far.Fixable); Assert.Equal(-1, far.LinkD);                                          // 먼 부스러기는 전처럼 지움
        Assert.True(NetRepair.JoinLinkAt(n, o, big[0].LinkFrom, big[0].LinkTo));
        var left = NetRepair.Check(n, o);
        Assert.DoesNotContain(left, i => i.Kind == NetCheck.Isolated && i.Pipe != 18);
        Assert.DoesNotContain(left, i => i.Kind is NetCheck.Gap or NetCheck.Unsplit);
    }

    [Fact]
    public void 끊긴_자리가_멀면_큰_덩어리는_확인만_하고_지우지_않는다()
    {
        var n = new RawNet();
        for (int k = 0; k < 10; k++) n.Pipes.Add(P(200, (k * 100, 0), (k * 100 + 100, 0)));
        for (int k = 0; k < 7; k++) n.Pipes.Add(P(100, (500, 12 + k * 50), (500, 62 + k * 50)));        // 본관에서 12 m 떨어진 관 7개
        var o = new RepairOptions();
        var iss = NetRepair.Check(n, o).Where(i => i.Kind == NetCheck.Isolated).ToList();
        Assert.Equal(7, iss.Count);
        Assert.All(iss, i => { Assert.False(i.Fixable); Assert.Equal(12, i.LinkD, 6); });
        NetRepair.Fix(n, o);
        Assert.Equal(17, n.Pipes.Count);
    }
    // [독립 검토 1210] 부스러기끼리 가까워도 서로를 «끊긴 자리»로 안 잡는다(전처럼 지움) · 붙을 자리가 상대 관의 끝 곁이면 그 끝으로(몇 cm 토막 없음)
    [Fact]
    public void 부스러기끼리는_끊긴_자리가_아니고_끝_곁에는_토막을_안_만든다()
    {
        var n = new RawNet();
        for (int k = 0; k < 10; k++) n.Pipes.Add(P(200, (k * 100, 0), (k * 100 + 100, 0)));
        n.Pipes.Add(P(80, (5000, 5000), (5020, 5000)));                                                 // 10 부스러기
        n.Pipes.Add(P(80, (5020.5, 5000), (5040, 5000)));                                               // 11 부스러기(10 과 0.5 m)
        for (int k = 0; k < 7; k++) n.Pipes.Add(P(100, (500.03, 0.5 + k * 50), (500.03, 50.5 + k * 50)));   // 12~18 본관 절점 (500, 0) 곁 3 cm 비켜 0.5 m 끊김
        var o = new RepairOptions { Gap = 0.01 };
        var iss = NetRepair.Check(n, o);
        Assert.All(iss.Where(i => i.Kind == NetCheck.Isolated && i.Pipe is 10 or 11), i => Assert.True(i.Fixable));
        var big = iss.First(i => i.Kind == NetCheck.Isolated && i.Pipe == 12);
        Assert.Equal(500, big.LinkTo.X, 9); Assert.Equal(0, big.LinkTo.Y, 9);                           // 본관의 절점으로 당김
        Assert.True(NetRepair.JoinLinkAt(n, o, big.LinkFrom, big.LinkTo));
        Assert.Equal(19, n.Pipes.Count);                                                                // 본관을 3 cm 자리에서 나누지 않음
        Assert.DoesNotContain(NetRepair.Check(n, o), i => i.Kind is NetCheck.ShortPipe || (i.Kind == NetCheck.Isolated && i.Pipe >= 12));
    }

    // ★[JACK 1210 스샷 «보정은 했지만 짜투리가 안 지워졌어»] 다른 관을 0.3 m 넘어가서 그린 끝 — 나누면 그 0.3 m 짜투리는 지운다(먼 쪽 토막 · 긴 가지는 그대로)
    [Fact]
    public void 분할오류를_고치면_넘어간_짧은_짜투리는_지운다()
    {
        var n = new RawNet();
        n.Pipes.Add(P(200, (0, 0), (200, 0)));                 // 0 본관
        n.Pipes.Add(P(100, (100, 80), (100, -0.3)));           // 1 가지 — 본관을 0.3 m 넘어감(본관은 가지의 가운데에 «닿음» · 가지도 본관의 가운데를 지남)
        n.Pipes.Add(P(100, (100, 80), (60, 120)));             // 2 가지에 이어진 관
        var o = new RepairOptions { Gap = 0.01 };              // 오차범위를 낮춰 «넘어감 — 자름»으로는 안 잡히는 때
        // 본관의 (100, 0) 에서 가지를 나눔(가지의 가운데에 본관이 닿음 — 엇갈림을 잇는 것과 같은 자리)
        Assert.True(NetRepair.SplitTouchedAt(n, o, new P2(100, 0)) >= 1);
        Assert.DoesNotContain(n.Pipes, p => p.Length <= 0.5);                                       // 0.3 m 짜투리 없음
        Assert.Contains(n.Pipes, p => Math.Abs(p.Length - 80) < 1e-6);                              // 가지의 긴 쪽은 그대로
        Assert.Equal(200, n.Pipes.Where(p => Math.Abs(p.Pts[0].Y) < 1e-9 && Math.Abs(p.Pts[^1].Y) < 1e-9).Sum(p => p.Length), 6);   // 본관 길이 그대로(둘로 나뉨)
    }

    [Fact]
    public void 계량기가_달린_짧은_끝이나_긴_가지는_짜투리로_지우지_않는다()
    {
        var n = new RawNet();
        n.Pipes.Add(P(200, (0, 0), (200, 0)));
        n.Pipes.Add(P(100, (100, 80), (100, -0.3)));
        n.Meters.Add(new RawMeter { At = new P2(100, -0.3), Key = "A" });      // 그 끝에 계량기
        var o = new RepairOptions { Gap = 0.01 };
        NetRepair.SplitTouchedAt(n, o, new P2(100, 0));
        Assert.Contains(n.Pipes, p => Math.Abs(p.Length - 0.3) < 1e-6);
        var m = new RawNet();
        m.Pipes.Add(P(200, (0, 0), (200, 0)));
        m.Pipes.Add(P(100, (100, 80), (100, -3)));                             // 3 m 넘어간 것은 짜투리가 아니다(가지)
        NetRepair.SplitTouchedAt(m, o, new P2(100, 0));
        Assert.Contains(m.Pipes, p => Math.Abs(p.Length - 3) < 1e-6);
    }
    // ★[JACK 1210 «누락 없이 GL»] 표고를 못 읽은 절점은 이웃 절점의 표고 평균으로 메운다(읽힌 절점에서 한 겹씩) — 메운 절점은 ElevGuess 에
    [Fact]
    public void 표고를_못_읽은_절점은_이웃_절점_평균으로_메운다()
    {
        var net = new RawNet();
        for (int k = 0; k < 4; k++) net.Pipes.Add(P(100, (k * 100, 0), (k * 100 + 100, 0)));      // 절점 x = 0, 100, 200, 300, 400
        // x = 100 · 200 만 못 읽음(평지) — 0 → 30 · 300 → 36 · 400 → 38
        double? Elev(P2 q) => q.X < 50 ? 30 : q.X > 350 ? 38 : q.X > 250 ? 36 : (double?)null;
        var b = NetRepair.Build(net, new RepairOptions(), Elev, depth: 0);
        Assert.Empty(b.NoElev);
        Assert.Equal(2, b.ElevGuess.Count);
        double Z(double x) => b.Net.Nodes.Single(n => Math.Abs(n.X - x) < 1e-6).Elev;
        Assert.Equal(30, Z(100), 6);       // 이웃 가운데 읽힌 것은 x = 0 뿐
        Assert.Equal(36, Z(200), 6);       // 이웃 가운데 읽힌 것은 x = 300 뿐(같은 겹에서는 메운 값을 안 씀)
        Assert.Contains(b.Notes, s => s.Contains("이웃 절점의 표고 평균"));
    }

    // ★[JACK 1210 «끝점 둘레 0.3 안에 절점이 있다면 그리로 붙이고 · 무조건 끊으면 미세하게 작은 관이 생긴다»]
    [Fact]
    public void 닿은_자리_곁에_절점이_있으면_나누지_않고_그_절점으로_모은다()
    {
        // ① 긴 관이 절점을 1.2 cm 넘어감(막힌 끝) → 긴 관의 끝을 절점으로 당김(토막 없음)
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 100), (0, -0.012)));
        net.Pipes.Add(P(100, (50, 0), (0, 0)));
        net.Pipes.Add(P(100, (0, 0), (-50, 0)));
        var o = new RepairOptions { Gap = 0.01, Tol = 0.01 };
        Assert.Contains(NetRepair.Check(net, o), x => x.Kind == NetCheck.Unsplit);
        NetRepair.SplitTouchedAt(net, o, new P2(0, 0));
        Assert.Equal(3, net.Pipes.Count);
        Assert.Equal(0, net.Pipes[0].Pts[^1].Y, 6);
        Assert.DoesNotContain(NetRepair.Check(net, o), x => x.Kind == NetCheck.Unsplit);
        // ② 가지 관의 끝이 본관의 절점에서 20 cm 떨어진 몸에 닿음(그 절점에는 다른 관이 붙어 있음) → 가지 끝을 절점으로(20 cm 관 없음)
        var n2 = new RawNet();
        n2.Pipes.Add(P(100, (0, 0), (100, 0)));
        n2.Pipes.Add(P(100, (100, 0), (200, 0)));
        n2.Pipes.Add(P(100, (99.8, 50), (99.8, 0)));
        NetRepair.Fix(n2, o, new[] { NetCheck.Unsplit });
        Assert.Equal(3, n2.Pipes.Count);
        Assert.Equal(100, n2.Pipes[2].Pts[^1].X, 6);
        Assert.DoesNotContain(n2.Pipes, q => q.Length < 1);
        // ③ 둘레에 절점이 없으면 전처럼 나눈다
        var n3 = new RawNet();
        n3.Pipes.Add(P(100, (0, 0), (100, 0)));
        n3.Pipes.Add(P(100, (50, 50), (50, 0)));
        NetRepair.Fix(n3, o, new[] { NetCheck.Unsplit });
        Assert.Equal(3, n3.Pipes.Count);
    }

    // [독립 검토 1210 높음] 대상 관의 끝이 다른 관의 몸에 닿아 있으면(T) 막힌 끝이 아니다 — 끝을 당겨 그 연결을 끊지 않는다
    [Fact]
    public void 몸에_닿은_끝은_당기지_않는다()
    {
        var net = new RawNet();
        net.Pipes.Add(P(100, (-50, 0), (50, 0)));
        net.Pipes.Add(P(100, (0, 100), (0, 0)));
        net.Pipes.Add(P(100, (30, 0.2), (0, 0.2)));
        var o = new RepairOptions { Gap = 0.01, Tol = 0.01 };
        NetRepair.Fix(net, o, new[] { NetCheck.Unsplit });
        var (comp, sizes) = NetRepair.Components(net, o.Tol);
        Assert.Single(sizes);
    }
}
