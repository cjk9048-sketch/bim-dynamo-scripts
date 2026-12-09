using System.Globalization;
using System.IO;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Windows;
using Autodesk.Windows;
using DH.Grading.Civil;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «EPANET 화면을 그대로 캐드에 구현 · 뷰 창 = 모형 탭 · 관망해석 모드를 끄면 위의 탭 · 옆의 브라우저가 모두 없어져야»
///   · «언제든지 EPANET 모드를 누르면 종단 작업을 했든 노선을 바꿨든 그 상태로 수리해석»]
/// EPANET 모드 — 켜면 ① 리본 «EPANET» 탭 ② 오른쪽 브라우저(Data · Map · 속성) ③ 모형 탭에 관망도가 생기고, 끄면 셋 다 사라진다.
/// 모형의 관망 객체는 보여 주는 그림일 뿐이다: 켤 때마다(그리고 [다시 읽기]) «저장된 기존 관망 + 지금의 신설 노선 + 넣어 둔 값»으로 새로 만든다.
/// 계획서 = 계획_EPANET모드.html · 원본 화면 명세 = 조사_EPANET화면명세.md.
/// </summary>
internal static class EpaMode
{
    /// <summary>★[JACK 1203] 홈의 [EPANET](EPANET 만 쓰는 사람 — 기존 관 SHP · 계량기 가져오기 있음)으로 켰는가. 거짓 = 관로설계의 [관망해석].</summary>
    internal static bool Standalone;

    internal const string Group = "DHP_EPA", IdApp = "DH_EPA_ID", FlagKey = "EPAMODE", TabId = "DH_EPANET_TAB";
    private const string PdKey = "EPAPD";
    /// <summary>배수지 · 탱크 기호를 절점 동그라미보다 얼마나 크게.</summary>
    // ★[JACK 1204 «배수지가 그냥 네모 모양 — EPANET 원본처럼»] 원본의 비례 그대로(배수지 폭 = 절점 지름의 2배) → 배수 1
    private const double SymK = 1.0;
    /// <summary>이보다 객체가 많은 관망은 그릴 때 객체 자료(OD)를 적지 않는다(적는 데 걸리는 시간이 그리는 시간만큼 든다).</summary>
    private const int OdMaxObjects = 5000;

