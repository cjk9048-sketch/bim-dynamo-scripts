using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class AnalysisPatternMakerTests
{
    // 가이드북 06장 표 6.4 사례의 두 시각(4시 MNF 25.6 · P₀ 48.1 / 5시 Q 32.2 · P 47.9)을 넣은 24값 — 나머지 시각은 시험용으로 꾸민 값
    private static readonly double[] Q =
        { 30.0, 28.5, 27.0, 26.1, 25.6, 32.2, 45, 60, 70, 72, 74, 75, 78, 80, 76, 72, 70, 74, 80, 78, 66, 55, 45, 36 };
    private static readonly double[] P =
        { 47.5, 47.8, 48.0, 48.0, 48.1, 47.9, 46.5, 45, 44, 43.8, 43.5, 43.4, 43, 42.8, 43.2, 43.6, 43.8, 43.3, 42.9, 43.1, 44.2, 45.3, 46.4, 47.1 };

    [Fact]
    public void 가이드북_표_6_4_사례_MNF_25_6_야간사용_3_3_이면_L0_22_3_이고_5시_L_22_2_U_10_0()
    {
        var r = PatternMaker.Make(Q, P, nightUse: 3.3, n1: 1.0);
        Assert.Equal(4, r.MnfHour);
        Assert.Equal(25.6, r.Mnf, 9);
        Assert.Equal(22.3, r.L0, 9);
        Assert.Equal(48.1, r.P0, 9);
        Assert.Equal(22.2, Math.Round(r.Leak[5], 1), 9);      // 22.3 × 47.9 / 48.1 = 22.207
        Assert.Equal(10.0, Math.Round(r.Use[5], 1), 9);       // 32.2 − 22.207 = 9.993
        Assert.Equal(3.3, r.Use[4], 9);                       // MNF 시각의 사용량 = 야간사용량
        Assert.Equal(22.3, r.Leak[4], 9);
        // 패턴 계수 = 값 ÷ 24시간 평균 → 계수 평균 1
        Assert.Equal(1, r.SupplyFactor.Average(), 9);
        Assert.Equal(1, r.UseFactor.Average(), 9);
        Assert.Equal(1, r.LeakFactor.Average(), 9);
        Assert.Equal(Q[13] / Q.Average(), r.SupplyFactor[13], 9);
        // 합 보존: ΣQ = ΣU + ΣL (자른 것 없음)
        Assert.Equal(0, r.ClippedLeak);
        Assert.True(r.Balanced);
        Assert.Equal(0, r.NightFrom);
        Assert.Equal(5, r.NightTo);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void 수압이_없으면_누수는_일정하고_N1_은_수압비의_지수()
    {
        var flat = PatternMaker.Make(Q, null, 3.3);
        Assert.All(flat.Leak, l => Assert.Equal(22.3, l, 9));
        Assert.All(flat.LeakFactor, f => Assert.Equal(1, f, 9));
        Assert.True(flat.Balanced);
        // N1 1.5 → 5시 22.3 × (47.9/48.1)^1.5
        var n15 = PatternMaker.Make(Q, P, 3.3, 1.5);
        Assert.Equal(22.3 * Math.Pow(47.9 / 48.1, 1.5), n15.Leak[5], 9);
    }

    [Fact]
    public void 시계열은_날마다_시_평균을_내고_여러_날을_평균하며_평일_주말을_나눈다()
    {
        var mon = new DateTime(2026, 12, 7);
        Assert.Equal(DayOfWeek.Monday, mon.DayOfWeek);
        var s = new List<(DateTime, double)>();
        for (int m = 0; m < 24 * 60; m += 15)
        {
            var t = mon.AddMinutes(m);
            s.Add((t, t.Hour));                         // 월요일 = 시
            s.Add((t.AddDays(1), t.Hour + 2));          // 화요일 = 시 + 2
            s.Add((t.AddDays(-2), 100));                // 토요일 = 100
        }
        s.Add((mon.AddHours(3), double.NaN));
        var wd = PatternMaker.HourlyMeans(s, DayKind.Weekday);
        Assert.Equal(2, wd.Days);
        for (int h = 0; h < 24; h++) Assert.Equal(h + 1, wd.Values[h], 9);
        Assert.Contains(wd.Warnings, w => w.Contains("숫자가 아닌"));
        var we = PatternMaker.HourlyMeans(s, DayKind.Weekend);
        Assert.Equal(1, we.Days);
        Assert.All(we.Values, v => Assert.Equal(100, v, 9));
        var all = PatternMaker.HourlyMeans(s);
        Assert.Equal(3, all.Days);
        Assert.Equal((5 + 7 + 100) / 3.0, all.Values[5], 9);
        // 시계열로 바로 패턴까지
        var r = PatternMaker.Make(s.Where(x => !double.IsNaN(x.Item2)), null, 0.5, days: DayKind.Weekday);
        Assert.Equal(0, r.MnfHour);
        Assert.Equal(0.5, r.L0, 9);
        Assert.True(r.Balanced);
    }

    [Fact]
    public void 빈_시는_앞뒤로_보간하고_자료가_없으면_0_과_알림()
    {
        var d = new DateTime(2026, 12, 7);
        var r = PatternMaker.HourlyMeans(new[] { (d.AddHours(0), 10.0), (d.AddHours(12), 22.0) });
        Assert.Equal(16, r.Values[6], 9);       // 0시 10 → 12시 22 사이 직선
        Assert.Equal(16, r.Values[18], 9);      // 12시 22 → (다음 날) 0시 10 사이
        Assert.Contains(r.Warnings, w => w.Contains("보간"));
        var none = PatternMaker.HourlyMeans(Array.Empty<(DateTime, double)>());
        Assert.Equal(0, none.Days);
        Assert.All(none.Values, v => Assert.Equal(0, v));
        Assert.NotEmpty(none.Warnings);
    }

    [Fact]
    public void 누수가_공급량보다_크면_누수를_공급량으로_자르고_사용량_0_이며_합이_맞는다_L1()
    {
        // MNF 5(3시) · 야간사용 0 → L₀ 5 · 3시 수압 10 · 그 밖 30 → 누수 15 > 공급 10 → 누수 10 · 사용 0 · 23시간 × 5 를 자름
        var q = Enumerable.Repeat(10.0, 24).ToArray(); q[3] = 5;
        var p = Enumerable.Repeat(30.0, 24).ToArray(); p[3] = 10;
        var r = PatternMaker.Make(q, p, 0);
        Assert.Equal(115, r.ClippedLeak, 9);
        Assert.Equal(10, r.Leak[0], 9);
        Assert.Equal(0, r.Use[0], 9);
        Assert.Equal(5, r.Leak[3], 9);
        for (int h = 0; h < 24; h++) Assert.True(r.Leak[h] <= r.Supply[h] + 1e-12);
        Assert.All(r.Use, u => Assert.True(u >= 0));
        Assert.Equal(0, r.Gap, 9);                                         // ΣQ = ΣU + ΣL 그대로(자른 양을 더하지 않음)
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("누수가 공급량보다 큰 시") && w.Contains("115"));
    }

    [Fact]
    public void MNF_는_야간_창_안에서_고르고_창_밖이_더_작으면_알린다_M3()
    {
        // 13시에 공급 20(측정 오류 같은 낮 최솟값) → 전체 최솟값이지만 MNF 는 0~5시 창 안의 4시 25.6
        var q = (double[])Q.Clone(); q[13] = 20;
        var r = PatternMaker.Make(q, P, 3.3);
        Assert.Equal(4, r.MnfHour);
        Assert.Equal(25.6, r.Mnf, 9);
        Assert.Contains(r.Warnings, w => w.Contains("야간 창(0~5시) 밖 13시") && w.Contains("MNF"));
        // 자정을 넘는 창 22~2시 → 그 안의 가장 작은 값(23시 36 · 0시 30 · 1시 28.5 · 2시 27.0) = 2시
        var w = PatternMaker.Make(Q, P, 3.3, nightFrom: 22, nightTo: 2);
        Assert.Equal(2, w.MnfHour);
        Assert.Equal(27.0, w.Mnf, 9);
        Assert.Equal(22, w.NightFrom);
        Assert.Contains(w.Warnings, x => x.Contains("밖 4시"));
        // 한 시간짜리 창 · 0~23 밖 창은 처음 값으로
        Assert.Equal(7, PatternMaker.Make(Q, P, 3.3, nightFrom: 7, nightTo: 7).MnfHour);
        var bad = PatternMaker.Make(Q, P, 3.3, nightFrom: -1, nightTo: 30);
        Assert.Equal(4, bad.MnfHour);
        Assert.Contains(bad.Warnings, x => x.Contains("처음 값 0~5시"));
    }

    [Fact]
    public void 숫자가_아닌_공급량_수압은_앞뒤로_보간하고_음수_공급량은_0_으로_L5()
    {
        var q = (double[])Q.Clone(); q[7] = double.NaN; q[8] = double.PositiveInfinity; q[20] = -3;
        var p = (double[])P.Clone(); p[10] = double.NaN;
        var r = PatternMaker.Make(q, p, 3.3);
        // 6시 45 → 9시 72 사이 직선: 7시 54 · 8시 63
        Assert.Equal(54, r.Supply[7], 9);
        Assert.Equal(63, r.Supply[8], 9);
        Assert.Equal(0, r.Supply[20]);
        Assert.Equal((43.8 + 43.4) / 2, r.PressureM[10], 9);
        Assert.All(r.SupplyFactor, f => Assert.True(double.IsFinite(f)));
        Assert.All(r.Leak, l => Assert.True(double.IsFinite(l)));
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("숫자가 아닌 공급량 7시, 8시"));
        Assert.Contains(r.Warnings, w => w.Contains("숫자가 아닌 수압 10시"));
        Assert.Contains(r.Warnings, w => w.Contains("음수 공급량 1시"));
        // 모두 숫자가 아니면 못 만듦
        var all = PatternMaker.Make(Enumerable.Repeat(double.NaN, 24).ToArray(), null, 0);
        Assert.All(all.SupplyFactor, f => Assert.Equal(1, f));
        Assert.Contains(all.Warnings, w => w.Contains("모두 숫자가 아님"));
    }

    [Fact]
    public void 패턴_경계_빈_입력_야간사용량이_MNF_보다_큼_음수()
    {
        var e = PatternMaker.Make(Array.Empty<double>(), null, 1);
        Assert.All(e.UseFactor, f => Assert.Equal(1, f));
        Assert.Contains(e.Warnings, w => w.Contains("24값"));
        var big = PatternMaker.Make(Q, P, 30);
        Assert.Equal(0, big.L0);
        Assert.All(big.LeakFactor, f => Assert.Equal(1, f));
        Assert.Contains(big.Warnings, w => w.Contains("MNF") && w.Contains("0 으로"));
        var neg = PatternMaker.Make(Q, P, -2, n1: 0);
        Assert.Equal(25.6, neg.L0, 9);
        Assert.Equal(1.0, neg.N1);
        Assert.Equal(2, neg.Warnings.Count);
        var zeroQ = PatternMaker.Make(new double[24], null, 0);
        Assert.All(zeroQ.SupplyFactor, f => Assert.Equal(1, f));
        Assert.True(zeroQ.Balanced);
    }

    [Fact]
    public void EPANET_패턴으로_바꿔_INP_에_쓰이고_pat_글_왕복이_된다()
    {
        var r = PatternMaker.Make(Q, P, 3.3);
        var (sup, use, leak) = PatternMaker.ToPatterns(r, "BLK1");
        Assert.Equal("BLK1_SUPPLY", sup.Id);
        Assert.Equal("BLK1_USE", use.Id);
        Assert.Equal("BLK1_LEAK", leak.Id);
        Assert.Equal(24, use.Mult.Count);
        Assert.Equal(r.UseFactor[13], use.Mult[13]);
        var net = AnalysisDemandSplitTests.Net();
        net.Patterns.Add(use);
        net.Node("J1")!.Props["Pattern"] = use.Id;
        string inp = net.ToInp();
        Assert.Contains("[PATTERNS]", inp);
        Assert.Contains("J1\t0\t0\tBLK1_USE", inp);
        // .pat 글 왕복(곱수는 소수 6자리)
        var back = PatternMaker.ParsePat(PatternMaker.PatText(use), use.Id);
        Assert.Equal(use.Description, back.Description);
        Assert.Equal(24, back.Mult.Count);
        for (int i = 0; i < 24; i++) Assert.Equal(use.Mult[i], back.Mult[i], 6);
    }

    [Fact]
    public void 패턴_이름은_관망에_있는_이름과_겹치지_않고_설명은_CP949_글자만_L3_L11()
    {
        var r = PatternMaker.Make(Q, P, 3.3);
        var net = AnalysisDemandSplitTests.Net();
        net.Patterns.Add(new HydroPattern { Id = "BLK1_USE", Mult = new() { 1 } });
        net.Patterns.Add(new HydroPattern { Id = "blk1_leak", Mult = new() { 1 } });
        var (sup, use, leak) = PatternMaker.ToPatterns(r, "BLK1", net);
        Assert.Equal("BLK1_SUPPLY", sup.Id);
        Assert.Equal("BLK1_USE_2", use.Id);
        Assert.Equal("BLK1_LEAK_2", leak.Id);                          // EPANET 은 이름 대소문자를 안 가림
        Assert.Equal("누수량 패턴(L0 × (P/P0)^1)", leak.Description);
        var enc = HydroRunner.InpEncoding();
        foreach (var d in new[] { sup.Description, use.Description, leak.Description })
            Assert.Equal(d, enc.GetString(enc.GetBytes(d)));          // .pat · INP 글자표에서 깨지지 않음
        Assert.Equal("BLK1_USE", PatternMaker.ToPatterns(r, "BLK1").Use.Id);
    }

    [Fact]
    public void pat_파일은_DrPipe_꼴도_읽고_한글_설명이_파일_왕복으로_남는다()
    {
        var warn = new List<string>();
        var dp = PatternMaker.ParsePat("설명 줄\r\nPAT1\r\n0.5\r\n0.8 1.0\r\n1.2 ;주석\r\nxx\r\n", warnings: warn);
        Assert.Equal("PAT1", dp.Id);
        Assert.Equal(new[] { 0.5, 0.8, 1.0, 1.2 }, dp.Mult);
        Assert.Contains(warn, w => w.Contains("못 읽은 곱수 1개"));
        var w2 = new List<string>();
        var empty = PatternMaker.ParsePat("", "X", w2);
        Assert.Empty(empty.Mult);
        Assert.NotEmpty(w2);
        string dir = Path.Combine(Path.GetTempPath(), "dh_pat_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "사용량.pat");
            var p = new HydroPattern { Id = "USE", Description = "사용량 패턴(유량계)", Mult = new() { 0.25, 1.5, 1.25 } };
            PatternMaker.WritePat(f, p);
            Assert.StartsWith("EPANET Pattern Data", File.ReadAllLines(f, HydroRunner.InpEncoding())[0]);
            var q = PatternMaker.ReadPat(f, "USE");
            Assert.Equal("사용량 패턴(유량계)", q.Description);
            Assert.Equal(p.Mult, q.Mult);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void 유량계_기록_글을_시계열로_읽는다()
    {
        // ★[0.72 도킹 칸 «패턴 만들기»] 머리 줄 · 여러 날짜 꼴 · 날짜와 시각이 두 칸 · 탭 · 못 읽는 줄
        string text = "\uFEFF시각,유량(㎥/hr)\n2026-11-03 01:15,12.5\n2026/11/03 2:00:00,10\n2026.11.03 03:30\t8.25\n2026-11-03,04:00,7\n\n엉뚱한 줄\n2026-11-03 05:00,abc\n";
        var warn = new List<string>();
        var s = PatternMaker.ReadSeries(text, warn);
        Assert.Equal(new[] { 12.5, 10, 8.25, 7 }, s.Select(x => x.Value).ToArray());
        Assert.Equal(new DateTime(2026, 11, 3, 1, 15, 0), s[0].Time);
        Assert.Equal(new DateTime(2026, 11, 3, 4, 0, 0), s[3].Time);
        Assert.Contains(warn, w => w.StartsWith("못 읽은 줄 2개"));      // 머리 줄은 안 셈
        // 읽은 기록으로 바로 패턴(1시간 평균 → MNF)
        var r = PatternMaker.Make(s, null, nightUse: 2, nightFrom: 0, nightTo: 5);
        Assert.Equal(7, r.Mnf, 9);
        Assert.Equal(4, r.MnfHour);
        var none = new List<string>();
        Assert.Empty(PatternMaker.ReadSeries("", none));
        Assert.Contains("빈 파일", none);
    }
}
