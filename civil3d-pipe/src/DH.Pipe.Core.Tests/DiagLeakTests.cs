using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;
using static DH.Pipe.Core.Tests.DiagZonesTests;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 누수량 분석 · 관 배분 · 관망에 싣기 · 수압 누수계수 방식 — 녹화_누수량배분_1208(실제 Dr.Pipe 화면의 숫자)과 설명서 73쪽 예제로 검산.
/// </summary>
public class DiagLeakTests
{
    private static double R2(double v) => Math.Round(v + 1e-12, 2, MidpointRounding.AwayFromZero);

    [Fact]
    public void 월_값은_30_으로_나눈다_녹화_2_1()
    {
        Assert.Equal(5057.8, DiagLeak.PerDay(151734), 9);           // 조인된 사용량 151,734 ㎥/월
        Assert.Equal(4000, DiagLeak.PerDay(120000), 9);
        Assert.Equal(5000, DiagLeak.PerDay(150000), 9);
        Assert.Equal(2772.8, DiagLeak.PerDay(83184), 9);
        Assert.Equal(2285, DiagLeak.PerDay(68550), 9);
    }

    [Fact]
    public void 배경누수_단위와_계수_녹화_3_2_검산()
    {
        // 길이 m × 0.00192(수압 50 · ICF 4) · 급수시설 = 급수전 × 0.12
        Assert.Equal(1.92, DiagLeak.Background(1000, 0, 0, 50).Main, 12);
        Assert.Equal(61.44, DiagLeak.Background(0, 512, 1024, 50).Conn, 9);       // 소블록4 계량기수 512
        Assert.Equal(88.32, DiagLeak.Background(0, 736, 1472, 50).Conn, 9);       // 소블록3 736 전
        // 구역 표 세 몫(급수관 연장 = 옥내로 되짚은 km + 급수전 × 2 m)
        var z3 = DiagLeak.Background(26.15 / 0.00192, 736, 26.97 / 0.0032 + 736 * 2, 50);
        Assert.Equal((26.15, 88.32, 26.97, 141.44), (R2(z3.Main), R2(z3.Conn), R2(z3.Service), R2(z3.Total)));
        var z4 = DiagLeak.Background(26.27 / 0.00192, 512, 29.23 / 0.0032 + 512 * 2, 50);
        Assert.Equal((26.27, 61.44, 29.23, 116.94), (R2(z4.Main), R2(z4.Conn), R2(z4.Service), R2(z4.Total)));
        // 급수전마다 빼는 길이를 0 으로 하면 설명서 45쪽 식 그대로
        var o0 = new DiagLeakOptions { ServiceDeductPerConnM = 0 };
        Assert.Equal(26.97, R2(DiagLeak.Background(0, 0, 26.97 / 0.0032, 50, o0).Service));
        Assert.Equal(0, DiagLeak.Background(0, 3, 4, 50).Service);                  // 급수관 4 m < 급수전 3 × 2 m → 0 에서 자름
        Assert.Equal(0, DiagLeak.Background(1000, 5, 100, 0).Total);                  // 평균수압 0 → 0
    }

