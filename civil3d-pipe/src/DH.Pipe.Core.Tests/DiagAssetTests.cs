using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

// 시설진단(DiagAsset) 시험 — 자료의 예제 숫자로 검산한다.
//   «2021» = 환경부 상수도 관망진단 매뉴얼(2021.04) · «설명서» = 수공 Dr.Pipe 2.0 사용자 설명서.
public class DiagAssetTests
{
    private const int Year = 2020;

    // ─────────────────────────────── 분류 ───────────────────────────────

    [Theory]
    [InlineData("SP", AssetMaterial.Steel)]
    [InlineData("PEP", AssetMaterial.Steel)]
    [InlineData("CML-DCIP", AssetMaterial.CmlDip)]
    [InlineData("DCIP", AssetMaterial.CmlDip)]
    [InlineData("Unlined-DCIP", AssetMaterial.CipDip)]
    [InlineData("Unlined D(C)IP", AssetMaterial.CipDip)]
    [InlineData("DIP", AssetMaterial.CipDip)]
    [InlineData("CIP", AssetMaterial.CipDip)]
    [InlineData("PE", AssetMaterial.NonMetal)]
    [InlineData("HI-VP", AssetMaterial.NonMetal)]
    [InlineData("GRP", AssetMaterial.Grp)]
    [InlineData("PCCP", AssetMaterial.Concrete)]
    [InlineData("STS", AssetMaterial.Unknown)]
    [InlineData("", AssetMaterial.Unknown)]
    public void 관재질_묶음(string material, AssetMaterial expected)
        => Assert.Equal(expected, AssetMaterials.Classify(material));

    [Fact]
    public void 관체_묶음_회주철만_따로()
    {
        Assert.Equal(AssetBody.Cip, AssetMaterials.Body("CIP"));
        Assert.Equal(AssetBody.Dip, AssetMaterials.Body("DIP"));
        Assert.Equal(AssetBody.Dip, AssetMaterials.Body("DCIP"));
        Assert.Equal(AssetBody.Steel, AssetMaterials.Body("SP"));
        Assert.Equal(AssetBody.Plastic, AssetMaterials.Body("PVC"));
        Assert.Equal(AssetBody.None, AssetMaterials.Body("PCCP"));
    }

    // ─────────────────────────────── 점수표 ───────────────────────────────

    [Fact]
    public void 가중치_합은_관종마다_1()   // 2021 표 2-57 «가중치 합계 1.000»
    {
        foreach (var sys in new[] { AssetSystem.Distribution, AssetSystem.Transmission })
        {
            var t = AssetScoreTable.Default(sys);
            foreach (var m in new[] { AssetMaterial.Steel, AssetMaterial.CmlDip, AssetMaterial.CipDip, AssetMaterial.NonMetal, AssetMaterial.Grp })
                Assert.Equal(1.0, t.WeightSum(m), 9);
            Assert.Equal(10, t.For(AssetMaterial.Steel).Count);    // 2021 129쪽 «강관 10개 · 주철관종 9개 · 플라스틱관 7개»
            Assert.Equal(9, t.For(AssetMaterial.CmlDip).Count);
            Assert.Equal(7, t.For(AssetMaterial.NonMetal).Count);
        }
    }

    private static double Cond(AssetSystem s, AssetMaterial m, AssetItem item, double x)
        => AssetScoreTable.Default(s).For(m).Single(r => r.Item == item).Condition(x);

    [Fact]
    public void 조건값_경계()   // 2021 표 2-54 · 2-75 — «a~b» 칸은 위 끝 포함 · 관경만 «미만 · 이상»
    {
        var d = AssetSystem.Distribution; var c = AssetMaterial.CmlDip;
        Assert.Equal(1.00, Cond(d, c, AssetItem.Age, 10));
        Assert.Equal(0.70, Cond(d, c, AssetItem.Age, 11));
        Assert.Equal(0.35, Cond(d, c, AssetItem.Age, 30));
        Assert.Equal(0.00, Cond(d, c, AssetItem.Age, 31));
        Assert.Equal(0.00, Cond(d, c, AssetItem.WaterLi, -2));
        Assert.Equal(0.35, Cond(d, c, AssetItem.WaterLi, -1.93));
        Assert.Equal(0.70, Cond(d, c, AssetItem.WaterLi, 0));
        Assert.Equal(1.00, Cond(d, c, AssetItem.WaterLi, 0.1));
        Assert.Equal(0.10, Cond(d, c, AssetItem.Depth, 1.0));
        Assert.Equal(1.00, Cond(d, c, AssetItem.Depth, 2.0));
        Assert.Equal(0.75, Cond(d, c, AssetItem.Depth, 3.0));
        Assert.Equal(0.00, Cond(d, c, AssetItem.Depth, 4.9));
        Assert.Equal(0.00, Cond(d, c, AssetItem.Diameter, 299));
        Assert.Equal(0.35, Cond(d, c, AssetItem.Diameter, 300));
        Assert.Equal(0.70, Cond(d, c, AssetItem.Diameter, 500));
        Assert.Equal(1.00, Cond(d, c, AssetItem.Diameter, 800));
        Assert.Equal(0.70, Cond(d, c, AssetItem.MaxPressure, 5.0));
        Assert.Equal(0.35, Cond(d, c, AssetItem.MaxPressure, 6.0));
        Assert.Equal(1.00, Cond(d, c, AssetItem.SoilResistivity, 2001));
        Assert.Equal(0.90, Cond(d, c, AssetItem.SoilResistivity, 2000));
        Assert.Equal(1.00, Cond(d, c, AssetItem.BreakRate, 0.25));       // 배수 파손율 칸(건/km/년)
        Assert.Equal(0.25, Cond(d, c, AssetItem.BreakRate, 1.0));
        Assert.Equal(0.00, Cond(d, c, AssetItem.BreakRate, 1.01));
        Assert.Equal(0.00, Cond(AssetSystem.Transmission, c, AssetItem.BreakRate, 0.2));   // 송수는 0.1 초과 → 0
        Assert.Equal(0.35, Cond(d, c, AssetItem.BranchDensity, 4.68));
        Assert.Equal(0.70, Cond(d, AssetMaterial.Steel, AssetItem.Road, (int)AssetRoad.OneLane));
        Assert.Equal(0.70, Cond(d, AssetMaterial.NonMetal, AssetItem.SoilType, (int)AssetSoil.OrdinarySoil));
        // 전기방식(강관): 배수 유 · 무 · 송수 만족 비율
        Assert.Equal(0.00, Cond(d, AssetMaterial.Steel, AssetItem.Cathodic, 0));
        Assert.Equal(1.00, Cond(d, AssetMaterial.Steel, AssetItem.Cathodic, 1));
        Assert.Equal(0.00, Cond(AssetSystem.Transmission, AssetMaterial.Steel, AssetItem.Cathodic, 0.2));
        Assert.Equal(0.35, Cond(AssetSystem.Transmission, AssetMaterial.Steel, AssetItem.Cathodic, 0.5));
        Assert.Equal(0.70, Cond(AssetSystem.Transmission, AssetMaterial.Steel, AssetItem.Cathodic, 0.7));
        Assert.Equal(1.00, Cond(AssetSystem.Transmission, AssetMaterial.Steel, AssetItem.Cathodic, 1.0));
    }

