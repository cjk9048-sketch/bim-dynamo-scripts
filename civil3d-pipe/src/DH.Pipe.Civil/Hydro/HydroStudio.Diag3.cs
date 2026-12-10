using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

// 관망해석 작성기의 한 부분: ⑨ 진단의 덧붙임 — [수압관리] 갈래(K-PRESSURE) · [수압] 갈래의 [조도 보정] · [시설] 갈래의 [직접평가]
// ★[JACK 1208 «추천안으로 먼저 초안 → 보고 하나하나 수정» · «1원칙 = 직관적이고 쉽게»]
//   넣는 값은 모두 «붙여 넣기» 한 번(엑셀에서 복사) — 붙인 글은 _p.Diag.Extra 에 둔다(도면에 저장 — 다시 열어도 남음).
//   화면을 그릴 때마다 저장된 글에서 다시 셈(값이 적어 빠름 · 묵은 결과가 남지 않게). 조도 보정만 해석을 여러 번 돌려 결과를 지닌다.
//   계산은 DH.Pipe.Core 의 Diag 엔진(KPressure · HydDiag.Calibrate · AssetDirect).
internal sealed partial class HydroStudio
{
    // ═══════════════════════════════════════════════════════ 공통: 붙여 넣은 표 읽기
    private static string ClipText() => System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "";

    /// <summary>한 줄 → 칸들 — 탭이 있으면 탭으로(엑셀 · 빈칸도 자리 지킴) · 없으면 쉼표나 빈칸으로(메모장 글).</summary>
    private static List<string> PasteCells(string line) =>
        line.Contains('\t') ? line.Split('\t').Select(c => c.Trim()).ToList()
        : Regex.Split(line.Trim(), @"\s*,\s*|\s+").Where(c => c.Length > 0).ToList();

