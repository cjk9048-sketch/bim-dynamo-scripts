using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «캐드 모형탭에 구현하려니 자잘한 버그와 오류가 너무 많아 → 골격화는 캐드에서 하고 그걸 도킹 팝업에서 구동하는 EPANET 으로 보내서
///   화면을 둘로 나눠 연동해서 설계» · «3단계까지 모두 진행»] 도킹 창의 원본 EPANET 과 도면을 잇는 도면 쪽 일.
///   ① 보내기: 지금 관망 자료 → INP(관의 꺾인 점 · 보낸 관망의 표식) + 짝 표(EPANET 이름 ↔ 도면 자리 · 설계 평면선 손잡이) — 도면 폴더의 «도면이름_수리검토»
///   ② 고르기 잇기: EPANET 에서 고른 것 → 도면에서 강조(화면 그림 · 고르기는 안 바꿈) / 도면에서 고른 관 → EPANET 찾기 창으로 찾음
///   ③ 결과 받기: EPANET 에서 해석(Run)하면 그 해석의 INP · 결과 파일 → 고친 값(관경 · 조도 · 수요 …)은 우리 자료로, 수압 · 유속 · 판정은 도면에 색 · 글로
///   ④ 고친 것 받기: EPANET 에서 고칠 때마다(EXPORTED) 값 · 모양 · 이름을 도면 선 · 우리 자료로
/// ★[JACK 1206 «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정» · «EPANET의 원래기능은 다되어야해»] 양방향 —
///   1205 의 «모양의 주인은 캐드(EPANET 에서 바꾼 모양은 되돌림)»를 걷었다. EPANET 에서 옮기거나 꺾거나 더하거나 지우거나 이름을 바꾼 것도 도면 선 · 관 자료에 넣고 다시 보낸다(④ PullShape).
///   EPANET 도구로 관 위에 펌프 · 밸브 · 절점 · 절점 위에 배수지 · 탱크를 넣는 것(통로 ADDON)은 «캐드에 넣어 달라는 부탁» — 캐드가 고치고 다시 보낸다(그대로).
///   검토(1204) 반영: 보낸 관망 표식 · 넣은 값의 자리 지문 · 결과 반영은 명령 안(되돌리기 묶음) · 강조는 이어진 도면에서만 · 시간 모의는 가장 나쁜 값.
/// </summary>
internal static class EpaDockLink
{
    internal const string Group = "DHP_EPADOCK", XApp = "DH_EPADOCK";
    internal const string LPipe = "DHP-수리검토-관", LNode = "DHP-수리검토-절점", LText = "DHP-수리검토-글";

    internal sealed class LinkMap
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "Pipe";
        public List<double[]> Pts { get; set; } = new();
        /// <summary>설계 평면선 손잡이(«DWG:» 원본일 때) — 도면에서 고르면 EPANET 에서 찾는 데 쓴다.</summary>
        public string Handle { get; set; } = "";
        /// <summary>관망의 관 원본(HydroPipe.Source) — 받은 값의 원본 기준(HydroEdits.PipeEdit.Src).</summary>
        public string Src { get; set; } = "";
    }
    internal sealed class NodeMap
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "Junction";
        public double X { get; set; }
        public double Y { get; set; }
        /// <summary>배수지 · 탱크면 그 공급 점의 번호(HydroProject.Sources) — 없으면 -1.</summary>
        public int Src { get; set; } = -1;
    }
    internal sealed class Map
    {
        public int Version { get; set; } = 1;
        /// <summary>보낸 관망의 표식(INP [TITLE] 둘째 줄 «DHDOCK …») — 이것이 맞는 해석만 받는다.</summary>
        public string Token { get; set; } = "";
        public string Drawing { get; set; } = "";
        public string Inp { get; set; } = "";
        public string Units { get; set; } = "";
        public DateTime Made { get; set; }
        public List<LinkMap> Links { get; set; } = new();
        public List<NodeMap> Nodes { get; set; } = new();
    }

    /// <summary>지금 이어진 도면(하나) · 짝 표 · 마지막으로 EPANET 과 맞춘 INP(다음 견주기의 기준).</summary>
    internal static Document? Doc { get; private set; }
    internal static Map? Cur { get; private set; }
    internal static EpaDockInp.Data? Sent { get; private set; }
    /// <summary>캐드가 마지막으로 보낸 관망(모양 · 이름 견주기의 기준 — 해석 받기가 Sent 를 EPANET 것으로 바꿔도 그대로 · 고친 것 받기가 이것과 견줘 EPANET 에서 바뀐 모양을 찾음).</summary>
    private static EpaDockInp.Data? _cadSent;
    // ★[검토 1206 조건 1] 잇단 고침 — 6만 관망에서 받고 다시 보내는 2.7 ~ 4초 사이 EPANET 에서 또 고치면 그 고침이 RELOAD 에 지워졌다.
    //   EPANET(새 판)은 마지막 EXPORT 뒤에 고친 것이 있으면 RELOAD · RELOADRUN 을 안 읽고 RELOADNO 를 보낸 뒤 CHANGED → EXPORT(옛 표식).
    //   캐드: RELOADNO = 그 보내기는 «안 됨» → EPANET 이 가진 것 = 그 보내기 바로 전 것(받기 뒤 다시 보내기였으면 마지막으로 받은 EXPORT).
    //   다음 EXPORT 는 그 옛 표식을 받아 주고, 그 EXPORT 를 기준으로 견줘 «그 뒤에 고친 것»만 받는다(첫 고침을 두 번 받지 않음) → 다시 보냄.
    /// <summary>EPANET 이 지금 가진 관망(표식 · 자료) — 보낼 때 = 보낸 것 · 받을 때 = 받은 EXPORT.</summary>
    private static (string Token, EpaDockInp.Data Data)? _epaHas;
    /// <summary>마지막 보내기 바로 전에 EPANET 이 가졌던 것 — 그 보내기를 거절(RELOADNO)하면 이것으로 되돌린다.</summary>
    private static (string Token, EpaDockInp.Data Data)? _epaHad;
    /// <summary>옛 표식으로 받을 때의 그 관망(PullShape 가 «그 뒤에 고친 것»만 고르는 기준). 보내기마다 비움.</summary>
    private static EpaDockInp.Data? _epaBase;
    /// <summary>
    /// ★[검토 1206 M2] 보낸 · 받은 관망 최근 4개(표식 → 그 관망 · 앞이 새것) — 거절(RELOADNO)이 통로에서 사라졌거나 EXPORT 가 RELOAD 보다 먼저 처리돼
    /// 옛 표식의 EXPORT 가 와도 그 관망을 기준으로 «그 뒤 고친 것»만 받는다(통로 약속은 그대로 — RELOADNO 에 표식을 싣지 않음).
    /// </summary>
    private static readonly List<(string Token, EpaDockInp.Data Data)> _epaKnown = new();
    /// <summary>마지막으로 받은 EXPORT(표식 · 관망) — 다시 부탁한 EXPORT 가 겹쳐 같은 것이 또 오면 건너뜀(다시 보내기 되풀이 막음).</summary>
    private static (string Token, EpaDockInp.Data Data)? _lastPull;
    /// <summary>★[검토 1206 L3] 거절된 보내기가 «읽고 해석»(RELOADRUN)이었거나 옛 관망의 해석을 미룸(L4) — 받은 뒤 다시 보낼 때 해석도 함께.</summary>
    private static bool _runAfter;

    private static void Know(string token, EpaDockInp.Data data)
    {
        if (token.Length == 0) return;
        _epaKnown.RemoveAll(x => x.Token == token);
        _epaKnown.Insert(0, (token, data));
        // ★[JACK 1211 즉각] 새 선 어림(임시 묶음)도 표식을 하나씩 쓰므로 4 → 8(잇달아 그려도 앞서 보낸 관망의 표식을 잃지 않게)
        if (_epaKnown.Count > 8) _epaKnown.RemoveRange(8, _epaKnown.Count - 8);
    }

    private static EpaDockInp.Data? Known(string token) => token.Length == 0 ? null : _epaKnown.FirstOrDefault(x => x.Token == token).Data;

    /// <summary>받은 뒤 다시 보낼 때 해석도 해야 하는가(꺼냄 = 지움) — EpaDock.Reload 가 RELOADRUN 으로 보낸다.</summary>
    internal static bool TakeRunAfter() { bool r = _runAfter; _runAfter = false; return r; }
    internal static bool RunAfter => _runAfter;
    /// <summary>
    /// ★[검토 1206 P10] 꺼낸 미룬 해석(RUN)을 EPANET 이 못 받음(닫는 중 · 1초 안에 답 없음) — 표시를 되돌려 다음 보내기(RELOADRUN)와 함께 · 알림.
    /// 돌려줌 = 알림 글(부르는 쪽이 받기 알림에 붙여 띠에 — 덮이지 않게).
    /// </summary>
    internal static string RunNotTaken()
    {
        _runAfter = true;
        const string msg = "EPANET 이 미룬 해석(RUN)을 못 받음 — 다음 보내기 때 함께 해석 · 바로 하려면 [해석 돌리기]";
        LastNote = $"{DateTime.Now:HH:mm} " + msg;
        PipeLog.Line("[EPANET 도킹] " + msg);
        EpaDock.Status(msg);
        return msg;
    }
    /// <summary>캐드가 보내거나 받은 적 있는 옛 표식인가(지금 것 말고 · 최근 4개).</summary>
    internal static bool KnownOld(string token) => Cur != null && token != Cur.Token && Known(token) != null;

    /// <summary>
    /// ★[검토 1206 L4] EPANET 이 해석한 관망(RUN 의 표식)이 지금 것이 아니지만 캐드가 보낸 적 있는 옛 것이고 EPANET 에서 고친 것을 받는 중이면 —
    /// 그 결과는 안 받고(캐드에 없는 관망의 결과가 엉뚱한 관에 붙을 수 있음) 받은 뒤 다시 보낼 때 해석도 함께(RELOADRUN). 돌려줌 = 그렇게 미룸.
    /// </summary>
    internal static bool RunLater(string token)
    {
        if (!Linked || Cur == null || token == Cur.Token || Known(token) == null) return false;
        // ★[JACK 1211 즉각] 새 선 어림(임시 이름)이 얹힌 관망의 해석 — 임시 이름은 짝 표에 없어 결과를 안 받고, 곧 온전히 보내며(손 뗀 사이를 기다리지 않음) 해석도 함께
        if (IsProv(token) && (_chain != null || _pend.Any(x => !x.Full)))
        {
            _runAfter = true;
            // ★[검토 1211 L3] 저절로 보내기를 막아 둔 때(SyncHeld — 받기 실패 · 저장 실패 뒤)는 풀지 않음(같은 실패를 되풀이하지 않게) — 알림만
            if (SyncHeld) { EpaDock.Status("새 선을 넣는 중의 해석 — 보내기가 막혀 있음 · [다시 보내기] 뒤 다시 해석"); return true; }
            if (Doc != null) { _dirty = true; _dirtyAtV = DateTime.UtcNow.AddSeconds(-5); _dirtyN++; _syncAsked = false; _holdN = -1; }
            return true;
        }
        if (!ExportBusy && _pullPath == null && !_refused) return false;
        _runAfter = true;
        return true;
    }
    /// <summary>RELOADNO 를 받음(통로) — 다음 받기 · 보내기 앞에서 되돌림(TakeRefusal).</summary>
    private static bool _refused;
    /// <summary>이 EPANET 이 RELOADNO 를 보내는가(CAPS) — 옛 판은 안 보냄 = 전과 같음(옛 표식의 EXPORT 는 «다른 파일»).</summary>
    private static bool _capReloadNo;
    /// <summary>받기 뒤 다시 보내기의 견줄 것(받은 EXPORT 의 표식 · 자료 · 자리 허용차) — Prepare 가 같으면 그 표식을 그대로 씀.</summary>
    private static (string Token, EpaDockInp.Data Data, double Tol)? _keepIfSame;
    /// <summary>★[검토 1206 조건 1 ⓑ] 방금 Prepare 한 관망 = EPANET 이 보낸 것(받은 EXPORT) — 부르는 쪽은 EPANET 을 다시 읽히지 않는다(6만 관망 깜박임 줄임).</summary>
    internal static bool SameAsEpanet { get; private set; }

    /// <summary>★[검토 1206 조건 1] 통로가 CAPS 를 받으면 부른다 — RELOADNO 를 보내는 EPANET 인지 적어 둔다(새 EPANET 프로세스면 다시 옴 · 끝나면 Caps("")).</summary>
    internal static void Caps(string caps)
    {
        string c = " " + (caps ?? "") + " ";
        _capReloadNo = c.Contains(" RELOADNO ", StringComparison.Ordinal);
        // ★[JACK 1211 «즉각»] 바뀐 것만 넣기(ADD — epanet-gui DhEdit.pas) · 새 EPANET 프로세스(Caps(""))는 다음 보내기를 통째로(그 EPANET 이 연 파일 = 캐드가 아는 관망인지 모름)
        if (string.IsNullOrEmpty(caps)) DeltaReset("EPANET 새로 띄움");
        _capAdd = c.Contains(" ADD ", StringComparison.Ordinal);
    }

    /// <summary>
    /// ★[검토 1206 조건 1] 통로가 RELOADNO 를 받으면 부른다 — EPANET 이 마지막 EXPORT 뒤 고친 것이 있어 다시 읽기를 거절함.
    /// 뒤이어 CHANGED → EXPORT(옛 표식)가 온다 → 그때까지 캐드의 보내기(SYNC · ADDON · [다시 보내기])는 기다린다(받기 먼저).
    /// </summary>
    /// <param name="run">★[검토 1206 L3] 거절된 보내기가 «읽고 해석»(RELOADRUN)이었음 — 받은 뒤 다시 보낼 때 RELOADRUN 으로.</param>
    internal static void ReloadRefused(bool run = false)
    {
        if (!_capReloadNo) _capReloadNo = true;      // RELOADNO 를 보낸 EPANET = 새 판(CAPS 보다 먼저 와도)
        _refused = true;
        if (run) _runAfter = true;
        _exportAt = DateTime.UtcNow;      // ★[검토 1206 H1] EXPORTED · EXPORTFAIL · EPANET 끝남까지 보내기를 미룸(시간으로 안 풂 — 부르는 쪽이 EXPORT 를 다시 부탁)
        PipeLog.Line("[EPANET 도킹] EPANET 이 다시 읽기를 거절(RELOADNO — EPANET 에서 고친 것이 아직 안 옴) → 받고 그 고침만 넣은 뒤 다시 보냄");
    }

    /// <summary>받아 둔 RELOADNO 를 넣는다 — EPANET 이 가진 것 = 그 보내기 바로 전 것 · 그 표식의 EXPORT 를 받아 줌 · 값 · 모양 · 이름 견주기의 기준도 그것으로.</summary>
    private static void TakeRefusal()
    {
        if (!_refused) return;
        _refused = false;
        if (_epaHad is not { } h || Cur == null) return;
        _epaHas = h; _epaBase = h.Data;
        Sent = h.Data; _cadSent = h.Data;
    }

    /// <summary>
    /// ★[검토 1206 M1] EPANET 이 고친 것을 못 받음(EXPORTFAIL · EXPORT 를 못 보냄 · EPANET 꺼짐) — 기다림을 풀고 거절(RELOADNO)을 되돌린다
    /// (_refused 가 안 풀려 보내기가 영영 멈추지 않게). EPANET 은 EXPORT 가 될 때까지 다시 읽기를 거절하므로 실시간 적용(SYNC)은 저절로 다시 보내지 않는다
    /// (거절 → EXPORT → 실패 되풀이 막음) — [다시 보내기] = 다시 받아 보기 · EPANET 을 닫은 뒤 [다시 보내기] = 캐드 것으로 덮음.
    /// ★[검토 1206 N2] 캐드가 앞선 표시(_dirty)는 그대로 둔다(거절된 보내기의 캐드 고침이면 켬) — [해석 돌리기]가 먼저 보내고 EPANET 이 거절하면 다시 받아 보기로 이어진다
    /// (전: _dirty 를 꺼 [해석 돌리기]가 EPANET 의 옛 관망만 돌리고 «앞서 보낸 관망의 것»으로 헛돎). 저절로 다시 보내기(SYNC)만 막고(_holdN) 캐드에서 고치면 풀린다.
    /// ★[검토 1206 P1 · P2] ended = EPANET 꺼짐(why 가 ""이면 까닭 안 적음) · 받을 파일이 아직 남았으면(잘린 파일 다시 읽기 · 받아 두고 안 넣음) EXPORT 기다림만 풀고
    /// 그 읽기가 정한다(다 쓴 것이면 받고 · 연동 꺼짐이면 Pull 이 한 번에 포기하고 알림 — 알림이 두 번 뜨지 않게 · 다시 부탁한 EXPORT 가 실패해도 남은 파일은 그대로).
    /// ★[검토 1206 R2] EPANET 이 꺼졌으면 받을 파일을 비우지 않고 곧바로 다시 읽게 한다 — 쓰던 EPANET 이 끝나며 남긴 다 쓴 파일이면 그 고침을 받음
    /// (전: 잘린 읽기 뒤면 안 읽고 버려 마지막 고침을 잃음). «쓴 EPANET 이 끝남»(_pullOrphan)을 적어 그래도 잘렸으면 Pull 이 포기(곧 새 EPANET 이 떠도
    /// 그 파일은 다시 안 써지므로 끝없이 기다리지 않게). 받은 뒤 다시 보내야 하는 받기(모양 · 이름)여도 꺼진 EPANET 을 다시 띄우지 않고 다음에 켤 때 보냄
    /// (★6차 2 — PulledClosed → SendWhenOpen · 전: 이 주석과 달리 PULL 명령의 Reload 가 Start 로 사용자가 막 닫은 EPANET 을 다시 띄움).
    /// note = 알림 글을 통째로(★R5 연동을 끄며 포기). 잘린 파일 셈(_tornN)은 포기할 때(아래로 이어짐) · 다 읽었을 때만 0.
    /// </summary>
    internal static void ExportLost(string why, bool ended = false, string? note = null)
    {
        if (_pullPath != null)
        {
            _exportAt = DateTime.MinValue;
            if (ended) { _pullOrphan = true; _pullAsked = false; }
            PipeLog.Line($"[EPANET 도킹] EXPORT 기다림 끝({(why.Length > 0 ? why : "EPANET 꺼짐")}) — 받아 둔 관망 파일을 {(ended ? "곧바로 " : "")}읽어 정함");
            return;
        }
        if (ended && !ExportBusy && !_refused && _tornN == 0) return;
        bool wasRefused = _refused;
        _exportAt = DateTime.MinValue;
        _tornN = 0; _pullOrphan = false;
        TakeRefusal();
        _runAfter = false;
        if (!ended) { if (wasRefused) _dirty = true; _holdN = _dirtyN; _syncAsked = false; }
        string msg = note ?? (ended ? $"EPANET 이 꺼져 고친 것을 못 받음{(why.Length > 0 ? $"({why})" : "")} — [다시 보내기] = 캐드 것으로 덮음"
            : $"EPANET 고친 것을 못 받음({why}) — [다시 보내기] = 다시 받아 보기 · 계속 안 되면 EPANET 을 닫고 [다시 보내기] = 캐드 것으로 덮음");
        LastNote = $"{DateTime.Now:HH:mm} " + msg;
        PipeLog.Line("[EPANET 도킹] " + msg);
        EpaDock.Status(msg);
    }

    /// <summary>
    /// ★[검토 1206 칸 재검토 · 조건 1] 지금 캐드에서 EPANET 으로 보내면 안 되는가 — EPANET 에서 고친 것이 오는 중(CHANGED · RELOADNO 뒤 EXPORT 기다림)이거나
    /// 받아 두고 아직 안 넣음. «받기 먼저 · 보내기 나중»을 지키는 한 곳: 관 위 넣기(ADDON) · 실시간 적용(SYNC) · [다시 보내기](DHEPADOCK)가 본다.
    /// 참이면 그 명령은 미루고(한가할 때 받은 뒤 다시) 거짓이면 보낸다. 연동하지 않는 도면은 늘 거짓.
    /// </summary>
    internal static bool SendMustWait(Document doc)
    {
        if (!Linked || !ReferenceEquals(doc, Doc)) return false;
        if (!ExportBusy && _pullPath == null && !_refused) return false;
        _addAsked = false; _syncAsked = false;
        return true;
    }

    /// <summary>받은 뒤 보낸다 — 받는 중이라 미룬 [다시 보내기] · SYNC 를 한가할 때 실시간 적용(SYNC)으로(받기가 끝나면).</summary>
    internal static void SendLater() { if (Linked && Doc != null) { _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-5); _syncAsked = false; _holdN = -1; } }
    /// <summary>
    /// ★[중간 점검 1209 독립 검토 L-6] EPANET 이 다시 읽기(RELOAD)를 못 받고 그만둠(통로 끊김 · 90초 바쁨) — 캐드는 이미 새 관망을 보낸 것으로 적었다(Cur · Sent = 새 표식 · _dirty 꺼짐)
    /// → «안 보내짐» 표시를 켠다. soon = 한가할 때 곧(1초 뒤) 다시 보냄 · 아니면 SendWhenOpen 과 같은 꼴로 저절로 보내기만 막음
    /// (캐드에서 고치면 풀림 · [다시 보내기] · [해석 돌리기]는 앞섬을 보고 먼저 보냄).
    /// </summary>
    internal static void ReloadLost(bool soon)
    {
        if (!Linked || Doc == null) return;
        _dirty = true; _dirtyAt = DateTime.UtcNow; _syncAsked = false;
        _holdN = soon ? -1 : _dirtyN;
    }
    /// <summary>
    /// ★[검토 1206 N2] EXPORT 를 못 받은 때(ExportLost) — 그때까지의 도면 바뀜은 실시간 적용(SYNC)이 저절로 보내지 않는다(거절 → EXPORT → 실패 되풀이 막음).
    /// 그 뒤 캐드에서 고치거나(바뀜 순번 _dirtyN 이 늘어남) 보내면(Use) · [다시 보내기] · 연동 켜기 · 자동 분할 바꾸기 · 온전히 받으면(P7)(_holdN = -1) 풀린다.
    /// [해석 돌리기]는 Dirty 를 보므로 먼저 보낸다.
    /// ★[검토 1206 P11] 견주기는 벽시계 대신 순번(늘어나기만 함) — 시계가 뒤로 가도(시간 맞추기 · 절전 깸) 막음이 더 길어지지 않음.
    /// </summary>
    private static long _holdN = -1, _dirtyN;
    internal static bool SyncHeld => _holdN >= 0 && _dirtyN == _holdN;
    /// <summary>마지막 결과 요약(도킹 창 띠에 보임).</summary>
    internal static string LastNote { get; private set; } = "";
    private static readonly Dictionary<string, LinkMap> _links = new();
    private static readonly Dictionary<string, NodeMap> _nodes = new();
    private static readonly Dictionary<string, List<string>> _byHandle = new();
    private static bool _hooked;

    private static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static P2 Pt(double[] q) => new(q[0], q[1]);

    // ───────────────────────────────────────────────────────── ① 보내기
    /// <summary>지금 관망 자료로 INP · 짝 표를 쓰고 이 도면을 연동 대상으로 삼는다. 명령 안에서 부른다. 돌려줌 = INP 경로.</summary>
    /// <param name="live">
    /// 실시간 연동이 저절로 보내는 것(DHEPADOCKSYNC) — 파일을 «수리검토_연동.inp» 한 이름으로 갈아 쓴다.
    /// (사용자가 누른 [INP 생성] · [다시 보내기]는 전처럼 시각 이름 · 덮어쓰기 없음. 연동 중에는 고칠 때마다 INP · 짝 표 · 결과 사본이 폴더에 쌓였다 — 1204)
    /// </param>
    internal static string Prepare(Document doc, out string summary, bool live = false)
    {
        // ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (다) 저장 한 번으로] 새 선 받기(TakeNewLines)는 이제 저장하지 않고, 새 관을 더한 관 자료(메모리)를
        //   이 보내기에 건넨다 — 이 보내기의 저장 한 번에 함께 들어간다(전: 새 선 받기 저장 0.40 s + 보내기 저장 0.35 s · 1211 11:03 잰 값).
        //   ★[중간 점검 1209]의 보장(저장 실패를 삼킨 채 모은 새 선(_newIds) · 물려받을 값(_heirs)을 비워 새 관이 관망에서 영영 빠지지 않게)은 여기서 지킨다:
        //   저장이 그 관 자료를 담고 끝났을 때만 받은 것을 확정(Commit — 물려받을 값 지움 · 기록) · 아니면(저장 실패 · 그 앞의 예외 · 건넨 자료를 못 받음)
        //   모은 새 선 · 되돌리기 뒤 다시 넣을 선(_undoRescan)을 되돌린다(TakeBack). Use 가 모은 새 선을 비운 뒤라 finally 에서 — 실패면 전처럼 저절로 보내기를 막음
        //   (_holdN · 캐드에서 고치거나 [다시 보내기]로 다시) · 보내기는 됐는데 새 관만 빠졌으면 곧 다시(잇달아 두 번째부터는 막음 — 같은 까닭으로 화면이 거듭 멈추지 않게).
        var take = _take; _take = null;
        _takeSaved = false;
        _delta = null;      // ★[JACK 1211 즉각] 앞 보내기의 «바뀐 것만» 묶음이 안 쓰이고 남았으면 버림(이 보내기가 실패해도 낡은 묶음이 나가지 않게)
        bool ok = false;
        try { string path = PrepareCore(doc, out summary, live, take); ok = true; return path; }
        finally { if (take != null && !_takeSaved) TakeBack(take, hold: !ok, ok ? "보낸 관망에 안 들어감" : "보내기 실패"); }
    }

    private static string PrepareCore(Document doc, out string summary, bool live, TakeRec? take)
    {
        // ★[검토 1204] 모형 탭 EPANET 모드가 켜진 도면은 그 모드가 자료를 메모리에 쥐고 있어 둘이 갈린다 → 거절
        if (EpaMode.Of(doc) != null) throw new InvalidOperationException("EPANET 모드가 켜져 있음 → 모드를 끄고 다시");
        if (ReferenceEquals(doc, Doc)) TakeRefusal();      // ★[검토 1206 조건 1] 거절된 보내기 — EPANET 이 가진 것부터 되돌린 뒤(이 보내기도 거절되면 거기로)
        var db = doc.Database;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 도면 객체를 다시 읽어 바뀐 것은 바로 아래에서 한 번에 저장한다(읽을 때 따로 저장하지 않음 — 큰 관망에서 저장이 두 번이던 것 · 1204 잰 값)
        // [JACK 1210] 바로 앞의 새 선 받기가 건넨 자료면 그대로 받음 · ★[JACK 1211 즉각 반영 (나)] 건넨 것이 없으면 앞 보내기가 끝낸 관 자료를 이어 씀
        //   (연동 중 이 도면의 저절로 보내기만 · 그 뒤 지켜보는 선의 고침 · 지움 · 되돌리기 · 관 자료 쓰기가 없었을 때 — Kept) · 둘 다 아니면 전처럼 도면에서 읽음
        var handed = HydroOps.Handed(db);
        var kept = handed == null && live && Linked && ReferenceEquals(Doc, doc) ? Kept(db, take: true) : null;
        _kept = null;      // 이 보내기가 끝나면 새로 둔다(아래 Keep)
        string src = handed != null ? "건네받음" : kept != null ? "이어 씀" : "읽음";
        LastPrepSrc = src;
        var s = new EpaMode.State { P = handed ?? kept ?? HydroOps.Load(db, saveSynced: false) };
        if (take != null && !ReferenceEquals(s.P, take.P)) PipeLog.Line("[EPANET 도킹] 새 선 받기가 건넨 관 자료를 못 받음 — 새 관은 보낸 뒤 다시 모음");
        // ★[중간 점검 1209 독립 검토 L-1] 저장된 관망 자료를 못 읽은 도면(LoadFail — 빈 자료를 받음)에서도 아래 기호 맞추기(PumpBlocks.Sync)가 돌아
        //   빈 자료라 «주인 없는 기호»로 보고 펌프 · 밸브 기호 블록을 모두 지운 뒤 커밋했다(저장 거절보다 먼저 — 관 자료는 그대로인데 도면 기호만 사라짐).
        //   → 읽기 실패면 도면을 건드리기 전에 멈춘다(그 글로 알림) · 연동 중인 이 도면이면 저장 실패 때와 같이 저절로 보내기를 막음(5초마다 같은 실패를 되풀이하지 않게 — 캐드에서 고치거나 [다시 보내기]로)
        if (s.P.LoadFail.Length > 0)
        {
            if (Linked && ReferenceEquals(Doc, doc)) { _dirty = true; _holdN = _dirtyN; }
            string msg = s.P.LoadFail + " → EPANET 에 안 보냄(도면의 펌프 · 밸브 기호도 그대로)";
            EpaDock.Status(msg);
            throw new InvalidOperationException(msg);
        }
        LastSyncNote = HydroOps.TakeSyncNotes();      // 도면 다시 읽기에서 알릴 것(밸브를 새 선에 못 놓음 · 넣은 길이 뺌 — 검토 1205)
        // ★[JACK 1205 «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할되어야 해»] 도킹 연동 중(이 도면) · 자동 분할 켬이면
        //   관망을 만들기 전에 분기 자리(관 끝이 다른 설계 평면선의 가운데에 닿은 곳)에서 그 선을 실제로 자른다 — 같은 명령 안(되돌리기 한 번) · 연동을 켠 뒤 첫 보내기도(이미 있던 분기 자리까지)
        //   선마다 하위 트랜잭션 — 못 자른 선(잠긴 레이어 · 캐드 오류)은 그 선만 건너뛴다 · 자른 뒤 관 자료를 곧바로 저장(CutTees 안 — 뒤에서 실패해도 반쯤 잘린 채 안 남게)
        //   그래도 예외면 관 자료를 다시 읽는다(관망은 지금처럼 모양에서 나눔)
        //   되돌리기 뒤 첫 보내기는 안 자른다(AfterUndo) — 다음 보내기에서 자름
        LastCutNote = ""; string cutLog = "";
        bool here = Linked && ReferenceEquals(Doc, doc);
        bool undoNoCut = here && _undoNoCut;
        if (here) _undoNoCut = false;      // 연동한 그 도면의 보내기에서만 쓴다(검토 1205 낮음 — 다른 도면의 [INP 생성]이 써 버리지 않게)
        if (undoNoCut && s.P.AutoJoin) PipeLog.Line("[EPANET 도킹] 되돌리기 뒤 첫 보내기 — 분기 자리 캐드 선은 안 자름(다음 보내기에서)");
        if (here && s.P.AutoJoin && !undoNoCut)
        {
            try { (LastCutNote, cutLog) = CutTees(db, s.P); }
            catch (System.Exception ex)
            {
                PipeLog.Line("[EPANET 도킹] 분기 자리에서 캐드 선 자르기 못 함(관 자료 다시 읽음) — " + ex.Message);      // 기록은 까닭만(검토 1205 보통 3 — 보낼 때마다 긴 스택이 쌓였다)
                s.P = HydroOps.Load(db, saveSynced: false); HydroOps.TakeSyncNotes();
                if (take != null) ReAdd(db, s.P, take);      // ★[JACK 1211 즉각 반영 (다)] 새 선 받기가 더한 새 관을 다시 더함(전: 새 선 받기가 먼저 저장해 다시 읽어도 있었음)
                LastCutNote = "분기 자리에서 캐드 선을 못 자름(실사용 기록) — 관망만 나눔";
            }
            AfterCutForTest?.Invoke();
        }
        // ★[JACK 1206 «펌프나 밸브를 캐드에서 넣을때 캐드에도 해당 객체가 보이게 블록으로 넣어줘» · «캐드에서 객체를 다지워도 관망해석엔 펌프랑 밸브가 남아있어»]
        //   펌프 · 밸브 기호 블록 맞추기(PumpBlocks.Sync) — 연동 보내기마다 · 되돌리기 뒤 다시 보내기는 안 함(자르기와 같은 깃발 — 되돌린 것을 곧바로 다시 고치지 않게)
        //   실패하면 관 자료를 다시 읽는다(도면 · 관 자료는 그 트랜잭션째 버려짐)
        LastSymNote = "";
        if (here && !undoNoCut)
        {
            try { LastSymNote = PumpBlocks.Sync(db, s.P); }
            catch (System.Exception ex)
            {
                PipeLog.Line("[EPANET 도킹] 펌프 · 밸브 기호 맞추기 못 함(관 자료 다시 읽음) — " + ex.Message);
                s.P = HydroOps.Load(db, saveSynced: false); HydroOps.TakeSyncNotes();
                if (take != null) ReAdd(db, s.P, take);      // ★[JACK 1211 즉각 반영 (다)] 위와 같음
                LastSymNote = "펌프 · 밸브 기호를 못 맞춤(실사용 기록)";
            }
        }
        // ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할이 되어야해»] 도면의 선(저장된 관)끼리도 끝이 닿은 자리에서 나눠 분기(자동 분할 켬일 때 — 처음 값 켬)
        s.P.Options.SplitStored = s.P.AutoJoin;
        JoinOn = s.P.AutoJoin;      // 도킹 위 [자동 분할] 단추에 보일 값(도면마다)
        long tLoad = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1206 «EPANET의 원래기능은 다되어야해» · 양방향 연동] 연동 중에는 있는 것 전부 — 공급 점과 안 이어진 관(EPANET 에서 관을 지워 끊긴 덩어리) ·
        //   관이 안 붙은 절점 · 배수지 · 탱크(EPANET 에서 빈 자리에 놓은 것)도 보낸다(다시 보내도 EPANET 에서 안 사라지게 — 해석은 EPANET 처럼 끊긴 곳이 있으면 오류 · 알림은 그대로)
        EpaMode.Rebuild(doc, s, keepCut: here);
        if (here) _odState = s;      // [JACK 1210] 절점 기호의 OD 값을 만들 때 쓸 지금 관망
        if (here) AddLoose(s);
        long tBuild = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1205 «참고자료 교차처리 설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»] 잇지 않고 알리기만 할 곳 —
        //   스냅이 안 걸린 끝 · 공급 점과 안 이어진 관(연동 중이 아니면 Build 가 해석에서 뺌 — 전에는 말없이 빠졌다 · ★JACK 1206 연동 중엔 EPANET 에도 감)
        //   ★[JACK 1205 «먼저 상하월은 표시하지 마»] 가운데끼리 엇갈림(상월 · 하월)은 세지도 알리지도 않는다 — 평면 관망에서 흔한 일
        //   알리기만 하는 일이라 실패해도 보내기는 계속(검토 1205) · 목록은 INP 를 다 쓴 뒤에 바꾼다(아래 Use 뒤 — 중간에 실패하면 옛 것 그대로)
        // 세다가 실패하면 앞 목록 그대로(빈 목록이면 표시가 다 사라진다 — 검토 1205)
        List<P2> wLoose = WarnLoose, wTouch = WarnTouch, wCut = WarnCut;
        var wCutLines = WarnCutLines;
        var wInfo = WarnLooseInfo;
        try
        {
            var det = new List<NetRepair.LooseEnd>();
            (_, wLoose, wTouch) = NetRepair.Warnings(s.Raw, s.P.Options, cross: false, detail: det);
            wInfo = det.Select(d => new LooseNote(d.At, PipeNameOf(s, d.NearPipe), d.Dist, d.NearAt)).ToList();
            var lines = new List<List<P2>>();
            if (here) wCut = CutOff(s, lines);
            else
            {
                var idx = s.Built!.Cut.Where(i => i >= 0 && i < s.Raw.Pipes.Count && s.Raw.Pipes[i].Pts.Count >= 2).ToList();
                wCut = idx.Select(i => NetRepair.PointAt(s.Raw.Pipes[i], 0.5)).ToList();
                lines = idx.Select(i => s.Raw.Pipes[i].Pts.ToList()).ToList();
            }
            wCutLines = lines;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 확인할 곳 세기 못 함 — " + ex.Message); }
        long tWarn = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1205] 설계 평면선의 OD «EPANET» 에서 사람이 고친 값 → 관 자료(바로 아래에서 저장 · INP 에 들어감)
        // ★[검토 1205 Q-a · F1] 되돌리기 뒤: 기준(_odBase)은 AfterUndo 가 그 관 자료 지문에서 우리가 적은 OD 로 돌려 둠 → 늘 OdPull(되돌린 OD 는 기준과 같아 안 받고
        //   아직 안 받은 사람 고침만 받음 — 전: STRETCH 200 → 250 · 보내기가 OD 250 · U 한 번 → OD 200 · 선은 250 → 다음 보내기가 200 을 «고친 길이»로 받았다) ·
        //   그 지문의 사본이 없을 때만 받지 않고 기준을 지금 OD 로 다시 읽음(적기는 아래 OdWrite 가 지금 값으로)
        int odIn = 0;
        Dictionary<string, string[]>? odKeep = null;
        Dictionary<string, (string Id, string[] Vals)>? odNodeKeep = null;      // ★[중간 점검 1209] 아래 저장이 실패하면 OD 기준을 되돌릴 사본(OdPull 은 배열을 갈아 끼우므로 얕은 사본이면 됨)
        if (ReferenceEquals(Doc, doc))
        {
            if (OdOn && _odBase.Count > 0)
            {
                if (_odRebaseAll) OdRebase(doc, null);
                else { odKeep = new Dictionary<string, string[]>(_odBase); odIn = OdPull(doc, s); }
            }
            _odRebaseAll = false;
            if (OdOn && _odNodeBase.Count > 0) { odNodeKeep = new Dictionary<string, (string Id, string[] Vals)>(_odNodeBase, StringComparer.OrdinalIgnoreCase); odIn += NodeOdPull(doc, s); }
        }
        // 관망을 만들며 붙은 이름(EPANET 의 ID)을 도면에 저장 — 받은 «고친 값»이 같은 이름에 붙게
        // ★[중간 점검 1209] 저장 실패를 삼킨 채 보내 기준(Sent)이 바뀌고 OD 에서 받은 고침 · 이름이 관 자료에서 빠졌다(다음 보내기가 말없이 덮음) —
        //   실패하면 OD 기준 · 되돌리기 뒤 깃발을 되돌리고 보내지 않는다(Sent 그대로 · 저절로 보내기는 캐드에서 고칠 때까지 멈춤) · 칸 띠와 명령 줄에 알림.
        try { HydroOps.Save(db, s.P, rethrow: true); }
        catch (System.Exception ex)
        {
            if (odKeep != null) { _odBase.Clear(); foreach (var (h, v) in odKeep) _odBase[h] = v; }
            if (odNodeKeep != null) { _odNodeBase.Clear(); foreach (var (h, v) in odNodeKeep) _odNodeBase[h] = v; }      // [독립 검토 1210 높음] 절점 OD 기준도 — 다음 보내기가 그 고침을 다시 받게
            if (undoNoCut) _undoNoCut = true;
            if (here) { _dirty = true; _holdN = _dirtyN; }
            string msg = $"관 자료 저장 실패 — EPANET 에 안 보냄({ex.Message}) · 캐드에서 고치거나 [다시 보내기]로 다시";
            EpaDock.Status(msg);
            throw new InvalidOperationException(msg, ex);
        }
        if (undoNoCut) _undoBase = _undoNext;      // ★[검토 1205 N1 · F4] 되돌리기 뒤 다시 보낸 것 — 그것만 되돌린 U 는 자료가 이 지문으로 돌아온다(또 안 보냄) · 저장 바로 뒤에(뒤에서 실패해도)
        // ★[JACK 1211 즉각 반영 (다)] 새 선 받기가 더한 새 관이 이 저장에 들어갔다 — 확정(물려받을 값 지움 · 기록) · 뒤에서 실패해도 관 자료에는 들어갔으니 되돌리지 않음
        if (take != null && ReferenceEquals(s.P, take.P)) { _takeSaved = true; Commit(take); }
        long verSaved = PipeStore.TextVer;
        long tSave = sw.ElapsedMilliseconds; sw.Restart();
        var b = s.Built!;
        var net = b.Net;
        // ★[JACK 1205 «모형에서 전체를 지워도 INP 에서 지워지지 않아» — 기록: «실시간 적용 못 함 — 관 없음»] 연동 중에는 관이 0개여도 빈 관망을 그대로 보낸다
        //   (EPANET 도 비워져야 같다). 사람이 누른 [INP 생성] · [다시 보내기]는 전처럼 알림.
        if (net.Pipes.Count == 0 && !live) throw new InvalidOperationException("관 없음 → 관망해석 작성기에서 관부터 고르기");
        var map = new Map { Token = Guid.NewGuid().ToString("N")[..12], Drawing = db.Filename ?? "", Units = HydroOptions.UnitName(net.Options.FlowUnits), Made = DateTime.Now };
        var nodeAt = new Dictionary<string, P2>();
        foreach (var n in net.Nodes) nodeAt[n.Id] = new P2(n.X, n.Y);
        var verts = new List<(string Id, IReadOnlyList<P2> Pts)>();
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            var hp = net.Pipes[k];
            var pts = LinkPts(s, nodeAt, k, out string handle);      // 관의 점 차례를 From → To 로(EPANET 의 꺾인 점은 Node1 쪽부터)
            map.Links.Add(new LinkMap { Id = hp.Id, Kind = hp.Kind.Length == 0 ? "Pipe" : hp.Kind, Pts = pts.Select(q => new[] { q.X, q.Y }).ToList(), Handle = handle, Src = hp.Source });
            if (hp.Kind.Length == 0) verts.Add((hp.Id, pts));
        }
        foreach (var n in net.Nodes)
        {
            var nm = new NodeMap { Id = n.Id, Kind = n.Kind == HydroNodeKind.Reservoir ? (n.Tank ? "Tank" : "Reservoir") : "Junction", X = n.X, Y = n.Y };
            // 배수지 절점 = 공급 점에서 가장 가까운 절점 — 공급 점 번호를 적어 둔다(수두 고침을 그 공급 점에)
            if (nm.Kind != "Junction" && s.P.Sources.Count > 0)
            {
                int best = -1; double bd = double.MaxValue;
                for (int i = 0; i < s.P.Sources.Count; i++) { double d = Dist(s.P.Sources[i].At, new P2(n.X, n.Y)); if (d < bd) { bd = d; best = i; } }
                nm.Src = best;
            }
            map.Nodes.Add(nm);
        }
        // ★[JACK 1204 «연동하기 상태 시 모형탭에서 만든 관로를 실시간으로 EPANET 에»] 지켜볼 것 — 관망에 든 설계 평면선(DWG 원본)의 손잡이 · 그 레이어
        var srcHandles = new HashSet<string>();
        var netLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shape = new Dictionary<string, string>();      // ★[검토 1205 N1] 보낸 모양(지문 · 레이어) — 되돌리기가 그 선을 실제로 바꿨는지(AfterUndo)
        var touchSrc = new HashSet<string>(s.P.Pipes.Where(q => q.Props.ContainsKey(TouchKey)).Select(q => q.Source));      // 닿아서 받은 선(토막 하나라도 표시 — 그 위에 넣은 펌프 · 밸브 토막도)
        using (var trH = db.TransactionManager.StartOpenCloseTransaction())
            foreach (var rp in s.P.Pipes)
            {
                if (!rp.Source.StartsWith("DWG:", StringComparison.Ordinal)) continue;
                string h = rp.Source[4..];
                bool first = srcHandles.Add(h);
                if (!first && shape.ContainsKey(h)) continue;
                try
                {
                    if (db.TryGetObjectId(new Handle(Convert.ToInt64(h, 16)), out var oid) && !oid.IsErased && trH.GetObject(oid, OpenMode.ForRead) is Entity he)
                    {
                        // ★[검토 1206 H1] 닿아서 받은 관(TouchKey)만 있는 레이어는 관망 레이어로 안 올림 — 그 레이어(0 · 치수 …)의 다른 선이 관이 되지 않게(계속 «닿은 선만»)
                        if (first && !touchSrc.Contains(rp.Source)) netLayers.Add(he.Layer);
                        if (rp.Props.TryGetValue(HydroOps.SigKey, out string? sg) && sg.Length > 0) shape.TryAdd(h, sg + "|" + he.Layer);
                    }
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        _srcHandles = srcHandles; _netLayers = netLayers;
        _sentShape = shape;
        // ★[JACK 1206] 펌프 · 밸브 기호 블록(손잡이 → EPANET 이름) — 지우거나 옮기면 다시 보냄(지움 = 그 펌프 · 밸브 지우기 · 옮김 = 제자리로) · 도면에서 고르면 EPANET 에서 찾기
        var blk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rp in s.P.Pipes)
            if (rp.Kind.Length > 0 && rp.Uid.Length > 0 && rp.Props.TryGetValue(PumpBlocks.Key, out string? bh) && bh.Length > 0) blk[bh] = s.P.Names.Of("P" + rp.Uid);
        _blkHandles = blk;
        _netTol = Math.Max(s.P.Options.Tol, 1e-6);
        _defDia = s.P.Defaults.PipeDia > 0 ? s.P.Defaults.PipeDia : 150;
        _defRough = s.P.Defaults.PipeRough > 0 ? s.P.Defaults.PipeRough : 110;
        string body = InpBody(s, verts);      // 관망 글 + 꺾인 점 + 지도 위 글(INP 저장과 한 벌)
        // ★[검토 1206 조건 1 ⓑ] 받기 뒤 다시 보내는 관망이 EPANET 이 보낸 것(그 EXPORT)과 같으면(이름 · 모양 · 값 · 나머지 칸 — 자릿수 차이 허용) 그 표식을 그대로 쓰고
        //   그 EXPORT 를 «EPANET 에 있는 것 = 보낸 것» 기준으로 — 부르는 쪽은 EPANET 을 다시 읽히지 않는다(SameAsEpanet · 6만 관망의 깜박임 · 고르던 것 풀림 줄임)
        SameAsEpanet = false;
        EpaDockInp.Data? keepData = null;
        // ★[JACK 1211 «최우선은 버벅임 해결 — 즉각적이지 못하면 방식 자체를 바꿔서라도» · 계획 v2 B · C] 바뀐 것만 넣는 EPANET(CAPS ADD)이면
        //   EPANET 이 지금 가진 것(_epaHas — 보낸 것 · 받은 EXPORT · 새 선 어림을 얹은 것)과 견줘 · 같으면 표식 그대로(다시 안 읽힘) · 명령으로 되면 그 묶음만
        //   (EpaDock.Reload 가 RELOAD 대신 보냄 — 관 8,581 격자에서 왕복 20 ms ↔ RELOAD 367~405 ms · linkadd.py) · 아니면 전처럼 통째로 다시 읽힘.
        //   EPANET 에서 고친 것을 받은 뒤(절점 옮김 · 값)도 이 길 — 캐드가 받아 넣은 결과가 EPANET 것과 같으면 다시 안 읽힘(전: 늘 RELOAD 0.75 s).
        //   묶음은 EPANET 이 «모두 아니면 하나도 안» · 바탕 표식이 다르면 거절(ADDFAIL) → 기준을 되돌리고 통째로 다시 보냄(AddFail) — 틀린 채 남지 않음.
        _delta = null; _deltaSame = false;
        List<string>? dCmds = null;
        (string Token, EpaDockInp.Data Data)? dBase = null;
        EpaDockInp.Data? wantData = null;
        bool deltaOn = live && here && DeltaOk && !_noDelta && _epaHas is { } eh0 && eh0.Token.Length > 0;
        if (deltaOn)
        {
            var eh = _epaHas!.Value;
            var swS = System.Diagnostics.Stopwatch.StartNew();
            var enc = HydroRunner.InpEncoding();
            wantData = EpaDockInp.Read(enc.GetString(enc.GetBytes(body)));      // 파일에 쓰는 바이트 그대로(글자표에 없는 글자 = «?» — Use 와 같은 기준)
            var cmds = EpaDockDelta.Commands(eh.Data, wantData);
            // ★[검토 1211 M2] 보내기 전에 EPANET 과 같은 규칙으로 걸러 봄(이름 겹침 · 없는 절점 · 붙은 링크 · 범주 여럿의 수요) — 틀리면 묶음을 안 보내고 통째로
            if (cmds is { Count: > 0 } && EpaDockDelta.Check(eh.Data, cmds) is string bad) { PipeLog.Line("[EPANET 도킹] 바뀐 것만 묶음이 틀림(" + bad + ") → 통째로"); cmds = null; }
            if (cmds is { Count: 0 }) { map.Token = eh.Token; keepData = eh.Data; SameAsEpanet = true; _deltaSame = true; }
            else if (cmds != null) { dCmds = cmds; dBase = eh; }
            LastCompareMs = swS.ElapsedMilliseconds;
            PipeLog.Line($"[EPANET 도킹] EPANET 것과 견줌 — {(cmds == null ? "명령으로 못 맞춤(통째로 다시 읽힘)" : cmds.Count == 0 ? "같음(표식 그대로 · 안 보냄)" : $"바뀐 것만 {cmds.Count}줄")} · {swS.ElapsedMilliseconds} ms");
        }
        else if (_keepIfSame is { } keep && live && ReferenceEquals(Doc, doc))
        {
            var swS = System.Diagnostics.Stopwatch.StartNew();
            if (EpaDockInp.Same(EpaDockInp.Read(body), keep.Data, keep.Tol)) { map.Token = keep.Token; keepData = keep.Data; SameAsEpanet = true; }
            PipeLog.Line($"[EPANET 도킹] 받은 관망과 견줌 — {(SameAsEpanet ? "같음(EPANET 다시 안 읽힘)" : "다름(다시 읽힘)")} · {swS.ElapsedMilliseconds} ms");
        }
        if (here && _noDelta) { _noDelta = false; PipeLog.Line("[EPANET 도킹] 이번 보내기는 통째로(바뀐 것만 넣기를 못 한 뒤 · EPANET 새로 띄움 · 연동 켬)"); }
        _keepIfSame = null;
        string inp = EpaDockInp.WithToken(body, map.Token);
        string dir = WorkDir(doc);
        Directory.CreateDirectory(dir);
        string stamped = Path.Combine(dir, "수리검토_" + DateTime.Now.ToString("yyMMdd_HHmmss", CultureInfo.InvariantCulture));
        string path = live ? Path.Combine(dir, LiveName + ".inp") : Unique(stamped, ".inp");
        // EPANET 프로그램과 같은 글자표(한글 이름 — Error 252 막기)
        // 갈아 쓰기는 «다 쓴 뒤 바꿔치기»로(EPANET 이 반쯤 쓴 파일을 읽지 않게) · EPANET 이 마침 읽는 중이라 못 바꾸면(열린 파일 = 거부 · 공유 위반)
        //   짧게 몇 번 더 해 보고, 그래도 안 되면 INP · 짝 표 둘 다 시각 이름으로(둘이 어긋나지 않게 — 검토 1204)
        if (live && !TrySwap(path, inp, HydroRunner.InpEncoding())) { live = false; path = Unique(stamped, ".inp"); }
        if (!live) File.WriteAllText(path, inp, HydroRunner.InpEncoding());
        map.Inp = path;
        string mapJson = JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true });
        string mapPath = Path.ChangeExtension(path, ".map.json");
        // 짝 표는 실행 중에 다시 읽지 않는다(메모리의 Cur 를 씀) — 못 바꿔도 보내기는 계속(기록만)
        if (live) { if (!TrySwap(mapPath, mapJson, new UTF8Encoding(false))) PipeLog.Line("[EPANET 도킹] 짝 표 못 바꿈(열려 있음) — " + mapPath); }
        else File.WriteAllText(mapPath, mapJson, new UTF8Encoding(false));
        // 견주기의 기준은 파일에 쓴 바이트로(글자표에 없는 글자가 «?»가 된 그대로 — 검토 1204) · 바뀐 것만 견줄 때 이미 읽었으면 그것(같은 바이트)
        Use(doc, map, File.ReadAllText(path, HydroRunner.InpEncoding()), keepData ?? wantData);
        // ★[JACK 1211 즉각] 바뀐 것만 넣을 묶음 — 부르는 쪽의 EpaDock.Reload 가 RELOAD 대신 보낸다(못 보내면 RELOAD · TakeDelta)
        if (dCmds != null && dBase is { } b0)
        {
            string text = string.Join("\n", dCmds) + "\nMARK " + map.Token + " " + b0.Token;
            _delta = new Delta(path, text, map.Token, b0.Token, b0.Data, dCmds.Count);
            LastDelta = text;
        }
        else if (_deltaSame) _delta = new Delta(path, "", map.Token, map.Token, Sent!, 0);
        // ★[JACK 1205] 연동 중이면 설계 평면선마다 OD «EPANET» 한 줄(바뀐 줄만) — 사람이 고치면 위 OdPull 이 받는다
        int odOut = Linked && !PipeLog.Headless ? OdWrite(doc, s) : 0;
        if (ReferenceEquals(Doc, doc)) OdSnap();      // ★[검토 1205 F1] 이 관 자료 지문에서 적은 OD — 되돌리기로 이 지문에 돌아오면 기준으로
        // ★[JACK 1205 «공급점과 안 이어진 관의 수는 어디서 보지?»] 공급 점이 하나도 없으면 «안 이어진 관»을 셀 수 없다(엔진은 공급 점이 있을 때만 셈) → 그것부터 알린다
        WarnCutSent = here;
        WarnCutLines = wCutLines;
        WarnLooseInfo = wInfo;
        SetWarn(wLoose, wTouch, wCut, s.Raw.Sources.Count == 0 && net.Pipes.Count > 0, s.P.Options);
        if (!PipeLog.Headless) { DrawMarks(doc); if (ReferenceEquals(Doc, doc) || Doc == null) EpaDock.ShowJoin(); }      // 연동 중이면 확인할 곳에 화면 표시(도면에 저장 안 함) · 자동 분할 단추
        var issues = net.Validate();
        int fatal = issues.Count(i => i.Fatal);
        // ★[검토 1206 M3 · 2차 M3] 관망에 없는 이름(캐드에서 선을 지워 빠진 펌프 · 밸브 · 관 …)을 가리키는 제어 줄 · 규칙은 INP 에서 뺐음(ToInp) — 요약 · 상태 띠에
        LastCtrlNote = net.UnsentNote();
        string warn = WarnNote();
        summary = $"절점 {net.Nodes.Count:N0} · 관 {net.Pipes.Count:N0} · 단위 {map.Units}" + (fatal > 0 ? $" · 입력 오류 {fatal}개(EPANET 에서 확인)" : "")
            + (LastCtrlNote.Length > 0 ? " · " + LastCtrlNote : "")
            + (odIn > 0 ? $" · OD 에서 고친 값 {odIn}칸 받음" : "") + (odOut > 0 ? $" · OD 적음 {odOut}개" : "") + (warn.Length > 0 ? " · 확인: " + warn : "")
            + (LastSyncNote.Length > 0 ? " · " + LastSyncNote : "") + (LastCutNote.Length > 0 ? " · " + LastCutNote : "") + (cutLog.Length > 0 ? " · " + cutLog : "")
            + (LastSymNote.Length > 0 ? " · " + LastSymNote : "");
        long tInp = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1207 «연동모드일 때는 캐드 관망도에 절점도 생성되게»] 연동 중인 이 도면 — 절점 기호를 보낸 관망대로 맞춤(임시 객체 · 연동을 끄면 걷음)
        //   ★[JACK 1211 즉각 반영 (가)] 새것만(새 절점 만듦 · 없어진 절점 지움 · 옮긴 절점만 엶 — EpaNodeDots.Sync) · 통째로 훑기는 [다시 보내기](live 아님) · 연동 켤 때 · 되돌리기 뒤
        string dotsHow = "";
        if (Linked && ReferenceEquals(Doc, doc))
        {
            try
            {
                var (dm, dv, de) = EpaNodeDots.Sync(doc.Database, DotHandles(), full: !live);
                dotsHow = EpaNodeDots.LastQuick ? "새것만" : "전체";
                if (dm + dv + de > 0 || sw.ElapsedMilliseconds > 200) PipeLog.Line($"[EPANET 도킹] 절점 기호({dotsHow}) — 만듦 {dm} · 자리 맞춤 {dv} · 지움 {de} · {sw.ElapsedMilliseconds} ms");
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 기호 맞추기 못 함 — " + ex.Message); }
            // ★[JACK 1211] 모형의 관 선(SHP 관의 그림)을 보낸 관망대로 — 나뉜 관 · 옮긴 절점 · 지운 관이 캐드에도 보이게(HydroOps.SyncModelLinks)
            sw.Restart();
            bool wasCut = _cutting; _cutting = true;      // 우리가 고치는 것 — 지켜보기가 «사람이 선을 고침»으로 보지 않게
            try
            {
                var (mf, mn, mg) = HydroOps.SyncModelLinks(doc.Database, map.Links.Where(l => l.Kind == "Pipe").Select(l => (l.Id, l.Src, l.Pts)));
                if (mf + mn + mg > 0 || sw.ElapsedMilliseconds > 100) PipeLog.Line($"[EPANET 도킹] 모형 관 선 맞춤 — 고침 {mf} · 새로 {mn} · 지움 {mg} · {sw.ElapsedMilliseconds} ms");
                if (mf + mn + mg > 0) ShapeTouched = true;
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 모형 관 선 맞춤 못 함 — " + ex.Message); HydroOps.ModelLinksForget(); }
            finally { _cutting = wasCut; }
            // ★[JACK 1211 즉각 반영 2단계] 새 선의 임시 기호(화면 그림) → 진짜 기호로 바뀜 · 아직 못 넣은 새 선(되돌림)은 한가할 때 다시 그림
            TmpClear();
            // ★[JACK 1211 즉각 반영 (나)] 이 관 자료 = 방금 저장한 것 — 다음 새 선 받기 · 저절로 보내기가 도면에서 다시 읽지 않고 이어 씀(그 뒤 글 쓰기가 끼었으면 안 둠)
            if (PipeStore.TextVer == verSaved) Keep(db, s.P);
        }
        long tDots = sw.ElapsedMilliseconds;
        // ★[1204 «단계마다 로그»] 어디가 느린지 실사용 기록으로 보게 걸린 시간을 남긴다 —
        //   ★[JACK 1211] 새 선 받기 몫 · 자료를 어디서(건네받음 · 이어 씀 · 읽음) · 절점 기호(새것만 · 전체) · 합도 한 줄에(전 · 후 견주기)
        long tTake = _takeMs;
        _takeMs = -1;
        PipeLog.Line($"[EPANET 도킹] 보냄 — {path} · 표식 {map.Token} · {summary} · 걸린 시간: " + (tTake >= 0 ? $"새 선 받기 {tTake} ms({_takeSrc}) · " : "")
            + $"자료 {src} {tLoad} ms · 관망 만들기 {tBuild} ms · 알림 세기 {tWarn} ms · 저장 {tSave} ms · INP · 짝 표 {tInp} ms"
            + (dotsHow.Length > 0 ? $" · 절점 기호({dotsHow}) {tDots} ms" : "") + $" · 합 {Math.Max(tTake, 0) + tLoad + tBuild + tWarn + tSave + tInp + tDots} ms");
        if (ShapeTouched) { ShapeTouched = false; RasterBelow(doc); }      // ★[JACK 1207] 자른 선 · 새 기호가 위성지도에 가리지 않게
        return path;
    }

    /// <summary>
    /// ★[JACK 1206] 연동 중 보내는 관망에 관이 안 붙은 절점(EpaMode.Rebuild 의 LooseIds — 빈 자리에 놓은 절점 · 배수지 · 탱크)을 더한다(EpaMode.FullNet 과 같은 꼴).
    /// 절점 값(표고 · 수요 · 나머지 줄)은 넣은 값에서(자리 지문이 다르면 안 씀) · 배수지 · 탱크는 그 공급 점에서.
    /// ★[검토 1206] 도킹 칸의 INP 저장(EpaDockTools.Build)도 이것을 부른다(전: 같은 내용의 사본).
    /// </summary>
    internal static void AddLoose(EpaMode.State s)
    {
        var net = s.Built!.Net;
        var have = new HashSet<string>(net.Nodes.Select(n => n.Id));
        foreach (var (id, q) in s.LooseIds)
        {
            if (!have.Add(id)) continue;
            s.LooseRes.TryGetValue(id, out var lr);
            var ed = s.P.Edits.Node(id);
            if (ed != null && ed.At.Length > 0 && HydroEdits.ParseAt(ed.At) is { Count: 1 } na && (Math.Abs(na[0].X - q.X) > 0.5 || Math.Abs(na[0].Y - q.Y) > 0.5)) ed = null;
            var n = new HydroNode { Id = id, X = q.X, Y = q.Y, Kind = lr != null ? HydroNodeKind.Reservoir : HydroNodeKind.Junction, Head = lr?.Level ?? 0, Tank = lr?.Tank == true };
            if (lr != null) n.Props = lr.Tank ? lr.Props : new Dictionary<string, string>(lr.Props);
            else { n.Elev = ed?.Elev ?? 0; n.Demand = ed?.Demand ?? 0; if (ed != null) foreach (var kv in ed.Extra) n.Props[kv.Key] = kv.Value; }
            net.Nodes.Add(n);
            s.Lost.Remove(id);      // 관망을 만들 때 절점이 없어 «주인 잃은 값»으로 셌던 것
        }
    }

    // ★[칸 재검토 3차 2] INP 본문 만들기 한 벌 — 보내기(Prepare)와 도킹 칸의 [INP 저장](EpaDockTools.InpOf)이 함께 쓴다(전: 저장에 지도 위 글이 빠짐 · 꺾인 점 규칙 두 벌)
    /// <summary>만든 관망의 k번째 링크의 점들 — 설계 평면선 그대로(없으면 두 절점) · 시작 절점 쪽부터(EPANET 의 꺾인 점은 Node1 쪽부터). handle = 설계 평면선 손잡이(없으면 "").</summary>
    internal static List<P2> LinkPts(EpaMode.State s, Dictionary<string, P2> nodeAt, int k, out string handle)
    {
        var b = s.Built!;
        var hp = b.Net.Pipes[k];
        var pts = new List<P2>();
        handle = "";
        if (k < b.PipeOf.Count && b.PipeOf[k] >= 0 && b.PipeOf[k] < s.Raw.Pipes.Count)
        {
            var rp = s.Raw.Pipes[b.PipeOf[k]];
            pts.AddRange(rp.Pts);
            if (rp.Source.StartsWith("DWG:", StringComparison.Ordinal)) handle = rp.Source[4..];
        }
        if (pts.Count < 2 && nodeAt.TryGetValue(hp.From, out var f0) && nodeAt.TryGetValue(hp.To, out var t0)) pts = new() { f0, t0 };
        if (pts.Count >= 2 && nodeAt.TryGetValue(hp.From, out var fa) && Dist(pts[^1], fa) < Dist(pts[0], fa)) pts.Reverse();
        return pts;
    }

    /// <summary>INP 본문(표식 앞) = 관망 글 + 관의 꺾인 점(verts — LinkPts) + 지도 위 글(Labels — 받은 것 · EPANET 모드에서 넣은 것).</summary>
    internal static string InpBody(EpaMode.State s, IEnumerable<(string Id, IReadOnlyList<P2> Pts)> verts)
    {
        string body = EpaDockInp.WithVertices(s.Built!.Net.ToInp(), verts);
        // ★[검토 1206 조건 2] 지도 위 글도 보낸다(전: 안 보내 EPANET 에서 넣은 글이 RELOAD 로 지워짐)
        if (s.P.Labels.Count > 0)
            body = EpaDockInp.WithSection(body, "[LABELS]", s.P.Labels.Select(l => $"{l.X.ToString("0.###", CultureInfo.InvariantCulture)}\t{l.Y.ToString("0.###", CultureInfo.InvariantCulture)}\t\"{l.Text}\"" + (l.Anchor.Length > 0 ? "\t" + l.Anchor : "")));
        return body;
    }

    /// <summary>연동 중(끊긴 관도 보냄) — 공급 점(배수지 · 탱크)에서 이어 가 닿지 않는 관의 가운데 자리(NetRepair.Build 의 끊긴 관 셈과 같은 규칙 · 공급 점이 없으면 안 셈).</summary>
    private static List<P2> CutOff(EpaMode.State s, List<List<P2>> lines)
    {
        var net = s.Built!.Net;
        var adj = new Dictionary<string, List<string>>();
        foreach (var hp in net.Pipes)
        {
            (adj.TryGetValue(hp.From, out var a1) ? a1 : adj[hp.From] = new()).Add(hp.To);
            (adj.TryGetValue(hp.To, out var a2) ? a2 : adj[hp.To] = new()).Add(hp.From);
        }
        var seen = new HashSet<string>();
        var todo = new Stack<string>(net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir).Select(n => n.Id));
        while (todo.Count > 0) { string id = todo.Pop(); if (!seen.Add(id)) continue; if (adj.TryGetValue(id, out var nb)) foreach (string q in nb) todo.Push(q); }
        var res = new List<P2>();
        if (seen.Count == 0) return res;
        for (int k = 0; k < net.Pipes.Count && k < s.Built.PipeOf.Count; k++)
        {
            int ri = s.Built.PipeOf[k];
            if (!seen.Contains(net.Pipes[k].From) && ri >= 0 && ri < s.Raw.Pipes.Count && s.Raw.Pipes[ri].Pts.Count >= 2) { res.Add(NetRepair.PointAt(s.Raw.Pipes[ri], 0.5)); lines.Add(s.Raw.Pipes[ri].Pts.ToList()); }
        }
        return res;
    }

    // ───────────────────────────────────────────────────────── 확인할 곳(잇지 않고 알리기만)
    // ★[JACK 1205 «참고자료 Civil3D_EPANET_평면관망_교차처리_설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»]
    //   설계기준: 평면 교차와 실제 연결을 같게 다루지 않는다 · 확정된 연결만 잇는다 · 미확정 교차가 남으면 해석 전에 알린다.
    //   우리 규칙: 끝을 관 위에 놓음(스냅) = 확정된 연결 → 나눠 잇는다 · 가운데끼리 엇갈림 = 상월 · 하월(1203) → 안 잇고 알리지도 않음(JACK 1205 «상하월은 표시하지 마») ·
    //   관 곁(보정범위 1 m 안)인데 안 닿은 막힌 끝 = 스냅이 안 걸린 것 → 안 잇고 빨간 원. 표시는 화면 그림(도면에 저장 안 함 · 연동 중에만).
    internal static List<P2> WarnLoose { get; private set; } = new();
    /// <summary>★[JACK 1208 «빨간 원 자리에 P○○ 관에서 0.○○ m»] 안 닿은 끝마다 — 가장 가까운(안 이어진) 관의 이름 · 거리 · 그 관 위의 자리.</summary>
    internal sealed record LooseNote(P2 At, string Near, double Dist, P2 NearAt)
    {
        internal string Text => (Near.Length > 0 ? Near + " " : "") + Dist.ToString(Dist < 0.1 ? "0.###" : "0.##", CultureInfo.InvariantCulture) + " m";
        internal string Say => (Near.Length > 0 ? Near + " 관에서 " : "곁의 관에서 ") + Dist.ToString(Dist < 0.1 ? "0.###" : "0.##", CultureInfo.InvariantCulture) + " m";
    }
    internal static List<LooseNote> WarnLooseInfo { get; private set; } = new();
    /// <summary>관의 EPANET 이름(없으면 "").</summary>
    internal static string PipeNameOf(EpaMode.State s, int i)
    {
        try { return i >= 0 && i < s.Raw.Pipes.Count && s.Raw.Pipes[i].Uid.Length > 0 ? s.P.Names.Of("P" + s.Raw.Pipes[i].Uid) : ""; } catch { return ""; }
    }
    /// <summary>이 자리(안 닿은 끝)의 «어느 관에서 몇 m»(없으면 null).</summary>
    internal static LooseNote? LooseAt(P2 at) => WarnLooseInfo.FirstOrDefault(q => Math.Abs(q.At.X - at.X) < 1e-6 && Math.Abs(q.At.Y - at.Y) < 1e-6);
    /// <summary>다른 관 가운데에 닿았는데 안 나뉜 끝(자동 분할 꺼짐) — 미확정 연결(재검토 1205 · 설계기준 «해석 전에 알림»).</summary>
    internal static List<P2> WarnTouch { get; private set; } = new();
    /// <summary>공급 점과 안 이어진 관의 가운데 자리(연동 중이면 EPANET 에도 감 — WarnCutSent · 아니면 해석에서 빠짐).</summary>
    internal static List<P2> WarnCut { get; private set; } = new();
    /// <summary>★[JACK 1206] 공급 점과 안 이어진 관도 EPANET 에 보냈다(연동 중 — 해석하면 EPANET 처럼 오류).</summary>
    internal static bool WarnCutSent { get; private set; }
    /// <summary>관은 있는데 공급 점(배수지 · 물탱크)이 하나도 없음 — 해석도 «안 이어진 관» 세기도 못 함.</summary>
    internal static bool WarnNoSource { get; private set; }
    /// <summary>확인할 곳이 바뀔 때마다 하나씩 — 열린 설명 창이 새로 그릴 때를 안다(같으면 그대로 — [보기 ▶] 차례가 안 풀리게).</summary>
    internal static int WarnVer { get; private set; }
    /// <summary>알림을 셀 때의 오차범위 · 보정범위(m) — 안내 글에 그 값을 쓴다(검토 1205: 1 cm · 1 m 고정 글은 바꾸면 틀림).</summary>
    internal static double WarnTol { get; private set; } = 0.01;
    internal static double WarnGap { get; private set; } = 1.0;
    private const int MaxMarks = 500;
    private static readonly List<Entity> _marks = new();
    private static Document? _marksDoc;
    /// <summary>명령이 끝났으니 표시를 다시 그릴 것(한가할 때).</summary>
    private static bool _marksAgain;
    private static int _marksSaid = -1;
    /// <summary>★[JACK 1205 «자동 분할을 켜고 끄는 단추는 어디 있어?»] 연동한 도면의 자동 분할(마지막 보내기 때 읽은 값) — 도킹 위 단추에 보인다.</summary>
    internal static bool JoinOn { get; set; } = true;

    private static void SetWarn(List<P2> loose, List<P2> touch, List<P2> cut, bool noSrc, RepairOptions o)
    {
        bool same = noSrc == WarnNoSource && loose.SequenceEqual(WarnLoose) && touch.SequenceEqual(WarnTouch) && cut.SequenceEqual(WarnCut) && o.Tol == WarnTol && o.Gap == WarnGap;
        WarnNoSource = noSrc; WarnLoose = loose; WarnTouch = touch; WarnCut = cut; WarnTol = o.Tol; WarnGap = o.Gap;
        if (!same) { WarnVer++; _cutShow = null; }
    }

    /// <summary>마지막 보내기에서 도면 다시 읽기가 알린 것(없으면 "") — 상태 띠에도.</summary>
    internal static string LastSyncNote { get; private set; } = "";
    /// <summary>★[JACK 1205] 마지막 보내기에서 분기 자리의 캐드 선을 자른 것(«캐드 선 n개를 분기 자리에서 자름» — 없으면 "") — 상태 띠에도.</summary>
    internal static string LastCutNote { get; private set; } = "";
    /// <summary>★[JACK 1206] 마지막 보내기의 펌프 · 밸브 기호 맞추기 알림(그린 · 지운 기호 · 기호를 지운 펌프 · 밸브 — 없으면 "").</summary>
    internal static string LastSymNote { get; private set; } = "";
    /// <summary>★[검토 1206 2차 M3] 마지막 보내기에서 «관망에 없는 이름이라 안 보낸 제어 · 규칙 n줄 …»(없으면 "") — 연동 상태 띠.</summary>
    internal static string LastCtrlNote { get; private set; } = "";

    // ★[JACK 1205 되돌리기] 되돌리기 · 다시 하기(U · UNDO · REDO · MREDO)가 지켜보는 선을 바꿨으면 그 뒤 첫 보내기는 분기 자리 캐드 선을 안 자른다 —
    //   되돌린 자르기를 곧바로 다시 자르면 UNDO 를 눌러도 자르기만 되풀이되어 앞 명령(선 끝 옮기기 · 그리기)까지 못 되돌아간다
    private static bool _undoNoCut;
    /// <summary>
    /// ★[검토 1205 보통 1] 되돌리기 뒤 다음 «새 선 받기»에서 연동 중 관망 레이어에 그린 선(_drawn) 가운데 관 자료에 없는 것을 다시 넣는다 —
    /// 새 선을 관으로 넣은 보내기를 되돌리면 선은 도면에 남고 관 자료에서만 빠지는데, 모아 둔 새 선은 이미 비워 영영 빠졌다.
    /// </summary>
    private static bool _undoRescan;
    /// <summary>
    /// ★[검토 1205 N1 · N10] 되돌리기(U · UNDO · REDO · MREDO)가 관 자료나 지켜보는 선을 실제로 바꿨을 때만 다시 보낸다
    /// (전: U 마다 다시 보내 — 상관없는 명령의 U 도 두 번 눌러야 했고, 다시 보낸 것이 새 명령이라 REDO 가 안 됐다).
    ///  · _dataDb · _dataHash = 마지막으로 저장한 관 자료(PipeStore «HYDRO» 글)의 지문(HydroOps.Save → DataSaved) — U 뒤 지금 글의 지문과 견줌
    ///  · _undoBase = 되돌리기 뒤 다시 보낸 보내기의 출발 자료 지문 — 그 보내기만 되돌린 U 는 자료가 이 지문으로 돌아온다 → 또 보내지 않음(끝없는 U 막기).
    ///    그 뒤 자료를 저장하면(다른 보내기 · 받기) 풀린다. 전: «맨 위 묶음 = 다시 보낸 것» 깃발을 명령 이름으로 지워 되돌리기 기록이 없는 명령(QSAVE) · 취소된 명령이
    ///    깃발을 지우면 한 바퀴 더 돌았다(N10) — 이제 자료 지문만 보므로 명령 이름과 상관없다
    ///  · _inUndo = 되돌리기 명령 안(시작 ~ 끝) — 그사이 지켜보는 선의 고침 · 지움 · 되살림은 _dirty 대신 모아(_undoTouched · _undoLines) 끝에서 견줌:
    ///    고쳐진 선은 모양 지문 · 레이어가 마지막으로 보낸 것과 다를 때만 «바뀜»(OD 만 되돌아간 것 = 안 바뀜 — Q-b)
    /// </summary>
    private static IntPtr _dataDb;      // 도면(같은 도면이라도 Database 감싸개는 새로 올 수 있어 속 포인터로 — HydroOps.Save 와 같이)
    private static ulong _dataHash, _undoBase, _undoNext;
    private static bool _inUndo, _undoLines;
    private static readonly HashSet<string> _undoTouched = new();
    /// <summary>마지막 보내기 때 관이 된 설계 평면선의 모양 지문 · 레이어(손잡이 → «지문|레이어») — 되돌리기가 그 선을 실제로 바꿨는지 견줌.</summary>
    private static Dictionary<string, string> _sentShape = new();

    private static bool IsUndo(string? cmd) => (cmd ?? "").ToUpperInvariant() is "U" or "UNDO" or "REDO" or "MREDO";

    /// <summary>관 자료 글의 지문(64비트) — 되돌리기가 관 자료를 바꿨는지 견주는 데만.</summary>
    private static ulong Hash(string text)
    {
        ulong h = 1469598103934665603UL ^ (ulong)text.Length;
        var w = System.Runtime.InteropServices.MemoryMarshal.Cast<char, ulong>(text.AsSpan());
        foreach (ulong v in w) { h ^= v; h *= 1099511628211UL; h ^= h >> 29; }
        for (int i = w.Length * 4; i < text.Length; i++) { h ^= text[i]; h *= 1099511628211UL; }
        return h;
    }

    /// <summary>
    /// ★[검토 1206 칸 재검토] 관 자료 글의 지문 — 판정 기준(맨 위 «Criteria» 칸)은 빼고 잰다: 칸의 [기준 적용]은 기준만 바꿔 저장하므로 그것을 되돌린 U 에
    /// EPANET 으로 다시 보내지 않게(관망은 그대로 — 전: 지문이 달라 한 번 다시 보내 깜박이고 고르던 것이 풀림). 글은 HydroOps.Save 의 JSON(들여쓰기 없음).
    /// </summary>
    private static ulong DataHash(string json)
    {
        const string key = "\"Criteria\":";
        int depth = 0;
        bool str = false;
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
            if (c == '"')
            {
                if (depth == 1 && string.CompareOrdinal(json, i, key, 0, key.Length) == 0)
                {
                    int j = i + key.Length, d = 0;
                    bool s = false;
                    for (; j < json.Length; j++)
                    {
                        char e = json[j];
                        if (s) { if (e == '\\') j++; else if (e == '"') s = false; continue; }
                        if (e == '"') s = true;
                        else if (e is '{' or '[') d++;
                        else if (e is '}' or ']') { if (d == 0) break; if (--d == 0) { j++; break; } }
                        else if (e == ',' && d == 0) break;
                    }
                    if (j < json.Length && json[j] == ',') j++;
                    return Hash(string.Concat(json.AsSpan(0, i), json.AsSpan(Math.Min(j, json.Length))));
                }
                str = true;
                continue;
            }
            if (c is '{' or '[') depth++;
            else if (c is '}' or ']') depth--;
        }
        return Hash(json);
    }

    /// <summary>
    /// HydroOps.Save 가 관 자료를 저장할 때마다(연동 중) — 지문을 적어 두고, 되돌리기 뒤 다시 보낸 것의 «출발 자료» 표시는 푼다.
    /// ★[검토 1205 F5] 연동한 도면의 저장일 때만 — 전: 다른 도면(모형 탭 EPANET 모드 · 다른 도면의 [INP 생성])의 저장도 적어, 연동한 도면의 되돌리기가 «자료 바뀜»으로 보아 또 보냈다.
    /// </summary>
    internal static void DataSaved(Database db, string json)
    {
        if (!Linked || Doc == null) return;
        try { if (Doc.Database.UnmanagedObject != db.UnmanagedObject) return; } catch { return; }
        _dataDb = db.UnmanagedObject; _dataHash = DataHash(json); _undoBase = 0;
    }

    /// <summary>문서의 명령이 시작할 때 — 연동한 도면의 되돌리기 명령이면 그 사이 선 사건을 모은다(AfterUndo 에서 견줌).</summary>
    internal static void BeforeUndo(Document d, string cmd)
    {
        _inUndo = Linked && ReferenceEquals(d, Doc) && IsUndo(cmd);
        if (_inUndo) { _undoTouched.Clear(); _undoLines = false; }
    }

    /// <summary>
    /// 문서의 명령이 끝났을 때(마침 · 취소 · 실패) — 되돌리기였으면: 다음 새 선 받기에서 빠진 새 선을 다시 찾음 · OD 기준을 다시 읽을 선을 적음 ·
    /// 관 자료(지문)나 지켜보는 선(모양 · 레이어 · 지움)이 마지막으로 보낸 것과 달라졌을 때만 다음 한가할 때 다시 보냄(그 보내기는 분기 자리 캐드 선을 안 자름).
    /// ★[검토 1205 Q1] 새 선만 받은 보내기를 U 로 되돌린 것 = 관 자료가 바뀜 → 다시 보냄(그대로).
    /// </summary>
    internal static void AfterUndo(Document d, string cmd)
    {
        bool inUndo = _inUndo;
        _inUndo = false;
        if (!Linked || !ReferenceEquals(d, Doc) || !IsUndo(cmd)) return;
        HydroOps.ModelLinksForget();      // 되돌리기 — 모형 관 선의 짝 표도 버림(다음 보내기에서 다시 훑어 맞춤)
        // ★[JACK 1211 즉각 반영] 되돌리기(U · REDO)는 글 판 번호(PipeStore.TextVer)를 안 올린다 → 이어 쓸 관 자료를 버림(다음 보내기는 도면에서 다시 읽음) ·
        //   보내기가 만든 · 지운 절점 기호도 되살아나거나 사라짐 → 다음 맞추기는 통째로 · 새 선이 빠졌으면 그 임시 기호도 걷게 한가할 때 다시 셈
        _kept = null; EpaNodeDots.NeedFull(); _tmpAgain = true;
        _odNodeBase.Clear(); _odNodeSel.Clear(); _odNodeCheck = false;      // [독립 검토 1210] 절점 OD — 되돌린 옛 줄을 사람 고침으로 받지 않게
        var touched = _undoTouched.ToList();
        _undoTouched.Clear();
        bool lines = _undoLines;
        _undoLines = false;
        _undoRescan = true;
        var db = d.Database;
        ulong now = 0;
        bool read = true;
        try { now = DataHash(PipeStore.GetText(db, HydroOps.Key)); }
        catch (System.Exception ex) { read = false; PipeLog.Line("[EPANET 도킹] 되돌리기 — 관 자료 못 읽음(다시 보냄) · " + ex.Message); }
        bool moved = !read || _dataDb != db.UnmanagedObject || now != _dataHash;      // 관 자료 글이 바뀜(다시 보낸 것만 되돌린 것 포함)
        bool data = moved && (_undoBase == 0 || now != _undoBase);
        if (!lines && touched.Count > 0) lines = ShapeChanged(db, touched);
        if (!inUndo && _dirty) lines = true;      // 되돌리기의 시작을 못 봄(시험 · 드묾) — 그사이 사건은 _dirty 로 갔다
        _dataDb = db.UnmanagedObject; _dataHash = now;
        // ★[검토 1205 F1] OD 기준 = 그 관 자료 지문에서 우리가 적은 OD(되돌리기가 OD 도 그때로 되돌렸다 — 아직 안 받은 사람 고침만 다름 → 다음 보내기의 OdPull 이 받음) ·
        //   사본이 없으면(연동 전 자료 등) 다음 보내기가 OD 를 받지 않고 기준을 지금 OD 로 다시 읽음(전과 같음). 관 자료가 그대로인 되돌리기는 기준도 그대로
        //   (전: 되돌리기 사이 고쳐진 선의 기준을 지금 OD 로 다시 읽어 아직 안 받은 사람 고침이 덮였다)
        if (moved)
        {
            _dataGrid = default;      // ★[검토 1206 2차 N2] 되돌리기는 글 값 판 번호를 안 올림 — 닿음 찾기의 저장된 관 자료 격자를 버림
            if (read && _odSnaps.TryGetValue(now, out var snap)) { _odBase.Clear(); foreach (var (h, v) in snap) _odBase[h] = v; _odRebaseAll = false; }
            else if (_odBase.Count > 0) _odRebaseAll = true;
        }
        if (!data && !lines)
        {
            PipeLog.Line("[EPANET 도킹] 되돌리기 — 관 자료 · 관망 선 그대로(다시 안 보냄)");
            return;
        }
        _undoNext = now;      // 다시 보내기의 출발 자료(그 보내기가 저장하면 _undoBase)
        _undoNoCut = true;
        _dirty = true; _dirtyAt = DateTime.UtcNow;
        PipeLog.Line("[EPANET 도킹] 되돌리기 — " + (data ? "관 자료" : "") + (data && lines ? " · " : "") + (lines ? "관망 선" : "") + " 바뀜 → 다시 보냄(분기 자리 캐드 선은 안 자름)");
    }

    /// <summary>되돌리기 사이 고쳐진 지켜보는 선 가운데 모양(지문) · 레이어가 마지막으로 보낸 것과 달라졌거나 지워진 것이 있나(OD 만 되돌아간 것 = 안 바뀜 · Q-b).</summary>
    private static bool ShapeChanged(Database db, List<string> handles)
    {
        try
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            foreach (string h in handles)
            {
                var id = CivilUtil.FromHandle(db, h);
                if (id.IsNull || id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity ent) return true;
                if (!_sentShape.TryGetValue(h, out string? was) || was != HydroOps.EntitySig(tr, ent) + "|" + ent.Layer) return true;
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>시험용 — 분기 자리 자르기(CutTees) 바로 뒤에 부른다(그 뒤 보내기가 실패해도 잘린 선과 관 자료가 맞는지 재려고). 실사용에서는 늘 null.</summary>
    internal static Action? AfterCutForTest;

    /// <summary>확인할 곳 한 줄 요약(없으면 "").</summary>
    internal static string WarnNote()
    {
        var parts = new List<string>();
        if (WarnNoSource) parts.Add("공급 점 없음(해석 못 함 · 안 이어진 관도 못 셈)");
        if (WarnLoose.Count > 0) parts.Add($"안 닿은 끝 {WarnLoose.Count:N0}곳(스냅 확인)");
        if (WarnTouch.Count > 0) parts.Add($"닿았지만 안 이은 끝 {WarnTouch.Count:N0}곳(자동 분할 꺼짐)");
        if (WarnCut.Count > 0) parts.Add($"공급 점과 안 이어진 관 {WarnCut.Count:N0}개" + (WarnCutSent ? "(EPANET 에도 감 — 해석하면 오류)" : "(EPANET 에 안 감)"));
        return string.Join(" · ", parts);
    }

    /// <summary>확인할 곳에 화면 표시 — 연동 중 · 그 도면이 앞일 때만. 앞 표시는 지운다. 크기 = 지금 화면 높이에 맞춤.</summary>
    private static void DrawMarks(Document doc)
    {
        ClearMarks();
        if (!Linked || PipeLog.Headless || !ReferenceEquals(Doc, doc) || !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return;
        if (WarnLoose.Count + WarnTouch.Count == 0 && _cutShow == null) { _marksSaid = 0; return; }
        try
        {
            double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture);
            double r = Math.Max(view, 1) * 0.008;
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            _marksDoc = doc;      // 그리기 전에(중간에 실패해도 지울 때 그린 도면을 안다 — 검토 1205)
            void Add(Entity e) { _marks.Add(e); tm.AddTransient(e, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, 128, new IntegerCollection()); }
            foreach (var q in WarnLoose.Take(MaxMarks)) Add(new Circle(new Point3d(q.X, q.Y, 0), Vector3d.ZAxis, r) { ColorIndex = 1 });      // 빨간 원 = 안 닿은 끝
            foreach (var q in WarnTouch.Take(MaxMarks)) Add(new Circle(new Point3d(q.X, q.Y, 0), Vector3d.ZAxis, r * 0.7) { ColorIndex = 4 });      // 하늘색 원 = 닿았지만 안 이음(자동 분할 꺼짐)
            // ★[JACK 1208] 빨간 원 곁에 «어느 관에서 몇 m» + 그 관까지 잇는 가는 빨간 선(벌어진 틈이 어디인지) — 글은 실패해도 원은 남게 따로
            try
            {
                foreach (var q in WarnLooseInfo.Take(MaxMarks))
                {
                    if (q.Dist > 1e-6) Add(new Line(new Point3d(q.At.X, q.At.Y, 0), new Point3d(q.NearAt.X, q.NearAt.Y, 0)) { ColorIndex = 1 });
                    Add(new DBText { Position = new Point3d(q.At.X + r * 1.15, q.At.Y + r * 0.5, 0), Height = r * 0.7, TextString = q.Text, ColorIndex = 1, TextStyleId = doc.Database.Textstyle });
                }
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 안 닿은 끝 글 — " + ex.Message); }
            // ★[JACK 1207 «공급점과 안 이어진 관은 누르면 그 안 이어진 덩어리 전체가 가시적이게»] [보기 ▶]로 고른 덩어리 — 굵은 자홍 선(굵기 = 화면 높이에 맞춤)
            if (_cutShow != null)
                foreach (var (ln, col) in _cutShow.Take(MaxMarks * 8))
                {
                    var pl = new Polyline(ln.Count) { ColorIndex = col, ConstantWidth = Math.Max(view, 1) * 0.004 };
                    for (int k = 0; k < ln.Count; k++) pl.AddVertexAt(k, new Point2d(ln[k].X, ln[k].Y), 0, 0, 0);
                    pl.ConstantWidth = Math.Max(view, 1) * 0.004;
                    Add(pl);
                }
            doc.Editor.UpdateScreen();
            // 그린 수가 바뀔 때만 기록(사라졌다는 말이 또 나오면 그때 그린 수를 기록으로 본다)
            if (_marks.Count != _marksSaid) { _marksSaid = _marks.Count; PipeLog.Line($"[EPANET 도킹] 확인할 곳 표시 {_marks.Count}개(안 닿은 끝 {WarnLoose.Count} · 안 이은 끝 {WarnTouch.Count})"); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 확인할 곳 표시 — " + ex.Message); }
    }

    /// <summary>확인할 곳 표시를 지운다 — 그린 도면이 앞이면 바로, 아니면 그 도면이 앞에 올 때(강조와 같은 규칙).</summary>
    internal static void ClearMarks()
    {
        if (_marks.Count == 0) return;
        if (_marksDoc != null && !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, _marksDoc)) { _stale.Add((_marksDoc, _marks.ToList())); _marks.Clear(); _marksDoc = null; return; }
        var d = _marksDoc;
        EraseNow(_marks);
        _marksDoc = null;
        try { d?.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 명령 밖([연동 끊기] · 알림이 0 이 됨)에서도 지운 표시가 바로 사라지게(검토 1205)
    }

    // ───────────────────────────────────────────────────────── 새 선의 임시 절점 기호(바로 보이기)
    // ★[JACK 1211 «즉각 되게 해 주고 사용자가 눈치 채지 않는 방법으로 업데이트되는 식으로 가자» · 계획_연동_즉각반영 2단계 «바로 보이기»]
    //   새 선이 관망에 붙은 것을 알아챈 그 자리(한가할 때 — 관망 레이어에 그린 새 선 · 관망에 닿아 받은 선)에서 그 선의 양 끝에 절점 기호를 곧바로 붙인다
    //   (보낸 관망의 절점과 겹친 끝 · 다른 새 선과 겹친 끝은 건너뜀). 화면 그림(transient)이라 도면 객체가 아니다 — 되돌리기 · 저장 · 도면 닫기와 얽히지 않는다.
    //   크기 · 색은 진짜 절점 기호와 같게(EpaNodeDots.NowRadius) — 사람에겐 «벌써 반영됨»으로 보인다.
    //   무거운 일(관 자료 저장 · 관망 만들기 · INP · EPANET 다시 읽기)은 손을 뗀 사이 묶어서(OnIdle · HandsOff) — 그 보내기가 끝나면 진짜 기호로 바뀌고 이것은 걷는다(Prepare 끝).
    //   남는 때: 저장 실패(«못 넣음» 알림 · 다음 차례에) · EPANET 고침이 오는 중(ExportBusy · _refused · SyncHeld — 받은 뒤 보냄) · 작성기 창이 열림(닫으면 이어서).
    //   걷는 때: U · 지우기로 그 선이 빠짐(한가할 때 다시 셈) · 연동 끔(SetLinked) · 도면 닫음(_orphans 로 붙들어 둠 — 강조 · 표시와 같은 규칙).
    private static readonly List<Entity> _tmp = new();
    private static Document? _tmpDoc;
    private static List<P2> _tmpPts = new();
    private static double _tmpR;
    private static DateTime _tmpAt;
    private static bool _tmpAgain;

    /// <summary>모아 둔 새 선(_newIds)의 양 끝 가운데 보낸 관망의 절점이 없는 자리(겹친 끝은 하나) — 임시 기호를 붙일 곳.</summary>
    private static List<P2> TmpWant(Database db)
    {
        var res = new List<P2>();
        List<ObjectId> ids;
        lock (_newIds) ids = _newIds.Distinct().ToList();
        if (ids.Count == 0) return res;
        double tol = Math.Max(_netTol, 1e-6);
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var id in ids)
        {
            if (id.IsNull || id.IsErased || id.Database != db) continue;
            try
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Curve c) continue;
                var pts = CurvePts(c);
                if (pts.Count < 2) continue;
                foreach (var e in new[] { pts[0], pts[^1] })
                {
                    if (res.Any(q => Dist(q, e) <= tol)) continue;
                    if (_nodes.Values.Any(n => Math.Abs(n.X - e.X) <= tol && Math.Abs(n.Y - e.Y) <= tol)) continue;      // 이미 절점(진짜 기호가 있음)
                    res.Add(e);
                }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        return res;
    }

    /// <summary>임시 기호를 지금 모아 둔 새 선에 맞춘다 — 한가할 때(연동 중 · 이 도면 · 명령 없음). 바뀐 것이 없으면 그대로(0.25초마다 다시 셈 · 화면 배율이 바뀌면 크기도).</summary>
    private static void TmpRefresh(Document doc)
    {
        if (PipeLog.Headless) return;
        bool force = _tmpAgain;
        _tmpAgain = false;
        if (PendingNew == 0) { if (_tmp.Count > 0) TmpClear(); return; }
        if (!force && (DateTime.UtcNow - _tmpAt).TotalSeconds < 0.25) return;
        _tmpAt = DateTime.UtcNow;
        try
        {
            var want = TmpWant(doc.Database);
            double r = EpaNodeDots.NowRadius();
            bool same = !force && _tmp.Count > 0 && want.Count == _tmpPts.Count && Math.Abs(r / Math.Max(_tmpR, 1e-12) - 1) < 0.02
                && want.Zip(_tmpPts).All(t => Dist(t.First, t.Second) < 1e-9);
            if (same) return;
            int was = _tmpPts.Count;
            if (_tmp.Count > 0) TmpClear();
            if (want.Count == 0 || !(r > 0)) return;
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            _tmpDoc = doc;      // 그리기 전에(중간에 실패해도 지울 때 그린 도면을 안다 — 표시와 같음)
            foreach (var q in want.Take(MaxMarks))
            {
                // 진짜 접합점 기호와 같은 꼴 — 채운 점(가운데 선 반지름 r/2 · 굵기 r = 반지름 r 인 채운 원)
                var pl = new Polyline { Closed = true, ColorIndex = 7 };
                pl.AddVertexAt(0, new Point2d(q.X - r / 2, q.Y), 1, r, r);
                pl.AddVertexAt(1, new Point2d(q.X + r / 2, q.Y), 1, r, r);
                _tmp.Add(pl);
                tm.AddTransient(pl, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, 128, new IntegerCollection());
            }
            _tmpPts = want; _tmpR = r;
            doc.Editor.UpdateScreen();
            if (want.Count != was) PipeLog.Line($"[EPANET 도킹] 연동 — 새 선 {PendingNew}개 · 임시 절점 기호 {_tmp.Count}개(손을 떼면 EPANET 에 넣음)");      // 개수가 바뀔 때만(확대 · 축소로 다시 그릴 때는 안 남김)
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 임시 절점 기호 — " + ex.Message); }
    }

    /// <summary>임시 기호를 걷는다 — 그린 도면이 앞이면 바로, 아니면 그 도면이 앞에 올 때(표시 · 강조와 같은 규칙).</summary>
    private static void TmpClear()
    {
        _tmpPts = new(); _tmpR = 0;
        if (_tmp.Count == 0) return;
        if (_tmpDoc != null && !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, _tmpDoc)) { _stale.Add((_tmpDoc, _tmp.ToList())); _tmp.Clear(); _tmpDoc = null; return; }
        var d = _tmpDoc;
        EraseNow(_tmp);
        _tmpDoc = null;
        try { d?.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>시험용 — 지금 그려 둔 임시 절점 기호 수.</summary>
    internal static int TmpCount => _tmp.Count;

    /// <summary>공급 점과 안 이어진 관의 모양(<see cref="WarnCut"/> 와 같은 차례).</summary>
    internal static List<List<P2>> WarnCutLines { get; private set; } = new();
    /// <summary>[보기 ▶]로 고른 «안 이어진 덩어리»의 관들 — 확인할 곳이 바뀌면 지움.</summary>
    private static List<(List<P2> Line, short Color)>? _cutShow;
    /// <summary>덩어리마다 다른 색(빨강 = 안 닿은 끝 원 · 하늘 = 안 이은 끝 원 과 겹치지 않게 고름).</summary>
    private static readonly short[] GroupColors = { 6, 2, 3, 30, 5, 210, 140, 50, 190, 110, 40, 230 };
    internal static bool CutColorsOn => _cutShow != null && _cutAll;
    private static bool _cutAll;

    /// <summary>안 이어진 관을 끝이 맞닿은 것끼리(오차범위의 2배 안) 덩어리로 묶는다 — 큰 덩어리부터.</summary>
    internal static List<List<List<P2>>> CutGroups()
    {
        var lines = WarnCutLines;
        double cell = Math.Max(WarnTol, 1e-6);      // 절점 묶기와 같은 오차범위 — 더 넓히면 미세하게 끊긴 두 덩어리가 하나로 보인다
        var parent = Enumerable.Range(0, lines.Count).ToArray();
        int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        var at = new Dictionary<(long, long), List<(int I, P2 P)>>();
        for (int i = 0; i < lines.Count; i++)
            foreach (var e in new[] { lines[i][0], lines[i][^1] })
            {
                long cx = (long)Math.Floor(e.X / cell), cy = (long)Math.Floor(e.Y / cell);
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (at.TryGetValue((cx + dx, cy + dy), out var near))
                            foreach (var (j, q) in near) if (Math.Sqrt((q.X - e.X) * (q.X - e.X) + (q.Y - e.Y) * (q.Y - e.Y)) <= cell) parent[Root(i)] = Root(j);
                (at.TryGetValue((cx, cy), out var here) ? here : at[(cx, cy)] = new()).Add((i, e));
            }
        return Enumerable.Range(0, lines.Count).GroupBy(Root).Select(g => g.Select(i => lines[i]).ToList()).OrderByDescending(g => g.Count).ToList();
    }

    /// <summary>★[JACK 1207] 설명 창의 [보기 ▶](안 이어진 관) — k 번째 덩어리 전체가 화면에 들어오게 하고 굵은 자홍 선으로. 반환 = 덩어리 수 · 그 덩어리의 관 수.</summary>
    internal static (int Groups, int Pipes) ShowCutGroup(int k)
    {
        var doc = Doc;
        if (doc == null || PipeLog.Headless || !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return (0, 0);
        try
        {
            var groups = CutGroups();
            if (groups.Count == 0) return (0, 0);
            var g = groups[((k % groups.Count) + groups.Count) % groups.Count];
            if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE"), CultureInfo.InvariantCulture) != 1) { EpaDock.Status("확인할 곳 보기 — 모형 탭에서"); return (groups.Count, g.Count); }
            double x0 = g.Min(l => l.Min(q => q.X)), x1 = g.Max(l => l.Max(q => q.X)), y0 = g.Min(l => l.Min(q => q.Y)), y1 = g.Max(l => l.Max(q => q.Y));
            using (doc.LockDocument())
            {
                using var v = doc.Editor.GetCurrentView();
                var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
                var c = new Point3d((x0 + x1) / 2, (y0 + y1) / 2, 0).TransformBy(toDcs);
                v.CenterPoint = new Point2d(c.X, c.Y);
                double ratio = v.Width / Math.Max(v.Height, 1e-9);
                double h = Math.Max(Math.Max((y1 - y0) * 1.3, (x1 - x0) * 1.3 / Math.Max(ratio, 1e-9)), 30);      // 덩어리 전체 + 둘레 · 적어도 30 m
                v.Height = h; v.Width = h * ratio;
                doc.Editor.SetCurrentView(v);
                _cutShow = g.Select(l => (l, (short)6)).ToList(); _cutAll = false;
                DrawMarks(doc);
            }
            EpaDock.Status($"안 이어진 덩어리 {((k % groups.Count) + groups.Count) % groups.Count + 1}/{groups.Count} — 관 {g.Count:N0}개(자홍 선)");
            return (groups.Count, g.Count);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 안 이어진 덩어리 보기 — " + ex.Message); return (0, 0); }
    }

    /// <summary>★[JACK 1207 «배수지로부터 어디에도 연결되어 있지 않은 덩어리 그룹을 그룹별로 색상으로 — 사용자는 그 색상 경계를 확대해서 확인»]
    /// 안 이어진 덩어리를 모두 덩어리마다 다른 색 굵은 선으로(켜고 끄기). 켤 때 덩어리 전체가 화면에 들어오게. 색이 바뀌는 자리 = 끊긴 자리. 반환 = 덩어리 수(끄면 0).</summary>
    internal static int ToggleCutColors()
    {
        var doc = Doc;
        if (doc == null || PipeLog.Headless || !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return 0;
        try
        {
            if (CutColorsOn) { _cutShow = null; _cutAll = false; using (doc.LockDocument()) DrawMarks(doc); EpaDock.Status("덩어리 색 끔"); return 0; }
            var groups = CutGroups();
            if (groups.Count == 0) { EpaDock.Status("안 이어진 관 없음"); return 0; }
            if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE"), CultureInfo.InvariantCulture) != 1) { EpaDock.Status("덩어리 색 보기 — 모형 탭에서"); return 0; }
            var show = new List<(List<P2>, short)>();
            for (int k = 0; k < groups.Count; k++) foreach (var l in groups[k]) show.Add((l, GroupColors[k % GroupColors.Length]));
            double x0 = show.Min(t => t.Item1.Min(q => q.X)), x1 = show.Max(t => t.Item1.Max(q => q.X)), y0 = show.Min(t => t.Item1.Min(q => q.Y)), y1 = show.Max(t => t.Item1.Max(q => q.Y));
            using (doc.LockDocument())
            {
                using var v = doc.Editor.GetCurrentView();
                var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
                var c = new Point3d((x0 + x1) / 2, (y0 + y1) / 2, 0).TransformBy(toDcs);
                v.CenterPoint = new Point2d(c.X, c.Y);
                double ratio = v.Width / Math.Max(v.Height, 1e-9);
                double h = Math.Max(Math.Max((y1 - y0) * 1.2, (x1 - x0) * 1.2 / Math.Max(ratio, 1e-9)), 30);
                v.Height = h; v.Width = h * ratio;
                doc.Editor.SetCurrentView(v);
                _cutShow = show; _cutAll = true;
                DrawMarks(doc);
            }
            EpaDock.Status($"안 이어진 덩어리 {groups.Count:N0}개 — 덩어리마다 다른 색(색이 바뀌는 자리 = 끊긴 자리 · 확대하면 선 굵기는 명령 뒤에 맞춰짐)");
            PipeLog.Line($"[EPANET 도킹] 덩어리 색 — {groups.Count}개 · 관 {show.Count}개 · 큰 것 {string.Join(" · ", groups.Take(8).Select(g => g.Count))}");
            return groups.Count;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 덩어리 색 — " + ex.Message); return 0; }
    }

    /// <summary>설명 창의 [보기 ▶] — 그 자리를 화면 가운데로(화면 높이 30 m 보다 넓으면 그만큼 확대) · 표시를 새 크기로 다시 그림.</summary>
    internal static void ShowAt(P2 at)
    {
        var doc = Doc;
        if (doc == null || PipeLog.Headless || !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return;
        try
        {
            // 배치 탭이면 옮기지 않음(종이 공간 뷰를 모형 좌표로 옮기면 빈 화면 — 검토 1205)
            if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE"), CultureInfo.InvariantCulture) != 1) { EpaDock.Status("확인할 곳 보기 — 모형 탭에서"); return; }
            using (doc.LockDocument())
            {
                using var v = doc.Editor.GetCurrentView();
                var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
                var c = new Point3d(at.X, at.Y, 0).TransformBy(toDcs);
                v.CenterPoint = new Point2d(c.X, c.Y);
                const double H = 30;
                if (v.Height > H) { v.Width = v.Width * H / v.Height; v.Height = H; }
                doc.Editor.SetCurrentView(v);
                DrawMarks(doc);
            }
            if (LooseAt(at) is { } ln) EpaDock.Status("안 닿은 끝 — " + ln.Say);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 확인할 곳 보기 — " + ex.Message); }
    }

    /// <summary>INP 를 둘 폴더 — 저장된 도면이면 그 옆 «도면이름_수리검토», 아니면 문서\DH관로\수리검토.</summary>
    internal static string WorkDir(Document doc)
    {
        if (PipeLog.Headless) return Path.Combine(Path.GetTempPath(), "dhpipe-epadock-test");      // 화면 없는 시험은 사용자 문서 폴더에 안 쌓음
        try
        {
            string f = doc.Database.Filename ?? "";
            if (doc.IsNamedDrawing && f.Length > 0 && File.Exists(f))
                return Path.Combine(Path.GetDirectoryName(f)!, Path.GetFileNameWithoutExtension(f) + "_수리검토");
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DH관로", "수리검토");
    }

    /// <summary>실시간 연동이 갈아 쓰는 INP 의 이름(확장자 없이).</summary>
    internal const string LiveName = "수리검토_연동";

    /// <summary>
    /// 임시 이름으로 다 쓴 뒤 바꿔치기(읽는 쪽이 반쯤 쓴 파일을 보지 않게). 대상이 열려 있으면 0.1초 간격으로 세 번 더 해 본다.
    /// 돌려줌 = 바꿈 · 못 바꿈(열려 있음 — IOException · UnauthorizedAccessException). 그 밖의 예외는 그대로 던진다.
    /// </summary>
    private static bool TrySwap(string path, string text, Encoding enc)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, enc);
        for (int k = 0; ; k++)
        {
            try { File.Move(tmp, path, true); return true; }
            catch (System.Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (k >= 3) { try { File.Delete(tmp); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } PipeLog.Line($"[EPANET 도킹] 바꿔치기 못 함 — {Path.GetFileName(path)} · {ex.Message}"); return false; }
                System.Threading.Thread.Sleep(100);
            }
            catch { try { File.Delete(tmp); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } throw; }
        }
    }

    /// <summary>같은 이름이 있으면 _2 · _3 … (덮어쓰지 않음).</summary>
    private static string Unique(string stem, string ext)
    {
        string p = stem + ext;
        for (int i = 2; File.Exists(p); i++) p = $"{stem}_{i}{ext}";
        return p;
    }

    private static void Use(Document doc, Map map, string inpText, EpaDockInp.Data? epaSame = null)
    {
        bool sameDoc = ReferenceEquals(Doc, doc);
        if (!sameDoc) { _odBase.Clear(); _selWatch.Clear(); ClearDrawn(); _cutFail.Clear(); _undoRescan = false; _odSnaps.Clear(); _odSnapOrder.Clear(); _odRebaseAll = false; }      // 다른 도면 — 손잡이가 다른 도면의 것
        Doc = doc; Cur = map; Sent = epaSame ?? EpaDockInp.Read(inpText); _cadSent = Sent;
        // ★[검토 1206 조건 1] EPANET 이 가진 것 = 이것(거절되면 바로 전 것으로) · 옛 표식 받아 주기는 끝
        _epaHad = sameDoc ? _epaHas : null;
        _epaHas = (map.Token, Sent);
        _epaBase = null;
        // ★[JACK 1211 즉각] 온전한 보내기 — 새 선 어림(임시 이름)의 사슬은 여기서 끝(이 보내기가 임시 것을 진짜로 바꿈) · 받기가 늦게 온 임시 표식을 걷어 내는 기록(_provOf)은 남김
        _chain = null;
        lock (_sketched) _sketched.Clear();
        _tmpSrc.Clear(); _sketchDwgSplit = false;      // ★[JACK 1211 «관로가 끊어지는 게 늦어»] 어림의 임시 관 원본 · 도면 선 나눔 표시도 끝
        _editNSent = _editN;
        if (!sameDoc) { _refused = false; _epaKnown.Clear(); _lastPull = null; _runAfter = false; }
        Know(map.Token, Sent);
        _links.Clear(); _nodes.Clear(); _byHandle.Clear();
        foreach (var l in map.Links)
        {
            _links[l.Id] = l;
            if (l.Handle.Length == 0) continue;
            if (!_byHandle.TryGetValue(l.Handle, out var list)) _byHandle[l.Handle] = list = new();
            list.Add(l.Id);
        }
        foreach (var n in map.Nodes) _nodes[n.Id] = n;
        LastNote = "";
        _lastSentSel = "";
        EpaDock.TakeRun();      // 앞 보내기 때 받아 둔 해석은 버린다
        WatchDb(doc.Database);
        lock (_newIds) _newIds.Clear();
        // ★[검토 1206 H2] 안 닿아 기다린 후보 — 보낸 뒤 다시 봄 · ★[검토 1206 2차 N2] 보내기를 셈 · 2분이 지난 것은 다시 안 보고 버림(보내기 2번째 뒤 다시 본 것은 TakeTouching 이 버림)
        int expired = 0;
        lock (_maybeIds)
        {
            var now = DateTime.UtcNow;
            foreach (var i in _maybeWait)
            {
                if (i.IsNull || i.IsErased) { _waitAge.Remove(i); continue; }
                (int Sends, DateTime At) age = _waitAge.TryGetValue(i, out var a0) ? a0 : (0, now);
                if (now - age.At >= WaitFor) { _waitAge.Remove(i); expired++; continue; }
                _waitAge[i] = (age.Sends + 1, age.At);
                _maybeIds.Add(i);
            }
            _maybeWait.Clear();
        }
        if (expired > 0) PipeLog.Line($"[EPANET 도킹] 연동 — 관망 레이어가 아닌 새 선 {expired}개는 {WaitFor.TotalMinutes:0.#}분 동안 관망에 안 닿아 더 안 봄(버림)");
        _dirty = false;
        lock (_endTouched) _endTouched.Clear();      // ★[검토 1207 보통 2] 보냈으면 그립으로 끈 관 모음도 끝(다음 보내기가 옛 손잡이로 TRIM 등을 절점 옮기기로 바꾸지 않게)
        _holdN = -1;      // ★[검토 1206 N2] 보냈으면 SYNC 막음도 끝
        _resendOwed = false;      // ★[JACK 1210 L6] 보냈으면 기준이 맞음 — 받기 막음도 끝
        if (!PipeLog.Headless) Hook();
    }

    // ───────────────────────────────────────────────────────── 실시간 연동(연동하기 · 연동 끊기)
    /// <summary>
    /// ★[JACK 1204 «모형탭에서 만든 관로를 실시간으로 도킹창의 EPANET 으로 적용 — 무조건은 아니고 연동하기 · 연동 끊기 단추로 연동하기 상태일 때»]
    /// 켜 두면: 관망에 든 설계 평면선을 고치거나 지우거나, 그 레이어에 새 선 · 폴리선을 그리면 — 명령이 끝나고 1초 뒤 INP 를 다시 만들어 EPANET 에 다시 읽힘(DHEPADOCKSYNC).
    /// ★[JACK 1205 «선 그릴 때마다 런이 수행되는데 그냥 골격화만»] 해석(Run)은 저절로 안 함 — EPANET 에서 Run 하면 결과가 도면에.
    /// 새 선은 «관망의 관과 같은 레이어»에 그린 것만 관으로(제 판단 — 설계 도면의 다른 선 · 도로 · 등고선이 섞이지 않게).
    /// </summary>
    internal static bool Linked { get; private set; }
    private static HashSet<string> _srcHandles = new();
    /// <summary>연동 중 관으로 쓰는 도면 선인가(손잡이).</summary>
    internal static bool IsSrc(string handle) => Linked && _srcHandles.Contains(handle);
    private static HashSet<string> _netLayers = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>★[JACK 1206] 펌프 · 밸브 기호 블록의 손잡이 → EPANET 이름(마지막 보내기 때).</summary>
    private static Dictionary<string, string> _blkHandles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// ★[JACK 1206 «새로 그린 선»] 연동 중 관망 레이어가 아닌 레이어에 그린 새 선 · 폴리선(모형 공간 · 우리 레이어 아님) — 한가할 때 · 새 선 받기에서
    /// 끝이 관망에 닿았는지 보고(TakeTouching) 닿은 것만 새 선으로 · 나머지는 버림.
    /// </summary>
    private static readonly List<ObjectId> _maybeIds = new();
    /// <summary>
    /// ★[검토 1206 H2] 끝이 관망에 안 닿아 받지 않은 후보 — 버리지 않고 다음 보내기 뒤 다시 봄(그 사이 이어진 관이 생길 수 있음 · Use 가 _maybeIds 로 돌림) · 오래된 것부터 버림.
    /// </summary>
    private static readonly List<ObjectId> _maybeWait = new();
    /// <summary>
    /// ★[검토 1206 2차 N2] 기다리는 후보의 나이(그 뒤 보내기 수 · 처음 기다린 때) — «보내기 2번 또는 2분» 가운데 먼저 오는 때까지만 다시 보고 지나면 버림(진단 기록 한 줄).
    /// 처음 기다릴 때 한 번 기록(전 _waitLogged 를 겸함).
    /// </summary>
    private static readonly Dictionary<ObjectId, (int Sends, DateTime At)> _waitAge = new();
    private const int MaxMaybe = 2000, MaxMaybeWait = 500, WaitSends = 2;
    /// <summary>기다리는 시간(처음 값 2분 · 시험이 줄임).</summary>
    internal static TimeSpan WaitFor { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>★[검토 1206 H1] 닿아서 받은 선(관망 레이어가 아닌 레이어) — 새 선 받기가 관 자료에 TouchKey 를 적음.</summary>
    private static readonly HashSet<ObjectId> _touchIds = new();
    /// <summary>★[검토 1206 H1] 닿아서 받은 관의 표시(Props «SRC:» 칸 — INP · 보고서 · OD 에 안 감). 이 표시만 있는 레이어는 관망 레이어가 아님.</summary>
    internal const string TouchKey = "SRC:touch";
    /// <summary>닿아서 받은 선을 알린 레이어(상태 띠 · 명령 줄은 레이어마다 처음 한 번).</summary>
    private static readonly HashSet<string> _touchSaid = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>마지막 «레이어 X 의 선 n개를 관망에 닿아 관으로 받음» 알림(시험용).</summary>
    internal static string LastTouchNote { get; private set; } = "";
    /// <summary>★[검토 1206 H1] 관망 레이어가 아닌 선을 후보로 받는 작도 명령(전역 이름) — 복사 · 간격 띄우기 · 분해 · 삽입 · 붙여넣기 · 대칭 · 배열 · 우리 명령으로 생긴 선은 아님.</summary>
    private static readonly HashSet<string> DrawCmds = new(StringComparer.OrdinalIgnoreCase) { "LINE", "PLINE", "3DPOLY" };
    /// <summary>시험용 — 화면 없는 자가 시험은 제 명령 안에서 선을 그리므로 «지금 명령»을 이것으로 흉내(null = 캐드의 CommandInProgress).</summary>
    internal static string? CmdForTest { get; set; }
    /// <summary>★[검토 1206 H2 · 2차 N2] 저장된 관 자료의 관 · 끝 격자 — 글 값 판 번호(PipeStore.TextVer)가 같으면 다시 안 만듦(되돌리기가 자료를 바꾸면 AfterUndo 가 버림).</summary>
    private static (IntPtr Db, long Ver, TouchGrid? Grid) _dataGrid;
    /// <summary>
    /// ★[검토 1206 2차 N1] 한 명령(시작 ~ 끝) 안에서 지켜보던 선(_srcHandles)이 고쳐지거나 지워졌으면 — 그 선(손잡이 → 레이어)과 그 명령에 생긴 선 · 폴리선
    /// (모형 공간 · 우리 레이어 아님)을 모아 명령이 끝날 때(CmdEnd) 같은 레이어의 새 선을 후보로(관망 레이어가 아니면 — 닿음 검사는 그대로) ·
    /// 그 관의 넣은 값을 물려받게 적어 둠(_heirs). JOIN · PEDIT · BREAK · BREAKATPOINT · TRIM · EXTEND · EXPLODE · FILLET … 은 작도 명령이 아니라
    /// 전에는 새 선이 후보가 안 돼(검토 1206 H1) 닿아서 받은 선을 고치면 관이 사라졌다.
    /// </summary>
    private static int _cmdDepth;
    private static bool _cmdOn;
    private static readonly Dictionary<string, string> _cmdEdited = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<ObjectId> _cmdNew = new();
    /// <summary>★[검토 1206 2차 N1] 편집 명령으로 생긴 새 선 → 물려받을 관(고쳐지거나 지워진 선의 관 · 그 관에 EPANET 에서 넣은 값) — 새 선 받기(TakeNewLines)가 씀.</summary>
    private static readonly Dictionary<ObjectId, (RawPipe From, HydroEdits.PipeEdit? Edit)> _heirs = new();
    /// <summary>닿음 오차(마지막 보내기의 관망 오차범위).</summary>
    private static double _netTol = 0.01;
    /// <summary>★[JACK 1206] 우리가 결과를 그리는 중 — 그 사이 생긴 선은 새 관으로 안 받음.</summary>
    internal static bool OwnDraw { get; set; }
    private static readonly List<ObjectId> _newIds = new();
    /// <summary>
    /// 연동 중 관망 레이어에 그린 선 모두(새 선 받기가 비워도 남김) — 되돌리기 뒤 관 자료에서 빠진 것을 다시 찾는 데만(_undoRescan).
    /// ★[검토 1205 N5] 지운 선도 남긴다(쓸 때 지워진 것을 거름) — L1 에서 지운 선을 빼자 U 몇 번으로 되살아난 선이 관 자료에서 영영 빠졌다 · 대신 수를 묶음(오래된 것부터 뺌).
    /// </summary>
    private static readonly HashSet<ObjectId> _drawn = new();
    private static readonly Queue<ObjectId> _drawnOrder = new();
    private const int MaxDrawn = 20000;
    /// <param name="keepPending">
    /// ★[JACK 1211 즉각 반영 · 계획 2단계 «연동을 끄면 밀린 것을 먼저 끝내고»] 연동을 끌 때 — 아직 관 자료에 안 넣은 새 선(_newIds — 손을 떼기를 기다리던 것)의
    /// «닿아서 받은» 표시 · 물려받을 값은 남긴다(끈 뒤 걷기 명령이 관 자료에 넣음 · FlushNewLines — 전: 지워 그 선이 관망 레이어로 올라가거나 넣은 값을 잃을 수 있었다).
    /// </param>
    private static void ClearDrawn(bool keepPending = false)
    {
        HashSet<ObjectId>? pend = null;
        if (keepPending) lock (_newIds) pend = new HashSet<ObjectId>(_newIds);
        lock (_drawn) { _drawn.Clear(); _drawnOrder.Clear(); }
        lock (_maybeIds) { _maybeIds.Clear(); _maybeWait.Clear(); _waitAge.Clear(); }
        lock (_touchIds) { if (pend == null) _touchIds.Clear(); else _touchIds.RemoveWhere(i => !pend.Contains(i)); }
        _touchSaid.Clear(); _dataGrid = default;
        _cmdDepth = 0; _cmdOn = false; _cmdGrip = false; lock (_endTouched) _endTouched.Clear(); _cmdEdited.Clear(); lock (_cmdNew) _cmdNew.Clear();
        lock (_heirs) { if (pend == null) _heirs.Clear(); else foreach (var k in _heirs.Keys.Where(k => !pend.Contains(k)).ToList()) _heirs.Remove(k); }
    }
    private static Database? _watchDb;
    private static bool _dirty, _syncAsked;
    private static DateTime _syncAt, _dirtyAtV;
    /// <summary>
    /// 도면이 바뀐 때(1초 뒤 SYNC) — ★[검토 1206 P11] 적을 때마다 바뀜 순번(_dirtyN)도 늘린다(SYNC 막음 견주기는 순번으로 · 적는 자리는 그대로).
    /// ★[JACK 1211 즉각 반영 (나)] 고침 순번(_editN)도 — 새 선이 붙은 것(NewLineAt)만 빼고 모든 바뀜이 이어 쓸 관 자료(_kept)를 버리게(보수적으로).
    /// </summary>
    private static DateTime _dirtyAt { get => _dirtyAtV; set { _dirtyAtV = value; _dirtyN++; _editN++; } }
    /// <summary>
    /// ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (나)] 새 선이 붙음(관망 레이어의 새 선 · 관망에 닿아 받은 선) — 바뀜 순번은 올리되(SYNC 막음 풂 · N2)
    /// 고침 순번(_editN)은 안 올린다: 새 선은 관 자료에 아직 없는 선이라 이어 쓸 관 자료가 도면과 어긋나지 않는다(새 선 받기가 그 자료에 더함).
    /// </summary>
    private static void NewLineAt() { _dirtyAtV = DateTime.UtcNow; _dirtyN++; }
    /// <summary>지켜보는 선 · 기호의 고침 · 지움 · 되살림과 그 밖의 바뀜 순번(새 선 붙음은 안 셈) — 이어 쓸 관 자료(_kept)가 도면과 그대로 맞는지 견줌.</summary>
    private static long _editN;
    /// <summary>★[JACK 1211 즉각 반영 2단계] 마지막으로 명령이 돌던 때(한가할 때 IsQuiescent 가 거짓) — 손을 뗀 때를 재는 기준(HandsOff).</summary>
    private static DateTime _busyAt;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct LastInput { public uint Size; public uint Tick; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    /// <summary>마지막 입력(글쇠 · 마우스 움직임 · 단추 · 휠 — 윈도우 전체)에서 지난 초 · 못 읽으면 아주 큼(막지 않음).</summary>
    private static double InputIdle()
    {
        var li = new LastInput { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LastInput>() };
        try { return GetLastInputInfo(ref li) ? unchecked((uint)Environment.TickCount - li.Tick) / 1000.0 : double.MaxValue; }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); return double.MaxValue; }
    }

    /// <summary>마우스 단추(왼쪽 · 오른쪽 · 가운데)를 누르고 있나 — 끌기 · 창 고르기 · 가운데 단추로 옮기는 중.</summary>
    private static bool MouseDown()
    {
        try { return (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0; }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); return false; }
    }

    /// <summary>
    /// ★[JACK 1211 «즉각 되게 해 주고 사용자가 눈치 채지 않는 방법으로 업데이트» · 계획_연동_즉각반영 2단계 «뒤에서 맞추기»] 저절로 보내기(SYNC — 무거운 일)를 할 때인가:
    /// 마지막 바뀜 · 마지막 명령 · 마지막 입력에서 새 선이 기다리면 0.8초 · 그 밖(선 고침 · 지움 …)은 0.3초가 지났고 마우스 단추를 안 누른 때.
    /// 잇달아 그리는 동안은 안 보내고(임시 기호만 붙음) 멈추면 모두 함께 한 번. 입력이 끊이지 않아도(마우스를 계속 움직임) 바뀐 지 5초가 넘으면 명령 · 단추만 본다.
    /// </summary>
    private static bool HandsOff()
    {
        var now = DateTime.UtcNow;
        // ★[JACK 1211 기록 14:54:59 → 14:55:05 «캐드는 즉각 반영되는데 EPANET 에는 즉각 반영이 안 돼»] 새 선을 그린 뒤 EPANET 에 넣기까지 6초 —
        //   기다림이 0.8초 + «마우스가 멈출 때까지(안 멈추면 5초)»였다 → 0.3초 · 마우스를 움직여도 1초 뒤에는 보냄(명령 중 · 단추 누른 동안만 미룸)
        // ★[JACK 1211 «즉각» · 계획 v2 B ②] 기다리는 새 선이 모두 어림(임시 이름)으로 EPANET 에 이미 보이면 온전한 보내기(관망 만들기 · 저장 · INP ≈ 1 s 캐드 멈춤)는
        //   손을 2초 뗀 뒤로(그리는 동안 멈추지 않게) · 마우스를 계속 움직여도 5초면 보냄. 그 밖(선 고침 · 지움 · 어림 못 함)은 전처럼 0.3초.
        bool late = SketchCovers();
        // ★[JACK 1211 «관로가 끊어지는 게 늦어»] 어림이 사람의 도면 선(DWG)의 관을 나눴으면 그 선은 온전한 보내기가 잘라야 캐드에서 나뉘어 보인다 → 1초 · 2.5초
        //   (모형 그림 선만 나뉜 것은 어림 순간에 이미 나뉘어 보임 — ModelSketch — 그대로 2초 · 5초)
        double wait = late ? (_sketchDwgSplit ? 1.0 : 2.0) : 0.3, cap = late ? (_sketchDwgSplit ? 2.5 : 5.0) : 1.0;
        var from = _dirtyAt > _busyAt ? _dirtyAt : _busyAt;
        if ((now - from).TotalSeconds <= wait || MouseDown()) return false;
        return (now - _dirtyAt).TotalSeconds > cap || InputIdle() > wait;
    }

    /// <summary>
    /// ★[JACK 1210 «연동모드에서 모형탭의 관을 누르면 EPANET 에서도 선택 · 더블클릭하면 EPANET 속성창 — 안 돼»]
    /// 원인(기록): 고른 관이 «보낸 관망에 없음» — SHP 로 불러온 관은 모형의 선(관망 그림)에 손잡이 짝이 없었다(짝은 도면에서 고른 선뿐).
    /// → 손잡이로 못 찾으면 자리로 찾는다: 그 점에서 가장 가까운 보낸 관(tol 안). 없으면 null.
    /// </summary>
    internal static string? LinkNear(double x, double y, double tol)
    {
        string? best = null; double bd = tol;
        foreach (var l in _links.Values)
        {
            var pts = l.Pts;
            if (pts.Count < 2) continue;
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var q in pts) { if (q[0] < x0) x0 = q[0]; if (q[0] > x1) x1 = q[0]; if (q[1] < y0) y0 = q[1]; if (q[1] > y1) y1 = q[1]; }
            if (x < x0 - bd || x > x1 + bd || y < y0 - bd || y > y1 + bd) continue;
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                double ax = pts[k][0], ay = pts[k][1], vx = pts[k + 1][0] - ax, vy = pts[k + 1][1] - ay, len2 = vx * vx + vy * vy;
                double t = len2 > 0 ? Math.Clamp(((x - ax) * vx + (y - ay) * vy) / len2, 0, 1) : 0;
                double dx = ax + vx * t - x, dy = ay + vy * t - y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d <= bd) { bd = d; best = l.Id; }
            }
        }
        return best;
    }

    /// <summary>그 자리의 보낸 절점(먼저) · 관 — 연동 중 두 번 누르기에 쓴다. 없으면 null.</summary>
    internal static (bool Node, string Id)? HitAt(double x, double y, double nodeReach, double linkReach)
    {
        string? best = null; double bd = nodeReach;
        foreach (var n in _nodes.Values)
        {
            double dx = n.X - x, dy = n.Y - y;
            if (Math.Abs(dx) > bd || Math.Abs(dy) > bd) continue;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= bd) { bd = d; best = n.Id; }
        }
        if (best != null) return (true, best);
        return LinkNear(x, y, linkReach) is { } id ? (false, id) : null;
    }

    internal static void SetLinked(bool on)
    {
        Linked = on;
        _kept = null;      // ★[JACK 1211 즉각 반영 (나)] 켜고 끌 때 이어 쓸 관 자료를 버림(끈 사이의 고침은 지켜보지 않았다)
        DeltaReset(on ? "연동 켬" : "연동 끔");      // ★[JACK 1211 즉각] 켜는 순간의 맞춤은 통째로(끈 사이 EPANET · 캐드가 따로 바뀌었을 수 있음)
        if (on) EpaNodeDots.NeedFull();      // ★(가) 켤 때는 절점 기호를 통째로 맞춤(끈 사이 걷었거나 사람이 고쳤을 수 있음)
        if (on) EpaInput.Hook();      // 연동 중 두 번 누르기 = EPANET 속성 창
        if (on) EpaNodeDots.FixedOn(); else EpaNodeDots.FixedOff();
        if (!PipeLog.Headless) SideLayers(hide: on);
        if (on) HydroOps.ModelLinksForget();      // [독립 검토 1211] 끈 사이 그림이 바뀌었을 수 있다 — 모형 관 선의 짝 표를 다시 훑게
        if (!on) { try { EpaSat.Off(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }      // [JACK 1210] 절점 기호 = 화면 크기 고정 그리기
        if (!on) { lock (_dotHandles) _dotHandles.Clear(); _dotMoved = false; _odNodeBase.Clear(); _odState = null; _odNodeCheck = false; }      // ★[검토 1207 L3] 끌던 절점 기호 표시도 버림
        if (!on) lock (_addOns) _addOns.Clear();      // 끊으면 받아 둔 관 위 넣기(ADDON)도 버림(다시 켤 때 옛 부탁이 들어가지 않게)
        // ★[검토 1205 낮음 L1] 연동 중 그린 선 목록도(되돌리기 뒤 다시 찾기는 연동 중에만) · ★[JACK 1211] 아직 안 넣은 새 선의 표시 · 물려받을 값은 남김(끈 뒤 걷기가 넣음)
        if (!on) { ClearDrawn(keepPending: true); _undoRescan = _inUndo = false; _dataDb = IntPtr.Zero; _undoBase = 0; }
        PipeLog.Line("[EPANET 도킹] 연동 " + (on ? "켬" : "끔") + (!on && PendingNew > 0 ? $" · 아직 안 넣은 새 선 {PendingNew}개(걷기 명령이 관 자료에 넣음)" : ""));
        EpaDockBadge.Update();      // ★[JACK 1205] 모형 탭 왼쪽 위 «EPANET 연동 모드 작성 중»
        if (!on && !PipeLog.Headless) { ClearMarks(); TmpClear(); }      // 일반 캐드로 — 확인할 곳 표시 · 새 선의 임시 기호도 걷는다
        if (on && Doc != null && !PipeLog.Headless) { _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-5); _holdN = -1; }      // 켜는 순간 한 번 맞춤(표시도 그때)
    }

    /// <summary>연동을 켜며 끈 레이어(끌 때 다시 켬) — 도면(Database 포인터)마다.</summary>
    private static readonly Dictionary<IntPtr, List<string>> _sideOff = new();
    /// <summary>
    /// ★[JACK 1211 «연동모드를 켜면 캐드에서 EPANET 과 관련 없는 레이어는 다 꺼 줘 — 가령 SAA005 나 계량기나 그런 것들»]
    /// 연동을 켜면 관망 그림 가운데 EPANET 에 없는 것(계량기 · 급수관 · 급수관(자동) · 도로 · 도로경계 · 검증 표시)의 레이어를 끄고, 끄면 그때 끈 것만 다시 켠다.
    /// 관 · 절점 · 글은 그대로. 사람이 미리 꺼 둔 레이어는 건드리지 않는다.
    /// </summary>
    private static void SideLayers(bool hide)
    {
        var doc = Doc ?? AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        try
        {
            var db = doc.Database;
            IntPtr key = db.UnmanagedObject;
            var names = hide ? new List<string> { "DHP-관망-계량기", "DHP-관망-급수관", "DHP-관망-급수관(자동)", "DHP-관망-도로", "DHP-관망-도로경계", "DHP-관망-검증" }
                : _sideOff.TryGetValue(key, out var was) ? was : new List<string>();
            if (names.Count == 0) return;
            var done = new List<string>();
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (string n in names)
                {
                    if (!lt.Has(n)) continue;
                    var rec = (LayerTableRecord)tr.GetObject(lt[n], OpenMode.ForRead);
                    if (rec.IsOff == hide) continue;      // 이미 그 상태(사람이 꺼 둔 것은 우리 목록에 안 넣음)
                    rec.UpgradeOpen(); rec.IsOff = hide; done.Add(n);
                }
                tr.Commit();
            }
            if (hide) { if (done.Count > 0) _sideOff[key] = done; } else _sideOff.Remove(key);
            if (done.Count > 0)
            {
                PipeLog.Line("[EPANET 도킹] 연동 " + (hide ? "켬 — EPANET 에 없는 레이어 끔: " : "끔 — 레이어 다시 켬: ") + string.Join(" · ", done.Select(n => n.Replace("DHP-관망-", ""))));
                try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 레이어 끄기 · 켜기 — " + ex.Message); }
    }

    /// <summary>곧 다시 보내게 한다(자동 분할을 바꿨을 때 — 나누는 규칙이 바뀜). 연동 중이 아니면 아무것도 안 함.</summary>
    internal static void Resend() { if (Linked && Doc != null && !PipeLog.Headless) { _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-5); _holdN = -1; } }

    /// <summary>지켜보는 도면에서 생긴 «새 선» 수(시험용).</summary>
    internal static int PendingNew { get { lock (_newIds) return _newIds.Count; } }
    internal static bool Dirty => _dirty;

    private static void WatchDb(Database db)
    {
        if (ReferenceEquals(_watchDb, db)) return;
        UnwatchDb();
        _watchDb = db;
        db.ObjectAppended += OnAppended; db.ObjectModified += OnModified; db.ObjectErased += OnErased;
        db.ObjectUnappended += OnUnReappended; db.ObjectReappended += OnUnReappended;
    }

    /// <summary>
    /// 지켜보던 도면의 Database 처리기를 모두 풀고 _watchDb 를 비운다 — 다른 도면으로 옮길 때(WatchDb) · 그 도면이 닫힐 때(DocumentToBeDestroyed — db 가 아직 살아 있을 때).
    /// ★[중간 점검 1209] 닫힌 도면의 처리기를 안 풀고 _watchDb 를 남겨, 다른 도면에서 연동하면 WatchDb 가 파괴된 Database 에 -= 해 접근 위반으로 Civil 이 죽을 수 있었다.
    /// </summary>
    private static void UnwatchDb()
    {
        var w = _watchDb;
        _watchDb = null;
        if (w == null) return;
        try
        {
            w.ObjectAppended -= OnAppended; w.ObjectModified -= OnModified; w.ObjectErased -= OnErased;
            w.ObjectUnappended -= OnUnReappended; w.ObjectReappended -= OnUnReappended;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static bool IsLineLike(DBObject o) => o is Line or Autodesk.AutoCAD.DatabaseServices.Polyline or Polyline2d or Polyline3d;

    /// <summary>
    /// ★[JACK 1206 · 검토 1206 H1] 우리 애드인 · 도면화가 그리는 레이어(«DHP-» · «DH-» · «EPANET-» · «도면화-» — 결과 그림 · 글 · 범례 · 펌프 · 밸브 기호 · 캐드 EPANET 모드 ·
    /// 작성기의 관망 그림 · 명령마다 다시 그리는 종단 표시 · 가상경계 …) — 관망 레이어가 아니면 그 선은 새 관으로 안 받음(관망 레이어면 전처럼 받음).
    /// </summary>
    private static readonly string[] OurPrefixes = { "DHP-", "DH-", "EPANET-", "도면화-" };
    private static bool OurLayer(string layer) => OurPrefixes.Any(x => layer.StartsWith(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>★[검토 1206 H1] 지금 사람이 작도 명령(LINE · PLINE · 3DPOLY)으로 그리는 중인가 — 붙는 순간의 명령(전역 이름).</summary>
    private static bool UserDraw(Database db)
    {
        string cmd = CmdForTest ?? "";
        if (CmdForTest == null)
            try { cmd = AcadApp.DocumentManager.GetDocument(db)?.CommandInProgress ?? ""; } catch { cmd = ""; }
        return DrawCmds.Contains(cmd.Trim().TrimStart('_', '.', '+', '-'));
    }

    /// <summary>새 선으로 모은다(다음 새 선 받기에서 관으로) · 되돌리기 뒤 다시 찾기에도 남김.</summary>
    private static void Accept(ObjectId id)
    {
        lock (_newIds) _newIds.Add(id);
        lock (_drawn)
            if (_drawn.Add(id))
            {
                _drawnOrder.Enqueue(id);
                while (_drawn.Count > MaxDrawn) _drawn.Remove(_drawnOrder.Dequeue());
            }
    }

    private static void OnAppended(object? sender, ObjectEventArgs e)
    {
        try
        {
            // 분기 자리 · 관 위 넣기에서 우리가 자른 새 선은 CutLines 가 관 자료에 넣음 · OD 적기 · 결과 그림 · 범례도 우리 것
            if (_cutting || _odWriting || OwnDraw || !Linked || e.DBObject is not Entity ent) return;
            if (ent.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(ent.Database)) return;      // 블록 안 · 종이 공간
            if (ent is BlockReference)
            {
                // ★[JACK 1211 즉각 반영 (가)] 절점 기호의 복사본(COPY · 붙여넣기 · 같은 이름이 둘) — 새것만 맞추기는 겹친 기호를 모름 → 다음 맞추기는 통째로(전처럼 지움)
                if (EpaNodeDots.IsDot(ent)) EpaNodeDots.NeedFull();
                // ★[JACK 1206] 펌프 · 밸브 기호 블록의 복사본 — 다음 보내기의 맞추기가 지움
                using var xd = ent.GetXDataForApplication(PumpBlocks.App);
                if (xd != null) { _dirty = true; _dirtyAt = DateTime.UtcNow; }
                return;
            }
            if (!IsLineLike(ent)) return;
            // ★[검토 1206 2차 N1] 이 명령에 생긴 선(작도 명령이 아니어도) — 명령 끝에 지켜보던 선이 고쳐지거나 지워졌으면 같은 레이어의 것을 후보로(CmdEnd)
            if (_cmdOn && !OurLayer(ent.Layer)) lock (_cmdNew) if (_cmdNew.Count < MaxMaybe) _cmdNew.Add(ent.ObjectId);
            if (!_netLayers.Contains(ent.Layer))
            {
                // ★[JACK 1206 «새로 그린 선»] 관망 레이어가 아닌 선 — 끝이 지금 관망에 닿으면 관으로(한가할 때 · 새 선 받기에서 봄)
                //   ★[검토 1206 H1] 사람이 작도 명령(LINE · PLINE · 3DPOLY)으로 그린 것만 후보(COPY · OFFSET · EXPLODE · INSERT · PASTECLIP · MIRROR · ARRAY · DH 명령으로 생긴 선은 아님)
                if (!OurLayer(ent.Layer) && UserDraw(ent.Database))
                    lock (_maybeIds) { _maybeIds.Add(ent.ObjectId); if (_maybeIds.Count > MaxMaybe) _maybeIds.RemoveRange(0, _maybeIds.Count - MaxMaybe); }
                return;
            }
            Accept(ent.ObjectId);
            _dirty = true; NewLineAt();      // ★[JACK 1211 즉각 반영 (나)] 새 선은 이어 쓸 관 자료를 안 버림(고침 순번 그대로)
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static void OnModified(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_odWriting || _cutting) return;      // 우리가 OD 를 적느라 · 선을 자르느라 연 것(★1205 — 다시 보내기가 끝없이 돌지 않게)
            if (!Linked) return;
            var o = e.DBObject;
            bool isBlk = o is BlockReference;
            if (!isBlk && !IsLineLike(o))
            {
                // ★[JACK 1211 즉각 반영 (나)] 관으로 들인 호 · 스플라인 · Civil 객체 같은 선(선 · 폴리선이 아님)을 고침 — 다시 보내기는 전처럼 안 부르되(그대로)
                //   이어 쓸 관 자료는 버린다(다음 보내기가 도면에서 다시 읽어 맞춤 — 전에 늘 읽던 것과 같은 결과). 손잡이 글은 도면 객체일 때만(사전 · 표 기록은 안 봄 — 검토 1206 L9)
                if (o is Entity && _srcHandles.Count > 0 && !o.IsErased && _srcHandles.Contains(o.Handle.ToString())) _editN++;
                return;      // ★[검토 1206 L9] 종류(선 · 블록)부터 — 손잡이 글은 그 뒤(고칠 때마다 모든 객체의 손잡이 글을 만들지 않게)
            }
            if (o.IsErased) return;
            string h = o.Handle.ToString();
            // ★[JACK 1206] 펌프 · 밸브 기호 블록을 옮김 — 다음 보내기의 맞추기가 제자리로(되돌리기 안은 안 봄 — 관 자료 지문이 맡음)
            if (isBlk)
            {
                // ★[JACK 1207 «절점을 끌어서 움직일 수 있게»] 절점 기호를 옮김 — 한가할 때 DHEPADOCKNODEMOVE 가 붙은 관 끝을 따라 옮김(되돌리기 안은 안 봄)
                if (!_inUndo && EpaNodeDots.IsDot(o))
                {
                    // [독립 검토 1210] 사람이 그 기호의 OD 를 고쳐도 이 알림이 온다 — 자리가 그대로면(1 cm 안) 옮긴 것이 아니다 → 절점 OD 를 견주게만 한다
                    bool moved = true;
                    try
                    {
                        if (o is BlockReference dot)
                            using (var xd = dot.GetXDataForApplication(XApp))
                                if (xd != null)
                                    foreach (TypedValue tv in xd)
                                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && t.StartsWith("N:", StringComparison.Ordinal) && _nodes.TryGetValue(t[2..], out var nm))
                                            moved = Math.Abs(dot.Position.X - nm.X) > 0.01 || Math.Abs(dot.Position.Y - nm.Y) > 0.01;
                    }
                    catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (moved) DotTouched(h); else if (_odNodeBase.ContainsKey(h)) _odNodeCheck = true;
                    return;
                }
                if (_blkHandles.ContainsKey(h) && !_inUndo) { _dirty = true; _dirtyAt = DateTime.UtcNow; }
                return;
            }
            if (!_srcHandles.Contains(h)) return;
            if (_inUndo) { _undoTouched.Add(h); return; }      // ★[검토 1205 N1] 되돌리기 안 — 끝에서 모양을 견줌(OD 만 되돌아간 것은 안 보냄)
            if (_cmdOn && o is Entity me) _cmdEdited[h] = me.Layer;      // ★[검토 1206 2차 N1] 이 명령이 지켜보던 선을 고침(BREAK · TRIM · JOIN 의 남는 선 …)
            if (_cmdGrip) EndTouched(h);      // ★[JACK 1207] 그립으로 끈 관 — 보내기 전에 «절점에 붙은 끝을 끈 것»인지 봄(EndDragsTaken)
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>★[JACK 1207 «관로 끝이 선택될 때가 있어서 드래그하면 노드가 또 생겨»] 그립 · STRETCH 로 고친 관(손잡이) — 다음 보내기 앞에서 절점 끌기로 바꿀지 봄. TRIM · BREAK 같은 다른 명령은 안 봄(끝을 줄이는 것은 절점 옮기기가 아님).</summary>
    private static readonly HashSet<string> _endTouched = new(StringComparer.OrdinalIgnoreCase);
    private static bool _cmdGrip;
    internal static void EndTouched(string handle) { lock (_endTouched) _endTouched.Add(handle); }
    /// <summary>그립으로 끈 관 끝을 절점 끌기로 바꿈(EpaNodeDots.EndDragsToDots) — 돌려줌 = 바꾼 수(0 넘으면 부른 쪽이 절점 옮기기의 길로).</summary>
    internal static int EndDragsTaken(Document doc)
    {
        List<string> hs;
        lock (_endTouched) { hs = _endTouched.ToList(); _endTouched.Clear(); }
        if (hs.Count == 0 || Cur == null) return 0;
        try
        {
            int n = EpaNodeDots.EndDragsToDots(doc.Database, hs, _srcHandles.ToList());
            if (n > 0) PipeLog.Line($"[EPANET 도킹] 관 끝 그립 끌기 {n}곳 → 절점 옮기기로 바꿈(끈 선 {hs.Count}개)");
            return n;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 관 끝 끌기 → 절점 옮기기 실패(평소대로 보냄): " + ex.Message); return 0; }
    }

    /// <summary>사람이 절점 기호를 옮김(아직 안 넣음) — 한가할 때 DHEPADOCKNODEMOVE.</summary>
    private static bool _dotMoved, _dotAsked;
    private static DateTime _dotAskAt;
    /// <summary>옮긴 절점 기호를 넣기 시작(명령이 부름) · 받는 중이라 미룸(다시 봄).</summary>
    /// ★[검토 1207 H1 · M2] 사람이 옮긴 기호의 손잡이 — 맞추기(Sync)는 이 기호를 절점 자리로 되돌리지 않고(받기를 기다리는 사이 끈 것이 사라지지 않게)
    /// 옮기기 명령은 이 기호만 넣는다(지난 일로 어긋나 있던 다른 기호가 함께 들어가지 않게). 연동을 끄면 비움.
    private static readonly HashSet<string> _dotHandles = new(StringComparer.OrdinalIgnoreCase);
    internal static void DotTouched(string handle) { lock (_dotHandles) _dotHandles.Add(handle); _dotMoved = true; _dotAsked = false; EpaNodeDots.Touched(handle); }      // ★[JACK 1211 (가)] 새것만 맞추기가 이 기호는 열어 견줌
    internal static HashSet<string> DotHandles() { lock (_dotHandles) return new HashSet<string>(_dotHandles, StringComparer.OrdinalIgnoreCase); }
    /// <summary>옮긴 기호를 넣음(명령이 부름) — 넣은 손잡이를 비움.</summary>
    internal static void DotMovedTaken(IEnumerable<string>? done = null) { lock (_dotHandles) { if (done == null) _dotHandles.Clear(); else foreach (string h in done) _dotHandles.Remove(h); _dotMoved = _dotHandles.Count > 0; } _dotAsked = false; }
    internal static void DotMovedLater() { _dotMoved = true; _dotAsked = false; }

    private static void OnErased(object? sender, ObjectErasedEventArgs e)
    {
        try
        {
            if (_cutting || !Linked || e.DBObject == null) return;
            string h = e.DBObject.Handle.ToString();
            bool watched = _srcHandles.Contains(h);
            bool blk = _blkHandles.ContainsKey(h);      // ★[JACK 1206] 펌프 · 밸브 기호를 지움 → 다시 보내기가 그 펌프 · 밸브를 지움(앞뒤 관 합침)
            if (_inUndo) { if (watched) _undoTouched.Add(h); else if (!blk && OnNetLayer(e.DBObject)) _undoLines = true; return; }      // ★[검토 1205 N1] 되돌리기 안(지움 · 되살림)
            if (!watched && !blk) return;
            if (_cmdOn && watched && e.Erased && e.DBObject is Entity ee) _cmdEdited[h] = ee.Layer;      // ★[검토 1206 2차 N1] 이 명령이 지켜보던 선을 지움(JOIN · PEDIT · EXPLODE …)
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>
    /// ★[검토 1205 N1] 되돌리기 · 다시 하기가 선을 도면에서 빼거나(그린 명령을 U) 다시 넣음(REDO) — 지켜보는 선 · 관망 레이어의 선이면 바뀐 것.
    /// (U 로 빠지는 선은 «지움» 사건이 안 올 수 있다 — 전에는 U 마다 다시 보내 드러나지 않았다)
    /// </summary>
    private static void OnUnReappended(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_cutting || !Linked || e.DBObject == null || !IsLineLike(e.DBObject)) return;
            string h = e.DBObject.Handle.ToString();
            bool watched = _srcHandles.Contains(h);
            if (!watched && !OnNetLayer(e.DBObject)) return;
            if (_inUndo) { if (watched) _undoTouched.Add(h); else _undoLines = true; return; }
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>모형 공간 · 관망 레이어의 선인가(못 읽으면 그렇다고 봄 — 다시 보내기가 안전).</summary>
    private static bool OnNetLayer(DBObject o)
    {
        try
        {
            if (o is not Entity en || !IsLineLike(o) || en.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(en.Database)) return false;
            if (_netLayers.Contains(en.Layer)) return true;
            lock (_drawn) return _drawn.Contains(o.ObjectId);      // ★[JACK 1206] 관망 레이어가 아니어도 관망에 닿아 받은 새 선
        }
        catch { return IsLineLike(o); }
    }

    /// <summary>관망 레이어가 아닌 새 선이 기다리는가(한가할 때 봄 — 안 닿아 다음 보내기 뒤를 기다리는 것은 빼고).</summary>
    internal static bool MaybePending { get { lock (_maybeIds) return _maybeIds.Count > 0; } }
    /// <summary>관망 레이어가 아닌 후보 모두(곧 볼 것 + 다음 보내기 뒤를 기다리는 것 — 시험용).</summary>
    internal static int MaybeCount { get { lock (_maybeIds) return _maybeIds.Count + _maybeWait.Count; } }
    /// <summary>그 선이 후보(곧 볼 것 · 기다리는 것)에 있나(시험용 — ★검토 1206 2차 N2).</summary>
    internal static bool MaybeHas(ObjectId id) { lock (_maybeIds) return _maybeIds.Contains(id) || _maybeWait.Contains(id); }

    /// <summary>
    /// ★[JACK 1206 «shp파일을 가져와서 연동중인데 자동분할 켜져있는데도 분할이안되» → «새로 그린 선»] 관망 레이어가 아닌 레이어에 그린 새 선 · 폴리선 가운데
    /// 끝(시작 · 끝)이 지금 관망의 관(가운데 포함) · 절점에 오차범위 안으로 닿은 것을 새 선으로 모은다(→ 새 선 받기 · 자동 분할이 그 자리를 자름).
    /// 그 새 선에 이어 그린 선(LINE 명령은 토막마다 객체)도 함께. 받은 선의 레이어는 그대로이고 관망 레이어로 올리지 않는다(★검토 1206 H1 — 관 자료에 TouchKey · 그 레이어는 계속 «닿은 선만»).
    /// ★[검토 1206 H2] 닿지 않은 선은 버리지 않고 다음 보내기 뒤 다시 본다(상한 · 오래된 것부터 버림 · 진단 기록에 한 줄).
    /// 돌려줌 = 받은 수.
    /// </summary>
    internal static int TakeTouching(Database db)
    {
        List<ObjectId> ids;
        // ★[검토 1206 2차 d] 보낸 관망(Cur)이 아직 없으면(연동 첫 보내기 전 · 다른 도면) 후보를 비우지 않고 둔다(전: 비운 뒤 돌아가 버려졌다)
        if (Cur == null || Doc == null || Doc.Database.UnmanagedObject != db.UnmanagedObject) return 0;
        lock (_maybeIds) { if (_maybeIds.Count == 0) return 0; ids = _maybeIds.Distinct().ToList(); _maybeIds.Clear(); }
        var gone = ids.Where(i => i.IsNull || i.IsErased || i.Database != db).ToList();
        if (gone.Count > 0) lock (_maybeIds) foreach (var i in gone) _waitAge.Remove(i);
        ids = ids.Except(gone).ToList();
        List<ObjectId> take;
        var byLayer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var tr = db.TransactionManager.StartOpenCloseTransaction())
        {
            take = Touching(tr, ids);
            foreach (var id in take) { string ly = ((Entity)tr.GetObject(id, OpenMode.ForRead)).Layer; byLayer[ly] = byLayer.GetValueOrDefault(ly) + 1; }
        }
        foreach (var id in take) { Accept(id); lock (_touchIds) _touchIds.Add(id); }
        var takeSet = new HashSet<ObjectId>(take);
        var left = ids.Where(i => !takeSet.Contains(i)).ToList();
        int fresh = 0, expired = 0;
        lock (_maybeIds)
        {
            foreach (var id in take) _waitAge.Remove(id);
            // ★[검토 1206 2차 N2] 처음 안 닿은 것 = 기다림(나이를 적음) · 보내기 2번 뒤에도 · 2분이 지나도 안 닿은 것 = 버림
            var now = DateTime.UtcNow;
            foreach (var i in left)
            {
                if (!_waitAge.TryGetValue(i, out var age)) { _waitAge[i] = (0, now); fresh++; _maybeWait.Add(i); continue; }
                if (age.Sends >= WaitSends || now - age.At >= WaitFor) { _waitAge.Remove(i); expired++; continue; }
                _maybeWait.Add(i);
            }
            if (_maybeWait.Count > MaxMaybeWait)
            {
                int over = _maybeWait.Count - MaxMaybeWait;
                foreach (var i in _maybeWait.Take(over)) _waitAge.Remove(i);
                _maybeWait.RemoveRange(0, over);
                expired += over;
            }
            if (_waitAge.Count > 5000) _waitAge.Clear();      // 흩어진 나이(다른 길로 사라진 선) — 드묾 · 다시 기다리면 새로 셈
        }
        if (fresh > 0) PipeLog.Line($"[EPANET 도킹] 연동 — 관망 레이어가 아닌 새 선 {fresh}개는 끝이 관망에 안 닿아 관으로 안 받음(보내기 {WaitSends}번 · {WaitFor.TotalMinutes:0.#}분 안에 다시 봄)");
        if (expired > 0) PipeLog.Line($"[EPANET 도킹] 연동 — 관망 레이어가 아닌 새 선 {expired}개는 보내기 {WaitSends}번 · {WaitFor.TotalMinutes:0.#}분 동안 관망에 안 닿아 더 안 봄(버림)");
        if (take.Count > 0)
        {
            PipeLog.Line($"[EPANET 도킹] 연동 — 관망 레이어가 아닌 새 선 {take.Count}개의 끝이 관망에 닿음 → 관으로 받음(" + string.Join(" · ", byLayer.Select(kv => $"«{kv.Key}» {kv.Value}")) + " · 레이어는 관망 레이어로 안 올림)");
            // 다른 레이어의 선을 처음 받을 때 — 상태 띠 · 명령 줄(레이어마다 한 번)
            var said = byLayer.Where(kv => _touchSaid.Add(kv.Key)).ToList();
            if (said.Count > 0)
            {
                LastTouchNote = string.Join(" · ", said.Select(kv => $"레이어 «{kv.Key}» 의 선 {kv.Value}개를 관망에 닿아 관으로 받음"));
                if (!PipeLog.Headless)
                {
                    EpaDock.Status(LastTouchNote);
                    try { AcadApp.DocumentManager.GetDocument(db)?.Editor.WriteMessage("\n[EPANET 연동] " + LastTouchNote + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
            }
        }
        return take.Count;
    }

    /// <summary>★[검토 1206 2차 N1] 연동한 도면의 명령이 시작할 때 — 그 명령 안의 지켜보던 선 고침 · 지움과 새 선을 모은다(되돌리기 · 우리 DH 명령은 빼고 · 투명 명령은 바깥 명령에).</summary>
    internal static void CmdBegin(Document d, string cmd)
    {
        if (!Linked || !ReferenceEquals(d, Doc)) return;
        if (_cmdDepth++ > 0) return;
        string bare = cmd.TrimStart('_', '.', '+', '-', '\'').ToUpperInvariant();
        _cmdGrip = bare == "GRIP_STRETCH" || bare == "STRETCH";
        _cmdOn =!IsUndo(cmd) && !cmd.TrimStart('_', '.', '+', '-', '\'').StartsWith("DH", StringComparison.OrdinalIgnoreCase);
        _cmdEdited.Clear();
        lock (_cmdNew) _cmdNew.Clear();
    }

    /// <summary>
    /// ★[검토 1206 2차 N1] 명령이 끝날 때(마침 · 취소 · 실패) — 그 명령이 지켜보던 선을 고치거나 지웠으면 같은 레이어에 새로 생긴 선 · 폴리선을
    /// 후보로(관망 레이어가 아닌 것 — 닿음 검사 · 받기는 TakeTouching 그대로) · 고쳐지거나 지워진 관의 넣은 값을 물려받게 적어 둠(관망 레이어의 새 선도).
    /// </summary>
    internal static void CmdEnd(Document d, string cmd)
    {
        if (!ReferenceEquals(d, Doc) || _cmdDepth == 0) return;
        if (--_cmdDepth > 0) return;
        _cmdGrip = false;
        if (!_cmdOn) return;
        _cmdOn = false;
        List<ObjectId> fresh;
        lock (_cmdNew) { fresh = _cmdNew.Distinct().ToList(); _cmdNew.Clear(); }
        var edited = new Dictionary<string, string>(_cmdEdited, StringComparer.OrdinalIgnoreCase);
        _cmdEdited.Clear();
        if (!Linked || edited.Count == 0 || fresh.Count == 0) return;
        try { Heirs(d.Database, cmd, edited, fresh); }
        catch (System.Exception ex) { PipeLog.Line($"[EPANET 도킹] 연동 — 편집 명령({cmd}) 뒤 새 선 모으기 못 함 · " + ex.Message); }
    }

    /// <summary>
    /// 편집 명령이 만든 새 선(같은 레이어) — 물려받을 관 = 고쳐지거나 지워진 선의 관(저장된 관 자료 · 아직 안 맞춘 옛 모양) 가운데 새 선이 가장 많이 겹치는 것
    /// (겹치는 것이 없으면 안 물려받음 · 후보는 그대로). 지운 선의 관은 다음 도면 맞추기에서 빠지므로 지금 적어 둔다.
    /// </summary>
    private static void Heirs(Database db, string cmd, Dictionary<string, string> edited, List<ObjectId> fresh)
    {
        var layers = new HashSet<string>(edited.Values, StringComparer.OrdinalIgnoreCase);
        var msId = SymbolUtilityServices.GetBlockModelSpaceId(db);
        var got = new List<(ObjectId Id, string Layer, List<P2> Pts)>();
        using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            foreach (var id in fresh)
                if (!id.IsNull && !id.IsErased && id.Database == db && tr.GetObject(id, OpenMode.ForRead) is Curve c && IsLineLike(c) && c.OwnerId == msId && layers.Contains(c.Layer))
                {
                    var pts = CurvePts(c);
                    if (pts.Count >= 2) got.Add((id, c.Layer, pts));
                }
        if (got.Count == 0) return;
        var p = HydroOps.Peek(db);
        var bySrc = p.Pipes.Where(q => q.Kind.Length == 0 && q.Pts.Count >= 2).ToLookup(q => q.Source);
        double tol = Math.Max(_netTol, 1e-6);
        static bool OnPath(List<P2> path, P2 q, double t)
        {
            for (int k = 0; k + 1 < path.Count; k++) if (SegDist(path[k], path[k + 1], q) <= t) return true;
            return false;
        }
        int cand = 0, heirs = 0;
        foreach (var (id, layer, pts) in got)
        {
            // 새 선의 꼭짓점 · 토막 가운데가 옛 관 위에 몇 개 놓이나
            var probe = new List<P2>(pts);
            for (int k = 0; k + 1 < pts.Count; k++) probe.Add(new P2((pts[k].X + pts[k + 1].X) / 2, (pts[k].Y + pts[k + 1].Y) / 2));
            RawPipe? best = null;
            int bestN = 0;
            double bestLen = 0;
            foreach (var (h, ly) in edited)
            {
                if (!string.Equals(ly, layer, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var q in bySrc["DWG:" + h])
                {
                    int n = probe.Count(v => OnPath(q.Pts, v, tol));
                    // ★[1207 P4] 점 하나만 닿은 것(끝만 닿은 선 · 가로지르는 선)은 겹침이 아님 — 둘 이상 · 비기면 겹친 길이(양 끝 · 가운데가 다 옛 관 위인 토막의 길이 합)
                    if (n < 2 || n < bestN) continue;
                    double len = 0;
                    for (int k = 0; k + 1 < pts.Count; k++)
                        if (OnPath(q.Pts, pts[k], tol) && OnPath(q.Pts, pts[k + 1], tol) && OnPath(q.Pts, new P2((pts[k].X + pts[k + 1].X) / 2, (pts[k].Y + pts[k + 1].Y) / 2), tol))
                            len += Dist(pts[k], pts[k + 1]);
                    if (n > bestN || len > bestLen) { bestN = n; bestLen = len; best = q; }
                }
            }
            if (best != null)
            {
                var e = best.Uid.Length > 0 && p.Edits.Pipes.TryGetValue(p.Names.Of("P" + best.Uid), out var pe) ? pe : null;
                lock (_heirs) { if (_heirs.Count > MaxMaybe) _heirs.Clear(); _heirs[id] = (best, e); }
                heirs++;
            }
            // ★[1207 P2] 옛 관과 겹치는 새 선만 후보 — 같은 명령에 같은 레이어로 생겼어도 옛 관과 안 겹치는 선(EXPLODE 한 건물 조각 …)은 관이 아님
            if (best != null && !_netLayers.Contains(layer) && !OurLayer(layer))
            {
                lock (_maybeIds) { _maybeIds.Add(id); if (_maybeIds.Count > MaxMaybe) _maybeIds.RemoveRange(0, _maybeIds.Count - MaxMaybe); }
                cand++;
            }
        }
        PipeLog.Line($"[EPANET 도킹] 연동 — 편집 명령({cmd})이 지켜보던 선 {edited.Count}개를 고치거나 지우며 같은 레이어에 새 선 {got.Count}개"
            + $" · 관망 레이어가 아닌 것 {cand}개는 후보로(닿음 검사) · 넣은 값을 물려받을 것 {heirs}개");
    }

    /// <summary>
    /// 고를 선 가운데 끝(시작 · 끝)이 바탕에 오차범위 안으로 닿는 것 — 모형 공간 · 우리 레이어가 아닌 선 · 폴리선만.
    /// 바탕 = 보낸 관망의 절점 · 관(가운데 포함) · ★[검토 1206 H2] 저장된 관 자료의 관 · 끝 · 아직 안 보낸 받은 선(_newIds · 보낸 관망에 없는 _drawn) —
    /// 앞 선이 아직 안 보내진 사이 이어 그린 선도 받게.
    /// 받은 선에 닿은 후보를 차례로 받는다(받은 선의 토막 · 끝 칸에 든 후보만 봄 — ★검토 1206 L4: 받을 때마다 처음부터 다시 돌지 않게).
    /// </summary>
    private static List<ObjectId> Touching(Transaction tr, List<ObjectId> ids)
    {
        var take = new List<ObjectId>();
        var cur = Cur;
        if (cur == null || ids.Count == 0) return take;
        var db = tr.GetObject(ids[0], OpenMode.ForRead).Database;
        var msId = SymbolUtilityServices.GetBlockModelSpaceId(db);
        var left = new List<(ObjectId Id, List<P2> Pts)>();
        foreach (var id in ids)
            if (tr.GetObject(id, OpenMode.ForRead) is Curve c && IsLineLike(c) && !OurLayer(c.Layer) && c.OwnerId == msId)
            {
                var pts = CurvePts(c);
                // ★[검토 1206 2차 a] 닫힌 선(닫힌 폴리선 · 첫 점 = 끝 점 — 건물 · 맨홀 · 표 테두리 …)은 관 후보가 아님
                if (pts.Count >= 2 && !c.Closed && Dist(pts[0], pts[^1]) > _netTol) left.Add((id, pts));
            }
        if (left.Count == 0) return take;
        var (net, sent) = NetGrid(cur);
        var data = DataGrid(db);
        var pend = new TouchGrid(_netTol);
        var skip = new HashSet<ObjectId>(left.Select(l => l.Id));
        var pendIds = new List<ObjectId>();
        lock (_newIds) pendIds.AddRange(_newIds);
        lock (_drawn) pendIds.AddRange(_drawn);
        foreach (var pid in pendIds.Distinct())
        {
            if (pid.IsNull || pid.IsErased || pid.Database != db || skip.Contains(pid) || sent.Contains(pid.Handle.ToString())) continue;
            if (tr.GetObject(pid, OpenMode.ForRead) is Curve pc && IsLineLike(pc)) { var pp = CurvePts(pc); if (pp.Count >= 2) pend.AddPath(pp, ends: true); }
        }
        bool OnBase(List<P2> pts)
        {
            P2 a = pts[0], b = pts[^1];
            return net.Near(a) || net.Near(b) || data.Near(a) || data.Near(b) || pend.Near(a) || pend.Near(b) || data.EndsOn(pts) || pend.EndsOn(pts);
        }
        // 후보의 끝 · 토막 칸 표 — 받은 선 곁의 후보만 다시 봄
        double tol = _netTol, cell = TouchGrid.CellOf(tol);
        var endIdx = new Dictionary<(long, long), List<int>>();
        var segIdx = new Dictionary<(long, long), List<int>>();
        static void Put(Dictionary<(long, long), List<int>> d, (long, long) k, int i) { if (!d.TryGetValue(k, out var l)) d[k] = l = new(); l.Add(i); }
        for (int i = 0; i < left.Count; i++)
        {
            var pts = left[i].Pts;
            Put(endIdx, TouchGrid.KeyOf(pts[0], cell), i);
            Put(endIdx, TouchGrid.KeyOf(pts[^1], cell), i);
            var cs = new HashSet<(long, long)>();
            for (int k = 0; k + 1 < pts.Count; k++) foreach (var c in TouchGrid.SegCells(pts[k], pts[k + 1], tol, cell)) cs.Add(c);
            foreach (var c in cs) Put(segIdx, c, i);
        }
        static bool PathNear(List<P2> path, P2 q, double t)
        {
            for (int k = 0; k + 1 < path.Count; k++) if (SegDist(path[k], path[k + 1], q) <= t) return true;
            return false;
        }
        var done = new bool[left.Count];
        var queue = new Queue<int>();
        for (int i = 0; i < left.Count; i++) if (OnBase(left[i].Pts)) { done[i] = true; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            var pts = left[i].Pts;
            take.Add(left[i].Id);
            var near = new HashSet<int>();
            for (int k = 0; k + 1 < pts.Count; k++)
                foreach (var c in TouchGrid.SegCells(pts[k], pts[k + 1], tol, cell))
                    if (endIdx.TryGetValue(c, out var l)) foreach (int j in l) if (!done[j]) near.Add(j);
            foreach (var e in new[] { pts[0], pts[^1] })
                if (segIdx.TryGetValue(TouchGrid.KeyOf(e, cell), out var l)) foreach (int j in l) if (!done[j]) near.Add(j);
            foreach (int j in near)
            {
                var q = left[j].Pts;
                if (PathNear(pts, q[0], tol) || PathNear(pts, q[^1], tol) || PathNear(q, pts[0], tol) || PathNear(q, pts[^1], tol)) { done[j] = true; queue.Enqueue(j); }
            }
        }
        return take;
    }

    /// <summary>선 · 폴리선의 꺾은선(호는 잘게) — 닿음 찾기용.</summary>
    private static List<P2> CurvePts(Curve c)
    {
        var res = new List<P2>();
        if (c is Line ln) { res.Add(new P2(ln.StartPoint.X, ln.StartPoint.Y)); res.Add(new P2(ln.EndPoint.X, ln.EndPoint.Y)); return res; }
        if (c is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
        {
            int n = pl.NumberOfVertices;
            for (int k = 0; k < n; k++)
            {
                var q = pl.GetPoint3dAt(k);
                res.Add(new P2(q.X, q.Y));
                bool seg = k + 1 < n || pl.Closed;
                if (seg && Math.Abs(pl.GetBulgeAt(k)) > 1e-9)
                    for (int j = 1; j < 8; j++) { var w = pl.GetPointAtParameter(k + j / 8.0); res.Add(new P2(w.X, w.Y)); }
            }
            if (pl.Closed && res.Count > 0) res.Add(res[0]);
            return res;
        }
        // 2D · 3D 폴리선 — 매개변수로 고르게
        double p0 = c.StartParam, p1 = c.EndParam;
        int m = Math.Clamp((int)Math.Ceiling(p1 - p0), 1, 4000) * 4;
        for (int j = 0; j <= m; j++) { var w = c.GetPointAtParameter(p0 + (p1 - p0) * j / m); res.Add(new P2(w.X, w.Y)); }
        return res;
    }

    private static (object? Of, TouchGrid? Grid, HashSet<string>? Sent) _netGrid;

    /// <summary>보낸 관망(절점 · 관 토막)의 격자 · 보낸 선 손잡이 — 보낸 관망이 바뀔 때만 다시 만듦(큰 관망에서 새 선마다 전부 훑지 않게).</summary>
    private static (TouchGrid Grid, HashSet<string> Sent) NetGrid(Map cur)
    {
        var g = _netGrid;
        if (ReferenceEquals(g.Of, cur) && g.Grid != null && g.Sent != null) return (g.Grid, g.Sent);
        var grid = new TouchGrid(_netTol);
        foreach (var nd in cur.Nodes) grid.AddPath(new List<P2> { new(nd.X, nd.Y) }, ends: false);
        foreach (var l in cur.Links) grid.AddPath(l.Pts.Select(Pt).ToList(), ends: false);
        var sent = new HashSet<string>(cur.Links.Select(l => l.Handle).Where(h => h.Length > 0), StringComparer.OrdinalIgnoreCase);
        _netGrid = (cur, grid, sent);
        return (grid, sent);
    }

    /// <summary>
    /// ★[검토 1206 H2] 저장된 관 자료(아직 안 보낸 관 포함)의 관 · 끝 격자 — 자료 글 지문이 같으면 다시 안 만듦.
    /// 도면 다시 읽기 · 되돌리기 출발점 없이 읽는다(HydroOps.Peek).
    /// </summary>
    private static TouchGrid DataGrid(Database db)
    {
        long ver = PipeStore.TextVer;      // ★[검토 1206 2차 N2] 글 전체 지문 대신 값싼 판 번호(적을 때마다 오름)
        var g = _dataGrid;
        if (g.Db == db.UnmanagedObject && g.Ver == ver && g.Grid != null) return g.Grid;
        var grid = new TouchGrid(_netTol);
        // ★[JACK 1211 즉각 반영 (나)] 이어 쓸 관 자료(= 저장된 글과 같은 것)가 있으면 그것으로 — 보낸 뒤 처음 새 선 닿음을 볼 때 글 3천만 자를 다시 풀어 멈추지 않게
        foreach (var q in (Kept(db, take: false) ?? HydroOps.Peek(db)).Pipes) if (q.Pts.Count >= 2) grid.AddPath(q.Pts, ends: true);
        _dataGrid = (db.UnmanagedObject, ver, grid);
        return grid;
    }

    /// <summary>토막 격자 — 점이 오차범위 안으로 닿는 토막이 있나 · 넣은 끝이 꺾은선에 닿나(칸 = 오차의 여러 배 · 긴 토막은 칸 크기로 나눠 넣음 · 끝도 칸에 — ★검토 1206 L4).</summary>
    private sealed class TouchGrid
    {
        private readonly double _tol, _cell;
        private readonly Dictionary<(long, long), List<(P2 A, P2 B)>> _g = new();
        private readonly Dictionary<(long, long), List<P2>> _ends = new();
        internal TouchGrid(double tol) { _tol = tol; _cell = CellOf(tol); }
        internal static double CellOf(double tol) => Math.Max(tol * 8, 10.0);
        internal static (long, long) KeyOf(P2 q, double cell) => ((long)Math.Floor(q.X / cell), (long)Math.Floor(q.Y / cell));

        /// <summary>토막 a-b 에서 오차 안의 칸 모두(토막을 칸 크기로 나눠 조각마다의 둘레 칸 — 긴 대각선이 큰 네모 칸을 다 덮지 않게).</summary>
        internal static IEnumerable<(long, long)> SegCells(P2 a, P2 b, double tol, double cell)
        {
            int n = Math.Max(1, (int)Math.Ceiling(Dist(a, b) / cell));
            for (int j = 0; j < n; j++)
            {
                P2 u = new(a.X + (b.X - a.X) * j / n, a.Y + (b.Y - a.Y) * j / n), w = new(a.X + (b.X - a.X) * (j + 1) / n, a.Y + (b.Y - a.Y) * (j + 1) / n);
                var (x0, y0) = KeyOf(new P2(Math.Min(u.X, w.X) - tol, Math.Min(u.Y, w.Y) - tol), cell);
                var (x1, y1) = KeyOf(new P2(Math.Max(u.X, w.X) + tol, Math.Max(u.Y, w.Y) + tol), cell);
                for (long x = x0; x <= x1; x++) for (long y = y0; y <= y1; y++) yield return (x, y);
            }
        }

        internal void AddPath(List<P2> pts, bool ends)
        {
            if (pts.Count == 1) { AddSeg(pts[0], pts[0]); return; }
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                P2 a = pts[k], b = pts[k + 1];
                int n = Math.Max(1, (int)Math.Ceiling(Dist(a, b) / _cell));
                for (int j = 0; j < n; j++)
                    AddSeg(new P2(a.X + (b.X - a.X) * j / n, a.Y + (b.Y - a.Y) * j / n), new P2(a.X + (b.X - a.X) * (j + 1) / n, a.Y + (b.Y - a.Y) * (j + 1) / n));
            }
            if (ends && pts.Count >= 2)
                foreach (var e in new[] { pts[0], pts[^1] })
                {
                    var k = KeyOf(e, _cell);
                    if (!_ends.TryGetValue(k, out var l)) _ends[k] = l = new();
                    l.Add(e);
                }
        }

        private void AddSeg(P2 a, P2 b)
        {
            var (x0, y0) = KeyOf(new P2(Math.Min(a.X, b.X) - _tol, Math.Min(a.Y, b.Y) - _tol), _cell);
            var (x1, y1) = KeyOf(new P2(Math.Max(a.X, b.X) + _tol, Math.Max(a.Y, b.Y) + _tol), _cell);
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                {
                    if (!_g.TryGetValue((x, y), out var l)) _g[(x, y)] = l = new();
                    l.Add((a, b));
                }
        }

        internal bool Near(P2 q)
        {
            if (!_g.TryGetValue(KeyOf(q, _cell), out var l)) return false;
            foreach (var (a, b) in l) if (SegDist(a, b, q) <= _tol) return true;
            return false;
        }

        /// <summary>넣은 끝(먼저 받은 선 · 관 자료의 관 끝)이 이 꺾은선(가운데 포함)에 닿나 — 그 끝을 지나게 그린 선. 꺾은선이 지나는 칸의 끝만 봄.</summary>
        internal bool EndsOn(List<P2> pts)
        {
            if (_ends.Count == 0) return false;
            for (int k = 0; k + 1 < pts.Count; k++)
                foreach (var c in SegCells(pts[k], pts[k + 1], _tol, _cell))
                    if (_ends.TryGetValue(c, out var l))
                        foreach (var e in l) if (SegDist(pts[k], pts[k + 1], e) <= _tol) return true;
            return false;
        }
    }

    // ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (나)] 보내기가 끝낸 관 자료(방금 저장한 것) — 다음 새 선 받기 · 저절로 보내기가 도면에서 다시 읽지 않고 이어 쓴다
    //   (전: 새 선 하나에도 글 3천만 자 풀기 + 도면 객체 다시 읽기 0.37 s).
    //   이어 쓰는 조건(하나라도 어긋나면 전처럼 읽음): 연동 중 · 같은 도면 · 그 뒤 글 값을 아무도 안 씀(PipeStore.TextVer) · 지켜보는 선의 고침 · 지움 · 되살림 ·
    //   펌프 · 밸브 기호 · OD 고침이 없음(고침 순번 _editN — 새 선이 붙은 것만 빼고 모든 바뀜이 올림) · 읽기 실패 자료가 아님.
    //   되돌리기(U · REDO)는 글 판 번호를 안 올리므로 AfterUndo 가 버림 · 연동 켜고 끔 · 도면 닫기도 버림.
    //   Load 가 하던 «도면 객체 다시 읽기»(바뀐 선 맞추기)는 위 조건이 «그 뒤 바뀐 선 없음»을 지켜 줘서 필요 없다(호 · 스플라인 같은 선의 고침도 순번을 올림 — OnModified).
    private static (IntPtr Db, long Ver, long EditN, HydroProject P)? _kept;
    private static void Keep(Database db, HydroProject p) => _kept = (db.UnmanagedObject, PipeStore.TextVer, _editN, p);
    /// <summary>이어 쓸 관 자료(조건이 맞을 때 · take = 꺼내며 비움) — 없으면 null.</summary>
    private static HydroProject? Kept(Database db, bool take)
    {
        var k = _kept;
        if (take) _kept = null;
        if (k is not { } x || !Linked || Doc == null || x.P.LoadFail.Length > 0 || x.Ver != PipeStore.TextVer || x.EditN != _editN) return null;
        try { return x.Db == db.UnmanagedObject && Doc.Database.UnmanagedObject == x.Db ? x.P : null; }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); return null; }
    }
    /// <summary>시험용 — 이어 쓸 관 자료를 버린다(다음 보내기가 도면에서 다시 읽음 = «통째로 다시 보낸 것»과 견주기).</summary>
    internal static void DropKept() => _kept = null;
    /// <summary>시험용 — 마지막 새 선 받기가 관 자료를 어디서(«자료 이어 씀» · «자료 읽음» · 받을 것이 없으면 "").</summary>
    internal static string LastTakeSrc => _takeSrc;

    // ───────────────────────────────────────────────────────── 바뀐 것만 보내기(CAPS ADD)
    // ★[JACK 1211 «최우선은 버벅임 해결 — 즉각적이지 못하면 방식 자체를 바꿔서라도 즉각적이게» · 계획_연동_즉각반영 v2]
    //   EPANET 을 통째로 다시 읽히지(RELOAD 0.4 ~ 0.75 s · 깜박임) 않고 바뀐 절점 · 관만 통로 명령으로(Core EpaDockDelta · epanet-gui DhEdit.pas):
    //   ① 새 선이 관망에 닿는 순간(한가할 때 · 임시 기호를 붙이는 자리) 임시 이름(~N · ~P) 묶음을 바로 보냄(SketchNew) — EPANET 에 곧바로 보임
    //   ② 온전한 보내기(관망 만들기 · 저장 · INP)는 새 선뿐이면 손을 2초 뗀 뒤(HandsOff) — 끝나면 EPANET 것과 견줘 차이만(PrepareCore · 같으면 안 보냄)
    //   ③ EPANET 에서 고친 것을 받은 뒤 다시 보내기 · 절점 기호 끌기도 ②와 같음(전: 늘 RELOAD)
    //   지키는 것: 바탕 표식이 다르거나 명령이 틀리면 EPANET 은 아무것도 안 바꾸고 ADDFAIL → 기준을 그 묶음 앞으로 되돌리고 다음은 통째로(AddFail).
    //   임시 이름이 얹힌 채 EPANET 이 쓴 EXPORT 는 받기가 그 묶음을 걷어 내고 본다(EpaDockDelta.Unapply — 임시 관을 «EPANET 에서 더함»으로 그리지 않게).
    private static bool _capAdd;
    /// <summary>다음 보내기는 통째로(RELOAD) — 묶음 거절(ADDFAIL) · EPANET 새로 띄움 · 연동 켜고 끔 뒤.</summary>
    private static bool _noDelta;
    private static bool _deltaSame;
    /// <summary>Prepare 가 만든 «바뀐 것만» 묶음(Text "" = EPANET 것과 같음 — 보낼 것 없음) — EpaDock.Reload 가 RELOAD 대신 보낸다.</summary>
    internal sealed record Delta(string Path, string Text, string Token, string Base, EpaDockInp.Data BaseData, int Lines);
    private static Delta? _delta;
    /// <summary>시험용 — 마지막으로 만든 «바뀐 것만» 묶음 글.</summary>
    internal static string LastDelta { get; private set; } = "";
    /// <summary>보냈는데 아직 답(ADDOK · ADDFAIL)이 없는 묶음(앞이 먼저) — 거절되면 그 묶음 앞 기준으로 되돌린다.</summary>
    private sealed record Pend(string Token, string Base, EpaDockInp.Data BaseData, bool Full, DateTime At, int Lines, bool Run = false);
    private static readonly List<Pend> _pend = new();
    /// <summary>지금 이어지는 새 선 어림 사슬 — 처음 바탕(표식 · 관망) · 쌓인 명령(온전한 보내기가 끝냄 · Use).</summary>
    private sealed class Chain { public string Base = ""; public EpaDockInp.Data Pre = new(); public List<string> Cmds = new(); }
    private static Chain? _chain;
    /// <summary>임시 표식 → 걷어 낼 것(처음 바탕 · 얹은 관망 · 그때까지 쌓인 명령) — 늦게 온 EXPORT 도 걷어 내게 최근 8개.</summary>
    private sealed record Prov(EpaDockInp.Data Pre, EpaDockInp.Data Post, List<string> Cmds);
    private static readonly Dictionary<string, Prov> _provOf = new();
    private static readonly Queue<string> _provOrder = new();
    /// <summary>어림으로 이미 보낸 새 선(다시 안 보냄 — 온전한 보내기가 비움).</summary>
    private static readonly HashSet<ObjectId> _sketched = new();
    private static int _tmpSeq;
    /// <summary>★[검토 1211 L1] 새 선 어림을 마지막으로 못 보낸 때(EPANET 바쁨) — 1초 안에는 다시 안 함.</summary>
    private static DateTime _sketchFailAt;
    /// <summary>★[JACK 1211 «관로가 끊어지는 게 늦어»] 어림 사슬의 임시 관 → 원본(«DWG:…» 사람의 도면 선 · 그 밖 = SHP 등 모형 그림 선) — 모형 관 선 맞춤에 씀(온전한 보내기가 비움).</summary>
    private static readonly Dictionary<string, string> _tmpSrc = new();
    /// <summary>어림 사슬이 도면 선(DWG)의 관을 나눴음 — 그 선은 온전한 보내기가 잘라서 손 뗀 사이를 짧게(HandsOff 1초 · 2.5초).</summary>
    private static bool _sketchDwgSplit;
    /// <summary>시험용 — 어림 사슬이 도면 선의 관을 나눴는가.</summary>
    internal static bool SketchSplitDwg => _sketchDwgSplit;
    /// <summary>마지막 온전한 보내기 때의 고침 순번 — 그 뒤 새 선 말고 다른 고침이 있으면 손 뗀 사이를 짧게(HandsOff).</summary>
    private static long _editNSent = -1;
    private static double _defDia = 150, _defRough = 110;
    /// <summary>시험용 — 화면 없는 시험은 EPANET 이 없어 새 선 어림을 이것으로 «보냄»(돌려줌 = 받았는가). 실사용 null.</summary>
    internal static Func<string, bool>? SendForTest { get; set; }
    /// <summary>시험용 — 마지막 새 선 어림 글.</summary>
    internal static string LastSketch { get; private set; } = "";
    /// <summary>시험용 — 마지막 받기 · 보내기가 관 자료를 어디서(«이어 씀» · «읽음» · «건네받음»).</summary>
    internal static string LastPullSrc { get; private set; } = "";
    internal static string LastPrepSrc { get; private set; } = "";
    /// <summary>속도 재기용 — 마지막 보내기에서 EPANET 것과 견주는 데(INP 글 읽기 + 차이 → 명령) 걸린 ms(-1 = 안 견줌).</summary>
    internal static long LastCompareMs { get; private set; } = -1;
    /// <summary>시험용 — EPANET 이 ADD 를 안다고 침(화면 없는 시험엔 통로가 없음).</summary>
    internal static bool CapAddForTest { set => _capAdd = value; }
    private static bool DeltaOk => _capAdd && (!PipeLog.Headless || SendForTest != null);
    /// <summary>새 선 어림(임시 이름)이 얹힌 관망의 표식인가.</summary>
    internal static bool IsProv(string token) => _provOf.ContainsKey(token);

    /// <summary>
    /// 그 INP 의 «바뀐 것만» 묶음을 꺼낸다(EpaDock.Reload — 한 번). null = 없음(RELOAD) · same = EPANET 것과 같음(보낼 것 없음 — RELOAD 도 안 함).
    /// </summary>
    internal static Delta? TakeDelta(string path, out bool same)
    {
        var d = _delta;
        _delta = null; same = false;
        if (d == null || !string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase)) return null;
        if (d.Text.Length == 0) { same = true; return null; }
        return d;
    }

    /// <summary>묶음을 EPANET 이 받음(통로 1 답) — 답(ADDOK · ADDFAIL)을 기다림.</summary>
    /// <param name="run">그 묶음 뒤에 해석(RUN)도 부탁함 — 묶음이 거절되면 다음 보내기와 함께 다시(검토 1211 L2).</param>
    internal static void DeltaSent(Delta d, bool run = false)
    {
        _pend.Add(new Pend(d.Token, d.Base, d.BaseData, true, DateTime.UtcNow, d.Lines + 1, run));
        if (_pend.Count > 32) _pend.RemoveRange(0, _pend.Count - 32);
    }

    /// <summary>ADDOK &lt;줄 수&gt; &lt;ms&gt; &lt;표식&gt; — 그 묶음까지 받음.</summary>
    internal static void AddOk(string arg)
    {
        var t = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string tok = t.Length > 2 ? t[2] : "";
        int i = _pend.FindIndex(x => x.Token == tok);
        if (i < 0) { PipeLog.Line("[EPANET 도킹] 바뀐 것만 넣음 — " + arg); return; }
        var p = _pend[i];
        _pend.RemoveRange(0, i + 1);
        PipeLog.Line($"[EPANET 도킹] 바뀐 것만 넣음({(p.Full ? "보내기" : "새 선 어림")}) — {(t.Length > 0 ? t[0] : "?")}줄 · EPANET {(t.Length > 1 ? t[1] : "?")} ms · 왕복 {(DateTime.UtcNow - p.At).TotalMilliseconds:0} ms · 표식 {tok}");
    }

    /// <summary>
    /// ADDFAIL &lt;표식&gt; &lt;줄&gt; &lt;까닭&gt; — EPANET 이 그 묶음을 하나도 안 넣음(모두 아니면 하나도 안 · 뒤에 보낸 묶음도 바탕이 달라 거절됨).
    /// 기준을 그 묶음 앞으로 되돌리고(보내기 묶음이면 RELOADNO 거절과 같게 — 받기의 기준도) 다음 보내기는 통째로(곧).
    /// </summary>
    internal static void AddFail(string arg)
    {
        var t = arg.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        string tok = t.Length > 0 ? t[0] : "", why = t.Length > 2 ? t[2] : arg;
        int i = _pend.FindIndex(x => x.Token == tok);
        if (i >= 0)
        {
            var p = _pend[i];
            var gone = new HashSet<string>(_pend.Skip(i).Select(x => x.Token));
            bool runLost = _pend.Skip(i).Any(x => x.Run);
            _pend.RemoveRange(i, _pend.Count - i);
            _epaHas = (p.Base, p.BaseData);
            if (p.Full) { Sent = p.BaseData; _cadSent = p.BaseData; _epaBase = null; }
            _epaKnown.RemoveAll(x => gone.Contains(x.Token));
            // ★[검토 1211 L2] 해석을 함께 부탁한 묶음이 거절됨 — 그 RUN 은 거절 전 관망을 돌림(옛 표식 · 결과 안 받음) → 다음 보내기(통째로)와 함께 다시 해석
            if (runLost) _runAfter = true;
        }
        _chain = null;
        lock (_sketched) _sketched.Clear();
        _noDelta = true;
        if (Linked && Doc != null) { _dirty = true; _dirtyAtV = DateTime.UtcNow.AddSeconds(-5); _dirtyN++; _syncAsked = false; _holdN = -1; }
        string msg = $"EPANET 에 바뀐 것만 넣기 불가 — 사유: {why} → 통째로 다시 보냄";
        PipeLog.Line($"[EPANET 도킹] {msg} · 표식 {tok}{(i < 0 ? "(모르는 묶음)" : "")}");
        EpaDock.Status(msg);
    }

    /// <summary>바뀐 것만 보내기 상태를 비우고 다음 보내기는 통째로 — EPANET 새로 띄움 · 연동 켜고 끔 · 도면 닫음.</summary>
    private static void DeltaReset(string why)
    {
        bool had = _pend.Count > 0 || _chain != null;
        _noDelta = true; _pend.Clear(); _chain = null; _delta = null;
        _tmpSrc.Clear(); _sketchDwgSplit = false;
        lock (_sketched) _sketched.Clear();
        if (why.Length > 0 && had) PipeLog.Line("[EPANET 도킹] 바뀐 것만 보내기 상태 비움(" + why + ") — 다음 보내기는 통째로");
    }

    /// <summary>
    /// ★[계획 v2 B ①] 모아 둔 새 선 가운데 아직 안 보낸 것을 임시 이름 묶음으로 곧바로 EPANET 에(한가할 때 · 임시 기호를 붙인 바로 뒤).
    /// 받는 중(EXPORT · RELOADNO · 받아 두고 안 넣음) · 보내기 막힘 · 통째로 보낼 차례면 안 함(온전한 보내기가 함). 돌려줌 = 보낸 새 선 수.
    /// </summary>
    private static int SketchNew(Document doc)
    {
        if (!DeltaOk || _noDelta || Cur == null || _epaHas is not { } eh || eh.Token.Length == 0) return 0;
        if (ExportBusy || _pullPath != null || _refused || SyncHeld || _resendOwed || EpaMode.Of(doc) != null) return 0;
        if ((DateTime.UtcNow - _sketchFailAt).TotalSeconds < 1) return 0;      // ★[검토 1211 L1] 방금 못 보냄(EPANET 바쁨) — 1초 뒤 다시(한가할 때마다 거듭 기다리지 않게)
        var db = doc.Database;
        List<ObjectId> ids;
        lock (_newIds) ids = _newIds.Where(i => !i.IsNull && !i.IsErased && i.Database == db).Distinct().ToList();
        lock (_sketched) ids = ids.Where(i => !_sketched.Contains(i)).ToList();
        if (ids.Count == 0) return 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lines = new List<IReadOnlyList<P2>>();
        using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            foreach (var id in ids)
                try { if (tr.GetObject(id, OpenMode.ForRead) is Curve c) { var pts = CurvePts(c); if (pts.Count >= 2) lines.Add(pts); } }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[검토 1211 L1] «보냄» 표시(_sketched)는 보낸 뒤에 — 못 보낸 새 선까지 표시하면 «모두 어림으로 보임»(SketchCovers)이 되어 온전한 보내기가 2 ~ 5초 늦어졌다.
        //   넣을 것이 없거나(닫힌 선 · 점) 어림이 틀림 · 셈 오류는 다시 해도 같으므로 표시(한가할 때마다 다시 셈하지 않게 — 온전한 보내기가 넣음)
        void Done() { lock (_sketched) _sketched.UnionWith(ids); }
        int seq = _tmpSeq;
        EpaDockDelta.SketchResult? sk;
        try { sk = EpaDockDelta.Sketch(eh.Data, lines, Math.Max(_netTol, 1e-6), JoinOn, _defDia, _defRough, ref seq); }
        catch (System.Exception ex) { Done(); PipeLog.Line("[EPANET 도킹] 새 선 어림 못 함(온전한 보내기 때 넣음) — " + ex.Message); return 0; }
        if (sk == null) { Done(); return 0; }
        if (EpaDockDelta.Check(eh.Data, sk.Cmds) is string bad) { Done(); PipeLog.Line($"[EPANET 도킹] 새 선 어림이 틀림({bad}) → 온전한 보내기 때 넣음"); return 0; }      // ★[검토 1211 M2]
        string tok = Guid.NewGuid().ToString("N")[..12];
        string text = string.Join("\n", sk.Cmds) + "\nMARK " + tok + " " + eh.Token;
        bool ok = SendForTest != null ? SendForTest(text) : EpaDock.SendBatch(text);
        long ms = sw.ElapsedMilliseconds;
        if (!ok) { _sketchFailAt = DateTime.UtcNow; PipeLog.Line($"[EPANET 도킹] 새 선 {ids.Count}개 어림 못 보냄(EPANET 바쁨 · 끊김) → 1초 뒤 다시 · 아니면 온전한 보내기 때"); return 0; }
        Done();
        _tmpSeq = seq;
        _chain ??= new Chain { Base = eh.Token, Pre = eh.Data };
        _chain.Cmds.AddRange(sk.Cmds);
        _provOf[tok] = new Prov(_chain.Pre, sk.Post, new List<string>(_chain.Cmds));
        _provOrder.Enqueue(tok);
        while (_provOrder.Count > 8) _provOf.Remove(_provOrder.Dequeue());
        _pend.Add(new Pend(tok, eh.Token, eh.Data, false, DateTime.UtcNow, sk.Cmds.Count + 1));
        _epaHas = (tok, sk.Post);
        Know(tok, _chain.Pre);      // 받기의 견줌 기준 = 임시 묶음을 걷어 낸 관망(Pull 이 Unapply 로 맞춤)
        LastSketch = text;
        PipeLog.Line($"[EPANET 도킹] 새 선 {ids.Count}개 → EPANET 에 바로(임시 이름) — 관 {sk.Pipes} · 절점 {sk.Nodes} · 나눈 관 {sk.Splits} · {ms} ms · 표식 {tok}(진짜 이름 · 지반고는 손을 뗀 뒤 바뀐 것만)");
        ModelSketch(doc, sk);
        return ids.Count;
    }

    /// <summary>
    /// ★[JACK 1211 «그리는 것과 EPANET 반영은 즉각 돼 · 그런데 (캐드의) 관로가 끊어지는 게 늦어»] 어림이 나눈 관 가운데 모형 그림 선(SHP 등 — 우리가 그린
    /// «DHP-관망-관» 선)은 그 순간 캐드에서도 나눈다: 어림을 얹은 관망(임시 이름 포함)으로 HydroOps.SyncModelLinks — 나뉜 관의 선은 앞 토막으로 · 뒤 토막은 임시 이름 선.
    /// 온전한 보내기의 맞춤이 진짜 이름으로 바꾼다(없는 이름의 선은 지우고 새 이름 선을 그림). 그림만 고치는 일이라 한가할 때 · 되돌리기 기록에 안 남김(절점 기호 · 위성지도와 같은 규칙 —
    /// U 로 그 새 선을 되돌리면 다음 보내기의 맞춤이 그림을 관망대로 되돌림) · 지켜보기가 «사람이 선을 고침»으로 안 보게(Cutting).
    /// 사람의 도면 선(«DWG:»)은 여기서 안 자른다 — 관 자료 나눔 · OD · 저장(실도면 약 0.5 s — 1211 16:05 «자르기(도면 선 · 관 자료 저장) 525 ms»)과 한 묶음이라
    /// 온전한 보내기가 자르고, 그 경우는 손 뗀 사이를 짧게 한다(HandsOff).
    /// </summary>
    private static void ModelSketch(Document doc, EpaDockDelta.SketchResult sk)
    {
        string SrcOf(string id) => _links.TryGetValue(id, out var lm) ? lm.Src : _tmpSrc.TryGetValue(id, out var s) ? s : "DWG:";
        foreach (string np in sk.NewPipes) _tmpSrc[np] = "DWG:";      // 새로 그린 선 = 사람의 도면 선(제 선이 있음)
        for (int pass = 0; pass < 2; pass++)      // 같은 어림 안에서 뒤 토막을 또 나눈 것도(부모가 임시 이름)
            foreach (var (tail, parent) in sk.Parent) _tmpSrc[tail] = SrcOf(parent);
        if (sk.Parent.Values.Any(p => SrcOf(p).StartsWith("DWG:", StringComparison.Ordinal))) _sketchDwgSplit = true;
        if (_chain == null || Cur == null) return;
        // 어림 사슬이 바꾼 관(나뉜 앞 토막) · 만든 관(임시 이름) — 그 밖은 보낸 그대로(짝 표의 점 — 모양 지문이 그대로라 안 고침)
        var touched = new HashSet<string>(_chain.Cmds.Where(c => c.StartsWith("SETPIPE ", StringComparison.Ordinal)).Select(c => EpaDockDelta.Parse(c).Id));
        touched.UnionWith(sk.Post.Pipes.Keys.Where(EpaDockDelta.IsTmp));
        if (!touched.Any(id => !SrcOf(id).StartsWith("DWG:", StringComparison.Ordinal))) return;      // 모형 그림 선을 건드릴 것이 없음
        var post = sk.Post;
        List<double[]>? PtsOf(string id)
        {
            if (!post.Pipes.TryGetValue(id, out var pp) || !post.Coords.TryGetValue(pp.N1, out var a) || !post.Coords.TryGetValue(pp.N2, out var b)) return null;
            var r = new List<double[]> { new[] { a.X, a.Y } };
            if (post.Verts.TryGetValue(id, out var vs)) r.AddRange(vs.Select(v => new[] { v.X, v.Y }));
            r.Add(new[] { b.X, b.Y });
            return r;
        }
        var links = new List<(string Id, string Src, List<double[]> Pts)>();
        foreach (var l in Cur.Links)
        {
            if (l.Kind != "Pipe") continue;
            links.Add(touched.Contains(l.Id) && PtsOf(l.Id) is { } np ? (l.Id, l.Src, np) : (l.Id, l.Src, l.Pts));
        }
        foreach (string id in post.Pipes.Keys.Where(EpaDockDelta.IsTmp))
            if (PtsOf(id) is { } tp) links.Add((id, SrcOf(id), tp));
        var db = doc.Database;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool was = _cutting, undoOff = false;
        _cutting = true;
        try
        {
            using (PipeLog.Headless ? null : doc.LockDocument())
            {
                try { db.DisableUndoRecording(true); undoOff = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                var (mf, mn, mg) = HydroOps.SyncModelLinks(db, links);
                if (mf + mn + mg > 0) ShapeTouched = true;      // 다음 온전한 보내기 끝에 위성지도를 맨 아래로(REGEN 은 여기서 안 함 — 무거움)
                PipeLog.Line($"[EPANET 도킹] 모형 관 선 맞춤(어림) — 고침 {mf} · 새로 {mn} · 지움 {mg} · {sw.ElapsedMilliseconds} ms");
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 모형 관 선 맞춤(어림) 못 함(온전한 보내기 때 맞춤) — " + ex.Message); HydroOps.ModelLinksForget(); }
        finally
        {
            if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            _cutting = was;
        }
        if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>시험용 — 한가할 때의 새 선 어림을 지금(화면 없는 시험).</summary>
    internal static int SketchForTest(Document doc) => SketchNew(doc);

    /// <summary>기다리는 새 선이 모두 어림으로 EPANET 에 이미 보이고 그 밖의 고침은 없음 — 온전한 보내기를 늦춰도 됨(HandsOff 2초).</summary>
    private static bool SketchCovers()
    {
        if (!DeltaOk || _noDelta || _runAfter || _editN != _editNSent) return false;
        List<ObjectId> ids;
        lock (_newIds) ids = _newIds.Where(i => !i.IsNull && !i.IsErased).ToList();
        if (ids.Count == 0) return false;
        lock (_sketched) return ids.All(_sketched.Contains);
    }

    /// <summary>
    /// ★[JACK 1211 즉각 반영 (다)] 새 선 받기가 관 자료(메모리)에 더하고 아직 저장 안 한 것 — 곧바로 이어지는 보내기(Prepare)가 저장 뒤 확정(Commit) · 못 하면 되돌림(TakeBack).
    /// Ids · Again = 받은 새 선 · 되돌리기 뒤 다시 넣은 선(되돌릴 때 그대로 모은 새 선으로) · Used = 더한 관의 원본(물려받을 값을 지울 것).
    /// </summary>
    private sealed class TakeRec
    {
        public IntPtr Db;
        public List<ObjectId> Ids = new(), Again = new();
        public HydroProject P = null!;
        public int Added, AgainN, Inherited;
        public HashSet<string> Used = new();
    }
    private static TakeRec? _take;
    private static bool _takeSaved;
    /// <summary>잇달아 되돌린 수(확정하면 0) — 두 번째부터는 저절로 보내기를 막는다(같은 까닭의 되풀이로 화면이 거듭 멈추지 않게).</summary>
    private static int _takeBackN;
    /// <summary>마지막 새 선 받기에 걸린 시간 · 자료를 어디서 — 보내기의 «보냄» 기록 한 줄에 함께(-1 = 이번 명령에 새 선 받기 없음).</summary>
    private static long _takeMs = -1;
    private static string _takeSrc = "";

    /// <summary>받은 새 선을 모은 새 선으로 되돌린다 — 저장 실패 · 보내기 실패(hold = 전처럼 저절로 보내기를 막음 · 캐드에서 고치거나 [다시 보내기]로) · 보낸 관망에 안 들어감(곧 다시).</summary>
    private static void TakeBack(TakeRec t, bool hold, string why)
    {
        lock (_newIds) _newIds.AddRange(t.Ids.Where(i => !i.IsNull && !i.IsErased));
        if (t.Again.Count > 0) _undoRescan = true;
        _dirty = true;
        bool held = hold || ++_takeBackN >= 2;
        if (held) _holdN = _dirtyN;
        PipeLog.Line($"[EPANET 도킹] 연동 — 새 관 {t.Added}개를 관 자료에 못 넣음({why}) → 모은 새 선으로 되돌림 · " + (held ? "캐드에서 고치거나 [다시 보내기]로 다시" : "곧 다시"));
    }

    /// <summary>받은 새 선이 관 자료에 저장됨 — 물려받을 값을 지우고 기록(전: 새 선 받기의 저장 바로 뒤에 하던 것).</summary>
    private static void Commit(TakeRec t)
    {
        _takeBackN = 0;
        if (t.Inherited > 0 || t.Used.Count > 0)
            lock (_heirs) foreach (var k in _heirs.Keys.Where(i => i.IsNull || t.Used.Contains("DWG:" + i.Handle)).ToList()) _heirs.Remove(k);
        if (t.Added == 0) return;
        PipeLog.Line($"[EPANET 도킹] 연동 — 새 관 {t.Added}개 넣음(관경 = 객체 속성 → 레이어 이름의 숫자 → 기본값)"
            + (t.AgainN > 0 ? $" · 되돌리기로 관 자료에서 빠진 새 선 {t.AgainN}개 다시 넣음" : "")
            + (t.Inherited > 0 ? $" · 편집 명령으로 생긴 선 {t.Inherited}개는 고친 · 지운 관의 넣은 값을 물려받음" : ""));
    }

    /// <summary>
    /// 보내기가 관 자료를 다시 읽었을 때(분기 자리 자르기 · 펌프 · 밸브 기호 맞추기 실패 — 메모리 자료가 반쯤 바뀌었을 수 있어 버림) — 받은 새 선을 다시 읽은 자료에 다시 더한다
    /// (이미 저장된 것은 그대로 · 전: 새 선 받기가 먼저 저장해 다시 읽어도 들어 있었다). 더한 원본은 앞의 것과 합침(물려받을 값을 지울 것).
    /// </summary>
    private static void ReAdd(Database db, HydroProject p, TakeRec t)
    {
        var r = AddNew(db, p, t.Ids, t.Again);
        t.P = p; t.Added = r?.Added ?? 0; t.AgainN = r?.AgainN ?? 0; t.Inherited = r?.Inherited ?? 0;
        if (r != null) t.Used.UnionWith(r.Used);
        PipeLog.Line($"[EPANET 도킹] 연동 — 다시 읽은 관 자료에 새 관 {t.Added}개 다시 더함");
    }

    /// <summary>
    /// ★[JACK 1211 즉각 반영 · 계획 2단계 «연동을 끄면 밀린 것을 먼저 끝내고»] 연동을 끄기 바로 전에 그려 아직 관 자료에 안 넣은 새 선(손을 떼기를 기다리던 것)을
    /// 관 자료에 넣는다 — 연동을 끈 뒤 걷기 명령(DHEPADOCKCLEAN) 안에서(되돌리기 한 묶음 · 화면 스레드에서 한 번에). EPANET 에는 안 보냄(연동을 껐으니 [다시 보내기] 때 —
    /// 끈 뒤의 약속과 같음). 저장이 안 되면 모은 새 선으로 되돌려 둔다(다시 연동하면 받음 · 기록). 돌려줌 = 넣은 관 수.
    /// </summary>
    internal static int FlushNewLines(Document doc)
    {
        if (Linked || !ReferenceEquals(doc, Doc) || PendingNew == 0) return 0;
        TakeNewLines(doc);
        var t = _take;
        _take = null;
        if (t == null) { ClearDrawn(); return 0; }
        try { HydroOps.Save(doc.Database, t.P, rethrow: true); }
        catch (System.Exception ex) { TakeBack(t, hold: true, "연동 끔 · 저장 실패 — " + ex.Message); return 0; }
        Commit(t);
        ClearDrawn();
        PipeLog.Line($"[EPANET 도킹] 연동 끔 — 끄기 전에 그린 새 관 {t.Added}개를 관 자료에 넣음(EPANET 에는 [다시 보내기] 때)");
        return t.Added;
    }

    /// <summary>
    /// 새 선들을 관으로 만들어 p 에 더한다 — 관 자료에 이미 있는 선 · 지운 선은 뺌 · 닿아서 받은 표시 · 편집 명령으로 생긴 선의 물려받을 값.
    /// 더한 것이 없으면 null(p 는 그대로).
    /// </summary>
    private static TakeRec? AddNew(Database db, HydroProject p, List<ObjectId> ids, List<ObjectId> again)
    {
        var have = new HashSet<string>(p.Pipes.Select(q => q.Source));
        bool Missing(ObjectId i) => !i.IsNull && !i.IsErased && !have.Contains("DWG:" + i.Handle);
        var again2 = again.Where(Missing).ToList();
        var take = ids.Where(Missing).Concat(again2).Distinct().ToList();
        if (take.Count == 0) return null;
        var add = HydroOps.FromEntities(db, take, p.Defaults.PipeDia > 0 ? p.Defaults.PipeDia : 150);
        if (add.Count == 0) return null;
        // ★[검토 1206 H1] 관망 레이어가 아닌데 닿아서 받은 선 — 관 자료에 표시(그 레이어를 관망 레이어로 안 올림)
        HashSet<string> touched;
        lock (_touchIds) touched = new HashSet<string>(_touchIds.Where(i => !i.IsNull).Select(i => "DWG:" + i.Handle), StringComparer.OrdinalIgnoreCase);
        foreach (var q in add)
            if (touched.Contains(q.Source)) q.Props = new Dictionary<string, string>(q.Props) { [TouchKey] = "1" };
        // ★[검토 1206 2차 N1] 편집 명령(JOIN · BREAK · EXPLODE …)이 만든 새 선 — 고쳐지거나 지워진 관의 넣은 값(관경 · 조도 · 기존/신설 · 속성 칸 ·
        //   EPANET 에서 넣은 값)을 물려받음(분기 자리 자르기의 토막과 같은 규칙: 모양 지문 · 길이 칸 · 넣은 길이는 새 선 것)
        Dictionary<string, (RawPipe From, HydroEdits.PipeEdit? Edit)> heirs;
        lock (_heirs) heirs = _heirs.Where(kv => !kv.Key.IsNull).ToDictionary(kv => "DWG:" + kv.Key.Handle, kv => kv.Value);
        var withEdit = new List<(RawPipe Q, HydroEdits.PipeEdit E)>();
        int inherited = 0;
        foreach (var q in add)
        {
            if (!heirs.TryGetValue(q.Source, out var hv)) continue;
            var f = hv.From;
            q.DiaMm = f.DiaMm; q.Rough = f.Rough; q.Existing = f.Existing;
            var props = new Dictionary<string, string>(q.Props);
            foreach (var (k, v) in f.Props)
            {
                if (k.StartsWith("SRC:", StringComparison.Ordinal)) continue;
                if (k.StartsWith("DBF:", StringComparison.Ordinal) && DH.Pipe.Core.Model.PipeWords.IsLen(k[4..])) continue;
                if (!props.TryGetValue(k, out string? cur) || string.IsNullOrWhiteSpace(cur)) props[k] = v;
            }
            q.Props = props;
            if (hv.Edit != null) withEdit.Add((q, hv.Edit));
            inherited++;
        }
        p.Pipes.AddRange(add);
        if (withEdit.Count > 0)
        {
            p.ToRaw();      // 새 관의 고유 번호(→ EPANET 이름) — 넣은 값을 그 이름에
            foreach (var (q, e) in withEdit)
            {
                string nm = p.Names.Of("P" + q.Uid);
                if (q.Uid.Length == 0 || p.Edits.Pipes.ContainsKey(nm)) continue;
                p.Edits.Pipes[nm] = new HydroEdits.PipeEdit
                {
                    DiaMm = e.DiaMm, Rough = e.Rough, Loss = e.Loss, Status = e.Status, Description = e.Description, Tag = e.Tag, Extra = new Dictionary<string, string>(e.Extra),
                    At = HydroEdits.AtText((q.Pts[0].X, q.Pts[0].Y), (q.Pts[^1].X, q.Pts[^1].Y)), Src = q.Source,
                };
            }
        }
        return new TakeRec { Db = db.UnmanagedObject, Ids = ids, Again = again, P = p, Added = add.Count, AgainN = again2.Count, Inherited = inherited, Used = new HashSet<string>(add.Select(q => q.Source)) };
    }

    /// <summary>
    /// 모아 둔 «새 선»(관망 레이어에 그린 것)을 관으로 넣는다 — DHEPADOCKSYNC 안. 돌려줌 = 넣은 관 수.
    /// 되돌리기 뒤 첫 번이면(_undoRescan) 연동 중 관망 레이어에 그린 선 가운데 아직 있는데 관 자료에 없는 것도 다시 넣는다(검토 1205 보통 1).
    /// ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (나) · (다)]
    ///   · 관 자료는 앞 보내기가 끝낸 것을 이어 쓴다(Kept — 위 조건) · 아니면 전처럼 도면에서 읽음.
    ///   · 저장하지 않는다 — 새 관을 더한 관 자료를 곧바로 이어지는 보내기(Prepare)에 건네(Hand) 그 저장 한 번에 함께 들어간다.
    ///     받은 것은 _take 에 적어 두고 Prepare 가 저장 뒤 확정 · 못 하면 되돌린다(★중간 점검 1209 의 보장 — Prepare 머리 주석).
    ///     보내기 없이 끝나면(그 사이 예외 — 드묾) 다음 새 선 받기 · 한가할 때가 되돌린다.
    /// </summary>
    internal static int TakeNewLines(Document doc)
    {
        var swTake = System.Diagnostics.Stopwatch.StartNew();
        _takeMs = -1; _takeSrc = "";
        if (_take is { } stale) { _take = null; TakeBack(stale, hold: false, "보내기까지 못 감"); }      // 아래에서 다시 받음
        if (ReferenceEquals(doc, Doc)) TakeTouching(doc.Database);      // ★[JACK 1206] 관망 레이어가 아닌데 관망에 닿은 새 선도
        List<ObjectId> ids;
        lock (_newIds) { ids = _newIds.Where(i => !i.IsNull && !i.IsErased).Distinct().ToList(); _newIds.Clear(); }
        _dirty = false; _syncAsked = false;
        var db = doc.Database;
        var again = new List<ObjectId>();
        if (_undoRescan && ReferenceEquals(doc, Doc))
        {
            _undoRescan = false;
            var msId = SymbolUtilityServices.GetBlockModelSpaceId(db);
            var fresh = new HashSet<ObjectId>(ids);      // ★[검토 1205 낮음 L1] 목록 견주기를 해시로(전: 목록 · 목록 = 곱)
            lock (_drawn) again = _drawn.Where(i => !i.IsNull && !i.IsErased && i.Database == db && !fresh.Contains(i)).ToList();      // 지운 선은 쓸 때 거름(N5)
            if (again.Count > 0)
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var ents = again.Where(i => tr.GetObject(i, OpenMode.ForRead) is Entity en && en.OwnerId == msId).ToList();
                    var onNet = ents.Where(i => _netLayers.Contains(((Entity)tr.GetObject(i, OpenMode.ForRead)).Layer)).ToList();
                    // ★[JACK 1206] 관망 레이어가 아닌 선 = 새 선 받기와 같은 기준(끝이 관망 · 받은 선에 닿음) · 닿아서 받은 표시도
                    var touchAgain = Touching(tr, ents.Except(onNet).ToList());
                    lock (_touchIds) foreach (var i in touchAgain) _touchIds.Add(i);
                    again = onNet.Concat(touchAgain).ToList();
                }
        }
        if (ids.Count + again.Count == 0) return 0;
        // ★[JACK 1211 즉각 반영 (나)] 앞 보내기가 끝낸 관 자료를 이어 씀(그 뒤 고침이 없을 때) · 아니면 전처럼 읽음 —
        //   도면 객체를 다시 읽어 바뀐 것은 이어지는 보내기가 한 번에 저장(Prepare 와 같은 까닭 · 여기서 따로 저장하지 않음)
        var kept = Kept(db, take: true);
        var p = kept ?? HydroOps.Load(db, saveSynced: false);
        _takeSrc = kept != null ? "자료 이어 씀" : "자료 읽음";
        // ★[중간 점검 1209] 저장 실패를 삼켜 모은 새 선(_newIds) · 물려받을 값(_heirs)을 비운 채 보내 새 관이 관망에서 영영 빠졌다 —
        //   ★[JACK 1211 (다)] 이제 여기서는 저장하지 않으므로 그 보장은 이어지는 보내기가 지킨다: 받은 것을 _take 에 적어 두고 Prepare 가 저장 뒤 확정 ·
        //   못 하면 모은 새 선 · 다시 넣을 선을 되돌림(물려받을 값은 확정 뒤에만 지움) · 실패면 저절로 보내기는 캐드에서 고칠 때까지 멈춤(전과 같음).
        var t = AddNew(db, p, ids, again);
        HydroOps.Hand(db, p);      // [JACK 1210] 곧바로 이어지는 보내기(Prepare)가 이 자료를 다시 읽지 않게(새 관이 없어도 — 읽은 것을 버리지 않게)
        _takeMs = swTake.ElapsedMilliseconds;
        if (t == null) return 0;
        _take = t;
        return t.Added;
    }

    /// <summary>연동을 끊는다(도면을 닫을 때).</summary>
    internal static void Forget()
    {
        EpaNodeDots.Forget();      // [검토 1208] 닫힌 도면의 기호 목록을 들고 있지 않게
        // ★[JACK 1211 즉각 반영] 닫는 도면의 이어 쓸 관 자료 · 받고 아직 안 넣은 새 관(그 도면의 것 — 버림) · 임시 기호(닫을 때는 위 DocumentToBeDestroyed 가 _orphans 로)
        _kept = null; _take = null; _takeBackN = 0; TmpClear();
        DeltaReset("도면 닫음"); _provOf.Clear(); _provOrder.Clear();      // ★[JACK 1211 즉각] 바뀐 것만 보내기 상태도
        _resendOwed = false;
        Doc = null; Cur = null; Sent = null; _cadSent = null; _links.Clear(); _nodes.Clear(); _byHandle.Clear(); _odBase.Clear(); _selWatch.Clear();
        _epaKnown.Clear(); _lastPull = null; _runAfter = false;
        ClearDrawn();
        _cutFail.Clear(); _undoRescan = false; _undoNoCut = false; _inUndo = false; _dataDb = IntPtr.Zero; _undoBase = 0; _odSnaps.Clear(); _odSnapOrder.Clear(); _odRebaseAll = false;
        EpaDockBadge.Update();      // 연동한 도면이 없어짐 → 표시 숨김
        EpaDock.TakeRun();
        lock (_addOns) _addOns.Clear();
        ClearHighlight();
        ClearMarks();
        WarnNoSource = false; WarnLoose = new(); WarnLooseInfo = new(); WarnTouch = new(); WarnCut = new(); WarnVer++;
        _blkHandles = new(StringComparer.OrdinalIgnoreCase);
    }

    // ───────────────────────────────────────────────────────── 연동 중 OD «EPANET»
    // ★[JACK 1205 «연동중일때는 모형탭의 객체에 OD값에 EPANET 관로에 해당하는 내용의 속성을 만들어줘 거기에 쳐넣어도 EPANET에 반영되게 ·
    //   절점의 경우는 원지반 가져왔으면 그냥 모형탭에서는 안보여도 INP는 자동 적용되면되»]
    //   · 적기: 연동 중 보낼 때마다 관이 된 설계 평면선(DWG 원본)마다 표 «EPANET»(EPANET 모드와 같은 표 · 칸) 한 줄 — 바뀐 줄만 · 해석을 받으면 결과 칸도
    //   · 받기: 보낼 때 «우리가 마지막으로 적은 줄»과 견줘 사람이 고친 칸(설명 · 꼬리표 · 길이 · 관경 · 조도 · 부손실 · 상태)만 관 자료로
    //   · 알아채기: 그 선을 고친 것(ObjectModified) · 고르기가 바뀔 때 앞서 고른 선 · 지도(ADE · MAP) 명령이 끝날 때 전부 — 다르면 다시 보내기
    //   · 한 선이 여러 관(닿은 관에서 나뉨)이면 이름은 «P1,P2» · 길이는 합(고쳐도 안 받음) · 나머지 칸은 그 관들 모두에
    //   절점은 OD 를 안 만든다 — 지반고는 보낼 때마다 원지반(지표면)에서 읽어 INP 에 들어간다(EpaMode.Rebuild · HydroOps.ElevFunc).
    private static readonly Dictionary<string, string[]> _odBase = new();      // 손잡이 → 마지막으로 적은 줄(칸 차례 = EpaOd)
    private static readonly HashSet<string> _selWatch = new();                 // 지금 고른 것 가운데 OD 를 적은 선
    private static bool _odWriting, _odCheckAll;
    /// <summary>
    /// ★[검토 1205 F1] 관 자료 지문마다 «우리가 적은 OD»(그때의 _odBase) 사본 — 되돌리기 · 다시 하기로 관 자료가 그 지문으로 돌아오면 기준도 그 사본으로
    /// (되돌리기가 OD 도 그때 적은 값으로 되돌렸다 → 사람이 고친 칸만 다름 · 아직 안 받은 사람 OD 고침은 다음 보내기의 OdPull 이 받음).
    /// 전: 되돌리기 뒤 기준을 «지금 OD»로 다시 읽어 아직 안 받은 사람 고침이 기준이 되고 다음 적기가 덮었다.
    /// 줄 배열은 바꾸지 않고 갈아 끼운다(OdPull 은 사본을 고침) — 사본끼리 배열을 나눠 써도 안전 · 사본은 가장 최근 OdSnapMax 개.
    /// </summary>
    private static readonly Dictionary<ulong, Dictionary<string, string[]>> _odSnaps = new();
    private static readonly Queue<ulong> _odSnapOrder = new();
    private const int OdSnapMax = 32;
    /// <summary>관 자료를 바꾼 되돌리기 뒤인데 그 지문의 사본이 없음(연동 전 자료 · 오래된 것) — 다음 보내기는 OD 를 받지 않고 기준을 모두 지금 OD 로 다시 읽음.</summary>
    private static bool _odRebaseAll;
    /// <summary>시험용(화면 없는 시험엔 객체 자료가 없음) — OD 줄 읽기를 대신한다. 실사용에서는 늘 null.</summary>
    internal static Func<Database, IEnumerable<ObjectId>, Dictionary<ObjectId, string[]>>? OdReadForTest;
    /// <summary>시험용 — 지금 OD 기준(손잡이 → 마지막으로 적은 줄).</summary>
    internal static Dictionary<string, string[]> OdBaseForTest => _odBase;
    private static bool OdOn => OdReadForTest != null || !PipeLog.Headless && !EpaOd.Unavailable;
    private static Dictionary<ObjectId, string[]> OdRead(Database db, IEnumerable<ObjectId> ids) => OdReadForTest != null ? OdReadForTest(db, ids) : EpaOd.ReadRows(db, ids);

    /// <summary>★[검토 1205 F1] 지금 관 자료 지문(_dataHash)에 지금 OD 기준의 사본을 둔다 — OD 를 적은 뒤마다(보내기 · 받기 · 해석 받기).</summary>
    internal static void OdSnap()
    {
        if (!Linked || _dataHash == 0) return;
        if (!_odSnaps.ContainsKey(_dataHash)) { _odSnapOrder.Enqueue(_dataHash); while (_odSnapOrder.Count > OdSnapMax) _odSnaps.Remove(_odSnapOrder.Dequeue()); }
        _odSnaps[_dataHash] = new Dictionary<string, string[]>(_odBase);
    }

    /// <summary>설계 평면선(DWG 원본) 손잡이 → 그 선에서 나온 관들(밸브 · 펌프 빼고).</summary>
    private static Dictionary<string, List<HydroPipe>> PipesByHandle(HydroNet net)
    {
        var res = new Dictionary<string, List<HydroPipe>>();
        foreach (var p in net.Pipes)
        {
            if (p.Kind.Length > 0 || !p.Source.StartsWith("DWG:", StringComparison.Ordinal)) continue;
            string h = p.Source[4..];
            if (!res.TryGetValue(h, out var list)) res[h] = list = new();
            list.Add(p);
        }
        return res;
    }

    private static HashSet<ObjectId> OdWriteRows(Database db, List<(ObjectId Id, string[] Vals)> rows)
    {
        _odWriting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var done = EpaOd.WriteRows(db, tr, rows);
            tr.Commit();
            return done;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] OD 적기 — " + ex.Message); return new(); }
        finally { _odWriting = false; }
    }

    /// <summary>설계 평면선마다 OD 줄을 적는다(바뀐 줄만). 명령 안 · Rebuild 뒤. 돌려줌 = 적은 수.</summary>
    private static int OdWrite(Document doc, EpaMode.State s)
    {
        if (EpaOd.Unavailable || s.Built == null) return 0;
        var db = doc.Database;
        var rows = new List<(ObjectId Id, string[] Vals)>();
        var keys = new List<string>();
        foreach (var (h, pipes) in PipesByHandle(s.Built.Net))
        {
            var oid = CivilUtil.FromHandle(db, h);
            if (oid.IsNull || oid.IsErased) continue;
            var v = EpaOd.Values(s, "L:" + pipes[0].Id);
            if (v == null) continue;
            if (pipes.Count > 1)
            {
                v[EpaOd.ColId] = string.Join(",", pipes.Select(p => p.Id));
                v[EpaOd.ColLen] = EpaOd.Fmt(pipes.Sum(p => p.Length), "0.##");
                v[EpaOd.ColFrom] = v[EpaOd.ColTo] = v[EpaOd.ColStartElev] = v[EpaOd.ColEndElev] = "";
            }
            if (_odBase.TryGetValue(h, out var was) && was.SequenceEqual(v)) continue;
            rows.Add((oid, v)); keys.Add(h);
        }
        if (rows.Count == 0) return 0;
        var done = OdWriteRows(db, rows);
        int n = 0;
        for (int i = 0; i < rows.Count; i++) if (done.Contains(rows[i].Id)) { _odBase[keys[i]] = rows[i].Vals; n++; }
        return n;
    }

    /// <summary>
    /// ★[칸 재검토 3차 3] 도킹 칸의 [INP 저장] — OD 에서 사람이 고친(아직 안 받은) 칸을 저장에 쓸 관망(s · 메모리)에만 얹는다.
    /// OD 기준(_odBase)은 그대로(받기는 다음 보내기가 — 보내기와 같은 조건: 연동한 그 도면 · 되돌리기 뒤 기준 다시 읽기 차례가 아님). 돌려줌 = 얹은 칸 수.
    /// </summary>
    internal static int OdPeek(Document doc, EpaMode.State s)
        => ReferenceEquals(Doc, doc) && OdOn && _odBase.Count > 0 && !_odRebaseAll ? OdPull(doc, s, peek: true) : 0;

    /// <summary>OD 에서 사람이 고친 칸 → 관 자료(Edits)와 만든 관망. Rebuild 뒤 · 저장 · INP 앞. 돌려줌 = 받은 칸 수. peek = OD 기준을 안 바꿈(OdPeek).</summary>
    private static int OdPull(Document doc, EpaMode.State s, bool peek = false)
    {
        if (!OdOn || s.Built == null) return 0;
        var db = doc.Database;
        var byH = PipesByHandle(s.Built.Net);
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in _odBase.Keys) { var oid = CivilUtil.FromHandle(db, h); if (!oid.IsNull && !oid.IsErased) ids[oid] = h; }
        int changed = 0;
        var notes = new List<string>();
        foreach (var (oid, now) in OdRead(db, ids.Keys))
        {
            string h = ids[oid];
            var was = (string[])_odBase[h].Clone();      // 사본을 고쳐 갈아 끼움(OD 기준 사본 _odSnaps 와 배열을 나눠 씀 — F1)
            if (!peek) _odBase[h] = was;      // 엿보기는 사본만 고침(기준 그대로)
            if (!byH.TryGetValue(h, out var pipes)) continue;
            string who = pipes[0].Id + (pipes.Count > 1 ? $" 외 {pipes.Count - 1}" : "");
            foreach (int f in EpaOd.PipeEditable)
            {
                if (f >= now.Length || f >= was.Length || now[f] == was[f]) continue;
                if (f == EpaOd.ColLen && pipes.Count > 1) notes.Add($"{who} 길이 — 여러 관이라 안 받음");
                else
                {
                    bool any = false;
                    foreach (var p in pipes)
                    {
                        if (!EpaOd.ApplyPipe(s, p.Id, f, now[f])) continue;
                        any = true;
                        // 자리 지문 · 원본 — 설계 평면선을 고쳐 이름이 다른 관으로 옮겨 가도 엉뚱한 관에 안 붙게(EPANET 에서 받은 값과 같은 규칙)
                        if (s.P.Edits.Pipes.TryGetValue(p.Id, out var e) && s.Built.Net.Node(p.From) is { } a && s.Built.Net.Node(p.To) is { } b)
                        { e.At = HydroEdits.AtText((a.X, a.Y), (b.X, b.Y)); e.Src = p.Source; }
                    }
                    if (any) { changed++; notes.Add($"{who} {EpaOd.FieldName(f)} {was[f]} → {now[f]}"); }
                    else notes.Add($"{who} {EpaOd.FieldName(f)} «{now[f]}» — 안 받음(값 꼴)");
                }
                was[f] = now[f];      // 다음 적기(OdWrite)가 지금 값으로 다시 적는다 — 안 받은 값은 되돌아감
            }
        }
        if (notes.Count > 0) PipeLog.Line("[EPANET 도킹] OD 에서 고친 값" + (peek ? "(INP 저장에만 얹음)" : "") + " — " + string.Join(" · ", notes.Take(20)) + (notes.Count > 20 ? $" … {notes.Count}개" : ""));
        return changed;
    }

    // ───────────────────────────────────────────────────────── 절점 기호의 OD
    // ★[JACK 1210 «캐드에 보이는 노드에는 아무 OD 값이 없어» → «절점 기호에 OD 는 EPANET 반영까지»]
    //   · 적기: 절점 기호(연동 중 임시 블록)를 «고를 때» 그 기호에 표 «EPANET» 한 줄을 적는다(2.9만 개에 한꺼번에 적지 않음 — 느려지지 않게 · 한 번에 40개까지).
    //   · 알아채기: 고르기가 바뀔 때 · 지도(ADE · MAP) 명령 뒤에 «우리가 적은 줄»과 견줘 사람이 고친 칸이 있으면 다시 보내기를 건다.
    //   · 받기: 보낼 때(Prepare) 고친 칸(설명 · 꼬리표 · 표고 · 기본 수요 · 배수지 수두)을 절점에 넣은 값(HydroEdits.Nodes)으로 → INP 에 들어가 EPANET 에 반영.
    //   기호는 관망이 바뀌면 다시 만들어지므로(손잡이가 바뀜) 없어진 손잡이의 기준은 그때그때 버린다.
    private static readonly Dictionary<string, (string Id, string[] Vals)> _odNodeBase = new(StringComparer.OrdinalIgnoreCase);
    private static EpaMode.State? _odState;
    private static bool _odNodeCheck;
    private static readonly HashSet<string> _odNodeSel = new(StringComparer.OrdinalIgnoreCase);      // 지금 고른 절점 기호(손잡이)

    /// <summary>고친 절점 OD → 관망 자료(Prepare 안 · Rebuild 뒤). 돌려줌 = 받은 칸 수.</summary>
    private static int NodeOdPull(Document doc, EpaMode.State s)
    {
        if (s.Built == null) return 0;
        var db = doc.Database;
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in _odNodeBase.Keys.ToList())
        {
            var oid = CivilUtil.FromHandle(db, h);
            if (oid.IsNull || oid.IsErased) { _odNodeBase.Remove(h); continue; }
            ids[oid] = h;
        }
        if (ids.Count == 0) return 0;
        int changed = 0; var notes = new List<string>();
        foreach (var (oid, now) in OdRead(db, ids.Keys))
        {
            string h = ids[oid];
            var (id, was0) = _odNodeBase[h];
            var was = (string[])was0.Clone();
            foreach (int f in EpaOd.NodeEditable)
            {
                if (f >= now.Length || f >= was.Length || now[f] == was[f]) continue;
                if (EpaOd.ApplyNode(s, id, f, now[f]))
                {
                    changed++; notes.Add($"{id} {EpaOd.FieldName(f)} {was[f]} → {now[f]}");
                    // 자리 지문 — 이름이 다른 자리로 옮겨 가도 엉뚱한 절점에 안 붙게
                    if (s.P.Edits.Nodes.TryGetValue(id, out var e) && s.Built.Net.Node(id) is { } n) e.At = HydroEdits.AtText((n.X, n.Y));
                }
                else notes.Add($"{id} {EpaOd.FieldName(f)} «{now[f]}» — 안 받음(값 꼴 · 종류)");
                was[f] = now[f];
            }
            _odNodeBase[h] = (id, was);
        }
        if (notes.Count > 0) PipeLog.Line("[EPANET 도킹] 절점 OD 에서 고친 값 — " + string.Join(" · ", notes.Take(20)) + (notes.Count > 20 ? $" … {notes.Count}개" : ""));
        return changed;
    }

    /// <summary>고르기가 바뀜(한가할 때) — ① 적어 둔 절점 OD 가 고쳐졌으면 다시 보내기를 건다 ② 지금 고른 절점 기호에 OD 줄을 적는다(없거나 낡았을 때).</summary>
    private static void NodeOdTouch(Document doc, PromptSelectionResult r)
    {
        if (!OdOn || !Linked || !ReferenceEquals(doc, Doc)) return;
        var db = doc.Database;
        var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_odNodeBase.Count > 0 && (_odNodeCheck || _odNodeSel.Count > 0))
        {
            var ids = new Dictionary<ObjectId, string>();
            // [독립 검토 1210] 앞서 고른 기호만 읽는다(적어 둔 것 전부는 지도 명령 뒤 · 기호가 고쳐졌다는 알림 뒤에만) — 고를 때마다 수천 줄을 읽지 않게
            foreach (string h in (_odNodeCheck ? _odNodeBase.Keys.ToList() : _odNodeSel.Where(_odNodeBase.ContainsKey).ToList()))
            {
                var oid = CivilUtil.FromHandle(db, h);
                if (oid.IsNull || oid.IsErased) { _odNodeBase.Remove(h); continue; }
                ids[oid] = h;
            }
            if (ids.Count > 0)
                foreach (var (oid, now) in OdRead(db, ids.Keys))
                {
                    var was = _odNodeBase[ids[oid]].Vals;
                    if (EpaOd.NodeEditable.Any(f => f < now.Length && f < was.Length && now[f] != was[f])) pending.Add(ids[oid]);
                }
            if (pending.Count > 0 && !_refused)
            {
                _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-2);
                PipeLog.Line($"[EPANET 도킹] 절점 OD 가 고쳐짐({pending.Count}개) → EPANET 에 다시 보냄");
            }
        }
        _odNodeCheck = false;
        _odNodeSel.Clear();
        var st = _odState;
        if (st?.Built == null || r.Status != PromptStatus.OK || r.Value == null || r.Value.Count == 0 || r.Value.Count > 40) return;
        var rows = new List<(ObjectId Id, string[] Vals)>(); var keys = new List<(string H, string Id)>();
        using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent || !EpaNodeDots.IsDot(ent)) continue;
                string node = "";
                using (var xd = ent.GetXDataForApplication(XApp))
                    if (xd != null)
                        foreach (TypedValue tv in xd)
                            if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && t.StartsWith("N:", StringComparison.Ordinal)) node = t[2..];
                if (node.Length == 0) continue;
                string h = ent.Handle.ToString();
                if (pending.Contains(h)) continue;      // 사람이 고친 것을 아직 안 받음 — 덮어쓰지 않는다
                var v = EpaOd.Values(st, "N:" + node);
                if (v == null) continue;
                if (_odNodeBase.TryGetValue(h, out var b) && b.Id == node && b.Vals.SequenceEqual(v)) continue;
                rows.Add((id, v)); keys.Add((h, node));
            }
        // 지금 고른 기호(다음에 고르기가 바뀔 때 견줄 것)
        using (var tr2 = db.TransactionManager.StartOpenCloseTransaction())
            foreach (ObjectId id in r.Value.GetObjectIds())
                if (tr2.GetObject(id, OpenMode.ForRead) is Entity e2 && EpaNodeDots.IsDot(e2)) _odNodeSel.Add(e2.Handle.ToString());
        if (rows.Count == 0) return;
        HashSet<ObjectId> done;
        using (doc.LockDocument()) done = OdWriteRows(db, rows);
        for (int i = 0; i < rows.Count; i++) if (done.Contains(rows[i].Id)) _odNodeBase[keys[i].H] = (keys[i].Id, rows[i].Vals);
    }

    /// <summary>
    /// ★[검토 1205 Q-a · Q-b] 그 선들(null = 모두)의 OD 기준(_odBase)을 지금 OD 로 다시 읽는다(적지 않음) — 되돌리기가 되돌린 OD 를 사람이 고친 값으로 받지 않게.
    /// OD 줄이 없어졌거나 지워진 선은 기준에서 뺀다(다음 적기가 새로 적음).
    /// </summary>
    private static void OdRebase(Document doc, IEnumerable<string>? handles)
    {
        if (!OdOn) return;
        var db = doc.Database;
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in (handles ?? _odBase.Keys).ToList())
        {
            if (!_odBase.ContainsKey(h)) continue;
            var oid = CivilUtil.FromHandle(db, h);
            if (oid.IsNull || oid.IsErased) { _odBase.Remove(h); continue; }
            ids[oid] = h;
        }
        if (ids.Count == 0) return;
        var seen = new HashSet<string>();
        foreach (var (oid, now) in OdRead(db, ids.Keys)) { _odBase[ids[oid]] = now; seen.Add(ids[oid]); }
        foreach (string h in ids.Values) if (!seen.Contains(h)) _odBase.Remove(h);
    }

    /// <summary>해석을 받으면 OD 줄의 입력 칸(EPANET 이 해석에 쓴 값) · 결과 칸(여러 관이면 유속이 가장 큰 관)을 고친다. 명령 안(DHEPADOCKAPPLY).</summary>
    private static int OdResults(Document doc, EpaDockInp.Data net, HydroResult res)
    {
        if (PipeLog.Headless || EpaOd.Unavailable || _odBase.Count == 0) return 0;
        var db = doc.Database;
        var rows = new List<(ObjectId Id, string[] Vals)>();
        var keys = new List<string>();
        foreach (var (h, was) in _odBase.ToList())
        {
            if (!_byHandle.TryGetValue(h, out var lids) || lids.Count == 0) continue;
            var ps = lids.Where(net.Pipes.ContainsKey).Select(i => net.Pipes[i]).ToList();
            if (ps.Count == 0) continue;
            var oid = CivilUtil.FromHandle(db, h);
            if (oid.IsNull || oid.IsErased) continue;
            var v = (string[])was.Clone();
            var p0 = ps[0];
            v[EpaOd.ColDia] = EpaOd.Fmt(p0.Dia, "0.##"); v[EpaOd.ColRough] = EpaOd.Fmt(p0.Rough); v[EpaOd.ColLoss] = EpaOd.Fmt(p0.Loss);
            if (p0.Status.Length > 0) v[EpaOd.ColStatus] = p0.Status;
            v[EpaOd.ColLen] = EpaOd.Fmt(ps.Sum(q => q.Length), "0.##");
            HydroResult.PipeOut? best = null; EpaDockInp.Pipe? bp = null;
            foreach (var q in ps)
                if (res.Pipes.TryGetValue(q.Id, out var o) && (best == null || Math.Abs(o.Velocity) > Math.Abs(best.Velocity))) { best = o; bp = q; }
            if (best != null && bp != null)
            {
                v[EpaOd.ColFlow] = EpaOd.Fmt(best.Flow, "0.00"); v[EpaOd.ColVel] = EpaOd.Fmt(Math.Abs(best.Velocity), "0.00");
                v[EpaOd.ColUnitLoss] = EpaOd.Fmt(bp.Length > 0 ? Math.Abs(best.Headloss) / bp.Length * 1000 : 0, "0.00");
            }
            if (ps.Count == 1)
            {
                if (res.Nodes.TryGetValue(p0.N1, out var na)) { v[EpaOd.ColStartHead] = EpaOd.Fmt(na.Head, "0.00"); v[EpaOd.ColStartP] = EpaOd.Fmt(na.Pressure, "0.00"); }
                if (res.Nodes.TryGetValue(p0.N2, out var nb)) { v[EpaOd.ColEndHead] = EpaOd.Fmt(nb.Head, "0.00"); v[EpaOd.ColEndP] = EpaOd.Fmt(nb.Pressure, "0.00"); }
            }
            if (v.SequenceEqual(was)) continue;
            rows.Add((oid, v)); keys.Add(h);
        }
        if (rows.Count == 0) return 0;
        var done = OdWriteRows(db, rows);
        int n = 0;
        for (int i = 0; i < rows.Count; i++) if (done.Contains(rows[i].Id)) { _odBase[keys[i]] = rows[i].Vals; n++; }
        return n;
    }

    /// <summary>그 선들의 OD 가 마지막으로 적은 것과 다르면(사람이 고침) 다시 보내기로 표시한다. 한가할 때 · 문서 잠금 안.</summary>
    private static void OdCheck(Document doc, IEnumerable<string> handles)
    {
        if (!OdOn || !Linked || _odRebaseAll) return;      // 관 자료를 바꾼 되돌리기 뒤(사본 없음) — 다시 보내기가 걸려 있고 그 보내기가 기준을 다시 읽음(Q-a)
        var db = doc.Database;
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in handles) { if (!_odBase.ContainsKey(h)) continue; var oid = CivilUtil.FromHandle(db, h); if (!oid.IsNull && !oid.IsErased) ids[oid] = h; }
        if (ids.Count == 0) return;
        foreach (var (oid, now) in OdRead(db, ids.Keys))
        {
            var was = _odBase[ids[oid]];
            if (!EpaOd.PipeEditable.Any(f => f < now.Length && f < was.Length && now[f] != was[f])) continue;
            _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-2);      // (캐드에서 고침 = 바뀜 순번이 늘어 SYNC 막음 풂 · N2 · P11)
            PipeLog.Line("[EPANET 도킹] OD 가 고쳐짐 → EPANET 에 다시 보냄");
            return;
        }
    }

    /// <summary>OD 를 고칠 수 있는 지도 명령(객체 자료 편집 등).</summary>
    private static bool IsOdCommand(string? name)
    {
        string c = (name ?? "").ToUpperInvariant();
        return c.StartsWith("ADE", StringComparison.Ordinal) || c.StartsWith("MAP", StringComparison.Ordinal);
    }

    // ───────────────────────────────────────────────────────── ④ EPANET 에서 고친 것 받기(값 + 모양 · 고칠 때마다)
    // ★[JACK 1206 «EPANET에서 노드를 움직이거나 하는게 안되» · «EPANET의 원래기능은 다되어야해» · «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정»]
    //   1205 의 «모양은 캐드에서만»(다르면 골격을 다시 보내 되돌림)을 걷고 0.69 의 모양 받기(PullShape)를 되살려 넓혔다.
    //   EPANET 이 고칠 때마다 CHANGED → 캐드가 EXPORT(지금 관망을 지도까지 INP 로) → EXPORTED → 한가할 때 DHEPADOCKPULL(한 명령 = 캐드 U 한 번):
    //   · 이름(ID)만 바꾼 것: 자리 · 양 끝 · 꺾인 점이 같은 «지운 것 + 새 것»(EpaDockInp.Renames) — 지우고 다시 그리지 않고 넣은 값의 이름 · 제어 글 · 이름 책만(OD · 속성 그대로)
    //   · 값: 해석 받기와 같은 규칙(TakeEdits) — 자리 지문은 EPANET 의 지금 자리로
    //   · 모양(PullShape): ⓐ 옮긴 절점 = 그 자리의 선 꼭짓점(선 가운데 분기 자리면 꼭짓점을 넣어 · 멀리 옮기면 곁 호를 폄) · 절점 이름표 · 공급 점 · 떨어진 절점도 함께 ·
    //     ⓑ 꺾인 점 = 그 관의 구간만(한 선에 관이 여럿이어도 · 선(LINE)이면 폴리선으로 바꿔) · ⓒ 더한 관 = 관망의 관 레이어에 폴리선(관경 · 조도 · 부손실 · 상태) ·
    //     ⓓ 더한 펌프 · 밸브 = 관 자료만(캐드 객체 없음 — 관 위 넣기와 같게) · ⓔ 지운 관 · 펌프 · 밸브 · 절점 = 선 통째 또는 그 구간만 잘라 냄
    //     (남은 조각 = 원래 선(손잡이 그대로) + 새 선 · OD · 확장 자료 · 관 속성 그대로 · 길이 칸은 비율로) · ⓕ 빈 자리의 새 절점 · 배수지 · 탱크 = 관 자료(떨어진 절점 · 공급 점 —
    //     캐드 객체 없음 · 관을 이으면 그 관 선의 끝) · ⓗ 끝 절점을 바꾼 관 = 그 선의 끝을 새 절점으로
    //   · 이름 맞추기(Reconcile): 고친 관 자료로 관망을 만들어 자리로 EPANET 의 관 · 절점과 짝 → 그 이름을 이름 책에 → 다시 보내도 EPANET 의 이름 · 모양 그대로
    //   · 모양 · 이름이 바뀌었으면 곧바로 다시 보낸다(골격만 — 짝 표 · 기준을 맞춤). 신설 노선의 관은 노선에서(EPANET 에서 고쳐도 다시 보내면 노선 모양 — 알림)
    private static string? _pullPath;
    private static bool _pullAsked;
    /// <summary>분기 자리 · 관 위 넣기 · EPANET 모양 받기에서 우리가 선을 고치는 중 — 지켜보기(새 선 · 고침 · 지움)가 다시 보내기를 부르지 않게.</summary>
    private static bool _cutting;
    /// <summary>★[JACK 1206] 펌프 · 밸브 기호 맞추기 · 지우기(PumpBlocks)도 같은 깃발 — 우리가 고친 블록 · 선이 다시 보내기를 부르지 않게.</summary>
    internal static bool Cutting { get => _cutting; set => _cutting = value; }
    private static DateTime _pullAt;
    /// <summary>★[검토 1206 N1 · P1] 잇달아 잘린(쓰는 도중) · 못 연 EXPORT 파일을 읽은 수 — 다 읽었을 때 · 포기할 때(EPANET 꺼짐 · 연동 꺼짐)만 0.</summary>
    private static int _tornN;
    /// <summary>★[검토 1206 P6] 잘린 파일을 다시 읽으며 기다리는 중 — 띠는 Pull 의 «아직 끝까지 못 읽음»이 맡음(EXPORT 다시 부탁 띠와 번갈아 깜박이지 않게).</summary>
    internal static bool TornWait => _tornN > 0;
    /// <summary>★[검토 1206 R2] 받을 파일을 쓴 EPANET 이 끝남(받기 전에 꺼짐) — 그래도 잘렸으면 더 안 기다림. 새 EXPORTED(PutPull) · 다 읽음 · 포기에서 지움.</summary>
    private static bool _pullOrphan;
    /// <summary>★[검토 1206 P4 · P6] 잘린 파일의 크기 · 고친 시각(앞 읽기) · 잇달아 그대로인 수 · 처음 잘린 때(30초 안내).</summary>
    private static (long Len, DateTime At) _tornSig;
    private static int _tornSame;
    private static DateTime _tornSince;

    /// <summary>EPANET 이 지금 관망을 쓸 파일(도면 폴더 «도면이름_수리검토»의 한 이름).</summary>
    internal static string? ExportPath()
    {
        if (Doc == null) return null;
        try { string dir = WorkDir(Doc); Directory.CreateDirectory(dir); return Path.Combine(dir, "수리검토_EPANET.inp"); }
        catch { return null; }
    }

    /// <summary>EPANET 이 썼다(EXPORTED) — 한가할 때 받는다.</summary>
    // ★[검토 1206 조건 1] 받을 파일이 왔으면 EXPORT 기다림(CHANGED · RELOADNO 뒤)은 끝 — 이제는 «받아 두고 아직 안 넣음»(_pullPath)이 보내기를 막는다(통로 EXPORTED 가 아닌 길로 와도 같게)
    internal static void PutPull(string path) { _pullPath = path; _pullAsked = false; _exportAt = DateTime.MinValue; _pullOrphan = false; _pullTry = null; _pullFailN = 0; }
    /// <summary>
    /// ★[중간 점검 1209 독립 검토 L-3] 받기(Pull)의 읽기 구간(받을 파일을 붙들어 둔 곳 — holdPull ~ ReadDone)에 들어간 파일 · 그 파일의 읽기가 예외로 못 끝난 횟수.
    /// 같은 파일로 다시 들어왔는데 앞 시도가 다 못 읽었으면(ReadDone 을 못 지남) 하나 셈 · 새로 쓴 파일(PutPull) · 다 읽음(ReadDone)이면 0.
    /// </summary>
    private static string? _pullTry;
    private static int _pullFailN;
    /// <summary>
    /// ★[JACK 1210 남은 일 L6] 받기를 커밋한 뒤 다시 보내기가 실패해 기준(Cur)이 옛것으로 남음 — 이 동안 EPANET 고침을 또 받으면 앞 받기의 구조 고침을 다시 넣어
    /// 더한 관이 두 번 그려질 수 있다 → 다시 보내기가 될 때까지(Use) 받기를 막는다(그 EPANET 고침은 안 받고 알림 · [다시 보내기] = 캐드 것으로 맞춤). 연동을 잊으면 풀림.
    /// </summary>
    private static bool _resendOwed;
    internal static void ResendOwed() { if (Linked && Doc != null) { _resendOwed = true; PipeLog.Line("[EPANET 도킹] 받은 뒤 다시 보내기 실패 — 다시 보낼 때까지 받기 막음"); } }
    private const int PullFailMax = 3;
    /// <summary>★[검토 1206 6차 2] 마지막 받기(Pull) 직전에 EPANET 이 꺼져 있었음(쓴 EPANET 이 끝남 · 프로그램 없음) — 다시 보내야 하는 받기여도 다시 띄우지 않음(SendWhenOpen).</summary>
    internal static bool PulledClosed { get; private set; }
    /// <summary>
    /// ★[검토 1206 6차 2] 받기 직전에 EPANET 이 꺼져 있었는데 다시 보내야 하는 받기(모양 · 이름이 바뀜) — 꺼진 EPANET 을 다시 띄우지 않는다(사용자가 막 닫음).
    /// 캐드가 앞섬(_dirty)을 켜고 저절로 보내기(SYNC — 꺼져 있으면 띄움)만 막아(_holdN) 다음에 EPANET 을 켤 때 보냄([다시 보내기] · [해석 돌리기] · 연동 켜기 ·
    /// 캐드에서 고치면 막음이 풀려 일반 SYNC 규칙대로 — 꺼져 있으면 띄움). 돌려줌 = 알림 글(마지막 알림에도 붙임).
    /// </summary>
    internal static string SendWhenOpen()
    {
        _dirty = true; _dirtyAt = DateTime.UtcNow; _holdN = _dirtyN; _syncAsked = false;
        const string msg = "EPANET 이 닫혀 있어 다음에 켤 때 보냄";
        LastNote = LastNote.Length > 0 ? LastNote + " · " + msg : $"{DateTime.Now:HH:mm} " + msg;
        PipeLog.Line("[EPANET 도킹] 받은 것을 다시 보내야 하나 " + msg + "(꺼진 EPANET 을 다시 띄우지 않음)");
        return msg;
    }
    /// <summary>★[검토 1206 P2] [다시 보내기] — 받아 둔 파일이 있으면(잘려 다시 읽는 중 포함) 한가할 때 곧바로 다시 읽어 봄(5 · 10초 기다리지 않고). 돌려줌 = 잘린 파일을 기다리는 중.</summary>
    internal static bool PullNow() { if (_pullPath != null) _pullAsked = false; return TornWait; }

    /// <summary>받은 INP 의 좌표 소수 자리에서 «같은 자리»의 허용차(EPANET 은 Map Dimensions 의 자릿수로 반올림해 쓴다).</summary>
    private static double ShapeTol(string text)
    {
        int digits = 6;
        var m = System.Text.RegularExpressions.Regex.Match(text, @"\[COORDINATES\][^\[]*?\n\s*[^;\s\[][^\t\r\n]*\t\s*-?\d+(?:\.(\d*))?", System.Text.RegularExpressions.RegexOptions.Singleline);
        if (m.Success) digits = m.Groups[1].Success ? m.Groups[1].Value.Length : 0;
        return Math.Max(0.011, 0.51 * Math.Pow(10, -digits));
    }

    private static double SegDist(P2 a, P2 b, P2 q)
    {
        double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * vx + (q.Y - a.Y) * vy) / l2, 0, 1);
        return Dist(new P2(a.X + vx * t, a.Y + vy * t), q);
    }

    /// <summary>짝 표의 꺾은선에서 점까지 거리.</summary>
    private static double PathDist(List<double[]> pts, P2 q)
    {
        double best = double.MaxValue;
        for (int k = 0; k + 1 < pts.Count; k++) best = Math.Min(best, SegDist(Pt(pts[k]), Pt(pts[k + 1]), q));
        return pts.Count == 1 ? Dist(Pt(pts[0]), q) : best;
    }

    /// <summary>짝 표 꺾은선의 길이 가운데 점.</summary>
    private static P2 MidOf(List<double[]> pts) => pts.Count >= 2 ? NetRepair.PointAt(new RawPipe { Pts = pts.Select(Pt).ToList() }, 0.5) : pts.Count == 1 ? Pt(pts[0]) : default;

    /// <summary>짝 표의 절점 → 그 절점이 된 공급 점(받는 동안 공급 점 목록이 바뀌어도 같은 것을 가리키게 미리 잡아 둠).</summary>
    private static Dictionary<string, RawSource> SourcesOf(HydroProject p)
    {
        var res = new Dictionary<string, RawSource>();
        if (Cur == null) return res;
        foreach (var n in Cur.Nodes) if (n.Src >= 0 && n.Src < p.Sources.Count) res[n.Id] = p.Sources[n.Src];
        return res;
    }

    /// <summary>
    /// 받아 둔 EPANET 관망(EXPORTED)을 캐드에 반영한다(DHEPADOCKPULL 명령 안 — 도면 선 · 관 자료 · 이름 책이 한 명령 = 캐드 U 한 번).
    /// resend = 모양 · 이름이 바뀜 → 부르는 쪽이 곧바로 다시 보낸다(골격만 — 짝 표 · 기준 맞춤). 돌려줌 = 알림 글 · 없으면 "".
    /// </summary>
    /// <param name="own">★[검토 1207 H2 · M1] 캐드가 스스로 만든 «받을 관망»(절점 기호를 끈 것 — EPANET 이 보낸 것이 아님): EPANET 이 가진 것 · 마지막 받은 것 · 표식 기록 ·
    /// «같으면 다시 안 읽힘» 기준을 건드리지 않고(EPANET 은 아직 옛 관망 — 다시 보낼 때 새 표식 · 거절되면 옮기기 전 자료가 기준) 같은 자리 허용차는 0.011 m 고정.</param>
    internal static string Pull(Document doc, out bool resend, bool own = false)
    {
        resend = false;
        string? path = _pullPath;
        _pullPath = null; _pullAsked = false;
        if (path == null) return "";
        PulledClosed = _pullOrphan || (!PipeLog.Headless && !EpaDock.ProcessAlive);      // ★[검토 1206 6차 2] 받기 직전에 EPANET 이 꺼져 있음(다 쓴 파일을 남기고 끝남)
        // ★[검토 1206 P9 · R3] 보낸 관망 기준이 없음(연동을 잊음) — 받기가 일찍 끝남: 잘림 셈 · 거절 · 기다림 · 미룬 해석을 모두 풀고 알림(ExportLost)
        //   (전: 미룬 해석만 버려 잘림 셈이 남으면 띠 · [다시 보내기] 알림이 어긋나고 거절 표시가 남으면 보내기가 멈춤)
        if (Doc == null || Cur == null || Sent == null) { ExportLost("보낸 관망 기준이 없음"); return ""; }
        // ★[검토 1206 R3] 다른 도면에서 불림(명령이 도는 사이 도면을 바꿈) — 받을 파일을 되돌려 둠(연동한 도면이 앞에 오면 한가할 때 받음 · 미룬 해석도 그 받기 끝에서)
        if (!ReferenceEquals(doc, Doc)) { _pullPath = path; return ""; }
        // ★[검토 1206 P9 · P5] 받을 파일이 없음(지워짐) — 미룬 해석을 버리고 거절 · 기다림도 풀고 알림(전: 말없이 끝나 거절 표시가 남으면 보내기가 멈춤)
        if (!File.Exists(path)) { ExportLost("받을 관망 파일이 없음"); return ""; }
        // ★[JACK 1210 남은 일 L6] 앞 받기 뒤 다시 보내기가 아직 안 됨 — 이 고침을 받으면 앞 받기의 관이 두 번 그려질 수 있다 → 안 받음(보내기는 풀어 둠 — [다시 보내기]가 맞춤)
        if (_resendOwed && !own)
        {
            const string hold = "받기 보류 — 사유: 앞 받기 뒤 다시 보내기 실패 → [다시 보내기](캐드 관망으로 맞춤 · 이번 EPANET 고침은 덮임)";
            _dirty = true;
            ExportLost("앞 받기 뒤 다시 보내기 실패", note: hold);
            return hold;
        }
        // ★[검토 1206 N1 · P3 · P5] EPANET 이 이 파일을 쓰는 중이면 받지 않는다(거절 되돌리기도 아직). 공유는 읽기 · 지우기만 — EPANET 이 쓰는 중이면 열기가 실패하고
        //   (잘린 글 · 앞은 옛것 뒤는 새것인 섞인 글을 원천 차단 — 검토자 실험) 캐드가 읽는 동안은 EPANET 의 쓰기가 실패(EXPORTFAIL — EPANET 이 고친 표시를 지킴).
        //   한 번에 읽어 여는 시간을 줄임 · 열기 예외는 IO · 권한 둘 다 «못 엶»으로(전: 권한 예외가 밖으로 나가 거절 표시가 남음) · 바로 앞에서 사라졌어도(바꿔 쓰기 사이) 못 엶(다시 읽기)
        string text;
        try
        {
            byte[] raw;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                raw = new byte[fs.Length];
                fs.ReadExactly(raw);
            }
            using var rd = new StreamReader(new MemoryStream(raw), HydroRunner.InpEncoding());
            text = rd.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { text = ""; }
        catch (Exception ex) { ExportLost("관망 파일을 못 읽음 — " + ex.Message); return ""; }      // 그 밖의 예외(드묾) — 거절 표시 · 기다림이 어긋나게 남지 않게 풀고 알림
        if (!EpaDockInp.Whole(text))
        {
            int n = ++_tornN;
            if (n == 1) _tornSince = DateTime.UtcNow;
            // ★[검토 1206 P1] EPANET 이 꺼졌거나 연동을 껐으면 더 기다릴 까닭이 없음 → 한 번에 포기(받을 파일 비움 · 못 받음 알림)
            //   (전: 못 받음이 셈을 0 으로 되돌리고 한가할 때 받기는 연동을 안 봐 5초마다 끝없이 다시 읽음)
            //   ★[검토 1206 R1] 꺼짐은 프로그램(프로세스)으로만 봄 — 주 창을 다시 찾는 중(Heal · 분리)은 살아 있음 · ★[R2] 쓴 EPANET 이 이미 끝났으면(_pullOrphan) 꺼짐
            //   ★[R5] 연동을 끄며 포기 = 사람이 한 일 — 다시 켜면 «켜는 순간 맞춤»으로 캐드 것을 보내 못 읽은 EPANET 고침을 덮으므로 그대로 알림
            bool gone = _pullOrphan || (!PipeLog.Headless && !EpaDock.ProcessAlive);
            if (gone) { ExportLost("쓰다 만 관망 파일", ended: true); return ""; }      // 셈(_tornN)도 0 · 받을 파일은 이미 비움
            if (!Linked) { ExportLost("연동 꺼짐", note: "EPANET 고친 것을 못 받고 연동을 끔 — 연동을 다시 켜면 캐드 것을 보냄(EPANET 고침은 덮임)"); return ""; }
            // ★[검토 1206 P2] EPANET 이 살아 있고 연동 중이면 포기하지 않는다 — EPANET 은 EXPORTED 를 보낸 뒤라 «보냈다»(다시 읽기를 거절할 까닭이 없음)여서
            //   여기서 놓으면 다음 SYNC · [해석 돌리기] · [다시 보내기]가 EPANET 고침을 덮는다. 받을 파일을 남겨(SendMustWait 참) 5초(6번째부터 10초)마다 다시 읽음
            _pullPath = path; _pullAsked = true; _pullAt = n >= 6 ? DateTime.UtcNow.AddSeconds(5) : DateTime.UtcNow;
            // ★[검토 1206 P4] 첫 잘림에서는 EXPORT 를 다시 부탁하지 않음(옛 EPANET 은 그 부탁으로 같은 파일을 또 써 잘림을 이어 감) — EXPORTED 와 다시 읽기를 먼저 기다리고
            //   파일 크기 · 고친 시각이 두 번 잇달아 그대로일 때(아무도 안 씀)만 다시 부탁 · 6번째부터는 부탁 없이 읽기만(P2)
            (long, DateTime) sig;
            try { var fi = new FileInfo(path); sig = fi.Exists ? (fi.Length, fi.LastWriteTimeUtc) : (-1, default); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { sig = (-1, default); }
            _tornSame = n > 1 && sig == _tornSig ? _tornSame + 1 : 0;
            _tornSig = sig;
            bool ask = n < 6 && _tornSame >= 2;
            if (ask) { _tornSame = 0; ExportWait(true); EpaDock.ExportAgain(); }
            else if (n == 6) ExportWait(false);      // 알림 시점 — 앞서 다시 부탁한 EXPORT 의 되풀이(10초마다)도 멈춤 · 이제 읽기만
            // ★[검토 1206 P2 · P6] 띠 — 둘째부터(30초가 넘으면 빠져나갈 길도) · 6번째(알림 시점)부터는 마지막 알림(LastNote)에도
            string msg = $"EPANET 이 쓴 관망 파일을 아직 끝까지 못 읽음({n}번) — 다 읽으면 받음" + ((DateTime.UtcNow - _tornSince).TotalSeconds > 30
                ? " · 이 파일을 연 다른 프로그램이 있으면 닫아 주세요 · 안 되면 EPANET 을 닫은 뒤 [다시 보내기] = 캐드 것으로 덮음" : "");
            if (n >= 2) EpaDock.Status(msg);
            if (n >= 6) LastNote = $"{DateTime.Now:HH:mm} " + msg;
            if (n <= 6 || n % 6 == 0) PipeLog.Line($"[EPANET 도킹] EPANET 이 쓰는 중인 관망 파일({(text.Length == 0 ? "못 엶" : "끝 [END] 없음")}) → 안 받음 · 다시 읽음({n}번째{(ask ? " · EXPORT 다시 부탁" : "")})");
            return "";
        }
        if (_tornN > 0) { if (_tornN >= 2) EpaDock.Status(""); _tornN = 0; }      // 다 읽음 — 잘린 파일 띠(둘째부터 띄움)도 지움(받은 글이 비어도 남지 않게)
        _pullOrphan = false;
        // ★[중간 점검 1209] 받을 파일(_pullPath)을 맨 앞에서 비운 뒤 아래 INP 읽기 · 이름 견주기 · 관 자료 읽기가 예외면 «받을 것 있음»이 풀린 채 다음 SYNC 가 EPANET 고침을 덮었다 —
        //   다 읽을 때까지(아래 _cutting 앞) 받을 파일을 되돌려 둬 보내기를 막고(SendMustWait) 예외면 5초 뒤 다시 읽는다(OnIdle).
        //   캐드가 스스로 만든 받기(own) · EPANET 꺼짐 · 연동 끔이면 안 한다(그 파일을 끝없이 다시 읽지 않게 — 그때는 전처럼).
        bool holdPull = !own && Linked && !PulledClosed;
        if (holdPull)
        {
            // ★[중간 점검 1209 독립 검토 L-3] 이 읽기 구간이 매번 같은 까닭으로 던지면 받을 파일이 안 풀려 5초마다 DHEPADOCKPULL 을 다시 부르고(기록에 스택이 쌓임)
            //   보내기도 영영 막혔다(SendMustWait) → 같은 파일의 읽기가 못 끝난 채 다시 오면 세어 3번째 실패 뒤에는 더 읽지 않고 받기를 포기한다 —
            //   받을 파일을 비우고(위에서 이미 비움) ExportLost(거절 · 기다림을 풀고 저절로 보내기는 막음 — 캐드 것으로 말없이 덮지 않게) · 알림([다시 보내기]로 맞춤)
            _pullFailN = _pullTry != null && string.Equals(_pullTry, path, StringComparison.OrdinalIgnoreCase) ? _pullFailN + 1 : 0;
            if (_pullFailN >= PullFailMax)
            {
                _pullTry = null; _pullFailN = 0;
                string giveUp = $"받기 포기 — EPANET 이 쓴 관망 파일을 {PullFailMax}번 잇달아 못 읽음(까닭은 실사용 기록) · [다시 보내기]로 맞추세요(EPANET 에서 고친 것은 캐드 것으로 덮임)";
                ExportLost("같은 관망 파일 읽기 실패 되풀이", note: giveUp);
                return giveUp;
            }
            _pullTry = path;
            _pullPath = path; _pullAsked = true; _pullAt = DateTime.UtcNow;
        }
        void ReadDone() { _pullTry = null; _pullFailN = 0; if (holdPull && ReferenceEquals(_pullPath, path)) { _pullPath = null; _pullAsked = false; } }
        bool refusedHere = _refused;
        TakeRefusal();
        string tk = EpaDockInp.TokenOf(text);
        // ★[검토 1206 조건 1 · M2] 옛 표식의 EXPORT(거절한 EPANET · 거절이 사라짐 · EXPORT 가 RELOAD 보다 먼저) — 캐드가 보내거나 받은 적 있는 표식이면(최근 4개)
        //   받아 주고 그 관망과 견줘 그 뒤 고친 것만 받는다 → 다시 보냄. 모르는 표식 = EPANET 에서 다른 파일을 엶 → 안 받음.
        var known = tk != Cur.Token ? Known(tk) : null;
        bool old = known != null;
        if (tk != Cur.Token && !old)
        {
            const string other = "EPANET 관망이 보낸 것과 다름(EPANET 에서 다른 파일을 열었음?) → 안 받음 · [다시 보내기]";
            PipeLog.Line($"[EPANET 도킹] {other} — 표식 {(tk.Length > 0 ? tk : "없음")}");      // 실사용 기록에도(전: 명령줄에만)
            _runAfter = false;      // ★[검토 1206 N3] 미룬 해석도 버림(다른 파일을 돌리거나 한참 뒤 관계없는 보내기가 RELOADRUN 이 되지 않게)
            ReadDone();
            return other;
        }
        var back = EpaDockInp.Read(text);
        // ★[JACK 1211 «즉각» · 계획 v2] 새 선 어림(임시 이름 ~N · ~P)이 얹힌 채 EPANET 이 쓴 관망 — 그 묶음을 걷어 낸 것으로 견준다(임시 관을 «EPANET 에서 더함»으로
        //   도면에 또 그리지 않게 · 나눈 관은 나누기 전으로 · 사람이 고친 칸은 남김). EPANET 이 실제로 가진 것(backRaw)은 «EPANET 이 가진 것» 기준으로(아래 _epaHas) —
        //   다시 보내기가 그 임시 것을 진짜 이름으로 바꾸는 차이 묶음을 만든다.
        var backRaw = back;
        bool prov = _provOf.TryGetValue(tk, out var pv);
        int tmpIgnored = 0;
        if (prov)
        {
            // ★[검토 1211 ③ «임시 이름이 캐드로 되돌아오면 안 됨»] 온전한 보내기 전에는 임시 객체의 고침을 받지 않는다 — 임시 관 · 절점의 값 · 옮김 · 지움 ·
            //   이름 바꿈(그 자리의 새 이름 절점 · 그 관) · 임시 절점에 이은 새 관 · 진짜 관의 끝을 임시 절점으로 바꿈은 걷어 내고(진짜 객체의 고침은 받음) 알림에 그 수.
            //   걷어 낸 것은 다시 보내기의 차이 묶음이 EPANET 에서도 캐드대로 되돌린다(EPANET = 캐드).
            double ptol = ShapeTol(text);
            back = EpaDockDelta.Unapply(back, pv!.Pre, pv.Post, pv.Cmds, ptol);
            tmpIgnored = EpaDockDelta.TmpEdits(backRaw, pv.Post, pv.Cmds, ptol) + EpaDockDelta.DropTmpTouched(back, pv.Pre, pv.Post, ptol);
            PipeLog.Line($"[EPANET 도킹] 받은 관망에 새 선 어림(임시 이름 {pv.Cmds.Count}줄)이 얹혀 있음 — 걷어 내고 견줌 · 임시 객체 고침 안 받음 {tmpIgnored}곳 · 표식 {tk}");
        }
        // ★[EPANET 3차 재검토 Q-b] 빈 관망(관 · 절점 0개)인데 짝 표에는 있음 = EPANET 에서 File › New 가 끼어든 것 — 받지 않는다
        //   (전: «지운 관 = 선 통째 잘라 냄»대로 도면 선을 모두 지울 수 있었음). 도면 · 연동 · 앞섬(_dirty)은 그대로(사람이 고름) · 받기 기다림은 이미 풀림(받을 파일 비움 · 거절 되돌림)
        //   · 미룬 해석도 버림(빈 관망을 돌리지 않게). 관을 몇 개만 지운 것은 전처럼 받는다.
        if (!back.LinkIds.Any() && !back.NodeIds.Any() && (_links.Count > 0 || _nodes.Count > 0))
        {
            _runAfter = false;
            const string empty = "EPANET 이 빈 관망을 보냄 — 받지 않음(EPANET 에서 새 망을 열었으면 [다시 보내기]로 캐드 관망을 다시 보냄)";
            LastNote = $"{DateTime.Now:HH:mm} " + empty;
            PipeLog.Line($"[EPANET 도킹] {empty} — 표식 {(tk.Length > 0 ? tk : "없음")}");
            ReadDone();
            return empty;
        }
        _holdN = -1;      // ★[검토 1206 P7] 온전히 받음 — SYNC 를 막던 까닭(못 받음)이 풀림(전: 다시 안 보낸 받기면 막음이 남아 그 전 캐드 고침이 다음 고침 때까지 안 감)
        double tol = own ? 0.011 : ShapeTol(text);
        // ★[검토 1206 N3] 다시 보내지 않고 끝난 받기 — 미룬 해석(받기 전 관망의 해석 · 거절된 RELOADRUN)은 지금 관망(= EPANET 것)으로 RUN 만
        //   (전: 표시가 남아 한참 뒤 관계없는 캐드 보내기가 RELOADRUN 이 되어 부탁하지 않은 해석 · 결과 그리기)
        //   ★[검토 1206 P8] 캐드에 아직 안 보낸 고침(Dirty · 새 선)이 있으면 RUN 을 안 보내고 표시를 남김 — 다음 SYNC 가 RELOADRUN(그 결과는 새 표식이라 버려지지 않음)
        //   ★[P10] EPANET 이 RUN 을 못 받으면(닫는 중) 표시를 되돌리고 알림
        string? runLost = null;
        void RunOnly()
        {
            if (!_runAfter) return;
            if (_dirty || PendingNew > 0) { PipeLog.Line("[EPANET 도킹] 받기 끝 · 캐드에 아직 안 보낸 고침 → 미룬 해석은 다음 보내기와 함께(RELOADRUN)"); return; }
            _runAfter = false;
            PipeLog.Line("[EPANET 도킹] 받기 끝(다시 안 보냄) → 미룬 해석은 RUN 만");
            if (!PipeLog.Headless && !EpaDock.RunNow()) runLost = RunNotTaken();
        }
        // 다시 부탁한 EXPORT 가 겹쳐 방금 받은 것이 또 옴(옛 표식 · 같은 관망 · 그사이 거절 없음) → 건너뜀(이미 받고 다시 보냈음)
        if (old && !refusedHere && _lastPull is { } lp && lp.Token == tk && EpaDockInp.Same(lp.Data, back, tol))
        {
            PipeLog.Line("[EPANET 도킹] 방금 받은 EXPORT 가 또 옴(옛 표식 " + tk + ") → 건너뜀");
            ReadDone();
            RunOnly();
            return runLost ?? "";
        }
        if (known != null) { _epaBase = known; Sent = known; _cadSent = known; }
        var was = known ?? _epaHas?.Data;      // ★[검토 1206 N5] 이 받기 바로 전 EPANET 이 가진 것 — 알림 전용 칸은 이것과 달라진 것만 알림
        bool hasMap = back.Coords.Count > 0;      // 지도가 없는 INP(해석 때 쓰는 것)는 값만
        var (nRen, lRen) = hasMap ? EpaDockInp.Renames(_cadSent ?? Sent, back, tol) : (new Dictionary<string, string>(), new Dictionary<string, string>());
        var backO = nRen.Count + lRen.Count > 0 ? EpaDockInp.Renamed(back, nRen, lRen) : back;      // 보낸 이름으로 돌린 것 — 견주기 · 받기는 이것으로
        var db = doc.Database;
        // ★[JACK 1211 «즉각» · 계획 v2 C] 앞 보내기가 끝낸 관 자료를 이어 씀(그 뒤 캐드 고침이 없을 때 — Kept · 전: 늘 글 3천만 자 풀기 ≈ 0.44 s) · 아니면 전처럼 읽음
        var pk = Kept(db, take: true);
        var p = pk ?? HydroOps.Load(db, saveSynced: false);
        LastPullSrc = pk != null ? "이어 씀" : "읽음";
        bool pulledOk = false;
        var srcOf = SourcesOf(p);
        var notes = new List<string>();
        if (tmpIgnored > 0) notes.Add($"새 선을 넣는 중 — 임시 이름(~) 관 · 절점에서 고친 것 {tmpIgnored}곳은 안 받음 · 진짜 이름으로 바뀐 뒤(손을 떼면) 다시");
        var reshaped = new HashSet<string>();
        var od = new List<(string H, List<(string Table, string[] Names, object[] Vals)> Recs, bool Paste)>();
        var redirect = new Dictionary<string, string>();
        int applied = 0, lostHead = 0, renamed = 0, shape = 0;
        bool structural = false;
        EpaDockInp.ExtraTarget? xt = null;
        // 값 받기 · 이름 바꾸기 · 이름 맞추기 · 저장 — 모양을 고쳤으면 그 트랜잭션을 붙이기 바로 전(저장이 실패하면 도면 고침도 함께 버림)
        void Finish(int found)
        {
            // ★[JACK 1207 «펌프나 밸브는 방향도 중요하기 때문에 EPANET 과 1:1 로 동기화»] EPANET 에서 펌프 · 밸브의 방향을 뒤집음(Reverse — 양 끝이 맞바뀜) → 관 자료의 그 토막도 뒤집음
            //   (전: 안 받아 다음 보내기가 EPANET 의 방향을 캐드 것으로 되돌림). 기호는 다시 보낼 때 그 방향으로(PumpBlocks.Sync)
            int flips = 0;
            if (hasMap && Cur != null && (_cadSent ?? Sent) is { } cad0)
                foreach (var l in Cur.Links)
                {
                    if (l.Kind == "Pipe" || !backO.Ends.TryGetValue(l.Id, out var be) || !cad0.Ends.TryGetValue(l.Id, out var ce) || be != (ce.N2, ce.N1)) continue;
                    if (p.RawOf(l.Id) is not { Kind.Length: > 0 } rq) continue;
                    rq.Pts.Reverse();
                    (rq.ZFrom, rq.ZTo) = (rq.ZTo, rq.ZFrom);
                    flips++;
                }
            if (flips > 0) notes.Add($"펌프 · 밸브 방향 뒤집음 {flips}");
            (applied, lostHead, _, xt) = TakeEdits(p, backO, reshaped, srcOf);
            renamed = Rename(p, nRen, lRen, srcOf);
            structural = found > 0 || renamed > 0 || flips > 0;
            if (structural) Reconcile(db, p, back, tol);
            if (structural || applied > 0) HydroOps.Save(db, p, rethrow: true);
        }
        ReadDone();      // ★[중간 점검 1209] 다 읽음 — 여기부터는 전처럼(모양 넣기가 실패하면 아래 catch 가 EPANET 을 캐드대로 다시 보냄)
        _cutting = true;      // 우리가 고치는 선 — 지켜보기가 다시 보내기를 부르지 않게(모양이 바뀌면 곧바로 다시 보냄)
        try
        {
            if (hasMap) shape = PullShape(doc, p, backO, srcOf, tol, notes, reshaped, od, redirect, Finish, old ? _epaBase : null);
            else Finish(0);
            pulledOk = true;
        }
        catch (System.Exception ex)
        {
            // 캐드 오류(드묾) — 도면 · 관 자료는 안 바뀜(트랜잭션을 버림) → EPANET 을 캐드대로 다시 보낸다(받기를 되풀이하지 않게)
            PipeLog.Line("[EPANET 도킹] EPANET 에서 고친 것을 캐드에 못 넣음 — " + ex.Message + " → EPANET 을 캐드대로 다시 보냄");
            notes.Clear(); od.Clear();
            notes.Add("⚠ 캐드에 못 넣음(캐드 오류 — 실사용 기록) → EPANET 을 캐드대로 되돌림");
            applied = 0; lostHead = 0; renamed = 0; structural = true; xt = null;
        }
        finally { _cutting = false; }
        // ★[JACK 1211 «즉각» · 계획 v2 C] 받아 넣은 관 자료(방금 저장했거나 바뀐 것 없음) — 곧바로 이어지는 다시 보내기가 도면에서 다시 읽지 않고 이어 씀
        //   (전: 받기 뒤 보내기의 «자료 읽음» 0.56 s · 1211 16:05). 받기가 고친 선은 관 자료의 점 · 모양 지문도 함께 고쳐(Repiece) 다시 읽은 것과 같다.
        //   못 넣었으면(캐드 오류 — 위 catch) 관 자료가 반쯤 바뀌었을 수 있어 안 둠(다음 보내기가 도면에서 읽음).
        if (pulledOk && Linked && ReferenceEquals(Doc, doc)) Keep(db, p);
        // 잘라 생긴 새 선 · 폴리선으로 바꾼 선의 객체 자료(OD) — 트랜잭션 뒤(관 위 넣기 · 분기 자리 자르기와 같게)
        if (od.Count > 0)
        {
            int bad = 0;
            _odWriting = true;
            try
            {
                foreach (var (h0, recs, paste) in od)
                {
                    string h = h0;
                    for (int k = 0; k < 8 && redirect.TryGetValue(h, out var nh); k++) h = nh;
                    var oid = CivilUtil.FromHandle(db, h);
                    if (oid.IsNull || oid.IsErased) continue;
                    if ((paste ? MapOd.Paste(db, oid, recs) : MapOd.SetLens(db, oid, recs)) < 0) bad++;
                }
            }
            finally { _odWriting = false; }
            if (bad > 0) notes.Add($"⚠ 선 {bad}개의 객체 자료(OD)를 못 옮김(실사용 기록 — 그 선의 OD 를 다시 넣을 것)");
        }
        // ★[검토 1206 조건 1] 옛 표식으로 받았으면 늘 다시 보낸다(거절된 보내기의 캐드 것도 함께) · 받은 것 = EPANET 이 가진 것
        resend = structural || old || prov;
        if (!own)
        {
            // ★[JACK 1211 즉각] EPANET 이 실제로 가진 것(임시 묶음이 얹혔으면 그대로) — 다시 보내기의 «바뀐 것만» 기준
            // ★[검토 1211 M1] EXPORT 의 좌표 · 꺾인 점은 지도 자릿수(처음 3자리)로 반올림돼 있다 — 허용차(tol) 안이면 EPANET 안의 값은 그 앞에 가졌던
            //   정밀 좌표 그대로라 그것으로 맞춤(안 맞추면 다음 견줌이 반올림을 «옮김»으로 봐 절점의 약 1/5 이 MOVENODE → 통째로)
            var exact = prov ? pv!.Post : was;
            _epaHas = (tk, EpaDockDelta.Snap(backRaw, exact, tol));
            _lastPull = (tk, back); Know(tk, back);      // ★[검토 1206 M2] 이 표식의 EXPORT 가 또 오면 이것이 기준(임시 묶음은 걷어 낸 꼴 — 위 Unapply 와 같은 틀)
            if (resend && !prov) _keepIfSame = (tk, back, tol);      // 다시 보낼 관망이 이것과 같으면 다시 안 읽힘(Prepare)
        }
        if (!resend && !own) { Sent = back; OdResults(doc, back, new HydroResult()); OdSnap(); RunOnly(); }      // 모양 · 이름 그대로면 기준만 새로 · OD 의 입력 칸도
        var told = TakeNotes(xt, back, was);
        if (applied == 0 && lostHead == 0 && !structural && (!old || prov) && notes.Count == 0 && told.Count == 0) return runLost ?? "";
        var parts = new List<string>();
        if (old && !prov) parts.Add("앞서 보낸 것을 EPANET 이 안 읽음(그사이 고침) — 그 뒤 고친 것만 받고 다시 보냄");      // 새 선 어림의 표식은 «안 읽음»이 아님(위 notes 의 알림)
        if (applied > 0) parts.Add($"값 {applied}개 받음");
        if (renamed > 0) parts.Add($"이름 바꿈 {renamed}개");
        if (lostHead > 0) parts.Add($"배수지 · 탱크 값 {lostHead}개는 공급 점을 못 찾아 안 받음");
        parts.AddRange(told);
        parts.AddRange(notes);
        if (runLost != null) parts.Add(runLost);      // ★[검토 1206 P10] 받기 알림이 띠 · 마지막 알림을 덮어도 남게
        string note = "EPANET 에서 고친 것 — " + string.Join(" · ", parts);
        LastNote = $"{DateTime.Now:HH:mm} " + note;
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }

    /// <summary>
    /// EPANET 에서 고친 모양(이름은 보낸 이름으로 돌려 놓은 b)을 도면 선 · 관 자료에 넣는다 — 한 트랜잭션 · finish(찾은 수) = 붙이기 바로 전(값 받기 · 이름 맞추기 · 저장).
    /// 돌려줌 = 찾은 모양 고침 수(0 이면 finish 만 부름). reshaped = 모양이 바뀐 관(그 관의 길이는 값으로 안 받음 — EPANET 의 자동 길이) ·
    /// od = 트랜잭션 뒤에 할 객체 자료(OD) 일(잘라 생긴 새 선에 옮겨 붙이기 · 남은 원래 선의 길이 칸) · redirect = 그 뒤 손잡이가 바뀐 선(선 → 폴리선).
    /// 캐드에서 못 고치는 선(잠긴 레이어 · 세워진 선 · 2D · 3D 폴리선 · 신설 노선)에 걸린 고침은 관 자료도 안 바꾼다 — 다시 보내면 EPANET 도 캐드대로(알림 · 실사용 기록).
    /// </summary>
    private static int PullShape(Document doc, HydroProject p, EpaDockInp.Data b, Dictionary<string, RawSource> srcOf, double tol, List<string> notes, HashSet<string> reshaped,
        List<(string H, List<(string Table, string[] Names, object[] Vals)> Recs, bool Paste)> od, Dictionary<string, string> redirect, Action<int> finish, EpaDockInp.Data? prev = null)
    {
        var db = doc.Database;
        var cad = _cadSent ?? Sent!;
        var cur = Cur!;
        double tol2 = Math.Max(tol, 0.02);      // 관 자료 꼭짓점(호를 잘게 나눈 점)과 견줄 때
        double reach = Math.Max(tol2, p.Options.Gap + tol);      // 자동 보정으로 끝이 옮겨진 관(보정범위 안)
        P2 OldAt(string id) => _nodes.TryGetValue(id, out var nd) ? new P2(nd.X, nd.Y) : default;
        // ── 무엇이 바뀌었나(보낸 짝 표 · 보낸 INP 와 견줌)
        var moved = new List<(string Id, P2 From, P2 To)>();
        foreach (var nd in cur.Nodes)
            if (b.Coords.TryGetValue(nd.Id, out var q) && Dist(new P2(nd.X, nd.Y), q) > tol) moved.Add((nd.Id, new P2(nd.X, nd.Y), q));
        var bNodes = new HashSet<string>(b.NodeIds);
        var goneNodes = cur.Nodes.Where(n => !bNodes.Contains(n.Id)).ToList();
        var newNodes = b.NodeIds.Where(id => !_nodes.ContainsKey(id)).ToList();
        var goneLinks = cur.Links.Where(l => !b.Ends.ContainsKey(l.Id)).ToList();
        var newLinks = b.LinkIds.Where(id => !_links.ContainsKey(id)).ToList();
        // ★[검토 1206 조건 1] 거절(RELOADNO) 뒤 옛 표식으로 받은 것 — 짝 표(캐드가 보낸 것)와 다른 것 가운데 마지막으로 받은 EXPORT(prev) 뒤에 EPANET 에서 고친 것만
        //   (그 EXPORT 의 고침은 이미 받음 — 새 관이 두 번 그려지지 않게 · 캐드만 가진 것(EPANET 이 아직 모름)은 «지운 것»으로 보지 않음)
        if (prev != null)
        {
            var pn = new HashSet<string>(prev.NodeIds);
            moved.RemoveAll(m => prev.Coords.TryGetValue(m.Id, out var pq) && Dist(pq, m.To) <= tol);
            goneNodes.RemoveAll(n => !pn.Contains(n.Id));
            newNodes.RemoveAll(pn.Contains);
            goneLinks.RemoveAll(l => !prev.Ends.ContainsKey(l.Id));
            newLinks.RemoveAll(prev.Ends.ContainsKey);
        }
        var rewired = new List<(LinkMap L, string Old, string New)>();
        var flipped = new HashSet<string>();
        foreach (var l in cur.Links)
        {
            if (!b.Ends.TryGetValue(l.Id, out var be) || !cad.Ends.TryGetValue(l.Id, out var ce) || be == ce) continue;
            if (be == (ce.N2, ce.N1)) { flipped.Add(l.Id); continue; }
            if (be.N1 == ce.N1 || be.N1 == ce.N2) rewired.Add((l, be.N1 == ce.N1 ? ce.N2 : ce.N1, be.N2));
            else if (be.N2 == ce.N2 || be.N2 == ce.N1) rewired.Add((l, be.N2 == ce.N2 ? ce.N1 : ce.N2, be.N1));
            // ★[검토 1206 보통 2] 양 끝이 모두 바뀐 선(같은 받기에서 지우고 그 이름을 다시 쓴 것을 Renames 가 못 가린 것) — 옮기지 않고 지우고 새로 그림
            //   (전: 그 선을 새 양 끝으로 옮겨 엉뚱한 선이 움직였다)
            else if (!goneLinks.Contains(l)) { goneLinks.Add(l); if (!newLinks.Contains(l.Id)) newLinks.Add(l.Id); }
        }
        var bent = new List<(LinkMap L, List<P2> Inner)>();
        foreach (var l in cur.Links)
        {
            if (l.Kind != "Pipe" || l.Pts.Count < 2 || !b.Pipes.ContainsKey(l.Id)) continue;
            var inner = b.Verts.TryGetValue(l.Id, out var vv) ? vv.ToList() : new List<P2>();
            if (flipped.Contains(l.Id)) inner.Reverse();
            var old = l.Pts.Skip(1).Take(l.Pts.Count - 2).Select(Pt).ToList();
            if (inner.Count != old.Count || inner.Zip(old).Any(z => Dist(z.First, z.Second) > tol)) bent.Add((l, inner));
        }
        if (prev != null)
            bent.RemoveAll(x =>
            {
                var pv = prev.Verts.TryGetValue(x.L.Id, out var v0) ? v0 : new List<P2>();
                var bv = b.Verts.TryGetValue(x.L.Id, out var v1) ? v1 : new List<P2>();
                return pv.Count == bv.Count && pv.Zip(bv).All(z => Dist(z.First, z.Second) <= tol);
            });
        int found = moved.Count + goneNodes.Count + newNodes.Count + goneLinks.Count + newLinks.Count + rewired.Count + bent.Count;
        if (found == 0) { finish(0); return 0; }
        var movedAll = new HashSet<string>(moved.Select(m => m.Id));
        foreach (var (id, e) in b.Ends) if (movedAll.Contains(e.N1) || movedAll.Contains(e.N2)) reshaped.Add(id);
        foreach (var (l, _) in bent) reshaped.Add(l.Id);
        foreach (var (l, _, _) in rewired) reshaped.Add(l.Id);
        var goneIds = new HashSet<string>(goneLinks.Select(l => l.Id));
        var byHandle = cur.Links.Where(l => l.Handle.Length > 0).GroupBy(l => l.Handle).ToDictionary(g => g.Key, g => g.ToList());
        // 관 자료 토막(원본 → 토막) — 고치는 동안 같이 맞춘다
        var bySrc = new Dictionary<string, List<RawPipe>>();
        foreach (var q in p.Pipes) { if (!bySrc.TryGetValue(q.Source, out var l)) bySrc[q.Source] = l = new(); l.Add(q); }
        void SetSrc(RawPipe q, string src)
        {
            if (q.Source == src) return;
            if (bySrc.TryGetValue(q.Source, out var ol)) ol.Remove(q);
            q.Source = src;
            if (!bySrc.TryGetValue(src, out var nl)) bySrc[src] = nl = new();
            nl.Add(q);
        }
        List<RawPipe> PiecesOf(string h) => bySrc.TryGetValue("DWG:" + h, out var l) ? l : new List<RawPipe>();
        var fails = new List<string>();
        int rpBad = 0;
        int cMoved = 0, cBent = 0, cNewPipe = 0, cNewSpecial = 0, cNewNode = 0, cRewired = 0, cGone = 0, lenBad = 0;
        // 객체 자료(OD) — 자르거나 폴리선으로 바꿀 선은 고치기 전에 읽어 둔다(선 → 폴리선은 바꿀 때)
        bool odOn = !PipeLog.Headless && !EpaOd.Unavailable;
        var snaps = new Dictionary<string, List<(string Table, string[] Names, object[] Vals)>>();
        if (odOn)
            foreach (string h in goneLinks.Concat(bent.Select(x => x.L)).Select(l => l.Handle).Where(h => h.Length > 0).Distinct())
            {
                var oid = CivilUtil.FromHandle(db, h);
                if (!oid.IsNull && !oid.IsErased) snaps[h] = MapOd.Snapshot(oid, EpaOd.Table);
            }

        var touched = new HashSet<string>();      // 모양을 고친 선 — 끝에 그 선의 관 자료 토막을 새 모양에서 다시 읽음
        var partsOf = new Dictionary<string, List<string>>();      // 지우기로 나뉜 선 → 남은 조각(원래 선이 남으면 맨 앞)
        var rewireOf = new Dictionary<string, List<(P2 From, P2 To)>>();      // 선(손잡이)마다 끝을 옮긴 것(그 선의 토막 끝만)
        using var tr = db.TransactionManager.StartTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        Curve? Ent(string h)
        {
            var oid = CivilUtil.FromHandle(db, h);
            return oid.IsNull || oid.IsErased ? null : tr.GetObject(oid, OpenMode.ForRead) as Curve;
        }
        bool Locked(Entity e) => tr.GetObject(e.LayerId, OpenMode.ForRead) is LayerTableRecord lr && lr.IsLocked;
        // 캐드에서 고칠 수 없는 선 — 그 까닭(고칠 수 있으면 "")
        string Fixable(Curve c, bool shape)
        {
            if (Locked(c)) return "잠긴 레이어";
            if (!shape) return "";
            if (c is not (Line or AcPolyline)) return "2D · 3D 폴리선 · 그 밖의 곡선";
            if (c is AcPolyline pl0 && CivilUtil.ToOcs(pl0, new P2(pl0.StartPoint.X, pl0.StartPoint.Y)) == null) return "세워진 폴리선";
            return "";
        }
        List<Curve> EntsFor(string h)
        {
            var res = new List<Curve>();
            foreach (string x in partsOf.TryGetValue(h, out var ps) ? ps : new List<string> { h })
            {
                string y = x;
                for (int k = 0; k < 8 && redirect.TryGetValue(y, out var ny); k++) y = ny;
                if (Ent(y) is Curve c && !res.Contains(c)) res.Add(c);
            }
            return res;
        }
        // 선 → 폴리선(꺾인 점 · 선 가운데 분기 자리를 넣으려고) — 같은 레이어 · 속성 · 확장 자료 · 관 속성 · 객체 자료(트랜잭션 뒤) · 관 자료 토막의 원본도 새 손잡이로
        AcPolyline ToPoly(Line ln)
        {
            string oh = ln.Handle.ToString();
            if (odOn && !snaps.ContainsKey(oh)) snaps[oh] = MapOd.Snapshot(ln.ObjectId, EpaOd.Table);
            var np = new AcPolyline();
            np.SetPropertiesFrom(ln);
            np.Elevation = ln.StartPoint.Z;
            np.AddVertexAt(0, new Point2d(ln.StartPoint.X, ln.StartPoint.Y), 0, 0, 0);
            np.AddVertexAt(1, new Point2d(ln.EndPoint.X, ln.EndPoint.Y), 0, 0, 0);
            ms.AppendEntity(np); tr.AddNewlyCreatedDBObject(np, true);
            try { using var xd = ln.XData; if (xd != null) np.XData = xd; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            var attr = PipeAttr.Read(ln);
            if (attr != null) PipeAttr.Write(db, tr, np, attr.Dn, attr.Mat, attr.Len);
            string nh = np.Handle.ToString();
            if (!ln.IsWriteEnabled) ln.UpgradeOpen();
            ln.Erase();
            redirect[oh] = nh;
            foreach (var q in PiecesOf(oh).ToList()) SetSrc(q, "DWG:" + nh);
            if (touched.Remove(oh)) touched.Add(nh);
            if (rewireOf.Remove(oh, out var rl)) rewireOf[nh] = rl;
            // 객체 자료: 잘라 남은 원래 선의 «길이 칸 고치기»는 새 선에 «붙이기»로 · 아니면 읽어 둔 줄을 통째로
            bool had = false;
            for (int i = 0; i < od.Count; i++) if (od[i].H == oh) { od[i] = (od[i].H, od[i].Recs, true); had = true; }
            if (!had && snaps.TryGetValue(oh, out var sn) && sn.Count > 0) od.Add((nh, sn, true));
            return np;
        }

        // ── 못 고치는 선에 걸린 것은 빼 둔다(관 자료도 안 바꿈 — 다시 보내면 EPANET 도 캐드대로)
        //    옮긴 절점: 그 절점에 닿은 선 가운데 하나라도 못 고치면 그 절점은 안 옮김(관 자료 · 공급 점 · 이름표도 — 선 끝과 어긋나지 않게)
        var badHandle = new Dictionary<string, string>();
        string Bad(string h, bool shape)
        {
            string key = (shape ? "S:" : "E:") + h;
            if (badHandle.TryGetValue(key, out var why)) return why;
            why = Ent(h) is Curve c ? Fixable(c, shape) : "";
            return badHandle[key] = why;
        }
        if (moved.Count > 0)
        {
            var keep = new List<(string Id, P2 From, P2 To)>();
            var touchOf = new Dictionary<string, List<string>>();
            foreach (var l in cur.Links)
            {
                if (l.Handle.Length == 0 || !cad.Ends.TryGetValue(l.Id, out var ce)) continue;
                foreach (string nid in new[] { ce.N1, ce.N2 })
                    if (movedAll.Contains(nid)) { if (!touchOf.TryGetValue(nid, out var tl)) touchOf[nid] = tl = new(); tl.Add(l.Handle); }
            }
            foreach (var m in moved)
            {
                string? why = null, at = null;
                if (touchOf.TryGetValue(m.Id, out var hs))
                    foreach (string h in hs.Distinct()) { string w = Bad(h, true); if (w.Length > 0) { why = w; at = h; break; } }
                if (why == null) keep.Add(m);
                else fails.Add($"절점 {m.Id} 옮김 — 선 {at} 이 {why}이라 안 옮김(캐드에서)");
            }
            moved = keep;
        }
        var moves = moved.Select(m => (m.From, m.To)).ToList();
        var movedIds = new HashSet<string>(moved.Select(m => m.Id));
        // 옮긴 절점 찾기 칸(넓은 영역을 옮겨도 빨리)
        double cell = Math.Max(1.0, 8 * tol);
        var mgrid = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < moves.Count; i++)
        {
            var k = ((long)Math.Floor(moves[i].From.X / cell), (long)Math.Floor(moves[i].From.Y / cell));
            if (!mgrid.TryGetValue(k, out var ml)) mgrid[k] = ml = new();
            ml.Add(i);
        }
        int MoveOf(P2 q)
        {
            if (moves.Count == 0) return -1;
            long cx = (long)Math.Floor(q.X / cell), cy = (long)Math.Floor(q.Y / cell);
            int best = -1; double bd = tol;
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (mgrid.TryGetValue((cx + dx, cy + dy), out var ml))
                        foreach (int i in ml) { double d = Dist(moves[i].From, q); if (d <= bd) { bd = d; best = i; } }
            return best;
        }
        P2 Mv(P2 q) { int i = MoveOf(q); return i >= 0 ? moves[i].To : q; }

        // ⓔ 지운 선 — 관 자료: 그 선(관 · 펌프 · 밸브)이 든 저장 토막에서 그 구간을 빼고 남은 조각만(앞 조각 = 그 토막 · 뒤 조각 = 새 토막 — 이름은 아래 이름 맞추기가 EPANET 의 것으로)
        //   펌프 · 밸브는 캐드 객체가 없어(관 위 넣기와 같게) 관 자료에서만 뺀다
        var dropped = new HashSet<RawPipe>(ReferenceEqualityComparer.Instance);
        var cuts = new Dictionary<RawPipe, List<(double A, double B, double M)>>(ReferenceEqualityComparer.Instance);
        var goneDone = new List<LinkMap>();
        foreach (var l in goneLinks)
        {
            if (l.Src == HydroProject.RouteSource) { fails.Add($"관 {l.Id} = 신설 노선의 관 — 노선에서 지울 것"); continue; }
            bool special = l.Kind != "Pipe";
            if (!special && l.Handle.Length > 0 && Bad(l.Handle, false) is { Length: > 0 } why) { fails.Add($"관 {l.Id} 지움 — 선 {l.Handle} 이 {why}이라 안 지움(캐드에서)"); continue; }
            goneDone.Add(l);
            var pool = l.Handle.Length > 0 ? PiecesOf(l.Handle) : p.RawOf(l.Id) is RawPipe r0 ? new List<RawPipe> { r0 } : new List<RawPipe>();
            if (l.Pts.Count < 2) continue;
            P2 lm = MidOf(l.Pts), la = Pt(l.Pts[0]), lb = Pt(l.Pts[^1]);
            RawPipe? host = null;
            (double A, double B, double M) at = default;
            double hostOff = double.MaxValue;
            foreach (var q in pool)
            {
                if (dropped.Contains(q) || q.Pts.Count < 2 || special != (q.Kind.Length > 0)) continue;
                var m = ShapeEdit.Locate(q.Pts, lm);
                if (m.Off > reach || m.Off >= hostOff) continue;
                var a = ShapeEdit.Locate(q.Pts, la); var c = ShapeEdit.Locate(q.Pts, lb);
                if (a.Off > reach || c.Off > reach) continue;
                host = q; at = (a.Sta, c.Sta, m.Sta); hostOff = m.Off;
            }
            if (host == null) { if (l.Handle.Length == 0) fails.Add($"관 {l.Id} — 관 자료에서 못 찾음(안 지움)"); continue; }
            if (special) { dropped.Add(host); continue; }
            if (!cuts.TryGetValue(host, out var cl)) cuts[host] = cl = new();
            cl.Add(at);
        }
        foreach (var (q, rs) in cuts)
        {
            double len = ShapeEdit.PathLen(q.Pts);
            bool ring = q.Pts.Count > 3 && Dist(q.Pts[0], q.Pts[^1]) <= 1e-9;
            var gone = new List<(double A, double B)>();
            foreach (var (a, c, m) in rs)
            {
                double lo = Math.Min(a, c), hi = Math.Max(a, c);
                if (ring && (m < lo - tol2 || m > hi + tol2)) { gone.Add((hi, len)); gone.Add((0, lo)); }      // 고리에서 시점을 지나는 구간
                else gone.Add((lo, hi));
            }
            var rest = Remains(q.Pts, gone, tol2);
            if (rest.Count == 0) { dropped.Add(q); continue; }
            var props0 = q.Props;
            double? len0 = q.Len;
            for (int i = 0; i < rest.Count; i++)
            {
                var part = i == 0 ? q : new RawPipe
                {
                    DiaMm = q.DiaMm, Rough = q.Rough, Existing = q.Existing, Label = q.Label, FromMulti = q.FromMulti, Layer = q.Layer, Kind = q.Kind,
                    Parent = q.Parent.Length > 0 ? q.Parent : q.Uid, ZFrom = q.ZFrom, ZTo = q.ZTo,
                };
                part.Pts = rest[i];
                double frac = len > 1e-9 ? ShapeEdit.PathLen(rest[i]) / len : 1;
                part.Len = len0 is double lv ? lv * frac : null;
                part.Props = new Dictionary<string, string>(props0);
                foreach (var (k, v) in props0)      // 원본 속성의 길이 칸 = 남은 조각의 몫(원래 값 × 조각 비율)
                {
                    if (!k.StartsWith("DBF:", StringComparison.Ordinal) || !DH.Pipe.Core.Model.PipeWords.IsLen(k[4..]) || string.IsNullOrWhiteSpace(v)) continue;
                    if (DH.Pipe.Core.Model.PipeWords.TrySplitLen(v, frac, out string f, out _)) part.Props[k] = f;
                    else if (!(q.Source.StartsWith("DWG:", StringComparison.Ordinal) && snaps.ContainsKey(q.Source[4..]))) lenBad++;      // ★[검토 1206 L10] OD 로 세는 선은 거기서 한 번만
                }
                if (i > 0) { part.Source = ""; p.Pipes.Add(part); SetSrc(part, q.Source); }
            }
        }
        foreach (var l in goneDone)
        {
            p.Edits.Pipes.Remove(l.Id);
            string inner = p.Names.InnerOf(l.Id, false);
            if (inner != l.Id) p.Names.Forget(inner);
        }
        cGone = goneDone.Count;

        // ⓔ 지운 선 — 도면: 그 선의 관이 다 지워졌으면 선을 지움 · 일부면 그 구간의 양 끝에서 잘라 그 조각만 버림
        //   남은 첫 조각 = 원래 선(제자리에서 다시 씀 — 손잡이 · 확장 자료 · OD 그대로 · 길이 칸은 비율로) · 나머지 = 새 선(같은 레이어 · 속성 · 확장 자료 · OD 옮김)
        foreach (var g in goneDone.Where(l => l.Handle.Length > 0 && l.Kind == "Pipe").GroupBy(l => l.Handle))
        {
            string h = g.Key;
            if (Ent(h) is not Curve cv) continue;
            var all = byHandle.TryGetValue(h, out var al) ? al : g.ToList();
            if (all.Where(l => l.Kind == "Pipe").All(l => goneIds.Contains(l.Id))) { cv.UpgradeOpen(); cv.Erase(); continue; }
            var prms = new List<double>();
            bool atStart = false;
            foreach (var l in g)
                foreach (var q in new[] { Pt(l.Pts[0]), Pt(l.Pts[^1]) })
                {
                    var on = cv.GetClosestPointTo(new Point3d(q.X, q.Y, cv.StartPoint.Z), Vector3d.ZAxis, false);
                    double prm = cv.GetParameterAtPoint(on);
                    if (prm > cv.StartParam + 1e-9 && prm < cv.EndParam - 1e-9) { if (!prms.Any(x => Math.Abs(x - prm) < 1e-9)) prms.Add(prm); }
                    else atStart = true;
                }
            prms.Sort();
            // 닫힌 선은 지운 구간이 시점에 닿을 때만 시작 매개변수도 넣어 자른다(하나로만 자르면 고리 전체가 한 조각으로 돌아옴 · 0.69 와 같음)
            if (cv.Closed && atStart && prms.Count > 0) prms.Insert(0, cv.StartParam);
            if (prms.Count == 0) { fails.Add($"선 {h} — 지운 관의 구간을 선에서 못 찾음(안 지움)"); continue; }
            var kept = new List<Curve>();
            using (var col = cv.GetSplitCurves(new DoubleCollection(prms.ToArray())))
                foreach (DBObject o in col)
                {
                    if (o is not Curve part) { o.Dispose(); continue; }
                    double pl0 = part.GetDistanceAtParameter(part.EndParam);
                    var mp = part.GetPointAtDist(pl0 / 2);
                    var near = all.OrderBy(l => PathDist(l.Pts, new P2(mp.X, mp.Y))).First();      // 이 조각 = 가장 가까운 관
                    if (goneIds.Contains(near.Id) || pl0 <= 1e-9) { part.Dispose(); continue; }
                    kept.Add(part);
                }
            if (kept.Count == 0) { cv.UpgradeOpen(); cv.Erase(); continue; }
            double total = cv.GetDistanceAtParameter(cv.EndParam);
            var attr = PipeAttr.Read(cv);
            bool inPlace = cv is Line && kept[0] is Line || cv is AcPolyline && kept[0] is AcPolyline;
            var ents = new List<Entity>();
            var names = new List<string>();
            var lens = new List<double>();
            for (int i = 0; i < kept.Count; i++)
            {
                var part = kept[i];
                lens.Add(part.GetDistanceAtParameter(part.EndParam));
                if (i == 0 && inPlace)
                {
                    cv.UpgradeOpen();
                    Rewrite(cv, part);
                    part.Dispose();
                    ents.Add(cv); names.Add(h);
                    continue;
                }
                part.SetPropertiesFrom(cv);
                ms.AppendEntity(part); tr.AddNewlyCreatedDBObject(part, true);
                try { using var xd = cv.XData; if (xd != null) part.XData = xd; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                ents.Add(part); names.Add(part.Handle.ToString());
            }
            if (!inPlace) { cv.UpgradeOpen(); cv.Erase(); }
            if (attr != null && attr.Len > 0 && total > 0)
                for (int i = 0; i < ents.Count; i++) PipeAttr.Write(db, tr, ents[i], attr.Dn, attr.Mat, attr.Len * lens[i] / total);
            partsOf[h] = names;
            foreach (string x in names) touched.Add(x);
            if (snaps.TryGetValue(h, out var sn) && sn.Count > 0 && total > 0)
                for (int i = 0; i < names.Count; i++)
                {
                    var (share, _) = MapOd.SplitLens(sn, lens[i] / total, out int ub);
                    lenBad += ub;
                    od.Add((names[i], share, names[i] != h));
                }
            // 남은 관 자료 토막 → 그 토막이 놓인 조각(선)으로
            var entPts = ents.Select(e => HydroOps.EntityPts(tr, e)).ToList();
            foreach (var q in PiecesOf(h).ToList())
            {
                if (dropped.Contains(q) || q.Pts.Count < 2) continue;
                var mid = NetRepair.PointAt(q, 0.5);
                int bi = 0; double bd = double.MaxValue;
                for (int i = 0; i < entPts.Count; i++) { double d = entPts[i].Count >= 2 ? ShapeEdit.Locate(entPts[i], mid).Off : double.MaxValue; if (d < bd) { bd = d; bi = i; } }
                SetSrc(q, "DWG:" + names[bi]);
            }
        }
        if (dropped.Count > 0) { p.Pipes.RemoveAll(dropped.Contains); foreach (var l in bySrc.Values) l.RemoveAll(dropped.Contains); }
        // ★[검토 1206 보통 3] 분기 자리가 안 잘린 선(SHP · 자료만 · 잠김 · 선 끝 가까이)에서 가지 관을 지우면 남은 분기 절점이 관 자료에서 «관 가운데»가 되어
        //   다시 보내면 그 절점과 뒤 토막이 사라졌다(EPANET 엔 남음) → 지운 선의 끝 절점 가운데 받은 관망에서 아직 관이 붙은 것이 어느 관 자료 토막의 끝도 아니면
        //   그 자리에서 관 자료 토막을 나눈다(도면 선은 그대로 — 한 선에 토막 여럿 · 원본 속성 · 길이 칸은 SplitOnPipe 대로) · 이름은 아래 이름 맞추기(Reconcile)
        int cSplit = 0;
        if (goneDone.Count > 0)
        {
            var touchOf = new Dictionary<string, List<string>>();
            foreach (var (id, e) in b.Ends)
                foreach (string n in new[] { e.N1, e.N2 }) { if (!touchOf.TryGetValue(n, out var tl)) touchOf[n] = tl = new(); tl.Add(id); }
            var spots = new HashSet<string>();
            foreach (var l in goneDone) if (cad.Ends.TryGetValue(l.Id, out var ge)) { spots.Add(ge.N1); spots.Add(ge.N2); }
            foreach (string nid in spots)
            {
                if (!touchOf.TryGetValue(nid, out var lids) || !b.Coords.TryGetValue(nid, out var q) || p.Sources.Any(s0 => Dist(s0.At, q) <= tol2)) continue;
                var pool = new List<RawPipe>();
                foreach (string lid in lids)
                    if (_links.TryGetValue(lid, out var lm)) pool.AddRange(lm.Handle.Length > 0 ? PiecesOf(lm.Handle) : p.RawOf(lid) is RawPipe r1 ? new List<RawPipe> { r1 } : new List<RawPipe>());
                pool = pool.Where(x => x.Pts.Count >= 2 && x.Kind.Length == 0).Distinct().ToList();
                if (pool.Count == 0 || pool.Any(x => Dist(x.Pts[0], q) <= tol2 || Dist(x.Pts[^1], q) <= tol2)) continue;
                foreach (var host in pool)
                {
                    var lc = ShapeEdit.Locate(host.Pts, q);
                    if (lc.Off > tol2 || lc.Sta <= tol2 || lc.Sta >= ShapeEdit.PathLen(host.Pts) - tol2) continue;
                    var stored = p.ToRaw();
                    int idx = stored.Pipes.IndexOf(host);
                    if (idx < 0) break;
                    // ★[검토 1206 M4] 넣은 값(Edits)은 건드리지 않는다 — SplitOnPipe 는 넣은 길이를 통째 길이로 보고 비율로 나눈 뒤 지우고(뒤 토막엔 새 값)
                    //   토막 길이가 EPANET 것과 달라졌다 → 나누기 전 그 관의 넣은 값(길이 · 자리 지문)과 넣은 값 목록을 떠 두었다 되돌리고(EPANET 을 만든 넣은 값 그대로)
                    //   두 토막의 저장 길이는 받은 관망의 그 토막 길이로(양 끝 자리로 짝 — 못 찾으면 SplitOnPipe 대로)
                    var editKeys = new HashSet<string>(p.Edits.Pipes.Keys);
                    var oe = p.Edits.Pipes.TryGetValue(p.Names.Of("P" + host.Uid), out var oe0) ? oe0 : null;
                    double? oeLen = oe?.Length; string oeAt = oe?.At ?? "";
                    string why = HydroOps.SplitOnPipe(p, stored, idx, q, "", LinkNames(p), out var far, out _, out _, out int ub);
                    if (oe != null) { oe.Length = oeLen; oe.At = oeAt; }
                    foreach (string k in p.Edits.Pipes.Keys.Where(k => !editKeys.Contains(k)).ToList()) p.Edits.Pipes.Remove(k);
                    if (why.Length > 0 || far == null) { fails.Add($"분기 절점 {nid} — 관 자료를 그 자리에서 못 나눔({why})"); break; }
                    foreach (var piece in new[] { stored.Pipes[idx], far })
                        if (EpaLenOf(b, piece, tol2) is double pl) piece.Len = Math.Abs(pl - piece.Length) <= 1e-6 ? null : pl;
                    p.TakePipes(stored);
                    if (bySrc.TryGetValue(far.Source, out var bl)) bl.Add(far); else bySrc[far.Source] = new List<RawPipe> { far };
                    lenBad += ub;
                    cSplit++;
                    break;
                }
            }
        }

        // ⓐ 옮긴 절점 — 도면: 그 절점에 닿은 선의 꼭짓점(선 가운데 분기 자리면 꼭짓점을 넣어) ·
        //   관 자료: 도면 선이 아닌 관(가운데 꼭짓점 · 분기 자리) → 끝 · 공급 점 · 떨어진 절점 · 이름표 · 절점 값의 자리 지문(MoveAttached — 옛 자리로 짝) · 관 값의 자리 지문
        if (moves.Count > 0)
        {
            var cand = new HashSet<string>();
            foreach (var l in cur.Links)
                if (l.Handle.Length > 0 && cad.Ends.TryGetValue(l.Id, out var ce) && (movedIds.Contains(ce.N1) || movedIds.Contains(ce.N2))) cand.Add(l.Handle);
            foreach (string h in cand)
                foreach (var cv0 in EntsFor(h))
                {
                    Curve cv = cv0;
                    if (MoveOn(ref cv, moves, MoveOf, tol, ToPoly)) touched.Add(cv.Handle.ToString());
                }
            var tees = new HashSet<RawPipe>(ReferenceEqualityComparer.Instance);
            foreach (var l in cur.Links)
                if (l.Handle.Length == 0 && l.Src != HydroProject.RouteSource && cad.Ends.TryGetValue(l.Id, out var ce) && (movedIds.Contains(ce.N1) || movedIds.Contains(ce.N2)) && p.RawOf(l.Id) is RawPipe rq) tees.Add(rq);
            var oldLen = new List<(RawPipe Q, double L)>();
            foreach (var q in p.Pipes)
            {
                if (q.Source.StartsWith("DWG:", StringComparison.Ordinal) || q.Source == HydroProject.RouteSource || q.Pts.Count < 2) continue;
                double o = q.Length;
                var hit = new HashSet<int>();
                for (int k = 1; k + 1 < q.Pts.Count; k++) { int i = MoveOf(q.Pts[k]); if (i >= 0) { q.Pts[k] = moves[i].To; hit.Add(i); } }
                if (tees.Contains(q))      // 선 가운데의 분기 자리(꼭짓점이 아님 — 관망을 만들 때 나눈 곳)
                    for (int i = 0; i < moves.Count; i++)
                        if (!hit.Contains(i) && Dist(moves[i].From, q.Pts[0]) > tol2 && Dist(moves[i].From, q.Pts[^1]) > tol2) ShapeEdit.MovePoint(q.Pts, moves[i].From, moves[i].To, tol2);
                if (q.Len != null) oldLen.Add((q, o));
            }
            HydroOps.MoveAttached(p, moves);
            foreach (var (q, o) in oldLen) if (o > 1e-9 && q.Len is double lv) q.Len = lv * q.Length / o;
            foreach (var m in moved) if (srcOf.TryGetValue(m.Id, out var rs)) rs.At = m.To;      // 배수지 · 탱크(공급 점이 절점에서 조금 떨어져 있어도)
            foreach (var e in p.Edits.Pipes.Values)      // 관 값의 자리 지문(양 끝 = 절점 자리)도 새 자리로
            {
                if (e.At.Length == 0) continue;
                var at = HydroEdits.ParseAt(e.At);
                bool ch = false;
                for (int k = 0; k < at.Count; k++) { int i = MoveOf(new P2(at[k].X, at[k].Y)); if (i >= 0) { at[k] = (moves[i].To.X, moves[i].To.Y); ch = true; } }
                if (ch) e.At = HydroEdits.AtText(at.ToArray());
            }
            cMoved = moves.Count;
        }

        // ⓗ 끝 절점을 바꾼 관 — 그 선의 그 끝(옛 절점 자리)을 새 절점 자리로(그 선만 · 다른 선은 옛 절점에 그대로)
        foreach (var (l, o, nw) in rewired)
        {
            if (!b.Coords.TryGetValue(nw, out var to)) continue;
            var from = Mv(OldAt(o));
            if (l.Src == HydroProject.RouteSource) { fails.Add($"관 {l.Id} = 신설 노선의 관 — 끝 절점은 노선에서"); continue; }
            bool ok = false;
            string why = "";
            if (l.Handle.Length == 0)
            {
                if (p.RawOf(l.Id) is RawPipe q && q.Pts.Count >= 2)
                {
                    if (Dist(q.Pts[0], from) <= tol2) { q.Pts[0] = to; ok = true; }
                    else if (Dist(q.Pts[^1], from) <= tol2) { q.Pts[^1] = to; ok = true; }
                }
            }
            else
                foreach (var cv in EntsFor(l.Handle))
                {
                    if (cv.Closed) continue;
                    bool atS = Dist(new P2(cv.StartPoint.X, cv.StartPoint.Y), from) <= tol, atE = !atS && Dist(new P2(cv.EndPoint.X, cv.EndPoint.Y), from) <= tol;
                    if (!atS && !atE) continue;
                    why = Fixable(cv, true);
                    if (why.Length > 0) break;
                    if (cv is Line ln) { ln.UpgradeOpen(); if (atS) ln.StartPoint = new Point3d(to.X, to.Y, ln.StartPoint.Z); else ln.EndPoint = new Point3d(to.X, to.Y, ln.EndPoint.Z); }
                    else if (cv is AcPolyline pl && CivilUtil.ToOcs(pl, to) is Point2d tv) { pl.UpgradeOpen(); pl.SetPointAt(atS ? 0 : pl.NumberOfVertices - 1, tv); }
                    else continue;
                    string ch = cv.Handle.ToString();
                    touched.Add(ch);
                    if (!rewireOf.TryGetValue(ch, out var rl)) rewireOf[ch] = rl = new();
                    rl.Add((from, to));
                    ok = true;
                    break;
                }
            if (ok) cRewired++; else fails.Add($"관 {l.Id} 끝 절점 바꿈 — " + (why.Length > 0 ? why : "선 끝이 아닌 자리") + "라 못 넣음(캐드에서)");
            if (ok && p.Edits.Pipes.TryGetValue(l.Id, out var pe) && b.Ends.TryGetValue(l.Id, out var be) && b.Coords.TryGetValue(be.N1, out var ea) && b.Coords.TryGetValue(be.N2, out var eb))
                pe.At = HydroEdits.AtText((ea.X, ea.Y), (eb.X, eb.Y));
        }

        // ⓑ 꺾인 점 — 그 관의 구간(양 끝 절점 사이)만 갈음(한 선에 관이 여럿이어도 · 닫힌 선은 그 관이 지나던 쪽) · 선(LINE)은 폴리선으로 바꿔
        foreach (var (l, inner) in bent)
        {
            if (!b.Ends.TryGetValue(l.Id, out var be) || !b.Coords.TryGetValue(be.N1, out var a) || !b.Coords.TryGetValue(be.N2, out var c)) continue;
            if (l.Src == HydroProject.RouteSource) { fails.Add($"관 {l.Id} = 신설 노선의 관 — 꺾인 점은 노선에서"); continue; }
            var ins = flipped.Contains(l.Id) ? Enumerable.Reverse(inner).ToList() : inner;      // b 의 차례(N1 → N2)
            var mid = MidOf(l.Pts);
            bool ok = false;
            string why = "";
            if (l.Handle.Length == 0)
            {
                if (p.RawOf(l.Id) is RawPipe q && q.Pts.Count >= 2)
                {
                    var whole = new List<P2> { a };
                    whole.AddRange(ins);
                    whole.Add(c);
                    if (Dist(q.Pts[0], c) + Dist(q.Pts[^1], a) < Dist(q.Pts[0], a) + Dist(q.Pts[^1], c)) whole.Reverse();
                    if (Dist(q.Pts[0], whole[0]) <= tol2 && Dist(q.Pts[^1], whole[^1]) <= tol2) { q.Pts = whole; ok = true; }
                    else if (ShapeEdit.ReplaceRange(q.Pts, a, c, ins, tol2, mid) is List<P2> rr) { q.Pts = rr; ok = true; }
                }
            }
            else
                foreach (var cv0 in EntsFor(l.Handle))
                {
                    if (!OnCurve(cv0, a, tol) || !OnCurve(cv0, c, tol)) continue;
                    why = Fixable(cv0, true);
                    if (why.Length > 0) break;
                    Curve cv = cv0;
                    if (cv is Line ln0)
                    {
                        if (ins.Count == 0) { ok = true; break; }      // 곧은 선 — 그대로
                        cv = ToPoly(ln0);
                    }
                    if (cv is AcPolyline pl)
                    {
                        if (!pl.IsWriteEnabled) pl.UpgradeOpen();
                        if (SetRange(pl, a, c, ins, mid, tol)) { touched.Add(pl.Handle.ToString()); ok = true; }
                    }
                    break;
                }
            if (ok) cBent++; else fails.Add($"관 {l.Id} 꺾인 점 — " + (why.Length > 0 ? why : "선에서 그 관의 구간을 못 찾음") + "(캐드에서)");
        }

        // 고친 선의 관 자료 토막 = 새 모양에서 다시 읽음(토막 끝 = 옮긴 · 바꾼 절점 자리) · 모양 지문도(다음 도면 다시 읽기가 «바뀜»으로 보지 않게 — 토막 · 이름 그대로)
        foreach (string h in touched.ToList())
        {
            if (Ent(h) is not Curve cv) continue;
            var pieces = PiecesOf(h).Where(q => q.Pts.Count >= 2).ToList();
            if (pieces.Count == 0) continue;
            var rl = rewireOf.TryGetValue(h, out var r1) ? r1 : null;
            P2 End(P2 e)
            {
                var m = Mv(e);
                if (rl != null) foreach (var (f, t) in rl) if (Dist(m, f) <= tol) return t;
                return m;
            }
            rpBad += Repiece(tr, cv, pieces, End, tol2);
        }

        // ⓒ 더한 관 — 관망의 관 레이어(관이 가장 많은 레이어)에 폴리선(시작 절점 + 꺾인 점 + 끝 절점) · 관경 · 조도 = EPANET 의 값 · 부손실 · 상태 · 넣은 길이(모양 길이와 다를 때)
        string? layer = null;
        foreach (string id in newLinks.Where(b.Pipes.ContainsKey))
        {
            var bp = b.Pipes[id];
            if (!b.Coords.TryGetValue(bp.N1, out var a) || !b.Coords.TryGetValue(bp.N2, out var c)) { fails.Add($"새 관 {id} — 절점 자리 없음(안 그림)"); continue; }
            var pts = new List<P2> { a };
            if (b.Verts.TryGetValue(id, out var vv)) pts.AddRange(vv);
            pts.Add(c);
            layer ??= NetLayer(db, tr, p);
            var npl = new AcPolyline { Layer = layer };
            for (int k = 0; k < pts.Count; k++) npl.AddVertexAt(k, new Point2d(pts[k].X, pts[k].Y), 0, 0, 0);
            ms.AppendEntity(npl); tr.AddNewlyCreatedDBObject(npl, true);
            string src = "DWG:" + npl.Handle;
            var rp = new RawPipe
            {
                Pts = pts, DiaMm = bp.Dia > 0 ? bp.Dia : p.Defaults.PipeDia, Rough = bp.Rough > 0 ? bp.Rough : p.Defaults.PipeRough, Existing = true, Source = src, Label = layer,
                Props = new Dictionary<string, string> { [HydroOps.SigKey] = HydroOps.EntitySig(tr, npl) },
            };
            p.Pipes.Add(rp);
            var pe = new HydroEdits.PipeEdit { At = HydroEdits.AtText((a.X, a.Y), (c.X, c.Y)), Src = src };
            bool any = false;
            double geo = rp.Length;
            if (bp.Length > 0 && Math.Abs(bp.Length - geo) > Math.Max(0.01, geo * 1e-3)) { pe.Length = bp.Length; any = true; }
            if (Math.Abs(bp.Loss) > 1e-12) { pe.Loss = bp.Loss; any = true; }
            if (bp.Status.Length > 0 && !bp.Status.Equals("Open", StringComparison.OrdinalIgnoreCase)) { pe.Status = bp.Status; any = true; }
            if (any) p.Edits.Pipes[id] = pe; else p.Edits.Pipes.Remove(id);
            cNewPipe++;
        }

        // ⓓ 더한 펌프 · 밸브(관 위 넣기가 아닌 절점 → 절점) — 관 자료 · 값 = EPANET 의 것
        //   ★[JACK 1206 «캐드에도 해당 객체가 보이게 블록으로»] 기호 블록은 같은 명령의 다시 보내기(Prepare → PumpBlocks.Sync)가 그린다(고유 번호가 거기서 붙음 · U 한 번에 함께)
        foreach (string id in newLinks.Where(i => !b.Pipes.ContainsKey(i)))
        {
            if (!b.Ends.TryGetValue(id, out var en) || !b.Coords.TryGetValue(en.N1, out var a) || !b.Coords.TryGetValue(en.N2, out var c)) { fails.Add($"새 펌프 · 밸브 {id} — 절점 자리 없음(안 넣음)"); continue; }
            var sp = b.Specials.TryGetValue(id, out var s0) ? s0 : null;
            string kind = b.Pumps.Contains(id) ? "Pump" : "Valve";
            var pts = new List<P2> { a };
            if (b.Verts.TryGetValue(id, out var vv)) pts.AddRange(vv);
            pts.Add(c);
            p.Pipes.Add(new RawPipe
            {
                Kind = kind, Pts = pts, DiaMm = sp != null && sp.Dia > 0 ? sp.Dia : p.Defaults.PipeDia, Rough = p.Defaults.PipeRough, Source = "EPA", Layer = "EPANET",
                Props = sp != null ? new Dictionary<string, string>(sp.Props) : new Dictionary<string, string>(),
            });
            if (sp != null && kind == "Valve" && Math.Abs(sp.Loss) > 1e-12) p.Edits.Pipes[id] = new HydroEdits.PipeEdit { Loss = sp.Loss, At = HydroEdits.AtText((a.X, a.Y), (c.X, c.Y)), Src = "EPA" };
            cNewSpecial++;
        }
        // ⓕ 더한 절점 · 배수지 · 탱크 — 관 자료(캐드 객체 없음). 절점 값: 표고(0 = EPANET 처음 값이면 지반고를 씀) · 수요(L/s 로) · 배수지 수두 · 탱크 값
        double perLps = HydroOptions.PerLps(b.Units);
        foreach (string id in newNodes)
        {
            if (!b.Coords.TryGetValue(id, out var q)) { fails.Add($"새 절점 {id} — 자리 없음(안 넣음)"); continue; }
            if (b.Junctions.TryGetValue(id, out var j))
            {
                var ne = new HydroEdits.NodeEdit { At = HydroEdits.AtText((q.X, q.Y)) };
                if (Math.Abs(j.Elev) > 1e-9) ne.Elev = j.Elev;
                if (Math.Abs(j.Demand) > 1e-12 && perLps > 0) ne.Demand = j.Demand / perLps;
                if (ne.Elev != null || ne.Demand != null) p.Edits.Nodes[id] = ne; else p.Edits.Nodes.Remove(id);
            }
            else if (b.Reservoirs.TryGetValue(id, out double head)) p.Sources.Add(new RawSource { At = q, Head = head, Label = id });
            else if (b.Tanks.Contains(id))
            {
                var ts = new RawSource { At = q, Tank = true, Label = id, Props = b.TankProps.TryGetValue(id, out var tp) ? new Dictionary<string, string>(tp) : new Dictionary<string, string>() };
                ts.Props.TryAdd("MixModel", "Mixed");
                ts.Head = ts.Level;
                p.Sources.Add(ts);
            }
            cNewNode++;
        }
        // ⓔ 지운 절점 — 공급 점 · 떨어진 절점 · 넣은 값 · 이름 짝(그 절점에 붙은 관은 위에서 지움)
        foreach (var nd in goneNodes)
        {
            var at = new P2(nd.X, nd.Y);
            if (srcOf.TryGetValue(nd.Id, out var rs)) p.Sources.Remove(rs);
            p.Loose.RemoveAll(q => Dist(q, at) <= tol);
            p.Edits.Nodes.Remove(nd.Id);
            string inner = p.Names.InnerOf(nd.Id, true);
            if (inner != nd.Id) p.Names.Forget(inner);
        }
        // 관이 안 붙은 절점(빈 자리에 놓은 것 · 관을 지워 홀로 남은 것) = 떨어진 절점 — 다시 보내도 안 사라지게(관을 이으면 그 관 선의 끝)
        var linked = new HashSet<string>(b.Ends.Values.SelectMany(e => new[] { e.N1, e.N2 }));
        foreach (string id in b.NodeIds)
            if (!linked.Contains(id) && b.Coords.TryGetValue(id, out var q) && !p.Loose.Any(l => Dist(l, q) <= tol)) p.Loose.Add(q);

        var sum = new List<string>();
        if (cMoved > 0) sum.Add($"옮긴 절점 {cMoved}");
        if (cBent > 0) sum.Add($"꺾인 점 {cBent}");
        if (cRewired > 0) sum.Add($"끝 절점 바꾼 관 {cRewired}");
        if (cNewPipe > 0) sum.Add($"더한 관 {cNewPipe}");
        if (cNewSpecial > 0) sum.Add($"더한 펌프 · 밸브 {cNewSpecial}");
        if (cNewNode > 0) sum.Add($"더한 절점 {cNewNode}");
        if (cGone > 0) sum.Add($"지운 관 · 펌프 · 밸브 {cGone}");
        if (goneNodes.Count > 0) sum.Add($"지운 절점 {goneNodes.Count}");
        if (cSplit > 0) sum.Add($"분기 자리 남김 {cSplit}");      // ★[중간 점검 1209] 전: notes.Add 뒤에 sum 에 붙어 사용자에게 안 보였다 → 알림을 만들기 전으로
        if (sum.Count > 0) notes.Add("모양 — " + string.Join(" · ", sum));
        if (lenBad > 0) notes.Add($"⚠ 길이 칸이 숫자가 아니라 못 나눈 것 {lenBad}개(남은 조각 모두 원래 값 — 고칠 것)");
        // ★[검토 1206 보통 5] 선 위에서 관 토막의 자리를 못 찾은 것 — 관 자료는 그 선 모양을 따라 맞추되 끝은 절점 자리(선 끝과 다를 수 있음)
        if (rpBad > 0) { notes.Add($"⚠ 선 {rpBad}곳은 관 토막 자리를 선에서 못 찾아 관 자료를 선 모양에 가깝게만 맞춤(도면 선과 다를 수 있음 — 확인)"); PipeLog.Line($"[EPANET 도킹] Repiece — 선 위에서 토막 자리를 못 찾음 {rpBad}곳"); }
        if (fails.Count > 0)
        {
            notes.Add($"⚠ 캐드에 못 넣은 것 {fails.Count}개(다시 보내면 EPANET 도 캐드대로 — 실사용 기록)");
            PipeLog.Line("[EPANET 도킹] 받은 모양 가운데 캐드에 못 넣은 것 — " + string.Join(" · ", fails.Take(20)) + (fails.Count > 20 ? $" … 모두 {fails.Count}" : ""));
        }
        finish(found);      // 값 받기 · 이름 맞추기 · 관 자료 저장 — 실패하면 예외(트랜잭션을 버려 도면 고침도 함께 없음)
        tr.Commit();
        return found;
    }

    /// <summary>꺾은선에서 지운 구간(시작에서 거리 A ~ B)을 빼고 남은 조각들(tol 보다 짧은 것은 버림 · 닫힌 꺾은선은 시점을 지나는 남은 조각을 하나로).</summary>
    private static List<List<P2>> Remains(List<P2> pts, List<(double A, double B)> gone, double tol)
    {
        double len = ShapeEdit.PathLen(pts);
        var keep = new List<(double A, double B)>();
        double at = 0;
        foreach (var (a, b) in gone.Select(x => (Math.Max(0, Math.Min(x.A, x.B)), Math.Min(len, Math.Max(x.A, x.B)))).OrderBy(x => x.Item1))
        {
            if (a - at > tol) keep.Add((at, a));
            at = Math.Max(at, b);
        }
        if (len - at > tol) keep.Add((at, len));
        var res = keep.Select(k => ShapeEdit.Sub(pts, k.A, k.B)).ToList();
        bool ring = pts.Count > 3 && Dist(pts[0], pts[^1]) <= 1e-9;
        if (ring && keep.Count >= 2 && keep[0].A <= 1e-9 && keep[^1].B >= len - 1e-9)
        {
            res[0] = res[^1].Concat(res[0].Skip(1)).ToList();
            res.RemoveAt(res.Count - 1);
        }
        return res;
    }

    /// <summary>점이 선 위(평면 거리 tol 안 · 호는 참 호로)인가.</summary>
    private static bool OnCurve(Curve c, P2 q, double tol)
    {
        try
        {
            var on = c.GetClosestPointTo(new Point3d(q.X, q.Y, c.StartPoint.Z), Vector3d.ZAxis, false);
            return Dist(new P2(on.X, on.Y), q) <= tol;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 선 위 점 찾기 못 함(그 선은 안 고침) — " + ex.Message); return false; }      // ★[검토 1206 L6]
    }

    /// <summary>폴리선의 꼭짓점 · 볼록 · 굵기를 차례대로 갈아 쓴다(손잡이 · 확장 자료 · 관 속성 그대로 — CutCurve 와 같은 방식). 쓰기로 연 폴리선.</summary>
    private static void WriteVerts(AcPolyline pl, List<(Point2d P, double B, double W0, double W1)> vs)
    {
        int m = vs.Count;
        while (pl.NumberOfVertices > m) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
        for (int i = 0; i < m; i++)
        {
            var (v, bu, sw, ew) = vs[i];
            if (i < pl.NumberOfVertices) { pl.SetPointAt(i, v); pl.SetBulgeAt(i, bu); pl.SetStartWidthAt(i, sw); pl.SetEndWidthAt(i, ew); }
            else pl.AddVertexAt(i, v, bu, sw, ew);
        }
    }

    private static List<(Point2d P, double B, double W0, double W1)> VertsOf(AcPolyline pl)
    {
        var res = new List<(Point2d, double, double, double)>(pl.NumberOfVertices);
        for (int i = 0; i < pl.NumberOfVertices; i++) res.Add((pl.GetPoint2dAt(i), pl.GetBulgeAt(i), pl.GetStartWidthAt(i), pl.GetEndWidthAt(i)));
        return res;
    }

    /// <summary>잘라 남은 첫 조각을 원래 선에 제자리로(같은 종류 — 선 = 양 끝 · 폴리선 = 꼭짓점 · 닫힌 선은 엶). 쓰기로 연 선.</summary>
    private static void Rewrite(Curve cv, Curve part)
    {
        if (cv is Line ln && part is Line lp) { ln.StartPoint = lp.StartPoint; ln.EndPoint = lp.EndPoint; return; }
        if (cv is AcPolyline pl && part is AcPolyline pp)
        {
            pl.Closed = false;
            WriteVerts(pl, VertsOf(pp));
            pl.Closed = pp.Closed;
        }
    }

    /// <summary>
    /// ⓐ 옮긴 절점을 선에(열린 트랜잭션): ① 선 가운데(꼭짓점 아님)의 옮긴 자리마다 꼭짓점을 넣고(호면 볼록을 그 자리의 몫으로 둘로 · 굵기는 사이 값) ·
    /// ② 옮긴 자리의 꼭짓점을 모두 한 번에 새 자리로(옛 자리로 짝 — 둘이 자리를 바꿔도 한 번씩만) — 앞 · 뒤 토막 길이에 견줘 멀리(10 % 넘게) 옮기면 그 토막의 호를 폄(0.69 규칙).
    /// 선(LINE)은 양 끝만 · 가운데에 옮긴 자리가 있으면 폴리선으로 바꿔(toPoly — cv 가 새 폴리선). 돌려줌 = 바뀜. 고칠 수 있는 선만 부른다(잠긴 레이어 · 세워진 선은 미리 거름).
    /// </summary>
    private static bool MoveOn(ref Curve cv, List<(P2 From, P2 To)> moves, Func<P2, int> moveOf, double tol, Func<Line, AcPolyline> toPoly)
    {
        // 이 선 곁의 옮긴 자리만(넓은 영역을 옮겨도 선마다 모두 훑지 않게)
        List<(P2 From, P2 To)> near;
        try
        {
            var ex = cv.GeometricExtents;
            near = moves.Where(m => m.From.X >= ex.MinPoint.X - tol && m.From.X <= ex.MaxPoint.X + tol && m.From.Y >= ex.MinPoint.Y - tol && m.From.Y <= ex.MaxPoint.Y + tol).ToList();
        }
        catch { near = moves; }
        if (near.Count == 0) return false;
        if (cv is Line ln)
        {
            P2 s = new(ln.StartPoint.X, ln.StartPoint.Y), e = new(ln.EndPoint.X, ln.EndPoint.Y);
            bool mid = near.Any(m => Dist(m.From, s) > tol && Dist(m.From, e) > tol && OnCurve(ln, m.From, tol));
            if (!mid)
            {
                int ms = moveOf(s), me = moveOf(e);
                if (ms < 0 && me < 0) return false;
                ln.UpgradeOpen();
                if (ms >= 0) ln.StartPoint = new Point3d(moves[ms].To.X, moves[ms].To.Y, ln.StartPoint.Z);
                if (me >= 0) ln.EndPoint = new Point3d(moves[me].To.X, moves[me].To.Y, ln.EndPoint.Z);
                return true;
            }
            cv = toPoly(ln);
        }
        if (cv is not AcPolyline pl) return false;
        if (!pl.IsWriteEnabled) pl.UpgradeOpen();
        bool changed = false;
        // ① 선 가운데의 옮긴 자리 = 꼭짓점 넣기(참 선 위에서 찾음 — 호 토막은 현에서 벌어짐)
        foreach (var (from, _) in near)
        {
            int nv = pl.NumberOfVertices;
            bool atVertex = false;
            for (int k = 0; k < nv && !atVertex; k++) { var w = pl.GetPoint3dAt(k); atVertex = Dist(new P2(w.X, w.Y), from) <= tol; }
            if (atVertex || !OnCurve(pl, from, tol)) continue;
            var on = pl.GetClosestPointTo(new Point3d(from.X, from.Y, pl.StartPoint.Z), Vector3d.ZAxis, false);
            double prm = pl.GetParameterAtPoint(on);
            int seg = (int)Math.Floor(prm);
            double t = prm - seg;
            if (seg < 0 || seg >= (pl.Closed ? nv : nv - 1) || t <= 1e-9 || t >= 1 - 1e-9) continue;
            if (CivilUtil.ToOcs(pl, new P2(on.X, on.Y)) is not Point2d ov) continue;
            double th = 4 * Math.Atan(pl.GetBulgeAt(seg));
            double w0 = pl.GetStartWidthAt(seg), w1 = pl.GetEndWidthAt(seg), wm = w0 + (w1 - w0) * t;
            pl.AddVertexAt(seg + 1, ov, Math.Tan(th * (1 - t) / 4), wm, w1);
            pl.SetBulgeAt(seg, Math.Tan(th * t / 4));
            pl.SetEndWidthAt(seg, wm);
            changed = true;
        }
        // ② 옮긴 자리의 꼭짓점 — 모두 옛 자리로 짝을 찾은 뒤 한 번에
        int n = pl.NumberOfVertices;
        var to = new P2?[n];
        var fr = new P2[n];
        bool any = false;
        for (int i = 0; i < n; i++)
        {
            var w = pl.GetPoint3dAt(i);
            int mi = moveOf(new P2(w.X, w.Y));
            if (mi < 0) continue;
            to[i] = moves[mi].To; fr[i] = moves[mi].From; any = true;
        }
        if (!any) return changed;
        for (int sg = 0; sg < (pl.Closed ? n : n - 1); sg++)
        {
            int e2 = (sg + 1) % n;
            if (to[sg] == null && to[e2] == null) continue;
            var a0 = pl.GetPoint3dAt(sg); var a1 = pl.GetPoint3dAt(e2);
            double sl = Dist(new P2(a0.X, a0.Y), new P2(a1.X, a1.Y));
            double mv = Math.Max(to[sg] is P2 ts ? Dist(fr[sg], ts) : 0, to[e2] is P2 te ? Dist(fr[e2], te) : 0);
            if (mv > 0.1 * sl && pl.GetBulgeAt(sg) != 0) pl.SetBulgeAt(sg, 0);
        }
        for (int i = 0; i < n; i++)
            if (to[i] is P2 t2 && CivilUtil.ToOcs(pl, t2) is Point2d tv) { pl.SetPointAt(i, tv); changed = true; }
        return changed;
    }

    /// <summary>
    /// ⓑ 폴리선에서 a ~ c 구간(그 관 — 둘 다 선 위 tol 안)을 a + 꺾인 점(ins — a → c 차례) + c 로 갈음한다. 쓰기로 연 폴리선.
    /// 닫힌 선은 옛 관의 가운데(mid)가 든 쪽을(시점을 지나도) · 열린 선은 mid 가 a ~ c 사이여야. 구간 밖 토막의 호(볼록)는 그 몫대로 남김.
    /// 돌려줌 = 바뀜(못 찾으면 false · 안 바꿈).
    /// </summary>
    private static bool SetRange(AcPolyline pl, P2 a, P2 c, IReadOnlyList<P2> ins, P2 mid, double tol)
    {
        int n = pl.NumberOfVertices;
        if (n < 2) return false;
        double? Prm(P2 q, bool any)
        {
            try
            {
                var on = pl.GetClosestPointTo(new Point3d(q.X, q.Y, pl.StartPoint.Z), Vector3d.ZAxis, false);
                if (!any && Dist(new P2(on.X, on.Y), q) > tol) return null;
                return pl.GetParameterAtPoint(on);
            }
            catch { return null; }
        }
        if (Prm(a, false) is not double pa || Prm(c, false) is not double pc || Math.Abs(pa - pc) < 1e-9) return false;
        double pm = Prm(mid, true) ?? (pa + pc) / 2;
        bool between = pm >= Math.Min(pa, pc) - 1e-9 && pm <= Math.Max(pa, pc) + 1e-9;
        if (!pl.Closed && !between) return false;
        var mids = ins.ToList();
        bool forward = (pa < pc) == between;      // a 에서 앞으로(매개변수가 느는 쪽) 가면 c(닫힌 선은 시점을 지나서라도)
        double ps = forward ? pa : pc, pe = forward ? pc : pa;
        P2 s = forward ? a : c, e = forward ? c : a;
        if (!forward) mids.Reverse();
        if (CivilUtil.ToOcs(pl, s) is not Point2d so || CivilUtil.ToOcs(pl, e) is not Point2d eo) return false;
        var mo = new List<Point2d>();
        foreach (var q in mids) { if (CivilUtil.ToOcs(pl, q) is not Point2d qo) return false; mo.Add(qo); }
        var V = VertsOf(pl);
        int segs = pl.Closed ? n : n - 1;
        // 토막 k 의 t0 ~ t1 몫의 볼록(호의 매개변수는 각에 비례)
        double Part(int k, double t0, double t1) => k >= 0 && k < n ? Math.Tan(Math.Atan(V[k].B) * (t1 - t0)) : 0;
        (int K, double T) At(double p0)
        {
            int k = (int)Math.Floor(p0 + 1e-9);
            double t = p0 - k;
            if (t < 1e-9) t = 0;
            if (k >= segs) { k = segs; t = 0; }
            return (k, t);
        }
        var (ks, ts) = At(ps);
        var (ke, te) = At(pe);
        var res = new List<(Point2d P, double B, double W0, double W1)>();
        if (!pl.Closed)
        {
            for (int i = 0; i <= ks && i < n; i++)
            {
                if (i == ks && ts == 0) break;      // s 가 꼭짓점 ks 위 — 그 꼭짓점은 s 가 갈음
                res.Add(i == ks ? (V[i].P, Part(ks, 0, ts), V[i].W0, V[i].W1) : V[i]);
            }
            res.Add((so, 0, 0, 0));
            foreach (var q in mo) res.Add((q, 0, 0, 0));
            res.Add((eo, ke < n - 1 ? Part(ke, te, 1) : 0, 0, 0));
            for (int i = ke + 1; i < n; i++) res.Add(V[i]);
        }
        else
        {
            // s → 꺾인 점 → e → (e 뒤 꼭짓점 … s 앞 꼭짓점) — 닫힌 차례(시점이 s 로 바뀜)
            double span = ((ps - pe) % n + n) % n;
            var kept = Enumerable.Range(0, n).Select(i => (I: i, D: ((i - pe) % n + n) % n)).Where(x => x.D > 1e-9 && x.D < span - 1e-9).OrderBy(x => x.D).Select(x => x.I).ToList();
            int kE = ke % n, kS = ks % n;
            double eb = kept.Count == 0 && kS == kE && ts > te ? Part(kE, te, ts) : Part(kE, te, 1);
            res.Add((so, 0, 0, 0));
            foreach (var q in mo) res.Add((q, 0, 0, 0));
            res.Add((eo, eb, 0, 0));
            foreach (int i in kept) res.Add(i == kS && ts > 0 ? (V[i].P, Part(i, 0, ts), V[i].W0, V[i].W1) : V[i]);
        }
        if (res.Count < 2) return false;
        WriteVerts(pl, res);
        return true;
    }

    /// <summary>
    /// 고친 선의 관 자료 토막을 새 모양에서 다시 읽는다(토막 · 이름 · 넣은 값 그대로): 토막 끝(end — 옮긴 · 바꾼 자리로)을 선 위에서 찾아 그 사이 꺾은선 ·
    /// 토막이 선 전체면 선 모양 그대로(호는 잘게) · 수리 길이(Len)는 비율로 · 모양 지문 · 레이어(다음 도면 다시 읽기가 «바뀜»으로 보지 않게).
    /// </summary>
    private static int Repiece(Transaction tr, Curve cv, List<RawPipe> pieces, Func<P2, P2> end, double tol)
    {
        var pts = HydroOps.EntityPts(tr, cv);
        if (pts.Count < 2) return 0;
        int bad = 0;
        string sig = HydroOps.EntitySig(tr, cv);
        double len = ShapeEdit.PathLen(pts);
        bool ring = pts.Count > 3 && Dist(pts[0], pts[^1]) <= 1e-9;
        foreach (var q in pieces)
        {
            P2 a = end(q.Pts[0]), c = end(q.Pts[^1]);
            List<P2> np;
            bool whole = ring ? pieces.Count == 1
                : Dist(a, pts[0]) <= tol && Dist(c, pts[^1]) <= tol || Dist(a, pts[^1]) <= tol && Dist(c, pts[0]) <= tol;
            if (whole)
            {
                np = pts.ToList();
                if (!ring && Dist(a, pts[^1]) < Dist(a, pts[0])) np.Reverse();
            }
            else
            {
                var la = ShapeEdit.Locate(pts, a);
                var lc = ShapeEdit.Locate(pts, c);
                if (la.Off > tol || lc.Off > tol) bad++;      // ★[검토 1206 보통 5] 선 위에서 못 찾음(드묾) — 전: 끝만 새 자리로(도면은 곧은데 자료는 꺾임) → 선 모양을 따라 · 끝은 절점 자리 · 알림
                if (Math.Abs(la.Sta - lc.Sta) <= 1e-9)
                {
                    np = q.Pts.ToList();
                    np[0] = a; np[^1] = c;
                }
                else
                {
                    double lo = Math.Min(la.Sta, lc.Sta), hi = Math.Max(la.Sta, lc.Sta);
                    bool rev = la.Sta > lc.Sta;
                    bool wrap = false;
                    if (ring)
                    {
                        double ms = ShapeEdit.Locate(pts, NetRepair.PointAt(q, 0.5)).Sta;
                        wrap = ms < lo - tol || ms > hi + tol;
                    }
                    if (!wrap) { np = ShapeEdit.Sub(pts, lo, hi); if (rev) np.Reverse(); }
                    else
                    {
                        np = ShapeEdit.Sub(pts, hi, len);      // hi → 시점 → lo
                        np.AddRange(ShapeEdit.Sub(pts, 0, lo).Skip(1));
                        if (!rev) np.Reverse();
                    }
                    np[0] = a; np[^1] = c;
                }
            }
            if (q.Len is double lv) { double o = q.Length; if (o > 1e-9) q.Len = lv * ShapeEdit.PathLen(np) / o; }
            q.Pts = np;
            q.Props = new Dictionary<string, string>(q.Props) { [HydroOps.SigKey] = sig };
            q.Props.Remove(HydroOps.ChordKey);
            if (q.Kind.Length == 0) q.Label = cv.Layer;
        }
        return bad;
    }

    /// <summary>EPANET 에서 더한 관을 그릴 레이어 — 관망의 도면 선이 가장 많은 레이어(없으면 연동 때 본 관망 레이어 · 그것도 없으면 «0»).</summary>
    private static string NetLayer(Database db, Transaction tr, HydroProject p)
    {
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var names = p.Pipes.Where(q => q.Kind.Length == 0 && q.Source.StartsWith("DWG:", StringComparison.Ordinal) && q.Label.Length > 0 && !q.Props.ContainsKey(TouchKey))      // ★[검토 1206 H1] 닿아서 받은 관의 레이어는 빼고 셈
            .GroupBy(q => q.Label, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).Concat(_netLayers);
        foreach (string name in names) if (lt.Has(name)) return name;
        return "0";
    }

    /// <summary>
    /// EPANET 에서 이름(ID)만 바꾼 절점 · 선(EpaDockInp.Renames — 새 이름 → 옛 이름) — 지우고 다시 그리지 않고 이름만:
    /// 넣은 값의 이름 · 제어 글([CONTROLS] · [RULES]) · 공급 점 이름표 · 이름 책(안쪽 이름 → 새 ID). 돌려줌 = 바꾼 수.
    /// </summary>
    private static int Rename(HydroProject p, Dictionary<string, string> nRen, Dictionary<string, string> lRen, Dictionary<string, RawSource> srcOf)
    {
        if (nRen.Count + lRen.Count == 0) return 0;
        var nOld = nRen.ToDictionary(kv => kv.Value, kv => kv.Key);      // 옛 → 새
        var lOld = lRen.ToDictionary(kv => kv.Value, kv => kv.Key);
        var nInner = nOld.Keys.ToDictionary(o => o, o => p.Names.InnerOf(o, true));      // 바꾸기 전에 모두 찾음(둘이 이름을 맞바꿔도)
        var lInner = lOld.Keys.ToDictionary(o => o, o => p.Names.InnerOf(o, false));
        foreach (var (o, inner) in nInner) p.Names.Set(inner, nOld[o]);
        foreach (var (o, inner) in lInner) p.Names.Set(inner, lOld[o]);
        static void Move<T>(Dictionary<string, T> d, Dictionary<string, string> oldNew)
        {
            var tmp = new List<(string, T)>();
            foreach (var (o, nw) in oldNew) if (d.Remove(o, out var v)) tmp.Add((nw, v));
            foreach (var (k, v) in tmp) d[k] = v;
        }
        Move(p.Edits.Nodes, nOld);
        Move(p.Edits.Pipes, lOld);
        p.Controls = EpaDockInp.RenameInText(p.Controls ?? "", nOld, lOld);
        p.Rules = EpaDockInp.RenameInText(p.Rules ?? "", nOld, lOld);
        foreach (var (o, nw) in nOld) if (srcOf.TryGetValue(o, out var rs) && rs.Label == o) rs.Label = nw;
        return nRen.Count + lRen.Count;
    }

    /// <summary>
    /// 받은 모양을 넣은 관 자료로 관망을 만들어(다시 보낼 때와 같은 규칙 — 끊긴 관 · 떨어진 절점까지) 자리로 받은 EPANET 관망과 짝을 지어 EPANET 의 이름을 이름 책에 —
    /// 곧 다시 보내도 EPANET 의 이름 그대로(잘라 남은 조각 · 더한 관 · 절점 · 이름 바꾼 것). 절점 = 같은 자리 · 선 = 짝 지은 양 끝 + 종류(같은 끝이 여럿이면 가운데가 가까운 것).
    /// 넣은 값의 원본(Src)도 지금 관의 원본으로(선 → 폴리선 · 잘라 생긴 새 선).
    /// </summary>
    private static void Reconcile(Database db, HydroProject p, EpaDockInp.Data back, double tol)
    {
        var o = p.Options;
        o.SplitStored = p.AutoJoin;
        var routes = p.IncludeRoutes ? HydroOps.RoutePipes(db) : new List<RawPipe>();
        var raw = NetRepair.Join(p.ToRaw(), routes, o);
        double near = Math.Max(o.Tol, 0.05);      // 빈 자리에 찍은 배수지(EpaMode.Rebuild 와 같게 — 가장 가까운 절점에 안 붙임)
        raw.Sources.RemoveAll(q => p.Loose.Any(l => RawPipe.DistPublic(l, q.At) <= near)
            && !raw.Pipes.Any(rp => rp.Pts.Count >= 2 && (RawPipe.DistPublic(rp.Pts[0], q.At) <= near || RawPipe.DistPublic(rp.Pts[^1], q.At) <= near)));
        var built = NetRepair.Build(raw, o, null, p.EffDepth, p.Book, keepCut: true);
        // 절점: 받은 관망의 자리 칸
        double cell = Math.Max(1.0, 8 * tol);
        var grid = new Dictionary<(long, long), List<(string Id, P2 At)>>();
        foreach (var (id, q) in back.Coords)
        {
            var k = ((long)Math.Floor(q.X / cell), (long)Math.Floor(q.Y / cell));
            if (!grid.TryGetValue(k, out var gl)) grid[k] = gl = new();
            gl.Add((id, q));
        }
        string? NodeAt(P2 q)
        {
            long cx = (long)Math.Floor(q.X / cell), cy = (long)Math.Floor(q.Y / cell);
            string? best = null; double bd = tol;
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (grid.TryGetValue((cx + dx, cy + dy), out var gl))
                        foreach (var (id, at) in gl) { double d = Dist(at, q); if (d <= bd) { bd = d; best = id; } }
            return best;
        }
        var nodeName = new Dictionary<string, string>();      // 안쪽 이름 → EPANET ID
        foreach (var n in built.Net.Nodes) if (NodeAt(new P2(n.X, n.Y)) is string bid) nodeName[n.Id] = bid;
        foreach (var q in p.Loose)
        {
            string inner = "N" + p.Book.At(q, o.Tol);
            if (!nodeName.ContainsKey(inner) && NodeAt(q) is string bid) nodeName[inner] = bid;
        }
        // 선: 양 끝(EPANET 이름) + 종류
        static (string, string) Key(string x, string y) => string.CompareOrdinal(x, y) <= 0 ? (x, y) : (y, x);
        var byEnds = new Dictionary<(string, string), List<string>>();
        foreach (var (id, e) in back.Ends) { var k = Key(e.N1, e.N2); if (!byEnds.TryGetValue(k, out var bl)) byEnds[k] = bl = new(); bl.Add(id); }
        string KindOf(string id) => back.Pipes.ContainsKey(id) ? "" : back.Pumps.Contains(id) ? "Pump" : "Valve";
        P2 BackMid(string id)
        {
            var e = back.Ends[id];
            var pts = new List<P2>();
            if (back.Coords.TryGetValue(e.N1, out var a)) pts.Add(a);
            if (back.Verts.TryGetValue(id, out var vv)) pts.AddRange(vv);
            if (back.Coords.TryGetValue(e.N2, out var c)) pts.Add(c);
            return pts.Count >= 2 ? NetRepair.PointAt(new RawPipe { Pts = pts }, 0.5) : pts.Count == 1 ? pts[0] : default;
        }
        var linkName = new Dictionary<string, string>();
        var linkSrc = new Dictionary<string, string>();
        var taken = new HashSet<string>();
        for (int k = 0; k < built.Net.Pipes.Count; k++)
        {
            var hp = built.Net.Pipes[k];
            if (!nodeName.TryGetValue(hp.From, out var bf) || !nodeName.TryGetValue(hp.To, out var bt) || !byEnds.TryGetValue(Key(bf, bt), out var cands)) continue;
            string kind = hp.Kind;
            var ok = cands.Where(c => !taken.Contains(c) && KindOf(c) == kind).ToList();
            if (ok.Count == 0) continue;
            string pick = ok[0];
            if (ok.Count > 1)
            {
                var rp = k < built.PipeOf.Count && built.PipeOf[k] >= 0 && built.PipeOf[k] < raw.Pipes.Count ? raw.Pipes[built.PipeOf[k]] : null;
                var mid = rp != null && rp.Pts.Count >= 2 ? NetRepair.PointAt(rp, 0.5) : default;
                pick = ok.OrderBy(c => Dist(BackMid(c), mid)).First();
            }
            taken.Add(pick);
            linkName[hp.Id] = pick;
            linkSrc[pick] = hp.Source;
        }
        void Name(Dictionary<string, string> want, bool node)
        {
            foreach (var (inner, bid) in want)
            {
                if (p.Names.Of(inner) == bid) continue;
                string holder = p.Names.InnerOf(bid, node);
                if (holder != bid && holder != inner) p.Names.Forget(holder);      // 그 이름을 쥔 다른 안쪽 이름(지웠거나 이름이 옮겨 간 것)
                p.Names.Set(inner, bid);
            }
        }
        Name(nodeName, true);
        Name(linkName, false);
        foreach (var (bid, src) in linkSrc) if (src.Length > 0 && p.Edits.Pipes.TryGetValue(bid, out var e) && e.Src.Length > 0) e.Src = src;
        PipeLog.Line($"[EPANET 도킹] 이름 맞춤 — 절점 {nodeName.Count}/{back.Coords.Count} · 선 {linkName.Count}/{back.Ends.Count}");
    }

    // ───────────────────────────────────────────────────────── ⑤ EPANET 에서 관 위에 펌프 · 밸브 · 절점 · 배수지 바꾸기(ADDON)
    // ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 해줘. 물론 끊어진 관은 자동으로 길이 조정되어야 해»]
    //   EPANET 은 부탁만 보낸다(«ADDON PUMP|VALVE|JUNC|RES|TANK x y 벌림 ID» — 숫자는 소수점 «.» · PUMP · VALVE · JUNC 의 ID = 관 · RES · TANK 의 ID = 절점) ·
    //   나누기는 캐드가(HydroOps.SplitOnPipe) → 다시 보내기(골격만).
    // ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지» · «밸브와 펌프 절점은 캐드상에 없는 객체이니 그냥 관만 나눠져야됨» ·
    //   «밸브랑 펌프가 나눠졌을 때 차지하는 픽셀을 동일하게»] 찍은 자리 P 에서 설계 평면선도 둘로 자른다(⑥ CutLines — 원래 선 = [시작 .. P] · 새 선 = [P .. 끝]) ·
    //   밸브 · 펌프는 캐드에 객체를 안 만든다(원래 선 끝 [P − 벌림 .. P] 의 관 자료 토막) · 벌림 = 늘 HydroOps.FixedGap(EPANET 이 보낸 벌림은 찍은 자리를 받는 거리에만).
    //   EPANET 에서 고친 것을 덜 받았으면(CHANGED → EXPORT 중 · 받을 파일이 남음) 받기가 먼저 — 아니면 다시 보내기가 EPANET 에서 고친 것을 덮는다.
    private static readonly Queue<string> _addOns = new();
    private static bool _addAsked;
    private static DateTime _addAt, _exportAt, _offSaidAt = DateTime.MinValue;

    /// <summary>EPANET 이 ADDON 을 보냈다(통로) — 연동 중이면 모아 두고 한가할 때 넣는다(DHEPADOCKADDON). 아니면 안내만(몇 초에 한 번).</summary>
    internal static void PutAddOn(string arg)
    {
        if (!Linked || Doc == null)
        {
            PipeLog.Line("[EPANET 도킹] ADDON 안 받음(연동 꺼짐) — " + arg);
            // ★[JACK 1205] 연동이 꺼져 있으면 상태 띠 · 명령 줄에 알림 — 같은 안내가 줄줄이 쌓이지 않게 몇 초에 한 번(화면 없는 시험은 안 함)
            if (PipeLog.Headless || (DateTime.UtcNow - _offSaidAt).TotalSeconds < 3) return;
            _offSaidAt = DateTime.UtcNow;
            const string say = "관 위 넣기(펌프 · 밸브 · 절점) · 배수지 바꾸기는 [EPANET 연동하기]를 켠 뒤에 됩니다";
            EpaDock.Status(say);
            try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + say + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return;
        }
        lock (_addOns) _addOns.Enqueue(arg);
        _addAsked = false;
    }

    /// <summary>모아 둔 ADDON 하나를 꺼낸다(없으면 null).</summary>
    internal static string? TakeAddOn() { lock (_addOns) return _addOns.Count > 0 ? _addOns.Dequeue() : null; }
    private static bool AddOnPending { get { lock (_addOns) return _addOns.Count > 0; } }

    /// <summary>EPANET 이 고쳐 EXPORT 가 갈 것(CHANGED) = on · 받았으면(EXPORTED) off · 못 썼거나 못 보냈거나 EPANET 이 끝나면 ExportLost. 그동안 ADDON · SYNC · [다시 보내기]는 기다린다.</summary>
    internal static void ExportWait(bool on) => _exportAt = on ? DateTime.UtcNow : DateTime.MinValue;
    /// <summary>
    /// ★[검토 1206 H1] EXPORT 를 기다리는 중 — 시간으로 풀지 않는다(전엔 20초 뒤 풀려 SYNC 의 RELOAD 가 늦게 처리된 EXPORT 뒤에 들어가 EPANET 에서 고친 것이 지워졌다).
    /// EXPORTED(PutPull) · EXPORTFAIL · EXPORT 를 못 보냄 · EPANET 끝남(ExportLost)으로만 풀린다 — 그동안 EpaDock 이 같은 EXPORT 를 다시 부탁한다(닿았으면 10초 · 바쁘면 3초마다 — 검토 1206 N1).
    /// </summary>
    internal static bool ExportBusy => _exportAt != DateTime.MinValue;
    /// <summary>
    /// ADDON 을 지금 하면 안 되는가 — EPANET 에서 고친 것이 오는 중(EXPORT)이거나 아직 안 받음. 명령이 막 시작되려는 사이에 CHANGED 가 오면
    /// 다시 보내기가 받지 않은 EPANET 고침을 덮는다(검토 1205) → 명령 안에서도 한 번 더 보고 미룬다(한가할 때 곧 다시).
    /// </summary>
    internal static bool AddOnMustWait() => Doc != null && SendMustWait(Doc);

    /// <summary>
    /// ★[검토 1211 ③] 받아 둔 관 위 넣기 부탁 가운데 새 선 어림의 임시 이름(~) 관 · 절점 위의 것이 있고 그 새 선이 아직 관 자료에 없음(어림 사슬 · 모은 새 선) —
    /// 부르는 명령이 먼저 온전히 보내 진짜 관으로 만든 뒤 넣는다(임시 이름이 캐드에 들어가거나 옆 관에 잘못 넣지 않게).
    /// </summary>
    internal static bool AddOnOnTmp()
    {
        bool tmp;
        lock (_addOns) tmp = _addOns.Any(a => a.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(4).Any(EpaDockDelta.IsTmp));
        return tmp && (_chain != null || PendingNew > 0);
    }

    /// <summary>
    /// ★[검토 1206 L14] 관 위 넣기로 관 자료 토막을 나누면 같은 원본의 다른 토막 안쪽 이름(P12_3 …)이 밀려 다시 보낸 EPANET 에서 다른 관의 이름이 바뀌었다
    /// (무작위 354/1569) → 저장 전에 지금 EPANET 이 가진 관망(_cadSent — 자리 · 양 끝)과 이름 맞추기(Reconcile): 안 바뀐 관 · 절점은 EPANET 의 이름 그대로 ·
    /// 나뉜 관의 새 토막 · 새 절점만 새 이름.
    /// </summary>
    internal static void KeepNames(Database db, HydroProject p)
    {
        var have = _cadSent ?? Sent;
        if (have == null || have.Coords.Count == 0) return;
        try { Reconcile(db, p, have, 0.011); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 관 위 넣기 — 이름 맞추기 못 함(새 이름으로 보냄) · " + ex.Message); }
    }

    /// <summary>뒤 토막에 넣은 값을 붙일 이름을 지을 때 피할 이름(지금 보낸 선 이름 · 이름 책의 선 이름).</summary>
    private static Func<ISet<string>> LinkNames(HydroProject p) =>
        () => new HashSet<string>(_links.Keys.Concat(p.Names.Map.Where(kv => !kv.Key.StartsWith("N", StringComparison.Ordinal)).Select(kv => kv.Value)));

    /// <summary>
    /// ADDON 한 건대로 관 자료(와 설계 평면선)를 고친다(DHEPADOCKADDON 명령 안 · 다시 보내기는 부르는 쪽).
    ///  · PUMP · VALVE · JUNC: 찍은 자리의 관 = EPANET 이 맞힌 관(짝 표)이면 그 관 위로 옮긴 자리에서 같은 원본의 저장된 관 · 아니면 찍은 자리에서 가장 가까운 관(받는 거리 안) →
    ///    HydroOps.SplitOnPipe 로 나누고 그 자리에서 설계 평면선도 자른다(CutLines — 못 자르는 선이면 관망만 나눔 · 알림)
    ///  · RES · TANK: 그 절점에 공급 점(AddSource)
    /// 돌려줌 = 알림 글 · ok = 바꿈. 못 하면(관이 아님 · 너무 짧음 · 밸브 · 펌프 위 · 이미 절점 · 신설 노선 · 멂 …) 아무것도 안 바꾼다(관 자료 · 도면 그대로).
    /// </summary>
    internal static string AddOn(Document doc, string arg, out bool ok)
    {
        ok = false;
        string Fail(string why) { PipeLog.Line($"[EPANET 도킹] 관 위에 넣기 못 함 — {why} · {arg}"); return "관 위에 넣기 못 함 — " + why; }
        var t = arg.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        string? kind = t.Length > 0 ? t[0].ToUpperInvariant() switch { "PUMP" => "Pump", "VALVE" => "Valve", "JUNC" => "", "RES" => "R", "TANK" => "T", _ => null } : null;
        if (kind == null || t.Length < 4 || !double.TryParse(t[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            || !double.TryParse(t[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) || !double.TryParse(t[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double gap))
            return Fail("부탁 글을 못 읽음");
        string linkId = t.Length > 4 ? t[4] : "";
        // ★[검토 1211 ③] 새 선 어림의 임시 이름(~) 위 부탁 — 그 이름은 캐드에 없음(부르는 명령이 먼저 온전히 보내 진짜 관 · 절점을 만듦) → 찍은 자리로 찾음
        if (EpaDockDelta.IsTmp(linkId)) linkId = "";
        if (Cur == null || !ReferenceEquals(doc, Doc)) return Fail("연동 중인 도면이 아님");
        var db = doc.Database;
        if (kind is "R" or "T") return AddSource(db, kind == "T", new P2(x, y), linkId, Fail, out ok);
        string what = kind == "Pump" ? "펌프" : kind == "Valve" ? "밸브" : "절점";
        var p = HydroOps.Load(db, saveSynced: false);      // 못 넣으면 저장하지 않는다(넣으면 아래에서 한 번에)
        var stored = p.ToRaw();
        double tol = Math.Max(p.Options.Tol, 1e-6);
        double reach = Math.Max(gap, 4 * p.Options.Tol);      // 찍은 자리에서 관까지 받아 주는 거리(EPANET 화면 16 px 쯤 — 밸브 · 펌프의 길이는 이것과 상관없이 FixedGap)
        var at = new P2(x, y);
        string src = "";
        if (linkId.Length > 0 && _links.TryGetValue(linkId, out var lk) && lk.Pts.Count >= 2)
        {
            // EPANET 이 맞힌 관 위로(찍은 자리는 화면에서 몇 px 벗어날 수 있다)
            double bd = double.MaxValue;
            P2 on = at;
            for (int k = 0; k + 1 < lk.Pts.Count; k++)
            {
                P2 a0 = Pt(lk.Pts[k]), a1 = Pt(lk.Pts[k + 1]);
                double vx = a1.X - a0.X, vy = a1.Y - a0.Y, l2 = vx * vx + vy * vy;
                double tt = l2 < 1e-12 ? 0 : Math.Clamp(((x - a0.X) * vx + (y - a0.Y) * vy) / l2, 0, 1);
                var q = new P2(a0.X + vx * tt, a0.Y + vy * tt);
                if (Dist(q, at) < bd) { bd = Dist(q, at); on = q; }
            }
            // ★[검토 1205 보통] 받기 · 다시 보내기로 이름이 밀려 그 ID 가 다른 관(멀리)을 가리키면 버리고 가장 가까운 관으로
            if (bd <= reach)
            {
                if (lk.Kind != "Pipe") return Fail($"{lk.Kind} {linkId} 위 — 밸브 · 펌프 위에는 못 넣음");
                if (lk.Src == HydroProject.RouteSource) return Fail($"관 {linkId} = 신설 노선의 관 — 노선에서 넣을 것");
                at = on; src = lk.Src;
            }
            else { PipeLog.Line($"[EPANET 도킹] 관 위 넣기 — 관 {linkId} 이 찍은 자리에서 {bd:0.##} m(받는 거리 {reach:0.##} m 밖 · 이름이 바뀐 듯) → 가장 가까운 관으로"); linkId = ""; }
        }
        // 그 자리의 저장된 관 — 맞힌 관이 있으면 같은 원본(설계 평면선)의 관 토막을 먼저(이웃 관과 만나는 끝 곁을 찍어도 그 관에) · 밸브 · 펌프 토막은 안 봄
        int index = -1; double best = double.MaxValue, bestRaw = double.MaxValue;
        for (int i = 0; i < stored.Pipes.Count; i++)
        {
            var rp = stored.Pipes[i];
            if (rp.Pts.Count < 2 || src.Length > 0 && rp.Kind.Length > 0) continue;
            double d = double.MaxValue;
            for (int k = 0; k + 1 < rp.Pts.Count; k++) d = Math.Min(d, SegDist(rp.Pts[k], rp.Pts[k + 1], at));
            double score = d + (src.Length > 0 && rp.Source != src ? reach : 0);
            if (score < best) { best = score; bestRaw = d; index = i; }
        }
        if (index < 0 || bestRaw > reach) return Fail("관 위를 찍을 것" + (linkId.Length > 0 ? $"(관 {linkId} 을 관 자료에서 못 찾음)" : ""));
        // ★[JACK 1205] 절점: 이미 절점인 자리(관 끝 · 분기 · 밸브 · 펌프 끝)에는 안 넣는다
        if (kind.Length == 0 && Cur.Nodes.Any(n => Dist(new P2(n.X, n.Y), at) <= tol)) return Fail("그 자리에 이미 절점 있음");
        string why = HydroOps.SplitOnPipe(p, stored, index, at, kind, LinkNames(p), out var far, out var mid, out var cut, out int unsplit);
        if (why.Length > 0) return Fail(why);
        var head = stored.Pipes[index];
        // ⑥ 그 자리에서 설계 평면선도 자른다(같은 명령 안 — 되돌리기 한 번에 도면 · 관 자료가 함께). 못 자르면 관망만 나눔(알림)
        var notes = new List<string>();
        var odNotes = new List<string>();      // ★[검토 1205 L-a] OD 옮기기 · 길이 칸 — 실패하면 알림에도
        int cutN = 0;
        bool saved = false;
        if (head.Source.StartsWith("DWG:", StringComparison.Ordinal))
        {
            // 관 자료 저장도 자르기와 같은 트랜잭션(분기 자리 자르기와 같이 — 저장이 실패하면 자른 것도 함께 버려 아무것도 안 바뀜 · 검토 1205 보통 2)
            var lenBad = new HashSet<(string H, P2 At)>();
            //   ★[JACK 1206] 펌프 · 밸브 기호 블록도 같은 트랜잭션(U 한 번에 자르기 · 블록 · 관 자료가 함께)
            try
            {
                cutN = CutLines(db, p, stored.Pipes, new() { (head.Source[4..], cut) }, notes, finish: () =>
                {
                    p.TakePipes(stored); KeepNames(db, p);
                    if (mid != null) PumpBlocks.Make(db, db.TransactionManager.TopTransaction, p, mid, PumpBlocks.ScaleOf(p));
                    HydroOps.Save(db, p, rethrow: true); saved = true;
                }, odNotes: odNotes, lenBad: lenBad).Count;
            }
            catch (System.Exception ex) { return Fail("캐드 선을 못 자름 — " + ex.Message); }      // 기록은 까닭만(Fail 이 남김 · 검토 1205 보통 3)
            if (lenBad.Count > 0) odNotes.Add("OD 길이 칸이 숫자가 아니라 못 나눔(두 선 모두 원래 값 — 고칠 것)");
        }
        else notes.Add("도면 선이 아닌 관이라 관망만 나눔");
        if (!saved)
        {
            p.TakePipes(stored); KeepNames(db, p);
            // ★[중간 점검 1209] 저장 실패를 삼키고 «넣음»으로 알려 다시 보내기가 나누기 전 관망을 보냈다(EPANET 이 부탁한 절점이 말없이 사라짐) — 실패면 못 넣음(아무것도 안 바뀜)
            if (mid == null)
            {
                try { HydroOps.Save(db, p, rethrow: true); }
                catch (System.Exception ex) { return Fail("관 자료 저장 실패 — " + ex.Message); }
            }
            else
            {
                // ★[JACK 1206] 도면 선이 아닌 관의 펌프 · 밸브도 기호 블록(블록 · 관 자료 = 한 트랜잭션)
                // ★[중간 점검 1209 독립 검토 L-4] 전에는 이 갈래만 저장 실패(rethrow)를 안 잡아 예외가 명령 밖으로 나갔다(«원인:» 한 줄 · 같은 명령의 다른 부탁도 멈춤)
                //   → 위 절점 갈래와 같이 «못 넣음»으로(트랜잭션을 버려 블록 · 관 자료 모두 그대로)
                _cutting = true;
                try
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    PumpBlocks.Make(db, tr, p, mid, PumpBlocks.ScaleOf(p));
                    HydroOps.Save(db, p, rethrow: true);
                    tr.Commit();
                }
                catch (System.Exception ex) { return Fail("관 자료 저장 실패 — " + ex.Message); }
                finally { _cutting = false; }
            }
        }
        // ★[검토 1205 F8] 관 자료의 원본 속성 길이 칸(«DBF:연장» …)을 숫자로 못 읽어 못 나눔 — 전: 그 수를 버려 말없이 두 토막 모두 원래 값이었다
        if (unsplit > 0) odNotes.Add($"관 자료의 길이 칸 {unsplit}개가 숫자가 아니라 못 나눔(두 토막 모두 원래 값 — 고칠 것)");
        ok = true;
        string who = linkId.Length > 0 ? linkId : "(가장 가까운 관)";
        string tail = (cutN > 0 ? " · 캐드 선도 그 자리에서 둘로 자름" : notes.Count > 0 ? " · " + string.Join(" · ", notes) : "") + (odNotes.Count > 0 ? " · ⚠ " + string.Join(" · ", odNotes) : "");
        string note = mid != null
            ? $"EPANET 에서 {what} 넣음 — 관 {who} 을 그 자리에서 둘로 · {what} {mid.Length:0.###} m(앞 관 끝) · 양쪽 관 길이 {head.HydLength:0.###} + {far!.HydLength:0.###} m(합 = 넣기 전 길이){tail}"
            : $"EPANET 에서 절점 넣음 — 관 {who} 을 그 자리에서 둘로 · 관 길이 {head.HydLength:0.###} + {far!.HydLength:0.###} m(합 = 넣기 전 길이){tail}";
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }

    /// <summary>
    /// ★[JACK 1205] ADDON RES|TANK — 그 절점(짝 표의 자리 · 이름이 없으면 찍은 자리의 절점)에 공급 점을 더한다(관망을 만들면 그 절점이 배수지 · 탱크).
    /// 처음 값은 캐드 EPANET 모드와 같다(수두 0 · 이름 «Reservoir n» · «Tank n» — 이미 있는 이름이면 다음 번호 · 탱크 = 수위 · 지름 처음 값) ·
    /// 탱크 바닥 표고 = 보낸 INP 의 그 절점 표고(제 판단 — 지표면을 다시 읽지 않음) · ★[검토 1205 낮음] 보낸 INP 에 그 절점이 없으면 지반고 − 관 묻힘 깊이(보낼 때와 같은 셈) · 그것도 없으면 0(알림).
    /// 못 바꿈(아무것도 안 바꿈): 절점(Junction)이 아님 · 이미 공급 점이 있음 · 그 자리에 절점 없음.
    /// </summary>
    private static string AddSource(Database db, bool tank, P2 at, string nodeId, Func<string, string> fail, out bool ok)
    {
        ok = false;
        string what = tank ? "탱크" : "배수지";
        var p = HydroOps.Load(db, saveSynced: false);
        double tol = Math.Max(p.Options.Tol, 1e-6);
        NodeMap? nm = nodeId.Length > 0 && _nodes.TryGetValue(nodeId, out var byId) ? byId : null;
        if (nm == null)      // 이름이 밀렸거나 없음 → 찍은 자리의 절점(받는 거리 안 가장 가까운 것)
        {
            double reach = Math.Max(4 * p.Options.Tol, 0.011);
            nm = Cur!.Nodes.Where(n => Dist(new P2(n.X, n.Y), at) <= reach).OrderBy(n => Dist(new P2(n.X, n.Y), at)).FirstOrDefault();
            if (nm == null) return fail($"그 자리에 절점 없음({(nodeId.Length > 0 ? "절점 " + nodeId + " 을 짝 표에서 못 찾음" : "절점 ID 없음")})");
        }
        if (nm.Kind != "Junction") return fail($"{nm.Kind} {nm.Id} — 절점(Junction)만 {what}로 바꿈");
        var to = new P2(nm.X, nm.Y);
        if (p.Sources.Any(s => Dist(s.At, to) <= tol)) return fail($"절점 {nm.Id} 에 이미 배수지 · 탱크 있음");
        string pre = tank ? "Tank" : "Reservoir";
        int no = p.Sources.Count + 1;
        while (p.Sources.Any(s => s.Label == pre + no.ToString(CultureInfo.InvariantCulture))) no++;      // 지운 뒤 더하면 같은 이름이 둘이 되던 것(검토 1205 낮음)
        var src = new RawSource { At = to, Head = 0, Label = pre + no.ToString(CultureInfo.InvariantCulture), Tank = tank };
        double gl = 0;
        string glFrom = "그 절점 표고";
        if (tank)
        {
            if (Sent != null && Sent.Junctions.TryGetValue(nm.Id, out var jn)) gl = jn.Elev;
            else
            {
                double? z = null;
                try
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    z = HydroOps.ElevFunc(db, tr, p)?.Invoke(to);
                    tr.Commit();
                }
                catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 탱크 바닥 표고 — 지반고 못 읽음 · " + ex.Message); }
                if (z is double zz) { gl = zz - p.EffDepth; glFrom = "보낸 INP 에 그 절점이 없어 지반고에서"; }
                else glFrom = "보낸 INP 에 그 절점이 없고 지반고도 못 읽어 0 — EPANET 속성 창에서 고칠 것";
            }
            var ci = CultureInfo.InvariantCulture;
            src.Props = new() { ["Elev"] = gl.ToString("0.##", ci), ["InitLevel"] = (p.Defaults.TankHeight / 2).ToString("0.##", ci), ["MinLevel"] = "0", ["MaxLevel"] = p.Defaults.TankHeight.ToString("0.##", ci), ["Diameter"] = p.Defaults.TankDia.ToString("0.##", ci), ["Overflow"] = "No", ["MixModel"] = "Mixed" };
            src.Head = src.Level;
        }
        p.Sources.Add(src);
        // ★[중간 점검 1209] 저장 실패를 삼키고 «바꿈»으로 알려 다시 보내기가 공급 점 없는 관망을 보냈다 — 실패면 못 바꿈(아무것도 안 바뀜)
        try { HydroOps.Save(db, p, rethrow: true); }
        catch (System.Exception ex) { return fail("관 자료 저장 실패 — " + ex.Message); }
        ok = true;
        string note = $"EPANET 에서 절점 {nm.Id} 을 {what}로 바꿈 — " + (tank ? $"바닥 표고 {gl:0.##} m({glFrom}) · 수위 · 지름은 처음 값(EPANET 속성 창에서 고칠 것)" : "수두(Total Head) 0 — EPANET 속성 창에서 넣을 것");
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }

    // ───────────────────────────────────────────────────────── ⑥ 설계 평면선 자르기(관 위 넣기 · 분기 자리)
    // ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지» · «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할되어야 해»]
    //   관 자료를 나눈 자리 P(관 위 넣기 · 분기 자리)에서 설계 평면선도 실제로 둘로 자른다:
    //   원래 선 = [시작 .. P](꼭짓점을 제자리에서 다시 써 손잡이 · 확장 자료 그대로) · 새 선 = [P .. 끝](같은 레이어 · 속성 · 확장 자료 · 객체 자료 —
    //   표 «EPANET» 줄은 다음 보내기가 새로 적음 · 관 속성(DH_PIPE_ATTR)의 길이는 비율로 나눔).
    //   자르는 선 = 열린 LW 폴리선 · 선(LINE). 닫힌 선(고리 관)은 관망이 보낼 때마다 둘로 나누고(Join ⓪) · 2D · 3D 폴리선은 꼭짓점 객체라 제자리에서 다시 쓰지 않는다
    //   → 둘 다 안 자르고 알림(관망만 나눔 — 전과 같음 · 제 판단).
    //   저장된 관 토막은 선 위 자리로 앞 · 뒤 선에 나눠 준다 — 이름(고유 번호) · 넣은 값 그대로 · 원본(Source) · 모양 지문(SigKey) · 넣은 값의 원본(Src)만 새 선으로.

    /// <summary>마지막 분기 자리 자르기(CutTees)의 걸린 시간 — 찾기(관 자료 · 도면 읽기) · 자르기(도면 선 · 관 자료 저장) · 자를 곳 수(속도 재기 · 실사용 기록).</summary>
    internal static (long FindMs, long CutMs, int Jobs) LastCutStat;

    /// <summary>못 자른 까닭 «잠긴 레이어»(요약에서 따로 셈).</summary>
    private const string LockedWhy = "잠긴 레이어";

    /// <summary>
    /// 자를 수 있는 선인가 — 아니면 까닭. ★[검토 1205 보통 3] 잠긴 레이어의 선도 안 자름(알림) — 전: 쓰기로 열다 예외 → 그 보내기의 모든 자르기가 함께 안 됨.
    /// </summary>
    private static string Uncuttable(Transaction tr, Curve cv)
    {
        if (cv is not Line)
        {
            if (cv is not Autodesk.AutoCAD.DatabaseServices.Polyline) return "2D · 3D 폴리선 · 그 밖의 곡선";
            if (cv.Closed) return "닫힌 선(고리 관)";
        }
        return tr.GetObject(cv.LayerId, OpenMode.ForRead) is LayerTableRecord lr && lr.IsLocked ? LockedWhy : "";
    }

    /// <summary>
    /// 앞서 못 자른 분기 자리(선 손잡이 → 자리 · 그때의 선 모양 지문) — ★[검토 1205 낮음] 보낼 때마다 같은 자리를 다시 자르려다 실패하지 않게.
    /// 선이 바뀌면(지문이 다르면) 다시 해 본다 · 연동을 끊거나 다른 도면이면 비움.
    /// </summary>
    private static readonly Dictionary<string, List<(P2 At, string Sig)>> _cutFail = new();

    /// <summary>꺾은선 위에서 그 점에 가장 가까운 자리의 시작에서 거리.</summary>
    private static double Along(List<P2> pts, P2 at)
    {
        double best = double.MaxValue, res = 0, acc = 0;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double vx = pts[k + 1].X - pts[k].X, vy = pts[k + 1].Y - pts[k].Y, l2 = vx * vx + vy * vy, l = Math.Sqrt(l2);
            double t = l2 < 1e-18 ? 0 : Math.Clamp(((at.X - pts[k].X) * vx + (at.Y - pts[k].Y) * vy) / l2, 0, 1);
            double d = Dist(new P2(pts[k].X + vx * t, pts[k].Y + vy * t), at);
            if (d < best) { best = d; res = acc + l * t; }
            acc += l;
        }
        return res;
    }

    /// <summary>우리가 도면의 선 · 기호를 고침(자르기 · 기호 만들기) — 다음 보내기 끝에서 그림(위성지도)을 맨 아래로 내리고 화면을 다시 그린다(RasterBelow).</summary>
    internal static bool ShapeTouched { get; set; }

    /// <summary>
    /// ★[JACK 1207 «관위에 절점넣기하니깐 관로가 지워진것처럼 보여 … 위성지도 뒤로 들어갈 것 같아»] 기록으로는 관이 안 지워졌다(자른 뒤 관 수 · 길이 합이 맞음) — 화면만:
    /// 자른 선(제자리에서 고친 앞 조각 · 새로 넣은 뒤 조각)이 그림 위에 다시 안 그려진 것으로 보인다(화면에서 재지는 못함 — 아래 기록으로 확인).
    /// 모형 공간의 그림(RasterImage — 가리개 Wipeout 은 빼고)을 그리기 차례 맨 아래로 내리고 화면을 다시 그린다(REGEN). 그림이 없으면 아무것도 안 함. 화면 없는 실행은 안 함.
    /// </summary>
    internal static void RasterBelow(Document doc)
    {
        if (PipeLog.Headless) return;
        try
        {
            var db = doc.Database;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var img = Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(RasterImage));
            var ids = new ObjectIdCollection();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms) if (id.ObjectClass == img) ids.Add(id);
                if (ids.Count > 0) ((DrawOrderTable)tr.GetObject(ms.DrawOrderTableId, OpenMode.ForWrite)).MoveToBottom(ids);
                tr.Commit();
            }
            if (ids.Count == 0) return;
            doc.Editor.Regen();
            PipeLog.Line($"[EPANET 도킹] 선 · 기호를 고친 뒤 그림 {ids.Count}장을 맨 아래로 · 화면 다시 그리기(REGEN) {sw.ElapsedMilliseconds} ms");
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 그림을 맨 아래로 못 함 — " + ex.Message); }
    }

    /// <summary>
    /// 선 cv 를 선 위의 점(at 에 가장 가까운 점)에서 자른다 — cv = [시작 .. P](제자리) · 돌려줌 = [P .. 끝](모형 공간에 넣은 새 선). 열린 트랜잭션 안.
    /// P 가 선에서 tol 밖이거나 선 끝 곁(tol)이거나 조각이 둘이 아니면 null(선은 안 건드림). frac = 앞 조각 길이 / 자르기 전 선 길이.
    /// </summary>
    private static Curve? CutCurve(Database db, Transaction tr, BlockTableRecord ms, Curve cv, P2 at, double tol, out double frac)
    {
        frac = 0;
        var on = cv.GetClosestPointTo(new Point3d(at.X, at.Y, cv.StartPoint.Z), Vector3d.ZAxis, false);
        if (Dist(new P2(on.X, on.Y), at) > tol) return null;
        double prm = cv.GetParameterAtPoint(on), d = cv.GetDistanceAtParameter(prm), total = cv.GetDistanceAtParameter(cv.EndParam);
        if (d <= tol || d >= total - tol) return null;
        var parts = cv.GetSplitCurves(new DoubleCollection(new[] { prm }));
        var front = parts.Count == 2 ? parts[0] as Curve : null;
        var back = parts.Count == 2 ? parts[1] as Curve : null;
        if (front == null || back == null || !(cv is Line && front is Line || cv is Autodesk.AutoCAD.DatabaseServices.Polyline && front is Autodesk.AutoCAD.DatabaseServices.Polyline))
        {
            foreach (DBObject o in parts) o.Dispose();
            return null;
        }
        var attr = PipeAttr.Read(cv);
        if (!cv.IsWriteEnabled) cv.UpgradeOpen();
        if (cv is Line ln) ln.EndPoint = ((Line)front).EndPoint;
        else
        {
            // 앞 조각의 꼭짓점 · 볼록(호) · 굵기를 제자리에 옮겨 쓴다(DesignLink.TrimTo 와 같은 방식 — 손잡이 · 확장 자료 그대로)
            var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)cv;
            var fp = (Autodesk.AutoCAD.DatabaseServices.Polyline)front;
            int m = fp.NumberOfVertices;
            while (pl.NumberOfVertices > m) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
            for (int i = 0; i < m; i++)
            {
                var v = fp.GetPoint2dAt(i);
                double bu = fp.GetBulgeAt(i), sw = fp.GetStartWidthAt(i), ew = fp.GetEndWidthAt(i);
                if (i < pl.NumberOfVertices) { pl.SetPointAt(i, v); pl.SetBulgeAt(i, bu); pl.SetStartWidthAt(i, sw); pl.SetEndWidthAt(i, ew); }
                else pl.AddVertexAt(i, v, bu, sw, ew);
            }
        }
        front.Dispose();
        frac = d / total;
        back.SetPropertiesFrom(cv);
        ms.AppendEntity(back); tr.AddNewlyCreatedDBObject(back, true);
        ShapeTouched = true;
        try { using var xd = cv.XData; if (xd != null) back.XData = xd; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (attr != null && attr.Len > 0)
        {
            PipeAttr.Write(db, tr, cv, attr.Dn, attr.Mat, attr.Len * d / total);
            PipeAttr.Write(db, tr, back, attr.Dn, attr.Mat, attr.Len * (1 - d / total));
        }
        return back;
    }

    /// <summary>
    /// 설계 평면선(손잡이 h)을 at 에서 자르고(CutCurve) 그 선의 저장된 토막(bySrc 의 원본 «DWG:h»)을 선 위 자리로 앞 · 뒤 선에 나눠 줄 일을 만든다. 열린 트랜잭션 안.
    /// 도면은 여기서 고친다(부르는 쪽의 하위 트랜잭션 — 실패하면 그것만 버림) · 관 자료는 돌려준 일을 그 트랜잭션이 붙은 뒤에 불러 고친다
    /// (도면에서 읽을 것 — 모양 지문 · 꼭짓점 — 은 다 읽어 둔 뒤라 관 자료만 반쯤 바뀐 채 남지 않음 · 검토 1205 보통 3).
    /// 토막은 그 자리에서 이미 나뉘어 있어야 한다(토막 끝 = P) · 양쪽에 관 토막이 하나 이상. 한쪽 선의 토막이 관 하나뿐이면 그 토막 = 그 선 모양(호는 잘게).
    /// 돌려줌 = 관 자료를 고칠 일(못 자르면 null · why = 까닭 · 아무것도 안 바뀜) · newId = 새 선 · frac = 앞 조각 길이 / 자르기 전 선 길이(객체 자료의 길이 칸 나누기).
    /// </summary>
    private static Action? CutStored(Database db, Transaction tr, BlockTableRecord ms, HydroProject p, Dictionary<string, List<RawPipe>> bySrc, string h, P2 at,
        out ObjectId newId, out string why, out double frac)
    {
        why = ""; newId = ObjectId.Null; frac = 0;
        var oid = CivilUtil.FromHandle(db, h);
        if (oid.IsNull || oid.IsErased || tr.GetObject(oid, OpenMode.ForRead) is not Curve cv) { why = "도면 선이 없음"; return null; }
        why = Uncuttable(tr, cv);
        if (why.Length > 0) return null;
        double tol = Math.Max(p.Options.Tol, 1e-6);
        string src = "DWG:" + h;
        var mine = bySrc.TryGetValue(src, out var bs) ? bs.Where(q => q.Pts.Count >= 2).ToList() : new List<RawPipe>();
        double Sta(P2 q) => cv.GetDistAtPoint(cv.GetClosestPointTo(new Point3d(q.X, q.Y, cv.StartPoint.Z), Vector3d.ZAxis, false));
        var on = cv.GetClosestPointTo(new Point3d(at.X, at.Y, cv.StartPoint.Z), Vector3d.ZAxis, false);
        var cutP = new P2(on.X, on.Y);
        double cutSta = cv.GetDistAtPoint(on);
        var after = new HashSet<RawPipe>(mine.Where(q => Sta(NetRepair.PointAt(q, 0.5)) > cutSta), ReferenceEqualityComparer.Instance);
        if (!mine.Any(q => q.Kind.Length == 0 && !after.Contains(q)) || !after.Any(q => q.Kind.Length == 0)) { why = "자른 한쪽에 관 토막이 없음"; return null; }
        if (!mine.Any(q => Dist(q.Pts[0], cutP) <= tol || Dist(q.Pts[^1], cutP) <= tol)) { why = "관 자료가 그 자리에서 안 나뉨"; return null; }
        var back = CutCurve(db, tr, ms, cv, cutP, tol, out frac);
        if (back == null) { why = "자를 자리가 선 끝 곁이거나 선 위가 아님"; return null; }
        newId = back.ObjectId;
        string nsrc = "DWG:" + back.Handle;
        string sigA = HydroOps.EntitySig(tr, cv), sigB = HydroOps.EntitySig(tr, back);
        var front = mine.Where(q => !after.Contains(q)).ToList();
        var rear = mine.Where(q => after.Contains(q)).ToList();
        // 한쪽 선의 토막이 관 하나뿐이면 그 토막 = 그 선 모양 — 꼭짓점도 지금(트랜잭션 안) 읽어 둔다
        List<P2>? ptsA = front.Count == 1 && front[0].Kind.Length == 0 ? HydroOps.EntityPts(tr, cv) : null;
        List<P2>? ptsB = rear.Count == 1 && rear[0].Kind.Length == 0 ? HydroOps.EntityPts(tr, back) : null;
        return () =>
        {
            foreach (var q in mine)
            {
                // 자른 자리의 토막 끝 = 선 위의 그 점(호를 잘게 읽은 토막은 참 호에서 mm 쯤 벌어짐)
                if (Dist(q.Pts[0], cutP) <= tol) q.Pts[0] = cutP;
                if (Dist(q.Pts[^1], cutP) <= tol) q.Pts[^1] = cutP;
                bool b = after.Contains(q);
                if (b)
                {
                    q.Source = nsrc;
                    if (q.Uid.Length > 0 && p.Edits.Pipes.TryGetValue(p.Names.Of("P" + q.Uid), out var e) && e.Src == src) e.Src = nsrc;
                }
                if (q.Kind.Length == 0) { q.Props[HydroOps.SigKey] = b ? sigB : sigA; q.Props.Remove(HydroOps.ChordKey); }
            }
            foreach (var (side, pts) in new[] { (front, ptsA), (rear, ptsB) })
            {
                if (pts == null || pts.Count < 2) continue;
                var q = side[0];
                if (Dist(q.Pts[0], pts[^1]) + Dist(q.Pts[^1], pts[0]) < Dist(q.Pts[0], pts[0]) + Dist(q.Pts[^1], pts[^1])) pts.Reverse();      // 토막 방향 그대로
                q.Pts = pts;
            }
            bySrc[src] = front;      // 같은 선의 다음 자리(더 앞)는 남은 앞 토막에서
            bySrc[nsrc] = rear;
        };
    }

    /// <summary>
    /// 자를 일(선 손잡이 · 자리)을 한 트랜잭션으로 — 한 선의 여러 자리는 선 끝 쪽부터(부르는 쪽이 차례를 줌) · 객체 자료(OD)는 자른 뒤 새 선에(표 «EPANET» 빼고).
    /// ★[검토 1205 보통 1] OD 의 길이 칸(연장 · 길이 · LENGTH …)은 자른 자리 비율로 — 새 선 = 뒤 조각 몫 · 원래 선 = 앞 조각 몫(합 = 원래 값 · 관 자료의 «DBF:» 칸과 같은 함수)
    ///   (전: 새 선마다 통째로 복사 — 한 자리면 합이 두 배 · 두 자리면 세 배 → 수량 · 다시 읽기가 틀림).
    /// ★[검토 1205 보통 3] 자리마다 하위 트랜잭션 — 못 자른 자리(까닭 · 캐드 오류)는 그 자리만 건너뛰고(도면 · 관 자료 그대로) 나머지는 자른다 · 기록에는 까닭만.
    /// finish = 바깥 트랜잭션을 붙이기 바로 전에 부른다(관 자료 저장 — 저장이 실패하면 자른 것까지 함께 버려 반쯤 잘린 채 안 남게 · 검토 1205 보통 2).
    /// 돌려줌 = 자른 선의 손잡이(자른 자리마다 하나) · notes = 못 자른 까닭 · failed = 못 자른 일. 예외면 도면은 안 바뀜(트랜잭션 버림) — 관 자료는 부르는 쪽이 버린다.
    /// ★[검토 1205 L-a] OD 옮겨 붙이기 · 길이 칸 고치기는 바깥 트랜잭션 뒤라 실패해도 자르기는 남는다 — 실패 수를 odNotes 에(부르는 쪽이 알림 띠에도) ·
    ///   숫자로 못 읽어 못 나눈 길이 칸(«약 120» 등 — 두 선 모두 원래 값)의 자리는 lenBad 에.
    /// </summary>
    private static List<string> CutLines(Database db, HydroProject p, List<RawPipe> pipes, List<(string H, P2 At)> jobs, List<string> notes,
        List<(string H, P2 At)>? failed = null, Action? finish = null, List<string>? odNotes = null, HashSet<(string H, P2 At)>? lenBad = null)
    {
        var done = new List<string>();
        var snaps = new Dictionary<string, List<(string Table, string[] Names, object[] Vals)>>();      // 선 → 지금(자를 때마다 앞 조각 몫) OD 줄
        if (jobs.Count > 0 && !PipeLog.Headless && !EpaOd.Unavailable)
            foreach (string h in jobs.Select(j => j.H).Distinct())
            {
                var oid = CivilUtil.FromHandle(db, h);
                if (!oid.IsNull && !oid.IsErased) snaps[h] = MapOd.Snapshot(oid, EpaOd.Table);
            }
        // 원본 → 토막(자를 선의 것만 한 번 — 일마다 관 자료 전체를 훑지 않게 · 검토 1205 보통 4)
        var want = new HashSet<string>(jobs.Select(j => "DWG:" + j.H));
        var bySrc = new Dictionary<string, List<RawPipe>>();
        foreach (var q in pipes)
        {
            if (!want.Contains(q.Source)) continue;
            if (!bySrc.TryGetValue(q.Source, out var l)) bySrc[q.Source] = l = new();
            l.Add(q);
        }
        var paste = new List<(ObjectId Id, List<(string Table, string[] Names, object[] Vals)> Recs)>();
        var shrunk = new List<string>();      // 길이 칸을 앞 조각 몫으로 고칠 원래 선
        _cutting = true;      // 우리가 자른 것 — 지켜보기(새 선 · 고침 · 지움)가 다시 보내기를 부르지 않게
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var msId = SymbolUtilityServices.GetBlockModelSpaceId(db);
            foreach (var (h, at) in jobs)
            {
                Action? apply = null;
                ObjectId nid = ObjectId.Null;
                string why = "";
                double frac = 0;
                using (var sub = db.TransactionManager.StartTransaction())
                {
                    try
                    {
                        var ms = (BlockTableRecord)sub.GetObject(msId, OpenMode.ForWrite);
                        apply = CutStored(db, sub, ms, p, bySrc, h, at, out nid, out why, out frac);
                        if (apply != null) sub.Commit();
                    }
                    catch (System.Exception ex) { apply = null; why = "캐드 오류 — " + ex.Message; }      // 하위 트랜잭션은 버려짐(그 선만 그대로)
                }
                if (apply == null) { notes.Add($"선 {h} — {why}(캐드 선은 안 자름 · 관망만 나눔)"); failed?.Add((h, at)); continue; }
                apply();
                done.Add(h);
                if (snaps.TryGetValue(h, out var sn) && sn.Count > 0)
                {
                    var (front, rear) = MapOd.SplitLens(sn, frac, out int unsplit);      // 한 선의 다음 자리(더 앞)는 남은 앞 조각 몫에서
                    snaps[h] = front; paste.Add((nid, rear)); shrunk.Add(h);
                    if (unsplit > 0) lenBad?.Add((h, at));
                }
            }
            finish?.Invoke();
            tr.Commit();
        }
        finally { _cutting = false; }
        if (paste.Count > 0)
        {
            int badPaste = 0, badLen = 0;
            _odWriting = true;
            try
            {
                foreach (var (id, recs) in paste) if (MapOd.Paste(db, id, recs) < 0) badPaste++;
                foreach (string h in shrunk.Distinct()) if (MapOd.SetLens(db, CivilUtil.FromHandle(db, h), snaps[h]) < 0) badLen++;
            }
            finally { _odWriting = false; }
            if (badPaste > 0) odNotes?.Add($"새 선 {badPaste}개에 객체 자료(OD)를 못 옮김(실사용 기록 — 그 선의 OD 를 다시 넣을 것)");
            if (badLen > 0) odNotes?.Add($"원래 선 {badLen}개의 OD 길이 칸을 못 줄임(실사용 기록 — 길이가 자르기 전 값)");
        }
        if (done.Count > 0) PipeLog.Line($"[EPANET 도킹] 설계 평면선 자름 — {done.Count}곳({string.Join(", ", done.Distinct().Take(10))}{(done.Distinct().Count() > 10 ? " …" : "")})");
        if (notes.Count > 0) PipeLog.Line("[EPANET 도킹] 설계 평면선 못 자름 — " + string.Join(" · ", notes.Take(10)) + (notes.Count > 10 ? $" … 모두 {notes.Count}곳" : ""));
        return done;
    }

    /// <summary>
    /// ★[JACK 1205 «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할되어야 해»] 도킹 연동 중 · 자동 분할 켬이면 보내기 전에(관망을 만들기 전 · 같은 명령 안 = 되돌리기 한 번)
    /// 설계 평면선의 끝이 다른 설계 평면선(«DWG:» · 열린 선)의 가운데(그 선의 양 끝에서 오차범위 밖)에 닿은(오차범위 안) 자리마다 그 선을 실제로 자른다.
    ///  · 관 자료: 닿은 관 토막을 그 자리에서 나눈다 — 관망을 만들 때 나누던 것(Join ②)과 같은 자리 · 같은 번호(Join 이 나눌 모든 자리의 차례 — NetRepair.JoinPlan · TailBook) → EPANET 이름 그대로 ·
    ///    길이(Len)가 있으면 비율로(합 같음) · 원본 속성(OD 의 관경 · 관재질 …)도 같게(길이 칸은 비율로) · 모양 지문도 ·
    ///    통째의 관에 넣은 값(양 끝 = 나눌 토막의 양 끝 · 또는 선의 양 끝)은 나뉜 토막 모두에 · 넣은 길이는 나뉜 토막에 자리 비율로(알림)
    ///  · 도면: 원래 선 = 앞 조각(손잡이 그대로) · 새 선 = 뒤 조각(CutLines) · 자른 뒤에는 끝끼리 닿아 다시 안 자름(두 번째 보내기 = 0)
    ///  · 안 자름: 가운데끼리 엇갈림(상월 · 하월 — 끝이 아님 · 자동 보정이 엇갈림에서 나눈 토막 끝도) · 관 자료의 끝만 옮겨 닿고 도면 선 끝은 안 닿음(자동 보정의 벌어짐 잇기) ·
    ///    신설 노선 · 같은 선의 제 끝 · 밸브 · 펌프 토막 위 · 닫힌 선 · 2D · 3D 폴리선 · 잠긴 레이어 · 선 끝 · 다른 자를 자리에서 FixedGap 안 · 앞서 못 자른 자리(관망만 지금처럼 나눔 — 알림)
    ///  · 자른 뒤 관 자료를 곧바로 저장(자르기와 같은 트랜잭션 — 저장이 실패하면 자른 것도 함께 버리고 예외)
    /// 돌려줌 = (상태 띠에 보일 글 «캐드 선 n개를 분기 자리에서 자름» · 요약에만 붙일 글 — 못 자른 것). 실패하면 예외(도면은 안 바뀜 — 부르는 쪽이 관 자료를 다시 읽는다).
    /// </summary>
    private static (string Note, string Log) CutTees(Database db, HydroProject p)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        LastCutStat = default;
        double tol = Math.Max(p.Options.Tol, 1e-6);
        // ★[검토 1205 낮음] 아주 짧은 토막(1 cm …)이 안 생기게 — 선 끝 · 다른 자를 자리에서 이 거리 안의 분기 자리는 캐드 선을 안 자름(관망은 Join ② 가 나눔)
        double minCut = Math.Max(HydroOps.FixedGap(p.Options), 2 * tol);
        var stored = p.ToRaw();
        var pipes = stored.Pipes;
        // ★[검토 1205 보통 4] 원본 → 토막을 한 번만 묶는다(전: 선마다 · 일마다 관 자료 전체를 훑어 6만 관 · 분기 5천 곳에 15 초쯤)
        var groups = new Dictionary<string, List<RawPipe>>();
        var endGroups = new Dictionary<string, List<RawPipe>>();
        for (int i = 0; i < pipes.Count; i++)
        {
            var q = pipes[i];
            if (q.Pts.Count < 2 || q.Source == HydroProject.RouteSource) continue;
            // ★[JACK 1211 «캐드에서 작도해서 분할해도 관로가 끊어지지 않아» → «도면 선과 같은 규칙으로»] SHP 로 불러온 관(도면 선이 아님)은 관마다 한 줄로 본다 —
            //   새로 그린 선의 끝이 그 가운데에 닿으면 관 자료를 그 자리에서 나누고(앞 토막 = 원래 번호 · 뒤 토막 = 새 번호 · 길이는 비율 · 속성은 같게) 모형의 선도 둘로 바꾼다
            string key = q.Source.StartsWith("DWG:", StringComparison.Ordinal) ? q.Source : "#" + i.ToString(CultureInfo.InvariantCulture);
            if (!groups.TryGetValue(key, out var l)) groups[key] = l = new();
            l.Add(q);
            // [독립 검토 1211] «선 끝» 칸은 전과 같은 묶음(같은 원본의 토막들은 한 선)으로 만든다 — 관마다 묶으면 보정이 나눈 토막 사이도 선 끝이 되어
            //   그 위를 지나는 도면 선을 더 자르게 된다(«엇갈림은 안 자름» 규칙이 깨짐)
            string okey = q.Source.Length > 0 ? q.Source : "#" + i.ToString(CultureInfo.InvariantCulture);
            if (!endGroups.TryGetValue(okey, out var ol)) endGroups[okey] = ol = new();
            ol.Add(q);
        }
        // 선 끝 = 같은 원본의 다른 토막 끝과 안 겹친 토막 끝(토막 사이 · 자동 보정이 엇갈림에서 나눈 자리는 선 끝이 아님)
        var lineEnds = new Dictionary<string, List<P2>>(groups.Count);
        foreach (var (key, mine) in groups)
        {
            var own = new List<P2>(mine.Count * 2);
            foreach (var q in mine) { own.Add(q.Pts[0]); own.Add(q.Pts[^1]); }
            lineEnds[key] = own.Where(e => own.Count(o => Dist(o, e) <= tol) < 2).ToList();
        }
        // 선 끝 자리 칸 — 선 위의 가까운 끝만 빨리 찾게(칸 20 m · 토막을 칸 크기 이하로 짚어 둘레 칸까지 봄)
        // ★[검토 1205 열린 물음] 칸에는 선 끝만 넣는다 — 자동 보정(엇갈림)이 나눈 토막 끝은 «선 끝이 다른 선 가운데에 닿음»이 아니라 자르지 않음
        const double cell = 20;
        (long, long) Key(P2 q) => ((long)Math.Floor(q.X / cell), (long)Math.Floor(q.Y / cell));
        var ends = new Dictionary<(long, long), List<(P2 E, string Src)>>();
        var dwgCells = new HashSet<(long, long)>();      // 도면 선의 끝이 있는 칸(SHP 관을 빨리 거르는 데 씀)
        foreach (var (key, mine) in endGroups)
        {
            var own = new List<P2>(mine.Count * 2);
            foreach (var q in mine) { own.Add(q.Pts[0]); own.Add(q.Pts[^1]); }
            foreach (var e in own.Where(e => own.Count(o => Dist(o, e) <= tol) < 2))
            {
                var k = Key(e);
                if (!ends.TryGetValue(k, out var l)) ends[k] = l = new();
                l.Add((e, key));
                if (key.StartsWith("DWG:", StringComparison.Ordinal)) dwgCells.Add(k);
            }
        }
        using var rt = db.TransactionManager.StartOpenCloseTransaction();
        // ★[검토 1205 열린 물음] 도면 선이면 그 선의 참 끝(도면)이 그 자리에 닿아야 — 자동 보정(벌어짐)이 관 자료의 끝만 다른 관 위로 옮긴 자리는 도면에서는 안 닿았으니 안 자름
        var drawnEnds = new Dictionary<string, P2[]>();
        bool DrawnEnd(string esrc, P2 e)
        {
            if (!esrc.StartsWith("DWG:", StringComparison.Ordinal)) return true;
            if (!drawnEnds.TryGetValue(esrc, out var de))
            {
                de = Array.Empty<P2>();
                var id = CivilUtil.FromHandle(db, esrc[4..]);
                if (!id.IsNull && !id.IsErased && rt.GetObject(id, OpenMode.ForRead) is Curve c)
                    de = new[] { new P2(c.StartPoint.X, c.StartPoint.Y), new P2(c.EndPoint.X, c.EndPoint.Y) };
                drawnEnds[esrc] = de;
            }
            return de.Any(d => Dist(d, e) <= tol);
        }
        // 선마다 자를 자리: 다른 선의 끝이 그 선의 관 토막 위(오차범위 안) — 토막 가운데면 그 토막을 나눌 자리 · 토막 끝(선 끝이 아닌 토막 사이)이면 선만
        var found = new Dictionary<string, List<(P2 At, RawPipe? Piece)>>();
        foreach (var (gkey, mine) in groups)
        {
            bool shp = !gkey.StartsWith("DWG:", StringComparison.Ordinal);
            if (shp)
            {
                // SHP 에서 온 관만(INP 에서 온 관 · 원본 없는 관은 전처럼 안 나눔) · 둘레 칸에 도면 선의 끝이 하나도 없으면 바로 건너뜀(관 수만 개를 마디마다 훑지 않게)
                var q0 = mine[0];
                if (!q0.Source.StartsWith("SHP:", StringComparison.Ordinal) || dwgCells.Count == 0) continue;
                var (cx0, cy0) = Key(new P2(q0.Pts.Min(v => v.X), q0.Pts.Min(v => v.Y))); var (cx1, cy1) = Key(new P2(q0.Pts.Max(v => v.X), q0.Pts.Max(v => v.Y)));
                bool any = false;
                if ((cx1 - cx0 + 3) * (cy1 - cy0 + 3) > dwgCells.Count * 4) any = dwgCells.Any(c => c.Item1 >= cx0 - 1 && c.Item1 <= cx1 + 1 && c.Item2 >= cy0 - 1 && c.Item2 <= cy1 + 1);
                else for (long x = cx0 - 1; x <= cx1 + 1 && !any; x++) for (long y = cy0 - 1; y <= cy1 + 1; y++) if (dwgCells.Contains((x, y))) { any = true; break; }
                if (!any) continue;
            }
            var le = lineEnds[gkey];
            bool LineEnd(P2 e) => le.Any(o => Dist(o, e) <= tol);
            var hits = new List<(P2 At, RawPipe? Piece)>();
            foreach (var q in mine)
            {
                if (q.Kind.Length > 0) continue;
                for (int k = 0; k + 1 < q.Pts.Count; k++)
                {
                    P2 a = q.Pts[k], b = q.Pts[k + 1];
                    int steps = Math.Max(1, (int)Math.Ceiling(Dist(a, b) / cell));
                    var keys = new HashSet<(long, long)>();
                    for (int s = 0; s <= steps; s++)
                    {
                        var (cx, cy) = Key(new P2(a.X + (b.X - a.X) * s / steps, a.Y + (b.Y - a.Y) * s / steps));
                        for (long dx = -1; dx <= 1; dx++) for (long dy = -1; dy <= 1; dy++) keys.Add((cx + dx, cy + dy));
                    }
                    double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
                    foreach (var key in keys)
                    {
                        if (!ends.TryGetValue(key, out var es)) continue;
                        foreach (var (e, esrc) in es)
                        {
                            if (esrc == gkey) continue;
                            if (shp && !esrc.StartsWith("DWG:", StringComparison.Ordinal)) continue;      // SHP 관은 «그린 선»의 끝이 닿은 자리만(SHP 끼리 닿은 자리는 검증 · 보정의 일)
                            double t = l2 < 1e-18 ? 0 : Math.Clamp(((e.X - a.X) * vx + (e.Y - a.Y) * vy) / l2, 0, 1);
                            var on = new P2(a.X + vx * t, a.Y + vy * t);
                            if (Dist(on, e) > tol || !DrawnEnd(esrc, e)) continue;
                            if (Dist(on, q.Pts[0]) <= tol || Dist(on, q.Pts[^1]) <= tol)
                            {
                                var pe = Dist(on, q.Pts[0]) <= tol ? q.Pts[0] : q.Pts[^1];
                                if (!LineEnd(pe) && !hits.Any(f => Dist(f.At, pe) <= tol)) hits.Add((pe, null));
                            }
                            else if (!hits.Any(f => Dist(f.At, on) <= tol)) hits.Add((on, q));
                        }
                    }
                }
            }
            if (hits.Count > 0) found[shp ? gkey : gkey[4..]] = hits;
        }
        if (found.Count == 0) { LastCutStat = (sw.ElapsedMilliseconds, 0, 0); return ("", ""); }
        string SigOf(string h) =>
            groups.TryGetValue("DWG:" + h, out var g) ? g.Select(q => q.Props.TryGetValue(HydroOps.SigKey, out var s) ? s : "").FirstOrDefault(s => s.Length > 0) ?? "" : "";
        // 자를 수 있는 선만 · 선 끝 쪽부터(원래 선이 앞 조각을 지니게 — 뒤에서부터 잘라 나감)
        var jobs = new List<(string H, P2 At)>();
        var splits = new List<(RawPipe Piece, P2 At)>();
        var skipped = new List<string>();
        var locked = new List<string>();
        int nearEnd = 0, remembered = 0;
        var shpSrc = new HashSet<string>();      // 나눌 SHP 관(묶음 열쇠 «#번호»)
        foreach (var (h, hits) in found)
        {
            if (h.StartsWith("#", StringComparison.Ordinal))
            {
                var q0 = groups[h][0];
                double tot = 0; for (int k = 0; k + 1 < q0.Pts.Count; k++) tot += Dist(q0.Pts[k], q0.Pts[k + 1]);
                double lastS = double.MaxValue;
                foreach (var c in hits.Where(x => x.Piece != null).Select(x => (x.At, S: Along(q0.Pts, x.At))).OrderByDescending(x => x.S))
                {
                    if (c.S <= tol || c.S >= tot - tol) continue;
                    if (c.S < minCut || c.S > tot - minCut || lastS - c.S < minCut) { nearEnd++; continue; }
                    lastS = c.S;
                    splits.Add((q0, c.At)); shpSrc.Add(h);
                }
                continue;
            }
            var oid = CivilUtil.FromHandle(db, h);
            if (oid.IsNull || oid.IsErased || rt.GetObject(oid, OpenMode.ForRead) is not Curve cv) continue;
            string why = Uncuttable(rt, cv);
            if (why == LockedWhy) { locked.Add(h); continue; }
            if (why.Length > 0) { skipped.Add($"{h}({why})"); continue; }
            string sig = SigOf(h);
            var fails = _cutFail.TryGetValue(h, out var fl) ? fl.Where(f => f.Sig == sig).ToList() : null;
            double total = cv.GetDistanceAtParameter(cv.EndParam);
            var sta = new List<(P2 At, RawPipe? Piece, double S)>();
            foreach (var (at, piece) in hits)
            {
                double s = cv.GetDistAtPoint(cv.GetClosestPointTo(new Point3d(at.X, at.Y, cv.StartPoint.Z), Vector3d.ZAxis, false));
                if (s <= tol || s >= total - tol) continue;
                if (fails != null && fails.Any(f => Dist(f.At, at) <= tol)) { remembered++; continue; }
                if (s < minCut || s > total - minCut) { nearEnd++; continue; }
                sta.Add((at, piece, s));
            }
            double last = double.MaxValue;
            foreach (var c in sta.OrderByDescending(c => c.S))
            {
                if (last - c.S < minCut) { nearEnd++; continue; }      // 바로 앞(뒤쪽) 자를 자리와 너무 가까움
                last = c.S;
                jobs.Add((h, c.At));
                if (c.Piece != null) splits.Add((c.Piece, c.At));
            }
        }
        rt.Commit();
        var logs = new List<string>();
        if (skipped.Count > 0) logs.Add($"닫힌 선 · 2D · 3D 폴리선 {skipped.Count}개는 분기 자리에서 캐드 선을 안 자름(관망만 나눔)");
        if (locked.Count > 0) logs.Add($"잠긴 레이어의 선 {locked.Count}개는 분기 자리에서 캐드 선을 안 자름(관망만 나눔)");
        if (nearEnd > 0) logs.Add($"선 끝 · 다른 자를 자리에서 {minCut:0.###} m 안의 분기 {nearEnd}곳은 캐드 선을 안 자름(짧은 토막 막기 · 관망만 나눔)");
        if (remembered > 0) logs.Add($"앞서 못 자른 분기 {remembered}곳은 다시 안 자름(선을 고치면 다시)");
        if (skipped.Count + locked.Count > 0)
            PipeLog.Line("[EPANET 도킹] 분기 자리 — 캐드 선 안 자름: " + string.Join(", ", skipped.Concat(locked.Select(h => $"{h}({LockedWhy})")).Take(10)));
        if (jobs.Count == 0 && shpSrc.Count == 0) { LastCutStat = (sw.ElapsedMilliseconds, 0, 0); return ("", string.Join(" · ", logs)); }
        var splitSet = new HashSet<RawPipe>(splits.Select(s => s.Piece), ReferenceEqualityComparer.Instance);
        // 통째의 관에 넣은 값 — 나누기 전에 찾아 둔다(양 끝 = 나눌 토막의 양 끝 · 또는 토막 여럿인 선의 양 끝)
        static bool NearAt((double X, double Y) a, P2 b) => Math.Abs(a.X - b.X) <= 0.5 && Math.Abs(a.Y - b.Y) <= 0.5;      // HydroEdits.Apply 와 같은 허용차
        var whole = new List<(HydroEdits.PipeEdit E, RawPipe Owner, string Src, bool OwnEnds)>();
        foreach (string src in jobs.Select(j => "DWG:" + j.H).Distinct().Concat(shpSrc))
        {
            if (!groups.TryGetValue(src, out var all)) continue;
            var le = lineEnds[src];
            foreach (var q in all)
            {
                if (q.Kind.Length > 0 || q.Uid.Length == 0 || !p.Edits.Pipes.TryGetValue(p.Names.Of("P" + q.Uid), out var e) || HydroEdits.ParseAt(e.At) is not { Count: 2 } a2) continue;
                bool Same(P2 a, P2 b) => NearAt(a2[0], a) && NearAt(a2[1], b) || NearAt(a2[0], b) && NearAt(a2[1], a);
                bool ownEnds = Same(q.Pts[0], q.Pts[^1]);
                if (ownEnds && splitSet.Contains(q) || !ownEnds && le.Count == 2 && Same(le[0], le[1])) whole.Add((e, q, src, ownEnds));
            }
        }
        // 관 자료 나누기 — ★[검토 1205 보통 2 · 낮음 L2] 뒤 토막의 번호 = Join 이 그 토막을 나눌 모든 자리(도면 분기 · 신설 노선 끝 · 선 끝 곁 · 잠긴 레이어 ·
        //   앞서 못 자른 자리)의 차례에서 매긴 번호(NetRepair.JoinPlan — Join ② 와 같은 코드 · 같은 번호 책 TailBook) → 몇 자리만 잘라도 다음 관망의 이름 = 안 자른 관망의 이름
        //   (전: 자르는 자리만의 차례로 매겨 이름이 바뀌거나 서로 바뀜 · 꼬리 번호 규칙도 Join 과 따로 복사해 씀)
        p.Options.SplitStored = true;      // 자동 분할 켬에서만 부름(부르는 쪽이 곧이어 같은 값으로 둠) — Join 이 저장 관끼리도 나누는 셈
        var (plan, book) = NetRepair.JoinPlan(stored, p.IncludeRoutes ? HydroOps.RoutePipes(db) : new List<RawPipe>(), p.Options);
        var held = new HashSet<string>(p.Pipes.Where(p.Held).Select(q => q.Uid).Where(u => u.Length > 0));      // 해석에서 빼 둔 급수관의 번호도 피함(전과 같이)
        foreach (string u in held) book.Take(u);
        var index = new Dictionary<RawPipe, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < pipes.Count; i++) if (splitSet.Contains(pipes[i])) index[pipes[i]] = i;
        var tailsOf = new Dictionary<RawPipe, List<RawPipe>>(ReferenceEqualityComparer.Instance);
        var tailOfJob = new Dictionary<(string H, P2 At), RawPipe>();      // 자를 일 → 그 자리에서 나눈 뒤 토막(캐드 선을 못 자르면 다시 붙임 — 낮음 L4)
        var lenBad = new HashSet<(string H, P2 At)>();      // ★[검토 1205 L-a] 숫자로 못 읽어 못 나눈 길이 칸(관 자료 «DBF:» · OD)이 있는 자리
        var odNotes = new List<string>();
        var shpOld = new Dictionary<RawPipe, List<P2>>(ReferenceEqualityComparer.Instance);
        int shpLenBad = 0;      // 나누기 전 모양(모형의 선을 찾는 데 씀)
        foreach (var grp in splits.GroupBy(s => s.Piece, ReferenceEqualityComparer.Instance))
        {
            var q = (RawPipe)grp.Key!;
            if (!index.TryGetValue(q, out int idx)) continue;
            bool isShp = !q.Source.StartsWith("DWG:", StringComparison.Ordinal);
            string src = isShp ? "#" + idx.ToString(CultureInfo.InvariantCulture) : q.Source;
            string jk = isShp ? src : src[4..];
            if (isShp) shpOld[q] = q.Pts.ToList();
            var marks = plan.TryGetValue(idx, out var pl) ? pl : null;
            var order = grp.Select(s => s.At).OrderByDescending(a => Along(q.Pts, a)).ToList();
            var tails = tailsOf[q] = new List<RawPipe>();
            foreach (var at in order)
            {
                string? name = null;
                if (q.Uid.Length > 0)
                {
                    double best = tol;
                    if (marks != null) foreach (var (mAt, mName) in marks) if (mName != null && Dist(mAt, at) <= best) { best = Dist(mAt, at); name = mName; }
                    if (name == null || held.Contains(name)) name = book.Names(q, 1)![0];      // Join 이 안 나눌 자리(드묾) — 겹치지 않는 다음 번호
                }
                if (NetRepair.SplitAt(stored, idx, at, p.Options.Tol, name))
                {
                    var tail = pipes[^1];
                    if (HydroOps.SplitProps(q, tail, withSig: true) > 0) { if (isShp) shpLenBad++; else lenBad.Add((jk, at)); }      // 원본 속성(길이 칸은 비율로) · 모양 지문도(선을 못 잘라도 지문이 빠지지 않게 — 검토 1205 낮음)
                    if (groups.TryGetValue(src, out var fam)) fam.Add(tail);
                    tails.Add(tail);
                    tailOfJob[(jk, at)] = tail;
                }
            }
            if (isShp && tails.Count == 0) shpOld.Remove(q);      // 실제로 안 나뉨 — 알림 · 모형 선 바꾸기에서 뺌
        }
        // 자른 뒤(같은 트랜잭션 안): 통째의 관 값 → 그 토막은 제 값으로(새 양 끝) · 그 값이 덮던 자리의 다른 관 토막(값이 없는 것 — 선 전체 값이면 같은 선의 모든 토막 ·
        //   토막 값이면 거기서 나온 뒤 토막만 · 검토 1205 N2)에도 ·
        //   ★[검토 1205 보통 5] 넣은 길이는 나뉜 토막에 자리 비율로(전: 말없이 지움 — 관 위 넣기의 절점과 같게 400 → 100 + 300) · 관 자료 저장(실패하면 예외 — 자른 것도 버림)
        var lenNotes = new List<string>();
        var notes = new List<string>();
        var failed = new List<(string H, P2 At)>();
        int rejoined = 0;
        // ★[검토 1205 낮음 L4] 캐드 선을 못 자른 자리는 관 자료 나눔도 되돌린다 — 그 뒤 토막을 앞 이웃 토막에 다시 붙임(관망은 Join 이 지금처럼 그 자리에서 나눔 = 가상 나눔)
        //   (전: 관 자료는 나뉜 채 저장 → 그 가지를 지워도 관 둘 · 절점 하나가 영구히 남았다)
        bool Rejoin(RawPipe a, RawPipe t)
        {
            if (a.Kind.Length > 0 || t.Kind.Length > 0 || a.Pts.Count < 2 || t.Pts.Count < 2 || Dist(a.Pts[^1], t.Pts[0]) > tol) return false;
            var pts = a.Pts.Take(a.Pts.Count - 1).ToList();
            P2 m = a.Pts[^1], before = pts[^1], next = t.Pts[1];
            double vx = next.X - before.X, vy = next.Y - before.Y, l = Math.Sqrt(vx * vx + vy * vy);
            if (l < 1e-9 || Math.Abs((m.X - before.X) * vy - (m.Y - before.Y) * vx) / l > 1e-6) pts.Add(m);      // 나눈 자리 점은 꺾인 곳일 때만 남김
            pts.AddRange(t.Pts.Skip(1));
            a.Pts = pts;
            if (a.Len is double la && t.Len is double lt) a.Len = la + lt;
            a.ZTo = t.ZTo;
            a.Props = new Dictionary<string, string>(a.Props);
            // 길이 칸 = 두 몫의 합(나눌 때 앞 = 비율 · 뒤 = 나머지였으니 원래 값 그대로)
            // ★[검토 1205 F2] 단위가 붙은 글(«60 m» + «60 m» = «120 m»)도 — 전: 숫자만 읽어 단위 글은 앞 몫(절반)으로 남았다(PipeWords.TryAddLen — 나눌 때 TrySplitLen 과 짝)
            foreach (var (k, v) in t.Props)
                if (k.StartsWith("DBF:", StringComparison.Ordinal) && DH.Pipe.Core.Model.PipeWords.IsLen(k[4..]) && a.Props.TryGetValue(k, out string? av)
                    && DH.Pipe.Core.Model.PipeWords.TryAddLen(av, v, out string sum))
                    a.Props[k] = sum;
            return true;
        }
        void Finish()
        {
            var undo = new HashSet<RawPipe>(failed.Where(tailOfJob.ContainsKey).Select(j => tailOfJob[j]), ReferenceEqualityComparer.Instance);
            if (undo.Count > 0)
            {
                var gone = new HashSet<RawPipe>(ReferenceEqualityComparer.Instance);
                foreach (var (q, tl) in tailsOf)
                {
                    var front = q;      // 시점 쪽부터(만든 차례의 거꾸로) — 뒤 토막의 앞 이웃
                    for (int i = tl.Count - 1; i >= 0; i--)
                    {
                        if (undo.Contains(tl[i]) && Rejoin(front, tl[i])) { gone.Add(tl[i]); tl.RemoveAt(i); }
                        else front = tl[i];
                    }
                }
                pipes.RemoveAll(gone.Contains);
                foreach (string h in failed.Select(j => j.H).Distinct()) if (groups.TryGetValue("DWG:" + h, out var fam)) fam.RemoveAll(gone.Contains);
                rejoined = gone.Count;
            }
            var used = LinkNames(p)();
            foreach (var (e, owner, src, ownEnds) in whole)
            {
                double? len = e.Length;
                e.Length = null;
                e.At = HydroEdits.AtText((owner.Pts[0].X, owner.Pts[0].Y), (owner.Pts[^1].X, owner.Pts[^1].Y));
                e.Src = owner.Source;
                var holders = new List<(RawPipe Q, HydroEdits.PipeEdit E)> { (owner, e) };
                var mineTails = tailsOf.TryGetValue(owner, out var tl) ? new HashSet<RawPipe>(tl, ReferenceEqualityComparer.Instance) : null;
                double fixedLen = 0;      // 그 값이 덮던 자리의 토막 가운데 제 값이 있는 것의 길이(넣은 길이 · 없으면 관 길이)
                foreach (var q in groups[src])
                {
                    if (q.Kind.Length > 0 || ReferenceEquals(q, owner) || q.Uid.Length == 0) continue;
                    // ★[검토 1205 N2] 토막 값(양 끝 = 그 토막)은 그 토막과 거기서 나온 뒤 토막에만 — 같은 선의 다른 토막(자동 보정이 나눈 것)에는 안 간다
                    //   (HydroEdits.Apply 와 같은 규칙 · 전: 값이 없는 형제 토막에 모두 복사 — A 의 관경 300 이 A 를 자르자 B 에도)
                    bool covers = !ownEnds || mineTails?.Contains(q) == true;
                    if (!covers) continue;
                    string nm = p.Names.Ensure("P" + q.Uid, 3, used);
                    if (p.Edits.Pipes.TryGetValue(nm, out var own)) { fixedLen += own.Length is double ol && ol > 0 ? ol : q.HydLength; continue; }
                    var c = new HydroEdits.PipeEdit
                    {
                        DiaMm = e.DiaMm, Rough = e.Rough, Loss = e.Loss, Status = e.Status, Description = e.Description, Tag = e.Tag, Extra = new Dictionary<string, string>(e.Extra),
                        At = HydroEdits.AtText((q.Pts[0].X, q.Pts[0].Y), (q.Pts[^1].X, q.Pts[^1].Y)), Src = q.Source,
                    };
                    p.Edits.Pipes[nm] = c;
                    holders.Add((q, c));      // 길이를 나눠 받을 토막 = 그 값이 덮던 자리의 토막
                }
                if (len is not double L || L <= 0) continue;
                // ★[검토 1205 낮음 L9] 덮던 자리에 제 값이 있는 토막은 그 길이를 빼고 나머지를 비율로 → 덮던 자리 전체의 합 = 넣은 길이
                //   (전: 제 값의 토막을 뺀 채 넣은 길이째 나눠 합이 넣은 길이보다 컸다) · 제 값의 토막이 이미 더 길면(드묾) 전처럼 넣은 길이째
                double share = L - fixedLen > 0 ? L - fixedLen : L;
                double sum = holders.Sum(x => x.Q.Length);
                if (sum <= 0) { e.Length = share; continue; }
                decimal rest = (decimal)share;
                for (int i = 0; i < holders.Count; i++)      // 합 = 몫(앞 = 비율 · 마지막 토막 = 나머지 — PipeWords.SplitLen)
                {
                    double ql = holders[i].Q.Length;
                    var (fv, rv) = i + 1 < holders.Count ? DH.Pipe.Core.Model.PipeWords.SplitLen(rest, ql / sum) : (rest, 0m);
                    holders[i].E.Length = (double)fv; rest = rv; sum -= ql;
                }
                lenNotes.Add($"{p.Names.Of("P" + owner.Uid)} {L:0.###} m → " + string.Join(" + ", holders.Select(x => $"{x.E.Length:0.###}")));
            }
            p.TakePipes(stored);
            HydroOps.Save(db, p, rethrow: true);
        }
        long findMs = sw.ElapsedMilliseconds;
        var done = CutLines(db, p, pipes, jobs, notes, failed, Finish, odNotes, lenBad);
        LastCutStat = (findMs, sw.ElapsedMilliseconds - findMs, jobs.Count);
        PipeLog.Line($"[EPANET 도킹] 분기 자리 캐드 선 자르기 — 자를 곳 {jobs.Count:N0} · 찾기 {findMs} ms · 자르기(도면 선 · 관 자료 저장) {LastCutStat.CutMs} ms");
        foreach (var (h, at) in failed)
        {
            if (!_cutFail.TryGetValue(h, out var fl)) _cutFail[h] = fl = new();
            fl.Add((at, SigOf(h)));
        }
        if (lenNotes.Count > 0)
        {
            logs.Add($"통째의 관에 넣은 길이 {lenNotes.Count}개를 나뉜 토막에 자리 비율로 나눔");
            PipeLog.Line("[EPANET 도킹] 통째의 관에 넣은 길이를 나뉜 토막에 자리 비율로 나눔 — " + string.Join(" · ", lenNotes.Take(10)));
        }
        int lines = done.Distinct().Count();
        if (notes.Count > 0) logs.Add($"분기 자리 {notes.Count}곳은 캐드 선을 못 자름(관망만 나눔 · 실사용 기록)");
        if (rejoined > 0) PipeLog.Line($"[EPANET 도킹] 캐드 선을 못 자른 분기 자리 {rejoined}곳은 관 자료 나눔도 되돌림(관망만 나눔 — 가지를 지우면 관 하나로)");
        // ★[검토 1205 L-a] 자른 뒤 OD 옮기기 · 길이 칸 — 실패 · 못 나눔은 알림 띠에도(전: 실사용 기록에만)
        int badLen = lenBad.Count(j => done.Contains(j.H));
        if (badLen > 0)
        {
            odNotes.Add($"길이 칸이 숫자가 아니라 못 나눈 자리 {badLen}곳(두 선 모두 원래 값 — 고칠 것)");
            PipeLog.Line("[EPANET 도킹] 길이 칸 못 나눔(숫자가 아님) — " + string.Join(", ", lenBad.Select(j => j.H).Distinct().Take(10)));
        }
        string cutNote = lines > 0 ? $"캐드 선 {lines}개를 분기 자리에서 자름" + (done.Count > lines ? $"({done.Count}곳)" : "") : "";
        if (shpOld.Count > 0)
        {
            cutNote += (cutNote.Length > 0 ? " · " : "") + $"SHP 관 {shpOld.Count}개를 분기 자리에서 나눔" + (shpLenBad > 0 ? $" · ⚠ 길이 칸이 숫자가 아니라 못 나눈 자리 {shpLenBad}곳" : "");
            PipeLog.Line($"[EPANET 도킹] SHP 관 {shpOld.Count:N0}개를 분기 자리에서 나눔(관 자료) — 모형 선은 보낸 뒤 관망대로 맞춤");
        }
        if (odNotes.Count > 0) cutNote += (cutNote.Length > 0 ? " · " : "") + "⚠ " + string.Join(" · ", odNotes);
        return (cutNote, string.Join(" · ", logs));
    }

    // ───────────────────────────────────────────────────────── ③ 결과 받기
    internal sealed record Received(int Changed, int Added, int Removed, int Pipes, int Nodes, int Bad, string Units, string Note);

    /// <summary>
    /// EPANET 에서 고친 값(관경 · 조도 · 부손실 · 상태 · 길이 · 표고 · 수요 · 배수지 수두 · 탱크 값 · 밸브 · 펌프 값 · 곡선)을 관 자료 p 로 — 해석 받기(Apply) · 고칠 때마다 받기(Pull)가 같이 쓴다.
    /// 저장은 부르는 쪽이. 자리 지문 = 받은 INP 의 자리(지도가 있으면 — EPANET 에서 옮긴 자리 · ★JACK 1206 양방향) · 없으면 보낸 짝 표의 자리.
    /// <paramref name="reshaped"/> = EPANET 에서 모양이 바뀐 관(옮긴 절점에 닿음 · 꺾인 점 · 끝 절점) — 그 관의 길이만 안 받는다(EPANET 의 자동 길이 — 길이는 새 모양에서).
    /// <paramref name="srcOf"/> = 짝 표의 배수지 · 탱크 절점 → 그 공급 점(받기 전에 잡아 둔 것).
    /// </summary>
    private static (int Applied, int LostHead, EpaDockInp.Changes Ch, EpaDockInp.ExtraTarget Xt) TakeEdits(HydroProject p, EpaDockInp.Data back, HashSet<string>? reshaped, Dictionary<string, RawSource> srcOf)
    {
        var ch = EpaDockInp.Diff(Sent!, back);
        int applied = 0;
        string EndsOf(string id)
        {
            if (back.Ends.TryGetValue(id, out var e) && back.Coords.TryGetValue(e.N1, out var a) && back.Coords.TryGetValue(e.N2, out var b)) return HydroEdits.AtText((a.X, a.Y), (b.X, b.Y));
            return _links.TryGetValue(id, out var l) && l.Pts.Count >= 2 ? HydroEdits.AtText((l.Pts[0][0], l.Pts[0][1]), (l.Pts[^1][0], l.Pts[^1][1])) : "";
        }
        string AtOf(string id) => back.Coords.TryGetValue(id, out var q) ? HydroEdits.AtText((q.X, q.Y)) : _nodes.TryGetValue(id, out var n) ? HydroEdits.AtText((n.X, n.Y)) : "";
        // ★[검토 1206 L1] 양쪽이 고친 값 — 캐드의 넣은 값(속성 창)이 보낸 값과 다르고(보낸 뒤 캐드에서 고침 · 아직 안 보냄) EPANET 도 다르게 고쳤으면
        //   이김 규칙은 그대로(EPANET 값) · «EPANET 값으로 덮음 — 캐드 값 …»으로 알림(줄 단위 합치기는 안 함)
        var clash = new List<string>();
        // ★[중간 점검 1209 독립 검토 L-13] 넣은 값의 자리 지문(At)을 글(==)로 견줘, 좌표 변환 · EPANET 의 자릿수 반올림으로 마지막 자리만 달라도 «다른 자리»가 되어
        //   양쪽이 고친 값 알림이 빠졌다 → 점으로 읽어 0.5 m 안(HydroEdits.Apply 와 같은 기준 · 관은 양 끝 방향 무관)이면 같은 자리
        static bool SameAt(string a, string b)
        {
            var pa = HydroEdits.ParseAt(a); var pb = HydroEdits.ParseAt(b);
            static bool Near((double X, double Y) u, (double X, double Y) v) => Math.Abs(u.X - v.X) <= 0.5 && Math.Abs(u.Y - v.Y) <= 0.5;
            if (pa.Count != pb.Count) return false;
            if (pa.Count == 1) return Near(pa[0], pb[0]);
            if (pa.Count == 2) return (Near(pa[0], pb[0]) && Near(pa[1], pb[1])) || (Near(pa[0], pb[1]) && Near(pa[1], pb[0]));
            return false;
        }
        void Clash(string what, double? cad, double sent, double? epa, double tol)
        {
            if (cad is double cv && epa is double ev && Math.Abs(cv - sent) > Math.Max(tol, Math.Abs(sent) * 1e-5) && Math.Abs(cv - ev) > Math.Max(tol, Math.Abs(ev) * 1e-5))
                clash.Add($"{what} 캐드 «{cv.ToString("0.######", CultureInfo.InvariantCulture)}» → EPANET «{ev.ToString("0.######", CultureInfo.InvariantCulture)}»");
        }
        foreach (var c in ch.Pipes)
        {
            bool skipLen = reshaped?.Contains(c.Id) == true;
            if (skipLen && c.Dia == null && c.Rough == null && c.Loss == null && c.Status == null) continue;      // 바뀐 것이 길이뿐(자동 길이) — 받을 값 없음
            if (p.Edits.Pipes.TryGetValue(c.Id, out var e0) && Sent!.Pipes.TryGetValue(c.Id, out var sp0) && (e0.At.Length == 0 || SameAt(e0.At, EndsOf(c.Id))))      // ★[독립 검토 L-13]
            {
                Clash($"관 {c.Id} 관경", e0.DiaMm, sp0.Dia, c.Dia, 0.005);
                if (!skipLen) Clash($"관 {c.Id} 길이", e0.Length, sp0.Length, c.Length, 0.005);
                Clash($"관 {c.Id} 조도", e0.Rough, sp0.Rough, c.Rough, 0.005);
                Clash($"관 {c.Id} 부손실", e0.Loss, sp0.Loss, c.Loss, 0.005);
            }
            if (!p.Edits.Pipes.TryGetValue(c.Id, out var e)) p.Edits.Pipes[c.Id] = e = new HydroEdits.PipeEdit();
            if (c.Dia is double d) e.DiaMm = d;
            if (c.Rough is double r) e.Rough = r;
            if (c.Loss is double l) e.Loss = l;
            if (c.Length is double len && !skipLen) e.Length = len;
            if (c.Status != null) e.Status = c.Status;
            e.At = EndsOf(c.Id);          // 자리 지문 — 설계 평면선을 고쳐 이름이 다른 관으로 옮겨 가면 붙지 않게
            if (_links.TryGetValue(c.Id, out var lk)) e.Src = lk.Src;      // 원본 — 끝이 옮겨져도 그 원본의 관이 하나뿐이면 같은 관으로(재검토 1204)
            applied++;
        }
        foreach (var c in ch.Junctions)
        {
            if (p.Edits.Nodes.TryGetValue(c.Id, out var n0) && Sent!.Junctions.TryGetValue(c.Id, out var sj0) && (n0.At.Length == 0 || SameAt(n0.At, AtOf(c.Id))))      // ★[독립 검토 L-13]
            {
                Clash($"절점 {c.Id} 표고", n0.Elev, sj0.Elev, c.Elev, 0.005);
                Clash($"절점 {c.Id} 수요", n0.Demand, sj0.Demand / HydroOptions.PerLps(Sent!.Units), c.Demand, 1e-7);      // L/s
            }
            if (!p.Edits.Nodes.TryGetValue(c.Id, out var e)) p.Edits.Nodes[c.Id] = e = new HydroEdits.NodeEdit();
            if (c.Elev is double z) e.Elev = z;
            if (c.Demand is double q) e.Demand = q;          // L/s(우리 자료의 단위)
            e.At = AtOf(c.Id);
            applied++;
        }
        int lostHead = 0;
        foreach (var (id, h) in ch.ReservoirHeads)
        {
            if (srcOf.TryGetValue(id, out var rs) && !rs.Tank) { rs.Head = h; applied++; }
            else lostHead++;
        }
        // ★[JACK 1206 «EPANET의 원래기능은 다되어야해»] 탱크 값([TANKS] — 바닥 표고 · 처음 · 가장 낮은 · 가장 높은 수위 · 지름 · 가장 작은 부피 · 부피 곡선 · 넘침) — 공급 점 자료에
        foreach (var (id, tp) in back.TankProps)
        {
            if (!Sent!.TankProps.TryGetValue(id, out var was)) continue;      // 새 탱크(모양 받기가 넣음)
            var changed = tp.Where(kv => !was.TryGetValue(kv.Key, out var v) || !SameVal(v, kv.Value)).ToList();
            var removed = was.Keys.Where(k => !tp.ContainsKey(k)).ToList();
            if (changed.Count + removed.Count == 0) continue;
            if (!srcOf.TryGetValue(id, out var rs) || !rs.Tank) { lostHead++; continue; }
            rs.Props = new Dictionary<string, string>(rs.Props);
            foreach (var (k, v) in changed) rs.Props[k] = v;
            foreach (string k in removed) rs.Props.Remove(k);
            rs.Head = rs.Level;
            applied++;
        }
        // ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 …»] 캐드가 넣은 밸브 · 펌프에 EPANET 속성 창에서 넣은 값 — 받지 않으면 다음 다시 보내기가 처음 값(PRV 0 · POWER 1)으로 덮는다.
        //   캐드 EPANET 모드의 속성 창과 같은 자리: Type · Setting · Status · Curve · Power · Speed … = 관 자료(RawPipe.Props) · 밸브 관경 = 관 자료 · 부손실 = 넣은 값.
        //   곡선은 EPANET 에서 더하거나 고친 것(펌프 곡선 C1 을 EPANET 에서 만들어 고르면 곡선도 함께 와야 다시 보낼 때 «곡선 없음»이 안 됨) · 지운 곡선은 안 받음
        int lostSpecial = 0;
        foreach (var c in ch.Specials)
        {
            var rp = p.RawOf(c.Id);
            if (rp == null || rp.Kind != c.Kind) { lostSpecial++; continue; }
            rp.Props = new Dictionary<string, string>(rp.Props);
            foreach (var (k, v) in c.Props) rp.Props[k] = v;
            if (c.Dia is double vd && vd > 0) rp.DiaMm = vd;
            if (c.Loss is double vl) { if (!p.Edits.Pipes.TryGetValue(c.Id, out var e)) p.Edits.Pipes[c.Id] = e = new HydroEdits.PipeEdit(); e.Loss = vl; }
            applied++;
        }
        foreach (var c in ch.Curves)
        {
            var hc = p.Curves.FirstOrDefault(q => q.Id == c.Id);
            if (hc == null) p.Curves.Add(hc = new HydroCurve { Id = c.Id, Type = c.Type });
            hc.Pts = c.Pts.Select(q => (double[])q.Clone()).ToList();
            applied++;
        }
        // ★[검토 1206 조건 2] 나머지 칸(옵션 · 시간 · 패턴 · 제어 · 규칙 · 수질 · 공급원 · 반응 · 에너지 · 방사 · 섞임 · 지도 글 · 절점의 패턴 열 · 새 절점의 그 밖 값) —
        //   EPANET 에서 고친 칸만 관 자료로(어느 쪽이 이기나 = EpaDockInp.TakeExtras) · 절점 = 탱크면 그 공급 점의 Props · 아니면 넣은 값(NodeEdit.Extra — 자리 지문) · 관 = 넣은 값(PipeEdit.Extra)
        var xt = new EpaDockInp.ExtraTarget
        {
            Options = p.Hydro, Patterns = p.Patterns, Controls = p.Controls, Rules = p.Rules,
            NodeProps = id =>
            {
                var rs = srcOf.TryGetValue(id, out var r0) ? r0 : back.Coords.TryGetValue(id, out var q0) ? p.Sources.FirstOrDefault(s0 => s0.Tank && s0.Label == id && Dist(s0.At, q0) <= 0.02) : null;
                if (rs is { Tank: true }) { rs.Props = new Dictionary<string, string>(rs.Props); return rs.Props; }
                if (!p.Edits.Nodes.TryGetValue(id, out var e)) p.Edits.Nodes[id] = e = new HydroEdits.NodeEdit { At = AtOf(id) };
                return e.Extra;
            },
            PipeProps = id =>
            {
                if (!back.Pipes.ContainsKey(id)) return null;
                if (!p.Edits.Pipes.TryGetValue(id, out var e)) { p.Edits.Pipes[id] = e = new HydroEdits.PipeEdit { At = EndsOf(id) }; if (_links.TryGetValue(id, out var lk)) e.Src = lk.Src; }
                return e.Extra;
            },
        };
        // ★[검토 1206 L1] 지금 캐드의 전체 칸(옵션 · 시간 · 패턴 · 제어 · 규칙)만 쓴 INP(넣기 전) — 양쪽이 고친 칸을 «EPANET 값으로 덮음»으로 알리려고
        //   ★[검토 1206 2차 M3] 절점 · 관 없이 만든 관망 — 제어 · 규칙을 거르지 않고 관 자료 그대로(보낼 때 뺀 줄도 «캐드 값»)
        //   ★[1207 P1] 보낼 때 뺀 줄(보낸 관망에 없는 이름의 제어 · 규칙)은 «캐드 값»에서도 뺀다 — 안 빼면 EPANET 이 제어를 고칠 때마다 «양쪽이 고친 칸» 헛알림.
        //   그리고 EPANET 의 글(뺀 줄이 없는 글)이 관 자료의 글을 바꿀 때 뺀 줄을 뒤에 다시 붙인다(선을 되살리면 다시 가게 — 관 자료에서 사라지지 않게)
        var sentN = new HashSet<string>(Sent!.NodeIds, StringComparer.Ordinal);
        var sentL = new HashSet<string>(Sent.LinkIds, StringComparer.Ordinal);
        var (cadC, cadR, _, _) = HydroControlRefs.KeepKnown(p.Controls, p.Rules, sentN, sentL);
        var (heldC, heldR) = HydroControlRefs.Unknown(p.Controls, p.Rules, sentN, sentL);
        string wasC = p.Controls ?? "", wasR = p.Rules ?? "";
        var now = EpaDockInp.Read(new HydroNet { Options = p.Hydro, Patterns = p.Patterns, Controls = cadC, Rules = cadR }.ToInp(allControls: true));
        int extra = EpaDockInp.TakeExtras(Sent!, back, xt, now);
        xt.Overwrote.InsertRange(0, clash);
        if (extra > 0)
        {
            p.Controls = (xt.Controls ?? "") != wasC ? HydroControlRefs.Rejoin(xt.Controls ?? "", heldC, rules: false) : xt.Controls;
            p.Rules = (xt.Rules ?? "") != wasR ? HydroControlRefs.Rejoin(xt.Rules ?? "", heldR, rules: true) : xt.Rules;
            if (heldC.Length + heldR.Length > 0 && ((xt.Controls ?? "") != wasC || (xt.Rules ?? "") != wasR))
                PipeLog.Line("[EPANET 도킹] 받기 — 보낼 때 뺀 제어 · 규칙(관망에 없는 이름)을 받은 글 뒤에 다시 붙임(관 자료에 남김)");
            if (xt.Labels != null) p.Labels = xt.Labels.Select(LabelOf).OfType<EpaLabel>().ToList();
            applied += extra;
        }
        if (lostSpecial > 0) PipeLog.Line($"[EPANET 도킹] 밸브 · 펌프 {lostSpecial}개의 값은 관 자료에서 그 밸브 · 펌프를 못 찾아 안 받음 — " + string.Join(", ", ch.Specials.Select(c => c.Id).Take(10)));
        if (xt.Lost.Count > 0) PipeLog.Line("[EPANET 도킹] 캐드에 칸이 없어 못 받음 — " + string.Join(", ", xt.Lost.Take(20)));
        if (xt.Overwrote.Count > 0) PipeLog.Line("[EPANET 도킹] 양쪽이 고친 칸 → EPANET 값으로 덮음 — " + string.Join(" · ", xt.Overwrote));
        return (applied, lostHead, ch, xt);
    }

    /// <summary>★[검토 1206 M3 · L1] 받은 알림에 더할 글 — 못 받은 칸(칸 이름 · 수) · 수요 범주 여럿 · 양쪽이 고쳐 EPANET 값으로 덮은 칸.</summary>
    /// <param name="was">★[검토 1206 N5] 이 받기 바로 전에 EPANET 이 가진 것(앞 EXPORT · 보낸 것) — 알림 전용 칸(설명 · 꼬리표 · 수요 범주)은 그것과 같으면 안 알림
    /// (EPANET 이 설명 · 범주를 들고 있는 동안 값 하나를 고칠 때마다 같은 «못 받음» · «⚠ 수요 범주»가 붙지 않게). null = 늘 알림(해석 받기).</param>
    private static List<string> TakeNotes(EpaDockInp.ExtraTarget? xt, EpaDockInp.Data back, EpaDockInp.Data? was = null)
    {
        bool Told(string k) => was != null && EpaDockInp.NoteOnly(k) && was.Extras.TryGetValue(k, out var w) && back.Extras.TryGetValue(k, out var v) && v == w;
        var res = new List<string>();
        if (xt != null)
        {
            var lost = xt.Lost.Where(k => !k.StartsWith("DEMANDS|", StringComparison.Ordinal) && !Told(k)).ToList();
            if (lost.Count > 0) res.Add($"못 받음 {lost.Count}({EpaDockInp.LostText(lost)} — 캐드에 칸이 없음 · 다음 보내기에 EPANET 에서도 없어짐)");
            if (xt.Overwrote.Count > 0) res.Add("EPANET 값으로 덮음 — " + string.Join(" · ", xt.Overwrote.Take(4)) + (xt.Overwrote.Count > 4 ? $" 외 {xt.Overwrote.Count - 4}" : ""));
        }
        var multi = back.MultiDemand.Where(id => !Told("DEMANDS|" + id)).ToList();
        if (multi.Count > 0) res.Add($"⚠ 수요 범주가 여럿인 절점 {multi.Count}곳({string.Join(", ", multi.Take(3))}{(multi.Count > 3 ? " …" : "")}) — 기본 수요의 합만 받음(범주 · 범주별 패턴은 못 받음)");
        return res;
    }

    /// <summary>★[검토 1206 M4] 받은 관망에서 양 끝 자리가 이 저장 관 토막의 양 끝과 같은 관(방향 무관)의 길이 — 없으면 null.</summary>
    private static double? EpaLenOf(EpaDockInp.Data b, RawPipe r, double tol)
    {
        if (r.Pts.Count < 2) return null;
        P2 s = r.Pts[0], e = r.Pts[^1];
        foreach (var (id, en) in b.Ends)
            if (b.Pipes.TryGetValue(id, out var bp) && b.Coords.TryGetValue(en.N1, out var c1) && b.Coords.TryGetValue(en.N2, out var c2)
                && (Dist(c1, s) <= tol && Dist(c2, e) <= tol || Dist(c2, s) <= tol && Dist(c1, e) <= tol)) return bp.Length;
        return null;
    }

    /// <summary>[LABELS] 줄(«X Y "글" 기준») → 지도 위 글. 못 읽으면 null.</summary>
    private static EpaLabel? LabelOf(string line)
    {
        var m = System.Text.RegularExpressions.Regex.Match(line, "^\\s*(\\S+)\\s+(\\S+)\\s+\"([^\"]*)\"\\s*(\\S*)");
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) || !double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return null;
        return new EpaLabel { X = x, Y = y, Text = m.Groups[3].Value, Anchor = m.Groups[4].Value };
    }

    /// <summary>탱크 칸 값이 같은가 — 숫자면 숫자로(«3» = «3.00») · 아니면 글(큰 · 작은 글자 무관).</summary>
    private static bool SameVal(string a, string b)
    {
        if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return Math.Abs(x - y) <= 1e-9 * Math.Max(1, Math.Abs(x));
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// EPANET 이 해석 때 쓴 INP(글) · 이진 결과 파일 → 고친 값을 우리 자료(Edits)로 · 결과를 도면에. 명령 안(DHEPADOCKAPPLY)에서 부른다.
    /// 보낸 관망의 표식이 다르면 받지 않는다(예외).
    /// ★[JACK 1206 양방향] 해석 INP 에는 자리(지도)가 없다 — 관 · 절점이 보낸 것과 다르면(EPANET 에서 더하거나 지우거나 이름을 바꿈) 값은 여기서 받지 않고
    ///   곧 올 «고친 것 받기»(EXPORTED — 지도가 든 INP)가 모양과 함께 받는다(기준 Sent 도 그대로).
    /// </summary>
    internal static Received Apply(Document doc, string backInp, string outPath)
    {
        if (Sent == null || Cur == null) throw new InvalidOperationException("연동 중인 INP 없음 → [INP 생성]부터");
        string token = EpaDockInp.TokenOf(backInp);
        if (token != Cur.Token) throw new InvalidOperationException(token.Length == 0 ? "보낸 관망이 아닌 해석(표식 없음) — 안 받음" : "앞서 보낸 다른 관망의 해석 — 안 받음([다시 보내기] 뒤 다시 Run)");
        var db = doc.Database;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var back = EpaDockInp.Read(backInp);
        long tDiff = sw.ElapsedMilliseconds; sw.Restart();
        var cad = _cadSent ?? Sent;
        bool same = new HashSet<string>(back.NodeIds).SetEquals(cad.NodeIds) && new HashSet<string>(back.LinkIds).SetEquals(cad.LinkIds);
        var p = HydroOps.Load(db);
        int applied = 0, lostHead = 0;
        var ch = new EpaDockInp.Changes();
        EpaDockInp.ExtraTarget? xr = null;
        string saveFail = "";
        if (same)
        {
            (applied, lostHead, ch, xr) = TakeEdits(p, back, null, SourcesOf(p));
            // ★[중간 점검 1209] 저장 실패를 삼킨 채 기준(Sent)을 back 으로 옮겨, 관 자료에 못 넣은 EPANET 고침을 다음 보내기가 말없이 덮었다 —
            //   실패하면 기준을 그대로 두고(다음 받기가 같은 고침을 다시 견줌) 알림에 적는다. 결과 그리기는 그대로.
            bool kept = true;
            if (applied > 0)
                try { HydroOps.Save(db, p, rethrow: true); }
                catch (System.Exception ex) { kept = false; saveFail = $" · ⚠ EPANET 에서 고친 값 {applied}개를 관 자료에 저장 못 함({ex.Message}) — 캐드에서 다시 보내면 그 값이 덮임"; applied = 0; }
            if (kept) Sent = back;      // 다음 견주기(값)의 기준 = 지금 EPANET
        }
        else ch = EpaDockInp.Diff(Sent, back);      // 더하고 지운 수만(알림)
        var res = EpaDockInp.Result(back, outPath);
        if (!res.Ok) throw new InvalidOperationException("EPANET 결과를 못 읽음 — " + res.Error);
        var (worst, periods) = EpaDockInp.Worst(back, res, p.Criteria);
        var verdicts = EpaDockInp.Judge(back, worst, p.Criteria);
        long tJudge = sw.ElapsedMilliseconds; sw.Restart();
        int drawn = DrawResults(doc, back, worst, verdicts);
        long tDraw = sw.ElapsedMilliseconds;
        OdResults(doc, back, worst);      // ★[JACK 1205] 연동 중 적어 둔 OD 줄에 해석 결과 · EPANET 이 쓴 값
        OdSnap();
        int bad = verdicts.Count(v => !v.Ok);
        string note = $"관 {back.Pipes.Count:N0} · 절점 {back.Junctions.Count:N0} · 부적합 {bad:N0}" + (applied > 0 ? $" · EPANET 에서 고친 값 {applied}개 받음" : "") + saveFail
            + (lostHead > 0 ? $" · 배수지 · 탱크 값 {lostHead}개는 공급 점을 못 찾아 안 받음" : "")
            + string.Concat(TakeNotes(xr, back).Select(x => " · " + x))
            + (same ? "" : " · EPANET 에서 더하거나 지우거나 이름을 바꾼 관망 — 값은 고친 것 받기가 모양과 함께 받음")
            + (periods > 1 ? $" · 시간 모의 {periods}시각 — 가장 나쁜 값으로 판정" : "");
        LastNote = $"{DateTime.Now:HH:mm} 결과 반영 — " + note;
        PipeLog.Line("[EPANET 도킹] " + LastNote + $" · 걸린 시간: 받은 값 견주기 {tDiff} ms · 결과 읽기 · 판정 {tJudge} ms · 그리기 {tDraw} ms(객체 {drawn:N0})");
        return new Received(applied, ch.Added.Count, ch.Removed.Count, back.Pipes.Count, back.Junctions.Count, bad, back.Units, note);
    }

    /// <summary>
    /// 결과를 도면에: 관 = 판정 색(적합 초록 · 부적합 빨강 · 결과 없음 회색)의 굵은 선 + «관경 · 유량 · 유속», 절점 = 동그라미 + «수압». 전에 그린 것은 지우고.
    /// 큰 관망(관 3,000 넘게)은 부적합인 것만 글을 단다(객체가 너무 많아지지 않게 — 검토 1204).
    /// </summary>
    internal static int DrawResults(Document doc, EpaDockInp.Data net, HydroResult res, List<HydroCriteria.Verdict> verdicts)
    {
        // ★[JACK 1206] 그리는 동안 생긴 선은 새 관으로 안 받음(관망 레이어가 아닌 새 선 받기)
        OwnDraw = true;
        try { return DrawResultsNow(doc, net, res, verdicts); }
        finally { OwnDraw = false; }
    }

    private static int DrawResultsNow(Document doc, EpaDockInp.Data net, HydroResult res, List<HydroCriteria.Verdict> verdicts)
    {
        if (Cur == null) return 0;
        var db = doc.Database;
        var ok = verdicts.Where(v => v.Ok).Select(v => (v.IsPipe ? "L:" : "N:") + v.Id).ToHashSet();
        var bad = verdicts.Where(v => !v.Ok && v.Why != "결과 없음").Select(v => (v.IsPipe ? "L:" : "N:") + v.Id).ToHashSet();
        bool big = Cur.Links.Count > 3000;
        // 글 크기 = 관망 크기에 맞춤(대각선의 1/300 · 0.3 ~ 6 m)
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var n in Cur.Nodes) { x0 = Math.Min(x0, n.X); y0 = Math.Min(y0, n.Y); x1 = Math.Max(x1, n.X); y1 = Math.Max(y1, n.Y); }
        double diag = x1 > x0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        double h = Math.Clamp(diag / 300, 0.3, 6);
        string units = net.Units;
        int count = 0;
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(XApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = XApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId lp = CivilUtil.EnsureLayer(db, tr, LPipe, 3), ln = CivilUtil.EnsureLayer(db, tr, LNode, 3), lt = CivilUtil.EnsureLayer(db, tr, LText, 7);
        ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
        var ids = new ObjectIdCollection();
        void Put(Entity e, ObjectId layer, short color, string tag)
        {
            e.LayerId = layer; e.ColorIndex = color;
            ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true);
            if (tag.Length > 0) using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, XApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag))) e.XData = rb;
            count++;
        }
        // ★[JACK 1207 «결과색 글그리기는 EPANET처럼 — 브라우저 창의 노드와 링크 … 해당하는 걸로 맞추면 똑같이 뜨게»]
        //   색 = 고른 보기 항목(Nodes · Links)의 값을 범례 구간 넷으로 나눈 다섯 색(파랑 · 청록 · 초록 · 노랑 · 빨강 — EPANET 지도와 같음) · 값이 없으면 회색.
        //   글은 처음 값 = 없음(EPANET 의 Map Options › Notation 처럼 «값 표시»를 켰을 때만) · 선은 가늘게. 판정(기준 넘는 곳)은 칸의 목록에.
        var proj = HydroOps.Peek(db);
        var (nView, lView) = EpaDockTools.ViewsOf(proj);
        double[] nBr = proj.LegendOf(true, nView), lBr = proj.LegendOf(false, lView);
        bool nText = proj.Map.NodeValues, lText = proj.Map.LinkValues;
        short Ramp(double v, double[] br) { int k = 0; while (k < br.Length && v >= br[k]) k++; return new short[] { 5, 4, 3, 2, 1 }[Math.Min(k, 4)]; }
        double? NodeVal(string id) => EpaDockTools.NodeValue(net, res, id, nView);
        double? LinkVal(string id) => EpaDockTools.LinkValue(net, res, id, lView);
        void Text(P2 at, double ang, string s, short color, string tag)
        {
            // 거꾸로 읽히지 않게(90° ~ 270° 는 뒤집음)
            double a = ang;
            while (a > Math.PI / 2) a -= Math.PI;
            while (a < -Math.PI / 2) a += Math.PI;
            var ap = new Point3d(at.X - Math.Sin(a) * h * 0.4, at.Y + Math.Cos(a) * h * 0.4, 0);
            var t = new DBText { TextString = s, Height = h, TextStyleId = style, Rotation = a, Position = ap, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextBottom, AlignmentPoint = ap };
            Put(t, lt, color, tag);
            try { t.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 가운데 맞춤 글은 도면에 넣은 뒤 자리를 다시 셈
        }
        foreach (var l in Cur.Links)
        {
            if (l.Pts.Count < 2) continue;
            string tag = "L:" + l.Id;
            double? lv = LinkVal(l.Id);
            short c = lv is double lvv ? Ramp(lvv, lBr) : (short)8;
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int k = 0; k < l.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(l.Pts[k][0], l.Pts[k][1]), 0, 0, 0);
            pl.ConstantWidth = h * 0.15;
            Put(pl, lp, c, tag);
            if (!lText || lv == null || (big && !bad.Contains(tag))) continue;
            // 글 자리 = 가장 긴 토막의 가운데
            int best = 0; double bl = -1;
            for (int k = 0; k + 1 < l.Pts.Count; k++) { double d = Dist(Pt(l.Pts[k]), Pt(l.Pts[k + 1])); if (d > bl) { bl = d; best = k; } }
            var a0 = Pt(l.Pts[best]); var a1 = Pt(l.Pts[best + 1]);
            var mid = new P2((a0.X + a1.X) / 2, (a0.Y + a1.Y) / 2);
            double ang = Math.Atan2(a1.Y - a0.Y, a1.X - a0.X);
            Text(mid, ang, lv.Value.ToString("#,0.##", CultureInfo.InvariantCulture), c, tag);
        }
        foreach (var n in Cur.Nodes)
        {
            string tag = "N:" + n.Id;
            bool src = n.Kind != "Junction";
            double? nv = NodeVal(n.Id);
            short c = nv is double nvv ? Ramp(nvv, nBr) : (short)8;
            if (src) Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, h * 0.9), ln, c, tag);      // 배수지 · 탱크 = 큰 동그라미
            else
            {
                // 접합점 = 채운 점(EPANET 지도의 절점처럼) — 반지름 r 인 원을 굵기 r 의 닫힌 호 둘로
                double r = h * 0.3;
                var dot = new Autodesk.AutoCAD.DatabaseServices.Polyline { Closed = true };
                dot.AddVertexAt(0, new Point2d(n.X - r / 2, n.Y), 1, r, r);
                dot.AddVertexAt(1, new Point2d(n.X + r / 2, n.Y), 1, r, r);
                Put(dot, ln, c, tag);
            }
            if (nText && nv != null && (!big || src || bad.Contains(tag)))
                Text(new P2(n.X + h * 1.2, n.Y - h * 1.6), 0, nv.Value.ToString("#,0.##", CultureInfo.InvariantCulture), c, tag);
        }
        if (ids.Count > 0) CivilUtil.MakeGroup(db, tr, Group, ids, "DH 관로 — EPANET 도킹 결과");
        tr.Commit();
        return count;
    }

    /// <summary>도면의 결과 그림을 지운다.</summary>
    internal static int ClearResults(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        int n = CivilUtil.EraseGroup(db, tr, Group);
        tr.Commit();
        return n;
    }

    // ───────────────────────────────────────────────────────── ② 고르기 잇기
    private static readonly List<Entity> _hl = new();
    private static Document? _hlDoc;
    /// <summary>다른 도면에 그려 둔 채 남은 강조 — 그 도면이 앞에 올 때 지운다(화면 그림은 그 도면의 것으로 지워야 함 — 재검토 1204).</summary>
    private static readonly List<(Document D, List<Entity> E)> _stale = new();
    /// <summary>닫힌 도면에 그렸던 화면 그림 — 지우지도 버리지도 않고 붙들어 둔다(위 DocumentToBeDestroyed).</summary>
    private static readonly List<Entity> _orphans = new();

    private static void EraseNow(List<Entity> list)
    {
        try
        {
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            foreach (var e in list) { try { tm.EraseTransient(e, new IntegerCollection()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } e.Dispose(); }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        list.Clear();
    }

    /// <summary>강조를 지운다 — 그린 도면이 앞이면 바로, 아니면 그 도면이 앞에 올 때.</summary>
    internal static void ClearHighlight()
    {
        if (_hl.Count == 0) return;
        if (_hlDoc != null && !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, _hlDoc)) { _stale.Add((_hlDoc, _hl.ToList())); _hl.Clear(); _hlDoc = null; return; }
        var d = _hlDoc;
        EraseNow(_hl);
        _hlDoc = null;
        try { d?.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // ★[JACK 1205 EPANET Esc → SEL NONE] 명령 밖(통로)에서 지워도 강조가 바로 사라지게(ClearMarks 와 같음)
    }

    /// <summary>앞 도면에 남은 옛 강조를 지운다(한가할 때).</summary>
    private static void EraseStale()
    {
        var act = AcadApp.DocumentManager.MdiActiveDocument;
        for (int i = _stale.Count - 1; i >= 0; i--) if (ReferenceEquals(_stale[i].D, act)) { EraseNow(_stale[i].E); _stale.RemoveAt(i); }
    }

    /// <summary>EPANET 에서 고른 것(속성 창 제목 «Junction 11» · «Pipe 110» …)을 도면에서 강조 — 화면 그림만(도면의 고르기는 그대로). 화면 밖이면 그쪽으로 옮긴다(한가할 때).</summary>
    /// <param name="pan">거짓 = 화면을 옮기지 않음(캐드에서 고른 것 — 이미 보고 있는 자리).</param>
    internal static void Highlight(string kind, string id, bool pan = true)
    {
        if (Doc == null || Cur == null || PipeLog.Headless) return;
        if (!Linked) return;      // ★[JACK 1207 «연동 중이 아닐 때는 관망해석에서 선택해도 주황색 · 노드 위치 표시는 없어야»] 연동을 껐으면 도면에 아무것도 안 그림
        if (!ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, Doc)) return;      // 다른 도면을 보는 중 — 그 도면에 그리지 않음(검토 1204)
        ClearHighlight();
        var pts = new List<P2>();
        bool node = kind is "Junction" or "Reservoir" or "Tank";
        if (node && _nodes.TryGetValue(id, out var n)) pts.Add(new P2(n.X, n.Y));
        else if (!node && _links.TryGetValue(id, out var l)) pts.AddRange(l.Pts.Select(Pt));
        // ★[검토 1211 ③] 새 선 어림의 임시 이름(~) — 짝 표에는 아직 없음 → EPANET 이 가진 관망(어림을 얹은 것)의 자리로 강조만(고르기 · 고침은 캐드에 안 들어감)
        else if (EpaDockDelta.IsTmp(id) && _epaHas is { } eh)
        {
            var d = eh.Data;
            if (node && d.Coords.TryGetValue(id, out var q)) pts.Add(q);
            else if (!node && d.Ends.TryGetValue(id, out var e) && d.Coords.TryGetValue(e.N1, out var a) && d.Coords.TryGetValue(e.N2, out var b))
            {
                pts.Add(a);
                if (d.Verts.TryGetValue(id, out var vs)) pts.AddRange(vs);
                pts.Add(b);
            }
        }
        if (pts.Count == 0) return;
        try
        {
            double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture);
            double w = Math.Max(view, 1) * 0.006;
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            Entity e;
            if (pts.Count == 1) e = new Circle(new Point3d(pts[0].X, pts[0].Y, 0), Vector3d.ZAxis, w * 2.2) { ColorIndex = 30 };
            else
            {
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { ColorIndex = 30, ConstantWidth = w };
                for (int k = 0; k < pts.Count; k++) pl.AddVertexAt(k, new Point2d(pts[k].X, pts[k].Y), 0, 0, 0);
                e = pl;
            }
            tm.AddTransient(e, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, 128, new IntegerCollection());
            _hl.Add(e); _hlDoc = Doc;
            _panTo = pan ? pts : null;
            Doc.Editor.UpdateScreen();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 강조 — " + ex.Message); }
    }

    private static List<P2>? _panTo;
    private static bool _selDirty, _applyAsked;
    private static DateTime _applyAt;
    private static string _lastSentSel = "";

    private static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        AcadApp.Idle += OnIdle;
        AcadApp.DocumentManager.DocumentToBeDestroyed += (_, e) =>
        {
            _watched.Remove(e.Document);
            // 닫히는 도면의 화면 그림은 건드리지 않는다(지우기 · 버리기 모두) — 놓아 두면 GC 가 다른 스레드에서 지우므로 붙들어 둔다(검토 1205 · 수가 적음)
            if (ReferenceEquals(e.Document, _hlDoc)) { _orphans.AddRange(_hl); _hl.Clear(); _hlDoc = null; }
            if (ReferenceEquals(e.Document, _marksDoc)) { _orphans.AddRange(_marks); _marks.Clear(); _marksDoc = null; }
            if (ReferenceEquals(e.Document, _tmpDoc)) { _orphans.AddRange(_tmp); _tmp.Clear(); _tmpDoc = null; }      // ★[JACK 1211] 새 선의 임시 절점 기호도 같은 규칙
            foreach (var x in _stale.Where(x => ReferenceEquals(x.D, e.Document))) _orphans.AddRange(x.E);
            _stale.RemoveAll(x => ReferenceEquals(x.D, e.Document));
            // ★[중간 점검 1209] 닫히는 도면의 Database 처리기를 db 가 살아 있는 지금 푼다(전: 안 풀어 다음 연동의 WatchDb 가 파괴된 Database 에 -= — 접근 위반)
            try { if (_watchDb != null && ReferenceEquals(_watchDb, e.Document.Database)) UnwatchDb(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (ReferenceEquals(e.Document, Doc)) { EpaDock.Close(); Forget(); }
        };
        foreach (Document d in AcadApp.DocumentManager) Watch(d);
        AcadApp.DocumentManager.DocumentCreated += (_, e) => Watch(e.Document);
    }

    private static readonly HashSet<Document> _watched = new();
    private static void Watch(Document d)
    {
        if (!_watched.Add(d)) return;
        try { d.ImpliedSelectionChanged += (_, _) => { if (ReferenceEquals(d, Doc)) _selDirty = true; }; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1205] 지도의 객체 자료 편집 명령이 끝나면 OD 를 모두 견줘 본다(연동 중)
        try { d.CommandEnded += (_, e) => { if (Linked && ReferenceEquals(d, Doc) && IsOdCommand(e.GlobalCommandName)) _odCheckAll = true; }; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1205 «도면상에 여러 표시가 있다가 하나를 수정하면 한번에 표시들이 다 사라져»] 명령이 끝나면(마침 · 취소 · 실패) 표시를 다시 그린다 —
        //   그 명령이 화면을 새로 그리며 화면 그림(transient)을 걷어 가도 남은 것이 되살아나게. 우리 연동 명령(DHEPADOCK…)은 끝에서 스스로 그림.
        void Again(CommandEventArgs e) { if (Linked && ReferenceEquals(d, Doc) && !e.GlobalCommandName.StartsWith("DHEPADOCK", StringComparison.OrdinalIgnoreCase)) _marksAgain = true; }
        try { d.CommandEnded += (_, e) => Again(e); d.CommandCancelled += (_, e) => Again(e); d.CommandFailed += (_, e) => Again(e); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1205 되돌리기] 되돌리기 뒤 첫 보내기는 분기 자리 캐드 선을 안 자름(위 AfterUndo) · ★[검토 1205 N1] 되돌리기가 실제로 바꿨을 때만 다시 보냄 —
        //   시작(BeforeUndo)부터 끝(마침 · 취소 · 실패)까지 선 사건을 모아 견줌
        try
        {
            d.CommandWillStart += (_, e) => BeforeUndo(d, e.GlobalCommandName);
            d.CommandEnded += (_, e) => AfterUndo(d, e.GlobalCommandName); d.CommandCancelled += (_, e) => AfterUndo(d, e.GlobalCommandName);
            d.CommandFailed += (_, e) => AfterUndo(d, e.GlobalCommandName);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[검토 1206 2차 N1] 편집 명령(JOIN · BREAK · EXPLODE …)이 지켜보던 선을 고치거나 지우며 만든 같은 레이어의 새 선 — 명령 끝에 후보로 · 넣은 값 물려받기
        try
        {
            d.CommandWillStart += (_, e) => CmdBegin(d, e.GlobalCommandName);
            d.CommandEnded += (_, e) => CmdEnd(d, e.GlobalCommandName); d.CommandCancelled += (_, e) => CmdEnd(d, e.GlobalCommandName);
            d.CommandFailed += (_, e) => CmdEnd(d, e.GlobalCommandName);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>한가할 때: EPANET 결과 받기(명령으로) · 화면 옮기기 · 도면에서 고른 관 → EPANET 찾기.</summary>
    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_stale.Count > 0) try { EraseStale(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var doc = Doc;
        if (doc == null) return;
        try
        {
            if (!ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return;
            bool quiet;
            try { quiet = doc.Editor.IsQuiescent; } catch { return; }
            if (!quiet) { _busyAt = DateTime.UtcNow; return; }      // ★[JACK 1211 즉각 반영 2단계] 명령 중 — 손을 뗀 때를 재는 기준(HandsOff)
            // ★[JACK 1211 즉각 반영 (다)] 받고 보내기까지 못 간 새 관(그 명령의 예외 — 드묾) — 모은 새 선으로 되돌림(실패와 같이 저절로 보내기는 막음 · 임시 기호는 남음)
            if (_take is { } lost) { _take = null; TakeBack(lost, hold: true, "보내기까지 못 감"); }
            if (_marksAgain) { _marksAgain = false; _tmpAgain = true; if (WarnLoose.Count + WarnTouch.Count > 0) DrawMarks(doc); }      // 명령 뒤 표시 · 임시 기호 다시 그리기(위 Watch)
            // ★[JACK 1208 작성기 = 띄운 채 쓰는 창] 작성기가 열린 동안 받기 · 반영 · 보내기는 미룬다(작성기가 쥔 자료를 닫을 때 저장 — 그사이 받은 것이 덮이지 않게). 닫으면 이어서
            //   [검토 1208 보통 3] 절점 기호 크기 맞춤은 자료를 안 건드린다 — 창을 둔 채 확대 · 축소해도 따라오게 미루지 않는다
            if (HydroStudio.IsOpen) { if (Linked && !_dotMoved && ReferenceEquals(doc, Doc)) EpaNodeDots.ResizeIfZoomed(doc); return; }
            // ③ EPANET 해석 결과 — 반영은 명령 안에서(되돌리기 · 문서 잠금이 한 묶음 — 검토 1204)
            if (EpaDock.HasRun)
            {
                // 보낸 명령이 묻히면(리본 매크로 ^C^C · 치던 글) 5초 뒤 다시 보낸다(재검토 1204)
                if (!_applyAsked || (DateTime.UtcNow - _applyAt).TotalSeconds > 5) { _applyAsked = true; _applyAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKAPPLY ", true, false, false); }
            }
            else _applyAsked = false;
            // ★[JACK 1207 «노드가 줌인아웃 상관없이 고정»] 확대 · 축소 뒤: 절점 기호를 지금 화면에 맞는 크기로(사람이 끈 기호를 넣기 전에는 기다림)
            if (Linked && !_dotMoved && ReferenceEquals(doc, Doc)) EpaNodeDots.ResizeIfZoomed(doc);
            // ★[JACK 1205] OD 를 고쳤는지 — 지도 명령이 끝났으면 전부 · 고르기가 바뀌었으면 앞서 고른 선(속성 창에서 고친 뒤 다른 것을 고르거나 Esc)
            if (Linked && _odCheckAll && _odNodeBase.Count > 0) _odNodeCheck = true;
            if (Linked && _odBase.Count > 0 && (_odCheckAll || (_selDirty && _selWatch.Count > 0)))
            {
                var hs = _odCheckAll ? _odBase.Keys.ToList() : _selWatch.ToList();
                if (_odCheckAll) _odNodeCheck = true;      // 지도(ADE · MAP) 명령 뒤 — 절점 OD 도 견준다(아래 NodeOdTouch)
                _odCheckAll = false;
                using (doc.LockDocument()) OdCheck(doc, hs);
            }
            // ★[JACK 1206 «새로 그린 선»] 관망 레이어가 아닌 레이어에 그린 새 선 — 끝이 관망에 닿았으면 새 선으로(아래 저절로 보내기가 받음 · 안 닿으면 버림)
            if (Linked && MaybePending && ReferenceEquals(doc, Doc) && TakeTouching(doc.Database) > 0) { _dirty = true; NewLineAt(); }
            // ★[JACK 1211 «즉각 되게» · 계획 2단계 «바로 보이기»] 새 선이 관망에 붙은 것을 알아챈 그 자리에서 양 끝에 임시 절점 기호(화면 그림 — 위 TmpRefresh)
            if (Linked && ReferenceEquals(doc, Doc)) TmpRefresh(doc);
            // ★[JACK 1211 «즉각» · 계획 v2 B ①] 그 새 선을 임시 이름 묶음으로 곧바로 EPANET 에(바뀐 것만 넣는 EPANET · 받는 중이 아닐 때) — 온전한 보내기는 손을 뗀 뒤
            if (Linked && ReferenceEquals(doc, Doc) && PendingNew > 0) SketchNew(doc);
            // ★[JACK 1205] EPANET 에서 고친 것(EXPORTED) — 먼저 받는다(받기 전에 캐드 모양을 다시 보내면 EPANET 에서 고친 것이 덮인다)
            if (_pullPath != null)
            {
                if (!_pullAsked || (DateTime.UtcNow - _pullAt).TotalSeconds > 5) { _pullAsked = true; _pullAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKPULL ", true, false, false); }
            }
            // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] EPANET 이 부탁한 관 위 넣기(ADDON) — EPANET 에서 고친 것을 다 받은 뒤(EXPORT 중이면 기다림) · 보낸 명령이 묻히면 5초 뒤 다시
            // ★[JACK 1207] 사람이 옮긴 절점 기호 — EPANET 고침을 다 받은 뒤에(받는 중 · 거절 중이면 기다림) · 보낸 명령이 묻히면 5초 뒤 다시
            else if (Linked && _dotMoved && ReferenceEquals(doc, Doc))
            {
                if (!ExportBusy && !_refused && (!_dotAsked || (DateTime.UtcNow - _dotAskAt).TotalSeconds > 5)) { _dotAsked = true; _dotAskAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKNODEMOVE ", true, false, false); }
            }
            else if (Linked && AddOnPending)
            {
                if (!ExportBusy && (!_addAsked || (DateTime.UtcNow - _addAt).TotalSeconds > 5)) { _addAsked = true; _addAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKADDON ", true, false, false); }
            }
            // 실시간 연동: 도면이 바뀌고 1초가 지났으면(명령이 끝나 한가함) EPANET 에 다시 적용 — 보낸 명령이 묻히면 5초 뒤 다시
            //   ★[검토 1206 칸 재검토] EPANET 에서 고친 것이 오는 중(CHANGED · RELOADNO 뒤)이면 기다림 — 받기 전에 보내면 EPANET 고침을 덮는다
            //   ★[검토 1206 N2] EXPORT 를 못 받은 뒤(SyncHeld)는 저절로 안 보냄 — 캐드에서 고치거나 [다시 보내기] · [해석 돌리기]로
            //   ★[JACK 1211 «연동 후 추가도 했는데 너무 느려 · 즉각적으로 반영이 안 되니 사용성이 떨어져»] 기다림 1초 → 0.3초(명령이 끝났는지는 위 IsQuiescent 가 이미 봄).
            //   잰 값(1211 11:03 · 관 8,664): 기다림 1.0 s + 자료 읽기 0.37 + 저장 0.40 + 관망 만들기 0.41 + 저장 0.35 + INP 0.15 + 절점 기호 0.38 ≈ 3.1 s(+ EPANET 다시 읽기)
            //   ★[JACK 1211 «사용자가 눈치 채지 않는 방법으로 업데이트» · 계획 2단계 «뒤에서 맞추기»] 언제 보낼지 = HandsOff(손을 뗀 사이 — 새 선이면 0.8초 · 그 밖 0.3초 ·
            //   마지막 명령 · 입력에서 · 마우스 단추 안 누름). 새 선은 그동안 임시 기호로 이미 보이고, 잇달아 그리면 멈췄을 때 모두 함께 한 번.
            else if (Linked && _dirty && !ExportBusy && !_refused && !SyncHeld && HandsOff() && (!_syncAsked || (DateTime.UtcNow - _syncAt).TotalSeconds > 5))
            {
                _syncAsked = true; _syncAt = DateTime.UtcNow;
                doc.SendStringToExecute("DHEPADOCKSYNC ", true, false, false);
            }
            // ② EPANET 에서 고른 것이 화면 밖이면 옮긴다(배율은 그대로)
            if (_panTo is { } pts)
            {
                _panTo = null;
                using (doc.LockDocument()) PanIfOutside(doc, pts);
            }
            // ② 도면에서 고른 관 · 결과 그림 → EPANET 찾기
            if (_odNodeCheck && !_selDirty) { try { NodeOdTouch(doc, doc.Editor.SelectImplied()); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 OD — " + ex.Message); } }
            if (_selDirty)
            {
                _selDirty = false;
                var r = doc.Editor.SelectImplied();
                try { NodeOdTouch(doc, r); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 OD — " + ex.Message); }
                // 지금 고른 것 가운데 OD 를 적은 선 — 다음에 고르기가 바뀔 때 OD 를 견준다
                _selWatch.Clear();
                if (r.Status == PromptStatus.OK && r.Value != null && _odBase.Count > 0)
                    foreach (ObjectId sid in r.Value.GetObjectIds()) { string sh = sid.Handle.ToString(); if (_odBase.ContainsKey(sh)) _selWatch.Add(sh); }
                if (r.Status == PromptStatus.OK && r.Value != null && r.Value.Count > 0)
                {
                    string? hit = null; bool hitNode = false;
                    using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
                        foreach (ObjectId id in r.Value.GetObjectIds())
                        {
                            if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                            using (var xd = ent.GetXDataForApplication(XApp))
                                if (xd != null)
                                    foreach (TypedValue tv in xd)
                                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && t.Length > 2) { hit = t[2..]; hitNode = t.StartsWith("N:", StringComparison.Ordinal); }
                            if (hit == null && _byHandle.TryGetValue(ent.Handle.ToString(), out var lids) && lids.Count > 0) hit = lids[0];
                            if (hit == null && _blkHandles.TryGetValue(ent.Handle.ToString(), out string? bn)) hit = bn;      // ★[JACK 1206] 펌프 · 밸브 기호 블록
                            // ★[JACK 1210] 손잡이 짝이 없는 선(SHP 로 불러와 모형에 그린 관) = 선의 가운데 점에 놓인 보낸 관
                            //   [독립 검토 4] 몇 개만 골랐을 때만(창으로 수천 개를 고르면 선마다 관 3만 개를 훑어 멈췄다)
                            if (hit == null && r.Value.Count <= 8 && ent is Curve cv)
                                try
                                {
                                    double half = (cv.GetDistanceAtParameter(cv.EndParam) - cv.GetDistanceAtParameter(cv.StartParam)) / 2;
                                    var mp = cv.GetPointAtDist(half);
                                    hit = LinkNear(mp.X, mp.Y, 0.05);
                                }
                                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                            if (hit != null) break;
                        }
                    string key = (hitNode ? "N:" : "L:") + hit;
                    if (hit != null && key != _lastSentSel) { _lastSentSel = key; PipeLog.Line($"[EPANET 도킹] 도면에서 고름 → EPANET 찾기 {(hitNode ? "Node" : "Link")} {hit}"); EpaDock.Find(hitNode, hit);
                        // ★[JACK 1207 «EPANET으로 선택하든 캐드로 선택하든 해당 관로가 주황색 되어야»] 캐드에서 고른 것도 주황 강조를 그리로 옮김 —
                        //   EPANET 은 캐드가 시킨 선택(SELECT)을 되돌려 알리지 않아(주고받기 되풀이 막기) 전에는 앞서 EPANET 에서 고른 관에 주황이 남았다. 고르기를 풀어도(Esc) EPANET 의 선택이 남으므로 주황도 남김
                        Highlight(hitNode ? "Junction" : "Pipe", hit, pan: false); }
                    else if (hit == null && _lastSentSel != "-") { _lastSentSel = "-"; PipeLog.Line($"[EPANET 도킹] 도면에서 고른 것 {r.Value.Count}개가 보낸 관망에 없음(설계 평면선 · 결과 그림이 아님)"); }
                }
                else _lastSentSel = "";
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 한가할 때 — " + ex.Message); }
    }

    /// <summary>받아 둔 EPANET 해석을 도면에 반영한다(DHEPADOCKAPPLY 명령 안). 돌려줌 = 알림 글 · 받을 것이 없으면 "".</summary>
    internal static string ApplyPending(Document doc)
    {
        if (Cur == null || !ReferenceEquals(doc, Doc) || !EpaDock.HasRun) return "";      // 이어진 도면이 아니면 받은 결과를 버리지 않고 둔다(재검토 1204)
        _applyAsked = false;
        var run = EpaDock.TakeRun();
        if (run == null) return "";
        if (run.Token != Cur.Token) return "앞서 보낸 다른 관망의 해석 — 안 받음";
        var r = Apply(doc, run.Inp, run.Out);
        return "EPANET 결과 반영 — " + r.Note;
    }

    private static void PanIfOutside(Document doc, List<P2> pts)
    {
        try
        {
            using var v = doc.Editor.GetCurrentView();
            var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
            double hw = v.Width / 2, hh = v.Height / 2;
            bool inside = pts.All(q =>
            {
                var c = new Point3d(q.X, q.Y, 0).TransformBy(toDcs);
                return Math.Abs(c.X - v.CenterPoint.X) <= hw * 0.9 && Math.Abs(c.Y - v.CenterPoint.Y) <= hh * 0.9;
            });
            if (inside) return;
            double cx = pts.Average(q => q.X), cy = pts.Average(q => q.Y);
            var cc = new Point3d(cx, cy, 0).TransformBy(toDcs);
            v.CenterPoint = new Point2d(cc.X, cc.Y);
            doc.Editor.SetCurrentView(v);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 화면 옮기기 — " + ex.Message); }
    }
}