    [Fact]
    public void 매설연수_보정계수()   // 2021 표 2-58
    {
        var t = AssetScoreTable.Default(AssetSystem.Distribution);
        Assert.Equal(100, AssetScoring.AgeFactor(0, t));
        Assert.Equal(100, AssetScoring.AgeFactor(10, t));
        Assert.Equal(90, AssetScoring.AgeFactor(11, t));
        Assert.Equal(80, AssetScoring.AgeFactor(30, t));
        Assert.Equal(75, AssetScoring.AgeFactor(31, t));
    }

    [Fact]
    public void 표2_61_CIP_간접평가_식()
    {
        // 2021 표 2-61(101쪽) — 조건값 · 가중치 그대로 넣으면 0.623 × 75 = 46.7 · 상태등급 Ⅲ(송수 CIP/DIP 65점 미만).
        // (사례 글은 «보정계수 80»인데 식은 75 를 쓴다 · LI −1.5 → 0.70 · 파손 0.2 → 0.75 도 표 2-55 와 어긋나 조건값을 그대로 넣었다.)
        var items = new (double F, double W)[]
        {
            (0.00, 0.065), (0.35, 0.234), (0.70, 0.085), (1.00, 0.098), (1.00, 0.032), (0.70, 0.039), (0.70, 0.103), (0.75, 0.227), (0.70, 0.117),
        };
        double score = AssetScoring.Score(items, 75);
        Assert.Equal(46.7, score, 1);
        var g = AssetScoring.Grade(AssetMaterial.CipDip, score, AssetScoreTable.Default(AssetSystem.Transmission));
        Assert.Equal(3, g.Grade);
    }

    // 2021 부록6 «SH 배수본관 간접평가» 사례(317~320쪽) — 표 부록6-1 의 측정값 · 6-3 의 점수.
    //   사례 표의 최대수압 칸(0.45 · 0.50 · 0.60 «kgf/cm²»)은 조건값(0.70 · 0.70 · 0.35)으로 보아 MPa 로 보이므로 × 10 으로 넣는다.
    private static AssetPipe Sh(string name, double len, double dia, int age, double soil, double depthM, AssetRoad road, double presKgf, double branch,
        string a = "", string b = "")
        => new()
        {
            Name = name, NodeA = a, NodeB = b, LengthM = len, Material = "CML-DCIP", DiameterMm = dia, InstallYear = Year - age, Zone = "배수본관",
            WaterLi = -1.93, SoilResistivityOhmCm = soil, DepthM = depthM, Road = road, MaxPressureKgf = presKgf, BreaksPerKmYear = 0, BranchDensity = branch,
        };

    private static AssetScoreOptions DistOpts() => new() { AnalysisYear = Year, Table = AssetScoreTable.Default(AssetSystem.Distribution) };

    [Fact]
    public void 부록6_관로별_점수()
    {
        var o = DistOpts();
        // 관로 16(G1): 80 mm · 8년 → 0.7324 × 100 = 73.24
        var r16 = AssetScoring.ScorePipe(Sh("16", 1.60, 80, 8, 12548, 1.5, AssetRoad.Alley, 4.5, 62.50), o);
        Assert.Equal(73.24, r16.Score!.Value, 2);
        Assert.Equal(1, r16.Grade);
        // 관로 1192(G4): 150 mm · 16년(보정 90) → 0.8176 × 90 = 73.58
        var r1192 = AssetScoring.ScorePipe(Sh("1192", 498.50, 150, 16, 14130, 1.5, AssetRoad.Alley, 4.5, 0.00), o);
        Assert.Equal(73.58, r1192.Score!.Value, 2);
        Assert.Equal(90, r1192.AgeFactor);
        // 관로 14(G10): 500 mm(조건값 0.70) · 밸브 166.67/100 m → 0.7688 × 100 = 76.88
        var r14 = AssetScoring.ScorePipe(Sh("14", 0.60, 500, 8, 12548, 1.5, AssetRoad.Alley, 4.5, 166.67), o);
        Assert.Equal(76.88, r14.Score!.Value, 2);
    }

