using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>★[JACK 1203 «옵션에서 노드 크기 줄이고 키우고 노드 값 띄우는 것»] EPANET 의 Map Options — 처음 값은 EPANET 과 같다.</summary>
internal sealed class EpaMapOptions
{
    public int NodeSize { get; set; } = 3;          // 1 ~ 9
    public int LinkSize { get; set; } = 1;          // 1 ~ 9
    public bool NodeIds { get; set; }
    public bool NodeValues { get; set; }
    public bool LinkIds { get; set; }
    public bool LinkValues { get; set; }
    public int FontSize { get; set; } = 7;          // 4 ~ 20
    public string Arrows { get; set; } = "None";    // None · Filled
    public int ArrowSize { get; set; } = 5;         // 1 ~ 9
    /// <summary>모형 위의 범례 창(EPANET 의 Node Legend · Link Legend) — 처음 값 켬.</summary>
    public bool NodeLegend { get; set; } = true;
    public bool LinkLegend { get; set; } = true;
    public bool TimeLegend { get; set; } = true;
    /// <summary>Map Options › Labels · Symbols — 글 표식 / 탱크(배수지) · 펌프 · 밸브 기호를 보일지(처음 값 켬).</summary>
    public bool ShowLabels { get; set; } = true;
    public bool SymTanks { get; set; } = true;
    public bool SymPumps { get; set; } = true;
    public bool SymValves { get; set; } = true;
    /// <summary>★[JACK 1204 «Map Options › Background 를 복원 · 디폴트는 흰색»] 바탕색 — 0 흰색 · 1 옅은 노랑 · 2 옅은 회색 · 3 검정(EPANET 과 같은 넷).</summary>
    public int Background { get; set; }
    /// <summary>★[JACK 1204 스샷(원조 EPANET 의 Map Options › Nodes) «스샷에 있는 기능을 똑같이»] Proportional to Value · Display Border · Display Junctions.</summary>
    public bool NodeProportional { get; set; }
    public bool NodeBorder { get; set; } = true;
    public bool ShowJunctions { get; set; } = true;
}

/// <summary>도면에 저장하는 관망해석 자료 한 벌(불러온 관 · 계량기 · 도로 · 공급 점 + 설정).</summary>
internal sealed class HydroProject
{
    /// <summary>
    /// ★[JACK 1204 «offset 을 5 m 하면 노드가 근처 아무 데나 붙어 버려 — 리본에 옵션 단추: 켜면 자동 분할(노드 합성) · 끄면 캐드처럼 자유롭게 ·
    ///   켜져 있으면 허공에 그린 선도 끝점을 옮겨 관로에 놓으면 그 자리에서 끊기며 분기 · 절점이 생겨야»] EPANET 모드에서 캐드로 그린 선 · 옮긴 끝점을 이웃에 붙일지.
    ///   켬 = 끝점이 절점 · 관에 «닿으면»(오차범위 + 화면 2 px) 그 절점에 붙이거나 그 관을 나눠 붙임 · 끔 = 붙이지 않음(정확히 겹친 끝점만 관망을 만들 때 하나로).
    /// </summary>
    public bool AutoJoin { get; set; } = true;
    /// <summary>
    /// EPANET 모드에서 «지운» 관의 원본 평면선(«DWG:핸들») — 다음 연동 때 그 평면선을 지운다(DesignLink). 지우기 명령(Delete · 캐드 지우기)만 적는다
    /// — 작성기에서 불러온 묶음을 빼는 것 같은 다른 사라짐으로는 설계 평면선을 지우지 않는다.
    /// </summary>
    public List<string> DesignErase { get; set; } = new();
    public List<RawPipe> Pipes { get; set; } = new();
    public List<RawMeter> Meters { get; set; } = new();
    public List<RoadLine> Roads { get; set; } = new();
    public List<RawSource> Sources { get; set; } = new();
    public RepairOptions Options { get; set; } = new();
    public HydroCriteria Criteria { get; set; } = new();
    /// <summary>불러온 묶음(«불러온 목록») · EPANET 옵션.</summary>
    public List<HydroLayer> Layers { get; set; } = new();
    /// <summary>EPANET 의 Map Options(절점 크기 · 관 굵기 · 이름 / 값 표시 · 흐름 화살표).</summary>
    public EpaMapOptions Map { get; set; } = new();
    /// <summary>곡선(펌프 곡선 …) — EPANET 의 Curves.</summary>
    public List<HydroCurve> Curves { get; set; } = new();
    /// <summary>시간 패턴 · 제어 · 규칙 — EPANET 의 Patterns · Controls(Simple · Rule-Based).</summary>
    public List<HydroPattern> Patterns { get; set; } = new();
    public string Controls { get; set; } = "";
    public string Rules { get; set; } = "";
    /// <summary>EPANET 프로젝트 파일(.net)의 자리 — File › Save 가 다시 쓰는 곳.</summary>
    public string NetPath { get; set; } = "";
    /// <summary>이름(ID) — 안쪽 이름(N번호 · P번호) 위에 얹는 EPANET 식 이름.</summary>
    public HydroNames Names { get; set; } = new();
    /// <summary>EPANET 의 Defaults(새 객체의 처음 값) · Project Summary 의 제목 · 메모.</summary>
    public EpaDefaults Defaults { get; set; } = new();
    /// <summary>지도 위의 글(Labels) · Preferences.</summary>
    public List<EpaLabel> Labels { get; set; } = new();
    public EpaPrefs Prefs { get; set; } = new();
    /// <summary>측정값 파일(값 종류 → 파일 자리) — EPANET 의 Calibration Data.</summary>
    public Dictionary<string, string> Calib { get; set; } = new();
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    /// <summary>보이는 이름(ID)의 관 → 저장된 관(나뉜 토막이면 그 뿌리). 신설 노선의 관이면 null.</summary>
    public RawPipe? RawOf(string id)
    {
        string inner = Names.InnerOf(id, false);
        if (!inner.StartsWith("P", StringComparison.Ordinal)) return null;
        string uid = inner[1..];
        return Pipes.FirstOrDefault(q => q.Uid == uid) ?? (uid.LastIndexOf('_') is int cut and > 0 ? Pipes.FirstOrDefault(q => q.Uid == uid[..cut]) : null);
    }
    /// <summary>
    /// ★[JACK 1203 «새로 생긴 노드의 지반고가 이상해 — 주변은 230대인데 370대»] 도면 좌표의 원점(EPSG). 0 = 도면 좌표계에서 저절로(새 원점으로 봄).
    /// 도면 좌표계 이름으로는 새 원점(5186 · 북쪽 가산 600,000)과 옛 원점(5181 · 500,000)을 가릴 수 없다 — 틀리면 100 km 떨어진 곳의 높이를 읽는다.
    /// </summary>
    public int Epsg { get; set; }
    /// <summary>좌표계 창을 한 번 보여 주었다(좌표계 없는 도면에서 처음 켤 때 한 번만 저절로 띄운다).</summary>
    public bool CsAsked { get; set; }
    public HydroOptions Hydro { get; set; } = new();
    /// <summary>신설 노선(이 도면의 DH 관로 노선)도 관망에 넣는다.</summary>
    public bool IncludeRoutes { get; set; } = true;
    /// <summary>★[JACK 1203 «급수관을 포함해서 관망해석 할지 제외할지 — 기본값은 제외»] 급수관 묶음(HydroLayer.Service)의 관도 해석에 넣는다.</summary>
    public bool IncludeService { get; set; }
    /// <summary>지금 해석에서 빼 두는 급수관인가.</summary>
    public bool Held(RawPipe p) => !IncludeService && p.Layer.Length > 0 && Layers.Any(l => l.Service && l.Name == p.Layer);
    /// <summary>기존 관의 관 중심 깊이(m) — 절점 표고 = 지반 − 이 값.</summary>
    public double Depth { get; set; } = 1.5;
    /// <summary>★[JACK 1203 «관 중심 깊이 → 토피고 반영 · 체크박스 · 디폴트는 비활성화»] 토피고를 절점 표고에 반영하나. 끄면 절점 표고 = 지반고.</summary>
    public bool UseCover { get; set; }
    /// <summary>★[JACK 1204 «수요량 · 모든 관망해석 단위는 CMD(m³/d)»] 단위 기본값을 CMD 로 옮겼는가(0 = 아직 — 읽을 때 한 번 옮긴다).</summary>
    public int UnitsVer { get; set; }
    /// <summary>
    /// ★[JACK 1204 «안별 검토 — + 누를 때마다 1안 · 2안 … 첨두부하율을 바꿀 수 있게 · 체크 안 하면 스테디 · 체크하면 입력한 첨두부하율을 각 시간대에(시간 패턴)»]
    /// 안별 검토를 쓰나 · 안마다의 첨두부하율(1안 = 0시 · 2안 = 1시 …).
    /// </summary>
    public bool CaseOn { get; set; }
    public List<double> Cases { get; set; } = new();
    internal const string CasePattern = "CASE";
    /// <summary>절점 표고에 실제로 빼는 깊이(반영을 껐으면 0).</summary>
    [JsonIgnore] public double EffDepth => UseCover ? Depth : 0;
    /// <summary>
    /// ★[JACK 1202 «관망해석 모드 — 켜면 해석 결과가 모형탭에 뜨고, 끄면 관련 객체는 삭제»] 관망해석 모드(모형에도 표시).
    /// </summary>
    public bool ShowInModel { get; set; }
    /// <summary>표고를 읽을 지표면(핸들). 비면 노선의 지표면 · 그것도 없으면 표고 0.</summary>
    public string SurfaceHandle { get; set; } = "";

