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
    /// <summary>★[JACK 1208 «처음 단계에서 일반 관망해석을 수행할지 진단용 관망해석을 수행할지를 고르고»] 고른 길 — "GEN" 일반 · "DIAG" 진단 · "" 아직 안 고름(일반으로 봄).</summary>
    public string Mode { get; set; } = "";
    /// <summary>진단용 준비물 가운데 점 시설(배수지 · 유량계 · 제수밸브 · 사고이력 · 민원) · 구역 경계(블록경계).</summary>
    public List<HydroFacility> Facilities { get; set; } = new();
    public List<HydroZone> Zones { get; set; } = new();
    /// <summary>진단용 관망해석에서 넣는 값(구역마다 유입유량 · 사용량 · 평균수압 · 시설상태계수 · 패턴 · 해석 방식 …).</summary>
    public HydroDiagData Diag { get; set; } = new();
    public List<RoadLine> Roads { get; set; } = new();
    /// <summary>★[JACK 1210] 도로 경계 면(브이월드 lt_c_n3a0010000) — 급수관이 지나갈 수 있는 땅. 관 자료와 따로 저장한다(HydroOps.SaveRoadAreas — 크고 한 번 받으면 안 바뀜).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<RoadArea> RoadAreas { get; set; } = new();
    /// <summary>★[JACK 1210 «건물 경계도 가져와서 — 인입선이 건물 경계를 침범하지 않게»] 건물 경계 면(브이월드 lt_c_bldginfo) — 도로 경계처럼 따로 저장한다.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<RoadArea> Buildings { get; set; } = new();
    /// <summary>★[JACK 1211 «임상도도 반영해서 임목구간은 피해서»] 나무가 선 땅의 면(회사 API 임상도) — 건물처럼 따로 저장한다(ForestFetch).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<RoadArea> Forests { get; set; } = new();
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
    /// <summary>★[JACK 1208 «상태 창을 만들어서 현재 원지반으로 사용할지 서버용으로 사용할지 사용자가 고를 수 있게»] 절점 표고를 어디서 읽나 —
    /// "SURF" = 원지반(지표면)만 · "SERVER" = 서버 등고선만 · "DEM" = 해외 DEM(공개 지형 타일 · 약 30 m) · "" = 옛 방식(원지반 먼저 · 없는 자리는 서버).</summary>
    public string GlFrom { get; set; } = "";
    /// <summary>좌표계 창을 한 번 보여 주었다(좌표계 없는 도면에서 처음 켤 때 한 번만 저절로 띄운다).</summary>
    public bool CsAsked { get; set; }
    public HydroOptions Hydro { get; set; } = new();
    /// <summary>신설 노선(이 도면의 DH 관로 노선)도 관망에 넣는다.</summary>
    public bool IncludeRoutes { get; set; } = true;
    /// <summary>★[JACK 1203 «급수관을 포함해서 관망해석 할지 제외할지 — 기본값은 제외»] 급수관 묶음(HydroLayer.Service)의 관도 해석에 넣는다.</summary>
    public bool IncludeService { get; set; }
    /// <summary>★[JACK 1210 «INP 생성의 기타 기능 — 도로를 이용해서 급수관 업데이트하는 기능 사용 유무»] 도로를 따라 계량기를 관에 잇는가(끄면 도로를 안 받고 · 받은 도로도 안 씀).</summary>
    public bool UseRoads { get; set; } = true;
    /// <summary>지금 해석에서 빼 두는 급수관인가.</summary>
    public bool Held(RawPipe p) => p.Layer.Length > 0 && Layers.Any(l => l.Service && l.Name == p.Layer);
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
    /// ★[중간 점검 1209 W1] 저장된 자료를 못 읽어 빈 자료를 돌려줄 때의 까닭(원문을 남긴 열쇠 포함). 비어 있지 않으면 HydroOps.Save 가 거절한다
    ///   — 전에는 못 읽으면 빈 자료를 돌려주고 작성기를 닫기만 해도 그것을 저장해 관 · 계량기 · EPANET 편집이 모두 빈 것으로 덮였다. 저장하지 않는 값.
    /// </summary>
    [JsonIgnore] public string LoadFail { get; set; } = "";
    /// <summary>★[중간 점검 1209 W1] 못 읽은 원문을 남긴 열쇠(못 남겼으면 "") — 작성기가 «새로 시작»을 내줄지 정함(원문이 보관돼 있을 때만).</summary>
    [JsonIgnore] public string LoadKept { get; set; } = "";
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
        n.Pipes.AddRange(Pipes.Where(p => !Held(p))); n.Meters.AddRange(Meters); if (UseRoads) { n.Roads.AddRange(Roads); n.RoadAreas.AddRange(RoadAreas); n.Buildings.AddRange(Buildings); n.Forests.AddRange(Forests); } n.Sources.AddRange(Sources);
        n.Services.AddRange(Pipes.Where(Held));      // [JACK 1210] 급수관은 해석에 안 넣고 계량기 수요를 배수관으로 보내는 길로만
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
    internal const string Key = "HYDRO";      // PipeStore 글 이름(연동의 되돌리기가 자료 지문을 견줌 — EpaDockLink.AfterUndo)
    /// <summary>
    /// ★[JACK 1204 «홈의 EPANET 과 관로설계의 관망해석은 엄밀히 말하면 다른 프로젝트» · «홈 EPANET = 켜면 늘 빈 관망» · «홈 EPANET 은 부지 · 관로 애드인 레이어에 영향을 주면 안 돼»]
    /// 홈 EPANET 은 새 도면(새 페이지)에서 연다 — 그 도면에 이 표시를 적는다. 설계 도면의 자료 · 레이어는 건드리지 않고, 설계 평면선과 연동하지 않는다(DesignLink).
    /// </summary>
    private const string HomeMark = "EPA_HOME";
    internal static bool IsHome(Database db) { try { return PipeStore.GetText(db, HomeMark) == "1"; } catch { return false; } }
    internal static void MarkHome(Database db) => PipeStore.SetText(db, HomeMark, "1");
    // ★[JACK 1210 «선 하나에 10초» · 독립 검토 ③] 한글을 «\유니코드번호» 6자로 풀어 쓰지 않는다 — 관마다 붙은 원본 속성(«DBF:관재질» …)의 키 · 값 · 레이어 이름이 최대 6배로 불어
    //   관 3만 개의 관 자료가 수천만 자였다(읽기 · 쓰기 · 도면 저장이 모두 그 길이에 비례). 기본 다국어 판의 글자는 그대로 · 그 밖(이모지 등)과 제어 글자는 전처럼 풀어 씀
    //   (250자 조각 저장에서 짝 글자가 갈리지 않게). 옛 자료(풀어 쓴 것)도 그대로 읽힌다.
    private static readonly JsonSerializerOptions Opt = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    // ★[JACK 1210 «선 하나에 10초» · 독립 검토 ①] 한 명령 안에서 «방금 저장한 관 자료»를 곧바로 다시 읽던 것(새 선 받기 → 보내기)을 건네받기로 —
    //   새 선 받기가 저장한 그 자료를 보내기가 그대로 쓴다(관 3만 개의 글 풀기 + 도면 객체 3만 개 다시 읽기 한 번이 빠짐).
    //   건넨 뒤 도면의 글을 누가 한 번이라도 적었으면(PipeStore.TextVer) 안 받고 전처럼 읽는다 · 한 번 받으면 비운다.
    //   건넨 지 3초가 넘었어도 안 받는다(같은 명령의 바로 다음 걸음만 — 그사이 사람이 도면 선을 고쳤을 수 있다).
    // ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (다)] 새 선 받기는 이제 저장하지 않고 «새 관을 더한 저장 전 자료»를 건넨다 — 보내기의 저장 한 번에 함께 들어감
    //   (저장 · 되돌리기는 EpaDockLink.Prepare 가 맡음). 못 받으면 null — 부르는 쪽이 이어 쓸 자료 · 읽기를 고른다.
    private static (IntPtr Db, long Ver, HydroProject P, DateTime At)? _hand;
    internal static void Hand(Database db, HydroProject p) => _hand = (db.UnmanagedObject, PipeStore.TextVer, p, DateTime.UtcNow);
    internal static HydroProject? Handed(Database db)
    {
        var h = _hand; _hand = null;
        return h is { } x && x.Db == db.UnmanagedObject && x.Ver == PipeStore.TextVer && x.P.LoadFail.Length == 0 && (DateTime.UtcNow - x.At).TotalSeconds < 3 ? x.P : null;
    }
    /// <summary>시험용 — 이 글이 있으면 관 자료 저장을 그 까닭으로 실패시킨다(저장 실패 때 새 선이 되돌아가는지 재려고). 실사용에서는 늘 null.</summary>
    internal static string? SaveFailForTest;

    /// <param name="saveSynced">도면 객체를 다시 읽어 바뀐 것이 있으면 바로 저장한다. 부르는 쪽이 곧이어 저장하면 false(큰 관망에서 저장을 두 번 하지 않게 — EpaDockLink.Prepare).</param>
    internal static HydroProject Load(Database db, bool saveSynced = true)
    {
        // ★[중간 점검 1209 독립 검토 13] 도면 사전을 잠깐 못 읽은 것(잠금 등)과 원문이 이 판에서 못 읽는 꼴인 것을 나눈다
        //   — 전에는 둘 다 «판을 맞춘 뒤 다시 여십시오» 였고, 사전을 못 읽은 때는 원문 보관도 비었다. 어느 쪽이든 저장은 거절(빈 자료로 덮지 않게).
        string json;
        try { json = PipeStore.GetText(db, Key); }
        catch (System.Exception ex)
        {
            var nope = ToCmd(new HydroProject());
            if (IsHome(db)) nope.IncludeRoutes = false;
            nope.LoadFail = "도면에서 관망 자료를 못 꺼냄(" + ex.Message + ") — 이번에는 저장하지 않음. 도면을 닫았다가 다시 여십시오";
            PipeLog.Line("[관망] " + nope.LoadFail);
            TellLoadFail(db, nope.LoadFail, again: true);
            return nope;
        }
        try
        {
            if (json.Length > 0)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var p = JsonSerializer.Deserialize<HydroProject>(json, Opt) ?? new HydroProject();
                long tJson = clock.ElapsedMilliseconds; clock.Restart();
                try { int n = SyncFromDrawing(db, p); if (n > 0 && saveSynced) Save(db, p); } catch (System.Exception ex) { PipeLog.Line("[관망] 도면 객체 다시 읽기 — " + ex.Message); }
                ToCmd(p);
                p.RoadAreas = LoadRoadAreas(db);
                p.Buildings = LoadBuildings(db);
                p.Forests = ForestFetch.Load(db);
                if (IsHome(db)) p.IncludeRoutes = false;      // 홈 EPANET 도면 — 설계의 신설 노선을 안 받는다
                long tSync = clock.ElapsedMilliseconds; clock.Restart();
                EpaUndo.Loaded(db, p);      // 되돌리기의 출발점
                if (tJson + tSync + clock.ElapsedMilliseconds >= 300)
                    PipeLog.Line($"[관망] 읽기 — 글 {json.Length:N0}자 · 글 풀기 {tJson} ms · 도면 객체 다시 읽기 {tSync} ms · 모드 되돌리기 출발점 {clock.ElapsedMilliseconds} ms · 관 {p.Pipes.Count:N0}");
                return p;
            }
        }
        catch (System.Exception ex)
        {
            // ★[중간 점검 1209 W1] 못 읽은 자료를 빈 자료로 돌려주면 다음 Save 가 원문을 덮었다 → 원문을 다른 열쇠에 남기고 «읽기 실패» 표시(Save 거절) · 사용자에게 알림
            var bad = ToCmd(new HydroProject());
            if (IsHome(db)) bad.IncludeRoutes = false;
            string kept = KeepUnreadable(db, json);
            bad.LoadFail = "저장된 관망 자료 읽기 실패(" + ex.Message + ")" + (kept.Length > 0 ? " · 원문 보관 열쇠 «" + kept + "»" : "") + " — 이 도면의 관망 자료는 저장하지 않음(빈 자료로 덮지 않게)";
            bad.LoadKept = kept;
            PipeLog.Line("[관망] " + bad.LoadFail);
            TellLoadFail(db, bad.LoadFail, again: false);
            return bad;
        }
        var fresh = ToCmd(new HydroProject());
        if (IsHome(db)) fresh.IncludeRoutes = false;
        return fresh;
    }

    /// <summary>
    /// ★[중간 점검 1209 W1 · 독립 검토 12] 못 읽은 원문을 «HYDRO_읽기실패_원문지문 8자» 열쇠에 그대로 남긴다.
    /// 전에는 열쇠가 날짜라 못 읽는 도면을 여는 날마다 원문이 한 벌씩 더 쌓이고, 같은 날 원문이 다르면 Load 마다(초 단위) 새 열쇠가 생겼다
    /// → 같은 원문은 몇 번을 열어도 한 벌만 남는다. 돌려줌 = 남긴 열쇠(못 남겼으면 ""). 원래 열쇠는 Save 거절로 그대로 남는다.
    /// </summary>
    private static string KeepUnreadable(Database db, string json)
    {
        try
        {
            if (json.Length == 0) return "";
            byte[] h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json));
            string key = Key + "_읽기실패_" + Convert.ToHexString(h, 0, 4);
            if (PipeStore.GetText(db, key) == json) return key;
            PipeStore.SetText(db, key, json);
            PipeLog.Line("[관망] 못 읽은 원문을 «" + key + "» 에 보관(" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " · " + json.Length.ToString("N0", CultureInfo.InvariantCulture) + "자)");
            return key;
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 못 읽은 원문 보관 실패(원래 열쇠에는 그대로 남음) — " + ex.Message); return ""; }
    }

    private static readonly HashSet<IntPtr> _loadFailSaid = new();
    /// <summary>작성기는 읽기 실패를 스스로 묻는다(새로 시작 / 보기만) — 그동안 Load 의 경고 창을 끔(창 둘이 잇달아 뜨지 않게).</summary>
    [ThreadStatic] internal static bool QuietLoadFail;

    /// <summary>★[중간 점검 1209 W1] 읽기 실패를 명령줄에 · 도면마다 이번 실행에서 한 번은 경고 창으로(작성기 · 연동 · EPANET 모드가 모두 이 Load 를 거침).</summary>
    private static void TellLoadFail(Database db, string text, bool again)
    {
        try
        {
            foreach (Autodesk.AutoCAD.ApplicationServices.Document d in Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager)
                if (d.Database.UnmanagedObject == db.UnmanagedObject) { d.Editor.WriteMessage("\n[DH 관로] " + text + "\n"); break; }
            if (!PipeLog.Headless && !QuietLoadFail && _loadFailSaid.Add(db.UnmanagedObject)) Autodesk.AutoCAD.ApplicationServices.Application.ShowAlertDialog("[DH 관로] " + text + (again ? "" : "\n\n원문은 도면에 그대로 있습니다. 판을 맞춘 뒤 다시 여십시오."));
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>★[검토 1206 H2] 저장된 관 자료 그대로 — 도면 다시 읽기 · 되돌리기 출발점 없음(연동의 닿음 찾기가 아직 안 보낸 관을 볼 때 · 자료를 안 고침).</summary>
    internal static HydroProject Peek(Database db)
    {
        try { string json = PipeStore.GetText(db, Key); if (json.Length > 0) return JsonSerializer.Deserialize<HydroProject>(json, Opt) ?? new HydroProject(); }
        catch (System.Exception ex)
        {
            PipeLog.Line("[관망] 저장된 자료 못 읽음(연동 닿음 찾기 — 보낸 관망만 봄) — " + ex.Message);
            return new HydroProject { LoadFail = "저장된 관망 자료 읽기 실패(" + ex.Message + ")" };      // ★[중간 점검 1209 W1] 혹시 저장으로 이어져도 거절되게(Load 와 같은 원리)
        }
        return new HydroProject();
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
                try { b = pl.GetBulgeAt(i); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
    internal static void MoveAttached(HydroProject p, List<(P2 From, P2 To)> moves)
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
        // 절점에 넣은 값(표고 · 수요)의 자리 지문도 새 자리로 — 이름표만 옮기면 값이 옛 자리 지문 때문에 «주인 잃은 값»이 됐다(검토 1205 낮음 — 펌프 흡입 · 토출 절점 표고)
        foreach (var e in p.Edits.Nodes.Values)
            if (e.At.Length > 0 && HydroEdits.ParseAt(e.At) is { Count: 1 } na && To(new P2(na[0].X, na[0].Y)) is P2 nv) e.At = HydroEdits.AtText((nv.X, nv.Y));
    }

    /// <summary>
    /// ★[JACK 1203 «관망해석 모드에서 나가서 도면에서 가져왔던 객체를 수정하고 다시 관망해석을 눌러도 변경된 게 반영이 안 됨»]
    /// 도면에서 가져온 관(Source «DWG:핸들»)을 도면의 지금 모양과 견준다 — 가져올 때 적어 둔 지문과 다르면 그 객체의 관(보정으로 나뉜 조각 포함)을
    /// 지금 모양의 관 하나로 바꾸고(구경 · 속성은 지킴 · 수리 길이 Len 은 비움 = 새 선 길이), 객체가 지워졌으면 관도 뺀다. 안 바뀐 객체의 관(보정한 것 포함)은 그대로.
    /// 밸브 · 펌프가 든 선은 토막을 새 모양 위에 다시 놓는다(<see cref="Relay"/>) — 못 놓으면 관만 하나로(Len 비움) · 밸브 · 펌프는 그대로 두고 알린다.
    /// 0.66 까지 적은 지문은 한 번 이어받는다(Adopt). 돌려주는 값 = 고친 객체 수(지문만 새로 적은 것 포함 — 저장할 것).
    /// </summary>
    internal static int SyncFromDrawing(Database db, HydroProject p)
    {
        // ★[JACK 1206 «캐드에서 객체를 다지워도 관망해석엔 펌프랑 밸브가 남아있어»] 선마다 모든 토막(관 · 밸브 · 펌프)을 묶는다 —
        //   전: 관 토막만 묶어 선이 지워지면 관만 빠지고 그 선 위 밸브 · 펌프 토막(같은 원본)은 홀로 남았다 · 밸브 · 펌프만 남은 원본은 아예 안 봤다
        var groups = p.Pipes.Where(q => q.Source.StartsWith("DWG:", StringComparison.Ordinal)).GroupBy(q => q.Source).ToList();
        if (groups.Count == 0) return 0;
        int changed = 0, gone = 0, resig = 0, reshaped = 0, relaid = 0;
        var moves = new List<(P2 From, P2 To)>();
        ILookup<string, RawPipe>? bySrc = null;      // 같은 선의 모든 토막(밸브 · 펌프 포함) — 선마다 관 전체를 훑지 않게 한 번만
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        foreach (var g in groups)
        {
            var all0 = g.ToList();
            var list = all0.Where(q => q.Kind.Length == 0).ToList();
            ObjectId id = ObjectId.Null;
            try { id = CivilUtil.FromHandle(db, g.Key[4..]); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            Entity? ent = null;
            try { if (!id.IsNull && !id.IsErased) ent = tr.GetObject(id, OpenMode.ForRead) as Entity; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (ent == null) { foreach (var q in all0) p.Pipes.Remove(q); gone++; continue; }
            if (list.Count == 0) continue;      // 선은 있고 그 위엔 밸브 · 펌프 토막만 — 맞출 관 모양이 없음(그대로)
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
            // ★[검토 1205 보통 — ADDON] 밸브 · 펌프가 든 선 = 토막(관 · 밸브 · 펌프)을 새 모양 위에 다시 놓는다(전: 관만 하나로 · 앞 토막 비율 길이가 남고 밸브는 옛 자리에 떠 있었다)
            bySrc ??= p.Pipes.Where(q => q.Source.StartsWith("DWG:", StringComparison.Ordinal)).ToLookup(q => q.Source);
            var all = bySrc[g.Key].ToList();
            if (all.Any(q => q.Kind.Length > 0))
            {
                string why = Relay(p, all, pts, sig, ent.Layer, moves);
                if (why.Length == 0) { relaid++; changed++; continue; }
                PipeLog.Line($"[관망] 밸브 · 펌프를 새 선 위에 못 놓음 — 다시 넣을 것 · 선 {g.Key[4..]} · {why}");
                lock (_syncNotes) _syncNotes.Add($"밸브 · 펌프를 새 선 위에 못 놓음(선 {g.Key[4..]} · {why}) — 다시 넣을 것");
            }
            // 토막 여럿(밸브 곁 · 보정 조각)을 하나로 묶으면 남는 토막에 넣은 길이는 그 토막에만 맞던 값 → 지운다(관경 등은 남김 · 검토 1205 보통:
            //   지문만 새 끝으로 옮기면 앞 관에 넣은 70 m 가 선 전체 길이가 됐다)
            bool merged = list.Count > 1 || all.Any(q => q.Kind.Length > 0);
            // 관 하나로 — 수리 길이(Len)는 비운다: 도면 선의 Len 은 옛 모양에서 나눠 가진 값뿐(밸브 곁 · 보정 조각 — 가져올 때는 없음) → 새 선 길이를 따른다
            var keep = list[0];
            foreach (var q in list.Skip(1)) p.Pipes.Remove(q);
            var was = keep.Pts;
            keep.Pts = pts; keep.Len = null; keep.Props[SigKey] = sig; keep.Props.Remove(ChordKey); keep.Label = ent.Layer;
            ReAt(p, keep, was, merged);
            changed++;
        }
        tr.Commit();
        MoveAttached(p, moves);
        if (changed + gone > 0) PipeLog.Line($"[관망] 도면 객체 다시 읽음 — 바뀐 것 {changed} · 지워진 것 {gone}" + (relaid > 0 ? $" · 밸브 · 펌프를 새 모양 위에 다시 놓은 선 {relaid}" : ""));
        if (resig + reshaped > 0)
            PipeLog.Line($"[관망] 0.66 까지 가져온 선 이어받음 — 지문만 새로 {resig} · 참 모양으로 고침(호 · 거울 복사 · 스플라인 — 관 길이 바뀜) {reshaped} · 토막 · 넣은 값 그대로");
        return changed + gone + resig + reshaped;
    }

    /// <summary>
    /// ★[검토 1205 보통 — EPANET 에서 관 위에 밸브 · 펌프(ADDON)] 밸브 · 펌프가 든 설계 평면선이 바뀌었을 때 그 선의 토막(관 · 밸브 · 펌프)을 새 모양 위에 다시 놓는다.
    ///  ① 옛 토막을 차례대로 잇는다(나누기는 방향을 지킨다 · 거꾸로 놓인 토막도 받음) — 양 끝은 관 · 밸브 · 펌프끼리는 안 붙어야
    ///  ② 새 중심 = 옛 중심이 새 선에서 보정범위(Gap) 안이면 그 자리(끝만 늘림 · 다른 꼭짓점만 옮김) · 아니면 옛 비율 × 새 길이(통째로 옮김) ·
    ///     벌림(밸브 · 펌프 길이)은 그대로 · 선 끝과 이웃에서 InsertOnPipe 의 가장 짧은 관 토막만큼 떨어져야 — 아니면 못 놓음(벌림을 줄이지 않음)
    ///  ③ 토막 객체를 차례대로 다시 쓴다(고유 번호 → EPANET 이름 · 넣은 값 그대로) · 밸브 사이 관 토막이 여럿이면(옛 보정 조각) 첫째만 · 나머지는 뺀다 ·
    ///     관 토막 Len = 이웃 밸브 · 펌프 중심 사이(첫 토막은 0 부터 · 끝 토막은 새 길이까지 — 합 = 새 선 길이 · InsertOnPipe 의 규칙)
    ///  ④ 넣은 값의 자리 지문(ReAt) · 밸브 · 펌프 끝의 절점 이름표(moves → MoveAttached)도 새 자리로.
    /// ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지»] 선 끝(또는 시작)에 붙은 밸브 · 펌프 = 도킹의 관 위 넣기가 그 자리에서 설계 평면선을 자른 것 —
    ///   선을 고쳐도 그 끝(시작)에 붙어 간다(벌림 그대로) · 곁 관의 수리 길이는 밸브 · 펌프를 지나 선 끝(시작)까지 잰다(벌림을 빼지 않음). 가운데 밸브 · 펌프는 위 규칙 그대로.
    /// 돌려줌 = 못 놓은 까닭(놓았으면 ""). 못 놓으면 아무것도 안 바꾼다.
    /// </summary>
    private static string Relay(HydroProject p, List<RawPipe> all, List<P2> pts, string sig, string layer, List<(P2 From, P2 To)> moves)
    {
        double tol = Math.Max(p.Options.Tol, 1e-6);
        bool Near(P2 a, P2 b) => RawPipe.DistPublic(a, b) <= tol;
        // ① 차례대로(Rev = 줄 방향과 거꾸로 놓인 토막)
        var left = all.ToList();
        if (left.Any(q => q.Pts.Count < 2)) return "점이 모자란 토막";
        var seq = new List<(RawPipe Q, bool Rev)> { (left[0], false) };
        left.RemoveAt(0);
        P2 Start() => seq[0].Rev ? seq[0].Q.Pts[^1] : seq[0].Q.Pts[0];
        P2 End() => seq[^1].Rev ? seq[^1].Q.Pts[0] : seq[^1].Q.Pts[^1];
        for (bool grew = true; grew;)
        {
            grew = false;
            for (int i = 0; i < left.Count; i++)
            {
                var q = left[i];
                if (Near(q.Pts[0], End())) seq.Add((q, false));
                else if (Near(q.Pts[^1], End())) seq.Add((q, true));
                else if (Near(q.Pts[^1], Start())) seq.Insert(0, (q, false));
                else if (Near(q.Pts[0], Start())) seq.Insert(0, (q, true));
                else continue;
                left.RemoveAt(i); grew = true; break;
            }
        }
        if (left.Count > 0) return "옛 토막이 한 줄로 안 이어짐";
        if (seq.All(s => s.Q.Kind.Length > 0)) return "관 토막 없음";
        for (int i = 1; i < seq.Count; i++) if (seq[i].Q.Kind.Length > 0 && seq[i - 1].Q.Kind.Length > 0) return "밸브 · 펌프끼리 붙어 있음";
        // ★[JACK 1205] 줄의 처음 · 마지막 토막이 밸브 · 펌프 = 선 시작 · 끝에 붙은 것(옛 토막의 줄 끝 = 옛 선의 끝)
        bool atStart = seq[0].Q.Kind.Length > 0, atEnd = seq[^1].Q.Kind.Length > 0;
        // ② 새 중심 — 선을 뒤집었으면(REVERSE) 옛 방향으로 보고 놓는다(토막 · 밸브의 방향 그대로)
        var work = pts;
        P2 s0 = Start(), e0 = End();
        if (RawPipe.DistPublic(e0, pts[0]) + RawPipe.DistPublic(s0, pts[^1]) < RawPipe.DistPublic(s0, pts[0]) + RawPipe.DistPublic(e0, pts[^1])) { work = pts.ToList(); work.Reverse(); }
        var line = new RawPipe { Pts = work };
        double oldLen = seq.Sum(s => s.Q.Length), newLen = line.Length;
        if (oldLen <= 1e-9 || newLen <= 1e-9) return "길이 0";
        (double D, double St) Project(P2 a)
        {
            double bd = double.MaxValue, bs = 0, acc = 0;
            for (int k = 0; k + 1 < work.Count; k++)
            {
                double vx = work[k + 1].X - work[k].X, vy = work[k + 1].Y - work[k].Y, l2 = vx * vx + vy * vy, l = Math.Sqrt(l2);
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((a.X - work[k].X) * vx + (a.Y - work[k].Y) * vy) / l2, 0, 1);
                double d = RawPipe.DistPublic(new P2(work[k].X + vx * t, work[k].Y + vy * t), a);
                if (d < bd) { bd = d; bs = acc + l * t; }
                acc += l;
            }
            return (bd, bs);
        }
        double minRun = FixedGap(p.Options) / 2;      // InsertOnPipe 의 가장 짧은 관 토막(최소 벌림의 절반)
        double reach = Math.Max(p.Options.Gap, tol);
        // 선 시작 · 끝에 붙은 밸브 · 펌프가 차지하는 길이 — 가운데 밸브 · 펌프는 그 안쪽에만
        double startLen = atStart ? seq[0].Q.Length : 0, endLen = atEnd ? seq[^1].Q.Length : 0;
        if (startLen + endLen + minRun > newLen + 1e-9) return $"새 선({newLen:0.###} m)이 선 끝의 밸브 · 펌프({startLen + endLen:0.###} m)를 못 담음";
        var slots = new List<(double A, double B, double C)>();
        double sta = 0, prev = 0;
        for (int k = 0; k < seq.Count; k++)
        {
            var q = seq[k].Q;
            double l = q.Length;
            if (q.Kind.Length > 0)
            {
                if (k == 0) { slots.Add((0, l, 0)); prev = l; }      // 시작에 붙음 — 곁 관의 길이는 선 시작부터(중심 = 0)
                else if (k == seq.Count - 1)
                {
                    if (newLen - l < prev + minRun - 1e-9) return "밸브 · 펌프 사이가 겹침";
                    slots.Add((newLen - l, newLen, newLen));      // 끝에 붙음 — 곁 관의 길이는 선 끝까지(중심 = 새 길이)
                }
                else
                {
                    double h = l / 2;
                    var (d, st) = Project(NetRepair.PointAt(q, 0.5));
                    double c = d <= reach ? st : (sta + h) / oldLen * newLen;
                    double lo = startLen + h + minRun, hi = newLen - endLen - h - minRun;
                    if (hi < lo) return $"새 선({newLen:0.###} m)이 {(q.Kind == "Pump" ? "펌프" : "밸브")}({l:0.###} m)를 못 담음";
                    c = Math.Clamp(c, lo, hi);
                    if (c - h < prev + minRun - 1e-9) return "밸브 · 펌프 사이가 겹침";
                    slots.Add((c - h, c + h, c));
                    prev = c + h;
                }
            }
            sta += l;
        }
        // ③ 토막을 차례대로 다시 쓴다
        List<P2> Sub(double a, double b, bool rev)
        {
            var r = new List<P2> { NetRepair.PointAt(line, a / newLen) };
            double acc = 0;
            for (int k = 0; k + 2 < work.Count; k++)
            {
                acc += RawPipe.DistPublic(work[k], work[k + 1]);
                if (acc > a + 1e-9 && acc < b - 1e-9) r.Add(work[k + 1]);
            }
            r.Add(NetRepair.PointAt(line, b / newLen));
            if (rev) r.Reverse();
            return r;
        }
        void Put(RawPipe q, bool rev, double a, double b)
        {
            var was = q.Pts;
            q.Pts = Sub(a, b, rev);
            ReAt(p, q, was);
            if (q.Kind.Length == 0) return;
            if (RawPipe.DistPublic(was[0], q.Pts[0]) > 1e-9) moves.Add((was[0], q.Pts[0]));
            if (RawPipe.DistPublic(was[^1], q.Pts[^1]) > 1e-9) moves.Add((was[^1], q.Pts[^1]));
        }
        RawPipe? run = null; bool runRev = false;
        double runFrom = 0, cFrom = 0;
        void Close(double to, double cTo)
        {
            if (run == null) return;      // 선 시작에 붙은 밸브 · 펌프 앞 · 선 끝에 붙은 것 뒤 = 관 토막 없음
            Put(run, runRev, runFrom, to);
            run.Len = cTo - cFrom; run.Props[SigKey] = sig; run.Props.Remove(ChordKey); run.Label = layer;
        }
        int vi = 0;
        foreach (var (q, rev) in seq)
        {
            if (q.Kind.Length == 0) { if (run == null) { run = q; runRev = rev; } else p.Pipes.Remove(q); continue; }
            var (a, b, c) = slots[vi++];
            Close(a, c);
            Put(q, rev, a, b);
            runFrom = b; cFrom = c; run = null;
        }
        Close(newLen, newLen);
        return "";
    }

    /// <summary>토막의 양 끝이 바뀌었으면 그 토막에 넣은 값의 자리 지문(At)을 새 양 끝으로 — «주인 잃은 값»이 안 되게(EpaDockLink.AddOn 의 앞 토막과 같은 방식).</summary>
    private static void ReAt(HydroProject p, RawPipe q, List<P2> was, bool dropLen = false)
    {
        if (q.Uid.Length == 0 || q.Pts.Count < 2) return;
        if (was.Count >= 2 && RawPipe.DistPublic(was[0], q.Pts[0]) <= 1e-9 && RawPipe.DistPublic(was[^1], q.Pts[^1]) <= 1e-9) return;
        string name = p.Names.Of("P" + q.Uid);
        if (p.Edits.Pipes.TryGetValue(name, out var e) && e.At.Length > 0)
        {
            e.At = HydroEdits.AtText((q.Pts[0].X, q.Pts[0].Y), (q.Pts[^1].X, q.Pts[^1].Y));
            if (dropLen && e.Length is double l)
            {
                e.Length = null;
                PipeLog.Line($"[관망] 관 {name} — 토막을 하나로 묶어 그 토막에 넣은 길이 {l:0.###} m 를 뺌(새 선 길이를 따름)");
                lock (_syncNotes) _syncNotes.Add($"관 {name} 에 넣은 길이 {l:0.###} m 뺌(토막을 하나로 묶음 — 새 선 길이)");
            }
        }
    }

    private static readonly List<string> _syncNotes = new();
    /// <summary>도면 객체 다시 읽기에서 사람이 알아야 할 것(밸브를 못 다시 놓음 · 넣은 길이를 뺌) — 꺼내면 비운다(연동 보내기 요약 · 상태 띠에).</summary>
    internal static string TakeSyncNotes() { lock (_syncNotes) { string s = string.Join(" · ", _syncNotes); _syncNotes.Clear(); return s; } }

    /// <summary>
    /// ★[JACK 1203 «밸브나 펌프 버튼을 눌러서 관로 위에 추가하면 자동으로 관이 앞뒤로 잘리면서 추가 · 이 길이 때문에 원래 관 길이가 공제되면 안 돼» ·
    ///   JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 · 끊어진 관은 자동으로 길이 조정»]
    /// 저장된 관(stored 의 index 번)을 at 자리에서 둘로 나누고 그 사이에 밸브 · 펌프(선 꼴)를 넣는다 — 캐드 EPANET 모드(DHEPAADD)와 도킹 연동(ADDON)이 같이 쓴다.
    ///  · 벌림(새 두 절점 사이) = want 를 max(0.1 m, 4·오차범위) ~ 관 길이의 1/3 로 · 관이 최소 벌림의 4배보다 짧으면 못 넣음
    ///  · 양쪽 관의 수리 길이 = 넣기 전 길이(고친 길이가 있으면 그것)를 자리 비율로 나눈 값(합이 넣기 전과 같다)
    ///  · 처음 값: 밸브 PRV · 0 / 펌프 Speed 1 · Open · 고친 값(관경 · 조도 …)은 뒤 토막도 물려받는다
    /// 돌려줌 = 못 넣은 까닭(넣었으면 ""). 넣으면 앞 토막 = stored.Pipes[index] · 밸브 · 펌프 = [^2] · 뒤 토막 = [^1].
    /// 둘째 나누기가 실패하면 첫째 나눔은 stored 에 남는다(DHEPAADD 의 전부터의 동작 그대로 — 도킹은 저장하지 않고 버린다).
    /// </summary>
    /// <param name="kind">"Valve" · "Pump".</param>
    /// <param name="want">바라는 벌림(m) — DHEPAADD = 화면의 절점 반지름 8배(화면 없으면 0) · 도킹 = EPANET 화면 16 px.</param>
    /// <param name="linkNames">지금 쓰는 선 이름들 — 뒤 토막에 넣은 값을 붙일 이름을 지을 때(고친 값이 있을 때만 부른다).</param>
    internal static string InsertOnPipe(HydroProject p, RawNet stored, int index, P2 at, string kind, double want, Func<ISet<string>> linkNames)
    {
        var pipe = stored.Pipes[index];
        if (pipe.Kind.Length > 0) return "밸브 · 펌프 위에는 못 넣음";
        double gapMin = FixedGap(p.Options);      // ★[검토 1203] 오차범위가 크면 벌림도 키운다 — 둘째 나누기가 실패해 반쯤 나뉜 채 저장되지 않게
        double geo = pipe.Length, sq = 0, run = 0, bestD = double.MaxValue;
        for (int k = 0; k + 1 < pipe.Pts.Count; k++)
        {
            double seg = RawPipe.DistPublic(pipe.Pts[k], pipe.Pts[k + 1]);
            double vx = pipe.Pts[k + 1].X - pipe.Pts[k].X, vy = pipe.Pts[k + 1].Y - pipe.Pts[k].Y;
            double t = seg < 1e-9 ? 0 : Math.Clamp(((at.X - pipe.Pts[k].X) * vx + (at.Y - pipe.Pts[k].Y) * vy) / (seg * seg), 0, 1);
            double dq = RawPipe.DistPublic(new P2(pipe.Pts[k].X + vx * t, pipe.Pts[k].Y + vy * t), at);
            if (dq < bestD) { bestD = dq; sq = run + seg * t; }
            run += seg;
        }
        if (geo < 4 * gapMin) return "관이 너무 짧음";
        double gap = Math.Max(gapMin, Math.Min(want, geo / 3));
        sq = Math.Clamp(sq, gap, geo - gap);
        P2 Along(double st)
        {
            double acc = 0;
            for (int k = 0; k + 1 < pipe.Pts.Count; k++)
            {
                double seg = RawPipe.DistPublic(pipe.Pts[k], pipe.Pts[k + 1]);
                if (acc + seg >= st - 1e-9 && seg > 1e-9) { double t = Math.Clamp((st - acc) / seg, 0, 1); return new P2(pipe.Pts[k].X + (pipe.Pts[k + 1].X - pipe.Pts[k].X) * t, pipe.Pts[k].Y + (pipe.Pts[k + 1].Y - pipe.Pts[k].Y) * t); }
                acc += seg;
            }
            return pipe.Pts[^1];
        }
        string oldId = p.Names.Of("P" + pipe.Uid);
        var oldEdit = p.Edits.Pipes.TryGetValue(oldId, out var oe) ? oe : null;
        double total = oldEdit?.Length is double el && el > 0 ? el : pipe.HydLength;
        P2 a = Along(sq - gap / 2), b = Along(sq + gap / 2);
        if (!NetRepair.SplitAt(stored, index, a, p.Options.Tol)) return "그 자리에서 관을 못 나눔";
        int mi = stored.Pipes.Count - 1;
        if (!NetRepair.SplitAt(stored, mi, b, p.Options.Tol)) return "그 자리에서 관을 못 나눔";
        var head = stored.Pipes[index]; var mid = stored.Pipes[mi]; var far = stored.Pipes[^1];
        head.Len = total * sq / geo; far.Len = total * (1 - sq / geo);
        AsSpecial(mid, kind);
        // 넣은 값: 길이는 위에서 나눠 가졌다 · 관경 · 조도 등은 뒤 토막도 물려받는다
        InheritEdit(p, oldEdit, far, linkNames);
        return "";
    }

    /// <summary>
    /// ★[JACK 1205 «밸브랑 펌프가 나눠졌을 때 차지하는 픽셀을 동일하게 · 이 차지하는 길이 때문에 원래 관 길이가 공제되지 않도록»]
    /// 밸브 · 펌프의 길이(벌림) 하나 — 도킹 연동은 EPANET 이 보낸 벌림(화면 px)을 쓰지 않고 늘 이 값(EPANET 이 기호를 같은 px 로 그림). 가장 짧은 관 토막 = 이것의 절반.
    /// </summary>
    internal static double FixedGap(RepairOptions o) => Math.Max(0.1, 4 * o.Tol);

    /// <summary>밸브 · 펌프의 처음 값(밸브 PRV · 0 / 펌프 Speed 1 · Open · 관경이 없으면 300) — 캐드 EPANET 모드 · 도킹 연동이 같이 쓴다.</summary>
    private static void AsSpecial(RawPipe mid, string kind)
    {
        mid.Len = null; mid.Kind = kind; mid.Parent = ""; mid.Label = ""; mid.ZFrom = null; mid.ZTo = null;
        if (mid.DiaMm < 1) mid.DiaMm = 300;
        mid.Props = kind == "Valve" ? new() { ["Type"] = "PRV", ["Setting"] = "0", ["Status"] = "None" } : new() { ["Curve"] = "", ["Power"] = "", ["Speed"] = "1", ["Status"] = "Open" };
    }

    /// <summary>나눈 관의 넣은 값 — 길이는 나눠 가졌으니 비움 · 관경 · 조도 · 상태 · 설명 · 꼬리표는 뒤 토막(새 이름)도 물려받는다. 돌려줌 = 뒤 토막의 값(없으면 null).</summary>
    private static HydroEdits.PipeEdit? InheritEdit(HydroProject p, HydroEdits.PipeEdit? oldEdit, RawPipe far, Func<ISet<string>> linkNames)
    {
        if (oldEdit == null) return null;
        oldEdit.Length = null;
        var fe = new HydroEdits.PipeEdit { DiaMm = oldEdit.DiaMm, Rough = oldEdit.Rough, Loss = null, Status = oldEdit.Status, Description = oldEdit.Description, Tag = oldEdit.Tag };
        p.Edits.Pipes[p.Names.Ensure("P" + far.Uid, 3, linkNames())] = fe;
        return fe;
    }

    /// <summary>
    /// ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지» · «밸브와 펌프 절점은 캐드상에 없는 객체이니 그냥 관만 나눠져야됨» ·
    ///   «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할»]
    /// 도킹 연동의 관 나누기(EPANET 이 관 위에 찍은 펌프 · 밸브 · 절점 · 분기 자리 자르기 — EpaDockLink 가 그 자리에서 설계 평면선도 자른다):
    /// 저장된 관(stored 의 index 번)을 at 에 가장 가까운 관 위의 점 P 에서 둘로.
    ///  · 앞 토막 = [시작 .. P](이름 · 고유 번호 그대로) · 뒤 토막 = [P .. 끝](새 번호 · 넣은 값은 길이 빼고 물려받음 — InsertOnPipe 와 같음 · 원본 속성도 같게)
    ///  · 밸브 · 펌프(kind)면 앞 토막의 끝에 붙인다: 앞 = [시작 .. P − 벌림] · 밸브/펌프 = [P − 벌림 .. P] — P 에서 선을 자르면 원래 선의 끝에 놓이고 뒤 관(새 선)의 시작과 만난다
    ///  · 수리 길이: 앞 = 전체 × (P 자리 비율) — 벌림을 빼지 않는다 · 뒤 = 전체 × 나머지 비율(합 = 나누기 전) · 그 값이 토막 모양 길이와 같으면 비움(null — 모양을 따름)
    ///  · 밸브 · 펌프는 P 를 관 끝에서 (벌림 + 가장 짧은 관 토막) 안으로 옮김 · 절점은 관 끝(이미 절점)에서 오차범위 안이면 못 나눔
    ///  · 넣은 값에 자리 지문이 있으면 앞 · 뒤 토막의 새 양 끝으로(뒤 토막 값의 원본 = 옛 원본 — 선을 자르면 부르는 쪽이 새 원본으로)
    /// 돌려줌 = 못 나눈 까닭(나눴으면 ""). 앞 = stored.Pipes[index] · far = 뒤 토막 · mid = 밸브 · 펌프(절점이면 null) · cut = P.
    /// 못 나누면(첫 나누기 전) stored 를 안 바꾼다 — 둘째 나누기가 실패하면 첫 나눔이 남으므로 부르는 쪽은 저장하지 않고 버린다.
    /// </summary>
    /// <param name="kind">"" = 절점(관만 둘로) · "Valve" · "Pump".</param>
    /// <param name="unsplit">★[검토 1205 F8] 원본 속성의 길이 칸 가운데 숫자로 못 읽어 못 나눈 수(SplitProps — 두 토막 모두 원래 값 · 부르는 쪽이 알림).</param>
    internal static string SplitOnPipe(HydroProject p, RawNet stored, int index, P2 at, string kind, Func<ISet<string>> linkNames, out RawPipe? far, out RawPipe? mid, out P2 cut, out int unsplit)
    {
        far = null; mid = null; cut = at; unsplit = 0;
        var pipe = stored.Pipes[index];
        if (pipe.Kind.Length > 0) return "밸브 · 펌프 위에는 못 넣음";
        double geo = pipe.Length;
        if (pipe.Pts.Count < 2 || geo <= 1e-9) return "길이 0 인 관";
        double tol = Math.Max(p.Options.Tol, 1e-6), gap = FixedGap(p.Options), minRun = gap / 2;
        double sq = 0, run = 0, bestD = double.MaxValue;
        for (int k = 0; k + 1 < pipe.Pts.Count; k++)
        {
            double seg = RawPipe.DistPublic(pipe.Pts[k], pipe.Pts[k + 1]);
            double vx = pipe.Pts[k + 1].X - pipe.Pts[k].X, vy = pipe.Pts[k + 1].Y - pipe.Pts[k].Y;
            double t = seg < 1e-9 ? 0 : Math.Clamp(((at.X - pipe.Pts[k].X) * vx + (at.Y - pipe.Pts[k].Y) * vy) / (seg * seg), 0, 1);
            double dq = RawPipe.DistPublic(new P2(pipe.Pts[k].X + vx * t, pipe.Pts[k].Y + vy * t), at);
            if (dq < bestD) { bestD = dq; sq = run + seg * t; }
            run += seg;
        }
        bool special = kind.Length > 0;
        if (special)
        {
            if (geo < 4 * gap) return "관이 너무 짧음";
            sq = Math.Clamp(sq, gap + minRun, geo - minRun);
        }
        else if (sq <= tol || sq >= geo - tol) return "관 끝(이미 절점) 곁 — 못 나눔";
        var P = NetRepair.PointAt(pipe, sq / geo);
        string oldId = p.Names.Of("P" + pipe.Uid);
        var oldEdit = p.Edits.Pipes.TryGetValue(oldId, out var oe) ? oe : null;
        double total = oldEdit?.Length is double el && el > 0 ? el : pipe.HydLength;
        if (!NetRepair.SplitAt(stored, index, P, p.Options.Tol)) return "그 자리에서 관을 못 나눔";
        var head = stored.Pipes[index];
        far = stored.Pipes[^1];
        unsplit = SplitProps(head, far, withSig: false);      // 원본 속성(OD 의 관경 · 관재질 …)도 같게(길이 칸은 비율로) · 모양 지문은 자른 뒤 부르는 쪽이
        if (special)
        {
            var a = NetRepair.PointAt(head, (head.Length - gap) / head.Length);
            if (!NetRepair.SplitAt(stored, index, a, p.Options.Tol)) return "그 자리에서 관을 못 나눔";
            mid = stored.Pipes[^1];
            AsSpecial(mid, kind);
        }
        double hl = total * sq / geo, fl = total * (1 - sq / geo);
        head.Len = !special && Math.Abs(hl - head.Length) <= 1e-6 ? null : hl;
        far.Len = Math.Abs(fl - far.Length) <= 1e-6 ? null : fl;
        var fe = InheritEdit(p, oldEdit, far, linkNames);
        if (oldEdit != null && oldEdit.At.Length > 0)
        {
            oldEdit.At = HydroEdits.AtText((head.Pts[0].X, head.Pts[0].Y), (head.Pts[^1].X, head.Pts[^1].Y));
            if (fe != null) { fe.At = HydroEdits.AtText((far.Pts[0].X, far.Pts[0].Y), (far.Pts[^1].X, far.Pts[^1].Y)); fe.Src = oldEdit.Src; }
        }
        cut = P;
        return "";
    }

    /// <param name="rethrow">저장 실패를 삼키지 않고 올린다 — 도면을 이미 고친 뒤 관 자료를 맞추는 길(분기 자리 캐드 선 자르기 — 검토 1205 보통 2: 반쯤 잘린 채 말없이 남지 않게).</param>
    internal static void Save(Database db, HydroProject p, bool rethrow = false)
    {
        try
        {
            // ★[중간 점검 1209 W1] 못 읽은 자료 대신 받은 빈 자료로 원문을 덮지 않는다(설계 평면선 연동보다 먼저) — rethrow 면 부르는 쪽에 올라가고 아니면 아래 catch 가 기록
            if (p.LoadFail.Length > 0) throw new InvalidOperationException("저장 거절 — " + p.LoadFail);
            if (SaveFailForTest is { } failWhy) throw new InvalidOperationException(failWhy);
            // ★[JACK 1204 «신설관 수리검토는 항시 설계 모드와 연동»] EPANET 모드의 자료를 저장할 때마다 관 모양을 설계 평면선에(홈 EPANET 도면 · 모드 밖 저장은 안 함)
            try
            {
                foreach (Autodesk.AutoCAD.ApplicationServices.Document d in Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager)
                    if (d.Database.UnmanagedObject == db.UnmanagedObject) { if (EpaMode.Of(d) is { } es && ReferenceEquals(es.P, p)) DesignLink.Push(d, es); break; }
            }
            catch (System.Exception ex) { PipeLog.Line("[수리검토] 연동 — " + ex.Message); }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string json = JsonSerializer.Serialize(p, Opt);
            long tJson = clock.ElapsedMilliseconds; clock.Restart();
            PipeStore.SetText(db, Key, json);
            long tSet = clock.ElapsedMilliseconds; clock.Restart();
            EpaUndo.Saved(db, p, json);      // EPANET 모드의 되돌리기(Ctrl+Z) 기록
            long tUndo = clock.ElapsedMilliseconds; clock.Restart();
            EpaDockLink.DataSaved(db, json);      // ★[검토 1205 N1] 도킹 연동의 되돌리기 — 마지막으로 저장한 자료의 지문
            // [JACK 1210] 큰 관망의 저장이 어디서 걸리는지 — 0.3초 넘으면 기록(다음에 재 보게)
            if (tJson + tSet + tUndo + clock.ElapsedMilliseconds >= 300)
                PipeLog.Line($"[관망] 저장 — 글 {json.Length:N0}자 · 글 만들기 {tJson} ms · 도면에 쓰기 {tSet} ms · 모드 되돌리기 기록 {tUndo} ms · 지문 {clock.ElapsedMilliseconds} ms · 관 {p.Pipes.Count:N0}");
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 저장 실패 — " + ex.Message); if (rethrow) throw; }
    }

    /// <summary>
    /// 둘로 나눈 관의 원본 속성(OD 의 관경 · 관재질 …)을 뒤 토막에 옮겨 적는다 — ★[검토 1205 낮음] 길이 칸(연장 · 길이 · LENGTH …)은 두 토막의 길이 비율로 나눈다(전: 길이째 복사).
    /// withSig = 모양 지문도(같은 선의 토막이면 같은 지문 — 선을 못 잘라도 지문이 빠지지 않게).
    /// ★[검토 1205 보통 1] 길이 칸은 PipeWords.TrySplitLen(앞 = 비율 · 뒤 = 나머지 — 합 = 원래 값 정확히) — 캐드 선의 객체 자료(OD) 길이 칸을 자를 때와 같은 함수.
    /// 돌려줌 = 숫자로 못 읽어 못 나눈 길이 칸 수(두 토막 모두 원래 값 — ★[검토 1205 L-a] 부르는 쪽이 알림).
    /// </summary>
    internal static int SplitProps(RawPipe head, RawPipe tail, bool withSig)
    {
        int bad = 0;
        double lh = head.Length, lt = tail.Length, sum = lh + lt;
        head.Props = new Dictionary<string, string>(head.Props);      // 다른 관과 같은 속성 묶음을 함께 쓰고 있어도 그 관은 안 바뀌게
        foreach (var (k, v) in head.Props.ToList())
        {
            if (k == SigKey && !withSig) continue;
            if (k == NetRepair.IdKey && tail.Props.TryGetValue(k, out string? tid) && tid.Length > 0) continue;      // [검토 1210 높음 4] 나눌 때 정한 뒤 토막의 관리번호(원래번호_n)를 원래 번호로 덮지 않음
            bool isLen = sum > 0 && k.StartsWith("DBF:", StringComparison.Ordinal) && DH.Pipe.Core.Model.PipeWords.IsLen(k[4..]);
            if (isLen && DH.Pipe.Core.Model.PipeWords.TrySplitLen(v, lh / sum, out string f, out string r))
            {
                head.Props[k] = f;
                tail.Props[k] = r;
            }
            else
            {
                if (isLen && !string.IsNullOrWhiteSpace(v)) bad++;
                tail.Props[k] = v;
            }
        }
        return bad;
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
        try
        {
            string t = PipeStore.GetText(db, GlKey);
            if (t.StartsWith(GlFileMark, StringComparison.Ordinal))
            {
                string file = GlFile(t.Substring(GlFileMark.Length));
                if (File.Exists(file)) f = ContourField.Unpack(File.ReadAllBytes(file));
                else { f = new ContourField(); PipeLog.Line("[지반고] 이 PC 에 받아 둔 등고선 파일 없음 → 다시 받음"); }
            }
            else f = t.Length > 0 ? ContourField.Unpack(Convert.FromBase64String(t)) : new ContourField();
        }
        catch (System.Exception ex) { PipeLog.Line("[지반고] 넣어 둔 등고선 못 읽음 — " + ex.Message); f = new ContourField(); }
        Fields[db.UnmanagedObject] = f;
        return f;
    }

    // ★[JACK 1208 «군 · 시 단위 관망해석»] 큰 등고선 묶음(칸 4,000개 넘음 — 실측 3,413칸 = 7.4 MB)은 도면에 넣지 않고 이 PC 의 파일로 둔다
    //   (도면이 수십 MB 불어나 저장이 느려지지 않게). 도면에는 그 파일의 이름표만. 다른 PC 에서 열면 파일이 없어 다시 받는다.
    private const string GlFileMark = "FILE:";
    internal const int GlInDrawingCells = 4000;
    /// <summary>한 번에 받는 칸의 한도(400 m 칸 — 12,000칸 = 관이 지나는 땅 1,920 ㎢ · 40 km 네모를 꽉 채운 것보다 조금 큼).
    /// 실측 1208: 2,809칸 = 14초 · 메모리 76 MB · 파일 9 MB → 12,000칸은 어림 1분 · 330 MB(이 크기는 재지 않음).</summary>
    internal const int GlMaxCells = 12000;
    /// <summary>마지막 받기가 일부만 됐다 — [GL 가져오기]가 받은 것을 버리지 않고 모자란 칸만 다시 받게.</summary>
    internal static bool GlPartial { get; private set; }
    /// <summary>실패 뒤 1분 기다림을 푼다(사용자가 단추로 다시 시킬 때).</summary>
    internal static void GlRetryNow() => _glRetryAt = DateTime.MinValue;
    private static string GlFile(string name) => Path.Combine(Path.GetDirectoryName(PipeLog.FilePath) ?? Path.GetTempPath(), "gl", new string(name.Where(char.IsLetterOrDigit).ToArray()) + ".glz");

    private static void SaveField(Database db, ContourField f)
    {
        try
        {
            string was = "";
            try { was = PipeStore.GetText(db, GlKey); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            string oldName = was.StartsWith(GlFileMark, StringComparison.Ordinal) ? was.Substring(GlFileMark.Length) : "";
            if (f.CellCount > GlInDrawingCells)
            {
                string name = oldName.Length > 0 ? oldName : Guid.NewGuid().ToString("N");
                string file = GlFile(name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var bytes = f.Pack();
                File.WriteAllBytes(file + ".tmp", bytes);      // 쓰다 끊겨도 옛 파일이 남게
                File.Move(file + ".tmp", file, true);
                if (oldName.Length == 0) PipeStore.SetText(db, GlKey, GlFileMark + name);
                // 주인 없는 파일(저장 안 하고 닫은 도면 · 버린 것)이 쌓이지 않게 — 90일 넘게 안 쓴 것은 지움(다시 받으면 됨)
                try { foreach (string old in Directory.GetFiles(Path.GetDirectoryName(file)!, "*.glz")) if (old != file && File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-90)) File.Delete(old); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                PipeLog.Line($"[지반고] 등고선을 이 PC 파일로 둠(큼) — {f.LineCount:N0}가닥 · 칸 {f.CellCount:N0}개 · {bytes.Length / 1024:N0} KB");
                return;
            }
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
        // [검토 1208 보통 3 · 낮음 5] 이 PC 의 파일은 여기서 안 지운다 — 복사한 도면이 같은 파일을 쓰고, 되돌리기(UNDO)로 이름표가 돌아올 수 있다. 오래된 파일은 SaveField 가 치운다
        GlPartial = false;
        try { PipeStore.SetText(db, GlKey, ""); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        try { cs = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(db).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        // [JACK 1210] 받아 둔 도로 경계 면은 옛 좌표계의 것 → 비운다(다시 받음)
        if (p.RoadAreas.Count > 0) { p.RoadAreas = new List<RoadArea>(); SaveRoadAreas(db, p.RoadAreas); }
        if (p.Buildings.Count > 0) { p.Buildings = new List<RoadArea>(); SaveBuildings(db, p.Buildings); }
        if (p.Forests.Count > 0) { p.Forests = new List<RoadArea>(); ForestFetch.Save(db, p.Forests); }
        if (NewOriginOf(from) == to) { ShiftAll(p, 0, 100000); SetEpsg(db, p, 0); p.Epsg = 0; return ""; }
        if (NewOriginOf(to) == from) { ShiftAll(p, 0, -100000); SetEpsg(db, p, 0); p.Epsg = 0; return ""; }
        var all = new List<P2>();
        foreach (var q in p.Pipes) all.AddRange(q.Pts);
        all.AddRange(p.Sources.Select(q => q.At)); all.AddRange(p.Loose); all.AddRange(p.Meters.Select(q => q.At));
        foreach (var q in p.Roads) all.AddRange(q.Pts);
        all.AddRange(p.Labels.Select(lb => new P2(lb.X, lb.Y)));
        // ★[중간 점검 1209 W5] 진단용 시설 · 블록경계 · EPANET 편집의 자리 글(At)을 안 옮겨 좌표계를 바꾸면 구역분할이 틀어지고 넣은 값이 «주인 잃은 값»이 됐다 → 함께 옮긴다
        all.AddRange(p.Facilities.Select(f => new P2(f.X, f.Y)));
        foreach (var z in p.Zones) all.AddRange(z.Pts);
        var nodeAt = p.Edits.Nodes.Values.Select(e => HydroEdits.ParseAt(e.At)).ToList();
        var pipeAt = p.Edits.Pipes.Values.Select(e => HydroEdits.ParseAt(e.At)).ToList();
        foreach (var a in nodeAt.Concat(pipeAt)) all.AddRange(a.Select(t => new P2(t.X, t.Y)));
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
        foreach (var f in p.Facilities) { f.X = moved[i].X; f.Y = moved[i].Y; i++; }
        foreach (var z in p.Zones) for (int k = 0; k < z.Pts.Count; k++) z.Pts[k] = moved[i++];
        string MovedAt(List<(double X, double Y)> a) { var t = new (double X, double Y)[a.Count]; for (int k = 0; k < a.Count; k++, i++) t[k] = (moved[i].X, moved[i].Y); return HydroEdits.AtText(t); }
        foreach (var (e, a) in p.Edits.Nodes.Values.Zip(nodeAt)) if (a.Count > 0) e.At = MovedAt(a);
        foreach (var (e, a) in p.Edits.Pipes.Values.Zip(pipeAt)) if (a.Count > 0) e.At = MovedAt(a);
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
        // ★[중간 점검 1209 W5] 진단용 시설 · 블록경계 · EPANET 편집의 자리 글(At)도 함께 옮긴다(전: 관만 옮겨 구역분할이 틀어지고 넣은 값이 «주인 잃은 값»이 됨)
        foreach (var f in p.Facilities) { f.X += dx; f.Y += dy; }
        foreach (var z in p.Zones) for (int i = 0; i < z.Pts.Count; i++) z.Pts[i] = new P2(z.Pts[i].X + dx, z.Pts[i].Y + dy);
        string Shifted(string at) => HydroEdits.AtText(HydroEdits.ParseAt(at).Select(a => (a.X + dx, a.Y + dy)).ToArray());
        foreach (var e in p.Edits.Nodes.Values) if (HydroEdits.ParseAt(e.At).Count > 0) e.At = Shifted(e.At);
        foreach (var e in p.Edits.Pipes.Values) if (HydroEdits.ParseAt(e.At).Count > 0) e.At = Shifted(e.At);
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
            try { if (!id.IsNull && seen.Add(id) && tr.GetObject(id, OpenMode.ForRead) is CivilDb.TinSurface t) res.Add(t); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        lock (LooseElev) LooseElev.Clear();      // [독립 검토 1210] 어느 길로 끝나든 앞의 «어림» 자리는 버린다
        // ★[JACK 1208 «서버에도 GL 자료가 없는 곳(파주) — 해외 DEM 으로 가져오는 방안»] 쓸 곳 = 해외 DEM: 공개 지형 타일에서 그 자리의 표고를 읽는다(HydroDem)
        if (p.GlFrom == "DEM")
        {
            int demEpsg = EpsgFor(db, p, out _);
            if (need != null && !PipeLog.Headless)
            {
                var r = HydroDem.Prepare(need.ToList(), demEpsg);
                if (r.Note.Length > 0) notes?.Add(r.Note);
            }
            return q => HydroDem.At(q, demEpsg);
        }
        // ★[JACK 1208] 고른 쪽만 쓴다 — 서버면 지표면을 안 보고 · 원지반이면 서버 등고선을 안 받고 안 읽는다
        if (p.GlFrom == "SERVER") surfs.Clear();
        bool server = p.GlFrom != "SURF";
        double? Surf(P2 q)
        {
            foreach (var s in surfs) { try { return s.FindElevationAtXY(q.X, q.Y); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            return null;
        }
        var field = server ? Field(db) : new ContourField();
        bool strict = false;
        if (need != null && server)
        {
            var cells = new HashSet<(int, int)>();
            foreach (var q in need)
            {
                if (field.Covers(q) || Surf(q) != null) continue;
                foreach (var c in ContourField.CellsFor(q)) if (!field.HasCell(c)) cells.Add(c);
            }
            if (cells.Count > GlMaxCells) notes?.Add($"지반고 — 범위가 너무 넓음(칸 {cells.Count:N0}개 · {GlMaxCells:N0}개까지) → 관망을 나눠서");
            else if (cells.Count > 0 && (_glFillForTest != null || (!PipeLog.Headless && DateTime.UtcNow >= _glRetryAt)))
            {
                int epsg = EpsgFor(db, p, out string csNote);
                int had = field.CellCount;
                var (ok, note) = _glFillForTest != null ? _glFillForTest(field, cells) : GlFetch(field, cells, epsg);
                PipeLog.Line($"[지반고] {note} · 원점 EPSG {epsg}({csNote})");
                if (ok || field.CellCount != had) SaveField(db, field);      // 일부만 받았어도 받은 것은 둔다(다시 누르면 모자란 칸만)
                if (!ok) { _glRetryAt = DateTime.UtcNow.AddMinutes(1); notes?.Add(note); }
                GlPartial = !ok && field.CellCount != had;
            }
            // [검토 1208 높음 1] 받아야 할 칸이 남았으면(일부 실패 · 한도 넘음 · 기다리는 중) 칸을 다 못 받은 자리는 «없음»으로 —
            //   곁 칸의 등고선만으로 읽으면 비탈에서 몇 m 틀린 값이 지반고로 들어간다
            strict = cells.Any(c => !field.HasCell(c));
        }
        // ★[JACK 1210 «해외 DEM 참고하지 않고 최대한 API 등고선 표고를 참고하는 방향으로 · 누락 없이»]
        //   ① 둘레 300 m 안의 등고선으로 읽음(전과 같음) ② 못 읽은 자리(평지)는 그 둘레 1.2 km 의 등고선을 더 받아 ③ 가장 가까운 등고선의 높이로(3 km 까지)
        //   — 그래도 없는 절점은 관망을 만들 때 이웃 절점 평균으로(NetRepair.Build). ③ 으로 읽은 자리는 LooseElev 에 거리와 함께 적어 화면이 «어림»으로 보인다.
        var memo = new Dictionary<P2, double?>();
        double? Tight(P2 q) { if (!memo.TryGetValue(q, out var v)) memo[q] = v = field.At(q); return v; }
        // [독립 검토 1210 높음] 더 받기는 «등고선이 한 가닥도 없는» 평지 관망에서도 돌아야 한다 → 아래의 «자료 없음» 판단보다 먼저 · 따로 둔 다시 받기 시계(필수 칸 받기를 막지 않게)
        if (need != null && server && !strict)
        {
            var open = need.Where(q => Tight(q) == null && Surf(q) == null).ToList();
            if (open.Count > 0)
            {
                var more = new HashSet<(int, int)>();
                foreach (var q in open)
                {
                    var (a0, b0) = ContourField.CellOf(q.X - WideReach, q.Y - WideReach); var (a1, b1) = ContourField.CellOf(q.X + WideReach, q.Y + WideReach);
                    for (int a = a0; a <= a1; a++) for (int b2 = b0; b2 <= b1; b2++) if (!field.HasCell((a, b2))) more.Add((a, b2));
                }
                if (more.Count > 0 && more.Count <= 4000 && (_glFillForTest != null || (!PipeLog.Headless && DateTime.UtcNow >= _glWideRetryAt)))
                {
                    int epsg = EpsgFor(db, p, out string csNote);
                    int had = field.CellCount;
                    var (ok, note) = _glFillForTest != null ? _glFillForTest(field, more) : GlFetch(field, more, epsg);
                    PipeLog.Line($"[지반고] 평지 둘레 더 받음(못 읽은 자리 {open.Count:N0}곳 · 칸 {more.Count:N0}) — {note} · 원점 EPSG {epsg}({csNote})");
                    if (ok || field.CellCount != had) SaveField(db, field);
                    if (!ok) _glWideRetryAt = DateTime.UtcNow.AddMinutes(1);
                }
            }
        }
        if (surfs.Count == 0 && field.LineCount == 0) return null;
        if (strict) return q => Surf(q) ?? (field.Covers(q) ? field.At(q) : null);
        var looseMemo = new Dictionary<P2, double?>();
        double? Loose(P2 q)
        {
            if (looseMemo.TryGetValue(q, out var had0)) return had0;
            double? z = null;
            if (field.Nearest(q, LooseReach) is { } n)
            {
                lock (LooseElev) LooseElev[((long)Math.Round(q.X * 100), (long)Math.Round(q.Y * 100))] = n.D;
                z = n.Z;
            }
            looseMemo[q] = z;
            return z;
        }
        return q => Surf(q) ?? Tight(q) ?? (server ? Loose(q) : null);
    }
    private static DateTime _glWideRetryAt;
    /// <summary>둘레에 등고선이 없는 자리(평지)에서 더 받아 보는 범위(m) · 가장 가까운 등고선을 찾는 한도(m).</summary>
    private const double WideReach = 1200, LooseReach = 3000;
    /// <summary>[JACK 1210] 마지막 지반고 읽기에서 «가장 가까운 등고선 높이»로 어림한 자리(cm 좌표) → 그 등고선까지의 거리(m).</summary>
    internal static readonly Dictionary<(long, long), double> LooseElev = new();

    /// <summary>서버에서 받는다 — 묶음이 여럿(큰 관망)이면 아래 진행 막대에 «지반고 받는 중»을 보인다.</summary>
    private static (bool, string) GlFetch(ContourField field, IReadOnlyCollection<(int, int)> cells, int epsg)
    {
        if (cells.Count <= GlServer.BatchCells * 2) return GlServer.Fill(field, cells, epsg);
        Autodesk.AutoCAD.Runtime.ProgressMeter? pm = null;
        int said = 0;
        try
        {
            try { pm = new Autodesk.AutoCAD.Runtime.ProgressMeter(); pm.Start($"지반고 받는 중(칸 {cells.Count:N0}개)"); pm.SetLimit((cells.Count + GlServer.BatchCells - 1) / GlServer.BatchCells); } catch { pm = null; }
            return GlServer.Fill(field, cells, epsg, (done, all) =>
            {
                try { for (; said < done; said++) pm?.MeterProgress(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            });
        }
        finally { try { pm?.Stop(); pm?.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
    }

    /// <summary>도면에서 고른 선(폴리선 · 선)을 관으로 — 관경은 레이어 이름의 숫자(예 «상수_D150») · 없으면 기본값.</summary>
    /// <param name="rawOd">객체 자료(OD)의 모든 열을 «OD:이름»으로도 담는다 — 속성 짝짓기 창이 구경 · 관재질 · 관리번호 열을 고르게(짝지은 뒤 지움).</param>
    internal static List<RawPipe> FromEntities(Database db, IEnumerable<ObjectId> ids, double defaultDia, bool rawOd = false)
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
                    if (rawOd) props["OD:" + kv.Key] = kv.Value;
                    if (kv.Key == dCol) odDia = NetImport.Number(kv.Value);
                    else if (kv.Key == mCol) { if (mat.Length == 0) mat = kv.Value; }
                    else props["DBF:" + kv.Key] = kv.Value;
                }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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

    internal static string MapKey() => VWorldKey();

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
        // ★[중간 점검 1209 W10] 화면 스레드에서 동기로 받아(요청마다 15초 · 최대 400칸 × 30쪽) 서버가 느리면 수 분 멈췄다 → 받기 한 번에 합계 60초 · 넘으면 받은 데까지만 + 알림
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(RoadLimitSec));
        string Partial() { string n = $"도로 받기 시간 한도({RoadLimitSec}초) 넘음 — 받은 데까지만({res.Count:N0}줄)"; PipeLog.Line("[관망] " + n); return n; }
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
            BusyBar.Count(tiles);
            for (int ix = 0; ix < nx; ix++)
                for (int iy = 0; iy < ny; iy++)
                {
                    if (near != null && !want.Contains((ix, iy))) continue;
                    BusyBar.Tick();
                    double bx0 = x0 + (x1 - x0) * ix / nx, bx1 = x0 + (x1 - x0) * (ix + 1) / nx, by0 = y0 + (y1 - y0) * iy / ny, by1 = y0 + (y1 - y0) * (iy + 1) / ny;
                    for (int page = 1; page <= 30; page++)
                    {
                        if (limit.IsCancellationRequested) return (res, Partial());
                        string url = "https://api.vworld.kr/req/data?service=data&version=2.0&request=GetFeature&format=json"
                            + $"&size=1000&page={page}&data=LT_L_N3A0020000&crs=EPSG:{epsg}&geomFilter=BOX({F(bx0)},{F(by0)},{F(bx1)},{F(by1)})&geometry=true&attribute=true&key={Uri.EscapeDataString(key)}";
                        string body = Task.Run(() => Http.GetStringAsync(url, limit.Token)).GetAwaiter().GetResult();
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
        catch (System.Exception ex) when (limit.IsCancellationRequested) { PipeLog.Swallow(ex); return (res, Partial()); }
        catch (System.Exception ex) { return (res, "도로 받기 실패 — " + (ex.InnerException?.Message ?? ex.Message)); }
    }

    // ───────────────────────────────────────────────────────── 도로 경계 면(급수관 나뭇가지용)
    private const string AreaKey = "HYDRO_ROADAREA";
    private static IntPtr _areaDb; private static List<RoadArea>? _areaCache;
    /// <summary>도면에 저장해 둔 도로 경계 면 — 도면마다 한 번만 풀어 기억한다(관 자료를 읽을 때마다 다시 풀지 않게).</summary>
    internal static List<RoadArea> LoadRoadAreas(Database db)
    {
        if (_areaDb == db.UnmanagedObject && _areaCache != null) return _areaCache;
        var res = new List<RoadArea>();
        try
        {
            string json = PipeStore.GetText(db, AreaKey);
            if (json.Length > 0)
                foreach (var poly in JsonSerializer.Deserialize<List<List<double[]>>>(json) ?? new())
                {
                    var a = new RoadArea();
                    foreach (var flat in poly)
                    {
                        var ring = new List<P2>(flat.Length / 2);
                        for (int k = 0; k + 1 < flat.Length; k += 2) ring.Add(new P2(flat[k], flat[k + 1]));
                        if (ring.Count >= 3) a.Rings.Add(ring);
                    }
                    if (a.Rings.Count > 0) res.Add(a);
                }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 도로 경계 읽기 — " + ex.Message); return res; }      // [독립 검토 1210] 못 읽었으면 기억하지 않는다(다음에 다시 읽음)
        _areaDb = db.UnmanagedObject; _areaCache = res;
        return res;
    }
    /// <summary>도로 경계 면을 도면에 저장(좌표는 cm 까지) · 기억도 바꾼다.</summary>
    internal static void SaveRoadAreas(Database db, List<RoadArea> areas)
    {
        try
        {
            var flat = areas.Select(a => a.Rings.Select(r => r.SelectMany(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToArray()).ToList()).ToList();
            PipeStore.SetText(db, AreaKey, areas.Count == 0 ? "" : JsonSerializer.Serialize(flat));
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 도로 경계 저장 — " + ex.Message); }
        _areaDb = db.UnmanagedObject; _areaCache = areas;
    }

    private const string BuildKey = "HYDRO_BUILDING";
    private static IntPtr _bldDb; private static List<RoadArea>? _bldCache;
    /// <summary>도면에 저장해 둔 건물 경계 면(도면마다 한 번만 풂).</summary>
    internal static List<RoadArea> LoadBuildings(Database db)
    {
        if (_bldDb == db.UnmanagedObject && _bldCache != null) return _bldCache;
        var res = new List<RoadArea>();
        try
        {
            string json = PipeStore.GetText(db, BuildKey);
            if (json.Length > 0)
                foreach (var flat in JsonSerializer.Deserialize<List<double[]>>(json) ?? new())
                {
                    var ring = new List<P2>(flat.Length / 2);
                    for (int k = 0; k + 1 < flat.Length; k += 2) ring.Add(new P2(flat[k], flat[k + 1]));
                    if (ring.Count >= 3) { var a = new RoadArea(); a.Rings.Add(ring); res.Add(a); }
                }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 건물 경계 읽기 — " + ex.Message); return res; }
        _bldDb = db.UnmanagedObject; _bldCache = res;
        return res;
    }
    /// <summary>건물 경계 면을 도면에 저장(바깥 고리만 · 좌표는 cm 까지).</summary>
    internal static void SaveBuildings(Database db, List<RoadArea> areas)
    {
        try
        {
            var flat = areas.Where(a => a.Rings.Count > 0).Select(a => a.Rings[0].SelectMany(p => new[] { Math.Round(p.X, 2), Math.Round(p.Y, 2) }).ToArray()).ToList();
            PipeStore.SetText(db, BuildKey, flat.Count == 0 ? "" : JsonSerializer.Serialize(flat));
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 건물 경계 저장 — " + ex.Message); }
        _bldDb = db.UnmanagedObject; _bldCache = areas;
    }
    /// <summary>범위 안의 건물 경계 면(브이월드 WFS lt_c_bldginfo) — 도로 경계와 같은 방식으로 받는다.</summary>
    internal static (List<RoadArea> Areas, string Note) FetchBuildings(double x0, double y0, double x1, double y1, int epsg, IReadOnlyList<P2>? near = null)
        => FetchRoadAreas(x0, y0, x1, y1, epsg, near, "lt_c_bldginfo", "건물 경계");

    /// <summary>
    /// ★[JACK 1210 «도로경계와 중심선은 브이월드에서 받을 수 있어 — 기존 브이월드 API 활용해서 가져와»] 범위 안의 도로 경계 면(수치지도 도로경계 · WFS lt_c_n3a0010000).
    /// 1.3 km 칸으로 나눠(관 · 계량기가 있는 칸만) 1,000개씩 넘겨 받는다 · 칸에 걸친 면은 한 번만. 못 받으면 빈 목록 + 까닭.
    /// </summary>
    internal static (List<RoadArea> Areas, string Note) FetchRoadAreas(double x0, double y0, double x1, double y1, int epsg, IReadOnlyList<P2>? near = null, string typeName = "lt_c_n3a0010000", string label = "도로 경계")
    {
        var res = new List<RoadArea>();
        string key = VWorldKey();
        if (key.Length == 0) return (res, "지도 열쇠 없음");
        int limitSec = RoadLimitSec;      // 건물은 더 빽빽하다
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(limitSec));
        string Partial() { string n = $"{label} 받기 시간 한도({limitSec}초) 넘음 — 받은 데까지만({res.Count:N0}면)"; PipeLog.Line("[관망] " + n); return n; }
        try
        {
            // ★[독립 검토 1210 · 실제로 받아 확인] 브이월드 WFS 는 한 번에 1,000면까지만 주고 쪽 넘기기(STARTINDEX)를 무시한다(같은 1,000면을 다시 줌)
            //   → 650 m 칸으로 받다가 1,000면이 꽉 찬 칸은 넷으로 쪼개 다시 받는다(80 m 까지). 관 · 계량기가 있는 칸만.
            const double Tile = 650;
            int nx = Math.Max(1, (int)Math.Ceiling((x1 - x0) / Tile)), ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / Tile));
            var want = new HashSet<(int, int)>();
            if (near != null)
                foreach (var q in near)
                    want.Add(((int)Math.Clamp(Math.Floor((q.X - x0) / (x1 - x0) * nx), 0, nx - 1), (int)Math.Clamp(Math.Floor((q.Y - y0) / (y1 - y0) * ny), 0, ny - 1)));
            int tiles = near != null ? want.Count : nx * ny;
            if (tiles > 1600) return (res, $"범위가 너무 넓음({tiles}칸 — 1,600칸까지)");
            var seen = new HashSet<string>();
            string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            var todo = new Stack<(double X0, double Y0, double X1, double Y1)>();
            for (int ix = 0; ix < nx; ix++)
                for (int iy = 0; iy < ny; iy++)
                    if (near == null || want.Contains((ix, iy)))
                        todo.Push((x0 + (x1 - x0) * ix / nx, y0 + (y1 - y0) * iy / ny, x0 + (x1 - x0) * (ix + 1) / nx, y0 + (y1 - y0) * (iy + 1) / ny));
            int asked = 0, full = 0; long bytes = 0;
            while (todo.Count > 0)
            {
                var (bx0, by0, bx1, by1) = todo.Pop();
                if (limit.IsCancellationRequested) return (res, Partial());
                string url = "https://api.vworld.kr/req/wfs?SERVICE=WFS&REQUEST=GetFeature&TYPENAME=" + typeName + "&VERSION=1.1.0&MAXFEATURES=1000"
                    + $"&BBOX={F(bx0)},{F(by0)},{F(bx1)},{F(by1)},EPSG:{epsg}&SRSNAME=EPSG:{epsg}&OUTPUT=application/json&EXCEPTIONS=text/xml&KEY={Uri.EscapeDataString(key)}";
                string body = Task.Run(() => Http.GetStringAsync(url, limit.Token)).GetAwaiter().GetResult();
                asked++; bytes += body.Length;
                BusyBar.Report(asked, asked + todo.Count);
                if (!body.TrimStart().StartsWith("{", StringComparison.Ordinal)) return (res, label + " 받기 오류 — " + (body.Length > 120 ? body[..120] : body).Replace('\n', ' '));
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("features", out var fs)) continue;
                int got = fs.GetArrayLength();
                if (got >= 1000 && bx1 - bx0 > 80)
                {
                    // 꽉 참 — 넷으로 쪼개 다시(이번 답은 버리지 않고 넣어 둔다 — 같은 면은 한 번만 들어감)
                    double mx = (bx0 + bx1) / 2, my = (by0 + by1) / 2;
                    todo.Push((bx0, by0, mx, my)); todo.Push((mx, by0, bx1, my)); todo.Push((bx0, my, mx, by1)); todo.Push((mx, my, bx1, by1));
                }
                else if (got >= 1000) full++;
                foreach (var f in fs.EnumerateArray())
                {
                    if (!f.TryGetProperty("geometry", out var g) || g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("coordinates", out var co)) continue;
                    string id = f.TryGetProperty("id", out var idv) ? idv.ToString() : f.TryGetProperty("properties", out var prs) && prs.ValueKind == JsonValueKind.Object && prs.TryGetProperty("id", out var pid) ? pid.ToString() : "";
                    if (id.Length > 0 && !seen.Add(id)) continue;
                    string type = g.TryGetProperty("type", out var tv) ? tv.GetString() ?? "" : "";
                    IEnumerable<JsonElement> polys = type == "MultiPolygon" ? co.EnumerateArray() : type == "Polygon" ? new[] { co } : Array.Empty<JsonElement>();
                    foreach (var poly in polys)
                    {
                        var a = new RoadArea();
                        foreach (var ringEl in poly.EnumerateArray())
                        {
                            var ring = new List<P2>();
                            foreach (var q in ringEl.EnumerateArray()) if (q.ValueKind == JsonValueKind.Array && q.GetArrayLength() >= 2) ring.Add(new P2(q[0].GetDouble(), q[1].GetDouble()));
                            if (ring.Count >= 3) a.Rings.Add(ring);
                        }
                        if (a.Rings.Count > 0) res.Add(a);
                    }
                }
            }
            PipeLog.Line($"[관망] {label} 받기 — 요청 {asked:N0}번 · {bytes / 1024:N0} KB · 면 {res.Count:N0}" + (full > 0 ? $" · 가장 작은 칸에서도 꽉 찬 곳 {full}곳(일부 빠졌을 수 있음)" : ""));
            if (full > 0) return (res, $"{label}가 아주 빽빽한 곳 {full}곳은 일부만 받음");
            return (res, res.Count == 0 ? "범위 안에 " + label + " 없음" : "");
        }
        catch (System.Exception ex) when (limit.IsCancellationRequested) { PipeLog.Swallow(ex); return (res, Partial()); }
        catch (System.Exception ex) { return (res, label + " 받기 실패 — " + (ex.InnerException?.Message ?? ex.Message)); }
    }

    /// <summary>★[중간 점검 1209 W10] 도로 받기 한 번의 합계 시간 한도(초).</summary>
    // [JACK 1214 스샷] 60 → 300초 — 넓은 관망(요청 1,000번쯤)은 60초에 절반밖에 못 받아 급수관이 길 없이 그려졌다(진행 막대가 보이는 작업)
    private const int RoadLimitSec = 300;

    // ───────────────────────────────────────────────────────── 도면에 그리기
    internal const string Group = "DHP_HYDRO";
    private const string LPipe = "DHP-관망-관", LNode = "DHP-관망-절점", LMeter = "DHP-관망-계량기", LRoad = "DHP-관망-도로", LRoadArea = "DHP-관망-도로경계", LService = "DHP-관망-급수관", LServiceAuto = "DHP-관망-급수관(자동)", LText = "DHP-관망-글", LIssue = "DHP-관망-검증";

    /// <summary>
    /// 관망을 도면에 그린다(전에 그린 것은 지우고). 해석 결과가 있으면 관 · 절점을 판정 색으로(적합 초록 · 부적합 빨강) · 없으면 회색.
    /// 돌려줌 = 그린 객체 수.
    /// </summary>
    /// <param name="links">★[JACK 1210 «급수관 작성하기 — 만들어진 것을 뷰 창과 모형 탭에서 확인하고 나서 INP 생성으로»] 급수관 나뭇가지(계량기마다의 길) · joins = 끊긴 급수관을 이은 선 — 레이어 «DHP-관망-급수관».</param>
    // ── 연동 중 모형의 관 선 = 보낸 관망의 관 ──
    private static IntPtr _mlDb; private static ObjectId _mlGroup; private static Dictionary<string, (ObjectId Id, int Hash)>? _mlMap;
    /// <summary>마지막으로 모형 관 선을 훑은 결과(기록 · 시험용).</summary>
    internal static string LastModelScan = "";
    private static int PtsHash(List<double[]> pts)
    {
        var h = new HashCode();
        foreach (var q in pts) { h.Add(Math.Round(q[0], 3)); h.Add(Math.Round(q[1], 3)); }
        return h.ToHashCode();
    }
    /// <summary>
    /// ★[JACK 1211 기록 «SHP 관 1개를 나눔 · 모형 선 0개 바꿈» · «절점을 움직이면 캐드에서는 관로도 안 따라와» · «객체 추가 시 여전히 캐드 객체는 안 잘려»]
    /// 원인: 모형의 관 선(SHP 로 불러온 관의 그림 — «DHP-관망-관»)은 작성기가 그릴 때의 모양 그대로 남고, 연동 중에 관망이 바뀌어도(나눔 · 절점 옮김 · 지움) 따라 바뀌지 않았다.
    ///   (앞서 넣은 «나누기 전 모양으로 찾기»는 그림이 관 자료와 1:1 이 아니라 못 찾았다)
    /// → 연동 중 보낼 때마다 모형의 관 선을 «보낸 관망의 관»(EPANET 과 같은 목록)에 맞춘다: 선마다 관 이름을 표식으로 달아 두고,
    ///   모양이 바뀐 관만 고치고 · 새 관은 그리고 · 없어진 관은 지운다. 도면에서 고른 선(«DWG:»)은 제 선이 있으니 안 건드린다.
    ///   처음 한 번(표식 없는 옛 그림)은 모양이 똑같은 선에 이름을 달고, 짝 없는 옛 선은 지우고 새로 그린다.
    /// 돌려줌 = (고친 선 · 새로 그린 선 · 지운 선). 그림 묶음이 없으면(모형 표시 끔) 아무것도 안 한다.
    /// </summary>
    internal static (int Fixed, int Made, int Gone) SyncModelLinks(Database db, IEnumerable<(string Id, string Src, List<double[]> Pts)> links)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
        if (!gd.Contains(Group)) { _mlMap = null; return (0, 0, 0); }
        ObjectId gid = gd.GetAt(Group);
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (!lt.Has(LPipe)) return (0, 0, 0);
        ObjectId layer = lt[LPipe];
        // [시험으로 확인 — eOnLockedLayer] 관 그림 레이어는 잠겨 있다(사람이 실수로 못 건드리게) → 맞추는 동안만 풀고 끝나면 다시 잠근다
        var layerRec = (LayerTableRecord)tr.GetObject(layer, OpenMode.ForRead);
        bool relock = layerRec.IsLocked;
        if (relock) { layerRec.UpgradeOpen(); layerRec.IsLocked = false; }
        var want = new Dictionary<string, List<double[]>>();
        foreach (var (id, src, pts) in links)
            if (id.Length > 0 && pts.Count >= 2 && !src.StartsWith("DWG:", StringComparison.Ordinal)) want[id] = pts;
        const string Pre = "L:";
        ObjectId template = ObjectId.Null;
        int nFix = 0, nNew = 0, nGone = 0;
        static string TagOf(Entity e)
        {
            using var xd = e.GetXDataForApplication(CivilUtil.TagApp);
            if (xd == null) return "";
            foreach (TypedValue tv in xd)
                if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string sv && sv.StartsWith(Pre, StringComparison.Ordinal)) return sv[Pre.Length..];
            return "";
        }
        void SetTag(Entity e, string id)
        {
            using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, CivilUtil.TagApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, Group), new TypedValue((int)DxfCode.ExtendedDataAsciiString, Pre + id));
            e.XData = rb;
        }
        static bool Ours(Entity e)
        {
            using var xd = e.GetXDataForApplication(CivilUtil.TagApp);
            if (xd == null) return false;
            foreach (TypedValue tv in xd)
                if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string sv && sv == Group) return true;
            return false;
        }
        static double DistToLine(List<double[]> line, double[] p)
        {
            double best = double.MaxValue;
            for (int k = 0; k + 1 < line.Count; k++)
            {
                double ax = line[k][0], ay = line[k][1], vx = line[k + 1][0] - ax, vy = line[k + 1][1] - ay, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((p[0] - ax) * vx + (p[1] - ay) * vy) / l2, 0, 1);
                double dx = p[0] - (ax + vx * t), dy = p[1] - (ay + vy * t);
                best = Math.Min(best, dx * dx + dy * dy);
            }
            return Math.Sqrt(best);
        }
        static double LenOf(List<double[]> line) { double s = 0; for (int k = 0; k + 1 < line.Count; k++) s += Math.Sqrt(Math.Pow(line[k + 1][0] - line[k][0], 2) + Math.Pow(line[k + 1][1] - line[k][1], 2)); return s; }
        static List<double[]> PtsOf(Autodesk.AutoCAD.DatabaseServices.Polyline pl)
        {
            var r = new List<double[]>(pl.NumberOfVertices);
            for (int k = 0; k < pl.NumberOfVertices; k++) { var a = pl.GetPoint2dAt(k); r.Add(new[] { a.X, a.Y }); }
            return r;
        }
        static void SetPts(Autodesk.AutoCAD.DatabaseServices.Polyline pl, List<double[]> pts)
        {
            while (pl.NumberOfVertices > pts.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
            for (int v = 0; v < pts.Count; v++)
            {
                var pt = new Point2d(pts[v][0], pts[v][1]);
                if (v < pl.NumberOfVertices) pl.SetPointAt(v, pt); else pl.AddVertexAt(v, pt, 0, 0, 0);
            }
        }
        var grp = (Autodesk.AutoCAD.DatabaseServices.Group)tr.GetObject(gid, OpenMode.ForRead);
        // ① 짝 표(관 이름 → 선) — 도면 · 그림 묶음이 바뀌었으면 새로 훑는다
        if (_mlMap == null || _mlDb != db.UnmanagedObject || _mlGroup != gid)
        {
            LastModelScan = "";
            var map = new Dictionary<string, (ObjectId, int)>();
            var loose = new List<(ObjectId Id, int Hash, int Rev, List<double[]> Pts)>();
            foreach (ObjectId id in grp.GetAllEntityIds())
            {
                if (id.IsNull || id.IsErased || id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(id, OpenMode.ForRead);
                if (pl.LayerId != layer) continue;
                if (!Ours(pl)) continue;      // 묶음에 든 남의 선(우리 표식 없음)은 안 건드림
                var pts = PtsOf(pl);
                string tag = TagOf(pl);
                if (tag.Length > 0 && !map.ContainsKey(tag)) { map[tag] = (id, PtsHash(pts)); continue; }
                var rev = new List<double[]>(pts); rev.Reverse();
                loose.Add((id, PtsHash(pts), PtsHash(rev), pts));
            }
            if (loose.Count > 0)
            {
                // 표식 없는 옛 선 — 모양이 똑같은 관에 이름을 단다(뒤집힌 차례도) · 짝 없는 선은 지움(아래 ③ 이 새로 그림)
                var byHash = new Dictionary<int, string>();
                foreach (var (id, pts) in want) if (!map.ContainsKey(id)) byHash.TryAdd(PtsHash(pts), id);
                // [독립 검토 1211 중간 1] 짝 없는 선을 그냥 지우면 안 된다 — 같은 레이어에 해석 결과 선 · 펌프/밸브 토막 · 관망에서 빠진 관의 선도 있다.
                //   짝 없는 선은 «아직 선이 없는 새 관들이 그 선을 온전히 덮을 때»(= 나뉘어 토막이 된 옛 선)만 지우고, 그 밖은 그대로 둔다.
                var later = new List<(ObjectId Id, List<double[]> Pts)>();
                foreach (var (oid, h, hr, lpts) in loose)
                {
                    string? hit = byHash.TryGetValue(h, out var a) ? a : byHash.TryGetValue(hr, out var b) ? b : null;
                    if (hit == null || map.ContainsKey(hit)) { later.Add((oid, lpts)); continue; }
                    try
                    {
                        var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(oid, OpenMode.ForWrite);
                        SetTag(pl, hit); map[hit] = (oid, hit == a ? h : hr); byHash.Remove(h); byHash.Remove(hr);
                    }
                    catch (System.Exception ex) { LastModelScan += " · 못 고침: " + ex.Message; }
                }
                var bare = want.Where(kv => !map.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
                foreach (var (oid, lpts) in later)
                {
                    if (bare.Count == 0) break;
                    double x0 = lpts.Min(q => q[0]) - 0.01, x1 = lpts.Max(q => q[0]) + 0.01, y0 = lpts.Min(q => q[1]) - 0.01, y1 = lpts.Max(q => q[1]) + 0.01, covered = 0;
                    foreach (var w in bare)
                    {
                        if (w[0][0] < x0 || w[0][0] > x1 || w[0][1] < y0 || w[0][1] > y1) continue;
                        if (w.All(q => DistToLine(lpts, q) <= 1e-3)) covered += LenOf(w);
                    }
                    double len = LenOf(lpts);
                    if (len <= 1e-9 || covered < len * 0.999) continue;
                    try
                    {
                        var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(oid, OpenMode.ForWrite);
                        pl.Erase(); nGone++;
                    }
                    catch (System.Exception ex) { LastModelScan += " · 못 지움: " + ex.Message; }
                }
            }
            LastModelScan = LastModelScan + $" ← 묶음 {grp.NumEntities} · 이름표 있는 선 {map.Count} · 이름표 없는 선 {loose.Count} · 관 {want.Count}";
            _mlMap = map; _mlDb = db.UnmanagedObject; _mlGroup = gid;
        }
        var cur = _mlMap;
        foreach (var kv in cur) { if (!kv.Value.Id.IsErased) { template = kv.Value.Id; break; } }
        // ② 없어진 관의 선 지움
        foreach (string id in cur.Keys.Where(k => !want.ContainsKey(k)).ToList())
        {
            try { var oid = cur[id].Id; if (!oid.IsNull && !oid.IsErased) { tr.GetObject(oid, OpenMode.ForWrite).Erase(); nGone++; } }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            cur.Remove(id);
        }
        // ③ 모양이 바뀐 관 · 새 관
        BlockTableRecord? ms = null;
        var added = new ObjectIdCollection();
        foreach (var (id, pts) in want)
        {
            int h = PtsHash(pts);
            if (cur.TryGetValue(id, out var have) && !have.Id.IsNull && !have.Id.IsErased)
            {
                if (have.Hash == h) continue;
                try
                {
                    var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(have.Id, OpenMode.ForWrite);
                    SetPts(pl, pts); cur[id] = (have.Id, h); nFix++;
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                continue;
            }
            try
            {
                ms ??= (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var more = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                if (!template.IsNull && !template.IsErased) more.SetPropertiesFrom((Entity)tr.GetObject(template, OpenMode.ForRead));
                more.LayerId = layer; more.ColorIndex = 8;      // 기존 관의 회색 — 본뜬 선이 판정 색(빨강 · 초록)이어도 새 관은 회색으로
                SetPts(more, pts);
                var nid = ms.AppendEntity(more); tr.AddNewlyCreatedDBObject(more, true);
                SetTag(more, id);
                added.Add(nid); cur[id] = (nid, h); nNew++;
            }
            catch (System.Exception ex) { PipeLog.Line("[관망] 모형 관 선 그리기 — " + ex.Message); }
        }
        if (added.Count > 0) { grp.UpgradeOpen(); grp.Append(added); }
        if (relock) layerRec.IsLocked = true;
        tr.Commit();
        return (nFix, nNew, nGone);
    }
    /// <summary>모형 그림을 새로 그렸거나 지움 — 짝 표를 버린다(다음 맞춤에서 다시 훑음).</summary>
    internal static void ModelLinksForget() => _mlMap = null;

    private static readonly HashSet<IntPtr> _roadLayersOff = new();      // 도로 레이어를 한 번 꺼 둔 도면
    internal static int Draw(Document doc, RawNet raw, NetRepair.Built? built, HydroResult? res, List<HydroCriteria.Verdict>? verdicts, IEnumerable<NetIssue>? issues, double scale,
        IReadOnlyList<NetRepair.MeterLink>? links = null, IReadOnlyList<List<P2>>? joins = null, Func<P2, (string Dia, string Dong)>? svcAttr = null)
    {
        var db = doc.Database;
        double f = Math.Max(1, scale) / 1000.0;
        using var tr = db.TransactionManager.StartTransaction();
        _mlMap = null;      // 그림을 새로 그림 — 연동의 «관 이름 → 선» 짝 표는 다음 맞춤에서 다시 훑는다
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
        // ★[JACK 1210 «급수관은 EPANET 에만 안 넣은 것이고 그려는 진 것이니 표현 · 그때 쓴 도로 경계와 중심선은 레이어를 꺼» · 스샷 «중심선만 보여 — 경계는 안 가져온 것 같은데»]
        //   도로 경계 면도 모형에 그린다(전: 받아 쓰기만 하고 안 그려 안 받은 것처럼 보임) · 도로 중심선 · 경계 레이어는 도면마다 처음 한 번 꺼 둔다(켜서 볼 수 있음)
        if (raw.RoadAreas.Count > 0)
        {
            ObjectId la = CivilUtil.EnsureLayer(db, tr, LRoadArea, 9);
            foreach (var a in raw.RoadAreas)
                foreach (var ring in a.Rings)
                {
                    if (ring.Count < 3) continue;
                    var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    for (int i = 0; i < ring.Count; i++) pl.AddVertexAt(i, new Point2d(ring[i].X, ring[i].Y), 0, 0, 0);
                    pl.Closed = true;
                    Put(pl, la, 256);
                }
        }
        if ((raw.Roads.Count > 0 || raw.RoadAreas.Count > 0) && _roadLayersOff.Add(db.UnmanagedObject))
        {
            var layTbl = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (string name in new[] { LRoad, LRoadArea })
                if (layTbl.Has(name) && tr.GetObject(layTbl[name], OpenMode.ForRead) is LayerTableRecord rec && !rec.IsOff && db.Clayer != rec.ObjectId) { rec.UpgradeOpen(); rec.IsOff = true; }
        }
        // 기존 급수관(해석에는 안 들어감)도 모형에 보인다
        if (raw.Services.Count > 0)
        {
            ObjectId lsv = CivilUtil.EnsureLayer(db, tr, LService, 4);
            foreach (var sp in raw.Services)
            {
                if (sp.Pts.Count < 2 || sp.Source.StartsWith("DWG:", StringComparison.Ordinal)) continue;      // 도면에서 고른 급수관은 원래 선이 있다
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int i = 0; i < sp.Pts.Count; i++) pl.AddVertexAt(i, new Point2d(sp.Pts[i].X, sp.Pts[i].Y), 0, 0, 0);
                Put(pl, lsv, 256);
            }
        }
        // 관: 해석용 관망이 있으면 그 관(보정 뒤) · 없으면 불러온 그대로
        var idOfRaw = new Dictionary<int, string>();
        if (built != null) for (int k = 0; k < built.Net.Pipes.Count; k++) idOfRaw[built.PipeOf[k]] = built.Net.Pipes[k].Id;
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            var p = raw.Pipes[i];
            if (p.Pts.Count < 2) continue;
            // ★[JACK 1210 «도면에서 고른 배수관로가 원래 선과 생성된 선으로 모형에 중복»] 도면에서 고른 관은 원래 선이 모형에 이미 있다 → 다시 안 그린다.
            //   해석 결과를 그릴 때(res)만 전처럼 그 위에 판정 색 선을 올린다
            if (res == null && p.Source.StartsWith("DWG:", StringComparison.Ordinal)) continue;
            string id = built != null && idOfRaw.TryGetValue(i, out string? bid) ? bid : "P" + (raw.Pipes[i].Uid.Length > 0 ? raw.Pipes[i].Uid : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool cut = built != null && built.Cut.Contains(i);
            short color = cut ? (short)30 : bad.ContainsKey("P:" + id) ? (short)1 : good.Contains("P:" + id) ? (short)3 : p.Existing ? (short)8 : (short)5;
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int k = 0; k < p.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(p.Pts[k].X, p.Pts[k].Y), 0, 0, 0);
            // ★[JACK 1210 «선이 두께가 주어진 채로 불러져서 오류 확인이 힘들어»] 두께 없는 선으로 — 검증에서 크게 확대하면 0.5 m 폭의 띠가 겹침 · 벌어진 끝 · 길이 0 을 가렸다.
            //   해석 결과를 그릴 때(res)만 전처럼 폭을 준다(부적합 관을 굵게)
            if (res != null) pl.ConstantWidth = (bad.ContainsKey("P:" + id) ? 0.9 : 0.5) * f;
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
                // ★[JACK 1210 스샷 «INP 생성 후 나오는 원이 뭐지 — 헷갈리니까 이유 없으면 삭제해»] 해석 결과가 없을 때는 절점 원을 안 그린다(배수지 표시만)
                //   — 결과가 있을 때만 판정 색 원 + 수압 글. 연동 중의 절점은 절점 기호(끌어 옮기는 것)가 따로 보여 준다
                if (res == null && !src) continue;
                short color = src ? (short)5 : bad.ContainsKey("N:" + n.Id) ? (short)1 : good.Contains("N:" + n.Id) ? (short)3 : (short)7;
                Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, (src ? 2.2 : 1.0) * f), ln, color);
                if (src) { Put(new Circle(new Point3d(n.X, n.Y, 0), Vector3d.ZAxis, 3.0 * f), ln, color); Text(n.X + 3.5 * f, n.Y, $"{n.Label} H={n.Head:0.0}", color, 2.5); }
                else if (res != null && res.Nodes.TryGetValue(n.Id, out var o)) Text(n.X + 1.5 * f, n.Y - 2.6 * f, $"{o.Pressure:0.0} m", color, 1.8);
            }
        if ((links != null && links.Count > 0) || (joins != null && joins.Count > 0))
        {
            // ★[JACK 1210 «급수관을 가져온 것(원본)과 프로그램이 만들어낸 것을 별도로 구분»] 만든 급수관 = «DHP-관망-급수관(자동)»(노랑) · 가져온 급수관 = «DHP-관망-급수관»(하늘)
            ObjectId ls = CivilUtil.EnsureLayer(db, tr, LServiceAuto, 2);
            // [JACK 1211] 토막마다 선 하나 → 이어진 폴리선(긴 길부터 한 줄 · 나머지는 닿는 데까지)
            // ★[JACK 1211 «만들어진 급수관에도 OD 를 급수관자동이라는 이름으로 — 관리번호 자동 · 상수관용도 = 급수관 · 상수관번호 = 모 배수관 관리번호 · 나머지는 빈칸»]
            using var svcOd = ServiceOd.Open(db);
            int odNo = 0, odOk = 0;
            int odDia = 0, odDong = 0;
            foreach (var (sp, main, meter) in NetRepair.ServicePolysWith(links ?? Array.Empty<NetRepair.MeterLink>()))
            {
                var spl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int k = 0; k < sp.Count; k++) spl.AddVertexAt(k, new Point2d(sp[k].X, sp[k].Y), 0, 0, 0);
                Put(spl, ls, 256);
                string mainId = main >= 0 && main < raw.Pipes.Count && raw.Pipes[main].Props.TryGetValue(NetRepair.IdKey, out string? mid) ? mid : "";
                // [JACK 1214 «SAA005(자동작성)도 OD — 구경 · 관리번호 · 지물부호 · 행정구역 · 상수관용도 · 상수관번호»] 구경 · 행정구역 = 그 선을 낸 계량기의 칸
                var (aDia, aDong) = svcAttr != null && meter >= 0 && meter < raw.Meters.Count ? svcAttr(raw.Meters[meter].At) : ("", "");
                if (aDia.Length > 0) odDia++;
                if (aDong.Length > 0) odDong++;
                if (svcOd != null && ServiceOd.Put(svcOd, spl, $"SA{++odNo:00000}", mainId, aDia, aDong)) odOk++;
            }
            if (svcOd != null) PipeLog.Line($"[관망] 급수관(자동) {odNo:N0}줄 · 객체 자료(OD) «급수관자동» {odOk:N0}줄 · 구경 {odDia:N0} · 행정구역 {odDong:N0}");
            if (joins != null)
                foreach (var j in joins)
                {
                    if (j.Count < 2) continue;
                    var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    for (int k = 0; k < j.Count; k++) pl.AddVertexAt(k, new Point2d(j[k].X, j[k].Y), 0, 0, 0);
                    Put(pl, ls, 256);
                }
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
            foreach (var sp in NetRepair.ServicePolys(built.Links))
            {
                var spl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                for (int k = 0; k < sp.Count; k++) spl.AddVertexAt(k, new Point2d(sp[k].X, sp[k].Y), 0, 0, 0);
                Put(spl, lm, 140);
            }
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
