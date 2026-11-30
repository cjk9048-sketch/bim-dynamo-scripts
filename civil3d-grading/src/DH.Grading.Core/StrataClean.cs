using System;
using System.Collections.Generic;

namespace DH.Grading.Core;

/// <summary>★★★[JACK 1129 «부지정지 창 고쳐»] <b>지층 창의 표 값을 모델에 넘기기 전에 다듬는다 — 빈칸의 뜻을 여기 한 곳에서 정한다.</b>
///
/// <para><b>무엇이 틀렸나</b>(1128 관로 지층 창 검토가 같은 모델을 따라가다 찾음 · 공 3 · 지반 100).
/// 층별 GL값에서 <c>[풍화암 95 · 연암 90 · 빈칸 · 경암 80]</c>을 넣으면 보통암 · 경암 면이 <b>안 만들어졌다</b>(경암 80이 버려짐).
/// <c>[빈칸 · 연암 90 · 보통암 85 · 경암 80]</c>이면 풍화암 · 연암 면이 없고 보통암 면이 <b>95</b>에 섰다(맞는 값 85).
/// 빈칸(<c>NaN</c>)이 <see cref="StrataInput.FromRockTops"/>의 뺄셈을 타고 <b>아래 층 두께까지</b> 모른다로 만들었고,
/// 모델은 «표고를 낼 수 있는 공 0개 → 두께로 물러남»으로 받아 직전 경계에서 두께만큼 내렸다. 알림은 없었다.</para>
///
/// <para><b>빈칸의 뜻</b>(시추는 위에서 아래로 뚫는다):</para>
/// <list type="number">
/// <item>값의 <b>앞 · 사이</b> 빈칸 = <b>그 공에는 그 층이 없다</b> — 뚫고 지나간 자리를 모를 수는 없다.
///   층별 GL값이면 바로 아래 층의 상단과 같게(두께 0) · 층별 두께면 0.</item>
/// <item><b>맨 뒤</b> 빈칸 = <b>모른다</b>(시추가 거기까지 안 갔다) — <c>NaN</c>으로 두고 이웃 공의 값으로 잇는다(종전 그대로).</item>
/// <item>층별 GL값: 지반 · 위층보다 <b>높은</b> 상단은 그 높이로 눌러 내린다 — 그대로 두면 두께가 0에서 잘리면서
///   아래 층이 그만큼씩 밀린다(<c>[95 · 96 · 90]</c> → 90이 89로). 층별 두께: 음수는 0. <b>고친 칸은 세어 알린다.</b></item>
/// </list>
///
/// <para><b>모델(<see cref="StrataModel"/>)의 뜻은 안 바꾼다</b> — 모델에서 <c>NaN</c>은 여전히 «모른다 → 이웃 공에서 끌어온다»다
/// (하니스 S91 ②가 그것을 지킨다). 바뀐 것은 <b>창이 넘기는 값</b>이다.
/// 관로 애드인(DH.Pipe)의 <c>BoreData.Clean</c>과 <b>같은 규칙</b>이다(1128 검토 통과).</para></summary>
public static class StrataClean
{
    /// <summary>같은 높이로 볼 차이(m) — 이보다 조금 높은 것은 누르지 않는다(소수 셈 끝자리).</summary>
    public const double Eps = 1e-9;

    /// <summary>★[검토 1130 · 보통] 지반보다 이만큼(m)까지 높은 첫 암선은 <b>말없이</b> 지반에 맞춘다.
    /// <para>표의 지반고는 둘째 자리까지 보인다 — 원지반에서 읽은 99.997을 보고 100을 넣으면 3 mm 높다.
    /// 그것을 세면 «100 → 100 눌러 내림»이라는 틀린 경고가 뜬다. 보이는 자릿수의 반(5 mm) 안은 같은 값으로 본다.</para></summary>
    public const double GroundTol = 0.005;