    /// <summary>녹화 3.3 관로 상세 표(소블록3) — 순번 · 관로길이 · 급수관연장 · 급수전수 · 배경누수량.</summary>
    public static readonly (int No, double L, double S, int C, double Bg)[] Table33 =
    {
        (3, 3.89, 0, 0, 0.01), (9, 343.96, 0, 0, 0.66), (10, 55.37, 0, 0, 0.11), (11, 56.14, 14.62, 5, 0.72), (12, 51.77, 15.17, 2, 0.38),
        (13, 4.65, 0, 0, 0.01), (15, 4.83, 0, 0, 0.01), (16, 1.33, 0, 0, 0.00), (17, 56.04, 12.03, 2, 0.37), (18, 145.97, 0, 0, 0.28),
        (19, 12.42, 0, 0, 0.02), (20, 9.99, 0, 0, 0.02), (21, 103.26, 33.86, 5, 0.87), (22, 31.59, 0, 0, 0.06), (23, 214.03, 197.59, 3, 1.38),
        (24, 87.66, 161.83, 7, 1.48), (25, 127.25, 0, 0, 0.24), (26, 234.3, 0, 0, 0.45), (27, 3.55, 0, 0, 0.01), (28, 17.32, 0, 0, 0.03),
        (29, 50.44, 322.93, 8, 2.04), (30, 25.91, 0, 0, 0.05), (31, 83.66, 86.19, 7, 1.23), (32, 192.92, 26.94, 1, 0.57), (33, 13.02, 52.34, 4, 0.65),
        (34, 248.61, 5.81, 2, 0.72), (35, 20.84, 0, 0, 0.04), (36, 5.46, 0, 0, 0.01),
    };

    [Fact]
    public void 녹화_관로_상세_표_28줄이_관마다_식으로_맞는다()
    {
        foreach (var (no, l, s, c, bg) in Table33)
            Assert.True(R2(DiagLeak.Background(l, c, s, 50).Total) == bg, $"관 {no}: {DiagLeak.Background(l, c, s, 50).Total:0.0000} ↔ 표 {bg}");
        // 원문 식 그대로(급수전마다 빼는 길이 0)면 급수관이 붙은 관은 조금 크다(관 23: 1.40 ↔ 표 1.38) — 길이만 있는 관은 같음
        var o0 = new DiagLeakOptions { ServiceDeductPerConnM = 0 };
        Assert.Equal(1.40, R2(DiagLeak.Background(214.03, 3, 197.59, 50, o0).Total));
        Assert.Equal(0.66, R2(DiagLeak.Background(343.96, 0, 0, 50, o0).Total));
    }

    /// <summary>녹화 소블록 하나를 꾸민다 — 배수관 14줄(가로) · 계량기마다 급수관 하나(세로) · 계량기는 급수관 끝.</summary>
    private static void Block(double ox, double mainM, int meters, double serviceM, List<DiagPipe> pipes, List<DiagPoint> pts)
    {
        for (int k = 0; k < 14; k++)
        {
            double y = 30 + 65 * k, len = k < 13 ? 980 : mainM - 13 * 980;
            pipes.Add(new DiagPipe($"Z{ox}_M{k}", new List<P2> { new(ox + 10, y), new(ox + 10 + len, y) }, 100, "DCIP", 1990, false));
        }
        double svc = serviceM / meters;
        for (int j = 0; j < meters; j++)
        {
            double y = 30 + 65 * (j % 14), x = ox + 20 + j / 14 * 16;
            pipes.Add(Svc($"Z{ox}_S{j}", x, y, x, y + svc));
            pts.Add(Pt(x, y + svc, DiagKind.Meter));
        }
    }

    private static (DiagSet Set, Dictionary<string, DiagZoneFlow> Flows) Recording()
    {
        var pipes = new List<DiagPipe>(); var pts = new List<DiagPoint>();
        Block(0, 26.15 / 0.00192, 736, 26.97 / 0.0032 + 736 * 2, pipes, pts);
        Block(1000, 26.27 / 0.00192, 512, 29.23 / 0.0032 + 512 * 2, pipes, pts);
        var zones = new List<DiagZone> { new("소블록3", Box(0, 0, 1000, 1000)), new("소블록4", Box(1000, 0, 2000, 1000)) };
        var flows = new Dictionary<string, DiagZoneFlow>
        {
            ["소블록3"] = new(DiagLeak.PerDay(120000), DiagLeak.PerDay(83184), 50),
            ["소블록4"] = new(DiagLeak.PerDay(150000), DiagLeak.PerDay(68550), 50),
        };
        return (DiagZones.Build(zones, pipes, pts), flows);
    }

