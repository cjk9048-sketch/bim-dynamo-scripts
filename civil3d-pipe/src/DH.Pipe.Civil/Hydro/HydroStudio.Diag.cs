using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>진단용 관망해석에서 사람이 넣는 값 — 도면에 저장(HydroProject.Diag).</summary>
internal sealed class HydroDiagData
{
    /// <summary>구역 이름 → 유입유량 · 사용량(㎥/월 · 사용량이 0 이면 계량기에 붙인 사용량의 합을 씀) · 평균수압(m · 0 이면 처음 값).</summary>
    public Dictionary<string, HydroDiagZoneIn> Zones { get; set; } = new();
    /// <summary>시설상태계수(ICF) · 한 달의 날수 · 평균수압 처음 값(m). 근거: Dr.Pipe 설명서 48쪽 · 녹화(ICF 4 · ÷ 30 · 수압 50 m).</summary>
    public double Icf { get; set; } = 4;
    public double DaysPerMonth { get; set; } = 30;
    public double DefaultPressure { get; set; } = 50;
    /// <summary>패턴 이름(프로젝트의 패턴 가운데 — 빈 값 = 평탄 1.0).</summary>
    public string UsePattern { get; set; } = "";
    public string LeakPattern { get; set; } = "";
    /// <summary>진단 해석 방식 — 0 누수 미고려 · 1 파열 · 배경누수 반영(기본) · 2 수압 · 누수계수(방출계수).</summary>
    public int RunKind { get; set; } = 1;
    /// <summary>수압 · 누수계수 방식의 누수계수(× 10⁻⁵) · N1.</summary>
    public double LeakCoef { get; set; } = 1.0;
    public double N1 { get; set; } = 1.0;
    /// <summary>수질검사 값(붙여 넣은 글 그대로) · 진단의 그 밖의 넣는 값(이름 → 값).</summary>
    public string WqText { get; set; } = "";
    public Dictionary<string, string> Extra { get; set; } = new();
    /// <summary>
    /// ★[중간 점검 1209 W4] ④ [적용] 때 계량기 수요에 곱한 시간계수(처음 값 1). 구역 사용량은 이 값으로 나눠 요금 사용량으로 되돌린다
    ///   — 전에는 «지금 칸의» 시간계수(저장 안 됨 · 창을 다시 열면 1.0)로 나눠 1.3 으로 적용한 뒤 다시 열면 사용량이 30 % 커져 유수율 · 누수량이 틀렸다.
    ///   ★[독립 검토 19] 비어 있음(null) = 기록 없음(이번 판 전에 적용한 도면) — 1.0 으로 보되 한 번 알린다(전에는 처음 값 1 이라 옛 도면을 구분 못 했다).
    /// </summary>
    public double? UseFactor { get; set; }
}

internal sealed class HydroDiagZoneIn
{
    public double InflowMonth { get; set; }
    public double UseMonth { get; set; }
    public double Pressure { get; set; }
}

// 관망해석 작성기의 한 부분: 진단용 관망해석의 단계(구역분할 → 사용량 · 누수량 → 진단 해석 → 진단 → 종합)
// ★[JACK 1208 «다음 판은 처음부터 끝까지 다 빌드» · «추천안으로 먼저 초안을 만들고 보고 검토해서 하나하나 수정» · «1원칙 = 직관적이고 쉽게»]
//   계산은 DH.Pipe.Core 의 Diag 엔진(Dr.Pipe 설명서 · 유수율 핸드북 · 녹화로 맞춘 식) · 화면은 우리 식(단계마다 단추 하나 → 표 → 줄을 누르면 그 자리로).
//   자료가 없으면 멈추지 않고 «○○ 없음»을 알리고 가진 것만으로 간다.
internal sealed partial class HydroStudio
{
    /// <summary>진단 길의 단계 — 단계 띠에서 일반 단계(① ~ ⑤) 뒤에 붙는다.</summary>
    private static readonly (string Name, string Tip)[] DiagSteps =
    {
        ("⑥ 구역분할", "블록경계로 관 · 계량기 · 사고 · 민원을 블록마다 묶고 현황을 봄"),
        ("⑦ 사용량 · 누수량", "블록마다 유입유량 · 사용량을 넣어 무수수량 · 배경누수 · 파열누수를 나눔"),
        ("⑧ 진단 해석", "누수량을 실은 관망을 해석(사용량 · 배경누수 · 파열누수 + 패턴)"),
        ("⑨ 진단", "수리 · 수질 · 시설 진단"),
        ("⑩ 종합", "구역 · 구간의 개량 우선순위"),
    };
    /// <summary>진단 길의 첫 단계 번호(일반 단계가 0 ~ 4).</summary>
    private const int DiagFirst = 5;

    private DiagSet? _dset;
    private List<DiagZoneStats>? _dstats;
    private DiagLeakResult? _dleak;
    private DiagLoadResult? _dload;
    private string _dnote = "";
    /// <summary>진단 구역 묶기에 쓴 _raw 의 관 번호(DiagPipe.Id = «R번호»).</summary>
    private static string RawId(int i) => "R" + i.ToString(CultureInfo.InvariantCulture);
    private readonly TextBlock _dsum = new() { Foreground = PipeUi.Sub, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };

    private void DiagGo(int step, StackPanel p)
    {
        int k = step - DiagFirst;
        _stepTitle.Text = k >= 0 && k < DiagSteps.Length ? DiagSteps[k].Name : "";
        _dsum.Foreground = PipeUi.Sub;
        switch (k)
        {
            case 0: DiagStepZones(p); break;
            case 1: DiagStepLeak(p); break;
            case 2: DiagStepRun(p); break;
            case 3: DiagStepJudge(p); break;
            case 4: DiagStepTotal(p); break;
        }
    }

    private void ClearList(string title) { _rows.Children.Clear(); _pickedRow = null; _listTitle.Text = title; }

    private static string N(double v, string f = "N1") => v.ToString(f, CultureInfo.InvariantCulture);

    // ───────────────────────────────────────────────────────── 자료 → 진단 엔진
    /// <summary>관의 설치 연도 — 속성 가운데 이름에 «설치» · «준공» · «년도» · «연도» · «일자»가 든 열의 앞 네 자리(1900 ~ 2100). 없으면 0.</summary>
    private static int YearOf(RawPipe q)
    {
        foreach (var kv in q.Props)
        {
            string k = kv.Key;
            if (!(k.Contains("설치") || k.Contains("준공") || k.Contains("년도") || k.Contains("연도") || k.Contains("매설") || k.Contains("IST_YMD", StringComparison.OrdinalIgnoreCase))) continue;
            string v = (kv.Value ?? "").Trim();
            if (v.Length >= 4 && int.TryParse(v.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y) && y >= 1900 && y <= 2100) return y;
        }
        return 0;
    }

    private static string MatOf(RawPipe q) => q.Props.TryGetValue(DbfKey + MatCol, out var m) ? (m ?? "").Trim() : "";

