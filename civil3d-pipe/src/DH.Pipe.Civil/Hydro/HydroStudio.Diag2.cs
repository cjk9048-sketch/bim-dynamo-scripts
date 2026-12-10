using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

// 관망해석 작성기의 한 부분: 진단용 관망해석의 ⑨ 진단(수리 · 수질 · 시설) · ⑩ 종합(개량 우선순위)
// ★[JACK 1208 «추천안으로 먼저 초안 → 보고 하나하나 수정» · «1원칙 = 직관적이고 쉽게»]
//   ⑨ = 갈래 단추 다섯(수압 · 유속 · 수량 · 수질 · 시설) → 갈래마다 단추 한두 개 → 요약 → 목록(나쁜 것 먼저 · 줄을 누르면 그 자리로).
//   ⑩ = 단추 셋(면적 · 선적 · 핸드북) — ⑦ ⑨ 의 결과로 채움(안 한 단계는 할 수 있는 만큼 저절로 셈 · 없는 자료는 엔진의 «자료 없음» 처리대로).
//   계산은 모두 DH.Pipe.Core 의 Diag 엔진. 사람이 넣는 값은 _p.Diag.Extra(이름 → 글)에 둔다(도면에 저장 — 다시 열어도 남음).
internal sealed partial class HydroStudio
{
    // ═══════════════════════════════════════════════════════ ⑨ 진단 — 갈래 · 기억(⑩ 이 씀)
    private static readonly (string Name, string Tip)[] JudgeTabs =
    {
        ("수압", "절점마다 수압이 기준 안인지 — ⑧ 해석 결과로"),
        ("유속", "관마다 유속이 관경별 적정 범위 안인지 · 단위 손실 — ⑧ 해석 결과로"),
        ("수량", "구역마다 유수율 · 무수수량 · 급수전당 · km 당 무수수량 — ⑦ 의 값으로"),
        ("수질", "수질검사 값을 붙여 넣어 기준 위반 · 수질안전성 등급 · 잔류염소 Kb"),
        ("시설", "관을 진단구간으로 나눠 관 상태 점수 · 물리적 모델(안전계수) · 손익분기(교체 시기) · 현장 조사값으로 직접평가"),
        ("수압관리", "감압밸브(PRV)를 달면 누수가 얼마나 줄고 몇 달이면 회수하는지 — 유입점 · 평균수압지점 · 임계지점의 시간별 수압과 유입유량으로(K-PRESSURE · 설명서 77 ~ 88쪽)"),
    };
    // _p.Diag.Extra 의 이름(사람이 넣는 값)
    private const string ExPmin = "진단 최소수압(m)", ExPmax = "진단 최대수압(m)", ExYears = "자료 기간(년)", ExTemp = "수온(℃)", ExKb = "Kb 점(℃:1/시간)", ExLoose = "점수 자료 모자라도";
    /// <summary>잔류염소 Kb 처음 점(℃ : 1/시간) — 엔진에 기본 점이 없어 설명서 62쪽 등록 값(5 · 18 · 25 ℃ — 엔진 시험과 같은 값)을 씀.</summary>
    private const string KbDefault = "5:-0.0020, 18:-0.0062, 25:-0.0128";
    private const string WqPasteTip = "엑셀에서 수질검사 표를 복사해 붙여 넣음\n첫 줄 = 제목(지점 · 항목 이름들 — 채수일 · X · Y 열은 있으면 씀) · 다음 줄부터 검사마다 한 줄\n"
        + "항목 이름: 잔류염소 · 일반세균 · 대장균 · 총대장균군 · 철 · 구리 · 망간 · 아연 · 탁도 · 총트리할로메탄 · 할로아세틱에시드 · 암모니아성 질소 · 염소이온 · pH\n"
        + "값: mg/L(일반세균 CFU/mL · 탁도 NTU) · 불검출 = 0 · 검출 = 1\n지점 이름이 절점 이름(N12 · EPANET 이름)이거나 X · Y 열이 있으면 줄을 눌러 그 자리로";

    private int _jBranch, _jWqView, _jAssetView;
    // 수압 · 유속
    private HydDiagReport? _jHyd;
    private HydroResult? _jHydRes;                                   // 진단에 쓴 해석 결과(다시 해석하면 다시 셈)
    private readonly Dictionary<string, P2> _jNodeAt = new();
    private readonly Dictionary<string, int> _jPipeRaw = new();      // 해석 관 이름 → _raw 관 번호
    // 수량
    private List<HydQuantityResult>? _jQty;
    private string _jQtyFrom = "";
    // 수질
    private List<WqSample>? _jWq;
    private List<WqItemStats>? _jWqBasic;
    private List<WqSafety>? _jWqSafety;
    private readonly Dictionary<string, P2> _jWqAt = new();          // 지점 → 자리(아는 것만)
    private string _jWqCols = "", _jWqMiss = "";
    // 시설
    private List<AssetPipe>? _jAssets;
    private IReadOnlyList<AssetSegment>? _jSegs;
    private IReadOnlyList<AssetSegmentScore>? _jSegScores;
    private IReadOnlyList<AssetScoreResult>? _jPipeScores;
    private List<AssetPhysicalResult>? _jPhys;
    private IReadOnlyList<AssetBreakEvenResult>? _jBreak;
    private string _jBreakNote = "", _jBreakBad = "";      // 요약에 적을 글 · 상태 칸에 올릴 문제 글
    private int _jLeakNoYear;      // ★[중간 점검 1209 W-G3] 점수평가의 사고 건수에서 연도를 못 읽어 기간 안으로 센 누수지점 수

