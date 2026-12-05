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
///   모양(관을 더하고 지우는 것)은 캐드에서만 — EPANET 에서 더하거나 지운 것은 세어서 알리기만 한다(제 판단: 설계 평면선과 상시 연동은 모양을 캐드가 쥐어야 꼬이지 않음).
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
        int odIn = PipeLog.Headless || _odBase.Count == 0 || !ReferenceEquals(Doc, doc) ? 0 : OdPull(doc, s);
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
        using (var trH = db.TransactionManager.StartOpenCloseTransaction())
            foreach (var rp in s.P.Pipes)
            {
                if (!rp.Source.StartsWith("DWG:", StringComparison.Ordinal)) continue;
                string h = rp.Source[4..];
                srcHandles.Add(h);
                try
                {
                    if (db.TryGetObjectId(new Handle(Convert.ToInt64(h, 16)), out var oid) && !oid.IsErased && trH.GetObject(oid, OpenMode.ForRead) is Entity he) netLayers.Add(he.Layer);
                }
                catch { }
            }
        _srcHandles = srcHandles; _netLayers = netLayers;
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
            + (LastSyncNote.Length > 0 ? " · " + LastSyncNote : "");
        // ★[1204 «단계마다 로그»] 어디가 느린지 실사용 기록으로 보게 걸린 시간을 남긴다
        PipeLog.Line($"[EPANET 도킹] 보냄 — {path} · 표식 {map.Token} · {summary} · 걸린 시간: 자료 읽기 {tLoad} ms · 관망 만들기 {tBuild} ms · 알림 세기 {tWarn} ms · 저장 {tSave} ms · INP · 짝 표 {sw.ElapsedMilliseconds} ms");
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
        if (!ReferenceEquals(Doc, doc)) { _odBase.Clear(); _selWatch.Clear(); }      // 다른 도면 — 손잡이가 다른 도면의 것
        Doc = doc; Cur = map; Sent = EpaDockInp.Read(inpText);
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
    private static Database? _watchDb;
    private static bool _dirty, _syncAsked;
    private static DateTime _dirtyAt, _syncAt;

    internal static void SetLinked(bool on)
    {
        Linked = on;
        if (!on) lock (_addOns) _addOns.Clear();      // 끊으면 받아 둔 관 위 넣기(ADDON)도 버림(다시 켤 때 옛 부탁이 들어가지 않게)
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
        if (_watchDb != null) { try { _watchDb.ObjectAppended -= OnAppended; _watchDb.ObjectModified -= OnModified; _watchDb.ObjectErased -= OnErased; } catch { } }
        _watchDb = db;
        db.ObjectAppended += OnAppended; db.ObjectModified += OnModified; db.ObjectErased += OnErased;
    }

    private static bool IsLineLike(DBObject o) => o is Line or Autodesk.AutoCAD.DatabaseServices.Polyline or Polyline2d or Polyline3d;

    private static void OnAppended(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_pulling || !Linked || !IsLineLike(e.DBObject) || e.DBObject is not Entity ent) return;      // EPANET 에서 더한 관(우리가 그림)은 PullShape 가 관 자료에 넣음
            if (ent.OwnerId != SymbolUtilityServices.GetBlockModelSpaceId(ent.Database) || !_netLayers.Contains(ent.Layer)) return;
            lock (_newIds) _newIds.Add(ent.ObjectId);
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
    }

    private static void OnModified(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (_odWriting || _pulling) return;      // 우리가 OD 를 적느라 · EPANET 에서 고친 모양을 넣느라 연 것(★1205 — 다시 보내기가 끝없이 돌지 않게)
            if (!Linked || e.DBObject.IsErased || !IsLineLike(e.DBObject)) return;
            if (!_srcHandles.Contains(e.DBObject.Handle.ToString())) return;
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
    }

    private static void OnErased(object? sender, ObjectErasedEventArgs e)
    {
        try
        {
            if (_pulling || !Linked || e.DBObject == null || !_srcHandles.Contains(e.DBObject.Handle.ToString())) return;
            _dirty = true; _dirtyAt = DateTime.UtcNow;
        }
        catch { }
    }

    /// <summary>모아 둔 «새 선»(관망 레이어에 그린 것)을 관으로 넣는다 — DHEPADOCKSYNC 안. 돌려줌 = 넣은 관 수.</summary>
    internal static int TakeNewLines(Document doc)
    {
        List<ObjectId> ids;
        lock (_newIds) { ids = _newIds.Where(i => !i.IsNull && !i.IsErased).Distinct().ToList(); _newIds.Clear(); }
        _dirty = false; _syncAsked = false;
        if (ids.Count == 0) return 0;
        var db = doc.Database;
        var p = HydroOps.Load(db);
        var have = new HashSet<string>(p.Pipes.Select(q => q.Source));
        var add = HydroOps.FromEntities(db, ids, p.Defaults.PipeDia > 0 ? p.Defaults.PipeDia : 150).Where(r => !have.Contains(r.Source)).ToList();
        if (add.Count == 0) return 0;
        p.Pipes.AddRange(add);
        HydroOps.Save(db, p);
        PipeLog.Line($"[EPANET 도킹] 연동 — 새 관 {add.Count}개 넣음(관경 = 객체 속성 → 레이어 이름의 숫자 → 기본값)");
        return add.Count;
    }

    /// <summary>연동을 끊는다(도면을 닫을 때).</summary>
    internal static void Forget()
    {
        Doc = null; Cur = null; Sent = null; _links.Clear(); _nodes.Clear(); _byHandle.Clear(); _odBase.Clear(); _selWatch.Clear();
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
        if (EpaOd.Unavailable || !Linked) return;
        var db = doc.Database;
        var ids = new Dictionary<ObjectId, string>();
        foreach (string h in handles) { if (!_odBase.ContainsKey(h)) continue; var oid = CivilUtil.FromHandle(db, h); if (!oid.IsNull && !oid.IsErased) ids[oid] = h; }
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

    // ───────────────────────────────────────────────────────── ④ EPANET 에서 고친 것 받기(값 + 모양 · 고칠 때마다)
    // ★[JACK 1205 «반대로 INP 를 수정했을 때 캐드에 반영이 안 돼» → 고름: 값 + 모양까지 · 절점 옮기면 선이 따라감 · 새 관 = 관망의 관 레이어 ·
    //   지운 관 = 그 부분만 지움 · 고칠 때마다 바로]
    //   EPANET 이 고칠 때마다 CHANGED → 캐드가 EXPORT(지금 관망을 지도까지 INP 로) → EXPORTED → 한가할 때 DHEPADOCKPULL:
    //   · 값: 해석 받기와 같은 규칙(TakeEdits) · 모양(PullShape): 옮긴 절점 = 그 자리의 선 꼭짓점(선 가운데 분기 자리면 꼭짓점을 넣어) · 꺾인 점(한 선 = 한 관) ·
    //     더한 관 = 관망의 관 레이어(가장 많은 것)에 폴리선 · 지운 관 = 선 통째(그 선의 관이 다 지워짐) 또는 그 토막만 잘라 냄(남은 조각은 새 선 · 관경 · 조도는 그 자리 관의 값)
    //   · 모양이 바뀌면 곧바로 다시 보내(골격만) 이름 · 짝 표를 맞춘다 · 밸브 · 펌프를 더하고 지운 것은 알리기만(캐드에서)
    private static string? _pullPath;
    private static bool _pullAsked, _pulling;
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

    /// <summary>점이 선 위(평면 거리 tol 안 · 호는 참 호로)인가.</summary>
    private static bool OnLine(Curve c, P2 q, double tol)
    {
        try
        {
            var on = c.GetClosestPointTo(new Point3d(q.X, q.Y, c.StartPoint.Z), Vector3d.ZAxis, false);
            return Dist(new P2(on.X, on.Y), q) <= tol;
        }
        catch { return false; }
    }

    private static double PathDist(List<double[]> pts, P2 q)
    {
        double best = double.MaxValue;
        for (int k = 0; k + 1 < pts.Count; k++) best = Math.Min(best, SegDist(Pt(pts[k]), Pt(pts[k + 1]), q));
        return pts.Count == 1 ? Dist(Pt(pts[0]), q) : best;
    }

    private static List<P2> CurvePts(Curve c, Transaction tr)
    {
        // 관망이 도면 선을 읽는 것과 같은 규칙(호를 잘게 — ★1205 OSNAP) · 그 밖의 곡선은 양 끝
        var res = c is Autodesk.AutoCAD.DatabaseServices.Polyline or Line or Polyline2d or Polyline3d ? HydroOps.EntityPts(tr, c) : new List<P2>();
        if (res.Count < 2) res = new() { new P2(c.StartPoint.X, c.StartPoint.Y), new P2(c.EndPoint.X, c.EndPoint.Y) };
        return res;
    }

    /// <summary>EPANET 에서 고친 모양을 도면 선 · 관 자료에. 돌려줌 = 바뀐 수. <paramref name="reshaped"/> = 모양이 바뀐 관 이름(길이는 그 모양에서).</summary>
    private static int PullShape(Document doc, EpaDockInp.Data back, List<string> notes, HashSet<string> reshaped, HashSet<string> dropped, double tol)
    {
        if (Cur == null || back.Coords.Count == 0) return 0;
        var db = doc.Database;
        var moves = new List<(P2 From, P2 To)>();
        var srcMoves = new List<(int Src, P2 To)>();
        foreach (var nd in Cur.Nodes)
        {
            if (!back.Coords.TryGetValue(nd.Id, out var q)) continue;
            var a = new P2(nd.X, nd.Y);
            if (Dist(a, q) <= tol) continue;
            moves.Add((a, q));
            if (nd.Src >= 0) srcMoves.Add((nd.Src, q));
        }
        var removed = Cur.Links.Where(l => l.Kind == "Pipe" && !back.Pipes.ContainsKey(l.Id)).ToList();
        var added = back.Pipes.Values.Where(bp => !_links.ContainsKey(bp.Id)).ToList();
        var bent = new List<(LinkMap L, List<P2> Inner)>();
        foreach (var l in Cur.Links)
        {
            if (l.Kind != "Pipe" || l.Handle.Length == 0 || !back.Pipes.ContainsKey(l.Id) || l.Pts.Count < 2) continue;
            if (!_byHandle.TryGetValue(l.Handle, out var ids) || ids.Count != 1) continue;      // 한 선 = 한 관일 때만(여러 관으로 나뉜 선의 꺾인 점은 캐드에서)
            var inner = back.Verts.TryGetValue(l.Id, out var vv) ? vv : new List<P2>();
            var old = l.Pts.Skip(1).Take(l.Pts.Count - 2).Select(Pt).ToList();
            if (inner.Count != old.Count || inner.Zip(old).Any(z => Dist(z.First, z.Second) > tol)) bent.Add((l, inner));
        }
        int vk = back.Pumps.Concat(back.Valves).Count(id => !_links.ContainsKey(id)) + Cur.Links.Count(l => l.Kind != "Pipe" && !back.Pumps.Contains(l.Id) && !back.Valves.Contains(l.Id));
        if (vk > 0) notes.Add($"밸브 · 펌프를 더하거나 지운 것 {vk}개는 캐드에서(안 받음)");
        if (moves.Count + removed.Count + added.Count + bent.Count == 0) return 0;

        var p = HydroOps.Load(db, saveSynced: false);
        bool pChanged = false;
        int n = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            Entity? Ent(string h)
            {
                var oid = CivilUtil.FromHandle(db, h);
                return oid.IsNull || oid.IsErased ? null : tr.GetObject(oid, OpenMode.ForRead) as Entity;
            }
            void Mark(string h) { if (_byHandle.TryGetValue(h, out var ids)) foreach (string id in ids) reshaped.Add(id); }
            // 관망의 관 레이어 = 관망에 든 선이 가장 많은 레이어
            var layerCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string h in _srcHandles) if (Ent(h) is Entity e0) layerCount[e0.Layer] = (layerCount.TryGetValue(e0.Layer, out int c0) ? c0 : 0) + 1;
            string netLayer = layerCount.Count > 0 ? layerCount.OrderByDescending(kv => kv.Value).First().Key : (_netLayers.FirstOrDefault() ?? "0");

            // ① 꺾인 점(한 선 = 한 관): 선의 점 = 시작 절점 + 꺾인 점 + 끝 절점(EPANET 의 자리 · 선의 방향은 그대로)
            foreach (var (l, inner) in bent)
            {
                if (Ent(l.Handle) is not Autodesk.AutoCAD.DatabaseServices.Polyline pl || !back.Pipes.TryGetValue(l.Id, out var bp)
                    || !back.Coords.TryGetValue(bp.N1, out var a) || !back.Coords.TryGetValue(bp.N2, out var b)) { notes.Add($"관 {l.Id} 꺾인 점 — 폴리선이 아니라 안 받음"); continue; }
                var pts = new List<P2> { a }; pts.AddRange(inner); pts.Add(b);
                // ★[검토 1205 높음 · 재검토 신4] 꼭짓점은 폴리선 좌표계(OCS)로 바꿔 쓴다 — 거울 복사한 폴리선(법선 −Z)도 제자리에서
                if (pts.Any(q => CivilUtil.ToOcs(pl, q) == null)) { notes.Add($"관 {l.Id} 꺾인 점 — 세워진 폴리선이라 안 받음 · 캐드에서"); continue; }
                var s0w = pl.GetPoint3dAt(0);
                var s0 = new P2(s0w.X, s0w.Y);
                if (Dist(s0, Pt(l.Pts[0])) > Dist(s0, Pt(l.Pts[^1]))) pts.Reverse();
                pl.UpgradeOpen();
                while (pl.NumberOfVertices > pts.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
                for (int k = 0; k < pts.Count; k++)
                {
                    var v = CivilUtil.ToOcs(pl, pts[k])!.Value;
                    if (k < pl.NumberOfVertices) { pl.SetPointAt(k, v); pl.SetBulgeAt(k, 0); }
                    else pl.AddVertexAt(k, v, 0, 0, 0);
                }
                Mark(l.Handle); n++;
            }
            // ② 옮긴 절점: 그 자리의 선 꼭짓점을 새 자리로 · 선 가운데의 분기 자리(닿은 관에서 나뉜 곳)면 꼭짓점을 넣어 옮김
            //   꼭짓점은 세계 좌표로 견주고 폴리선 좌표계로 쓴다(거울 복사한 폴리선도 — 재검토 1205 신4)
            if (moves.Count > 0)
                foreach (string h in _srcHandles.ToList())
                {
                    var e1 = Ent(h);
                    bool changed = false;
                    if (e1 is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
                    {
                        foreach (var (from, to) in moves)
                        {
                            if (CivilUtil.ToOcs(pl, to) is not Point2d tv) continue;      // 세워진 폴리선
                            bool hit = false;
                            int nv = pl.NumberOfVertices;
                            for (int k = 0; k < nv; k++)
                            {
                                var q = pl.GetPoint3dAt(k);
                                if (Dist(new P2(q.X, q.Y), from) > tol) continue;
                                if (!pl.IsWriteEnabled) pl.UpgradeOpen();
                                // 앞 · 뒤 토막 길이에 견줘 멀리 옮기면 그 토막의 호를 펴서 곧게(가운데 넣기와 같은 규칙 — 재검토 1205 낮음 3)
                                foreach (int sg in new[] { k - 1, k })
                                {
                                    if (sg < 0 && !pl.Closed || sg >= nv - 1 && !pl.Closed) continue;
                                    int s0 = (sg + nv) % nv;
                                    var b0 = pl.GetPoint3dAt(s0); var b1 = pl.GetPoint3dAt((s0 + 1) % nv);
                                    if (Dist(from, to) > 0.1 * Dist(new P2(b0.X, b0.Y), new P2(b1.X, b1.Y))) pl.SetBulgeAt(s0, 0);
                                }
                                pl.SetPointAt(k, tv); hit = true;
                            }
                            if (hit) { changed = true; continue; }
                            // 선 가운데(꼭짓점 아님)의 분기 자리 — 참 선 위에서 찾는다(★검토 1205: 호 토막은 현에서 벌어져 못 찾았다).
                            // 그 토막에 꼭짓점을 넣고(호면 볼록을 그 자리의 각으로 둘로 나눔 — 호의 매개변수는 각에 비례) 새 자리로 옮긴다
                            if (!OnLine(pl, from, tol)) continue;
                            var on = pl.GetClosestPointTo(new Point3d(from.X, from.Y, pl.StartPoint.Z), Vector3d.ZAxis, false);
                            double prm = pl.GetParameterAtPoint(on);
                            int seg = (int)Math.Floor(prm);
                            double t = prm - seg;
                            if (seg < 0 || seg >= pl.NumberOfVertices || t <= 1e-9 || t >= 1 - 1e-9) continue;
                            if (CivilUtil.ToOcs(pl, new P2(on.X, on.Y)) is not Point2d ov) continue;
                            double th = 4 * Math.Atan(pl.GetBulgeAt(seg));
                            // 토막 길이에 견줘 멀리 옮기면 호를 펴서 곧게(볼록을 그대로 두면 큰 고리가 생김 — 재검토 1205 낮음 8)
                            var a0 = pl.GetPoint3dAt(seg); var a1 = pl.GetPoint3dAt((seg + 1) % pl.NumberOfVertices);
                            if (Dist(new P2(on.X, on.Y), to) > 0.1 * Dist(new P2(a0.X, a0.Y), new P2(a1.X, a1.Y))) th = 0;
                            if (!pl.IsWriteEnabled) pl.UpgradeOpen();
                            pl.AddVertexAt(seg + 1, ov, Math.Tan(th * (1 - t) / 4), 0, 0);
                            pl.SetBulgeAt(seg, Math.Tan(th * t / 4));
                            pl.SetPointAt(seg + 1, tv);
                            changed = true;
                        }
                    }
                    else if (e1 is Line ln)
                    {
                        foreach (var (from, to) in moves)
                        {
                            if (Dist(new P2(ln.StartPoint.X, ln.StartPoint.Y), from) <= tol) { if (!ln.IsWriteEnabled) ln.UpgradeOpen(); ln.StartPoint = new Point3d(to.X, to.Y, ln.StartPoint.Z); changed = true; }
                            if (Dist(new P2(ln.EndPoint.X, ln.EndPoint.Y), from) <= tol) { if (!ln.IsWriteEnabled) ln.UpgradeOpen(); ln.EndPoint = new Point3d(to.X, to.Y, ln.EndPoint.Z); changed = true; }
                        }
                    }
                    if (changed) { Mark(h); n++; }
                }
            foreach (var (src, to) in srcMoves) if (src < p.Sources.Count) { p.Sources[src].At = to; pChanged = true; n++; }
            // ③ 지운 관: 그 선의 관이 다 지워졌으면 선을 지움 · 일부 토막이면 그 토막의 양 끝에서 잘라 그 조각만 버림
            foreach (var g in removed.GroupBy(l => l.Handle))
            {
                if (g.Key.Length == 0) { notes.Add($"관 {string.Join(",", g.Select(l => l.Id))} — 도면 선이 없는 관(신설 노선)이라 캐드에서 지울 것"); continue; }
                if (Ent(g.Key) is not Curve cv) continue;
                var pieces = Cur.Links.Where(l => l.Handle == g.Key).ToList();
                if (g.Count() >= pieces.Count) { cv.UpgradeOpen(); cv.Erase(); n++; continue; }
                var prms = new List<double>();
                bool atStart = false;
                foreach (var l in g)
                    foreach (var q in new[] { Pt(l.Pts[0]), Pt(l.Pts[^1]) })
                    {
                        var on = cv.GetClosestPointTo(new Point3d(q.X, q.Y, cv.StartPoint.Z), false);
                        double prm = cv.GetParameterAtPoint(on);
                        if (prm > cv.StartParam + 1e-9 && prm < cv.EndParam - 1e-9) { if (!prms.Any(x => Math.Abs(x - prm) < 1e-9)) prms.Add(prm); }
                        else atStart = true;
                    }
                prms.Sort();
                // 닫힌 선은 지운 토막이 시점에 닿을 때만 시작 매개변수도 넣어 자른다 — 그때 하나로만 자르면 고리 전체가 한 조각으로 돌아와 반쪽만 지울 수 없다(재검토 1205 Q1) ·
                // 시점에 안 닿으면 넣지 않는다(남는 쪽이 시점에서 괜히 둘로 쪼개지지 않게 — 4차 검토 낮음)
                if (cv.Closed && atStart && prms.Count > 0) prms.Insert(0, cv.StartParam);
                var parts = prms.Count > 0 ? cv.GetSplitCurves(new DoubleCollection(prms.ToArray())) : new DBObjectCollection();
                var raw = p.Pipes.FirstOrDefault(r => r.Source == "DWG:" + g.Key);
                var gone = g.Select(l => l.Id).ToHashSet();
                int kept = 0;
                foreach (DBObject o in parts)
                {
                    if (o is not Curve part) { o.Dispose(); continue; }
                    var mp3 = part.GetPointAtDist(part.GetDistanceAtParameter(part.EndParam) / 2);
                    var mid = new P2(mp3.X, mp3.Y);
                    var near = pieces.OrderBy(l => PathDist(l.Pts, mid)).First();      // 이 조각 = 가장 가까운 토막
                    if (gone.Contains(near.Id)) { part.Dispose(); continue; }
                    part.SetPropertiesFrom(cv);
                    ms.AppendEntity(part); tr.AddNewlyCreatedDBObject(part, true);
                    double dia = back.Pipes.TryGetValue(near.Id, out var nb) && nb.Dia > 0 ? nb.Dia : raw?.DiaMm ?? p.Defaults.PipeDia;
                    double rough = nb != null && nb.Rough > 0 ? nb.Rough : raw?.Rough ?? p.Defaults.PipeRough;
                    p.Pipes.Add(new RawPipe { Pts = CurvePts(part, tr), DiaMm = dia, Rough = rough, Existing = raw?.Existing ?? true, Source = "DWG:" + part.Handle, Label = part.Layer });
                    pChanged = true; kept++;
                }
                if (prms.Count == 0) { notes.Add($"관 {string.Join(",", gone)} — 선에서 그 토막을 못 찾음(안 지움)"); continue; }
                cv.UpgradeOpen(); cv.Erase();
                foreach (var l in pieces) dropped.Add(l.Id);
                n++;
            }
            // ④ 더한 관: 관망의 관 레이어에 폴리선(시작 절점 + 꺾인 점 + 끝 절점) · 관경 · 조도 = EPANET 의 값
            foreach (var bp in added)
            {
                if (!back.Coords.TryGetValue(bp.N1, out var a) || !back.Coords.TryGetValue(bp.N2, out var b)) { notes.Add($"새 관 {bp.Id} — 절점 자리 없음(안 그림)"); continue; }
                var pts = new List<P2> { a };
                if (back.Verts.TryGetValue(bp.Id, out var vv)) pts.AddRange(vv);
                pts.Add(b);
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = netLayer };
                for (int k = 0; k < pts.Count; k++) pl.AddVertexAt(k, new Point2d(pts[k].X, pts[k].Y), 0, 0, 0);
                ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                p.Pipes.Add(new RawPipe { Pts = pts, DiaMm = bp.Dia > 0 ? bp.Dia : p.Defaults.PipeDia, Rough = bp.Rough > 0 ? bp.Rough : p.Defaults.PipeRough, Existing = true, Source = "DWG:" + pl.Handle, Label = netLayer });
                pChanged = true; n++;
            }
            tr.Commit();
        }
        if (pChanged) HydroOps.Save(db, p);
        if (n > 0) notes.Insert(0, $"모양 — 옮긴 절점 {moves.Count} · 꺾인 점 {bent.Count} · 더한 관 {added.Count} · 지운 관 {removed.Count}");
        return n;
    }

    /// <summary>받아 둔 EPANET 관망(EXPORTED)을 캐드에 반영한다(DHEPADOCKPULL 명령 안). 돌려줌 = 알림 글 · 없으면 "". reshaped = 모양이 바뀜(곧 다시 보낼 것).</summary>
    internal static string Pull(Document doc, out bool reshaped)
    {
        reshaped = false;
        string? path = _pullPath;
        _pullPath = null; _pullAsked = false;
        if (path == null || Cur == null || Sent == null || !ReferenceEquals(doc, Doc) || !File.Exists(path)) return "";
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var rd = new StreamReader(fs, HydroRunner.InpEncoding())) text = rd.ReadToEnd();
        if (EpaDockInp.TokenOf(text) != Cur.Token) return "EPANET 관망이 보낸 것과 다름(EPANET 에서 다른 파일을 열었음?) → 안 받음 · [다시 보내기]";
        var back = EpaDockInp.Read(text);
        var notes = new List<string>();
        var shaped = new HashSet<string>();
        var dropped = new HashSet<string>();
        int shape, applied, lostHead;
        _pulling = true;
        try
        {
            shape = PullShape(doc, back, notes, shaped, dropped, ShapeTol(text));
            (applied, lostHead, _, _) = TakeEdits(doc.Database, back, shaped, dropped);
        }
        finally { _pulling = false; }
        reshaped = shape > 0;
        if (!reshaped) { Sent = back; OdResults(doc, back, new HydroResult()); }      // 모양이 그대로면 기준만 새로 · OD 의 입력 칸도
        if (shape == 0 && applied == 0 && notes.Count == 0) return "";
        string note = "EPANET 에서 고친 것 받음 — " + string.Join(" · ", new[] { applied > 0 ? $"값 {applied}개" : "" }.Concat(notes).Where(s => s.Length > 0))
            + (lostHead > 0 ? $" · 배수지 수두 {lostHead}개는 공급 점을 못 찾아 안 받음" : "");
        LastNote = $"{DateTime.Now:HH:mm} " + note;
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }

    // ───────────────────────────────────────────────────────── ⑤ EPANET 에서 관 위에 펌프 · 밸브(ADDON)
    // ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 해줘. 물론 끊어진 관은 자동으로 길이 조정되어야 해»]
    //   EPANET 은 부탁만 보낸다(«ADDON PUMP|VALVE x y 벌림 관ID» — 벌림 = EPANET 화면 16 px · 숫자는 소수점 «.») · 나누기는 캐드가(캐드 EPANET 모드의 넣기와 같은 규칙 —
    //   HydroOps.InsertOnPipe) → 다시 보내기(골격만). 설계 평면선은 한 줄 그대로 · 자료만 세 토막(관 · 펌프/밸브 · 관 — 원본 같음 · EPANET 모드와 같은 방식).
    //   EPANET 에서 고친 것을 덜 받았으면(CHANGED → EXPORT 중 · 받을 파일이 남음) 받기가 먼저 — 아니면 다시 보내기가 EPANET 에서 고친 것을 덮는다.
    private static readonly Queue<string> _addOns = new();
    private static bool _addAsked;
    private static DateTime _addAt, _exportAt;

    /// <summary>EPANET 이 ADDON 을 보냈다(통로) — 연동 중이면 모아 두고 한가할 때 넣는다(DHEPADOCKADDON). 아니면 안내만.</summary>
    internal static void PutAddOn(string arg)
    {
        if (!Linked || Doc == null)
        {
            EpaDock.Status("연동을 켠 뒤에 관 위에 펌프 · 밸브를 넣을 수 있음([EPANET 연동하기])");
            PipeLog.Line("[EPANET 도킹] ADDON 안 받음(연동 꺼짐) — " + arg);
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

    /// <summary>
    /// ADDON 한 건(«PUMP|VALVE x y 벌림 관ID»)대로 관을 나눠 펌프 · 밸브를 관 자료에 넣는다(DHEPADOCKADDON 명령 안 · 다시 보내기는 부르는 쪽).
    /// 찍은 자리의 관 = EPANET 이 맞힌 관(짝 표)이면 그 관 위로 옮긴 자리에서 같은 원본의 저장된 관 · 아니면 찍은 자리에서 가장 가까운 관(벌림 거리 안).
    /// 돌려줌 = 알림 글 · ok = 넣음. 못 넣으면(관이 아님 · 너무 짧음 · 밸브 · 펌프 위 …) 아무것도 안 바꾼다(관 자료를 저장하지 않음).
    /// </summary>
    internal static string AddOn(Document doc, string arg, out bool ok)
    {
        ok = false;
        string Fail(string why) { PipeLog.Line($"[EPANET 도킹] 관 위에 넣기 못 함 — {why} · {arg}"); return "관 위에 넣기 못 함 — " + why; }
        var t = arg.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        string kind = t.Length > 0 ? t[0].ToUpperInvariant() switch { "PUMP" => "Pump", "VALVE" => "Valve", _ => "" } : "";
        if (kind.Length == 0 || t.Length < 4 || !double.TryParse(t[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            || !double.TryParse(t[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) || !double.TryParse(t[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double gap))
            return Fail("부탁 글을 못 읽음");
        string what = kind == "Pump" ? "펌프" : "밸브", linkId = t.Length > 4 ? t[4] : "";
        if (Cur == null || !ReferenceEquals(doc, Doc)) return Fail("연동 중인 도면이 아님");
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);      // 못 넣으면 저장하지 않는다(넣으면 아래에서 한 번에)
        var stored = p.ToRaw();
        double reach = Math.Max(gap, 4 * p.Options.Tol);      // 찍은 자리에서 관까지 받아 주는 거리(EPANET 화면 16 px 쯤)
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
        string why = HydroOps.InsertOnPipe(p, stored, index, at, kind, gap,
            () => new HashSet<string>(_links.Keys.Concat(p.Names.Map.Where(kv => !kv.Key.StartsWith("N", StringComparison.Ordinal)).Select(kv => kv.Value))));
        if (why.Length > 0) return Fail(why);
        var head = stored.Pipes[index]; var mid = stored.Pipes[^2]; var far = stored.Pipes[^1];
        // 앞 토막(원래 이름)에 연동이 받아 둔 값의 자리 지문을 새 끝으로 — 옛 양 끝 그대로면 뒤 토막을 EPANET 에서 고칠 때 앞 토막의 값이 «주인 잃은 값»으로 빠진다
        if (p.Edits.Pipes.TryGetValue(p.Names.Of("P" + head.Uid), out var he) && he.At.Length > 0)
            he.At = HydroEdits.AtText((head.Pts[0].X, head.Pts[0].Y), (head.Pts[^1].X, head.Pts[^1].Y));
        p.TakePipes(stored);
        HydroOps.Save(db, p);
        ok = true;
        string note = $"EPANET 에서 {what} 넣음 — 관 {(linkId.Length > 0 ? linkId : "(가장 가까운 관)")} 을 둘로 나눠 그 사이에 · 두 절점 사이 {mid.Length:0.###} m · 양쪽 관 길이 {head.HydLength:0.###} + {far.HydLength:0.###} m(합 = 넣기 전 길이)";
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }

    // ───────────────────────────────────────────────────────── ③ 결과 받기
    internal sealed record Received(int Changed, int Added, int Removed, int Pipes, int Nodes, int Bad, string Units, string Note);

    /// <summary>
    /// EPANET 에서 고친 값(관경 · 조도 · 부손실 · 상태 · 길이 · 표고 · 수요 · 배수지 수두)을 우리 자료(Edits)로 — 해석 받기(Apply) · 고칠 때마다 받기(Pull)가 같이 쓴다.
    /// 자리 지문 = 받은 INP 에 절점 자리가 있으면 그 자리(EPANET 에서 옮긴 뒤의 자리 · Pull) · 없으면 보낸 짝 표의 자리.
    /// <paramref name="reshaped"/> = 이번에 모양이 바뀐 관 — 그 관의 길이는 안 받는다(길이는 바뀐 모양에서).
    /// </summary>
    private static (int Applied, int LostHead, EpaDockInp.Changes Ch, HydroProject P) TakeEdits(Database db, EpaDockInp.Data back, HashSet<string>? reshaped, HashSet<string>? dropped = null)
    {
        var ch = EpaDockInp.Diff(Sent!, back);
        var p = HydroOps.Load(db);
        int applied = 0;
        // 선을 잘라 새 선으로 바꾼 관(Pull — 지운 토막) = 옛 이름이 없어짐 · 관경 · 조도는 새 선의 관 자료에 들어감 → 옛 이름으로 값을 남기지 않음
        if (dropped != null) ch.Pipes.RemoveAll(c => dropped.Contains(c.Id));
        string EndsOf(string id)
        {
            if (back.Coords.Count > 0 && back.Pipes.TryGetValue(id, out var bp) && back.Coords.TryGetValue(bp.N1, out var a) && back.Coords.TryGetValue(bp.N2, out var b))
                return HydroEdits.AtText((a.X, a.Y), (b.X, b.Y));
            return _links.TryGetValue(id, out var l) && l.Pts.Count >= 2 ? HydroEdits.AtText((l.Pts[0][0], l.Pts[0][1]), (l.Pts[^1][0], l.Pts[^1][1])) : "";
        }
        string AtOf(string id) => back.Coords.TryGetValue(id, out var q) ? HydroEdits.AtText((q.X, q.Y)) : _nodes.TryGetValue(id, out var n) ? HydroEdits.AtText((n.X, n.Y)) : "";
        foreach (var c in ch.Pipes)
        {
            bool lenOnly = c.Dia == null && c.Rough == null && c.Loss == null && c.Status == null;
            if (lenOnly && reshaped?.Contains(c.Id) == true) continue;
            if (!p.Edits.Pipes.TryGetValue(c.Id, out var e)) p.Edits.Pipes[c.Id] = e = new HydroEdits.PipeEdit();
            if (c.Dia is double d) e.DiaMm = d;
            if (c.Rough is double r) e.Rough = r;
            if (c.Loss is double l) e.Loss = l;
            if (c.Length is double len && reshaped?.Contains(c.Id) != true) e.Length = len;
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
        var (applied, lostHead, ch, p) = TakeEdits(db, back, null);
        Sent = back;      // 다음 견주기의 기준 = 지금 EPANET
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
            + (ch.Added.Count + ch.Removed.Count > 0 ? $" · EPANET 에서 더하거나 지운 것 {ch.Added.Count + ch.Removed.Count}개는 도면에 안 넣음(모양은 캐드에서)" : "")
            + (periods > 1 ? $" · 시간 모의 {periods}시각 — 가장 나쁜 값으로 판정" : "");
        LastNote = $"{DateTime.Now:HH:mm} 결과 반영 — " + note;
        PipeLog.Line("[EPANET 도킹] " + LastNote + (ch.Added.Count + ch.Removed.Count > 0 ? " · " + string.Join(", ", ch.Added.Concat(ch.Removed).Take(10)) : "")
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
