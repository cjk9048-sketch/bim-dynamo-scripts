using DH.Pipe.Core.Profile;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class LabelStackTests
{
    /// <summary>JACK 1207 — 측점 글은 지시선 왼쪽 · 겹치면 왼쪽으로 차례로 밀림 · 생략 없음.</summary>
    [Fact]
    public void 측점글_겹치면_왼쪽으로_차례로_밀린다()
    {
        // 지시선 넷: 100 · 101 · 102(1 mm 간격 — 글이 겹침) · 150(멀리)
        var stems = new[] { 100.0, 101, 102, 150 }.Select(x => new LabelStack.Stem(x, 20, 1, 11, false)).ToList();
        var lay = LabelStack.Layout(stems);
        Assert.All(lay, p => Assert.False(p.SkipSta));
        Assert.Equal(150 - LabelStack.StaOff, lay[3].TextX, 6);
        Assert.Equal(102 - LabelStack.StaOff, lay[2].TextX, 6);                      // 무리의 오른쪽 끝 = 제자리
        Assert.Equal(lay[2].TextX - LabelStack.StaPitch, lay[1].TextX, 6);          // 그 왼쪽 = 밀림
        Assert.Equal(lay[1].TextX - LabelStack.StaPitch, lay[0].TextX, 6);          // 또 밀림
    }

    [Fact]
    public void 측점글_높이가_안_걸치면_안_민다()
    {
        // 가로로는 가깝지만 지반 높이가 크게 달라 세로 글이 서로 안 걸침
        var stems = new List<LabelStack.Stem> { new(100, 20, 1, 11, false), new(101, 80, 1, 11, false) };
        var lay = LabelStack.Layout(stems);
        Assert.Equal(100 - LabelStack.StaOff, lay[0].TextX, 6);
        Assert.Equal(101 - LabelStack.StaOff, lay[1].TextX, 6);
    }
}