    /// <summary>칸 → 수 — 숫자만 또는 숫자 뒤 단위(m · mm · % · ㎥/h). 못 읽으면 null.</summary>
    private static double? PasteNum(string s)
    {
        string t = (s ?? "").Trim().Replace(",", "");
        if (t.Length == 0) return null;
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) return v;
        var m = Regex.Match(t, @"^([-+]?(?:\d+\.?\d*|\.\d+))\s*(?:m|mm|%|㎥/h|㎥/hr|kgf/㎠)?$", RegexOptions.IgnoreCase);
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : null;
    }

    /// <summary>시간 칸(0:00 · 0:00:00 · 7시 · 00-01 · 0~1) → 시(맨 앞 숫자). 시간 꼴이 아니면 null.</summary>
    private static int? PasteHour(string s)
    {
        var m = Regex.Match((s ?? "").Trim(), @"^(\d{1,2})\s*(?::\d{2}(?::\d{2})?|시|[hH]|[-~]\s*\d{1,2})$");
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int h) ? h : null;
    }

    // ═══════════════════════════════════════════════════════ [수압관리] 갈래 — K-PRESSURE(설명서 77 ~ 88쪽)
    private const string ExKpText = "KpText", ExKpZone = "수압관리 구역", ExKpTaps = "수압관리 급수전", ExKpDom = "수압관리 가정", ExKpNon = "수압관리 비가정",
        ExKpN1 = "수압관리 N1", ExKpMin = "수압관리 최소수압(m)", ExKpTarget = "수압관리 목표수압(m)",
        ExKpVar = "수압관리 변동비(원/㎥)", ExKpTariff = "수압관리 물값(원/㎥)", ExKpFixed = "수압관리 고정비(천원) ", ExKpDzA = "수압관리 표고차 평균지점(m)", ExKpDzC = "수압관리 표고차 임계지점(m)";
    private const string KpPasteTip = "엑셀에서 시간별 표를 복사해 붙여 넣음 — 24줄(0 ~ 23시) × 네 열\n"
        + "차례: 유입점 수압(m) · 평균수압지점 수압(m) · 임계지점 수압(m) · 유입유량(㎥/h)\n"
        + "맨 앞에 시간 열(0 · 0:00 · 00-01)이 있어도 됨 · 제목 줄은 건너뜀";
    private static readonly string[] KpModeName = { "현재 상태", "고정유출", "시간제어", "유량비례" };
    /// <summary>시간제어의 야간 = 0 ~ 6시(설명서 84쪽 예시 «00 ~ 07시 20 m · 07시부터 30 m»).</summary>
    private const int KpNightEnd = 7;

    private sealed record KpRowIn(string Hour, int HourNo, KpHourInput In);

    private int _kpView;
    private readonly TextBox _kTaps = Box("0", "급수전 수 — 야간 급수시설 누수(급수전 × 0.5 L/h)에 씀 · 처음 값 = 그 구역의 급수전(계량기) 수"),
        _kDom = Box("0", "가정 수용가 수 — 야간 가정 사용(× 1.7 L/h) · 옥내 누수(× 0.5 L/h)에 씀 · 처음 값 = 급수전 수"),
        _kNon = Box("0", "비가정 수용가 수 — 야간 비가정 사용(× 8 L/h)에 씀"),
        _kN1 = Box("1.0", "N1(수압누수지수) — 수압이 누수에 미치는 지수 · 수압단계시험을 못 했으면 1.0"),
        _kMin = Box("15", "임계지점 최소 허용 수압(m) — 고정유출 · 시간제어는 이 값을 지키는 가장 낮은 유출 수압을 저절로 찾음"),
        _kTarget = Box("15", "유량비례의 임계지점 목표 수압(m) — 시간마다 임계지점이 이 값이 되게 유출 수압을 맞춤"),
        _kDzA = Box("0", "표고 차(m) = 유입점 표고 − 평균수압지점 표고 — 손실수두 · 평균지점 수압에 씀(모르면 0)"),
        _kDzC = Box("0", "표고 차(m) = 유입점 표고 − 임계지점 표고 — 손실수두 · 임계지점 수압에 씀(모르면 0)"),
        _kVar = Box("400", "변동비(원/㎥) — 누수를 줄인 물 1 ㎥ 의 값(정수 구입 · 동력 · 약품 …) · 편익(구입 절감)에 씀 · 처음 값 = 설명서 86쪽 예시"),
        _kTariff = Box("656", "물값(평균 수도요금 · 원/㎥) — 감압으로 줄어든 사용량의 요금 감소에 씀 · 처음 값 = 설명서 86쪽 예시"),
        _kFixed = Box("0", "고른 방식의 고정비(천원) — 감압밸브 · 제어설비 · 설치비 합 · 회수기간 = 고정비 ÷ 편익 · 방식마다 따로 저장\n처음 값 = 설명서 86쪽 예시(고정유출 11,000 · 시간제어 5,020 · 유량비례 5,020)");

    /// <summary>수압관리 구역 — 목록에서 고른 구역(⑥ · 수량 목록의 줄) · 없으면 첫 구역.</summary>
    private DiagZoneStats? KpZone() => _dstats?.FirstOrDefault(s => s.Index == _dzonePick) ?? _dstats?.FirstOrDefault();

    /// <summary>방식 단추 번호(1 고정유출 · 2 시간제어 · 3 유량비례) → 엔진의 방식.</summary>
    private static KpMode KpModeOf(int view) => view switch { 1 => KpMode.FixedOutlet, 2 => KpMode.TimeControl, 3 => KpMode.FlowProportional, _ => KpMode.Current };

    /// <summary>비용 — 칸의 값(처음 값 = 엔진 KpCost). 고정비는 고른 방식의 칸 하나를 그 방식의 감압밸브 칸에 넣고 나머지 칸은 0(합이 칸의 값이 되게).</summary>
    private KpCost KpCostNow(int view)
    {
        var c = new KpCost();
        c.VariableCostWonPerM3 = Math.Max(0, Num(_kVar, c.VariableCostWonPerM3));
        c.AvgTariffWonPerM3 = Math.Max(0, Num(_kTariff, c.AvgTariffWonPerM3));
        if (view is >= 1 and <= 3)
        {
            int i = view - 1;
            double fx = Math.Max(0, Num(_kFixed, c.FixedCostKwon(KpModeOf(view))));
            c.PrvKwon[i] = fx; c.TimeEquipKwon[i] = 0; c.FlowEquipKwon[i] = 0; c.InstallKwon[i] = 0;
        }
        return c;
    }

    private void KpTake(string zone)
    {
        var c0 = new KpCost();
        JudgeExtra[ExKpVar] = N(Math.Max(0, Num(_kVar, c0.VariableCostWonPerM3)), "0.##");
        JudgeExtra[ExKpTariff] = N(Math.Max(0, Num(_kTariff, c0.AvgTariffWonPerM3)), "0.##");
        if (_kpView is >= 1 and <= 3) JudgeExtra[ExKpFixed + KpModeName[_kpView]] = N(Math.Max(0, Num(_kFixed, c0.FixedCostKwon(KpModeOf(_kpView)))), "0.##");      // 지금 보이는 방식의 고정비
        JudgeExtra[ExKpDzA] = N(Num(_kDzA, 0), "0.###");
        JudgeExtra[ExKpDzC] = N(Num(_kDzC, 0), "0.###");
        JudgeExtra[ExKpZone] = zone;
        JudgeExtra[ExKpTaps] = N(Math.Max(0, Math.Round(Num(_kTaps, 0))), "0");
        JudgeExtra[ExKpDom] = N(Math.Max(0, Math.Round(Num(_kDom, 0))), "0");
        JudgeExtra[ExKpNon] = N(Math.Max(0, Math.Round(Num(_kNon, 0))), "0");
        JudgeExtra[ExKpN1] = N(Math.Clamp(Num(_kN1, 1), 0.1, 3), "0.###");
        JudgeExtra[ExKpMin] = N(Math.Max(0, Num(_kMin, 15)), "0.##");
        JudgeExtra[ExKpTarget] = N(Math.Max(0, Num(_kTarget, 15)), "0.##");
    }

    /// <summary>붙여 넣은 시간별 표 → 줄들(시간 차례). 못 읽으면 null · why 에 까닭.</summary>
    private static List<KpRowIn>? KpParse(string text, out string why)
    {
        why = "";
        var list = new List<KpRowIn>();
        int skipped = 0;
        bool hourCol = false;
        foreach (string line in (text ?? "").Replace("\r", "").Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            var cells = PasteCells(line).Where(c => c.Length > 0).ToList();
            int? hour = cells.Count > 0 ? PasteHour(cells[0]) : null;
            string label = hour != null ? cells[0] : "";
            if (hour != null) cells.RemoveAt(0);
            var nums = new List<double>();
            foreach (string c in cells) { if (PasteNum(c) is double v) nums.Add(v); else break; }      // 앞에서부터 이어진 수만(뒤의 비고는 버림)
            // 수가 다섯 이상이고 첫 수가 0 ~ 24 의 정수면 그것이 시간 열
            if (hour == null && nums.Count >= 5 && nums[0] >= 0 && nums[0] <= 24 && Math.Abs(nums[0] - Math.Round(nums[0])) < 1e-9)
            {
                hour = (int)Math.Round(nums[0]); label = hour.Value.ToString(CultureInfo.InvariantCulture); nums.RemoveAt(0);
            }
            if (nums.Count < 4) { skipped++; continue; }
            if (hour != null) hourCol = true;
            int no = hour ?? list.Count;
            list.Add(new KpRowIn(label.Length > 0 ? label : no.ToString(CultureInfo.InvariantCulture), no, new KpHourInput(nums[0], nums[1], nums[2], nums[3])));
        }
        if (list.Count < 2) { why = "유효 줄(값 4개) 2줄 미만" + (skipped > 0 ? $"(제외 {skipped}줄)" : ""); return null; }
        if (list.All(r => !(r.In.InflowM3h > 0))) { why = "유입유량(넷째 열) 전부 0"; return null; }
        return hourCol ? list.OrderBy(r => r.HourNo).ToList() : list;
    }

    private void KpPaste()
    {
        string text = ClipText();
        if (text.Trim().Length == 0) { Say("붙여 넣기 불가 — 사유: 복사한 시간별 표 없음", true); return; }
        var rows = KpParse(text, out string why);
        if (rows == null) { Say("시간별 값 판독 불가 — 사유: " + why, true); return; }
        JudgeExtra[ExKpText] = text;
        _kpView = 0;
        Say($"시간별 값 입력 완료 · {rows.Count}줄" + (rows.Count != 24 ? " · 24줄 아님(줄 수 기준 일 환산)" : ""), rows.Count != 24);
    }

    private void JudgeKp(StackPanel p)
    {
        var zone = KpZone();
        string zname = zone?.Name ?? "전체";
        int taps0 = zone?.Meters ?? 0;
        bool same = JudgeEx(ExKpZone, "") == zname;      // 다른 구역을 고르면 급수전 · 수용가 수는 그 구역의 값부터
        _kTaps.Text = N(same ? JudgeExNum(ExKpTaps, taps0) : taps0, "0");
        _kDom.Text = N(same ? JudgeExNum(ExKpDom, taps0) : taps0, "0");
        _kNon.Text = N(same ? JudgeExNum(ExKpNon, 0) : 0, "0");
        _kN1.Text = N(JudgeExNum(ExKpN1, 1.0), "0.0##");
        double min0 = JudgeExNum(ExKpMin, 15);
        _kMin.Text = N(min0, "0.##");
        _kTarget.Text = N(JudgeExNum(ExKpTarget, min0), "0.##");
        _kDzA.Text = N(same ? JudgeExNum(ExKpDzA, 0) : 0, "0.###");      // 표고 차는 구역마다 다름 → 급수전처럼 다른 구역이면 0 부터
        _kDzC.Text = N(same ? JudgeExNum(ExKpDzC, 0) : 0, "0.###");
        var c0 = new KpCost();
        _kVar.Text = N(JudgeExNum(ExKpVar, c0.VariableCostWonPerM3), "0.##");
        _kTariff.Text = N(JudgeExNum(ExKpTariff, c0.AvgTariffWonPerM3), "0.##");
        if (_kpView is >= 1 and <= 3) _kFixed.Text = N(JudgeExNum(ExKpFixed + KpModeName[_kpView], c0.FixedCostKwon(KpModeOf(_kpView))), "0.##");
        var rows = KpParse(JudgeEx(ExKpText, ""), out string why);
        bool has = rows != null;
        void KpGo(int v) { KpTake(zname); _kpView = v; Go(_step); }
        p.Children.Add(Row(B("붙여 넣기", KpPasteTip, () => { KpTake(zname); KpPaste(); Go(_step); }, !has),
            B("현재 상태", "감압 없는 지금 — 야간최소유량으로 누수(수압종속)와 사용(수압독립)을 나눔 → 일누수량 · 무수율 · 시간별 표", () => KpGo(0), has && _kpView == 0),
            B("고정유출", "감압밸브를 하루 내내 같은 유출 수압으로 — 임계지점 최소 허용 수압을 지키는 가장 낮은 값을 저절로 찾음(0.5 m 올림)\n→ 누수 저감 · 편익 · 회수기간 · 밸브 구경", () => KpGo(1), has && _kpView == 1),
            B("시간제어", $"야간(0 ~ {KpNightEnd - 1}시) · 주간 두 값으로 — 때마다 최소 허용 수압을 지키는 가장 낮은 값(0.5 m 올림)\n→ 누수 저감 · 편익 · 회수기간 · 밸브 구경", () => KpGo(2), has && _kpView == 2),
            B("유량비례", "시간마다 임계지점이 목표 수압이 되게 유출 수압을 맞춤\n→ 누수 저감 · 편익 · 회수기간 · 밸브 구경", () => KpGo(3), has && _kpView == 3)));
        p.Children.Add(Row(PipeUi.Lab($"구역 «{zname}» · 급수전"), _kTaps, PipeUi.Lab("가정"), _kDom, PipeUi.Lab("비가정"), _kNon, PipeUi.Lab("N1"), _kN1,
            PipeUi.Lab("최소 허용 m"), _kMin, PipeUi.Lab("목표 임계 m"), _kTarget));
        var costRow = Row(PipeUi.Lab("표고 차 m · 유입 − 평균지점"), _kDzA, PipeUi.Lab("유입 − 임계지점"), _kDzC, PipeUi.Lab("변동비 원/㎥"), _kVar, PipeUi.Lab("물값 원/㎥"), _kTariff);
        if (_kpView is >= 1 and <= 3) { costRow.Children.Add(PipeUi.Lab($"고정비 천원({KpModeName[_kpView]})")); costRow.Children.Add(_kFixed); }
        p.Children.Add(costRow);
        p.Children.Add(_dsum);
        if (rows == null)
        {
            _dsum.Text = "";
            Problem("kp", why.Length > 0 && JudgeEx(ExKpText, "").Length > 0 ? "시간별 값 판독 불가 — 사유: " + why : "시간별 자료 미입력");
            Problem("kpWarn", null);
            ClearList("수압관리");
            return;
        }
        Problem("kp", null);
        // 표고: 유입점 = 0 으로 두고 평균지점 · 임계지점을 표고 차만큼 아래로(엔진은 유입 − 그 지점의 차만 씀)
        var site = new KpSite
        {
            Taps = (int)Math.Max(0, Math.Round(Num(_kTaps, 0))), DomesticCustomers = (int)Math.Max(0, Math.Round(Num(_kDom, 0))),
            NonDomesticCustomers = (int)Math.Max(0, Math.Round(Num(_kNon, 0))), N1 = Math.Clamp(Num(_kN1, 1), 0.1, 3), MinCpPressureM = Math.Max(0, Num(_kMin, 15)),
            InletElevM = 0, AzpElevM = -Num(_kDzA, 0), CpElevM = -Num(_kDzC, 0),
        };
        var cur = KPressure.Current(rows.Select(r => r.In).ToList(), site);
        if (_kpView == 0) KpShowCurrent(zname, rows, cur, site);
        else KpShowScenario(zname, rows, cur, site, _kpView, KpCostNow(_kpView));
    }

    private void KpShowCurrent(string zname, List<KpRowIn> rows, KpState cur, KpSite site)
    {
        var s = cur.Summary; var nt = cur.Night;
        int below = cur.Hours.Count(h => h.CpBelowMin);
        string mnfAt = cur.MnfHour >= 0 && cur.MnfHour < rows.Count ? rows[cur.MnfHour].Hour : "-";
        if (mnfAt.Length > 0 && mnfAt.All(char.IsDigit)) mnfAt += "시";
        var sb = new StringBuilder($"구역 «{zname}» · 시간 {rows.Count}줄 · 야간최소유량 {Nf(nt?.MnfM3h ?? double.NaN, "0.00")} ㎥/h({mnfAt}) · 야간누수량 {Nf(nt?.NightLeakM3h ?? double.NaN, "0.00")} ㎥/h");
        sb.Append($"\n일 유입량 {Nf(s.InflowM3d, "N1")} = 수압종속 {Nf(s.DependentM3d, "N1")} + 수압독립 {Nf(s.IndependentM3d, "N1")} ㎥/일 · 주야계수 {Nf(s.DayNightFactor, "0.00")}");
        sb.Append($"\n일누수량 {Nf(cur.DailyLeakM3d, "N1")} ㎥/일 · 무수율 {Nf(cur.NonRevenuePct, "0.0")} % · 평균지점 평균 {Nf(s.MeanAzpPressureM, "0.0")} m · 임계지점 최저 {Nf(s.MinCpPressureM, "0.0")} m"
            + (below > 0 ? $"(최소 허용 {N(site.MinCpPressureM, "0.#")} m 미달 {below}시간)" : ""));
        if (nt != null) sb.Append($"\n야간 사용량 ㎥/h — 가정 {N(nt.DomesticM3h, "0.00")} · 비가정 {N(nt.NonDomesticM3h, "0.00")} · 급수시설 누수 {N(nt.SupplyLeakM3h, "0.00")} · 옥내 누수 {N(nt.IndoorLeakM3h, "0.00")}");
        Problem("kpWarn", cur.Warnings.Count > 0 ? string.Join(" · ", cur.Warnings) : null);
        _dsum.Text = sb.ToString();
        if (below > 0 || cur.Warnings.Count > 0) _dsum.Foreground = PipeUi.Warn;
        ListRows($"현재 상태 — 시간 {rows.Count}줄",
            new[] { "시간", "유입 m", "평균지점 m", "임계지점 m", "유량 ㎥/h", "수압종속", "수압독립", "손실 m" }, new[] { 56.0, 60, 74, 74, 70, 64, 64, 56 },
            cur.Hours.Select((h, i) => (new[] { i < rows.Count ? rows[i].Hour : h.Hour.ToString(CultureInfo.InvariantCulture), N(h.InletPressureM, "0.00"), N(h.AzpPressureM, "0.00"), N(h.CpPressureM, "0.00"),
                N(h.FlowM3h, "0.00"), N(h.DependentM3h, "0.00"), N(h.IndependentM3h, "0.00"), N(h.HeadlossAzpM, "0.00") }, new P2(0, 0), h.CpBelowMin)),
            cur.Hours.Count, span: 0);
    }

    /// <summary>유출 수압을 운영하기 쉬운 값으로 — 0.5 m 단위로 올림(올려야 임계지점 최소 허용을 지킴).</summary>
    private static double KpUp(double m) => Math.Ceiling(m * 2 - 1e-9) / 2;

    private void KpShowScenario(string zname, List<KpRowIn> rows, KpState cur, KpSite site, int view, KpCost cost)
    {
        double min = site.MinCpPressureM;
        string name = KpModeName[Math.Clamp(view, 0, 3)];
        KpState sc; KpMode mode; string how;
        switch (view)
        {
            case 1:
            {
                mode = KpMode.FixedOutlet;
                double? o = KPressure.MinFixedOutlet(cur, site, min);
                if (o == null)
                {
                    _dsum.Text = "";
                    Problem("kp", "고정유출 감압 불가 — 사유: 수압 여유 부족");
                    Problem("kpWarn", cur.Warnings.Count > 0 ? string.Join(" · ", cur.Warnings) : null);
                    _dsum.Foreground = PipeUi.Warn;
                    KpShowList("고정유출 불가 — 현재 상태", rows, cur);
                    return;
                }
                double outlet = KpUp(o.Value);
                sc = KPressure.FixedOutlet(cur, site, outlet);
                how = $"유출 수압 {N(outlet, "0.0")} m";
                break;
            }
            case 2:
            {
                mode = KpMode.TimeControl;
                var fp = KPressure.FlowProportional(cur, site, min);      // 시간마다 최소 허용을 지키는 가장 낮은 유출 수압
                var night = Enumerable.Range(0, Math.Min(rows.Count, fp.Hours.Count)).Where(i => rows[i].HourNo < KpNightEnd).ToList();
                var day = Enumerable.Range(0, Math.Min(rows.Count, fp.Hours.Count)).Where(i => rows[i].HourNo >= KpNightEnd).ToList();
                double nOut = night.Count > 0 ? KpUp(night.Max(i => fp.Hours[i].OutletPressureM)) : double.NaN;
                double dOut = day.Count > 0 ? KpUp(day.Max(i => fp.Hours[i].OutletPressureM)) : double.NaN;
                if (double.IsNaN(nOut)) nOut = dOut;
                if (double.IsNaN(dOut)) dOut = nOut;
                var outs = cur.Hours.Select((h, i) => i < rows.Count && rows[i].HourNo < KpNightEnd ? nOut : dOut).ToList();
                sc = KPressure.TimeControl(cur, site, outs);
                how = $"유출 수압 야간(0 ~ {KpNightEnd - 1}시) {N(nOut, "0.0")} m · 주간 {N(dOut, "0.0")} m";
                break;
            }
            default:
            {
                mode = KpMode.FlowProportional;
                double target = Math.Max(0, Num(_kTarget, min));
                sc = KPressure.FlowProportional(cur, site, target);
                var (sl, ic, r2) = sc.OutletProfile;
                how = $"임계지점 목표 {N(target, "0.#")} m · 유출 수압 {N(sc.Hours.Min(h => h.OutletPressureM), "0.0")} ~ {N(sc.Hours.Max(h => h.OutletPressureM), "0.0")} m"
                    + (double.IsFinite(sl) ? $" · 회귀식 유출 = {N(sl, "0.000")} × 유량 + {N(ic, "0.00")}(R² {Nf(r2, "0.00")})" : "");
                break;
            }
        }
        var b = KPressure.Benefit(cur.Summary, sc.Summary, mode, site.NonDomesticDailyM3, cost);
        var vs = KPressure.SizeValve(sc, KpValveTable.A);
        var s0 = cur.Summary; var s1 = sc.Summary;
        double savedDay = s0.DependentM3d - s1.DependentM3d;
        int below = sc.Hours.Count(h => h.CpBelowMin);
        var sb = new StringBuilder($"{name} — {how}");
        sb.Append($"\n누수 저감 {Nf(savedDay, "N1")} ㎥/일(연 {Nf(b.SavedLossM3y, "N0")} ㎥) · 사용 감소 연 {Nf(b.SavedConsumptionM3y, "N0")} ㎥");
        sb.Append($"\n편익 {Nf(b.BenefitKwon, "N0")} 천원/년(구입 절감 {Nf(b.PurchaseSavingKwon, "N0")} · 요금 감소 {Nf(b.RevenueLossKwon, "N0")}) · 고정비 {Nf(b.FixedCostKwon, "N0")} 천원 · 회수기간 "
            + (double.IsFinite(b.PaybackMonthsShown) ? $"{N(b.PaybackMonthsShown, "0.0")}개월" : "산정 불가(편익 0 이하)"));
        sb.Append("\n" + (vs.DiameterMm is double d
            ? $"감압밸브 {N(d, "0")} mm(A형식 · 개도 {Nf(vs.MinOpeningPct, "0")} ~ {Nf(vs.MaxOpeningPct, "0")} % · 유량 {Nf(vs.MinFlowM3h, "0.0")} ~ {Nf(vs.MaxFlowM3h, "0.0")} ㎥/h · 차압 {Nf(vs.MinDiffM, "0.0")} ~ {Nf(vs.MaxDiffM, "0.0")} m · 유속 {Nf(vs.MinVelocityMs, "0.0")} ~ {Nf(vs.MaxVelocityMs, "0.0")} m/s)" + (vs.Note.Length > 0 ? "\n감압밸브 유속 부적합 — " + vs.Note : "")
            : "감압밸브 구경 — " + vs.Note));
        sb.Append($"\n평균지점 평균 {Nf(s0.MeanAzpPressureM, "0.0")} → {Nf(s1.MeanAzpPressureM, "0.0")} m · 임계지점 최저 {Nf(s1.MinCpPressureM, "0.0")} m" + (below > 0 ? $"(최소 허용 미달 {below}시간)" : ""));
        var warns = cur.Warnings.Concat(sc.Warnings).Distinct().ToList();
        Problem("kpWarn", warns.Count > 0 ? string.Join(" · ", warns) : null);
        var c0 = new KpCost();
        bool example = Math.Abs(cost.VariableCostWonPerM3 - c0.VariableCostWonPerM3) < 1e-9 && Math.Abs(cost.AvgTariffWonPerM3 - c0.AvgTariffWonPerM3) < 1e-9 && Math.Abs(b.FixedCostKwon - c0.FixedCostKwon(mode)) < 1e-9;
        sb.Append($"\n비용: 변동비 {N(cost.VariableCostWonPerM3, "N0")} · 물값 {N(cost.AvgTariffWonPerM3, "N0")} 원/㎥ · 고정비 {N(b.FixedCostKwon, "N0")} 천원"
            + (example ? " · 예시 값" : ""));
        _dsum.Text = sb.ToString();
        if (below > 0 || !(b.BenefitKwon > 0) || vs.DiameterMm == null || vs.Note.Length > 0) _dsum.Foreground = PipeUi.Warn;
        KpShowList($"{name} — 시간 {rows.Count}줄", rows, sc);
    }

    private void KpShowList(string title, List<KpRowIn> rows, KpState st)
    {
        ListRows(title, new[] { "시간", "유입 m", "유출 m", "평균지점 m", "임계지점 m", "유량 ㎥/h", "수압종속", "유량계수" }, new[] { 56.0, 60, 60, 74, 74, 70, 64, 64 },
            st.Hours.Select((h, i) => (new[] { i < rows.Count ? rows[i].Hour : h.Hour.ToString(CultureInfo.InvariantCulture), N(h.InletPressureM, "0.00"), N(h.OutletPressureM, "0.00"), N(h.AzpPressureM, "0.00"),
                N(h.CpPressureM, "0.00"), N(h.FlowM3h, "0.00"), N(h.DependentM3h, "0.00"), Nf(h.FlowCoef, "0.00") }, new P2(0, 0), h.CpBelowMin)),
            st.Hours.Count, span: 0);
    }

    // ═══════════════════════════════════════════════════════ [수압] 갈래의 [조도 보정](설명서 54 ~ 57쪽)
    private const string ExCalText = "CalibText", ExCalMax = "조도 보정 해석 횟수";
    private const string CalPasteTip = "측정 수압을 붙여 넣음 — 한 줄에 «절점 · 측정 수압(m)» 두 열(엑셀에서 복사) · 같은 절점이 여러 줄이면 평균\n"
        + "Dr.Pipe 수압측정파일(«;위치 ;시간 ;수압 ;비고» — 메모장에서 전부 복사)도 그대로 됨\n"
        + "절점 이름 = 목록의 절점 이름(EPANET 이름) 또는 N12 꼴 · 제목 줄은 건너뜀";
    private const string CalTip = "측정 수압과 해석 수압을 견줘 오차를 보고, 관 묶음(관재질 · 구경 · 설치 10년 단위)마다 조도(H-W C 70 ~ 150)를 맞춤";

    /// <summary>조도 묶음 하나 — 해석 관 · _raw 관 번호 · 연장 · 처음 조도.</summary>
    private sealed class CalGroup
    {
        public List<HydroPipe> Pipes { get; } = new();
        public List<int> Raw { get; } = new();
        public double LenM { get; set; }
        public double Sum { get; set; }
        public double Init { get; set; }
    }

    private int _jPView, _jCalView;
    private HydCalibResult? _jCal;
    private NetRepair.Built? _jCalBuilt;
    private Dictionary<string, CalGroup>? _jCalGroups;
    private double _jCalSecs;
    private string _jCalNote = "";
    private readonly TextBox _cMax = Box("60", "해석 횟수 한도 — 클수록 잘 맞지만 오래 걸림(한 번 해석 시간 × 횟수 · 첫 해석 뒤 상태 줄에 예상 시간)");

    /// <summary>붙여 넣은 글 → (절점 이름 · 수압). «;» 뒤는 주석(Dr.Pipe 파일) · 이름 뒤 첫 수(시간 칸은 건너뜀)가 수압.</summary>
    private static List<(string Name, double P)> CalibParse(string text)
    {
        var list = new List<(string, double)>();
        foreach (string line0 in (text ?? "").Replace("\r", "").Split('\n'))
        {
            string line = line0;
            int sc = line.IndexOf(';');
            if (sc >= 0) line = line[..sc];
            if (line.Trim().Length == 0) continue;
            var cells = PasteCells(line).Where(c => c.Length > 0).ToList();
            if (cells.Count < 2) continue;
            for (int i = 1; i < cells.Count; i++)
            {
                if (PasteHour(cells[i]) != null || cells[i].Contains(':')) continue;
                if (PasteNum(cells[i]) is double v) { list.Add((cells[0], v)); break; }
            }
        }
        return list;
    }

    /// <summary>측정 지점 이름 → 해석 절점 이름(그대로 · EPANET 이름 → 안쪽 이름). 못 찾으면 null.</summary>
    private string? CalibNode(string name)
    {
        if (_built == null) return null;
        if (_built.Net.Node(name) is { } n) return n.Id;
        return _built.Net.Node(_p.Names.InnerOf(name, true))?.Id;
    }

    /// <summary>절점마다 측정 수압(평균) · 절점 → 붙인 이름 · 이름이 안 맞는 지점.</summary>
    private Dictionary<string, double> CalibMeasured(out Dictionary<string, string> label, out List<string> miss)
    {
        label = new Dictionary<string, string>(); miss = new List<string>();
        var pairs = new List<(string, double)>();
        foreach (var (name, v) in CalibParse(JudgeEx(ExCalText, "")))
        {
            string? id = CalibNode(name);
            if (id == null) { if (!miss.Contains(name)) miss.Add(name); continue; }
            pairs.Add((id, v));
            label.TryAdd(id, name);
        }
        return HydDiag.MeasuredMean(pairs);
    }

    private void CalibPaste()
    {
        string text = ClipText();
        if (text.Trim().Length == 0) { Say("붙여 넣기 불가 — 사유: 복사한 측정 수압 없음", true); return; }
        var rows = CalibParse(text);
        if (rows.Count == 0) { Say("측정 수압 판독 불가 — 사유: «절점 · 측정 수압(m)» 두 열 아님", true); return; }
        JudgeExtra[ExCalText] = text;
        _jCal = null; _jCalView = 0; _jCalNote = "";
        int pts = rows.Select(r => r.Name).Distinct().Count();
        Say($"측정 수압 입력 완료 · {rows.Count}줄 · 지점 {pts}개소" + (JudgeHydReady() ? "" : " · ⑧ 해석 선행 필요"));
    }

    private void CalibTake() => JudgeExtra[ExCalMax] = N(Math.Clamp(Math.Round(Num(_cMax, 60)), 5, 2000), "0");

    private static string CalibDur(double sec) => sec < 60 ? $"{Math.Max(1, Math.Round(sec)):0}초" : $"{sec / 60:0.#}분";

    /// <summary>
    /// 오래 걸리는 일 가운데 쌓인 그리기 · 입력을 처리(상태 줄이 바뀌어 보이고 [중지]를 누를 수 있게) — 다른 단추는 CalibLock 이 막아 둔다.
    /// </summary>
    private void CalibFlush() { try { Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { })); } catch (System.Exception ex) { PipeLog.Line("[진단] 조도 보정 화면 — " + ex.Message); } }

    private Button? _cStop;
    private bool _calBusy, _calStop;

    /// <summary>
    /// 조도 보정이 도는 동안 창의 다른 단추를 막는다([중지]만 남김 · 창 닫기도 막음) — 관망이 바뀌거나 보정이 두 번 돌지 않게.
    /// 되돌리는 일을 돌려준다(finally 에서 반드시 부름).
    /// </summary>
    private Action CalibLock()
    {
        var off = new List<UIElement>();
        void Off(UIElement? e) { if (e != null && !ReferenceEquals(e, _cStop) && e.IsEnabled) { e.IsEnabled = false; off.Add(e); } }
        foreach (var b in _stepBtns) Off(b);
        foreach (var b in _grpBtns) Off(b);
        Off(_modeBtn); Off(_needs); Off(_layers); Off(_rows);
        if (_stepBody.Content is Panel step)
            foreach (UIElement c in step.Children)
            {
                if (c is Panel row && _cStop != null && row.Children.Contains(_cStop)) foreach (UIElement x in row.Children) Off(x);
                else Off(c);
            }
        if (_cStop != null) _cStop.IsEnabled = true;
        System.ComponentModel.CancelEventHandler noClose = (_, e) => { e.Cancel = true; try { Say("창 닫기 불가 — 사유: 조도 보정 중([중지] 선행 필요)", true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        Closing += noClose;
        return () =>
        {
            foreach (var e in off) try { e.IsEnabled = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { if (_cStop != null) _cStop.IsEnabled = false; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            Closing -= noClose;
        };
    }

    private void JudgeCalib(StackPanel p)
    {
        if (_jCal != null && !ReferenceEquals(_jCalBuilt, _built)) { _jCal = null; _jCalNote = "보정 결과 폐기 — 사유: 관망 변경"; }
        _cMax.Text = N(Math.Clamp(JudgeExNum(ExCalMax, 60), 5, 2000), "0");
        Problem("calHw", string.Equals(_p.Hydro.Headloss, "H-W", StringComparison.OrdinalIgnoreCase) ? null : $"조도 보정 불가 — 사유: 손실수두 공식 {_p.Hydro.Headloss}(H-W 만 가능)");
        bool has = JudgeEx(ExCalText, "").Length > 0;
        p.Children.Add(Row(B("수압 진단", "절점마다 수압을 기준과 견줌", () => { _jPView = 0; Go(_step); }),
            B("조도 보정", CalTip, () => { _jPView = 1; Go(_step); }, true)));
        p.Children.Add(Row(B("붙여 넣기", CalPasteTip, () => { CalibPaste(); Go(_step); }, !has),
            B("오차 보기", "지금 해석 수압과 측정 수압의 차(측정 − 계산) · 평균 절대오차 · RMSE — 차가 큰 지점 먼저 · 줄을 누르면 그 절점으로", () => { _jCalView = 0; Go(_step); }, has && _jCalView == 0),
            B("보정 실행", "관을 묶음(관재질 · 구경 · 설치 10년 단위)으로 나눠 묶음마다 조도(H-W C 70 ~ 150)를 바꿔 가며 해석 → 측정과의 RMSE 가 가장 작은 조도\n해석 횟수만큼 돌림 · 관 자료는 아직 안 바꿈",
                () => { CalibTake(); CalibRun(); Go(_step); }, has && _jCalView == 1),
            B("보정값 적용", "보정 조도를 관 자료에 넣고 다시 해석 — 조도계수 칸(모든 관 일괄)은 0(관마다의 값)으로 바뀜", () => { CalibApply(); Go(_step); }, _jCal != null),
            PipeUi.Lab("해석 횟수"), _cMax, CalibStopButton()));
        p.Children.Add(_dsum);
        if (!has)
        {
            _dsum.Text = "";
            Problem("cal", "측정 수압 미입력");
            CalibNoResult();
            ClearList("조도 보정");
            return;
        }
        if (!JudgeHydReady())
        {
            _dsum.Text = $"측정 {CalibParse(JudgeEx(ExCalText, "")).Count}줄";
            _dsum.Foreground = PipeUi.Warn;
            Problem("cal", "해석 미수행 — ⑧ 해석 선행 필요");
            CalibNoResult();
            ClearList("조도 보정");
            return;
        }
        var meas = CalibMeasured(out var label, out var miss);
        string missLine = miss.Count > 0 ? $"\n측정 지점 이름 불일치 {miss.Count}개소({string.Join(" · ", miss.Take(5))}{(miss.Count > 5 ? " …" : "")})" : "";
        if (meas.Count == 0)
        {
            _dsum.Text = missLine.TrimStart('\n');
            _dsum.Foreground = PipeUi.Warn;
            Problem("cal", "오차 산정 불가 — 사유: 측정 지점 이름 불일치");
            CalibNoResult();
            ClearList("조도 보정");
            return;
        }
        Problem("cal", null);
        if (_jCalView == 1 && _jCal != null) CalibShowResult(meas.Count, missLine);
        else { CalibNoResult(); CalibShowError(meas, label, missLine); }
    }

    /// <summary>보정 결과 화면이 아닐 때 — 결과에 딸린 상태 칸 줄(알림 · 범위 끝)을 내린다.</summary>
    private void CalibNoResult() { Problem("calWarn", null); Problem("calEdge", null); }

    /// <summary>[중지] — 보정이 도는 동안만 눌림. 누르면 도는 해석이 끝난 뒤 멈추고 그때까지 가장 좋은 값을 보임(Safe 를 안 거침 — 보정이 도면을 잠근 채 돈다).</summary>
    private Button CalibStopButton()
    {
        _cStop = PipeUi.Btn("중지", "조도 보정을 멈춤 — 도는 해석이 끝나면 멈추고 그때까지 가장 좋은 조도를 보임", () =>
        {
            try { if (_calBusy && !_calStop) { _calStop = true; Say("중지 요청 완료 · 진행 중 해석 종료 후 정지"); } }
            catch (System.Exception ex) { PipeLog.Line("[진단] 조도 보정 중지 — " + ex.Message); }
        });
        _cStop.Height = 28; _cStop.Padding = new Thickness(11, 0, 11, 0);
        _cStop.IsEnabled = _calBusy;
        return _cStop;
    }

    private string CalibRoughLine()
    {
        string all = _p.Hydro.RoughAll > 0 ? $"전체 관로 C {N(_p.Hydro.RoughAll, "0.#")}(일괄)" : "관로별 값";
        return $"조도: {all} · 공식 {_p.Hydro.Headloss}";
    }

    private void CalibShowError(Dictionary<string, double> meas, Dictionary<string, string> label, string missLine)
    {
        var sim = new Dictionary<string, double>();
        foreach (var (id, o) in _res!.Nodes) sim[id] = o.Pressure;
        var e = HydDiag.CalibError(meas, sim);
        _dsum.Text = $"측정 {meas.Count}개소 · 평균 절대오차 {Nf(e.MaeM, "0.00")} m · RMSE {Nf(e.RmseM, "0.00")} m · 최대 편차 {Nf(e.MaxAbsM, "0.00")} m" + (e.Missing > 0 ? $" · 계산값 미확인 {e.Missing}개소" : "")
            + missLine + (_jCalNote.Length > 0 ? "\n" + _jCalNote : "") + "\n" + CalibRoughLine();
        if (e.RmseM > 2 || missLine.Length > 0) _dsum.Foreground = PipeUi.Warn;
        var rows = e.Points.OrderByDescending(x => Math.Abs(x.DiffM)).ToList();
        ListRows($"측정 대 해석 — {rows.Count:N0}개소",
            new[] { "절점", "측정 m", "계산 m", "편차 m(측정 − 계산)" }, new[] { 120.0, 70, 70, 120 },
            rows.Select(x =>
            {
                var n = _built!.Net.Node(x.Node);
                return (new[] { label.GetValueOrDefault(x.Node, _p.Names.Of(x.Node)), N(x.MeasuredM, "0.00"), N(x.SimulatedM, "0.00"), (x.DiffM > 0 ? "+" : "") + N(x.DiffM, "0.00") },
                    n != null ? new P2(n.X, n.Y) : new P2(0, 0), Math.Abs(x.DiffM) > 2);
            }),
            rows.Count, span: 60);
    }

    private void CalibRun()
    {
        if (_calBusy) return;
        if (!JudgeHydReady()) { Say("조도 보정 불가 — 사유: 해석 미수행(⑧ 해석 선행 필요)", true); return; }
        if (!string.Equals(_p.Hydro.Headloss, "H-W", StringComparison.OrdinalIgnoreCase)) { Say($"조도 보정 불가 — 사유: 손실수두 공식 {_p.Hydro.Headloss}(⑤ 에서 H-W 로 변경 필요)", true); return; }
        var meas = CalibMeasured(out _, out _);
        if (meas.Count == 0) { Say("조도 보정 불가 — 사유: 측정 지점 이름 불일치", true); return; }
        var built = _built!; var net = built.Net;
        double all = _p.Hydro.RoughAll;
        double Eff(HydroPipe hp) => all > 0 && !hp.RoughFixed ? all : hp.Rough;
        // 묶음 = 관재질 · 구경 · 설치 10년 단위(엔진 RoughnessGroup) — 처음 조도 = 묶음 안 관의 지금 조도 평균
        var groups = new Dictionary<string, CalGroup>(StringComparer.Ordinal);
        for (int k = 0; k < net.Pipes.Count && k < built.PipeOf.Count; k++)
        {
            var hp = net.Pipes[k];
            int ri = built.PipeOf[k];
            if (hp.Kind.Length > 0 || ri < 0 || ri >= _raw.Pipes.Count) continue;
            var q = _raw.Pipes[ri];
            int y = YearOf(q);
            string g = HydDiag.RoughnessGroup(MatOf(q), q.DiaMm, y > 0 ? y : (int?)null);
            if (!groups.TryGetValue(g, out var cg)) groups[g] = cg = new CalGroup();
            cg.Pipes.Add(hp); cg.Raw.Add(ri); cg.LenM += hp.Length; cg.Sum += Eff(hp);
        }
        if (groups.Count == 0) { Say("조도 보정 불가 — 사유: 대상 관로 없음", true); return; }
        foreach (var cg in groups.Values) cg.Init = Math.Round(cg.Sum / cg.Pipes.Count, 1);
        var init = groups.ToDictionary(kv => kv.Key, kv => kv.Value.Init);
        int max = (int)Math.Clamp(JudgeExNum(ExCalMax, 60), 5, 2000);
        var keep = net.Pipes.Select(hp => (Hp: hp, Rough: hp.Rough, Fixed: hp.RoughFixed)).ToList();
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dhpipe-hydro-calib");
        var sw = Stopwatch.StartNew();
        int calls = 0;
        double dt1 = 0;
        // 지금까지 가장 좋은 값(엔진과 같은 잣대 — RMSE · 더 작아질 때만 받음) — [중지] 때 이것을 결과로 보임
        HydCalibError? first = null, bestErr = null;
        Dictionary<string, double>? bestC = null;
        var hist = new List<double>();
        IReadOnlyDictionary<string, double>? Sim(IReadOnlyDictionary<string, double> c)
        {
            if (_calStop) throw new OperationCanceledException();      // [중지] — 다음 해석부터 그만(엔진 밖으로 나가 아래 catch 에서 가장 좋은 값을 씀)
            foreach (var (g, cg) in groups)
                if (c.TryGetValue(g, out double v)) foreach (var hp in cg.Pipes) { hp.Rough = v; hp.RoughFixed = true; }
            double t0 = sw.Elapsed.TotalSeconds;
            var res = HydroRunner.Run(net, HydroOps.RunnerPath(), dir);
            calls++;
            if (calls == 1) dt1 = sw.Elapsed.TotalSeconds - t0;
            Dictionary<string, double>? d = null;
            if (res.Ok)
            {
                d = new Dictionary<string, double>();
                foreach (string id in meas.Keys) if (res.Nodes.TryGetValue(id, out var o)) d[id] = o.Pressure;
                var e = HydDiag.CalibError(meas, d);
                first ??= e;
                if (e.Points.Count > 0 && (bestErr == null || e.RmseM < bestErr.RmseM - 1e-12)) { bestErr = e; bestC = new Dictionary<string, double>(c); hist.Add(e.RmseM); }
            }
            // 해석 한 번마다 상태 줄을 바꾸고 화면을 그림(로그에는 처음과 20회마다만)
            string msg = $"조도 보정 중 — 해석 {calls}/{max}회 · RMSE {(bestErr != null ? N(bestErr.RmseM, "0.00") + " m" : "-")} · {CalibDur(sw.Elapsed.TotalSeconds)} 경과"
                + (calls == 1 ? $"(1회 {dt1:0.0}초 · 최대 약 {CalibDur(dt1 * max)})" : "") + " · 정지는 [중지]";
            if (calls == 1 || calls % 20 == 0) Say(msg); else { _state.Text = msg; _state.Foreground = PipeUi.Sub; }
            CalibFlush();
            return d;
        }
        HydCalibResult? r = null;
        bool stopped = false;
        HydroBlink.Stop();      // 화면을 처리하는 동안 모형 깜박임(도면 고침)이 끼지 않게
        _calBusy = true; _calStop = false;
        var unlock = CalibLock();
        try { r = HydDiag.Calibrate(init, meas, Sim, new HydCalibOptions { MaxEvaluations = max }); }
        catch (OperationCanceledException) when (_calStop)
        {
            stopped = true;
            if (first != null && bestErr != null && bestC != null)
                r = new HydCalibResult(bestC, first, bestErr, calls, hist, false, new[] { $"[중지]로 정지 — 해석 {calls}회까지의 최적값" });
        }
        finally
        {
            foreach (var (hp, rough, fixd) in keep) { hp.Rough = rough; hp.RoughFixed = fixd; }      // 관망은 해석 결과와 같은 조도로 되돌림(적용 전에는 안 바꿈)
            _calBusy = false; _calStop = false;
            unlock();
        }
        if (r == null) { Say($"조도 보정 실패 — 사유: 완료된 해석 없음(해석 {calls}회)", true); return; }
        _jCal = r; _jCalBuilt = built; _jCalGroups = groups; _jCalSecs = sw.Elapsed.TotalSeconds; _jCalView = 1; _jCalNote = "";
        bool better = r.After.RmseM < r.Before.RmseM - 1e-9;
        Say((stopped ? "조도 보정 중지" : "조도 보정 완료") + $" · RMSE {Nf(r.Before.RmseM, "0.00")} → {Nf(r.After.RmseM, "0.00")} m · 해석 {r.Evaluations}회({CalibDur(_jCalSecs)})"
            + (stopped ? " · 중지 시점 최적값" : "") + (better ? " · [보정값 적용] 가능" : " · 개선 없음"), !better || stopped);
    }

    private void CalibShowResult(int measured, string missLine)
    {
        var r = _jCal!; var gs = _jCalGroups!;
        var co = new HydCalibOptions();
        double Cal(string g) => r.Roughness.TryGetValue(g, out double v) ? v : gs[g].Init;
        bool Edge(string g) => Cal(g) <= Math.Min(co.MinC, co.MaxC) + 1e-6 || Cal(g) >= Math.Max(co.MinC, co.MaxC) - 1e-6;
        int edge = gs.Keys.Count(Edge);
        var sb = new StringBuilder($"조도 보정 — 그룹 {gs.Count}개 · 측정 {measured}개소 · 해석 {r.Evaluations}회({CalibDur(_jCalSecs)})");
        sb.Append($"\nRMSE {Nf(r.Before.RmseM, "0.00")} → {Nf(r.After.RmseM, "0.00")} m · 평균 절대오차 {Nf(r.Before.MaeM, "0.00")} → {Nf(r.After.MaeM, "0.00")} m · 최대 편차 {Nf(r.Before.MaxAbsM, "0.00")} → {Nf(r.After.MaxAbsM, "0.00")} m");
        Problem("calWarn", r.Warnings.Count > 0 ? string.Join(" · ", r.Warnings) : null);
        Problem("calEdge", edge > 0 ? $"조도 범위 한계(C {N(co.MinC, "0")} · {N(co.MaxC, "0")}) 도달 그룹 {edge}개" : null);
        sb.Append(missLine);
        _dsum.Text = sb.ToString();
        if (edge > 0 || r.Warnings.Count > 0 || !(r.After.RmseM < r.Before.RmseM)) _dsum.Foreground = PipeUi.Warn;
        var rows = gs.OrderByDescending(kv => Math.Abs(Cal(kv.Key) - kv.Value.Init)).ThenByDescending(kv => kv.Value.LenM).ToList();
        ListRows($"그룹별 보정 조도 — {rows.Count:N0}개",
            new[] { "그룹(관종/구경/연대)", "관로", "연장 km", "초기 C", "보정 C", "변동" }, new[] { 180.0, 50, 64, 64, 64, 60 },
            rows.Select(kv =>
            {
                double c = Cal(kv.Key), dlt = c - kv.Value.Init;
                int ri0 = kv.Value.Raw.FirstOrDefault(i => i >= 0 && i < _raw.Pipes.Count && _raw.Pipes[i].Pts.Count >= 2, -1);
                return (new[] { kv.Key, kv.Value.Pipes.Count.ToString("N0"), N(kv.Value.LenM / 1000, "0.00"), N(kv.Value.Init, "0.#"), N(c, "0.#"), (dlt > 0 ? "+" : "") + N(dlt, "0.#") },
                    ri0 >= 0 ? MidOf(ri0) : new P2(0, 0), Edge(kv.Key));
            }),
            rows.Count, span: 100, click: DiagClick(k =>
            {
                if (k < 0 || k >= rows.Count) return null;
                var (g, cg) = (rows[k].Key, rows[k].Value);
                return () =>
                {
                    var shapes = cg.Raw.Where(i => i >= 0 && i < _raw.Pipes.Count && _raw.Pipes[i].Pts.Count >= 2).Take(400).Select(i => _raw.Pipes[i].Pts.ToList()).ToList();
                    if (shapes.Count > 0) GoGroup(shapes);
                    Say($"«{g}» — 관로 {cg.Pipes.Count:N0}개 · {N(cg.LenM / 1000, "0.00")} km · C {N(cg.Init, "0.#")} → {N(Cal(g), "0.#")}", Edge(g));
                };
            }));
    }

    /// <summary>보정 조도를 관 자료(_p.Pipes 의 같은 관 · _raw · 만든 관망)에 넣고 다시 해석한다. 일괄 조도가 켜져 있으면 끄고(0) 나머지 관에는 그 일괄 값을 넣어 둔다(해석 값이 안 바뀌게).</summary>
    private void CalibApply()
    {
        if (_jCal == null || _jCalGroups == null) { Say("보정값 적용 불가 — 사유: 조도 보정 미수행", true); return; }
        if (_built == null || !ReferenceEquals(_jCalBuilt, _built)) { _jCal = null; Say("보정값 적용 불가 — 사유: 관망 변경(재보정 필요)", true); return; }
        var net = _built.Net; var r = _jCal; var gs = _jCalGroups;
        double all = _p.Hydro.RoughAll;
        var byUid = new Dictionary<string, RawPipe>(StringComparer.Ordinal);
        foreach (var q in _p.Pipes) if (q.Uid.Length > 0) byUid.TryAdd(q.Uid, q);
        RawPipe? Stored(RawPipe q) => q.Uid.Length > 0 && byUid.TryGetValue(q.Uid, out var s) ? s : q.Parent.Length > 0 && byUid.TryGetValue(q.Parent, out var s2) ? s2 : null;
        var newOf = new Dictionary<HydroPipe, double>(ReferenceEqualityComparer.Instance);
        int changed = 0;
        foreach (var (g, cg) in gs)
        {
            if (!r.Roughness.TryGetValue(g, out double c)) continue;
            c = Math.Round(c, 1);
            if (Math.Abs(c - cg.Init) > 1e-9) changed++;
            foreach (var hp in cg.Pipes) newOf[hp] = c;
        }
        var touched = new HashSet<RawPipe>();
        int pipes = 0, route = 0;
        for (int k = 0; k < net.Pipes.Count && k < _built.PipeOf.Count; k++)
        {
            var hp = net.Pipes[k];
            if (hp.Kind.Length > 0) continue;
            double v = newOf.TryGetValue(hp, out double c) ? c : (all > 0 && !hp.RoughFixed ? all : hp.Rough);
            hp.Rough = v; hp.RoughFixed = true;
            int ri = _built.PipeOf[k];
            if (ri < 0 || ri >= _raw.Pipes.Count) continue;
            var q = _raw.Pipes[ri];
            q.Rough = v; touched.Add(q);
            if (Stored(q) is { } st) { st.Rough = v; touched.Add(st); } else route++;
            pipes++;
        }
        if (all > 0)
        {
            // 일괄 조도를 끄면(0 = 관마다의 값) 보정에 안 든 관(끊겨 해석에서 빠진 관 …)은 지금까지의 일괄 값을 지닌다
            foreach (var q in _p.Pipes.Concat(_raw.Pipes)) if (q.Kind.Length == 0 && !touched.Contains(q)) q.Rough = all;
            _p.Hydro.RoughAll = 0; _p.Diag.Extra["RoughPerPipe"] = "1";      // 창을 다시 열어도 일괄 조도(130)로 덮지 않게
            _rough.Text = "0";
        }
        _jCal = null; _jCalView = 0;
        var res = HydroRunner.Run(net, HydroOps.RunnerPath(), System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dhpipe-hydro"));
        string head = $"보정 조도 반영 완료 · 관로 {pipes:N0}개(변경 그룹 {changed}개)" + (all > 0 ? " · 조도계수 칸 0(관로별 값)" : "") + (route > 0 ? $" · 신설 노선 관로 {route}개는 금회 해석에만 반영" : "");
        if (!res.Ok) { _jCalNote = head + " · 재해석 실패"; Say(head + " · 재해석 실패 — 사유: " + res.Error, true); return; }
        _res = res;
        _verdicts = _p.Criteria.Judge(net, res);
        Picture();
        if (_p.ShowInModel) ModelLater();
        _jCalNote = head + " · 재해석 후 오차";
        Say(head + " · 재해석 완료");
    }

    // ═══════════════════════════════════════════════════════ [시설] 갈래의 [직접평가](2021 매뉴얼 표 3-24 ~ 3-29 · 설명서 121 ~ 128쪽)
    private const string ExDirText = "DirectText";
    private const string DirPasteTip = "엑셀에서 현장 조사표를 복사해 붙여 넣음 — 첫 줄 = 제목(열 이름으로 찾음 · 있는 열만 · 차례 아무렇게나)\n"
        + "관리번호(또는 관번호 = 목록의 관 번호) · 평균두께(mm) · 외면부식깊이(mm) · 내면부식깊이(mm) · 안전계수\n"
        + "강관: 내면도장상태(양호/불량) · 내면피복박리(%) · 덕타일: CML중성화율(%) · 수질영향(있음/없음)\n"
        + "유리섬유 · 콘크리트관: 연결부이격(mm) · 커버코트두께(mm) · 인장초과율(%) · 압축초과율(%)\n"
        + "관종 · 구경은 관 자료에서(관 자료에 없으면 관종 · 구경 열)";

    private enum DirCol { Id, Mat, Dia, Thick, Outer, Inner, Sf, Lining, Peel, Neutral, Water, Draw, Cover, Tensile, Compressive }

    private sealed record DirRow(string Key, int Raw, AssetDirectInput In);

    /// <summary>조사표 제목 → 열 종류(긴 말 · 뜻이 겹치는 말 먼저). 모르면 null.</summary>
    private static DirCol? DirColOf(string head)
    {
        string u = Regex.Replace(head ?? "", @"\(.*?\)|\[.*?\]", "").Replace(" ", "").Trim().ToUpperInvariant();
        if (u.Length == 0) return null;
        if (u.Contains("관리번호") || u.Contains("FTR_IDN") || u.Contains("관번호") || u.Contains("관로번호") || u.Contains("관로ID") || u.Contains("관ID") || u.Contains("아이디") || u is "ID" or "관" or "관로" or "번호") return DirCol.Id;
        if (u.Contains("박리")) return DirCol.Peel;
        if (u.Contains("중성화")) return DirCol.Neutral;
        if (u.Contains("도장") && u.Contains("두께")) return null;      // 도장재 두께는 판정에 안 씀
        if (u.Contains("도장") || u.Contains("라이닝") || u.Contains("CML")) return DirCol.Lining;
        if (u.Contains("외면")) return DirCol.Outer;
        if (u.Contains("내면")) return DirCol.Inner;
        if (u.Contains("안전계수") || u.Contains("안전율") || u == "SF") return DirCol.Sf;
        if (u.Contains("수질") || u.Contains("적수") || u.Contains("탁질")) return DirCol.Water;
        if (u.Contains("이격") || u.Contains("드로우") || u.Contains("DRAW") || u.Contains("연결부")) return DirCol.Draw;
        if (u.Contains("커버")) return DirCol.Cover;
        if (u.Contains("인장")) return DirCol.Tensile;
        if (u.Contains("압축")) return DirCol.Compressive;
        if (u.Contains("두께")) return DirCol.Thick;
        if (u.Contains("관종") || u.Contains("재질")) return DirCol.Mat;
        if (u.Contains("구경") || u.Contains("관경")) return DirCol.Dia;
        return null;
    }

    /// <summary>조사 칸 → 수(글 속 첫 수 · «4.1 mm» → 4.1). 없으면 null.</summary>
    private static double? DirNum(string s)
    {
        var m = Regex.Match((s ?? "").Replace(",", ""), @"[-+]?(\d+\.?\d*|\.\d+)");
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    }

    /// <summary>예 · 아니오 칸 — 양호 · 있음 · O · Y · 1 = 참 · 불량 · 없음 · X · N · 0 = 거짓 · 빈칸 = null.</summary>
    private static bool? DirBool(string s)
    {
        string u = (s ?? "").Trim().ToUpperInvariant();
        if (u.Length == 0 || u == "-") return null;
        if (u is "X" or "×" or "N" or "NO" or "FALSE" or "0" or "무" or "아니오" or "아니요" || u.Contains("불량") || u.Contains("나쁨") || u.Contains("손상") || u.Contains("없")) return false;
        if (u is "O" or "○" or "Y" or "YES" or "TRUE" or "1" or "유" or "예" || u.Contains("양호") || u.Contains("좋") || u.Contains("정상") || u.Contains("있")) return true;
        return null;
    }

    /// <summary>붙여 넣은 조사표 → 줄들. 못 읽으면 null · miss 에 까닭. cols = 맞춘 열 · miss = 못 맞춘 열 · noPipe = 관 자료에서 못 찾은 줄 수 · ambiguous = 관을 하나로 못 정한 줄 수.</summary>
    private List<DirRow>? DirParse(string text, out string cols, out string miss, out int noPipe, out int ambiguous)
    {
        cols = ""; miss = ""; noPipe = 0; ambiguous = 0;
        var lines = (text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count < 2) { miss = "2줄 미만(제목 + 값)"; return null; }
        var head = PasteCells(lines[0]);
        var map = new Dictionary<DirCol, int>();
        var got = new List<string>(); var no = new List<string>();
        for (int c = 0; c < head.Count; c++)
        {
            if (head[c].Length == 0) continue;
            if (DirColOf(head[c]) is DirCol k && !map.ContainsKey(k)) { map[k] = c; got.Add(head[c]); }
            else no.Add(head[c]);
        }
        miss = string.Join(" · ", no);
        if (!map.ContainsKey(DirCol.Id)) { miss = "관 번호 열 미확인(제목에 «관리번호» 또는 «관번호»)" + (miss.Length > 0 ? " · 불일치 열: " + miss : ""); return null; }
        if (!map.Keys.Any(k => k is not (DirCol.Id or DirCol.Mat or DirCol.Dia))) { miss = "조사값 열 미확인(평균두께 · 외면부식깊이 · 안전계수 …)" + (miss.Length > 0 ? " · 불일치 열: " + miss : ""); return null; }
        cols = string.Join(" · ", got);
        // 관 찾기 — 관리번호 · 목록의 관 번호(1 부터) · EPANET 이름(P…)
        var byMgmt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byUid = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var q = _raw.Pipes[i];
            if (q.Props.TryGetValue(DbfKey + IdCol, out var mg) && (mg ?? "").Trim().Length > 0) byMgmt.TryAdd((mg ?? "").Trim(), i);
            if (q.Uid.Length > 0) byUid.TryAdd(q.Uid, i);
        }
        string idHead = head[map[DirCol.Id]].Replace(" ", "").ToUpperInvariant();
        bool mgmtFirst = idHead.Contains("관리") || idHead.Contains("FTR");
        // ★[중간 점검 1209 W3] 관리번호로 못 찾으면 목록 번호로 조용히 바꿔 숫자 관리번호(1532)가 «목록 1532번 관»에 실리고 noPipe 도 안 늘었다 →
        //   열 제목으로 정한 한 방식만: «관리 · FTR» = 관리번호만 · «관번호 · 관로번호» = 목록 번호(또는 EPANET 이름)만 · 그 밖(ID · 번호 …) = 둘 중 하나에만 맞을 때만
        //   (둘 다 맞는데 서로 다른 관이면 «모호»로 세고 안 붙임). 못 찾으면 noPipe.
        bool listOnly = !mgmtFirst && (idHead.Contains("관번호") || idHead.Contains("관로번호"));
        int Find(string key, out bool amb)
        {
            amb = false;
            int ByMgmt() => byMgmt.TryGetValue(key, out int i) ? i : -1;
            int ByNo() => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= _raw.Pipes.Count ? n - 1 : -1;
            int ByName() { string inner = _p.Names.InnerOf(key, false); return inner.Length > 1 && inner[0] == 'P' && byUid.TryGetValue(inner[1..], out int i) ? i : -1; }
            if (mgmtFirst) return ByMgmt();
            int a = ByNo();
            if (a < 0) a = ByName();
            if (listOnly) return a;
            int m = ByMgmt();
            if (a >= 0 && m >= 0 && m != a) { amb = true; return -1; }
            return a >= 0 ? a : m;
        }
        var rows = new List<DirRow>();
        for (int r = 1; r < lines.Count; r++)
        {
            var cells = PasteCells(lines[r]);
            string Cell(DirCol k) => map.TryGetValue(k, out int c) && c < cells.Count ? cells[c].Trim() : "";
            double? Val(DirCol k) => Cell(k) is { Length: > 0 } s ? DirNum(s) : null;
            string key = Cell(DirCol.Id);
            if (key.Length == 0) continue;
            int ri = Find(key, out bool amb);
            var q = ri >= 0 ? _raw.Pipes[ri] : null;
            if (amb) ambiguous++;
            else if (q == null) noPipe++;
            string mat = q != null ? MatOf(q) : "";
            if (mat.Length == 0) mat = Cell(DirCol.Mat);
            double dia = q != null && q.DiaMm > 0 ? q.DiaMm : Val(DirCol.Dia) ?? 0;
            rows.Add(new DirRow(key, ri, new AssetDirectInput
            {
                PipeName = key, Material = mat, DiameterMm = dia,
                ThicknessMm = Val(DirCol.Thick), OuterPitMm = Val(DirCol.Outer), InnerPitMm = Val(DirCol.Inner), SafetyFactor = Val(DirCol.Sf),
                LiningGood = DirBool(Cell(DirCol.Lining)), PeelRatioPct = Val(DirCol.Peel), CmlNeutralPct = Val(DirCol.Neutral), WaterIssue = DirBool(Cell(DirCol.Water)) == true,
                JointDrawMm = Val(DirCol.Draw), CoverCoatMm = Val(DirCol.Cover), TensileOverPct = Val(DirCol.Tensile), CompressiveOverPct = Val(DirCol.Compressive),
            }));
        }
        if (rows.Count == 0) { miss = "관 번호 기재 줄 0개" + (miss.Length > 0 ? " · 불일치 열: " + miss : ""); return null; }
        return rows;
    }

    /// <summary>[직접평가] 화면의 붙여 넣기 줄(⑨ 시설 갈래가 부름).</summary>
    private WrapPanel JudgeDirectBar() => Row(B("붙여 넣기", DirPasteTip, () => { DirPaste(); Go(_step); }, JudgeEx(ExDirText, "").Length == 0));

    private void DirPaste()
    {
        string text = ClipText();
        if (text.Trim().Length == 0) { Say("붙여 넣기 불가 — 사유: 복사한 조사표 없음", true); return; }
        var rows = DirParse(text, out string cols, out string miss, out int noPipe, out int amb);
        if (rows == null) { Say("조사값 판독 불가 — 사유: " + miss, true); return; }
        JudgeExtra[ExDirText] = text;
        Say($"조사값 입력 완료 · {rows.Count:N0}줄 · 일치 열: {cols}" + (noPipe > 0 ? $" · 관로 미확인 {noPipe:N0}줄" : "") + (amb > 0 ? $" · 관로 모호 {amb:N0}줄(목록 번호 · 관리번호가 다른 관 — 열 제목을 «관리번호» 또는 «관번호»로)" : "")
            + (miss.Length > 0 ? " · 불일치 열: " + miss : ""), noPipe > 0 || amb > 0 || miss.Length > 0);
    }

    /// <summary>직접평가 결과(조사 줄 · 관 짝 · 등급) — ⑩ 선적 우선순위가 씀. 관 번호에 묶여 있어 관망이 바뀌면 DiagReset 이 지움.</summary>
    private List<(DirRow Row, AssetDirectResult R)>? _jDirect;
    private string _jDirectText = "";

    /// <summary>직접평가 결과 — 저장된 조사표로 셈(같은 글이면 지닌 것). 조사표가 없거나 못 읽으면 null.</summary>
    private List<(DirRow Row, AssetDirectResult R)>? DirResults()
    {
        string text = JudgeEx(ExDirText, "");
        if (text.Length == 0) { _jDirect = null; _jDirectText = ""; return null; }
        if (_jDirect != null && _jDirectText == text) return _jDirect;
        var rows = DirParse(text, out _, out _, out _, out _);
        if (rows == null) { _jDirect = null; _jDirectText = ""; return null; }
        var o = new AssetDirectOptions();
        _jDirect = rows.Select(x => (x, AssetDirect.Evaluate(x.In, o))).ToList();
        _jDirectText = text;
        return _jDirect;
    }

    /// <summary>[직접평가] 결과 — 저장된 조사표로 그때마다 셈(⑨ 시설 갈래가 부름).</summary>
    private void JudgeShowDirect()
    {
        string text = JudgeEx(ExDirText, "");
        if (text.Length == 0)
        {
            _dsum.Text = "";
            Problem("judgeDir", "현장 조사값 미입력");
            Problem("judgeDirCol", null); Problem("judgeDirPipe", null);
            ClearList("직접평가");
            return;
        }
        var rows = DirParse(text, out string cols, out string miss, out int noPipe, out int amb);
        if (rows == null)
        {
            _dsum.Text = "";
            _dsum.Foreground = PipeUi.Warn;
            Problem("judgeDir", "조사값 판독 불가 — 사유: " + miss);
            Problem("judgeDirCol", null); Problem("judgeDirPipe", null);
            ClearList("직접평가");
            return;
        }
        Problem("judgeDir", null);
        Problem("judgeDirCol", miss.Length > 0 ? "불일치 열: " + miss : null);
        Problem("judgeDirPipe", noPipe + amb > 0 ? string.Join(" · ", new[] { noPipe > 0 ? $"관로 자료 미확인 {noPipe:N0}줄" : "", amb > 0 ? $"관로 모호 {amb:N0}줄(열 제목을 «관리번호» 또는 «관번호»로)" : "" }.Where(s => s.Length > 0)) : null);      // ★[중간 점검 1209 W3]
        var o = new AssetDirectOptions();
        var res = rows.Select(x => (Row: x, R: AssetDirect.Evaluate(x.In, o))).ToList();
        _jDirect = res; _jDirectText = text;      // ⑩ 선적 우선순위가 이 결과를 씀
        int G(int g) => res.Count(x => x.R.Grade == g);
        var why0 = res.Where(x => x.R.Grade == 0).GroupBy(x => x.R.Note.Length > 0 ? x.R.Note.Split(" · ")[0] : "판정 불가").OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} {g.Count():N0}").ToList();
        var sb = new StringBuilder($"조사 {res.Count:N0}줄 · Ⅴ 교체 {G(5):N0} · Ⅳ 갱생 또는 교체 {G(4):N0} · Ⅲ 갱생 {G(3):N0} · Ⅱ 세척 {G(2):N0} · Ⅰ 양호 {G(1):N0} · 판정 불가 {G(0):N0}"
            + (why0.Count > 0 ? "(" + string.Join(" · ", why0) + ")" : ""));
        sb.Append("\n일치 열: " + cols);
        _dsum.Text = sb.ToString();
        if (G(5) + G(4) > 0 || noPipe > 0) _dsum.Foreground = PipeUi.Warn;
        var list = res.OrderBy(x => x.R.Grade == 0 ? 9 : -x.R.Grade).ThenBy(x => x.Row.Key, StringComparer.Ordinal).ToList();
        ListRows($"직접평가 — {list.Count:N0}줄",
            new[] { "관로", "관리번호", "관종", "구경", "등급", "조치", "근거", "비고" }, new[] { 54.0, 84, 76, 50, 120, 120, 140, 160 },
            list.Select(x =>
            {
                int ri = x.Row.Raw;
                var q = ri >= 0 && ri < _raw.Pipes.Count ? _raw.Pipes[ri] : null;
                string mg = q != null && q.Props.TryGetValue(DbfKey + IdCol, out var m) && (m ?? "").Trim().Length > 0 ? (m ?? "").Trim() : (q == null ? x.Row.Key : "-");
                string mat = x.Row.In.Material.Trim().Length > 0 ? x.Row.In.Material.Trim() : AssetMaterials.Label(x.R.Material);
                return (new[] { q != null ? (ri + 1).ToString(CultureInfo.InvariantCulture) : "-", mg, mat, x.Row.In.DiameterMm > 0 ? N(x.Row.In.DiameterMm, "0") : "-",
                    x.R.GradeText.Length > 0 ? x.R.GradeText : "판정 불가", x.R.Action.Length > 0 ? x.R.Action : "-", x.R.Basis.Length > 0 ? x.R.Basis : "-", x.R.Note },
                    q != null && q.Pts.Count >= 2 ? MidOf(ri) : new P2(0, 0), x.R.Grade >= 4);
            }),
            list.Count, span: 60,
            pipe: DiagPipe(k =>
            {
                int ri = k >= 0 && k < list.Count ? list[k].Row.Raw : -1;
                return ri >= 0 && ri < _raw.Pipes.Count && _raw.Pipes[ri].Pts.Count >= 2 ? _raw.Pipes[ri].Pts.ToList() : null;
            }),
            click: DiagClick(k => k >= 0 && k < list.Count && (list[k].Row.Raw < 0 || list[k].Row.Raw >= _raw.Pipes.Count || _raw.Pipes[list[k].Row.Raw].Pts.Count < 2)
                ? () => Say($"«{list[k].Row.Key}» 관로 미확인 — 관리번호 · 관 번호 확인 필요", true) : null));
    }
}