    [Fact]
    public void 부록6_G2_구간_가중평균()
    {
        // G2 = 관로 68 · 69 · 70 · 1427(150 mm · 6년 · 이어짐) → 사례 «조사구간 점수(가중평균) 86.86 · Ⅰ».
        //   1427 하나는 사례가 도로형태 가중치 0.040 · 파손 0.248 을 써 66.87 · 우리 표(2021 표 2-57: 0.039 · 0.249)는 66.915.
        var pipes = new List<AssetPipe>
        {
            Sh("68", 85.46, 150, 6, 8635, 2.0, AssetRoad.Alley, 5.0, 4.68, "n1", "n2"),
            Sh("69", 213.56, 150, 6, 8635, 2.0, AssetRoad.Alley, 5.0, 0.47, "n2", "n3"),
            Sh("70", 235.44, 150, 6, 7030.5, 2.0, AssetRoad.Alley, 5.0, 0.00, "n3", "n4"),
            Sh("1427", 9.60, 150, 6, 5426, 2.0, AssetRoad.TwoLanesPlus, 6.0, 10.42, "n4", "n5"),
        };
        var segs = AssetSegmenter.Split(pipes, new AssetSegmentOptions { AnalysisYear = Year });
        var seg = Assert.Single(segs);
        Assert.Equal(544.06, seg.LengthM, 2);
        Assert.True(seg.Connected);

        var ss = AssetScoring.ScoreSegments(segs, pipes, DistOpts(), out var pr);
        Assert.Equal(78.70, pr.Single(r => r.PipeName == "68").Score!.Value, 2);
        Assert.Equal(88.84, pr.Single(r => r.PipeName == "69").Score!.Value, 2);
        Assert.Equal(66.915, pr.Single(r => r.PipeName == "1427").Score!.Value, 3);
        var s = Assert.Single(ss);
        Assert.Equal(86.86, s.Score!.Value, 2);
        Assert.Equal(1, s.Grade);
        Assert.Equal("1427", s.WorstPipe);
        Assert.Equal(4, s.ScoredPipes);
    }

    [Fact]
    public void 빈_항목은_빼고_환산_가중치_08_미만은_자료부족()
    {
        var o = DistOpts();
        var p = Sh("16", 1.60, 80, 8, 12548, 1.5, AssetRoad.Alley, 4.5, 62.50);
        p.WaterLi = null; p.SoilResistivityOhmCm = null;      // 가중치 0.034 + 0.071 빠짐 → 0.895 남음
        var r = AssetScoring.ScorePipe(p, o);
        Assert.Equal((0.7324 - 0.0119 - 0.071) / 0.895 * 100, r.Score!.Value, 6);
        Assert.Equal(0.895, r.WeightUsed, 9);

        var worst = AssetScoring.ScorePipe(p, new AssetScoreOptions { AnalysisYear = Year, MissingAsWorst = true });
        Assert.Equal(64.95, worst.Score!.Value, 6);           // 빈 항목을 조건값 0 으로

        p.MaxPressureKgf = null;                              // 0.125 더 빠짐 → 0.770 < 0.8
        var none = AssetScoring.ScorePipe(p, o);
        Assert.Null(none.Score);
        Assert.Equal(0, none.Grade);
        Assert.Contains("자료 부족", none.Note);
    }

    [Fact]
    public void 분기수와_파손건수는_계통_단위로_바꾼다()
    {
        var p = new AssetPipe { Name = "a", LengthM = 50, BranchCount = 2 };
        Assert.Equal(4.0, AssetScoring.BranchDensity(p, AssetSystem.Distribution)!.Value, 9);   // 2 ÷ 50 m × 100
        Assert.Equal(2.0, AssetScoring.BranchDensity(p, AssetSystem.Transmission)!.Value, 9);   // 1 km 안 되면 개수 그대로
        p.LengthM = 2000;
        Assert.Equal(1.0, AssetScoring.BranchDensity(p, AssetSystem.Transmission)!.Value, 9);

        // 파손 건수는 구간으로 모아 건/km/년: 3건 ÷ 2 km ÷ 3년 = 0.5 → 조건값 0.75(배수)
        var pipes = new List<AssetPipe>
        {
            new() { Name = "x", NodeA = "1", NodeB = "2", LengthM = 1000, Material = "DCIP", DiameterMm = 150, InstallYear = 2000, BreakCount = 3 },
            new() { Name = "y", NodeA = "2", NodeB = "3", LengthM = 1000, Material = "DCIP", DiameterMm = 150, InstallYear = 2000, BreakCount = 0 },
        };
        var segs = AssetSegmenter.Split(pipes, new AssetSegmentOptions { AnalysisYear = Year, TargetLengthM = 0 });
        AssetScoring.ScoreSegments(segs, pipes, new AssetScoreOptions { AnalysisYear = Year, MinWeightSum = 0 }, out var pr);
        foreach (var r in pr)
        {
            var it = r.Items.Single(i => i.Item == AssetItem.BreakRate);
            Assert.Equal(0.5, it.Value!.Value, 9);
            Assert.Equal(0.75, it.Condition!.Value, 9);
        }
    }

