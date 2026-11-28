using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 관로 지층 창의 보링공 → 층 선. 잇는 식은 부지정지의 지층 모델 그대로(파일 연결)이고, 여기서는 «넣은 값이 단면 · 종단에 그대로 나오는지»를 잰다.
/// 단면 값은 손 계산: 가시설(수직 벽) 폭 2.0 · 지반 10 · 관 외경 0.3 · 관저고 7.0 → 바닥 6.8 · 터파기 2.0 × 3.2 = 6.4 ㎡.
/// </summary>
public class BoreStrataTests
{
    private static SectionInput Box(Pl? ground = null)
    {
        var s = new SectionInput { Ground = ground ?? Pl.Const(-12, 12, 10), Method = new MethodSpan { Kind = MethodKind.ShoreSk, Width = 2.0 }, Std = new Standards() };
        s.Pipes.Add(new SectionPipe { Od = 0.3, Wall = 0, Invert = 7.0, Dn = 300 });
        return s;
    }

    private static double Exc(SectionResult r, int rock) => r.A(Q.Exc(false, false, rock)) + r.A(Q.Exc(true, false, rock));

    private static BoreHole Hole(string name, double x, double y, double? water, params double?[] v) => new() { Name = name, X = x, Y = y, Water = water, V = v.ToList() };

    private static BoreData ByGl(params BoreHole[] holes)
    {
        var d = new BoreData { ByThickness = false, Layers = BoreData.Seed(false) };
        d.Holes.AddRange(holes);
        d.Normalize();
        return d;
    }

    private static SectionResult Cut(BoreStrata bs, Pl ground)
    {
        var s = Box(ground);
        var (layers, water) = bs.Section(new P2(-12, 0), new P2(12, 0), 12, ground);
        s.Layers.AddRange(layers);
        s.WaterLine = water;
        return SectionBuilder.Build(s);
    }

    [Fact]
    public void 층_목록은_방식이_정한다()
    {
        Assert.Equal(new[] { "풍화암", "연암", "보통암", "경암" }, BoreData.Seed(false).Select(l => l.Name));
        Assert.Equal(new[] { "표토", "풍화토", "풍화암", "연암", "보통암", "경암" }, BoreData.Seed(true).Select(l => l.Name));
        Assert.Equal(new[] { 0, 0, 1, 2, 3, 4 }, BoreData.Seed(true).Select(l => l.Rock));
        var d = ByGl(Hole("BH1", 0, 0, null), Hole("BH3", 1, 1, null, 5, 4, 3, 2, 1));
        Assert.Equal("BH2", d.NextName());                   // 비어 있는 가장 작은 번호
        Assert.All(d.Holes, h => Assert.Equal(4, h.V.Count)); // 칸 수 = 층 수
        Assert.False(ByGl(Hole("BH1", 0, 0, null)).HasValues);
        Assert.True(d.HasValues);
    }