    [Fact]
    public void 녹화_소블록3_4의_무수_배경_파열을_그대로_낸다()
    {
        var (set, flows) = Recording();
        Assert.DoesNotContain(set.Issues, i => i.Kind != "NOTE");
        var r = DiagLeak.Analyze(set, flows);
        Assert.Equal(2, r.Zones.Count);
        var z3 = r.Zones.Single(z => z.Name == "소블록3");
        Assert.Equal(1227.2, z3.NonRevenue, 6);
        Assert.Equal(26.15, z3.Bg.Main, 6); Assert.Equal(88.32, z3.Bg.Conn, 6); Assert.Equal(26.97, z3.Bg.Service, 6);
        Assert.Equal(141.44, z3.Background, 6); Assert.Equal(1085.76, z3.Burst, 6); Assert.Equal(1227.2, z3.Leak, 6);
        var z4 = r.Zones.Single(z => z.Name == "소블록4");
        Assert.Equal(2715, z4.NonRevenue, 6);
        Assert.Equal(26.27, z4.Bg.Main, 6); Assert.Equal(61.44, z4.Bg.Conn, 6); Assert.Equal(29.23, z4.Bg.Service, 6);
        Assert.Equal(116.94, z4.Background, 6); Assert.Equal(2598.06, z4.Burst, 6);
        Assert.Equal(512, z4.Pipes.Sum(p => p.Conns));
        // 관망해석 기록 칸(녹화 6장): 사용량 5057.80 · 누수량 3942.20 · 총 9000
        Assert.Equal(5057.8, r.UseM3PerDay, 6);
        Assert.Equal(3942.2, r.BackgroundM3PerDay + r.BurstM3PerDay, 6);
        Assert.Equal(9000, r.InflowM3PerDay, 9);
        // 관의 합 = 구역 값(배경 · 파열 모두)
        foreach (var z in r.Zones)
        {
            Assert.Equal(z.Background, z.Pipes.Sum(p => p.Background), 9);
            Assert.Equal(z.Burst, z.Pipes.Sum(p => p.Burst), 9);
            Assert.Equal("길이", z.Weight);          // 누수 이력 없음 → 길이 비례
        }
        Assert.Equal(69.32, z3.RevenueRatioPct!.Value, 9);
    }