    [Fact]
    public void 콘크리트관은_점수평가_없음()
    {
        var r = AssetScoring.ScorePipe(new AssetPipe { Name = "c", Material = "PCCP", DiameterMm = 1000, InstallYear = 1990, LengthM = 10 }, DistOpts());
        Assert.Null(r.Score);
        Assert.Contains("직접평가만", r.Note);
    }

    [Fact]
    public void 굴착_후보는_등급2_3_구간의_가장_낮은_관()
    {
        var segs = new[]
        {
            new AssetSegmentScore { SegmentId = "G1", Score = 80, Grade = 1, WorstPipe = "a" },
            new AssetSegmentScore { SegmentId = "G2", Score = 40, Grade = 2, WorstPipe = "b" },
            new AssetSegmentScore { SegmentId = "G3", Score = 20, Grade = 3, WorstPipe = "c" },
        };
        var c = AssetScoring.SurveyCandidates(segs);
        Assert.Equal(new[] { "c", "b" }, c.Select(x => x.PipeName));
        Assert.Equal(new[] { 3, 4, 5 }, AssetScoring.ExpectedDirectGrades(3));
    }

    // ─────────────────────────────── 진단구간 분할 ───────────────────────────────

    private static AssetPipe P(string name, string a, string b, double len, string mat = "DCIP", double dia = 150, int? year = 2010, string zone = "Z")
        => new() { Name = name, NodeA = a, NodeB = b, LengthM = len, Material = mat, DiameterMm = dia, InstallYear = year, Zone = zone };

    [Fact]
    public void 같은_속성_이어진_관끼리_묶는다()
    {
        var pipes = new List<AssetPipe>
        {
            P("p1", "n1", "n2", 100), P("p2", "n2", "n3", 100), P("p3", "n3", "n4", 100),
            P("p4", "n4", "n5", 100, dia: 200),          // 구경 다름
            P("p5", "n9", "n10", 100),                    // 속성 같지만 떨어짐
        };
        var o = new AssetSegmentOptions { AnalysisYear = Year };
        var segs = AssetSegmenter.Split(pipes, o);
        Assert.Equal(3, segs.Count);
        var chain = segs.Single(s => s.PipeNames.Contains("p1"));
        Assert.Equal(new[] { "p1", "p2", "p3" }, chain.PipeNames.OrderBy(n => n));
        Assert.True(chain.Connected);
        Assert.Equal(300, chain.LengthM, 9);
        Assert.All(segs, s => Assert.StartsWith("G", s.Id));

        o.RequireConnected = false;                       // 설명서 4.1.3 · 2021 그림 2-15 방식 — 떨어져도 속성이 같으면 한 묶음
        var loose = AssetSegmenter.Split(pipes, o);
        Assert.Equal(2, loose.Count);
        var merged = loose.Single(s => s.PipeNames.Contains("p1"));
        Assert.Equal(4, merged.PipeNames.Count);
        Assert.False(merged.Connected);
    }

    [Fact]
    public void 매설연수_구간과_구역으로_나눈다()
    {
        var o = new AssetSegmentOptions { AnalysisYear = Year };
        // 5년(2015) · 6년(2014) 은 다른 칸 · 6년 · 10년(2010) 은 같은 칸(«6~10년») — 2021 128쪽
        Assert.NotEqual(AssetSegmenter.AgeKey(2015, o).Sort, AssetSegmenter.AgeKey(2014, o).Sort);
        Assert.Equal(AssetSegmenter.AgeKey(2014, o).Sort, AssetSegmenter.AgeKey(2010, o).Sort);
        Assert.Equal("6~10년", AssetSegmenter.AgeKey(2010, o).Text);
        Assert.Equal("31년 이상", AssetSegmenter.AgeKey(1980, o).Text);
        Assert.Equal("5년 이하", AssetSegmenter.AgeKey(2018, o).Text);

        var pipes = new List<AssetPipe> { P("a", "1", "2", 100, year: 2014), P("b", "2", "3", 100, year: 2010), P("c", "3", "4", 100, year: 2015) };
        Assert.Equal(2, AssetSegmenter.Split(pipes, o).Count);

        var zoned = new List<AssetPipe> { P("a", "1", "2", 100, zone: "A"), P("b", "2", "3", 100, zone: "B") };
        Assert.Equal(2, AssetSegmenter.Split(zoned, o).Count);
        o.ByZone = false;
        Assert.Single(AssetSegmenter.Split(zoned, o));

        // 구경 구간(2021 128쪽): 150 · 250 은 «100~300» 한 칸
        o.DiameterMode = AssetDiameterMode.Bins;
        Assert.Equal("100~300", AssetSegmenter.DiameterKey(150, o).Text);
        Assert.Equal(AssetSegmenter.DiameterKey(150, o).Sort, AssetSegmenter.DiameterKey(250, o).Sort);
        Assert.Equal("100 미만", AssetSegmenter.DiameterKey(80, o).Text);
        Assert.Equal("2000 이상", AssetSegmenter.DiameterKey(2200, o).Text);
    }