    [Fact]
    public void 층별_GL값_평평한_암선은_두께로_넣은_것과_같다()
    {
        // 풍화암 상단 8.5 · 연암 상단 7.0 (공 셋 모두) → 토사 1.5 × 2 = 3.0 · 풍화암 1.5 × 2 = 3.0 · 연암 0.2 × 2 = 0.4
        var d = ByGl(Hole("BH1", 0, 0, 9.0, 8.5, 7.0), Hole("BH2", 100, 0, 9.0, 8.5, 7.0), Hole("BH3", 0, 100, 9.0, 8.5, 7.0));
        var bs = BoreStrata.Build(d, (_, _) => 10.0, out string why);
        Assert.NotNull(bs);
        Assert.Equal("", why);
        Assert.Equal(3, bs!.Holes);
        Assert.Equal(new[] { "토사", "풍화암", "연암", "보통암", "경암" }, bs.Names);     // 지표 ~ 첫 암선은 저절로 토사
        Assert.Equal(new[] { true, true, true, false, false }, bs.Has);                  // 비워 둔 보통암 · 경암은 없다
        var r = Cut(bs, Pl.Const(-12, 12, 10));
        Assert.Equal(3.0, Exc(r, 0), 4);
        Assert.Equal(3.0, Exc(r, 1), 4);
        Assert.Equal(0.4, Exc(r, 2), 4);
        Assert.Equal(0.0, Exc(r, 3) + Exc(r, 4), 6);
        Assert.Equal(6.4, r.ExcTotal, 4);
        Assert.Equal(new[] { "풍화암", "연암" }, r.Lines.Where(l => l.Key == "LAYER").Select(l => l.Label));
        // 지하수위 표고 9.0 → 지반(10)에서 1.0 아래 — 심도로 이어 원지반에서 내린다
        var (_, water) = bs.Section(new P2(-12, 0), new P2(12, 0), 12, Pl.Const(-12, 12, 10));
        Assert.NotNull(water);
        Assert.Equal(9.0, water!.At(0), 6);
        Assert.Equal(0, bs.Fixed);
    }

    [Fact]
    public void 보링공_자리에서는_넣은_값이_그대로_나온다()
    {
        // 암선이 기운 현장: 풍화암 상단 8 · 6 · 7 (지반 10)
        var d = ByGl(Hole("BH1", 0, 0, null, 8), Hole("BH2", 100, 0, null, 6), Hole("BH3", 0, 100, null, 7));
        var bs = BoreStrata.Build(d, (_, _) => 10.0, out _)!;
        var tops = new double[bs.Names.Count];
        bs.TopsAt(0, 0, 10, tops, out double w);
        Assert.Equal(8, tops[1], 9);
        Assert.True(double.IsNaN(w));
        bs.TopsAt(100, 0, 10, tops, out _);
        Assert.Equal(6, tops[1], 9);
        bs.TopsAt(0, 100, 10, tops, out _);
        Assert.Equal(7, tops[1], 9);
        // 사이(50, 0): 가까운 공일수록 크게(거리 제곱에 반비례) — (8 + 6)/2500 + 7/12500 을 1/2500 + 1/2500 + 1/12500 으로 나눔 = 7.0
        bs.TopsAt(50, 0, 10, tops, out _);
        Assert.Equal(7.0, tops[1], 9);
        Assert.False(bs.HasWater);
        Assert.Empty(bs.FewHoles);                           // 공 셋 → 표고로 이음
    }

    [Fact]
    public void 공이_셋보다_적으면_두께로_지형을_따라간다()
    {
        // 공 하나: 지반 10 에서 풍화암 상단 8.5 → 토사 두께 1.5. 지반이 12 인 곳에서는 풍화암 상단 10.5(지형과 나란히)
        var d = ByGl(Hole("BH1", 0, 0, null, 8.5));
        var bs = BoreStrata.Build(d, (x, _) => 10 + 0.1 * x, out _)!;
        Assert.Equal(new[] { "풍화암" }, bs.FewHoles);
        Assert.Contains("오프셋", bs.How);
        var tops = new double[bs.Names.Count];
        bs.TopsAt(20, 0, 12, tops, out _);
        Assert.Equal(12, tops[0], 9);
        Assert.Equal(10.5, tops[1], 9);
        // 기운 지반의 단면(왼쪽 9 · 오른쪽 11): 토사 두께가 어디서나 1.5 → 토사 = 1.5 × 2 = 3.0
        var ground = Pl.From(new[] { (-12.0, 8.8), (12.0, 11.2) });
        var s = Box(ground);
        var (layers, _) = bs.Section(new P2(-12, 0), new P2(12, 0), 12, ground);
        s.Layers.AddRange(layers);
        var r = SectionBuilder.Build(s);
        Assert.Equal(3.0, Exc(r, 0), 3);
        Assert.Equal(new[] { "풍화암" }, r.Lines.Where(l => l.Key == "LAYER").Select(l => l.Label));
    }