    /// <summary>모드를 켜기 전의 점 모양(PDMODE · PDSIZE) — 적어 둔 것이 없으면 null.</summary>
    internal static (int Mode, double Size)? OriginalPd(Database db)
    {
        var pd = PipeStore.GetText(db, PdKey).Split(',');
        return pd.Length == 2 && int.TryParse(pd[0], out int pm) && double.TryParse(pd[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ps) ? (pm, ps) : null;
    }
    /// <summary>«CAD에 반영»으로 남긴 객체의 표식(확장 자료 앱 이름).</summary>
    internal const string CadApp = "DH_EPA_CAD";
    private const string LLabel = "DHP-EPA-Labels";
    private const string LLink = "DHP-EPA-Links", LNode = "DHP-EPA-Nodes", LCut = "DHP-EPA-Unconnected";

    /// <summary>한 도면의 모드 상태.</summary>
    internal sealed class State
    {
        public HydroProject P = new();
        public RawNet Raw = new();
        public NetRepair.Built? Built;
        public HydroResult? Res;
        public List<string> Lost = new();
        public string Status = "";
        /// <summary>마지막 해석의 상태 보고(Report › Status).</summary>
        public string Report = "";
        /// <summary>이름 → 모형의 객체(목록에서 고르면 그 객체로 간다).</summary>
        public Dictionary<string, ObjectId> Ent = new();
        /// <summary>마지막으로 «전부 다시 그린» 때의 관망 · 보기 설정의 지문 — 같으면 색만 고친다(<see cref="Recolor"/>).</summary>
        public string DrawSig = "";
        /// <summary>기호에 가려져 점 객체까지 숨긴 절점의 자리(mm).</summary>
        public HashSet<(long, long)> HiddenPts = new();
        /// <summary>가압장 · 밸브 기호 객체 → 그 관의 이름표(«L:이름») — 색만 고칠 때 쓴다.</summary>
        public Dictionary<ObjectId, string> SymOf = new();
        public bool SaveDirty, DrawDirty;
        /// <summary>관에 안 붙은 절점(먼저 찍어 둔 절점)의 이름 → 자리.</summary>
        public Dictionary<string, P2> LooseIds = new();
        /// <summary>★[JACK 1203 «배수지를 추가했는데 근처 점이 배수지로 바뀌고 찍은 곳엔 노드가»] 관에 아직 안 붙은 배수지(이름 → 공급 점).</summary>
        public Dictionary<string, RawSource> LooseRes = new();
        /// <summary>절점 기호의 자리(이름표 → 자리 · 배수지인가) · 지금 그려진 반지름 · 그때의 화면 높이 — 확대 · 축소 뒤 기호 크기를 다시 맞출 때 쓴다.</summary>
        public Dictionary<string, (P2 At, bool Res)> NodeAt = new();
        /// <summary>관의 자리(이름표 → 굽은 점들) — 마우스로 누른 자리의 관을 찾는다.</summary>
        public List<(string Tag, List<P2> Pts)> LinkAt = new();
        /// <summary>★[중간 점검 1209] LinkAt 의 색인(이름표 → 굽은 점들 · 같은 이름표면 첫 것) — 관마다 LinkAt 을 선형으로 훑어 관 3만이면 O(n²)였다(OnModified · DHEPATOCAD).</summary>
        public Dictionary<string, List<P2>> LinkPts = new();
        /// <summary>★[중간 점검 1209] 마지막 Rebuild 때 지반고를 읽을 곳이 하나도 없었는가(지표면 · 서버 등고선 · DEM 모두 없음 — 모든 절점 표고 0).</summary>
        public bool NoGl;
        /// <summary>밸브 · 펌프 기호의 자리(이름표 → 자리) — 겹친 절점보다 먼저 잡는다.</summary>
        public List<(string Tag, P2 At)> SpecialAt = new();
        /// <summary>객체 자료(OD)에 적어 둔 값(이름표 → 칸 값) · 팝업에서 고쳐 OD 를 다시 적어야 할 객체.</summary>
        public Dictionary<string, string[]> OdWritten = new();
        public HashSet<string> OdTouch = new();
        /// <summary>모드 중에 캐드의 선 · 폴리선 명령으로 새로 그린 객체(명령이 끝나면 관으로 받는다) · 지금 도는 명령.</summary>
        public List<ObjectId> NewEnts = new();
        /// <summary>모형에서 끌어 옮긴 절점(이름표 → 새 자리) · 관을 끌었다(되돌려 그릴 것) · 객체 → 이름표.</summary>
        public Dictionary<string, P2> Moved = new();
        public bool Reverted;
        /// <summary>사용자가 그립으로 고친 관(이름표) — 가운데 꺾인 점을 고친 것이면 받아들인다(EPANET 의 Vertices).</summary>
        public HashSet<string> LinkTouched = new();
        public HashSet<string> Erased = new();
        /// <summary>절점 기호의 채움(동그라미 · 배수지 네모 · 탱크) — 도면 객체가 아니라 화면에만 그리는 그림(고를 수 없다).</summary>
        /// <summary>채움마다의 크기 배수(Proportional to Value) — 없으면 1.</summary>
        public Dictionary<Autodesk.AutoCAD.DatabaseServices.Polyline, double> FillK = new();
        public List<(Autodesk.AutoCAD.DatabaseServices.Polyline Ent, char Kind, P2 At)> Fills = new();      // 캐드의 지우기(Delete 키 · ERASE)로 지운 관망 객체의 이름표
        /// <summary>우리가 그리는 중(이때의 객체 변화는 사용자가 끈 것이 아니다).</summary>
        public bool Drawing;
        public Dictionary<ObjectId, string> TagOf = new();
        /// <summary>절점 위에 얹은 기호(채운 동그라미 · 배수지 네모) → 이름표.</summary>
        public Dictionary<ObjectId, string> DecoOf = new();
        public string Cmd = "";
        /// <summary>화면 배율을 따라 크기를 다시 맞출 것들(글 · 화살표 · 굵은 관) — (객체 · 종류 T/A/L · 기준 자리 · 값 둘).</summary>
        public List<(ObjectId Id, char Kind, P2 At, double A, double B)> Scaled = new();
        public double NodeR, DrawnView;
    }

    private static readonly Dictionary<Document, State> _on = new();
    private static readonly HashSet<Document> _checked = new();
    private static bool _hooked, _selDirty;
    private static PaletteSet? _ps;
    private static EpaBrowser? _browser;

    internal static State? Of(Document? doc) => doc != null && _on.TryGetValue(doc, out var s) ? s : null;
    internal static State? Current => Of(AcadApp.DocumentManager.MdiActiveDocument);

    // ───────────────────────────────────────────────────────── 켜기 · 끄기
    /// <summary>명령 안에서 부른다(문서가 잠겨 있다).</summary>
    internal static void On(Document doc)
    {
        Hook();
        var s = new State { P = HydroOps.Load(doc.Database) };
        _on[doc] = s;
        // 빈 도면에서 처음 켰다 = 새 관망 → 이름은 EPANET 의 규칙(1 · 2 · 3 …). 이미 자료가 있는 도면은 지금 이름(N번호 · P번호) 그대로
        if (s.P.Pipes.Count == 0 && s.P.Sources.Count == 0 && s.P.Loose.Count == 0 && s.P.Book.Marks.Count == 0 && s.P.Names.Map.Count == 0) s.P.Names.Epanet = true;
        Watch(doc, true);
        _checked.Add(doc);
        PipeStore.SetText(doc.Database, FlagKey, "1");
        try { using var trL = doc.Database.TransactionManager.StartTransaction(); ShowCadLayers(doc.Database, trL, false); trL.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1204 «EPANET 모드일 때는 처음에 모형 탭에 아무것도 없어야»] 도면의 원래 것(관망이 아닌 레이어)을 끈다 — 모드를 끄면 다시 켠다
        if (!PipeLog.Headless) EpaHide.Hide(doc.Database);
        EpaBackground.Apply(s.P.Map.Background);      // ★[JACK 1204] 바탕색 = Map Options › Background(기본 흰색) · 모드를 끄면 쓰던 색으로
        Rebuild(doc, s);
        Draw(doc, s);
        // 화면 없는 Civil(accoreconsole)에는 리본 · 도킹 창 부품이 없다 — 그 함수를 부르기만 해도 프로세스가 죽는다(자가 시험 ⑮에서 확인)
        if (!PipeLog.Headless) { ShowUi(true); _browser?.Reload(); }
        // ★[JACK 1203 «모드 누르자마자 바로 뜨게 하지 말고 불러오기나 작성 누르면 뜨게»] 좌표계 창은 여기서 안 띄운다 — 불러오기 · 그리기를 시작할 때(PipeCommands 의 CsFirst)
        PipeLog.Line($"[EPANET] 모드 켬 — 절점 {s.Built?.Net.Nodes.Count ?? 0} · 관 {s.Built?.Net.Pipes.Count ?? 0}");
    }

    /// <summary>제어 · 규칙의 글은 사용자가 보이는 이름(ID)으로 적는다 — 그대로 엔진에 넘긴다(이름 층이 이미 보이는 이름으로 바꿔 놓았다).</summary>
    private static string Renamed(State s, string text) => text ?? "";

    private static readonly string[] CadLayers = { "EPANET-Pipes", "EPANET-Junctions", "EPANET-Reservoirs" };

    /// <summary>«CAD에 반영»으로 남긴 객체의 레이어를 켜고 끈다 — 모드 중에는 관망 객체와 겹쳐 보이지 않게 꺼 둔다.</summary>
    internal static void ShowCadLayers(Database db, Transaction tr, bool show)
    {
        try
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (string name in CadLayers)
            {
                if (!lt.Has(name)) continue;
                var rec = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite);
                if (rec.IsOff == show) rec.IsOff = !show;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 반영 레이어 켜고 끄기 — " + ex.Message); }
    }

    // ───────────────────────────────────────────────────────── 캐드로 그린 선 받기
    private static readonly HashSet<Document> _drawWatched = new();

    private static void Watch(Document doc, bool on)
    {
        try
        {
            if (on == _drawWatched.Contains(doc)) return;
            if (on)
            {
                _drawWatched.Add(doc);
                doc.CommandWillStart += OnCmdStart; doc.CommandEnded += OnCmdEnd; doc.CommandCancelled += OnCmdEnd; doc.CommandFailed += OnCmdFail;
                doc.Database.ObjectAppended += OnAppended; doc.Database.ObjectModified += OnModified; doc.Database.ObjectErased += OnErased;
            }
            else
            {
                _drawWatched.Remove(doc);
                doc.CommandWillStart -= OnCmdStart; doc.CommandEnded -= OnCmdEnd; doc.CommandCancelled -= OnCmdEnd; doc.CommandFailed -= OnCmdFail;
                doc.Database.ObjectAppended -= OnAppended; doc.Database.ObjectModified -= OnModified; doc.Database.ObjectErased -= OnErased;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 그린 선 지켜보기 — " + ex.Message); }
    }

    private static void OnCmdStart(object? sender, CommandEventArgs e) { if (Of(sender as Document) is { } s) s.Cmd = e.GlobalCommandName ?? ""; }

    /// <summary>
    /// ★[중간 점검 1209] 실패한 명령(CommandFailed)을 안 받아 그 명령이 모은 «지운 것 · 새로 그린 것»이 다음 명령 끝에 처리됐다(EpaUndo 는 받음)
    /// → 실패면 모은 것을 비운다(지운 것 · 새 객체 — 모형은 다음 다시 그리기에서 관망 자료대로 돌아온다).
    /// </summary>
    private static void OnCmdFail(object? sender, CommandEventArgs e)
    {
        if (Of(sender as Document) is not { } s) return;
        s.Cmd = "";
        // ★[중간 점검 1209 독립 검토 L-9] 옮긴 절점(Moved) · 끈 관(Reverted · LinkTouched)은 안 비워 실패한 명령의 끌기가 다음 명령 끝(DHEPAMOVE)에 관망으로 들어갔다 → 모두 비운다.
        //   모은 것이 있었으면 모형을 관망 자료대로 다시 그린다(DrawDirty — 한가할 때) · 지문(DrawSig)을 지워 «색만 고치기»가 아니라 전부 다시 그리게(끌린 객체가 제자리로)
        bool any = s.Erased.Count > 0 || s.Moved.Count > 0 || s.Reverted || s.LinkTouched.Count > 0;
        s.Erased.Clear(); s.NewEnts.Clear();
        s.Moved.Clear(); s.Reverted = false; s.LinkTouched.Clear();
        if (any) { s.DrawSig = ""; s.DrawDirty = true; }
    }

    private static void OnCmdEnd(object? sender, CommandEventArgs e)
    {
        if (Of(sender as Document) is not { } s) return;
        // ★[JACK 1204 «컨트롤 Z 로 되돌리기가 안 먹어»] 캐드의 되돌리기 · 다시 하기 명령(빠른 도구막대 · U 입력) — 그동안 적힌 «옮김 · 지움»은 버리고
        //   관망 자료를 한 걸음 되돌려 다시 그린다(EpaUndo). 모형에서 누른 Ctrl+Z · Ctrl+Y 는 EpaUndo 가 먼저 가로채 이 명령까지 오지 않는다.
        string cmdName = s.Cmd.ToUpperInvariant();
        if (cmdName is "U" or "UNDO" or "REDO" or "MREDO")
        {
            s.Cmd = "";
            s.Moved.Clear(); s.Reverted = false; s.Erased.Clear(); s.NewEnts.Clear(); s.LinkTouched.Clear();
            if (sender is Document ud) EpaUndo.AfterCadUndo(ud, redo: cmdName is "REDO" or "MREDO");
            return;
        }
        bool drew = s.NewEnts.Count > 0;      // 선을 만든 캐드 명령이면 무엇이든(OnAppended 가 우리 명령 · 되돌리기는 이미 뺐다)
        s.Cmd = "";
        if (s.Erased.Count > 0)
        {
            string many = string.Join(((char)31).ToString(), s.Erased);
            s.Erased.Clear();
            Send("DHEPADELAUTO", new Dictionary<string, string> { ["tags"] = many, ["yes"] = "1" });
        }
        else if (drew && s.NewEnts.Count > 0) Send("DHEPATAKE");
        else if (s.Moved.Count > 0 || s.Reverted) Send("DHEPAMOVE");
    }

    /// <summary>모형의 관망 객체가 고쳐졌다 — 절점(점 · 배수지)의 자리가 바뀌었으면 적어 두고, 관의 꼴이 바뀌었으면 되돌릴 표시를 한다.</summary>
    private static void OnModified(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (e.DBObject is not (DBPoint or Autodesk.AutoCAD.DatabaseServices.Polyline or Polyline3d) || e.DBObject.IsErased) return;
            foreach (var (doc, s) in _on)
            {
                if (sender is not Database sdb || doc.Database.UnmanagedObject != sdb.UnmanagedObject) continue;      // 같은 도면인지는 감싼 객체가 아니라 속의 도면으로 견준다
                if (s.Drawing || !s.TagOf.TryGetValue(e.DBObject.ObjectId, out string? tag)) return;
                if (tag.StartsWith("N:", StringComparison.Ordinal) && s.NodeAt.TryGetValue(tag, out var na))
                {
                    P2? now = null;
                    if (e.DBObject is DBPoint dp) now = new P2(dp.Position.X, dp.Position.Y);
                    else if (e.DBObject is Autodesk.AutoCAD.DatabaseServices.Polyline pl && pl.NumberOfVertices == 2) { var a = pl.GetPoint2dAt(0); var b = pl.GetPoint2dAt(1); now = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2); }
                    if (now is P2 q && RawPipe.DistPublic(q, na.At) > 1e-4) s.Moved[tag] = q;
                }
                else if (tag.StartsWith("L:", StringComparison.Ordinal) && e.DBObject is Polyline3d)
                {
                    if (s.Cmd.Length > 0 && !s.Cmd.StartsWith("DHEPA", StringComparison.OrdinalIgnoreCase)) { s.Reverted = true; s.LinkTouched.Add(tag); }
                }
                else if (tag.StartsWith("L:", StringComparison.Ordinal) && e.DBObject is Autodesk.AutoCAD.DatabaseServices.Polyline lp)
                {
                    // 관 = 평면 폴리선(1204). 꼴이 바뀌었을 때만(색만 바꾼 것은 아님) — 캐드 명령이 바꾼 것은 꺾인 점 고침으로 받아 본다(DHEPAMOVE · 양 끝은 절점으로만)
                    // ★[중간 점검 1209] 관마다 LinkAt 을 선형으로 훑었다(관 3만 × 색 바꾸기 = O(n²)) → 색인(LinkPts)으로
                    if (!s.LinkPts.TryGetValue(tag, out var pts)) return;
                    bool same = lp.NumberOfVertices == pts.Count;
                    for (int k = 0; same && k < pts.Count; k++) { var v = lp.GetPoint2dAt(k); if (Math.Abs(v.X - pts[k].X) > 1e-4 || Math.Abs(v.Y - pts[k].Y) > 1e-4) same = false; }
                    if (!same)
                    {
                        s.Reverted = true;
                        if (s.Cmd.Length > 0 && !s.Cmd.StartsWith("DHEPA", StringComparison.OrdinalIgnoreCase)) s.LinkTouched.Add(tag);
                    }
                }
                else if (tag.StartsWith("X:", StringComparison.Ordinal) && e.DBObject is Autodesk.AutoCAD.DatabaseServices.Polyline xp)
                {
                    // ★[JACK 1204 스샷 «자동 분할을 끄나 켜나 선 끝을 기존 관로로 옮겨도 안 끊어져»] 공급 점과 안 이어진 «외톨이 관»(주황 · DHP-EPA-Unconnected)도
                    //   손잡이로 고친 꼴을 받는다 — 전에는 L: · N: 만 봐서 끝점을 관 위로 옮겨도 자료에 안 들어갔다(DHEPAMOVE 가 붙이고 · 끊는다)
                    var raw = s.Raw.Pipes.FirstOrDefault(q => "P" + q.Uid == tag[2..]);
                    if (raw == null) return;
                    bool same = xp.NumberOfVertices == raw.Pts.Count;
                    for (int k = 0; same && k < raw.Pts.Count; k++) { var v = xp.GetPoint2dAt(k); if (Math.Abs(v.X - raw.Pts[k].X) > 1e-4 || Math.Abs(v.Y - raw.Pts[k].Y) > 1e-4) same = false; }
                    if (!same && s.Cmd.Length > 0 && !s.Cmd.StartsWith("DHEPA", StringComparison.OrdinalIgnoreCase)) { s.Reverted = true; s.LinkTouched.Add(tag); }
                }
                return;
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>
    /// ★[JACK 1203 «객체를 삭제하고 런하니깐 다시 생겨»] 캐드의 지우기(Delete 키 · ERASE)는 «그림»만 지워서 다시 그릴 때 되살아났다
    /// → 지운 객체의 이름표를 적어 두었다가 명령이 끝나면 관망 자료에서도 지운다(되돌리기 · 우리 명령이 지우는 것은 빼고).
    /// </summary>
    private static void OnErased(object? sender, ObjectErasedEventArgs e)
    {
        try
        {
            if (!e.Erased || e.DBObject == null) return;
            foreach (var (doc, s) in _on)
            {
                if (sender is not Database sdb || doc.Database.UnmanagedObject != sdb.UnmanagedObject) continue;
                if (s.Drawing || !s.Cmd.Equals("ERASE", StringComparison.OrdinalIgnoreCase)) return;
                if (s.TagOf.TryGetValue(e.DBObject.ObjectId, out string? tag)) s.Erased.Add(tag);
                return;
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static void OnAppended(object? sender, ObjectEventArgs e)
    {
        try
        {
            if (e.DBObject is not (Autodesk.AutoCAD.DatabaseServices.Polyline or Line or Polyline3d)) return;
            foreach (var (doc, s) in _on)
            {
                if (sender is not Database sdb || doc.Database.UnmanagedObject != sdb.UnmanagedObject) continue;      // 같은 도면인지는 감싼 객체가 아니라 속의 도면으로 견준다
                // ★[JACK 1204 «기본적인 캐드 기능(offset 등)을 사용해도 관로가 생성이 안 돼 — 작도의 자유로움»] 선 · 폴리선을 만든 «모든» 캐드 명령(LINE · PLINE 만이 아니라
                //   OFFSET · COPY · MIRROR · ARRAY · 붙여 넣기 …) — 우리 명령 · 우리 그리기 · 되돌리기 명령은 빼고. 관을 복사한 것은 DHEPATAKE 가 새 관으로 받는다
                string c = s.Cmd.ToUpperInvariant();
                bool cad = c.Length > 0 && !c.StartsWith("DH", StringComparison.Ordinal) && c is not ("U" or "UNDO" or "REDO" or "MREDO");      // DH… = 관로 · 부지정지 애드인의 명령
                if (cad && !s.Drawing && e.DBObject.OwnerId == SymbolUtilityServices.GetBlockModelSpaceId(doc.Database)) s.NewEnts.Add(e.DBObject.ObjectId);
                return;
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    internal static void Off(Document doc)
    {
        Watch(doc, false);
        if (_on.TryGetValue(doc, out var s)) { ClearFills(s); EpaOd.Pull(doc.Database, s); HydroOps.Save(doc.Database, s.P); _on.Remove(doc); }
        EpaOd.Forget();      // ★[중간 점검 1209 독립 검토 L-10] 모드를 끄면 OD 찾기 색인이 그 관망을 붙잡지 않게
        PipeStore.SetText(doc.Database, FlagKey, "");
        // 점 모양을 켜기 전 값으로
        try
        {
            var pd = PipeStore.GetText(doc.Database, PdKey).Split(',');
            if (pd.Length == 2 && int.TryParse(pd[0], out int pm) && double.TryParse(pd[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ps)) { doc.Database.Pdmode = pm; doc.Database.Pdsize = ps; }
            PipeStore.SetText(doc.Database, PdKey, "");
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!PipeLog.Headless) { EpaProps.Close(); EpaLegend.CloseAll(); EpaMore.CloseAll(); EpaDiagnose.Close(); }
        Sweep(doc.Database);
        try { using var trL = doc.Database.TransactionManager.StartTransaction(); ShowCadLayers(doc.Database, trL, true); trL.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        EpaHide.Show(doc.Database, forget: true);
        EpaBackground.Restore();
        if (!PipeLog.Headless) try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!PipeLog.Headless) ShowUi(false);
        PipeLog.Line("[EPANET] 모드 끔");
    }

    /// <summary>관망 객체를 모두 쓸어 낸다 — 묶음 + (묶음에서 빠진 것 · 복사본까지) 관망 레이어 위의 표식 달린 객체.</summary>
    internal static void Sweep(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.IsErased) continue;
            try
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead, false, true);
                if (!e.Layer.StartsWith("DHP-EPA-", StringComparison.Ordinal)) continue;
                using var xd = e.GetXDataForApplication(IdApp);
                if (xd == null) continue;
                var w = tr.GetObject(id, OpenMode.ForWrite, false, true);
                w.Erase();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        tr.Commit();
    }

    // ───────────────────────────────────────────────────────── 관망 만들기
    /// <summary>저장된 기존 관망 + 지금의 신설 노선 + 넣어 둔 값 → 해석용 관망. 해석 결과는 버린다(자료가 바뀌었다).</summary>
    /// <param name="keepCut">
    /// ★[JACK 1206 «EPANET의 원래기능은 다되어야해» · 양방향 연동] 공급 점과 안 이어진 관도 빼지 않는다(도킹 연동의 보내기 — EPANET 에서 관을 지워 끊긴 덩어리 ·
    /// 빈 자리에 놓은 절점이 다시 보내도 EPANET 에 그대로 남게. 해석(Run)은 EPANET 처럼 끊긴 곳이 있으면 오류). 모형 탭 EPANET 모드는 전처럼 뺀다.
    /// </param>
    internal static void Rebuild(Document doc, State s, bool keepCut = false)
    {
        var db = doc.Database;
        // ★[JACK 1202 «원지반 때문인지 너무 느린데»] 어디가 느린지 재서 기록에 남긴다(노선 읽기 · 잇기 · 지반고 읽기 + 관망 만들기)
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // 객체 자료(OD)에서 고친 값이 있으면 먼저 받아들인다(모형의 객체가 아직 있을 때)
        EpaOd.Pull(db, s);
        EpaOd.Forget();      // ★[중간 점검 1209 독립 검토 L-10] 옛 관망(s.Built)은 아래에서 새것으로 바뀜 — OD 찾기 색인이 옛 관망을 붙잡지 않게(받기 뒤에 놓음 — 받기는 옛 관망으로 찾음)
        long tPull = sw.ElapsedMilliseconds; sw.Restart();
        var stored = s.P.ToRaw();
        var routes = s.P.IncludeRoutes ? HydroOps.RoutePipes(db) : new List<RawPipe>();
        long tRoutes = sw.ElapsedMilliseconds; sw.Restart();
        s.Raw = NetRepair.Join(stored, routes, s.P.Options);
        long tJoin = sw.ElapsedMilliseconds; sw.Restart();
        // 빈 자리에 먼저 찍어 둔 배수지(EPANET 처럼 관은 나중에 잇는다)는 «가장 가까운 절점»에 붙이지 않는다 — 제자리에 배수지로 선다
        double reach = Math.Max(s.P.Options.Tol, 0.05);
        var freeSrc = s.Raw.Sources.Where(q => s.P.Loose.Any(l => RawPipe.DistPublic(l, q.At) <= reach)
            && !s.Raw.Pipes.Any(rp => rp.Pts.Count >= 2 && (RawPipe.DistPublic(rp.Pts[0], q.At) <= reach || RawPipe.DistPublic(rp.Pts[^1], q.At) <= reach))).ToList();
        foreach (var f in freeSrc) s.Raw.Sources.Remove(f);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            // 절점이 될 자리(관의 양 끝 · 먼저 찍어 둔 절점) — 지표면이 없는 자리는 서버 등고선에서(모자란 칸만 받는다)
            var need = new List<P2>();
            foreach (var rp in s.Raw.Pipes) if (rp.Pts.Count >= 2) { need.Add(rp.Pts[0]); need.Add(rp.Pts[^1]); }
            need.AddRange(s.P.Loose);
            var glNotes = new List<string>();
            // ★[JACK 1204 «EPANET 은 객체가 많아도 금방 열리는데 우리는 엄청 오래 걸림» · 잰 값(절점 13,746): 서버 지반고 받기 21초 + 넣어 두기 3초]
            //   INP 에서 온 관망은 절점마다 표고가 이미 있다(넣은 값) → 서버에서 지반고를 받을 까닭이 없다. 절점의 9할 넘게 표고가 있으면 받지 않는다
            //   (도면의 지표면 · 이미 받아 둔 등고선은 그대로 쓴다).
            // ★[중간 점검 1209] 전의 식(withElev >= 0.9 × (need/2 + 1) × 0.5)은 «절점의 9할»이 아니라 «관 수의 0.45배»였다(표고가 반도 없는데 안 받음) →
            //   ① 넣은 표고의 자리(값을 넣을 때의 자리 At · INP 불러오기는 늘 적음)를 아는 절점은 받기에서 빼고, 표고가 없는 자리만 받는다
            //   ② 자리를 모르는 표고 값(At 없음 — .net 파일 · 속성 창 · 옛 자료)이 있으면 주석의 뜻대로 «절점의 9할 넘게 표고가 있으면» 받지 않는다
            var have = new Dictionary<(long, long), List<P2>>();      // 1 m 칸 → 표고를 넣은 자리들
            int withElev = 0, unplaced = 0;
            foreach (var ne in s.P.Edits.Nodes.Values)
            {
                if (ne.Elev == null) continue;
                withElev++;
                if (ne.At.Length > 0 && HydroEdits.ParseAt(ne.At) is { Count: 1 } na)
                {
                    var cell = ((long)Math.Floor(na[0].X), (long)Math.Floor(na[0].Y));
                    if (!have.TryGetValue(cell, out var hl)) have[cell] = hl = new();
                    hl.Add(new P2(na[0].X, na[0].Y));
                }
                else unplaced++;
            }
            bool Has(P2 q)      // 넣은 값을 붙이는 규칙(HydroEdits.Apply — 0.5 m 안)과 같게
            {
                long cx = (long)Math.Floor(q.X), cy = (long)Math.Floor(q.Y);
                for (long i = cx - 1; i <= cx + 1; i++)
                    for (long j = cy - 1; j <= cy + 1; j++)
                        if (have.TryGetValue((i, j), out var hl) && hl.Any(h => Math.Abs(h.X - q.X) <= 0.5 && Math.Abs(h.Y - q.Y) <= 0.5)) return true;
                return false;
            }
            int nodeCount = need.Select(q => ((long)Math.Round(q.X * 1000), (long)Math.Round(q.Y * 1000))).Distinct().Count();
            bool skipFetch = unplaced > 0 && withElev >= 0.9 * nodeCount;
            var fetch = have.Count == 0 ? need : need.Where(q => !Has(q)).ToList();
            var elev = HydroOps.ElevFunc(db, tr, s.P, skipFetch ? null : fetch, glNotes);
            s.NoGl = elev == null;      // ★[중간 점검 1209 독립 검토 L-8] skipFetch 에서 지표면이 없어도 참 — 그래도 표고가 있는 절점과 섞이면 0 인 절점을 알린다(EpaDiagnose.ZeroElev)
            s.Built = NetRepair.Build(s.Raw, s.P.Options, elev, s.P.EffDepth, s.P.Book, keepCut);
            s.Built.Notes.AddRange(glNotes);
            // 관에 안 붙은 절점(먼저 찍어 둔 것) — 관이 붙으면 같은 자리라 같은 이름을 받는다
            s.LooseIds.Clear(); s.LooseRes.Clear();
            var used = new HashSet<string>(s.Built.Net.Nodes.Select(n => n.Id));
            foreach (var q in s.P.Loose)
            {
                string id = "N" + s.P.Book.At(q, s.P.Options.Tol);
                if (used.Contains(id)) continue;
                s.LooseIds[id] = q;
                if (freeSrc.FirstOrDefault(f => RawPipe.DistPublic(f.At, q) <= reach) is { } fs) s.LooseRes[id] = fs;
            }
            // 안쪽 이름(N번호 · P번호) → 보이는 이름(ID). 옛 자료는 그대로 · EPANET 식 관망은 EPANET 의 번호 규칙 · 파일에서 온 이름은 그 이름
            // 관이 안 붙은 절점이 이미 받은 이름은 비켜 간다(★시험 ㉓: 새 절점이 외톨이 절점의 이름을 가져가 겹쳤다)
            s.P.Names.Apply(s.Built.Net, s.LooseIds.Keys.Where(k => s.P.Names.Map.ContainsKey(k)).Select(k => s.P.Names.Map[k]));
            var nodeNames = new HashSet<string>(s.Built.Net.Nodes.Select(n => n.Id));
            var looseInner = s.LooseIds.ToList(); var looseRes = new Dictionary<string, RawSource>(s.LooseRes);
            s.LooseIds.Clear(); s.LooseRes.Clear();
            foreach (var (inner, q) in looseInner)
            {
                looseRes.TryGetValue(inner, out var fsrc);
                string id = s.P.Names.Ensure(inner, fsrc == null ? 0 : fsrc.Tank ? 2 : 1, nodeNames);
                s.LooseIds[id] = q;
                if (fsrc != null) s.LooseRes[id] = fsrc;
            }
            tr.Commit();
        }
        PipeLog.Line($"[EPANET] 관망 다시 만듦 — OD 읽기 {tPull} ms · 노선 읽기 {tRoutes} ms · 잇기 {tJoin} ms · 지반고 + 관망 {sw.ElapsedMilliseconds} ms · 절점 {s.Built.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count}");
        s.Built.Net.Options = s.P.Hydro;
        s.Built.Net.Curves = s.P.Curves;
        s.Built.Net.Title = s.P.Title;
        s.Built.Net.Patterns = s.P.Patterns; s.Built.Net.Controls = Renamed(s, s.P.Controls); s.Built.Net.Rules = Renamed(s, s.P.Rules);
        s.P.Edits.Inherit = !s.P.Names.Epanet;      // «_» 앞 이름의 값 물려받기는 안쪽 이름(P12_3)을 그대로 쓸 때만
        s.Lost = s.P.Edits.Apply(s.Built.Net);
        s.Res = null;
        s.Status = "";
    }

    /// <summary>
    /// ★[검토 1203 높음 «Save(.net)를 하면 끊긴 덩어리와 외톨이 절점이 파일에서 빠진다»] 파일로 쓸 온전한 관망 —
    /// 해석용(공급 점과 안 이어진 관을 뺀 것)이 아니라 있는 것 전부: 끊긴 관 · 관이 안 붙은 절점 · 배수지까지. 반환 = (관망 · 관 이름 → 굽은 점들).
    /// 명령 안에서 부른다. Rebuild 바로 뒤여야 한다(s.Raw · LooseIds 가 지금 것).
    /// </summary>
    internal static (HydroNet Net, Dictionary<string, List<P2>> Pts) FullNet(Document doc, State s)
    {
        var db = doc.Database;
        NetRepair.Built b;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var elev = HydroOps.ElevFunc(db, tr, s.P);
            b = NetRepair.Build(s.Raw, s.P.Options, elev, s.P.EffDepth, s.P.Book, keepCut: true);
            tr.Commit();
        }
        s.P.Names.Apply(b.Net, s.LooseIds.Keys);      // 여기서의 LooseIds 는 이미 보이는 이름이다
        b.Net.Options = s.P.Hydro; b.Net.Curves = s.P.Curves; b.Net.Patterns = s.P.Patterns; b.Net.Controls = s.P.Controls; b.Net.Rules = s.P.Rules; b.Net.Title = s.P.Title;
        s.P.Edits.Apply(b.Net);
        foreach (var (id, q) in s.LooseIds)
        {
            if (b.Net.Node(id) != null) continue;
            s.LooseRes.TryGetValue(id, out var lr);
            var ed = s.P.Edits.Node(id);
            var n = new HydroNode { Id = id, X = q.X, Y = q.Y, Kind = lr != null ? HydroNodeKind.Reservoir : HydroNodeKind.Junction, Head = lr?.Level ?? 0, Tank = lr?.Tank == true };
            if (lr != null) n.Props = lr.Tank ? lr.Props : new Dictionary<string, string>(lr.Props);
            else { n.Elev = ed?.Elev ?? 0; n.Demand = ed?.Demand ?? 0; if (ed != null) foreach (var kv in ed.Extra) n.Props[kv.Key] = kv.Value; }
            b.Net.Nodes.Add(n);
        }
        var pts = new Dictionary<string, List<P2>>();
        for (int k = 0; k < b.Net.Pipes.Count; k++) { int ri = b.PipeOf[k]; if (ri >= 0 && ri < s.Raw.Pipes.Count) pts[b.Net.Pipes[k].Id] = s.Raw.Pipes[ri].Pts; }
        return (b.Net, pts);
    }

    // ───────────────────────────────────────────────────────── 모형에 그리기
    private static readonly short[] Ramp = { 5, 4, 3, 2, 1 };      // EPANET 범례: 파랑 · 청록 · 초록 · 노랑 · 빨강

    private static short ColorOf(double v, double[] br)
    {
        int k = 0;
        while (k < br.Length && v >= br[k]) k++;
        return Ramp[Math.Min(k, Ramp.Length - 1)];
    }

    /// <summary>절점 보기 값(없으면 null — 해석 결과가 필요한데 아직 없음).</summary>
    internal static double? NodeValue(State s, HydroNode n, string view)
    {
        HydroResult.NodeOut? o = null;
        if (s.Res != null && s.Res.Ok) s.Res.Nodes.TryGetValue(n.Id, out o);
        return view switch
        {
            "Elevation" => n.Elev,
            "Base Demand" => n.Kind == HydroNodeKind.Junction ? n.Demand * HydroOptions.PerLps(s.P.Hydro.FlowUnits) : 0,
            "Initial Quality" => n.Props.TryGetValue("InitQual", out var iq) && double.TryParse(iq, NumberStyles.Float, CultureInfo.InvariantCulture, out double iqv) ? iqv : 0,
            "Demand" => o?.Demand,
            "Head" => o?.Head,
            "Pressure" => o?.Pressure,
            "Quality" => o?.Quality,
            _ => null,
        };
    }

    internal static double? LinkValue(State s, HydroPipe p, string view)
    {
        HydroResult.PipeOut? o = null;
        if (s.Res != null && s.Res.Ok) s.Res.Pipes.TryGetValue(p.Id, out o);
        return view switch
        {
            "Length" => p.Length,
            "Diameter" => p.DiaMm,
            // ★[중간 점검 1209] 일괄 조도(RoughAll)가 관별로 넣은 조도(RoughFixed)까지 덮어 보였다 — 해석(HydroNet.ToInp)과 같게 넣은 조도는 지킨다
            "Roughness" => s.P.Hydro.RoughAll > 0 && !p.RoughFixed ? s.P.Hydro.RoughAll : p.Rough,
            "Flow" => o == null ? null : Math.Abs(o.Flow),
            "Velocity" => o == null ? null : Math.Abs(o.Velocity),
            "Unit Headloss" => o == null ? null : (p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0),
            "Bulk Coeff." => double.TryParse(p.Prop("Kbulk"), NumberStyles.Float, CultureInfo.InvariantCulture, out double kb) ? kb : 0,
            "Wall Coeff." => double.TryParse(p.Prop("Kwall"), NumberStyles.Float, CultureInfo.InvariantCulture, out double kw) ? kw : 0,
            "Friction Factor" => o?.Friction,
            "Reaction Rate" => o?.Reaction,
            "Quality" => o?.Quality,
            _ => null,
        };
    }

    /// <summary>명령 안이거나 문서를 잠근 채 부른다.</summary>
    /// <summary>관망의 모양 · 이름 · 보기 설정의 지문(값은 빼고). 색만 고쳐도 되는 설정이 아니면 빈 글.</summary>
    private static string DrawSigOf(State s)
    {
        var net = s.Built?.Net;
        var mo = s.P.Map;
        // 값 글 · 흐름 화살표 · 값에 비례한 크기 · 값이 붙는 라벨이 있으면 값이 바뀔 때 모양도 바뀐다 → 색만 고치기 안 함
        if (net == null || mo.NodeValues || mo.LinkValues || mo.Arrows != "None" || mo.NodeProportional || s.P.Labels.Any(l => (l.MeterType ?? "").Length > 0)) return "";
        ulong h = 1469598103934665603UL;
        void Mix(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } }
        void MixS(string t) { foreach (char ch in t) { h ^= ch; h *= 1099511628211UL; } h ^= 0xFF; h *= 1099511628211UL; }
        foreach (var n in net.Nodes) { MixS(n.Id); Mix((long)Math.Round(n.X * 1000)); Mix((long)Math.Round(n.Y * 1000)); Mix((long)n.Kind); Mix(n.Tank ? 1 : 0); }
        foreach (var p in net.Pipes) { MixS(p.Id); MixS(p.From); MixS(p.To); MixS(p.Kind ?? ""); }
        foreach (var p in s.Raw.Pipes) { Mix(p.Pts.Count); if (p.Pts.Count > 0) { Mix((long)Math.Round(p.Pts[0].X * 1000)); Mix((long)Math.Round(p.Pts[^1].Y * 1000)); } }
        foreach (var (id, q) in s.LooseIds) { MixS(id); Mix((long)Math.Round(q.X * 1000)); Mix((long)Math.Round(q.Y * 1000)); }
        string map = System.Text.Json.JsonSerializer.Serialize(mo);
        return $"{net.Nodes.Count}:{net.Pipes.Count}:{s.Raw.Pipes.Count}:{s.P.Labels.Count}:{h:x}:{(s.P.NodeView == "No View" ? 0 : 1)}{(s.P.LinkView == "No View" ? 0 : 1)}:{map}";
    }

    /// <summary>
    /// ★[JACK 1204 «EPANET 은 객체가 많아도 금방인데 우리는 오래 걸림» · 잰 값: 해석 · 시각 · 보기가 바뀔 때마다 객체 2만 8천 개를 지우고 다시 만듦 3 ~ 5초]
    /// 관망의 모양과 보기 설정이 그대로이고 값만 바뀌었으면(해석 · 시각 넘기기 · 보는 값 바꾸기) 객체는 그대로 두고 색만 고친다.
    /// 못 하면(객체가 지워졌거나 수가 안 맞음) false — 부르는 쪽이 전부 다시 그린다.
    /// </summary>
    private static bool Recolor(Document doc, State s)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var net = s.Built!.Net;
        var db = doc.Database;
        var nbr = s.P.LegendOf(true, s.P.NodeView); var lbr = s.P.LegendOf(false, s.P.LinkView);
        int changed = 0;
        var at = new Dictionary<(long, long), short>();
        var linkColor = new Dictionary<string, short>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            bool Paint(string tag, short color)
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) return false;
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.ColorIndex != color) { e.UpgradeOpen(); e.ColorIndex = color; changed++; }
                return true;
            }
            foreach (var n in net.Nodes)
            {
                short c = Gray(s);
                if (s.P.NodeView != "No View" && NodeValue(s, n, s.P.NodeView) is double v) c = ColorOf(v, nbr);
                if (!Paint("N:" + n.Id, c)) { tr.Abort(); return false; }
                at[((long)Math.Round(n.X * 1000), (long)Math.Round(n.Y * 1000))] = c;
            }
            foreach (var hp in net.Pipes)
            {
                short c = Gray(s); bool has = false;
                if (s.P.LinkView != "No View" && LinkValue(s, hp, s.P.LinkView) is double v) { c = ColorOf(v, lbr); has = true; }
                if (!Paint("L:" + hp.Id, c)) { tr.Abort(); return false; }
                // 기호: 늘 7번(흰 · 검 — JACK 1204) — 전부 다시 그릴 때와 같은 규칙
                if (hp.Kind.Length > 0) linkColor["L:" + hp.Id] = 7;
            }
            // 가압장 · 밸브 기호
            foreach (var (id, tag) in s.SymOf)
            {
                if (id.IsNull || id.IsErased || !linkColor.TryGetValue(tag, out short c)) continue;
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (e.ColorIndex != c) { e.UpgradeOpen(); e.ColorIndex = c; changed++; }
            }
            tr.Commit();
        }
        // 절점 · 배수지의 채움(화면에만 그리는 그림) — 자리로 찾는다. 테두리 고리는 그대로
        if (!PipeLog.Headless && s.Fills.Count > 0)
        {
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            var none = new IntegerCollection();
            foreach (var (e, kind, p) in s.Fills)
            {
                if (kind is 'O' or 'W' || !at.TryGetValue(((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000)), out short c)) continue;
                if (e.ColorIndex == c) continue;
                e.ColorIndex = c; changed++;
                try { tm.UpdateTransient(e, none); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        }
        PipeLog.Line($"[EPANET] 색만 고침 — 바뀐 것 {changed:N0} · {sw.ElapsedMilliseconds} ms");
        return true;
    }

    internal static void Draw(Document doc, State s)
    {
        var db = doc.Database;
        var swDraw = System.Diagnostics.Stopwatch.StartNew();
        // 모양 · 설정이 그대로면 색만 고친다(전부 다시 만들지 않는다)
        try
        {
            string sig = DrawSigOf(s);
            if (sig.Length > 0 && sig == s.DrawSig && s.Ent.Count > 0 && s.Moved.Count == 0 && !s.Reverted)
            {
                // ★[중간 점검 1209] 색만 고칠 때도 «우리가 그리는 중»을 켠다 — 꺼 둔 채라 관마다 변경 이벤트(OnModified)가 사용자 고침으로 돌았다
                //   (그 안의 관 찾기가 선형이라 관 3만이면 O(n²) · Run · 시간 넘기기마다 수 초 멈춤)
                bool recolored;
                s.Drawing = true;
                try
                {
                    recolored = Recolor(doc, s);
                    // ★[중간 점검 1209] 색만 고치는 길에서는 객체 자료(OD)의 결과 칸(Pressure · Flow …)이 옛 값으로 남아 특성 창에 옛 값이 보였다
                    //   → OD 를 적어 둔 객체의 결과 칸만 다시 쓴다(OD 한도 OdMaxObjects 는 그대로 — 큰 관망은 적어 둔 것이 없다)
                    if (recolored && s.OdWritten.Count > 0)
                        using (var trO = db.TransactionManager.StartTransaction()) { EpaOd.WriteResults(db, trO, s); trO.Commit(); }
                }
                finally { s.Drawing = false; }
                if (recolored)
                {
                    s.DrawDirty = false; s.LinkTouched.Clear();
                    if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    return;
                }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 색만 고치기 — " + ex.Message + " → 전부 다시 그림"); }
        s.Ent.Clear(); s.SymOf.Clear();
        s.DrawDirty = false;
        s.Drawing = true;
        try { DrawCore(doc, s, db, swDraw); }
        finally { s.Drawing = false; }
        s.TagOf.Clear();
        foreach (var (tag, id) in s.Ent) s.TagOf[id] = tag;
        foreach (var (id, tag) in s.DecoOf) s.TagOf[id] = tag;
        s.Moved.Clear(); s.Reverted = false; s.LinkTouched.Clear();
        try { s.DrawSig = DrawSigOf(s); } catch { s.DrawSig = ""; }
    }

    private static void DrawCore(Document doc, State s, Database db, System.Diagnostics.Stopwatch swDraw)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(IdApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = IdApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId ll = CivilUtil.EnsureLayer(db, tr, LLink, 7), ln = CivilUtil.EnsureLayer(db, tr, LNode, 7), lc = CivilUtil.EnsureLayer(db, tr, LCut, 30);
        var ids = new ObjectIdCollection();
        // ★[JACK 1204 «객체가 겹칠 때 순위 — 무조건 배수지 · 탱크 · 가압장 · 밸브가 가장 위 · 그다음 절점 · 그다음 관로»] 그리는 차례를 맞추려고 종류별로 모아 둔다
        var orderLow = new ObjectIdCollection(); var orderMid = new ObjectIdCollection(); var orderTop = new ObjectIdCollection();
        // ★[JACK 1204 스샷 «끝점을 잡아 옮기고 싶어도 관망해석 관로가 찍혀서 안 돼»] 외톨이 관(아직 안 이은 선 — 지금 손보는 선)은 이음 관 위 · 절점 아래 — 끝점이 관 위에 겹쳐도 이 선이 먼저 잡히게
        var orderCut = new ObjectIdCollection();
        void Put(Entity e, ObjectId layer, short color, string tag)
        {
            // ★[JACK 1204 «No View 상태에서는 원조 EPANET 처럼 회색조»] 값으로 칠하지 않는 관 · 절점은 회색(8번)
            e.LayerId = layer; e.ColorIndex = color == 256 && (layer == ll || layer == ln) ? Gray(s) : color;
            var id = ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, IdApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag))) e.XData = rb;
            ids.Add(id);
            s.Ent[tag] = id;
            if (layer == ll) orderLow.Add(id); else if (layer == lc) orderCut.Add(id); else if (layer == ln) orderMid.Add(id);
        }
        // 기호 크기 — 관망 크기에 맞춤(EPANET 의 Node Size 3 쯤으로 보이게)
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in s.Raw.Pipes) foreach (var q in p.Pts) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        foreach (var q in s.LooseIds.Values) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        double diag = x1 > x0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        // ★[JACK 1202 «확대 · 축소해도 노드 크기가 그대로 유지되어야»] 기호 크기 = 지금 화면 높이의 일정 비율(EPANET 의 Node Size 3 쯤).
        //   화면 배율이 바뀌면 한가할 때 다시 맞춘다(OnIdle → ResizeNodes). 화면 없는 Civil 에서는 관망 크기에 맞춘다
        double view = ViewSize();
        // ★[JACK 1203 스샷 «처음 부를 때 절점이 거대 · 불러지고 나면 작아져»] 파일을 막 열었을 때는 화면이 아직 관망에 안 맞춰져 있다(훨씬 넓게 보는 중)
        //   → 그때는 «전체 보기»를 했을 때의 화면 높이로 그린다. 그 뒤 실제 화면에는 한가할 때 다시 맞춘다
        double fit = FitView(x0, y0, x1, y1);
        if (view > 0 && fit > 0 && view > 2 * fit) view = fit;
        var mo = s.P.Map;
        double r = (view > 0 ? view * NodeRatio : Math.Clamp(diag / 700, 0.15, 12)) * NodeScale(mo);
        double basis = view > 0 ? view : r / NodeRatio;       // 글 · 화살표 · 관 굵기의 기준(화면 높이)
        double lw = LinkWidth(mo, basis), th = TextHeight(mo, basis), ah = ArrowLen(mo, basis);
        ObjectId lt = CivilUtil.EnsureLayer(db, tr, LLabel, 7);
        s.NodeR = r; s.DrawnView = view; s.NodeAt.Clear(); s.LinkAt.Clear(); s.LinkPts.Clear(); s.Scaled.Clear(); s.SpecialAt.Clear(); s.DecoOf.Clear();
        ClearFills(s);
        // ★[JACK 1203 스샷 «노드 위치마다 작은 폴리선과 점이 같이 잡혀 — 폴리선은 없애»] 절점의 채움은 도면 객체가 아니라 화면에만 그리는 그림으로:
        //   절점을 고르면 점 하나만 잡힌다(특성 창 «전체 (2)» → 점 1개). 채움은 그대로 보이고 화면 배율에 맞춰 크기를 따라간다.
        void Fill(Autodesk.AutoCAD.DatabaseServices.Polyline e, char kind, P2 at, double a, double b, short color = 256, string tag = "")
        {
            if (PipeLog.Headless) { e.Dispose(); return; }
            try
            {
                e.SetDatabaseDefaults(db);
                if (color == 257) e.Color = Autodesk.AutoCAD.Colors.Color.FromRgb(255, 255, 255);      // 바탕색과 상관없는 진짜 흰색(7번은 흰 바탕에서 검게 보인다)
                else e.ColorIndex = color == 256 ? Gray(s) : color;
                // ★[JACK 1204 «선이 절점보다 위로 나와서 절점 위에 선이 보여»] 원본은 관을 먼저 · 절점을 나중에 그린다(절점이 늘 관 위).
                //   채움을 도면 객체와 같은 판(Main)에 그리면 차례가 보장되지 않는 것으로 보임 → 늘 도면 객체 위의 판(DirectTopmost)에 그린다.
                // 배수지 · 탱크의 채움은 절점의 채움보다 위에(차례 값이 큰 것이 위)
                Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager.AddTransient(e, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, kind is 'R' or 'K' or 'W' ? 200 : 128, new IntegerCollection());
                s.Fills.Add((e, kind, at));
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET] 절점 채움 — " + ex.Message); try { e.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        }
        void Extra(Entity e, char kind, P2 at, double a, double b, short color = 256, string tag = "")
        {
            e.LayerId = lt; e.ColorIndex = color;
            var id = ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            if (tag.Length > 0) using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, IdApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag))) e.XData = rb;
            if (tag.StartsWith("N:", StringComparison.Ordinal)) s.DecoOf[id] = tag;
            if (kind is 'B' or 'U' or 'V') { orderTop.Add(id); if (tag.StartsWith("L:", StringComparison.Ordinal)) s.SymOf[id] = tag; }      // 가압장 · 밸브 기호
            ids.Add(id);
            s.Scaled.Add((id, kind, at, a, b));
        }
        void Label(string text, P2 at, double ox, double oy, short color = 256)
        {
            var t = new DBText { TextString = text };
            ShapeText(t, at, ox, oy, r, th);
            Extra(t, 'T', at, ox, oy, color);
        }
        var net = s.Built?.Net;
        // 관
        var pipeOfRaw = new Dictionary<int, HydroPipe>();
        if (s.Built != null) for (int k = 0; k < net!.Pipes.Count; k++) pipeOfRaw[s.Built.PipeOf[k]] = net.Pipes[k];
        var lbr = s.P.LegendOf(false, s.P.LinkView);
        // 절점의 높이(3D): 절점 = 표고 · 배수지 = 수두 · 탱크 = 바닥 표고 + 처음 수위
        var zOf = new Dictionary<string, double>();
        // ★[JACK 1203 «그냥 평면으로 바꾸고 3D 변환은 없애 — 관망해석에서 3D 는 큰 의미가 없어»] 관망도는 평면(높이 0)에 그린다.
        //   관을 절점 표고끼리 곧게 이은 선은 실제 종단이 아니었다. 표고 · 수두는 속성 · OD 에 그대로 있고, 해석은 그 값을 쓴다
        if (net != null) foreach (var n0 in net.Nodes) zOf[n0.Id] = 0;
        for (int i = 0; i < s.Raw.Pipes.Count; i++)
        {
            var p = s.Raw.Pipes[i];
            if (p.Pts.Count < 2) continue;
            if (pipeOfRaw.TryGetValue(i, out var hp))
            {
                // ★[JACK 1204 «기본적인 캐드 기능 offset 이나 뭐 그런 것들은 사용해도 관로가 생성이 안 돼 — 캐드에 EPANET 을 구현한 큰 이유가 작도의 자유로움»]
                //   관 = 평면 폴리선(LWPOLYLINE · 높이 0). 3D 폴리선은 캐드의 간격띄우기(OFFSET) 등이 안 먹는다(관망도는 1203 부터 평면 — 높이 쓸 일 없음).
                double za = zOf.TryGetValue(hp.From, out double z0) ? z0 : 0, zb = zOf.TryGetValue(hp.To, out double z1) ? z1 : 0;
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int k = 0; k < p.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(p.Pts[k].X, p.Pts[k].Y), 0, 0, 0);
                double zMid = (za + zb) / 2;
                short c = 256;
                double? lv = s.P.LinkView != "No View" ? LinkValue(s, hp, s.P.LinkView) : null;
                if (lv is double v) c = ColorOf(v, lbr);
                if (mo.LinkSize > 1) pl.LineWeight = LinkWeight(mo.LinkSize);      // 3D 폴리선에는 폭이 없다 → 선 굵기(캐드의 «선가중치 표시»가 켜져 있어야 보인다)
                Put(pl, ll, c, "L:" + hp.Id);
                s.LinkAt.Add(("L:" + hp.Id, p.Pts));
                s.LinkPts.TryAdd("L:" + hp.Id, p.Pts);      // ★[중간 점검 1209] 색인 — 같은 이름표면 첫 것(전의 FirstOrDefault 와 같다)
                // 밸브 · 펌프: 그 자리에 기호(양쪽 절점은 겹쳐 보인다 — 선의 길이는 «보이기 위한 것»일 뿐)
                if (hp.Kind.Length > 0)
                {
                    var (sm, sa) = MidOf(p.Pts);
                    // ★[JACK 1204 «가압장과 밸브만 색상이 이상해 — 가압장과 밸브는 상시 흰 · 검이야»] 기호는 값 · 보기와 상관없이 7번(검은 바탕 = 흰색 · 흰 바탕 = 검정)
                    const short sc = 7;
                    if (hp.Kind == "Pump" ? !mo.SymPumps : !mo.SymValves) { }      // Map Options › Symbols 에서 끈 기호는 안 그린다(선은 그대로)
                    else if (hp.Kind == "Pump")
                    {
                        // ★[JACK 1203 스샷 «펌프가 화살표로 나와 — EPANET처럼»] 펌프 = 동그란 몸 + 흐름 쪽으로 난 토출구(네모)
                        var body = Disc(sm, 1.9 * r); body.Elevation = zMid;
                        Extra(body, 'B', sm, 0, 0, sc, "L:" + hp.Id);
                        var noz = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                        noz.AddVertexAt(0, Point2d.Origin, 0, 0, 0); noz.AddVertexAt(1, Point2d.Origin, 0, 0, 0);
                        ShapeNozzle(noz, sm, sa, r); noz.Elevation = zMid;
                        Extra(noz, 'U', sm, sa, 0, sc, "L:" + hp.Id);
                    }
                    else
                    {
                        var sym = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                        for (int k = 0; k < 3; k++) sym.AddVertexAt(k, Point2d.Origin, 0, 0, 0);
                        ShapeSymbol(sym, 'V', sm, sa, r);
                        sym.Elevation = zMid;
                        Extra(sym, 'V', sm, sa, 0, sc, "L:" + hp.Id);
                    }
                    s.SpecialAt.Add(("L:" + hp.Id, sm));
                }
                // 이름 · 값 · 흐름 화살표(관의 가운데)
                if (mo.LinkIds || mo.LinkValues || mo.Arrows != "None")
                {
                    var (mid, ang) = MidOf(p.Pts);
                    if (mo.LinkIds) Label(hp.Id, mid, 0, 0.5);
                    if (mo.LinkValues && lv is double lvv) Label(lvv.ToString("F" + Math.Clamp(s.P.Prefs.LinkDecimals, 0, 6), CultureInfo.InvariantCulture), mid, 0, -1.4, c);
                    if (mo.Arrows != "None" && s.Res != null && s.Res.Ok && s.Res.Pipes.TryGetValue(hp.Id, out var fo) && Math.Abs(fo.Flow) > 1e-9)
                    {
                        double dir = fo.Flow < 0 ? ang + Math.PI : ang;
                        var ar = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                        ar.AddVertexAt(0, Point2d.Origin, 0, 0, 0); ar.AddVertexAt(1, Point2d.Origin, 0, 0, 0);
                        ShapeArrow(ar, mid, dir, ah);
                        ar.Elevation = zMid;
                        Extra(ar, 'A', mid, dir, 0, c);
                    }
                }
            }
            else
            {
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int k = 0; k < p.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(p.Pts[k].X, p.Pts[k].Y), 0, 0, 0);
                Put(pl, lc, 256, "X:P" + (p.Uid.Length > 0 ? p.Uid : (i + 1).ToString(CultureInfo.InvariantCulture)));     // 공급 점과 안 이어져 해석에서 빠진 관
            }
        }
        // 절점: 속이 찬 동그라미(폭이 있는 닫힌 폴리선) · 배수지: 속이 찬 네모
        // ★[JACK 1203 «절점이 폴리선으로 작성되는데 그냥 점 형태로»] 절점 = 점 객체(Point). 보이는 모양은 도면의 점 모양(PDMODE · PDSIZE)을 따른다
        //   → 모드를 켠 동안만 «동그라미 + 점 · 화면에 맞춘 크기»로 두고, 끌 때 원래 값으로 되돌린다. 배수지는 네모(폴리선) 그대로.
        try
        {
            if (PipeStore.GetText(db, PdKey).Length == 0) PipeStore.SetText(db, PdKey, db.Pdmode.ToString(CultureInfo.InvariantCulture) + "," + db.Pdsize.ToString("R", CultureInfo.InvariantCulture));
            db.Pdmode = 32; db.Pdsize = 2 * r;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 점 모양 — " + ex.Message); }
        Entity Dot(double x, double y, double z) => new DBPoint(new Point3d(x, y, z));
        var nbr = s.P.LegendOf(true, s.P.NodeView);
        if (net != null)
            foreach (var n in net.Nodes)
            {
                short c = 256;
                if (s.P.NodeView != "No View" && NodeValue(s, n, s.P.NodeView) is double v) c = ColorOf(v, nbr);
                if (n.Kind == HydroNodeKind.Reservoir && mo.SymTanks)
                {
                    var box = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    // ★[JACK 1204 스샷 «배수지가 너무 작게 나와 · 원하고 겹쳐 있어»] 기호를 2.5배로 · 점(동그라미)은 기호와 같은 색이라 기호 안에 묻힌다
                    box.AddVertexAt(0, Point2d.Origin, 0, 0, 0); box.AddVertexAt(1, Point2d.Origin, 0, 0, 0);
                    ShapeRes(box, new P2(n.X, n.Y), SymK * r);
                    // ★[JACK 1204 스샷 «배수지 부분에 절점도 같이 있는 것 같은데» → «점 표시를 숨김»] 객체는 점(고르기 · 속성 · OD 용)이지만 보이지 않게 — 원본처럼 기호만.
                    //   점 모양(PDMODE 원)이 물 네모 높이와 같아 1px 삐져나왔다. 누르기는 EpaInput 이 자리로 찾는다
                    var rdot = Dot(n.X, n.Y, zOf[n.Id]); rdot.Visible = false;
                    Put(rdot, ln, c == 256 ? Gray(s) : c, "N:" + n.Id);
                    orderTop.Add(s.Ent["N:" + n.Id]);
                    box.Elevation = zOf[n.Id];
                    // 탱크는 다른 기호(위가 넓은 T 꼴) — EPANET 화면처럼 배수지와 가려 보이게
                    if (n.Tank) { box.AddVertexAt(2, Point2d.Origin, 0, 0, 0); ShapeTank(box, new P2(n.X, n.Y), SymK * r); }
                    Fill(box, n.Tank ? 'K' : 'R', new P2(n.X, n.Y), 0, 0, c == 256 ? Gray(s) : c, "N:" + n.Id);
                    if (!n.Tank) { var wall = Wall(new P2(n.X, n.Y), SymK * r); wall.Elevation = zOf[n.Id]; Fill(wall, 'W', new P2(n.X, n.Y), 0, 0, 7, "N:" + n.Id); }
                }
                else
                {
                    // ★[JACK 1204 스샷(원조 EPANET 의 Map Options › Nodes) «스샷에 있는 기능을 똑같이»]
                    //   Display Junctions(끄면 절점을 안 그림) · Proportional to Value(값의 구간이 높을수록 크게) · Display Border(바탕과 반대 색의 가는 테두리)
                    var dot = Dot(n.X, n.Y, zOf[n.Id]);
                    if (!mo.ShowJunctions) dot.Visible = false;
                    Put(dot, ln, c, "N:" + n.Id);
                    if (mo.ShowJunctions)
                    {
                        double pk = 1;
                        if (mo.NodeProportional && s.P.NodeView != "No View" && NodeValue(s, n, s.P.NodeView) is double pv) { int step = 0; while (step < nbr.Length && pv >= nbr[step]) step++; pk = 1 + 0.4 * step; }
                        var disc = Disc(new P2(n.X, n.Y), r * pk); disc.Elevation = zOf[n.Id];
                        Fill(disc, 'D', new P2(n.X, n.Y), 0, 0, c, "N:" + n.Id);
                        if (pk != 1) s.FillK[disc] = pk;
                        if (mo.NodeBorder)
                        {
                            var ring = Ring(new P2(n.X, n.Y), r * pk); ring.Elevation = zOf[n.Id];
                            Fill(ring, 'O', new P2(n.X, n.Y), 0, 0, 7, "N:" + n.Id);      // 7번 = 검은 바탕에서 흰색 · 흰 바탕에서 검정
                            if (pk != 1) s.FillK[ring] = pk;
                        }
                    }
                }
                s.NodeAt["N:" + n.Id] = (new P2(n.X, n.Y), n.Kind == HydroNodeKind.Reservoir);
                if (mo.NodeIds) Label(n.Id, new P2(n.X, n.Y), 1.5, 0.4);
                if (mo.NodeValues && s.P.NodeView != "No View" && NodeValue(s, n, s.P.NodeView) is double nv) Label(nv.ToString("F" + Math.Clamp(s.P.Prefs.NodeDecimals, 0, 6), CultureInfo.InvariantCulture), new P2(n.X, n.Y), 1.5, -1.3, c);
            }
        foreach (var (id, q) in s.LooseIds)
        {
            bool isRes = s.LooseRes.ContainsKey(id);
            if (isRes && mo.SymTanks)
            {
                var box = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                box.AddVertexAt(0, Point2d.Origin, 0, 0, 0); box.AddVertexAt(1, Point2d.Origin, 0, 0, 0);
                ShapeRes(box, q, SymK * r);
                var ldot = Dot(q.X, q.Y, 0); ldot.Visible = false;      // 배수지 · 탱크 자리의 점은 안 보이게(기호만 — JACK 1204)
                Put(ldot, ln, Gray(s), "N:" + id);
                bool lt2 = s.LooseRes[id].Tank;
                if (lt2) { box.AddVertexAt(2, Point2d.Origin, 0, 0, 0); ShapeTank(box, q, SymK * r); }
                Fill(box, lt2 ? 'K' : 'R', q, 0, 0, Gray(s), "N:" + id);
                if (!lt2) Fill(Wall(q, SymK * r), 'W', q, 0, 0, 7, "N:" + id);
            }
            else
            {
                Put(Dot(q.X, q.Y, 0), ln, Gray(s), "N:" + id);
                Fill(Disc(q, r), 'D', q, 0, 0, Gray(s), "N:" + id);
            }
            s.NodeAt["N:" + id] = (q, isRes);
        }
        Declutter(tr, s, r, th);
        // 지도 위의 글(Labels) — 계기를 건 글은 그 절점 · 관의 지금 값이 뒤에 붙는다
        for (int li = 0; li < s.P.Labels.Count && mo.ShowLabels; li++)
        {
            var lb = s.P.Labels[li];
            string meter = "";
            if (lb.MeterType == "Node" && net?.Node(lb.MeterId) is { } mn && s.P.NodeView != "No View" && NodeValue(s, mn, s.P.NodeView) is double mv) meter = "  " + mv.ToString("F" + Math.Clamp(s.P.Prefs.NodeDecimals, 0, 6), CultureInfo.InvariantCulture);
            else if (lb.MeterType == "Link" && net?.Pipes.FirstOrDefault(q => q.Id == lb.MeterId) is { } ml && s.P.LinkView != "No View" && LinkValue(s, ml, s.P.LinkView) is double lv2) meter = "  " + lv2.ToString("F" + Math.Clamp(s.P.Prefs.LinkDecimals, 0, 6), CultureInfo.InvariantCulture);
            var lt3 = new DBText { TextString = lb.Text + meter, Height = Math.Max(1e-6, basis * 0.0013 * Math.Clamp(lb.FontSize, 4, 40)), Position = new Point3d(lb.X, lb.Y, 0) };
            Extra(lt3, 'M', new P2(lb.X, lb.Y), lb.FontSize, 0, 7, "B:" + li.ToString(CultureInfo.InvariantCulture));
        }
        // 겹칠 때의 차례: 관로(맨 아래) → 절점 → 배수지 · 탱크 · 가압장 · 밸브(맨 위)
        try
        {
            var dot = (DrawOrderTable)tr.GetObject(ms.DrawOrderTableId, OpenMode.ForWrite);
            if (orderLow.Count > 0) dot.MoveToBottom(orderLow);
            if (orderCut.Count > 0) dot.MoveToTop(orderCut);
            if (orderMid.Count > 0) dot.MoveToTop(orderMid);
            if (orderTop.Count > 0) dot.MoveToTop(orderTop);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 그리는 차례 — " + ex.Message); }
        CivilUtil.MakeGroup(db, tr, Group, ids, "DH 관로 — EPANET 모드");
        // 객체 자료(OD) 표 «EPANET» — 객체마다 지금 값을 적는다(기존 OD 는 그대로)
        var swOd = System.Diagnostics.Stopwatch.StartNew();
        s.OdWritten.Clear(); s.OdTouch.Clear();
        // ★[JACK 1204 · 잰 값(객체 28,541): 그릴 때마다 OD 적기 5 ~ 7초] 큰 관망은 그릴 때 OD 를 적지 않는다(값은 EPANET 속성 창에서 · 고친 객체의 OD 는 그때 적는다)
        int odN = ids.Count > OdMaxObjects ? 0 : EpaOd.Write(db, tr, s);
        long tOd = swOd.ElapsedMilliseconds;
        tr.Commit();
        PipeLog.Line(ids.Count > OdMaxObjects ? $"[EPANET] 객체 자료(OD) 건너뜀 — 객체 {ids.Count:N0}개(한도 {OdMaxObjects:N0})" : $"[EPANET] 객체 자료(OD) {odN}개 적음 — {tOd} ms");
        s.HiddenPts = new();      // 새로 만든 점은 모두 보이는 상태
        try { ResizeFills(s, r, db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 처음 그릴 때도 기호에 가려질 절점(동그라미 + 점)을 숨긴다
        PipeLog.Line($"[EPANET] 모형에 그림 — 객체 {ids.Count} · {swDraw.ElapsedMilliseconds} ms");
        if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private const double NodeRatio = 0.0042;
    // Map Options 의 크기 → 도면 길이(화면 높이에 비례 — EPANET 의 처음 값: Node Size 3 · Link Size 1 · Font 7 · Arrow 5)
    private static double NodeScale(EpaMapOptions o) => Math.Clamp(o.NodeSize, 1, 9) / 3.0;

    /// <summary>
    /// ★[JACK 1204 스샷(원본 탱크 — 흰 바탕에 검정)] 값으로 칠하지 않는(No View) 관 · 절점 · 배수지 · 탱크의 색 — 원본 Uglobals.MapGrayColor:
    /// 흰색 · 옅은 노랑 · 옅은 회색 바탕 = 검정(7번 — 밝은 바탕에서 검게 보임) · 검은 바탕 = 회색(8번 · v0.57.4 «원조처럼 회색조»).
    /// </summary>
    private static short Gray(State s) => s.P.Map.Background == 3 ? (short)8 : (short)7;
    private static double LinkWidth(EpaMapOptions o, double view) => o.LinkSize <= 1 ? 0 : view * 0.0007 * (Math.Clamp(o.LinkSize, 1, 9) - 1);
    private static LineWeight LinkWeight(int size) => Math.Clamp(size, 1, 9) switch
    {
        2 => LineWeight.LineWeight030, 3 => LineWeight.LineWeight040, 4 => LineWeight.LineWeight050, 5 => LineWeight.LineWeight060,
        6 => LineWeight.LineWeight070, 7 => LineWeight.LineWeight080, 8 => LineWeight.LineWeight090, 9 => LineWeight.LineWeight100, _ => LineWeight.ByLayer,
    };

    private static double TextHeight(EpaMapOptions o, double view) => view * 0.0013 * Math.Clamp(o.FontSize, 4, 20);
    private static double ArrowLen(EpaMapOptions o, double view) => view * 0.0014 * Math.Clamp(o.ArrowSize, 1, 9);

    private static void ShapeText(DBText t, P2 at, double ox, double oy, double r, double h)
    {
        t.Height = Math.Max(h, 1e-6);
        t.Position = new Point3d(at.X + ox * r, at.Y + oy * h, 0);
    }

    private static void ShapeArrow(Autodesk.AutoCAD.DatabaseServices.Polyline pl, P2 at, double dir, double len)
    {
        double cx = Math.Cos(dir) * len, cy = Math.Sin(dir) * len;
        pl.SetPointAt(0, new Point2d(at.X - cx, at.Y - cy)); pl.SetPointAt(1, new Point2d(at.X + cx, at.Y + cy));
        pl.SetStartWidthAt(0, len * 1.3); pl.SetEndWidthAt(0, 0);
    }

    /// <summary>속을 채운 동그라미(폭이 있는 닫힌 폴리선) — 절점(점 객체) 위에 얹는 기호. 반지름 = r.</summary>
    private static Autodesk.AutoCAD.DatabaseServices.Polyline Disc(P2 at, double r)
    {
        var d = new Autodesk.AutoCAD.DatabaseServices.Polyline();
        d.AddVertexAt(0, Point2d.Origin, 1, 0, 0); d.AddVertexAt(1, Point2d.Origin, 1, 0, 0);
        d.Closed = true;
        ShapeDisc(d, at, r);
        return d;
    }

    /// <summary>가는 고리(폭 없는 원) — 절점의 흰 테두리.</summary>
    private static Autodesk.AutoCAD.DatabaseServices.Polyline Ring(P2 at, double r)
    {
        var d = new Autodesk.AutoCAD.DatabaseServices.Polyline();
        d.AddVertexAt(0, Point2d.Origin, 1, 0, 0); d.AddVertexAt(1, Point2d.Origin, 1, 0, 0);
        d.Closed = true;
        ShapeRing(d, at, r);
        return d;
    }

    private static void ShapeRing(Autodesk.AutoCAD.DatabaseServices.Polyline d, P2 at, double r)
    {
        double q = r * 1.06;
        d.SetPointAt(0, new Point2d(at.X - q, at.Y)); d.SetPointAt(1, new Point2d(at.X + q, at.Y));
    }

    private static void ShapeDisc(Autodesk.AutoCAD.DatabaseServices.Polyline d, P2 at, double r)
    {
        d.SetPointAt(0, new Point2d(at.X - r / 2, at.Y)); d.SetPointAt(1, new Point2d(at.X + r / 2, at.Y));
        d.SetStartWidthAt(0, r); d.SetEndWidthAt(0, r); d.SetStartWidthAt(1, r); d.SetEndWidthAt(1, r);
    }

    /// <summary>
    /// ★[JACK 1203 스샷 «줌아웃 때 노드 값이 겹쳐 보이면 안 돼 — 겹치지 않게 대표적으로 몇 개 보이고 확대할수록 다 표현»]
    /// 값 · 이름 글 가운데 서로 겹치는 것은 숨긴다. 글 크기는 화면에 비례하므로, 멀리서 보면 글이 차지하는 도면 넓이가 커져 적게 보이고
    /// 확대하면 다 보인다. 먼저 그린 글이 자리를 차지한다(차례가 늘 같아 확대 · 축소해도 같은 글이 남는다).
    /// </summary>
    private static void Declutter(Transaction tr, State s, double r, double th)
    {
        if (th <= 0) return;
        double gx = th * 1.1, gy = th * 1.25;       // 자리 칸(글 한 자 폭 · 한 줄 높이쯤)
        var taken = new HashSet<(long, long)>();
        foreach (var (id, kind, at, ox, oy) in s.Scaled)
        {
            if (kind != 'T' || id.IsNull || id.IsErased) continue;
            if (tr.GetObject(id, OpenMode.ForWrite, false, true) is not DBText t) continue;
            double x0 = at.X + ox * r, y0 = at.Y + oy * th, w = Math.Max(1, t.TextString.Length) * th * 0.72, h = th;
            long a0 = (long)Math.Floor((x0 - th * 0.3) / gx), a1 = (long)Math.Floor((x0 + w + th * 0.3) / gx), b0 = (long)Math.Floor((y0 - th * 0.2) / gy), b1 = (long)Math.Floor((y0 + h + th * 0.2) / gy);
            bool free = true;
            for (long a = a0; a <= a1 && free; a++) for (long b = b0; b <= b1; b++) if (taken.Contains((a, b))) { free = false; break; }
            if (free) for (long a = a0; a <= a1; a++) for (long b = b0; b <= b1; b++) taken.Add((a, b));
            if (t.Visible != free) t.Visible = free;
        }
    }

    /// <summary>탱크 기호 — 위가 넓고 아래가 좁은 T 꼴(꼭짓점 셋 · 폭으로 모양을 낸다).</summary>
    /// <summary>
    /// 탱크 기호 — 원본 EPANET 의 DrawTank: 윗판(폭 4s · 높이 2s — 절점 자리에서 위로) + 기둥(폭 2s · 높이 2s — 아래로).
    /// 세로로 선 폴리선 셋(꼭짓점)의 구간 폭으로 그린다.
    /// </summary>
    private static void ShapeTank(Autodesk.AutoCAD.DatabaseServices.Polyline pl, P2 at, double s)
    {
        pl.SetPointAt(0, new Point2d(at.X, at.Y + 2.0 * s)); pl.SetPointAt(1, new Point2d(at.X, at.Y)); pl.SetPointAt(2, new Point2d(at.X, at.Y - 2.0 * s));
        pl.SetStartWidthAt(0, 4.0 * s); pl.SetEndWidthAt(0, 4.0 * s); pl.SetStartWidthAt(1, 2.0 * s); pl.SetEndWidthAt(1, 2.0 * s);
    }

    /// <summary>
    /// ★[JACK 1204 스샷(원본 EPANET) «배수지가 그냥 네모 모양»] 배수지 기호 — 원본 EPANET 의 DrawReserv: 물 = 채운 네모(폭 4s · 높이 2s · 절점 자리가 가운데).
    /// 벽(<see cref="ShapeWall"/>)은 따로: 위가 트인 통(물 위로 s 만큼 솟음).
    /// </summary>
    private static void ShapeRes(Autodesk.AutoCAD.DatabaseServices.Polyline pl, P2 at, double s)
    {
        pl.SetPointAt(0, new Point2d(at.X - 2.0 * s, at.Y)); pl.SetPointAt(1, new Point2d(at.X + 2.0 * s, at.Y));
        pl.SetStartWidthAt(0, 2.0 * s); pl.SetEndWidthAt(0, 2.0 * s); pl.SetStartWidthAt(1, 2.0 * s); pl.SetEndWidthAt(1, 2.0 * s);
    }

    /// <summary>배수지의 벽 — 위가 트인 통의 테두리 + 물의 윗선(가는 선 · 바탕과 반대 색).</summary>
    private static Autodesk.AutoCAD.DatabaseServices.Polyline Wall(P2 at, double s)
    {
        var d = new Autodesk.AutoCAD.DatabaseServices.Polyline();
        for (int i = 0; i < 6; i++) d.AddVertexAt(i, Point2d.Origin, 0, 0, 0);
        ShapeWall(d, at, s);
        return d;
    }

    private static void ShapeWall(Autodesk.AutoCAD.DatabaseServices.Polyline d, P2 at, double s)
    {
        double w = 2.0 * s;
        d.SetPointAt(0, new Point2d(at.X - w, at.Y + w)); d.SetPointAt(1, new Point2d(at.X - w, at.Y - s)); d.SetPointAt(2, new Point2d(at.X + w, at.Y - s));
        d.SetPointAt(3, new Point2d(at.X + w, at.Y + w)); d.SetPointAt(4, new Point2d(at.X + w, at.Y + s)); d.SetPointAt(5, new Point2d(at.X - w, at.Y + s));
    }

    /// <summary>펌프의 토출구 — 몸(동그라미)의 한쪽 어깨에서 흐름 쪽으로 난 네모(EPANET 의 펌프 기호).</summary>
    private static void ShapeNozzle(Autodesk.AutoCAD.DatabaseServices.Polyline pl, P2 at, double dir, double r)
    {
        double dx = Math.Cos(dir), dy = Math.Sin(dir), nx = -dy, ny = dx;
        double ox = at.X + nx * 1.15 * r, oy = at.Y + ny * 1.15 * r;
        pl.SetPointAt(0, new Point2d(ox, oy)); pl.SetPointAt(1, new Point2d(ox + dx * 3.1 * r, oy + dy * 3.1 * r));
        pl.SetStartWidthAt(0, 1.5 * r); pl.SetEndWidthAt(0, 1.5 * r);
    }

    /// <summary>밸브(나비 꼴 — 두 세모가 꼭짓점을 맞댐) · 펌프(네모 몸 + 세모 토출) 기호. 크기 = 절점 기호의 배수(화면 비례).</summary>
    private static void ShapeSymbol(Autodesk.AutoCAD.DatabaseServices.Polyline pl, char kind, P2 at, double dir, double r)
    {
        double a = 2.6 * r, w = 3.2 * r, cx = Math.Cos(dir) * a, cy = Math.Sin(dir) * a;
        pl.SetPointAt(0, new Point2d(at.X - cx, at.Y - cy)); pl.SetPointAt(1, new Point2d(at.X, at.Y)); pl.SetPointAt(2, new Point2d(at.X + cx, at.Y + cy));
        if (kind == 'V') { pl.SetStartWidthAt(0, w); pl.SetEndWidthAt(0, 0); pl.SetStartWidthAt(1, 0); pl.SetEndWidthAt(1, w); }
        else { pl.SetStartWidthAt(0, w * 0.8); pl.SetEndWidthAt(0, w * 0.8); pl.SetStartWidthAt(1, w * 1.3); pl.SetEndWidthAt(1, 0); }
    }

    /// <summary>굽은 선의 가운데 점과 그 자리의 방향(rad).</summary>
    internal static (P2 At, double Ang) MidOf(List<P2> pts)
    {
        double total = 0;
        for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.DistPublic(pts[k], pts[k + 1]);
        double want = total / 2, run = 0;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double d = RawPipe.DistPublic(pts[k], pts[k + 1]);
            if (run + d >= want && d > 1e-9)
            {
                double t = (want - run) / d;
                return (new P2(pts[k].X + (pts[k + 1].X - pts[k].X) * t, pts[k].Y + (pts[k + 1].Y - pts[k].Y) * t), Math.Atan2(pts[k + 1].Y - pts[k].Y, pts[k + 1].X - pts[k].X));
            }
            run += d;
        }
        return (pts[0], 0);
    }


    /// <summary>그 범위를 «전체 보기»했을 때의 화면 높이(도면 단위). 모르면 0.</summary>
    private static double FitView(double x0, double y0, double x1, double y1)
    {
        if (PipeLog.Headless || x1 <= x0 && y1 <= y0) return 0;
        double aspect = 2;
        try { var sz = (Point2d)AcadApp.GetSystemVariable("SCREENSIZE"); if (sz.Y > 1) aspect = sz.X / sz.Y; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return Math.Max(y1 - y0, (x1 - x0) / aspect) * 1.02;
    }

    /// <summary>기호 크기를 지금 화면에 바로 맞춘다 — 창을 띄우기 전처럼 한가할 때를 못 기다리는 자리에서(명령 안 · 문서 잠금은 부르는 쪽).</summary>
    internal static void FitSymbols(Document doc, State s)
    {
        if (PipeLog.Headless) return;
        try { ResizeNodes(doc, s); doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>화면에만 그린 절점 채움을 지운다(다시 그리기 전 · 모드를 끌 때 · 다른 도면으로 갈 때).</summary>
    internal static void ClearFills(State s)
    {
        s.FillK.Clear();
        if (s.Fills.Count == 0) return;
        // ★[중간 점검 1209] 화면 그림은 그린 도면의 관리자로만 지운다 — 전에는 다른 도면의 채움(수만 개)을 «지금 앞 도면»의 관리자로 지운 뒤 바로 버려(Dispose)
        //   그 도면의 관리자에 버린 객체가 남았고, 그 도면으로 돌아와 다시 그릴 때 Civil 이 죽을 수 있었다 → 앞에 없는 도면의 채움은 그 도면이 앞에 올 때 지운다
        //   (EpaDockLink 의 _stale 과 같은 원리)
        var owner = _on.FirstOrDefault(kv => ReferenceEquals(kv.Value, s)).Key;
        if (owner != null && !ReferenceEquals(owner, AcadApp.DocumentManager.MdiActiveDocument))
        {
            _staleFills.Add((owner, s.Fills.Select(f => f.Ent).ToList()));
            s.Fills.Clear();
            s.DrawSig = "";      // 돌아오면 «전부 다시 그리기»로 — 색만 고치기(Recolor)는 채움을 새로 만들지 않아 절점 채움이 빈 채로 남는다
            return;
        }
        EraseFills(s.Fills.Select(f => f.Ent).ToList());
        s.Fills.Clear();
    }

    /// <summary>★[중간 점검 1209] 앞에 없는 도면에 그려 둔 채 남은 채움 — 그 도면이 앞에 올 때(한가할 때) 그 도면의 관리자로 지운다.</summary>
    private static readonly List<(Document D, List<Autodesk.AutoCAD.DatabaseServices.Polyline> E)> _staleFills = new();
    /// <summary>★[중간 점검 1209] 닫힌 도면에 그렸던 채움 — 닫히는 동안은 지우지도 버리지도 않고 붙들어 둔다(놓아 두면 GC 가 다른 스레드에서 지운다 · EpaDockLink 의 _orphans).
    /// ★[중간 점검 1209 독립 검토 L-7] 그 뒤 처음 한가할 때 UI 스레드에서 버리고 비운다(OnIdle — 전: 영영 붙들어 메모리가 늘었다).</summary>
    private static readonly List<Autodesk.AutoCAD.DatabaseServices.Polyline> _orphanFills = new();

    /// <summary>지금 앞 도면의 관리자에서 채움을 지우고 버린다(그 채움을 그린 도면이 앞에 있을 때만 부른다).</summary>
    private static void EraseFills(List<Autodesk.AutoCAD.DatabaseServices.Polyline> list)
    {
        try
        {
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            var none = new IntegerCollection();
            foreach (var e in list) { try { tm.EraseTransient(e, none); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { e.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 절점 채움 지우기 — " + ex.Message); }
    }

    /// <summary>앞 도면에 남은 옛 채움을 지운다(한가할 때).</summary>
    private static void EraseStaleFills(Document act)
    {
        for (int i = _staleFills.Count - 1; i >= 0; i--)
            if (ReferenceEquals(_staleFills[i].D, act)) { EraseFills(_staleFills[i].E); _staleFills.RemoveAt(i); }
    }

    /// <summary>절점 채움의 크기를 지금 반지름에 맞춘다.</summary>
    private static void ResizeFills(State s, double r, Database? db = null)
    {
        if (s.Fills.Count == 0) return;
        try
        {
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            var none = new IntegerCollection();
            // ★[JACK 1204 «가끔 줌아웃하면 배수지나 가압장 심볼 위로 절점이 올라오는데 모두 고쳐»] 기호는 화면에 맞춘 크기라 멀리서 보면 이웃 절점과 겹친다
            //   → 배수지 · 탱크 · 가압장 · 밸브 기호에 가려질 자리의 절점 동그라미는 그리지 않는다(가까이 보면 다시 나온다). 그리는 차례에 기대지 않는다.
            // ★[JACK 1204 스샷 «어떨 때는 절점 안이 비어 보이고 어떨 때는 채워져» · ai-e6 가 짚은 원인] 전에는 배수지 둘레를 «원»으로 보고 숨겨서
            //   납작한 네모 기호의 위아래 바깥 절점까지 숨겼고, 숨겨도 점 객체(동그라미)는 남아 «속 빈 고리»로 보였다.
            //   → ① 실제 기호 모양(배수지 = 네모 · 탱크 = 그 바깥 네모 · 가압장 / 밸브 = 원)과 겹칠 때만 숨긴다 ② 숨기는 절점은 점 객체도 함께 숨긴다(채워졌거나 아예 없거나).
            double sq = SymK * r;
            var tops = new List<(P2 At, double Hx, double Hy, bool Round)>();
            foreach (var (_, k0, a0) in s.Fills)
            {
                if (k0 == 'R') tops.Add((a0, 2.0 * sq + r, 2.0 * sq + r, false));
                else if (k0 == 'K') tops.Add((a0, 2.0 * sq + r, 2.0 * sq + r, false));
            }
            foreach (var sc in s.Scaled) if (sc.Item2 is 'B' or 'U' or 'V') tops.Add((sc.Item3, 3.2 * r, 3.2 * r, true));
            bool Covered(P2 at)
            {
                foreach (var (ta, hx, hy, round) in tops)
                {
                    double dx = Math.Abs(at.X - ta.X), dy = Math.Abs(at.Y - ta.Y);
                    if (round ? dx * dx + dy * dy < hx * hx : dx < hx && dy < hy) return true;
                }
                return false;
            }
            var hide = new HashSet<(long, long)>();
            foreach (var (e, kind, at) in s.Fills)
            {
                double rk = s.FillK.TryGetValue(e, out double fk) ? r * fk : r;
                if (kind is 'D' or 'O' && tops.Count > 0 && Covered(at)) { rk = 0; hide.Add(((long)Math.Round(at.X * 1000), (long)Math.Round(at.Y * 1000))); }
                if (kind == 'D' && e.NumberOfVertices == 2) ShapeDisc(e, at, rk);
                else if (kind == 'O' && e.NumberOfVertices == 2) ShapeRing(e, at, rk);
                else if (kind == 'R' && e.NumberOfVertices == 2) ShapeRes(e, at, SymK * r);
                else if (kind == 'W' && e.NumberOfVertices == 6) ShapeWall(e, at, SymK * r);
                else if (kind == 'K' && e.NumberOfVertices == 3) ShapeTank(e, at, SymK * r);
                tm.UpdateTransient(e, none);
            }
            if (db != null) SyncHiddenPoints(s, db, hide);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 절점 채움 크기 — " + ex.Message); }
    }

    /// <summary>기호에 가려진 절점의 점 객체를 숨기고, 다시 드러난 것은 보인다 — 바뀐 것만 연다.</summary>
    private static void SyncHiddenPoints(State s, Database db, HashSet<(long, long)> hide)
    {
        if (hide.SetEquals(s.HiddenPts)) return;
        try
        {
            bool show = s.P.Map.ShowJunctions;
            using var tr = db.TransactionManager.StartTransaction();
            foreach (var (tag, (at, isRes)) in s.NodeAt)
            {
                if (isRes) continue;
                var key = ((long)Math.Round(at.X * 1000), (long)Math.Round(at.Y * 1000));
                bool was = s.HiddenPts.Contains(key), now = hide.Contains(key);
                if (was == now || !s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                if (tr.GetObject(id, OpenMode.ForWrite, false, true) is Entity e) e.Visible = show && !now;
            }
            tr.Commit();
            s.HiddenPts = hide;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 가려진 절점 숨기기 — " + ex.Message); }
    }

    private static double ViewSize()
    {
        if (PipeLog.Headless) return 0;
        try { return Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture); } catch { return 0; }
    }

    /// <summary>
    /// 화면 배율이 바뀌었으면 절점 기호의 크기만 다시 맞춘다(문서를 잠근 채 부른다). 되돌리기 기록에는 남기지 않는다 — 확대할 때마다 «되돌리기» 한 칸이 생기면 안 된다.
    /// </summary>
    private static void ResizeNodes(Document doc, State s)
    {
        double view = ViewSize();
        if (view <= 0 || s.DrawnView <= 0 || s.NodeAt.Count == 0) return;
        double k = view / s.DrawnView;
        if (k < 1.12 && k > 0.89) return;
        var swSize = System.Diagnostics.Stopwatch.StartNew();
        try { ResizeNodesCore(doc, s, view); }
        finally { if (s.NodeAt.Count > 2000) PipeLog.Line($"[EPANET] 기호 크기 맞춤 — 절점 {s.NodeAt.Count:N0} · 채움 {s.Fills.Count:N0} · {swSize.ElapsedMilliseconds} ms"); }
    }

    private static void ResizeNodesCore(Document doc, State s, double view)
    {
        var mo = s.P.Map;
        double r = view * NodeRatio * NodeScale(mo);
        double lw = LinkWidth(mo, view), th = TextHeight(mo, view), ah = ArrowLen(mo, view);
        var db = doc.Database;
        bool undoOff = false;
        try { db.DisableUndoRecording(true); undoOff = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try
        {
            db.Pdsize = 2 * r;
            using var tr = db.TransactionManager.StartTransaction();
            foreach (var (tag, (at, res)) in s.NodeAt)
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                var obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
                if (obj is DBPoint dp) { dp.RecordGraphicsModified(true); continue; }      // 점은 도면의 점 크기(PDSIZE)를 따른다 — 다시 그리게만 한다
                if (obj is not Autodesk.AutoCAD.DatabaseServices.Polyline pl || pl.NumberOfVertices != 2) continue;
                double half = res ? 2.2 * r : r / 2, w = res ? 2.6 * r : r;
                pl.SetPointAt(0, new Point2d(at.X - half, at.Y)); pl.SetPointAt(1, new Point2d(at.X + half, at.Y));
                pl.SetStartWidthAt(0, w); pl.SetEndWidthAt(0, w); pl.SetStartWidthAt(1, w); pl.SetEndWidthAt(1, w);
            }
            foreach (var (id, kind, at, a, b) in s.Scaled)
            {
                if (id.IsNull || id.IsErased) continue;
                var obj = tr.GetObject(id, OpenMode.ForWrite, false, true);
                if (kind == 'T' && obj is DBText t) ShapeText(t, at, a, b, r, th);
                else if (kind == 'A' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline ap) ShapeArrow(ap, at, a, ah);
                else if (kind == 'L' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline lp) lp.ConstantWidth = lw;
                else if (kind == 'M' && obj is DBText mt) mt.Height = Math.Max(1e-6, view * 0.0013 * Math.Clamp(a, 4, 40));
                else if (kind == 'D' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline dp2 && dp2.NumberOfVertices == 2) ShapeDisc(dp2, at, r);
                else if (kind == 'R' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline rp && rp.NumberOfVertices == 2)
                {
                    rp.SetPointAt(0, new Point2d(at.X - 2.2 * r, at.Y)); rp.SetPointAt(1, new Point2d(at.X + 2.2 * r, at.Y));
                    rp.SetStartWidthAt(0, 2.6 * r); rp.SetEndWidthAt(0, 2.6 * r); rp.SetStartWidthAt(1, 2.6 * r); rp.SetEndWidthAt(1, 2.6 * r);
                }
                else if (kind == 'K' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline kp && kp.NumberOfVertices == 3) ShapeTank(kp, at, r);
                else if (kind == 'V' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline sp && sp.NumberOfVertices == 3) ShapeSymbol(sp, kind, at, a, r);
                else if (kind == 'B' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline bp && bp.NumberOfVertices == 2) ShapeDisc(bp, at, 1.9 * r);
                else if (kind == 'U' && obj is Autodesk.AutoCAD.DatabaseServices.Polyline np && np.NumberOfVertices == 2) ShapeNozzle(np, at, a, r);
            }
            Declutter(tr, s, r, th);
            tr.Commit();
            ResizeFills(s, r, db);
            s.NodeR = r; s.DrawnView = view;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 기호 크기 맞추기 — " + ex.Message); s.DrawnView = view; }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
    }

    // ───────────────────────────────────────────────────────── 해석
    /// <summary>EPANET 의 Run Status 창과 같은 문구로 결과를 돌려준다.</summary>
    internal static string Run(Document doc, State s)
    {
        Rebuild(doc, s);
        var net = s.Built!.Net;
        var report = new List<string>();
        foreach (string n in s.Built.Notes) report.Add(n);
        if (s.Lost.Count > 0) report.Add($"주인을 못 찾은 값 {s.Lost.Count}개: {string.Join(", ", s.Lost.Take(8))}{(s.Lost.Count > 8 ? " …" : "")}");
        var zero = EpaDiagnose.ZeroElev(s);
        if (zero.Count > 0) report.Add($"표고를 못 읽어 0 으로 푼 절점 {zero.Count}곳: {string.Join(", ", zero.Take(8))}{(zero.Count > 8 ? " …" : "")}");
        var bad = net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0)
        {
            report.AddRange(bad.Take(8).Select(i => (i.Where.Length > 0 ? i.Where + ": " : "") + i.Text));
            s.Status = "Run was unsuccessful. See Status Report for reasons.";
        }
        else
        {
            var swRun = System.Diagnostics.Stopwatch.StartNew();
            s.Res = HydroRunner.Run(net, HydroOps.RunnerPath(), Path.Combine(Path.GetTempPath(), "dhpipe-hydro"));
            PipeLog.Line($"[EPANET] 엔진 해석 {swRun.ElapsedMilliseconds} ms");
            if (!s.Res.Ok) { report.Add(s.Res.Error); s.Status = File.Exists(HydroOps.RunnerPath()) ? "Run was unsuccessful. See Status Report for reasons." : "Unable to run simulator."; }
            else if (s.Res.Warnings.Count > 0) { report.AddRange(s.Res.Warnings.Take(12)); s.Status = "Warning messages were generated. See Status Report for details."; }
            // ★[중간 점검 1209] 표고를 0 으로 대신한 절점 · 주인 잃은 값이 있어도 «Run was successful.»이었다 → EPANET 의 경고 문구로(까닭은 Status Report · 알림 창 — EpaDiagnose)
            else if (zero.Count > 0 || s.Lost.Count > 0) s.Status = "Warning messages were generated. See Status Report for details.";
            else s.Status = "Run was successful.";
        }
        // Status Report = 우리 알림 + 엔진이 쓴 보고서 글(EPANET 의 Report › Status 와 같은 글)
        s.Report = s.Status + (report.Count > 0 ? "\n\n" + string.Join("\n", report) : "") + (s.Res != null && s.Res.Report.Trim().Length > 0 ? "\n\n" + s.Res.Report.TrimEnd() : "");
        Draw(doc, s);
        PipeLog.Line("[EPANET] " + s.Status + (report.Count > 0 ? " — " + string.Join(" / ", report) : ""));
        return s.Status + (report.Count > 0 ? "\n\n" + string.Join("\n", report) : "");
    }

    internal static string Inp(Document doc, State s)
    {
        Rebuild(doc, s);
        Draw(doc, s);
        return s.Built!.Net.ToInp();
    }

    // ───────────────────────────────────────────────────────── 넣은 값 고치기(브라우저가 부른다 — 도면은 건드리지 않고, 저장 · 다시 그리기는 한가할 때)
    internal static void Touch(bool redraw)
    {
        var s = Current;
        if (s == null) return;
        s.SaveDirty = true;
        s.Res = null; s.Status = "";
        if (s.Built != null) s.Lost = s.P.Edits.Apply(s.Built.Net);
        if (redraw) s.DrawDirty = true;
    }

    // ───────────────────────────────────────────────────────── 화면(리본 탭 · 브라우저)
    private static void ShowUi(bool on)
    {
        if (PipeLog.Headless) return;
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon != null)
            {
                var tab = ribbon.FindTab(TabId);
                if (on && tab == null) { tab = BuildTab(); ribbon.Tabs.Add(tab); }
                if (!on && tab != null) ribbon.Tabs.Remove(tab);
                if (on && tab != null) { tab.IsActive = true; SyncJoinButton(); }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 리본 — " + ex.Message); }
        try
        {
            if (on)
            {
                if (_ps == null)
                {
                    _browser = new EpaBrowser();
                    _ps = new PaletteSet("Browser")
                    {
                        Style = PaletteSetStyles.ShowPropertiesMenu | PaletteSetStyles.ShowAutoHideButton,
                        DockEnabled = DockSides.Left | DockSides.Right,
                        MinimumSize = new System.Drawing.Size(120, 300),
                    };
                    _ps.AddVisual("Browser", _browser);
                    try { _ps.Size = new System.Drawing.Size(135, 780); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                DhDock.ShowRight(_ps, "Browser", 135);
            }
            else if (_ps != null) _ps.Visible = false;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 브라우저 — " + ex.Message); }
    }

    private sealed class Cmd(string command, Dictionary<string, string>? args = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Send(command, args);
    }

    /// <summary>명령으로 넘긴다(브라우저 · 리본은 도면을 직접 고치지 않는다).</summary>
    internal static void Send(string command, Dictionary<string, string>? args = null)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        PipeArgs.Set(command, args ?? new Dictionary<string, string>());
        doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
    }

    private static RibbonButton Btn(string text, string tip, string glyph, string command, Dictionary<string, string>? args = null)
        => new()
        {
            Text = text, ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph(glyph, 32), Image = PipeIcons.Glyph(glyph, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = text.Replace("\n", " "), Content = tip, IsHelpEnabled = false },
            CommandHandler = new Cmd(command, args), CommandParameter = command,
        };

    /// <summary>EPANET 도구줄 아이콘 — 원본과 같은 모양을 선 그림(벡터)으로 다시 그린 것(EpaIcons). 리본이 어두우면 밝은 선.</summary>
    private static System.Windows.Media.ImageSource? Icon(string name)
    {
        try
        {
            bool dark = true;
            try { dark = Convert.ToInt32(AcadApp.GetSystemVariable("COLORTHEME")) == 0; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return EpaIcons.Get(name, dark, 1.62);     // JACK 1203: 1.5 배에서 다시 20 % 더(1.8) → JACK 1204 «전체적으로 10 % 만 줄여»
        }
        catch { return null; }
    }

    /// <summary>캐드 명령을 그대로 보낸다(확대 · 이동 · 저장 · 인쇄 — EPANET 의 그 단추가 하던 일을 캐드가 대신한다).</summary>
    private sealed class Raw(string text) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => AcadApp.DocumentManager.MdiActiveDocument?.SendStringToExecute(text, true, false, true);
    }

    /// <summary>EPANET 도구줄의 단추 하나 — 글 없이 그림만(마우스를 올리면 EPANET 의 이름 + 한글 풀이).</summary>
    private static RibbonButton Tool(string icon, string name, string tip, ICommand run)
        => new()
        {
            // ★[JACK 1203 «아래 EPANET 단추들은 지금보다 50 %씩 더 키워»] 그림을 1.5 배(24 픽셀)로 · 단추 폭도 그만큼
            Text = name, ShowText = false, ShowImage = true, LargeImage = Icon(icon), Image = Icon(icon),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical, MinWidth = 40,
            ToolTip = new RibbonToolTip { Title = name, Content = tip, IsHelpEnabled = false },
            CommandHandler = run, CommandParameter = name,
        };

    private static Cmd Soon(string what) => new("DHEPASOON", new() { ["what"] = what });

    /// <summary>EPANET 의 메뉴 하나(File · Edit …) — 누르면 아래로 펼쳐지는 목록. 항목 이름이 null 이면 구분선.</summary>
    private static RibbonButton Menu(string title, params (string? Text, ICommand? Run)[] items)
    {
        // ★[JACK 1203 «위에 File 쪽 부분은 눌러도 팝업이 뜨는 게 하나도 없어»] 리본의 펼침 단추가 줄 묶음 안에서 안 펼쳐졌다 → 누르면 우리 메뉴를 마우스 자리에 띄운다
        var list = items.Select(q => (q.Text, q.Run == null ? (Action?)null : () => q.Run.Execute(q.Text))).ToList();
        return new RibbonButton
        {
            Text = title, ShowText = true, ShowImage = false, Size = RibbonItemSize.Standard, MinWidth = 58,      // ★[JACK 1203 «File 부분 단추가 너무 딱딱 붙어 — 여유 있게»]
            CommandHandler = new Pop(list), CommandParameter = title,
        };
    }

    private sealed class Act(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) { try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 메뉴 — " + ex); try { System.Windows.MessageBox.Show("못 엶 — " + ex.Message, "EPANET"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } } }
    }

    private sealed class Pop(List<(string? Text, Action? Run)> items) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => EpaMenu.Show(items);
    }

    private static RibbonLabel? _spacer;
    private static bool _sizeHooked;

    /// <summary>★[JACK 1202 «EPANET 모드일 때는 UI 아이콘을 왼쪽 정렬 말고 중간 정렬»] 탭 맨 앞의 빈 칸 너비를 리본 너비에 맞춰 단추들이 가운데 오게 한다.</summary>
    private static void Center()
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null || _spacer == null) return;
            // 단추 묶음의 너비(어림): 그림 단추 26개 · 구분선 · 글 단추 3개 · 칸 테두리
            const double content = 26 * 47 + 6 * 10 + 4 * 76 + 3 * 14;
            double w = Math.Max(0, (ribbon.ActualWidth - content) / 2 - 12);
            if (Math.Abs(_spacer.Width - w) > 4) { _spacer.Width = w; _spacer.MinWidth = w; }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    // ★[JACK 1204 «리본에 옵션 단추 — 클릭 시는 자동 분할(노드 합성) · 체크 해제는 캐드처럼 자유롭게»] 켜고 끄는 단추(도면마다 HydroProject.AutoJoin)
    private static RibbonToggleButton? _joinBtn;

    private static RibbonToggleButton JoinButton()
    {
        _joinBtn = new RibbonToggleButton
        {
            Text = "자동\n분할", ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph("branch", 32), Image = PipeIcons.Glyph("branch", 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical, IsChecked = Current?.P.AutoJoin ?? true,
            ToolTip = new RibbonToolTip
            {
                Title = "자동 분할(절점 합치기)", IsHelpEnabled = false,
                Content = "켬: 캐드로 그린 선 · 옮긴 끝점이 절점이나 관에 닿으면 그 절점에 붙고, 관 위면 그 관을 끊어 분기 · 절점을 만듦\n끔: 캐드처럼 자유롭게 — 붙이지 않음(정확히 겹친 끝점만 하나로)",
            },
            CommandHandler = new JoinCmd(),
        };
        return _joinBtn;
    }

    /// <summary>지금 도면의 «자동 분할»을 단추에 보인다(모드에 들어갈 때 · 도면을 바꿀 때).</summary>
    private static void SyncJoinButton()
    {
        try { if (_joinBtn != null && Current is { } s && _joinBtn.IsChecked != s.P.AutoJoin) _joinBtn.IsChecked = s.P.AutoJoin; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private sealed class JoinCmd : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            var s = Current;
            if (s == null) return;
            s.P.AutoJoin = !s.P.AutoJoin;
            s.SaveDirty = true;
            if (_joinBtn != null) _joinBtn.IsChecked = s.P.AutoJoin;
            try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n[EPANET] 자동 분할 " + (s.P.AutoJoin ? "켬 — 닿은 절점 · 관에 붙임" : "끔 — 캐드처럼 자유롭게") + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    private static RibbonTab BuildTab()
    {
        var tab = new RibbonTab { Title = "EPANET", Id = TabId };
        void Panel(string title, params RibbonItem[] items)
        {
            var src = new RibbonPanelSource { Title = title };
            foreach (var b in items) src.Items.Add(b);
            tab.Panels.Add(new RibbonPanel { Source = src });
        }
        RibbonItem Sep() => new RibbonSeparator { SeparatorStyle = RibbonSeparatorStyle.Line };
        _spacer = new RibbonLabel { Text = " ", Width = 0 };
        Panel(" ", _spacer);

        // ★[JACK 1202 «버튼을 두 줄로 해서 원래 EPANET 처럼 File · Edit 부분도 구현»] 윗줄 = EPANET 의 메뉴 · 아랫줄 = Standard 도구줄 | Map 도구줄
        var rows = new RibbonRowPanel();
        Cmd C(string cmd, Dictionary<string, string>? args = null) => new(cmd, args);
        // ★[JACK 1203 스샷 «아이콘이 위로 치우쳐 있는데 세로 중심»] 두 줄(메뉴 + 아이콘)이 칸의 위쪽에 붙어 아래가 비었다 → 맨 위에 얇은 빈 줄을 둬 가운데로 내린다
        //   ★[JACK 1204 스샷 «여전히 위로 치우쳐 — 중심으로»] 잰 것(스샷): 묶음의 가운데가 칸의 가운데보다 약 10 px 위 → 빈 줄을 12 → 24 로(10 % 줄인 몫 포함)
        rows.Items.Add(new RibbonLabel { Text = " ", Height = 24, MinHeight = 24 });
        rows.Items.Add(new RibbonRowBreak());
        rows.Items.Add(Menu("File",
            ("New", C("DHEPANEW")),
            ("Open...", C("DHEPAOPEN")),
            ("Save", C("DHEPASAVE")),
            ("Save As...", C("DHEPASAVE", new() { ["as"] = "1" })),
            (null, null),
            ("Import  Scenario...", new Act(EpaMore.ImportScenario)),
            ("Import  Network...", C("DHEPAOPEN", new() { ["inp"] = "1" })),
            ("Import  SHP · 도면  (자료 준비 창)", C("DHEPAPREP")),
            ("Export  Map...", new Act(EpaMore.ExportMap)),
            ("Export  Scenario...", new Act(EpaMore.ExportScenario)),
            ("Export  Network...", C("DHEPAINP")),
            (null, null),
            ("Page Setup...", new Raw("\u0003\u0003_.PAGESETUP ")),
            ("Print Preview", new Raw("\u0003\u0003_.PREVIEW ")),
            ("Print", new Raw("\u0003\u0003_.PLOT ")),
            (null, null),
            ("Preferences...", new Act(EpaMore.Preferences)),
            (null, null),
            ("Exit  (EPANET 모드 끄기)", C("DHEPANET"))));
        rows.Items.Add(Menu("Edit",
            ("Copy To...", new Raw("_.COPYCLIP ")),
            (null, null),
            ("Select Object", new Raw("\u0003\u0003")),
            ("Select Region", new Raw("\u0003\u0003")),
            ("Select All", new Raw("\u0003\u0003_.AI_SELALL ")),
            (null, null),
            ("Group Edit...", new Act(EpaDialogs.GroupEdit))));
        rows.Items.Add(Menu("View",
            ("Dimensions...", C("DHEPAGL")),      // ★[JACK 1203] Dimensions = 좌표계 창
            ("Backdrop", C("DHEPABACK")),         // ★[JACK 1203] Backdrop = 위성지도 넣기(범위를 끌어 정함)
            (null, null),
            ("Pan", new Raw("'_.PAN ")),
            ("Zoom In", new Raw("'_.ZOOM 2X ")),
            ("Zoom Out", new Raw("'_.ZOOM .5X ")),
            ("Full Extent", new Raw("'_.ZOOM _E ")),
            (null, null),
            ("Find...", new Act(EpaDialogs.Find)),
            ("Query...", new Act(EpaReports.Query)),
            (null, null),
            ("Legends  Node", new Act(() => EpaLegend.Toggle(true))),
            ("Legends  Link", new Act(() => EpaLegend.Toggle(false))),
            ("Legends  Modify Node...", new Act(() => EpaLegend.Edit(true))),
            ("Legends  Modify Link...", new Act(() => EpaLegend.Edit(false))),
            (null, null),
            ("Options...", new Act(EpaMapOptionsWindow.ShowIt))));
        rows.Items.Add(Menu("Project",
            ("Summary...", new Act(EpaDialogs.Summary)),
            ("Defaults...", new Act(EpaDialogs.Defaults)),
            ("Calibration Data...", new Act(EpaExtras.CalibrationData)),
            (null, null),
            ("Analysis Options...", C("DHEPAOPT")),
            ("Run Analysis", C("DHEPARUN"))));
        rows.Items.Add(Menu("Report",
            ("Status", C("DHEPAINFO", new() { ["what"] = "status" })),
            ("Energy", new Act(EpaReports.Energy)),
            ("Calibration", new Act(EpaExtras.CalibrationReport)),
            ("Reaction", new Act(EpaMore.Reaction)),
            ("Full...", new Act(EpaReports.Full)),
            (null, null),
            ("Graph...", new Act(EpaReports.Graph)),
            ("Table...", new Act(EpaReports.Table))));
        rows.Items.Add(Menu("Help",
            ("Help Topics", new Act(EpaExtras.Help)),
            ("Units", C("DHEPAINFO", new() { ["what"] = "units" })),
            ("Tutorial", new Act(EpaExtras.Help)),
            (null, null),
            ("About...", C("DHPIPEABOUT"))));
        rows.Items.Add(new RibbonRowBreak());
        foreach (var it in new RibbonItem[]
        {
            Tool("std_00", "New", "New — 이 도면의 관망을 비우고 관망해석 작성기를 엶(신설 노선은 그대로)", C("DHEPANEW")),
            Tool("std_01", "Open", "Open — EPANET 파일(.net · .inp)을 읽어 이 도면의 관망으로. SHP · 도면의 선은 File › Import SHP", C("DHEPAOPEN")),
            Tool("std_02", "Save", "Save — EPANET 프로젝트 파일(.net)로 저장(관망 자료는 도면 안에도 남음)", C("DHEPASAVE")),
            Tool("std_03", "Print", "인쇄 — 캐드의 플롯", new Raw("\u0003\u0003_.PLOT ")),
            Sep(),
            Tool("std_04", "Copy", "Copy To — 고른 객체를 클립보드로(캐드의 복사)", new Raw("_.COPYCLIP ")),
            Tool("std_05", "Delete", "Delete — 고른 객체를 지움", C("DHEPADEL")),
            Tool("std_06", "Find", "Find — 이름(ID)으로 절점 · 관을 찾아 그 자리로(곁의 객체로 이어 가기)", new Act(EpaDialogs.Find)),
            Sep(),
            Tool("std_07", "Run", "Run Analysis — 지금의 노선 · 종단 · 넣은 값으로 해석", C("DHEPARUN")),
            Sep(),
            Tool("std_08", "Query", "Query — 조건에 맞는 절점 · 관을 찾아 모형에서 고름", new Act(EpaReports.Query)),
            Tool("std_09", "Graph", "Graph — 시간 그래프 · 종단(Profile) · 분포 · 계통 유량", new Act(EpaReports.Graph)),
            Tool("std_10", "Table", "Table — 절점 · 관의 값 표(어느 시각 · 시간별)", new Act(EpaReports.Table)),
            Tool("std_11", "Options", "Options — 브라우저의 Options › Hydraulics", C("DHEPAOPT")),
            Sep(),
            Tool("map_00", "Select Object", "객체 고르기 — 캐드의 고르기(돌던 명령을 끝냄)", new Raw("\u0003\u0003")),
            Tool("map_02", "Select Region", "영역 고르기 — 캐드의 창 고르기(빈 곳에서 끌기)", new Raw("\u0003\u0003")),
            Tool("map_03", "Pan", "Pan — 화면 옮기기", new Raw("'_.PAN ")),
            Tool("map_04", "Zoom In", "Zoom In — 확대", new Raw("'_.ZOOM 2X ")),
            Tool("map_05", "Zoom Out", "Zoom Out — 축소", new Raw("'_.ZOOM .5X ")),
            Tool("map_06", "Full Extent", "Full Extent — 전체 보기", new Raw("'_.ZOOM _E ")),
            Sep(),
            Tool("map_07", "Add Junction", "절점을 찍음 — 관 위를 찍으면 그 관을 나눔", C("DHEPAADD", new() { ["kind"] = "J" })),
            Tool("map_08", "Add Reservoir", "배수지(수두 고정 점)를 찍음 — Total Head 는 브라우저에서", C("DHEPAADD", new() { ["kind"] = "R" })),
            Tool("map_09", "Add Tank", "탱크를 찍음 — 바닥 표고 · 수위 · 지름은 속성 창에서(정상 상태 해석에서는 처음 수위의 수두로 물을 댐)", C("DHEPAADD", new() { ["kind"] = "T" })),
            Tool("map_10", "Add Pipe", "관을 그림 — 시작 절점 · 꺾인 점들 · 끝 절점(Enter 로 끝)", C("DHEPAADD", new() { ["kind"] = "P" })),
            Tool("map_11", "Add Pump", "펌프를 넣음 — 관 위를 찍으면 그 자리에서 관이 나뉘고 펌프가 들어감(관 길이는 그대로)", C("DHEPAADD", new() { ["kind"] = "U" })),
            Tool("map_12", "Add Valve", "밸브를 넣음 — 관 위를 찍으면 그 자리에서 관이 나뉘고 밸브가 들어감(관 길이는 그대로)", C("DHEPAADD", new() { ["kind"] = "V" })),
            Tool("map_13", "Add Label", "글(Label)을 넣음 — 자리를 찍고 글을 침. 계기(Meter)를 걸면 그 절점 · 관의 값이 붙음", C("DHEPAADD", new() { ["kind"] = "L" })),
        }) rows.Items.Add(it);
        Panel("EPANET", rows);
        // 우리가 더한 것 — EPANET 부분과 섞지 않고 따로
        Panel("추가 기능",      // ★[JACK 1203 «DH 관로라고 되어 있는 걸 추가 기능이라고 바꾸고»]
            Btn("관로 임계점\n끊기", "관의 길을 따라 지반고를 읽어 양 끝 절점보다 높은 점 · 낮은 점에서 관을 나누고 절점을 넣음 — 고개 · 골의 압력을 놓치지 않게. 길이 500 m 를 넘는 관만 봄. 관을 골라 두면 그 관만, 아니면 전부", "crit", "DHEPACRIT"),
            Btn("다시 읽기", "지금의 노선 · 종단 · 저장된 관망으로 관망도를 다시 만듦", "refresh", "DHEPAREFRESH"),
            Btn("평면도로\n관로 보내기", "고른 것 가운데 관로만 평면도(보통의 캐드 객체 · 3D 선)로 보냄 — 모드를 끄면 보임. 관의 객체 자료(OD) «EPANET»에 넣은 값 · 해석 결과 · 양 끝 절점의 표고 · 수두 · 압력(동수경사선용)", "toplan", "DHEPATOCAD"),
            Btn("좌표계", "좌표계 — ① 도면 좌표계(기준) ② 불러온 자료의 좌표계. 절점 GL 이 엉뚱하거나 위성지도와 안 맞을 때 여기서", "coord", "DHEPAGL"),
            Btn("INP 생성", "지금 관망을 EPANET 입력 파일(.inp)로 내보냄 — EPANET 에서 그대로 열림", "inp", "DHEPAINP"),
            JoinButton(),
            Btn("EPANET\n모드 끄기", "탭 · 브라우저 · 모형의 관망 객체를 모두 없앰(자료는 도면에 남음)", "off", "DHEPANET"));
        if (!_sizeHooked)
        {
            _sizeHooked = true;
            try { ComponentManager.Ribbon.SizeChanged += (_, _) => Center(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        Center();
        return tab;
    }

    // ───────────────────────────────────────────────────────── 따라가기(선택 · 도면 바꿈 · 미룬 저장 / 그리기)
    private static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        var dm = AcadApp.DocumentManager;
        dm.DocumentActivated += (_, _) => { _selDirty = true; };
        dm.DocumentToBeDestroyed += (_, e) =>
        {
            // ★[중간 점검 1209] 닫히는 도면의 채움은 지우지도 버리지도 않는다(지금 앞 도면의 관리자로 지우면 엉뚱한 관리자) — 붙들어 둔다(EpaDockLink 와 같음)
            if (_on.TryGetValue(e.Document, out var gone)) { _orphanFills.AddRange(gone.Fills.Select(f => f.Ent)); gone.Fills.Clear(); gone.FillK.Clear(); }
            foreach (var x in _staleFills.Where(x => ReferenceEquals(x.D, e.Document))) _orphanFills.AddRange(x.E);
            _staleFills.RemoveAll(x => ReferenceEquals(x.D, e.Document));
            _on.Remove(e.Document); _checked.Remove(e.Document);
            // ★[중간 점검 1209 독립 검토 L-7] 그린 선 지켜보기(_drawWatched) · 고르기 지켜보기(_watched)가 닫힌 Document 를 붙잡아 도면을 여닫을수록 메모리가 늘었다 →
            //   도면 자료가 아직 살아 있는 지금 처리기를 풀고 목록에서 뺀다(EpaDockLink 의 UnwatchDb 와 같은 때)
            Watch(e.Document, false);
            _watched.Remove(e.Document);
            EpaOd.Forget();      // ★[중간 점검 1209 독립 검토 L-10] 객체 자료(OD) 찾기 색인이 닫힌 도면의 관망을 붙잡지 않게
        };
        dm.DocumentCreated += (_, e) => Watch(e.Document);
        foreach (Document d in dm) Watch(d);
        AcadApp.Idle += OnIdle;
    }

    private static readonly HashSet<Document> _watched = new();
    private static void Watch(Document d)
    {
        if (!_watched.Add(d)) return;
        try { d.ImpliedSelectionChanged += (_, _) => _selDirty = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>애드인이 올라올 때 부른다 — 모드를 켠 채 저장한 도면을 열면 이어 간다.</summary>
    internal static void Init() { Hook(); EpaInput.Hook(); }

    private static Document? _shownFor;
    private static string _lastPicked = "";

    private static void OnIdle(object? sender, EventArgs e)
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (_staleFills.Count > 0) try { EraseStaleFills(doc); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // ★[중간 점검 1209] 이 도면에 남은 옛 채움 — 이 도면의 관리자로
            // ★[중간 점검 1209 독립 검토 L-7] 닫힌 도면의 채움(_orphanFills)을 붙들기만 해(Dispose 안 함) 도면을 여닫을수록 메모리가 늘었다 → 닫힌 뒤 처음 한가할 때(UI 스레드) 버린다.
            //   우리 코드는 닫힐 때 화면 그림 관리자에서 빼지 않았다(DocumentToBeDestroyed — 붙들기만). 그 관리자는 도면마다라(그래서 _staleFills 는 그 도면이 앞에 올 때 지움)
            //   도면과 함께 사라졌지만, 혹시 남아 있어도 버린 객체를 가리키지 않게 지금 관리자에서 한 번 빼 보고(없으면 그냥 넘어감) 버린다(EraseFills — 둘 다 예외를 삼킴).
            //   GC 의 다른 스레드가 아니라 여기서 버리므로 «놓아 두면 다른 스레드에서 지운다»는 걱정도 없음
            if (_orphanFills.Count > 0) { var orphans = _orphanFills.ToList(); _orphanFills.Clear(); EraseFills(orphans); }
            bool quiet;
            try { quiet = doc.Editor.IsQuiescent; } catch { return; }
            if (!quiet) return;
            // 모드를 켠 채 저장한 도면을 열었다 → 이어 간다
            if (_checked.Add(doc))
            {
                string flag = "";
                try { flag = PipeStore.GetText(doc.Database, FlagKey); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                if (flag == "1") { Send("DHEPANET", new() { ["on"] = "1" }); return; }
            }
            var s = Of(doc);
            // 도면을 바꾸면 그 도면의 모드 상태로 탭 · 브라우저를 맞춘다(작업공간을 바꿔 탭이 사라졌을 때도)
            // 리본이 닫혀 있으면(RIBBONCLOSE) 탭을 맞출 수 없다 — 그때는 도면이 바뀔 때만 본다(안 그러면 한가할 때마다 헛돈다)
            var ribbon = ComponentManager.Ribbon;
            bool tabThere = ribbon?.FindTab(TabId) != null;
            if (!ReferenceEquals(_shownFor, doc) || (ribbon != null && (s != null) != tabThere))
            {
                _shownFor = doc;
                foreach (var other in _on.Values) if (!ReferenceEquals(other, s)) ClearFills(other);      // 다른 도면의 채움은 그 도면이 앞에 올 때 지운다(ClearFills)
                if (s != null && s.Fills.Count == 0 && s.NodeAt.Count > 0) s.DrawDirty = true;
                ShowUi(s != null);
                if (s != null) _browser?.Reload();
                EpaLegend.Refresh();      // 다른 도면으로 가면 범례 창도 그 도면 것으로(모드가 꺼진 도면이면 숨김)
            }
            if (s == null) return;
            // 확대 · 축소 뒤: 절점 기호를 지금 화면에 맞는 크기로
            double vnow = ViewSize();
            if (!s.DrawDirty && vnow > 0 && s.DrawnView > 0 && (vnow / s.DrawnView >= 1.12 || vnow / s.DrawnView <= 0.89))
                using (doc.LockDocument()) ResizeNodes(doc, s);
            if (HydroStudio.IsOpen) return;      // ★[JACK 1208] 작성기가 열린 동안 모드의 저장 · 다시 그리기는 미룬다(닫을 때 작성기 자료로 다시 읽음)
            if (s.DrawDirty || s.SaveDirty)
            {
                using (doc.LockDocument())
                {
                    if (s.SaveDirty) { s.SaveDirty = false; HydroOps.Save(doc.Database, s.P); }
                    if (s.DrawDirty) Draw(doc, s);
                }
            }
            // 팝업에서 고친 객체: OD 도 같은 값으로
            if (!s.DrawDirty && s.OdTouch.Count > 0)
                using (doc.LockDocument())
                using (var trO = doc.Database.TransactionManager.StartTransaction())
                {
                    var touched = s.OdTouch.ToList(); s.OdTouch.Clear();
                    EpaOd.Write(doc.Database, trO, s, touched);
                    trO.Commit();
                }
            if (_selDirty)
            {
                _selDirty = false;
                var r = doc.Editor.SelectImplied();
                string picked = "";
                if (r.Status == PromptStatus.OK && r.Value != null && r.Value.Count >= 1)
                {
                    using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
                    foreach (ObjectId id in r.Value.GetObjectIds())
                    {
                        if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                        using var xd = ent.GetXDataForApplication(IdApp);
                        if (xd == null) continue;
                        string tag = "";
                        foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t) tag = t;
                        if (tag.Length > 2) { picked = tag; EpaProps.Selected = tag; _browser?.SelectTag(tag); break; }
                    }
                    tr.Commit();
                }
                // 앞에 골랐던 객체의 OD 를 고쳤을 수 있다 → 받아들인다(지금 고른 것이 풀리지 않게 전체 다시 그리기는 아무것도 안 골랐을 때만)
                if (_lastPicked.Length > 0 && _lastPicked != picked)
                {
                    string prev = _lastPicked;
                    using (doc.LockDocument())
                        if (EpaOd.Pull(doc.Database, s, new[] { prev }) > 0)
                        {
                            if (picked.Length > 0) { s.DrawDirty = false; s.OdTouch.Add(prev); }
                            _browser?.Reload(); EpaProps.Refresh();
                        }
                }
                _lastPicked = picked;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 한가할 때 일 — " + ex.Message); }
    }

    /// <summary>브라우저의 목록에서 고른 객체로 화면을 옮기고 모형에서 골라 보인다.</summary>
    internal static void GoTo(string tag)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = Of(doc);
        if (doc == null || s == null) return;
        try
        {
            using (doc.LockDocument())
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) return;
                P2? at = null;
                if (tag.StartsWith("N:", StringComparison.Ordinal))
                {
                    var n = s.Built?.Net.Node(tag[2..]);
                    if (n != null) at = new P2(n.X, n.Y); else if (s.LooseIds.TryGetValue(tag[2..], out var q)) at = q;
                }
                else if (s.Built != null)
                {
                    int k = s.Built.Net.Pipes.FindIndex(p => p.Id == tag[2..]);
                    if (k >= 0) { var rp = s.Raw.Pipes[s.Built.PipeOf[k]]; var a = rp.Pts[(rp.Pts.Count - 1) / 2]; var b = rp.Pts[(rp.Pts.Count - 1) / 2 + 1]; at = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2); }
                }
                if (at is P2 c)
                {
                    HydroOps.ZoomTo(doc, c.X, c.Y, 80);
                    // ★[JACK 1203 스샷 «위치 보기 누르니 거대하게 떠 — 닫기 누르면 작아짐»] 화면을 옮긴 뒤 기호 크기를 바로 맞춘다(알림 창이 떠 있으면 한가할 때가 안 온다)
                    ResizeNodes(doc, s);
                    try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                try { doc.Editor.SetImpliedSelection(new[] { id }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체로 가기 — " + ex.Message); }
    }

    /// <summary>시간 모의의 보고 시각을 옮긴다 — 그 시각의 값으로 색 · 값 글 · 속성 창을 다시.</summary>
    internal static void SetPeriod(int period)
    {
        var s = Current;
        if (s?.Res?.Out == null || !s.Res.Ok || period == s.Res.Period) return;
        s.Res.Show(period);
        s.DrawDirty = true;
        if (!PipeLog.Headless) { _browser?.FillTime(); EpaProps.Refresh(); EpaMore.RefreshTime(); }
    }

    /// <summary>모형에서 그 객체 하나만 고른다(화면은 안 옮김) — 겹친 객체 사이에서 캐드의 «선택» 목록이 뜨지 않게 우리가 골라 준다.</summary>
    internal static void Pick(string tag)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = Of(doc);
        if (doc == null || s == null || !s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) return;
        try
        {
            using (doc.LockDocument()) doc.Editor.SetImpliedSelection(new[] { id });
            _selDirty = true;
            try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 고르기 — " + ex.Message); }
    }

    internal static void ReloadBrowser() { if (!PipeLog.Headless) { _browser?.Reload(); EpaProps.Refresh(); EpaLegend.Refresh(); EpaMore.RefreshTime(); } }
    internal static void ShowOptions() { _browser?.SelectTag("O:Hydraulics"); EpaProps.Show("O:Hydraulics"); }
    internal static void SelectInBrowser(string tag) { EpaProps.Selected = tag; if (!PipeLog.Headless) _browser?.SelectTag(tag); }

    /// <summary>지금 모형에서 골라 둔 관망 객체의 이름표들(Group Edit 의 «고른 것만»).</summary>
    internal static List<string> SelectedTags()
    {
        var res = new List<string>();
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = Of(doc);
        if (doc == null || s == null) return res;
        try
        {
            var r = doc.Editor.SelectImplied();
            if (r.Status != PromptStatus.OK || r.Value == null) return res;
            foreach (ObjectId id in r.Value.GetObjectIds()) if (s.TagOf.TryGetValue(id, out string? tag) && !res.Contains(tag)) res.Add(tag);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return res;
    }

    /// <summary>모형에서 여러 객체를 한꺼번에 고른다(Query 의 결과).</summary>
    internal static void PickMany(IEnumerable<string> tags)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = Of(doc);
        if (doc == null || s == null) return;
        try
        {
            var ids = tags.Select(t => s.Ent.TryGetValue(t, out var id) ? id : ObjectId.Null).Where(id => !id.IsNull && !id.IsErased).ToArray();
            using (doc.LockDocument()) doc.Editor.SetImpliedSelection(ids);
            try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 여러 객체 고르기 — " + ex.Message); }
    }
}