    [Fact]
    public void 긴_묶음은_기준_길이로_고르게_나눈다()
    {
        var pipes = Enumerable.Range(1, 5).Select(i => P("q" + i, "m" + i, "m" + (i + 1), 300)).ToList();   // 1,500 m
        var segs = AssetSegmenter.Split(pipes, new AssetSegmentOptions { AnalysisYear = Year, TargetLengthM = 1000 });
        Assert.Equal(2, segs.Count);
        Assert.Equal(1500, segs.Sum(s => s.LengthM), 9);
        Assert.All(segs, s => Assert.True(s.LengthM <= 1000));
        Assert.All(segs, s => Assert.True(s.Connected));
        Assert.Equal(new[] { "q1", "q2" }, segs[0].PipeNames);

        var one = AssetSegmenter.Split(pipes, new AssetSegmentOptions { AnalysisYear = Year, TargetLengthM = 0 });
        Assert.Single(one);
    }

    // ─────────────────────────────── 물리적 모델 ───────────────────────────────

    [Fact]
    public void 부식깊이비율_2021_예시()
    {
        // 2021 183쪽: tg 7.0 · pec 2.0 · pic 2.2 → Pcd 60 % · Pecd 28 %(원문은 28.57 을 버림)
        Assert.Equal(60.0, AssetDirect.CorrosionRatio(7.0, 2.0, 2.2), 9);
        Assert.Equal(28.571, AssetDirect.OuterCorrosionRatio(7.0, 2.0), 3);
        Assert.Equal(100, AssetDirect.CorrosionRatio(5, 3, 3));
    }

    [Fact]
    public void 잔존강도_직선식()
    {
        var o = new AssetPhysicalOptions();
        // 2021 부록5 310쪽 DIP = −3776.8pc + 4132.1 · 설명서 114쪽 표 1992 4132.10 · 1993 4088.79(pc = 0.086 ÷ 7.5)
        Assert.Equal(4132.1, AssetPhysical.ResidualStrength(AssetBody.Dip, 0, null, 0, o), 6);
        Assert.Equal(4088.79, AssetPhysical.ResidualStrength(AssetBody.Dip, 0.086 / 7.5, null, 1, o), 2);
        Assert.Equal(2233.7, AssetPhysical.ResidualStrength(AssetBody.Steel, 0.5, null, 0, o), 6);
        Assert.Equal(754.5, AssetPhysical.ResidualStrength(AssetBody.Cip, 0.5, null, 0, o), 6);
        Assert.Equal(3600, AssetPhysical.ResidualStrength(AssetBody.Dip, 0.2, 4500, 0, o), 6);   // 순금속 강도 × (1 − pc)
        // 합성수지관 강도는 시간이 갈수록 준다
        double s1 = AssetPhysical.ResidualStrength(AssetBody.Plastic, 0, null, 1, o), s50 = AssetPhysical.ResidualStrength(AssetBody.Plastic, 0, null, 50, o);
        Assert.True(s1 > s50 && s50 > 0);
    }

    [Fact]
    public void 응력식_설명서_128쪽_화면값()
    {
        // 설명서 128쪽 «응력» 탭 예시: 토압 0.109 · 차량하중 0.519 · 최대운전수압 6.4 · 수충격압 8.061
        //   → 내압 원주응력 106.961 · 외압 휨응력 18.692 · 내압+외압 인장응력 120.045. d/(2t) 는 내압 값에서 되짚음(7.39652).
        var o = new AssetPhysicalOptions();
        double half = 106.961 / (6.4 + 8.061);
        double hoop = AssetPhysical.Hoop(6.4 + 8.061, 2 * half, 1);
        Assert.Equal(106.961, hoop, 3);
        double bend = AssetPhysical.CastIronBending(0.109, 0.519, half, 1, o);
        Assert.Equal(18.692, bend, 1);                            // 화면 값의 반올림 탓 0.02 안
        Assert.Equal(120.045, hoop + o.CombinedBendFactor * bend, 1);
    }

    [Fact]
    public void 하중식_손셈()
    {
        var o = new AssetPhysicalOptions();
        // 수충격압: DIP · d 25 cm · t 0.75 cm · V 60 cm/s → a = 142,036.8 ÷ √1.4375 · pd = a/980 × 60/1000
        Assert.Equal(7.253074, AssetPhysical.WaterHammer(25, 0.75, 1_600_000, o), 5);
        // 토압(Marston · 압력 꼴): H 130 cm · Bd 70 cm · θ 30° → Cd 1.32688 · Cd·γ·Bd = 0.167187
        Assert.Equal(1.326882, AssetPhysical.MarstonCd(130, 70, o), 5);
        Assert.Equal(0.167187, AssetPhysical.EarthMarston(130, 70, o), 5);
        Assert.Equal(0.234, AssetPhysical.EarthPrism(130, o), 9);
        // 차량하중: H 130 cm(i = 0.5) → 2·9600·1.5 ÷ (485 × 280) = 0.212077
        Assert.Equal(0.212077, AssetPhysical.Truck(130, o), 5);
        Assert.Equal(0.5, AssetPhysical.Impact(1.5, o), 9);
        Assert.Equal(0.45, AssetPhysical.Impact(2.0, o), 9);
        Assert.Equal(0, AssetPhysical.Impact(7, o), 9);
    }

