using DH.Pipe.Core.Export;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>★[JACK 1209 남은 일 ①] 불러온 뒤 원본 SHP 의 줄 수 · 차례가 바뀌어도 관이 제 줄을 읽는가(ShpRows).</summary>
public class ShpRowsTests
{
    static ShapeRec Rec(string id, string dia, double x)
    {
        var r = new ShapeRec { Attr = new[] { id, dia, "DIP" } };
        r.Parts.Add(new() { (x, 0, 0), (x + 10, 5, 0) });
        return r;
    }
    static ShapeFile File(params ShapeRec[] recs) { var f = new ShapeFile(); f.Records.AddRange(recs); return f; }
    static ShapeFile Base(int n) => File(Enumerable.Range(1, n).Select(i => Rec("P" + i, "100", i * 100)).ToArray());
    static ShpRows.Match Align(ShapeFile before, ShapeFile after) => ShpRows.Align(ShpRows.Parse(ShpRows.Sigs(before))!.Value, after);

    [Fact]
    public void 그대로면_같음()
    {
        var m = Align(Base(5), Base(5));
        Assert.True(m.Same);
        Assert.Equal("", m.Note());
        Assert.Equal(3, m.Now(3));
    }

    [Fact]
    public void 가운데_줄을_지우면_뒤_줄이_당겨진다()
    {
        var b = Base(5);
        var a = File(b.Records[0], b.Records[1], b.Records[3], b.Records[4]);
        var m = Align(b, a);
        Assert.False(m.Same);
        Assert.Equal(new[] { 1, 2, 0, 3, 4 }, m.NewOf);
        Assert.Equal(1, m.Gone);
        Assert.Equal(2, m.Moved);
        Assert.Contains("줄 수 5 → 4", m.Note());
    }

    [Fact]
    public void 차례를_뒤집어도_제_줄()
    {
        var b = Base(4);
        var a = File(b.Records.AsEnumerable().Reverse().ToArray());
        var m = Align(b, a);
        Assert.Equal(new[] { 4, 3, 2, 1 }, m.NewOf);
        Assert.Equal(0, m.Gone);
        Assert.Equal(4, m.Moved);
    }

    [Fact]
    public void 앞에_줄을_넣으면_새_줄로()
    {
        var b = Base(3);
        var a = File(new[] { Rec("NEW", "200", 9999) }.Concat(b.Records).ToArray());
        var m = Align(b, a);
        Assert.Equal(new[] { 2, 3, 4 }, m.NewOf);
        Assert.Equal(1, m.Added);
        Assert.Equal(0, m.Edited);
    }

    [Fact]
    public void 한_열을_통째로_고치고_한_줄을_지워도_모양으로_찾는다()
    {
        var b = Base(6);
        // GIS 에서 관경 열을 모두 150 으로 고치고 둘째 줄을 지움 — 온 지문은 하나도 안 맞는다
        var a = File(b.Records.Where((_, i) => i != 1).Select((r, k) => { var c = new ShapeRec { Attr = new[] { r.Attr[0], "150", r.Attr[2] } }; c.Parts.Add(r.Parts[0]); return c; }).ToArray());
        var m = Align(b, a);
        Assert.Equal(new[] { 1, 0, 2, 3, 4, 5 }, m.NewOf);
        Assert.Equal(5, m.Edited);
        Assert.Equal(1, m.Gone);
    }

    [Fact]
    public void 값과_모양을_함께_바꾼_줄은_짐작하지_않는다()
    {
        // 셋째 줄을 지우고 그 자리에 다른 관을 넣은 것과 구별할 수 없다 → 짝짓지 않고 «없어짐 + 새 줄»(고친 값이 다른 관에 붙지 않게)
        var b = Base(5);
        var a = File(b.Records[0], b.Records[1], Rec("P3x", "300", 77777), b.Records[3], b.Records[4]);
        var m = Align(b, a);
        Assert.Equal(new[] { 1, 2, 0, 4, 5 }, m.NewOf);
        Assert.Equal(1, m.Gone);
        Assert.Equal(1, m.Added);
        Assert.Equal(0, m.Edited);
    }