    [Fact]
    public void 층별_두께는_원지반에서_두께만큼씩_내려간다()
    {
        // 표토 1 · 풍화토 2 · 풍화암 1.5 · 그 아래 연암(끝없이) · 지하수위 심도 2.5
        var d = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        d.Holes.Add(Hole("BH1", 0, 0, 2.5, 1, 2, 1.5));
        d.Normalize();
        var bs = BoreStrata.Build(d, (x, _) => 10 + 0.1 * x, out _)!;
        Assert.Equal(new[] { true, true, true, true, false, false }, bs.Has);            // 연암까지(풍화암 바닥이 연암의 윗면) · 보통암 · 경암은 없다
        var tops = new double[6];
        bs.TopsAt(20, 0, 12, tops, out double w);
        Assert.Equal(new[] { 12.0, 11.0, 9.0, 7.5 }, tops.Take(4).Select(v => Math.Round(v, 9)));
        Assert.Equal(9.5, w, 9);
        // 평평한 지반 10 의 단면: 토사(표토 + 풍화토) 3.0 × 2 = 6.0 · 풍화암 0.2 × 2 = 0.4 · 선은 암층만(풍화암 · 연암)
        var ground = Pl.Const(-12, 12, 10);
        var s = Box(ground);
        var (layers, water) = bs.Section(new P2(-12, 0), new P2(12, 0), 12, ground);
        Assert.Equal(new[] { "표토", "풍화토", "풍화암", "연암" }, layers.Select(l => l.Name));
        Assert.Equal(new[] { false, false, true, true }, layers.Select(l => l.Show));
        s.Layers.AddRange(layers);
        s.WaterLine = water;
        var r = SectionBuilder.Build(s);
        Assert.Equal(6.0, Exc(r, 0), 4);
        Assert.Equal(0.4, Exc(r, 1), 4);
        Assert.Equal(7.5, water!.At(3), 6);
    }

    [Fact]
    public void 지반보다_높은_암선은_눌러_내리고_센다()
    {
        // 공 셋이 모두 높은 데(지반 10)에 있고 풍화암 상단 8. 지반이 5 로 낮아진 곳에서는 암선(8)이 땅 위 → 지반에 붙인다(토사 0)
        var d = ByGl(Hole("BH1", 0, 0, null, 8), Hole("BH2", 10, 0, null, 8), Hole("BH3", 0, 10, null, 8));
        var bs = BoreStrata.Build(d, (_, _) => 10.0, out _)!;
        var tops = new double[bs.Names.Count];
        bs.TopsAt(100, 0, 5, tops, out _);
        Assert.Equal(5, tops[1], 9);
        Assert.Equal(1, bs.Fixed);
        Assert.Equal(3.0, bs.FixedMax, 9);
        bs.ResetCount();
        Assert.Equal(0, bs.Fixed);
    }

