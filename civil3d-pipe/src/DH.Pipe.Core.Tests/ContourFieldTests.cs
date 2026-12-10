using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class ContourFieldTests
{
    /// <summary>높이 = x / 10 인 비탈 — 50 m 마다 세로 등고선(5 m 간격).</summary>
    private static ContourField Slope(double x0 = 0, double x1 = 800)
    {
        var f = new ContourField();
        var lines = new List<(double, P2[])>();
        for (double x = x0; x <= x1; x += 50) lines.Add((x / 10, new[] { new P2(x, -400), new P2(x, 0), new P2(x, 800) }));
        f.Add(new[] { (0, 0), (1, 0), (0, 1), (1, 1), (0, -1), (1, -1) }, lines);
        return f;
    }

    [Fact]
    public void 등고선_사이는_거리_비례()
    {
        var f = Slope();
        Assert.Equal(10.0, f.At(new P2(100, 100))!.Value, 6);          // 등고선 위
        Assert.Equal(11.2, f.At(new P2(112, 100))!.Value, 6);          // 100(10 m) 과 150(15 m) 사이
        Assert.Equal(37.9, f.At(new P2(379, 333))!.Value, 6);
    }

    [Fact]
    public void 맨_바깥은_가까운_등고선_높이()
    {
        var f = Slope(100, 400);
        Assert.Equal(10.0, f.At(new P2(60, 100))!.Value, 6);           // 반대쪽에 등고선이 없다
        Assert.Null(f.At(new P2(-300, 100)));                          // 둘레(300 m) 안에 등고선이 없다
    }

    [Fact]
    public void 받은_칸과_모자란_칸()
    {
        var f = Slope();
        Assert.True(f.Covers(new P2(400, 400)));
        Assert.False(f.Covers(new P2(790, 790)));                      // 둘레가 안 받은 칸에 걸친다
        var need = ContourField.CellsFor(new P2(790, 790)).Where(c => !f.HasCell(c)).ToList();
        Assert.Equal(3, need.Count);
        var boxes = ContourField.Boxes(new[] { (0, 0), (1, 0), (2, 0), (5, 0), (0, 1) });
        Assert.Equal(3, boxes.Count);                                  // 가로로 이어 붙임: (0~2) · (5) · 윗줄 (0)
        Assert.Contains((0.0, 0.0, 1200.0, 400.0), boxes);
        // JACK 1208 군 · 시 단위: 줄 차례로 늘어놓고 묶음으로 — 빠지거나 겹치는 칸 없음
        var many = Enumerable.Range(0, 25).SelectMany(a => Enumerable.Range(0, 30).Select(b => (a, b))).ToList();
        var bs = ContourField.Batches(many, 300);
        Assert.Equal(3, bs.Count);
        Assert.Equal(new[] { 300, 300, 150 }, bs.Select(q => q.Count).ToArray());
        Assert.Equal(many.Count, bs.SelectMany(q => q).Distinct().Count());
        Assert.All(bs[0], c => Assert.True(c.Item2 < 12));               // 첫 묶음 = 아래 12줄
    }

    [Fact]
    public void 묶었다_풀어도_같은_값()
    {
        var f = Slope();
        var g = ContourField.Unpack(f.Pack());
        Assert.Equal(f.LineCount, g.LineCount);
        Assert.Equal(f.CellCount, g.CellCount);
        foreach (var q in new[] { new P2(112, 100), new P2(379, 333), new P2(5, 700) })
            Assert.Equal(f.At(q)!.Value, g.At(q)!.Value, 3);
        Assert.Equal(0, ContourField.Unpack(Array.Empty<byte>()).LineCount);
    }
    // ★[JACK 1210 «해외 DEM 참고하지 않고 최대한 API 등고선 표고를 참고 · 누락 없이»] 둘레 300 m 안에 등고선이 없는 평지 — 가장 가까운 등고선의 높이와 거리
    [Fact]
    public void 평지에서는_가장_가까운_등고선의_높이를_준다()
    {
        var f = new ContourField();
        f.Add(new[] { (0, 0) }, new[] { (35.0, new[] { new P2(0, 0), new P2(1000, 0) }), (40.0, new[] { new P2(0, 2500), new P2(1000, 2500) }) });
        Assert.Null(f.At(new P2(500, 900)));                       // 300 m 안에 선 없음
        var n = f.Nearest(new P2(500, 900), 3000);
        Assert.NotNull(n);
        Assert.Equal(35.0, n!.Value.Z, 6); Assert.Equal(900, n.Value.D, 6);
        Assert.Equal(40.0, f.Nearest(new P2(500, 2000), 3000)!.Value.Z, 6);
        Assert.Null(f.Nearest(new P2(500, 900), 500));             // 한도 밖
    }
}