    [Fact]
    public void 파열누수는_관재질_연도_묶음마다_m_당_값_하나_이력_비례()
    {
        var zones = new List<DiagZone> { new("Z1", Box(0, 0, 1000, 1000)), new("Z2", Box(1000, 0, 2000, 1000)) };
        var pipes = new List<DiagPipe>
        {
            MainPipe("A1", 100, 100, 200, 100, "DCIP", 1989, 100), MainPipe("A2", 100, 300, 300, 300, "DCIP", 1989, 350),
            MainPipe("B1", 100, 500, 250, 500, "PE", 2000), MainPipe("C1", 100, 700, 400, 700, "SP", 2002, 500),
            MainPipe("C2", 1100, 700, 1200, 700, "SP", 2002, 500),
        };
        var pts = new List<DiagPoint>
        {
            Pt(150, 102, DiagKind.Leak), Pt(160, 98, DiagKind.Leak), Pt(200, 302, DiagKind.Leak), Pt(200, 502, DiagKind.Leak),
            Pt(1150, 702, DiagKind.Leak), Pt(1160, 698, DiagKind.Leak),
        };
        var set = DiagZones.Build(zones, pipes, pts);
        var flows = new Dictionary<string, DiagZoneFlow> { ["Z1"] = new(1000, 500, 50) };
        double burst = 500 - 750 * 0.00192;
        // 처음 값: 모든 구역의 이력 — 묶음 건/m: DCIP 1989 = 3/300 · PE 2000 = 1/150 · SP 2002 = 2/400 → 무게 3 : 1 : 1.5
        var z = DiagLeak.Analyze(set, flows).Zones.Single();
        DiagLeakPipe P(DiagLeakZone zz, string id) => zz.Pipes.Single(p => p.Id == id);
        Assert.Equal(burst, z.Burst, 9);
        Assert.Equal("이력", z.Weight);
        Assert.Equal(P(z, "A1").Burst / 100, P(z, "A2").Burst / 200, 12);                // 같은 묶음 = 같은 m 당 값(관경 무관)
        Assert.Equal(burst * 3 / 5.5, P(z, "A1").Burst + P(z, "A2").Burst, 9);
        Assert.Equal(burst * 1 / 5.5, P(z, "B1").Burst, 9);
        Assert.Equal(burst * 1.5 / 5.5, P(z, "C1").Burst, 9);
        Assert.Equal(burst, z.Pipes.Sum(p => p.Burst), 9);
        Assert.Equal(new[] { "DCIP", "PE", "SP" }, z.Groups.Select(g => g.Mat));
        Assert.Equal(burst * 0.01 / 5.5, z.Groups[0].PerM, 12);
        Assert.Equal(burst, z.Groups.Sum(g => g.Burst), 9);
        // 그 구역 이력만: SP 2002 는 Z1 안에 이력이 없어 0
        z = DiagLeak.Analyze(set, flows, new DiagLeakOptions { HistoryAllZones = false }).Zones.Single();
        Assert.Equal(0, P(z, "C1").Burst);
        Assert.Equal(burst * 3 / 4, P(z, "A1").Burst + P(z, "A2").Burst, 9);
        Assert.Equal(burst, z.Pipes.Sum(p => p.Burst), 9);
        // 길이 비례
        z = DiagLeak.Analyze(set, flows, new DiagLeakOptions { Weight = BurstWeight.Length }).Zones.Single();
        Assert.Equal("길이", z.Weight);
        foreach (var p in z.Pipes) Assert.Equal(burst / 750, p.Burst / p.LengthM, 12);
    }

    [Fact]
    public void 사용량이_유입보다_크거나_배경이_무수보다_크면_파열_0_과_알림()
    {
        var zones = new List<DiagZone> { new("Z", Box(0, 0, 1000, 1000)) };
        var set = DiagZones.Build(zones, new List<DiagPipe> { MainPipe("A", 100, 100, 600, 100) }, new List<DiagPoint>());
        var z = DiagLeak.Analyze(set, new Dictionary<string, DiagZoneFlow> { ["Z"] = new(100, 150, 50) }).Zones.Single();
        Assert.Equal(-50, z.NonRevenue, 9); Assert.Equal(0, z.Burst);
        Assert.Contains(z.Warnings, w => w.StartsWith("사용량"));
        z = DiagLeak.Analyze(set, new Dictionary<string, DiagZoneFlow> { ["Z"] = new(100, 99.5, 50) }).Zones.Single();
        Assert.Equal(0.5, z.Background, 9);      // 배경누수(식 0.96)는 무수수량(0.5)까지만 — 공급이 유입을 넘지 않게 Assert.Equal(0, z.Burst);
        Assert.Contains(z.Warnings, w => w.StartsWith("배경누수량"));
        var r = DiagLeak.Analyze(set, new Dictionary<string, DiagZoneFlow> { ["없는 구역"] = new(1, 1, 1) });
        Assert.Empty(r.Zones); Assert.Contains(r.Warnings, w => w.Contains("없는 구역"));
    }