    /// <summary>다음에 줄 관 고유 번호 · 절점 이름 책(자리 → 이름) — 관 · 절점의 이름이 흔들리지 않게(EPANET 모드 계획 4-3).</summary>
    public int NextUid { get; set; } = 1;
    public NodeBook Book { get; set; } = new();

    // ── EPANET 모드
    /// <summary>EPANET 모드에서 넣은 값(이름으로 기억 — 관망을 다시 만들 때마다 덮어쓴다).</summary>
    public HydroEdits Edits { get; set; } = new();
    /// <summary>관에 안 붙은 절점(먼저 찍어 둔 절점)의 자리.</summary>
    public List<P2> Loose { get; set; } = new();
    /// <summary>지도 보기(Browser › Map): 절점 · 관을 무엇으로 색칠하나.</summary>
    public string NodeView { get; set; } = "No View";
    public string LinkView { get; set; } = "No View";
    /// <summary>범례 구간(경계 4개) — «N:Pressure» · «L:Flow» 같은 이름으로. 없으면 처음 값.</summary>
    public Dictionary<string, double[]> Legends { get; set; } = new();

    /// <summary>
    /// 범례의 처음 구간 — EPANET 의 처음 값(DefIntervals). 관경 · 조도 · 길이만 미터계에 맞게 바꿨다(EPANET 의 6 / 12 / 24 / 36 은 인치).
    /// </summary>
    public static double[] DefaultLegend(bool node, string view) => (node, view) switch
    {
        (false, "Length") => new[] { 100.0, 500, 1000, 5000 },
        (false, "Diameter") => new[] { 150.0, 300, 600, 900 },
        (false, "Roughness") => new[] { 50.0, 75, 100, 125 },
        (false, "Velocity") => new[] { 0.01, 0.1, 1.0, 2.0 },
        (false, "Unit Headloss") => new[] { 0.025, 0.05, 0.075, 0.1 },
        _ => new[] { 25.0, 50, 75, 100 },
    };

    public double[] LegendOf(bool node, string view)
        => Legends.TryGetValue((node ? "N:" : "L:") + view, out var b) && b.Length == 4 ? b : DefaultLegend(node, view);

    /// <summary>저장된 자료(기존 관 · 계량기 · 도로 · 공급 점)만 — 신설 노선은 넣지 않는다. 자동 보정은 이것에만 한다.</summary>
    public RawNet ToRaw()
    {
        var n = new RawNet { NextUid = NextUid };
        n.Pipes.AddRange(Pipes.Where(p => !Held(p))); n.Meters.AddRange(Meters); n.Roads.AddRange(Roads); n.Sources.AddRange(Sources);
        n.EnsureUids();
        NextUid = n.NextUid;
        return n;
    }

    /// <summary>고친 관을 되받는다 — 해석에서 빼 둔 급수관은 그대로 지닌다.</summary>
    public void TakePipes(RawNet n) { Pipes = n.Pipes.Where(p => p.Source != RouteSource).Concat(Pipes.Where(Held)).ToList(); NextUid = Math.Max(NextUid, n.NextUid); }

    /// <summary>신설 노선에서 온 관의 표시(저장하지 않고 해석할 때마다 다시 만든다).</summary>
    internal const string RouteSource = "ROUTE";
}

/// <summary>
/// ★[JACK 1202 «관망해석을 Civil 3D 안에서»] 관망해석의 도면 쪽 일 — 저장 · 불러오기 · 도로 받기 · 관망 만들기 · 해석 · 도면에 그리기.
/// </summary>
internal static class HydroOps
{
    private const string Key = "HYDRO";
    /// <summary>
    /// ★[JACK 1204 «홈의 EPANET 과 관로설계의 관망해석은 엄밀히 말하면 다른 프로젝트» · «홈 EPANET = 켜면 늘 빈 관망» · «홈 EPANET 은 부지 · 관로 애드인 레이어에 영향을 주면 안 돼»]
    /// 홈 EPANET 은 새 도면(새 페이지)에서 연다 — 그 도면에 이 표시를 적는다. 설계 도면의 자료 · 레이어는 건드리지 않고, 설계 평면선과 연동하지 않는다(DesignLink).
    /// </summary>
    private const string HomeMark = "EPA_HOME";
    internal static bool IsHome(Database db) { try { return PipeStore.GetText(db, HomeMark) == "1"; } catch { return false; } }
    internal static void MarkHome(Database db) => PipeStore.SetText(db, HomeMark, "1");
    private static readonly JsonSerializerOptions Opt = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <param name="saveSynced">도면 객체를 다시 읽어 바뀐 것이 있으면 바로 저장한다. 부르는 쪽이 곧이어 저장하면 false(큰 관망에서 저장을 두 번 하지 않게 — EpaDockLink.Prepare).</param>
    internal static HydroProject Load(Database db, bool saveSynced = true)
    {
        try
        {
            string json = PipeStore.GetText(db, Key);
            if (json.Length > 0)
            {
                var p = JsonSerializer.Deserialize<HydroProject>(json, Opt) ?? new HydroProject();
                try { int n = SyncFromDrawing(db, p); if (n > 0 && saveSynced) Save(db, p); } catch (System.Exception ex) { PipeLog.Line("[관망] 도면 객체 다시 읽기 — " + ex.Message); }
                ToCmd(p);
                if (IsHome(db)) p.IncludeRoutes = false;      // 홈 EPANET 도면 — 설계의 신설 노선을 안 받는다
                EpaUndo.Loaded(db, p);      // 되돌리기의 출발점
                return p;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 저장된 자료 못 읽음 — " + ex.Message); }
        var fresh = ToCmd(new HydroProject());
        if (IsHome(db)) fresh.IncludeRoutes = false;
        return fresh;
    }

    /// <summary>유량 단위를 CMD(m³/d)로 — 도면마다 한 번(그 뒤에 사용자가 Project Defaults 에서 바꾼 것은 지킨다).</summary>
    private static HydroProject ToCmd(HydroProject p)
    {
        if (p.UnitsVer < 1) { p.Hydro.FlowUnits = "CMD"; p.UnitsVer = 1; }
        return p;
    }

    internal const string SigKey = "SRC:sig";

    /// <summary>호를 꺾은선으로 나눌 때 참 호에서 벌어져도 되는 거리(m) — 관망의 오차범위(처음 값 1 cm)보다 넉넉히 작게.</summary>
    internal const double ArcSag = 0.002;

    /// <summary>
    /// 도면 객체의 꼭짓점(평면 · 세계 좌표) — 선 · 폴리선. 닫힌 폴리선은 첫 점을 끝에 한 번 더.
    /// ★[JACK 1205 «OSNAP 쪽도 확인»] 전에는 폴리선의 꼭짓점만 읽어 호가 현(곧은 선)이 됐다 — 호 위에 근처점 스냅으로 놓은 끝이
    ///   관에서 벌어져 분기가 안 되고 길이도 짧았다 → 호는 잘게 나눈다(ArcSag) · 거울 복사한 폴리선(법선 −Z)도 제자리로(CivilUtil.PolyPoints).
    /// </summary>
    internal static List<P2> EntityPts(Transaction tr, Entity ent)
    {
        var pts = CivilUtil.PolyPoints(tr, ent, out bool closed, ArcSag);
        if (closed && pts.Count > 2) pts.Add(pts[0]);
        return pts;
    }

    /// <summary>
    /// 0.66 까지의 읽는 법(꼭짓점만 · 폴리선 좌표계 그대로 · 스플라인 조종점 포함) — 그때 적어 둔 지문(SigKey)과 견주는 데만 쓴다.
    /// ★[검토 1205 높음] 읽는 법이 바뀌어 호 · 거울 복사 · 스플라인 선은 지문이 달라진다 → 안 바뀐 선을 «바뀜»으로 보아 보정 토막을 합치고 값을 잃지 않게.
    /// </summary>
    internal static List<P2> LegacyPts(Transaction tr, Entity ent)
    {
        var pts = new List<P2>();
        switch (ent)
        {
            case Autodesk.AutoCAD.DatabaseServices.Polyline pl:
                for (int i = 0; i < pl.NumberOfVertices; i++) { var q = pl.GetPoint2dAt(i); pts.Add(new P2(q.X, q.Y)); }
                if (pl.Closed && pts.Count > 2) pts.Add(pts[0]);
                break;
            case Line ln: pts.Add(new P2(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new P2(ln.EndPoint.X, ln.EndPoint.Y)); break;
            case Polyline3d p3: foreach (ObjectId vid in p3) if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v) pts.Add(new P2(v.Position.X, v.Position.Y)); break;
            case Polyline2d p2: foreach (ObjectId vid in p2) if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v) pts.Add(new P2(v.Position.X, v.Position.Y)); break;
        }
        return pts;
    }

    /// <summary>점 목록의 지문(mm 까지) — 관망 쪽 점끼리 견줄 때 · 0.66 까지 도면 객체에 적던 지문(판 표시 없음).</summary>
    internal static string SigOf(List<P2> pts)
    {
        ulong h = 1469598103934665603UL;
        void Mix(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } }
        foreach (var q in pts) { Mix((long)Math.Round(q.X * 1000)); Mix((long)Math.Round(q.Y * 1000)); }
        return pts.Count.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString("x", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 0.67 부터 도면 객체에 적는 지문의 판 표시 — 이것이 없는 지문만 옛 읽는 법과 견준다(이어받기는 관마다 한 번 · 검토 1205 신3).
    /// 옛 지문은 «점 수:해시»라 숫자로 시작한다 → 판 표시는 글자로 시작해야 겹치지 않는다(«2:» 였을 때 점 2개 선의 옛 지문과 겹쳤다).
    /// </summary>
    internal const string SigV = "v2:";

    /// <summary>
    /// 도면 객체의 모양 지문(판 표시 «v2:»). LW 폴리선 = 세계 좌표 꼭짓점 + 볼록 + 닫힘 + 법선 방향(호를 나누지 않아 싸고 · 나누는 처짐과 무관 — 검토 1205 낮음 6) ·
    /// 그 밖 = 읽은 점(EntityPts)의 지문.
    /// </summary>
    internal static string EntitySig(Transaction tr, Entity ent)
    {
        if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
        {
            ulong h = 1469598103934665603UL;
            void Mix(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } }
            int n = pl.NumberOfVertices;
            for (int i = 0; i < n; i++)
            {
                var q = pl.GetPoint3dAt(i);
                double b = 0;
                try { b = pl.GetBulgeAt(i); } catch { }
                Mix((long)Math.Round(q.X * 1000)); Mix((long)Math.Round(q.Y * 1000)); Mix((long)Math.Round(b * 1e6));
            }
            Mix(pl.Closed ? 1 : 0); Mix(pl.Normal.Z < 0 ? -1 : 1);
            return SigV + "L" + n.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString("x", CultureInfo.InvariantCulture);
        }
        return SigV + SigOf(EntityPts(tr, ent));
    }

    /// <summary>도면 객체의 꼭짓점만(세계 좌표 · 호를 나누지 않음 · 스플라인 조종점 뺌) — 닫힌 것은 첫 점을 끝에 한 번 더.</summary>
    internal static List<P2> VertexPts(Transaction tr, Entity ent)
    {
        var pts = new List<P2>();
        bool closed = false;
        switch (ent)
        {
            case Autodesk.AutoCAD.DatabaseServices.Polyline pl:
                closed = pl.Closed;
                for (int i = 0; i < pl.NumberOfVertices; i++) { var q = pl.GetPoint3dAt(i); pts.Add(new P2(q.X, q.Y)); }
                break;
            case Polyline2d p2:
                closed = p2.Closed;
                foreach (ObjectId vid in p2)
                    if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v && v.VertexType != Vertex2dType.SplineControlVertex) { var w = p2.VertexPosition(v); pts.Add(new P2(w.X, w.Y)); }
                break;
            case Polyline3d p3:
                closed = p3.Closed;
                foreach (ObjectId vid in p3)
                    if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v && v.VertexType != Vertex3dType.ControlVertex) pts.Add(new P2(v.Position.X, v.Position.Y));
                break;
            case Line ln: pts.Add(new P2(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new P2(ln.EndPoint.X, ln.EndPoint.Y)); break;
        }
        if (closed && pts.Count > 2) pts.Add(pts[0]);
        return pts;
    }

