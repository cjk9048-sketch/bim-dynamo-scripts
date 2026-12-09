using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 스샷(Run Status «EPANET 4 WARNING: Pumps cannot deliver enough flow or head.») «이건 오류가 아니고 관망해석에 관련된 문제점 보고 —
///   EPANET 그대로 표출하지 말고 한글로 알기 쉽게 이유와 사유를 설명하고 해당 위치를 확인할 수 있는 기능을»]
/// 해석 뒤의 알림을 한글로: 무엇이 · 왜 · 어떻게 고치나 + [위치 보기].
/// 어느 객체인지는 엔진의 결과에서 직접 찾는다 — 펌프 · 밸브의 상태 값(유량 초과 · 양정 못 냄 · 설정 못 맞춤) · 압력이 음수인 절점 · 공급 점과 끊긴 관.
/// 이 창만은 EPANET 의 영어 문구를 따르지 않는다(JACK 지시).
/// </summary>
internal static class EpaDiagnose
{
    /// <param name="Level">0 못 풂 · 1 확인할 것 · 2 참고.</param>
    internal sealed record Issue(int Level, string Title, string Why, string Fix, string Tag);

    private static string Clock(EpaOutFile o, int period) => o.Periods > 1 ? EpaOutFile.Clock(o.TimeOf(period)) + " 시" : "";

