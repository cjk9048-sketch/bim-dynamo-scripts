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
}
