using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>구역(블록) 묶기 · 현황 · 블록 적정성(핸드북 5.2) · 소블록 평가(핸드북 5.3).</summary>
public class DiagZonesTests
{
    /// <summary>닫힌 네모 고리(처음 점을 끝에 한 번 더 — SHP 면 · 닫힌 폴리선과 같은 꼴).</summary>
    internal static List<P2> Box(double x0, double y0, double x1, double y1) => new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), new(x0, y0) };
    internal static DiagPipe MainPipe(string id, double x0, double y0, double x1, double y1, string mat = "DCIP", int year = 1990, double dia = 100)
        => new(id, new List<P2> { new(x0, y0), new(x1, y1) }, dia, mat, year, false);
    internal static DiagPipe Svc(string id, double x0, double y0, double x1, double y1) => new(id, new List<P2> { new(x0, y0), new(x1, y1) }, 20, "PE", 2000, true);
    internal static DiagPoint Pt(double x, double y, string kind) => new(new P2(x, y), kind, new Dictionary<string, string>());

    [Fact]
    public void 점은_안에_든_구역_관은_길이가_가장_많이_걸친_구역_없으면_구역_밖()
    {
        var zones = new List<DiagZone> { new("A", Box(0, 0, 100, 100)), new("B", Box(100, 0, 200, 100)) };
        var pipes = new List<DiagPipe>
        {
            MainPipe("P1", 10, 50, 90, 50),
            MainPipe("P2", 80, 20, 180, 20),        // A 에 20 m · B 에 80 m → B
            MainPipe("P3", 300, 0, 400, 0),         // 구역 밖
        };
        var pts = new List<DiagPoint> { Pt(50, 60, DiagKind.Meter), Pt(150, 60, DiagKind.Leak), Pt(500, 500, DiagKind.Meter) };
        var s = DiagZones.Build(zones, pipes, pts);
        Assert.Equal(new[] { 0, 1, -1 }, s.PipeZone);
        Assert.Equal(new[] { 0, 1, -1 }, s.PointZone);
        Assert.Equal(100, s.PipeLength[1], 9);
        // 맞붙은 두 구역(경계 공유)은 겹침이 아님
        Assert.DoesNotContain(s.Issues, i => i.Kind is "OVERLAP" or "SAME" or "OPEN" or "BAD");
        Assert.Contains(s.Issues, i => i.Kind == "NOTE" && i.Text.StartsWith("구역 밖 관 1개"));
    }

    [Fact]
    public void 안_닫힌_고리_겹침_같은_경계_못_쓰는_고리를_알린다()
    {
        var open = new List<P2> { new(0, 0), new(100, 0), new(100, 100), new(0, 100), new(0, 5) };      // 끝이 처음 점에서 5 m — 닫아서 봄
        var dup = Box(50, 50, 150, 150); dup.RemoveAt(dup.Count - 1);                                     // 닫는 점 없이 그린 같은 네모
        var zones = new List<DiagZone>
        {
            new("C", open), new("D", Box(50, 50, 150, 150)), new("E", dup), new("F", new List<P2> { new(0, 0), new(1, 1) }),
            new("G", Box(99.7, 0, 300, 49.7)),                              // C 와 경계 떨림 0.3 m 겹침 — 겹침으로 안 봄
        };
        var s = DiagZones.Build(zones, new List<DiagPipe>(), new List<DiagPoint> { Pt(10, 10, DiagKind.Meter) });
        Assert.Contains(s.Issues, i => i.Kind == "OPEN" && i.Zone == 0);
        Assert.Contains(s.Issues, i => i.Kind == "OVERLAP" && i.Zone == 0 && i.Other == 1 && i.At != null);
        Assert.Contains(s.Issues, i => i.Kind == "SAME" && i.Zone == 1 && i.Other == 2);
        Assert.Contains(s.Issues, i => i.Kind == "BAD" && i.Zone == 3);
        Assert.DoesNotContain(s.Issues, i => i.Kind == "OVERLAP" && (i.Zone == 4 || i.Other == 4));
        Assert.Equal(5, s.Rings[0].Count);                                  // 열린 고리도 그대로(끝 → 처음을 이어) 씀
        Assert.Equal(0, s.PointZone[0]);
        Assert.Empty(s.Rings[3]);
    }

    [Fact]
    public void 현황_연장_재질_연도_구경_급수전_사고_민원_표고()
    {
        var zones = new List<DiagZone> { new("Z", Box(0, 0, 1000, 1000)) };
        var pipes = new List<DiagPipe>
        {
            MainPipe("P1", 100, 100, 600, 100, "DCIP", 1987, 150),
            MainPipe("P2", 100, 300, 400, 300, "PE", 1995, 100),
            MainPipe("P3", 100, 500, 300, 500, "DCIP", 2003, 150),
            MainPipe("P4", 100, 700, 200, 700, "", 0, 80),
            Svc("S1", 200, 100, 200, 120),
        };
        var pts = new List<DiagPoint>
        {
            Pt(200, 120.5, DiagKind.Meter), Pt(300, 310, DiagKind.Meter), Pt(150, 510, DiagKind.Meter),
            Pt(500, 105, DiagKind.Leak), Pt(350, 295, DiagKind.Leak), Pt(10, 10, DiagKind.Cp), Pt(20, 20, DiagKind.Cq), Pt(30, 30, DiagKind.Cq),
            Pt(40, 40, DiagKind.Flow), Pt(50, 50, DiagKind.Valve), Pt(60, 60, "ETC"),
        };
        var s = DiagZones.Build(zones, pipes, pts);
        var st = DiagZones.Stats(s, p => 10 + p.Y / 10).Single();
        Assert.Equal(1100, st.MainM, 9); Assert.Equal(4, st.MainPipes);
        Assert.Equal(20, st.ServiceM, 9); Assert.Equal(1, st.ServicePipes);
        Assert.Equal(700, st.MainByMat["DCIP"], 9); Assert.Equal(300, st.MainByMat["PE"], 9); Assert.Equal(100, st.MainByMat[""], 9);
        Assert.Equal(500, st.MainByDecade[1980], 9); Assert.Equal(300, st.MainByDecade[1990], 9); Assert.Equal(200, st.MainByDecade[2000], 9); Assert.Equal(100, st.MainByDecade[0], 9);
        Assert.Equal(700, st.MainByDia[150], 9); Assert.Equal(300, st.MainByDia[100], 9); Assert.Equal(100, st.MainByDia[80], 9);
        Assert.Equal(3, st.Meters); Assert.Equal(2, st.Leaks); Assert.Equal(1, st.PressureComplaints); Assert.Equal(2, st.QualityComplaints); Assert.Equal(3, st.Complaints);
        Assert.Equal(1, st.Flows); Assert.Equal(1, st.Valves); Assert.Equal(1, st.PointsByKind["ETC"]);
        Assert.Equal(2 / 1.1, st.LeaksPerKm!.Value, 9);
        // 표고: 계량기(22.05 · 41 · 61) + 배수관 꼭짓점(20 · 40 · 60 · 80) → 최저 20 · 최고 80 · 평균은 계량기만
        Assert.Equal(20, st.ElevMin!.Value, 9); Assert.Equal(80, st.ElevMax!.Value, 9); Assert.Equal(60, st.ElevDiff!.Value, 9);
        Assert.Equal((22.05 + 41 + 61) / 3, st.ElevMean!.Value, 9);
        Assert.Equal(3 + 8, st.ElevSamples);
        Assert.Equal(0, st.Loops);
        // 붙이기: 급수관 S1 → P1 · 계량기 → P1(급수관 끝) · P2 · P3 · 누수 → P1 · P2
        Assert.Equal(0, s.ServiceMain[4]); Assert.Equal(20, s.ServiceM[0], 9);
        Assert.Equal(new[] { 1, 1, 1, 0 }, s.Conns.Take(4));
        Assert.Equal(new[] { 1, 1, 0, 0 }, s.LeakCount.Take(4));
        // 표고 함수가 없으면 표고 칸은 비어 있음
        Assert.Null(DiagZones.Stats(s).Single().ElevMin);
    }

    [Fact]
    public void 배수관_고리가_있으면_망목상()
    {
        var zones = new List<DiagZone> { new("Z", Box(0, 0, 1000, 1000)) };
        var pipes = new List<DiagPipe>
        {
            MainPipe("A", 100, 100, 300, 100), MainPipe("B", 300, 100, 300.005, 300), MainPipe("C", 300.004, 300.003, 100, 300), MainPipe("D", 100, 300, 100, 100),   // 네모 고리(B 끝 · C 처음 0.003 m 떨림은 같은 점)
            MainPipe("E", 300, 100, 500, 100),                                                                                                       // 달린 가지
            MainPipe("F", 600, 600, 700, 600),                                                                                                       // 떨어진 덩어리
        };
        var s = DiagZones.Build(zones, pipes, new List<DiagPoint>());
        Assert.Equal(1, DiagZones.Stats(s).Single().Loops);
    }

    [Fact]
    public void 급수관_계량기_누수지점은_같은_구역의_가까운_배수관에_붙는다()
    {
        var zones = new List<DiagZone> { new("A", Box(0, 0, 100, 100)), new("B", Box(100, 0, 200, 100)) };
        var pipes = new List<DiagPipe>
        {
            MainPipe("MA", 10, 10, 80, 10), MainPipe("MA2", 10, 80, 90, 80), MainPipe("MB", 110, 10, 190, 10),
            Svc("S", 50, 10, 50, 30),
        };
        var pts = new List<DiagPoint>
        {
            Pt(50, 30.5, DiagKind.Meter),     // 급수관 끝 → MA
            Pt(99, 10.5, DiagKind.Meter),     // 가장 가까운 관은 B 의 MB(11 m) — 같은 구역의 MA(19 m)에 붙음
            Pt(40, 79, DiagKind.Leak),        // → MA2
        };
        var s = DiagZones.Build(zones, pipes, pts);
        Assert.Equal(0, s.ServiceMain[3]);
        Assert.Equal(0, s.PointPipe[0]); Assert.Equal(0, s.PointPipe[1]); Assert.Equal(1, s.PointPipe[2]);
        Assert.Equal(19.0066, s.PointDist[1], 3);
        Assert.Equal(2, s.Conns[0]); Assert.Equal(0, s.Conns[2]);
        Assert.Equal(20, s.ServiceM[0], 9);
        Assert.Equal(1, s.LeakCount[1]);
    }

    [Fact]
    public void 블록_적정성과_소블록_평가_자료_없는_항목은_자료_없음()
    {
        var st = new DiagZoneStats { Name = "소블록4", MainM = 2800, MainPipes = 10, Meters = 600, Leaks = 3, Flows = 1, Loops = 2, ElevMin = 10, ElevMax = 35 };
        var input = new DiagScoreInput { RevenueRatioPct = 45.7, LeakYears = 1, PressureSpreadKpa = 150, StagnantSpots = 2 };
        var ev = DiagZones.Evaluate(st, input);
        int? S(string item) => ev.Scores.Single(x => x.Item == item).Score;
        Assert.Equal(5, S("블록의 크기"));          // 2.8 km 가 2.5~3.0 안
        Assert.Equal(10, S("블록의 구성상태"));     // 고리 있음
        Assert.Equal(10, S("블록 내의 수압"));      // 150 kPa
        Assert.Equal(3, S("블록 내외의 정체부"));   // 2개소
        Assert.Equal(8, S("누수 발생"));            // 3건 ÷ 1년 ÷ 0.28(10 km) = 10.7회 → 12회 이하
        Assert.Equal(10, S("유수율 실적"));         // 45.7 %
        Assert.Null(S("블록내의 누수량 측정시설")); Assert.Null(S("누수량 측정관리")); Assert.Null(S("녹물 발생")); Assert.Null(S("관의 스케일 부착"));
        Assert.Equal(46, ev.KnownScore); Assert.Equal(60, ev.KnownMax); Assert.Equal(4, ev.Missing);
        Assert.Null(ev.Total); Assert.Equal("자료 없음", ev.Grade);
        DiagVerdict V(string item) => ev.Checks.Single(x => x.Item == item).Verdict;
        Assert.Equal(DiagVerdict.Ok, V("급수전 수"));
        Assert.Equal(DiagVerdict.NoData, V("공급량"));
        Assert.Equal(DiagVerdict.Ok, V("표고차"));        // 25 m
        Assert.Equal(DiagVerdict.Ok, V("블록 유량계"));
        Assert.Equal(DiagVerdict.NoData, V("고립 · 유입지점 1개 + 비상유입점"));
        // 사람이 넣은 점수로 채우면 합계 · 등급
        input.Manual["블록내의 누수량 측정시설"] = 8; input.Manual["누수량 측정관리"] = 7; input.Manual["녹물 발생"] = 9; input.Manual["관의 스케일 부착"] = 8;
        input.Manual["없는 항목"] = 3; input.Manual["녹물 발생 "] = 1;
        input.SupplyM3PerDay = 5000;
        ev = DiagZones.Evaluate(st, input);
        Assert.Equal(78, ev.Total); Assert.Equal("보통", ev.Grade);
        Assert.Equal(DiagVerdict.Bad, ev.Checks.Single(x => x.Item == "공급량").Verdict);
        Assert.Equal(2, ev.Warnings.Count);
    }

    [Fact]
    public void 블록_크기는_연장과_계량기_가운데_기준에_가까운_쪽()
    {
        int? Size(double mainM, int meters) => DiagZones.Evaluate(new DiagZoneStats { MainM = mainM, Meters = meters, MainPipes = 1 }).Scores[0].Score;
        Assert.Equal(4, Size(3500, 1000));     // 3.5 km(+16.7 %) · 1000개(+42.9 %) → 20 % 안
        Assert.Equal(3, Size(4000, 1000));     // +33 % · +42.9 % → 50 % 안
        Assert.Equal(2, Size(5000, 2000));
        Assert.Equal(5, Size(10000, 600));     // 계량기 600 이 기준 안
        Assert.Null(Size(0, 0));
    }

    [Fact]
    public void 판정_등급_경계()
    {
        Assert.Equal("우수", DiagZones.Grade(90)); Assert.Equal("양호", DiagZones.Grade(89)); Assert.Equal("양호", DiagZones.Grade(80));
        Assert.Equal("보통", DiagZones.Grade(79)); Assert.Equal("불량", DiagZones.Grade(60)); Assert.Equal("심각", DiagZones.Grade(59));
    }
}