    [Fact]
    public void 못_만들면_까닭을_말한다()
    {
        // 원지반 밖의 공은 버리고 알린다 · 다 밖이면 못 만든다
        var d = ByGl(Hole("BH1", 0, 0, null, 8), Hole("BH2", 500, 0, null, 7));
        var bs = BoreStrata.Build(d, (x, _) => x < 100 ? 10.0 : null, out string why);
        Assert.NotNull(bs);
        Assert.Equal(1, bs!.Holes);
        Assert.Contains("지반고", why);
        Assert.Equal(why, bs.BuildNote);
        Assert.Null(BoreStrata.Build(d, (_, _) => null, out string none));
        Assert.Contains("지반고", none);
        // 값을 하나도 안 넣었으면 지층이 아니다
        Assert.Null(BoreStrata.Build(ByGl(Hole("BH1", 0, 0, null)), (_, _) => 10.0, out string empty));
        Assert.Equal("보링공에 넣은 값 없음", empty);
        Assert.Null(BoreStrata.Build(new BoreData { Layers = BoreData.Seed(false) }, (_, _) => 10.0, out string noHole));
        Assert.Equal("보링공 없음", noHole);
        // 지하수위만 넣어도 된다(층은 전부 토사)
        var onlyWater = BoreStrata.Build(ByGl(Hole("BH1", 0, 0, 8.0)), (_, _) => 10.0, out _);
        Assert.NotNull(onlyWater);
        Assert.True(onlyWater!.HasWater);
        Assert.False(onlyWater.HasLayers);
        Assert.Equal(new[] { true, false, false, false, false }, onlyWater.Has);
        // 그런 모델은 층을 주지 않는다(지층면 · 땅속 값이 그대로 쓰이게) · 수위선만 준다
        var (noLayers, onlyW) = onlyWater.Section(new P2(-12, 0), new P2(12, 0), 12, Pl.Const(-12, 12, 10));
        Assert.Empty(noLayers);
        Assert.Equal(8.0, onlyW!.At(0), 6);
    }

    /// <summary>공 셋(0,0) · (100,0) · (0,100)에 같은 값을 넣은 층별 GL값 자료.</summary>
    private static BoreData Three(params double?[] v) => ByGl(Hole("BH1", 0, 0, null, v), Hole("BH2", 100, 0, null, v), Hole("BH3", 0, 100, null, v));

    [Fact]
    public void 앞이나_가운데의_빈칸은_그_층이_없다는_뜻이다()
    {
        // 지반 100. [풍화암 95 · 연암 90 · 보통암 빈칸 · 경암 80] → 보통암 없음 · 연암이 90 ~ 80 · 경암 윗면 80
        // (빈칸을 «모름»으로 두면 경암 윗면이 90 으로 당겨져 연암 10 m 가 경암으로 세어진다 — 1128 검토 높음)
        var tops = new double[5];
        var a = BoreStrata.Build(Three(95, 90, null, 80), (_, _) => 100.0, out _)!;
        Assert.Equal(new[] { true, true, true, false, true }, a.Has);
        a.TopsAt(30, 30, 100, tops, out _);
        Assert.Equal(new[] { 100.0, 95.0, 90.0, 80.0, 80.0 }, tops.Select(v => Math.Round(v, 9)));
        Assert.Equal(0, a.Pressed);
        // [빈칸 · 연암 90 · 보통암 85 · 경암 80] → 풍화암 없음 · 토사가 90 까지(연암이 지표로 올라오지 않는다)
        var b = BoreStrata.Build(Three(null, 90, 85, 80), (_, _) => 100.0, out _)!;
        Assert.Equal(new[] { true, false, true, true, true }, b.Has);
        b.TopsAt(30, 30, 100, tops, out _);
        Assert.Equal(new[] { 90.0, 85.0, 80.0 }, tops.Skip(2).Select(v => Math.Round(v, 9)));
        // 맨 뒤의 빈칸은 «모름»: [95 · 90] → 연암까지(그 아래로 이어짐) · 보통암 · 경암은 없다
        var c = BoreStrata.Build(Three(95, 90), (_, _) => 100.0, out _)!;
        Assert.Equal(new[] { true, true, true, false, false }, c.Has);
        // 단면으로(지반 10 · 바닥 6.8 · 폭 2.0): [빈칸 · 연암 8.5] → 토사 1.5 × 2 = 3.0 · 풍화암 0 · 연암 1.7 × 2 = 3.4
        var s = BoreStrata.Build(Three(null, 8.5), (_, _) => 10.0, out _)!;
        var r = Cut(s, Pl.Const(-12, 12, 10));
        Assert.Equal(3.0, Exc(r, 0), 4);
        Assert.Equal(0.0, Exc(r, 1), 6);
        Assert.Equal(3.4, Exc(r, 2), 4);
        Assert.Equal(new[] { "연암" }, r.Lines.Where(l => l.Key == "LAYER").Select(l => l.Label));
        // 공마다 다를 때: BH1 은 풍화암 95 · 연암 90, BH2 · BH3 은 풍화암을 비움(연암 90) → BH2 자리에서는 풍화암 두께 0(연암 윗면 90 = 풍화암 윗면)
        var mix = ByGl(Hole("BH1", 0, 0, null, 95, 90), Hole("BH2", 100, 0, null, null, 90), Hole("BH3", 0, 100, null, null, 90));
        var m = BoreStrata.Build(mix, (_, _) => 100.0, out _)!;
        Assert.Equal(new[] { true, true, true, false, false }, m.Has);
        m.TopsAt(100, 0, 100, tops, out _);
        Assert.Equal(90, tops[1], 9);
        Assert.Equal(90, tops[2], 9);
        m.TopsAt(0, 0, 100, tops, out _);
        Assert.Equal(95, tops[1], 9);
        Assert.Equal(90, tops[2], 9);
    }

