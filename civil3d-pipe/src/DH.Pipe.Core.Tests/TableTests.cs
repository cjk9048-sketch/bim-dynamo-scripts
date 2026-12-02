using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Tests;

/// <summary>횡단 폭 매개변수 · 사용자가 잡는 토적표 — JACK 1201.</summary>
public class TableTests
{
    private static SectionInput In(double viewL = 10, double viewR = 10)
    {
        var s = new SectionInput { Ground = Pl.Const(-12, 12, 10), Method = new MethodSpan { Kind = MethodKind.Open }, Std = new Standards { XsecViewLeft = viewL, XsecViewRight = viewR } };
        s.Pipes.Add(new SectionPipe { Od = 0.3, Wall = 0, Invert = 8.0, Dx = 0, Dn = 300 });
        return s;
    }

    private static (double X0, double X1) GroundSpan(SectionResult r)
    {
        var cell = SectionDrawing.Cell(r, new List<string>(), 5, 100, table: false);
        var g = cell.Draw.Items.First(it => it.Layer == Lay.Ground && it.Pts.Count >= 2);
        return (g.Pts.Min(p => p.X), g.Pts.Max(p => p.X));
    }

    [Fact]
    public void 횡단_폭은_매개변수대로_터파기_밖까지_그린다()
    {
        var wide = SectionBuilder.Build(In(8, 9));
        var (a, b) = GroundSpan(wide);
        Assert.Equal(17, b - a, 6);
        // 0 = 터파기 둘레만(윗폭 5.98 + 양쪽 여유 1.2)
        var near = SectionBuilder.Build(In(0, 0));
        var (c, d) = GroundSpan(near);
        Assert.Equal(5.98 + 2.4, d - c, 2);
        // 폭이 지반 자료보다 넓으면 있는 데까지만
        var over = SectionBuilder.Build(In(30, 30));
        var (e, f) = GroundSpan(over);
        Assert.Equal(24, f - e, 6);
        // 수량은 폭과 무관
        Assert.Equal(near.ExcTotal, wide.ExcTotal, 9);
    }

    [Fact]
    public void 멀리_있는_현황도_폭_안이면_그린다()
    {
        var s = In(10, 10);
        s.Features.Add(new SectionFeature { Kind = FeatureKind.Fence, X = 8.0 });       // 터파기 끝(2.99)에서 5 m
        var r = SectionBuilder.Build(s);
        var cell = SectionDrawing.Cell(r, new List<string>(), 5, 100, table: false);
        Assert.Contains(cell.Draw.Items, it => it.Layer == Lay.Exist && it.Kind == DrawKind.Text && it.Text == "담장");
        Assert.Equal(0, r.L(Q.Aux(FeatureKind.Fence)));
        var s0 = In(0, 0);
        s0.Features.Add(new SectionFeature { Kind = FeatureKind.Fence, X = 8.0 });
        var cell0 = SectionDrawing.Cell(SectionBuilder.Build(s0), new List<string>(), 5, 100, table: false);
        Assert.DoesNotContain(cell0.Draw.Items, it => it.Layer == Lay.Exist);
    }