    [Fact]
    public void 물리적_모델_설명서_114쪽_추이()
    {
        // 설명서 114쪽: DCIP 250 · 관두께 7.50 · 1992 매설 · 선형 외면 0.086/년 · 내면은 도장재 30년 뒤.
        //   2005: 외면 1.12 · 잔존두께 6.38 · 부식비율 0.15 · 안전계수 비(2005 ÷ 1992) 내압 13.702/18.643 · 외압 33.435/53.459.
        var o = new AssetPhysicalOptions { AnalysisYear = 2005 };
        var p = new AssetPipe { Name = "45", Material = "DCIP", DiameterMm = 250, WallThicknessMm = 7.5, InstallYear = 1992, MaxPressureKgf = 6.0, DepthM = 1.2 };
        var r = AssetPhysical.Run(p, o);
        var y1992 = r.Years.Single(y => y.Year == 1992);
        var y1993 = r.Years.Single(y => y.Year == 1993);
        var y2005 = r.Years.Single(y => y.Year == 2005);
        Assert.Equal(0.086, y1993.OuterMm, 9);
        Assert.Equal(1.118, y2005.OuterMm, 9);
        Assert.Equal(0, y2005.InnerMm);
        Assert.Equal(6.382, y2005.ResidualMm, 9);
        Assert.Equal(0.15, y2005.Ratio, 2);
        Assert.Equal(13.702 / 18.643, y2005.SfInternal / y1992.SfInternal, 3);
        Assert.Equal(33.435 / 53.459, y2005.SfExternal / y1992.SfExternal, 3);
        Assert.Equal(0, r.Years.Single(y => y.Year == 2022).InnerMm);         // 1992 + 30
        Assert.Equal(0.195, r.Years.Single(y => y.Year == 2023).InnerMm, 9);
        Assert.Equal(y2005.SfMin, r.SfNow!.Value, 9);
        Assert.Equal(AssetPhysical.Grade(y2005.SfMin).Grade, r.Grade);
        Assert.Equal(AssetBody.Dip, r.Body);
    }

    [Fact]
    public void 물리적_모델_이미_지난_관은_잔존수명_음수()
    {
        // 얇은 관에 높은 수압 — 매설 해부터 안전계수 ≤ 1 → 파손 해 = 매설 해 · 잔존수명 = 2000 − 2020 = −20 · 등급 Ⅲ
        var o = new AssetPhysicalOptions { AnalysisYear = 2020 };
        var p = new AssetPipe { Name = "t", Material = "DIP", DiameterMm = 300, WallThicknessMm = 3, InstallYear = 2000, MaxPressureKgf = 80, DepthM = 1.2 };
        var r = AssetPhysical.Run(p, o);
        Assert.Equal(2000, r.FailYear);
        Assert.Equal(-20, r.RemainingYears);
        Assert.Equal(3, r.Grade);

        var bad = AssetPhysical.Run(new AssetPipe { Name = "u", Material = "DCIP", DiameterMm = 150, InstallYear = 2000, MaxPressureKgf = 5 }, o);
        Assert.Equal(0, bad.Grade);
        Assert.Contains("관 두께 없음", bad.Note);

        var nodepth = AssetPhysical.Run(new AssetPipe { Name = "v", Material = "PE", DiameterMm = 100, WallThicknessMm = 10, InstallYear = 2010, MaxPressureKgf = 5 }, o);
        Assert.True(nodepth.SfNow > 0);
        Assert.Contains("매설깊이 없음", nodepth.Note);
        Assert.True(double.IsNaN(nodepth.Years[0].SfExternal));            // 합성수지관은 내압만(2021 표 3-23 주)
    }

    // ─────────────────────────────── 손익분기 분석 ───────────────────────────────

    [Fact]
    public void 한계파괴율_손셈()
    {
        // ln(1.045) ÷ ln(1 + 1,000,000 ÷ (300,000 × 1,000)) = 13.22706
        Assert.Equal(13.227062, AssetBreakEven.ThresholdRate(0.045, 0, 1_000_000, 300_000, 1000), 5);
        Assert.True(double.IsNaN(AssetBreakEven.ThresholdRate(0.045, 0, 1_000_000, 300_000, 0)));
    }

    [Theory]
    // 설명서 120쪽 «최적교체시기» 표: 한계파괴율 · WF · Alin · Aexp · Bexp → 최적교체(년) — 화면 계수의 반올림 탓 0.05년 안
    [InlineData(296.277, 0.0630, 0.7620, 0.0685, 3.8810, 142.728)]   // A2B6
    [InlineData(48.124, 1.0000, 0.2604, 0.0746, 0.8801, 88.400)]     // A2B9
    [InlineData(71.265, 0.0189, 0.3194, 0.1253, 0.4123, 89.370)]     // A0B8
    public void 경제적_교체시기_설명서_120쪽(double brk, double wf, double alin, double aexp, double bexp, double expected)
        => Assert.InRange(AssetBreakEven.OptimalTime(brk, wf, alin, aexp, bexp, 0)!.Value, expected - 0.05, expected + 0.05);

    [Fact]
    public void 선형만이면_한계를_넘을_때_바로_아니면_없음()
    {
        Assert.Equal((double?)0, AssetBreakEven.OptimalTime(10, 0, 12, 0, 0));
        Assert.Null(AssetBreakEven.OptimalTime(10, 0, 5, 0, 0));
    }