    [Fact]
    public void 지반이나_위층보다_높게_넣은_암선은_눌러_내린다()
    {
        var tops = new double[5];
        // 풍화암 95 · 연암 96(풍화암보다 위 — 잘못 넣음) · 보통암 90 → 연암을 95 로 누른다 · 보통암은 90 그대로(1 m 밀리지 않는다)
        var a = BoreStrata.Build(Three(95, 96, 90), (_, _) => 100.0, out _)!;
        a.TopsAt(30, 30, 100, tops, out _);
        Assert.Equal(new[] { 100.0, 95.0, 95.0, 90.0 }, tops.Take(4).Select(v => Math.Round(v, 9)));
        Assert.Equal(3, a.Pressed);                          // 공 셋 × 한 칸
        // 첫 암선이 지반(100)보다 위(102) → 지반에 붙이고 그 아래(95)는 그대로(2 m 밀리지 않는다)
        var b = BoreStrata.Build(Three(102, 95), (_, _) => 100.0, out _)!;
        b.TopsAt(30, 30, 100, tops, out _);
        Assert.Equal(new[] { 100.0, 100.0, 95.0 }, tops.Take(3).Select(v => Math.Round(v, 9)));
        Assert.Equal(3, b.Pressed);
        // 다듬기 규칙 하나하나(BoreData.Clean)
        var d = ByGl(Hole("BH1", 0, 0, null, 95, null, 96, null));
        Assert.Equal(new[] { 95.0, 95.0, 95.0, double.NaN }, d.Clean(d.Holes[0], 100, out int p));     // 채운 칸(96)도 위층(95)에 눌림 · 맨 뒤는 모름
        Assert.Equal(1, p);                                  // 사람이 넣은 칸 가운데 누른 것만 센다(채운 칸은 안 셈)
        // 지반고를 모르면(원지반 밖) 지반으로 누르는 것만 건너뛴다 — 위층으로 누르는 것은 그대로
        var hi = ByGl(Hole("BH1", 0, 0, null, 102, 95));
        Assert.Equal(new[] { 100.0, 95.0, double.NaN, double.NaN }, hi.Clean(hi.Holes[0], 100, out p));
        Assert.Equal(1, p);
        Assert.Equal(new[] { 102.0, 95.0, double.NaN, double.NaN }, hi.Clean(hi.Holes[0], null, out p));
        Assert.Equal(0, p);
        var t = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        t.Holes.Add(Hole("BH1", 0, 0, null, 1, null, -2, 3));
        t.Normalize();
        Assert.Equal(new[] { 1.0, 0.0, 0.0, 3.0, double.NaN, double.NaN }, t.Clean(t.Holes[0], null, out p));   // 가운데 빈칸 = 0 · 음수 = 0 · 맨 뒤 = 모름
        Assert.Equal(1, p);
        // 이름을 비운 층의 값은 없는 것으로 본다
        t.Layers[3].Name = " ";
        Assert.Equal(new[] { 1.0, 0.0, 0.0, double.NaN, double.NaN, double.NaN }, t.Clean(t.Holes[0], null, out _));
    }

