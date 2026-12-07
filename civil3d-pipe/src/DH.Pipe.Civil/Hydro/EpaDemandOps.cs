using System.Globalization;
using System.IO;
using System.Text;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[0.72 · JACK 1206 «INP 작성기 자체를 없애고 도킹 팝업창에서 … 바로 작도 및 수요량 배분 · 누수량 검토 · 패턴 만들기»]
/// 도킹 칸 «수요 · 누수 · 패턴» 카드의 셈 — 창의 미리 계산과 명령의 넣기가 같은 함수를 쓴다(값 = 사전 «키 → 글»).
/// 셈은 엔진(DH.Pipe.Core.Hydro.Analysis)이 하고, 여기는 값 읽기 · 요약 글 · 관 자료(HydroProject)에 넣기만.
///   · 수요 = 절점의 «넣은 값»(HydroEdits.NodeEdit.Demand · L/s · 자리 지문) — EPANET 에서 넣은 수요와 같은 자리
///   · 누수 = 절점 emitter(LeakSplit.ApplyAll → KeepInEdits) · 지수 = 옵션 «Emitter Exponent»
///   · 패턴 = 이 도면의 패턴 목록에 더함(이름이 겹치면 번호)
/// Plan.Apply 는 관 자료를 고치기만 한다 — 저장 · 다시 보내기는 명령이.
/// </summary>
internal static class EpaDemandOps
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>미리 계산 한 벌 — 요약 한 줄 · 알림 · 넣을 수 있는가 · 넣기(돌려줌 = 넣은 뒤 알림).</summary>
    internal sealed record Plan(string Text, List<string> Notes, bool Ok, Func<List<string>>? Apply);

    private static Plan No(string why, IEnumerable<string>? notes = null) => new(why, (notes ?? Array.Empty<string>()).ToList(), false, null);
    private static double? Num(IReadOnlyDictionary<string, string> v, string key) => EpaFormWindow.Num(v, key);
    private static string Str(IReadOnlyDictionary<string, string> v, string key, string fallback = "") => v.TryGetValue(key, out var t) && t.Trim().Length > 0 ? t.Trim() : fallback;
    private static string F(double x, string fmt = "0.###") => x.ToString(fmt, Inv);

    // ───────────────────────────────────────────────────────── 수요 배분
    /// <summary>
    /// 수요 배분 — method = length(관 길이 비례 · total L/s) | plan(계획 급수량 · daily ㎥/일 × share % × peak) · mind / maxd = 받을 관의 관경 범위(mm) ·
    /// mode = replace(모든 접합점 — 몫이 없는 절점은 0) | add(지금 수요에 더함).
    /// </summary>
    internal static Plan Demand(HydroNet net, HydroProject p, IReadOnlyDictionary<string, string> v)
    {
        string method = Str(v, "method", "length");
        bool add = Str(v, "mode", "replace") == "add";
        double mind = Num(v, "mind") ?? 0, maxd = Num(v, "maxd") is double mx && mx > 0 ? mx : double.PositiveInfinity;
        if (mind > maxd) return No("관경 범위가 거꾸로 — 작은 값 ≤ 큰 값");
        var filter = new PipeFilter(null, mind, maxd);
        DemandSplitResult r;
        if (method == "plan")
        {
            if (Num(v, "daily") is not double daily) return No("일최대급수량(㎥/일)을 넣을 것");
            r = DemandSplit.ByPlan(net, daily, (Num(v, "share") ?? 100) / 100.0, Num(v, "peak") ?? 1, filter);
        }
        else
        {
            if (Num(v, "total") is not double total) return No("총 수요(L/s)를 넣을 것");
            r = DemandSplit.ByLength(net, total, filter);
        }
        var notes = new List<string>(r.Warnings);
        if (r.NodeLps.Count == 0) return No(notes.Count > 0 ? notes[0] : "나눌 관 없음(관경 범위 · 관망 확인)", notes.Skip(1));
        var junc = net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction).ToList();
        double before = junc.Sum(n => n.Demand);
        double after = add ? before + r.OutputLps : r.OutputLps;
        if (!r.Balanced) notes.Add($"합이 안 맞음(차 {F(r.Gap, "0.######")} L/s) — 관망 확인");
        if (!add && before > 1e-9) notes.Add($"바꾸기 — 지금 접합점 수요(합 {F(before)} L/s · 계량기 · EPANET 에서 넣은 값 포함)는 이 값으로 갈음");
        notes.Add("넣은 절점은 «넣은 값»이 됨 — 그 뒤 [수요 넣기(계량기)]로 고친 사용량은 이 절점에 안 들어감(다시 배분하거나 EPANET 에서 고침)");      // ★[검토 1207 M3]
        string text = $"{r.Method} — 총 {F(r.InputLps)} L/s({F(r.InputLps * DemandSplit.M3dPerLps, "#,0.#")} ㎥/일) → 접합점 {r.NodeLps.Count:N0}곳"
            + (r.LostLps > 1e-9 ? $" · 못 나눈 양 {F(r.LostLps)} L/s" : "")
            + $" · 수요 합 {F(before)} → {F(after)} L/s";
        return new Plan(text, notes, true, () =>
        {
            int put = 0, stale = 0;
            foreach (var n in junc)
            {
                double share = r.NodeLps.TryGetValue(n.Id, out double q) ? q : 0;
                double want = add ? n.Demand + share : share;
                if (Math.Abs(want - n.Demand) <= 1e-12) continue;
                // ★[검토 1207 M2] 그 이름의 옛 값이 다른 자리(0.5 m 넘게)를 가리키면 주인 잃은 값 — 옛 표고 · 그 밖 칸을 이 절점에 붙이지 않고 새 값으로 바꿔 끼움
                if (p.Edits.Nodes.TryGetValue(n.Id, out var e) && e.At.Length > 0 && HydroEdits.ParseAt(e.At) is { Count: 1 } at0
                    && (Math.Abs(at0[0].X - n.X) > 0.5 || Math.Abs(at0[0].Y - n.Y) > 0.5)) { e = null; stale++; }
                if (e == null) p.Edits.Nodes[n.Id] = e = new HydroEdits.NodeEdit();
                e.Demand = want;
                e.At = HydroEdits.AtText((n.X, n.Y));
                n.Demand = want;
                put++;
            }
            var done = new List<string> { $"수요 배분({r.Method} · {(add ? "더하기" : "바꾸기")}) — 접합점 {put:N0}곳 · 수요 합 {F(before)} → {F(after)} L/s" };
            if (stale > 0) done.Add($"다른 자리를 가리키던 옛 넣은 값 {stale}곳은 버리고 새로 넣음");
            return done;
        });
    }

    // ───────────────────────────────────────────────────────── 누수 배분
    /// <summary>
    /// 누수 배분 — method = uniform(일괄 · total ㎥/일 ÷ 접합점 수) | background(배경누수 BABE · icf · conn 총 급수전 수 · inhouse 총 옥내관 km) | clear(넣은 누수 지우기) ·
    /// n1 = 수압-누수 지수 · avgp = 평균 수압(m — 비우면 받은 해석 결과의 평균). press = 받은 해석 결과의 절점 수압(m · 없으면 null).
    /// </summary>
    internal static Plan Leak(HydroNet net, HydroProject p, IReadOnlyDictionary<string, string> v, IReadOnlyDictionary<string, double>? press)
    {
        string method = Str(v, "method", "uniform");
        double n1 = Num(v, "n1") ?? 1.0;
        if (!(n1 > 0)) return No("N1 은 0 보다 커야 함(처음 값 1.0)");
        var pos = press?.Values.Where(x => x > 0 && double.IsFinite(x)).ToList() ?? new List<double>();
        double? avg = Num(v, "avgp") is double a && a > 0 ? a : pos.Count > 0 ? pos.Average() : null;
        string pText = avg is double av ? $"기준 수압 평균 {F(av, "0.#")} m({(Num(v, "avgp") is double a1 && a1 > 0 ? "넣은 값" : "받은 해석 결과")})" : "기준 수압 없음";
        int marked = net.Nodes.Count(n => n.Props.ContainsKey(LeakSplit.LeakMark));

        if (method == "clear")
        {
            if (marked == 0) return No("넣은 누수 emitter 없음");
            return new Plan($"누수 지우기 — 누수 emitter {marked:N0}곳을 뺌(소화전 등 표식 없는 emitter 는 그대로)", new List<string>(), true, () =>
            {
                var notes = LeakSplit.ApplyAll(net, n1, new BackgroundLeakResult { N1 = n1 }, new LeakEmitterResult { N1 = n1 }, new LeakEmitterResult { N1 = n1 });
                notes.AddRange(LeakSplit.KeepInEdits(net, p.Edits));
                notes.Insert(0, $"누수 지우기 — {marked:N0}곳");
                return notes;
            });
        }
        if (method == "background")
        {
            double icf = Num(v, "icf") ?? 2.0;
            if (!(icf > 0)) return No("ICF 는 0 보다 커야 함(처음 값 2.0)");
            var input = new BackgroundLeakInput { Icf = icf, N1 = n1, TotalConnections = Math.Max(0, Num(v, "conn") ?? 0), TotalInhouseKm = Math.Max(0, Num(v, "inhouse") ?? 0), AvgPressureM = avg };
            var bg = LeakSplit.Background(net, input);
            var notes = new List<string>(bg.Warnings);
            if (bg.NodeEmitter.Count == 0) return No(notes.Count > 0 ? notes[0] : "넣을 곳 없음(관망 확인)", notes.Skip(1));
            if (avg == null) notes.Add("기준 수압 없음 — 예상 누수량은 못 냄(해석 뒤 다시 보면 나옴) · N1 이 1 이 아니면 평균 수압을 넣을 것");
            if (marked > 0) notes.Add($"앞서 넣은 배경누수는 이 값으로 갈음(다른 갈래 — 일괄 · 파열 — 는 그대로)");
            string text = $"배경누수(BABE · ICF {F(icf)}) — ΣC {F(bg.SumLpdPerM, "#,0.#")} L/일/m"
                + (bg.ExpectedM3PerDay is double m3 ? $" · {pText} 에서 {F(m3, "#,0.##")} ㎥/일" : "")
                + $" → 접합점 {bg.NodeEmitter.Count:N0}곳 emitter(지수 {F(n1)})";
            return new Plan(text, notes, true, () =>
            {
                var done = LeakSplit.ApplyAll(net, n1, background: bg, refPressureM: press, avgPressureM: avg);
                done.AddRange(LeakSplit.KeepInEdits(net, p.Edits));
                done.Insert(0, text);
                return done;
            });
        }
        {
            if (Num(v, "total") is not double total) return No("총누수량(㎥/일)을 넣을 것");
            if (avg == null) return No("기준 수압 없음 → [해석 돌리기] 뒤에 · 또는 평균 수압(m)을 넣을 것", new[] { "emitter 계수 C = 누수량 ÷ 수압^N1 — 수압이 있어야 셈" });
            // ★[검토 1207 L8] 관이 붙은 접합점만(연동 중 관망에는 관이 안 붙은 외톨이 절점도 들어 있음)
            var piped = new HashSet<string>(net.Pipes.SelectMany(q => new[] { q.From, q.To }));
            var leak = LeakSplit.Uniform(net, total, piped);
            var em = LeakSplit.ToEmitters(leak, n1, press, avg);
            var notes = new List<string>(leak.Warnings.Concat(em.Warnings));
            if (em.NodeEmitter.Count == 0) return No(notes.Count > 0 ? notes[0] : "넣을 곳 없음(접합점 · 수압 확인)", notes.Skip(1));
            if (marked > 0) notes.Add("앞서 넣은 일괄 누수는 이 값으로 갈음(다른 갈래 — 배경 · 파열 — 는 그대로)");
            string text = $"일괄 — 총누수 {F(total, "#,0.##")} ㎥/일({F(leak.InputLps)} L/s) → 접합점 {em.NodeEmitter.Count:N0}곳 emitter(지수 {F(n1)}) · {pText}"
                + (em.LostLps > 1e-9 ? $" · 못 바꾼 양 {F(em.LostLps)} L/s" : "");
            return new Plan(text, notes, true, () =>
            {
                var done = LeakSplit.ApplyAll(net, n1, uniform: em, refPressureM: press, avgPressureM: avg);
                done.AddRange(LeakSplit.KeepInEdits(net, p.Edits));
                done.Insert(0, text);
                return done;
            });
        }
    }

    // ───────────────────────────────────────────────────────── 패턴 만들기
    /// <summary>
    /// 패턴 만들기 — file = 유량계 기록(CSV «시각, 유량») · nightuse = 야간사용량(유량과 같은 단위) · n1 · days = all | weekday | weekend ·
    /// from / to = 야간 창(시 · 처음 값 0 ~ 5) · prefix = 패턴 이름 앞붙임 · leakpat = 1 이면 누수 패턴도 · base = 1 이면 사용량 패턴을 기본 패턴으로.
    /// </summary>
    internal static Plan Pattern(HydroNet net, HydroProject p, IReadOnlyDictionary<string, string> v)
    {
        string file = Str(v, "file");
        if (file.Length == 0) return No("유량계 기록 파일(CSV)을 고를 것", new[] { "줄마다 «시각, 유량» — 예: 2026-11-03 01:15, 12.3 · 1분 ~ 1시간 간격 · 여러 날이면 날 평균" });
        if (!File.Exists(file)) return No("파일 없음 — " + file);
        string text;
        try { text = ReadText(file); }
        catch (System.Exception ex) { return No("파일을 못 읽음 — " + ex.Message); }
        var notes = new List<string>();
        var series = PatternMaker.ReadSeries(text, notes);
        if (series.Count == 0) return No(notes.Count > 0 ? notes[^1] : "읽은 기록 없음", notes.Take(Math.Max(0, notes.Count - 1)));
        var days = Str(v, "days", "all") switch { "weekday" => DayKind.Weekday, "weekend" => DayKind.Weekend, _ => DayKind.All };
        var hm = PatternMaker.HourlyMeans(series, days);
        if (hm.Days == 0) return No(days == DayKind.All ? "읽은 기록 없음" : "고른 날(평일 / 주말)의 기록 없음", notes);
        int from = (int)Math.Clamp(Num(v, "from") ?? 0, 0, 23), to = (int)Math.Clamp(Num(v, "to") ?? 5, 0, 23);
        double n1 = Num(v, "n1") is double x && x > 0 ? x : 1.0;
        var r = PatternMaker.Make(hm.Values, null, Math.Max(0, Num(v, "nightuse") ?? 0), n1, from, to);
        notes.AddRange(hm.Warnings); notes.AddRange(r.Warnings);
        int peakH = Array.IndexOf(r.UseFactor, r.UseFactor.Max());
        string sum = $"기록 {series.Count:N0}개 · {hm.Days}일 평균 → 야간최소유량 {F(r.Mnf)}({r.MnfHour}시) − 야간사용량 {F(r.NightUse)} = 야간누수 {F(r.L0)}"
            + $" · 사용량 계수 {F(r.UseFactor.Min(), "0.00")} ~ {F(r.UseFactor.Max(), "0.00")}(최대 {peakH}시)";
        bool leakPat = Str(v, "leakpat") == "1", asBase = Str(v, "base") == "1";
        return new Plan(sum, notes, true, () =>
        {
            var (sup, use, leak) = PatternMaker.ToPatterns(r, Str(v, "prefix"), net);
            p.Patterns.Add(sup); p.Patterns.Add(use);
            if (leakPat) p.Patterns.Add(leak);
            var done = new List<string> { $"패턴 만들기 — «{sup.Id}»(공급) · «{use.Id}»(사용){(leakPat ? $" · «{leak.Id}»(누수)" : "")} 더함 · EPANET 의 Patterns · 절점의 Demand Pattern 에서 고름" };
            // ★[검토 1207 H1] 열쇠 = «Default Pattern»(INP · 받기 · 속성 창이 읽는 것)
            if (asBase) { p.Hydro.Extra["Default Pattern"] = use.Id; done.Add($"기본 패턴 = «{use.Id}»(패턴을 안 고른 절점 모두)"); }
            done.Add(sum);
            return done;
        });
    }

    /// <summary>글 파일 읽기 — UTF-8(BOM · 엄격히 풀리면) 아니면 한글 윈도 글자표(CP949 — 엑셀이 쓴 CSV).</summary>
    internal static string ReadText(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(raw); }
        catch (DecoderFallbackException) { return HydroRunner.InpEncoding().GetString(raw); }
    }

    /// <summary>받은 해석 결과(.out)의 접합점 수압(m · 보고 시각 평균) — 못 읽으면 null.</summary>
    internal static Dictionary<string, double>? PressureOf(string? outPath, HydroNet net)
    {
        if (string.IsNullOrEmpty(outPath) || !File.Exists(outPath)) return null;
        try
        {
            var o = EpaOutFile.Read(outPath);
            if (o.Periods <= 0) return null;
            double k = o.PressureUnits switch { 0 => 0.70307, 1 => 0.101972, _ => 1.0 };      // psi · kPa → m
            var res = new Dictionary<string, double>();
            foreach (var n in net.Nodes)
            {
                if (n.Kind != HydroNodeKind.Junction) continue;
                int i = o.NodeIndex(n.Id);
                if (i < 0) continue;
                double s = 0;
                for (int t = 0; t < o.Periods; t++) s += o.Node(t, EpaOutFile.NPressure, i);
                res[n.Id] = s / o.Periods * k;
            }
            return res.Count > 0 ? res : null;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 결과 수압 읽기 못 함 — " + ex.Message); return null; }
    }

    // ───────────────────────────────────────────────────────── 창의 칸
    internal static EpaFormWindow.Field[] DemandFields() => new[]
    {
        new EpaFormWindow.Field("method", "방식", EpaFormWindow.Kind.Choice, "length", Options: new[] { ("length", "관 길이 비례"), ("plan", "계획 급수량 × 비율") }),
        new EpaFormWindow.Field("total", "총 수요", EpaFormWindow.Kind.Number, "", "L/s", "이 관망이 맡는 총 수요(L/s) — 1 L/s = 86.4 ㎥/일", When: "method=length"),
        new EpaFormWindow.Field("daily", "일최대급수량", EpaFormWindow.Kind.Number, "", "㎥/일", "계획 일최대급수량", When: "method=plan"),
        new EpaFormWindow.Field("share", "이 관망의 몫", EpaFormWindow.Kind.Number, "100", "%", "계획 급수량 가운데 이 관망이 맡는 비율", When: "method=plan"),
        new EpaFormWindow.Field("peak", "시간계수(첨두)", EpaFormWindow.Kind.Number, "1", "배", "시간최대 ÷ 일최대 — 설계기준대로 실적 · 유사지역으로 정함(1 = 안 곱함)", When: "method=plan"),
        new EpaFormWindow.Field("mind", "받을 관경(작은 쪽)", EpaFormWindow.Kind.Number, "", "mm 이상", "비우면 모든 관 — 송수관처럼 급수를 안 받는 큰 관을 빼려면 범위를 넣음"),
        new EpaFormWindow.Field("maxd", "받을 관경(큰 쪽)", EpaFormWindow.Kind.Number, "", "mm 이하", "비우면 모든 관"),
        new EpaFormWindow.Field("mode", "넣는 방법", EpaFormWindow.Kind.Choice, "replace", Options: new[] { ("replace", "바꾸기(몫 없는 절점은 0)"), ("add", "더하기(지금 수요에 더함)") }),
    };

    internal static EpaFormWindow.Field[] LeakFields(bool hasResult) => new[]
    {
        new EpaFormWindow.Field("method", "방식", EpaFormWindow.Kind.Choice, "uniform", Options: new[] { ("uniform", "일괄(총누수 ÷ 접합점 수)"), ("background", "배경누수(BABE)"), ("clear", "넣은 누수 지우기") }),
        new EpaFormWindow.Field("total", "총누수량", EpaFormWindow.Kind.Number, "", "㎥/일", "무수수량 가운데 누수로 보는 양(㎥/일)", When: "method=uniform"),
        new EpaFormWindow.Field("icf", "시설상태계수 ICF", EpaFormWindow.Kind.Number, "2", "", "수압하강시험을 못 하면 2.0(가이드북 07장)", When: "method=background"),
        new EpaFormWindow.Field("conn", "총 급수전 수", EpaFormWindow.Kind.Number, "", "전", "관 길이 비로 관마다 나눔 · 비우면 0", When: "method=background"),
        new EpaFormWindow.Field("inhouse", "총 옥내관 길이", EpaFormWindow.Kind.Number, "", "km", "계량기 뒤 옥내관 — 비우면 급수전 × 4 m", When: "method=background"),
        new EpaFormWindow.Field("n1", "수압-누수 지수 N1", EpaFormWindow.Kind.Number, "1", "", "실험값이 없으면 1.0 — EPANET 의 Emitter Exponent", When: "method=uniform|method=background"),
        new EpaFormWindow.Field("avgp", "평균 수압", EpaFormWindow.Kind.Number, "", "m", hasResult ? "비우면 받은 해석 결과의 절점 수압을 씀" : "받은 해석 결과가 없음 — 넣거나 [해석 돌리기] 뒤에", When: "method=uniform|method=background"),
    };

    internal static EpaFormWindow.Field[] PatternFields() => new[]
    {
        new EpaFormWindow.Field("file", "유량계 기록(CSV)", EpaFormWindow.Kind.File, "", Tip: "줄마다 «시각, 유량» — 예: 2026-11-03 01:15, 12.3", Filter: "유량 기록 (*.csv;*.txt)|*.csv;*.txt|모든 파일 (*.*)|*.*"),
        new EpaFormWindow.Field("days", "쓸 날", EpaFormWindow.Kind.Choice, "all", Options: new[] { ("all", "모든 날"), ("weekday", "평일(월 ~ 금)"), ("weekend", "주말(토 · 일)") }),
        new EpaFormWindow.Field("nightuse", "야간사용량", EpaFormWindow.Kind.Number, "0", "유량 단위", "야간최소유량 시각의 실제 사용량(유량과 같은 단위) — 야간누수 = 야간최소유량 − 야간사용량"),
        new EpaFormWindow.Field("from", "야간 창(부터)", EpaFormWindow.Kind.Number, "0", "시", "야간최소유량을 찾는 시간대"),
        new EpaFormWindow.Field("to", "야간 창(까지)", EpaFormWindow.Kind.Number, "5", "시", "야간최소유량을 찾는 시간대"),
        new EpaFormWindow.Field("prefix", "패턴 이름 앞붙임", EpaFormWindow.Kind.Text, "", Tip: "비우면 SUPPLY · USE · LEAK — 블록 이름 등을 붙이면 «이름_USE»"),
        new EpaFormWindow.Field("base", "사용량 패턴을 기본 패턴으로(패턴을 안 고른 절점 모두)", EpaFormWindow.Kind.Check, "1"),
        new EpaFormWindow.Field("leakpat", "누수 패턴도 더함(누수를 emitter 로 넣었으면 필요 없음)", EpaFormWindow.Kind.Check, "0"),
    };
}