    [Fact]
    public void 파손예측_맞춤()
    {
        var lin = Enumerable.Range(10, 6).Select(t => ((double)t, 2 + 0.5 * t)).ToList();
        var fl = AssetBreakEven.Fit(lin, AssetBreakModel.Linear);
        Assert.Equal(0.5, fl.Alin, 9);
        Assert.Equal(2, fl.Blin, 9);
        Assert.Equal(0, fl.WF);
        Assert.Equal(1, fl.R2, 9);

        var exp = Enumerable.Range(10, 11).Select(t => ((double)t, 0.3 * Math.Exp(0.1 * t))).ToList();
        var fe = AssetBreakEven.Fit(exp, AssetBreakModel.Exponential);
        Assert.Equal(0.1, fe.Aexp, 9);
        Assert.Equal(0.3, fe.Bexp, 9);
        Assert.Equal(1, fe.WF);
        var fg = AssetBreakEven.Fit(exp, AssetBreakModel.Gpbm);
        Assert.True(fg.WF > 0.99);
        Assert.Equal(0.3 * Math.Exp(0.1 * 15), fg.Predict(15), 3);
    }

    [Fact]
    public void 비용_추세식과_표()
    {
        var o = new AssetBreakEvenOptions();   // 설명서 119쪽 화면 처음 고름: 추세식 · 직접비+간접비 · 도로구간
        Assert.Equal(951386, AssetBreakEven.RepairCost(100, o), 6);
        Assert.Equal(16_415_520, AssetBreakEven.RepairCost(600, o), 6);
        Assert.Equal(250235, AssetBreakEven.ReplaceCost(100, o), 6);
        o.RepairWithIndirect = false;
        Assert.Equal(357292, AssetBreakEven.RepairCost(100, o), 6);
        o.UseTrend = false;
        Assert.Equal((353435 + 443642) / 2.0, AssetBreakEven.RepairCost(125, o), 6);
        Assert.Equal(49000 + 300000, AssetBreakEven.ReplaceCost(150, o), 6);
        o.OnRoad = false;
        Assert.Equal(49000 + 90000, AssetBreakEven.ReplaceCost(150, o), 6);
    }

    [Fact]
    public void 잔존수명_등급()   // 설명서 116쪽
    {
        Assert.Equal(1, AssetBreakEven.Grade(12).Grade);
        Assert.Equal(2, AssetBreakEven.Grade(10).Grade);
        Assert.Equal(2, AssetBreakEven.Grade(6).Grade);
        Assert.Equal(3, AssetBreakEven.Grade(5).Grade);
        Assert.Equal(3, AssetBreakEven.Grade(-3).Grade);
        Assert.Equal(1, AssetBreakEven.Grade(null).Grade);
    }

    [Fact]
    public void 손익분기_구간_흐름()
    {
        var seg = new AssetSegment { Id = "G1", PipeNames = new[] { "a", "b" }, LengthM = 2000, MeanDiameterMm = 150, MeanInstallYear = 1990 };
        var few = new AssetSegment { Id = "G2", PipeNames = new[] { "c" }, LengthM = 500, MeanDiameterMm = 100, MeanInstallYear = 1995 };
        int[] perYear = { 1, 1, 2, 2, 3, 4, 5, 7, 9, 12 };
        var breaks = new List<AssetBreak>();
        for (int i = 0; i < perYear.Length; i++)
            for (int k = 0; k < perYear[i]; k++) breaks.Add(new AssetBreak(k % 2 == 0 ? "a" : "b", 2010 + i));
        breaks.Add(new AssetBreak("c", 2015));
        var o = new AssetBreakEvenOptions { AnalysisYear = 2020 };
        var res = AssetBreakEven.Run(new[] { seg, few }, breaks, o);

        var r = res.Single(x => x.SegmentId == "G1");
        Assert.Equal(perYear.Sum(), r.Breaks);
        double c = AssetBreakEven.RepairCost(150, o), f = AssetBreakEven.ReplaceCost(150, o);
        Assert.Equal(AssetBreakEven.ThresholdRate(0.045, 0, c, f, 2000), r.ThresholdRate, 9);
        Assert.NotNull(r.Fit);
        Assert.Equal(10, r.Fit!.Points.Count);
        Assert.Equal(20, r.Fit.Points[0].T);                                   // 2010 − 1990
        Assert.Equal(perYear.Sum(), r.Fit.Points[^1].N);
        Assert.NotNull(r.OptimalAge);
        Assert.Equal(r.OptimalAge!.Value - 30, r.RemainingYears!.Value, 9);     // 2020 − 1990 = 30
        Assert.Equal(AssetBreakEven.Grade(r.RemainingYears).Grade, r.Grade);

        var g2 = res.Single(x => x.SegmentId == "G2");
        Assert.Null(g2.Fit);
        Assert.Equal(0, g2.Grade);
        Assert.Contains("파손 1건", g2.Note);
    }

    // ─────────────────────────────── 직접평가 ───────────────────────────────

    private static AssetDirectResult D(AssetDirectInput x) => AssetDirect.Evaluate(x, new AssetDirectOptions());