    [Fact]
    public void 층별_두께에서_한_공만_비운_층은_그_공에서_두께_0()
    {
        // BH1: 표토 1 · 풍화토 2 · 풍화암 1 / BH2(100 m 옆): 표토 1 · 풍화토 빈칸 · 풍화암 1 → BH2 자리의 풍화암 윗면 = 지반 − 1(이웃 공의 풍화토 2 를 빌려 오지 않는다)
        var d = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        d.Holes.Add(Hole("BH1", 0, 0, null, 1, 2, 1));
        d.Holes.Add(Hole("BH2", 100, 0, null, 1, null, 1));
        d.Normalize();
        var bs = BoreStrata.Build(d, (_, _) => 50.0, out _)!;
        var tops = new double[6];
        bs.TopsAt(100, 0, 50, tops, out _);
        Assert.Equal(new[] { 50.0, 49.0, 49.0, 48.0 }, tops.Take(4).Select(v => Math.Round(v, 9)));
        bs.TopsAt(0, 0, 50, tops, out _);
        Assert.Equal(new[] { 50.0, 49.0, 47.0, 46.0 }, tops.Take(4).Select(v => Math.Round(v, 9)));
        Assert.Equal(new[] { true, true, true, true, false, false }, bs.Has);
    }

    [Fact]
    public void 미리보기_기둥은_넣은_값_그대로의_층_띠다()
    {
        // 층별 GL값 · 지반 20: 풍화암 상단 17 · 연암 상단 15 → 토사 0 ~ 3 · 풍화암 3 ~ 5 · 연암 5 ~ 7(아래로 이어짐 — 2 m 만 그림)
        var d = ByGl(Hole("BH1", 0, 0, 18.5, 17, 15));
        var b = DH.Pipe.Core.Draw.BoreDrawing.Bands(d, d.Holes[0], 20);
        Assert.Equal(new[] { (0.0, 3.0, "토사", 0), (3.0, 5.0, "풍화암", 1), (5.0, 7.0, "연암", 2) }, b);
        Assert.Equal(1.5, DH.Pipe.Core.Draw.BoreDrawing.WaterDepth(d, d.Holes[0], 20)!.Value, 9);
        // 지반고를 모르면(원지반 밖) 표고를 심도로 못 바꾼다 → 띠 없음 · 첫 암선을 비운 공도 없음
        Assert.Empty(DH.Pipe.Core.Draw.BoreDrawing.Bands(d, d.Holes[0], null));
        Assert.Null(DH.Pipe.Core.Draw.BoreDrawing.WaterDepth(d, d.Holes[0], null));
        // 첫 암선(풍화암)을 비우고 연암 상단 15 만 넣은 공 = 풍화암이 없다 → 토사가 15 까지(0 ~ 5) · 그 아래 연암
        Assert.Equal(new[] { (0.0, 5.0, "토사", 0), (5.0, 7.0, "연암", 2) }, DH.Pipe.Core.Draw.BoreDrawing.Bands(d, Hole("BH9", 0, 0, null, null, 15), 20));
        // 지반(20)보다 높게 넣은 암선(22)은 지반에 붙는다 → 토사 없음
        Assert.Equal(new[] { (0.0, 5.0, "풍화암", 1), (5.0, 7.0, "연암", 2) }, DH.Pipe.Core.Draw.BoreDrawing.Bands(d, Hole("BH8", 0, 0, null, 22, 15), 20));
        Assert.Empty(DH.Pipe.Core.Draw.BoreDrawing.Bands(d, Hole("BH7", 0, 0, 18.0), 20));         // 층 값이 없는 공
        // 층별 두께: 표토 1 · 풍화토 2 · 풍화암 1.5 → 그 아래 연암(이어짐)
        var t = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        t.Holes.Add(Hole("BH1", 0, 0, 2.5, 1, 2, 1.5));
        t.Normalize();
        var tb = DH.Pipe.Core.Draw.BoreDrawing.Bands(t, t.Holes[0], null);                  // 두께는 지반고가 없어도 된다
        Assert.Equal(new[] { (0.0, 1.0, "표토", 0), (1.0, 3.0, "풍화토", 0), (3.0, 4.5, "풍화암", 1), (4.5, 6.5, "연암", 2) }, tb);
        Assert.Equal(2.5, DH.Pipe.Core.Draw.BoreDrawing.WaterDepth(t, t.Holes[0], null)!.Value, 9);
        // 그림: 공이 많으면 고른 공 둘레 12개만
        var many = ByGl(Enumerable.Range(1, 15).Select(i => Hole("BH" + i, i * 10, 0, null, 17, 15)).ToArray());
        var dl = DH.Pipe.Core.Draw.BoreDrawing.Columns(many, many.Holes.Select(_ => (double?)20).ToList(), 14);
        var texts = dl.Items.Where(i => i.Kind == DH.Pipe.Core.Draw.DrawKind.Text).Select(i => i.Text).ToList();
        Assert.Contains("4 ~ 15 / 15", texts);
        Assert.Contains("BH15", texts);
        Assert.DoesNotContain("BH3", texts);
        Assert.Empty(DH.Pipe.Core.Draw.BoreDrawing.Columns(new BoreData(), Array.Empty<double?>()).Items);
    }

