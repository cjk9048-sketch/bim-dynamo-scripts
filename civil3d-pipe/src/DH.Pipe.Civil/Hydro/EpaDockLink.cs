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

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «캐드 모형탭에 구현하려니 자잘한 버그와 오류가 너무 많아 → 골격화는 캐드에서 하고 그걸 도킹 팝업에서 구동하는 EPANET 으로 보내서
///   화면을 둘로 나눠 연동해서 설계» · «3단계까지 모두 진행»] 도킹 창의 원본 EPANET 과 도면을 잇는 도면 쪽 일.
///   ① 보내기: 지금 관망 자료 → INP(관의 꺾인 점 · 보낸 관망의 표식) + 짝 표(EPANET 이름 ↔ 도면 자리 · 설계 평면선 손잡이) — 도면 폴더의 «도면이름_수리검토»
///   ② 고르기 잇기: EPANET 에서 고른 것 → 도면에서 강조(화면 그림 · 고르기는 안 바꿈) / 도면에서 고른 관 → EPANET 찾기 창으로 찾음
///   ③ 결과 받기: EPANET 에서 해석(Run)하면 그 해석의 INP · 결과 파일 → 고친 값(관경 · 조도 · 수요 …)은 우리 자료로, 수압 · 유속 · 판정은 도면에 색 · 글로
///   ④ 고친 값 받기: EPANET 에서 고칠 때마다(EXPORTED) 값만 우리 자료로
/// ★[JACK 1205 «수리 쪽 좁히기» 결정] 모양의 주인은 캐드 — 관을 더하거나 지우거나 절점을 옮기는 일은 캐드에서만(선 끝을 관 위에 놓으면 그 자리에서 자르는 «자동 자르기»도 캐드 편집).
///   EPANET 은 값 고치기 · 해석만: EPANET 에서 바꾼 모양(옮긴 절점 · 꺾인 점 · 더하거나 지운 것)은 캐드에 넣지 않고 골격을 다시 보내 되돌린다(알림) ·
///   EPANET 도구로 관 위에 펌프 · 밸브 · 절점 · 절점 위에 배수지 · 탱크를 넣는 것(통로 ADDON)은 «캐드에 넣어 달라는 부탁» — 캐드가 고치고 다시 보낸다.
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
    /// <summary>캐드가 마지막으로 보낸 관망(모양의 기준 — 해석 받기가 Sent 를 EPANET 것으로 바꿔도 그대로 · ★JACK 1205 «모양의 주인은 캐드»).</summary>
    private static EpaDockInp.Data? _cadSent;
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
        // ★[검토 1204] 모형 탭 EPANET 모드가 켜진 도면은 그 모드가 자료를 메모리에 쥐고 있어 둘이 갈린다 → 거절
        if (EpaMode.Of(doc) != null) throw new InvalidOperationException("EPANET 모드가 켜져 있음 → 모드를 끄고 다시");
        var db = doc.Database;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 도면 객체를 다시 읽어 바뀐 것은 바로 아래에서 한 번에 저장한다(읽을 때 따로 저장하지 않음 — 큰 관망에서 저장이 두 번이던 것 · 1204 잰 값)
        var s = new EpaMode.State { P = HydroOps.Load(db, saveSynced: false) };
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
                LastCutNote = "분기 자리에서 캐드 선을 못 자름(실사용 기록) — 관망만 나눔";
            }
            AfterCutForTest?.Invoke();
        }
        // ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할이 되어야해»] 도면의 선(저장된 관)끼리도 끝이 닿은 자리에서 나눠 분기(자동 분할 켬일 때 — 처음 값 켬)
        s.P.Options.SplitStored = s.P.AutoJoin;
        JoinOn = s.P.AutoJoin;      // 도킹 위 [자동 분할] 단추에 보일 값(도면마다)
        long tLoad = sw.ElapsedMilliseconds; sw.Restart();
        EpaMode.Rebuild(doc, s);
        long tBuild = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1205 «참고자료 교차처리 설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»] 잇지 않고 알리기만 할 곳 —
        //   스냅이 안 걸린 끝 · 공급 점과 안 이어져 EPANET 에 안 간 관(Build 가 해석에서 뺌 — 전에는 말없이 빠졌다)
        //   ★[JACK 1205 «먼저 상하월은 표시하지 마»] 가운데끼리 엇갈림(상월 · 하월)은 세지도 알리지도 않는다 — 평면 관망에서 흔한 일
        //   알리기만 하는 일이라 실패해도 보내기는 계속(검토 1205) · 목록은 INP 를 다 쓴 뒤에 바꾼다(아래 Use 뒤 — 중간에 실패하면 옛 것 그대로)
        // 세다가 실패하면 앞 목록 그대로(빈 목록이면 표시가 다 사라진다 — 검토 1205)
        List<P2> wLoose = WarnLoose, wTouch = WarnTouch, wCut = WarnCut;
        try
        {
            (_, wLoose, wTouch) = NetRepair.Warnings(s.Raw, s.P.Options, cross: false);
            wCut = s.Built!.Cut.Where(i => i >= 0 && i < s.Raw.Pipes.Count && s.Raw.Pipes[i].Pts.Count >= 2).Select(i => NetRepair.PointAt(s.Raw.Pipes[i], 0.5)).ToList();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 확인할 곳 세기 못 함 — " + ex.Message); }
        long tWarn = sw.ElapsedMilliseconds; sw.Restart();
        // ★[JACK 1205] 설계 평면선의 OD «EPANET» 에서 사람이 고친 값 → 관 자료(바로 아래에서 저장 · INP 에 들어감)
        // ★[검토 1205 Q-a] 되돌리기 뒤: 되돌리기가 되돌린 OD 를 사람이 고친 값으로 받지 않는다 — 관 자료를 바꾼 되돌리기 뒤 첫 보내기는 받지 않고 기준(_odBase)만
        //   지금 OD 로 다시 읽고(적기는 아래 OdWrite 가 지금 값으로) · 그 밖의 되돌리기는 그사이 고쳐진 선의 기준만 다시 읽는다
        //   (전: STRETCH 200 → 250 · 보내기가 OD 250 · U 한 번 → OD 200 · 선은 250 → 다음 보내기가 200 을 «고친 길이»로 받았다)
        int odIn = 0;
        if (ReferenceEquals(Doc, doc))
        {
            if (!PipeLog.Headless && _odBase.Count > 0)
            {
                if (_odRebaseAll) OdRebase(doc, null);
                else { if (_odStale.Count > 0) OdRebase(doc, _odStale.ToList()); odIn = OdPull(doc, s); }
            }
            _odRebaseAll = false; _odStale.Clear();
        }
        // 관망을 만들며 붙은 이름(EPANET 의 ID)을 도면에 저장 — 받은 «고친 값»이 같은 이름에 붙게
        HydroOps.Save(db, s.P);
        long tSave = sw.ElapsedMilliseconds; sw.Restart();
        var b = s.Built!;
        var net = b.Net;
        // ★[JACK 1205 «모형에서 전체를 지워도 INP 에서 지워지지 않아» — 기록: «실시간 적용 못 함 — 관 없음»] 연동 중에는 관이 0개여도 빈 관망을 그대로 보낸다
        //   (EPANET 도 비워져야 같다). 사람이 누른 [INP 생성] · [다시 보내기]는 전처럼 알림.
        if (net.Pipes.Count == 0 && !live) throw new InvalidOperationException("관 없음 → 신설관 수리검토 작성기에서 관부터 고르기");
        var map = new Map { Token = Guid.NewGuid().ToString("N")[..12], Drawing = db.Filename ?? "", Units = HydroOptions.UnitName(net.Options.FlowUnits), Made = DateTime.Now };
        var nodeAt = new Dictionary<string, P2>();
        foreach (var n in net.Nodes) nodeAt[n.Id] = new P2(n.X, n.Y);
        var verts = new List<(string Id, IReadOnlyList<P2> Pts)>();
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            var hp = net.Pipes[k];
            var pts = new List<P2>();
            string handle = "";
            if (k < b.PipeOf.Count && b.PipeOf[k] >= 0 && b.PipeOf[k] < s.Raw.Pipes.Count)
            {
                var rp = s.Raw.Pipes[b.PipeOf[k]];
                pts.AddRange(rp.Pts);
                if (rp.Source.StartsWith("DWG:", StringComparison.Ordinal)) handle = rp.Source[4..];
            }
            if (pts.Count < 2 && nodeAt.TryGetValue(hp.From, out var f0) && nodeAt.TryGetValue(hp.To, out var t0)) pts = new() { f0, t0 };
            // 관의 점 차례를 From → To 로(EPANET 의 꺾인 점은 Node1 쪽부터)
            if (pts.Count >= 2 && nodeAt.TryGetValue(hp.From, out var fa) && Dist(pts[^1], fa) < Dist(pts[0], fa)) pts.Reverse();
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
                        if (first) netLayers.Add(he.Layer);
                        if (rp.Props.TryGetValue(HydroOps.SigKey, out string? sg) && sg.Length > 0) shape.TryAdd(h, sg + "|" + he.Layer);
                    }
                }
                catch { }
            }
        _srcHandles = srcHandles; _netLayers = netLayers;
        _sentShape = shape;
        string inp = EpaDockInp.WithToken(EpaDockInp.WithVertices(net.ToInp(), verts), map.Token);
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
        // 견주기의 기준은 파일에 쓴 바이트로(글자표에 없는 글자가 «?»가 된 그대로 — 검토 1204)
        Use(doc, map, File.ReadAllText(path, HydroRunner.InpEncoding()));
        // ★[JACK 1205] 연동 중이면 설계 평면선마다 OD «EPANET» 한 줄(바뀐 줄만) — 사람이 고치면 위 OdPull 이 받는다
        int odOut = Linked && !PipeLog.Headless ? OdWrite(doc, s) : 0;
        // ★[JACK 1205 «공급점과 안 이어진 관의 수는 어디서 보지?»] 공급 점이 하나도 없으면 «안 이어진 관»을 셀 수 없다(엔진은 공급 점이 있을 때만 셈) → 그것부터 알린다
        SetWarn(wLoose, wTouch, wCut, s.Raw.Sources.Count == 0 && net.Pipes.Count > 0, s.P.Options);
        if (!PipeLog.Headless) { DrawMarks(doc); if (ReferenceEquals(Doc, doc) || Doc == null) EpaDock.ShowJoin(); }      // 연동 중이면 확인할 곳에 화면 표시(도면에 저장 안 함) · 자동 분할 단추
        int fatal = net.Validate().Count(i => i.Fatal);
        string warn = WarnNote();
        summary = $"절점 {net.Nodes.Count:N0} · 관 {net.Pipes.Count:N0} · 단위 {map.Units}" + (fatal > 0 ? $" · 입력 오류 {fatal}개(EPANET 에서 확인)" : "")
            + (odIn > 0 ? $" · OD 에서 고친 값 {odIn}칸 받음" : "") + (odOut > 0 ? $" · OD 적음 {odOut}개" : "") + (warn.Length > 0 ? " · 확인: " + warn : "")
            + (LastSyncNote.Length > 0 ? " · " + LastSyncNote : "") + (LastCutNote.Length > 0 ? " · " + LastCutNote : "") + (cutLog.Length > 0 ? " · " + cutLog : "");
        // ★[1204 «단계마다 로그»] 어디가 느린지 실사용 기록으로 보게 걸린 시간을 남긴다
        PipeLog.Line($"[EPANET 도킹] 보냄 — {path} · 표식 {map.Token} · {summary} · 걸린 시간: 자료 읽기 {tLoad} ms · 관망 만들기 {tBuild} ms · 알림 세기 {tWarn} ms · 저장 {tSave} ms · INP · 짝 표 {sw.ElapsedMilliseconds} ms");
        if (undoNoCut) _undoBase = _undoNext;      // ★[검토 1205 N1] 되돌리기 뒤 다시 보낸 것 — 그것만 되돌린 U 는 자료가 이 지문으로 돌아온다(또 안 보냄)
        return path;
    }

    // ───────────────────────────────────────────────────────── 확인할 곳(잇지 않고 알리기만)
    // ★[JACK 1205 «참고자료 Civil3D_EPANET_평면관망_교차처리_설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»]
    //   설계기준: 평면 교차와 실제 연결을 같게 다루지 않는다 · 확정된 연결만 잇는다 · 미확정 교차가 남으면 해석 전에 알린다.
    //   우리 규칙: 끝을 관 위에 놓음(스냅) = 확정된 연결 → 나눠 잇는다 · 가운데끼리 엇갈림 = 상월 · 하월(1203) → 안 잇고 알리지도 않음(JACK 1205 «상하월은 표시하지 마») ·
    //   관 곁(보정범위 1 m 안)인데 안 닿은 막힌 끝 = 스냅이 안 걸린 것 → 안 잇고 빨간 원. 표시는 화면 그림(도면에 저장 안 함 · 연동 중에만).
    internal static List<P2> WarnLoose { get; private set; } = new();
    /// <summary>다른 관 가운데에 닿았는데 안 나뉜 끝(자동 분할 꺼짐) — 미확정 연결(재검토 1205 · 설계기준 «해석 전에 알림»).</summary>
    internal static List<P2> WarnTouch { get; private set; } = new();
    /// <summary>공급 점과 안 이어져 해석(EPANET)에서 빠진 관의 가운데 자리.</summary>
    internal static List<P2> WarnCut { get; private set; } = new();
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
        if (!same) WarnVer++;
    }

    /// <summary>마지막 보내기에서 도면 다시 읽기가 알린 것(없으면 "") — 상태 띠에도.</summary>
    internal static string LastSyncNote { get; private set; } = "";
    /// <summary>★[JACK 1205] 마지막 보내기에서 분기 자리의 캐드 선을 자른 것(«캐드 선 n개를 분기 자리에서 자름» — 없으면 "") — 상태 띠에도.</summary>
    internal static string LastCutNote { get; private set; } = "";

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

    /// <summary>HydroOps.Save 가 관 자료를 저장할 때마다(연동 중) — 지문을 적어 두고, 되돌리기 뒤 다시 보낸 것의 «출발 자료» 표시는 푼다.</summary>
    internal static void DataSaved(Database db, string json)
    {
        if (!Linked) return;
        _dataDb = db.UnmanagedObject; _dataHash = Hash(json); _undoBase = 0;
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
        var touched = _undoTouched.ToList();
        _undoTouched.Clear();
        bool lines = _undoLines;
        _undoLines = false;
        _undoRescan = true;
        foreach (string h in touched) _odStale.Add(h);      // 되돌리기가 OD 를 되돌렸을 수 있음 — 사람이 고친 값으로 받지 않게(Q-a)
        var db = d.Database;
        ulong now = 0;
        bool read = true;
        try { now = Hash(PipeStore.GetText(db, HydroOps.Key)); }
        catch (System.Exception ex) { read = false; PipeLog.Line("[EPANET 도킹] 되돌리기 — 관 자료 못 읽음(다시 보냄) · " + ex.Message); }
        bool data = !read || _dataDb != db.UnmanagedObject || now != _dataHash && (_undoBase == 0 || now != _undoBase);
        if (!lines && touched.Count > 0) lines = ShapeChanged(db, touched);
        if (!inUndo && _dirty) lines = true;      // 되돌리기의 시작을 못 봄(시험 · 드묾) — 그사이 사건은 _dirty 로 갔다
        _dataDb = db.UnmanagedObject; _dataHash = now;
        if (!data && !lines)
        {
            PipeLog.Line("[EPANET 도킹] 되돌리기 — 관 자료 · 관망 선 그대로(다시 안 보냄)");
            return;
        }
        _undoNext = now;      // 다시 보내기의 출발 자료(그 보내기가 끝나면 _undoBase)
        if (data) _odRebaseAll = true;      // 자료가 바뀐 되돌리기 = 우리 보내기(OD 적기 포함)를 되돌렸을 수 있음 — 그 보내기는 OD 를 받지 않고 기준만 다시 읽음(Q-a)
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
        if (WarnCut.Count > 0) parts.Add($"EPANET 에 안 간 관 {WarnCut.Count:N0}개(공급 점과 안 이어짐)");
        return string.Join(" · ", parts);
    }

    /// <summary>확인할 곳에 화면 표시 — 연동 중 · 그 도면이 앞일 때만. 앞 표시는 지운다. 크기 = 지금 화면 높이에 맞춤.</summary>
    private static void DrawMarks(Document doc)
    {
        ClearMarks();
        if (!Linked || PipeLog.Headless || !ReferenceEquals(Doc, doc) || !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return;
        if (WarnLoose.Count + WarnTouch.Count == 0) { _marksSaid = 0; return; }
        try
        {
            double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture);
            double r = Math.Max(view, 1) * 0.008;
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            _marksDoc = doc;      // 그리기 전에(중간에 실패해도 지울 때 그린 도면을 안다 — 검토 1205)
            void Add(Entity e) { _marks.Add(e); tm.AddTransient(e, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, 128, new IntegerCollection()); }
            foreach (var q in WarnLoose.Take(MaxMarks)) Add(new Circle(new Point3d(q.X, q.Y, 0), Vector3d.ZAxis, r) { ColorIndex = 1 });      // 빨간 원 = 안 닿은 끝
            foreach (var q in WarnTouch.Take(MaxMarks)) Add(new Circle(new Point3d(q.X, q.Y, 0), Vector3d.ZAxis, r * 0.7) { ColorIndex = 4 });      // 하늘색 원 = 닿았지만 안 이음(자동 분할 꺼짐)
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
        try { d?.Editor.UpdateScreen(); } catch { }      // 명령 밖([연동 끊기] · 알림이 0 이 됨)에서도 지운 표시가 바로 사라지게(검토 1205)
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
        catch { }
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
                if (k >= 3) { try { File.Delete(tmp); } catch { } PipeLog.Line($"[EPANET 도킹] 바꿔치기 못 함 — {Path.GetFileName(path)} · {ex.Message}"); return false; }
                System.Threading.Thread.Sleep(100);
            }
            catch { try { File.Delete(tmp); } catch { } throw; }
        }
    }

    /// <summary>같은 이름이 있으면 _2 · _3 … (덮어쓰지 않음).</summary>
    private static string Unique(string stem, string ext)
    {
        string p = stem + ext;
        for (int i = 2; File.Exists(p); i++) p = $"{stem}_{i}{ext}";
        return p;
    }

    private static void Use(Document doc, Map map, string inpText)
    {
        if (!ReferenceEquals(Doc, doc)) { _odBase.Clear(); _selWatch.Clear(); ClearDrawn(); _cutFail.Clear(); _undoRescan = false; _odStale.Clear(); _odRebaseAll = false; }      // 다른 도면 — 손잡이가 다른 도면의 것
        Doc = doc; Cur = map; Sent = EpaDockInp.Read(inpText); _cadSent = Sent;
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
        _dirty = false;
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
    private static HashSet<string> _netLayers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<ObjectId> _newIds = new();
    /// <summary>
    /// 연동 중 관망 레이어에 그린 선 모두(새 선 받기가 비워도 남김) — 되돌리기 뒤 관 자료에서 빠진 것을 다시 찾는 데만(_undoRescan).
    /// ★[검토 1205 N5] 지운 선도 남긴다(쓸 때 지워진 것을 거름) — L1 에서 지운 선을 빼자 U 몇 번으로 되살아난 선이 관 자료에서 영영 빠졌다 · 대신 수를 묶음(오래된 것부터 뺌).
    /// </summary>
    private static readonly HashSet<ObjectId> _drawn = new();
    private static readonly Queue<ObjectId> _drawnOrder = new();
    private const int MaxDrawn = 20000;
    private static void ClearDrawn() { lock (_drawn) { _drawn.Clear(); _drawnOrder.Clear(); } }
    private static Database? _watchDb;
    private static bool _dirty, _syncAsked;
    private static DateTime _dirtyAt, _syncAt;

    internal static void SetLinked(bool on)
    {
        Linked = on;
        if (!on) lock (_addOns) _addOns.Clear();      // 끊으면 받아 둔 관 위 넣기(ADDON)도 버림(다시 켤 때 옛 부탁이 들어가지 않게)
        if (!on) { ClearDrawn(); _undoRescan = _inUndo = false; _dataDb = IntPtr.Zero; _undoBase = 0; }      // ★[검토 1205 낮음 L1] 연동 중 그린 선 목록도(되돌리기 뒤 다시 찾기는 연동 중에만)
        PipeLog.Line("[EPANET 도킹] 연동 " + (on ? "켬" : "끔"));
        EpaDockBadge.Update();      // ★[JACK 1205] 모형 탭 왼쪽 위 «EPANET 연동 모드 작성 중»
        if (!on && !PipeLog.Headless) ClearMarks();      // 일반 캐드로 — 확인할 곳 표시도 걷는다
        if (on && Doc != null && !PipeLog.Headless) { _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-5); }      // 켜는 순간 한 번 맞춤(표시도 그때)
    }

    /// <summary>곧 다시 보내게 한다(자동 분할을 바꿨을 때 — 나누는 규칙이 바뀜). 연동 중이 아니면 아무것도 안 함.</summary>
    internal static void Resend() { if (Linked && Doc != null && !PipeLog.Headless) { _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-5); } }

    /// <summary>지켜보는 도면에서 생긴 «새 선» 수(시험용).</summary>
    internal static int PendingNew { get { lock (_newIds) return _newIds.Count; } }
    internal static bool Dirty => _dirty;

    private static void WatchDb(Database db)
    {
        if (ReferenceEquals(_watchDb, db)) return;
        if (_watchDb != null)
        {
            try
            {
                _watchDb.ObjectAppended -= OnAppended; _watchDb.ObjectModified -= OnModified; _watchDb.ObjectErased -= OnErased;
                _watchDb.ObjectUnappended -= OnUnReappended; _watchDb.ObjectReappended -= OnUnReappended;
            }
            catch { }
        }
        _watchDb = db;
        db.ObjectAppended += OnAppended; db.ObjectModified += OnModified; db.ObjectErased += OnErased;
        db.ObjectUnappended += OnUnReappended; db.ObjectReappended += OnUnReappended;
    }

    private static bool IsLineLike(DBObject o) => o is Line or Autodesk.AutoCAD.DatabaseServices.Polyline or Polyline2d or Polyline3d;

    private static void OnAppended(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_cutting || !Linked || !IsLineLike(e.DBObject) || e.DBObject is not Entity ent) return;      // 분기 자리 · 관 위 넣기에서 우리가 자른 새 선은 CutLines 가 관 자료에 넣음
            if (ent.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(ent.Database) || !_netLayers.Contains(ent.Layer)) return;
            lock (_newIds) _newIds.Add(ent.ObjectId);
            lock (_drawn)
                if (_drawn.Add(ent.ObjectId))
                {
                    _drawnOrder.Enqueue(ent.ObjectId);
                    while (_drawn.Count > MaxDrawn) _drawn.Remove(_drawnOrder.Dequeue());
                }
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
    }

    private static void OnModified(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_odWriting || _cutting) return;      // 우리가 OD 를 적느라 · 선을 자르느라 연 것(★1205 — 다시 보내기가 끝없이 돌지 않게)
            if (!Linked || e.DBObject.IsErased || !IsLineLike(e.DBObject)) return;
            string h = e.DBObject.Handle.ToString();
            if (!_srcHandles.Contains(h)) return;
            if (_inUndo) { _undoTouched.Add(h); return; }      // ★[검토 1205 N1] 되돌리기 안 — 끝에서 모양을 견줌(OD 만 되돌아간 것은 안 보냄)
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
    }

    private static void OnErased(object? sender, ObjectErasedEventArgs e)
    {
        try
        {
            if (_cutting || !Linked || e.DBObject == null) return;
            string h = e.DBObject.Handle.ToString();
            bool watched = _srcHandles.Contains(h);
            if (_inUndo) { if (watched) _undoTouched.Add(h); else if (OnNetLayer(e.DBObject)) _undoLines = true; return; }      // ★[검토 1205 N1] 되돌리기 안(지움 · 되살림)
            if (!watched) return;
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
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
        catch { }
    }

    /// <summary>모형 공간 · 관망 레이어의 선인가(못 읽으면 그렇다고 봄 — 다시 보내기가 안전).</summary>
    private static bool OnNetLayer(DBObject o)
    {
        try { return o is Entity en && IsLineLike(o) && _netLayers.Contains(en.Layer) && en.OwnerId == SymbolUtilityServices.GetBlockModelSpaceId(en.Database); }
        catch { return IsLineLike(o); }
    }

    /// <summary>
    /// 모아 둔 «새 선»(관망 레이어에 그린 것)을 관으로 넣는다 — DHEPADOCKSYNC 안. 돌려줌 = 넣은 관 수.
    /// 되돌리기 뒤 첫 번이면(_undoRescan) 연동 중 관망 레이어에 그린 선 가운데 아직 있는데 관 자료에 없는 것도 다시 넣는다(검토 1205 보통 1).
    /// </summary>
    internal static int TakeNewLines(Document doc)
    {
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
                    again = again.Where(i => tr.GetObject(i, OpenMode.ForRead) is Entity en && en.OwnerId == msId && _netLayers.Contains(en.Layer)).ToList();
        }
        if (ids.Count + again.Count == 0) return 0;
        var p = HydroOps.Load(db);
        var have = new HashSet<string>(p.Pipes.Select(q => q.Source));
        bool Missing(ObjectId i) => !have.Contains("DWG:" + i.Handle);
        again = again.Where(Missing).ToList();
        var take = ids.Where(Missing).Concat(again).ToList();
        if (take.Count == 0) return 0;
        var add = HydroOps.FromEntities(db, take, p.Defaults.PipeDia > 0 ? p.Defaults.PipeDia : 150);
        if (add.Count == 0) return 0;
        p.Pipes.AddRange(add);
        HydroOps.Save(db, p);
        PipeLog.Line($"[EPANET 도킹] 연동 — 새 관 {add.Count}개 넣음(관경 = 객체 속성 → 레이어 이름의 숫자 → 기본값)"
            + (again.Count > 0 ? $" · 되돌리기로 관 자료에서 빠진 새 선 {again.Count}개 다시 넣음" : ""));
        return add.Count;
    }

    /// <summary>연동을 끊는다(도면을 닫을 때).</summary>
    internal static void Forget()
    {
        Doc = null; Cur = null; Sent = null; _cadSent = null; _links.Clear(); _nodes.Clear(); _byHandle.Clear(); _odBase.Clear(); _selWatch.Clear();
        ClearDrawn();
        _cutFail.Clear(); _undoRescan = false; _undoNoCut = false; _inUndo = false; _dataDb = IntPtr.Zero; _undoBase = 0; _odStale.Clear(); _odRebaseAll = false;
        EpaDockBadge.Update();      // 연동한 도면이 없어짐 → 표시 숨김
        EpaDock.TakeRun();
        lock (_addOns) _addOns.Clear();
        ClearHighlight();
        ClearMarks();
        WarnNoSource = false; WarnLoose = new(); WarnTouch = new(); WarnCut = new(); WarnVer++;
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
    /// <summary>★[검토 1205 Q-a · Q-b] 되돌리기가 OD 를 되돌렸을 수 있는 선(되돌리기 사이 고쳐진 지켜보는 선) — 기준(_odBase)을 지금 OD 로 다시 읽을 것.</summary>
    private static readonly HashSet<string> _odStale = new();
    /// <summary>관 자료를 바꾼 되돌리기 뒤 — 다음 보내기는 OD 를 받지 않고(OdPull 건너뜀) 기준을 모두 지금 OD 로 다시 읽음.</summary>
    private static bool _odRebaseAll;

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

    /// <summary>OD 에서 사람이 고친 칸 → 관 자료(Edits)와 만든 관망. Rebuild 뒤 · 저장 · INP 앞. 돌려줌 = 받은 칸 수.</summary>
    private static int OdPull(Document doc, EpaMode.State s)
    {
        if (EpaOd.Unavailable || s.Built == null) return 0;
        var db = doc.Database;
        var byH = PipesByHandle(s.Built.Net);
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in _odBase.Keys) { var oid = CivilUtil.FromHandle(db, h); if (!oid.IsNull && !oid.IsErased) ids[oid] = h; }
        int changed = 0;
        var notes = new List<string>();
        foreach (var (oid, now) in EpaOd.ReadRows(db, ids.Keys))
        {
            string h = ids[oid];
            var was = _odBase[h];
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
        if (notes.Count > 0) PipeLog.Line("[EPANET 도킹] OD 에서 고친 값 — " + string.Join(" · ", notes.Take(20)) + (notes.Count > 20 ? $" … {notes.Count}개" : ""));
        return changed;
    }

    /// <summary>
    /// ★[검토 1205 Q-a · Q-b] 그 선들(null = 모두)의 OD 기준(_odBase)을 지금 OD 로 다시 읽는다(적지 않음) — 되돌리기가 되돌린 OD 를 사람이 고친 값으로 받지 않게.
    /// OD 줄이 없어졌거나 지워진 선은 기준에서 뺀다(다음 적기가 새로 적음).
    /// </summary>
    private static void OdRebase(Document doc, IEnumerable<string>? handles)
    {
        if (EpaOd.Unavailable) return;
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
        foreach (var (oid, now) in EpaOd.ReadRows(db, ids.Keys)) { _odBase[ids[oid]] = now; seen.Add(ids[oid]); }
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
        if (EpaOd.Unavailable || !Linked || _odRebaseAll) return;      // 관 자료를 바꾼 되돌리기 뒤 — 다시 보내기가 걸려 있고 그 보내기가 기준을 다시 읽음(Q-a)
        var db = doc.Database;
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in handles) { if (!_odBase.ContainsKey(h) || _odStale.Contains(h)) continue; var oid = CivilUtil.FromHandle(db, h); if (!oid.IsNull && !oid.IsErased) ids[oid] = h; }
        if (ids.Count == 0) return;
        foreach (var (oid, now) in EpaOd.ReadRows(db, ids.Keys))
        {
            var was = _odBase[ids[oid]];
            if (!EpaOd.PipeEditable.Any(f => f < now.Length && f < was.Length && now[f] != was[f])) continue;
            _dirty = true; _dirtyAt = DateTime.UtcNow.AddSeconds(-2);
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

    // ───────────────────────────────────────────────────────── ④ EPANET 에서 고친 것 받기(값만 · 고칠 때마다)
    // ★[JACK 1205 «반대로 INP 를 수정했을 때 캐드에 반영이 안 돼»] EPANET 이 고칠 때마다 CHANGED → 캐드가 EXPORT(지금 관망을 지도까지 INP 로) → EXPORTED → 한가할 때 DHEPADOCKPULL:
    //   값(관경 · 조도 · 부손실 · 상태 · 길이 · 표고 · 수요 · 배수지 수두 · 밸브 · 펌프 값 · 곡선)은 해석 받기와 같은 규칙(TakeEdits)으로 관 자료에.
    // ★[JACK 1205 결정 «수리 쪽 좁히기 — 모양의 주인은 캐드 · EPANET 은 값 고치기 · 해석만»] 모양(옮긴 절점 · 꺾인 점 · 끝 절점 · 더하거나 지운 관 · 절점 · 밸브 · 펌프 ·
    //   배수지 · 탱크)은 캐드에 넣지 않는다 — 다르면 곧바로 골격을 다시 보내 EPANET 을 캐드 모양으로 되돌리고 알린다(«EPANET 에서 바꾼 모양 n개는 안 받음 — 모양은 캐드에서(되돌림)»).
    //   0.69 까지 받던 모양(옮긴 절점 → 선 꼭짓점 · 꺾인 점 · 더한 관 → 새 선 · 지운 관 → 토막 잘라 냄 — PullShape)은 걷어냄(깃에 남음).
    //   관 위에 펌프 · 밸브 · 절점 · 절점 위에 배수지 · 탱크(통로 ADDON — 아래 ⑤)는 «캐드에 넣어 달라는 부탁»이라 그대로 — 캐드가 고치고 다시 보낸다.
    private static string? _pullPath;
    private static bool _pullAsked;
    /// <summary>분기 자리 · 관 위 넣기에서 우리가 선을 자르는 중 — 지켜보기(새 선 · 고침 · 지움)가 다시 보내기를 부르지 않게.</summary>
    private static bool _cutting;
    private static DateTime _pullAt;

    /// <summary>EPANET 이 지금 관망을 쓸 파일(도면 폴더 «도면이름_수리검토»의 한 이름).</summary>
    internal static string? ExportPath()
    {
        if (Doc == null) return null;
        try { string dir = WorkDir(Doc); Directory.CreateDirectory(dir); return Path.Combine(dir, "수리검토_EPANET.inp"); }
        catch { return null; }
    }

    /// <summary>EPANET 이 썼다(EXPORTED) — 한가할 때 받는다.</summary>
    internal static void PutPull(string path) { _pullPath = path; _pullAsked = false; }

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

    /// <summary>
    /// 받은 EPANET 관망이 캐드가 마지막으로 보낸 관망(_cadSent — 해석 받기가 Sent 를 바꿔도 그대로)과 다른 곳의 수 —
    /// 옮긴 절점 · 꺾인 점이 바뀐 관 · 끝 절점을 바꾼 관 · 더하거나 지운 것(관 · 펌프 · 밸브 · 절점 · 배수지 · 탱크).
    /// 자리 · 꺾인 점은 지도가 든 INP(EXPORT)에서만 견준다(해석 때 쓰는 INP 에는 자리가 없다).
    /// reshaped = 모양이 바뀐 관(꺾인 점 · 끝 절점 · 옮긴 절점에 닿은 관) — 그 관의 길이는 값으로 안 받는다(EPANET 의 자동 길이로 바뀐 길이가 되돌린 모양에 붙지 않게).
    /// detail = 기록에 남길 갈래.
    /// </summary>
    private static int ShapeDiff(EpaDockInp.Data back, double tol, out HashSet<string> reshaped, out string detail)
    {
        reshaped = new HashSet<string>();
        var movedIds = new HashSet<string>();
        int bent = 0, rewired = 0;
        if (back.Coords.Count > 0 && Cur != null)
        {
            foreach (var nd in Cur.Nodes)
                if (back.Coords.TryGetValue(nd.Id, out var q) && Dist(new P2(nd.X, nd.Y), q) > tol) movedIds.Add(nd.Id);
            foreach (var l in Cur.Links)
            {
                if (l.Kind != "Pipe" || l.Pts.Count < 2 || !back.Pipes.ContainsKey(l.Id)) continue;
                var inner = back.Verts.TryGetValue(l.Id, out var vv) ? vv : new List<P2>();
                var old = l.Pts.Skip(1).Take(l.Pts.Count - 2).Select(Pt).ToList();
                if (inner.Count != old.Count || inner.Zip(old).Any(z => Dist(z.First, z.Second) > tol)) { bent++; reshaped.Add(l.Id); }
            }
        }
        var added = new List<string>();
        var removed = new List<string>();
        var cad = _cadSent ?? Sent;
        if (cad != null)
        {
            foreach (var (id, bp) in back.Pipes)
            {
                if (cad.Pipes.TryGetValue(id, out var sp) && (sp.N1 != bp.N1 || sp.N2 != bp.N2)) { rewired++; reshaped.Add(id); }
                if (movedIds.Contains(bp.N1) || movedIds.Contains(bp.N2)) reshaped.Add(id);
            }
            var cl = new HashSet<string>(cad.LinkIds); var cn = new HashSet<string>(cad.NodeIds);
            var bl = new HashSet<string>(back.LinkIds); var bn = new HashSet<string>(back.NodeIds);
            added.AddRange(bl.Where(i => !cl.Contains(i)).Concat(bn.Where(i => !cn.Contains(i))));
            removed.AddRange(cl.Where(i => !bl.Contains(i)).Concat(cn.Where(i => !bn.Contains(i))));
        }
        string List(List<string> ids) => string.Join(", ", ids.Take(5)) + (ids.Count > 5 ? " …" : "");
        var parts = new List<string>();
        if (movedIds.Count > 0) parts.Add($"옮긴 절점 {movedIds.Count}({List(movedIds.ToList())})");
        if (bent > 0) parts.Add($"꺾인 점이 바뀐 관 {bent}");
        if (rewired > 0) parts.Add($"끝 절점을 바꾼 관 {rewired}");
        if (added.Count > 0) parts.Add($"더한 것 {added.Count}({List(added)})");
        if (removed.Count > 0) parts.Add($"지운 것 {removed.Count}({List(removed)})");
        detail = string.Join(" · ", parts);
        return movedIds.Count + bent + rewired + added.Count + removed.Count;
    }

    /// <summary>EPANET 에서 바꾼 모양을 안 받았다는 알림(고친 것 받기 · 해석 받기가 같은 말).</summary>
    internal static string ShapeNote(int n, bool reverted) => $"EPANET 에서 바꾼 모양 {n}개는 안 받음 — 모양은 캐드에서" + (reverted ? "(되돌림)" : "");

    /// <summary>
    /// 받아 둔 EPANET 관망(EXPORTED)에서 고친 값을 관 자료로(DHEPADOCKPULL 명령 안). 모양은 안 받는다 —
    /// revert = 모양이 달라 골격을 다시 보내 EPANET 을 캐드 모양으로 되돌릴 것(부르는 쪽이 곧바로). 돌려줌 = 알림 글 · 없으면 "".
    /// </summary>
    internal static string Pull(Document doc, out bool revert)
    {
        revert = false;
        string? path = _pullPath;
        _pullPath = null; _pullAsked = false;
        if (path == null || Cur == null || Sent == null || !ReferenceEquals(doc, Doc) || !File.Exists(path)) return "";
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var rd = new StreamReader(fs, HydroRunner.InpEncoding())) text = rd.ReadToEnd();
        if (EpaDockInp.TokenOf(text) != Cur.Token) return "EPANET 관망이 보낸 것과 다름(EPANET 에서 다른 파일을 열었음?) → 안 받음 · [다시 보내기]";
        var back = EpaDockInp.Read(text);
        int shape = ShapeDiff(back, ShapeTol(text), out var reshaped, out string detail);
        var (applied, lostHead, _, _) = TakeEdits(doc.Database, back, reshaped);
        revert = shape > 0;
        if (!revert) { Sent = back; OdResults(doc, back, new HydroResult()); }      // 모양이 그대로면 기준만 새로 · OD 의 입력 칸도(되돌리면 다시 보내기가 새로 적음)
        if (applied == 0 && lostHead == 0 && !revert) return "";
        var parts = new List<string>();
        if (applied > 0) parts.Add($"값 {applied}개 받음");
        if (lostHead > 0) parts.Add($"배수지 수두 {lostHead}개는 공급 점을 못 찾아 안 받음");
        if (revert) parts.Add(ShapeNote(shape, true));
        string note = "EPANET 에서 고친 것 — " + string.Join(" · ", parts);
        LastNote = $"{DateTime.Now:HH:mm} " + note;
        PipeLog.Line("[EPANET 도킹] " + note + (detail.Length > 0 ? " · 안 받은 모양: " + detail : ""));
        return note;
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
            try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + say + "\n"); } catch { }
            return;
        }
        lock (_addOns) _addOns.Enqueue(arg);
        _addAsked = false;
    }

    /// <summary>모아 둔 ADDON 하나를 꺼낸다(없으면 null).</summary>
    internal static string? TakeAddOn() { lock (_addOns) return _addOns.Count > 0 ? _addOns.Dequeue() : null; }
    private static bool AddOnPending { get { lock (_addOns) return _addOns.Count > 0; } }

    /// <summary>EPANET 이 고쳐 EXPORT 가 갈 것(CHANGED) = on · 받았거나(EXPORTED) 못 썼거나 못 보냈으면 off. 그동안 ADDON 은 기다린다(20초까지 — 답이 없어도 막히지 않게).</summary>
    internal static void ExportWait(bool on) => _exportAt = on ? DateTime.UtcNow : DateTime.MinValue;
    private static bool ExportBusy => _exportAt != DateTime.MinValue && (DateTime.UtcNow - _exportAt).TotalSeconds < 20;
    /// <summary>
    /// ADDON 을 지금 하면 안 되는가 — EPANET 에서 고친 것이 오는 중(EXPORT)이거나 아직 안 받음. 명령이 막 시작되려는 사이에 CHANGED 가 오면
    /// 다시 보내기가 받지 않은 EPANET 고침을 덮는다(검토 1205) → 명령 안에서도 한 번 더 보고 미룬다(한가할 때 곧 다시).
    /// </summary>
    internal static bool AddOnMustWait() { if (!ExportBusy && _pullPath == null) return false; _addAsked = false; return true; }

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
        string why = HydroOps.SplitOnPipe(p, stored, index, at, kind, LinkNames(p), out var far, out var mid, out var cut);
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
            try { cutN = CutLines(db, p, stored.Pipes, new() { (head.Source[4..], cut) }, notes, finish: () => { p.TakePipes(stored); HydroOps.Save(db, p, rethrow: true); saved = true; }, odNotes: odNotes, lenBad: lenBad).Count; }
            catch (System.Exception ex) { return Fail("캐드 선을 못 자름 — " + ex.Message); }      // 기록은 까닭만(Fail 이 남김 · 검토 1205 보통 3)
            if (lenBad.Count > 0) odNotes.Add("OD 길이 칸이 숫자가 아니라 못 나눔(두 선 모두 원래 값 — 고칠 것)");
        }
        else notes.Add("도면 선이 아닌 관이라 관망만 나눔");
        if (!saved) { p.TakePipes(stored); HydroOps.Save(db, p); }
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
        HydroOps.Save(db, p);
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
        try { using var xd = cv.XData; if (xd != null) back.XData = xd; } catch { }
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
        for (int i = 0; i < pipes.Count; i++)
        {
            var q = pipes[i];
            if (q.Pts.Count < 2 || q.Source == HydroProject.RouteSource) continue;
            string key = q.Source.Length > 0 ? q.Source : "#" + i.ToString(CultureInfo.InvariantCulture);
            if (!groups.TryGetValue(key, out var l)) groups[key] = l = new();
            l.Add(q);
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
        foreach (var (key, le) in lineEnds)
            foreach (var e in le)
            {
                var k = Key(e);
                if (!ends.TryGetValue(k, out var l)) ends[k] = l = new();
                l.Add((e, key));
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
            if (!gkey.StartsWith("DWG:", StringComparison.Ordinal)) continue;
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
            if (hits.Count > 0) found[gkey[4..]] = hits;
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
        foreach (var (h, hits) in found)
        {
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
        if (jobs.Count == 0) { LastCutStat = (sw.ElapsedMilliseconds, 0, 0); return ("", string.Join(" · ", logs)); }
        var splitSet = new HashSet<RawPipe>(splits.Select(s => s.Piece), ReferenceEqualityComparer.Instance);
        // 통째의 관에 넣은 값 — 나누기 전에 찾아 둔다(양 끝 = 나눌 토막의 양 끝 · 또는 토막 여럿인 선의 양 끝)
        static bool NearAt((double X, double Y) a, P2 b) => Math.Abs(a.X - b.X) <= 0.5 && Math.Abs(a.Y - b.Y) <= 0.5;      // HydroEdits.Apply 와 같은 허용차
        var whole = new List<(HydroEdits.PipeEdit E, RawPipe Owner, string Src, bool OwnEnds)>();
        foreach (string src in jobs.Select(j => "DWG:" + j.H).Distinct())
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
        foreach (var grp in splits.GroupBy(s => s.Piece, ReferenceEqualityComparer.Instance))
        {
            var q = (RawPipe)grp.Key!;
            if (!index.TryGetValue(q, out int idx)) continue;
            string src = q.Source;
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
                    if (HydroOps.SplitProps(q, tail, withSig: true) > 0) lenBad.Add((src[4..], at));      // 원본 속성(길이 칸은 비율로) · 모양 지문도(선을 못 잘라도 지문이 빠지지 않게 — 검토 1205 낮음)
                    if (groups.TryGetValue(src, out var fam)) fam.Add(tail);
                    tails.Add(tail);
                    tailOfJob[(src[4..], at)] = tail;
                }
            }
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
            foreach (var (k, v) in t.Props)      // 길이 칸 = 두 몫의 합(나눌 때 앞 = 비율 · 뒤 = 나머지였으니 원래 값 그대로)
                if (k.StartsWith("DBF:", StringComparison.Ordinal) && DH.Pipe.Core.Model.PipeWords.IsLen(k[4..]) && a.Props.TryGetValue(k, out string? av)
                    && decimal.TryParse(av, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal x) && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal y))
                    a.Props[k] = (x + y).ToString("0.############################", CultureInfo.InvariantCulture);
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
        if (odNotes.Count > 0) cutNote += (cutNote.Length > 0 ? " · " : "") + "⚠ " + string.Join(" · ", odNotes);
        return (cutNote, string.Join(" · ", logs));
    }

    // ───────────────────────────────────────────────────────── ③ 결과 받기
    internal sealed record Received(int Changed, int Added, int Removed, int Pipes, int Nodes, int Bad, string Units, string Note);

    /// <summary>
    /// EPANET 에서 고친 값(관경 · 조도 · 부손실 · 상태 · 길이 · 표고 · 수요 · 배수지 수두)을 우리 자료(Edits)로 — 해석 받기(Apply) · 고칠 때마다 받기(Pull)가 같이 쓴다.
    /// 자리 지문 = 보낸 짝 표의 자리(캐드 모양 — EPANET 에서 옮긴 자리는 안 받고 되돌리므로).
    /// <paramref name="reshaped"/> = EPANET 에서 모양이 바뀐 관(ShapeDiff) — 그 관의 길이만 안 받는다(모양은 되돌리므로 길이도 캐드 모양에서).
    /// </summary>
    private static (int Applied, int LostHead, EpaDockInp.Changes Ch, HydroProject P) TakeEdits(Database db, EpaDockInp.Data back, HashSet<string>? reshaped)
    {
        var ch = EpaDockInp.Diff(Sent!, back);
        var p = HydroOps.Load(db);
        int applied = 0;
        string EndsOf(string id) => _links.TryGetValue(id, out var l) && l.Pts.Count >= 2 ? HydroEdits.AtText((l.Pts[0][0], l.Pts[0][1]), (l.Pts[^1][0], l.Pts[^1][1])) : "";
        string AtOf(string id) => _nodes.TryGetValue(id, out var n) ? HydroEdits.AtText((n.X, n.Y)) : "";
        foreach (var c in ch.Pipes)
        {
            bool skipLen = reshaped?.Contains(c.Id) == true;
            if (skipLen && c.Dia == null && c.Rough == null && c.Loss == null && c.Status == null) continue;      // 바뀐 것이 길이뿐(자동 길이) — 받을 값 없음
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
            if (!p.Edits.Nodes.TryGetValue(c.Id, out var e)) p.Edits.Nodes[c.Id] = e = new HydroEdits.NodeEdit();
            if (c.Elev is double z) e.Elev = z;
            if (c.Demand is double q) e.Demand = q;          // L/s(우리 자료의 단위)
            e.At = AtOf(c.Id);
            applied++;
        }
        int lostHead = 0;
        foreach (var (id, h) in ch.ReservoirHeads)
        {
            if (_nodes.TryGetValue(id, out var nm) && nm.Src >= 0 && nm.Src < p.Sources.Count) { p.Sources[nm.Src].Head = h; applied++; }
            else lostHead++;
        }
        // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] 캐드가 넣은 밸브 · 펌프에 EPANET 속성 창에서 넣은 값 — 받지 않으면 다음 다시 보내기가 처음 값(PRV 0 · POWER 1)으로 덮는다.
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
        if (lostSpecial > 0) PipeLog.Line($"[EPANET 도킹] 밸브 · 펌프 {lostSpecial}개의 값은 관 자료에서 그 밸브 · 펌프를 못 찾아 안 받음 — " + string.Join(", ", ch.Specials.Select(c => c.Id).Take(10)));
        if (applied > 0) HydroOps.Save(db, p);
        return (applied, lostHead, ch, p);
    }

    /// <summary>
    /// EPANET 이 해석 때 쓴 INP(글) · 이진 결과 파일 → 고친 값을 우리 자료(Edits)로 · 결과를 도면에. 명령 안(DHEPADOCKAPPLY)에서 부른다.
    /// 보낸 관망의 표식이 다르면 받지 않는다(예외).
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
        int shape = ShapeDiff(back, ShapeTol(backInp), out var reshaped, out string shapeDetail);
        var (applied, lostHead, ch, p) = TakeEdits(db, back, reshaped);
        Sent = back;      // 다음 견주기(값)의 기준 = 지금 EPANET · 모양의 기준(_cadSent)은 그대로 — 다음 고친 것 받기가 되돌림
        var res = EpaDockInp.Result(back, outPath);
        if (!res.Ok) throw new InvalidOperationException("EPANET 결과를 못 읽음 — " + res.Error);
        var (worst, periods) = EpaDockInp.Worst(back, res, p.Criteria);
        var verdicts = EpaDockInp.Judge(back, worst, p.Criteria);
        long tJudge = sw.ElapsedMilliseconds; sw.Restart();
        int drawn = DrawResults(doc, back, worst, verdicts);
        long tDraw = sw.ElapsedMilliseconds;
        OdResults(doc, back, worst);      // ★[JACK 1205] 연동 중 적어 둔 OD 줄에 해석 결과 · EPANET 이 쓴 값
        int bad = verdicts.Count(v => !v.Ok);
        string note = $"관 {back.Pipes.Count:N0} · 절점 {back.Junctions.Count:N0} · 부적합 {bad:N0}" + (applied > 0 ? $" · EPANET 에서 고친 값 {applied}개 받음" : "")
            + (lostHead > 0 ? $" · 배수지 수두 {lostHead}개는 공급 점을 못 찾아 안 받음" : "")
            // ★[JACK 1205 «모양의 주인은 캐드»] 고친 것 받기(Pull)와 같은 말 · 해석 결과를 보는 중이라 여기서는 다시 보내지 않는다(EPANET 이 고친 것을 보내면 받기가 되돌림)
            + (shape > 0 ? " · " + ShapeNote(shape, false) : "")
            + (periods > 1 ? $" · 시간 모의 {periods}시각 — 가장 나쁜 값으로 판정" : "");
        LastNote = $"{DateTime.Now:HH:mm} 결과 반영 — " + note;
        PipeLog.Line("[EPANET 도킹] " + LastNote + (shapeDetail.Length > 0 ? " · 안 받은 모양: " + shapeDetail : "")
            + $" · 걸린 시간: 받은 값 견주기 {tDiff} ms · 결과 읽기 · 판정 {tJudge} ms · 그리기 {tDraw} ms(객체 {drawn:N0})");
        return new Received(applied, ch.Added.Count, ch.Removed.Count, back.Pipes.Count, back.Junctions.Count, bad, back.Units, note);
    }

    /// <summary>
    /// 결과를 도면에: 관 = 판정 색(적합 초록 · 부적합 빨강 · 결과 없음 회색)의 굵은 선 + «관경 · 유량 · 유속», 절점 = 동그라미 + «수압». 전에 그린 것은 지우고.
    /// 큰 관망(관 3,000 넘게)은 부적합인 것만 글을 단다(객체가 너무 많아지지 않게 — 검토 1204).
    /// </summary>
    internal static int DrawResults(Document doc, EpaDockInp.Data net, HydroResult res, List<HydroCriteria.Verdict> verdicts)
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
        short ColorOf(string tag) => bad.Contains(tag) ? (short)1 : ok.Contains(tag) ? (short)3 : (short)8;
        void Text(P2 at, double ang, string s, short color, string tag)
        {
            // 거꾸로 읽히지 않게(90° ~ 270° 는 뒤집음)
            double a = ang;
            while (a > Math.PI / 2) a -= Math.PI;
            while (a < -Math.PI / 2) a += Math.PI;
            var ap = new Point3d(at.X - Math.Sin(a) * h * 0.4, at.Y + Math.Cos(a) * h * 0.4, 0);
            var t = new DBText { TextString = s, Height = h, TextStyleId = style, Rotation = a, Position = ap, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextBottom, AlignmentPoint = ap };
            Put(t, lt, color, tag);
            try { t.AdjustAlignment(db); } catch { }      // 가운데 맞춤 글은 도면에 넣은 뒤 자리를 다시 셈
        }
        foreach (var l in Cur.Links)
        {
            if (l.Pts.Count < 2) continue;
            string tag = "L:" + l.Id;
            short c = ColorOf(tag);
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int k = 0; k < l.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(l.Pts[k][0], l.Pts[k][1]), 0, 0, 0);
            pl.ConstantWidth = h * 0.3;
            Put(pl, lp, c, tag);
            if (!res.Pipes.TryGetValue(l.Id, out var o) || (big && !bad.Contains(tag))) continue;
            // 글 자리 = 가장 긴 토막의 가운데
            int best = 0; double bl = -1;
            for (int k = 0; k + 1 < l.Pts.Count; k++) { double d = Dist(Pt(l.Pts[k]), Pt(l.Pts[k + 1])); if (d > bl) { bl = d; best = k; } }
            var a0 = Pt(l.Pts[best]); var a1 = Pt(l.Pts[best + 1]);
            var mid = new P2((a0.X + a1.X) / 2, (a0.Y + a1.Y) / 2);
            double ang = Math.Atan2(a1.Y - a0.Y, a1.X - a0.X);
            string dia = net.Pipes.TryGetValue(l.Id, out var ip) ? $"D{ip.Dia:0} · " : "";
            Text(mid, ang, $"{dia}{Math.Abs(o.Flow).ToString("#,0.##", CultureInfo.InvariantCulture)} {units} · {Math.Abs(o.Velocity):0.00} m/s", c, tag);
        }
        foreach (var n in Cur.Nodes)
        {
            string tag = "N:" + n.Id;
            bool src = n.Kind != "Junction";
            short c = src ? (short)5 : ColorOf(tag);
            Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, h * (src ? 0.9 : 0.55)), ln, c, tag);
            if (res.Nodes.TryGetValue(n.Id, out var o) && (!big || src || bad.Contains(tag)))
                Text(new P2(n.X + h * 1.2, n.Y - h * 1.6), 0, src ? $"{n.Id} H={o.Head:0.0} m" : $"{o.Pressure:0.0} m", c, tag);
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
            foreach (var e in list) { try { tm.EraseTransient(e, new IntegerCollection()); } catch { } e.Dispose(); }
        }
        catch { }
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
        try { d?.Editor.UpdateScreen(); } catch { }      // ★[JACK 1205 EPANET Esc → SEL NONE] 명령 밖(통로)에서 지워도 강조가 바로 사라지게(ClearMarks 와 같음)
    }

    /// <summary>앞 도면에 남은 옛 강조를 지운다(한가할 때).</summary>
    private static void EraseStale()
    {
        var act = AcadApp.DocumentManager.MdiActiveDocument;
        for (int i = _stale.Count - 1; i >= 0; i--) if (ReferenceEquals(_stale[i].D, act)) { EraseNow(_stale[i].E); _stale.RemoveAt(i); }
    }

    /// <summary>EPANET 에서 고른 것(속성 창 제목 «Junction 11» · «Pipe 110» …)을 도면에서 강조 — 화면 그림만(도면의 고르기는 그대로). 화면 밖이면 그쪽으로 옮긴다(한가할 때).</summary>
    internal static void Highlight(string kind, string id)
    {
        if (Doc == null || Cur == null || PipeLog.Headless) return;
        if (!ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, Doc)) return;      // 다른 도면을 보는 중 — 그 도면에 그리지 않음(검토 1204)
        ClearHighlight();
        var pts = new List<P2>();
        bool node = kind is "Junction" or "Reservoir" or "Tank";
        if (node && _nodes.TryGetValue(id, out var n)) pts.Add(new P2(n.X, n.Y));
        else if (!node && _links.TryGetValue(id, out var l)) pts.AddRange(l.Pts.Select(Pt));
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
            _panTo = pts;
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
            foreach (var x in _stale.Where(x => ReferenceEquals(x.D, e.Document))) _orphans.AddRange(x.E);
            _stale.RemoveAll(x => ReferenceEquals(x.D, e.Document));
            if (ReferenceEquals(e.Document, Doc)) { EpaDock.Close(); Forget(); }
        };
        foreach (Document d in AcadApp.DocumentManager) Watch(d);
        AcadApp.DocumentManager.DocumentCreated += (_, e) => Watch(e.Document);
    }

    private static readonly HashSet<Document> _watched = new();
    private static void Watch(Document d)
    {
        if (!_watched.Add(d)) return;
        try { d.ImpliedSelectionChanged += (_, _) => { if (ReferenceEquals(d, Doc)) _selDirty = true; }; } catch { }
        // ★[JACK 1205] 지도의 객체 자료 편집 명령이 끝나면 OD 를 모두 견줘 본다(연동 중)
        try { d.CommandEnded += (_, e) => { if (Linked && ReferenceEquals(d, Doc) && IsOdCommand(e.GlobalCommandName)) _odCheckAll = true; }; } catch { }
        // ★[JACK 1205 «도면상에 여러 표시가 있다가 하나를 수정하면 한번에 표시들이 다 사라져»] 명령이 끝나면(마침 · 취소 · 실패) 표시를 다시 그린다 —
        //   그 명령이 화면을 새로 그리며 화면 그림(transient)을 걷어 가도 남은 것이 되살아나게. 우리 연동 명령(DHEPADOCK…)은 끝에서 스스로 그림.
        void Again(CommandEventArgs e) { if (Linked && ReferenceEquals(d, Doc) && !e.GlobalCommandName.StartsWith("DHEPADOCK", StringComparison.OrdinalIgnoreCase)) _marksAgain = true; }
        try { d.CommandEnded += (_, e) => Again(e); d.CommandCancelled += (_, e) => Again(e); d.CommandFailed += (_, e) => Again(e); } catch { }
        // ★[JACK 1205 되돌리기] 되돌리기 뒤 첫 보내기는 분기 자리 캐드 선을 안 자름(위 AfterUndo) · ★[검토 1205 N1] 되돌리기가 실제로 바꿨을 때만 다시 보냄 —
        //   시작(BeforeUndo)부터 끝(마침 · 취소 · 실패)까지 선 사건을 모아 견줌
        try
        {
            d.CommandWillStart += (_, e) => BeforeUndo(d, e.GlobalCommandName);
            d.CommandEnded += (_, e) => AfterUndo(d, e.GlobalCommandName); d.CommandCancelled += (_, e) => AfterUndo(d, e.GlobalCommandName);
            d.CommandFailed += (_, e) => AfterUndo(d, e.GlobalCommandName);
        }
        catch { }
    }

    /// <summary>한가할 때: EPANET 결과 받기(명령으로) · 화면 옮기기 · 도면에서 고른 관 → EPANET 찾기.</summary>
    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_stale.Count > 0) try { EraseStale(); } catch { }
        var doc = Doc;
        if (doc == null) return;
        try
        {
            if (!ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc)) return;
            bool quiet;
            try { quiet = doc.Editor.IsQuiescent; } catch { return; }
            if (!quiet) return;
            if (_marksAgain) { _marksAgain = false; if (WarnLoose.Count + WarnTouch.Count > 0) DrawMarks(doc); }      // 명령 뒤 표시 다시 그리기(위 Watch)
            // ③ EPANET 해석 결과 — 반영은 명령 안에서(되돌리기 · 문서 잠금이 한 묶음 — 검토 1204)
            if (EpaDock.HasRun)
            {
                // 보낸 명령이 묻히면(리본 매크로 ^C^C · 치던 글) 5초 뒤 다시 보낸다(재검토 1204)
                if (!_applyAsked || (DateTime.UtcNow - _applyAt).TotalSeconds > 5) { _applyAsked = true; _applyAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKAPPLY ", true, false, false); }
            }
            else _applyAsked = false;
            // ★[검토 1205 Q-a] 되돌리기 사이 고쳐진 선 — OD 기준을 지금 OD 로(되돌린 OD 를 사람이 고친 값으로 보지 않게 · 관 자료를 바꾼 되돌리기면 다시 보내기가 모두 읽음)
            if (Linked && _odStale.Count > 0 && !_odRebaseAll)
            {
                var hs = _odStale.ToList();
                _odStale.Clear();
                if (_odBase.Count > 0 && !EpaOd.Unavailable) using (doc.LockDocument()) OdRebase(doc, hs);
            }
            // ★[JACK 1205] OD 를 고쳤는지 — 지도 명령이 끝났으면 전부 · 고르기가 바뀌었으면 앞서 고른 선(속성 창에서 고친 뒤 다른 것을 고르거나 Esc)
            if (Linked && _odBase.Count > 0 && (_odCheckAll || (_selDirty && _selWatch.Count > 0)))
            {
                var hs = _odCheckAll ? _odBase.Keys.ToList() : _selWatch.ToList();
                _odCheckAll = false;
                using (doc.LockDocument()) OdCheck(doc, hs);
            }
            // ★[JACK 1205] EPANET 에서 고친 것(EXPORTED) — 먼저 받는다(받기 전에 캐드 모양을 다시 보내면 EPANET 에서 고친 것이 덮인다)
            if (_pullPath != null)
            {
                if (!_pullAsked || (DateTime.UtcNow - _pullAt).TotalSeconds > 5) { _pullAsked = true; _pullAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKPULL ", true, false, false); }
            }
            // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] EPANET 이 부탁한 관 위 넣기(ADDON) — EPANET 에서 고친 것을 다 받은 뒤(EXPORT 중이면 기다림) · 보낸 명령이 묻히면 5초 뒤 다시
            else if (Linked && AddOnPending)
            {
                if (!ExportBusy && (!_addAsked || (DateTime.UtcNow - _addAt).TotalSeconds > 5)) { _addAsked = true; _addAt = DateTime.UtcNow; doc.SendStringToExecute("DHEPADOCKADDON ", true, false, false); }
            }
            // 실시간 연동: 도면이 바뀌고 1초가 지났으면(명령이 끝나 한가함) EPANET 에 다시 적용 — 보낸 명령이 묻히면 5초 뒤 다시
            else if (Linked && _dirty && (DateTime.UtcNow - _dirtyAt).TotalSeconds > 1 && (!_syncAsked || (DateTime.UtcNow - _syncAt).TotalSeconds > 5))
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
            if (_selDirty)
            {
                _selDirty = false;
                var r = doc.Editor.SelectImplied();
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
                            if (hit != null) break;
                        }
                    string key = (hitNode ? "N:" : "L:") + hit;
                    if (hit != null && key != _lastSentSel) { _lastSentSel = key; PipeLog.Line($"[EPANET 도킹] 도면에서 고름 → EPANET 찾기 {(hitNode ? "Node" : "Link")} {hit}"); EpaDock.Find(hitNode, hit); }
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
