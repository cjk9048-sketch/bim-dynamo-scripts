using System;
using System.Collections.Generic;
using System.Linq;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>[JACK 1214] 이미 있는 관과 겹치는 관 걸러내기 — 나뉜 자리가 달라도 자리로 견준다.</summary>
public class PipeOverlapTests
{
    private static RawPipe P(double dia, params (double X, double Y)[] pts) => new() { DiaMm = dia, Pts = pts.Select(q => new P2(q.X, q.Y)).ToList() };
    private static double Len(IReadOnlyList<P2> l) { double s = 0; for (int k = 0; k + 1 < l.Count; k++) s += RawPipe.DistPublic(l[k], l[k + 1]); return s; }

    [Fact]
    public void 나뉜_자리가_달라도_같은_자리의_관은_건너뛴다()
    {
        var have = new List<RawPipe> { P(100, (0, 0), (60, 0), (100, 30)) };
        var inc = new List<RawPipe> { P(100, (0, 0), (40, 0)), P(100, (40, 0), (60, 0), (80, 15)), P(100, (100, 30), (80, 15)) };
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(3, r.Skipped); Assert.Equal(0, r.Trimmed); Assert.Equal(0, r.AttrDiff);
        Assert.All(r.Parts, p => Assert.Empty(p));
        // 거꾸로 — 기존이 더 잘게 나뉘어 있어도
        var r2 = PipeOverlap.Filter(inc, have, 0.05);
        Assert.Equal(1, r2.Skipped);
    }

    [Fact]
    public void 일부만_겹치면_겹친_부분만_잘라_내고_끝은_기존_관_위에_붙는다()
    {
        var have = new List<RawPipe> { P(100, (0, 0), (100, 0)) };
        var inc = new List<RawPipe> { P(100, (40, 0), (100, 0), (100, 40)) };      // 60 m 겹치고 40 m 새로 뻗음
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(0, r.Skipped); Assert.Equal(1, r.Trimmed);
        var part = Assert.Single(r.Parts[0]);
        Assert.InRange(Len(part), 39.8, 40.2);
        Assert.InRange(part[0].X, 99.9, 100.1); Assert.InRange(Math.Abs(part[0].Y), 0, 0.06);
        Assert.Equal(new P2(100, 40), part[^1]);
        Assert.InRange(r.CutLen, 59.8, 60.2);
    }

    [Fact]
    public void 가운데만_겹치면_양쪽_조각이_남는다()
    {
        var have = new List<RawPipe> { P(100, (40, 0), (60, 0)) };
        var inc = new List<RawPipe> { P(100, (0, 0), (100, 0)) };
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(1, r.Trimmed);
        Assert.Equal(2, r.Parts[0].Count);
        Assert.InRange(Len(r.Parts[0][0]), 39.8, 40.2); Assert.InRange(Len(r.Parts[0][1]), 39.8, 40.2);
    }

    [Fact]
    public void 건너가거나_끝만_닿는_관은_그대로_둔다()
    {
        var have = new List<RawPipe> { P(100, (0, 0), (100, 0)) };
        var inc = new List<RawPipe> { P(100, (50, -30), (50, 30)), P(100, (100, 0), (100, 50)), P(100, (30, 0), (30, 20)), P(100, (0, 5), (100, 5)), P(100, (20, -10), (40, 10)) };
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(0, r.Skipped); Assert.Equal(0, r.Trimmed);
        for (int k = 0; k < inc.Count; k++) Assert.Same(inc[k].Pts, Assert.Single(r.Parts[k]));
    }

    /// <summary>[독립 검토 1214] 일부가 잘리는 관 — 건너가는 자리 · 비스듬히 닿는 끝에 군더더기 꼭짓점이 안 생긴다.</summary>
    [Fact]
    public void 잘리는_관이_다른_관을_건너도_그_자리는_그대로다()
    {
        var have = new List<RawPipe> { P(100, (0, 0), (40, 0)), P(100, (60, -20), (60, 20)), P(100, (80, -20), (80, 20)) };
        var inc = new List<RawPipe> { P(100, (0, 0), (70, 0), (80, 10)) };      // 앞 40 m 겹침 · x = 60 을 건넘 · 끝은 x = 80 관에 비스듬히 닿음
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(1, r.Trimmed);
        var part = Assert.Single(r.Parts[0]);
        Assert.Equal(3, part.Count);
        Assert.InRange(part[0].X, 39.9, 40.1);
        Assert.Equal(new P2(70, 0), part[1]); Assert.Equal(new P2(80, 10), part[2]);
    }