    /// <summary>공 하나의 층 값을 다듬는다.</summary>
    /// <param name="v">표에 넣은 값 — 층별 GL값이면 암층 상단 표고 · 층별 두께면 두께. 빈칸 = <c>NaN</c>. 층 수보다 짧으면 모자란 칸은 빈칸.</param>
    /// <param name="layerCount">층 수 — 돌려주는 배열의 길이.</param>
    /// <param name="gl">그 공의 지반고. 모르면 <c>NaN</c> — 지반으로 누르는 것만 건너뛴다.</param>
    /// <param name="filled">«없는 층»으로 채운 칸(층 번호).</param>
    /// <param name="pressed">눌러 내린 칸 — 층 번호 · 넣은 값 · 고친 값.</param>
    public static double[] Row(StrataHeightMode mode, IReadOnlyList<double>? v, int layerCount, double gl,
                               List<int>? filled = null, List<(int Layer, double From, double To)>? pressed = null)
    {
        int n = Math.Max(0, layerCount), last = -1;
        var r = new double[n];
        for (int i = 0; i < n; i++)
        {
            double x = v != null && i < v.Count ? v[i] : double.NaN;
            r[i] = double.IsFinite(x) ? x : double.NaN;
            if (!double.IsNaN(r[i])) last = i;
        }

        if (mode == StrataHeightMode.Thickness)
        {
            for (int i = 0; i <= last; i++)
            {
                if (double.IsNaN(r[i])) { r[i] = 0; filled?.Add(i); }
                else if (r[i] < 0) { pressed?.Add((i, r[i], 0)); r[i] = 0; }
            }
            return r;
        }

        // 층별 GL값 — ① 앞 · 사이 빈칸을 바로 아래 값으로(아래에서 위로) ② 위에서 아래로 훑으며 지반 · 위층보다 높은 것을 누른다
        var fill = new bool[n];
        for (int i = last - 1; i >= 0; i--)
            if (double.IsNaN(r[i])) { r[i] = r[i + 1]; fill[i] = true; }
        bool hasGl = double.IsFinite(gl);
        double cap = hasGl ? gl : double.PositiveInfinity;
        for (int i = 0; i <= last; i++)
        {
            if (r[i] > cap + Eps)
            {
                // 채운 칸은 «넣은 값»이 없다 — 그 아래 넣은 칸에서 한 번만 센다
                // 지반에 걸린 칸이 지반보다 5 mm 안으로 높은 것은 표시 자릿수 차이 — 맞추되 세지 않는다
                bool tiny = hasGl && cap == gl && r[i] - cap <= GroundTol;
                if (!fill[i] && !tiny) pressed?.Add((i, r[i], cap));
                r[i] = cap;
            }
            cap = r[i];
            if (fill[i]) filled?.Add(i);
        }
        return r;
    }

    /// <summary>표 한 벌을 다듬은 결과.</summary>
    public sealed class Result
    {
        /// <summary>공마다 다듬은 값(층 수만큼 · 모르면 <c>NaN</c>).</summary>
        public List<double[]> Rows { get; } = new();

        /// <summary>층마다 — <b>모든 공이 비웠고 그 아래 층에는 값이 있다</b> = 이 현장에 없는 층.
        /// <para>그런 층은 어느 공에서나 두께 0이라 그 면이 아래 층 면과 <b>똑같다</b> — 만들면 종단 · 횡단에 선 둘이 겹친다.
        /// 그래서 지층면을 만들지 않는다(층 번호 · 색은 그대로 — 번호가 하나 빌 뿐이다).</para>
        /// <para>맨 뒤에서 모두 비운 층은 여기 안 든다 — 종전 그대로다(층별 두께면 마지막 값 바로 다음 층의 면은 선다).</para></summary>
        public bool[] Unused { get; internal set; } = Array.Empty<bool>();

        /// <summary>«없는 층»으로 채운 칸 수 — <see cref="Unused"/> 층의 칸은 빼고 센다(그 층은 따로 알린다).</summary>
        public int Filled { get; internal set; }

        /// <summary>눌러 내린 칸 — 공 번호 · 층 번호 · 넣은 값 · 고친 값.</summary>
        public List<(int Bore, int Layer, double From, double To)> Pressed { get; } = new();
    }

    /// <summary>표 한 벌(공 × 층)을 다듬는다.</summary>
    /// <param name="gls">공마다 지반고 — 모르면 <c>NaN</c>. 모자라면 모른다로 본다.</param>
    /// <param name="counted">★[검토 1130 · 낮음] 공마다 <b>모델이 쓰는 공인가</b>(지반고 · 좌표가 있다). 안 주면 전부 쓴다.
    /// <para>모델이 버리는 공은 «없는 층» 판정과 알림 셈에서 뺀다 — 버려질 공 하나가 값을 넣었다고 면을 만들면
    /// 그 면이 아래 층 면과 통째로 겹친다. 값 다듬기는 그 공에도 한다(미리보기가 같은 값을 본다).</para></param>
    public static Result Table(StrataHeightMode mode, int layerCount,
                               IReadOnlyList<IReadOnlyList<double>?>? rows, IReadOnlyList<double>? gls,
                               IReadOnlyList<bool>? counted = null)
    {
        bool Use(int b) => counted == null || b >= counted.Count || counted[b];
        int n = Math.Max(0, layerCount);
        var res = new Result();
        var any = new bool[n];      // 그 층에 값을 넣은 공이 하나라도 있나
        int maxLast = -1;           // 값이 있는 가장 아래 층
        for (int b = 0; rows != null && b < rows.Count; b++)
        {
            var v = rows[b];
            if (!Use(b)) continue;
            for (int i = 0; v != null && i < n && i < v.Count; i++)
                if (double.IsFinite(v[i])) { any[i] = true; if (i > maxLast) maxLast = i; }
        }

        var unused = new bool[n];
        for (int i = 0; i < n; i++) unused[i] = !any[i] && i < maxLast;
        res.Unused = unused;

        for (int b = 0; rows != null && b < rows.Count; b++)
        {
            var fl = new List<int>();
            var pr = new List<(int Layer, double From, double To)>();
            double gl = gls != null && b < gls.Count ? gls[b] : double.NaN;
            res.Rows.Add(Row(mode, rows[b], n, gl, fl, pr));
            if (!Use(b)) continue;
            foreach (int i in fl) if (!unused[i]) res.Filled++;
            foreach (var p in pr) res.Pressed.Add((b, p.Layer, p.From, p.To));
        }
        return res;
    }
}