    [Fact]
    public void 잡은_토적표_모양대로_그린다()
    {
        var r = SectionBuilder.Build(In());
        var t = new TableDef { ColW = new List<double> { 30, 15, 12 }, RowH = 6 };
        t.Rows.Add(new() { new() { Text = "구분" }, new() { Text = "값" }, new() { Text = "단위" } });
        t.Rows.Add(new() { new() { Text = "흙 파기" }, new() { Key = TableItems.SumExc }, new() { Text = "㎡" } });
        t.Rows.Add(new() { new() { Text = "측점" }, new() { Key = TableItems.Sta } });       // 칸이 모자란 줄은 빈칸으로 채운다
        var d = new DrawList();
        SectionDrawing.Table(d, t, r, 0, 0, 0.1);
        var (x0, y0, x1, y1) = d.Bounds();
        Assert.Equal(5.7, x1 - x0, 6);                                                  // (30 + 15 + 12) mm × 0.1
        Assert.Equal(1.8, y1 - y0, 6);                                                  // 3줄 × 6 mm × 0.1
        var texts = d.Items.Where(it => it.Kind == DrawKind.Text).Select(it => it.Text).ToList();
        Assert.Contains("흙 파기", texts);
        Assert.Contains(r.ExcTotal.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), texts);
        Assert.Equal(7, texts.Count);                                                   // 빈 값(측점 이름 없음)은 글을 안 만든다
        // 저장 · 되읽기
        var route = new RouteData { XsecTable = t };
        var back = PipeJson.Load<RouteData>(PipeJson.Save(route))!.XsecTable!;
        Assert.Equal(3, back.Rows.Count);
        Assert.Equal(TableItems.SumExc, back.Rows[1][1].Key);
        Assert.Equal(6, back.RowH);
    }

    [Fact]
    public void 항목_목록은_합집합이고_합계는_낱개의_합이다()
    {
        var items = TableItems.All(5);
        Assert.True(items.Count >= 100);
        Assert.Equal(items.Count, items.Select(i => i.Key).Distinct().Count());
        Assert.All(items, i => Assert.False(string.IsNullOrWhiteSpace(i.Name)));
        var r = SectionBuilder.Build(In());
        double parts = 0;
        for (int k = 0; k < Q.RockCount; k++) parts += TableItems.Number(r, TableItems.SumRock + Q.RockCode[k]);
        Assert.Equal(r.ExcTotal, parts, 9);
        Assert.Equal(r.ExcTotal, TableItems.Number(r, TableItems.SumDry) + TableItems.Number(r, TableItems.SumWet), 9);
        Assert.Equal(r.ExcTotal, TableItems.Number(r, TableItems.SumLe) + TableItems.Number(r, TableItems.SumGt), 9);
        Assert.Equal(r.ExcTotal - r.A(Q.Upper), TableItems.Number(r, TableItems.Surplus), 9);
        // 지층 × 육상/수중 · 깊이 × 육상/수중 · 지층 × 깊이 합도 전체와 같다
        double rw = 0, dw = 0, rd = 0;
        for (int k = 0; k < Q.RockCount; k++) foreach (bool w in new[] { false, true }) rw += TableItems.Number(r, TableItems.Rw(k, w));
        foreach (bool dp in new[] { false, true }) foreach (bool w in new[] { false, true }) dw += TableItems.Number(r, TableItems.Dw(dp, w));
        for (int k = 0; k < Q.RockCount; k++) foreach (bool dp in new[] { false, true }) rd += TableItems.Number(r, TableItems.Rd(k, dp));
        Assert.Equal(r.ExcTotal, rw, 9);
        Assert.Equal(r.ExcTotal, dw, 9);
        Assert.Equal(r.ExcTotal, rd, 9);
        Assert.Equal(r.ExcTotal, TableItems.Number(r, TableItems.SumRock + "SOIL") + TableItems.Number(r, TableItems.SumRockAll), 9);
        Assert.Equal(10.0, TableItems.Number(r, TableItems.GhL), 6);
        Assert.Equal(8.3, TableItems.Number(r, TableItems.Crown), 6);
        Assert.Equal("비포장 구간", TableItems.Value(r, TableItems.Surface));
        Assert.Equal("1", TableItems.Value(r, TableItems.Tape));
        // 양식마다 모든 열쇠가 항목 목록에 있다(빠지는 줄 없음)
        for (int pi = 0; pi < TableDef.Presets.Length; pi++)
        {
            var pt = TableDef.Preset(pi, 5);
            Assert.Equal(TableDef.Presets[pi].Keys.Length, pt.Rows.Count);
            Assert.Equal(3, pt.Cols);
        }
        Assert.Equal("모래부설", TableDef.Auto(new[] { Q.Bed }, 5).Rows[1][0].Text);
        // 저절로 만든 표 = «측 점» + 항목마다 한 줄
        var auto = TableDef.Auto(new[] { Q.Bed, Q.Curb }, 5);
        Assert.Equal(3, auto.Rows.Count);
        Assert.Equal("연석", auto.Rows[2][0].Text);
    }

    [Fact]
    public void 수식은_항목_이름으로_셈한다()
    {
        var r = SectionBuilder.Build(In());
        var look = TableItems.Lookup(r, 5);
        Assert.Equal(r.ExcTotal + r.A(Q.Bed), TableFormula.Eval("[터파기] + [모래부설]", look, out string e1), 9);
        Assert.Equal("", e1);
        Assert.Equal(Math.Round(r.ExcTotal * 2 / 3, 1), TableFormula.Eval("round(([터파기] × 2) ÷ 3, 1)", look, out _), 9);
        Assert.Equal(7, TableFormula.Eval("if([터파기] > 0, max(3, 7), min(3, 7))", look, out _), 9);
        Assert.Equal(-2.5, TableFormula.Eval("-(1 + 1.5)", look, out _), 9);
        Assert.True(double.IsNaN(TableFormula.Eval("[없는 값] + 1", look, out string e2)));
        Assert.Contains("없는 값", e2);
        Assert.True(double.IsNaN(TableFormula.Eval("(1 + 2", look, out string e3)) && e3.Length > 0);
        Assert.Equal(new[] { "터파기", "모래부설" }, TableFormula.Names("[터파기] + [모래부설]"));
    }

    [Fact]
    public void 묶은_칸은_한_칸으로_그리고_안쪽_줄을_안_그린다()
    {
        var r = SectionBuilder.Build(In());
        var t = new TableDef { ColW = new List<double> { 10, 10, 20 }, RowH = 5 };
        t.Rows.Add(new() { new() { Text = "터파기\n(육상)", RowSpan = 2 }, new() { Text = "토사" }, new() { Key = TableItems.SumExc, Unit = "㎡", Digits = 2, Zero = "0.00" } });
        t.Rows.Add(new() { new() { Text = "가려지는 글" }, new() { Text = "합", ColSpan = 2 }, new() { Text = "가려지는 글 2" } });
        var d = new DrawList();
        SectionDrawing.Table(d, t, r, 0, 0, 0.1);
        var texts = d.Items.Where(it => it.Kind == DrawKind.Text).Select(it => it.Text).ToList();
        Assert.Contains("터파기", texts);
        Assert.Contains("(육상)", texts);                                               // 줄바꿈 = 두 줄
        Assert.DoesNotContain("가려지는 글", texts);
        Assert.DoesNotContain("가려지는 글 2", texts);
        Assert.Contains(r.ExcTotal.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ㎡", texts);
        // 안쪽 줄: 가로 1줄은 묶은 칸(1열)을 건너 1 ~ 4 에만 · 세로 2열 경계는 첫 줄에만
        var lines = d.Items.Where(it => it.Kind == DrawKind.Line && it.Layer == Lay.TableLine).ToList();
        Assert.Contains(lines, l => Math.Abs(l.Pts[0].Y + 0.5) < 1e-9 && Math.Abs(l.Pts[1].Y + 0.5) < 1e-9 && Math.Abs(Math.Min(l.Pts[0].X, l.Pts[1].X) - 1.0) < 1e-9 && Math.Abs(Math.Max(l.Pts[0].X, l.Pts[1].X) - 4.0) < 1e-9);
        Assert.Contains(lines, l => Math.Abs(l.Pts[0].X - 2.0) < 1e-9 && Math.Abs(l.Pts[1].X - 2.0) < 1e-9 && Math.Abs(Math.Abs(l.Pts[0].Y - l.Pts[1].Y) - 0.5) < 1e-9);
    }

    [Fact]
    public void 기본_양식은_모두_그려지고_지층이_없으면_지층_칸을_알린다()
    {
        var r = SectionBuilder.Build(In());
        var keys = SectionDrawing.TableKeys(new[] { r });
        var miss = TableItems.Missing(new[] { r });
        var all = TableDef.Builtins(keys, 5);
        Assert.True(all.Count >= 10, "기본 양식 " + all.Count);
        foreach (var (name, _, make) in all)
        {
            var t = make();
            var d = new DrawList();
            SectionDrawing.Table(d, t, r, 0, 0, 0.1);
            Assert.True(d.Items.Count > 4, name);
            Assert.DoesNotContain(d.Items, it => it.Kind == DrawKind.Text && it.Text.StartsWith("#"));       // 틀린 수식 없음
        }
        // 지층 · 지하수위가 없는 단면: 풍화암 · 수중 칸은 «뽑을 수 없음»
        Assert.NotNull(miss(TableItems.Rw(1, false)));
        Assert.NotNull(miss(TableItems.Rw(0, true)));
        Assert.Null(miss(TableItems.SumExc));
        var sample = TableDef.Sample(keys, 5);
        Assert.Contains(sample.Rows.SelectMany(q => q), c => TableItems.MissingOf(c, miss, 5) != null);
    }
}