    private readonly TextBox _jPmin = Box("15", "최소 동수압(m) — 이보다 낮으면 저수압 · 처음 값 = ⑤ 의 판정 기준(핸드북 150 kPa ≈ 15.3 m)"),
        _jPmax = Box("70", "최대 동수압(m) — 이 값 이상이면 고수압 · 처음 값 = ⑤ 의 판정 기준(핸드북은 40 m(4 kgf/㎠) 이상이면 감압밸브 검토)"),
        _jYears = Box("3", "사고 · 민원 자료를 모은 햇수 — 파손율(건/km/년) · 누수 빈도 · 민원 빈도를 낼 때 나눔(2021 매뉴얼 «최근 3년간»)"),
        _jTemp = Box("13", "수온(℃) — 잔류염소 수체반응계수 Kb 를 이 온도로 보정(아레니우스 식)");
    private readonly TextBox _jKb = new() { Width = 210, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6),
        ToolTip = "병 시험으로 낸 Kb(1/시간) — «온도:Kb» 를 쉼표로(예 5:-0.0020, 18:-0.0062) · 둘 이상이면 온도 보정 · 처음 값 = 설명서 62쪽 등록 값" };
    private readonly CheckBox _jLoose = Chk("자료 부족 시에도 산정", "켜면 자료가 있는 항목만으로 점수를 냄(처음 값 켬) · 끄면 2021 매뉴얼(98쪽)대로 있는 항목의 가중치 합이 0.8 아래면 «자료 부족» — 관망 자료에는 수질부식성 · 토양 · 도로형태 · 전기방식이 없어 끄면 거의 다 «자료 부족»");

    private Dictionary<string, string> JudgeExtra => _p.Diag.Extra ??= new();
    private string JudgeEx(string key, string fallback) => JudgeExtra.TryGetValue(key, out var v) && v != null && v.Trim().Length > 0 ? v.Trim() : fallback;
    private double JudgeExNum(string key, double fallback) => double.TryParse(JudgeEx(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;
    private static string Nf(double v, string f) => double.IsFinite(v) ? N(v, f) : "-";
    private static int RawIndexOf(string id) => id.Length > 1 && int.TryParse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : -1;
    /// <summary>자료 기간(년) — 사고 · 민원 수를 해마다로 나눌 때(처음 값 3 · 2021 매뉴얼 «최근 3년간»).</summary>
    private int JudgeYears() => (int)Math.Clamp(Math.Round(JudgeExNum(ExYears, 3)), 1, 50);
    private void JudgeTakeYears() => JudgeExtra[ExYears] = Math.Clamp(Math.Round(Num(_jYears, JudgeYears())), 1, 50).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>⑨ ⑩ 이 상태 칸에 올린 문제 줄을 모두 내린다 — 화면을 다시 그릴 때마다 먼저 내리고, 아직 걸리는 것만 다시 올림.</summary>
    private void JudgeProblemsOff()
    {
        foreach (string k in new[] { "d9구역", "d9해석", "d9수량", "d9수질", "d9자리", "d9Kb", "d9시설", "d10", "kp", "kpWarn", "cal", "calHw", "calWarn", "calEdge", "judgeDir", "judgeDirCol", "judgeDirPipe" }) Problem(k, null);
    }

    private void DiagStepJudge(StackPanel p)
    {
        JudgeProblemsOff();
        if (!JudgeEnsureSet(p)) return;
        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        for (int i = 0; i < JudgeTabs.Length; i++)
        {
            int k = i;
            tabs.Children.Add(B(JudgeTabs[i].Name, JudgeTabs[i].Tip, () => { _jBranch = k; Go(_step); }, k == _jBranch));
        }
        p.Children.Add(tabs);
        switch (_jBranch)
        {
            case 0: JudgePressure(p); break;
            case 1: JudgeVelocity(p); break;
            case 2: JudgeQuantity(p); break;
            case 3: JudgeQuality(p); break;
            case 5: JudgeKp(p); break;      // HydroStudio.Diag3.cs
            default: JudgeFacility(p); break;
        }
    }

    /// <summary>구역이 아직 안 묶였으면 묶는다(블록경계가 없으면 관망 전체 = 구역 하나). 못 묶으면 false.</summary>
    private bool JudgeEnsureSet(StackPanel? p)
    {
        if (_dset != null && _dstats != null) return true;
        try { DiagBuildSet(); return true; }
        catch (System.Exception ex)
        {
            if (p != null) { Problem("d9구역", "구역분할 불가 — 사유: " + ex.Message); ClearList(""); }
            else Say("구역분할 불가 — 사유: " + ex.Message, true);
            return false;
        }
    }

    // ───────────────────────────────────────────────────────── 공통: 관 · 구역 · 해석 관의 짝
    /// <summary>_raw 관 번호 → 진단 묶음(DiagSet)의 관 번호.</summary>
    private Dictionary<int, int> JudgeDsetIndex()
    {
        var m = new Dictionary<int, int>();
        if (_dset == null) return m;
        for (int k = 0; k < _dset.Pipes.Count; k++) { int ri = RawIndexOf(_dset.Pipes[k].Id); if (ri >= 0) m[ri] = k; }
        return m;
    }

    /// <summary>_raw 관 번호 → 해석 관(만든 관망이 없으면 빈 표).</summary>
    private Dictionary<int, HydroPipe> JudgeNetOfRaw()
    {
        var m = new Dictionary<int, HydroPipe>();
        if (_built == null) return m;
        for (int k = 0; k < _built.Net.Pipes.Count && k < _built.PipeOf.Count; k++) m[_built.PipeOf[k]] = _built.Net.Pipes[k];
        return m;
    }

    /// <summary>진단할 관(급수관 묶음 · 밸브 · 펌프 · 점 하나짜리 빼고)의 _raw 번호.</summary>
    private IEnumerable<int> JudgeMainPipes()
    {
        var service = new HashSet<string>(_p.Layers.Where(l => l.Service).Select(l => l.Name));
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var q = _raw.Pipes[i];
            if (q.Pts.Count >= 2 && q.Kind.Length == 0 && !service.Contains(q.Layer)) yield return i;
        }
    }

    /// <summary>관이 든 구역 이름(구역 밖 · 묶음 없음 = 빈 글).</summary>
    private string JudgeZoneOfRaw(int ri, Dictionary<int, int> dIdx)
    {
        if (_dset == null) return "";
        int z = dIdx.TryGetValue(ri, out int k) ? _dset.PipeZone[k]
            : ri >= 0 && ri < _raw.Pipes.Count && _raw.Pipes[ri].Pts.Count >= 2 ? _dset.ZoneOf(MidOf(ri)) : -1;
        return z >= 0 && z < _dset.Zones.Count ? _dset.Zones[z].Name : "";
    }

    private int JudgeZoneIndex(string name) => _dstats?.FirstOrDefault(s => s.Name == name)?.Index ?? -1;

    private P2 JudgeZoneAt(string name)
    {
        int i = JudgeZoneIndex(name);
        return _dset != null && i >= 0 && i < _dset.Rings.Count && _dset.Rings[i].Count > 0 ? _dset.Rings[i][0] : new P2(0, 0);
    }

    private void JudgeGoZone(string name)
    {
        int i = JudgeZoneIndex(name);
        if (i < 0) { Say($"구역 이동 불가 — 사유: «{name}» 경계 미확인", true); return; }
        _dzonePick = i; FocusZone(i); Say($"구역 이동 완료 · «{name}»");
    }

    /// <summary>진단구간의 첫 관 가운데 자리(목록 줄의 자리).</summary>
    private P2 JudgeSegAt(AssetSegment? g) => g != null && g.PipeNames.Count > 0 && RawIndexOf(g.PipeNames[0]) is int ri && ri >= 0 && ri < _raw.Pipes.Count ? MidOf(ri) : new P2(0, 0);

    private List<List<P2>> JudgeShapes(IEnumerable<string> names)
    {
        var res = new List<List<P2>>();
        foreach (string n in names) { int ri = RawIndexOf(n); if (ri >= 0 && ri < _raw.Pipes.Count && _raw.Pipes[ri].Pts.Count >= 2) res.Add(_raw.Pipes[ri].Pts.ToList()); }
        return res;
    }

    /// <summary>속성 가운데 이름에 그 말이 든 열의 양수 값(없으면 null).</summary>
    private static double? JudgePropNum(Dictionary<string, string> props, params string[] words)
    {
        foreach (var kv in props)
            if (words.Any(w => kv.Key.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                double v = Math.Abs(NetImport.Number(kv.Value ?? ""));      // ★[중간 점검 1209 독립 검토 9] 숫자 읽기가 맨 앞 «-» 를 부호로 읽게 되어 «-1.5»(심도를 음수로 적은 자료)가 버려졌다 → 크기로
                if (v > 0 && double.IsFinite(v)) return v;
            }
        return null;
    }

    /// <summary>시설(사고 · 민원)의 연도 — 이름에 «일자» · «년도» · «연도» · «날짜» · DAT · YMD 가 든 열의 앞 네 자리(1900 ~ 2100). 없으면 0.</summary>
    /// <summary>
    /// ★[중간 점검 1209 독립 검토 4] 사고 수를 세는 기간 — 끝 해 = 누수지점 연도의 가장 늦은 해(못 읽으면 올해) · 길이 = 자료 기간(년).
    /// 전에는 «올해»로 잘라, 해가 바뀐 1월이면 자료의 마지막 해가 빠지고 빈 올해가 들어가 파손율이 낮게 나왔다. 점수평가 · 구역 점수가 같은 기간.
    /// </summary>
    private (int From, int To) LeakWindow()
    {
        int to = Math.Min(_dset?.LeakLatestYear() ?? DateTime.Now.Year, DateTime.Now.Year);      // 올해를 넘는 연도(입력 오타)에 끌려가지 않게
        return (to - JudgeYears() + 1, to);
    }

    /// <summary>손익분기의 사고 연도 — ★[중간 점검 1209 독립 검토 1] 점수평가와 같은 규칙(DiagSet.LeakYear · 0 = 못 읽음).</summary>
    private static int JudgeYearIn(Dictionary<string, string> props) => DiagSet.LeakYear(props) ?? 0;

    // ───────────────────────────────────────────────────────── 수압 · 유속(⑧ 해석 결과)
    private bool JudgeHydReady() => _res is { Ok: true } && _built != null;

    /// <summary>지금 해석 결과의 수리 진단 — 해석이 없으면 null · 해석이 바뀌었으면 다시 셈.</summary>
    private HydDiagReport? JudgeHydNow()
    {
        if (!JudgeHydReady()) return null;
        if (_jHyd == null || !ReferenceEquals(_jHydRes, _res)) JudgeRunHyd();
        return _jHyd;
    }

    private (double Lo, double Hi) JudgeLimits()
    {
        var d = new HydDiagOptions();
        double lo = Math.Max(0, JudgeExNum(ExPmin, _p.Criteria.MinPressure > 0 ? _p.Criteria.MinPressure : d.MinPressureM));
        double hi = JudgeExNum(ExPmax, _p.Criteria.MaxPressure > 0 ? _p.Criteria.MaxPressure : d.MaxPressureM);
        return (lo, Math.Max(hi, lo));
    }

    private void JudgeTakeLimits()
    {
        var (lo, hi) = JudgeLimits();
        JudgeExtra[ExPmin] = N(Math.Max(0, Num(_jPmin, lo)), "0.##");
        JudgeExtra[ExPmax] = N(Math.Max(0, Num(_jPmax, hi)), "0.##");
    }

    private void JudgeRunHyd()
    {
        var net = _built!.Net; var res = _res!;
        var (lo, hi) = JudgeLimits();
        var dIdx = JudgeDsetIndex();
        var netOf = JudgeNetOfRaw();
        // 절점의 구역 = 닿은 관의 구역(관마다 이미 묶어 둠 — 절점마다 경계 안팎을 다시 재면 큰 관망에서 느림)
        var nodeZone = new Dictionary<string, string>();
        var pipes = new List<HydDiagPipe>();
        _jPipeRaw.Clear();
        foreach (var (ri, hp) in netOf)
        {
            string zone = JudgeZoneOfRaw(ri, dIdx);
            if (zone.Length > 0) { nodeZone.TryAdd(hp.From, zone); nodeZone.TryAdd(hp.To, zone); }
            if (hp.Kind.Length > 0 || !res.Pipes.TryGetValue(hp.Id, out var po)) continue;      // 밸브 · 펌프는 유속 진단에서 뺌
            _jPipeRaw[hp.Id] = ri;
            double unit = hp.Length > 0 ? Math.Abs(po.Headloss) / hp.Length * 1000 : double.NaN;
            pipes.Add(new HydDiagPipe(hp.Id, po.Velocity, hp.DiaMm, unit, hp.Length, zone));
        }
        // 절점마다 급수전 수 = 그 절점 쪽(관 위 자리가 가까운 끝)에 붙은 계량기
        var taps = new Dictionary<string, int>();
        foreach (var l in _built.Links)
        {
            // [독립 검토 1210] 수요를 실은 바로 그 절점으로 센다(전: 관 위 자리의 가까운 끝 — 곧게 붙인 것 · 공급 점 피하기와 어긋남)
            if (_built.LinkNode.TryGetValue(l.Meter, out string? dn)) taps[dn] = taps.GetValueOrDefault(dn) + 1;
            else if (netOf.TryGetValue(l.Pipe, out var hp)) { string n = l.T < 0.5 ? hp.From : hp.To; taps[n] = taps.GetValueOrDefault(n) + 1; }
        }
        _jNodeAt.Clear();
        var nodes = new List<HydDiagNode>();
        foreach (var n in net.Nodes)
        {
            if (n.Kind != HydroNodeKind.Junction || !res.Nodes.TryGetValue(n.Id, out var no)) continue;
            _jNodeAt[n.Id] = new P2(n.X, n.Y);
            nodes.Add(new HydDiagNode(n.Id, no.Pressure, nodeZone.GetValueOrDefault(n.Id, ""), taps.GetValueOrDefault(n.Id)));
        }
        _jHyd = HydDiag.Run(nodes, pipes, new HydDiagOptions { MinPressureM = lo, MaxPressureM = hi });
        _jHydRes = res;
    }

    private void JudgeRunHydAndSay()
    {
        if (!JudgeHydReady()) { Say("수리 진단 불가 — 사유: ⑧ 해석 미수행", true); return; }
        JudgeRunHyd();
        var t = _jHyd!.PressureTotal; var v = _jHyd.VelocityTotal;
        int bad = (t?.Low ?? 0) + (t?.High ?? 0) + (v?.High ?? 0);
        Say($"수리 진단 완료 · 저수압 {t?.Low ?? 0:N0} · 고수압 {t?.High ?? 0:N0} / 절점 {t?.Nodes ?? 0:N0}개소 · 저유속 {v?.Low ?? 0:N0} · 과유속 {v?.High ?? 0:N0} / 관로 {v?.Pipes ?? 0:N0}개", bad > 0);
    }

    private void JudgeNoRun(string what)
    {
        _dsum.Text = "";
        Problem("d9해석", "해석 미수행");
        ClearList(what);
    }

    private void JudgePressure(StackPanel p)
    {
        if (_jPView == 1) { JudgeCalib(p); return; }      // [조도 보정] — HydroStudio.Diag3.cs
        var (lo, hi) = JudgeLimits();
        _jPmin.Text = N(lo, "0.##"); _jPmax.Text = N(hi, "0.##");
        p.Children.Add(Row(PipeUi.Lab("최소 수압 m"), _jPmin, PipeUi.Lab("최대 수압 m"), _jPmax,
            B("수압 진단", "절점마다 수압을 기준과 견줌 → 기준을 벗어난 절점만 목록에(저수압 먼저 · 줄을 누르면 그 절점으로)", () => { _jPView = 0; JudgeTakeLimits(); JudgeRunHydAndSay(); Go(_step); }, true),
            B("조도 보정", CalTip, () => { _jPView = 1; Go(_step); })));
        p.Children.Add(_dsum);
        var r = JudgeHydNow();
        if (r == null) { JudgeNoRun("수압"); return; }
        var t = r.PressureTotal;
        var sb = new StringBuilder();
        if (t == null) sb.Append("수압 산정 절점 해당 없음");
        else sb.Append($"절점 {t.Nodes:N0}개소 · 저수압 {t.Low:N0} · 고수압 {t.High:N0} · 수압 {N(t.MinM, "0.0")} ~ {N(t.MaxM, "0.0")} m(평균 {N(t.MeanM, "0.0")}) · 기준 {N(lo, "0.#")} ~ {N(hi, "0.#")} m");
        if (r.PressureZones.Count > 1)
        {
            foreach (var z in r.PressureZones.OrderByDescending(q => q.Low + q.High).Take(6))
                sb.Append($"\n{z.Zone} — 미달 {z.Low:N0} · 초과 {z.High:N0} / {z.Nodes:N0}개소 · 최저 {N(z.MinM, "0.0")} · 최고 {N(z.MaxM, "0.0")} · 평균 {N(z.MeanM, "0.0")} m");
            if (r.PressureZones.Count > 6) sb.Append($"\n… 외 구역 {r.PressureZones.Count - 6:N0}개");
        }
        foreach (string w in r.Warnings.Where(x => x.Contains("절점"))) sb.Append("\n알림: " + w);
        _dsum.Text = sb.ToString();
        if (t != null && t.Low + t.High > 0) _dsum.Foreground = PipeUi.Warn;
        var bad = r.Nodes.Where(x => x.Grade != HydPressureGrade.Ok)
            .OrderBy(x => x.Grade == HydPressureGrade.Low ? 0 : 1).ThenBy(x => x.Grade == HydPressureGrade.Low ? x.PressureM : -x.PressureM).ToList();
        ListRows(bad.Count == 0 ? "부적합 절점 — 해당 없음" : $"부적합 절점 — {bad.Count:N0}개소",
            new[] { "절점", "구역", "수압 m", "판정", "급수전" }, new[] { 96.0, 120, 70, 70, 60 },
            bad.Select(x => (new[] { _p.Names.Of(x.Name), x.Zone, N(x.PressureM, "0.0"), HydDiag.Text(x.Grade), x.Taps > 0 ? x.Taps.ToString("N0") : "-" }, _jNodeAt.GetValueOrDefault(x.Name), true)),
            bad.Count, span: 60);
    }

    private void JudgeVelocity(StackPanel p)
    {
        var d = new HydDiagOptions();
        string bands = string.Join(" · ", d.VelocityBands.Select(b => $"{b.FromMm:0}~{b.ToMm:0} mm {b.MinMs:0.0#}~{b.MaxMs:0.0#}")) + $" · 그 밖 {d.FallbackMinMs:0.0#}~{d.FallbackMaxMs:0.0#} m/s";
        p.Children.Add(Row(B("유속 진단", "관마다 유속을 관경별 적정 범위와 견줌(핸드북 표 5.5 — " + bands + ") → 기준을 벗어난 관만 목록에(과유속 먼저 · 줄을 누르면 그 관으로)",
            () => { JudgeRunHydAndSay(); Go(_step); }, true)));
        p.Children.Add(_dsum);
        var r = JudgeHydNow();
        if (r == null) { JudgeNoRun("유속"); return; }
        var t = r.VelocityTotal;
        var sb = new StringBuilder();
        if (t == null) sb.Append("유속 산정 관로 해당 없음");
        else sb.Append($"관로 {t.Pipes:N0}개 · {N(t.LengthM / 1000, "N1")} km · 저유속 {t.Low:N0}(연장 {Nf(t.LowLengthPct, "0.0")} %) · 과유속 {t.High:N0}({Nf(t.HighLengthPct, "0.0")} %) · 유속 {N(t.MinMs, "0.00")} ~ {N(t.MaxMs, "0.00")} m/s · 단위 손실 평균 {Nf(t.MeanUnitHeadloss, "0.0")} · 최대 {Nf(t.MaxUnitHeadloss, "0.0")} m/km");
        if (r.VelocityZones.Count > 1)
        {
            foreach (var z in r.VelocityZones.OrderByDescending(q => q.High).ThenByDescending(q => q.Low).Take(6))
                sb.Append($"\n{z.Zone} — 과유속 {z.High:N0} · 저유속 {z.Low:N0} / {z.Pipes:N0}개 · 유속 {N(z.MinMs, "0.00")} ~ {N(z.MaxMs, "0.00")} m/s · 손실 평균 {Nf(z.MeanUnitHeadloss, "0.0")} m/km");
            if (r.VelocityZones.Count > 6) sb.Append($"\n… 외 구역 {r.VelocityZones.Count - 6:N0}개");
        }
        foreach (string w in r.Warnings.Where(x => x.Contains("관"))) sb.Append("\n알림: " + w);
        _dsum.Text = sb.ToString();
        if (t != null && t.High > 0) _dsum.Foreground = PipeUi.Warn;
        var bad = r.Pipes.Where(x => x.Grade != HydVelocityGrade.Ok)
            .OrderBy(x => x.Grade == HydVelocityGrade.High ? 0 : 1).ThenBy(x => x.Grade == HydVelocityGrade.High ? -x.VelocityMs : x.VelocityMs).ToList();
        var raw = bad.Select(x => _jPipeRaw.TryGetValue(x.Name, out int ri) ? ri : -1).ToList();
        ListRows(bad.Count == 0 ? "부적합 관로 — 해당 없음" : $"부적합 관로 — {bad.Count:N0}개",
            new[] { "관로", "구역", "구경", "유속 m/s", "적정 m/s", "손실 m/km", "판정" }, new[] { 60.0, 110, 50, 66, 80, 70, 60 },
            bad.Select((x, k) => (new[] { raw[k] >= 0 ? (raw[k] + 1).ToString(CultureInfo.InvariantCulture) : _p.Names.Of(x.Name), x.Zone, N(x.DiaMm, "0"), N(x.VelocityMs, "0.00"),
                $"{N(x.MinMs, "0.0#")}~{N(x.MaxMs, "0.0#")}", Nf(x.UnitHeadlossMPerKm, "0.0"), HydDiag.Text(x.Grade) }, raw[k] >= 0 ? MidOf(raw[k]) : new P2(0, 0), x.Grade == HydVelocityGrade.High)),
            bad.Count, span: 60, pipe: DiagPipe(k => k >= 0 && k < raw.Count && raw[k] >= 0 && raw[k] < _raw.Pipes.Count ? _raw.Pipes[raw[k]].Pts.ToList() : null));
    }

    // ───────────────────────────────────────────────────────── 수량(⑦ 의 값)
    /// <summary>구역마다 수량 지표 — ⑦ 누수량 분석이 있으면 그 값 · 없으면 ⑦ 에 넣은 유입 · 사용량. 둘 다 없으면 null.</summary>
    private List<HydQuantityResult>? JudgeQtyNow()
    {
        if (_dstats == null) return null;
        double days = _p.Diag.DaysPerMonth > 0 ? _p.Diag.DaysPerMonth : 30;
        var zones = new List<HydQuantityZone>();
        if (_dleak != null && _dleak.Zones.Count > 0)
        {
            foreach (var z in _dleak.Zones)
            {
                var s = _dstats.FirstOrDefault(q => q.Index == z.Index);
                zones.Add(new HydQuantityZone(z.Name, s?.MainM ?? 0, s?.Meters ?? 0, z.AvgPressureM, z.InflowM3PerDay * days, z.UseM3PerDay * days, days));
            }
            _jQtyFrom = "⑦ 누수량 분석";
        }
        else
        {
            foreach (var s in _dstats)
            {
                if (!_p.Diag.Zones.TryGetValue(s.Name, out var zin) || zin.InflowMonth <= 0) continue;
                double use = zin.UseMonth > 0 ? zin.UseMonth : ZoneUseMonth(s.Index);
                zones.Add(new HydQuantityZone(s.Name, s.MainM, s.Meters, zin.Pressure > 0 ? zin.Pressure : _p.Diag.DefaultPressure, zin.InflowMonth, use, days));
            }
            _jQtyFrom = "⑦ 유입 · 사용량 입력값";
        }
        return zones.Count == 0 ? null : HydDiag.Quantity(zones);
    }

    private void JudgeQuantity(StackPanel p)
    {
        p.Children.Add(Row(B("수량 진단", "구역마다 유수율 = 사용 ÷ 유입 · 무수수량 = 유입 − 사용 · 급수전당 · 배수관 km 당 무수수량 → 판정(유수율 85 % 미만 = 나쁨)", () =>
        {
            _jQty = JudgeQtyNow();
            Say(_jQty == null ? "수량 진단 불가 — 사유: ⑦ 유입유량 미입력" : $"수량 진단 완료 · 구역 {_jQty.Count:N0}개 · 불량 {_jQty.Count(x => x.Verdict == "나쁨"):N0}개소", _jQty == null);
            Go(_step);
        }, true)));
        p.Children.Add(_dsum);
        _jQty = JudgeQtyNow();      // 값이 적어 늘 새로 셈(⑦ 을 고치면 바로 따라옴)
        if (_jQty == null)
        {
            _dsum.Text = "";
            Problem("d9수량", "유입유량 미입력");
            ClearList("수량");
            return;
        }
        var q = _jQty;
        double nrw = q.Where(x => double.IsFinite(x.NonRevenueM3d)).Sum(x => x.NonRevenueM3d);
        int badN = q.Count(x => x.Verdict == "나쁨");
        _dsum.Text = $"구역 {q.Count:N0}개 · 무수수량 합계 {N(nrw, "N1")} ㎥/일 · 불량 {badN:N0}개소 · 자료: {_jQtyFrom}";
        Problem("d9수량", _dstats!.Count > q.Count ? $"유입유량 누락 구역 {_dstats.Count - q.Count:N0}개" : null);
        if (badN > 0) _dsum.Foreground = PipeUi.Warn;
        var rows = q.OrderBy(x => x.Verdict == "나쁨" ? 0 : x.Verdict == "좋음" ? 1 : 2).ThenBy(x => double.IsFinite(x.RevenuePct) ? x.RevenuePct : 999).ToList();
        ListRows($"수량 진단 — 구역 {rows.Count:N0}개",
            new[] { "구역", "유수율 %", "무수율 %", "무수 ㎥/일", "급수전당", "km 당", "급수전/km", "판정" }, new[] { 100.0, 62, 62, 74, 64, 64, 64, 50 },
            rows.Select(x => (new[] { x.Zone, Nf(x.RevenuePct, "0.0"), Nf(x.NonRevenuePct, "0.0"), Nf(x.NonRevenueM3d, "N1"), Nf(x.NrwPerTapM3d, "0.000"), Nf(x.NrwPerKmM3d, "N1"), Nf(x.TapDensityPerKm, "N0"), x.Verdict.Length > 0 ? x.Verdict : "-" },
                JudgeZoneAt(x.Zone), x.Verdict == "나쁨")),
            rows.Count, span: 200, click: DiagClick(k => k >= 0 && k < rows.Count ? () => JudgeGoZone(rows[k].Zone) : null));
    }

    // ───────────────────────────────────────────────────────── 수질(붙여 넣은 검사 값)
    /// <summary>제목 글 → 수질 항목 — 엔진의 이름과 같으면 그것 · 아니면 든 말(긴 말 먼저)로.</summary>
    private static readonly (string Word, WqItem Item)[] WqWords =
    {
        ("총대장균", WqItem.TotalColiform), ("대장균", WqItem.EColi), ("잔류염소", WqItem.FreeChlorine), ("염소이온", WqItem.Chloride), ("염화물", WqItem.Chloride),
        ("일반세균", WqItem.Hpc), ("트리할로메탄", WqItem.Thm), ("THM", WqItem.Thm), ("할로아세틱", WqItem.Haa), ("HAA", WqItem.Haa), ("암모니아", WqItem.Ammonia),
        ("망간", WqItem.Manganese), ("아연", WqItem.Zinc), ("구리", WqItem.Copper), ("탁도", WqItem.Turbidity), ("수소이온", WqItem.Ph), ("철", WqItem.Iron),
    };
    private static readonly Dictionary<string, WqItem> WqCodes = new(StringComparer.Ordinal)
    {
        ["PH"] = WqItem.Ph, ["FE"] = WqItem.Iron, ["CU"] = WqItem.Copper, ["MN"] = WqItem.Manganese, ["ZN"] = WqItem.Zinc,
    };

    private static WqItem? WqItemOf(string head)
    {
        string h = Regex.Replace(head, @"\(.*?\)|\[.*?\]", "").Replace(" ", "").Trim().ToUpperInvariant();
        if (h.Length == 0) return null;
        foreach (WqItem i in Enum.GetValues<WqItem>()) if (WaterQualityDiag.Name(i).Replace(" ", "").ToUpperInvariant() == h) return i;
        if (WqCodes.TryGetValue(h, out var c)) return c;
        foreach (var (w, i) in WqWords) if (h.Contains(w, StringComparison.Ordinal)) return i;
        return null;
    }

    /// <summary>검사 값 글 → 수 — 불검출 · ND = 0 · 검출 = 1 · «&lt;0.1» 은 0.1 · 못 읽으면 NaN.</summary>
    private static double WqNum(string s)
    {
        string u = (s ?? "").Trim().Replace(" ", "").Replace(",", "").ToUpperInvariant();
        if (u.Length == 0 || u == "-") return double.NaN;
        if (u.Contains("불검출") || u.StartsWith("ND", StringComparison.Ordinal) || u.StartsWith("N.D", StringComparison.Ordinal)) return 0;
        if (u.Contains("검출")) return 1;
        var m = Regex.Match(u, @"[-+]?(\d+\.?\d*|\.\d+)(E[-+]?\d+)?");
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
    }

    /// <summary>붙여 넣은 수질 표를 읽는다 — 첫 줄 = 제목(지점 · 채수일 · X · Y · 항목들) · 다음 줄부터 검사마다 한 줄(탭 · 없으면 쉼표).</summary>
    private void JudgeParseWq(string text)
    {
        _jWq = null; _jWqBasic = null; _jWqSafety = null; _jWqAt.Clear(); _jWqCols = ""; _jWqMiss = "";
        var lines = (text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count < 2) { _jWqMiss = "자료 2줄 미만(제목 + 값)"; return; }
        char sep = lines[0].Contains('\t') ? '\t' : ',';
        var head = lines[0].Split(sep).Select(h => h.Trim()).ToArray();
        int pc = -1, dc = -1, xc = -1, yc = -1;
        var items = new Dictionary<int, WqItem>();
        var got = new List<string>(); var miss = new List<(int Col, string Head)>();
        for (int c = 0; c < head.Length; c++)
        {
            string h = head[c], u = h.Replace(" ", "").ToUpperInvariant();
            if (u.Length == 0) continue;
            if (pc < 0 && (u.Contains("지점") || u.Contains("장소") || u.Contains("위치") || u.Contains("절점") || u.Contains("NODE"))) { pc = c; continue; }
            if (dc < 0 && (u.Contains("일자") || u.Contains("날짜") || u.Contains("채수일") || u.Contains("DATE") || u.Contains("년월"))) { dc = c; continue; }
            if (xc < 0 && (u == "X" || u.Contains("X좌표") || u.Contains("좌표X"))) { xc = c; continue; }
            if (yc < 0 && (u == "Y" || u.Contains("Y좌표") || u.Contains("좌표Y"))) { yc = c; continue; }
            if (WqItemOf(h) is WqItem wi && !items.ContainsValue(wi))
            {
                items[c] = wi;
                string name = WaterQualityDiag.Name(wi);
                got.Add(h.Replace(" ", "") == name.Replace(" ", "") ? name : $"{name}(«{h}»)");
            }
            else miss.Add((c, h));
        }
        if (pc < 0)      // 지점 열 이름이 없으면 항목이 아닌 첫 열을 지점으로
        {
            var first = miss.OrderBy(m => m.Col).FirstOrDefault(m => m.Col != dc && m.Col != xc && m.Col != yc);
            if (first.Head != null) { pc = first.Col; miss.Remove(first); }
        }
        _jWqMiss = string.Join(" · ", miss.Select(m => m.Head));
        if (pc < 0) { _jWqMiss = "지점 열 미확인" + (_jWqMiss.Length > 0 ? " · " + _jWqMiss : ""); return; }
        if (items.Count == 0) { _jWqMiss = "항목 열 불일치" + (_jWqMiss.Length > 0 ? " · " + _jWqMiss : ""); return; }
        var samples = new List<WqSample>();
        var ko = CultureInfo.GetCultureInfo("ko-KR");
        for (int r = 1; r < lines.Count; r++)
        {
            var cells = lines[r].Split(sep);
            string Cell(int c) => c >= 0 && c < cells.Length ? cells[c].Trim() : "";
            string pt = Cell(pc);
            if (pt.Length == 0) continue;
            var vals = new Dictionary<WqItem, double>();
            foreach (var (c, it) in items) { double v = WqNum(Cell(c)); if (double.IsFinite(v)) vals[it] = v; }
            if (vals.Count == 0) continue;
            DateTime? date = null;
            string ds = Cell(dc);
            if (ds.Length > 0)
            {
                if (DateTime.TryParse(ds, ko, DateTimeStyles.None, out var dt)) date = dt;
                else if (ds.Length >= 8 && DateTime.TryParseExact(ds[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d8)) date = d8;
            }
            samples.Add(new WqSample(pt, date, vals));
            if (!_jWqAt.ContainsKey(pt))
            {
                double x = WqNum(Cell(xc)), y = WqNum(Cell(yc));
                if (double.IsFinite(x) && double.IsFinite(y) && x != 0 && y != 0) _jWqAt[pt] = new P2(x, y);
            }
        }
        if (samples.Count == 0) { _jWqMiss = "검사 값 판독 불가" + (_jWqMiss.Length > 0 ? " · " + _jWqMiss : ""); return; }
        // 자리를 안 준 지점 — 이름이 절점(안쪽 이름 N12 · EPANET 이름)이면 그 절점 자리
        if (_built != null)
            foreach (string pt in samples.Select(s => s.Point).Distinct().Where(pt => !_jWqAt.ContainsKey(pt)).ToList())
            {
                var node = _built.Net.Node(pt) ?? _built.Net.Node(_p.Names.InnerOf(pt, true));
                if (node != null) _jWqAt[pt] = new P2(node.X, node.Y);
            }
        _jWq = samples;
        _jWqBasic = WaterQualityDiag.Basic(samples);
        _jWqSafety = WaterQualityDiag.SafetyByPoint(samples);
        _jWqCols = string.Join(" · ", got);
    }

    private void JudgeEnsureWq() { string t = _p.Diag.WqText ?? ""; if (_jWq == null && t.Trim().Length > 0) JudgeParseWq(t); }

    private void JudgePasteWq()
    {
        string text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        if (text.Trim().Length == 0) { Say("수질 입력 불가 — 사유: 복사한 표 미확인", true); return; }
        JudgeParseWq(text);
        if (_jWq == null) { Say("수질 판독 불가 — 사유: " + (_jWqMiss.Length > 0 ? _jWqMiss : "제목 줄 · 값 줄 미확인"), true); return; }
        _p.Diag.WqText = text;
        int pts = _jWq.Select(s => s.Point).Distinct().Count();
        Say($"수질 입력 완료 · 지점 {pts:N0}개소 · 검사 {_jWq.Count:N0}건 · 항목 {_jWqCols.Split(" · ").Length:N0}개" + (_jWqMiss.Length > 0 ? " · 불일치 열: " + _jWqMiss : ""), _jWqMiss.Length > 0);
    }

    /// <summary>수질 지점이 든 구역 이름 — 자리를 모르면 구역이 하나일 때만 그 구역(아니면 빈 글).</summary>
    private string JudgeWqZone(string point)
    {
        if (_dset == null || _dstats == null) return "";
        if (_jWqAt.TryGetValue(point, out var at)) { int z = _dset.ZoneOf(at); return z >= 0 && z < _dset.Zones.Count ? _dset.Zones[z].Name : ""; }
        return _dstats.Count == 1 ? _dstats[0].Name : "";
    }

    /// <summary>구역마다 수질 검사 값의 기준 위반 수 · 검사 값 수.</summary>
    private Dictionary<string, (int Viol, int Count)> JudgeWqByZone()
    {
        var m = new Dictionary<string, (int Viol, int Count)>();
        if (_jWq == null) return m;
        foreach (var s in _jWq)
        {
            string z = JudgeWqZone(s.Point);
            if (z.Length == 0) continue;
            var (v, c) = m.GetValueOrDefault(z);
            foreach (var (item, val) in s.Values) { c++; if (WaterQualityDiag.Violates(item, val)) v++; }
            m[z] = (v, c);
        }
        return m;
    }

    private static List<(double TempC, double Kb)> JudgeKbPoints(string text)
    {
        var pts = new List<(double TempC, double Kb)>();
        foreach (string part in (text ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split(':', '=');
            if (kv.Length == 2 && double.TryParse(kv[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && double.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double k))
                pts.Add((t, k));
        }
        return pts;
    }

    /// <summary>Kb 한 줄 — screen = 화면 요약에 적을 글(Kb 점이 없으면 빈 글 — 그 알림은 상태 칸으로).</summary>
    private string JudgeKbLine(bool screen = false)
    {
        var pts = JudgeKbPoints(JudgeEx(ExKb, KbDefault));
        double t = JudgeExNum(ExTemp, 13);
        double kb = WaterQualityDiag.KbAt(pts, t);
        return double.IsFinite(kb)
            ? $"잔류염소 Kb · 수온 {N(t, "0.#")} ℃ · {N(kb, "0.0000")} /시간({N(WaterQualityDiag.PerDay(kb), "0.000")} /일)" + (pts.Select(q => q.TempC).Distinct().Count() < 2 ? " · 온도 보정 불가(Kb 점 1개)" : "")
            : screen ? "" : "Kb 산정 불가 — 사유: Kb 점 미입력(예 5:-0.0020, 18:-0.0062)";
    }

    private void JudgeQuality(StackPanel p)
    {
        _jTemp.Text = N(JudgeExNum(ExTemp, 13), "0.#"); _jKb.Text = JudgeEx(ExKb, KbDefault);
        JudgeEnsureWq();
        bool has = _jWq != null;
        p.Children.Add(Row(B("붙여 넣기", WqPasteTip, () => { JudgePasteWq(); Go(_step); }, !has),
            B("기초진단", "지점 × 항목마다 평균 · 최소 · 최대 · 기준 위반 수 · 위반율(위반 많은 것 먼저)", () => { _jWqView = 0; Go(_step); }, has && _jWqView == 0),
            B("일반진단", "지점마다 수질안전성 점수(100점) · 등급(Ⅰ 양호 ~ Ⅳ 부족) — 항목마다 그 지점의 가장 큰 값으로 · 점수 낮은 지점 먼저", () => { _jWqView = 1; Go(_step); }, has && _jWqView == 1)));
        p.Children.Add(Row(PipeUi.Lab("수온 ℃"), _jTemp, PipeUi.Lab("Kb 점"), _jKb,
            B("Kb 산정", "그 수온의 잔류염소 수체반응계수 Kb(1/시간 · 감쇄라 음수)를 요약에 — 점이 둘 이상이면 아레니우스 식으로 온도 보정(설명서 58 ~ 62쪽)", () =>
            {
                JudgeExtra[ExTemp] = N(Num(_jTemp, 13), "0.##"); JudgeExtra[ExKb] = _jKb.Text.Trim();
                Say(JudgeKbLine()); Go(_step);
            })));
        p.Children.Add(_dsum);
        string kbLine = JudgeKbLine(true);
        Problem("d9Kb", kbLine.Length == 0 ? "Kb 점 미입력" : null);
        if (!has)
        {
            _dsum.Text = kbLine;
            Problem("d9수질", _jWqMiss.Length > 0 ? "수질 판독 불가 — 사유: " + _jWqMiss : null);
            ClearList("수질");
            return;
        }
        var wq = _jWq!;
        var points = wq.Select(s => s.Point).Distinct().ToList();
        int noAt = points.Count(pt => !_jWqAt.ContainsKey(pt));
        var sb = new StringBuilder($"지점 {points.Count:N0}개소 · 검사 {wq.Count:N0}건 · 항목: {_jWqCols}");
        Problem("d9수질", _jWqMiss.Length > 0 ? "불일치 열: " + _jWqMiss : null);
        if (_jWqView == 0)
        {
            var whole = WaterQualityDiag.Basic(wq.Select(s => s with { Point = "" }));
            var viol = whole.Where(x => x.Violations > 0).OrderByDescending(x => x.ViolationPct).ToList();
            sb.Append("\n" + (viol.Count == 0 ? "기준 위반 해당 없음" : "위반: " + string.Join(" · ", viol.Select(x => $"{WaterQualityDiag.Name(x.Item)} {x.Violations}/{x.Count}({Nf(x.ViolationPct, "0.#")} %)"))));
            if (viol.Count > 0) _dsum.Foreground = PipeUi.Warn;
        }
        else if (_jWqSafety != null)
        {
            var g = _jWqSafety.GroupBy(s => s.Grade).ToDictionary(x => x.Key, x => x.Count());
            sb.Append($"\n등급: Ⅰ 양호 {g.GetValueOrDefault(1)} · Ⅱ 적정 {g.GetValueOrDefault(2)} · Ⅲ 미흡 {g.GetValueOrDefault(3)} · Ⅳ 부족 {g.GetValueOrDefault(4)}" + (g.GetValueOrDefault(0) > 0 ? $" · 평가 불가 {g[0]}" : "") + "개소");
            if (g.GetValueOrDefault(3) + g.GetValueOrDefault(4) > 0) _dsum.Foreground = PipeUi.Warn;
        }
        Problem("d9자리", noAt > 0 ? $"수질 지점 위치 미확인 {noAt:N0}개소" : null);
        if (kbLine.Length > 0) sb.Append("\n" + kbLine);
        _dsum.Text = sb.ToString();
        Action? NoAt(string pt) => _jWqAt.ContainsKey(pt) ? null : new Action(() => Say($"지점 이동 불가 — 사유: «{pt}» 위치 미확인", true));
        if (_jWqView == 0)
        {
            var rows = (_jWqBasic ?? new List<WqItemStats>()).OrderByDescending(x => x.Violations).ThenByDescending(x => x.ViolationPct).ThenBy(x => x.Point, StringComparer.Ordinal).ThenBy(x => x.Item).ToList();
            ListRows($"기초진단 — 지점 × 항목 {rows.Count:N0}건",new[] { "지점", "항목", "횟수", "평균", "최소", "최대", "위반", "위반율 %", "기준" }, new[] { 100.0, 100, 40, 60, 60, 60, 40, 60, 120 },
                rows.Select(x => (new[] { x.Point, WaterQualityDiag.Name(x.Item), x.Count.ToString("N0"), Nf(x.Mean, "0.###"), Nf(x.Min, "0.###"), Nf(x.Max, "0.###"), x.Violations.ToString("N0"), Nf(x.ViolationPct, "0.#"), x.Standard },
                    _jWqAt.GetValueOrDefault(x.Point), x.Violations > 0)),
                rows.Count, span: 80, click: DiagClick(k => k >= 0 && k < rows.Count ? NoAt(rows[k].Point) : null));
        }
        else
        {
            var rows = (_jWqSafety ?? new List<WqSafety>()).OrderBy(x => x.Grade == 0 ? 1 : 0).ThenBy(x => double.IsFinite(x.Score) ? x.Score : 999).ThenBy(x => x.Point, StringComparer.Ordinal).ToList();
            ListRows($"일반진단(수질안전성) — 지점 {rows.Count:N0}개소",new[] { "지점", "구역", "점수", "등급", "저조 항목", "누락 항목" }, new[] { 110.0, 96, 56, 80, 170, 64 },
                rows.Select(x =>
                {
                    string low = x.Conditions.Count == 0 ? "-" : string.Join(" · ", x.Conditions.Where(c => c.Value < 1).OrderBy(c => c.Value).Take(3).Select(c => $"{WaterQualityDiag.Name(c.Key)} {N(c.Value, "0.##")}"));
                    return (new[] { x.Point, JudgeWqZone(x.Point), Nf(x.Score, "0.0"), x.GradeText, low.Length > 0 ? low : "해당 없음", x.Missing.Count.ToString("N0") }, _jWqAt.GetValueOrDefault(x.Point), x.Grade >= 3);
                }),
                rows.Count, span: 80, click: DiagClick(k => k >= 0 && k < rows.Count ? NoAt(rows[k].Point) : null));
        }
    }

    // ───────────────────────────────────────────────────────── 시설(관 상태)
    /// <summary>
    /// 관망 자료로 채운 진단 관 — 관재질 · 설치 연도 · 구경 · 길이 · 구역 · 사고 건수(사고이력이 있을 때) · 분기 수(= 붙은 급수전 · 계량기가 있을 때) ·
    /// 최대수압(⑧ 해석의 양 끝 절점 가운데 큰 값 ÷ 10 = kgf/㎠) · 매설깊이(속성 «토피 · 심도» · 없으면 관 중심 깊이 − 반지름) · 관 두께(속성 «두께 · THK»).
    /// 수질부식성 · 토양 · 도로형태 · 전기방식 · 라이닝 수명은 관망 자료에 없어 비움(엔진이 빼고 셈).
    /// </summary>
    private List<AssetPipe> JudgeAssetPipes()
    {
        var dIdx = JudgeDsetIndex();
        var netOf = JudgeHydReady() ? JudgeNetOfRaw() : new Dictionary<int, HydroPipe>();
        bool leaks = _p.Facilities.Any(f => f.Kind == DiagKind.Leak), meters = _p.Meters.Any(m => m.Layer != DemLayer);
        // ★[중간 점검 1209 W-G3] 모든 해의 누수지점 수(LeakCount)를 넣고 파손율은 자료 기간(BreakYears)으로 나눠 사고이력이 길면 파손율이 부풀었다
        //   → 분석 연도(점수평가와 같은 올해) − 자료 기간 + 1 ~ 분석 연도 안의 것만(관별) · 연도 없는 지점은 기간 안으로 세고 그 수를 알림에
        var (fromY, toY) = LeakWindow();
        _jLeakNoYear = 0;
        int[]? leakIn = leaks && _dset != null ? _dset.LeakCountInYears(fromY, toY, out _jLeakNoYear) : null;
        var list = new List<AssetPipe>();
        foreach (int i in JudgeMainPipes())
        {
            var q = _raw.Pipes[i];
            int y = YearOf(q);
            bool inSet = dIdx.TryGetValue(i, out int k);
            double? pres = null;
            if (netOf.TryGetValue(i, out var hp) && _res!.Nodes.TryGetValue(hp.From, out var a) && _res.Nodes.TryGetValue(hp.To, out var b)) pres = Math.Max(0, Math.Max(a.Pressure, b.Pressure)) / 10.0;
            double? depth = JudgePropNum(q.Props, "토피", "심도", "매설깊이") ?? (_p.Depth > 0 ? Math.Max(0, _p.Depth - q.DiaMm / 2000.0) : (double?)null);
            list.Add(new AssetPipe
            {
                Name = RawId(i), NodeA = JudgeEndKey(q.Pts[0]), NodeB = JudgeEndKey(q.Pts[^1]), LengthM = q.Length, Material = MatOf(q), DiameterMm = q.DiaMm,
                InstallYear = y > 0 ? y : (int?)null, Zone = JudgeZoneOfRaw(i, dIdx),
                BreakCount = leakIn != null && inSet ? leakIn[k] : (int?)null,
                BranchCount = meters && inSet ? _dset!.Conns[k] : (int?)null,
                MaxPressureKgf = pres, DepthM = depth, WallThicknessMm = JudgePropNum(q.Props, "두께", "THK"),
            });
        }
        return list;
    }

    /// <summary>관 끝 자리 → 이음 이름(5 cm 칸) — 같은 칸에 끝이 닿은 관끼리 이어진 것으로 봄(진단구간 묶기).</summary>
    private static string JudgeEndKey(P2 a) => Math.Round(a.X / 0.05).ToString("0", CultureInfo.InvariantCulture) + ":" + Math.Round(a.Y / 0.05).ToString("0", CultureInfo.InvariantCulture);

    private void JudgeTakeAsset()
    {
        JudgeTakeYears();
        JudgeExtra[ExLoose] = _jLoose.IsChecked == true ? "1" : "0";
    }

    private void JudgeAssetScore()
    {
        if (!JudgeEnsureSet(null)) return;
        _jAssets = JudgeAssetPipes();
        _jBreak = null;
        if (_jAssets.Count == 0) { _jSegs = null; _jSegScores = null; _jPipeScores = null; Say("점수평가 불가 — 사유: 진단 대상 관로 미입력", true); return; }
        int year = DateTime.Now.Year;
        _jSegs = AssetSegmenter.Split(_jAssets, new AssetSegmentOptions { AnalysisYear = year });
        var o = new AssetScoreOptions { AnalysisYear = year, BreakYears = JudgeYears() };
        if (JudgeEx(ExLoose, "1") == "1") o.MinWeightSum = 0;
        _jSegScores = AssetScoring.ScoreSegments(_jSegs, _jAssets, o, out var pr);
        _jPipeScores = pr;
        var ss = _jSegScores;
        Say($"점수평가 완료 · 구간 {ss.Count:N0}개 · Ⅰ {ss.Count(s => s.Grade == 1):N0} · Ⅱ {ss.Count(s => s.Grade == 2):N0} · Ⅲ {ss.Count(s => s.Grade == 3):N0} · 미산정 {ss.Count(s => s.Grade == 0):N0}"
            + (_jLeakNoYear > 0 ? $" · 연도 없는 누수지점 {_jLeakNoYear:N0}개는 기간 안으로 셈" : ""), ss.Any(s => s.Grade == 3));
    }

    private void JudgePhysical()
    {
        if (!JudgeEnsureSet(null)) return;
        _jAssets = JudgeAssetPipes();
        var o = new AssetPhysicalOptions { AnalysisYear = DateTime.Now.Year };
        _jPhys = _jAssets.Select(q => AssetPhysical.Run(q, o)).ToList();
        int done = _jPhys.Count(r => r.Grade > 0);
        Say(done == 0 ? "물리적 모델 산정 불가 — 사유: 요약의 «산정 불가» 참조" : $"물리적 모델 산정 완료 · 관로 {done:N0}개 · Ⅲ 교체 {_jPhys.Count(r => r.Grade == 3):N0}개", done == 0 || _jPhys.Any(r => r.Grade == 3));
    }

    /// <summary>사고이력(누수지점) 가운데 관에 붙고 연도가 있는 것 — 손익분기의 파손 기록.</summary>
    private List<AssetBreak> JudgeBreaks(out int noYear, out int noPipe)
    {
        var list = new List<AssetBreak>(); noYear = 0; noPipe = 0;
        if (_dset == null) return list;
        for (int k = 0; k < _dset.Points.Count; k++)
        {
            var pt = _dset.Points[k];
            if (pt.Kind != DiagKind.Leak) continue;
            int pi = _dset.PointPipe[k];
            if (pi < 0 || pi >= _dset.Pipes.Count) { noPipe++; continue; }
            int y = JudgeYearIn(pt.Props);
            if (y <= 0) { noYear++; continue; }
            list.Add(new AssetBreak(_dset.Pipes[pi].Id, y));
        }
        return list;
    }

    private void JudgeBreakEven()
    {
        if (_jSegs == null) JudgeAssetScore();
        if (_jSegs == null) return;
        var breaks = JudgeBreaks(out int noYear, out int noPipe);
        int leaks = _p.Facilities.Count(f => f.Kind == DiagKind.Leak);
        _jBreak = AssetBreakEven.Run(_jSegs, breaks, new AssetBreakEvenOptions { AnalysisYear = DateTime.Now.Year });
        _jBreakBad = leaks == 0 ? "사고이력 미입력"
            : breaks.Count == 0 ? $"사고 {leaks:N0}건 연도 미입력" + (noPipe > 0 ? $" · 관로 미연결 사고 {noPipe:N0}건" : "")
            : "";
        _jBreakNote = breaks.Count == 0 ? ""
            : $"사고 {breaks.Count:N0}건(연도 확인)" + (noYear > 0 ? $" · 연도 미입력 {noYear:N0}건 제외" : "") + (noPipe > 0 ? $" · 관로 미연결 {noPipe:N0}건 제외" : "");
        int done = _jBreak.Count(r => r.Grade > 0);
        Say($"손익분기 산정 완료 · 구간 {_jBreak.Count:N0}개 중 산정 {done:N0}개 · Ⅲ 빨리 교체 {_jBreak.Count(r => r.Grade == 3):N0}개", done == 0);
    }

    private void JudgeFacility(StackPanel p)
    {
        _jYears.Text = JudgeYears().ToString(CultureInfo.InvariantCulture);
        _jLoose.IsChecked = JudgeEx(ExLoose, "1") == "1";
        _jLoose.Margin = new Thickness(6, 4, 12, 6);
        p.Children.Add(Row(PipeUi.Lab("자료 기간(년)"), _jYears, _jLoose));
        p.Children.Add(Row(
            B("구간 분할 + 점수평가", "관재질 · 구경 · 매설연수 · 구역이 같고 이어진 관을 진단구간(1 km 기준)으로 묶고 → 관 상태 점수(100점) · 등급(2021 매뉴얼 표 2-75 · 2-76) — 나쁜 등급 먼저 · 줄을 누르면 그 구간의 관들",
                () => { JudgeTakeAsset(); JudgeAssetScore(); _jAssetView = 0; Go(_step); }, _jAssetView == 0),
            B("물리적 모델", "관마다 부식이 자라는 만큼 남은 두께 · 강도로 안전계수를 해마다 셈 → 지금 안전계수 · 등급 · 잔존수명(설명서 110 ~ 114쪽) — 관 두께(속성 «관두께» mm)와 ⑧ 해석 수압이 있어야 셈",
                () => { JudgeTakeAsset(); JudgePhysical(); _jAssetView = 1; Go(_step); }, _jAssetView == 1),
            B("손익분기", "구간마다 해마다 쌓인 파손으로 파손 모델(GPBM)을 맞추고, 보수비 = 교체비가 되는 해(경제적 교체 시기) · 잔존수명(설명서 115 ~ 120쪽) — 사고이력의 연도가 있어야 셈 · 비용은 설명서 119쪽 추세식",
                () => { JudgeTakeAsset(); JudgeBreakEven(); _jAssetView = 2; Go(_step); }, _jAssetView == 2),
            B("직접평가", "현장 조사값으로 관마다 5등급(Ⅰ 양호 ~ Ⅴ 교체) · 조치(2021 매뉴얼 표 3-24 ~ 3-29)\n" + DirPasteTip,
                () => { JudgeTakeAsset(); _jAssetView = 3; Go(_step); }, _jAssetView == 3)));
        if (_jAssetView == 3) p.Children.Add(JudgeDirectBar());      // HydroStudio.Diag3.cs
        p.Children.Add(_dsum);
        switch (_jAssetView)
        {
            case 1: JudgeShowPhysical(); break;
            case 2: JudgeShowBreakEven(); break;
            case 3: JudgeShowDirect(); break;
            default: JudgeShowScore(); break;
        }
    }

    /// <summary>관망 자료가 점수평가 항목을 얼마나 채우는지 한 줄.</summary>
    private string JudgeAssetData()
    {
        var a = _jAssets ?? new List<AssetPipe>();
        int n = a.Count;
        return $"자료: 설치 연도 {a.Count(x => x.InstallYear.HasValue):N0}/{n:N0} · 관재질 {a.Count(x => x.Material.Trim().Length > 0):N0}/{n:N0} · 수압 {(a.Any(x => x.MaxPressureKgf.HasValue) ? "반영" : "미반영")} · 사고 {(a.Any(x => x.BreakCount.HasValue) ? $"반영({LeakWindow().From}~{LeakWindow().To} · {JudgeYears()}년)" : "미반영")} · 급수전(분기) {(a.Any(x => x.BranchCount.HasValue) ? "반영" : "미반영")}"
            + (_jLeakNoYear > 0 && a.Any(x => x.BreakCount.HasValue) ? $"\n연도 없는 누수지점 {_jLeakNoYear:N0}개는 기간 안으로 셈" : "");      // ★[중간 점검 1209 W-G3]
    }

    private void JudgeShowScore()
    {
        if (_jSegs == null || _jSegScores == null)
        {
            _dsum.Text = "";
            ClearList("진단구간");
            return;
        }
        var segs = _jSegs.ToDictionary(s => s.Id);
        var ss = _jSegScores;
        // 구간의 자료 비율 = 관마다 «자료가 있는 항목의 가중치 합»을 연장으로 평균(관종마다 가중치 합 = 1)
        var used = (_jPipeScores ?? Array.Empty<AssetScoreResult>()).GroupBy(r => r.PipeName).ToDictionary(g => g.Key, g => g.First());
        double Data(AssetSegment s)
        {
            double w = 0, l = 0;
            foreach (string n in s.PipeNames) if (used.TryGetValue(n, out var r) && r.WeightUsed > 0) { double len = Math.Max(r.LengthM, 0.001); w += r.WeightUsed * len; l += len; }
            return l > 0 ? w / l : double.NaN;
        }
        int g1 = ss.Count(s => s.Grade == 1), g2 = ss.Count(s => s.Grade == 2), g3 = ss.Count(s => s.Grade == 3), g0 = ss.Count(s => s.Grade == 0);
        var why0 = ss.Where(s => s.Grade == 0 && s.Note.Length > 0).GroupBy(s => s.Note.Split('(')[0].Split(" — ")[0].Trim()).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} {g.Count():N0}");
        _dsum.Text = $"구간 {ss.Count:N0}개 · 관로 {ss.Sum(s => s.Pipes):N0}개 · {N(ss.Sum(s => s.LengthM) / 1000, "N1")} km · Ⅰ 양호 {g1:N0} · Ⅱ 노후 진행 {g2:N0} · Ⅲ 노후 심함 {g3:N0} · 미산정 {g0:N0}"
            + (g0 > 0 ? "(" + string.Join(" · ", why0) + ")" : "") + "\n" + JudgeAssetData();
        if (g3 > 0) _dsum.Foreground = PipeUi.Warn;
        var rows = ss.OrderBy(s => s.Grade == 0 ? 9 : -s.Grade).ThenBy(s => s.Score ?? 999).ToList();
        ListRows($"진단구간 점수평가 — {rows.Count:N0}개",
            new[] { "구간", "관종", "구경", "설치", "연장 m", "점수", "등급", "조치", "자료" }, new[] { 50.0, 70, 54, 50, 64, 50, 100, 110, 46 },
            rows.Select(s =>
            {
                var g = segs.TryGetValue(s.SegmentId, out var sg) ? sg : null;
                return (new[] { s.SegmentId, g != null && g.Material.Length > 0 ? g.Material : AssetMaterials.Label(s.Material), g?.DiameterText ?? "-", g?.MeanInstallYear?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    N(s.LengthM, "N0"), s.Score is double sc ? N(sc, "0.0") : "-", s.GradeText.Length > 0 ? s.GradeText : s.Note.Length > 0 ? s.Note : "-", s.Action.Length > 0 ? s.Action : "-",
                    g != null ? Nf(Data(g) * 100, "0") + "%" : "-" }, JudgeSegAt(g), s.Grade == 3);
            }),
            rows.Count, span: 100, click: DiagClick(k =>
            {
                if (k < 0 || k >= rows.Count || !segs.TryGetValue(rows[k].SegmentId, out var g)) return null;
                var s = rows[k];
                return () =>
                {
                    var shapes = JudgeShapes(g.PipeNames);
                    if (shapes.Count > 0) GoGroup(shapes);
                    Say($"{g.Id} 선택 · {g.Label} · 관로 {g.PipeNames.Count:N0}개 · {N(g.LengthM, "N0")} m" + (s.WorstPipe.Length > 0 && RawIndexOf(s.WorstPipe) >= 0 ? $" · 최저 점수 관로 {RawIndexOf(s.WorstPipe) + 1}" : "") + (s.Note.Length > 0 ? " · " + s.Note : ""), s.Grade == 3);
                };
            }));
    }

    private void JudgeShowPhysical()
    {
        if (_jPhys == null)
        {
            _dsum.Text = "";
            ClearList("물리적 모델");
            return;
        }
        var ph = _jPhys;
        var pipes = (_jAssets ?? new List<AssetPipe>()).GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First());
        int done = ph.Count(r => r.Grade > 0);
        var fail = ph.Where(r => r.Grade == 0).GroupBy(r => r.Note.Length > 0 ? r.Note.Split(" · ")[0] : "산정 불가").OrderByDescending(g => g.Count()).Take(4).ToList();
        var sb = new StringBuilder($"관로 {ph.Count:N0}개 중 산정 {done:N0} · Ⅰ 구조 양호 {ph.Count(r => r.Grade == 1):N0} · Ⅱ 보강 필요 {ph.Count(r => r.Grade == 2):N0} · Ⅲ 교체 {ph.Count(r => r.Grade == 3):N0}");
        if (fail.Count > 0) sb.Append("\n산정 불가: " + string.Join(" · ", fail.Select(g => $"{g.Key} {g.Count():N0}")));
        var lack = new List<string>();
        if (fail.Any(g => g.Key.Contains("두께"))) lack.Add("관 두께 미입력");
        if (fail.Any(g => g.Key.Contains("수압"))) lack.Add("수압 해석 미수행");
        Problem("d9시설", lack.Count > 0 ? string.Join(" · ", lack) : null);
        if (ph.Any(r => r.Grade > 0 && r.Note.Contains("매설깊이"))) sb.Append($"\n매설깊이 미입력 관로 — {N(new AssetPhysicalOptions().DefaultDepthM, "0.0#")} m 적용");
        _dsum.Text = sb.ToString();
        if (ph.Any(r => r.Grade == 3) || done == 0) _dsum.Foreground = PipeUi.Warn;
        var rows = ph.OrderBy(r => r.Grade == 0 ? 9 : -r.Grade).ThenBy(r => r.SfNow ?? 999).ToList();
        int horizon = new AssetPhysicalOptions().HorizonYears;
        ListRows($"물리적 모델 — 관로 {rows.Count:N0}개",
            new[] { "관로", "관종", "구경", "설치", "안전계수", "등급", "잔존수명", "조치", "비고" }, new[] { 54.0, 64, 50, 50, 64, 96, 64, 100, 150 },
            rows.Select(r =>
            {
                int ri = RawIndexOf(r.PipeName);
                pipes.TryGetValue(r.PipeName, out var a);
                string remain = r.Grade == 0 ? "-" : r.RemainingYears is int ry ? ry.ToString("N0") + "년" : horizon + "년 초과";
                return (new[] { (ri + 1).ToString(CultureInfo.InvariantCulture), a != null && a.Material.Trim().Length > 0 ? a.Material.Trim() : "-", a != null ? N(a.DiameterMm, "0") : "-",
                    a?.InstallYear?.ToString(CultureInfo.InvariantCulture) ?? "-", r.SfNow is double sf ? N(sf, "0.00") : "-", r.GradeText.Length > 0 ? r.GradeText : "-", remain,
                    r.Action.Length > 0 ? r.Action : "-", r.Note }, ri >= 0 && ri < _raw.Pipes.Count ? MidOf(ri) : new P2(0, 0), r.Grade == 3);
            }),
            rows.Count, span: 60, pipe: DiagPipe(k =>
            {
                int ri = k >= 0 && k < rows.Count ? RawIndexOf(rows[k].PipeName) : -1;
                return ri >= 0 && ri < _raw.Pipes.Count ? _raw.Pipes[ri].Pts.ToList() : null;
            }));
    }

    private void JudgeShowBreakEven()
    {
        if (_jBreak == null || _jSegs == null)
        {
            _dsum.Text = "";
            ClearList("손익분기");
            return;
        }
        var segs = _jSegs.ToDictionary(s => s.Id);
        var be = _jBreak;
        var bo = new AssetBreakEvenOptions();
        int done = be.Count(r => r.Grade > 0);
        var why = be.Where(r => r.Grade == 0 && r.Note.Length > 0).GroupBy(r => r.Note.StartsWith("파손", StringComparison.Ordinal) ? $"파손 {bo.MinBreaks}건 미만" : r.Note).OrderByDescending(g => g.Count()).Take(3);
        _dsum.Text = $"구간 {be.Count:N0}개 중 산정 {done:N0} · Ⅰ 계속 사용 {be.Count(r => r.Grade == 1):N0} · Ⅱ 다시 진단 {be.Count(r => r.Grade == 2):N0} · Ⅲ 빨리 교체 {be.Count(r => r.Grade == 3):N0}"
            + (be.Count - done > 0 ? $"\n산정 불가 {be.Count - done:N0}: " + string.Join(" · ", why.Select(g => $"{g.Key} {g.Count():N0}")) : "")
            + (_jBreakNote.Length > 0 ? "\n" + _jBreakNote : "") + $"\n할인율 {N(bo.DiscountRate * 100, "0.0#")} %";
        Problem("d9시설", _jBreakBad.Length > 0 ? _jBreakBad : null);
        if (done == 0 || be.Any(r => r.Grade == 3)) _dsum.Foreground = PipeUi.Warn;
        var rows = be.OrderBy(r => r.Grade == 0 ? 9 : -r.Grade).ThenBy(r => r.RemainingYears ?? 9999).ThenByDescending(r => r.Breaks).ToList();
        ListRows($"손익분기 — 구간 {rows.Count:N0}개",
            new[] { "구간", "연장 m", "파손", "한계 건/년", "교체 연수", "잔존수명", "등급", "조치", "비고" }, new[] { 50.0, 64, 44, 70, 64, 64, 96, 96, 150 },
            rows.Select(r => (new[] { r.SegmentId, N(r.LengthM, "N0"), r.Breaks.ToString("N0"), Nf(r.ThresholdRate, "0.00"), r.OptimalAge is double oa ? N(oa, "0") + "년" : "-",
                r.RemainingYears is double ry ? N(ry, "0") + "년" : "-", r.GradeText.Length > 0 ? r.GradeText : "-", r.Action.Length > 0 ? r.Action : "-", r.Note },
                JudgeSegAt(segs.GetValueOrDefault(r.SegmentId)), r.Grade == 3)),
            rows.Count, span: 100, click: DiagClick(k =>
            {
                if (k < 0 || k >= rows.Count || !segs.TryGetValue(rows[k].SegmentId, out var g)) return null;
                var r = rows[k];
                return () =>
                {
                    var shapes = JudgeShapes(g.PipeNames);
                    if (shapes.Count > 0) GoGroup(shapes);
                    Say($"{g.Id} 선택 · {g.Label} · 파손 {r.Breaks:N0}건" + (r.Fit != null ? $" · 적합도 R² {N(r.Fit.R2, "0.00")}" : "") + (r.Note.Length > 0 ? " · " + r.Note : ""), r.Grade == 3);
                };
            }));
    }

    // ═══════════════════════════════════════════════════════ ⑩ 종합 — 개량 우선순위
    private int _tView;
    private List<AreaZoneResult>? _tArea;
    private List<LinePipeResult>? _tLine;
    private List<LineZoneSummary>? _tLineSum;
    private List<ZoneRankResult>? _tRank;
    private List<TotalZone>? _tZones;
    private string _tAreaNote = "", _tLineNote = "", _tRankNote = "";

    /// <summary>⑩ 이 쓰는 구역 값(없으면 NaN) — 면적 우선순위 · 핸드북 순위가 함께 씀.</summary>
    private sealed record TotalZone(string Name, double NrwPerTap, double NrwM3d, double RevPct, double Cond, double PoorPct, double ProblemPct,
        double LeakRate, double WqViol, double WqComplaint, int Complaints);

    private void DiagStepTotal(StackPanel p)
    {
        JudgeProblemsOff();
        if (!JudgeEnsureSet(p)) return;
        TotalReady();
        _jYears.Text = JudgeYears().ToString(CultureInfo.InvariantCulture);
        p.Children.Add(Row(
            B("면적 개량 우선순위", "구역마다 여섯 항목(급수전당 무수수량 · 관 상태 점수 · 불량관종 비율 · 누수 빈도 · 수질 위반율 · 수질민원)을 등급 × 가중치로 더해 먼저 할 구역부터(설명서 130 ~ 132쪽) — 자료 없는 항목은 Ⅰ 로 봄",
                () => { JudgeTakeYears(); TotalArea(); _tView = 0; Go(_step); }, _tView == 0),
            B("선적 개량 우선순위", "관마다 시설(직접평가가 있으면 그것 — 실측 우선 · 없으면 점수 · 물리적 모델) · 수리(저수압 · 과유속) · 수질(구역 수질안전성) 등급으로 개량 방안(계속사용 ~ 교체)을 고름 — 가장 무거운 방안(설명서 133 ~ 135쪽)",
                () => { JudgeTakeYears(); TotalLine(); _tView = 1; Go(_step); }, _tView == 1),
            B("정비 순위(핸드북)", "핸드북 표 6.14 의 일곱 항목(출수불량 · 적수 민원 → 불량관종 → 누수다발 → 문제관 → 누수량 → 유수율 저조 → 미확인관)에 걸린 구역부터",
                () => { JudgeTakeYears(); TotalRank(); _tView = 2; Go(_step); }, _tView == 2)));
        p.Children.Add(Row(PipeUi.Lab("자료 기간(년)"), _jYears));
        p.Children.Add(_dsum);
        switch (_tView)
        {
            case 1: TotalShowLine(); break;
            case 2: TotalShowRank(); break;
            default: TotalShowArea(); break;
        }
    }

    /// <summary>⑩ 에 들어갈 것 가운데 빠진 것 — 상태 칸에 한 줄(다 있으면 내림).</summary>
    private void TotalReady()
    {
        var miss = new List<string>();
        if (_dleak == null && !_p.Diag.Zones.Values.Any(z => z.InflowMonth > 0)) miss.Add("유입유량");
        if (!JudgeHydReady()) miss.Add("해석 결과");
        if (_jWq == null && (_p.Diag.WqText ?? "").Trim().Length == 0) miss.Add("수질 값");
        if (!_p.Facilities.Any(f => f.Kind == DiagKind.Leak)) miss.Add("사고이력");
        if (!_p.Facilities.Any(f => f.Kind is DiagKind.Cp or DiagKind.Cq)) miss.Add("민원");
        Problem("d10", miss.Count > 0 ? "미입력: " + string.Join(" · ", miss) : null);
    }

    /// <summary>구역마다 ⑦ ⑨ 의 값을 모은다 — 안 한 것은 할 수 있는 만큼 저절로(수량 · 수질 읽기 · 시설 점수).</summary>
    private List<TotalZone> TotalZones()
    {
        var qty = JudgeQtyNow();
        if (qty != null) _jQty = qty;
        JudgeEnsureWq();
        if (_jSegScores == null) JudgeAssetScore();
        double years = JudgeYears();
        bool leaks = _p.Facilities.Any(f => f.Kind == DiagKind.Leak), cq = _p.Facilities.Any(f => f.Kind == DiagKind.Cq);
        // 관 상태 점수(구간 점수의 연장 가중 평균) · 문제관(Ⅲ 구간) 연장 — 구역마다
        var cond = new Dictionary<string, (double Sum, double Len)>();
        var prob = new Dictionary<string, (double Bad, double All)>();
        if (_jSegs != null && _jSegScores != null)
        {
            var segZone = _jSegs.ToDictionary(s => s.Id, s => s.Zone);
            foreach (var s in _jSegScores)
            {
                string z = segZone.GetValueOrDefault(s.SegmentId, "");
                var (pb, pa) = prob.GetValueOrDefault(z);
                prob[z] = (pb + (s.Grade == 3 ? s.LengthM : 0), pa + s.LengthM);
                if (s.Score is double sc && s.LengthM > 0) { var (cs, cl) = cond.GetValueOrDefault(z); cond[z] = (cs + sc * s.LengthM, cl + s.LengthM); }
            }
        }
        // 불량관종 연장 — 관재질이 있는 관만 분모
        var poor = new Dictionary<string, (double Poor, double All)>();
        var dIdx = JudgeDsetIndex();
        foreach (int i in JudgeMainPipes())
        {
            var q = _raw.Pipes[i];
            string mat = MatOf(q);
            if (mat.Length == 0) continue;
            string z = JudgeZoneOfRaw(i, dIdx);
            if (z.Length == 0) continue;
            var (pp, pa) = poor.GetValueOrDefault(z);
            poor[z] = (pp + (TotalPoorMat(mat) ? q.Length : 0), pa + q.Length);
        }
        var wq = JudgeWqByZone();
        var res = new List<TotalZone>();
        foreach (var s in _dstats!)
        {
            var qz = qty?.FirstOrDefault(x => x.Zone == s.Name);
            res.Add(new TotalZone(s.Name,
                qz?.NrwPerTapM3d ?? double.NaN, qz?.NonRevenueM3d ?? double.NaN, qz?.RevenuePct ?? double.NaN,
                cond.TryGetValue(s.Name, out var c) && c.Len > 0 ? c.Sum / c.Len : double.NaN,
                poor.TryGetValue(s.Name, out var po) && po.All > 0 ? 100 * po.Poor / po.All : double.NaN,
                cond.ContainsKey(s.Name) && prob.TryGetValue(s.Name, out var pr) && pr.All > 0 ? 100 * pr.Bad / pr.All : double.NaN,
                leaks && s.MainM > 0 ? s.Leaks / (s.MainM / 1000) / years : double.NaN,
                wq.TryGetValue(s.Name, out var w) && w.Count > 0 ? 100.0 * w.Viol / w.Count : double.NaN,
                cq && s.Meters > 0 ? s.QualityComplaints / (s.Meters / 1000.0) / years : double.NaN,
                s.PressureComplaints + s.QualityComplaints));
        }
        _tZones = res;
        return res;
    }

    /// <summary>
    /// 불량관종 — 회주철관(CIP · 주철관) · 아연도강관(GSP) · 석면시멘트관. 근거: 유수율 핸드북의 «불량관(아연도강관 · 주철관 등)» 꼴의 흔한 묶음 —
    /// 어느 관재질을 넣을지는 내 판단(덕타일 DIP · DCIP 는 넣지 않음).
    /// </summary>
    private static bool TotalPoorMat(string mat)
    {
        string s = AssetMaterials.Normalize(mat);
        return s is "CIP" or "주철관" or "회주철관" or "GSP" or "아연도강관" or "ACP" || s.Contains("석면") || s.Contains("회주철") || s.Contains("아연도");
    }

    /// <summary>전체 유수율(%) — 가중치 벌 고르기. 모르면 NaN.</summary>
    private double TotalRevenuePct()
    {
        if (_dleak != null && _dleak.InflowM3PerDay > 0) return 100 * _dleak.UseM3PerDay / _dleak.InflowM3PerDay;
        double a = 0, b = 0;
        foreach (var s in _dstats ?? new List<DiagZoneStats>())
            if (_p.Diag.Zones.TryGetValue(s.Name, out var z) && z.InflowMonth > 0) { a += z.InflowMonth; b += z.UseMonth > 0 ? z.UseMonth : ZoneUseMonth(s.Index); }
        return a > 0 ? 100 * b / a : double.NaN;
    }

    private void TotalArea()
    {
        if (!JudgeEnsureSet(null)) return;
        var zs = TotalZones();
        var inputs = new List<AreaZoneInput>();
        foreach (var z in zs)
        {
            var v = new Dictionary<AreaItem, double>();
            foreach (var (item, x) in new[] { (AreaItem.NonRevenue, z.NrwPerTap), (AreaItem.PipeCondition, z.Cond), (AreaItem.PoorPipe, z.PoorPct), (AreaItem.LeakFrequency, z.LeakRate), (AreaItem.WqViolation, z.WqViol), (AreaItem.WqComplaint, z.WqComplaint) })
                if (double.IsFinite(x)) v[item] = x;
            inputs.Add(new AreaZoneInput(z.Name, v));
        }
        var o = new AreaPriorityOptions();
        double rev = TotalRevenuePct();
        if (double.IsFinite(rev)) o.WeightSet = RenewPriority.WeightSetFor(rev);
        _tArea = RenewPriority.Area(inputs, o);
        var miss = new List<string>();
        if (zs.All(z => !double.IsFinite(z.NrwPerTap))) miss.Add(_jQty == null ? "무수수량(유입유량 미입력)" : "무수수량(급수전 미입력)");
        if (zs.All(z => !double.IsFinite(z.Cond))) miss.Add("관상태(점수 미산정)");
        if (zs.All(z => !double.IsFinite(z.PoorPct))) miss.Add("불량관종(관재질 미입력)");
        if (zs.All(z => !double.IsFinite(z.LeakRate))) miss.Add("누수사고빈도(사고이력 미입력)");
        if (zs.All(z => !double.IsFinite(z.WqViol))) miss.Add(_jWq == null ? "수질기준위반율(수질 값 미입력)" : "수질기준위반율(지점 위치 미확인)");
        if (zs.All(z => !double.IsFinite(z.WqComplaint))) miss.Add("수질민원빈도(수질민원 미입력)");
        _tAreaNote = $"가중치: 유수율 85 % {(o.WeightSet == AreaWeightSet.Below85 ? "미만" : "이상")} 기준" + (double.IsFinite(rev) ? $"(전체 유수율 {N(rev, "0.0")} %)" : "(유수율 산정 불가)")
            + (miss.Count > 0 ? "\n자료 미입력(제외 · 남은 항목 가중치로 환산): " + string.Join(" · ", miss) : "");
        Say("면적 개량 우선순위 산정 완료 · " + RenewPriority.Opinion(_tArea), miss.Count > 0);
    }

    private void TotalShowArea()
    {
        if (_tArea == null) { _dsum.Text = ""; ClearList("면적 개량 우선순위"); return; }
        var rs = _tArea;
        _dsum.Text = RenewPriority.Opinion(rs) + "\n" + _tAreaNote;
        string G(AreaZoneResult r, AreaItem i) => r.Missing.Contains(i) ? "미입력" : r.Grades.TryGetValue(i, out int g) ? RenewPriority.Roman(g) : "-";
        ListRows($"면적 개량 우선순위 — 구역 {rs.Count:N0}개",
            new[] { "순위", "구역", "평가", "무수", "관상태", "불량관", "누수", "수질위반", "수질민원" }, new[] { 40.0, 100, 54, 44, 50, 50, 44, 60, 60 },
            rs.Select(r => (new[] { r.Rank.ToString(CultureInfo.InvariantCulture), r.Zone, N(r.Result, "0.000"), G(r, AreaItem.NonRevenue), G(r, AreaItem.PipeCondition), G(r, AreaItem.PoorPipe),
                G(r, AreaItem.LeakFrequency), G(r, AreaItem.WqViolation), G(r, AreaItem.WqComplaint) }, JudgeZoneAt(r.Zone), r.Result >= 0.6 - 1e-9)),
            rs.Count, span: 200, click: DiagClick(k => k >= 0 && k < rs.Count ? () => JudgeGoZone(rs[k].Zone) : null));
    }

    private void TotalLine()
    {
        if (!JudgeEnsureSet(null)) return;
        var hyd = JudgeHydNow();
        JudgeEnsureWq();
        if (_jSegScores == null) JudgeAssetScore();
        // 시설 R(1 ~ 5) — 구간 점수 등급(Ⅰ 계속 사용 · Ⅱ 갱생 검토 · Ⅲ 갱생/교체 검토 → R 1 · 3 · 4) · 물리적 모델 등급(Ⅰ · Ⅱ 보강 · Ⅲ 교체 → R 1 · 3 · 5) 가운데 무거운 것.
        //   간접평가 3등급을 직접평가 5등급에 얹는 짝은 2021 표 2-60 의 흔한 짝 안에서 할 일 글에 맞춘 내 판단.
        var segGrade = new Dictionary<string, int>();
        if (_jSegs != null && _jSegScores != null)
        {
            var gs = _jSegScores.ToDictionary(s => s.SegmentId, s => s.Grade);
            foreach (var s in _jSegs) if (gs.TryGetValue(s.Id, out int g) && g > 0) foreach (string n in s.PipeNames) segGrade[n] = g;
        }
        var physGrade = new Dictionary<string, int>();
        foreach (var r in _jPhys ?? new List<AssetPhysicalResult>()) if (r.Grade > 0) physGrade[r.PipeName] = r.Grade;
        // 직접평가(현장 조사 = 실측 · HydroStudio.Diag3.cs) — 그 관에 결과가 있으면 시설 R = 직접평가 등급(Ⅰ ~ Ⅴ = R 1 ~ 5)으로 간접(점수 · 물리적 모델)보다 앞섬.
        //   한 관에 조사 줄이 여럿이면 가장 나쁜 등급. 간접이 더 무거웠으면 «까닭»에 함께 적음(내 판단 — 실측이 추정보다 앞섬).
        var direct = new Dictionary<string, int>();
        foreach (var (row, dr) in DirResults() ?? new List<(DirRow Row, AssetDirectResult R)>())
            if (dr.Grade > 0 && row.Raw >= 0) { string id = RawId(row.Raw); direct[id] = Math.Max(direct.GetValueOrDefault(id), dr.Grade); }
        var indirectOf = new Dictionary<string, int?>();
        // 수리 H — 관의 유속 등급 · 양 끝 절점의 수압 등급
        var nodeG = new Dictionary<string, HydPressureGrade>();
        var pipeG = new Dictionary<int, HydVelocityGrade>();
        if (hyd != null)
        {
            foreach (var n in hyd.Nodes) nodeG[n.Name] = n.Grade;
            foreach (var r in hyd.Pipes) if (_jPipeRaw.TryGetValue(r.Name, out int ri)) pipeG[ri] = r.Grade;
        }
        var netOf = hyd != null ? JudgeNetOfRaw() : new Dictionary<int, HydroPipe>();
        // 수질 W — 그 구역 수질 지점의 가장 나쁜 수질안전성 등급(1 ~ 4)
        var wqGrade = new Dictionary<string, int>();
        foreach (var s in _jWqSafety ?? new List<WqSafety>())
        {
            if (s.Grade <= 0) continue;
            string z = JudgeWqZone(s.Point);
            if (z.Length > 0) wqGrade[z] = Math.Max(wqGrade.GetValueOrDefault(z), s.Grade);
        }
        var dIdx = JudgeDsetIndex();
        var inputs = new List<LinePipeInput>();
        foreach (int i in JudgeMainPipes())
        {
            var q = _raw.Pipes[i];
            string name = RawId(i);
            int? rg = null;
            if (segGrade.TryGetValue(name, out int sg)) rg = sg switch { 1 => 1, 2 => 3, _ => 4 };
            if (physGrade.TryGetValue(name, out int pg)) rg = Math.Max(rg ?? 0, pg switch { 1 => 1, 2 => 3, _ => 5 });
            if (direct.TryGetValue(name, out int dg)) { indirectOf[name] = rg; rg = dg; }
            HydVelocityGrade? vg = pipeG.TryGetValue(i, out var v0) ? v0 : null;
            HydPressureGrade? pgr = netOf.TryGetValue(i, out var hp) ? TotalWorstPressure(nodeG, hp.From, hp.To) : null;
            string zone = JudgeZoneOfRaw(i, dIdx);
            int? wg = wqGrade.TryGetValue(zone, out int w) ? w : null;
            inputs.Add(new LinePipeInput(name, zone, AssetMaterials.Normalize(MatOf(q)), q.DiaMm, q.Length, rg, RenewPriority.HydraulicGrade(pgr, vg), wg));
        }
        // 직접평가를 쓴 관은 «까닭»에 표시 — 엔진의 «시설 R(…)» 을 «직접평가 R(…)» 로 · 간접 등급이 달랐으면 함께
        _tLine = RenewPriority.Line(inputs).Select(r =>
        {
            if (!indirectOf.TryGetValue(r.Input.Id, out int? ig) || r.Input.FacilityGrade is not int dg2) return r;
            string why = r.Reason.Contains("시설 R(", StringComparison.Ordinal) ? r.Reason.Replace("시설 R(", "직접평가 R(", StringComparison.Ordinal) : r.Reason + $" · 직접평가 R({RenewPriority.Roman(dg2)})";
            if (ig is int g0 && g0 != dg2) why += $" · 간접 R({RenewPriority.Roman(g0)})";
            return r with { Reason = why };
        }).ToList();
        _tLineSum = RenewPriority.LineSummary(_tLine);
        int ev = _tLine.Count(r => r.Final != null);
        int dirN = indirectOf.Count;
        _tLineNote = $"관로 {_tLine.Count:N0}개 · 방안 산정 {ev:N0} · 미실시 {_tLine.Count - ev:N0}"
            + $" · 자료: 시설 {(segGrade.Count + physGrade.Count + dirN > 0 ? "반영" : "미반영")}" + (dirN > 0 ? $"(직접평가 관로 {dirN:N0}개)" : "")
            + $" · 수리 {(hyd != null ? "반영" : "미반영")} · 수질 {(wqGrade.Count > 0 ? "반영" : _jWq == null ? "미반영" : "미반영(지점 위치 미확인)")}";
        Say($"선적 개량 우선순위 산정 완료 · 교체 {_tLine.Count(r => r.Final is RenewAction.ReplaceSame or RenewAction.ReplaceUpsize or RenewAction.ReplaceUpsizeParallel):N0}개 · 미실시 {_tLine.Count - ev:N0}개", ev == 0);
    }

    /// <summary>관 양 끝 절점의 수압 등급 가운데 나쁜 것(저수압 먼저) — 둘 다 모르면 null.</summary>
    private static HydPressureGrade? TotalWorstPressure(Dictionary<string, HydPressureGrade> g, string a, string b)
    {
        bool ha = g.TryGetValue(a, out var ga), hb = g.TryGetValue(b, out var gb);
        if (!ha && !hb) return null;
        if ((ha && ga == HydPressureGrade.Low) || (hb && gb == HydPressureGrade.Low)) return HydPressureGrade.Low;
        if ((ha && ga == HydPressureGrade.High) || (hb && gb == HydPressureGrade.High)) return HydPressureGrade.High;
        return HydPressureGrade.Ok;
    }

    private void TotalShowLine()
    {
        if (_tLine == null || _tLineSum == null) { _dsum.Text = ""; ClearList("선적 개량 우선순위"); return; }
        var sb = new StringBuilder(_tLineNote);
        foreach (var z in _tLineSum.OrderByDescending(q => double.IsFinite(q.ReplacePct) ? q.ReplacePct : -1).Take(6))
        {
            var acts = z.LengthByAction.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Key).Select(kv => $"{RenewPriority.Name(kv.Key)} {N(kv.Value / 1000, "0.00")}");
            sb.Append($"\n{(z.Zone.Length > 0 ? z.Zone : "(구역 외)")} — {N(z.TotalLengthM / 1000, "0.00")} km · 교체 {Nf(z.ReplacePct, "0.0")} % · " + string.Join(" · ", acts) + (z.NotEvaluatedM > 0 ? $" · 미실시 {N(z.NotEvaluatedM / 1000, "0.00")}" : "") + " km");
        }
        if (_tLineSum.Count > 6) sb.Append($"\n… 외 구역 {_tLineSum.Count - 6:N0}개");
        _dsum.Text = sb.ToString();
        if (_tLine.Any(r => r.Final is RenewAction.ReplaceSame or RenewAction.ReplaceUpsize or RenewAction.ReplaceUpsizeParallel)) _dsum.Foreground = PipeUi.Warn;
        var rows = _tLine.OrderBy(r => r.Final is RenewAction a ? -(int)a : 99).ThenByDescending(r => r.Input.LengthM).ToList();
        static string R(int? g) => g is int x ? RenewPriority.Roman(x) : "-";
        ListRows($"선적 개량 우선순위 — 관로 {rows.Count:N0}개",
            new[] { "관로", "구역", "관종", "구경", "연장 m", "시설", "수리", "수질", "개량 방안", "사유" }, new[] { 54.0, 90, 60, 46, 60, 40, 40, 40, 120, 150 },
            rows.Select(r =>
            {
                int ri = RawIndexOf(r.Input.Id);
                return (new[] { (ri + 1).ToString(CultureInfo.InvariantCulture), r.Input.Zone, r.Input.Material.Length > 0 ? r.Input.Material : "-", N(r.Input.DiaMm, "0"), N(r.Input.LengthM, "N1"),
                    R(r.Input.FacilityGrade), R(r.Input.HydraulicGrade), R(r.Input.QualityGrade), r.Final is RenewAction fa ? RenewPriority.Name(fa) : "미실시", r.Reason },
                    ri >= 0 && ri < _raw.Pipes.Count ? MidOf(ri) : new P2(0, 0), r.Final is RenewAction.ReplaceSame or RenewAction.ReplaceUpsize or RenewAction.ReplaceUpsizeParallel);
            }),
            rows.Count, span: 60, pipe: DiagPipe(k =>
            {
                int ri = k >= 0 && k < rows.Count ? RawIndexOf(rows[k].Input.Id) : -1;
                return ri >= 0 && ri < _raw.Pipes.Count ? _raw.Pipes[ri].Pts.ToList() : null;
            }));
    }

    private void TotalRank()
    {
        if (!JudgeEnsureSet(null)) return;
        var zs = TotalZones();
        _tRank = RenewPriority.HandbookRank(zs.Select(z => new ZoneRankInput(z.Name, z.Complaints, z.PoorPct, z.LeakRate, z.ProblemPct, z.NrwM3d, z.RevPct, 0)));
        var miss = new List<string>();
        if (!_p.Facilities.Any(f => f.Kind is DiagKind.Cp or DiagKind.Cq)) miss.Add("출수불량 · 적수(민원 미입력)");
        if (zs.All(z => !double.IsFinite(z.PoorPct))) miss.Add("불량관종(관재질 미입력)");
        if (zs.All(z => !double.IsFinite(z.LeakRate))) miss.Add("누수다발(사고이력 미입력)");
        if (zs.All(z => !double.IsFinite(z.ProblemPct))) miss.Add("문제관(점수 미산정)");
        if (zs.All(z => !double.IsFinite(z.NrwM3d))) miss.Add("누수량 · 유수율(유입유량 미입력)");
        miss.Add("미확인관 연결(자료 미입력)");
        _tRankNote = "자료 미입력: " + string.Join(" · ", miss);
        Say("정비 순위 산정 완료 · " + string.Join(" ⇒ ", _tRank.Take(8).Select(r => r.Zone)) + (_tRank.Count > 8 ? " …" : ""));
    }

    private void TotalShowRank()
    {
        if (_tRank == null) { _dsum.Text = ""; ClearList("정비 순위(핸드북)"); return; }
        var rs = _tRank;
        var zv = new Dictionary<string, TotalZone>();
        foreach (var z in _tZones ?? new List<TotalZone>()) zv.TryAdd(z.Name, z);
        _dsum.Text = "정비 순위 : " + string.Join(" ⇒ ", rs.Select(r => r.Zone)) + "\n" + _tRankNote;
        ListRows($"정비 순위(핸드북 표 6.14) — 구역 {rs.Count:N0}개",
            new[] { "순위", "구역", "해당 항목", "민원", "불량관 %", "누수", "문제관 %", "유수율 %" }, new[] { 40.0, 96, 220, 40, 60, 50, 60, 60 },
            rs.Select(r =>
            {
                zv.TryGetValue(r.Zone, out var z);
                return (new[] { r.Rank.ToString(CultureInfo.InvariantCulture), r.Zone, r.Reasons.Count > 0 ? string.Join(" · ", r.Reasons) : "해당 없음", z != null ? z.Complaints.ToString("N0") : "-",
                    Nf(z?.PoorPct ?? double.NaN, "0.0"), Nf(z?.LeakRate ?? double.NaN, "0.00"), Nf(z?.ProblemPct ?? double.NaN, "0.0"), Nf(z?.RevPct ?? double.NaN, "0.0") },
                    JudgeZoneAt(r.Zone), r.Flags.Take(3).Any(f => f));
            }),
            rs.Count, span: 200, click: DiagClick(k => k >= 0 && k < rs.Count ? () => JudgeGoZone(rs[k].Zone) : null));
    }
}
