using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class DiagPriorityTests
{
    private static Dictionary<AreaItem, int> G(int nrw, int pc, int poor, int leak, int wqv, int wqc) => new()
    {
        [AreaItem.NonRevenue] = nrw, [AreaItem.PipeCondition] = pc, [AreaItem.PoorPipe] = poor,
        [AreaItem.LeakFrequency] = leak, [AreaItem.WqViolation] = wqv, [AreaItem.WqComplaint] = wqc,
    };

    [Fact]
    public void 면적_우선순위_설명서_132쪽_표를_재현()
    {
        // 화면 표의 등급(85 % 미만 가중치) → 합계 · 평가결과 · 순위
        var empty = new Dictionary<AreaItem, double>();
        var zones = new[]
        {
            new AreaZoneInput("신현3", empty, G(1, 3, 1, 3, 1, 1)),
            new AreaZoneInput("배수본관직결", empty, G(5, 1, 1, 5, 1, 1)),
            new AreaZoneInput("신현5", empty, G(1, 5, 1, 1, 1, 1)),
            new AreaZoneInput("신현4", empty, G(1, 3, 1, 1, 1, 1)),
            new AreaZoneInput("신현1", empty, G(1, 1, 1, 1, 1, 1)),
            new AreaZoneInput("신현2", empty, G(1, 3, 1, 1, 1, 1)),
        };
        var r = RenewPriority.Area(zones);
        var by = r.ToDictionary(x => x.Zone);
        Assert.Equal(1.696, by["신현3"].Sum, 9);
        Assert.Equal(0.339, Math.Round(by["신현3"].Result, 3));
        Assert.Equal(0.384, by["신현3"].Scores[AreaItem.LeakFrequency], 9);
        Assert.Equal(2.644, by["배수본관직결"].Sum, 9);
        Assert.Equal(1.415, by["배수본관직결"].Scores[AreaItem.NonRevenue], 9);
        Assert.Equal(0.529, Math.Round(by["배수본관직결"].Result, 3));
        Assert.Equal(1.88, by["신현5"].Sum, 9);
        Assert.Equal(1.44, by["신현4"].Sum, 9);
        Assert.Equal(0.2, by["신현1"].Result, 9);
        Assert.Equal(new[] { "배수본관직결", "신현5", "신현3", "신현2", "신현4", "신현1" }, r.OrderBy(x => x.Rank).Select(x => x.Zone).ToArray());
        Assert.Equal("관망개량 우선순위 : 배수본관직결 ⇒ 신현5 ⇒ 신현3 ⇒ 신현2 ⇒ 신현4 ⇒ 신현1", RenewPriority.Opinion(r));
        Assert.All(r, x => Assert.Empty(x.Missing));
    }

    [Fact]
    public void 면적_값으로_등급_매기기()
    {
        var o = new AreaPriorityOptions();
        // 설명서 132쪽 무수수량 탭 «~로 보임» 값: 5.20 · 4.52 · 3.36 · 7.13 · 1.49 → Ⅰ · 37.85 → Ⅴ
        var nrw = o.Rules[AreaItem.NonRevenue];
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 5 }, new[] { 5.20, 4.52, 3.36, 7.13, 1.49, 37.85 }.Select(nrw.Grade).ToArray());
        Assert.Equal(new[] { 1, 2, 2, 5 }, new[] { 10.0, 10.01, 15, 25.1 }.Select(nrw.Grade).ToArray());
        // 관 상태점수(클수록 좋음): 신현3 60.6 → Ⅲ(설명서 109 · 132쪽)
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, new[] { 80, 79.9, 60.6, 50, 49.9 }.Select(o.Rules[AreaItem.PipeCondition].Grade).ToArray());
        // 누수 건/km/년: 핸드북 [참고1] 10 km 당 8 · 10 · 12 · 15회
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, new[] { 0.8, 0.9, 1.2, 1.5, 1.6 }.Select(o.Rules[AreaItem.LeakFrequency].Grade).ToArray());
        Assert.Equal(new[] { 1, 2 }, new[] { 0.0, 0.1 }.Select(o.Rules[AreaItem.WqViolation].Grade).ToArray());
        Assert.Equal(0, nrw.Grade(double.NaN));

        var r = RenewPriority.Area(new[] { new AreaZoneInput("가", new Dictionary<AreaItem, double> { [AreaItem.NonRevenue] = 37.85, [AreaItem.PipeCondition] = 60.6 }) }).Single();
        Assert.Equal(5, r.Grades[AreaItem.NonRevenue]);
        Assert.Equal(3, r.Grades[AreaItem.PipeCondition]);
        Assert.Equal(4, r.Missing.Count);                                     // 자료 없는 넷은 뺌(등급 0) — 남은 둘의 가중치로 나눠 같은 눈금
        Assert.Equal(0, r.Grades[AreaItem.PoorPipe]);
        Assert.Equal((5 * 0.283 + 3 * 0.22) / (0.283 + 0.22), r.Sum, 9);
        // 다 비면 0
        Assert.Equal(0, RenewPriority.Area(new[] { new AreaZoneInput("나", new Dictionary<AreaItem, double>()) }).Single().Sum, 9);
    }

    [Fact]
    public void 가중치_두_벌()
    {
        var o = new AreaPriorityOptions();
        Assert.Equal(1.0, o.WeightsBelow85.Values.Sum(), 9);
        Assert.Equal(1.0, o.WeightsAtOrAbove85.Values.Sum(), 9);
        Assert.Equal(AreaWeightSet.Below85, RenewPriority.WeightSetFor(84.9));
        Assert.Equal(AreaWeightSet.AtOrAbove85, RenewPriority.WeightSetFor(85));
        var hi = RenewPriority.Area(new[] { new AreaZoneInput("가", new Dictionary<AreaItem, double>(), G(5, 1, 1, 1, 1, 1)) },
            new AreaPriorityOptions { WeightSet = AreaWeightSet.AtOrAbove85 }).Single();
        Assert.Equal(5 * 0.066 + 0.271 + 0.198 + 0.167 + 0.169 + 0.129, hi.Sum, 9);
    }

    [Fact]
    public void 선적_규칙표()
    {
        LinePipeInput P(string id, int? r, int? h, int? w, string mat = "DIP", RenewAction? ov = null) => new(id, "가", mat, 150, 100, r, h, w, ov);
        var res = RenewPriority.Line(new[]
        {
            P("1", 1, 1, 1),                 // 설명서 134쪽 예 R(Ⅰ) H(Ⅰ) W(Ⅰ) → 계속사용
            P("2", 4, 1, 1),                 // 설명서 134쪽 예 R(Ⅳ) → 교체(동일관경)
            P("3", 1, 3, 1),                 // 과유속 → 관경확대
            P("4", 4, 3, 1),                 // 교체 + 관경 부족 → 관경확대(무거운 쪽)
            P("5", 3, 1, 1, "PE"),           // PE 갱생 불가 → 교체
            P("6", 1, 1, 3),                 // 수질 Ⅲ → 세척
            P("7", 2, 2, 4),                 // 세척 · 세관 · 세관 → 세관
            P("8", null, null, null),        // 미실시
            P("9", 4, 1, 1, "DIP", RenewAction.Reinforce),   // 사용자가 구조보강을 고름
        }).ToDictionary(x => x.Input.Id);
        Assert.Equal(RenewAction.Keep, res["1"].Final);
        Assert.Equal(RenewAction.ReplaceSame, res["2"].Final);
        Assert.Equal(RenewAction.ReplaceSame, res["2"].FacilityAction);
        Assert.Equal(RenewAction.ReplaceUpsize, res["3"].Final);
        Assert.Equal(RenewAction.ReplaceUpsize, res["4"].Final);
        Assert.Equal(RenewAction.ReplaceSame, res["5"].Final);
        Assert.Contains("갱생 안 되는 관종", res["5"].Reason);
        Assert.Equal(RenewAction.Clean, res["6"].Final);
        Assert.Equal(RenewAction.Lining, res["7"].Final);
        Assert.False(res["8"].Evaluated);
        Assert.Null(res["8"].Final);
        Assert.Equal(RenewAction.ReplaceSame, res["9"].Proposed);
        Assert.Equal(RenewAction.Reinforce, res["9"].Final);
        Assert.Equal("교체(동일관경)", RenewPriority.Name(RenewAction.ReplaceSame));
        Assert.Equal("세관(방식라이닝)", RenewPriority.Name(RenewAction.Lining));
    }

    [Fact]
    public void 선적_구역_집계_설명서_134쪽()
    {
        LinePipeInput P(string id, string zone, double len, int? r) => new(id, zone, "DIP", 150, len, r, r == null ? null : 1, r == null ? null : 1);
        var res = RenewPriority.Line(new[]
        {
            P("a", "신현3", 11136, 1), P("b", "신현3", 1971, 4), P("c", "신현3", 10366, null),
            P("d", "신현2", 15114, 1), P("e", "신현2", 389, 3), P("f", "신현2", 1192, 5), P("g", "신현2", 7966, null),
        });
        var sum = RenewPriority.LineSummary(res).ToDictionary(x => x.Zone);
        var s3 = sum["신현3"];
        Assert.Equal(23473, s3.TotalLengthM, 9);
        Assert.Equal(11136, s3.LengthByAction[RenewAction.Keep], 9);
        Assert.Equal(1971, s3.LengthByAction[RenewAction.ReplaceSame], 9);
        Assert.Equal(10366, s3.NotEvaluatedM, 9);
        Assert.Equal(8, Math.Round(s3.ReplacePct));                           // 화면 8 %
        var s2 = sum["신현2"];
        Assert.Equal(389, s2.LengthByAction[RenewAction.Rehab], 9);
        Assert.Equal(5, Math.Round(s2.ReplacePct));                           // 화면 5 %
    }

    [Fact]
    public void 수리적_등급_도우미()
    {
        Assert.Null(RenewPriority.HydraulicGrade(null, null));
        Assert.Equal(3, RenewPriority.HydraulicGrade(HydPressureGrade.Low, HydVelocityGrade.High));
        Assert.Equal(2, RenewPriority.HydraulicGrade(HydPressureGrade.Low, HydVelocityGrade.Ok));
        Assert.Equal(1, RenewPriority.HydraulicGrade(HydPressureGrade.High, HydVelocityGrade.Low));
        Assert.Equal(1, RenewPriority.HydraulicGrade(null, HydVelocityGrade.Ok));
    }

    [Fact]
    public void 핸드북_표6_14_순위_목록()
    {
        // 무수수량 평균 = (100 + 200 + 300 + 400 + 0) ÷ 5 = 200 → 300 · 400 이 5순위 항목에 걸림
        var zones = new[]
        {
            new ZoneRankInput("가", 0, 0, 0.5, 0, 100, 80, 0),       // 6
            new ZoneRankInput("나", 2, 0, 0.5, 0, 200, 90, 0),       // 1
            new ZoneRankInput("다", 0, 3, 2.0, 0, 300, 90, 0),       // 2 · 3 · 5
            new ZoneRankInput("라", 0, 0, 0.5, 0, 0, 90, 0),         // 없음
            new ZoneRankInput("마", 1, 0, 1.5, 20, 400, 90, 2),      // 1 · 3 · 4 · 5 · 7
        };
        var r = RenewPriority.HandbookRank(zones);
        Assert.Equal(new[] { "마", "나", "다", "가", "라" }, r.Select(x => x.Zone).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, r.Select(x => x.Rank).ToArray());
        Assert.Equal(new[] { "출수불량 · 적수 구역", "누수다발 구역", "문제관 많은 구역", "누수량 큰 구역", "미확인관 연결 구역" }, r[0].Reasons.ToArray());
        Assert.Equal(new[] { "불량관종 구역", "누수다발 구역", "누수량 큰 구역" }, r[2].Reasons.ToArray());
        Assert.Equal(new[] { "유수율 저조 구역" }, r[3].Reasons.ToArray());
        Assert.Empty(r[4].Reasons);
        // 무수수량 경계를 직접 주면 평균 대신 그 값
        var r2 = RenewPriority.HandbookRank(zones, new ZoneRankOptions { NonRevenueM3dOver = 350 });
        Assert.DoesNotContain("누수량 큰 구역", r2.Single(x => x.Zone == "다").Reasons);
    }
}