    [Fact]
    public void 직접평가_강관()   // 2021 표 3-24 · 그림 3-41
    {
        Assert.Equal(1, D(new() { Material = "SP", DiameterMm = 250, LiningGood = true }).Grade);
        Assert.Equal(2, D(new() { Material = "SP", DiameterMm = 250, LiningGood = true, WaterIssue = true }).Grade);
        Assert.Equal(2, D(new() { Material = "SP", DiameterMm = 250, LiningGood = false, PeelRatioPct = 5 }).Grade);
        var r = D(new() { Material = "SP", DiameterMm = 250, LiningGood = false, PeelRatioPct = 20, ThicknessMm = 7, OuterPitMm = 1.5, InnerPitMm = 1.3 });
        Assert.Equal(4, r.Grade);                                   // Pcd 40 % (35~50)
        Assert.Equal(40, r.Pcd!.Value, 9);
        Assert.Contains("갱생", r.Action);
        Assert.Equal(3, D(new() { Material = "SP", DiameterMm = 500, PeelRatioPct = 20, SafetyFactor = 3.0 }).Grade);
        Assert.Equal(4, D(new() { Material = "SP", DiameterMm = 500, PeelRatioPct = 20, SafetyFactor = 2.0 }).Grade);
        Assert.Equal(5, D(new() { Material = "SP", DiameterMm = 500, PeelRatioPct = 20, SafetyFactor = 1.0 }).Grade);
        var fb = D(new() { Material = "SP", DiameterMm = 500, PeelRatioPct = 20, ThicknessMm = 10, OuterPitMm = 3, InnerPitMm = 3 });
        Assert.Equal(5, fb.Grade);                                  // 안전계수가 없어 부식깊이(60 %)로
        Assert.Contains("부식깊이로", fb.Note);
    }

    [Fact]
    public void 직접평가_주철관종()   // 2021 표 3-25 · 3-26
    {
        Assert.Equal(2, D(new() { Material = "DCIP", DiameterMm = 150, CmlNeutralPct = 80, WaterIssue = true }).Grade);
        Assert.Equal(1, D(new() { Material = "DCIP", DiameterMm = 150, CmlNeutralPct = 80 }).Grade);
        Assert.Equal(3, D(new() { Material = "DCIP", DiameterMm = 150, CmlNeutralPct = 100, ThicknessMm = 6, OuterPitMm = 1.5, InnerPitMm = 1.5 }).Grade);   // 50 % 이하 Ⅲ
        Assert.Equal(4, D(new() { Material = "DCIP", DiameterMm = 150, CmlNeutralPct = 100, ThicknessMm = 6, OuterPitMm = 1.0, InnerPitMm = 2.6 }).Grade);   // 60 %
        var outer = D(new() { Material = "DCIP", DiameterMm = 150, CmlNeutralPct = 100, ThicknessMm = 6, OuterPitMm = 3.3, InnerPitMm = 0 });
        Assert.Equal(5, outer.Grade);                                // 외면 55 % ≥ 50
        Assert.Equal(55, outer.Pecd!.Value, 9);
        Assert.Equal(4, D(new() { Material = "DIP", DiameterMm = 150, ThicknessMm = 6, OuterPitMm = 1.5, InnerPitMm = 1.5 }).Grade);   // 무라이닝: 50 % «미만»이 Ⅲ
        Assert.Equal(3, D(new() { Material = "CIP", DiameterMm = 300, SafetyFactor = 2.6 }).Grade);
        Assert.Equal(0, D(new() { Material = "CIP", DiameterMm = 300 }).Grade);
    }

    [Fact]
    public void 직접평가_비금속_유리섬유_콘크리트()   // 2021 표 3-27 · 3-28 · 3-29
    {
        Assert.Equal(5, D(new() { Material = "PE", DiameterMm = 100, SafetyFactor = 1.4 }).Grade);
        Assert.Equal(2, D(new() { Material = "PE", DiameterMm = 100, SafetyFactor = 3, WaterIssue = true }).Grade);
        Assert.Equal(1, D(new() { Material = "PVC", DiameterMm = 100, SafetyFactor = 3 }).Grade);

        var o = new AssetDirectOptions();
        Assert.Equal(30, AssetDirect.GrpAllowableDrawMm(300, o));
        Assert.Equal(18, AssetDirect.GrpAllowableDrawMm(100, o));
        Assert.Equal(50, AssetDirect.GrpAllowableDrawMm(1650, o));
        Assert.Equal(4, D(new() { Material = "GRP", DiameterMm = 300, SafetyFactor = 3, JointDrawMm = 35 }).Grade);
        Assert.Equal(1, D(new() { Material = "GRP", DiameterMm = 300, SafetyFactor = 3, JointDrawMm = 25 }).Grade);
        Assert.Equal(5, D(new() { Material = "GRP", DiameterMm = 300, SafetyFactor = 1.5 }).Grade);

        Assert.Equal(5, D(new() { Material = "PCCP", DiameterMm = 1000, CoverCoatMm = 10, CompressiveOverPct = 30 }).Grade);
        Assert.Equal(4, D(new() { Material = "PCCP", DiameterMm = 1000, CoverCoatMm = 10, TensileOverPct = 5 }).Grade);
        Assert.Equal(2, D(new() { Material = "PCCP", DiameterMm = 1000, CoverCoatMm = 15, JointDrawMm = 10 }).Grade);
        Assert.Equal(1, D(new() { Material = "PCCP", DiameterMm = 1000, CoverCoatMm = 15, JointDrawMm = 0 }).Grade);
        Assert.Equal(4, D(new() { Material = "PCCP", DiameterMm = 1000, CoverCoatMm = 15, JointDrawMm = 20 }).Grade);
    }
}
