using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>★[중간 점검 1209] 계산 엔진 중간 점검에서 나온 결함을 고친 것의 시험(지적의 실패 시나리오 그대로).</summary>
public class MidCheck1209Tests
{
    private static RawPipe P(double dia, params (double X, double Y)[] pts) => new() { DiaMm = dia, Pts = pts.Select(q => new P2(q.X, q.Y)).ToList() };

    // ── H1 · H3
    [Theory]
    [InlineData("12,345", 12345)]
    [InlineData("D1,200", 1200)]
    [InlineData("1,234,567", 1234567)]
    [InlineData("-5", -5)]
    [InlineData("D-100", 100)]       // 이름 꼴의 «-» 는 부호 아님
    [InlineData("150mm", 150)]
    [InlineData("1,23", 1)]          // 쉼표 뒤가 3자리가 아니면 천 단위 쉼표 아님
    [InlineData("12,3456", 12)]
    [InlineData("150.5", 150.5)]
    public void H1_숫자_읽기는_천_단위_쉼표와_부호를_살린다(string s, double want) => Assert.Equal(want, NetImport.Number(s), 9);

    [Fact]
    public void H3_CSV_는_따옴표_안의_쉼표를_칸_글로_읽는다()
    {
        string path = Path.Combine(Path.GetTempPath(), "mid1209_" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            File.WriteAllText(path, "번호,사용량\r\n\"A-001\",\"1,234\"\r\n\r\nB-002,5\r\n", new System.Text.UTF8Encoding(true));
            var rows = NetImport.ReadTable(path);
            Assert.Equal(3, rows.Count);
            Assert.Equal(new[] { "A-001", "1,234" }, rows[1]);
            Assert.Equal(new[] { "B-002", "5" }, rows[2]);
        }
        finally { File.Delete(path); }
    }

