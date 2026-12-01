using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Tests;

/// <summary>현황 시설(연석 · 측구 · 석축 · 옹벽 · 담장)이 단면에 서는 꼴과 걸림 · 근접 · 존치 판정 — JACK 1201.</summary>
public class FeatureTests
{
    // 지반 10 · 관 외경 0.3 · 관저고 8.0 · Open Cut → 윗폭 5.98(−2.99 ~ +2.99)
    private static SectionInput In(MethodKind kind = MethodKind.Open, Pl? ground = null)
    {
        var s = new SectionInput { Ground = ground ?? Pl.Const(-12, 12, 10), Method = new MethodSpan { Kind = kind }, Std = new Standards() };
        s.Pipes.Add(new SectionPipe { Od = 0.3, Wall = 0, Invert = 8.0, Dx = 0, Dn = 300 });
        return s;
    }

    [Fact]
    public void 걸림_근접_존치를_가린다()
    {
        var s = In();
        s.Features.Add(new SectionFeature { Kind = FeatureKind.GutterL, X = 1.0 });      // 터파기 안
        s.Features.Add(new SectionFeature { Kind = FeatureKind.Fence, X = 3.3 });        // 끝(2.99)에서 0.16
        s.Features.Add(new SectionFeature { Kind = FeatureKind.GutterU, X = -6.0 });     // 멀리
        var r = SectionBuilder.Build(s);
        Assert.True(r.Ok);
        Assert.Equal(3, r.Features.Count);
        Assert.Equal(FeatureState.Hit, r.Features.Single(f => f.Kind == FeatureKind.GutterL).State);
        var fence = r.Features.Single(f => f.Kind == FeatureKind.Fence);
        Assert.Equal(FeatureState.Near, fence.State);
        Assert.Equal(0.16, fence.Dist, 2);
        Assert.Equal(FeatureState.Keep, r.Features.Single(f => f.Kind == FeatureKind.GutterU).State);
        Assert.Equal(1, r.L(Q.Aux(FeatureKind.GutterL)));
        Assert.Equal(0, r.L(Q.Aux(FeatureKind.Fence)));
        Assert.Contains(r.Messages, m => m.Contains("담장 근접"));
        Assert.DoesNotContain(r.Messages, m => m.Contains("측구"));           // 걸린 측구는 철거 · 재설치 — 알림 없이 수량으로
    }

    [Fact]
    public void 흙막이로_폭을_줄이면_걸리던_것이_안_걸린다()
    {
        var open = In();
        open.Features.Add(new SectionFeature { Kind = FeatureKind.GutterU, X = 2.0 });
        Assert.Equal(1, SectionBuilder.Build(open).L(Q.Aux(FeatureKind.GutterU)));
        var shore = In(MethodKind.ShoreSk);                                   // 폭 1.5(−0.75 ~ +0.75)
        shore.Features.Add(new SectionFeature { Kind = FeatureKind.GutterU, X = 2.0 });
        var r = SectionBuilder.Build(shore);
        Assert.Equal(0, r.L(Q.Aux(FeatureKind.GutterU)));
        Assert.Equal(FeatureState.Keep, r.Features[0].State);                 // 끝에서 1.0 m
    }

    [Fact]
    public void 석축_높이는_지반_높이_차에서_잰다()
    {
        // x = 4 에서 지반이 10 → 11.5 로 뛴다(석축)
        var g = Pl.From(new[] { (-12.0, 10.0), (3.9, 10.0), (4.1, 11.5), (12.0, 11.5) });
        var s = In(ground: g);
        s.Features.Add(new SectionFeature { Kind = FeatureKind.StoneWall, X = 4.0 });
        var r = SectionBuilder.Build(s);
        var w = r.Features.Single();
        Assert.Equal(1.5, w.Height, 6);
        Assert.Equal(11.5, w.Poly.Max(p => p.Y), 6);                          // 꼭대기 = 높은 쪽 지반
        Assert.True(w.Poly.Max(p => p.X) > 4.0 && w.Poly.Min(p => p.X) >= 4.0 - 1e-9);   // 높은 쪽(오른쪽)으로 기운다
        Assert.Equal(FeatureState.Keep, w.State);                             // 터파기 끝 2.99 에서 1.01
        // 높이를 넣으면 그 값
        s.Features[0].H = 2.0;
        Assert.Equal(2.0, SectionBuilder.Build(s).Features.Single().Height, 6);
    }