/// <summary>★★★[JACK 1129] <b>지층 창의 표 한 벌 → 모델에 넣을 것</b> — [확인]이 하던 셈을 창(WPF) 밖으로 옮겼다.
/// <para>창 안에 있으면 <b>AutoCAD를 켜야만</b> 확인된다. 여기 두면 도면 없이 잰다(Core 시험 <c>StrataCleanTests</c>).</para></summary>
public static class StrataTable
{
    /// <summary>층 한 줄 — 도면표시이름 · 수량 분류.</summary>
    public readonly record struct Layer(string Name, RockClass Rock);

    /// <summary>보링공 한 줄 — 표 값 그대로(빈칸 = <c>NaN</c>).</summary>
    /// <param name="Water">지하수위 — 층별 GL값이면 표고 · 층별 두께면 심도.</param>
    /// <param name="V">층마다 넣은 값 — 층별 GL값이면 암층 상단 표고 · 층별 두께면 두께.</param>
    public readonly record struct Bore(string Name, double X, double Y, double Gl, double Water, IReadOnlyList<double> V);

    /// <summary>모델과 지층면 만들기에 넘길 것.</summary>
    public sealed class Plan
    {
        /// <summary>층 정의 — 층별 GL값이면 <b>토사가 맨 앞에 저절로</b> 하나 더 있다.</summary>
        public List<StratumDef> Defs { get; internal set; } = new();
        public List<BoreLog> Logs { get; } = new();
        /// <summary>층마다 도면에 그릴까 — 암층만 그린다.</summary>
        public List<bool> Shows { get; } = new();
        /// <summary>층마다 지층면을 만들까 — 이 현장에 없는 층(<see cref="StrataClean.Result.Unused"/>)은 안 만든다.</summary>
        public List<bool> Make { get; } = new();
        /// <summary>지하수위 칸에 넣은 값의 뜻.</summary>
        public WaterInput Water { get; internal set; }
        public StrataClean.Result Clean { get; internal set; } = new();
        /// <summary>화면 알림에 덧붙일 글 — 다듬은 것이 없으면 빈 글.</summary>
        public string Note { get; internal set; } = "";
        /// <summary>진단 기록 — 값이 바뀐 공마다 한 줄.</summary>
        public List<string> Log { get; } = new();
    }

    /// <summary>층 이름 — 비웠으면 화면 열 머리와 같은 <c>층N</c>.
    /// <para>종전엔 이름을 비운 층을 목록에서 뺐는데 값 칸은 그대로라 <b>칸 수가 안 맞아 [확인]이 늘 거절</b>됐다.</para></summary>
    public static string LayerName(string? name, int index) =>
        string.IsNullOrWhiteSpace(name) ? $"층{index + 1}" : name;

