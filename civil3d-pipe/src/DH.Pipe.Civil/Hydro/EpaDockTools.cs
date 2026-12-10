using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1206 «EPANET과 캐드 연동사이에서 할수있는 기능들을 여기 도킹팝업창에 버튼으로»] 도킹 칸 단추들의 도면 쪽 일 —
/// 받은 결과(시각 고르기 · 다시 판정 · 넘는 곳 목록) · 범례 · EPANET 없을 때의 엔진 해석 · 관망 점검 목록 · 찾기 자리 · 관망 범위 · INP 만들기(보낸 연동은 그대로).
/// 명령(PipeCommands.EpaDockTools)이 부른다. 목록 · 마지막 알림은 칸이 1초마다 읽는다.
/// </summary>
internal static class EpaDockTools
{
    // ───────────────────────────────────────────────────────── 알림
    /// <summary>마지막 알림(칸 · 시험이 읽음).</summary>
    internal static string Last { get; private set; } = "";

    /// <summary>명령 줄 · 도킹 칸 띠 · 칸의 마지막 알림에 같은 글.</summary>
    internal static void Tell(string text)
    {
        Last = text;
        Commands.PipeCommands.Say(text);
        if (!PipeLog.Headless) EpaDock.Status(text);
    }

    /// <summary>칸의 띠 · 마지막 알림에만(명령 줄에는 안 적음) — 연동이 저절로 부르는 그리기(EPANET 재생 중 0.3초마다)가 명령 줄을 채우지 않게.</summary>
    internal static void Note(string text)
    {
        Last = text;
        if (!PipeLog.Headless) EpaDock.Status(text);
    }

    /// <summary>못 함 — 칸의 띠 · 마지막 알림에(명령 줄 알림은 명령 감싸기가).</summary>
    internal static void Refused(string why)
    {
        Last = "못 함 — " + why;
        if (!PipeLog.Headless) EpaDock.Status(Last);
    }

    /// <summary>같은 도면 자료인가 — 감싸개(managed wrapper)는 부를 때마다 새것일 수 있어 속 주소로 견준다(닫힌 도면 = 아님).</summary>
    internal static bool SameDb(Database? a, Database? b) => a != null && b != null && !a.IsDisposed && !b.IsDisposed && a.UnmanagedObject == b.UnmanagedObject;

    /// <summary>시험용 — 마지막 알림 비우기.</summary>
    internal static void ClearLast() => Last = "";

    // ───────────────────────────────────────────────────────── 받은 결과
    /// <summary>지금 그린 시각(보고 시각 번호) — -1 = 시각마다 가장 나쁜 값. 새 결과를 받으면 -1 로(EpaDock.PutRun).</summary>
    internal static int Shown { get; set; } = -1;

    /// <summary>이 도면 · 지금 보낸 관망의 결과(EPANET 해석 · 엔진 해석) — 없거나 지난 것이면 null.</summary>
    internal static EpaDock.Run? Result(Document? doc)
    {
        var r = EpaDock.Latest; var cur = EpaDockLink.Cur;
        return r != null && cur != null && doc != null && ReferenceEquals(EpaDockLink.Doc, doc) && r.Token == cur.Token && File.Exists(r.Out) ? r : null;
    }

    /// <summary>결과는 받았는데 그 뒤 관망을 다시 보냄(표식이 바뀜).</summary>
    internal static bool Stale(Document? doc) => EpaDock.Latest is { } r && EpaDockLink.Cur is { } cur && doc != null && ReferenceEquals(EpaDockLink.Doc, doc) && r.Token != cur.Token;

    /// <summary>결과가 없을 때의 알림(단추 까닭과 같은 말).</summary>
    internal static string NoResult(Document doc)
        => EpaDockLink.Doc != null && !ReferenceEquals(EpaDockLink.Doc, doc) ? "결과는 연동 중인 다른 도면의 것 — 그 도면에서"
            : Stale(doc) ? "결과가 지난 것(그 뒤 관망을 다시 보냄) → [해석 돌리기]" : "결과 없음 → [해석 돌리기]";

    private static (string Path, int Periods, int Start, int Step, int Stat) _times = ("", 0, 0, 0, 0);

