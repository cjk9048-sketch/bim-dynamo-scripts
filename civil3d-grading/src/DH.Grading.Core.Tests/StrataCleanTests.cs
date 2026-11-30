using DH.Grading.Core;
using Xunit;

namespace DH.Grading.Core.Tests;

/// <summary>★[JACK 1129 «부지정지 창 고쳐»] 지층 창의 빈칸 — 값의 앞 · 사이 빈칸 = 그 공에 없는 층 · 맨 뒤 빈칸 = 모름 · 높게 넣은 암선 누름.
/// 재는 것은 <b>지층면이 서는 높이</b>다(면[i] = i == 0 ? 원지반 : Bottom[i − 1] — StrataDraw가 쓰는 식). 고치기 전 증상도 함께 못 박는다.</summary>
public class StrataCleanTests
{
    const double N = double.NaN;
    const StrataHeightMode Gl = StrataHeightMode.Elevation, Th = StrataHeightMode.Thickness;

    static readonly StrataTable.Layer[] Rocks =
    {
        new("풍화암", RockClass.Weathered), new("연암", RockClass.Soft), new("보통암", RockClass.Medium), new("경암", RockClass.Hard),
    };
    static readonly StrataTable.Layer[] Six =
    {
        new("표토", RockClass.Soil), new("풍화토", RockClass.Soil),
        new("풍화암", RockClass.Weathered), new("연암", RockClass.Soft), new("보통암", RockClass.Medium), new("경암", RockClass.Hard),
    };

    // 공 자리 — 표고로 이으려면 셋은 있어야 한다(Strata.MinAreaLogs)
    static readonly (double X, double Y)[] At = { (0, 0), (100, 0), (50, 80), (120, 90) };

    static StrataTable.Bore B(int k, double gl, params double[] v) => new("BH" + (k + 1), At[k].X, At[k].Y, gl, N, v);

    static StrataTable.Plan Plan(StrataHeightMode mode, StrataTable.Layer[] layers, params StrataTable.Bore[] bores)
    {
        var p = StrataTable.Build(mode, layers, bores, out string why);
        Assert.True(p != null, why);
        return p!;
    }

    /// <summary>그 자리의 층 상단들 = 지층면 높이.</summary>
    static double[] Tops(StrataTable.Plan p, double x, double y, double g)
    {
        var m = StrataModel.Build(p.Defs, p.Logs, out string why, p.Water);
        Assert.True(m != null, why);
        var c = m!.At(x, y, g);
        var t = new double[p.Defs.Count];
        for (int i = 0; i < t.Length; i++) t[i] = i == 0 ? c.Ground : c.Bottom[i - 1];
        return t;
    }

    /// <summary>고치기 전 길 — 표 값을 다듬지 않고 그대로 넘긴 것(층별 GL값).</summary>
    static double[] TopsRaw(double gl, double[][] rows, double x, double y)
    {
        var rocks = Rocks.Select(r => (r.Name, r.Rock)).ToList();
        Assert.True(StrataInput.FromRockTops(rocks, rows, rows.Select(_ => gl).ToList(), out var defs, out var th, out string why), why);
        var logs = rows.Select((_, i) => new BoreLog("BH" + (i + 1), At[i].X, At[i].Y, gl, th[i], N)).ToList();
        var m = StrataModel.Build(defs, logs, out _, WaterInput.Elevation)!;
        var c = m.At(x, y, gl);
        var t = new double[defs.Count];
        for (int i = 0; i < t.Length; i++) t[i] = i == 0 ? c.Ground : c.Bottom[i - 1];
        return t;
    }

    static void Same(double[] want, double[] got)
    {
        Assert.Equal(want.Length, got.Length);
        for (int i = 0; i < want.Length; i++)
            if (double.IsNaN(want[i])) Assert.True(double.IsNaN(got[i]), $"[{i}] 모름이어야 하는데 {got[i]}");
            else Assert.True(Math.Abs(want[i] - got[i]) < 1e-9, $"[{i}] {want[i]} 이어야 하는데 {got[i]}");
    }