    /// <summary>표를 모델 입력으로 옮긴다. 못 옮기면 <paramref name="why"/>에 까닭을 적고 <c>null</c>.</summary>
    public static Plan? Build(StrataHeightMode mode, IReadOnlyList<Layer>? layers, IReadOnlyList<Bore>? bores, out string why)
    {
        why = "";
        if (layers == null || layers.Count == 0) { why = "층 없음"; return null; }
        if (bores == null || bores.Count == 0) { why = "보링공 없음"; return null; }
        int n = layers.Count;
        // ★두께가 층과 짝이 맞는가 — 어긋난 채 만들면 값이 엉뚱한 층에 붙는다(StrataEdit.Aligned와 같은 물음)
        foreach (var b in bores)
            if (b.V == null || b.V.Count != n)
            { why = $"{b.Name} 값 칸 {(b.V?.Count ?? 0)}개 ≠ 층 {n}개"; return null; }

        var names = new string[n];
        for (int i = 0; i < n; i++) names[i] = LayerName(layers[i].Name, i);
        var rows = new List<IReadOnlyList<double>>(bores.Count);
        var gls = new List<double>(bores.Count);
        var counted = new List<bool>(bores.Count);   // StrataModel.Build가 받는 공과 같은 물음
        foreach (var b in bores)
        {
            rows.Add(b.V); gls.Add(b.Gl);
            counted.Add(!double.IsNaN(b.Gl) && !double.IsNaN(b.X) && !double.IsNaN(b.Y));
        }

        var plan = new Plan
        {
            Clean = StrataClean.Table(mode, n, rows, gls, counted),
            Water = mode == StrataHeightMode.Elevation ? WaterInput.Elevation : WaterInput.Depth,
        };
        var cl = plan.Clean;

        if (mode == StrataHeightMode.Elevation)
        {
            var rocks = new List<(string Name, RockClass Rock)>(n);
            for (int i = 0; i < n; i++) rocks.Add((names[i], layers[i].Rock));
            if (!StrataInput.FromRockTops(rocks, cl.Rows, gls, out var defs, out var th, out string cw)) { why = cw; return null; }
            plan.Defs = defs;
            for (int b = 0; b < bores.Count; b++)
                plan.Logs.Add(new BoreLog(bores[b].Name, bores[b].X, bores[b].Y, bores[b].Gl, th[b], bores[b].Water));
            // ★토사는 도면에 안 그린다 — 그 상단이 곧 원지반이다. 암층만 그린다.
            plan.Shows.Add(false); plan.Make.Add(true);
            for (int i = 0; i < n; i++) { plan.Shows.Add(true); plan.Make.Add(!cl.Unused[i]); }
        }
        else
        {
            for (int i = 0; i < n; i++)
            {
                plan.Defs.Add(new StratumDef(names[i], layers[i].Rock, InterpMode.Thickness));
                plan.Shows.Add(layers[i].Rock != RockClass.Soil);
                plan.Make.Add(!cl.Unused[i]);
            }
            for (int b = 0; b < bores.Count; b++)
                plan.Logs.Add(new BoreLog(bores[b].Name, bores[b].X, bores[b].Y, bores[b].Gl, cl.Rows[b], bores[b].Water));
        }

        // ── 알림 — 다듬은 것은 말한다(조용히 고치지 않는다)
        var parts = new List<string>();
        var gone = new List<string>();
        for (int i = 0; i < n; i++) if (cl.Unused[i]) gone.Add(names[i]);
        if (gone.Count > 0) parts.Add($"{string.Join(" · ", gone)} 값 없음 → 지층면 생략");
        if (cl.Filled > 0) parts.Add($"앞 · 사이 빈칸 {cl.Filled}칸 = 없는 층");
        if (cl.Pressed.Count > 0)
        {
            var c = cl.Pressed[0];
            parts.Add(mode == StrataHeightMode.Elevation
                ? $"⚠높은 값 {cl.Pressed.Count}칸 눌러 내림({bores[c.Bore].Name} {names[c.Layer]} {Num(c.From)} → {Num(c.To)})"
                : $"⚠음수 {cl.Pressed.Count}칸 → 0({bores[c.Bore].Name} {names[c.Layer]})");
        }
        plan.Note = string.Join(" · ", parts);

        // ── 진단 기록 — 값이 바뀐 공만
        for (int b = 0; b < bores.Count; b++)
        {
            bool diff = false;
            for (int i = 0; i < n && !diff; i++)
            {
                double a = bores[b].V[i], z = cl.Rows[b][i];
                if (double.IsFinite(a) != double.IsFinite(z) || (double.IsFinite(a) && Math.Abs(a - z) > Eps0)) diff = true;
            }
            if (!diff) continue;
            plan.Log.Add($"{bores[b].Name} 넣은 값 [{Join(bores[b].V)}] → 쓴 값 [{Join(cl.Rows[b])}]");
        }
        foreach (var p in cl.Pressed)
            plan.Log.Add($"{bores[p.Bore].Name} {names[p.Layer]} {Num(p.From)} → {Num(p.To)} 눌러 내림");
        if (gone.Count > 0) plan.Log.Add($"모든 공이 비운 층(아래 층에 값 있음) — 면 안 만듦: {string.Join(" · ", gone)}");
        return plan;
    }

    private const double Eps0 = 1e-12;

    private static string Num(double v) =>
        double.IsFinite(v) ? v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "-";

    private static string Join(IReadOnlyList<double> v)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < v.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(Num(v[i])); }
        return sb.ToString();
    }
}