    /// <summary>배수지 R1 — N1 — N2 — N2b — N3(관 P3 은 해석에서 P3_1 · P3_2 두 토막) · 사용량 1 · 2 · 0 · 3 L/s.</summary>
    private static (HydroNet Net, DiagLeakResult Leak) Loaded()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 80, X = 0, Y = 500 });
        net.Nodes.Add(new HydroNode { Id = "N1", Demand = 1, X = 100, Y = 500 });
        net.Nodes.Add(new HydroNode { Id = "N2", Demand = 2, X = 400, Y = 500 });
        net.Nodes.Add(new HydroNode { Id = "N2b", Demand = 0, X = 550, Y = 500 });
        net.Nodes.Add(new HydroNode { Id = "N3", Demand = 3, X = 700, Y = 500 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "N1", Length = 100, DiaMm = 200 });
        net.Pipes.Add(new HydroPipe { Id = "P2", From = "N1", To = "N2", Length = 300, DiaMm = 150 });
        net.Pipes.Add(new HydroPipe { Id = "P3_1", From = "N2", To = "N2b", Length = 150, DiaMm = 100 });
        net.Pipes.Add(new HydroPipe { Id = "P3_2", From = "N2b", To = "N3", Length = 150, DiaMm = 100 });
        var set = DiagZones.Build(new List<DiagZone> { new("Z", Box(-50, 0, 1000, 1000)) },
            new List<DiagPipe> { MainPipe("P1", 0, 500, 100, 500), MainPipe("P2", 100, 500, 400, 500), MainPipe("P3", 400, 500, 700, 500) }, new List<DiagPoint>());
        var leak = DiagLeak.Analyze(set, new Dictionary<string, DiagZoneFlow> { ["Z"] = new(6 * 86.4 + 400, 6 * 86.4, 50) });
        return (net, leak);
    }

    [Fact]
    public void 구역_경계를_넘는_토막의_누수는_구역_안쪽_끝에_모두()
    {
        // 구역이 x = 500 에서 끝남 — N2(400)는 안 · N2b(550) · N3(700)는 밖. 관 P3 의 토막 P3_1(N2 — N2b)은 경계를 넘는다
        var (net, _) = Loaded();
        var set = DiagZones.Build(new List<DiagZone> { new("Z", Box(-50, 0, 500, 1000)) },
            new List<DiagPipe> { MainPipe("P1", 0, 500, 100, 500), MainPipe("P2", 100, 500, 400, 500), MainPipe("P3", 400, 500, 700, 500) }, new List<DiagPoint>());
        var leak = DiagLeak.Analyze(set, new Dictionary<string, DiagZoneFlow> { ["Z"] = new(6 * 86.4 + 400, 6 * 86.4, 50) });
        var p3 = leak.Zones[0].Pipes.FirstOrDefault(p => p.Id == "P3");
        Assert.True(p3 != null && p3.Leak > 0);
        var r = DiagLeak.Load(net, leak);
        double At(string id) => net.Node(id)!.Demands.Where(d => d.Category != HydroDemand.Use).Sum(d => d.Base) * DiagLeak.M3dPerLps;
        // 토막 둘은 길이가 같아 반씩 — P3_1 은 안쪽 끝 N2 에 모두 · P3_2(둘 다 밖)는 반씩
        Assert.Equal(p3.Leak / 4, At("N2b"), 9);
        Assert.Equal(p3.Leak / 4, At("N3"), 9);
        Assert.Equal(0, r.LeakGap, 9);
    }

    [Fact]
    public void 관망에_실으면_절점마다_수요_줄_셋_누수_합_보존_사용_더하기_누수는_유입()
    {
        var (net, leak) = Loaded();
        Assert.Equal(400, leak.Zones[0].Leak, 9);
        var r = DiagLeak.Load(net, leak);
        Assert.Equal(4, r.Nodes);
        Assert.Empty(net.Node("R1")!.Demands);
        // 관마다 누수는 길이 비례(배경 = 길이 · 이력 없음 = 길이) → m 당 400/700 · 관 → 양 끝 반씩(공급 점 끝은 다른 끝에 모두)
        double perM = 400.0 / 700;
        foreach (var (id, m) in new[] { ("N1", 250.0), ("N2", 225.0), ("N2b", 150.0), ("N3", 75.0) })
        {
            var d = net.Node(id)!.Demands;
            Assert.Equal(new[] { HydroDemand.Use, HydroDemand.BgLeak, HydroDemand.Burst }, d.Select(x => x.Category));
            Assert.Equal(net.Node(id)!.Demand, d[0].Base, 12);
            Assert.Equal(m * perM, (d[1].Base + d[2].Base) * DiagLeak.M3dPerLps, 9);
            Assert.Equal(m * 0.00192, d[1].Base * DiagLeak.M3dPerLps, 9);
            Assert.Equal(HydroDemand.LeakPattern, d[1].Pattern); Assert.Equal(HydroDemand.LeakPattern, d[2].Pattern);
        }
        // 검산: 누수 합 보존 · 사용 + 누수 = 유입
        Assert.True(r.Balanced);
        Assert.Equal(0, r.LeakGap, 9);
        Assert.Equal(0, r.Gap, 9);
        Assert.Equal(518.4, r.ModelUseM3PerDay, 9);
        Assert.Equal(918.4, r.InflowM3PerDay, 9);
        Assert.Equal(400, r.BackgroundM3PerDay + r.BurstM3PerDay, 9);
        Assert.Empty(r.Warnings);
        // 누수량 패턴 = 24칸 모두 1 · INP 에 [DEMANDS]
        var lp = net.Patterns.Single(p => p.Id == "LEAK");
        Assert.Equal(24, lp.Mult.Count); Assert.All(lp.Mult, v => Assert.Equal(1, v));
        string inp = net.ToInp();
        Assert.Contains("[DEMANDS]", inp);
        Assert.Contains("N1\t1\t\t;USE", inp);
        Assert.Contains("\tLEAK\t;BURST", inp);
        Assert.Equal(4, inp.Split('\n').Count(l => l.TrimEnd('\r') == "LEAK\t1\t1\t1\t1\t1\t1"));
        // 다시 읽어도 절점 수요 합 = 사용 + 누수
        var back = EpaDockInp.Read(inp);
        Assert.Equal((518.4 + 400) / DiagLeak.M3dPerLps, back.Junctions.Values.Sum(j => j.Demand), 4);
    }

    [Fact]
    public void 구역_패턴을_주면_그_구역_절점에_쓰고_다시_실어도_줄이_안_늘어난다()
    {
        var (net, leak) = Loaded();
        DiagLeak.Load(net, leak);
        var o = new DiagLoadOptions();
        o.ZonePatterns["Z"] = new DiagZonePattern(DiagLeak.PatternFromFlow(new double[] { 1, 2, 3, 2 }, "Z_USE"), DiagLeak.FlatPattern("Z_LEAK"));
        var r = DiagLeak.Load(net, leak, o);
        var d = net.Node("N1")!.Demands;
        Assert.Equal(3, d.Count);
        Assert.Equal("Z_USE", d[0].Pattern); Assert.Equal("Z_LEAK", d[1].Pattern); Assert.Equal("Z_LEAK", d[2].Pattern);
        Assert.Equal(new[] { 0.5, 1, 1.5, 1 }, net.Patterns.Single(p => p.Id == "Z_USE").Mult);
        Assert.True(r.Balanced);
        Assert.Contains("N1\t1\tZ_USE\t;USE", net.ToInp());
    }

    [Fact]
    public void 사용량_패턴은_유량을_평균으로_나눈다()
    {
        var p = DiagLeak.PatternFromFlow(new double[] { 1, 3 });
        Assert.Equal("USE", p.Id); Assert.Equal(new[] { 0.5, 1.5 }, p.Mult);
        var w = new List<string>();
        Assert.All(DiagLeak.PatternFromFlow(new double[] { 0, 0, double.NaN }, "X", w).Mult, v => Assert.Equal(1, v));
        Assert.Equal(2, w.Count);
        var f = DiagLeak.FlatPattern();
        Assert.Equal("LEAK", f.Id); Assert.Equal(24, f.Mult.Count);
    }

    /// <summary>설명서 73쪽 예제 관망 — 배수지 1 · 절점 2~7 · 관 1~8(길이 1000 · 관 1 누수계수 0 · 나머지 1.995) · N1 1.18 · 결과 수압.</summary>
    private static (HydroNet Net, Dictionary<string, double> P) Example73()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "1", Kind = HydroNodeKind.Reservoir, Head = 50 });
        foreach (string id in new[] { "2", "3", "4", "5", "6", "7" }) net.Nodes.Add(new HydroNode { Id = id, Elev = 20, Demand = 10 });
        foreach (var (id, a, b) in new[] { ("1", "1", "2"), ("2", "2", "3"), ("3", "3", "4"), ("4", "2", "5"), ("5", "3", "6"), ("6", "4", "7"), ("7", "5", "6"), ("8", "6", "7") })
            net.Pipes.Add(new HydroPipe { Id = id, From = a, To = b, Length = 1000, DiaMm = 300, Rough = 100 });
        var p = new Dictionary<string, double> { ["2"] = 25.16, ["3"] = 24.08, ["4"] = 23.87, ["5"] = 24.32, ["6"] = 24.01, ["7"] = 23.87 };
        return (net, p);
    }

    [Fact]
    public void 수압_누수계수_방식_설명서_73쪽_예제와_맞는다()
    {
        var (net, pr) = Example73();
        // 관 누수(RPT Link Leak): 관 2 0.87 · 3 0.85 · 4 0.88 · 5 0.85 · 6 0.84 · 7 0.86 · 8 0.85
        var want = new Dictionary<string, double> { ["2"] = 0.87, ["3"] = 0.85, ["4"] = 0.88, ["5"] = 0.85, ["6"] = 0.84, ["7"] = 0.86, ["8"] = 0.85 };
        double sum = 0;
        foreach (var q in net.Pipes.Where(q => q.Id != "1"))
        {
            double l = DiagLeak.PipeLeakLps(1.995, q.Length, pr[q.From], pr[q.To], 1.18);
            Assert.Equal(want[q.Id], R2(l));
            sum += l;
        }
        Assert.Equal(6.00, R2(sum));                                            // Sum of Leakage 6.00
        // 절점 방출계수로 옮기면 합이 같다(N1 ≠ 1 이라 아주 조금 큼)
        var e = DiagLeak.ToEmitters(net, 1.995, 1.18, new Dictionary<string, double> { ["1"] = 0 });
        Assert.Equal(0.01995, e.NodeCoef["2"], 12);                              // 관 2 · 4 의 반씩(관 1 은 계수 0)
        Assert.False(e.PipeCoef.ContainsKey("1"));
        Assert.Equal(6.00, R2(e.LeakLps(pr)));
        Assert.True(e.LeakLps(pr) >= sum);
        // N1 = 1 이면 정확히 같다
        var e1 = DiagLeak.ToEmitters(net, 1.995, 1.0, new Dictionary<string, double> { ["1"] = 0 });
        double sum1 = net.Pipes.Where(q => q.Id != "1").Sum(q => DiagLeak.PipeLeakLps(1.995, q.Length, pr[q.From], pr[q.To], 1.0));
        Assert.Equal(sum1, e1.LeakLps(pr), 12);
        // 관망에 넣기: 흐름 단위로 · 지수 = N1
        var notes = DiagLeak.ApplyEmitters(net, e);
        Assert.Equal("0.01995", net.Node("2")!.Props["Emitter"]);
        Assert.Equal("1.18", net.Options.Extra["Emitter Exponent"]);
        string inp = net.ToInp();
        Assert.Contains("[EMITTERS]", inp); Assert.Contains("2\t0.01995", inp); Assert.Contains("Emitter Exponent\t1.18", inp);
        Assert.NotEmpty(notes);
        var (net2, _) = Example73();
        net2.Options.FlowUnits = "CMD";
        DiagLeak.ApplyEmitters(net2, e);
        Assert.Equal(0.01995 * 86.4, double.Parse(net2.Node("2")!.Props["Emitter"], System.Globalization.CultureInfo.InvariantCulture), 9);
    }
}