    /// <summary>해석 결과에서 알릴 것을 찾는다(없으면 빈 목록).</summary>
    internal static List<Issue> Find(EpaMode.State s)
    {
        var list = new List<Issue>();
        var net = s.Built?.Net;
        if (net == null) return list;
        var res = s.Res;
        // ── 해석을 못 한 경우
        if (res == null || !res.Ok)
        {
            string err = res?.Error ?? "";
            var fatal = net.Validate().Where(i => i.Fatal).ToList();
            foreach (var f in fatal.Take(40))
            {
                bool node = net.Node(f.Where) != null;
                list.Add(new Issue(0, (f.Where.Length > 0 ? (node ? "절점 " : "관 ") + f.Where + " — " : "") + f.Text, Why(f.Text), FixOf(f.Text), f.Where.Length == 0 ? "" : (node ? "N:" : "L:") + f.Where));
            }
            if (fatal.Count > 40) list.Add(new Issue(0, $"… 같은 종류가 {fatal.Count - 40}건 더 있음", "", "", ""));
            if (fatal.Count == 0)
                list.Add(new Issue(0, "엔진이 관망을 풀지 못함", err.Length > 0 ? Engine(err) : "해석 결과가 없음", "입력 값(관경 · 길이 · 조도 · 펌프 곡선 · 제어)을 확인. 자세한 글은 Report › Status", ""));
            return list;
        }
        var o = res.Out;
        if (o == null) return list;
        // ── 펌프 · 밸브: 상태 값(0 = 양정을 못 내 멈춤 · 5 = 유량 초과 · 6 = 유량 설정 못 맞춤 · 7 = 압력 설정 못 맞춤)
        foreach (var p in net.Pipes.Where(p => p.Kind.Length > 0))
        {
            int li = o.LinkIndex(p.Id);
            if (li < 0) continue;
            var hits = new Dictionary<int, (int First, int Count)>();
            for (int t = 0; t < o.Periods; t++)
            {
                int st = (int)Math.Round(o.Link(t, EpaOutFile.LStatus, li));
                // 펌프가 곡선의 끝을 넘어 도는 것은 상태 값에 안 남는다(«열림»으로 적힌다) → 물은 흐르는데 양정이 0 이하면 유량 초과로 본다
                //   (이진 결과에서 펌프의 손실 = −양정)
                if (p.Kind == "Pump" && st >= 3 && Math.Abs(o.Link(t, EpaOutFile.LFlow, li)) > 1e-6 && o.Link(t, EpaOutFile.LHeadloss, li) >= -1e-6) st = 5;
                if (st is not (0 or 5 or 6 or 7)) continue;
                hits[st] = hits.TryGetValue(st, out var h) ? (h.First, h.Count + 1) : (t, 1);
            }
            foreach (var (st, (first, count)) in hits)
            {
                string when = o.Periods > 1 ? $" ({Clock(o, first)}부터 · {count}개 시각)" : "";
                double q = o.Link(first, EpaOutFile.LFlow, li);
                if (p.Kind == "Pump" && st == 5)
                    list.Add(new Issue(1, $"펌프 {p.Id} — 낼 수 있는 유량을 넘음{when}",
                        $"흐르는 유량({Math.Abs(q):0.##} {s.P.Hydro.FlowUnits})이 펌프 곡선의 끝(양정이 0 이 되는 유량)보다 큼. 펌프가 양정을 못 주는 구간에서 돌고 있음.",
                        "① 펌프 곡선의 유량 범위가 실제 펌프와 맞는지 ② 수요가 펌프 용량보다 큰지 ③ 펌프를 병렬로 늘릴지 확인", "L:" + p.Id));
                else if (p.Kind == "Pump" && st == 0)
                    list.Add(new Issue(1, $"펌프 {p.Id} — 필요한 양정을 못 내 멈춤{when}",
                        "토출 쪽 수두가 펌프의 가장 높은 양정(유량 0 일 때의 양정)보다 높아 물을 밀어 올리지 못함.",
                        "① 펌프 곡선의 양정 ② 토출 쪽 배수지 · 탱크의 수위와 표고 ③ 펌프 방향(시작 · 끝 절점 — 오른쪽 메뉴의 Reverse) 확인", "L:" + p.Id));
                else if (p.Kind == "Valve" && st == 6)
                    list.Add(new Issue(1, $"밸브 {p.Id}(FCV) — 설정한 유량을 못 맞춤{when}",
                        $"밸브를 다 열어도 설정 유량에 못 미침(지금 {Math.Abs(q):0.##} {s.P.Hydro.FlowUnits}). 앞쪽 수두가 모자람.",
                        "설정 유량(Setting)을 낮추거나 앞쪽 수두 · 관경을 확인", "L:" + p.Id));
                else if (p.Kind == "Valve" && st == 7)
                    list.Add(new Issue(1, $"밸브 {p.Id}({p.Prop("Type")}) — 설정한 압력을 못 맞춤{when}",
                        "밸브를 다 열어도 설정 압력에 못 미침. 앞쪽 압력이 설정보다 낮음.",
                        "설정 압력(Setting)을 낮추거나 앞쪽 수두를 확인", "L:" + p.Id));
            }
        }
        // ── 압력이 음수인 절점(가장 낮은 것부터)
        var neg = new List<(string Id, double Min, int At, int Count)>();
        foreach (var n in net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction))
        {
            int ni = o.NodeIndex(n.Id);
            if (ni < 0) continue;
            double min = 0; int at = -1, cnt = 0;
            for (int t = 0; t < o.Periods; t++) { double pr = o.Node(t, EpaOutFile.NPressure, ni); if (pr < -0.005) { cnt++; if (pr < min) { min = pr; at = t; } } }
            if (cnt > 0) neg.Add((n.Id, min, at, cnt));
        }
        foreach (var (id, min, at, cnt) in neg.OrderBy(q => q.Min).Take(30))
            list.Add(new Issue(1, $"절점 {id} — 압력이 음수(가장 낮을 때 {min:0.00} m{(o.Periods > 1 ? " · " + Clock(o, at) : "")})",
                "그 절점까지 물을 보낼 수두가 모자람. 절점의 표고가 공급 수두보다 높거나, 오는 길의 손실이 큼.",
                "① 절점 표고 · 배수지 수두 ② 오는 길의 관경 · 조도 · 닫힌 관 ③ 수요량 확인", "N:" + id));
        if (neg.Count > 30) list.Add(new Issue(1, $"… 압력이 음수인 절점이 {neg.Count - 30}곳 더 있음", "", "View › Query 에서 «Pressure · Below · 0»으로 한꺼번에 고를 수 있음", ""));
        // ── 공급 점과 이어지지 않아 해석에서 뺀 관
        if (s.Built!.Cut.Count > 0)
        {
            int ri = s.Built.Cut[0];
            string tag = ri >= 0 && ri < s.Raw.Pipes.Count ? "X:P" + s.Raw.Pipes[ri].Uid : "";
            list.Add(new Issue(1, $"공급 점과 이어지지 않은 관 {s.Built.Cut.Count:N0}개 — 해석에서 뺌(길이 합 {s.Built.CutLength:N0} m)",
                "배수지 · 탱크에서 물이 닿을 길이 없는 덩어리. 관의 끝이 서로 떨어져 있거나 가운데가 끊김.",
                "File › Import SHP(자료 준비 창)의 [검증 · 보정]으로 끝을 붙이거나, 그 자리에 관을 이어 그림", tag));
        }
        // ── 엔진의 다른 경고(수렴 못 함 · 불안정) — 위에서 못 잡은 것
        foreach (string w in res.Warnings)
        {
            if (w.Contains("EPANET 1 ")) list.Add(new Issue(1, "계산이 끝까지 맞춰지지 않음(불균형)", "정한 횟수(Maximum Trials) 안에 유량 · 수두가 서로 맞지 않음.", "Options › Hydraulics 의 Maximum Trials 를 늘리거나 Accuracy 를 느슨하게", ""));
            else if (w.Contains("EPANET 2 ")) list.Add(new Issue(1, "계산이 불안정할 수 있음", "밸브 · 펌프의 상태가 계산마다 오락가락함.", "밸브 설정 · 체크밸브 · 펌프 곡선을 확인(Options 의 CHECKFREQ · DAMPLIMIT)", ""));
            else if (w.Contains("EPANET 3 ") && s.Built.Cut.Count == 0) list.Add(new Issue(1, "물이 닿지 않는 절점이 있음", "닫힌 관 · 밸브 · 펌프 때문에 수요가 있는 절점이 공급에서 끊김.", "닫힌 관(Initial Status = Closed) · 밸브 상태 · 제어를 확인", ""));
            else if (w.StartsWith("EPANET 4 ", StringComparison.Ordinal) && !list.Any(i => i.Title.StartsWith("펌프", StringComparison.Ordinal)))
            {
                // ★[JACK 1203 «멘트를 누르면 그 지점의 객체나 설정 창을»] 어느 펌프인지 엔진 보고서에서 찾는다 — 못 찾으면 관망의 펌프 전부를 한 줄씩
                var ids = Named(s.Report, "Pump");
                if (ids.Count == 0) ids = net.Pipes.Where(p => p.Kind == "Pump").Select(p => p.Id).ToList();
                foreach (string id in ids.Take(10)) list.Add(new Issue(1, $"펌프 {id} — 필요한 유량 · 양정을 못 냄", "펌프 곡선의 범위를 벗어나 돌고 있음.", "펌프 곡선 · 수요 · 토출 쪽 수두를 확인", "L:" + id));
                if (ids.Count == 0) list.Add(new Issue(1, "펌프가 필요한 유량 · 양정을 못 냄", "펌프 곡선의 범위를 벗어나 돌고 있음.", "펌프 곡선 · 수요 · 토출 쪽 수두를 확인", ""));
            }
            else if (w.StartsWith("EPANET 5 ", StringComparison.Ordinal) && !list.Any(i => i.Title.StartsWith("밸브", StringComparison.Ordinal)))
            {
                var ids = Named(s.Report, "PRV").Concat(Named(s.Report, "PSV")).Concat(Named(s.Report, "FCV")).Concat(Named(s.Report, "Valve")).Distinct().ToList();
                if (ids.Count == 0) ids = net.Pipes.Where(p => p.Kind == "Valve").Select(p => p.Id).ToList();
                foreach (string id in ids.Take(10)) list.Add(new Issue(1, $"밸브 {id} — 설정을 못 맞춤", "밸브를 다 열어도 설정한 유량 · 압력에 못 미침.", "밸브의 Setting · 앞쪽 수두를 확인", "L:" + id));
                if (ids.Count == 0) list.Add(new Issue(1, "밸브가 설정을 못 맞춤", "밸브를 다 열어도 설정한 유량 · 압력에 못 미침.", "밸브의 Setting · 앞쪽 수두를 확인", ""));
            }
            else if (w.StartsWith("EPANET 6 ", StringComparison.Ordinal) && neg.Count == 0) list.Add(new Issue(1, "압력이 음수인 절점이 있음", "물을 보낼 수두가 모자란 곳이 있음.", "View › Query 에서 «Pressure · Below · 0»으로 찾을 것", ""));
            else if (!w.StartsWith("EPANET ", StringComparison.Ordinal)) list.Add(new Issue(2, w, "", "", ""));
        }
        // ── ★[중간 점검 1209] 표고를 0 으로 대신한 절점 · 주인 잃은 값 — 전에는 참고(Level 2)이거나 아예 없어 «Run was successful.» 창이 떴다 → 확인할 것(Level 1)
        var zero = ZeroElev(s);
        if (zero.Count > 0)
            list.Add(new Issue(1, $"표고를 못 읽어 0 으로 푼 절점 {zero.Count:N0}곳",
                // ★[중간 점검 1209 독립 검토 L-8] 지반고를 읽을 곳이 없던 관망(NoGl)이면 까닭을 그대로 — 절점의 9할 넘게 표고가 있으면 서버에서 안 받음(EpaMode.Rebuild 의 skipFetch)
                (s.NoGl ? "지반고를 읽을 곳이 없어(원지반 지표면 · 받아 둔 서버 등고선 · DEM 모두 없음 · 절점의 9할 넘게 표고가 있으면 서버에서 안 받음) 표고 0 으로 해석함 — 표고가 있는 다른 절점과 섞여"
                    : "그 자리의 지반고(지표면 · 서버 등고선 · DEM)를 못 읽어 표고 0 으로 해석함 —")
                + $" 그 절점의 압력이 실제와 크게 다를 수 있음. ({string.Join(", ", zero.Take(8))}{(zero.Count > 8 ? " …" : "")})",
                "속성 창의 Elevation 에 표고를 넣거나, 좌표계 · 지반고를 읽을 곳(원지반 · 서버 · 해외 DEM)을 확인", "N:" + zero[0]));
        if (s.Lost.Count > 0)
            list.Add(new Issue(1, $"넣은 값 {s.Lost.Count:N0}개가 주인을 못 찾음 — 해석에 안 들어감",
                $"값을 넣은 절점 · 관이 지금 관망에 없거나 다른 자리로 옮겨 감(노선을 옮김 · 지움). ({string.Join(", ", s.Lost.Take(8))}{(s.Lost.Count > 8 ? " …" : "")})",
                "그 절점 · 관에 값을 다시 넣음(이름은 Report › Status)", ""));
        // ── 관망을 만들 때의 알림(참고) — 표고 0 알림은 위의 확인할 것과 겹치면 뺀다
        foreach (string n in s.Built.Notes)
        {
            if (zero.Count > 0 && (n.Contains("표고 0", StringComparison.Ordinal) || n.Contains("표고를 0", StringComparison.Ordinal))) continue;
            if (!list.Any(i => i.Title == n)) list.Add(new Issue(2, n, "", "", ""));
        }
        return list;
    }

    /// <summary>
    /// ★[중간 점검 1209] 표고를 못 읽어 0 으로 푼 절점(보이는 이름) — 지반고를 읽을 곳은 있었는데 그 자리만 못 읽었고(NetRepair.Built.NoElev · 안쪽 이름)
    /// 사람이 넣은 표고도 들어가지 않은 수요 절점(Junction). 지반고를 읽을 곳이 아예 없던 관망(모든 절점 0 — EPANET 의 처음 값과 같음)은 전처럼 참고로만 둔다.
    /// ★[중간 점검 1209 독립 검토 L-8] 지반고를 읽을 곳이 없어도(NoGl) 표고가 있는 수요 절점(사람이 넣은 표고 · 종단의 관 끝 높이)이 하나라도 있으면 «섞인 관망» —
    /// 나머지 0 은 EPANET 의 처음 값이 아니라 빠진 값이다(전: NoGl 이면 늘 빈 목록 — 절점의 9할 넘게 표고가 있어 서버에서 안 받은 길(skipFetch)에서 지표면이 없으면
    /// 남은 절점이 표고 0 으로 경고 없이 해석됨) → 그 절점들을 알린다. 모든 수요 절점이 0 인 관망만 전처럼 참고.
    /// </summary>
    internal static List<string> ZeroElev(EpaMode.State s)
    {
        var res = new List<string>();
        var b = s.Built;
        if (b == null || b.NoElev.Count == 0) return res;
        var byId = new Dictionary<string, HydroNode>();
        foreach (var n in b.Net.Nodes) byId.TryAdd(n.Id, n);
        foreach (string inner in b.NoElev)
        {
            string id = s.P.Names.Of(inner);      // 관망을 만든 뒤 보이는 이름으로 바뀌었다(HydroNames.Apply)
            if (!byId.TryGetValue(id, out var n) || n.Kind != HydroNodeKind.Junction) continue;
            if (s.P.Edits.Node(id)?.Elev is double z && Math.Abs(n.Elev - z) < 1e-9) continue;      // 사람이 넣은 표고가 들어감
            res.Add(id);
        }
        // ★[독립 검토 L-8] 지반고를 읽을 곳이 아예 없고 수요 절점이 모두 0(표고가 있는 절점이 하나도 없음) — EPANET 의 처음 값과 같은 관망 → 전처럼 참고로만
        if (s.NoGl && res.Count >= b.Net.Nodes.Count(n => n.Kind == HydroNodeKind.Junction)) res.Clear();
        return res;
    }

    /// <summary>엔진 보고서의 «WARNING: Pump 9 open but …» 줄에서 그 종류의 이름들.</summary>
    private static List<string> Named(string report, string kind)
    {
        var ids = new List<string>();
        foreach (string line in (report ?? "").Split((char)10))
        {
            int k = line.IndexOf("WARNING: " + kind + " ", StringComparison.OrdinalIgnoreCase);
            if (k < 0) continue;
            var t = line[(k + 10 + kind.Length)..].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length > 1 && !ids.Contains(t[0])) ids.Add(t[0]);
        }
        return ids;
    }

    private static string Why(string text) =>
        text.Contains("수원과 이어지지") ? "배수지 · 탱크에서 물이 닿을 길이 없음(끊긴 덩어리)." :
        text.Contains("배수지") ? "물을 대는 점(Reservoir · Tank)이 하나도 없으면 풀 수 없음." :
        text.Contains("관경") ? "관경이 0 이면 흐름을 계산할 수 없음." :
        text.Contains("길이 0") ? "길이가 0 인 관은 손실을 계산할 수 없음." :
        text.Contains("조도") ? "조도(Roughness)가 0 이하면 손실을 계산할 수 없음." :
        text.Contains("양 끝이 같은") ? "시작과 끝이 같은 절점인 관은 흐름이 없음(자리가 겹친 두 끝)." :
        text.Contains("겹침") ? "같은 이름이 둘이면 엔진이 구분하지 못함." :
        text.Contains("펌프") ? "펌프는 곡선(Pump Curve)이나 동력(Power) 가운데 하나가 있어야 함." : "";

    private static string FixOf(string text) =>
        text.Contains("수원과 이어지지") ? "끊긴 자리를 잇거나(자료 준비 창의 [검증 · 보정]) 그 덩어리에 배수지를 둠" :
        text.Contains("배수지") ? "도구줄의 Add Reservoir · Add Tank 로 공급 점을 넣음" :
        text.Contains("관경") ? "속성 창의 *Diameter 에 관경(mm)을 넣음" :
        text.Contains("펌프") ? "속성 창의 Pump Curve(Browser › Curves 에서 만든 곡선)나 Power(kW)를 넣음" :
        text.Contains("겹침") ? "속성 창의 *ID 를 다른 이름으로" : "[위치 보기]로 그 객체를 열어 값을 고침";

    /// <summary>엔진의 영어 오류 글 → 한글 풀이(모르는 것은 원문).</summary>
    private static string Engine(string err)
    {
        if (err.Contains("EPANET 110")) return "엔진이 방정식을 풀지 못함(EPANET 110) — 관망이 끊겨 있거나 값이 지나치게 큼 · 작음.";
        if (err.Contains("EPANET 200")) return "입력 값에 오류가 있음(EPANET 200) — Report › Status 에 어느 줄인지 적혀 있음.";
        if (err.Contains("EPANET 223")) return "절점이 모자람(EPANET 223) — 절점이 둘 이상 있어야 함.";
        if (err.Contains("EPANET 224")) return "물을 대는 점이 없음(EPANET 224) — 배수지나 탱크가 하나 이상 있어야 함.";
        if (err.Contains("EPANET 233")) return "어느 관에도 안 붙은 절점이 있음(EPANET 233).";
        return err;
    }

    private static Window? _w;

    /// <summary>해석 뒤의 알림 창 — 알릴 것이 없으면 «해석 끝» 한 줄만.</summary>
    internal static void Show(EpaMode.State s)
    {
        if (PipeLog.Headless) return;
        var issues = Find(s);
        bool failed = s.Res == null || !s.Res.Ok;
        int warn = issues.Count(i => i.Level <= 1);
        try { _w?.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var ink = EpaBrowser.Ink;
        var sub = new SolidColorBrush(Color.FromRgb(0x5A, 0x62, 0x6A));
        var list = new StackPanel();
        Brush Mark(int level) => new SolidColorBrush(level == 0 ? Color.FromRgb(0xC0, 0x39, 0x2B) : level == 1 ? Color.FromRgb(0xD6, 0x8A, 0x00) : Color.FromRgb(0x8A, 0x93, 0x9B));
        foreach (var it in issues)
        {
            var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
            text.Children.Add(new TextBlock { Text = it.Title, FontWeight = FontWeights.SemiBold, Foreground = ink, TextWrapping = TextWrapping.Wrap });
            if (it.Why.Length > 0) text.Children.Add(new TextBlock { Text = "까닭: " + it.Why, Foreground = sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (it.Fix.Length > 0) text.Children.Add(new TextBlock { Text = "할 일: " + it.Fix, Foreground = sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
            var bar = new Border { Width = 5, Background = Mark(it.Level) };
            DockPanel.SetDock(bar, Dock.Left); row.Children.Add(bar);
            if (it.Tag.Length > 0)
            {
                var go = new Button { Content = "위치 보기", Width = 76, Height = 26, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = "그 객체로 화면을 옮기고 골라 둠" };
                string tag = it.Tag;
                go.Click += (_, _) => Locate(tag);
                DockPanel.SetDock(go, Dock.Right); row.Children.Add(go);
            }
            row.Children.Add(text);
            var card = new Border { Child = row, Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xDC, 0xE0)), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(0, 6, 0, 6) };
            if (it.Tag.Length > 0)
            {
                // 줄 어디를 눌러도 그 객체로 가서 속성 창을 연다
                string ctag = it.Tag;
                card.Cursor = System.Windows.Input.Cursors.Hand; card.ToolTip = "누르면 그 객체로 가서 속성 창을 엶";
                card.MouseLeftButtonUp += (_, _) => Locate(ctag);
            }
            list.Children.Add(card);
        }
        string head = failed ? "해석을 못 했습니다 — 아래를 고친 뒤 다시 Run" : warn == 0 ? "해석이 끝났습니다 — 알릴 것 없음" : $"해석은 끝났습니다 — 확인할 것 {warn}가지";
        var headText = new TextBlock { Text = head, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = failed ? Mark(0) : warn > 0 ? Mark(1) : ink, Margin = new Thickness(0, 0, 0, 4) };
        var note = new TextBlock { Text = failed ? "" : warn > 0 ? "오류가 아니라 해석 결과에서 눈여겨볼 곳입니다. 결과 값은 그대로 볼 수 있습니다." : "", Foreground = sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var close = new Button { Content = "닫기", Width = 76, Height = 26, IsCancel = true, IsDefault = true };
        var report = new Button { Content = "엔진 보고서(원문)", Width = 130, Height = 26, Margin = new Thickness(0, 0, 6, 0), ToolTip = "EPANET 엔진이 쓴 Status Report 의 원문" };
        report.Click += (_, _) => EpaTextWindow.View("Status Report", s.Report.Length > 0 ? s.Report : "보고서 없음");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { report, close } };
        var root = new DockPanel { Margin = new Thickness(12) };
        var top = new StackPanel(); top.Children.Add(headText); if (note.Text.Length > 0) top.Children.Add(note);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 460 });
        _w = new Window
        {
            Title = "해석 결과 알림", Width = 620, SizeToContent = SizeToContent.Height, MaxHeight = 640, ShowInTaskbar = false, FontSize = 12.5, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)), Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        close.Click += (_, _) => _w.Close();
        // 띄운 채 [위치 보기]를 눌러 가며 볼 수 있게(모형을 가리지 않는 창)
        EpaStyle.ShowModeless(_w);
    }

    private static void Locate(string tag)
    {
        try
        {
            EpaMode.GoTo(tag);
            if (!tag.StartsWith("X:", StringComparison.Ordinal)) { EpaMode.SelectInBrowser(tag); EpaProps.Show(tag); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 위치 보기 — " + ex.Message); }
    }

    internal static void Close() { try { _w?.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
}