    /// <summary>지금 자료(관 · 계량기 · 시설 · 블록경계)로 구역을 묶는다. 블록경계가 없으면 관망 전체를 구역 하나(«전체»)로 본다 — 자료가 없어도 끝까지 갈 수 있게.</summary>
    /// <summary>[검토 1208 높음] 관망 자료가 바뀌면 진단 결과를 모두 버린다(옛 관 번호로 누수를 싣지 않게). ⑨ · ⑩ 의 결과만 버릴 때는 judgeOnly.</summary>
    private void DiagReset(bool judgeOnly = false)
    {
        if (!judgeOnly)
        {
            _dset = null; _dstats = null; _dleak = null; _dload = null; _dzonePick = -1;
            // Diag3 의 결과 가운데 관 번호 · 해석 관에 묶인 것(조도 보정 묶음 · 직접평가의 관 짝) — 붙여 넣은 글(Extra)은 그대로 두고 다시 셈
            _jCal = null; _jCalGroups = null; _jCalBuilt = null; _jCalView = 0; _jDirect = null; _jDirectText = "";
        }
        _dUseKey = double.NaN;
        _jHyd = null; _jHydRes = null; _jQty = null; _jAssets = null; _jSegs = null; _jSegScores = null; _jPipeScores = null; _jPhys = null; _jBreak = null;
        _tArea = null; _tLine = null; _tLineSum = null; _tRank = null; _tZones = null;
    }

