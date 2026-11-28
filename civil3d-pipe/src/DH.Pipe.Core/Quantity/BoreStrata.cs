using DH.Grading.Core;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Quantity;

/// <summary>
/// 관로 지층 창의 보링공 자료 → 층 경계. 잇는 식은 부지정지의 지층 모델(<see cref="StrataModel"/> — 파일 연결)을 그대로 쓴다:
/// 가까운 공일수록 크게 치는 가중 평균(역거리 제곱) · 층별 GL값은 표고로 잇되 그 층의 표고를 낼 수 있는 공이 셋 미만이면 두께로 원지반에서 내림 ·
/// 층별 두께는 두께를 이어 원지반에서 내림 · 위층을 뚫고 올라온 경계는 눌러 내림 · 지하수위는 심도로 이어 원지반에서 내림.
/// 부지정지는 이 모델로 격자 지표면(«DH_지층_n»)을 만들어 두고 읽지만, 관로는 단면 선과 노선의 점에서 **바로** 잰다 —
/// 긴 노선에서 격자 칸이 커져 지층선이 뭉개지는 일이 없다.
/// </summary>
public sealed class BoreStrata
{
    private readonly StrataModel _m;
    private readonly bool[] _show;
    private readonly bool[] _has;
    private readonly int _n;

    /// <summary>쓰인 보링공 수.</summary>
    public int Holes => _m.Logs.Count;
    /// <summary>층 이름(위에서 아래 — 층별 GL값이면 맨 앞에 저절로 생긴 «토사»).</summary>
    public IReadOnlyList<string> Names { get; }
    /// <summary>층의 수량 분류(0 토사 … 4 경암).</summary>
    public IReadOnlyList<int> Rocks { get; }
    /// <summary>값이 있어 실제로 생긴 층인지(비워 둔 층 · 어느 공에서도 두께가 없는 층은 없다).</summary>
    public IReadOnlyList<bool> Has => _has;
    /// <summary>
    /// 층 값이 있는가(맨 위 층 말고 하나라도). 없으면(지하수위만 넣은 보링공) 층은 이 모델이 정하지 않는다 —
    /// 지층면 · 땅속 값이 그대로 쓰인다. 층이 있을 때만 그것들을 갈음한다(1128 검토 높음: 수위만 넣었는데 전부 토사가 되던 것).
    /// </summary>
    public bool HasLayers { get; }
    /// <summary>지하수위 값이 있는가. 있으면 지하수위 면 · 땅속 값의 수위를 갈음한다.</summary>
    public bool HasWater { get; }
    /// <summary>넣은 값 가운데 지반 · 위층보다 높아 눌러 내린 칸 수(층별 GL값) · 음수라 0 으로 본 칸 수(층별 두께).</summary>
    public int Pressed { get; }
    /// <summary>만들 때의 알림(버린 공 …). 없으면 빈 글.</summary>
    public string BuildNote { get; }
    /// <summary>어떻게 이었는지 — 부지정지 모델이 적은 글 그대로(기록용 · 비워 둔 층도 «물러섰다»고 센다).</summary>
    public string How { get; }
    /// <summary>
    /// 층별 GL값인데 그 층의 상단 표고를 낼 수 있는 공이 셋 미만이라 «두께로 원지반에서 내린» 층들(값이 있는 층만).
    /// 공이 하나면 표고로 이을 상대가 없어 온 노선이 수평이 되기 때문 — 지형과 나란한 면으로 물러선다(부지정지와 같다).
    /// </summary>
    public IReadOnlyList<string> FewHoles { get; }
    /// <summary>위층을 뚫고 올라와 눌러 내린 자리 수 · 가장 크게 누른 폭(m) — <see cref="ResetCount"/> 뒤로 잰 것.</summary>
    public int Fixed { get; private set; }
    public double FixedMax { get; private set; }
    public void ResetCount() { Fixed = 0; FixedMax = 0; }