    // ── 층별 GL값 ─────────────────────────────────────────────────────────────

    [Fact]
    public void Gl_가운데_빈칸은_없는_층이고_아래_암선은_넣은_값_그대로()
    {
        double[] row = { 95, 90, N, 80 };
        var p = Plan(Gl, Rocks, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        // 토사 · 풍화암 · 연암 · 보통암(없음 = 경암과 같은 자리) · 경암
        Same(new[] { 100.0, 95, 90, 80, 80 }, Tops(p, 0, 0, 100));
        Same(new[] { 100.0, 95, 90, 80, 80 }, Tops(p, 60, 30, 100));
        // 모든 공이 비웠고 아래에 값이 있다 → 보통암 면은 안 만든다(경암 면과 겹치니까) · 번호는 그대로
        Assert.Equal(new[] { false, false, true, false }, p.Clean.Unused);
        Assert.Equal(new[] { true, true, true, false, true }, p.Make);
        Assert.Equal(new[] { false, true, true, true, true }, p.Shows);
        Assert.Equal(0, p.Clean.Filled);
        Assert.Contains("보통암 값 없음", p.Note);

        // 고치기 전 — 보통암 · 경암 면이 안 섰다(경암 80이 버려졌다)
        var old = TopsRaw(100, new[] { row, row, row }, 0, 0);
        Assert.True(double.IsNaN(old[3]) && double.IsNaN(old[4]), $"옛 길 보통암 {old[3]} · 경암 {old[4]}");
    }

    [Fact]
    public void Gl_첫_암층_빈칸이어도_아래_암선이_안_밀린다()
    {
        double[] row = { N, 90, 85, 80 };
        var p = Plan(Gl, Rocks, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        // 풍화암 없음 → 토사가 연암 상단(90)까지
        Same(new[] { 100.0, 90, 90, 85, 80 }, Tops(p, 0, 0, 100));
        Assert.Equal(new[] { true, false, false, false }, p.Clean.Unused);
        Assert.Equal(new[] { true, false, true, true, true }, p.Make);

        // 고치기 전 — 풍화암 · 연암 면이 없고 보통암 면이 95에 섰다(맞는 값 85)
        var old = TopsRaw(100, new[] { row, row, row }, 0, 0);
        Assert.True(double.IsNaN(old[1]) && double.IsNaN(old[2]));
        Assert.Equal(95.0, old[3], 9);
    }

    [Fact]
    public void Gl_한_공에만_없는_층은_그_자리에서만_두께가_0이다()
    {
        var p = Plan(Gl, Rocks,
            B(0, 100, 95, 90, N, 80), B(1, 100, 95, 90, 85, 80), B(2, 100, 95, 90, 85, 80), B(3, 100, 95, 90, 85, 80));
        Assert.Equal(new[] { false, false, false, false }, p.Clean.Unused);   // 다른 공에는 있다 → 면을 만든다
        Assert.Equal(1, p.Clean.Filled);
        Assert.Contains("앞 · 사이 빈칸 1칸 = 없는 층", p.Note);
        Same(new[] { 100.0, 95, 90, 80, 80 }, Tops(p, At[0].X, At[0].Y, 100));   // BH1 — 보통암 두께 0
        Same(new[] { 100.0, 95, 90, 85, 80 }, Tops(p, At[1].X, At[1].Y, 100));   // BH2 — 넣은 값 그대로
        double mid = Tops(p, 50, 0, 100)[3];                                      // 사이 — 80과 85 사이로 얇아진다
        Assert.InRange(mid, 80.0, 85.0);
    }

    [Fact]
    public void Gl_맨_뒤_빈칸은_모름이라_이웃_공의_값으로_잇는다()
    {
        var p = Plan(Gl, Rocks,
            B(0, 100, 95, 90, N, N), B(1, 100, 95, 90, 85, 80), B(2, 100, 95, 90, 85, 80), B(3, 100, 95, 90, 85, 80));
        Same(new[] { 95.0, 90, N, N }, p.Clean.Rows[0]);
        Assert.Equal(0, p.Clean.Filled);
        Assert.Equal("", p.Note);
        Assert.Empty(p.Log);
        // BH1 자리 — 보통암 · 경암은 다른 세 공의 값(85 · 80)
        Same(new[] { 100.0, 95, 90, 85, 80 }, Tops(p, At[0].X, At[0].Y, 100));
    }

    [Fact]
    public void Gl_위층보다_높게_넣은_암선은_눌러_내리고_아래는_안_밀린다()
    {
        double[] row = { 95, 96, 90, 85 };
        var p = Plan(Gl, Rocks, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        // 연암 96 → 95(풍화암 두께 0) · 보통암 90 · 경암 85 그대로
        Same(new[] { 100.0, 95, 95, 90, 85 }, Tops(p, 0, 0, 100));
        Assert.Equal(3, p.Clean.Pressed.Count);
        Assert.Equal((0, 1, 96.0, 95.0), p.Clean.Pressed[0]);
        Assert.Contains("⚠높은 값 3칸 눌러 내림(BH1 연암 96 → 95)", p.Note);

        // 고치기 전 — 보통암이 89로 1 m 밀렸다
        Assert.Equal(89.0, TopsRaw(100, new[] { row, row, row }, 0, 0)[3], 9);
    }

    [Fact]
    public void Gl_지반보다_높은_첫_암선은_지반으로_누른다()
    {
        double[] row = { 102, 95, 90, 85 };
        var p = Plan(Gl, Rocks, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        Same(new[] { 100.0, 100, 95, 90, 85 }, Tops(p, 0, 0, 100));
        Assert.Equal(3, p.Clean.Pressed.Count);
        // 고치기 전 — 연암이 93으로 2 m 밀렸다
        Assert.Equal(93.0, TopsRaw(100, new[] { row, row, row }, 0, 0)[2], 9);
    }

    [Fact]
    public void Gl_채운_칸이_눌려도_넣은_칸만_센다()
    {
        // [빈칸 · 102 · 90] 지반 100 — 빈칸은 102로 채워졌다가 100으로 눌리지만 넣은 값은 102 하나다
        var pr = new List<(int Layer, double From, double To)>();
        var fl = new List<int>();
        Same(new[] { 100.0, 100, 90 }, StrataClean.Row(Gl, new[] { N, 102, 90 }, 3, 100, fl, pr));
        Assert.Equal(new[] { 0 }, fl);
        Assert.Equal(new[] { (1, 102.0, 100.0) }, pr);
    }

    [Fact]
    public void Gl_지반고를_모르면_지반으로는_안_누른다()
    {
        var pr = new List<(int Layer, double From, double To)>();
        Same(new[] { 102.0, 95, N }, StrataClean.Row(Gl, new[] { 102.0, 95, N }, 3, N, null, pr));
        Assert.Empty(pr);
    }

    // ── 층별 두께 ─────────────────────────────────────────────────────────────

    [Fact]
    public void Th_가운데_빈칸은_0이고_맨_뒤_빈칸은_모름이다()
    {
        var fl = new List<int>();
        Same(new[] { 1.0, 0, 3, N, N, N }, StrataClean.Row(Th, new[] { 1.0, N, 3, N, N, N }, 6, 100, fl));
        Assert.Equal(new[] { 1 }, fl);
        // 값이 하나도 없는 공 — 손대지 않는다
        Same(new[] { N, N, N }, StrataClean.Row(Th, new[] { N, N, N }, 3, 100));
        // 칸이 모자라면 모자란 칸은 빈칸
        Same(new[] { 2.0, N, N }, StrataClean.Row(Th, new[] { 2.0 }, 3, 100));
    }

    [Fact]
    public void Th_음수는_0으로_고치고_센다()
    {
        var p = Plan(Th, Six, B(0, 100, 1, -2, 3, N, N, N), B(1, 100, 1, 2, 3, N, N, N), B(2, 100, 1, 2, 3, N, N, N));
        Same(new[] { 1.0, 0, 3, N, N, N }, p.Clean.Rows[0]);
        Assert.Single(p.Clean.Pressed);
        Assert.Contains("⚠음수 1칸 → 0(BH1 풍화토)", p.Note);
    }

    [Fact]
    public void Th_모든_공이_비운_가운데_층은_면을_안_만들고_다음_층은_제자리에_선다()
    {
        double[] row = { 1, 2, N, 3, N, N };   // 풍화암 없음 · 연암 3 m · 그 아래는 모름
        var p = Plan(Th, Six, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        Assert.Equal(new[] { false, false, true, false, false, false }, p.Clean.Unused);
        Assert.Equal(new[] { true, true, false, true, true, true }, p.Make);
        Assert.Equal(new[] { false, false, true, true, true, true }, p.Shows);
        // 표토 100 · 풍화토 99 · (풍화암 97) · 연암 97 · 보통암 94(연암 바닥) · 경암 모름
        Same(new[] { 100.0, 99, 97, 97, 94, N }, Tops(p, 0, 0, 100));

        // 고치기 전 — 연암 면이 안 섰다(풍화암 면이 97에 서서 그 아래가 통째로 풍화암으로 잡혔다)
        var defs = Six.Select(l => new StratumDef(l.Name, l.Rock, InterpMode.Thickness)).ToList();
        var logs = Enumerable.Range(0, 3).Select(i => new BoreLog("BH" + (i + 1), At[i].X, At[i].Y, 100, row, N)).ToList();
        var c = StrataModel.Build(defs, logs, out _)!.At(0, 0, 100);
        Assert.True(double.IsNaN(c.Bottom[2]), $"옛 길 연암 상단 {c.Bottom[2]}");
    }

    [Fact]
    public void Th_한_공에만_없는_층은_이웃_공에서_끌어오지_않는다()
    {
        // 하니스 S91 ②와 같은 값 — 모델에 NaN 을 그대로 주면 BH2에도 풍화토 3 m가 생긴다(없는 흙). 창은 0으로 넘긴다.
        var four = new[] { Six[0], Six[1], Six[2], Six[5] };
        var p = Plan(Th, four, B(0, 100, 2, 3, 5, 1), B(1, 100, 2, N, 5, 1));
        Same(new[] { 100.0, 98, 98, 93 }, Tops(p, At[1].X, At[1].Y, 100));   // BH2 — 풍화토 0
        Same(new[] { 100.0, 98, 95, 90 }, Tops(p, At[0].X, At[0].Y, 100));   // BH1 — 3 m 그대로
    }

    // ── 표 → 모델 ─────────────────────────────────────────────────────────────

    [Fact]
    public void 고칠_것이_없으면_종전과_똑같다()
    {
        var rows = new[]
        {
            new[] { 97.5, 93.2, 88.0, 81.4 }, new[] { 99.1, 95.0, 90.3, N }, new[] { 96.0, 96.0, 89.9, 85.5 }, new[] { 98.8, 94.4, N, N },
        };
        double[] gls = { 101.2, 103.5, 99.7, 102.0 };
        var p = Plan(Gl, Rocks, rows.Select((r, i) => B(i, gls[i], r)).ToArray());
        Assert.Equal("", p.Note);
        Assert.Empty(p.Log);
        Assert.Empty(p.Clean.Pressed);
        Assert.DoesNotContain(false, p.Make);
        for (int i = 0; i < rows.Length; i++) Same(rows[i], p.Clean.Rows[i]);

        // 모델에 들어가는 두께가 옛 길(다듬지 않고 넘김)과 한 자리도 안 다르다
        var rocks = Rocks.Select(r => (r.Name, r.Rock)).ToList();
        Assert.True(StrataInput.FromRockTops(rocks, rows, gls, out var defs, out var th, out _));
        Assert.Equal(defs, p.Defs);
        for (int i = 0; i < rows.Length; i++) Same(th[i], p.Logs[i].Thickness);
    }

    [Fact]
    public void 고칠_것이_없으면_종전과_똑같다_층별_두께()
    {
        var rows = new[] { new[] { 0.7, 3.3, 4.3, 3.0, N, N }, new[] { 0.8, 0.0, 3.8, N, N, N }, new[] { N, N, N, N, N, N } };
        var p = Plan(Th, Six, rows.Select((r, i) => B(i, 100 + i, r)).ToArray());
        Assert.Equal("", p.Note);
        Assert.Empty(p.Log);
        Assert.DoesNotContain(false, p.Make);
        for (int i = 0; i < rows.Length; i++) Same(rows[i], p.Logs[i].Thickness);
    }

    [Fact]
    public void Gl_지반보다_5mm_안으로_높은_첫_암선은_말없이_맞춘다()
    {
        // 표에 100.00 으로 보이는 지반고 99.997 — 풍화암이 지표에 드러나 100 을 넣음
        var pr = new List<(int Layer, double From, double To)>();
        Same(new[] { 99.997, 90 }, StrataClean.Row(Gl, new[] { 100.0, 90 }, 2, 99.997, null, pr));
        Assert.Empty(pr);
        Same(new[] { 99.99, 90 }, StrataClean.Row(Gl, new[] { 100.0, 90 }, 2, 99.99, null, pr));   // 1 cm 는 센다
        Assert.Single(pr);
    }

    [Fact]
    public void 모델이_버리는_공은_없는_층_판정과_알림에서_뺀다()
    {
        // BH4 는 지반고를 못 읽음(모델이 버린다) — 혼자 보통암 85 를 넣었어도 보통암은 «이 현장에 없는 층»이다
        var p = Plan(Gl, Rocks, B(0, 100, 95, 90, N, 80), B(1, 100, 95, 90, N, 80), B(2, 100, 95, 90, N, 80), B(3, N, 95, 96, 85, 80));
        Assert.Equal(new[] { false, false, true, false }, p.Clean.Unused);
        Assert.Equal(0, p.Clean.Filled);
        Assert.Empty(p.Clean.Pressed);
        Assert.DoesNotContain("눌러", p.Note);
    }

    [Fact]
    public void 이름을_비운_층은_열_머리와_같은_이름으로_만든다()
    {
        var layers = new[] { Rocks[0], new StrataTable.Layer("  ", RockClass.Soft), Rocks[2], Rocks[3] };
        var p = Plan(Gl, layers, B(0, 100, 95, 90, 85, 80));
        Assert.Equal(new[] { "토사", "풍화암", "층2", "보통암", "경암" }, p.Defs.Select(d => d.Name));
    }

    [Fact]
    public void 칸_수가_층과_안_맞으면_만들지_않는다()
    {
        var p = StrataTable.Build(Gl, Rocks, new[] { new StrataTable.Bore("BH1", 0, 0, 100, N, new[] { 95.0, 90 }) }, out string why);
        Assert.Null(p);
        Assert.Contains("BH1", why);
        Assert.Null(StrataTable.Build(Gl, Rocks, Array.Empty<StrataTable.Bore>(), out why));
        Assert.Equal("보링공 없음", why);
    }

    [Fact]
    public void 지하수위_값의_뜻은_방식을_따른다()
    {
        var b = new StrataTable.Bore("BH1", 0, 0, 100, 97, new[] { 95.0, 90, 85, 80 });
        Assert.Equal(WaterInput.Elevation, Plan(Gl, Rocks, b).Water);
        Assert.Equal(97.0, Plan(Gl, Rocks, b).Logs[0].WaterDepth);
        var t = new StrataTable.Bore("BH1", 0, 0, 100, 3, new[] { 1.0, 2, 3, N, N, N });
        Assert.Equal(WaterInput.Depth, Plan(Th, Six, t).Water);
    }

    // ── 수량 — 없는 층이 있어도 안 새고 안 겹친다 ─────────────────────────────

    [Fact]
    public void 가운데_층이_없어도_층별_절토의_합이_전체와_같다()
    {
        double[] row = { 95, 90, N, 80 };
        var p = Plan(Gl, Rocks, B(0, 100, row), B(1, 100, row), B(2, 100, row));
        var top = Tops(p, 0, 0, 100);
        double[] x = { 0, 10 }, g = { 100, 100 }, plan = { 0, 0 };   // 지표 100 → 계획 0 · 폭 10 m
        var bands = new List<StrataQuantity.Band>();
        for (int i = 0; i < p.Defs.Count; i++)
            if (p.Make[i]) bands.Add(new StrataQuantity.Band(p.Defs[i].Bucket, x, new[] { top[i], top[i] }));   // 안 만든 면은 띠도 없다
        var led = new QtyLedger();
        StrataQuantity.Accumulate(led, x, g, x, plan, null!, null!, bands, null!, null!);
        Assert.Equal(50.0, led.Get(QtyKey.OfCut(RockClass.Soil)), 6);         // 100 ~ 95
        Assert.Equal(50.0, led.Get(QtyKey.OfCut(RockClass.Weathered)), 6);    // 95 ~ 90
        Assert.Equal(100.0, led.Get(QtyKey.OfCut(RockClass.Soft)), 6);        // 90 ~ 80(보통암이 없어 경암까지)
        Assert.True(double.IsNaN(led.Get(QtyKey.OfCut(RockClass.Medium))));   // 보통암 줄은 안 선다
        Assert.Equal(800.0, led.Get(QtyKey.OfCut(RockClass.Hard)), 6);        // 80 ~ 0
        double sum = led.Keys.Where(k => k.Kind == QtyKeyKind.Cut).Select(led.Get).Where(v => !double.IsNaN(v)).Sum();
        Assert.Equal(1000.0, sum, 6);
    }

    // ── 아무 값이나 넣어도 지켜지는 것 ────────────────────────────────────────

    [Fact]
    public void 아무_값이나_넣어도_다듬은_값은_차례가_맞다()
    {
        var rnd = new Random(1129);
        for (int t = 0; t < 20000; t++)
        {
            int n = rnd.Next(1, 7);
            double gl = rnd.Next(5) == 0 ? N : 90 + rnd.NextDouble() * 20;
            var v = new double[n];
            for (int i = 0; i < n; i++) v[i] = rnd.Next(3) == 0 ? N : Math.Round(80 + rnd.NextDouble() * 30, 1);
            int last = Array.FindLastIndex(v, double.IsFinite);

            var r = StrataClean.Row(Gl, v, n, gl);
            double cap = double.IsFinite(gl) ? gl : double.PositiveInfinity;
            bool valid = true;   // 넣은 값이 처음부터 맞는가(지반 이하 · 내려가는 차례)
            for (int i = 0; i < n; i++)
            {
                if (i > last) { Assert.True(double.IsNaN(r[i]), "맨 뒤 빈칸은 모름으로 남는다"); continue; }
                Assert.True(double.IsFinite(r[i]), "값의 앞 · 사이에는 모름이 안 남는다");
                Assert.True(r[i] <= cap + 1e-9, $"위(또는 지반)보다 높다 — {r[i]} > {cap}");
                if (double.IsFinite(v[i])) { Assert.True(r[i] <= v[i] + 1e-9, "넣은 값보다 올라가지 않는다"); if (v[i] > cap + 1e-9) valid = false; }
                cap = r[i];
            }
            if (valid) for (int i = 0; i <= last; i++) if (double.IsFinite(v[i])) Assert.Equal(v[i], r[i]);   // 맞는 값은 한 자리도 안 건드린다

            var th = StrataClean.Row(Th, v.Select(z => double.IsNaN(z) ? N : z - 95).ToArray(), n, gl);
            for (int i = 0; i < n; i++)
            {
                if (i > last) { Assert.True(double.IsNaN(th[i])); continue; }
                Assert.True(th[i] >= 0);
                if (double.IsFinite(v[i]) && v[i] - 95 >= 0) Assert.Equal(v[i] - 95, th[i]);
            }
        }
    }
}