    /// <summary>
    /// 관 토막이 선의 «꼭짓점을 잇는 곧은 선(현)»을 따른다는 표시 — 0.66 에서 가져와 보정으로 나뉜 호 선의 토막(그때는 호를 현으로 읽었다).
    /// 설계 연동(DesignLink.Push)은 이 토막을 «선과 같은 모양»으로 보고 호를 현으로 펴지 않는다 · 선이 바뀌어 다시 읽으면 지운다.
    /// </summary>
    internal const string ChordKey = "SRC:chord";

    /// <summary>폴리선 좌표계(OCS)의 점 → 세계 좌표(평면). 법선이 +Z 이거나 폴리선이 아니면 그대로.</summary>
    private static Func<P2, P2> OcsToWorld(Entity ent)
    {
        Vector3d nv; double elev;
        if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline pl) { nv = pl.Normal; elev = pl.Elevation; }
        else if (ent is Polyline2d p2) { nv = p2.Normal; elev = p2.Elevation; }
        else return q => q;
        if (nv.IsEqualTo(Vector3d.ZAxis)) return q => q;
        var m = Matrix3d.PlaneToWorld(nv);
        return q => { var w = new Point3d(q.X, q.Y, elev).TransformBy(m); return new P2(w.X, w.Y); };
    }

    /// <summary>옛 읽는 법이 스플라인 조종점을 넣던 선(스플라인 맞춤 2D · 3D 폴리선) — 그때의 토막은 뜻이 없다.</summary>
    private static bool SplineFit(Entity ent) =>
        ent is Polyline2d p2 && p2.PolyType != Poly2dType.SimplePoly && p2.PolyType != Poly2dType.FitCurvePoly
        || ent is Polyline3d p3 && p3.PolyType != Poly3dType.SimplePoly;

    /// <summary>
    /// ★[검토 1205 높음 · 재검토 신2 · 3차 높음 1 · 보통 3 · 4차 높음 · 보통] 0.66 까지 적은 지문(판 표시 없음)이나 지문 없는 관 — 선이 안 바뀌었으면 이어받는다(읽는 법만 바뀜).
    ///   한 관: 관 = 지금 읽기면 그대로 · 관 = 옛 읽기(호 = 현 · 거울 자리 · 스플라인 조종점)면 참 모양으로(1) ·
    ///          둘 다 아니면 — 지문 없는 관은 바뀐 것(−1 · 전과 같음) · 옛 지문이 맞는 관은 관망에서 고친 모양(자동 보정 · 홈 도면의 EPANET 모드)이라 지킨다.
    ///   지키는 관 · 여러 토막(보정 · 밸브로 나뉨 — 넣은 값이 토막에): 스플라인 맞춤이면 바뀐 것(−1) · 아니면 그 선의 모든 토막(밸브 · 펌프 포함)의 점을 세계 좌표로(거울 복사 = 제자리로) ·
    ///   호가 있으면 «현을 따름» 표시(ChordKey — 설계 연동이 호를 펴지 않게).
    ///   옮긴 점(옛 자리 → 새 자리)은 moves 에 모아 두고 — 모든 선을 마친 뒤 한 번에 그 자리에 붙은 것(도면 선이 아닌 관 끝 · 공급 점 · 떨어진 절점 · 절점 이름표)을 옮긴다(<see cref="MoveAttached"/>).
    ///   (4차 검토 높음: 선마다 바로 옮기면 함께 거울 복사한 이웃 선의 끝까지 옮겨, 그 선 차례에 두 번 변환돼 거울 자리로 되돌아갔다.)
    /// 돌려주는 값: 0 = 지문만 · 1 = 관 모양을 고침(관 길이 바뀜) · −1 = 바뀐 선으로 다룸.
    /// </summary>
    private static int Adopt(Transaction tr, Entity ent, List<RawPipe> list, List<RawPipe> all, List<P2> cur, string old, List<(P2 From, P2 To)> moves)
    {
        var legacy = LegacyPts(tr, ent);
        string sLeg = SigOf(legacy), sCur = SigOf(cur);
        if (old.Length > 0 && old != sLeg) return -1;          // 0.66 에서 적은 뒤에 선이 바뀜
        var xf = SplineFit(ent) ? null : OcsToWorld(ent);
        bool moved = false;
        void Note(P2 a, P2 b) { if (RawPipe.DistPublic(a, b) > 1e-9) moves.Add((a, b)); }
        void ToWorld(IEnumerable<RawPipe> qs)
        {
            if (xf == null) return;
            foreach (var q in qs)
            {
                var np = q.Pts.Select(xf).ToList();
                if (SigOf(np) == SigOf(q.Pts)) continue;
                for (int k = 0; k < q.Pts.Count; k++) Note(q.Pts[k], np[k]);
                q.Pts = np; moved = true;
            }
        }
        if (list.Count == 1)
        {
            var q = list[0];
            string sq = SigOf(q.Pts);
            if (sq == sCur) { q.Props.Remove(ChordKey); return 0; }
            if (sq == sLeg)
            {
                if (q.Pts.Count == cur.Count) for (int k = 0; k < cur.Count; k++) Note(q.Pts[k], cur[k]);      // 거울 복사 한 줄 — 붙은 것도 제자리로(4차 검토 보통 · 꺾인 점에 붙은 것까지)
                else { Note(q.Pts[0], cur[0]); Note(q.Pts[^1], cur[^1]); }
                q.Pts = cur; q.Props.Remove(ChordKey);
                ToWorld(all.Where(o => !ReferenceEquals(o, q)));      // 그 선의 밸브 · 펌프
                return 1;
            }
            if (old.Length == 0) return -1;
        }
        if (xf == null) return -1;
        ToWorld(all);
        bool chord = SigOf(legacy.Select(xf).ToList()) != sCur;
        foreach (var q in list) { if (chord) q.Props[ChordKey] = "1"; else q.Props.Remove(ChordKey); }
        return moved ? 1 : 0;
    }

    /// <summary>
    /// 이어받기로 옮긴 자리(옛 → 새)에 붙은 것을 함께 옮긴다 — 도면 선이 아닌 관(EPANET 에서 그린 관 등)의 끝 · 공급 점 · 떨어진 절점 · 절점 이름표(넣은 수요 · 표고가 따라감).
    /// 모두 옮기기 전 자리로 짝을 찾는다(오차범위 안 가장 가까운 것) — 한 번만. 도면 선(«DWG:»)의 관은 저마다 제 선에서 읽으므로 건드리지 않는다.
    /// </summary>
    private static void MoveAttached(HydroProject p, List<(P2 From, P2 To)> moves)
    {
        if (moves.Count == 0) return;
        double tol = Math.Max(p.Options.Tol, 1e-6);
        P2? To(P2 q)
        {
            P2? best = null; double bd = tol;
            foreach (var (f, t) in moves) { double d = RawPipe.DistPublic(f, q); if (d <= bd) { bd = d; best = t; } }
            return best;
        }
        foreach (var o in p.Pipes)
        {
            if (o.Source.StartsWith("DWG:", StringComparison.Ordinal) || o.Pts.Count < 2) continue;
            P2? a = To(o.Pts[0]), b = To(o.Pts[^1]);
            if (a is P2 av) o.Pts[0] = av;
            if (b is P2 bv) o.Pts[^1] = bv;
        }
        foreach (var s in p.Sources) if (To(s.At) is P2 sv) s.At = sv;
        for (int i = 0; i < p.Loose.Count; i++) if (To(p.Loose[i]) is P2 lv) p.Loose[i] = lv;
        p.Book.MoveMany(moves, tol);
    }

    /// <summary>
    /// ★[JACK 1203 «관망해석 모드에서 나가서 도면에서 가져왔던 객체를 수정하고 다시 관망해석을 눌러도 변경된 게 반영이 안 됨»]
    /// 도면에서 가져온 관(Source «DWG:핸들»)을 도면의 지금 모양과 견준다 — 가져올 때 적어 둔 지문과 다르면 그 객체의 관(보정으로 나뉜 조각 포함)을
    /// 지금 모양의 관 하나로 바꾸고(구경 · 속성은 지킴), 객체가 지워졌으면 관도 뺀다. 안 바뀐 객체의 관(보정한 것 포함)은 그대로.
    /// 0.66 까지 적은 지문은 한 번 이어받는다(Adopt). 돌려주는 값 = 고친 객체 수(지문만 새로 적은 것 포함 — 저장할 것).
    /// </summary>
    internal static int SyncFromDrawing(Database db, HydroProject p)
    {
        var groups = p.Pipes.Where(q => q.Kind.Length == 0 && q.Source.StartsWith("DWG:", StringComparison.Ordinal)).GroupBy(q => q.Source).ToList();
        if (groups.Count == 0) return 0;
        int changed = 0, gone = 0, resig = 0, reshaped = 0;
        var moves = new List<(P2 From, P2 To)>();
        ILookup<string, RawPipe>? bySrc = null;      // 같은 선의 모든 토막(밸브 · 펌프 포함) — 선마다 관 전체를 훑지 않게 한 번만
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var g in groups)
        {
            var list = g.ToList();
            ObjectId id = ObjectId.Null;
            try { id = CivilUtil.FromHandle(db, g.Key[4..]); } catch { }
            Entity? ent = null;
            try { if (!id.IsNull && !id.IsErased) ent = tr.GetObject(id, OpenMode.ForRead) as Entity; } catch { }
            if (ent == null) { foreach (var q in list) p.Pipes.Remove(q); gone++; continue; }
            string sig = EntitySig(tr, ent);
            string old = list[0].Props.TryGetValue(SigKey, out string? sv) ? sv : "";
            if (old == sig) continue;
            var pts = EntityPts(tr, ent);
            if (pts.Count < 2) continue;
            if (!old.StartsWith(SigV, StringComparison.Ordinal))
            {
                bySrc ??= p.Pipes.Where(q => q.Source.StartsWith("DWG:", StringComparison.Ordinal)).ToLookup(q => q.Source);
                int r = Adopt(tr, ent, list, bySrc[g.Key].ToList(), pts, old, moves);
                if (r >= 0)
                {
                    foreach (var q in list) q.Props[SigKey] = sig;
                    if (r == 1) reshaped++; else resig++;
                    continue;
                }
            }
            var keep = list[0];
            foreach (var q in list.Skip(1)) p.Pipes.Remove(q);
            keep.Pts = pts; keep.Props[SigKey] = sig; keep.Props.Remove(ChordKey); keep.Label = ent.Layer;
            changed++;
        }
        tr.Commit();
        MoveAttached(p, moves);
        if (changed + gone > 0) PipeLog.Line($"[관망] 도면 객체 다시 읽음 — 바뀐 것 {changed} · 지워진 것 {gone}");
        if (resig + reshaped > 0)
            PipeLog.Line($"[관망] 0.66 까지 가져온 선 이어받음 — 지문만 새로 {resig} · 참 모양으로 고침(호 · 거울 복사 · 스플라인 — 관 길이 바뀜) {reshaped} · 토막 · 넣은 값 그대로");
        return changed + gone + resig + reshaped;
    }

    internal static void Save(Database db, HydroProject p)
    {
        try
        {
            // ★[JACK 1204 «신설관 수리검토는 항시 설계 모드와 연동»] EPANET 모드의 자료를 저장할 때마다 관 모양을 설계 평면선에(홈 EPANET 도면 · 모드 밖 저장은 안 함)
            try
            {
                foreach (Autodesk.AutoCAD.ApplicationServices.Document d in Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager)
                    if (d.Database.UnmanagedObject == db.UnmanagedObject) { if (EpaMode.Of(d) is { } es && ReferenceEquals(es.P, p)) DesignLink.Push(d, es); break; }
            }
            catch (System.Exception ex) { PipeLog.Line("[수리검토] 연동 — " + ex.Message); }
            string json = JsonSerializer.Serialize(p, Opt);
            PipeStore.SetText(db, Key, json);
            EpaUndo.Saved(db, p, json);      // EPANET 모드의 되돌리기(Ctrl+Z) 기록
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 저장 실패 — " + ex.Message); }
    }

    /// <summary>해석 도우미(DH.Pipe.Epanet.exe)의 자리 — 애드인 DLL 곁의 Epanet 폴더.</summary>
    internal static string RunnerPath()
    {
        string dir = Path.GetDirectoryName(typeof(HydroOps).Assembly.Location) ?? "";
        foreach (string p in new[] { Path.Combine(dir, "Epanet", "DH.Pipe.Epanet.exe"), Path.Combine(dir, "..", "Epanet", "DH.Pipe.Epanet.exe") })
            if (File.Exists(p)) return Path.GetFullPath(p);
        return Path.Combine(dir, "Epanet", "DH.Pipe.Epanet.exe");
    }

    /// <summary>이 도면의 신설 노선을 관으로(굽은 점 그대로 한 줄 · 관경 = 노선의 관).</summary>
    internal static List<RawPipe> RoutePipes(Database db)
    {
        var res = new List<RawPipe>();
        foreach (var r in PipeStore.All(db))
        {
            try
            {
                var b = RouteBuilder.Build(db, r, needProfile: false);
                var pts = b.Ctx.Plan.Pts.Select(q => new P2(q.X, q.Y)).ToList();
                if (pts.Count < 2) continue;
                // 관이 바뀌는 곳(구간)마다 나눈다
                var cuts = new SortedSet<double> { 0, b.Ctx.Plan.Length };
                foreach (var run in r.Runs) { if (run.StaFrom > 0.01 && run.StaFrom < b.Ctx.Plan.Length - 0.01) cuts.Add(run.StaFrom); if (run.StaTo > 0.01 && run.StaTo < b.Ctx.Plan.Length - 0.01) cuts.Add(run.StaTo); }
                var cl = cuts.ToList();
                for (int i = 0; i + 1 < cl.Count; i++)
                {
                    var seg = new List<P2> { b.Ctx.Plan.PointAt(cl[i]) };
                    for (int k = 1; k + 1 < b.Ctx.Plan.Pts.Count; k++) if (b.Ctx.Plan.Cum[k] > cl[i] + 1e-6 && b.Ctx.Plan.Cum[k] < cl[i + 1] - 1e-6) seg.Add(new P2(b.Ctx.Plan.Pts[k].X, b.Ctx.Plan.Pts[k].Y));
                    seg.Add(b.Ctx.Plan.PointAt(cl[i + 1]));
                    var pipe = r.PipeAt(0.5 * (cl[i] + cl[i + 1]));
                    // 이름 = 선형 손잡이 + 구간 시작 측점(m) — 노선을 더하거나 다른 노선을 옮겨도 안 바뀐다
                    var rp = new RawPipe
                    {
                        Pts = seg, DiaMm = pipe.Dn, Existing = false, Source = HydroProject.RouteSource, Label = r.Name,
                        Uid = "R" + r.AlignHandle + "_" + ((int)Math.Round(cl[i])).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    };
                    // 종단이 있으면 양 끝의 관 중심 높이와 종단을 따라 잰 길이(없으면 지표면 − 기본 깊이 · 평면 길이)
                    if (!b.Ctx.Profile.IsEmpty)
                    {
                        double Centre(double s2) { var ps = r.PipeAt(s2); return b.Ctx.Profile.At(s2) - ps.Wall + ps.Od * 0.5; }
                        rp.ZFrom = Centre(cl[i] + 1e-6); rp.ZTo = Centre(cl[i + 1] - 1e-6);
                        rp.Len = b.Ctx.Profile.SlopeLength(cl[i], cl[i + 1]);
                    }
                    res.Add(rp);
                }
            }
            catch (System.Exception ex) { PipeLog.Line($"[관망] 노선 «{r.Name}» 못 읽음 — " + ex.Message); }
        }
        return res;
    }

    // ───────────────────────────────────────────────────────── 지반고(GL)
    // ★[JACK 1203 «EPANET 만들 때 원지반을 통째로 가져오는 건 필요 없어 — 노드에 GL 넣는 것 외엔 의미가 없는데» ·
    //   «부지정지를 하고 나서 쓸 것 같은데» · «관을 그려 넣거나 노드를 움직이면 그 위치에 맞게 GL이 업데이트»]
    //   읽는 차례 = ① 도면의 지표면(부지정지의 최종 지표면 → 고른 원지반 → 노선의 원지반) ② 서버 등고선(도면에 숨겨 둔 묶음).
    //   지표면이 없는 자리만 서버에서 받고, 받은 것은 도면에 넣어 둔다 → 다음부터는 서버에 안 간다. 모자란 칸만 더 받는다.
    private const string GlKey = "HYDROGL";
    private const string FinalSurface = "최종지표면_DH";
    private static readonly Dictionary<IntPtr, ContourField> Fields = new();
    private static DateTime _glRetryAt = DateTime.MinValue;
    /// <summary>시험 고리 — 서버 대신 이 함수로 모자란 칸을 채운다(화면 없는 시험 · 사내망 밖).</summary>
    internal static Func<ContourField, IReadOnlyCollection<(int, int)>, (bool, string)>? _glFillForTest;

    internal static ContourField Field(Database db)
    {
        if (Fields.TryGetValue(db.UnmanagedObject, out var f)) return f;
        try { string t = PipeStore.GetText(db, GlKey); f = t.Length > 0 ? ContourField.Unpack(Convert.FromBase64String(t)) : new ContourField(); }
        catch (System.Exception ex) { PipeLog.Line("[지반고] 넣어 둔 등고선 못 읽음 — " + ex.Message); f = new ContourField(); }
        Fields[db.UnmanagedObject] = f;
        return f;
    }

    private static void SaveField(Database db, ContourField f)
    {
        try
        {
            string t = Convert.ToBase64String(f.Pack());
            PipeStore.SetText(db, GlKey, t);
            PipeLog.Line($"[지반고] 등고선을 도면에 넣어 둠 — {f.LineCount:N0}가닥 · 칸 {f.CellCount:N0}개 · {t.Length / 1024:N0} KB");
        }
        catch (System.Exception ex) { PipeLog.Line("[지반고] 등고선 넣어 두기 실패 — " + ex.Message); }
    }

    /// <summary>넣어 둔 등고선을 버린다(다음에 다시 받는다).</summary>
    internal static void ClearField(Database db)
    {
        Fields[db.UnmanagedObject] = new ContourField();
        try { PipeStore.SetText(db, GlKey, ""); } catch { }
        _glRetryAt = DateTime.MinValue;
    }

    /// <summary>고를 수 있는 원점 — 새 원점 넷 · 옛 원점(GRS80) 넷 · 옛 원점(Bessel) 넷.</summary>
    internal static readonly (int Epsg, string Name)[] EpsgChoices =
    {
        (5186, "중부원점 127° (5186)"), (5185, "서부원점 125° (5185)"), (5187, "동부원점 129° (5187)"), (5188, "동해원점 131° (5188)"),
        (5181, "중부원점 127° (구 · 5181)"), (5180, "서부원점 125° (구 · 5180)"), (5183, "동부원점 129° (구 · 5183)"), (5184, "동해원점 131° (구 · 5184)"),
        (5174, "중부원점 127° (Bessel · 5174)"), (5173, "서부원점 125° (Bessel · 5173)"), (5176, "동부원점 129° (Bessel · 5176)"), (5177, "동해원점 131° (Bessel · 5177)"),
    };

    /// <summary>이 관망의 좌표 원점(EPSG) — 사용자가 고른 것 먼저 · 없으면 도면 좌표계에서(새 원점으로 봄).</summary>
    internal static int EpsgFor(Database db, HydroProject p, out string note)
    {
        if (p.Epsg > 0) { note = "고른 값"; return p.Epsg; }
        string cs = "";
        try { cs = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(db).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; } catch { }
        note = cs.Length == 0 ? "도면 좌표계 없음 → 중부원점으로 봄" : "도면 좌표계 " + cs;
        return EpsgOf(cs);
    }

    /// <summary>옛 원점(GRS80 · 북쪽 가산 500,000) → 같은 띠의 새 원점(600,000). 좌표가 북쪽으로 100 km 만 다르다. 없으면 0.</summary>
    internal static int NewOriginOf(int epsg) => epsg switch { 5180 => 5185, 5181 => 5186, 5183 => 5187, 5184 => 5188, _ => 0 };

    /// <summary>도면 좌표계의 이름(한국 Civil 3D 사전) — 새 원점 넷만 있다(옛 원점은 도면 좌표계로 적을 길이 없다).</summary>
    internal static string CsCodeOf(int epsg) => epsg switch { 5185 => "KOREA_GRS80_125TM", 5186 => "KOREA_GRS80_127TM", 5187 => "KOREA_GRS80_129TM", 5188 => "KOREA_GRS80_131TM", _ => "" };

    internal static string ReadCs(Database db)
    {
        try { return Autodesk.Gis.Map.CoordinateSystem.AcMapCoordsysCore.GetCoordinateSystem(db) ?? ""; } catch { return ""; }
    }

    /// <summary>
    /// ★[JACK 1203 «도면에도 좌표계도 지정이 되어 있지 않아»] 도면에 좌표계가 없으면 관망의 원점으로 지정한다(새 원점일 때만 — 옛 원점은 이름이 없다).
    /// 이미 다른 좌표계가 적혀 있으면 건드리지 않는다. 반환 = 알림 글.
    /// </summary>
    internal static string AssignCsIfMissing(Database db, int epsg)
    {
        string code = CsCodeOf(epsg);
        string cur = ReadCs(db);
        if (cur.Trim('.', ' ').Length > 0) return cur == code ? "" : $"도면 좌표계는 «{cur}» 그대로(관망의 원점 EPSG {epsg} 와 다를 수 있음)";
        if (code.Length == 0) return $"도면 좌표계 못 적음 — 옛 원점(EPSG {epsg})은 도면 좌표계 이름이 없음 → [새 원점으로 옮기기]";
        try { Autodesk.Gis.Map.CoordinateSystem.AcMapCoordsysCore.SetCoordinateSystem(code, db); return "도면 좌표계 지정 — " + code; }
        catch (System.Exception ex) { return "도면 좌표계 지정 실패 — " + ex.Message; }
    }

    /// <summary>좌표계 이름(EPSG → 사람이 읽는 글).</summary>
    internal static string EpsgName(int epsg) => EpsgChoices.FirstOrDefault(c => c.Epsg == epsg).Name ?? ("EPSG " + epsg);

    /// <summary>도면 좌표계가 가리키는 EPSG(없으면 0) — 한국 Civil 3D 사전의 새 원점 넷 · Bessel 이름이면 그 띠의 옛 원점.</summary>
    internal static int DrawingEpsg(Database db)
    {
        string cs = ReadCs(db);
        return cs.Trim('.', ' ').Length == 0 ? 0 : EpsgOf(cs);
    }

    /// <summary>SHP 의 .prj 글 → EPSG(못 알아보면 0). 가운데 자오선 · 북쪽 가산값 · 타원체로 가린다.</summary>
    internal static int EpsgOfPrj(string prj)
    {
        if (string.IsNullOrWhiteSpace(prj)) return 0;
        double Par(string name)
        {
            var m = Regex.Match(prj, "PARAMETER\\[\"" + name + "\"\\s*,\\s*([-0-9.eE]+)", RegexOptions.IgnoreCase);
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
        }
        double cm = Par("Central_Meridian"), fn = Par("False_Northing"), fe = Par("False_Easting");
        if (double.IsNaN(cm) || double.IsNaN(fn)) return 0;
        bool bessel = Regex.IsMatch(prj, "Bessel|Korean_1985|Tokyo", RegexOptions.IgnoreCase);
        int belt = (int)Math.Round(cm);
        if (Math.Abs(fe - 200000) > 1) return 0;                                   // UTM-K(5179) 따위는 여기서 안 다룬다
        if (bessel) return belt switch { 125 => 5173, 127 => 5174, 129 => 5176, 131 => 5177, _ => 0 };
        if (Math.Abs(fn - 600000) < 1) return belt switch { 125 => 5185, 127 => 5186, 129 => 5187, 131 => 5188, _ => 0 };
        if (Math.Abs(fn - 500000) < 1) return belt switch { 125 => 5180, 127 => 5181, 129 => 5183, 131 => 5184, _ => 0 };
        return 0;
    }

    /// <summary>
    /// 관망 자료 전체를 다른 좌표계로 바꾼다(관의 모든 점 · 공급 점 · 먼저 찍은 절점 · 계량기 · 도로 · 이름표).
    /// 같은 띠의 옛 원점 ↔ 새 원점은 북쪽으로 100 km 만 다르므로 그 자리에서, 그 밖은 서버의 좌표 변환으로. 반환 = 못 했을 때의 까닭(됐으면 "").
    /// </summary>
    internal static string Reproject(Database db, HydroProject p, int from, int to)
    {
        if (from == to) return "";
        if (NewOriginOf(from) == to) { ShiftAll(p, 0, 100000); SetEpsg(db, p, 0); p.Epsg = 0; return ""; }
        if (NewOriginOf(to) == from) { ShiftAll(p, 0, -100000); SetEpsg(db, p, 0); p.Epsg = 0; return ""; }
        var all = new List<P2>();
        foreach (var q in p.Pipes) all.AddRange(q.Pts);
        all.AddRange(p.Sources.Select(q => q.At)); all.AddRange(p.Loose); all.AddRange(p.Meters.Select(q => q.At));
        foreach (var q in p.Roads) all.AddRange(q.Pts);
        all.AddRange(p.Labels.Select(lb => new P2(lb.X, lb.Y)));
        all.AddRange(p.Book.Marks.Select(m => new P2(m.X, m.Y)));
        var (moved, note) = GlServer.Transform(all, from, to);
        if (moved == null) return note;
        int i = 0;
        foreach (var q in p.Pipes) for (int k = 0; k < q.Pts.Count; k++) q.Pts[k] = moved[i++];
        foreach (var q in p.Sources) q.At = moved[i++];
        for (int k = 0; k < p.Loose.Count; k++) p.Loose[k] = moved[i++];
        foreach (var q in p.Meters) q.At = moved[i++];
        foreach (var q in p.Roads) for (int k = 0; k < q.Pts.Count; k++) q.Pts[k] = moved[i++];
        foreach (var lb in p.Labels) { lb.X = moved[i].X; lb.Y = moved[i].Y; i++; }
        var marks = p.Book.Marks.ToList();
        p.Book.SetAll(marks.Select((m, k) => (m.N, moved[i + k].X, moved[i + k].Y)));
        ClearField(db);
        p.Epsg = 0;
        return "";
    }

    /// <summary>관망 자료 전체를 옮긴다(관 · 공급 점 · 먼저 찍은 절점 · 계량기 · 도로 · 이름표). 도면의 다른 객체는 안 옮긴다.</summary>
    internal static void ShiftAll(HydroProject p, double dx, double dy)
    {
        foreach (var q in p.Pipes) for (int i = 0; i < q.Pts.Count; i++) q.Pts[i] = new P2(q.Pts[i].X + dx, q.Pts[i].Y + dy);
        foreach (var q in p.Sources) q.At = new P2(q.At.X + dx, q.At.Y + dy);
        for (int i = 0; i < p.Loose.Count; i++) p.Loose[i] = new P2(p.Loose[i].X + dx, p.Loose[i].Y + dy);
        foreach (var q in p.Meters) q.At = new P2(q.At.X + dx, q.At.Y + dy);
        foreach (var q in p.Roads) for (int i = 0; i < q.Pts.Count; i++) q.Pts[i] = new P2(q.Pts[i].X + dx, q.Pts[i].Y + dy);
        foreach (var lb in p.Labels) { lb.X += dx; lb.Y += dy; }
        p.Book.ShiftAll(dx, dy);
    }

    /// <summary>원점을 바꾼다 — 받아 둔 등고선은 그 원점의 것이라 버린다.</summary>
    internal static void SetEpsg(Database db, HydroProject p, int epsg)
    {
        if (p.Epsg == epsg) return;
        p.Epsg = epsg;
        ClearField(db);
    }

    /// <summary>
    /// 높이를 아는 절점들(파일에서 온 표고)로 원점을 맞춰 본다 — 원점마다 그 자리의 서버 지반고를 읽어 «지반고 − 아는 높이»가 가장 고른 것.
    /// 반환 = (가장 맞는 원점 · 그 어긋남의 가운데값 · 지금 원점의 어긋남의 가운데값). 서버에 못 가면 null.
    /// </summary>
    internal static (int Epsg, double Off, double? NowOff)? GuessEpsg(Database db, HydroProject p, IReadOnlyList<(P2 At, double Z)> known)
    {
        if (PipeLog.Headless || known.Count < 3) return null;
        // ★[JACK 1203 «불러오기 … 너무 오래 걸려» — 진단 기록: 원점 12가지를 차례로 물어 21 초] 빠르게:
        //   ① 절점 6개만 ② 지금 원점이 맞으면(어긋남 5 m 안) 거기서 끝 ③ 나머지는 한꺼번에(동시에) 묻는다
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var sample = known.Count <= 6 ? known.ToList() : Enumerable.Range(0, 6).Select(i => known[i * known.Count / 6]).ToList();
        var cells = new HashSet<(int, int)>();
        foreach (var (at, _) in sample) foreach (var c in ContourField.CellsFor(at)) cells.Add(c);
        (bool Ok, double? Med) Try(int epsg)
        {
            var f = new ContourField();
            var (ok, _) = GlServer.Fill(f, cells, epsg);
            if (!ok) return (false, null);
            var diffs = new List<double>();
            foreach (var (at, z) in sample) if (f.At(at) is double g) diffs.Add(Math.Abs(g - z));
            if (diffs.Count < Math.Max(3, sample.Count / 2)) return (true, null);
            diffs.Sort();
            return (true, diffs[diffs.Count / 2]);
        }
        int now = EpsgFor(db, p, out _);
        var first = Try(now);
        if (!first.Ok) return null;
        if (first.Med is double m0 && m0 < 5) { PipeLog.Line($"[지반고] 원점 맞추기 {sw.ElapsedMilliseconds} ms — 지금 원점이 맞음"); return (now, m0, m0); }
        var rest = EpsgChoices.Select(c => c.Epsg).Where(e => e != now).ToArray();
        var res = new (bool Ok, double? Med)[rest.Length];
        System.Threading.Tasks.Parallel.For(0, rest.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, i => { try { res[i] = Try(rest[i]); } catch { res[i] = (false, null); } });
        (int, double)? best = first.Med is double mm ? (now, mm) : null;
        for (int i = 0; i < rest.Length; i++) if (res[i].Med is double md && (best == null || md < best.Value.Item2)) best = (rest[i], md);
        PipeLog.Line($"[지반고] 원점 맞추기 {sw.ElapsedMilliseconds} ms — 원점 {rest.Length + 1}가지 · 절점 {sample.Count}개");
        return best == null ? null : (best.Value.Item1, best.Value.Item2, first.Med);
    }

    internal static List<CivilDb.TinSurface> GlSurfaces(Database db, Transaction tr, HydroProject p)
    {
        var res = new List<CivilDb.TinSurface>();
        var seen = new HashSet<ObjectId>();
        void Take(ObjectId id)
        {
            try { if (!id.IsNull && seen.Add(id) && tr.GetObject(id, OpenMode.ForRead) is CivilDb.TinSurface t) res.Add(t); } catch { }
        }
        var all = RouteBuilder.Surfaces(db);
        foreach (var (id, name) in all) if (name == FinalSurface) Take(id);
        Take(CivilUtil.FromHandle(db, p.SurfaceHandle));
        foreach (var r in PipeStore.All(db)) Take(CivilUtil.FromHandle(db, r.SurfaceHandle));
        if (res.Count == 0 && all.Count == 1) Take(all[0].Id);
        return res;
    }

    /// <summary>
    /// 지반고를 읽는 함수(읽을 곳이 하나도 없으면 null). <paramref name="need"/>(절점이 될 자리)를 주면 지표면이 없는 자리의
    /// 등고선 가운데 아직 안 받은 칸을 서버에서 받아 도면에 넣어 둔다. 못 받으면 <paramref name="notes"/>에 까닭.
    /// </summary>
    internal static Func<P2, double?>? ElevFunc(Database db, Transaction tr, HydroProject p, IEnumerable<P2>? need = null, List<string>? notes = null)
    {
        var surfs = GlSurfaces(db, tr, p);
        double? Surf(P2 q)
        {
            foreach (var s in surfs) { try { return s.FindElevationAtXY(q.X, q.Y); } catch { } }
            return null;
        }
        var field = Field(db);
        if (need != null)
        {
            var cells = new HashSet<(int, int)>();
            foreach (var q in need)
            {
                if (field.Covers(q) || Surf(q) != null) continue;
                foreach (var c in ContourField.CellsFor(q)) if (!field.HasCell(c)) cells.Add(c);
            }
            if (cells.Count > 4000) notes?.Add($"지반고 — 범위가 너무 넓음(칸 {cells.Count:N0}개 · 4,000개까지)");
            else if (cells.Count > 0 && (_glFillForTest != null || (!PipeLog.Headless && DateTime.UtcNow >= _glRetryAt)))
            {
                int epsg = EpsgFor(db, p, out string csNote);
                var (ok, note) = _glFillForTest != null ? _glFillForTest(field, cells) : ((bool, string))GlServer.Fill(field, cells, epsg);
                PipeLog.Line($"[지반고] {note} · 원점 EPSG {epsg}({csNote})");
                if (ok) SaveField(db, field);
                else { _glRetryAt = DateTime.UtcNow.AddMinutes(1); notes?.Add(note); }
            }
        }
        if (surfs.Count == 0 && field.LineCount == 0) return null;
        return q => Surf(q) ?? field.At(q);
    }

    /// <summary>도면에서 고른 선(폴리선 · 선)을 관으로 — 관경은 레이어 이름의 숫자(예 «상수_D150») · 없으면 기본값.</summary>
    internal static List<RawPipe> FromEntities(Database db, IEnumerable<ObjectId> ids, double defaultDia)
    {
        var res = new List<RawPipe>();
        using var tr = db.TransactionManager.StartTransaction();
        foreach (ObjectId id in ids)
        {
            var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
            if (ent == null) continue;
            string layer = ent.Layer;
            var pts = EntityPts(tr, ent);      // 호 · 거울 복사도 제자리로(★1205 OSNAP)
            if (pts.Count < 2) continue;
            // 관경: 객체의 속성(노선 가져오기에서 넣은 것) → 레이어 이름의 숫자 → 기본값
            var m = Regex.Match(layer, @"(?<![0-9])(\d{2,4})(?![0-9])");
            var attr = PipeAttr.Read(ent);
            // ★[JACK 1203 «DBF 속성편집기»] 객체 자료(OD)의 열도 함께 읽는다 — 구경 · 관재질 이름의 열은 그 값으로, 나머지는 편집기의 열로(Props «DBF:이름»)
            var props = new Dictionary<string, string>();
            double odDia = 0; string mat = attr?.Mat ?? "";
            try
            {
                var od = MapOd.Read(id);
                string dCol = DH.Pipe.Core.Model.PipeWords.FindDia(od.Keys.ToList()), mCol = DH.Pipe.Core.Model.PipeWords.FindMat(od.Keys.ToList());
                foreach (var kv in od)
                {
                    if (kv.Key == dCol) odDia = NetImport.Number(kv.Value);
                    else if (kv.Key == mCol) { if (mat.Length == 0) mat = kv.Value; }
                    else props["DBF:" + kv.Key] = kv.Value;
                }
            }
            catch { }
            props["DBF:관재질"] = mat;
            props[SigKey] = EntitySig(tr, ent);
            double dia = attr != null && attr.Dn >= 1 ? attr.Dn : odDia >= 1 ? odDia : m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : defaultDia;
            res.Add(new RawPipe { Pts = pts, DiaMm = dia, Source = "DWG:" + id.Handle, Label = layer, Props = props });
        }
        tr.Commit();
        return res;
    }

    // ───────────────────────────────────────────────────────── 도로(VWorld 도로중심선 — 폭 포함)
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private static string VWorldKey()
    {
        try
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins", "DH.Grading.bundle", "Contents", "dh.keys.json");
            if (!File.Exists(p)) return "";
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            string k = doc.RootElement.TryGetProperty("vworld", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
            return Regex.IsMatch(k, "^[0-9A-Fa-f-]{20,60}$") ? k : "";
        }
        catch { return ""; }
    }

    /// <summary>도면 좌표계 코드 → EPSG(2010 원점 5185 ~ 5188 · 옛 원점 5173 ~ 5176 어림). 못 읽으면 중부원점 5186.</summary>
    internal static int EpsgOf(string code)
    {
        var m = Regex.Match(code ?? "", @"(125|127|129|131)");
        bool old = Regex.IsMatch(code ?? "", "BESSEL|TOKYO", RegexOptions.IgnoreCase);
        int belt = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 127;
        return old ? belt switch { 125 => 5173, 129 => 5176, 131 => 5177, _ => 5174 } : belt switch { 125 => 5185, 129 => 5187, 131 => 5188, _ => 5186 };
    }

    /// <summary>범위 안의 도로 중심선(폭 포함)을 받는다. 못 받으면 빈 목록 + 까닭.</summary>
    internal static (List<RoadLine> Roads, string Note) FetchRoads(double x0, double y0, double x1, double y1, int epsg, IReadOnlyList<P2>? near = null)
    {
        var res = new List<RoadLine>();
        string key = VWorldKey();
        if (key.Length == 0) return (res, "지도 열쇠 없음 → 부지정지 애드인의 키 설치가 필요");
        try
        {
            // 한 번에 받을 수 있는 넓이에 한도(약 1.9 ㎢)가 있다 → 1.3 km 칸으로 나눠 받는다. 관이 없는 칸은 건너뛴다(관망이 길쭉하면 빈 칸이 많다)
            int nx = Math.Max(1, (int)Math.Ceiling((x1 - x0) / 1300)), ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / 1300));
            var want = new HashSet<(int, int)>();
            if (near != null)
                foreach (var q in near)
                {
                    int cx = (int)Math.Clamp(Math.Floor((q.X - x0) / (x1 - x0) * nx), 0, nx - 1), cy = (int)Math.Clamp(Math.Floor((q.Y - y0) / (y1 - y0) * ny), 0, ny - 1);
                    want.Add((cx, cy));
                }
            int tiles = near != null ? want.Count : nx * ny;
            if (tiles > 400) return (res, $"범위가 너무 넓음({tiles}칸 — 400칸까지)");
            var seenRoad = new HashSet<(long, long, long, long)>();
            string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            for (int ix = 0; ix < nx; ix++)
                for (int iy = 0; iy < ny; iy++)
                {
                    if (near != null && !want.Contains((ix, iy))) continue;
                    double bx0 = x0 + (x1 - x0) * ix / nx, bx1 = x0 + (x1 - x0) * (ix + 1) / nx, by0 = y0 + (y1 - y0) * iy / ny, by1 = y0 + (y1 - y0) * (iy + 1) / ny;
                    for (int page = 1; page <= 30; page++)
                    {
                        string url = "https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json"
                            + $"&size=1000&page={page}&data=LT_L_N3A0020000&crs=EPSG:{epsg}&geomFilter=BOX({F(bx0)},{F(by0)},{F(bx1)},{F(by1)})&geometry=true&attribute=true&key={Uri.EscapeDataString(key)}";
                        string body = Task.Run(() => Http.GetStringAsync(url)).GetAwaiter().GetResult();
                        using var doc = JsonDocument.Parse(body);
                        if (!doc.RootElement.TryGetProperty("response", out var r)) break;
                        string status = r.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
                        if (status == "NOT_FOUND") break;
                        if (status != "OK") return (res, "도로 받기 오류 — " + status);
                        int pages = r.TryGetProperty("page", out var pg) && pg.TryGetProperty("total", out var pt) ? int.Parse(pt.ToString(), CultureInfo.InvariantCulture) : 1;
                        if (r.TryGetProperty("result", out var rs) && rs.TryGetProperty("featureCollection", out var fc) && fc.TryGetProperty("features", out var fs))
                            foreach (var f in fs.EnumerateArray())
                            {
                                if (!f.TryGetProperty("geometry", out var g) || !g.TryGetProperty("coordinates", out var c)) continue;
                                double w = 0; int lanes = 0;
                                if (f.TryGetProperty("properties", out var pr))
                                {
                                    if (pr.TryGetProperty("rvwd", out var wv)) double.TryParse(wv.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out w);
                                    if (pr.TryGetProperty("rdln", out var lv)) int.TryParse(lv.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out lanes);
                                }
                                double width = w > 0.5 ? w : lanes > 0 ? lanes * 3.25 + 1.0 : 6.0;
                                string type = g.TryGetProperty("type", out var tv) ? tv.GetString() ?? "" : "";
                                IEnumerable<JsonElement> parts = type == "MultiLineString" ? c.EnumerateArray() : new[] { c };
                                foreach (var part in parts)
                                {
                                    var pts = new List<P2>();
                                    foreach (var q in part.EnumerateArray()) if (q.ValueKind == JsonValueKind.Array && q.GetArrayLength() >= 2) pts.Add(new P2(q[0].GetDouble(), q[1].GetDouble()));
                                    // 칸의 경계에 걸친 도로는 두 칸에서 다 온다 → 같은 것은 한 번만
                                    if (pts.Count >= 2 && seenRoad.Add(((long)Math.Round(pts[0].X * 10), (long)Math.Round(pts[0].Y * 10), (long)Math.Round(pts[^1].X * 10), (long)Math.Round(pts[^1].Y * 10))))
                                        res.Add(new RoadLine { Pts = pts, Width = width });
                                }
                            }
                        if (page >= pages) break;
                    }
                }
            return (res, res.Count == 0 ? "범위 안에 도로 없음" : "");
        }
        catch (System.Exception ex) { return (res, "도로 받기 실패 — " + (ex.InnerException?.Message ?? ex.Message)); }
    }

    // ───────────────────────────────────────────────────────── 도면에 그리기
    internal const string Group = "DHP_HYDRO";
    private const string LPipe = "DHP-관망-관", LNode = "DHP-관망-절점", LMeter = "DHP-관망-계량기", LRoad = "DHP-관망-도로", LText = "DHP-관망-글", LIssue = "DHP-관망-검증";

    /// <summary>
    /// 관망을 도면에 그린다(전에 그린 것은 지우고). 해석 결과가 있으면 관 · 절점을 판정 색으로(적합 초록 · 부적합 빨강) · 없으면 회색.
    /// 돌려줌 = 그린 객체 수.
    /// </summary>
    internal static int Draw(Document doc, RawNet raw, NetRepair.Built? built, HydroResult? res, List<HydroCriteria.Verdict>? verdicts, IEnumerable<NetIssue>? issues, double scale)
    {
        var db = doc.Database;
        double f = Math.Max(1, scale) / 1000.0;
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId lp = CivilUtil.EnsureLayer(db, tr, LPipe, 8), ln = CivilUtil.EnsureLayer(db, tr, LNode, 7), lm = CivilUtil.EnsureLayer(db, tr, LMeter, 4),
            lr = CivilUtil.EnsureLayer(db, tr, LRoad, 9), lt = CivilUtil.EnsureLayer(db, tr, LText, 7), li = CivilUtil.EnsureLayer(db, tr, LIssue, 6);
        ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
        var ids = new ObjectIdCollection();
        void Put(Entity e, ObjectId layer, short color) { e.LayerId = layer; e.ColorIndex = color; ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true); }
        void Text(double x, double y, string s, short color, double h = 2.0)
        {
            var t = new DBText { TextString = s, Height = h * f, TextStyleId = style, Position = new Point3d(x, y, 0) };
            Put(t, lt, color);
        }
        var bad = new Dictionary<string, string>();
        var good = new HashSet<string>();
        if (verdicts != null) foreach (var v in verdicts) { if (v.Ok) good.Add((v.IsPipe ? "P:" : "N:") + v.Id); else bad[(v.IsPipe ? "P:" : "N:") + v.Id] = v.Why; }
        foreach (var r in raw.Roads)
        {
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int i = 0; i < r.Pts.Count; i++) pl.AddVertexAt(i, new Point2d(r.Pts[i].X, r.Pts[i].Y), 0, 0, 0);
            Put(pl, lr, 256);
        }
        // 관: 해석용 관망이 있으면 그 관(보정 뒤) · 없으면 불러온 그대로
        var idOfRaw = new Dictionary<int, string>();
        if (built != null) for (int k = 0; k < built.Net.Pipes.Count; k++) idOfRaw[built.PipeOf[k]] = built.Net.Pipes[k].Id;
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            var p = raw.Pipes[i];
            if (p.Pts.Count < 2) continue;
            string id = built != null && idOfRaw.TryGetValue(i, out string? bid) ? bid : "P" + (raw.Pipes[i].Uid.Length > 0 ? raw.Pipes[i].Uid : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool cut = built != null && built.Cut.Contains(i);
            short color = cut ? (short)30 : bad.ContainsKey("P:" + id) ? (short)1 : good.Contains("P:" + id) ? (short)3 : p.Existing ? (short)8 : (short)5;
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int k = 0; k < p.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(p.Pts[k].X, p.Pts[k].Y), 0, 0, 0);
            pl.ConstantWidth = (bad.ContainsKey("P:" + id) ? 0.9 : 0.5) * f;
            Put(pl, lp, color);
            if (res != null && res.Pipes.TryGetValue(id, out var o))
            {
                var a = p.Pts[(p.Pts.Count - 1) / 2]; var b2 = p.Pts[(p.Pts.Count - 1) / 2 + 1];
                Text((a.X + b2.X) / 2, (a.Y + b2.Y) / 2 + 1.0 * f, $"D{p.DiaMm:0} · {Math.Abs(o.Flow):0.0#} L/s · {Math.Abs(o.Velocity):0.00} m/s", color, 1.8);
            }
        }
        if (built != null)
            foreach (var n in built.Net.Nodes)
            {
                bool src = n.Kind == HydroNodeKind.Reservoir;
                short color = src ? (short)5 : bad.ContainsKey("N:" + n.Id) ? (short)1 : good.Contains("N:" + n.Id) ? (short)3 : (short)7;
                Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, (src ? 2.2 : 1.0) * f), ln, color);
                if (src) { Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, 3.0 * f), ln, color); Text(n.X + 3.5 * f, n.Y, $"{n.Label} H={n.Head:0.0}", color, 2.5); }
                else if (res != null && res.Nodes.TryGetValue(n.Id, out var o)) Text(n.X + 1.5 * f, n.Y - 2.6 * f, $"{o.Pressure:0.0} m", color, 1.8);
            }
        foreach (var m in raw.Meters)
        {
            double r = 0.6 * f;
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            pl.AddVertexAt(0, new Point2d(m.At.X - r, m.At.Y - r), 0, 0, 0); pl.AddVertexAt(1, new Point2d(m.At.X + r, m.At.Y - r), 0, 0, 0);
            pl.AddVertexAt(2, new Point2d(m.At.X + r, m.At.Y + r), 0, 0, 0); pl.AddVertexAt(3, new Point2d(m.At.X - r, m.At.Y + r), 0, 0, 0);
            pl.Closed = true;
            Put(pl, lm, m.NoUsage ? (short)1 : (short)256);
        }
        // 급수관: 도로를 따라 뻗은 줄기(여러 계량기가 함께 쓰는 토막은 한 번만) + 계량기에서 줄기까지의 인입선
        if (built != null)
        {
            var (trunks, stubs) = NetRepair.ServiceLines(built.Links);
            foreach (var (a2, b3) in trunks) Put(new Line(new Point3d(a2.X, a2.Y, 0), new Point3d(b3.X, b3.Y, 0)), lm, 140);
            foreach (var (a2, b3) in stubs) Put(new Line(new Point3d(a2.X, a2.Y, 0), new Point3d(b3.X, b3.Y, 0)), lm, 252);
        }
        // 검증에서 나온 자리(고리)
        if (issues != null)
            foreach (var iss in issues)
                Put(new Circle(new Point3d(iss.At.X, iss.At.Y, 0), Vector3d.ZAxis, 2.5 * f), li, iss.Fixable ? (short)2 : (short)6);
        if (ids.Count > 0) CivilUtil.MakeGroup(db, tr, Group, ids, "관망해석");
        tr.Commit();
        return ids.Count;
    }

    /// <summary>그 점이 화면 가운데에 오게 옮긴다(크기 = 반경 r 의 네모).</summary>
    internal static void ZoomTo(Document doc, double x, double y, double r)
    {
        try
        {
            using var v = doc.Editor.GetCurrentView();
            var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
            var c = new Point3d(x, y, 0).TransformBy(toDcs);
            v.CenterPoint = new Point2d(c.X, c.Y);
            double ratio = v.Width / Math.Max(v.Height, 1e-9);
            v.Height = 2 * r; v.Width = 2 * r * ratio;
            doc.Editor.SetCurrentView(v);
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 화면 옮기기 — " + ex.Message); }
    }
}