    private BoreStrata(StrataModel m, List<bool> shows, string note, int pressed)
    {
        Pressed = pressed;
        _m = m;
        _n = m.Defs.Count;
        _show = new bool[_n];
        for (int i = 0; i < _n; i++) _show[i] = i < shows.Count ? shows[i] : true;
        Names = m.Defs.Select(d => d.Name).ToList();
        Rocks = m.Defs.Select(d => (int)d.Bucket).ToList();
        BuildNote = note;
        How = m.HowNote.Replace("<b>", "").Replace("</b>", "").Replace("<u>", "").Replace("</u>", "");
        // 층이 있는가: 값이 있는 공이 하나라도 있으면 어디서나 값이 나오고, 없으면 어디서나 «모름» — 자리와 무관하므로 한 번만 본다
        var p = m.Logs[0];
        var col = m.At(p.X, p.Y, p.Gl);
        // 층 j 가 있다 = 그 윗면(바로 위 층의 바닥)이 정해진다. 다만 어느 공에서도 두께가 0 인 층(모든 공이 그 칸을 비워 «없는 층»으로 다듬어진 것)은
        // 없는 층으로 친다 — 아래 층과 같은 선이 겹쳐 그려지지 않게. 수량은 달라지지 않는다(두께가 0 이다).
        _has = new bool[_n];
        for (int j = 0; j < _n; j++)
        {
            _has[j] = j == 0 || !double.IsNaN(col.Bottom[j - 1]);
            if (j == 0 || !_has[j]) continue;
            bool any = false, thick = false;
            foreach (var b in m.Logs)
            {
                double t = b.Thickness[j];
                if (!double.IsNaN(t)) { any = true; if (t > 1e-9) thick = true; }
                else if (!double.IsNaN(b.Thickness[j - 1])) thick = true;      // 윗면은 아는데 바닥을 모른다 = 그 공에서는 이 층이 아래로 이어진다
            }
            if (any && !thick) _has[j] = false;
        }
        HasLayers = _has.Skip(1).Any(x => x);
        HasWater = !double.IsNaN(col.Water);
        // 층 j 의 윗면 = (j − 1)번 층의 바닥 — 그 표고를 낼 수 있는 공 = 맨 위부터 그 층까지 두께를 다 아는 공
        var few = new List<string>();
        for (int j = 1; j < _n; j++)
        {
            if (!_has[j] || m.Defs[j - 1].Mode != InterpMode.Elevation) continue;
            int can = m.Logs.Count(b => b.Thickness.Take(j).All(v => !double.IsNaN(v)));
            if (can > 0 && can < Strata.MinAreaLogs) few.Add(Names[j]);
        }
        FewHoles = few;
    }

    /// <summary>모델을 만든다. 못 만들면 null — 까닭은 why.</summary>
    /// <param name="groundAt">그 자리의 원지반 표고(범위 밖이면 null).</param>
    public static BoreStrata? Build(BoreData d, Func<double, double, double?> groundAt, out string why)
    {
        why = "";
        // 이름을 비운 층은 뺀다(그 칸의 값도 함께)
        var idx = Enumerable.Range(0, d.Layers.Count).Where(i => !string.IsNullOrWhiteSpace(d.Layers[i].Name)).ToList();
        if (idx.Count == 0) { why = "층 없음"; return null; }
        if (d.Holes.Count == 0) { why = "보링공 없음"; return null; }
        static RockClass Rc(int rock) => (RockClass)Math.Clamp(rock, 0, 4);
        var gls = d.Holes.Select(h => groundAt(h.X, h.Y) ?? double.NaN).ToList();
        // 공마다 값을 다듬는다(앞 · 사이 빈칸 = 없는 층 · 맨 뒤 빈칸 = 모름 · 지반/위층보다 높은 암선은 누름) — BoreData.Clean
        int pressed = 0;
        var vals = new List<double[]>();
        for (int k = 0; k < d.Holes.Count; k++)
        {
            var all = d.Clean(d.Holes[k], double.IsNaN(gls[k]) ? null : gls[k], out int p);
            if (!double.IsNaN(gls[k])) pressed += p;                       // 버려질 공(원지반 밖)의 것은 세지 않는다
            vals.Add(idx.Select(i => all[i]).ToArray());
        }
        double Water(BoreHole h) => h.Water.HasValue && double.IsFinite(h.Water.Value) ? h.Water.Value : double.NaN;
        List<StratumDef> defs;
        List<bool> shows;
        var logs = new List<BoreLog>();
        if (!d.ByThickness)
        {
            // 층별 GL값: 넣은 값 = 암층의 상단 표고 → 모델이 쓰는 두께로 옮기고(부지정지의 그 셈 그대로), 지표 ~ 첫 암선은 저절로 «토사»
            var rocks = idx.Select(i => (d.Layers[i].Name.Trim(), Rc(d.Layers[i].Rock))).ToList();
            if (!StrataInput.FromRockTops(rocks, vals, gls, out defs, out var th, out string cw)) { why = cw; return null; }
            for (int i = 0; i < d.Holes.Count; i++)
                logs.Add(new BoreLog(d.Holes[i].Name, d.Holes[i].X, d.Holes[i].Y, gls[i], th[i], Water(d.Holes[i])));
            shows = new List<bool> { false };
            shows.AddRange(rocks.Select(_ => true));
        }
        else
        {
            defs = idx.Select(i => new StratumDef(d.Layers[i].Name.Trim(), Rc(d.Layers[i].Rock), InterpMode.Thickness)).ToList();
            shows = defs.Select(x => x.Bucket != RockClass.Soil).ToList();          // 암층만 선을 그린다(수량에는 다 쓴다)
            for (int i = 0; i < d.Holes.Count; i++)
                logs.Add(new BoreLog(d.Holes[i].Name, d.Holes[i].X, d.Holes[i].Y, gls[i], vals[i], Water(d.Holes[i])));
        }
        var model = StrataModel.Build(defs, logs, out string mw, d.ByThickness ? WaterInput.Depth : WaterInput.Elevation);
        if (model == null) { why = mw; return null; }
        why = mw;                                            // 만들었어도 알릴 것(버린 공)이 있으면 적혀 있다
        var res = new BoreStrata(model, shows, mw, pressed);
        if (!res.HasWater && !res.HasLayers) { why = "보링공에 넣은 값 없음"; return null; }
        return res;
    }