    private void DiagBuildSet()
    {
        DiagReset(judgeOnly: true); _dleak = null; _dload = null;
        var zones = new List<DiagZone>();
        // [검토 1208] 이름이 겹친 블록은 «이름(2)» 로 — 같은 이름의 두 구역이 같은 유입 · 사용량을 각각 받아 두 배로 세지 않게
        var seenZ = new Dictionary<string, int>();
        foreach (var z in _p.Zones)
        {
            if (z.Pts.Count < 3) continue;
            string zn = z.Name; seenZ[zn] = seenZ.TryGetValue(zn, out int k0) ? k0 + 1 : 1;
            if (seenZ[zn] > 1) zn = $"{zn}({seenZ[zn]})";
            zones.Add(new DiagZone(zn, z.Pts.ToList()));
        }
        _dnote = "";
        if (zones.Count == 0)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var q in _raw.Pipes) foreach (var a in q.Pts) { x0 = Math.Min(x0, a.X); x1 = Math.Max(x1, a.X); y0 = Math.Min(y0, a.Y); y1 = Math.Max(y1, a.Y); }
            if (x1 < x0) throw new InvalidOperationException("관로 미입력 — ① 불러오기 선행 필요");
            zones.Add(new DiagZone("전체", new List<P2> { new(x0 - 50, y0 - 50), new(x1 + 50, y0 - 50), new(x1 + 50, y1 + 50), new(x0 - 50, y1 + 50) }));
            _dnote = "블록경계 미입력 · 관망 전체 1개 구역(«전체») 적용";
        }
        var service = new HashSet<string>(_p.Layers.Where(l => l.Service).Select(l => l.Name));
        var pipes = new List<DiagPipe>();
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var q = _raw.Pipes[i];
            if (q.Pts.Count < 2 || q.Kind.Length > 0) continue;      // 밸브 · 펌프는 관이 아님
            pipes.Add(new DiagPipe(RawId(i), q.Pts.ToList(), q.DiaMm, MatOf(q), YearOf(q), service.Contains(q.Layer)));
        }
        var points = new List<DiagPoint>();
        foreach (var m in _p.Meters) if (m.Layer != DemLayer) points.Add(new DiagPoint(m.At, DiagKind.Meter, new Dictionary<string, string> { ["KEY"] = m.Key }));
        foreach (var f in _p.Facilities) points.Add(new DiagPoint(new P2(f.X, f.Y), f.Kind, f.Props));
        _dset = DiagZones.Build(zones, pipes, points);
        Func<P2, double?>? elev = null;
        Autodesk.AutoCAD.DatabaseServices.Transaction? tr = null;
        try
        {
            tr = _doc.Database.TransactionManager.StartTransaction();
            elev = HydroOps.ElevFunc(_doc.Database, tr, _p);
            _dstats = DiagZones.Stats(_dset, elev);
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[진단] 표고 — " + ex.Message); _dstats = DiagZones.Stats(_dset, null); }
        finally { tr?.Dispose(); }
        _dleak = null; _dload = null;
    }

    /// <summary>구역의 처음 사용량(㎥/월) = 그 구역 계량기에 붙인 사용량의 합(④ 에서 붙인 것 · L/s → ㎥/일 × 한 달의 날수).</summary>
    private double ZoneUseMonth(int zone)
    {
        if (_dset == null) return 0;
        // [검토 1208] 구역마다 모든 계량기를 다시 재지 않게 — 한 번 훑어 구역별 합을 지닌다(계량기 수 · 수요 합이 그대로면 다시 안 셈)
        double key = _p.Meters.Count; foreach (var m in _p.Meters) key += m.Demand * 1000;
        if (_dUse == null || !(key == _dUseKey))
        {
            // 계량기의 수요는 ④ 에서 시간계수를 곱해 넣은 값 → 요금 사용량으로 되돌린다(수요점 = 계획 수요량은 그대로)
            // ★[중간 점검 1209 W4] 칸의 지금 값(저장 안 됨) 대신 적용할 때 저장한 계수로 — 창을 다시 열어도 같은 사용량
            double f = _p.Diag.UseFactor ?? 1; if (!(f > 0)) f = 1;
            if (_p.Diag.UseFactor is null && !_useFactorSaid && _p.Meters.Any(m => m.Layer != DemLayer && m.Demand > 0))
            {
                _useFactorSaid = true;
                const string said = "계량기 수요에 곱한 시간계수의 기록이 없음(이번 판 전에 적용한 도면) — 구역 사용량은 계수 1.0 으로 봄. 다른 계수로 적용했으면 ④ [적용]을 다시 누르십시오";
                PipeLog.Line("[진단] " + said);
                if (!PipeLog.Headless) Dispatcher.BeginInvoke(new Action(() => Safe(() => Say(said, true), later: true)), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            var sum = new Dictionary<int, double>();
            foreach (var m in _p.Meters)
            {
                if (!(m.Demand > 0)) continue;
                int z = _dset.ZoneOf(m.At);
                sum[z] = (sum.TryGetValue(z, out double v) ? v : 0) + (m.Layer == DemLayer ? m.Demand : m.Demand / f);
            }
            _dUse = sum; _dUseKey = key;
        }
        return (_dUse.TryGetValue(zone, out double lps) ? lps : 0) * Cmd * _p.Diag.DaysPerMonth;
    }
    private Dictionary<int, double>? _dUse;
    private bool _useFactorSaid;      // ★[독립 검토 19] 시간계수 기록 없음 알림 — 창마다 한 번
    private double _dUseKey = double.NaN;

    private HydroDiagZoneIn ZoneIn(string name)
    {
        if (!_p.Diag.Zones.TryGetValue(name, out var z)) _p.Diag.Zones[name] = z = new HydroDiagZoneIn();
        return z;
    }

    /// <summary>
    /// 목록 줄을 눌렀을 때의 일 — 목록 줄 누르기는 Safe 밖에서 돈다(띄운 채 쓰는 창 · 처리 안 된 예외는 AutoCAD 를 죽임) →
    /// 예외는 기록하고 상태 줄에만 알림. 줄의 일을 고르다 예외가 나면 null(목록의 기본 일 = 그 자리로).
    /// </summary>
    private Func<int, Action?> DiagClick(Func<int, Action?> f) => k =>
    {
        Action? a;
        try { a = f(k); }
        catch (System.Exception ex) { PipeLog.Line("[진단] 목록 줄 — " + ex); return null; }
        if (a == null) return null;
        return () =>
        {
            try { a(); }
            catch (System.Exception ex) { PipeLog.Line("[진단] 목록 줄 — " + ex); try { Say("실행 불가 — 사유: " + ex.Message, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        };
    };

    /// <summary>목록 줄의 관 모양(모형 깜박임) — 같은 까닭으로 예외는 기록만 하고 null.</summary>
    private static Func<int, List<P2>?> DiagPipe(Func<int, List<P2>?> f) => k =>
    {
        try { return f(k); }
        catch (System.Exception ex) { PipeLog.Line("[진단] 목록 관 — " + ex.Message); return null; }
    };

    private void FocusZone(int zone)
    {
        if (_dset == null || zone < 0 || zone >= _dset.Rings.Count || _dset.Rings[zone].Count < 3) return;
        var ring = _dset.Rings[zone].ToList(); ring.Add(ring[0]);
        GoGroup(new List<List<P2>> { ring });
    }

    // ───────────────────────────────────────────────────────── ⑥ 구역분할
    private void DiagStepZones(StackPanel p)
    {
        // ★[JACK 1209 «블록경계는 처음부터 가져오지 말고 누수 모델링 과정에서 가져오거나 그리는 걸로»]
        var blk = HydroNeeds.Of("BLOCK")!;
        p.Children.Add(Row(new TextBlock { Text = "블록경계", Foreground = PipeUi.Sub, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, B("SHP", "블록경계 SHP(WTL_BLSM_AS)", () => LoadNeed(blk, null)), B("도면", "도면에서 닫힌 폴리선을 고름", () => PickNeed(blk)), B("작성", "도면에 점을 찍어 블록경계를 그림", DrawZone)));
        p.Children.Add(Row(B("구역분할", "블록경계로 관 · 계량기 · 사고 · 민원을 블록마다 묶음(블록경계가 없으면 관망 전체를 구역 하나로)", () => { DiagBuildSet(); Go(_step); Say($"구역분할 완료 · {_dstats!.Count:N0}개 구역" + (_dnote.Length > 0 ? " · " + _dnote : "")); }, true),
            B("블록 평가", "고른 구역의 적정성 · 소블록 평가(100점)를 목록에 — 줄을 먼저 눌러 구역을 고름\n유입유량 · 유수율(⑦) · 수압 편차(⑧ 해석) · 누수 발생(사고이력 ÷ 자료 기간)은 저절로 · 나머지는 아래 칸에", () => ShowZoneEval(_dzonePick))));
        Problem("d6eval", null);
        if (_dset == null || _dstats == null)
        {
            p.Children.Add(_dsum);
            Problem("d6zone", _p.Zones.Count == 0 ? "블록경계 미입력" : null);
            Problem("d6issue", null);
            _dsum.Text = $"블록경계 {_p.Zones.Count:N0}개";
            ClearList("구역");
            return;
        }
        Problem("d6zone", _dnote.Length > 0 ? "블록경계 미입력" : null);
        Problem("d6issue", _dset.Issues.Count > 0 ? string.Join(" · ", _dset.Issues.Take(4).Select(i => i.Text)) + (_dset.Issues.Count > 4 ? $" 외 {_dset.Issues.Count - 4}건" : "") : null);
        // 블록 평가에서 «자료 없음»인 항목을 넣는 칸 — 고른 구역(없으면 첫 구역)
        p.Children.Add(_zeRow);
        var zs0 = _dstats.FirstOrDefault(q => q.Index == _dzonePick) ?? _dstats.FirstOrDefault();
        if (zs0 != null) ZeFill(zs0); else { ZeTake(); _zeRow.Children.Clear(); _zeBoxes.Clear(); }
        p.Children.Add(_dsum);
        int outside = _dset.PipeZone.Count(z => z < 0);
        _dsum.Text = $"구역 {_dstats.Count:N0}개 · 배수관 {_dstats.Sum(s => s.MainM) / 1000:N1} km · 급수관 {_dstats.Sum(s => s.ServiceM) / 1000:N1} km · 급수전 {_dstats.Sum(s => s.Meters):N0}개 · 사고 {_dstats.Sum(s => s.Leaks):N0}건"
            + (outside > 0 ? $" · 구역 외 관로 {outside:N0}개" : "");
        _dsum.Foreground = _dset.Issues.Count > 0 ? PipeUi.Warn : PipeUi.Sub;
        var st = _dstats;
        ListRows($"구역 현황 — {st.Count:N0}개", new[] { "구역", "배수관 km", "급수관 km", "급수전", "사고", "건/km", "민원", "표고차 m" }, new[] { 110.0, 76, 76, 60, 50, 56, 50, 70 },
            st.Select(s => (new[] { s.Name, N(s.MainM / 1000, "0.00"), N(s.ServiceM / 1000, "0.00"), s.Meters.ToString("N0"), s.Leaks.ToString("N0"), s.LeaksPerKm is double lk ? N(lk, "0.0") : "-", s.Complaints.ToString("N0"), s.ElevDiff is double ed ? N(ed, "0.0") : "-" },
                _dset.Rings[s.Index].Count > 0 ? _dset.Rings[s.Index][0] : new P2(0, 0), false)).ToList(), st.Count, span: 200,
            click: DiagClick(k => k >= 0 && k < st.Count ? () => { _dzonePick = st[k].Index; FocusZone(st[k].Index); ZeFill(st[k]); Say($"«{st[k].Name}» 선택 · 배수관 {st[k].MainM / 1000:0.00} km · 급수전 {st[k].Meters:N0}개"); } : null));
    }
    private int _dzonePick = -1;

    // ───────────────────────────────────────────────────────── ⑥ 블록 평가 — 저절로 넣는 값 · 사람이 넣는 칸
    private readonly WrapPanel _zeRow = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly List<(string Key, TextBox Box)> _zeBoxes = new();

    /// <summary>블록 평가에서 사람이 넣는 값의 이름(구역마다 · 항목마다) — 수압 = 편차 kPa · 정체부 = 개소 · 유수율 = % · 그 밖 = 점수.</summary>
    private static string ZeKey(string zone, string item) => "ZE:" + zone + ":" + item;

    /// <summary>칸 이름 · 풍선말(항목 · 배점). 점수 경계는 엔진(DiagZones.Evaluate · 핸드북 5.3)과 같다.</summary>
    private static (string Lab, string Tip) ZeLabel(string item, int max) => item switch
    {
        "블록 내의 수압" => ("수압 편차 kPa", "블록 안 최고 − 최저 수압(kPa · 1 m ≈ 9.8 kPa) — ⑧ 해석이 있으면 저절로\n200 이하 10점 · 300 이하 9점 · 넘으면 8점"),
        "블록 내외의 정체부" => ("정체부 개소", "블록 안팎의 정체부(물이 고이는 곳) 개수\n0개 5점 · 1개 4점 · 2 ~ 3개 3점 · 4 ~ 5개 2점 · 6개 이상 1점"),
        "유수율 실적" => ("유수율 %", "이 블록의 유수율(%) — ⑦ 에 유입 · 사용량을 넣으면 저절로\n90 이상 20점 · 85 이상 17점 · 80 이상 15점 · 70 이상 12점 · 그 밖 10점"),
        "누수 발생" => ($"누수 발생 점(0~{max})", $"사고이력이 없어 못 셈 → 점수(0 ~ {max})를 직접 · 사고이력(SA300)을 넣으면 저절로(년 · 10 km 당 건수)"),
        "블록내의 누수량 측정시설" => ($"측정시설 점(0~{max})", $"블록 안 누수량 측정시설 점수(0 ~ {max}) — 핸드북 5.3 소블록 평가표대로 · 비우면 «자료 없음»"),
        "누수량 측정관리" => ($"측정관리 점(0~{max})", $"누수량 측정관리 점수(0 ~ {max}) — 핸드북 5.3 소블록 평가표대로 · 비우면 «자료 없음»"),
        "녹물 발생" => ($"녹물 점(0~{max})", $"녹물 발생 점수(0 ~ {max}) — 핸드북 5.3 소블록 평가표대로(원문에 건수 경계 없음) · 비우면 «자료 없음»"),
        "관의 스케일 부착" => ($"스케일 점(0~{max})", $"관의 스케일 부착 점수(0 ~ {max}) — 핸드북 5.3 소블록 평가표대로 · 비우면 «자료 없음»"),
        _ => ($"{item} 점(0~{max})", $"«{item}» 점수(0 ~ {max}) — 비우면 «자료 없음»"),
    };

    /// <summary>
    /// 블록 평가에 넣을 값 — 있는 것은 저절로(유입유량 · 유수율 · 자료 기간 · ⑧ 해석의 구역 수압 편차) ·
    /// withManual 이면 그래도 «자료 없음»인 항목에 칸에 넣은 값(Extra «ZE:구역:항목»)을 더한다.
    /// </summary>
    private DiagScoreInput ZoneEvalInput(DiagZoneStats s, bool withManual)
    {
        var input = new DiagScoreInput();
        double days = _p.Diag.DaysPerMonth > 0 ? _p.Diag.DaysPerMonth : 30;
        _p.Diag.Zones.TryGetValue(s.Name, out var zin);
        if (zin != null && zin.InflowMonth > 0) input.SupplyM3PerDay = zin.InflowMonth / days;
        var lz = _dleak?.Zones.FirstOrDefault(q => q.Name == s.Name);
        if (lz?.RevenueRatioPct is double rr) input.RevenueRatioPct = rr;
        else if (zin != null && zin.InflowMonth > 0)
        {
            // 누수량 분석 전이면 ⑦ 에 넣은 유입 · 사용량으로(사용 > 유입은 값이 잘못된 것 → 안 씀)
            double use = zin.UseMonth > 0 ? zin.UseMonth : ZoneUseMonth(s.Index);
            if (use > 0 && use <= zin.InflowMonth) input.RevenueRatioPct = 100 * use / zin.InflowMonth;
        }
        // 누수 발생 = 사고 건수 ÷ 자료 기간 — 사고이력이 아예 없으면 «0건»(만점)이 아니라 «자료 없음»
        if (_p.Facilities.Any(f => f.Kind == DiagKind.Leak))
        {
            input.LeakYears = JudgeYears();
            // ★[중간 점검 1209 독립 검토 5] 모든 해의 누수지점이 아니라 점수평가와 같은 기간 안의 것만(사고이력이 길면 누수율이 부풀었다)
            if (_dset != null) { var (fy, ty) = LeakWindow(); var zc = _dset.LeakZoneCountInYears(fy, ty, s.Index + 1); if (s.Index >= 0 && s.Index < zc.Length) input.LeakCount = zc[s.Index]; }
        }
        // 블록 안 수압 편차 = 그 구역 절점 수압의 최고 − 최저(해석 결과) × 9.80665 kPa/m
        HydZonePressure? hz = null;
        try { hz = JudgeHydNow()?.PressureZones.FirstOrDefault(z => z.Zone == s.Name); }
        catch (System.Exception ex) { PipeLog.Line("[진단] 블록 평가 수압 편차 — " + ex.Message); }      // 못 내면 «자료 없음»(칸에 넣을 수 있음)
        if (hz != null && hz.Nodes > 0 && double.IsFinite(hz.MaxM - hz.MinM)) input.PressureSpreadKpa = Math.Max(0, hz.MaxM - hz.MinM) * 9.80665;
        if (!withManual) return input;
        foreach (var sc in DiagZones.Evaluate(s, input).Scores.Where(x => x.Score == null))
        {
            double v = JudgeExNum(ZeKey(s.Name, sc.Item), double.NaN);
            if (!double.IsFinite(v)) continue;
            switch (sc.Item)
            {
                case "블록 내의 수압": input.PressureSpreadKpa = Math.Max(0, v); break;
                case "블록 내외의 정체부": input.StagnantSpots = (int)Math.Max(0, Math.Round(v)); break;
                case "유수율 실적": input.RevenueRatioPct = Math.Clamp(v, 0, 100); break;
                default: input.Manual[sc.Item] = (int)Math.Round(v); break;      // 배점 밖이면 엔진이 알리고 무시
            }
        }
        return input;
    }

    /// <summary>칸의 값을 Extra 로(빈칸 = 지움 · 못 읽는 글 = 그대로 둠).</summary>
    private void ZeTake()
    {
        foreach (var (key, tb) in _zeBoxes)
        {
            string t = tb.Text.Trim();
            if (t.Length == 0) JudgeExtra.Remove(key);
            else if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) JudgeExtra[key] = v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>그 구역의 «자료 없음» 항목마다 칸 하나 — 앞 구역의 칸 값은 먼저 저장.</summary>
    private void ZeFill(DiagZoneStats s)
    {
        ZeTake();
        _zeRow.Children.Clear(); _zeBoxes.Clear();
        var miss = DiagZones.Evaluate(s, ZoneEvalInput(s, false)).Scores.Where(x => x.Score == null).ToList();
        if (miss.Count == 0) return;
        _zeRow.Children.Add(new TextBlock { Text = $"«{s.Name}» 직접 입력", Foreground = PipeUi.Ink, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = "블록 평가에서 «자료 없음»인 항목 — 넣으면 100점 합계 · 등급이 나옴(구역마다 따로 · 도면에 저장)" });
        foreach (var sc in miss)
        {
            var (lab, tip) = ZeLabel(sc.Item, sc.Max);
            string key = ZeKey(s.Name, sc.Item);
            var tb = Box(JudgeEx(key, ""), tip);
            tb.LostFocus += (_, _) => { try { ZeTake(); } catch (System.Exception ex) { PipeLog.Line("[진단] 블록 평가 칸 — " + ex.Message); } };
            _zeRow.Children.Add(PipeUi.Lab(lab)); _zeRow.Children.Add(tb);
            _zeBoxes.Add((key, tb));
        }
    }

    private void ShowZoneEval(int zone)
    {
        if (_dstats == null) { Say("구역분할 선행 필요", true); return; }
        var s = _dstats.FirstOrDefault(q => q.Index == zone) ?? _dstats.FirstOrDefault();
        if (s == null) return;
        ZeTake();
        var ev = DiagZones.Evaluate(s, ZoneEvalInput(s, true));
        ZeFill(s);      // 저절로 채워진 항목이 바뀌었을 수 있음(⑧ 해석 · ⑦ 값) → 칸을 다시
        var rows = new List<(string[], P2, bool)>();
        foreach (var c in ev.Checks) rows.Add((new[] { "적정성", c.Item, c.Criterion, c.Value, c.Verdict == DiagVerdict.Ok ? "적합" : c.Verdict == DiagVerdict.Bad ? "부적합" : "자료 미입력" }, new P2(0, 0), c.Verdict == DiagVerdict.Bad));
        foreach (var c in ev.Scores) rows.Add((new[] { "평가", c.Item, "배점 " + c.Max, c.Basis == "직접 넣음" ? "직접 입력" : c.Value, c.Score is int sc ? sc + "점" : "자료 미입력" }, new P2(0, 0), false));
        var missing = ev.Scores.Where(x => x.Score == null).Select(x => ZeLabel(x.Item, x.Max).Lab.Split(' ')[0]).ToList();
        int bad = ev.Checks.Count(c => c.Verdict == DiagVerdict.Bad);
        _dsum.Text = (ev.Total is int t0 ? $"«{s.Name}» 소블록 평가 {t0}점 · {ev.Grade}" : $"«{s.Name}» 산정 점수 {ev.KnownScore}/{ev.KnownMax} · 미입력 항목 {ev.Missing}개({string.Join(" · ", missing)})")
            + $"\n적정성 · 적합 {ev.Checks.Count(c => c.Verdict == DiagVerdict.Ok)} · 부적합 {bad} · 자료 미입력 {ev.Checks.Count(c => c.Verdict == DiagVerdict.NoData)}";
        Problem("d6eval", ev.Warnings.Count > 0 ? string.Join(" · ", ev.Warnings) : null);
        _dsum.Foreground = ev.Total == null || bad > 0 || ev.Warnings.Count > 0 ? PipeUi.Warn : PipeUi.Sub;
        ListRows($"«{s.Name}» 블록 평가 — {(ev.Total is int t ? t + "점 · " + ev.Grade : $"산정 점수 {ev.KnownScore}/{ev.KnownMax} · 미입력 항목 {ev.Missing}개")}", new[] { "구분", "항목", "기준", "이 구역", "판정" }, new[] { 60.0, 150, 150, 130, 80 }, rows, rows.Count, span: 0);
        Say(ev.Total is int t1 ? $"«{s.Name}» 블록 평가 완료 · {t1}점 · {ev.Grade}" : $"«{s.Name}» 블록 평가 불가 — 사유: 항목 {ev.Missing}개 미입력", ev.Total == null);
    }

    // ───────────────────────────────────────────────────────── ⑦ 사용량 · 누수량
    private readonly TextBox _dIcf = Box("4", "시설상태계수(ICF) — 배경누수에 곱함(처음 값 4)");
    private readonly ComboBox _dUsePat = Combo(110), _dLeakPat = Combo(110);

    private void FillPatternCombo(ComboBox cb, string now)
    {
        cb.Items.Clear(); cb.Items.Add("(평탄 1.0)");
        foreach (var pt in _p.Patterns) if (pt.Id.Length > 0) cb.Items.Add(pt.Id);
        cb.SelectedIndex = Math.Max(0, cb.Items.IndexOf(now));
    }

    private void DiagStepLeak(StackPanel p)
    {
        if (_dset == null || _dstats == null) { try { DiagBuildSet(); } catch (System.Exception ex) { Problem("d7set", "구역분할 불가 — 사유: " + ex.Message); ClearList(""); return; } }
        Problem("d7set", null);
        Problem("d6zone", _dnote.Length > 0 ? "블록경계 미입력" : null);
        _dIcf.Text = _p.Diag.Icf.ToString("0.##", CultureInfo.InvariantCulture);
        FillPatternCombo(_dUsePat, _p.Diag.UsePattern); FillPatternCombo(_dLeakPat, _p.Diag.LeakPattern);
        // 구역마다 넣는 칸: 유입유량 · 사용량(㎥/월) · 평균수압(m)
        var grid = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var head = new WrapPanel();
        foreach (var (t, w) in new[] { ("구역", 110.0), ("유입유량 ㎥/월", 96), ("사용량 ㎥/월", 96), ("평균수압 m", 80) }) head.Children.Add(new TextBlock { Text = t, Width = w, Foreground = PipeUi.Sub, FontSize = 11.5 });
        grid.Children.Add(head);
        var boxes = new List<(string Zone, TextBox In, TextBox Use, TextBox Pr, double Auto)>();
        foreach (var s in _dstats!)
        {
            var zin = ZoneIn(s.Name);
            double useAuto = ZoneUseMonth(s.Index);
            TextBox Tb(double v, string tip, double w) => new() { Text = v > 0 ? v.ToString("0.##", CultureInfo.InvariantCulture) : "", Width = w - 8, Height = 24, Margin = new Thickness(0, 0, 8, 3), TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip };
            var a = Tb(zin.InflowMonth, "이 구역으로 들어온 물(유량계 값) — ㎥/월", 96);
            var u = Tb(zin.UseMonth > 0 ? zin.UseMonth : useAuto, useAuto > 0 ? $"계량기에 붙인 사용량의 합 = {useAuto:N1} ㎥/월 — 바꿔 넣을 수 있음" : "요금(검침) 사용량 — ㎥/월 · ④ 에서 사용량을 붙이면 저절로 채워짐", 96);
            var pr = Tb(zin.Pressure > 0 ? zin.Pressure : _p.Diag.DefaultPressure, "이 구역의 평균수압(m) — 배경누수에 곱함", 80);
            var row = new WrapPanel();
            row.Children.Add(new TextBlock { Text = s.Name, Width = 110, Foreground = PipeUi.Ink, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(a); row.Children.Add(u); row.Children.Add(pr);
            grid.Children.Add(row);
            boxes.Add((s.Name, a, u, pr, useAuto));
        }
        p.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 150 });
        void Take()
        {
            _p.Diag.Icf = Math.Clamp(Num(_dIcf, 4), 0.1, 100);
            _p.Diag.UsePattern = _dUsePat.SelectedIndex > 0 ? (string)_dUsePat.SelectedItem : "";
            _p.Diag.LeakPattern = _dLeakPat.SelectedIndex > 0 ? (string)_dLeakPat.SelectedItem : "";
            foreach (var (zone, a, u, pr, auto) in boxes)
            {
                var zin = ZoneIn(zone);
                zin.InflowMonth = Math.Max(0, Num(a, 0)); zin.UseMonth = Math.Max(0, Num(u, 0)); if (auto > 0 && Math.Abs(zin.UseMonth - auto) <= Math.Max(0.01, auto * 1e-4)) zin.UseMonth = 0;      /* 자동 값 그대로 = 계량기 합을 따라감(검토 1208) */ zin.Pressure = Math.Max(0, Num(pr, _p.Diag.DefaultPressure));
            }
        }
        p.Children.Add(Row(PipeUi.Lab("시설상태계수"), _dIcf, PipeUi.Lab("사용량 패턴"), _dUsePat, PipeUi.Lab("누수량 패턴"), _dLeakPat));
        p.Children.Add(Row(B("누수량 분석", "무수수량 = 유입 − 사용 · 배경누수(㎥/일) = (배수관 km × 9.6 + 급수전 × 0.6 + 급수관 km × 16) × 시설상태계수 × 평균수압 ÷ 1000 (급수관 길이는 급수전마다 2 m 뺌) · 파열누수 = 무수 − 배경 → 관마다 나눔", () => { Take(); DiagAnalyze(); Go(_step); }, true),
            B("붙여 넣기", "엑셀에서 «구역 이름 · 유입유량 · 사용량 · 평균수압» 네 열을 복사해 붙여 넣음(㎥/월 · 구역 이름이 같은 줄에 들어감)", () => { PasteZoneFlows(); Go(_step); }),
            B("관로별 누수량", "고른 구역의 관마다 배경 · 파열누수를 목록에 — 줄을 먼저 눌러 구역을 고름", () => ShowLeakPipes(_dzonePick))));
        p.Children.Add(_dsum);
        if (_dleak == null)
        {
            _dsum.Text = "";
            Problem("d7over", null); Problem("d7left", null); Problem("d7warn", null);
            ClearList("누수량");
            return;
        }
        var lk = _dleak;
        // 분석에서 빠진 구역(유입유량 없음 · 분석 뒤에 넣음)도 표에 보인다 — 숫자 0 대신 할 일을
        var left = _dstats!.Where(s => !lk.Zones.Any(z => z.Index == s.Index)).Select(s =>
        {
            bool has = _p.Diag.Zones.TryGetValue(s.Name, out var zi) && zi.InflowMonth > 0;
            return (S: s, Note: has ? "누수량 재분석 필요" : "유입유량 입력 필요", Cell: has ? "분석 미수행" : "유입유량 미입력");
        }).ToList();
        static bool Over(DiagLeakZone z) => z.UseM3PerDay > z.InflowM3PerDay + 1e-9;
        int over = lk.Zones.Count(Over);
        _dsum.Text = $"유입 {N(lk.InflowM3PerDay)} · 사용 {N(lk.UseM3PerDay)} · 무수 {N(lk.InflowM3PerDay - lk.UseM3PerDay)} · 배경누수 {N(lk.BackgroundM3PerDay)} · 파열누수 {N(lk.BurstM3PerDay)} ㎥/일";
        Problem("d7over", over > 0 ? $"사용량 유입유량 초과 구역 {over:N0}개" : null);
        Problem("d7left", left.Count > 0 ? $"분석 제외 구역 {left.Count:N0}개" : null);
        Problem("d7warn", lk.Warnings.Count > 0 ? string.Join(" · ", lk.Warnings.Take(3)) : null);
        _dsum.Foreground = lk.Warnings.Count > 0 || over > 0 || left.Count > 0 ? PipeUi.Warn : PipeUi.Sub;
        // 알릴 것이 있으면 구역 바로 뒤에 «알림» 칸(목록이 좁아도 보이게)
        bool noteCol = over > 0 || left.Count > 0;
        var heads = new List<string> { "구역", "유입", "사용", "무수", "유수율 %", "배경누수", "파열누수", "배분 기준" };
        var widths = new List<double> { 100.0, 70, 70, 70, 64, 70, 70, 70 };
        if (noteCol) { heads.Insert(1, "비고"); widths.Insert(1, 200); }
        string[] Cells(string name, string note, params string[] rest) => (noteCol ? new[] { name, note } : new[] { name }).Concat(rest).ToArray();
        var rows = new List<(string[], P2, bool)>();
        var acts = new List<Action>();
        foreach (var z in lk.Zones)
        {
            bool ov = Over(z);
            rows.Add((Cells(z.Name, ov ? "사용량 초과" : "", N(z.InflowM3PerDay), N(z.UseM3PerDay), N(z.NonRevenue), z.RevenueRatioPct is double r ? N(r, "0.0") : "-", N(z.Background, "N2"), N(z.Burst, "N2"), z.Weight),
                z.Ring.Count > 0 ? z.Ring[0] : new P2(0, 0), z.Warnings.Count > 0 || ov));
            acts.Add(() => { _dzonePick = z.Index; FocusZone(z.Index); Say($"«{z.Name}» 선택 · " + (ov ? "사용량 유입유량 초과 — 입력값 확인 필요" : $"무수수량 {N(z.NonRevenue)} ㎥/일") + (z.Warnings.Count > 0 ? " · " + string.Join(" · ", z.Warnings) : ""), z.Warnings.Count > 0 || ov); });
        }
        foreach (var (s, note, cell) in left)
        {
            var ring = _dset != null && s.Index >= 0 && s.Index < _dset.Rings.Count && _dset.Rings[s.Index].Count > 0 ? _dset.Rings[s.Index][0] : new P2(0, 0);
            rows.Add((Cells(s.Name, cell, "-","-", "-", "-", "-", "-", "-"), ring, false));
            acts.Add(() => { _dzonePick = s.Index; FocusZone(s.Index); Say($"«{s.Name}» — {note}", true); });
        }
        ListRows($"누수량 분석 — 구역 {rows.Count:N0}개 · ㎥/일", heads.ToArray(), widths.ToArray(), rows, rows.Count, span: 200,
            click: DiagClick(k => k >= 0 && k < acts.Count ? acts[k] : null));
    }

    private void DiagAnalyze()
    {
        if (_dset == null) DiagBuildSet();
        var flows = new Dictionary<string, DiagZoneFlow>();
        int empty = 0;
        foreach (var s in _dstats!)
        {
            var zin = ZoneIn(s.Name);
            double use = zin.UseMonth > 0 ? zin.UseMonth : ZoneUseMonth(s.Index);
            if (zin.InflowMonth <= 0) { empty++; continue; }
            flows[s.Name] = new DiagZoneFlow(DiagLeak.PerDay(zin.InflowMonth, _p.Diag.DaysPerMonth), DiagLeak.PerDay(use, _p.Diag.DaysPerMonth), zin.Pressure > 0 ? zin.Pressure : _p.Diag.DefaultPressure);
        }
        if (flows.Count == 0) { _dleak = null; Say("누수량 분석 불가 — 사유: 유입유량(㎥/월) 미입력", true); return; }
        _dleak = DiagLeak.Analyze(_dset!, flows, new DiagLeakOptions { Icf = _p.Diag.Icf });
        _dload = null;
        Say($"누수량 분석 완료 · 구역 {flows.Count:N0}개" + (empty > 0 ? $" · 유입유량 미입력 제외 {empty:N0}개" : "") + $" · 배경 {N(_dleak.BackgroundM3PerDay)} · 파열 {N(_dleak.BurstM3PerDay)} ㎥/일", empty > 0);
    }

    /// <summary>클립보드의 «구역 이름 · 유입유량 · 사용량 · 평균수압»(탭 구분 · ㎥/월)을 구역 칸에 넣는다 — 이름이 같은 구역만.</summary>
    private void PasteZoneFlows()
    {
        string text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        int done = 0, miss = 0;
        foreach (string ln in text.Replace("\r", "").Split('\n'))
        {
            var c = ln.Split('\t');
            if (c.Length < 2 || c[0].Trim().Length == 0) continue;
            string name = c[0].Trim();
            if (_dstats == null || !_dstats.Any(s => s.Name == name)) { if (NetImport.Number(c[1]) > 0) miss++; continue; }
            var zin = ZoneIn(name);
            zin.InflowMonth = Math.Max(0, NetImport.Number(c[1]));
            if (c.Length > 2 && NetImport.Number(c[2]) > 0) zin.UseMonth = NetImport.Number(c[2]);
            if (c.Length > 3 && NetImport.Number(c[3]) > 0) zin.Pressure = NetImport.Number(c[3]);
            done++;
        }
        Say(done == 0 ? "붙여 넣기 실패 — 사유: 구역 이름 일치 자료 미포함" : $"붙여 넣기 완료 · 구역 {done:N0}개" + (miss > 0 ? $" · 구역 이름 불일치 {miss:N0}건" : ""), done == 0 || miss > 0);
    }

    private void ShowLeakPipes(int zone)
    {
        if (_dleak == null) { Say("누수량 분석 선행 필요", true); return; }
        var z = _dleak.Zones.FirstOrDefault(q => q.Index == zone) ?? _dleak.Zones.FirstOrDefault();
        if (z == null) return;
        var rows = new List<(string[], P2, bool)>(); var shapes = new List<List<P2>?>();
        foreach (var q in z.Pipes.OrderByDescending(q => q.Leak))
        {
            int ri = int.TryParse(q.Id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1;
            var pts = ri >= 0 && ri < _raw.Pipes.Count ? _raw.Pipes[ri].Pts : null;
            rows.Add((new[] { (ri + 1).ToString(CultureInfo.InvariantCulture), q.Mat.Length > 0 ? q.Mat : "-", q.Year > 0 ? q.Year.ToString(CultureInfo.InvariantCulture) : "-", N(q.DiaMm, "0"), N(q.LengthM), q.Conns.ToString("N0"), q.Leaks.ToString("N0"), N(q.Background, "0.000"), N(q.Burst, "0.000") },
                pts != null ? MidOf(ri) : new P2(0, 0), false));
            shapes.Add(pts);
        }
        ListRows($"«{z.Name}» 관로별 누수량 — 관로 {rows.Count:N0}개 · ㎥/일", new[] { "관로", "관재질", "설치", "구경", "연장 m", "급수전", "사고", "배경", "파열" }, new[] { 54.0, 70, 50, 50, 66, 54, 46, 66, 66 }, rows, rows.Count, span: 60,
            pipe: k => k >= 0 && k < shapes.Count ? shapes[k] : null);
    }

    // ───────────────────────────────────────────────────────── ⑧ 진단 해석
    private readonly TextBox _dCoef = Box("1.0", "누수계수(× 10⁻⁵) — 관 누수 = 누수계수 × 10⁻⁵ × 길이(m) × 수압^N1"), _dN1 = Box("1.0", "N1 — 수압이 누수에 미치는 지수(시험을 못 했으면 1.0)");

    private void DiagStepRun(StackPanel p)
    {
        _dCoef.Text = _p.Diag.LeakCoef.ToString("0.###", CultureInfo.InvariantCulture); _dN1.Text = _p.Diag.N1.ToString("0.##", CultureInfo.InvariantCulture);
        var kinds = new[] { ("누수 미고려", "사용량만 싣고 해석(일반 관망해석과 같음)"), ("파열 · 배경누수 반영", "절점마다 수요 세 줄(사용량 · 배경누수 · 파열누수)과 패턴 둘 — 실측 무수수량이 그대로 들어감(현재 상태 재현)"), ("수압 · 누수계수", "누수가 수압에 따라 달라짐(방출계수) — 감압하면 누수가 얼마나 줄어드는지 볼 때") };
        var radios = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        for (int i = 0; i < kinds.Length; i++)
        {
            int k = i;
            var rb = new RadioButton { Content = kinds[i].Item1, GroupName = "DhDiagRun", IsChecked = _p.Diag.RunKind == i, Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 14, 6), ToolTip = kinds[i].Item2 };
            rb.Click += (_, _) => { _p.Diag.RunKind = k; Problem("d8leak", _dleak == null && k == 1 ? "누수량 분석 미수행" : null); };
            radios.Children.Add(rb);
        }
        p.Children.Add(radios);
        p.Children.Add(Row(PipeUi.Lab("누수계수(×10⁻⁵)"), _dCoef, PipeUi.Lab("N1"), _dN1,
            B("해석 실행", "고른 방식으로 누수량을 실어 EPANET 으로 해석", DiagRun, true), B("INP 저장", "누수량을 실은 관망을 EPANET 입력 파일로", DiagSaveInp)));
        p.Children.Add(_dsum);
        Problem("d8leak", _dleak == null && _p.Diag.RunKind == 1 ? "누수량 분석 미수행" : null);
        if (_res == null || _dRunNote.Length == 0) { _dsum.Text = ""; ClearList("해석 결과"); return; }
        _dsum.Text = _dRunNote;
        ShowLoadCheck();
    }
    private string _dRunNote = "";
    private int _dOldLeak;

    /// <summary>관망을 만들고 고른 방식으로 누수량을 싣는다(해석 전).</summary>
    private bool DiagPrepare()
    {
        _p.Diag.LeakCoef = Math.Max(0, Num(_dCoef, 1)); _p.Diag.N1 = Math.Clamp(Num(_dN1, 1), 0.1, 3);
        Build(roads: true);
        var net = _built!.Net;
        // [검토 1208 높음] ⑤ 의 첨두부하율 · 안별 검토가 진단 수요(사용 · 배경 · 파열)에 곱해지지 않게 — 옵션 · 패턴은 사본으로(프로젝트의 것을 안 건드림)
        net.Options = _p.Hydro.Clone(); net.Options.DemandMultiplier = 1;
        foreach (string k in net.Options.Extra.Keys.Where(k => k.StartsWith("T:", StringComparison.Ordinal) || k == "Default Pattern").ToList()) net.Options.Extra.Remove(k);
        net.Patterns = _p.Patterns.Where(x => x.Id != HydroProject.CasePattern).Select(x => new HydroPattern { Id = x.Id, Description = x.Description, Mult = x.Mult.ToList() }).ToList();
        _dload = null;
        // 예전 «수요 · 누수 · 패턴» 카드가 넣어 둔 누수(방출계수 — LeakSplit 표식)는 뺀다 — 진단 해석이 누수를 다시 싣기 때문에 두 번 들어간다(엔진 A 검토 1208)
        _dOldLeak = 0;
        foreach (var n in net.Nodes)
            if (n.Props.ContainsKey(DH.Pipe.Core.Hydro.Analysis.LeakSplit.LeakMark)) { n.Props.Remove("Emitter"); n.Props.Remove(DH.Pipe.Core.Hydro.Analysis.LeakSplit.LeakMark); _dOldLeak++; }
        if (_p.Diag.RunKind == 1 && _dleak != null)
        {
            var rawOf = new Dictionary<HydroPipe, int>();
            for (int k = 0; k < net.Pipes.Count && k < _built.PipeOf.Count; k++) rawOf[net.Pipes[k]] = _built.PipeOf[k];
            var o = new DiagLoadOptions { DiagIdOf = hp => rawOf.TryGetValue(hp, out int ri) ? RawId(ri) : null };
            o.UsePattern = _p.Patterns.FirstOrDefault(x => x.Id == _p.Diag.UsePattern);
            o.LeakPattern = _p.Patterns.FirstOrDefault(x => x.Id == _p.Diag.LeakPattern) ?? DiagLeak.FlatPattern();
            _dload = DiagLeak.Load(net, _dleak, o);
        }
        else if (_p.Diag.RunKind == 2)
        {
            var em = DiagLeak.ToEmitters(net, _p.Diag.LeakCoef, _p.Diag.N1);
            DiagLeak.ApplyEmitters(net, em);
            net.Options.Extra["Emitter Exponent"] = _p.Diag.N1.ToString("0.###", CultureInfo.InvariantCulture);
        }
        var bad = net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0) { Say("해석 불가 — 사유: " + string.Join(" · ", bad.Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)), true); return false; }
        return true;
    }

    private void DiagRun()
    {
        if (!DiagPrepare()) return;
        var net = _built!.Net;
        _res = HydroRunner.Run(net, HydroOps.RunnerPath(), System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dhpipe-hydro"));
        if (!_res.Ok) { _verdicts = null; _dRunNote = ""; Problem("d8warn", null); Say("해석 실패 — 사유: " + _res.Error, true); Picture(); Go(_step); return; }
        _verdicts = _p.Criteria.Judge(net, _res);
        double pmin = _res.Nodes.Where(kv => net.Node(kv.Key)?.Kind == HydroNodeKind.Junction).Select(kv => kv.Value.Pressure).DefaultIfEmpty(0).Min();
        double pmax = _res.Nodes.Where(kv => net.Node(kv.Key)?.Kind == HydroNodeKind.Junction).Select(kv => kv.Value.Pressure).DefaultIfEmpty(0).Max();
        double vmax = _res.Pipes.Values.Select(o => Math.Abs(o.Velocity)).DefaultIfEmpty(0).Max();
        string kind = _p.Diag.RunKind == 0 ? "누수 미고려" : _p.Diag.RunKind == 1 ? (_dload != null ? "파열 · 배경누수 반영" : "사용량만 반영(누수량 분석 미수행)") : $"수압 · 누수계수(계수 {_p.Diag.LeakCoef:0.###} · N1 {_p.Diag.N1:0.##})";
        _dRunNote = $"{kind} — 절점 {net.Nodes.Count:N0} · 관로 {net.Pipes.Count:N0} · 수압 {pmin:0.0} ~ {pmax:0.0} m · 최대 유속 {vmax:0.00} m/s"
            + (_dload != null ? $"\n반영 수량: 사용{N(_dload.ModelUseM3PerDay)} + 배경 {N(_dload.BackgroundM3PerDay)} + 파열 {N(_dload.BurstM3PerDay)} = {N(_dload.ModelUseM3PerDay + _dload.BackgroundM3PerDay + _dload.BurstM3PerDay)} ㎥/일 · 유입 {N(_dload.InflowM3PerDay)} ㎥/일(차이 {N(_dload.Gap)})" : "")
            + (_dOldLeak > 0 ? $"\n기존 누수 절점 {_dOldLeak:N0}개소 제외" : "")
            + (_built.Notes.Count > 0 ? "\n" + string.Join(" · ", _built.Notes.Take(3)) : "");
        Problem("d8warn", _res.Warnings.Count > 0 ? string.Join(" · ", _res.Warnings.Take(3)) : null);
        Picture();
        if (_p.ShowInModel) ModelLater();
        Go(_step);
        Say("진단 해석 완료 · " + kind);
    }

    private void ShowLoadCheck()
    {
        if (_dload == null) { ClearList("해석 결과"); return; }
        var ld = _dload;
        ListRows($"반영 수량 검산 — 구역 {ld.Zones.Count:N0}개 · ㎥/일", new[] { "구역", "유입", "사용(모델)", "배경누수", "파열누수", "미반영", "차이" }, new[] { 100.0, 70, 80, 70, 70, 64, 64 },
            ld.Zones.Select(z => (new[] { z.Name, N(z.InflowM3PerDay), N(z.ModelUseM3PerDay), N(z.BackgroundM3PerDay, "N2"), N(z.BurstM3PerDay, "N2"), N(z.LostM3PerDay, "N2"), N(z.Gap, "N2") }, new P2(0, 0), Math.Abs(z.Gap) > Math.Max(1, z.InflowM3PerDay * 0.01))).ToList(), ld.Zones.Count, span: 0);
    }

    private void DiagSaveInp()
    {
        var keepRes = _res;      // [검토 1208] 저장하느라 관망을 다시 만들어도 방금 한 해석 결과는 둔다
        if (!DiagPrepare()) { _res = keepRes; return; }
        _res = keepRes;
        var d = new Microsoft.Win32.SaveFileDialog { Title = "진단용 EPANET 입력 파일 저장", Filter = "EPANET (*.inp)|*.inp", FileName = "관망_진단.inp" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, _built!.Net.ToInp(), HydroRunner.InpEncoding());
        Say($"INP 저장 완료 · {System.IO.Path.GetFileName(d.FileName)}" + (_dload != null ? $" · 수요 반영 절점 {_dload.Nodes:N0}개" : ""));
    }
}
