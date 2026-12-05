using DH.Pipe.Core.Model;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>구경 = 관경 = 관구경 · 관재질 = 관종 = 재질 — 칸 이름을 한 낱말로 알아본다(JACK 1203).</summary>
public class PipeWordsTests
{
    [Fact]
    public void 같은_뜻의_낱말은_하나로_본다()
    {
        foreach (string w in new[] { "구경", "관경", "관구경", " 관 경 ", "관_경" }) Assert.True(PipeWords.IsDia(w), w);
        foreach (string w in new[] { "관재질", "관종", "재질" }) Assert.True(PipeWords.IsMat(w), w);
        Assert.False(PipeWords.IsDia("관재질")); Assert.False(PipeWords.IsMat("구경")); Assert.False(PipeWords.IsDia("연장"));
    }

    [Fact]
    public void 칸_이름들에서_구경_관재질_칸을_찾는다()
    {
        Assert.Equal("관구경", PipeWords.FindDia(new[] { "레이어", "DIA_OLD", "관구경" }));      // 같은 뜻의 낱말이 영문 약어보다 먼저
        Assert.Equal("PIPE_DIA", PipeWords.FindDia(new[] { "ID", "PIPE_DIA", "LEN" }));
        Assert.Equal("관종", PipeWords.FindMat(new[] { "관경", "관종" }));
        Assert.Equal("", PipeWords.FindDia(new[] { "레이어", "비고" }));
        Assert.Equal("MOP_CDE", PipeWords.FindMat(new[] { "MOP_CDE" }));
    }

    [Fact]
    public void 길이_칸은_정확히_같은_이름만()
    {
        // ★[검토 1205 낮음] 관을 나눌 때 원본 속성의 길이 칸을 비율로 나누려고 — «LEN» 이 든 다른 칸(LEN_UNIT 등)은 길이로 안 봄
        foreach (string w in new[] { "연장", "관 연장", "길이", "LENGTH", "Length", "LEN", "PIPE_LEN" }) Assert.True(PipeWords.IsLen(w), w);
        foreach (string w in new[] { "구경", "LEN_UNIT", "LENS", "관재질", "" }) Assert.False(PipeWords.IsLen(w), w);
    }

    [Fact]
    public void 길이_값을_둘로_나누면_합이_원래_값과_정확히_같다()
    {
        // ★[검토 1205 보통 1] 관 자료의 «DBF:» 길이 칸과 캐드 선의 객체 자료(OD) 길이 칸이 같이 쓰는 함수 — 앞 = 비율(소수 셋째) · 뒤 = 나머지
        var rnd = new Random(1205);
        for (int k = 0; k < 2000; k++)
        {
            decimal x = Math.Round((decimal)(rnd.NextDouble() * 5000), rnd.Next(0, 7));
            double frac = rnd.NextDouble();
            var (f, r) = PipeWords.SplitLen(x, frac);
            Assert.Equal(x, f + r);
            Assert.True(Math.Abs(f - x * (decimal)frac) <= 0.0005m, $"{x} {frac} {f}");
            Assert.True(PipeWords.TrySplitLen(x.ToString(System.Globalization.CultureInfo.InvariantCulture), frac, out string fs, out string rs));
            Assert.Equal(x, decimal.Parse(fs, System.Globalization.CultureInfo.InvariantCulture) + decimal.Parse(rs, System.Globalization.CultureInfo.InvariantCulture));
        }
        // 연장 120 m 를 80 자리에서 → 80 + 40(전: 둘 다 120 · 합 240)
        Assert.True(PipeWords.TrySplitLen("120", 80.0 / 120, out string a, out string b));
        Assert.Equal(("80", "40"), (a, b));
        Assert.False(PipeWords.TrySplitLen("약 120", 0.5, out string c, out string d));      // 숫자로 시작하지 않으면 그대로
        Assert.Equal(("약 120", "약 120"), (c, d));
    }

    [Fact]
    public void 단위가_붙은_길이_글은_숫자만_나누고_단위는_그대로_못_나누면_센다()
    {
        // ★[검토 1205 L-a] «120 m» → «80 m» + «40 m»(전: 숫자가 아니라 두 선 모두 «120 m» — 합이 두 배)
        Assert.True(PipeWords.TrySplitLen("120 m", 80.0 / 120, out string a, out string b));
        Assert.Equal(("80 m", "40 m"), (a, b));
        Assert.True(PipeWords.TrySplitLen("120m", 0.25, out a, out b));
        Assert.Equal(("30m", "90m"), (a, b));
        Assert.True(PipeWords.TrySplitLen(" 80.5 M ", 0.5, out a, out b));
        Assert.Equal(("40.25 M", "40.25 M"), (a, b));
        Assert.True(PipeWords.TrySplitLen("100 미터", 0.3, out a, out b));
        Assert.Equal(("30 미터", "70 미터"), (a, b));
        foreach (string bad in new[] { "약 120", "1,200 m", "120 m2", "120~130", "m", "" })
        {
            Assert.False(PipeWords.TrySplitLen(bad, 0.5, out a, out b));
            Assert.Equal((bad, bad), (a, b));
        }
        // 한 줄 — 못 나눈 길이 칸만 센다(빈 칸 · 길이 칸이 아닌 것은 안 셈)
        var names = new[] { "연장", "길이", "LENGTH", "관경", "LEN" };
        var vals = new object[] { "120 m", "약 120", "", "1,200", 50 };
        var (f, r) = PipeWords.SplitLens(names, vals, 0.5, out int unsplit);
        Assert.Equal(1, unsplit);
        Assert.Equal(new object[] { "60 m", "약 120", "", "1,200", 25 }, f);
        Assert.Equal(new object[] { "60 m", "약 120", "", "1,200", 25 }, r);
    }

    [Fact]
    public void 객체_자료_한_줄의_길이_칸만_나누고_꼴은_그대로()
    {
        // OD 한 줄: 정수 · 실수 · 글 길이 칸 + 다른 칸 — 길이 칸만 비율(합 = 원래 값) · 꼴 그대로 · 나머지 칸은 둘 다 그대로
        var names = new[] { "관번호", "연장", "LENGTH", "관 길이", "구경", "LEN_UNIT" };
        var vals = new object[] { "A-7", 120, 120.0, "120.5", 150, 7 };
        var (front, rear) = PipeWords.SplitLens(names, vals, 80.0 / 120);
        Assert.Equal(new object[] { "A-7", 80, 80.0, "80.333", 150, 7 }, front);
        Assert.Equal(new object[] { "A-7", 40, 40.0, "40.167", 150, 7 }, rear);
        Assert.Equal(120, (int)front[1] + (int)rear[1]);
        Assert.Equal(120.0, (double)front[2] + (double)rear[2], 9);
        Assert.Equal(120.5m, decimal.Parse((string)front[3], System.Globalization.CultureInfo.InvariantCulture) + decimal.Parse((string)rear[3], System.Globalization.CultureInfo.InvariantCulture));
        // 여러 번 자르기(끝 쪽부터 — 앞 몫을 다시 나눔)도 합 = 원래 값
        object[] cur = { 200.0 };
        double sum = 0;
        foreach (double fr in new[] { 0.9, 0.5, 0.37 })
        {
            var (f2, r2) = PipeWords.SplitLens(new[] { "연장" }, cur, fr);
            sum += (double)r2[0]; cur = f2;
        }
        Assert.Equal(200.0, sum + (double)cur[0], 9);
    }
}