    [Fact]
    public void 석축이_걸리면_처리를_정하지_않고_알린다()
    {
        var s = In();
        s.Features.Add(new SectionFeature { Kind = FeatureKind.StoneWall, X = 2.0, H = 1.0 });
        var r = SectionBuilder.Build(s);
        Assert.Equal(1, r.L(Q.Aux(FeatureKind.StoneWall)));
        Assert.Contains(r.Messages, m => m.Contains("석축 걸림"));
        Assert.Contains("처리 확인", r.Features.Single().Label);
    }

    [Fact]
    public void 현황은_토공을_바꾸지_않는다_그림에는_나온다()
    {
        var a = SectionBuilder.Build(In());
        var s = In();
        s.Features.Add(new SectionFeature { Kind = FeatureKind.Curb, X = 1.2 });
        s.Features.Add(new SectionFeature { Kind = FeatureKind.RetainWall, X = 3.2, H = 1.5 });
        s.Curbs.Add(1.2);
        var r = SectionBuilder.Build(s);
        Assert.Equal(a.ExcTotal, r.ExcTotal, 9);
        Assert.Equal(a.BackfillTotal, r.BackfillTotal, 9);
        Assert.Equal(1, r.L(Q.Curb));                                         // 연석 수량은 옛 열쇠 그대로(두 번 세지 않는다)
        var keys = SectionDrawing.TableKeys(new[] { r });
        Assert.Contains(Q.Curb, keys);
        var cell = SectionDrawing.Cell(r, keys, 5, 100);
        Assert.Contains(cell.Draw.Items, it => it.Layer == Lay.ExistHit && it.Kind == DrawKind.Text && it.Text.Contains("연석 철거 및 재설치"));
        Assert.Contains(cell.Draw.Items, it => it.Layer == Lay.ExistNear && it.Kind == DrawKind.Text && it.Text.Contains("옹벽 존치(근접"));
        Assert.Equal("옹벽", Q.NameOf(Q.Aux(FeatureKind.RetainWall)));
        Assert.True(Q.IsLen(Q.Aux(FeatureKind.Fence)));
        // 눈으로 볼 때: DH_PIPE_DUMP 에 폴더를 주면 그림 조각을 적어 둔다
        if (Environment.GetEnvironmentVariable("DH_PIPE_DUMP") is { Length: > 0 } dir)
        {
            var big = In();
            big.Zones.Add(new ZoneSpan { X0 = -12, X1 = 1.2, Kind = SurfaceKind.Asphalt });
            big.Zones.Add(new ZoneSpan { X0 = 1.4, X1 = 3.6, Kind = SurfaceKind.Block });
            big.Ground = Pl.From(new[] { (-12.0, 10.0), (1.19, 10.0), (1.21, 10.15), (3.6, 10.15), (3.75, 11.4), (12.0, 11.5) });
            big.Features.Add(new SectionFeature { Kind = FeatureKind.Curb, X = 1.3 });
            big.Features.Add(new SectionFeature { Kind = FeatureKind.StoneWall, X = 3.6 });
            big.Features.Add(new SectionFeature { Kind = FeatureKind.GutterU, X = -3.6 });
            big.Features.Add(new SectionFeature { Kind = FeatureKind.Fence, X = -5.0 });
            big.Curbs.Add(1.3);
            var rb = SectionBuilder.Build(big);
            var cb = SectionDrawing.Cell(rb, SectionDrawing.TableKeys(new[] { rb }), 5, 100);
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var it in cb.Draw.Items)
                sb.AppendLine(string.Join("\t", it.Kind, it.Layer, it.Closed ? 1 : 0, it.R.ToString(inv), it.H.ToString(inv), it.Align, it.Text.Replace("\t", " "),
                    string.Join(";", it.Pts.Select(p => p.X.ToString(inv) + "," + p.Y.ToString(inv)))));
            File.WriteAllText(Path.Combine(dir, "cell.tsv"), sb.ToString());
        }
    }
}
