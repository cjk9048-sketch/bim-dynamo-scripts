using DH.Grading.Core;
using Xunit;

namespace DH.Grading.Core.Tests;

/// <summary>[JACK 1207 «5179도 추가해줘»] UTM-K(EPSG 5179)를 원점 표(Belt)와 옛 변환 함수(중앙자오선 · 원점가산 N 만 받는 것)로 쓸 수 있는가.</summary>
public class Utmk5179Tests
{
    [Fact]
    public void 원점표에_5179가_있고_값이_맞다()
    {
        var b = ShapefileWriter.Belt(5179);
        Assert.NotNull(b);
        Assert.Equal(127.5, b!.Value.cm);
        Assert.Equal(2000000, b.Value.fn);
        Assert.True(KoreaTm.IsUtmk(b.Value.cm, b.Value.fn));
        Assert.False(KoreaTm.IsUtmk(127, 600000));
    }

    [Fact]
    public void 원점_자리는_가산값_그대로()
    {
        // 정의: 경도 127.5° · 위도 38° = (1,000,000 · 2,000,000)
        var b = ShapefileWriter.Belt(5179)!.Value;
        var p = KoreaTm.FromLonLat(127.5, 38.0, b.cm, b.fn);
        Assert.Equal(1000000.0, p.E, 3);
        Assert.Equal(2000000.0, p.N, 3);
    }

    [Theory]
    [InlineData(126.978, 37.5665)]     // 서울
    [InlineData(129.0756, 35.1796)]    // 부산
    [InlineData(126.5312, 33.4996)]    // 제주
    public void 옛_함수가_UTMK_전용_함수와_같고_되돌아온다(double lon, double lat)
    {
        var b = ShapefileWriter.Belt(5179)!.Value;
        var viaBelt = KoreaTm.FromLonLat(lon, lat, b.cm, b.fn);
        var direct = KoreaTm.UtmkFromLonLat(lon, lat);
        Assert.Equal(direct.X, viaBelt.E, 6);
        Assert.Equal(direct.Y, viaBelt.N, 6);
        var back = KoreaTm.ToLonLat(viaBelt.E, viaBelt.N, b.cm, b.fn);
        Assert.Equal(lon, back.Lon, 7);
        Assert.Equal(lat, back.Lat, 7);
    }

    [Fact]
    public void 서울은_5186과_5179에서_같은_자리다()
    {
        // 같은 경위도를 두 좌표계로 보냈다가 각자 되돌리면 같은 경위도 — 5186 쪽 셈이 바뀌지 않았는지도 함께
        var c = ShapefileWriter.Belt(5186)!.Value;
        var u = ShapefileWriter.Belt(5179)!.Value;
        var p86 = KoreaTm.FromLonLat(126.978, 37.5665, c.cm, c.fn);
        var p79 = KoreaTm.FromLonLat(126.978, 37.5665, u.cm, u.fn);
        Assert.InRange(p86.E, 190000, 210000);          // 중부원점: 가로 20만 언저리
        Assert.InRange(p79.E, 940000, 970000);          // UTM-K: 가로 95만 언저리
        var a = KoreaTm.ToLonLat(p86.E, p86.N, c.cm, c.fn);
        var b = KoreaTm.ToLonLat(p79.E, p79.N, u.cm, u.fn);
        Assert.Equal(a.Lon, b.Lon, 7);
        Assert.Equal(a.Lat, b.Lat, 7);
    }

    [Fact]
    public void 좌표계_글에_UTMK_값이_든다()
    {
        string wkt = ShapefileWriter.WktForEpsg(5179)!;
        Assert.Contains("\"central_meridian\",127.5", wkt);
        Assert.Contains("\"scale_factor\",0.9996", wkt);
        Assert.Contains("\"false_easting\",1000000", wkt);
        Assert.Contains("\"false_northing\",2000000", wkt);
        string w86 = ShapefileWriter.WktForEpsg(5186)!;
        Assert.Contains("\"central_meridian\",127]", w86);
        Assert.Contains("\"scale_factor\",1]", w86);
        Assert.Contains("\"false_easting\",200000]", w86);
    }
}