    /// <summary>결과 파일의 보고 시각 수 · 처음 시각 · 간격(초) — 머리 · 꼬리만 읽음(큰 결과도 칸이 1초마다 물어봄).</summary>
    internal static (int Periods, int Start, int Step) Times(string outPath)
    {
        if (_times.Path == outPath) return (_times.Periods, _times.Start, _times.Step);
        int periods = 0, start = 0, step = 0, stat = 0;
        try
        {
            using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new BinaryReader(fs);
            if (fs.Length >= 72)
            {
                fs.Seek(44, SeekOrigin.Begin); stat = r.ReadInt32();      // 12번째 정수 = 시간 통계(0 없음 · 1 평균 · 2 최소 · 3 최대 · 4 범위)
                start = r.ReadInt32(); step = r.ReadInt32();      // EPANET 결과 파일 머리의 13 · 14번째 정수(보고 시작 · 간격)
                fs.Seek(-12, SeekOrigin.End); periods = r.ReadInt32();
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (periods > 0) _times = (outPath, periods, start, step, stat);      // 못 읽었으면(쓰는 중 · 잠김) 다음에 다시(검토 1206)
        return (periods, start, step);
    }

    /// <summary>결과 파일의 시간 통계 표시(0 없음 · 1 평균 · 2 최소 · 3 최대 · 4 범위) — ★[검토 0.71 P] 보고 시각 1개라도 정상 상태가 아닐 수 있음.</summary>
    internal static int Stat(string outPath) { Times(outPath); return _times.Path == outPath ? _times.Stat : 0; }

    /// <summary>그린 시각의 글 — «정상 상태» · «시간 평균(통계)» · «가장 나쁜 값(25시각 중)» · «3:00».</summary>
    internal static string TimeLabel(int shown, int periods, int start, int step, int stat = 0)
        => periods <= 1 ? stat switch
            {
                1 => "시간 평균(통계 — 보고 시각 1개)", 2 => "시간 최소(통계 — 보고 시각 1개)", 3 => "시간 최대(통계 — 보고 시각 1개)",
                4 => "시간 범위(최대 − 최소 · 통계 — 보고 시각 1개)", _ => "정상 상태(보고 시각 1개)",
            }
            : shown < 0 ? $"가장 나쁜 값({periods}시각 중)" : "시각 " + EpaDockPlan.Clock(start + shown * step);

    // ───────────────────────────────────────────────────────── 시각 맞추기(TIME k)
    //   ★[시각 맞추기 1206] 칸에서 고른 시각을 EPANET 에도 · EPANET 에서 바꾼 시각을 칸 · 도면에도. k = 결과 파일의 보고 시각 차례(0 = 첫 보고 시각)
    //   = Shown · DHEPADOCKDRAW period 와 같은 수 = EPANET Browser 시각 목록 차례(CurrentPeriod — 같은 결과 파일의 보고 시각을 차례로 늘어놓음) → 바꾸지 않고 보낸다.
    //   메아리 막기: EPANET 에서 온 시각은 DHEPADOCKTIME 으로 그려 다시 안 보냄 · EPANET 도 받은 것을 다시 안 보냄 · 칸이 시간 고르기를 옮길 때는 보내기 대기를 멈춤.
    //   ★[검토 0.71 B] EPANET 에서 온 시각 그리기 = 되풀이 기록 · 되돌리기 표시 · REGEN 없는 따로 명령 · 한 번에 하나만 보내고 돌 때 받아 둔 마지막 시각만(재생 중 솎아내기).

    /// <summary>EPANET 이 «TIME k»를 아는가 — 통로의 CAPS 글로 안다(옛 exe = 안 보냄). EPANET 을 새로 켜면 false 로(TimeReset).</summary>
    internal static bool TimeCap { get; set; }
    /// <summary>통로 보내기(1 받음 · 0 거절 · -1 바쁨) — 도킹 창이 건다. 자가 시험은 흉내로 바꿔 끼운다.</summary>
    internal static Func<string, int>? TimeWire { get; set; }
    /// <summary>바빠서 못 보낸 시각(-1 = 없음) — 0.5초마다 다시(3초까지 · TimeRetry).</summary>
    internal static int TimeOwe { get; private set; } = -1;
    private static DateTime _timeOweAt;
    /// <summary>EPANET 에서 받아 두고 아직 못 그린 시각(-1 = 없음) — 캐드가 한가할 때 그린다(TimeDue).</summary>
    internal static int TimeWant { get; private set; } = -1;
    /// <summary>지금 그린 시각을 EPANET 에서 골랐는가(DHEPADOCKTIME) — 칸이 따라 옮길 때 고르던 것의 보내기 대기를 멈춤.</summary>
    internal static bool ShownByEpa { get; set; }
    /// <summary>그리기 명령(DHEPADOCKTIME)을 보냈고 아직 안 돎 — 그동안은 더 안 보냄(묻혔으면 3초 뒤 다시).</summary>
    private static DateTime _timeAskedAt = DateTime.MinValue;

    /// <summary>통로 CAPS 글 → TIME 을 아는가.</summary>
    internal static void Caps(string caps) => TimeCap = (" " + caps + " ").Contains(" TIME ");

    /// <summary>EPANET 을 새로 켤 때 — 앞 프로세스의 것을 버림.</summary>
    internal static void TimeReset() { TimeCap = false; TimeOwe = -1; TimeWant = -1; _timeAskedAt = DateTime.MinValue; }

    /// <summary>
    /// 받아 둔 EPANET 시각을 그릴 명령(DHEPADOCKTIME)을 지금 보낼까 — 받아 둔 시각이 있고 · 결과 반영(APPLY)이 안 남았고 · 보낸 명령이 아직 안 돌았으면 안 보냄(하나만).
    /// 그 명령은 돌 때 받아 둔 마지막 시각을 그린다 → EPANET 재생으로 0.3초마다 와도 캐드는 그릴 수 있는 만큼만 · 늘 마지막 시각.
    /// </summary>
    internal static bool TimeAsk()
    {
        if (TimeWant < 0 || EpaDock.HasRun) return false;
        if ((DateTime.UtcNow - _timeAskedAt).TotalSeconds < 3) return false;
        _timeAskedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>캐드에서 고른 시각을 EPANET 에(«TIME k»). 가장 나쁜 값(-1)은 EPANET 에 없어 안 보냄 · CAPS 에 TIME 이 없으면 안 보냄. 돌려줌 = 받았는가.</summary>
    internal static bool SendTime(int k)
    {
        TimeOwe = -1;
        if (k < 0 || !TimeCap || TimeWire is not { } wire) return false;
        int r = wire("TIME " + k.ToString(CultureInfo.InvariantCulture));
        if (r == -1) { TimeOwe = k; _timeOweAt = DateTime.UtcNow; }
        return r == 1;
    }

    /// <summary>바빠서 못 보낸 시각을 다시(도킹 창이 0.5초마다) — 첫 시도로부터 3초가 지나면 그만.</summary>
    internal static void TimeRetry()
    {
        if (TimeOwe < 0) return;
        if ((DateTime.UtcNow - _timeOweAt).TotalSeconds > 3) { TimeOwe = -1; return; }
        DateTime at = _timeOweAt;
        SendTime(TimeOwe);
        if (TimeOwe >= 0) _timeOweAt = at;
    }

    /// <summary>EPANET → 캐드 «TIME k»: 받아 둔다(그리기는 한가할 때). 못 보낸 캐드 시각은 버림(EPANET 에서 고른 것이 나중). 돌려줌 = 알아들었는가.</summary>
    internal static bool TimeIn(string arg)
    {
        if (!int.TryParse(arg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) || k < 0) return false;
        TimeWant = k; TimeOwe = -1;
        return true;
    }

    /// <summary>
    /// 받아 둔 EPANET 시각 → 지금 그릴 차례(그리고 비움) · 아니면 -1. 결과 반영(DHEPADOCKAPPLY)이 남았으면 기다림(그 뒤에 그림).
    /// 연동 도면이 앞이 아니거나 · 결과가 없거나 · 차례가 이 결과의 시각 수를 넘으면 버림(기록만).
    /// </summary>
    internal static int TimeDue(Document? doc)
    {
        _timeAskedAt = DateTime.MinValue;      // 보낸 그리기 명령이 돎 — 다음 시각은 다시 보낼 수 있음
        int k = TimeWant;
        if (k < 0 || EpaDock.HasRun) return -1;
        TimeWant = -1;
        var run = Result(doc);
        int periods = run == null ? 0 : Times(run.Out).Periods;
        if (run != null && periods > 1 && k < periods) return k;
        PipeLog.Line($"[EPANET 도킹] EPANET 시각 {k} 안 그림 — " + (run == null ? (doc == null ? "도면 없음" : NoResult(doc)) : $"이 결과의 보고 시각은 {periods}개"));
        return -1;
    }

    internal sealed record Judged(EpaDockInp.Data Net, HydroResult Res, List<HydroCriteria.Verdict> Verdicts, HydroCriteria Criteria, int Periods, string Time);

    /// <summary>결과를 그 시각(-1 = 가장 나쁜 값)으로 읽고 이 도면의 기준으로 판정한다(도면 색과 같은 규칙 · 결과 반영과 같은 길).</summary>
    internal static Judged Judge(Document doc, EpaDock.Run run, int period)
    {
        var net = EpaDockInp.Read(run.Inp);
        var res = EpaDockInp.Result(net, run.Out, Math.Max(0, period));
        if (!res.Ok) throw new InvalidOperationException("결과를 못 읽음 — " + res.Error);
        var cr = CritOf(doc.Database, fresh: true);      // 저장된 글에서 기준만(도면 객체 다시 읽기 · 되돌리기 출발점은 안 건드림)
        int periods = res.Out?.Periods ?? 1;
        if (period < 0 || periods <= 1) { res = EpaDockInp.Worst(net, res, cr).Res; period = -1; }
        var (_, start, step) = res.Out != null ? (res.Out.Periods, res.Out.ReportStart, res.Out.ReportStep) : (1, 0, 0);
        return new Judged(net, res, EpaDockInp.Judge(net, res, cr), cr, periods, TimeLabel(period, periods, start, step, Stat(run.Out)));
    }

    /// <summary>새 결과를 받은 뒤(DHEPADOCKAPPLY · DHEPADOCKRUN) — 시각은 «가장 나쁜 값»으로 · 넘는 곳 목록 · 범례가 있으면 새 시각 글로.</summary>
    internal static void AfterApply(Document doc)
    {
        Shown = -1;
        var run = Result(doc);
        if (run == null) return;
        MarkShown(doc.Database, run);      // ★[칸 재검토 3차 1 · 4차 1] 결과 반영 명령 안 — 반영 앞뒤를 넘는 U 도 그린 결과 · 시각을 알아봄(«표식|결과 파일|-1|»)
        try
        {
            var j = Judge(doc, run, -1);
            SetOver(j);
            if (LegendOn(doc)) DrawLegend(doc, _legendAt, j);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 넘는 곳 목록 — " + ex.Message); }
    }

    // ───────────────────────────────────────────────────────── 목록(누르면 그 자리로)
    /// <summary>목록 한 줄 — 글 · 자리 · EPANET 이름(없으면 "") · 절점인가 · 확대 반지름.</summary>
    internal sealed record Spot(string Text, P2 At, string Id, bool Node, double R);

    /// <summary>기준 넘는 곳(압력 부족 · 유속 초과 …) · 관망 점검에서 찾은 곳.</summary>
    internal static List<Spot> Over { get; private set; } = new();
    internal static List<Spot> Issues { get; private set; } = new();
    internal static string OverNote { get; private set; } = "";
    internal static string IssueNote { get; private set; } = "";
    /// <summary>그 목록을 만든 도면(칸은 지금 도면의 목록만 보임 — 다른 도면 자리로 확대하지 않게).</summary>
    internal static Database? OverDb { get; private set; }
    internal static Database? IssueDb { get; private set; }
    /// <summary>목록이 바뀔 때마다 하나씩 — 칸이 같으면 다시 안 그림.</summary>
    internal static int Ver { get; private set; }

    /// <summary>보낸 관망에서 그 이름의 자리(절점 = 그 점 · 관 = 가장 긴 토막의 가운데 · 반지름 = 관 크기에 맞춤).</summary>
    internal static (P2 At, double R, bool Node, string Id)? Locate(string id, string kind = "")
    {
        var cur = EpaDockLink.Cur;
        if (cur == null || id.Length == 0) return null;
        EpaDockLink.NodeMap? n = null; EpaDockLink.LinkMap? l = null;
        foreach (var cmp in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })      // EPANET 의 이름은 큰 · 작은 글자를 가리지 않는다
        {
            if (kind != "link") n ??= cur.Nodes.FirstOrDefault(q => string.Equals(q.Id, id, cmp));
            if (kind != "node") l ??= cur.Links.FirstOrDefault(q => string.Equals(q.Id, id, cmp));
            if (n != null || l != null) break;
        }
        if (n != null && (l == null || kind != "link")) return (new P2(n.X, n.Y), 15, true, n.Id);
        if (l == null || l.Pts.Count == 0) return null;
        double x0 = l.Pts.Min(q => q[0]), x1 = l.Pts.Max(q => q[0]), y0 = l.Pts.Min(q => q[1]), y1 = l.Pts.Max(q => q[1]);
        return (Mid(l), Math.Max(15, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) * 0.6), false, l.Id);
    }

    /// <summary>관의 가장 긴 토막 가운데(글 자리와 같음).</summary>
    private static P2 Mid(EpaDockLink.LinkMap l)
    {
        if (l.Pts.Count == 1) return new P2(l.Pts[0][0], l.Pts[0][1]);
        int best = 0; double bl = -1;
        for (int k = 0; k + 1 < l.Pts.Count; k++) { double d = Math.Abs(l.Pts[k + 1][0] - l.Pts[k][0]) + Math.Abs(l.Pts[k + 1][1] - l.Pts[k][1]); if (d > bl) { bl = d; best = k; } }
        return new P2((l.Pts[best][0] + l.Pts[best + 1][0]) / 2, (l.Pts[best][1] + l.Pts[best + 1][1]) / 2);
    }

    /// <summary>판정에서 넘는 곳 목록을 만든다 — 압력 부족(낮은 차례) · 압력 초과 · 유속 초과(빠른 차례) · 그 밖.</summary>
    internal static void SetOver(Judged j)
    {
        var list = new List<(int Rank, double Key, Spot S)>();
        int low = 0, high = 0, fast = 0, other = 0;
        foreach (var v in j.Verdicts.Where(v => !v.Ok && v.Why != "결과 없음"))
        {
            var at = Locate(v.Id, v.IsPipe ? "link" : "node");
            if (at == null) continue;
            int rank; double key;
            if (!v.IsPipe && v.Why.Contains("최소")) { rank = 0; key = j.Res.Nodes.TryGetValue(v.Id, out var o) ? o.Pressure : 0; low++; }
            else if (!v.IsPipe) { rank = 1; key = -(j.Res.Nodes.TryGetValue(v.Id, out var o) ? o.Pressure : 0); high++; }
            else if (v.Why.StartsWith("유속", StringComparison.Ordinal) && v.Why.Contains("최대")) { rank = 2; key = -(j.Res.Pipes.TryGetValue(v.Id, out var o) ? Math.Abs(o.Velocity) : 0); fast++; }
            else { rank = 3; key = 0; other++; }
            list.Add((rank, key, new Spot($"{(v.IsPipe ? "관" : "절점")} {v.Id} — {v.Why}", at.Value.At, at.Value.Id, at.Value.Node, at.Value.R)));
        }
        Over = list.OrderBy(t => t.Rank).ThenBy(t => t.Key).Select(t => t.S).ToList();
        OverDb = EpaDockLink.Doc?.Database;
        _overCrit = j.Criteria;
        var parts = new List<string>();
        if (low > 0) parts.Add($"압력 부족 {low}");
        if (high > 0) parts.Add($"압력 초과 {high}");
        if (fast > 0) parts.Add($"유속 초과 {fast}");
        if (other > 0) parts.Add($"그 밖 {other}");
        OverNote = (parts.Count == 0 ? "기준을 넘는 곳 없음" : string.Join(" · ", parts)) + $" — {j.Time}";
        Ver++;
    }

    /// <summary>기준 한 줄(«압력 15 ~ 70 m · 유속 ≤ 3 m/s»).</summary>
    internal static string CritText(HydroCriteria c)
        => $"압력 {c.MinPressure:0.##} ~ {c.MaxPressure:0.##} m · 유속 ≤ {c.MaxVelocity:0.##} m/s" + (c.MinVelocity > 0 ? $" · 유속 ≥ {c.MinVelocity:0.##} m/s" : "")
            + (c.MaxGradient > 0 ? $" · 동수경사 ≤ {c.MaxGradient:0.#} m/km" : "");

    private static (Database? Db, HydroCriteria C) _crit = (null, new HydroCriteria());
    /// <summary>기준이 바뀔 때마다 하나씩(칸이 칸의 값을 다시 읽음).</summary>
    internal static int CritVer { get; private set; }
    internal static void CritSaved(Database db, HydroCriteria c) { _crit = (db, c); CritVer++; WatchUndo(db); }
    /// <summary>다른 곳(관망해석 작성기)에서 기준을 바꿨을 수 있음 · 되돌렸음 — 다음에 저장된 글에서 다시 읽음(칸의 기준 칸도).</summary>
    internal static void CritForget() { _crit = (null, new HydroCriteria()); CritVer++; }

    // ★[검토 0.71 D] 기준을 바꾼 뒤 U · REDO — 저장된 글(관 자료)은 되돌아가는데 기억한 기준 · 칸의 기준 칸은 그대로였다(화면 15 · 판정 10).
    //   기준을 읽거나 저장한 도면마다 한 번 명령 끝(CommandEnded)을 지켜, 되돌리기 · 다시 하기가 끝나면 기준을 잊는다(칸이 다시 읽음).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, object> _undoWatched = new();

    private static void WatchUndo(Database db)
    {
        try
        {
            var doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.GetDocument(db);
            if (doc == null || _undoWatched.TryGetValue(doc, out _)) return;
            _undoWatched.Add(doc, new object());
            doc.CommandEnded += (_, e) => AfterCommand(e.GlobalCommandName, doc);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 되돌리기 지켜보기 — " + ex.Message); }
    }

    /// <summary>명령이 끝남 — 되돌리기 · 다시 하기(U · UNDO · REDO · MREDO)면 기준을 잊고, doc 을 주면 그 도면의 결과 목록 · 그린 시각을 맞춘다(AfterUndo). 돌려줌 = 잊었는가.</summary>
    internal static bool AfterCommand(string? name, Document? doc = null)
    {
        if (name is not ("U" or "UNDO" or "REDO" or "MREDO")) return false;
        CritForget();
        if (doc != null) AfterUndo(doc);
        return true;
    }

    /// <summary>
    /// 도면 사전에 둔 «그린 시각 표시»(«보낸 관망 표식|결과 파일 이름|시각|보고 시계(초)» · 시각 -1 = 가장 나쁜 값 · 시계는 시각이 있을 때만) 이름 —
    /// 결과를 그리는 명령(DHEPADOCKDRAW · DHEPADOCKTIME · DHEPADOCKCRIT · 결과 반영) 안에서 적어 되돌리기 · 다시 하기와 함께 돌아간다(AfterUndo 가 읽어 칸 · EPANET 의 시각을 도면 그림에 맞춤).
    /// 결과 파일 이름은 결과마다 다르다(다시 안 보내고 다시 Run 한 결과도 가림) · 시계는 다른 결과(보고 간격이 바뀐 다시 Run)에서 같은 시계의 차례를 찾는 데 씀.
    /// </summary>
    internal const string ShownKey = "EPADOCK_SHOWN";
    /// <summary>넘는 곳 목록을 판정한 기준(되돌리기 뒤 저장된 기준과 견줌).</summary>
    private static HydroCriteria? _overCrit;

    /// <summary>그 결과 · 그 시각의 표시 글(«표식|결과 파일 이름|시각|보고 시계(초)» — 가장 나쁜 값 · 시각을 못 읽은 결과는 시계가 빈 글).</summary>
    internal static string ShownMark(EpaDock.Run run, int shown)
    {
        var (periods, start, step) = Times(run.Out);
        string at = shown >= 0 && shown < periods && periods > 1 ? (start + shown * step).ToString(CultureInfo.InvariantCulture) : "";
        return run.Token + "|" + Path.GetFileName(run.Out) + "|" + shown.ToString(CultureInfo.InvariantCulture) + "|" + at;
    }

    /// <summary>결과를 그린 명령 안에서 — 그린 시각 표시를 지금 결과 · Shown 으로(못 적으면 기록만 — 그리기는 그대로).</summary>
    internal static void MarkShown(Database db, EpaDock.Run run)
    {
        try { PipeStore.SetText(db, ShownKey, ShownMark(run, Shown)); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 그린 시각 표시 못 적음 — " + ex.Message); }
    }

    /// <summary>
    /// ★[재검토 4 · 칸 재검토 3차 1 · 4차 1 · 2] 되돌리기 · 다시 하기 뒤(명령 끝 이벤트 — 예외를 밖으로 안 냄 · 도면을 안 바꿈 — REDO 가 그대로):
    ///  · 결과 그림 시각 = 되돌아간 도면의 «그린 시각 표시»를 따른다(다시 그리지 않음 — 전: 같은 시각으로 다시 그려 U 가 헛걸음 · REDO 가 막힘 · U 마다 전체 다시 그림).
    ///    칸의 시간 고르기 = 그 시각(Shown) · 그 시각이 지금 결과의 보고 시각 범위 안이면 EPANET 도(TIME k · 가장 나쁜 값은 안 보냄 · 다른 결과의 그림이어도 — EPANET 만 어긋나지 않게).
    ///    표시가 없으면(결과를 그리기 전으로 되돌림) 칸은 그대로 · 메모리의 결과로 저절로 다시 그리지 않음.
    ///  · 넘는 곳 목록 = 도면 그림이 지금 결과의 것이고 기준이나 시각이 바뀌었으면 다시 판정. 다른 결과의 그림이면(다시 Run 한 결과 · 옛 꼴 표시) 띠에 알림 ·
    ///    목록은 ★[칸 5차 5] 기준이 되돌아갔을 때만 지금 결과로 다시 판정(그림과 상관없이 칸의 기준 · 시각과 맞춤 · 띠의 «앞 결과» 알림은 그대로).
    /// </summary>
    private static void AfterUndo(Document doc)
    {
        try
        {
            var run = Result(doc);
            if (run == null) return;
            int was = Shown;
            bool same = FollowShown(doc, run);
            var db = doc.Database;
            if (!SameDb(OverDb, db) || _overCrit == null) return;
            bool critMoved = JsonSerializer.Serialize(CritOf(db)) != JsonSerializer.Serialize(_overCrit);
            if (critMoved || (same && Shown != was)) SetOver(Judge(doc, run, Shown));
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 되돌리기 뒤 결과 맞추기 — " + ex.Message); }
    }

    /// <summary>
    /// 되돌아간 도면의 그린 시각 표시를 따른다(AfterUndo · 연동한 그 도면만). 돌려줌 = 도면 그림이 지금 결과의 것인가(표시가 없으면 참 — 전처럼).
    /// ★[칸 5차 3] 다른 결과의 그림이면 표시의 보고 시계(초)와 같은 시계의 차례를 지금 결과에서 찾아 따른다(보고 간격이 바뀐 다시 Run — 차례가 아니라 시계로) ·
    /// 그 시계가 지금 결과에 없으면 칸 · EPANET 은 그대로 · 띠만. 시계가 없는 옛 꼴(«표식|결과 파일|시각» · «표식|시각» — 다른 결과로 봄)은 차례로 따르고 글은 «차례 k+1»(그 시계를 모름).
    /// ★[칸 5차 4] 지금 결과가 보고 시각 1개(정상 상태 · 통계)면 차례를 따르지 않음(그 결과는 늘 -1 — DockDraw 와 같은 약속).
    /// </summary>
    private static bool FollowShown(Document doc, EpaDock.Run run)
    {
        if (!ReferenceEquals(EpaDockLink.Doc, doc)) return true;
        string[] m = PipeStore.GetText(doc.Database, ShownKey).Split('|');
        if (m.Length is < 2 or > 4 || !int.TryParse(m[Math.Min(2, m.Length - 1)], NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) || k < -1) return true;
        bool same = m.Length >= 3 && m[0] == run.Token && m[1] == Path.GetFileName(run.Out);
        var (periods, start, step) = Times(run.Out);
        int at = -1, to = k;
        bool byClock = !same && k >= 0 && m.Length == 4 && int.TryParse(m[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out at) && at >= 0;
        if (byClock) to = periods > 1 && step > 0 && at >= start && (at - start) % step == 0 && (at - start) / step < periods ? (at - start) / step : -2;      // -2 = 그 시계가 지금 결과에 없음
        bool follow = to >= -1 && to != Shown && to < periods && (periods > 1 || to < 0);
        if (!follow && same) return true;
        bool told = false;
        if (follow)
        {
            Shown = to; ShownByEpa = false; TimeWant = -1; TimeOwe = -1;
            told = SendTime(to);
        }
        var parts = new List<string>();
        if (follow) parts.Add("도면의 결과 그림 시각을 따름: " + (same || byClock || to < 0 ? TimeLabel(to, periods, start, step, Stat(run.Out)) : $"차례 {to + 1}") + (told ? " · EPANET 도 이 시각" : ""));
        if (!same) parts.Add("도면 그림은 앞 결과" + (to == -2 ? $"(시각 {EpaDockPlan.Clock(at)} — 지금 결과에 없어 칸 · EPANET 은 그대로)" : "") + " — [결과 그리기]로 지금 결과");
        Note("되돌리기 — " + string.Join(" · ", parts));
        return same;
    }

    /// <summary>관 자료 저장과 같은 읽기 규칙(HydroOps — 숫자 자리의 NaN · Infinity 글도 받음).</summary>
    private static readonly JsonSerializerOptions CritJson = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private static bool _critSaid;

    /// <summary>
    /// 이 도면에 저장된 기준(칸의 값 칸에 보임) — 도면 객체를 다시 읽지 않고 저장된 글에서 기준만(칸이 도면을 바꿀 때 부름 · 화면 스레드에서 가볍게).
    /// 못 읽으면 처음 값(★[검토 0.71 O] 관 자료와 같은 읽기 규칙 · 못 읽은 까닭은 기록에 한 번).
    /// </summary>
    internal static HydroCriteria CritOf(Database db, bool fresh = false)
    {
        if (!fresh && SameDb(_crit.Db, db)) return _crit.C;
        var c = new HydroCriteria();
        try
        {
            string json = PipeStore.GetText(db, HydroOps.Key);
            if (json.Length > 0)
            {
                using var d = JsonDocument.Parse(json);
                if (d.RootElement.TryGetProperty("Criteria", out var e)) c = e.Deserialize<HydroCriteria>(CritJson) ?? c;
            }
        }
        catch (System.Exception ex) { if (!_critSaid) { _critSaid = true; PipeLog.Line("[EPANET 도킹] 저장된 기준을 못 읽음(처음 값으로) — " + ex.Message); } }
        _crit = (db, c);
        WatchUndo(db);
        return c;
    }

    // ───────────────────────────────────────────────────────── 보기 항목(EPANET Browser 의 Map 쪽 — Nodes · Links)
    /// <summary>★[JACK 1207 «EPANET의 브라우저창의 노드와 링크를 구현해놔»] 절점 · 관의 보기 항목 — 이름은 EPANET 그대로(우리 자료에 값이 있는 것만).</summary>
    internal static string[] NodeViews => EpaDockPlan.NodeViews;
    internal static string[] LinkViews => EpaDockPlan.LinkViews;
    private static (Database? Db, string Node, string Link) _views;
    internal static int ViewVer { get; private set; }

    /// <summary>이 관 자료의 보기 항목 — 둘 다 «No View»(한 번도 안 고름)면 처음 값 Pressure · Velocity(결과를 받았는데 아무 색도 없지 않게).</summary>
    internal static (string Node, string Link) ViewsOf(HydroProject p)
    {
        string n = Array.IndexOf(NodeViews, p.NodeView) >= 0 ? p.NodeView : "No View", l = Array.IndexOf(LinkViews, p.LinkView) >= 0 ? p.LinkView : "No View";
        return n == "No View" && l == "No View" ? ("Pressure", "Velocity") : (n, l);
    }

    /// <summary>칸의 고르기 칸에 보일 보기 항목 — 도면마다 한 번 읽어 둠(명령이 바꾸면 ViewsSaved).</summary>
    internal static (string Node, string Link) ViewsOf(Database db)
    {
        if (SameDb(_views.Db, db)) return (_views.Node, _views.Link);
        var v = ("Pressure", "Velocity");
        try { v = ViewsOf(HydroOps.Peek(db)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _views = (db, v.Item1, v.Item2);
        return v;
    }

    internal static void ViewsSaved(Database db, string node, string link) { _views = (db, node, link); ViewVer++; }

    /// <summary>절점의 보기 값 — Elevation · Base Demand = 보낸 관망(INP · 흐름 단위) · 나머지 = 해석 결과. 없으면 null(회색).</summary>
    internal static double? NodeValue(EpaDockInp.Data net, HydroResult res, string id, string view)
    {
        res.Nodes.TryGetValue(id, out var o);
        return view switch
        {
            "Elevation" => net.Junctions.TryGetValue(id, out var j) ? j.Elev : null,
            "Base Demand" => net.Junctions.TryGetValue(id, out var j2) ? j2.Demand : null,
            "Demand" => o?.Demand,
            "Head" => o?.Head,
            "Pressure" => o?.Pressure,
            "Quality" => o?.Quality,
            _ => null,
        };
    }

    /// <summary>관의 보기 값 — Length · Diameter · Roughness = 보낸 관망 · 나머지 = 해석 결과(유량 · 유속은 크기 · Unit Headloss = m/km).</summary>
    internal static double? LinkValue(EpaDockInp.Data net, HydroResult res, string id, string view)
    {
        res.Pipes.TryGetValue(id, out var o);
        net.Pipes.TryGetValue(id, out var ip);
        return view switch
        {
            "Length" => ip?.Length,
            "Diameter" => ip?.Dia,
            "Roughness" => ip?.Rough,
            "Flow" => o == null ? null : Math.Abs(o.Flow),
            "Velocity" => o == null ? null : Math.Abs(o.Velocity),
            "Unit Headloss" => o == null || ip == null ? null : ip.Length > 0 ? Math.Abs(o.Headloss) / ip.Length * 1000 : 0,
            "Friction Factor" => o?.Friction,
            "Reaction Rate" => o?.Reaction,
            "Quality" => o?.Quality,
            _ => null,
        };
    }

    /// <summary>보기 항목의 단위 글(범례) — units = 관망의 흐름 단위.</summary>
    internal static string UnitOf(bool node, string view, string units) => view switch
    {
        "Elevation" or "Head" or "Pressure" or "Length" => "m",
        "Base Demand" or "Demand" or "Flow" => units,
        "Diameter" => "mm",
        "Velocity" => "m/s",
        "Unit Headloss" => "m/km",
        _ => "",
    };

    // ───────────────────────────────────────────────────────── 범례
    internal const string LegendGroup = "DHP_EPADOCK_LEGEND";
    private static Database? _legendDb;
    private static P2 _legendAt;

    /// <summary>이 도면에 범례를 그렸는가(이 실행에서 — 결과를 다시 그릴 때 범례도 그 자리에 다시 그림).</summary>
    internal static bool LegendOn(Document? doc) => doc != null && SameDb(_legendDb, doc.Database);

    /// <summary>
    /// ★[검토 0.71 G] 도면에 범례가 남아 있는가(앞 세션에서 넣고 저장한 것도) — 칸의 [범례 빼기]가 결과 없이도 되게. 칸이 1초마다 물어 가볍게(묶음 사전만 · 읽기 전용).
    /// </summary>
    /// <param name="busy">★[재검토 6] 명령이 도는 중(칸이 IsQuiescent 로 앎) — 도면을 열지 않고 이 도면에서 앞서 읽은 값을 그대로(앞서 읽은 것이 없으면 읽음).</param>
    internal static bool LegendIn(Document? doc, bool busy = false)
    {
        if (doc == null) return false;
        if (LegendOn(doc)) return true;
        var db = doc.Database;
        if (busy && SameDb(_legendSeen.Db, db)) return _legendSeen.In;
        bool on = false;
        try
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
            on = gd.Contains(LegendGroup) && ((Group)tr.GetObject(gd.GetAt(LegendGroup), OpenMode.ForRead)).GetAllEntityIds().Any(id => !id.IsErased);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _legendSeen = (db, on);
        return on;
    }

    private static (Database? Db, bool In) _legendSeen;

    /// <summary>시험용 — 이 실행의 범례 기억만 지움(도면을 다시 연 것처럼).</summary>
    internal static void LegendForget() => _legendDb = null;

    /// <summary>글 크기 = 결과 그림과 같은 규칙(관망 대각선의 1/300 · 0.3 ~ 6 m).</summary>
    private static double TextH()
    {
        var cur = EpaDockLink.Cur;
        if (cur == null || cur.Nodes.Count == 0) return 1;
        double x0 = cur.Nodes.Min(n => n.X), x1 = cur.Nodes.Max(n => n.X), y0 = cur.Nodes.Min(n => n.Y), y1 = cur.Nodes.Max(n => n.Y);
        double diag = x1 > x0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        return Math.Clamp(diag / 300, 0.3, 6);
    }

    /// <summary>범례를 다시 그릴 자리 — 그려 둔 자리 · 없으면 처음 자리.</summary>
    internal static P2 LegendPlace() => _legendDb != null ? _legendAt : DefaultLegendAt();

    /// <summary>범례의 처음 자리(관망의 왼쪽 위 바깥).</summary>
    internal static P2 DefaultLegendAt()
    {
        var cur = EpaDockLink.Cur;
        if (cur == null || cur.Nodes.Count == 0) return new P2(0, 0);
        double h = TextH();
        return new P2(cur.Nodes.Min(n => n.X) - 30 * h, cur.Nodes.Max(n => n.Y));
    }

    /// <summary>
    /// 범례를 그린다(앞 범례는 지움) — 판정 색(적합 · 부적합 · 결과 없음 · 배수지 · 탱크) · 기준 · 시각 · 글의 뜻 · 단위. at = 왼쪽 위.
    /// 레이어 = 결과 글 레이어 · 묶음 = DHP_EPADOCK_LEGEND(결과 지우기가 함께 지움). 돌려줌 = 객체 수.
    /// </summary>
    internal static int DrawLegend(Document doc, P2 at, Judged j)
    {
        var db = doc.Database;
        double h = TextH();
        // ★[JACK 1207 «EPANET처럼»] 범례 = 고른 보기 항목마다 다섯 색과 구간(EPANET 의 Node · Link Legend) · 시각 · 기준
        var rows = new List<(short Color, int Mark, string Text)>();      // Mark: 0 = 없음 · 1 = 굵은 선 · 2 = 동그라미
        var proj = HydroOps.Peek(db);
        var (nView, lView) = ViewsOf(proj);
        short[] ramp = { 5, 4, 3, 2, 1 };
        foreach (var (node, view) in new[] { (true, nView), (false, lView) })
        {
            if (view == "No View") continue;
            var br = proj.LegendOf(node, view);
            string u = UnitOf(node, view, j.Net.Units);
            string F(double x) => x.ToString("#,0.###", CultureInfo.InvariantCulture);
            rows.Add((7, 0, (node ? "절점(Nodes) — " : "관(Links) — ") + view + (u.Length > 0 ? " (" + u + ")" : "")));
            for (int k = 0; k < 5; k++)
                rows.Add((ramp[k], node ? 2 : 1, k == 0 ? "< " + F(br[0]) : k == 4 ? "≥ " + F(br[3]) : F(br[k - 1]) + " ~ " + F(br[k])));
        }
        rows.Add((8, 1, "값 없음"));
        rows.Add((7, 0, j.Time));
        rows.Add((7, 0, "기준: " + CritText(j.Criteria) + " — 넘는 곳은 칸의 목록"));
        int n = 0;
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, LegendGroup);
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId lt = CivilUtil.EnsureLayer(db, tr, EpaDockLink.LText, 7);
        ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
        var ids = new ObjectIdCollection();
        void Put(Entity e, short color) { e.LayerId = lt; e.ColorIndex = color; ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true); n++; }
        void Text(double x, double y, string s, double hh) => Put(new DBText { TextString = s, Height = hh, TextStyleId = style, Position = new Point3d(x, y, 0) }, 7);
        double gap = h * 1.8, y = at.Y - h * 1.6;
        Text(at.X + h * 0.6, y, "수리검토 결과 — 범례", h * 1.2);
        double width = h * 24;
        foreach (var (c, mark, s) in rows)
        {
            y -= gap;
            double tx = at.X + h * 0.6;
            if (mark == 1)
            {
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { ConstantWidth = h * 0.3 };
                pl.AddVertexAt(0, new Point2d(tx, y + h * 0.5), 0, 0, 0); pl.AddVertexAt(1, new Point2d(tx + h * 3, y + h * 0.5), 0, 0, 0);
                Put(pl, c); tx += h * 3.8;
            }
            else if (mark == 2)
            {
                double r = h * 0.5;
                var dot = new Autodesk.AutoCAD.DatabaseServices.Polyline { Closed = true };
                dot.AddVertexAt(0, new Point2d(tx + h * 1.5 - r / 2, y + h * 0.5), 1, r, r); dot.AddVertexAt(1, new Point2d(tx + h * 1.5 + r / 2, y + h * 0.5), 1, r, r);
                Put(dot, c); tx += h * 3.8;
            }
            Text(tx, y, s, h);
            width = Math.Max(width, (tx - at.X) + s.Length * h * 0.95 + h);
        }
        var box = new Autodesk.AutoCAD.DatabaseServices.Polyline { Closed = true };
        double bottom = y - h * 0.9;
        box.AddVertexAt(0, new Point2d(at.X, at.Y), 0, 0, 0); box.AddVertexAt(1, new Point2d(at.X + width, at.Y), 0, 0, 0);
        box.AddVertexAt(2, new Point2d(at.X + width, bottom), 0, 0, 0); box.AddVertexAt(3, new Point2d(at.X, bottom), 0, 0, 0);
        Put(box, 8);
        CivilUtil.MakeGroup(db, tr, LegendGroup, ids, "DH 관로 — EPANET 도킹 결과 범례");
        tr.Commit();
        _legendDb = db; _legendAt = at;
        return n;
    }

    /// <summary>범례를 지운다. 돌려줌 = 지운 객체 수.</summary>
    internal static int ClearLegend(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        int n = CivilUtil.EraseGroup(db, tr, LegendGroup);
        tr.Commit();
        if (SameDb(_legendDb, db)) _legendDb = null;
        return n;
    }

    // ───────────────────────────────────────────────────────── EPANET 없을 때의 해석
    /// <summary>
    /// EPANET 프로그램 없이 같은 엔진(해석 도우미 DH.Pipe.Epanet.exe = EPANET 2.2 툴킷)으로 보낸 INP 를 그대로 푼다 — EPANET 의 Run 과 같은 이진 결과 파일.
    /// 결과는 시각 이름으로 떠 둔다(최근 5번만 — 다음 해석이 덮어도 그린 결과 · 시간 고르기가 그대로). 돌려줌 = 그 결과 파일. 못 풀면 예외(엔진이 알린 까닭).
    /// </summary>
    internal static string RunEngine(string inpText, string dir)
    {
        string exe = HydroOps.RunnerPath();
        if (!File.Exists(exe)) throw new InvalidOperationException("해석 도우미 없음 — 설치 확인(" + Path.GetFileName(exe) + ")");
        Directory.CreateDirectory(dir);
        string inp = Path.Combine(dir, "dock.inp"), txt = Path.Combine(dir, "dock.out.txt"), bin = Path.Combine(dir, "dock.out");
        foreach (string old in new[] { txt, bin, Path.ChangeExtension(txt, ".rpt") }) try { if (File.Exists(old)) File.Delete(old); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        File.WriteAllText(inp, inpText, HydroRunner.InpEncoding());
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
        psi.ArgumentList.Add(inp); psi.ArgumentList.Add(txt); psi.ArgumentList.Add(bin);
        var sw = Stopwatch.StartNew();
        using (var proc = Process.Start(psi) ?? throw new InvalidOperationException("해석 도우미를 못 띄움"))
        {
            if (!proc.WaitForExit(DH.Pipe.Core.Hydro.HydroRunner.TimeoutMs)) { try { proc.Kill(true); proc.WaitForExit(5000); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } throw new InvalidOperationException("해석이 2분 안에 안 끝남"); }
            if (!File.Exists(txt)) throw new InvalidOperationException($"해석 도우미가 결과를 안 씀(끝 값 {proc.ExitCode})");
        }
        var r = HydroResult.Parse(File.ReadAllText(txt));
        if (!r.Ok) throw new InvalidOperationException("해석 못 함 — " + r.Error);
        if (!File.Exists(bin)) throw new InvalidOperationException("해석 결과 파일(.out)이 없음");
        string keep = Path.Combine(dir, "엔진해석_" + DateTime.Now.ToString("HHmmss_fff", CultureInfo.InvariantCulture) + ".out");
        File.Copy(bin, keep, true);
        try { foreach (string f in Directory.GetFiles(dir, "엔진해석_*.out").OrderByDescending(File.GetLastWriteTimeUtc).Skip(5)) try { File.Delete(f); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line($"[EPANET 도킹] 엔진 해석 {sw.ElapsedMilliseconds} ms — {keep}");
        return keep;
    }

    // ───────────────────────────────────────────────────────── 관망 다시 만들기(보낸 연동은 그대로)
    /// <summary>도면의 지금 관망을 만든다 — 보내기(Prepare)와 같은 규칙이지만 저장 · 보낸 연동 · 표식은 그대로(INP 저장 · 점검).</summary>
    /// <param name="linked">
    /// 연동 중인 그 도면(Prepare 의 here) — 보내기와 같은 선택값: 공급 점과 안 이어진 관도 빼지 않고 · 관이 안 붙은 절점 · 배수지 · 탱크도 넣음(EPANET 에 보내는 관망과 같게).
    /// 캐드 선 자르기(분기 자리)는 안 함 — 도면을 고치지 않는다(관망은 같은 자리에서 나뉨 · 선은 다음 보내기에서 잘림).
    /// </param>
    internal static EpaMode.State Build(Document doc, bool linked = false)
    {
        if (EpaMode.Of(doc) != null) throw new InvalidOperationException("EPANET 모드가 켜져 있음 → 모드를 끄고 다시");
        var s = new EpaMode.State { P = HydroOps.Load(doc.Database, saveSynced: false) };
        s.P.Options.SplitStored = s.P.AutoJoin;
        EpaMode.Rebuild(doc, s, keepCut: linked);
        if (linked) EpaDockLink.AddLoose(s);      // 관이 안 붙은 절점 — 보내기와 같은 함수
        return s;
    }

    /// <summary>만든 관망 → INP 글 — ★[칸 재검토 3차 2] 보내기와 한 벌(EpaDockLink.LinkPts · InpBody — 꺾인 점 · 지도 위 글까지 · 표식은 안 붙임).</summary>
    internal static string InpOf(EpaMode.State s)
    {
        var net = s.Built!.Net;
        var nodeAt = new Dictionary<string, P2>();
        foreach (var nd in net.Nodes) nodeAt[nd.Id] = new P2(nd.X, nd.Y);
        var verts = new List<(string Id, IReadOnlyList<P2> Pts)>();
        for (int k = 0; k < net.Pipes.Count; k++)
            if (net.Pipes[k].Kind.Length == 0) verts.Add((net.Pipes[k].Id, EpaDockLink.LinkPts(s, nodeAt, k, out _)));
        return EpaDockLink.InpBody(s, verts);
    }

    // ───────────────────────────────────────────────────────── 관망 점검
    /// <summary>
    /// 관망 점검 — 작성기의 검증(NetRepair.Check)과 보내기의 확인할 곳(NetRepair.Warnings · 공급 점과 안 이어진 관)을 지금 도면으로:
    /// 독립 관로 · 안 닿은 끝 · 닿았지만 안 이은 끝 · 공급 점과 안 이어진 관 · 공급 점 없음 · 아주 짧은 관(오차범위 이하 · shortLen 보다 짧음) · 겹친 관 · 끝이 살짝 떨어짐 · 관경 없음.
    /// 가운데끼리 엇갈림(상월 · 하월)은 안 알린다(JACK 1205). 돌려줌 = 한 줄 요약.
    /// </summary>
    internal static string Check(Document doc, double shortLen)
    {
        var s = Build(doc);
        var raw = s.Raw; var o = s.P.Options;
        var inNet = new HashSet<string>(s.Built!.Net.Pipes.Select(p => p.Id));
        string IdOf(int i)
        {
            if (i < 0 || i >= raw.Pipes.Count || raw.Pipes[i].Uid.Length == 0) return "";
            string id = s.P.Names.Of("P" + raw.Pipes[i].Uid);
            return inNet.Contains(id) ? id : "";
        }
        var spots = new List<Spot>();
        var count = new Dictionary<string, int>();
        void Add(string what, string detail, P2 at, string id)
        {
            count[what] = count.TryGetValue(what, out int c) ? c + 1 : 1;
            spots.Add(new Spot(what + (detail.Length > 0 ? " — " + detail : "") + (id.Length > 0 ? $" · 관 {id}" : ""), at, id, false, 10));
        }
        if (raw.Sources.Count == 0 && raw.Pipes.Count > 0) Add("공급 점(배수지 · 탱크) 없음", "해석 못 함 → [절점에 배수지 놓기]", raw.Pipes[0].Pts.FirstOrDefault(), "");
        var isolated = new HashSet<int>();
        var joinGroups = new HashSet<int>();
        foreach (var iss in NetRepair.Check(raw, o))
        {
            string? what = iss.Kind switch
            {
                NetCheck.ShortPipe => "아주 짧은 관",
                NetCheck.Duplicate => "겹친 관",
                NetCheck.Isolated => "안 이어진 관(독립 관로)",
                NetCheck.Gap => "끝이 살짝 떨어짐",
                NetCheck.Unsplit => "닿았는데 안 나뉜 관",
                NetCheck.NoDia => "관경 없음",
                _ => null,      // 엇갈림(상월 · 하월) · 나눠 읽은 도형 · 계량기는 안 알림
            };
            if (what == null) continue;
            // ★[JACK 1210 · 독립 검토] 떨어진 덩어리를 크기와 관계없이 올리게 되어 — 멀리 떨어진 큰 덩어리(별도 계통일 수 있음)는 안 알리고 · 이을 덩어리는 한 건으로
            if (iss.Kind == NetCheck.Isolated && !iss.Fixable)
            {
                if (iss.LinkD < 0 || iss.LinkD > NetRepair.LinkNear(o)) { if (!iss.Text.Contains("엇갈림")) continue; }
                else { isolated.Add(iss.Pipe); if (!joinGroups.Add(iss.Group)) continue; }
            }
            if (iss.Kind == NetCheck.Isolated) isolated.Add(iss.Pipe);
            Add(what, iss.Text, iss.At, IdOf(iss.Pipe));
        }
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            var rp = raw.Pipes[i];
            if (rp.Kind.Length == 0 && rp.Pts.Count >= 2 && rp.Length > o.Tol && rp.Length < shortLen)
                Add("아주 짧은 관", $"길이 {rp.Length:0.###} m(< {shortLen:0.##} m)", NetRepair.PointAt(rp, 0.5), IdOf(i));
        }
        try
        {
            var det = new List<NetRepair.LooseEnd>();
            var (_, loose, touch) = NetRepair.Warnings(raw, o, cross: false, detail: det);
            // ★[JACK 1208] 어느 관에서 몇 m 인지 함께
            foreach (var d in det) Add("안 닿은 끝", new EpaDockLink.LooseNote(d.At, EpaDockLink.PipeNameOf(s, d.NearPipe), d.Dist, d.NearAt).Say + " — 스냅이 안 걸림(안 이음)", d.At, "");
            foreach (var q in touch) Add("닿았지만 안 이은 끝", "자동 분할 꺼짐", q, "");
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 점검 — 안 닿은 끝 세기 못 함 · " + ex.Message); }
        foreach (int i in s.Built.Cut.Where(i => i >= 0 && i < raw.Pipes.Count && raw.Pipes[i].Pts.Count >= 2 && !isolated.Contains(i)))
            Add("공급 점과 안 이어진 관", "EPANET 에 안 감", NetRepair.PointAt(raw.Pipes[i], 0.5), "");
        Issues = spots;
        IssueDb = doc.Database;
        IssueNote = spots.Count == 0 ? $"점검 — 찾은 것 없음(관 {raw.Pipes.Count:N0})" : "점검 — " + string.Join(" · ", count.Select(kv => $"{kv.Key} {kv.Value}"));
        Ver++;
        return IssueNote;
    }

    // ───────────────────────────────────────────────────────── 고르기 · 범위
    /// <summary>보낸 관망에서 찍은 자리에 가장 가까운 선(관 · 펌프 · 밸브) — reach 안 · 없으면 "".</summary>
    internal static string NearLink(P2 at, double reach)
    {
        var cur = EpaDockLink.Cur;
        if (cur == null) return "";
        string best = ""; double bd = reach;
        foreach (var l in cur.Links)
            for (int k = 0; k + 1 < l.Pts.Count; k++)
            {
                double ax = l.Pts[k][0], ay = l.Pts[k][1], vx = l.Pts[k + 1][0] - ax, vy = l.Pts[k + 1][1] - ay, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((at.X - ax) * vx + (at.Y - ay) * vy) / l2, 0, 1);
                double d = Math.Sqrt(Math.Pow(ax + vx * t - at.X, 2) + Math.Pow(ay + vy * t - at.Y, 2));
                if (d <= bd) { bd = d; best = l.Id; }
            }
        return best;
    }

    /// <summary>보낸 관망에서 찍은 자리에 가장 가까운 절점 — reach 안 · 없으면 "".</summary>
    internal static string NearNode(P2 at, double reach)
    {
        var cur = EpaDockLink.Cur;
        if (cur == null) return "";
        var n = cur.Nodes.Select(q => (q, d: Math.Sqrt((q.X - at.X) * (q.X - at.X) + (q.Y - at.Y) * (q.Y - at.Y)))).Where(t => t.d <= reach).OrderBy(t => t.d).FirstOrDefault();
        return n.q?.Id ?? "";
    }

    /// <summary>관망의 범위(+ 여유) — 보낸 관망이 이 도면 것이면 그것 · 아니면 저장된 관 · 공급 점. 없으면 null.</summary>
    internal static (double X0, double Y0, double X1, double Y1)? Box(Document doc)
    {
        var xs = new List<double>(); var ys = new List<double>();
        if (EpaDockLink.Cur is { } cur && ReferenceEquals(EpaDockLink.Doc, doc) && cur.Nodes.Count > 0)
            foreach (var n in cur.Nodes) { xs.Add(n.X); ys.Add(n.Y); }
        else
        {
            var p = HydroOps.Load(doc.Database, saveSynced: false);
            foreach (var rp in p.Pipes) foreach (var q in rp.Pts) { xs.Add(q.X); ys.Add(q.Y); }
            foreach (var src in p.Sources) { xs.Add(src.At.X); ys.Add(src.At.Y); }
        }
        if (xs.Count == 0) return null;
        double x0 = xs.Min(), x1 = xs.Max(), y0 = ys.Min(), y1 = ys.Max();
        double pad = Math.Max(50, Math.Max(x1 - x0, y1 - y0) * 0.1);
        return (x0 - pad, y0 - pad, x1 + pad, y1 + pad);
    }

    /// <summary>
    /// ★[검토 0.71 I] 위성지도(DHMAP)에 넘길 두 구석 — 관망 범위는 월드 좌표(WCS)라 «*»를 붙여 친다(점 묻기는 사용자 좌표(UCS)로 읽으므로 UCS 를 돌린 도면에서 엉뚱한 범위가 됨).
    /// </summary>
    internal static string MapRange((double X0, double Y0, double X1, double Y1) box)
        => string.Format(CultureInfo.InvariantCulture, "*{0:0.###},{1:0.###} *{2:0.###},{3:0.###}", box.X0, box.Y0, box.X1, box.Y1);
}