    /// <summary>한 자리의 층 윗면 표고(층 0 = 지반 · 비운 층은 바로 위 경계와 같다) · 지하수위(없으면 NaN).</summary>
    public void TopsAt(double x, double y, double ground, double[] tops, out double water)
    {
        var col = _m.At(x, y, ground);
        if (col.Fixed.Count > 0)
        {
            Fixed++;
            foreach (var f in col.Fixed) FixedMax = Math.Max(FixedMax, f.Drop);
        }
        double prev = ground;
        for (int j = 0; j < _n; j++)
        {
            tops[j] = prev;
            if (!double.IsNaN(col.Bottom[j])) prev = col.Bottom[j];
        }
        water = col.Water;
    }

    /// <summary>선의 꼭짓점 + step 마다의 자리(꺾이는 곳을 놓치지 않고 · 그 사이는 촘촘히).</summary>
    private static List<double> Samples(Pl line, double step)
    {
        var xs = new List<double>();
        foreach (var p in line.Points()) xs.Add(p.X);
        for (double x = Math.Ceiling(line.X0 / step) * step; x < line.X1; x += step) if (x > line.X0) xs.Add(x);
        xs.Sort();
        var uniq = new List<double>();
        foreach (double x in xs) if (uniq.Count == 0 || x - uniq[^1] > 1e-6) uniq.Add(x);
        return uniq;
    }

    /// <summary>
    /// 단면 선(a → b · 길이 2 × half)을 따라 뜬 층 선 · 지하수위선. ground = 그 단면의 지반선(가로 = 가운데에서 잰 거리).
    /// 첫 층은 지반과 같은 선이다(선은 안 그리고 수량에만 쓴다). 층 값이 없는 모델(<see cref="HasLayers"/> = false)은 층을 주지 않는다.
    /// </summary>
    public (List<StrataLine> Layers, Pl? Water) Section(P2 a, P2 b, double half, Pl ground)
    {
        var tops = new double[_n];
        var pts = new List<(double, double)>[_n];
        for (int j = 0; j < _n; j++) pts[j] = new List<(double, double)>();
        var wpts = new List<(double, double)>();
        foreach (double x in Samples(ground, 1.0))
        {
            double t = (x + half) / (2 * half);
            TopsAt(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, ground.At(x), tops, out double w);
            for (int j = 1; j < _n; j++) if (_has[j]) pts[j].Add((x, tops[j]));
            if (!double.IsNaN(w)) wpts.Add((x, w));
        }
        var res = new List<StrataLine>();
        if (HasLayers)
        {
            res.Add(new StrataLine { Name = Names[0], Rock = Rocks[0], Show = false, Top = ground });
            for (int j = 1; j < _n; j++)
                if (_has[j] && pts[j].Count >= 2) res.Add(new StrataLine { Name = Names[j], Rock = Rocks[j], Show = _show[j], Top = Pl.From(pts[j]) });
        }
        return (res, wpts.Count >= 2 ? Pl.From(wpts) : null);
    }

    /// <summary>노선을 따라 뜬 층 선(측점 → 윗면 표고) · 지하수위선 — 종단도면의 지층선. ground = 노선의 지반 종단.</summary>
    public (List<(string Name, int Rock, bool Show, Pl Top)> Layers, Pl? Water) Along(PlanLine plan, Pl ground, double step = 2.0)
    {
        var tops = new double[_n];
        var pts = new List<(double, double)>[_n];
        for (int j = 0; j < _n; j++) pts[j] = new List<(double, double)>();
        var wpts = new List<(double, double)>();
        foreach (double s in Samples(ground, step))
        {
            var p = plan.PointAt(s);
            TopsAt(p.X, p.Y, ground.At(s), tops, out double w);
            for (int j = 1; j < _n; j++) if (_has[j]) pts[j].Add((s, tops[j]));
            if (!double.IsNaN(w)) wpts.Add((s, w));
        }
        var res = new List<(string, int, bool, Pl)>();
        for (int j = 1; j < _n; j++)
            if (_has[j] && pts[j].Count >= 2) res.Add((Names[j], Rocks[j], _show[j], Pl.From(pts[j])));
        return (res, wpts.Count >= 2 ? Pl.From(wpts) : null);
    }
}