    [Fact]
    public void 노선_계산은_보링공을_지층면보다_먼저_쓴다()
    {
        // 지반 20 + 0.004 x · 노선 400 m(동쪽으로)
        var tris = new List<(P3, P3, P3)>();
        double Z(double x) => 20 + 0.004 * x;
        for (double x = -40; x < 440; x += 20)
            for (double y = -40; y < 40; y += 20)
            {
                P3 a = new(x, y, Z(x)), b = new(x + 20, y, Z(x + 20)), c = new(x + 20, y + 20, Z(x + 20)), e = new(x, y + 20, Z(x));
                tris.Add((a, b, c));
                tris.Add((a, c, e));
            }
        var tin = new TinIndex(tris);
        var route = new RouteData { Name = "시험" };
        route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = 400, Pipe = PipeCatalog.Make("DCIP", 300) });
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(400, 0) });
        var ground = RouteEngine.GroundAlong(plan, tin)!;
        var ctx = new RouteContext { Route = route, Plan = plan, Tin = tin };
        ctx.Profile = InitialProfile.Make(ground, route).Line;
        // 지층면(부지정지가 만든 것): 풍화암 윗면 = 지반 − 0.5
        var shallow = new TinIndex(tris.Select(t => (new P3(t.Item1.X, t.Item1.Y, t.Item1.Z - 0.5), new P3(t.Item2.X, t.Item2.Y, t.Item2.Z - 0.5), new P3(t.Item3.X, t.Item3.Y, t.Item3.Z - 0.5))).ToList());
        ctx.Strata.Add(new StrataSurface { Order = 1, Name = "매립토", Rock = 0, Show = false, Tin = tin });
        ctx.Strata.Add(new StrataSurface { Order = 2, Name = "풍화암", Rock = 1, Tin = shallow });
        var bySurface = RouteEngine.SectionAt(ctx, 100, 0);
        // 관로 지층 창: 표토 1.2(두께) · 그 아래 풍화암 — 공 하나라 지형과 나란히
        var d = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        d.Holes.Add(Hole("BH1", 200, 5, 1.0, 1.2, 0));
        d.Normalize();
        ctx.Bore = BoreStrata.Build(d, (x, y) => tin.TryElevation(x, y, out double z) ? z : null, out _);
        Assert.NotNull(ctx.Bore);
        var byBore = RouteEngine.SectionAt(ctx, 100, 0);
        Assert.True(bySurface.Ok && byBore.Ok);
        double soilSurface = Exc(bySurface, 0), soilBore = Exc(byBore, 0);
        Assert.True(soilBore > soilSurface * 1.8, $"토사 — 지층면 {soilSurface:0.00} · 보링공 {soilBore:0.00}");      // 토사 두께 0.5 → 1.2
        Assert.True(Exc(byBore, 1) > 0.1);
        Assert.DoesNotContain(RouteEngine.OutsideStrata, byBore.Messages);
        Assert.Contains(byBore.Lines, l => l.Key == "LAYER" && l.Label == "풍화암");
        // 종단용 층 선: 측점 100 에서 풍화암 윗면 = 지반 − 1.2 · 지하수위 = 지반 − 1.0 (풍화토는 두께 0 이라 풍화암과 같은 선 — 토사라 안 그린다)
        var (layers, water) = ctx.Bore!.Along(plan, ground);
        var wr = layers.Single(l => l.Name == "풍화암");
        Assert.True(wr.Show);
        Assert.Equal(ground.At(100) - 1.2, wr.Top.At(100), 6);
        Assert.Equal(ground.At(333) - 1.2, wr.Top.At(333), 6);
        Assert.Equal(ground.At(100) - 1.0, water!.At(100), 6);
        Assert.DoesNotContain(layers, l => l.Name == "풍화토");                 // 두께 0 으로 넣은 층은 없는 층
        // 보링공을 빼면 다시 지층면으로
        ctx.Bore = null;
        Assert.Equal(soilSurface, Exc(RouteEngine.SectionAt(ctx, 100, 0), 0), 6);

        // 지하수위만 넣은 보링공(심도 0.3): 층은 지층면 그대로 · 수위만 보링공의 것(1128 검토 높음 — 전에는 지층면을 가려 전부 토사가 됐다)
        double Wet(SectionResult q) => Enumerable.Range(0, Q.RockCount).Sum(k => q.A(Q.Exc(true, false, k)) + q.A(Q.Exc(true, true, k)));
        var w = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        w.Holes.Add(Hole("BH1", 200, 5, 0.3));
        w.Normalize();
        ctx.Bore = BoreStrata.Build(w, (x, y) => tin.TryElevation(x, y, out double z) ? z : null, out _);
        Assert.NotNull(ctx.Bore);
        Assert.False(ctx.Bore!.HasLayers);
        var byWater = RouteEngine.SectionAt(ctx, 100, 0);
        Assert.Equal(soilSurface, Exc(byWater, 0), 6);                              // 토사 · 풍화암 나눔은 지층면 그대로
        Assert.Equal(Exc(bySurface, 1), Exc(byWater, 1), 6);
        Assert.Equal(0.0, Wet(bySurface), 6);
        Assert.True(Wet(byWater) > 0.5, $"용수 터파기 {Wet(byWater):0.00}");        // 수위가 생겼다(지반 − 0.3)
        // 지층면도 없고 «땅속 값»만 있는 노선: 그 값의 층이 그대로 쓰인다
        ctx.Strata.Clear();
        route.Strata.Add(new StrataPoint { Sta = 0, SoilThk = 0.7 });
        var byPoint = RouteEngine.SectionAt(ctx, 100, 0);
        Assert.True(Exc(byPoint, 1) > 0.1 && Exc(byPoint, 0) > 0.1, $"토사 {Exc(byPoint, 0):0.00} · 풍화암 {Exc(byPoint, 1):0.00}");
        ctx.Bore = null;
        Assert.Equal(Exc(RouteEngine.SectionAt(ctx, 100, 0), 0), Exc(byPoint, 0), 6);
    }
}