    // ── H2
    [Fact]
    public void H2_net_저장은_관별_고정_조도를_일괄_조도로_덮지_않는다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, Head = 50 });
        net.Nodes.Add(new HydroNode { Id = "A", X = 100 });
        net.Nodes.Add(new HydroNode { Id = "B", X = 200 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "A", Length = 100, DiaMm = 200, Rough = 95, RoughFixed = true });
        net.Pipes.Add(new HydroPipe { Id = "P2", From = "A", To = "B", Length = 100, DiaMm = 200, Rough = 100 });
        net.Options.RoughAll = 130;
        var f = EpaNetBridge.FromNet(net);
        Assert.Equal(95, double.Parse(f.Pipes.Single(l => l.Id == "P1").Data[4], System.Globalization.CultureInfo.InvariantCulture), 9);
        Assert.Equal(130, double.Parse(f.Pipes.Single(l => l.Id == "P2").Data[4], System.Globalization.CultureInfo.InvariantCulture), 9);
    }

    // ── H4
    [Fact]
    public void H4_엇갈림_보정은_상한_50건에_걸리면_남은_수를_알린다()
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (1100, 0)));
        for (int i = 0; i < 52; i++) net.Pipes.Add(P(100, (10 + 20 * i, -20), (10 + 20 * i, 20)));
        var o = new RepairOptions { JoinCross = true };
        var notes = new List<string>();
        var done = NetRepair.Fix(net, o, new[] { NetCheck.Cross }, notes);
        Assert.Equal(50, done[NetCheck.Cross]);
        Assert.Contains(notes, t => t.Contains("상한에 걸려 남은 2건"));
        Assert.Equal(2, NetRepair.Check(net, o).Count(i => i.Kind == NetCheck.Cross));
        // 기존 오버로드는 그대로 돈다
        Assert.Equal(2, NetRepair.Fix(net, o, new[] { NetCheck.Cross })[NetCheck.Cross]);
    }

    // ── H5
    [Fact]
    public void H5_해석에서_빠진_관에_붙은_계량기_수요는_합계에서_빼고_알린다()
    {
        var raw = new RawNet();
        raw.Pipes.Add(P(100, (0, 0), (100, 0)));
        raw.Pipes.Add(P(100, (500, 0), (500, 20), (500, 0.001)));      // 자기 고리(시점 = 종점 절점) — 해석에서 빠짐
        raw.Meters.Add(new RawMeter { At = new P2(500.5, 10), Key = "L", Demand = 2 });
        raw.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        var b = NetRepair.Build(raw, new RepairOptions());
        Assert.Equal(b.Net.Nodes.Sum(n => n.Demand), b.DemandTotal, 9);
        Assert.Equal(0, b.DemandTotal, 9);
        Assert.Contains(b.Notes, t => t.Contains("해석에서 빠진 절점의 수요 2"));
        Assert.Equal(2, b.DemandLost, 9);
    }

    // ── H6
    [Fact]
    public void H6_공급_점이_멀리_붙거나_같은_절점에_붙으면_알린다()
    {
        var raw = new RawNet();
        raw.Pipes.Add(P(100, (0, 0), (100, 0)));
        raw.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50, Label = "S1" });
        raw.Sources.Add(new RawSource { At = new P2(1, 1), Head = 55, Label = "S2" });
        raw.Sources.Add(new RawSource { At = new P2(100, 5000), Head = 60, Label = "S3" });
        var b = NetRepair.Build(raw, new RepairOptions());
        Assert.Contains(b.Notes, t => t.Contains("가장 먼 것 S3") && t.Contains("5000"));
        Assert.Contains(b.Notes, t => t.Contains("두 공급 점이 같은 절점에 붙음") && t.Contains("S1 · S2"));
    }

    // ── H7
    [Fact]
    public void H7_INP_의_EMITTERS_QUALITY_SOURCES_MIXING_줄이_절점_종류별로_들어간다()
    {
        const string inp = "[JUNCTIONS]\nJ1 10 0\n[RESERVOIRS]\nR1 50\n[TANKS]\nT1 10 5 1 10 20 0\n[PIPES]\nP1 R1 J1 100 200 100 0 Open\n[EMITTERS]\nJ1 0.5\n[QUALITY]\nJ1 0.2\nR1 1.5\n[SOURCES]\nJ1 CONCEN 2.5\n[MIXING]\nT1 FIFO\n[END]\n";
        var f = EpaNetBridge.ReadInp(inp);
        var j = f.Junctions.Single(); var r = f.Reservoirs.Single(); var t = f.Tanks.Single();
        Assert.Equal("0.5", j.Data[6]);
        Assert.Equal("0.2", j.Data[7]);
        Assert.Equal("1.5", r.Data[4]);
        Assert.Equal("2.5", j.Data[8]);
        Assert.Equal("FIFO", t.Data[9]);
    }

    // ── H8
    [Fact]
    public void H8_통째의_관_값은_나뉜_토막_모두에_들어간다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "N1", X = 0, Y = 0 });
        net.Nodes.Add(new HydroNode { Id = "N2", X = 50, Y = 0 });
        net.Nodes.Add(new HydroNode { Id = "N3", X = 100, Y = 0 });
        net.Pipes.Add(new HydroPipe { Id = "Pa", From = "N1", To = "N2", Length = 50, DiaMm = 100, Source = "S1" });
        net.Pipes.Add(new HydroPipe { Id = "Pb", From = "N2", To = "N3", Length = 50, DiaMm = 100, Source = "S1" });
        var ed = new HydroEdits { Inherit = false };
        ed.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 300, Src = "S1", At = "0,0;100,0" };
        var lost = ed.Apply(net);
        Assert.Empty(lost);
        Assert.All(net.Pipes, p => Assert.Equal(300, p.DiaMm));
    }

    // ── H10
    [Fact]
    public void H10_끊긴_결과_줄은_알리고_건너뛴다()
    {
        var r = HydroResult.Parse("N\tJ1\t12.3\nL\tP1\t1\nN\tJ2\t1\t2\t3\nOK\t1\n");
        Assert.True(r.Ok);
        Assert.Equal(2, r.Warnings.Count(w => w.Contains("칸이 모자람")));
        Assert.Single(r.Nodes);
        Assert.Empty(r.Pipes);
    }

    // ── H11
    [Fact]
    public void H11_해석_파일_이름에_프로세스_번호가_붙고_시간_초과_뒤에도_끝난_다음_돌아온다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, Head = 50 });
        net.Nodes.Add(new HydroNode { Id = "A", X = 100 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "A", Length = 100, DiaMm = 200, Rough = 100 });
        string dir = Path.Combine(Path.GetTempPath(), "mid1209_run_" + Guid.NewGuid().ToString("N"));
        try
        {
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var res = HydroRunner.Run(net, cmd, dir, 1500);       // 도우미 대신 cmd — 결과를 안 쓰거나 시간 초과 — 어느 쪽이든 파일 이름만 본다
            Assert.False(res.Ok);
            Assert.True(File.Exists(Path.Combine(dir, $"net_{Environment.ProcessId}.inp")));
            Assert.False(File.Exists(Path.Combine(dir, "net.inp")));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    // ── G1
    private sealed class Dummy { public int A { get; set; } }

    [Fact]
    public void G1_PipeJson_Load_오버로드는_실패_까닭을_돌려준다()
    {
        Assert.Null(PipeJson.Load<Dummy>("{깨진", out string? err));
        Assert.False(string.IsNullOrEmpty(err));
        Assert.Equal(7, PipeJson.Load<Dummy>("{\"A\":7}", out err)!.A);
        Assert.Null(err);
        Assert.Null(PipeJson.Load<Dummy>("{깨진"));          // 기존 Load 는 그대로 null
    }

    // ── G2
    [Fact]
    public void G2_꺾인_점_둘이_1e_5_m_로_붙어도_수량_산출이_죽지_않는다()
    {
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(50, 0), new P2(50, 0.00001), new P2(100, 0.00001) });
        var route = new RouteData();
        route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = plan.Length, Pipe = PipeCatalog.Make("DCIP", 300) });
        var tris = new List<(P3, P3, P3)> { (new P3(-50, -50, 10), new P3(250, -50, 10), new P3(250, 250, 10)), (new P3(-50, -50, 10), new P3(250, 250, 10), new P3(-50, 250, 10)) };
        var ctx = new RouteContext
        {
            Route = route, Plan = plan, Tin = new TinIndex(tris),
            Profile = new DH.Pipe.Core.Profile.ProfileLine(new[] { (0.0, 8.0), (plan.Length, 8.0) }),
        };
        var sum = Summary.Build(ctx, RouteEngine.BuildRows(ctx, 0, plan.Length), Pl.Const(0, plan.Length, 10));
        Assert.Equal(2, sum.Bends.Count(b => !b.Vertical));      // 둘 다 남는다(열쇠 Round(Sta,4) 가 겹치는 경우)
    }

    // ── G3
    [Fact]
    public void G3_누수지점은_분석_기간_연도_안의_것만_배수관마다_센다()
    {
        var zones = new List<DiagZone> { new("A", DiagZonesTests.Box(0, 0, 100, 100)) };
        var pipes = new List<DiagPipe> { DiagZonesTests.MainPipe("P1", 10, 50, 90, 50) };
        DiagPoint Leak(string? year) => new(new P2(50, 55), DiagKind.Leak, year == null ? new() : new() { ["발생연도"] = year });
        var pts = new List<DiagPoint> { Leak("2015"), Leak("2022-05-03"), Leak("2023"), Leak("2024"), Leak(null) };
        var s = DiagZones.Build(zones, pipes, pts);
        Assert.Equal(5, s.LeakCount[0]);
        var c = s.LeakCountInYears(2022, 2024, out int noYear);      // 분석 2024 · 3년 → 2022 ~ 2024
        Assert.Equal(4, c[0]);                                        // 2015 는 빠지고 · 연도 없는 1건은 센다
        Assert.Equal(1, noYear);
    }

    // ── G8
    [Fact]
    public void G8_조도_보정은_MinStep_0_이어도_끝난다()
    {
        var init = new Dictionary<string, double> { ["g"] = 100 };
        var meas = new Dictionary<string, double> { ["A"] = 30 };
        var o = new HydCalibOptions { MinC = 100, MaxC = 100, MinStep = 0, MaxEvaluations = 1_000_000 };      // 후보가 모두 건너뛰어짐
        HydCalibResult? r = null;
        var t = Task.Run(() => r = HydDiag.Calibrate(init, meas, c => new Dictionary<string, double> { ["A"] = 20 + 0.1 * c["g"] }, o));
        Assert.True(t.Wait(10000));
        Assert.NotNull(r);
        Assert.True(r!.History.Count < 100);
    }

    // ── G9
    [Fact]
    public void G9_온도가_한_가지뿐이면_같은_온도_점들의_Kb_평균()
    {
        Assert.Equal(-0.004, WaterQualityDiag.KbAt(new[] { (10.0, -0.002), (10.0, -0.006) }, 20), 12);
    }

    // ── 독립 검토(1209 2차) — 누수 연도 규칙 하나로 · 기간 끝 해 · 구역 건수
    [Theory]
    [InlineData("LEK_YMD", "20150402", 2015)]       // DBF 날짜 칸 꼴 · 표준 누수지점 칸 이름
    [InlineData("발생일자", "2022-05-03", 2022)]
    [InlineData("발생연도", "２０２５년", 2025)]        // 전각 숫자(전에는 점수평가 전체가 실행 불가)
    [InlineData("발생연도", "미상", null)]
    [InlineData("UPD_DATE", "2025-01-10", null)]     // 갱신 날짜는 사고 날이 아님
    public void 누수_연도는_날짜_꼴과_칸_이름을_가려_읽는다(string key, string value, int? want)
        => Assert.Equal(want, DiagSet.LeakYear(new() { [key] = value }));

    [Fact]
    public void 누수_연도는_설치년도보다_발생_칸을_먼저_본다()
    {
        Assert.Equal(2025, DiagSet.LeakYear(new() { ["설치년도"] = "1998", ["발생일자"] = "2025-04-02" }));
        Assert.Equal(2021, DiagSet.LeakYear(new() { ["비고"] = "x", ["조사일자"] = "2021-01-01" }));      // 발생 칸이 없으면 다른 날짜 칸
    }

    [Fact]
    public void 구역_누수_건수와_기간_끝_해는_같은_규칙으로_센다()
    {
        var zones = new List<DiagZone> { new("A", DiagZonesTests.Box(0, 0, 100, 100)), new("B", DiagZonesTests.Box(200, 0, 300, 100)) };
        var pipes = new List<DiagPipe> { DiagZonesTests.MainPipe("P1", 10, 50, 90, 50), DiagZonesTests.MainPipe("P2", 210, 50, 290, 50) };
        DiagPoint Leak(double x, string? ymd) => new(new P2(x, 55), DiagKind.Leak, ymd == null ? new() : new() { ["LEK_YMD"] = ymd });
        var pts = new List<DiagPoint> { Leak(50, "20150402"), Leak(50, "20250101"), Leak(50, null), Leak(250, "20260301"), Leak(250, "20230505") };
        var s = DiagZones.Build(zones, pipes, pts);
        Assert.Equal(2026, s.LeakLatestYear());
        var z = s.LeakZoneCountInYears(2024, 2026, 2);
        Assert.Equal(2, z[0]);      // 2025 · 연도 없음(기간 안으로 셈) — 2015 는 빠짐
        Assert.Equal(1, z[1]);      // 2026 — 2023 은 빠짐
    }

    // ── 독립 검토 6 · 7 · 8 — CSV 칸 가운데 따옴표 · 머리 줄로 구분자 · 관경 상한
    [Fact]
    public void CSV_칸_가운데의_따옴표는_글자로_읽는다()
    {
        var recs = DH.Pipe.Core.Hydro.Analysis.PriceTable.Records("A-001,12\"관,5\r\nB-002,1,2\r\n");
        Assert.Equal(2, recs.Count);
        Assert.Equal(new[] { "A-001", "12\"관", "5" }, recs[0]);
        Assert.Equal(new[] { "B-002", "1", "2" }, recs[1]);
    }

    [Fact]
    public void 쉼표_CSV_의_칸_안_탭은_구분자로_보지_않는다()
    {
        string path = Path.Combine(Path.GetTempPath(), "mid1209_" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            File.WriteAllText(path, "번호,주소\r\nA-001,서울\t중구\r\n", new System.Text.UTF8Encoding(true));
            var rows = NetImport.ReadTable(path);
            Assert.Equal(new[] { "A-001", "서울\t중구" }, rows[1]);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("D150", 150)]
    [InlineData("150,200", 0)]       // 값 목록이 천 단위로 붙어 150200 mm — 관경 미입력으로
    [InlineData("-100", 0)]
    [InlineData("１５０", 150)]       // 전각 숫자
    public void 관경_칸은_상한을_넘거나_0_이하면_미입력으로_본다(string s, double want) => Assert.Equal(want, NetImport.DiaMm(s), 9);

    // ── 독립 검토 14 — 공급 점이 이음 허용 거리 안이면 알리지 않는다
    [Fact]
    public void 공급_점이_허용_거리_안이면_거리_알림이_없다()
    {
        var raw = new RawNet();
        raw.Pipes.Add(P(100, (0, 0), (100, 0)));
        raw.Sources.Add(new RawSource { At = new P2(0, 0.03), Head = 50, Label = "S1" });
        var b = NetRepair.Build(raw, new RepairOptions());
        Assert.DoesNotContain(b.Notes, t => t.Contains("가장 먼 것"));
    }
}