    [Fact]
    public void 기존_관_사이의_벌어진_자리만_남기지_않고_예각으로_갈라지는_관은_그대로다()
    {
        // 기존 관 둘이 0.6 m 벌어짐 — 새 관이 이어 지나가면 그 틈(0.6 m)만 남는다(양 끝이 기존 관 끝에 붙음)
        var have = new List<RawPipe> { P(100, (0, 0), (10, 0)), P(100, (10.6, 0), (20, 0)) };
        var r = PipeOverlap.Filter(have, new List<RawPipe> { P(100, (0, 0), (20, 0)) }, 0.05);
        var gap = Assert.Single(r.Parts[0]);
        Assert.InRange(Len(gap), 0.55, 0.75);
        // 같은 절점에서 20° 로 갈라지는 관 · T 자로 붙는 관 — 손대지 않음
        var inc = new List<RawPipe> { P(100, (0, 0), (30, 10.92)), P(100, (5, 0), (5, 30)) };
        var r2 = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(0, r2.Skipped + r2.Trimmed);
    }

    [Fact]
    public void 꼭짓점이_다른_같은_곡선은_통째로_건너뛰고_엉터리_꼭짓점에도_멈추지_않는다()
    {
        // 반지름 50 m 곡선 — 기존은 5 m 간격 · 새 관은 어긋난 자리에서 5 m 간격(현 사이가 6 cm 쯤 벌어짐)
        List<(double, double)> Arc(double off) => Enumerable.Range(0, 16).Select(i => (50 * Math.Cos((i * 5 + off) / 50), 50 * Math.Sin((i * 5 + off) / 50))).ToList();
        var have = new List<RawPipe> { P(100, Arc(0).ToArray()), P(100, (0, 0), (2e5, 4.5e5)), P(100, (1e9, 0), (double.NaN, 5)) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = PipeOverlap.Filter(have, new List<RawPipe> { P(100, Arc(2.5).Take(15).ToArray()) }, 0.05);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
        Assert.Equal(1, r.Skipped + r.Trimmed);
        Assert.True(r.Parts[0].Sum(Len) < 3.5, $"남은 길이 {r.Parts[0].Sum(Len):0.00}");      // 끝의 2.5 m 어긋난 꼬리만
    }

    [Fact]
    public void 건너뛴_관의_관경이_다르면_센다()
    {
        var have = new List<RawPipe> { P(100, (0, 0), (100, 0)) };
        var inc = new List<RawPipe> { P(150, (0, 0), (50, 0)), P(100, (50, 0), (100, 0)), P(0, (10, 0), (20, 0)) };
        var r = PipeOverlap.Filter(have, inc, 0.05);
        Assert.Equal(3, r.Skipped); Assert.Equal(1, r.AttrDiff);
    }

    [Fact]
    public void 기존_관이_없으면_그대로이고_많아도_빨리_끝난다()
    {
        var inc = new List<RawPipe> { P(100, (0, 0), (10, 0)) };
        Assert.Same(inc[0].Pts, Assert.Single(PipeOverlap.Filter(new List<RawPipe>(), inc, 0.05).Parts[0]));
        var have = new List<RawPipe>(); var more = new List<RawPipe>();
        for (int i = 0; i < 20000; i++) { double x = i % 200 * 50, y = i / 200 * 50; have.Add(P(100, (x, y), (x + 50, y))); more.Add(P(100, (x + 10, y), (x + 35, y))); more.Add(P(100, (x + 25, y), (x + 25, y + 50))); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = PipeOverlap.Filter(have, more, 0.05);
        Assert.Equal(20000, r.Skipped); Assert.Equal(0, r.Trimmed);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
    }
}