    [Fact]
    public void 끝점이_같은_두_관에서_하나를_지우고_하나를_고치면_짐작하지_않는다()
    {
        // ★[중간 점검 1209 독립 검토 1] 끝점이 같은(가운데만 위 · 아래로 굽은) 두 관 — 모양 지문이 같다. 앞에서부터 짝지으면 지운 P1 이 고친 P2 의 값(200)을 읽었다
        static ShapeRec Bent(string id, string dia, double midY)
        {
            var r = new ShapeRec { Attr = new[] { id, dia, "DIP" } };
            r.Parts.Add(new() { (0, 0, 0), (5, midY, 0), (10, 0, 0) });
            return r;
        }
        var b = File(Bent("P1", "100", 3), Bent("P2", "150", -3));
        var a = File(Bent("P2", "200", -3));
        var m = Align(b, a);
        Assert.Equal(new[] { 0, 0 }, m.NewOf);
        Assert.Equal(2, m.Gone);
        Assert.Equal(1, m.Added);
    }

    [Fact]
    public void 끝점만_옮긴_줄은_속성으로_찾는다()
    {
        // ★[중간 점검 1209 독립 검토 13] GIS 끝점 맞춤 정리처럼 값은 그대로 두고 끝점만 1 cm 옮김 → 전에는 «없어짐 + 새 줄»(원본 열이 빈칸)
        var b = Base(2);
        var c = new ShapeRec { Attr = new[] { "P1", "100", "DIP" } };
        c.Parts.Add(new() { (100, 0, 0), (110.01, 5, 0) });
        var a = File(c, b.Records[1]);
        var m = Align(b, a);
        Assert.Equal(new[] { 1, 2 }, m.NewOf);
        Assert.Equal(1, m.Edited);
        Assert.Equal(0, m.Gone);
    }

    [Fact]
    public void 빈칸뿐인_지문은_없음으로_본다()
    {
        // ★[중간 점검 1209 독립 검토 12] 전에는 «0 줄 지문»이 되어 모든 관의 원본 열이 빈칸이 됐다 → 없음(null) = 지금 파일을 기준으로
        Assert.Null(ShpRows.Parse(""));
        Assert.Null(ShpRows.Parse("   "));
        Assert.Null(ShpRows.Parse(ShpRows.Sigs(File())));
    }

    [Fact]
    public void 값만_고친_줄은_모양으로_찾는다()
    {
        var b = Base(3);
        var c = new ShapeRec { Attr = new[] { "P1", "500", "PE" } }; c.Parts.Add(b.Records[0].Parts[0]);
        var a = File(c, b.Records[1], b.Records[2]);
        var m = Align(b, a);
        Assert.Equal(new[] { 1, 2, 3 }, m.NewOf);
        Assert.Equal(1, m.Edited);
    }

    [Fact]
    public void 똑같은_줄이_여럿이면_차례대로()
    {
        var b = File(Rec("A", "1", 1), Rec("A", "1", 1), Rec("B", "2", 2));
        var a = File(Rec("B", "2", 2), Rec("A", "1", 1), Rec("A", "1", 1));
        var m = Align(b, a);
        Assert.Equal(new[] { 2, 3, 1 }, m.NewOf);
    }

    [Fact]
    public void 출처를_지금_줄로()
    {
        var b = Base(5);
        var a = File(b.Records[0], b.Records[1], b.Records[3], b.Records[4]);
        var m = Align(b, a);
        Assert.Equal("SHP:3.2", ShpRows.MapSource("SHP:4.2", m));
        Assert.Equal("SHP:4", ShpRows.MapSource("SHP:5", m));
        Assert.Null(ShpRows.MapSource("SHP:3", m));        // 없어진 줄
        Assert.Null(ShpRows.MapSource("DWG:1A2", m));      // SHP 출처 아님
    }

    [Fact]
    public void 깨진_지문은_없는_것으로()
    {
        Assert.Null(ShpRows.Parse(""));
        Assert.Null(ShpRows.Parse("@@@"));
        Assert.Null(ShpRows.Parse(Convert.ToBase64String(new byte[7])));
        Assert.Equal(2, ShpRows.Parse(ShpRows.Sigs(Base(2)))!.Value.Attr.Length);
    }

    [Fact]
    public void 칸_경계가_섞이지_않는다()
    {
        var x = new ShapeRec { Attr = new[] { "ab", "c" } }; x.Parts.Add(new() { (0, 0, 0), (1, 1, 0) });
        var y = new ShapeRec { Attr = new[] { "a", "bc" } }; y.Parts.Add(new() { (0, 0, 0), (1, 1, 0) });
        Assert.NotEqual(ShpRows.Sig(x), ShpRows.Sig(y));
        Assert.Equal(ShpRows.GeoSig(x), ShpRows.GeoSig(y));
    }
}
