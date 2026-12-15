using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>불러온 관 하나(꺾은선) — 도면의 선 또는 SHP 의 한 조각.</summary>
public sealed class RawPipe
{
    public List<P2> Pts { get; set; } = new();
    /// <summary>
    /// ★[JACK 1203 «밸브 · 펌프는 원본 EPANET 도 선 형태 — 관이 잘리고 선 하나가 가운데 들어가는 느낌»] 종류: "" = 관 · "Valve" · "Pump".
    /// 밸브 · 펌프의 선 길이는 «보이기 위한 길이»일 뿐 수리 길이가 아니다. 속성(Type · Setting · Curve · Power · Speed · Status)은 Props 에.
    /// </summary>
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Props { get; set; } = new();
    /// <summary>관경(mm · 속성에서). 0 = 모름.</summary>
    public double DiaMm { get; set; }
    public double Rough { get; set; } = 110;
    public bool Existing { get; set; } = true;
    /// <summary>원본(SHP 의 줄 번호 · 도면 객체 핸들 · 노선 이름).</summary>
    public string Source { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>여러 조각으로 된 도형(multi-part)에서 나눠 읽은 것인가.</summary>
    public bool FromMulti { get; set; }
    /// <summary>불러온 묶음의 이름(SHP 파일 이름 · «도면») — 창의 «불러온 목록»에서 묶음째 지우거나 다시 맞춘다.</summary>
    public string Layer { get; set; } = "";
    /// <summary>
    /// ★[EPANET 모드 계획 4-3] 한 번 받으면 안 바뀌는 고유 번호 — 관 이름(«P» + 번호)이 목록의 차례가 아니라 이것에서 나온다.
    /// 그래서 관을 더하거나 지우거나 나눠도 다른 관의 이름과 거기 넣어 둔 값이 흔들리지 않는다. 지운 번호는 다시 쓰지 않는다.
    /// </summary>
    public string Uid { get; set; } = "";
    /// <summary>나뉘어 생긴 관이면 원래 관의 고유 번호(값은 물려받는다).</summary>
    public string Parent { get; set; } = "";
    /// <summary>양 끝의 관 중심 높이(m) — 종단이 있는 신설 노선. 있으면 절점 표고가 지표면 어림 대신 이 값.</summary>
    public double? ZFrom { get; set; }
    public double? ZTo { get; set; }
    /// <summary>해석에 쓸 길이(m) — 종단을 따라 잰 길이. 없으면 평면 길이.</summary>
    public double? Len { get; set; }
    public double HydLength => Len is double l && l > 0 ? l : Length;

    public double Length { get { double l = 0; for (int i = 0; i + 1 < Pts.Count; i++) l += Dist(Pts[i], Pts[i + 1]); return l; } }
    internal static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    public static double DistPublic(P2 a, P2 b) => Dist(a, b);
}

/// <summary>급수 계량기(점) — 수용가번호로 사용량 표와 잇는다. 신설 관의 수요점도 같은 꼴(번호 없이 수요량만).</summary>
public sealed class RawMeter
{
    public P2 At { get; set; }
    public string Key { get; set; } = "";
    /// <summary>수요량(L/s) — 사용량 표에서 찾아 넣거나 직접 넣은 값.</summary>
    public double Demand { get; set; }
    /// <summary>사용량 표에서 못 찾았는가.</summary>
    public bool NoUsage { get; set; }
    /// <summary>[JACK 1211 «실패한 목록만 뜨게 하고 실패 사유»] 사용량을 못 실은 까닭(짧게) — 실었으면 null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UseFail { get; set; }
    public string Layer { get; set; } = "";
    /// <summary>원본 SHP 의 줄 번호(1부터 · 불러올 때의 줄) — 0 = 모름(도면에서 고른 것 · 옛 묶음). 계량기 표에서 원본 DBF 줄을 찾는 데 쓴다.</summary>
    public int Row { get; set; }
    /// <summary>계량기 표에서 고친 칸(«DBF:열 이름» → 값) — 고친 칸만 지닌다(원본 파일은 그대로).</summary>
    public Dictionary<string, string> Props { get; set; } = new();
}

/// <summary>도로(중심선 + 폭) — 급수관은 도로를 따라 놓이므로, 계량기를 «같은 도로의 배수관»에 잇는 데 쓴다.</summary>
public sealed class RoadLine
{
    public List<P2> Pts { get; set; } = new();
    public double Width { get; set; } = 8;
}

/// <summary>
/// ★[JACK 1210] 도로 경계 면 하나 — 고리들(첫째 = 바깥 테두리 · 나머지 = 구멍: 도로로 둘러싸인 블록).
/// 안팎은 «홀짝»으로 가린다(고리를 홀수 번 건너면 안) — 구멍 속의 다른 도로는 다른 면으로 따로 온다.
/// </summary>
public sealed class RoadArea
{
    public List<List<P2>> Rings { get; set; } = new();
}

/// <summary>공급 점(배수지 · 수원) — 가장 가까운 절점이 수두 고정 점이 된다.</summary>
public sealed class RawSource
{
    public P2 At { get; set; }
    public double Head { get; set; }
    public string Label { get; set; } = "배수지";
    /// <summary>탱크인가 · 그 속성(Elev · InitLevel · MinLevel · MaxLevel · Diameter · MinVol · VolCurve · Overflow · MixModel …). 배수지면 Head 만 쓴다.</summary>
    public bool Tank { get; set; }
    public Dictionary<string, string> Props { get; set; } = new();
    private double Pv(string k) => Props.TryGetValue(k, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : 0;
    /// <summary>물 표면의 높이 — 배수지 = Head · 탱크 = 바닥 표고 + 처음 수위.</summary>
    public double Level => Tank ? Pv("Elev") + Pv("InitLevel") : Head;
}

/// <summary>불러온 관망 자료 한 벌(보정 전 · 후).</summary>
/// <summary>
/// 절점의 이름을 자리로 기억하는 책 — 같은 자리(오차범위 안)의 절점은 관망을 다시 만들어도 같은 이름을 받는다.
/// 그래서 절점에 넣어 둔 값(수요 · 표고 · 수두)이 노선을 더하거나 옮겨도 제 자리를 찾는다.
/// </summary>
public sealed class NodeBook
{
    public sealed class Mark { public double X { get; set; } public double Y { get; set; } public int N { get; set; } }
    public List<Mark> Marks { get; set; } = new();
    public int Next { get; set; } = 1;
    private Dictionary<(long, long), List<Mark>>? _cells;
    private const double Cell = 1.0;

    /// <summary>
    /// 그 자리의 절점 번호 — 책에 있으면 그 번호, 없으면 새 번호를 적는다.
    /// taken = 이번에 만드는 관망에서 이미 준 번호. 서로 다른 두 절점이 같은 번호를 받으면 안 된다
    /// (JACK 1202 실자료: 1 ~ 2 cm 떨어진 두 절점이 같은 번호를 받아 «절점 이름 겹침 · 양 끝이 같은 절점»으로 해석이 거절됐다) → 이미 준 번호는 건너뛴다.
    /// </summary>
    /// <summary>절점을 옮겼다 — 그 자리의 이름표를 새 자리로(이름이 따라간다). 그 자리에 이름표가 없으면 아무것도 안 한다.</summary>
    public bool Move(P2 from, P2 to, double tol)
    {
        double r = Math.Max(tol, 0.02);
        Mark? best = null; double bd = r;
        foreach (var m in Marks)
        {
            double d = Math.Sqrt((m.X - from.X) * (m.X - from.X) + (m.Y - from.Y) * (m.Y - from.Y));
            if (d <= bd) { bd = d; best = m; }
        }
        if (best == null) return false;
        best.X = to.X; best.Y = to.Y;
        _cells = null;
        return true;
    }

    /// <summary>이름표의 자리를 통째로 갈아 넣는다(좌표계를 바꿀 때 — 번호는 그대로).</summary>
    public void SetAll(IEnumerable<(int N, double X, double Y)> marks)
    {
        Marks = marks.Select(m => new Mark { N = m.N, X = m.X, Y = m.Y }).ToList();
        _cells = null;
    }

    /// <summary>
    /// 여러 자리를 한꺼번에 옮긴다 — 이름표마다 옮기기 전 자리로 짝을 찾는다(앞의 옮김이 뒤의 옮김에 걸려 두 번 옮겨지지 않게 — 거울 자리 ↔ 제자리가 서로 맞물릴 때).
    /// ★[4차 검토 1205 보통] 0.66 거울 복사 선을 제자리로 옮길 때 그 끝의 절점 이름(넣은 수요 · 표고)이 따라가게.
    /// </summary>
    public int MoveMany(IReadOnlyList<(P2 From, P2 To)> moves, double tol)
    {
        if (moves.Count == 0) return 0;
        double r = Math.Max(tol, 0.02);
        var plan = new List<(Mark M, P2 To)>();
        foreach (var m in Marks)
        {
            double bd = r; P2? to = null;
            foreach (var (f, t) in moves)
            {
                double d = Math.Sqrt((m.X - f.X) * (m.X - f.X) + (m.Y - f.Y) * (m.Y - f.Y));
                if (d <= bd) { bd = d; to = t; }
            }
            if (to is P2 tp) plan.Add((m, tp));
        }
        foreach (var (m, to) in plan) { m.X = to.X; m.Y = to.Y; }
        if (plan.Count > 0) _cells = null;
        return plan.Count;
    }

    /// <summary>모든 이름표를 한꺼번에 옮긴다(관망 전체를 옮길 때 — 이름이 따라간다).</summary>
    public void ShiftAll(double dx, double dy)
    {
        foreach (var m in Marks) { m.X += dx; m.Y += dy; }
        _cells = null;
    }

    public int At(P2 p, double tol, HashSet<int>? taken = null)
    {
        if (_cells == null)
        {
            _cells = new();
            foreach (var m in Marks) Put(m);
        }
        double r = Math.Max(tol, 0.02);
        long cx = (long)Math.Floor(p.X / Cell), cy = (long)Math.Floor(p.Y / Cell);
        Mark? best = null; double bd = r;
        for (long ix = cx - 1; ix <= cx + 1; ix++)
            for (long iy = cy - 1; iy <= cy + 1; iy++)
                if (_cells.TryGetValue((ix, iy), out var l))
                    foreach (var m in l)
                    {
                        double d = Math.Sqrt((m.X - p.X) * (m.X - p.X) + (m.Y - p.Y) * (m.Y - p.Y));
                        if (d <= bd && (taken == null || !taken.Contains(m.N))) { bd = d; best = m; }
                    }
        if (best != null) { taken?.Add(best.N); return best.N; }
        var nm = new Mark { X = p.X, Y = p.Y, N = Next++ };
        Marks.Add(nm); Put(nm);
        taken?.Add(nm.N);
        return nm.N;
    }

    private void Put(Mark m)
    {
        var key = ((long)Math.Floor(m.X / Cell), (long)Math.Floor(m.Y / Cell));
        (_cells!.TryGetValue(key, out var l) ? l : _cells[key] = new()).Add(m);
    }
}

public sealed class RawNet
{
    /// <summary>다음에 줄 관 고유 번호(지운 번호를 다시 쓰지 않으려고 따로 센다).</summary>
    public int NextUid { get; set; } = 1;
    public string NewUid() => (NextUid++).ToString(System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>고유 번호가 없는 관에 번호를 준다(옛 자료 · 막 불러온 관).</summary>
    public void EnsureUids()
    {
        foreach (var p in Pipes)
            if (p.Uid.Length > 0 && int.TryParse(p.Uid, out int n) && n >= NextUid) NextUid = n + 1;
        var seen = new HashSet<string>();
        foreach (var p in Pipes)
            if (p.Uid.Length == 0 || !seen.Add(p.Uid)) { p.Uid = NewUid(); seen.Add(p.Uid); }
    }
    public List<RawPipe> Pipes { get; } = new();
    /// <summary>★[JACK 1210] 기존 급수관(해석에는 안 넣음 — 계량기 수요를 배수관으로 보내는 길로만 씀 · ServiceTree).</summary>
    public List<RawPipe> Services { get; } = new();
    /// <summary>★[JACK 1210] 도로 땅의 면(수치지도 도로경계 — 브이월드 lt_c_n3a0010000) — 급수관이 지나갈 수 있는 곳(ServiceTree).</summary>
    public List<RoadArea> RoadAreas { get; } = new();
    /// <summary>[JACK 1210 «건물 경계도 가져와서 — 계량기에서 가장 가까운 도로까지 이을 때 건물 경계는 침범하지 않게»] 건물 경계 면(급수관 인입선이 피해 갈 것).</summary>
    public List<RoadArea> Buildings { get; } = new();
    /// <summary>★[JACK 1211 «임상도도 반영해서 임목구간은 피해서 작성 — 나무가 심어진 곳 아래로 관을 매설하지는 않으니까»] 나무가 선 땅의 면(임상도 · 구멍 고리 포함) — 급수관 인입선이 피해 갈 것.</summary>
    public List<RoadArea> Forests { get; } = new();
    public List<RawMeter> Meters { get; } = new();
    public List<RoadLine> Roads { get; } = new();
    public List<RawSource> Sources { get; } = new();
}

/// <summary>검사 종류 — 수자원공사 DrPipe «관망도 검증»의 검사를 본뜬 것(JACK 1202 스샷).</summary>
public enum NetCheck
{
    /// <summary>관 길이가 오차범위 이하.</summary>
    ShortPipe,
    /// <summary>도형이 겹쳐 입력됨.</summary>
    Duplicate,
    /// <summary>여러 조각으로 된 도형(multi-part) — 읽을 때 조각마다 나눴다.</summary>
    MultiPart,
    /// <summary>연결 자리에서 관이 안 나뉨(다른 관의 끝이 이 관의 가운데에 닿음).</summary>
    Unsplit,
    /// <summary>끝이 살짝 떨어짐(닿아야 할 것이 보정범위 안에서 벌어짐).</summary>
    Gap,
    /// <summary>가운데끼리 엇갈림(절점 없는 교차) — 이어진 것인지 사람이 정한다.</summary>
    Cross,
    /// <summary>독립 관로(큰 관망과 떨어진 작은 덩어리).</summary>
    Isolated,
    /// <summary>관경 없음.</summary>
    NoDia,
    /// <summary>계량기가 관에서 너무 멂.</summary>
    MeterFar,
}

/// <param name="Other">★[JACK 1208 «설명엔 오류 사유만 · 목록에 대상 관 · 원인 관 두 개를 같이»] 이 오류를 함께 만든 다른 관(원인 관)의 번호 — 겹친 짝 · 끝이 닿은 관 · 끝이 붙을 관 · 엇갈린 관. 없으면 −1.</param>
/// <param name="Group">★[JACK 1208 «독립 관로는 관 객체별이 아니라 그 독립 관로 그룹으로»] 독립 관로의 덩어리 번호(같은 덩어리의 관은 같은 번호) — 그 밖에는 −1.</param>
/// <param name="How">★[JACK 1208 «안 나뉨을 분리 — 연장 미달 · 스냅됐는데 안 나뉨 · 넘어가서 안 나뉨»] 벌어진 끝의 갈래: TRIM(넘어감) · EXTEND(미달) · JOIN(끝끼리) · BESIDE(곁을 지남) · 그 밖에는 빈 값.</param>
/// <param name="LinkD">★[JACK 1210 «흐름상 끊어진 관로는 오차범위와 관계없이 찾아져야»] 독립 관로 덩어리가 다른 관과 가장 가까운 «끊긴 자리»의 거리(m) — 못 찾았으면(찾는 반경 밖) −1.
/// LinkFrom = 옮길 끝 · LinkTo = 붙을 자리(LinkPipe 위) · LinkOwn = 옮길 끝의 관.</param>
public sealed record NetIssue(NetCheck Kind, int Pipe, P2 At, string Text, bool Fixable, int Other = -1, int Group = -1, string How = "",
    double LinkD = -1, P2 LinkFrom = default, P2 LinkTo = default, int LinkPipe = -1, int LinkOwn = -1);

public sealed class RepairOptions
{
    /// <summary>오차범위(m) — 이보다 가까우면 같은 점 · 이보다 짧으면 길이 0.</summary>
    public double Tol { get; set; } = 0.01;
    /// <summary>보정범위(m) — 끝이 이 안에서 벌어져 있으면 붙인다(DrPipe «시설물 및 계량기 보정범위»).</summary>
    public double Gap { get; set; } = 1.0;
    /// <summary>독립 관로로 보는 덩어리의 관 수(이하).</summary>
    public int IsolatedMax { get; set; } = 5;
    /// <summary>계량기를 잇는 거리의 한도(m).</summary>
    public double MeterRange { get; set; } = 100;
    /// <summary>★[JACK 1210 스샷 «보정은 했지만 짜투리가 안 지워졌어»] 분할오류를 고칠 때, 나눈 자리 너머로 삐져나온 막힌 토막이 이 길이(m) 이하면 지운다(넘어가서 그린 끝).</summary>
    public double StubMax { get; set; } = 0.5;
    /// <summary>[JACK 1210] 닿은 자리 둘레에서 절점을 찾는 반지름(m) — 그 안에 절점이 있으면 나누지 않고 그 절점에 붙인다(몇 cm 관이 안 생기게).</summary>
    public double NodeReach { get; set; } = 1.0;      // JACK 1210 «0.3 이라고 했는데 반지름 1 m 로 하자»
    /// <summary>★[JACK 1210] 보정범위(m) — 점 객체(계량기 · 밸브 · 사고이력 · 민원)가 관에서 이보다 멀면 «확인할 것»(검증의 «먼 계량기»). 해석 때 계량기를 잇는 한도(MeterRange)와는 따로.</summary>
    public double SnapRange { get; set; } = 5;
    /// <summary>가운데끼리 엇갈린 곳도 잇는다(기본 = 잇지 않음 — 위아래로 지나가는 관일 수 있다).</summary>
    public bool JoinCross { get; set; }
    /// <summary>
    /// ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할이 되어야해»] 저장된 관끼리도 끝이 다른 관의 가운데에 닿으면 그 자리에서 나눈다(Join ②) —
    /// 도킹 EPANET 연동: 관이 모두 도면의 선(저장된 관)이라 신설 노선끼리만 나누던 규칙으로는 분기가 안 생겼다. 도면의 선은 그대로 두고 관망을 만들 때마다 모양에서 센다.
    /// 저장하지 않는다(부르는 쪽이 그때그때 켬 — EPANET 모드의 «자동 분할 끔 = 캐드처럼 자유롭게»를 건드리지 않게).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool SplitStored { get; set; }
}

/// <summary>
/// ★[검토 1205 보통 2 · 낮음 L2] 나뉜 토막의 번호(«바탕_차례») 책 — 관망을 만들 때 나누기(NetRepair.Join ②)와 연동의 캐드 선 자르기(CutTees)가 같은 규칙을 쓴다(전: 두 곳에 복사).
///  · 바탕 = 나눌 관의 번호 · 앞서 나뉘어 생긴 토막(번호 «바탕_s» · 부모 = 바탕)이면 그 바탕이고 차례는 s 다음부터 — 한 선에서 나온 토막들이 한 차례를 나눠 쓴다
///  · 차례 = 시점에서 가까운 자리부터, 아직 안 쓰인 가장 작은 수(이미 있는 번호는 건너뜀 — 이름이 둘이 되지 않게)
/// 그래서 캐드 선을 몇 자리만 잘라 둔 관(선 끝 곁 · 잠김 · 앞서 못 자른 자리 · 노선 끝)도, 남은 자리를 관망이 나눌 때 하나도 안 자른 관망과 같은 이름이 된다.
/// </summary>
public sealed class TailBook
{
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>쓰고 있는 번호로 적는다.</summary>
    public void Take(string uid) { if (uid.Length > 0) _taken.Add(uid); }

    /// <summary>관 q 를 n 자리에서 나눌 때 뒤 토막의 번호(시점에서 가까운 자리 차례 — [i] = i 번째 자리에서 시작하는 뒤 토막) · 책에 적는다. 번호 없는 관이면 null.</summary>
    public string[]? Names(RawPipe q, int n)
    {
        if (q.Uid.Length == 0 || n <= 0) return null;
        string b = BaseOf(q, out int c);
        var res = new string[n];
        for (int i = 0; i < n; i++) res[i] = Next(b, ref c);
        return res;
    }

    /// <summary>바탕 b 에서 c 보다 큰, 안 쓰인 가장 작은 차례의 번호(«b_차례») · 책에 적고 c = 그 차례.</summary>
    public string Next(string b, ref int c)
    {
        while (true)
        {
            string u = b + "_" + (++c).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (_taken.Add(u)) return u;
        }
    }

    /// <summary>
    /// 관 q 의 바탕 번호 · 차례(s) — 번호가 «부모_s»(s 숫자)이면 바탕 = 부모 · 차례 s, 아니면 바탕 = 제 번호 · 차례 0.
    /// ★[검토 1205 N3] 이름을 정해 나눈 뒤 토막의 부모는 이 바탕(NetRepair.Split) — 숫자 번호의 토막(관 위 넣기 «57» · 부모 «5»)을 몇 자리만 잘라도 남은 자리의 번호가 같게.
    /// </summary>
    public static string BaseOf(RawPipe q, out int s)
    {
        s = 0;
        if (q.Parent.Length > 0 && q.Uid.Length > q.Parent.Length + 1 && q.Uid.StartsWith(q.Parent + "_", StringComparison.Ordinal)
            && int.TryParse(q.Uid.AsSpan(q.Parent.Length + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int k))
        { s = k; return q.Parent; }
        return q.Uid;
    }

    /// <inheritdoc cref="BaseOf(RawPipe, out int)"/>
    public static string BaseOf(RawPipe q) => BaseOf(q, out _);
}

/// <summary>
/// ★[JACK 1202 «관망해석은 관의 보정이 중요 — 기존 관망도에서 가져온 관은 여러 오류가 있어 자동으로 해결해야»]
/// 불러온 관망의 검증 · 자동 보정. 검사만(Check) 하거나, 고른 종류를 고친다(Fix). 고치는 차례:
///   겹친 도형 지우기 → 길이 0 지우기 → 벌어진 끝 붙이기 → 연결 자리에서 관 나누기 → (고르면) 엇갈린 곳 잇기 → 독립 관로 지우기.
/// </summary>
public static class NetRepair
{
    // ───────────────────────────────────────── 도형 도우미
    private static (P2 Q, double T, double D, int Seg) Project(RawPipe p, P2 a)
    {
        double best = double.MaxValue, bt = 0, acc = 0, total = p.Length;
        P2 bq = p.Pts[0]; int bseg = 0;
        for (int i = 0; i + 1 < p.Pts.Count; i++)
        {
            P2 s = p.Pts[i], e = p.Pts[i + 1];
            double dx = e.X - s.X, dy = e.Y - s.Y, l2 = dx * dx + dy * dy, l = Math.Sqrt(l2);
            double u = l2 < 1e-18 ? 0 : Math.Clamp(((a.X - s.X) * dx + (a.Y - s.Y) * dy) / l2, 0, 1);
            var q = new P2(s.X + dx * u, s.Y + dy * u);
            double d = RawPipe.Dist(a, q);
            if (d < best) { best = d; bq = q; bt = total > 0 ? (acc + l * u) / total : 0; bseg = i; }
            acc += l;
        }
        return (bq, bt, best, bseg);
    }

    private static (double X0, double Y0, double X1, double Y1) Box(RawPipe p)
        => (p.Pts.Min(q => q.X), p.Pts.Min(q => q.Y), p.Pts.Max(q => q.X), p.Pts.Max(q => q.Y));

    /// <summary>칸 격자 — 관의 네모가 걸친 칸마다 관 번호를 넣어 둔다(가까운 관만 견주려고).</summary>
    private sealed class Grid
    {
        private readonly Dictionary<(int, int), List<int>> _cells = new();
        private readonly double _size;
        public Grid(IReadOnlyList<RawPipe> pipes, double size)
        {
            _size = size;
            for (int i = 0; i < pipes.Count; i++)
            {
                if (pipes[i].Pts.Count < 2) continue;
                var b = Box(pipes[i]);
                for (int cx = Cell(b.X0); cx <= Cell(b.X1); cx++)
                    for (int cy = Cell(b.Y0); cy <= Cell(b.Y1); cy++)
                        (_cells.TryGetValue((cx, cy), out var l) ? l : _cells[(cx, cy)] = new()).Add(i);
            }
        }
        private int Cell(double v) => (int)Math.Floor(v / _size);
        public IEnumerable<int> Near(P2 p, double r)
        {
            var seen = new HashSet<int>();
            for (int cx = Cell(p.X - r); cx <= Cell(p.X + r); cx++)
                for (int cy = Cell(p.Y - r); cy <= Cell(p.Y + r); cy++)
                    if (_cells.TryGetValue((cx, cy), out var l)) foreach (int i in l) if (seen.Add(i)) yield return i;
        }
        public IEnumerable<int> Near(RawPipe p, double r)
        {
            var b = Box(p);
            var seen = new HashSet<int>();
            for (int cx = Cell(b.X0 - r); cx <= Cell(b.X1 + r); cx++)
                for (int cy = Cell(b.Y0 - r); cy <= Cell(b.Y1 + r); cy++)
                    if (_cells.TryGetValue((cx, cy), out var l)) foreach (int i in l) if (seen.Add(i)) yield return i;
        }
    }

    private static double CellSize(RawNet net) => Math.Clamp(net.Pipes.Count == 0 ? 50 : net.Pipes.Average(p => p.Length) * 2, 20, 500);

    /// <summary>끝점 묶기 — 오차범위 안의 끝점은 같은 절점. 돌려줌 = 관마다 (앞 절점, 뒤 절점) · 절점 자리.</summary>
    public static (List<(int A, int B)> Ends, List<P2> Nodes) Nodes(RawNet net, double tol)
    {
        var nodes = new List<P2>();
        var cells = new Dictionary<(long, long), List<int>>();
        double size = Math.Max(tol * 4, 0.05);
        int Find(P2 p)
        {
            long cx = (long)Math.Floor(p.X / size), cy = (long)Math.Floor(p.Y / size);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var l))
                        foreach (int i in l) if (RawPipe.Dist(nodes[i], p) <= tol) return i;
            nodes.Add(p);
            (cells.TryGetValue((cx, cy), out var c) ? c : cells[(cx, cy)] = new()).Add(nodes.Count - 1);
            return nodes.Count - 1;
        }
        var ends = new List<(int, int)>();
        foreach (var p in net.Pipes) ends.Add(p.Pts.Count >= 2 ? (Find(p.Pts[0]), Find(p.Pts[^1])) : (-1, -1));
        return (ends, nodes);
    }

    /// <summary>이어진 덩어리 — 관마다 덩어리 번호 · 덩어리마다 관 수.</summary>
    public static (int[] Comp, List<int> Sizes) Components(RawNet net, double tol)
    {
        var (ends, nodes) = Nodes(net, tol);
        var parent = Enumerable.Range(0, nodes.Count).ToArray();
        int Root(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var (a, b) in ends) if (a >= 0) parent[Root(a)] = Root(b);
        var map = new Dictionary<int, int>();
        var comp = new int[net.Pipes.Count];
        var sizes = new List<int>();
        for (int i = 0; i < net.Pipes.Count; i++)
        {
            if (ends[i].A < 0) { comp[i] = -1; continue; }
            int r = Root(ends[i].A);
            if (!map.TryGetValue(r, out int c)) { c = sizes.Count; map[r] = c; sizes.Add(0); }
            comp[i] = c; sizes[c]++;
        }
        return (comp, sizes);
    }

    /// <summary>★[JACK 1207(스샷) «상월돼서 조금 나간 건데 이게 오류로 잡히고 … 더 이상하게 수정해»] 관 a 가 관 b 를 그 끝 곁에서 이미 넘어갔는가(가운데끼리 엇갈림).
    /// 넘어간 관의 끝이 그 관 곁에 있는 것은 «벌어진 끝»이 아니다 — 넘어가서 조금 더 나간 것(붙이면 넘어간 선이 그 관으로 되돌아와 꺾인다).
    /// 곁 = 끝에서 보정범위의 5배 안(먼 데서 한 번 엇갈린 긴 관의 진짜 벌어진 끝은 그대로 잡게).</summary>
    static bool PassedOver(RawPipe a, RawPipe b, P2 end, RepairOptions o)
    {
        if (a.Pts.Count < 2) return false;
        bool atStart = RawPipe.Dist(a.Pts[0], end) <= RawPipe.Dist(a.Pts[^1], end);
        // [검토 1207 보통 1] 곧게 살짝 넘친 끝(T 자에서 스냅이 안 걸려 넘어감 — 엇갈린 자리가 끝의 마지막 곧은 마디 위)은 «넘어간 관»이 아니다 → 벌어진 끝으로 남겨 붙인다.
        //   넘어간 뒤 꺾이거나 굽어(상월 모양) 끝난 것만 뺀다.
        P2 lastA = PrevOf(a, atStart, o.Tol) ?? (atStart ? a.Pts[1] : a.Pts[^2]);      // [검토 1208 ⑤] 끝에 겹친 꼭짓점은 건너뜀(전: 끝 자신이 잡혀 곧게 넘친 끝도 «넘어간 관»으로 빠짐)
        foreach (var x in Crossings(a, b, o.Tol))
            if (RawPipe.Dist(x, end) <= o.Gap * 5 && SegDist(x, end, lastA) > o.Tol) return true;
        // ★[JACK 1207(스샷) «이런 건 보정 누르면 그냥 관이 사라져»] 짧은 분기관(급수관 토막)의 막힌 끝이 «자기가 붙어 있는 그 관» 곁 — 벌어진 것이 아니다
        //   (붙이면 양 끝이 같은 관 위에 놓여 그 관에 포개진다). 짧다 = 보정범위의 5배까지.
        //   [검토 1207 높음 2] 붙어 있다 = 반대쪽 끝이 그 관에서 보정범위 안이고 이 끝보다 그 관에 더 가까움 — 덜 붙은(몇 cm 벌어진) 분기관도, 어느 쪽부터 그렸든
        //   «막힌 끝»만 빠지고 «덜 붙은 끝»은 벌어진 끝으로 남아 붙는다.
        if (a.Length <= o.Gap * 5)
        {
            P2 other = atStart ? a.Pts[^1] : a.Pts[0];
            double dOther = Project(b, other).D;
            if (dOther <= o.Gap && dOther < Project(b, end).D) return true;
        }
        return false;
    }

    static double SegDist(P2 p, P2 a, P2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        double ex = p.X - a.X - t * dx, ey = p.Y - a.Y - t * dy;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>절점마다 붙은 관 번호.</summary>
    static List<int>[] PipesAt(List<(int A, int B)> ends, int nodeCount)
    {
        var at = new List<int>[nodeCount];
        for (int i = 0; i < ends.Count; i++)
        {
            if (ends[i].A < 0) continue;
            (at[ends[i].A] ??= new()).Add(i);
            if (ends[i].B != ends[i].A) (at[ends[i].B] ??= new()).Add(i);
        }
        return at;
    }

    /// <summary>★[JACK 1207(스샷 P69) «P69 라는 파이프와 붙어 있는데 왜 그러지» — 실측: 0.26 m 짜리 막힌 가지가 0.28 m 관을 거쳐 본관에 이어져 있는데, 그 본관이 끝에서 0.47 m 라 «안 닿은 끝»으로 잡힘]
    /// 그 절점에서 관을 따라 limit(m) 안에 닿는 절점들(절점 → 따라간 거리). 막힌 끝 곁의 관이 «이미 가까이 이어져 있는 관»인지 가릴 때 쓴다.</summary>
    static Dictionary<int, double> ReachNodes(IReadOnlyList<RawPipe> pipes, List<(int A, int B)> ends, List<int>[] at, int start, double limit)
    {
        var dist = new Dictionary<int, double> { [start] = 0 };
        var todo = new Queue<int>(); todo.Enqueue(start);
        while (todo.Count > 0 && dist.Count < 400)
        {
            int n = todo.Dequeue(); double d = dist[n];
            if (at[n] == null) continue;
            foreach (int i in at[n])
            {
                int m = ends[i].A == n ? ends[i].B : ends[i].A;
                double nd = d + pipes[i].Length;
                if (nd > limit || (dist.TryGetValue(m, out double old) && old <= nd)) continue;
                dist[m] = nd; todo.Enqueue(m);
            }
        }
        return dist;
    }

    /// <summary>후보 관 j 가 막힌 끝에서 관을 따라 가까이(reach) 이미 이어져 있고, 끝에서 가장 가까운 자리(q)도 그 이음 곁(limit 안)인가 — 그러면 벌어진 것이 아니다.
    /// (긴 관이 멀리 돌아와 제 시작 쪽을 놓친 끝은 q 가 이음 곁이어도 따라간 거리가 limit 를 넘어 그대로 잡힌다.)</summary>
    static bool JoinedNear(Dictionary<int, double> reach, (int A, int B) endsJ, IReadOnlyList<P2> nodes, P2 q, double limit)
        => endsJ.A >= 0 && ((reach.ContainsKey(endsJ.A) && RawPipe.Dist(q, nodes[endsJ.A]) <= limit) || (reach.ContainsKey(endsJ.B) && RawPipe.Dist(q, nodes[endsJ.B]) <= limit));

    // ───────────────────────────────────────── 벌어진 끝을 어떻게 붙일지
    /// <summary>★[JACK 1208(스샷) «끝점이 스냅 못 해서 넘어간 건데 — 넘어간 건 삭제하고 · 모자르면 잇고 끊어줘야 맞는 거야»] 막힌 끝을 곁의 관에 붙이는 방법.
    /// 실측(1208 · 관 30,714개 · 벌어진 끝 125건): 모자람 45 · 끝끼리 37 · 곁을 지남 31 · 넘어감 12.</summary>
    public enum GapHow
    {
        /// <summary>상대 관의 끝(절점) 곁 — 그 끝에 붙인다.</summary>
        Join,
        /// <summary>모자람 — 끝의 방향대로 곧게 늘리면 상대 관에 닿는다 → 늘려 붙이고 그 자리에서 상대 관을 나눈다.</summary>
        Extend,
        /// <summary>넘어감 — 마지막 곧은 마디가 상대 관을 건너 조금 더 나갔다 → 건넌 자리에서 자르고(넘친 끝을 버림) 그 자리에서 상대 관을 나눈다.</summary>
        Trim,
        /// <summary>곁을 지남 — 그 관을 향하지도 건너지도 않았고 상대 관의 끝 곁도 아니다 → 저절로 안 고친다(확인만).</summary>
        Beside,
    }

    /// <summary>끝의 «마지막 곧은 마디»의 안쪽 점 — 끝에서 오차범위 안의 꼭짓점(겹친 점 · 몇 mm 꼬리)은 끝과 한 묶음으로 보고 건너뛴다([검토 1208 ⑤ ⑧]). 없으면 null.</summary>
    static P2? PrevOf(RawPipe a, bool atStart, double tol)
    {
        P2 e = atStart ? a.Pts[0] : a.Pts[^1];
        for (int k = 1; k < a.Pts.Count; k++)
        {
            P2 q = atStart ? a.Pts[k] : a.Pts[a.Pts.Count - 1 - k];
            if (RawPipe.Dist(q, e) > tol) return q;
        }
        return null;
    }

    /// <summary>막힌 끝(관 a 의 atStart 쪽)을 관 b 에 붙이는 방법 · 붙일 자리 · 끝을 옮기는 거리.
    /// Back = 붙일 자리가 a 자신의 몸 위(이음점을 지나친 끝을 그 이음점으로 되돌려 자름 — 실측 1.7 cm).</summary>
    static (GapHow How, P2 To, double Move, bool Back) Aim(RawPipe a, bool atStart, RawPipe b, RepairOptions o)
    {
        P2 e = atStart ? a.Pts[0] : a.Pts[^1], far = atStart ? a.Pts[^1] : a.Pts[0];
        var pr = Project(b, e);
        P2? hit = null; GapHow how = GapHow.Beside; double reach = double.MaxValue;
        if (PrevOf(a, atStart, o.Tol) is { } prev)
        {
            double rx = e.X - prev.X, ry = e.Y - prev.Y, len = Math.Sqrt(rx * rx + ry * ry);
            for (int j = 0; j + 1 < b.Pts.Count; j++)
            {
                P2 c = b.Pts[j]; double sx = b.Pts[j + 1].X - c.X, sy = b.Pts[j + 1].Y - c.Y;
                double den = rx * sy - ry * sx;
                if (Math.Abs(den) < 1e-12) continue;
                double t = ((c.X - prev.X) * sy - (c.Y - prev.Y) * sx) / den, u = ((c.X - prev.X) * ry - (c.Y - prev.Y) * rx) / den;
                if (u < -1e-9 || u > 1 + 1e-9 || t < 0) continue;      // [검토 1208 ⑨] 상대 관의 안쪽 꼭짓점을 정확히 향한 끝도 잡게 여유
                double d = Math.Abs(t - 1) * len;      // 끝에서 그 자리까지(마디를 따라)
                bool trim = t <= 1;
                // [검토 1208 ④] 이미 건넌 자리(자름)가 뻗어 닿는 자리(늘림)보다 먼저 — 그다음 가까운 것
                // ★[JACK 1208(스샷) «만난 점을 기준으로 수정»] 비스듬히 만나면 관을 따라 잰 거리가 보정범위를 넘는다(직각 거리는 보정범위 안 — 후보가 된 까닭) →
                //   만난 점까지의 한계는 보정범위의 3배(전: 보정범위 — 넘으면 만난 점을 버리고 가장 가까운 자리(직각 방향)로 붙였다)
                if (d > o.Gap * 3 || (hit != null && (how == GapHow.Trim) != trim ? !trim : d >= reach)) continue;
                reach = d; hit = new P2(prev.X + rx * t, prev.Y + ry * t); how = trim ? GapHow.Trim : GapHow.Extend;
            }
        }
        // ★[JACK 1208(스샷) «만난 점을 기준으로 수정이 되어야 하는데 직각 방향으로 수정해 버리는 미리보기»] 건넌 자리 · 뻗어 닿는 자리가 있으면 그 자리가 붙일 자리다.
        //   전: 그 자리가 상대 관의 끝에서 보정범위의 반(0.5 m) 안이면 «그 끝»으로 끌어가 끝이 옆으로 꺾였다.
        //   이제: 그 자리가 상대 관의 끝과 사실상 같은 점(오차범위의 10배 — 처음 값 0.1 m)일 때만 그 끝으로(몇 cm 토막을 만들지 않게).
        //   건넌 · 닿는 자리가 없을 때(끝끼리 가까움)만 전처럼 가장 가까운 자리가 상대 관의 끝 곁이면 그 끝으로 — 두 끝 가운데 가까운 쪽([검토 1208 ⑦])
        P2 at = hit ?? pr.Q;
        P2 q0 = b.Pts[0], q1 = b.Pts[^1], qn = RawPipe.Dist(q0, at) <= RawPipe.Dist(q1, at) ? q0 : q1;
        // 끝을 옮기는 거리는 보정범위까지만(실측 1208: 1.5배로 넓히자 1.01 · 1.18 m 옮기는 것이 2건 — 창의 «보정범위»를 넘기지 않는다)
        if (RawPipe.Dist(qn, at) <= (hit != null ? o.Tol * 10 : o.Gap * 0.5) && RawPipe.Dist(qn, e) <= o.Gap)
        {
            // [검토 1208 ⑩] 제 반대쪽 끝으로 돌아와 붙으면 시작 = 끝인 관이 된다 → 안 붙인다
            if (RawPipe.Dist(qn, far) <= o.Tol) return (GapHow.Beside, pr.Q, pr.D, false);
            var self = Project(a, qn);
            double tail = (atStart ? self.T : 1 - self.T) * a.Length;      // 그 자리에서 끝까지(제 몸을 따라)
            return (GapHow.Join, qn, RawPipe.Dist(qn, e), self.D <= o.Tol && tail <= o.Gap * 1.5);
        }
        if (hit is { } x) return RawPipe.Dist(x, far) <= o.Tol ? (GapHow.Beside, pr.Q, pr.D, false) : (how, x, reach, false);
        return (GapHow.Beside, pr.Q, pr.D, false);
    }

    /// <summary>막힌 끝(관 i 의 atStart 쪽 · 절점 node)이 붙을 관을 고른다 — 판정(Check)과 보정(Fix)이 같은 규칙을 쓴다.
    /// 차례([검토 1208 ③ ④]): ① 이미 건넌 관(자름) ② 늘림 · 상대 관 끝에 붙임 — 그려진 것을 지우지 않는 보정 ③ 제 몸 위의 이음점으로 되돌려 자름(다른 길이 없을 때만 — 진짜 T 뒤로 더 가는 끝을 자르지 않게)
    /// ④ 곁을 지남(확인만). 같은 차례에서는 끝을 가장 조금 옮기는 관. 곁에 관이 없거나 끝이 이미 어느 관에 닿아 있으면 null.</summary>
    static (int Pipe, GapHow How, P2 To, double Move)? PickGap(IReadOnlyList<RawPipe> pipes, IEnumerable<int> cand, int i, bool atStart, int node,
        List<(int A, int B)> ends, IReadOnlyList<P2> nodes, List<int>[] pipesAt, RepairOptions o)
    {
        P2 e = atStart ? pipes[i].Pts[0] : pipes[i].Pts[^1];
        Dictionary<int, double>? reach = null;
        (int Pipe, GapHow How, P2 To, double Move)? best = null; int bestRank = int.MaxValue;
        foreach (int j in cand)
        {
            if (j == i || pipes[j].Pts.Count < 2 || pipes[j].Length <= o.Tol) continue;
            var pr = Project(pipes[j], e);
            if (pr.D <= o.Tol) return null;      // 이미 닿아 있다(안 나뉨 쪽의 일) — 다른 관으로 끌어가지 않는다
            if (pr.D > o.Gap || PassedOver(pipes[i], pipes[j], e, o)) continue;
            if (node >= 0 && j < ends.Count && JoinedNear(reach ??= ReachNodes(pipes, ends, pipesAt, node, o.Gap * 3), ends[j], nodes, pr.Q, o.Gap * 3)) continue;
            var a = Aim(pipes[i], atStart, pipes[j], o);
            int rank = a.How == GapHow.Trim ? 0 : a.How == GapHow.Beside ? 3 : a.Back ? 2 : 1;
            if (rank < bestRank || (rank == bestRank && a.Move < best!.Value.Move)) { best = (j, a.How, a.To, a.Move); bestRank = rank; }
        }
        return best;
    }

    /// <summary>관의 끝을 붙일 자리로 옮긴다. 붙일 자리가 제 몸 위면(넘어감 · 지나친 이음점) 그 자리에서 잘라 넘친 쪽을 버리고, 아니면 끝(과 끝에 겹친 꼭짓점 묶음)을 그 자리 하나로 바꾼다
    /// ([검토 1208 ⑤] 겹친 꼭짓점이 남아 관이 접히지 않게). 남는 길이가 오차범위 이하면 안 바꾼다.</summary>
    static bool MoveEnd(RawPipe p, bool atStart, P2 to, double tol, double maxCut)
    {
        var pts = atStart ? Enumerable.Reverse(p.Pts).ToList() : p.Pts.ToList();      // 끝이 뒤에 오게
        P2 e = pts[^1];
        var body = new RawPipe { Pts = pts };
        var pr = Project(body, to);
        List<P2> neo;
        // 제 몸 위라도 끝에서 멀리(maxCut 넘게) 잘라 내는 자리면 자르지 않는다 — 돌아온 관이 제 앞쪽 몸 곁에서 끝난 것(고리를 통째로 버리지 않게)
        if (pr.D <= tol && (1 - pr.T) * body.Length <= maxCut)
        {
            neo = pts.Take(pr.Seg + 1).ToList();
            if (RawPipe.Dist(neo[^1], to) > 1e-9) neo.Add(to); else neo[^1] = to;
        }
        else
        {
            neo = pts.ToList();
            while (neo.Count > 1 && RawPipe.Dist(neo[^1], e) <= tol) neo.RemoveAt(neo.Count - 1);
            neo.Add(to);
        }
        if (neo.Count < 2 || new RawPipe { Pts = neo }.Length <= tol) return false;
        if (atStart) neo.Reverse();
        p.Pts = neo;
        return true;
    }

    /// <summary>그 자리에 끝이 있는 관(번호 · 어느 끝) — hint 번호의 관을 먼저 본다(앞선 보정이 그 관을 나눴으면 끝은 뒤 토막에 있다 · [검토 1208 ②]).</summary>
    static (int Pipe, bool AtStart)? EndAt(IReadOnlyList<RawPipe> pipes, P2 at, int hint)
    {
        bool Is(int k, out bool start)
        {
            start = false;
            if (k < 0 || k >= pipes.Count || pipes[k].Pts.Count < 2) return false;
            if (RawPipe.Dist(pipes[k].Pts[0], at) <= 1e-9) { start = true; return true; }
            return RawPipe.Dist(pipes[k].Pts[^1], at) <= 1e-9;
        }
        if (Is(hint, out bool s0)) return (hint, s0);
        for (int k = pipes.Count - 1; k >= 0; k--) if (Is(k, out bool s1)) return (k, s1);
        return null;
    }

    /// <summary>
    /// ★[검토 1208 높음 ①] 그 자리의 벌어진 끝 하나만 고친다(줄마다 [보정] · 미리보기) — 끝을 옮기고 붙인 자리에서 상대 관을 나눈다.
    /// 전체 보정을 돌려 «그 자리 가까이의 차이»만 옮기면 같은 상대 관에 붙은 다른 끝이 만든 먼 토막이 빠져 관이 사라졌다.
    /// 돌려줌 = 고쳤는가(그 자리에 막힌 끝이 없거나 · 붙일 관이 없거나 · «곁을 지남»이면 false).
    /// </summary>
    public static bool FixGapAt(RawNet net, RepairOptions o, P2 at)
    {
        var (ends, nodes) = Nodes(net, o.Tol);
        if (EndAt(net.Pipes, at, -1) is not { } w || ends[w.Pipe].A < 0) return false;
        int node = w.AtStart ? ends[w.Pipe].A : ends[w.Pipe].B;
        int deg = 0; foreach (var (a, b) in ends) { if (a == node) deg++; if (b == node) deg++; }
        if (deg != 1) return false;
        var pipesAt = PipesAt(ends, nodes.Count);
        if (PickGap(net.Pipes, Enumerable.Range(0, net.Pipes.Count), w.Pipe, w.AtStart, node, ends, nodes, pipesAt, o) is not { } g || g.How == GapHow.Beside) return false;
        if (!MoveEnd(net.Pipes[w.Pipe], w.AtStart, g.To, o.Tol, o.Gap * 3)) return false;
        Split(net, g.Pipe, g.To, o.Tol);      // 상대 관의 끝 곁이면 안 나눈다(Split 이 가림)
        return true;
    }

    /// <summary>독립 관로 덩어리의 «끊긴 자리»를 찾는 반경(m) — 오차범위와 무관.</summary>
    public const double LinkReach = 30;
    /// <summary>끊긴 자리가 이 거리(m) 이하면 «이을 것»(저절로 지우지 않고 [잇기]) — 넘으면 별도 계통일 수 있어 확인만.</summary>
    public static double LinkNear(RepairOptions o) => Math.Max(o.Gap, 1.0);

    /// <summary>
    /// ★[JACK 1210] 독립 관로 덩어리의 끊긴 자리를 잇는다 — from 의 끝을 to(다른 관 위)로 옮기고 그 관을 to 에서 나눈다(끝 곁이면 안 나눔).
    /// 돌려줌 = 이었는가(from 에 관 끝이 없거나 · to 에 관이 없으면 false).
    /// </summary>
    public static bool JoinLinkAt(RawNet net, RepairOptions o, P2 from, P2 to)
    {
        // 그 자리(절점)에 끝이 모인 관을 모두 함께 옮긴다 — 하나만 옮기면 같은 절점의 이웃 관과 떨어진다
        var ends = new List<(int Pipe, bool AtStart)>();
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            var p = net.Pipes[k];
            if (p.Pts.Count < 2) continue;
            if (RawPipe.Dist(p.Pts[0], from) <= o.Tol) ends.Add((k, true));
            if (RawPipe.Dist(p.Pts[^1], from) <= o.Tol) ends.Add((k, false));      // 양 끝이 같은 점인 고리 관은 두 끝 다
        }
        if (ends.Count == 0) return false;
        int target = -1; double best = o.Tol;
        for (int j = 0; j < net.Pipes.Count; j++)
        {
            if (net.Pipes[j].Pts.Count < 2 || ends.Any(e => e.Pipe == j)) continue;
            double d = Project(net.Pipes[j], to).D;
            if (d <= best) { best = d; target = j; }
        }
        if (target < 0) return false;
        int moved = 0;
        foreach (var (k, atStart) in ends) if (MoveEnd(net.Pipes[k], atStart, to, o.Tol, 0)) moved++;
        if (moved == 0) return false;
        Split(net, target, to, o.Tol);
        return true;
    }

    /// <summary>
    /// ★[JACK 1210 «끝점에서 0.3 반지름 영역 안에 절점이 있다면 그리로 붙여 주고 · 없다면 넘어간 경우 끊고 자투리는 지우고 · 미달이면 연장하고 끊어 —
    ///   무조건 교차 지점을 끊으면 그 근처에 미세하게 작은 관이 생긴다»]
    /// 관 j 의 몸에 다른 관의 끝이 닿은 자리(at) 둘레 NodeReach 안에 j 의 끝(절점)이 있으면 나누지 않고 한 절점으로 모은다:
    ///   · j 의 그 끝이 막힌 끝(다른 관이 안 붙음) = j 가 조금 넘어간 것 → j 의 끝을 닿은 관의 끝 점으로 당긴다(넘친 만큼은 버림)
    ///   · j 의 그 끝에 다른 관이 붙어 있음(절점) → 닿은 관의 끝(들)을 그 절점으로 옮긴다
    /// 돌려줌 = 그렇게 했는가(false = 둘레에 절점 없음 → 나눌 것).
    /// </summary>
    static bool SnapTouch(RawNet net, RepairOptions o, int j, P2 at)
    {
        var p = net.Pipes[j];
        if (p.Pts.Count < 2 || p.Kind.Length > 0) return false;
        double d0 = RawPipe.Dist(p.Pts[0], at), d1 = RawPipe.Dist(p.Pts[^1], at);
        bool atStart = d0 <= d1; P2 qn = atStart ? p.Pts[0] : p.Pts[^1]; double dn = Math.Min(d0, d1);
        if (dn <= o.Tol || dn > o.NodeReach || p.Length <= dn * 2) return false;
        // [독립 검토 1210] 끝 곁에서 꺾인 관(관을 따라 잰 거리가 곧은 거리보다 훨씬 김)은 당기면 접힌다 → 나누는 쪽으로
        var prAt = Project(p, at);
        double along = (atStart ? prAt.T : 1 - prAt.T) * p.Length;
        if (along > dn * 1.5 + o.Tol) return false;
        // at 에 끝이 닿은 관들(같은 절점에서 살짝 어긋난 끝까지 한 겹 더) · j 의 그 끝에 붙은(끝이든 몸이든) 다른 관 · at ~ 끝 사이의 몸에 닿은 다른 관
        var touch = new List<(int Pipe, bool AtStart)>(); bool busy = false, between = false;
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            if (k == j) continue;
            var q = net.Pipes[k];
            if (q.Pts.Count < 2 || q.Length <= o.Tol) continue;
            if (RawPipe.Dist(q.Pts[0], at) <= o.Tol) touch.Add((k, true));
            else if (RawPipe.Dist(q.Pts[^1], at) <= o.Tol) touch.Add((k, false));
        }
        if (touch.Count == 0) return false;
        var seeds = touch.Select(t => t.AtStart ? net.Pipes[t.Pipe].Pts[0] : net.Pipes[t.Pipe].Pts[^1]).ToList();
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            if (k == j || touch.Any(t => t.Pipe == k)) continue;
            var q = net.Pipes[k];
            if (q.Pts.Count < 2 || q.Length <= o.Tol) continue;
            if (seeds.Any(e => RawPipe.Dist(q.Pts[0], e) <= o.Tol)) touch.Add((k, true));
            else if (seeds.Any(e => RawPipe.Dist(q.Pts[^1], e) <= o.Tol)) touch.Add((k, false));
        }
        for (int k = 0; k < net.Pipes.Count; k++)
        {
            if (k == j) continue;
            var q = net.Pipes[k];
            if (q.Pts.Count < 2 || q.Length <= o.Tol) continue;
            if (Project(q, qn).D <= o.Tol) busy = true;      // 끝이든 몸이든 j 의 그 끝에 닿아 있음
            if (touch.Any(t => t.Pipe == k)) continue;
            foreach (var e in new[] { q.Pts[0], q.Pts[^1] })
                if (Project(p, e).D <= o.Tol && RawPipe.Dist(e, qn) > o.Tol && RawPipe.Dist(e, qn) < dn) between = true;
        }
        foreach (var (k, _) in touch) if (net.Pipes[k].Kind.Length > 0) return false;      // 밸브 · 펌프는 안 옮김
        foreach (var m in net.Meters) if (RawPipe.Dist(m.At, qn) <= Math.Max(o.Tol, 0.05)) return false;      // 그 끝에 계량기 — 넘친 것이 아니라 인입 끝
        if (!busy)
        {
            if (between) return false;      // 잘라 낼 구간에 다른 관이 붙어 있음 — 자르면 그 관이 떨어진다
            var (k0, s0) = touch[0];
            P2 node = s0 ? net.Pipes[k0].Pts[0] : net.Pipes[k0].Pts[^1];
            return MoveEnd(p, atStart, node, o.Tol, o.NodeReach * 1.5);
        }
        int moved = 0;
        foreach (var (k, s) in touch)
        {
            var q = net.Pipes[k];
            P2 far = s ? q.Pts[^1] : q.Pts[0];
            if (RawPipe.Dist(far, qn) <= o.Tol || q.Length <= dn * 2) return false;      // 접히거나 사라질 관 — 나누는 쪽으로
        }
        foreach (var (k, s) in touch) if (MoveEnd(net.Pipes[k], s, qn, o.Tol, 0)) moved++;
        return moved > 0;
    }

    /// <summary>★[검토 1208 높음 ① — 안 나뉨도 같은 꼴] 그 자리에 다른 관의 끝이 닿아 있는 관(들)을 그 자리에서 나눈다(줄마다 [보정] · 미리보기). 돌려줌 = 나눈 수.</summary>
    public static int SplitTouchedAt(RawNet net, RepairOptions o, P2 at)
    {
        int n = 0, count = net.Pipes.Count;
        for (int j = 0; j < count; j++)
        {
            var p = net.Pipes[j];
            if (p.Pts.Count < 2 || p.Length <= o.Tol || Project(p, at).D > o.Tol) continue;
            if (RawPipe.Dist(p.Pts[0], at) <= o.Tol || RawPipe.Dist(p.Pts[^1], at) <= o.Tol) continue;      // 제 끝이 닿은 관
            if (SnapTouch(net, o, j, at)) { n++; break; }      // [JACK 1210] 둘레 1 m 안에 절점 — 나누지 않고 그 절점으로
            if (Split(net, j, at, o.Tol)) n++;
        }
        if (n > 0) TrimStubAt(net, o, at);
        return n;
    }

    /// <summary>
    /// ★[JACK 1210 스샷 «보정은 했지만 짜투리가 안 지워졌어»] 나눈 자리(at)에 한 끝이 붙고 다른 끝은 어디에도 안 닿은(막힌) 짧은 토막(StubMax 이하 · 밸브 · 펌프 아님)을 지운다
    /// — 다른 관을 조금 넘어가서 그린 끝을 나누면 그 넘어간 만큼이 짜투리로 남았다(오차범위를 0.01 로 낮춘 뒤로는 «넘어감 — 자름»으로 안 잡혀 분할오류로 옴).
    /// 돌려줌 = 지운 수.
    /// </summary>
    public static int TrimStubAt(RawNet net, RepairOptions o, P2 at)
    {
        double lim = Math.Max(o.StubMax, o.Tol);
        int cut = 0;
        for (int k = net.Pipes.Count - 1; k >= 0; k--)
        {
            var p = net.Pipes[k];
            if (p.Pts.Count < 2 || p.Kind.Length > 0 || p.Length > lim) continue;
            bool s = RawPipe.Dist(p.Pts[0], at) <= o.Tol, e = RawPipe.Dist(p.Pts[^1], at) <= o.Tol;
            if (s == e) continue;
            P2 far = s ? p.Pts[^1] : p.Pts[0];
            bool free = true;
            for (int j = 0; j < net.Pipes.Count && free; j++)
                if (j != k && net.Pipes[j].Pts.Count >= 2 && Project(net.Pipes[j], far).D <= o.Tol) free = false;
            // 계량기가 그 끝에 달려 있으면(인입 끝) 짜투리가 아니다
            if (free) foreach (var m in net.Meters) if (RawPipe.Dist(m.At, far) <= Math.Max(o.Tol, 0.05)) { free = false; break; }
            if (!free) continue;
            net.Pipes.RemoveAt(k); cut++;
        }
        return cut;
    }

    static string GapText(GapHow how, double d) => how switch
    {
        GapHow.Trim => $"끝이 {d:0.00} m 넘어감 — 넘친 끝을 자르고 원인 관을 나눔",
        GapHow.Extend => $"끝이 {d:0.00} m 모자람 — 곧게 늘려 붙이고 원인 관을 나눔",
        GapHow.Join => $"끝이 원인 관의 끝과 {d:0.00} m 떨어짐 — 그 끝에 붙임",
        _ => $"끝이 원인 관 곁 {d:0.00} m — 그 관을 향하지 않음(확인)",
    };

    // ───────────────────────────────────────── 검사
    public static List<NetIssue> Check(RawNet net, RepairOptions o)
    {
        var res = new List<NetIssue>();
        var pipes = net.Pipes;
        var grid = new Grid(pipes, CellSize(net));
        for (int i = 0; i < pipes.Count; i++)
        {
            var p = pipes[i];
            if (p.Pts.Count < 2 || p.Length <= o.Tol) { res.Add(new(NetCheck.ShortPipe, i, p.Pts.Count > 0 ? p.Pts[0] : default, $"길이 {p.Length:0.###} m", true)); continue; }
            if (p.FromMulti) res.Add(new(NetCheck.MultiPart, i, p.Pts[0], "여러 조각 도형 — 조각마다 나눠 읽음", false));
            if (p.DiaMm < 1) res.Add(new(NetCheck.NoDia, i, Mid(p), "관경 없음", false));
        }
        // 겹친 도형: 양 끝 · 길이 · 가운데가 같다(방향은 어느 쪽이든)
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2) continue;
            foreach (int j in grid.Near(pipes[i].Pts[0], o.Tol))
                if (j > i && Same(pipes[i], pipes[j], o.Tol)) res.Add(new(NetCheck.Duplicate, j, Mid(pipes[j]), "같은 자리에 겹쳐 그려짐", true, i));
        }
        // 끝점: 다른 관의 가운데에 닿음(안 나뉨) · 살짝 벌어짐
        var (ends, nodes) = Nodes(net, o.Tol);
        var degree = new int[nodes.Count];
        foreach (var (a, b) in ends) { if (a >= 0) { degree[a]++; degree[b]++; } }
        var pipesAt = PipesAt(ends, nodes.Count);
        // ★[JACK 1208(스샷) «이건 안 나뉜 게 아니고 끝점이 스냅 못 해서 넘어간 건데»] 닿은 자리가 그 관의 «막힌 끝» 곁(보정범위 안)이면 안 나뉜 것이 아니라
        //   그 관의 끝이 이 절점을 조금 지나친 것 — 그 끝이 «벌어진 끝»(붙임 · 자름)으로 잡혔으면 «안 나뉨»으로는 안 적는다(나누면 몇 cm 토막이 생긴다 — 실측 1.7 cm)
        var gapEnds = new Dictionary<(int Pipe, int Side), P2>();      // 고칠 수 있는 벌어진 끝 → 붙일 자리
        var maybe = new List<(NetIssue Iss, int Pipe, int Side)>();
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2 || pipes[i].Length <= o.Tol) continue;
            for (int side = 0; side < 2; side++)
            {
                P2 e = side == 0 ? pipes[i].Pts[0] : pipes[i].Pts[^1];
                int node = side == 0 ? ends[i].A : ends[i].B;
                foreach (int j in grid.Near(e, o.Gap))
                {
                    if (j == i || pipes[j].Pts.Count < 2 || pipes[j].Length <= o.Tol) continue;
                    var pr = Project(pipes[j], e);
                    if (pr.D > o.Tol) continue;
                    bool atEnd = RawPipe.Dist(pr.Q, pipes[j].Pts[0]) <= o.Tol || RawPipe.Dist(pr.Q, pipes[j].Pts[^1]) <= o.Tol;
                    if (atEnd) continue;
                    var iss = new NetIssue(NetCheck.Unsplit, j, pr.Q, "다른 관의 끝이 닿는데 안 나뉨", true, i);
                    int over = ends[j].A >= 0 && degree[ends[j].A] == 1 && RawPipe.Dist(pr.Q, pipes[j].Pts[0]) <= o.Gap ? 0
                             : ends[j].B >= 0 && degree[ends[j].B] == 1 && RawPipe.Dist(pr.Q, pipes[j].Pts[^1]) <= o.Gap ? 1 : -1;
                    if (over < 0) res.Add(iss); else maybe.Add((iss, j, over));
                }
                // 벌어진 끝: 어디에도 안 붙은 끝(막힌 끝)이 다른 관 곁에 있을 때만
                if (node >= 0 && degree[node] == 1 && PickGap(pipes, grid.Near(e, o.Gap), i, side == 0, node, ends, nodes, pipesAt, o) is { } g)
                {
                    bool fix = g.How != GapHow.Beside;
                    res.Add(new(NetCheck.Gap, i, e, GapText(g.How, g.Move), fix, g.Pipe, -1, g.How.ToString().ToUpperInvariant()));
                    if (fix) gapEnds[(i, side)] = g.To;
                }
            }
        }
        // [검토 1208 ⑥] 그 끝의 보정이 «닿은 바로 그 자리»로 되돌려 자를 때만 안 적는다 — 끝이 다른 관으로 늘어나 붙는 것이면 여기는 진짜 T(안 나뉨)다
        foreach (var m in maybe) if (!(gapEnds.TryGetValue((m.Pipe, m.Side), out var to) && RawPipe.Dist(to, m.Iss.At) <= o.Tol * 2)) res.Add(m.Iss);
        // 가운데끼리 엇갈림
        var crossed = new HashSet<int>();
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2) continue;
            foreach (int j in grid.Near(pipes[i], 0))
            {
                if (j <= i || pipes[j].Pts.Count < 2) continue;
                foreach (var x in Crossings(pipes[i], pipes[j], o.Tol)) { res.Add(new(NetCheck.Cross, i, x, "엇갈림(절점 없음)", o.JoinCross, j)); crossed.Add(i); crossed.Add(j); }
            }
        }
        // 독립 관로
        var (comp, sizes) = Components(net, o.Tol);
        if (sizes.Count > 1)
        {
            int main = sizes.IndexOf(sizes.Max());
            // 다른 관과 엇갈리는 덩어리는 «이어져야 할 것이 안 이어진 것»일 수 있다 → 저절로 지우지 않는다(목록에만)
            var crossComp = new HashSet<int>(crossed.Where(i => comp[i] >= 0).Select(i => comp[i]));
            // ★[JACK 1210 «누가 봐도 흐름상 끊어진 관로는 오차범위와 관계없이 찾아져야 · 독립 관로 숫자 제한을 없애야»]
            //   ① 큰 관망에 안 붙은 덩어리는 크기와 관계없이 전부 올린다  ② 덩어리마다 다른 관과 가장 가까운 «끊긴 자리»를 오차범위와 무관하게(LinkReach 안) 찾는다
            //   ③ 끊긴 자리가 가까우면(LinkNear 이하) 이을 것 — 저절로 지우지 않는다  ④ IsolatedMax = «저절로 지우는 크기»로만(큰 덩어리는 절대 안 지움)
            var link = new Dictionary<int, (double D, P2 From, P2 To, int Other, int Own)>();
            //   [독립 검토 1210] ⓐ 붙을 자리가 상대 관의 끝 곁이면 그 끝으로 당긴다(몇 cm 토막이 안 생기게)  ⓑ 상대 = 큰 관망이거나 지우는 크기를 넘는 덩어리만
            //   (부스러기끼리 서로를 끊긴 자리로 잡아 안 지워지는 일 없게)  ⓒ 거리가 같으면 내 끝을 옮긴다 · 상대 끝은 막힌 끝일 때만(본관의 가지 절점을 옮기지 않게)  ⓓ 길이 0 관은 뺀다
            double snap = LinkNear(o) * 0.5;
            void Try(int c, double d, P2 from, P2 to, int other, int own, bool mine)
            {
                if (!link.TryGetValue(c, out var b) || d < b.D - (mine ? 0 : 1e-6)) link[c] = (d, from, to, other, own);
            }
            P2 Snap(RawPipe q, P2 at) => RawPipe.Dist(at, q.Pts[0]) <= snap ? q.Pts[0] : RawPipe.Dist(at, q.Pts[^1]) <= snap ? q.Pts[^1] : at;
            bool Dead(int pipe, bool start) { int nd = start ? ends[pipe].A : ends[pipe].B; return nd >= 0 && degree[nd] == 1; }
            for (int i = 0; i < pipes.Count; i++)
            {
                if (comp[i] < 0 || comp[i] == main || pipes[i].Pts.Count < 2 || pipes[i].Length <= o.Tol) continue;
                foreach (int j in grid.Near(pipes[i], LinkReach))
                {
                    if (j == i || comp[j] < 0 || comp[j] == comp[i] || pipes[j].Pts.Count < 2 || pipes[j].Length <= o.Tol) continue;
                    if (comp[j] != main && sizes[comp[j]] <= o.IsolatedMax) continue;
                    foreach (var e in new[] { pipes[i].Pts[0], pipes[i].Pts[^1] })      // 내 끝 → 남의 관
                    {
                        var pr = Project(pipes[j], e); if (pr.D > LinkReach) continue;
                        P2 to = Snap(pipes[j], pr.Q); double d = RawPipe.Dist(e, to);
                        if (d <= LinkReach) Try(comp[i], d, e, to, j, i, true);
                    }
                    for (int side = 0; side < 2; side++)      // 남의 막힌 끝 → 내 관
                    {
                        if (!Dead(j, side == 0)) continue;
                        P2 e = side == 0 ? pipes[j].Pts[0] : pipes[j].Pts[^1];
                        var pr = Project(pipes[i], e); if (pr.D > LinkReach) continue;
                        P2 to = Snap(pipes[i], pr.Q); double d = RawPipe.Dist(e, to);
                        if (d <= LinkReach) Try(comp[i], d, e, to, i, j, false);
                    }
                }
            }
            double near = LinkNear(o);
            for (int i = 0; i < pipes.Count; i++)
                if (comp[i] >= 0 && comp[i] != main)
                {
                    bool x = crossComp.Contains(comp[i]);
                    bool has = link.TryGetValue(comp[i], out var lk);
                    bool join = has && lk.D <= near;
                    string text = $"독립 관로(관 {sizes[comp[i]]}개 덩어리)" + (x ? " — 다른 관과 엇갈림 · 이을지 확인" : "")
                        + (has ? $" · 끊긴 자리 {lk.D:0.00} m" : $" · {LinkReach:0} m 안에 다른 관 없음");
                    res.Add(new(NetCheck.Isolated, i, Mid(pipes[i]), text, !x && !join && sizes[comp[i]] <= o.IsolatedMax, -1, comp[i], "",
                        has ? lk.D : -1, has ? lk.From : default, has ? lk.To : default, has ? lk.Other : -1, has ? lk.Own : -1));
                }
        }
        // 계량기
        for (int m = 0; m < net.Meters.Count; m++)
        {
            double best = double.MaxValue;
            foreach (int j in grid.Near(net.Meters[m].At, o.SnapRange)) if (pipes[j].Pts.Count >= 2) best = Math.Min(best, Project(pipes[j], net.Meters[m].At).D);
            if (best > o.SnapRange) res.Add(new(NetCheck.MeterFar, -1, net.Meters[m].At, $"계량기 {net.Meters[m].Key} — {o.SnapRange:0.##} m 안에 관 없음", false));
        }
        return res;
    }

    /// <summary>★[JACK 1208 «빨간 원 자리에 어느 관에서 몇 m»] 안 닿은 끝 하나 — 끝 자리 · 그 끝의 관 · 가장 가까운(안 이어진) 관 · 거리 · 그 관 위의 가장 가까운 자리.</summary>
    public sealed record LooseEnd(P2 At, int Pipe, int NearPipe, double Dist, P2 NearAt);

    /// <summary>
    /// ★[JACK 1205 «참고자료 Civil3D_EPANET_평면관망_교차처리_설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»] 잇지 않고 <b>알리기만</b> 할 곳(관망은 안 바꿈).
    /// 도킹 EPANET 연동이 보낼 때마다 센다(Join 으로 분기를 나눈 뒤의 관망에서).
    ///   Cross = 가운데끼리 엇갈림(절점 없음) — 상월 · 하월로 보고 잇지 않는다(1203 «엇갈림은 빼»). 진짜 십자 접합이면 지나가는 선을 교차점에서 끊는다.
    ///   Loose = 막힌 끝(관 하나만 닿은 끝)이 이어지지 않은 다른 관에서 보정범위 안 — 객체 스냅이 안 걸린 것 같음(분기는 오차범위 안에 놓인 끝만).
    ///   Touch = 막힌 끝이 다른 관 가운데에 오차범위 안으로 닿았는데 안 나뉨(자동 분할 꺼짐) — 스냅은 걸린 것 · 미확정 연결이라 수만 알림(검토 1205).
    /// 설계기준 7절: 평면 교차와 실제 연결을 같게 다루지 않는다 · 확정된 연결(끝을 관 위에 놓음)만 잇는다.
    /// </summary>
    /// <param name="cross">엇갈림도 셀지 — 도킹 연동은 안 셈(JACK 1205 «상하월은 표시하지 마» · 큰 관망에서 시간만 듦).</param>
    public static (List<P2> Cross, List<P2> Loose, List<P2> Touch) Warnings(RawNet net, RepairOptions o, bool cross = true, List<LooseEnd>? detail = null)
    {
        var crossAt = new List<P2>(); var loose = new List<P2>(); var touch = new List<P2>();
        var pipes = net.Pipes;
        if (pipes.Count == 0) return (crossAt, loose, touch);
        var grid = new Grid(pipes, CellSize(net));
        var (ends, nodes) = Nodes(net, o.Tol);
        var degree = new int[nodes.Count];
        foreach (var (a, b) in ends) if (a >= 0) { degree[a]++; degree[b]++; }
        var pipesAt = PipesAt(ends, nodes.Count);
        for (int i = 0; i < pipes.Count; i++)
        {
            var p = pipes[i];
            if (p.Pts.Count < 2 || p.Length <= o.Tol || ends[i].A < 0) continue;
            for (int side = 0; side < 2; side++)
            {
                int node = side == 0 ? ends[i].A : ends[i].B, other = side == 0 ? ends[i].B : ends[i].A;
                if (degree[node] != 1) continue;
                P2 e = side == 0 ? p.Pts[0] : p.Pts[^1];
                bool touched = false, near = false;
                int nearPipe = -1; double nearD = double.MaxValue; P2 nearAt = e;
                void Hit(int j, double dd, P2 q) { near = true; if (dd < nearD) { nearD = dd; nearPipe = j; nearAt = q; } }
                Dictionary<int, double>? reach = null;
                foreach (int j in grid.Near(e, o.Gap))
                {
                    if (j == i || pipes[j].Pts.Count < 2 || ends[j].A < 0) continue;
                    var pr = Project(pipes[j], e);
                    // 어느 관이든 오차범위 안이면 «닿음»이 먼저(곁의 다른 관 때문에 «안 닿은 끝»이 되지 않게 — 검토 1205 신6)
                    //   단 닿은 자리가 그 관의 끝 곁이면 «닿음»이 아니라 끝끼리 벌어진 것(절점이 따로) — 안 닿은 끝으로(재검토 1205 낮음 1)
                    if (pr.D <= o.Tol)
                    {
                        if (RawPipe.Dist(pr.Q, pipes[j].Pts[0]) <= o.Tol || RawPipe.Dist(pr.Q, pipes[j].Pts[^1]) <= o.Tol) { Hit(j, pr.D, pr.Q); continue; }
                        touched = true; break;
                    }
                    // 이미 걸린 끝은 더 가까운 관만 마저 본다(«어느 관에서 몇 m»는 가장 가까운 관으로 — JACK 1208)
                    if (pr.D > o.Gap || (near && (detail == null || pr.D >= nearD))) continue;
                    // 짧은 가지(길이 ≤ 보정범위 2배)의 끝이 제 이음 곁의 관 곁인 것만 뺀다 — 긴 관(우회관 · 고리)이 제 시작 쪽을 놓친 끝은 센다(검토 1205 신7)
                    if (p.Length <= 2 * o.Gap && (ends[j].A == other || ends[j].B == other) && RawPipe.Dist(pr.Q, nodes[other]) <= o.Gap) continue;
                    if (PassedOver(p, pipes[j], e, o)) continue;      // [검토 1207 보통 2] 검증(Check)과 같은 예외
                    // ★[JACK 1207 P69] 관을 따라 가까이(보정범위 3배 안) 이미 이어진 관 곁 = 벌어진 것 아님(짧은 가지가 짧은 관을 거쳐 본관에 붙은 꼴)
                    if (JoinedNear(reach ??= ReachNodes(pipes, ends, pipesAt, node, o.Gap * 3), ends[j], nodes, pr.Q, o.Gap * 3)) continue;
                    Hit(j, pr.D, pr.Q);
                }
                if (touched) touch.Add(e);
                else if (near) { loose.Add(e); detail?.Add(new LooseEnd(e, i, nearPipe, nearD, nearAt)); }
            }
        }
        if (!cross) return (crossAt, loose, touch);
        var box = pipes.Select(q => q.Pts.Count >= 2 ? Box(q) : default).ToArray();
        var seen = new Dictionary<(long, long), List<P2>>();
        double cell = Math.Max(o.Tol, 1e-6);
        for (int i = 0; i < pipes.Count; i++)
        {
            if (pipes[i].Pts.Count < 2) continue;
            foreach (int j in grid.Near(pipes[i], 0))
            {
                if (j <= i || pipes[j].Pts.Count < 2) continue;
                if (box[j].X0 > box[i].X1 + o.Tol || box[j].X1 < box[i].X0 - o.Tol || box[j].Y0 > box[i].Y1 + o.Tol || box[j].Y1 < box[i].Y0 - o.Tol) continue;
                foreach (var x in Crossings(pipes[i], pipes[j], o.Tol))
                {
                    // 세 관이 한 점에서 엇갈려도 한 곳 — 칸 경계 양쪽에 떨어진 같은 점도(이웃 칸까지 봄 · 검토 1205)
                    long cx = (long)Math.Floor(x.X / cell), cy = (long)Math.Floor(x.Y / cell);
                    bool dup = false;
                    for (long dx = -1; dx <= 1 && !dup; dx++)
                        for (long dy = -1; dy <= 1 && !dup; dy++)
                            if (seen.TryGetValue((cx + dx, cy + dy), out var l)) dup = l.Any(q => RawPipe.Dist(q, x) <= o.Tol);
                    if (dup) continue;
                    (seen.TryGetValue((cx, cy), out var c) ? c : seen[(cx, cy)] = new()).Add(x);
                    crossAt.Add(x);
                }
            }
        }
        return (crossAt, loose, touch);
    }

    private static P2 Mid(RawPipe p)
    {
        double half = p.Length / 2, acc = 0;
        for (int i = 0; i + 1 < p.Pts.Count; i++)
        {
            double l = RawPipe.Dist(p.Pts[i], p.Pts[i + 1]);
            if (acc + l >= half && l > 0) { double u = (half - acc) / l; return new P2(p.Pts[i].X + (p.Pts[i + 1].X - p.Pts[i].X) * u, p.Pts[i].Y + (p.Pts[i + 1].Y - p.Pts[i].Y) * u); }
            acc += l;
        }
        return p.Pts.Count > 0 ? p.Pts[0] : default;
    }

    private static bool Same(RawPipe a, RawPipe b, double tol)
    {
        if (b.Pts.Count < 2 || Math.Abs(a.Length - b.Length) > tol * 2) return false;
        bool fwd = RawPipe.Dist(a.Pts[0], b.Pts[0]) <= tol && RawPipe.Dist(a.Pts[^1], b.Pts[^1]) <= tol;
        bool rev = RawPipe.Dist(a.Pts[0], b.Pts[^1]) <= tol && RawPipe.Dist(a.Pts[^1], b.Pts[0]) <= tol;
        return (fwd || rev) && RawPipe.Dist(Mid(a), Mid(b)) <= tol * 2;
    }

    /// <summary>두 관이 가운데끼리 만나는 점들(어느 쪽의 끝점 곁도 아닌 곳).</summary>
    private static List<P2> Crossings(RawPipe a, RawPipe b, double tol)
    {
        var res = new List<P2>();
        for (int i = 0; i + 1 < a.Pts.Count; i++)
            for (int j = 0; j + 1 < b.Pts.Count; j++)
            {
                P2 p = a.Pts[i], r = new(a.Pts[i + 1].X - a.Pts[i].X, a.Pts[i + 1].Y - a.Pts[i].Y), q = b.Pts[j], s = new(b.Pts[j + 1].X - b.Pts[j].X, b.Pts[j + 1].Y - b.Pts[j].Y);
                double den = r.X * s.Y - r.Y * s.X;
                if (Math.Abs(den) < 1e-12) continue;
                double t = ((q.X - p.X) * s.Y - (q.Y - p.Y) * s.X) / den, u = ((q.X - p.X) * r.Y - (q.Y - p.Y) * r.X) / den;
                if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                var x = new P2(p.X + r.X * t, p.Y + r.Y * t);
                bool nearEnd = new[] { a.Pts[0], a.Pts[^1], b.Pts[0], b.Pts[^1] }.Any(e => RawPipe.Dist(e, x) <= tol);
                // 꺾은선의 안쪽 꼭짓점을 함께 쓰는 곳(같은 점에서 꺾임)은 이미 닿은 것으로 보지 않는다 — 절점이 없으므로 엇갈림이다
                if (!nearEnd && !res.Any(e => RawPipe.Dist(e, x) <= tol)) res.Add(x);
            }
        return res;
    }

    /// <summary>관을 그 점에서 둘로 나눈다(점이 끝 곁이면 안 나눈다). 뒤 토막을 목록 끝에 더한다.</summary>
    /// <summary>관리번호가 든 속성 열쇠(화면의 «DBF:» + «관리번호» — HydroStudio 의 DbfKey + IdCol 과 같은 값).</summary>
    public const string IdKey = "DBF:관리번호";

    /// <summary>나눈 뒤 토막의 관리번호 — «바탕_n» 가운데 관망에 없는 가장 작은 n(1부터). 바탕 = id 끝의 «_숫자»를 뗀 것(그 바탕 번호의 관이 관망에 있을 때만 뗌).</summary>
    public static string NextSplitId(RawNet net, string id)
    {
        // [검토 1210 낮음 4] 자동 보정은 수천 번 나눈다 → 번호 모음을 관망마다 지니고(관 수가 그대로 늘기만 하는 동안) 새 번호만 보탠다
        if (!ReferenceEquals(_idNet, net) || _idCount > net.Pipes.Count || _idUsed == null)
        {
            _idUsed = new HashSet<string>(StringComparer.Ordinal); _idCount = 0; _idNet = net;
        }
        for (; _idCount < net.Pipes.Count; _idCount++) if (net.Pipes[_idCount].Props.TryGetValue(IdKey, out string? v) && v.Length > 0) _idUsed.Add(v.Trim());
        var used = _idUsed;
        string root = id;
        int us = id.LastIndexOf('_');
        if (us > 0 && us < id.Length - 1 && id[(us + 1)..].All(char.IsDigit) && used.Contains(id[..us])) root = id[..us];
        for (int n = 1; ; n++) { string cand = root + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture); if (used.Add(cand)) return cand; }
    }
    [ThreadStatic] private static RawNet? _idNet;
    [ThreadStatic] private static HashSet<string>? _idUsed;
    [ThreadStatic] private static int _idCount;

    private static bool Split(RawNet net, int index, P2 at, double tol, string? tailUid = null)
    {
        var p = net.Pipes[index];
        var pr = Project(p, at);
        if (RawPipe.Dist(pr.Q, p.Pts[0]) <= tol || RawPipe.Dist(pr.Q, p.Pts[^1]) <= tol) return false;
        var head = p.Pts.Take(pr.Seg + 1).ToList();
        if (RawPipe.Dist(head[^1], pr.Q) > 1e-9) head.Add(pr.Q); else head[^1] = pr.Q;
        var tail = new List<P2> { pr.Q };
        foreach (var q in p.Pts.Skip(pr.Seg + 1)) if (RawPipe.Dist(tail[^1], q) > 1e-9) tail.Add(q);
        if (head.Count < 2 || tail.Count < 2) return false;
        // 앞 토막이 원래 번호를 그대로 갖고, 뒤 토막은 새 번호 + 부모 번호(값은 물려받는다). 번호가 없는 관(옛 방식)은 그대로 빈 번호
        double total = p.Length, t = total > 0 ? pr.T : 0.5;
        double? zm = p.ZFrom is double za && p.ZTo is double zb ? za + (zb - za) * t : null;
        var tailPipe = new RawPipe
        {
            Pts = tail, DiaMm = p.DiaMm, Rough = p.Rough, Existing = p.Existing, Source = p.Source, Label = p.Label, FromMulti = p.FromMulti, Layer = p.Layer,
            // ★[검토 1205 N3] 이름을 정해 나누면(Join · 연동의 캐드 선 자르기) 부모 = 번호 책의 바탕(TailBook.BaseOf) — 전: 숫자 번호의 토막(«57» · 부모 «5»)을 자르면
            //   뒤 토막 «57_1» 의 부모가 «5» 라 바탕이 «57_1» 로 잡혀 남은 자리가 «57_1_1»(안 자른 관망은 «57_2»)
            Uid = p.Uid.Length > 0 ? (tailUid ?? net.NewUid()) : "", Parent = tailUid != null ? TailBook.BaseOf(p) : p.Parent.Length > 0 ? p.Parent : p.Uid,
            ZFrom = zm, ZTo = p.ZTo, Len = p.Len is double l0 ? l0 * (1 - t) : null,
        };
        // ★[JACK 1210 «보정을 통해서 나눠지거나 … 해도 DBF 도 동일하게 적용되어야 돼»] 나눈 뒤 토막도 원래 관의 속성(DBF 열 — 관재질 · 관리번호 · 고친 칸)을 그대로 지닌다
        //   (전: 뒤 토막은 속성이 비어 «관재질 미입력»으로 떴다). EPANET 값(부손실 · 상태 등)은 전처럼 부른 쪽이 정한다(SplitKeep).
        foreach (var kv in p.Props) if (kv.Key.StartsWith("DBF:", StringComparison.Ordinal)) tailPipe.Props[kv.Key] = kv.Value;
        // ★[JACK 1210 «나눠져서 추가되는 관은 원래 관리번호 뒤에 _1, _2 식으로 새 관리번호»] 앞 토막 = 원래 번호 그대로 · 뒤 토막 = «원래번호_n»(관망에 없는 가장 작은 n).
        //   이미 «원래번호_1»인 토막을 또 나누면 바탕(원래번호)에서 다음 번호를 찾는다(«_1_1»로 길어지지 않게).
        if (p.Props.TryGetValue(IdKey, out string? pid) && pid.Trim().Length > 0) tailPipe.Props[IdKey] = NextSplitId(net, pid.Trim());
        p.Pts = head;
        if (zm != null) p.ZTo = zm;
        if (p.Len is double l1) p.Len = l1 * t;
        net.Pipes.Add(tailPipe);
        return true;
    }

    /// <summary>그 점에서 가장 가까운 관(반경 안) — 없으면 Index −1. EPANET 모드에서 찍은 점을 관에 붙일 때 쓴다.</summary>
    public static (int Index, P2 Q, double D) Nearest(RawNet net, P2 at, double radius)
    {
        int best = -1; double bd = radius; P2 bq = at;
        for (int i = 0; i < net.Pipes.Count; i++)
        {
            if (net.Pipes[i].Pts.Count < 2) continue;
            var pr = Project(net.Pipes[i], at);
            if (pr.D <= bd) { bd = pr.D; best = i; bq = pr.Q; }
        }
        return (best, bq, bd);
    }

    /// <summary>
    /// 관을 그 점에서 둘로 나눈다(끝 곁이면 안 나눔). 앞 토막이 원래 번호 · 뒤 토막이 새 번호(tailUid — 없으면 다음 번호).
    /// ★[검토 1205 낮음 L3] 뒤 토막의 번호를 정해 두고 부르면(연동의 캐드 선 자르기) 그 번호로 — 전: 새 번호를 하나 헛되이 쓰고 덮어 썼다.
    /// </summary>
    public static bool SplitAt(RawNet net, int index, P2 at, double tol, string? tailUid = null) => Split(net, index, at, tol, tailUid);

    // ───────────────────────────────────────── 자동 보정
    /// <summary>고른 종류를 고친다. 돌려줌 = 종류마다 고친 수.</summary>
    public static Dictionary<NetCheck, int> Fix(RawNet net, RepairOptions o, IEnumerable<NetCheck>? kinds = null) => Fix(net, o, kinds, null);

    /// <summary>
    /// 위와 같되, 다 못 고친 것(못 나눈 엇갈림 · 상한에 걸려 남은 엇갈림)을 notes 에 한 줄씩 남긴다.
    /// </summary>
    public static Dictionary<NetCheck, int> Fix(RawNet net, RepairOptions o, IEnumerable<NetCheck>? kinds, List<string>? notes)
    {
        var want = new HashSet<NetCheck>(kinds ?? new[] { NetCheck.Duplicate, NetCheck.ShortPipe, NetCheck.Gap, NetCheck.Unsplit, NetCheck.Cross, NetCheck.Isolated });
        var done = new Dictionary<NetCheck, int>();
        void Count(NetCheck k, int n) { if (n > 0) done[k] = (done.TryGetValue(k, out int v) ? v : 0) + n; }

        if (want.Contains(NetCheck.Duplicate))
        {
            var kill = Check(net, o).Where(i => i.Kind == NetCheck.Duplicate).Select(i => i.Pipe).Distinct().OrderByDescending(i => i).ToList();
            foreach (int i in kill) net.Pipes.RemoveAt(i);
            Count(NetCheck.Duplicate, kill.Count);
        }
        if (want.Contains(NetCheck.ShortPipe))
            Count(NetCheck.ShortPipe, net.Pipes.RemoveAll(p => p.Pts.Count < 2 || p.Length <= o.Tol));
        if (want.Contains(NetCheck.Gap))
        {
            // ★[JACK 1208] 벌어진 끝을 붙인다 — 넘어간 끝은 건넌 자리에서 자르고 · 모자란 끝은 곧게 늘리고 · 상대 관의 끝 곁이면 그 끝에. 붙인 자리에서 상대 관을 나눈다.
            //   «곁을 지나는 관»(향하지 않음)은 안 고친다(판정에서 확인만).
            int n = 0;
            // 판정(Check)과 같은 규칙으로 고른다(PickGap) — 이음은 보정 전 관망으로 한 번만 셈(끝을 옮기는 동안 다시 세지 않음)
            var (fEnds, fNodes) = Nodes(net, o.Tol);
            var fAt = PipesAt(fEnds, fNodes.Count);
            foreach (var iss in Check(net, o).Where(i => i.Kind == NetCheck.Gap && i.Fixable))
            {
                // [검토 1208 ②] 끝을 번호가 아니라 자리로 찾는다 — 앞선 보정이 이 관을 나눴으면 그 끝은 뒤 토막에 있다
                if (EndAt(net.Pipes, iss.At, iss.Pipe) is not { } w) continue;
                int fNode = w.Pipe < fEnds.Count && fEnds[w.Pipe].A >= 0 ? (w.AtStart ? fEnds[w.Pipe].A : fEnds[w.Pipe].B) : -1;
                // 앞의 보정이 나눈 뒤 토막도 후보 — 이음 정보는 보정 전 것이라 그 토막에는 «가까이 이어짐» 예외를 안 본다(PickGap 의 j < ends.Count)
                if (PickGap(net.Pipes, Enumerable.Range(0, net.Pipes.Count), w.Pipe, w.AtStart, fNode, fEnds, fNodes, fAt, o) is not { } g || g.How == GapHow.Beside) continue;
                if (!MoveEnd(net.Pipes[w.Pipe], w.AtStart, g.To, o.Tol, o.Gap * 3)) continue;
                Split(net, g.Pipe, g.To, o.Tol);      // 상대 관의 끝 곁이면 안 나눈다(Split 이 가림)
                n++;
            }
            Count(NetCheck.Gap, n);
            net.Pipes.RemoveAll(p => p.Length <= o.Tol);
        }
        if (want.Contains(NetCheck.Unsplit))
        {
            int n = 0;
            for (int pass = 0; pass < 50; pass++)
            {
                var list = Check(net, o).Where(i => i.Kind == NetCheck.Unsplit).ToList();
                if (list.Count == 0) break;
                int before = n;
                // 한 번에 관 하나씩만 나눈다(나누면 번호가 바뀌는 것은 없지만 같은 관의 다음 점은 뒤 토막에 있을 수 있다)
                var cutAt = new List<P2>();
                foreach (var g in list.GroupBy(i => i.Pipe))
                {
                    if (SnapTouch(net, o, g.Key, g.First().At)) { n++; continue; }      // [JACK 1210] 둘레 1 m 안에 절점 — 그 절점으로(관 번호는 그대로)
                    if (Split(net, g.Key, g.First().At, o.Tol)) { n++; cutAt.Add(g.First().At); }
                }
                foreach (var at in cutAt) TrimStubAt(net, o, at);      // [JACK 1210] 넘어간 짜투리(막힌 짧은 토막)는 지운다 — 번호가 밀리므로 나누기를 다 한 뒤에
                if (n == before) break;
            }
            Count(NetCheck.Unsplit, n);
        }
        if (want.Contains(NetCheck.Cross) && o.JoinCross)
        {
            // ★[중간 점검 1209] 맨 앞 엇갈림을 못 나누면 break 로 전부 멈췄다 — 못 나눈 건은 기억해 건너뛰고 다음 건을 계속하며, 남은 수(못 나눔 · 상한 50 에 걸림)는 notes 에 남긴다.
            int n = 0;
            var skipped = new HashSet<(int, long, long)>();
            (int, long, long) Key(NetIssue i) => (i.Pipe, (long)Math.Round(i.At.X * 1000), (long)Math.Round(i.At.Y * 1000));
            int guard = 0;
            for (; guard < 1000 && n < 50; guard++)
            {
                var list = Check(net, o).Where(i => i.Kind == NetCheck.Cross && !skipped.Contains(Key(i))).ToList();
                if (list.Count == 0) break;
                var first = list[0];
                int other = -1;
                for (int j = 0; j < net.Pipes.Count; j++) if (j != first.Pipe && net.Pipes[j].Pts.Count >= 2 && Project(net.Pipes[j], first.At).D <= o.Tol) { other = j; break; }
                bool a = Split(net, first.Pipe, first.At, o.Tol), b = other >= 0 && Split(net, other, first.At, o.Tol);
                if (!a && !b) { skipped.Add(Key(first)); continue; }
                n++;
            }
            if (notes != null)
            {
                var rest = Check(net, o).Where(i => i.Kind == NetCheck.Cross).ToList();
                int stuck = rest.Count(i => skipped.Contains(Key(i))), capped = rest.Count - stuck;
                if (stuck > 0) notes.Add($"엇갈린 관 {stuck:N0}건은 나누지 못해 그대로 둠(끝 곁이거나 너무 짧음)");
                // ★[독립 검토 16] 반복 상한(1000회)에 걸려 멈춘 때도 «50건 상한» 이라고 알렸다 → 멈춘 까닭을 따로
                if (capped > 0) notes.Add(n >= 50 ? $"엇갈린 관 보정은 한 번에 50건까지 — 상한에 걸려 남은 {capped:N0}건(다시 자동 보정하면 이어서 고침)"
                    : guard >= 1000 ? $"엇갈린 관 보정이 반복 상한(1,000회)에 걸려 멈춤 — 남은 {capped:N0}건(다시 자동 보정하면 이어서 고침)"
                    : $"엇갈린 관 {capped:N0}건이 남음(나누면서 새로 생긴 것 — 다시 자동 보정하면 이어서 고침)");
            }
            Count(NetCheck.Cross, n);
        }
        if (want.Contains(NetCheck.Isolated))
        {
            var kill = Check(net, o).Where(i => i.Kind == NetCheck.Isolated && i.Fixable).Select(i => i.Pipe).Distinct().OrderByDescending(i => i).ToList();
            foreach (int i in kill) net.Pipes.RemoveAt(i);
            Count(NetCheck.Isolated, kill.Count);
        }
        return done;
    }

    // ───────────────────────────────────────── 신설 노선 잇기(저장하지 않는 잇기)
    private static RawPipe Copy(RawPipe q) => new()
    {
        Pts = q.Pts.ToList(), DiaMm = q.DiaMm, Rough = q.Rough, Existing = q.Existing, Source = q.Source, Label = q.Label, FromMulti = q.FromMulti, Layer = q.Layer,
        Uid = q.Uid, Parent = q.Parent, ZFrom = q.ZFrom, ZTo = q.ZTo, Len = q.Len, Kind = q.Kind, Props = q.Props,
    };

    /// <summary>
    /// 닫힌 고리 관(양 끝이 2·오차범위 안 — 절점 묶기가 한 절점으로 볼 수 있는 거리)을 나눌 꼭짓점 = 시점에서 가장 먼 꼭짓점. 못 나누면 −1(아주 짧은 고리 · 모든 점이 시점 곁).
    /// ★[4차 검토 1205 낮음] 전에는 «양 끝 오차범위 안»만 나눠, 끝 간격이 오차범위 ~ 2배인 큰 고리 본관이 한 절점으로 묶여 해석에서 빠질 수 있었다.
    /// </summary>
    public static int RingCut(RawPipe p, double tol)
    {
        if (p.Pts.Count < 3 || RawPipe.Dist(p.Pts[0], p.Pts[^1]) > 2 * tol || p.Length <= 4 * tol) return -1;
        int far = 1;
        for (int k = 2; k < p.Pts.Count - 1; k++) if (RawPipe.Dist(p.Pts[0], p.Pts[k]) > RawPipe.Dist(p.Pts[0], p.Pts[far])) far = k;
        return RawPipe.Dist(p.Pts[0], p.Pts[far]) > tol ? far : -1;
    }

    /// <summary>닫힌 고리 관(from 번부터 지금 끝까지)을 <see cref="RingCut"/> 의 꼭짓점에서 둘로 — 뒤 토막은 목록 끝에(번호 = 원래 번호 + «_r»).</summary>
    private static void SplitRings(RawNet net, int from, RepairOptions o)
    {
        for (int i = from, n = net.Pipes.Count; i < n; i++)
        {
            var p = net.Pipes[i];
            int far = RingCut(p, o.Tol);
            if (far > 0) Split(net, i, p.Pts[far], o.Tol, p.Uid.Length > 0 ? p.Uid + "_r" : null);
        }
    }

    /// <summary>
    /// ★[EPANET 모드 계획 4-4] 저장된 기존 관망 + 지금의 신설 노선을 이어 해석용 관망을 만든다 — <b>원본은 건드리지 않는다</b>(사본을 돌려준다).
    /// 자동 보정(Fix)은 기존 관을 영구히 고치지만, 노선은 언제든 옮겨질 수 있으므로 노선과의 잇기는 켤 때마다 새로 센다.
    ///   ① 노선의 끝이 다른 관(기존 관 · 다른 노선) 곁(보정범위 안)이면 그 관 위의 점(끝점 곁이면 그 끝점)으로 붙인다 — 기존 관의 끝은 옮기지 않는다.
    ///   ② 노선의 끝 · 기존 관의 끝이 다른 관의 가운데에 닿으면 그 자리에서 그 관을 나눈다(분기 · T 자). 노선끼리도 같다.
    /// 나뉘어 생긴 토막의 번호 = «바탕 번호 + _ + 차례»(<see cref="TailBook"/> — 자리 차례라 같은 모양이면 늘 같은 번호 · 이미 있는 번호는 건너뜀).
    /// </summary>
    public static RawNet Join(RawNet stored, IEnumerable<RawPipe> routes, RepairOptions o)
    {
        var (net, cuts, _) = Plan(stored, routes, o);
        // 끝에서부터 잘라 나가면 앞 토막(원래 번호)의 비율이 그대로다
        foreach (var (j, spots) in cuts)
            foreach (var (at, name) in spots) Split(net, j, at, o.Tol, name);
        return net;
    }

    /// <summary>
    /// ★[검토 1205 보통 2] Join ② 가 저장 관마다 나눌 자리와 그 뒤 토막의 번호 — Join 과 같은 코드(<see cref="Plan"/>) · 키 = stored.Pipes 의 차례 · 값 = 시점에서 먼 차례.
    /// 연동의 캐드 선 자르기(CutTees)가 몇 자리만 자를 때(선 끝 곁 · 잠긴 레이어 · 앞서 못 자른 자리 · 노선 끝은 안 자름) 자르는 자리의 번호를 여기서 가져온다
    /// → 자른 뒤 관망의 이름 = 안 자른 관망의 이름(전: 자르는 자리만의 차례로 매겨 이름이 바뀌거나 서로 바뀌었다).
    /// Book = Join 이 쓰는 번호 모두(저장 관 · 노선 · 나뉠 토막) — 여기 없는 자리를 자를 때 겹치지 않는 번호를 받는다.
    /// </summary>
    public static (Dictionary<int, List<(P2 At, string? Name)>> Cuts, TailBook Book) JoinPlan(RawNet stored, IEnumerable<RawPipe> routes, RepairOptions o)
    {
        var (_, cuts, book) = Plan(stored, routes, o);
        foreach (int j in cuts.Keys.Where(j => j >= stored.Pipes.Count).ToList()) cuts.Remove(j);      // 고리의 뒤 토막 · 노선은 저장 관이 아님
        return (cuts, book);
    }

    /// <summary>Join 의 ⓪ ① ② 셈 — 사본 관망(고리 나눔 · 노선 끝 붙임) · 관마다 나눌 자리(시점에서 먼 차례)와 뒤 토막 번호 · 번호 책. 원본은 안 건드림.</summary>
    private static (RawNet Net, Dictionary<int, List<(P2 At, string? Name)>> Cuts, TailBook Book) Plan(RawNet stored, IEnumerable<RawPipe> routes, RepairOptions o)
    {
        var res = new Dictionary<int, List<(P2 At, string? Name)>>();
        var book = new TailBook();
        var net = new RawNet { NextUid = stored.NextUid };
        foreach (var q in stored.Pipes) net.Pipes.Add(Copy(q));
        // ⓪ 닫힌 고리 관(시점 = 종점 — 닫힌 폴리선)은 시점에서 가장 먼 꼭짓점에서 둘로 — 양 끝이 한 절점인 관은 해석에서 말없이 빠졌다(★검토 1205 신8)
        //   자동 분할 · 노선과 상관없이 늘 · 기존 관의 뒤 토막은 기존 관 쪽(first 앞)에 남게 노선을 붙이기 전에(재검토 1205 보통 1 · 2)
        SplitRings(net, 0, o);
        int first = net.Pipes.Count;
        foreach (var q in routes) net.Pipes.Add(Copy(q));
        SplitRings(net, first, o);
        net.Meters.AddRange(stored.Meters); net.Roads.AddRange(stored.Roads); net.Sources.AddRange(stored.Sources);
        net.Services.AddRange(stored.Services); net.RoadAreas.AddRange(stored.RoadAreas); net.Buildings.AddRange(stored.Buildings); net.Forests.AddRange(stored.Forests);      // [JACK 1210] 급수관 나뭇가지(ServiceTree)가 쓸 것도 함께
        if (net.Pipes.Count == first && !o.SplitStored) return (net, res, book);
        var grid = new Grid(net.Pipes, CellSize(net));
        // ① 노선의 끝 붙이기
        for (int i = first; i < net.Pipes.Count; i++)
        {
            var p = net.Pipes[i];
            if (p.Pts.Count < 2) continue;
            for (int side = 0; side < 2; side++)
            {
                P2 e = side == 0 ? p.Pts[0] : p.Pts[^1];
                double best = double.MaxValue; P2 to = e;
                foreach (int j in grid.Near(e, o.Gap))
                {
                    if (j == i || net.Pipes[j].Pts.Count < 2) continue;
                    var pr = Project(net.Pipes[j], e);
                    if (pr.D >= best || pr.D > o.Gap) continue;
                    if (pr.D > o.Tol && PassedOver(p, net.Pipes[j], e, o)) continue;      // [검토 1207 보통 3] 넘어간 노선 끝 · 짧은 가지 끝은 되돌려 붙이지 않음
                    best = pr.D; to = pr.Q;
                    foreach (var q in new[] { net.Pipes[j].Pts[0], net.Pipes[j].Pts[^1] }) if (RawPipe.Dist(q, pr.Q) <= o.Gap * 0.5 && RawPipe.Dist(q, e) <= o.Gap) to = q;
                }
                if (best > o.Gap || best <= 1e-9) continue;
                if (side == 0) p.Pts[0] = to; else p.Pts[^1] = to;
            }
        }
        // ② 닿은 자리에서 나누기 — 관마다 닿은 점을 모아 시점에서 가까운 차례로 한 번에(번호가 자리 차례로 정해진다)
        int n0 = net.Pipes.Count;
        var cuts = new Dictionary<int, List<double>>();
        for (int i = 0; i < n0; i++)
        {
            var p = net.Pipes[i];
            if (p.Pts.Count < 2) continue;
            foreach (P2 e in new[] { p.Pts[0], p.Pts[^1] })
                foreach (int j in grid.Near(e, o.Tol + 0.5))
                {
                    if (j == i || j >= n0 || net.Pipes[j].Pts.Count < 2) continue;
                    if (i < first && j < first && !o.SplitStored) continue;  // 기존 관끼리는 자동 보정의 일(도킹 연동은 나눔 — SplitStored)
                    var pr = Project(net.Pipes[j], e);
                    if (pr.D > o.Tol) continue;
                    if (RawPipe.Dist(pr.Q, net.Pipes[j].Pts[0]) <= o.Tol || RawPipe.Dist(pr.Q, net.Pipes[j].Pts[^1]) <= o.Tol) continue;
                    (cuts.TryGetValue(j, out var l) ? l : cuts[j] = new()).Add(pr.T);
                }
        }
        // ★[검토 1205 높음 «같은 관 이름(EPANET 링크 ID)이 둘» · 보통 2] 뒤 토막의 번호 = 번호 책(TailBook — 이미 있는 번호는 건너뜀 · 연동의 캐드 선 자르기도 같은 책)
        // ★[검토 1205 N4] 한 선의 여러 토막(같은 바탕)이 함께 자리를 받으면 바탕마다 토막을 선을 따라 차례로 걸으며 자리마다 «지금까지 쓴 가장 큰 차례보다 큰,
        //   안 쓰인 가장 작은 차례» — 전: 토막마다 제 차례에서(자리 사전의 차례로) 매겨, 몇 자리만 자른 뒤 두 토막의 이름이 서로 바뀌었다(촘촘한 무작위에서 약 20 %)
        foreach (var q in net.Pipes) book.Take(q.Uid);
        var fams = new Dictionary<string, List<(int J, int S)>>(StringComparer.Ordinal);
        foreach (int j in cuts.Keys) if (net.Pipes[j].Uid.Length > 0) fams[TailBook.BaseOf(net.Pipes[j])] = new();
        if (fams.Count > 0)
            for (int i = 0; i < n0; i++)
            {
                var q = net.Pipes[i];
                if (q.Uid.Length == 0 || q.Pts.Count < 2) continue;
                if (fams.TryGetValue(TailBook.BaseOf(q, out int s), out var l)) l.Add((i, s));
            }
        var named = new Dictionary<int, List<(P2 At, string? Name)>>();
        foreach (var (b, members) in fams)
        {
            int c = 0;
            foreach (var (j, s) in ChainOrder(net, members, o.Tol))
            {
                c = Math.Max(c, s);
                if (!cuts.TryGetValue(j, out var ts)) continue;
                var near = ts.Select(t => Math.Round(t, 9)).Distinct().OrderBy(t => t).Select(t => PointAt(net.Pipes[j], t)).ToList();   // 자르기 전에 자리를 먼저 정한다
                var list = near.Select(at => (at, (string?)book.Next(b, ref c))).ToList();      // 시점에서 가까운 차례
                list.Reverse();      // 나누기는 시점에서 먼 자리부터
                named[j] = list;
            }
        }
        foreach (var (j, ts) in cuts)      // 차례 = 자리 사전의 차례 그대로(나눈 뒤 관 · 절점 차례가 전과 같게)
            res[j] = named.TryGetValue(j, out var nl) ? nl
                : ts.Select(t => Math.Round(t, 9)).Distinct().OrderByDescending(t => t).Select(t => (PointAt(net.Pipes[j], t), (string?)null)).ToList();
        return (net, res, book);
    }

    /// <summary>
    /// 같은 바탕의 토막들을 선을 따라 잇는 차례로(앞 토막의 끝 = 다음 토막의 시점 · 나누기는 방향을 지킴) — 이어지지 않으면 이어진 묶음마다(차례 번호가 작은 묶음부터).
    /// </summary>
    private static List<(int J, int S)> ChainOrder(RawNet net, List<(int J, int S)> members, double tol)
    {
        if (members.Count < 2) return members;
        var left = members.OrderBy(m => m.S).ToList();
        var res = new List<(int J, int S)>(left.Count);
        while (left.Count > 0)
        {
            int k = left.FindIndex(a => !left.Any(x => x.J != a.J && RawPipe.Dist(net.Pipes[x.J].Pts[^1], net.Pipes[a.J].Pts[0]) <= tol));
            var cur = left[k < 0 ? 0 : k];
            left.Remove(cur); res.Add(cur);
            while (true)
            {
                P2 e = net.Pipes[cur.J].Pts[^1];
                int nx = left.FindIndex(x => RawPipe.Dist(net.Pipes[x.J].Pts[0], e) <= tol);
                if (nx < 0) break;
                cur = left[nx]; left.RemoveAt(nx); res.Add(cur);
            }
        }
        return res;
    }

    // ───────────────────────────────────────── 수요 배분 · 관망 만들기
    /// <summary>계량기 하나가 붙은 자리.</summary>
    /// <param name="Path">급수관이 지나는 길(계량기 → 도로 → 도로를 따라 → 관). 도로를 못 쓴 것은 계량기 → 관의 곧은 선.</param>
    public sealed record MeterLink(int Meter, int Pipe, double T, double Distance, bool ByRoad, List<P2> Path);

    /// <summary>꺾은선 위에서 비율 t(0 ~ 1)인 점.</summary>
    public static P2 PointAt(RawPipe p, double t)
    {
        double total = p.Length, at = total * Math.Clamp(t, 0, 1), acc = 0;
        for (int k = 0; k + 1 < p.Pts.Count; k++)
        {
            double seg = RawPipe.Dist(p.Pts[k], p.Pts[k + 1]);
            if (acc + seg >= at - 1e-9 && seg > 0) { double u = (at - acc) / seg; return new P2(p.Pts[k].X + (p.Pts[k + 1].X - p.Pts[k].X) * u, p.Pts[k].Y + (p.Pts[k + 1].Y - p.Pts[k].Y) * u); }
            acc += seg;
        }
        return p.Pts[^1];
    }

    /// <summary>꺾은선의 ta ~ tb 사이(비율) 토막 — 그 사이의 꼭짓점을 따라간다(tb &lt; ta 면 거꾸로).</summary>
    private static List<P2> Sub(RawPipe p, double ta, double tb)
    {
        var res = new List<P2> { PointAt(p, ta) };
        double total = p.Length, acc = 0;
        var mids = new List<(double T, P2 P)>();
        for (int k = 0; k + 1 < p.Pts.Count; k++)
        {
            acc += RawPipe.Dist(p.Pts[k], p.Pts[k + 1]);
            if (k + 1 < p.Pts.Count - 1 && total > 0) mids.Add((acc / total, p.Pts[k + 1]));
        }
        double lo = Math.Min(ta, tb), hi = Math.Max(ta, tb);
        var inside = mids.Where(q => q.T > lo + 1e-9 && q.T < hi - 1e-9).Select(q => q.P).ToList();
        if (tb < ta) inside.Reverse();
        res.AddRange(inside);
        res.Add(PointAt(p, tb));
        return res;
    }

    /// <summary>
    /// ★[JACK 1202 «급수전 1개당 급수관 1개는 잘못된 것 — 나뭇가지처럼 배수관에서 뻗쳐 가야 · 그래서 도로경계가 필요»]
    /// 계량기마다 붙을 배수관과 급수관의 길을 정한다. 급수관은 도로를 따라 놓이고, 여러 계량기가 한 줄기를 함께 쓴다(나뭇가지 꼴).
    ///   ① 도로(중심선)를 5 m 간격의 점으로 나눠 길 그물을 만든다(도로의 끝은 가까운 다른 도로의 점과 잇는다 — 교차로 · T 자).
    ///   ② 배수관이 지나가는 도로 점(도로 폭 안에 배수관이 있는 곳)을 «물이 나오는 곳»으로 본다.
    ///   ③ 그곳들에서 한꺼번에 가장 짧은 길을 퍼뜨린다 → 도로 점마다 «가장 가까운 배수관으로 가는 길»이 하나씩 정해지고, 그 길들은 저절로 나뭇가지처럼 합쳐진다.
    ///   ④ 계량기는 가장 가까운 도로 점으로 나가(인입) 그 길을 따라 배수관에 닿는다.
    /// 도로 자료가 없거나, 길이 안 닿거나 너무 먼(maxRun 넘는) 계량기는 곧은 거리로 가장 가까운 관에 붙인다.
    /// </summary>
    public static List<MeterLink> LinkMeters(RawNet net, RepairOptions o)
    {
        // ★[JACK 1210] 도로 경계(면)나 기존 급수관이 있으면 새 방식(도로 경계 안 · 기존 급수관에 이어 붙임 · 가지를 함께 씀) — 없으면 아래 옛 방식(중심선)
        // ★[JACK 1214 스샷 «예전엔 잘되던 게 마구잡이로 · 크로스로»] 원인: 도로 경계를 못 받은 날(시간 한도 — 경계 0면)은 이 조건에 안 걸려 아래 옛 방식(가로지름 검사 없는 곧은 선 · 다발)으로 떨어졌다
        //   → 관만 있으면 늘 새 방식(길 자료가 중심선뿐이거나 없어도 — 가지를 함께 쓰고 가로지르지 않음)
        if (net.Pipes.Count > 0) return ServiceTree.Cached(net, o).Links;
        var res = new List<MeterLink>();
        var pipes = net.Pipes;
        if (pipes.Count == 0) return res;
        var grid = new Grid(pipes, CellSize(net));
        const double Step = 5.0, MaxRun = 600;

        // ① 길 그물
        var nodes = new List<P2>();
        var adj = new List<List<(int To, double W)>>();
        var roadOf = new List<int>();
        var ends = new List<int>();
        void Edge(int a, int b2) { double w = RawPipe.Dist(nodes[a], nodes[b2]); adj[a].Add((b2, w)); adj[b2].Add((a, w)); }
        for (int r = 0; r < net.Roads.Count; r++)
        {
            var rp = net.Roads[r].Pts;
            if (rp.Count < 2) continue;
            int prev = -1;
            for (int k = 0; k + 1 < rp.Count; k++)
            {
                double seg = RawPipe.Dist(rp[k], rp[k + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(seg / Step));
                for (int q = k == 0 ? 0 : 1; q <= n; q++)
                {
                    nodes.Add(new P2(rp[k].X + (rp[k + 1].X - rp[k].X) * q / n, rp[k].Y + (rp[k + 1].Y - rp[k].Y) * q / n));
                    adj.Add(new()); roadOf.Add(r);
                    if (prev >= 0) Edge(prev, nodes.Count - 1); else ends.Add(nodes.Count - 1);
                    prev = nodes.Count - 1;
                }
            }
            if (prev >= 0) ends.Add(prev);
        }
        // 점 찾기용 칸(10 m)
        var cells = new Dictionary<(long, long), List<int>>();
        const double Cell = 10.0;
        for (int i = 0; i < nodes.Count; i++)
        {
            var key = ((long)Math.Floor(nodes[i].X / Cell), (long)Math.Floor(nodes[i].Y / Cell));
            (cells.TryGetValue(key, out var l) ? l : cells[key] = new()).Add(i);
        }
        IEnumerable<int> NodesNear(P2 p, double r)
        {
            long cx0 = (long)Math.Floor((p.X - r) / Cell), cx1 = (long)Math.Floor((p.X + r) / Cell), cy0 = (long)Math.Floor((p.Y - r) / Cell), cy1 = (long)Math.Floor((p.Y + r) / Cell);
            for (long cx = cx0; cx <= cx1; cx++)
                for (long cy = cy0; cy <= cy1; cy++)
                    if (cells.TryGetValue((cx, cy), out var l)) foreach (int i in l) yield return i;
        }
        // 도로의 끝을 다른 도로의 가까운 점과 잇는다(교차로 · T 자)
        foreach (int e in ends)
        {
            int best = -1; double bd = 4.0;
            foreach (int j in NodesNear(nodes[e], 4.0))
            {
                if (roadOf[j] == roadOf[e]) continue;
                double d = RawPipe.Dist(nodes[e], nodes[j]);
                if (d < bd) { bd = d; best = j; }
            }
            if (best >= 0 && !adj[e].Any(q => q.To == best)) Edge(e, best);
        }

        // ② 물이 나오는 곳 · ③ 가장 짧은 길 퍼뜨리기
        var dist = new double[nodes.Count];
        var parent = new int[nodes.Count];
        var srcPipe = new int[nodes.Count];
        var srcT = new double[nodes.Count];
        var srcQ = new P2[nodes.Count];
        var pq = new PriorityQueue<int, double>();
        for (int i = 0; i < nodes.Count; i++)
        {
            dist[i] = double.MaxValue; parent[i] = -1; srcPipe[i] = -1;
            double reach = net.Roads[roadOf[i]].Width / 2 + 3.0, bd = double.MaxValue;
            foreach (int j in grid.Near(nodes[i], reach))
            {
                if (pipes[j].Pts.Count < 2) continue;
                var pr = Project(pipes[j], nodes[i]);
                if (pr.D <= reach && pr.D < bd) { bd = pr.D; srcPipe[i] = j; srcT[i] = pr.T; srcQ[i] = pr.Q; }
            }
            if (srcPipe[i] >= 0) { dist[i] = bd; pq.Enqueue(i, bd); }
        }
        while (pq.Count > 0)
        {
            pq.TryDequeue(out int u, out double du);
            if (du > dist[u] + 1e-9) continue;
            foreach (var (v, w) in adj[u])
            {
                double nd = du + w;
                if (nd >= dist[v] - 1e-9 || nd > MaxRun) continue;
                dist[v] = nd; parent[v] = u; srcPipe[v] = srcPipe[u]; srcT[v] = srcT[u]; srcQ[v] = srcQ[u];
                pq.Enqueue(v, nd);
            }
        }

        // ④ 계량기
        for (int m = 0; m < net.Meters.Count; m++)
        {
            P2 at = net.Meters[m].At;
            int node = -1; double best = double.MaxValue;
            if (nodes.Count > 0)
                foreach (int i in NodesNear(at, o.MeterRange))
                {
                    if (srcPipe[i] < 0) continue;                           // 배수관까지 길이 없는 도로 점
                    double d = RawPipe.Dist(at, nodes[i]);
                    if (d > o.MeterRange) continue;
                    // 인입 길이 + 도로를 따라가는 길이 — 인입(집에서 도로까지)은 조금 더 무겁게 쳐서 «앞 도로»로 나가게 한다
                    double cost = d * 1.5 + dist[i];
                    if (cost < best) { best = cost; node = i; }
                }
            // 곧은 거리로 가장 가까운 관(견줌 · 못 붙였을 때)
            int nearPipe = -1; double nearD = double.MaxValue, nearT = 0; P2 nearQ = at;
            foreach (int j in grid.Near(at, o.MeterRange))
            {
                if (pipes[j].Pts.Count < 2) continue;
                var pj = Project(pipes[j], at);
                if (pj.D < nearD) { nearD = pj.D; nearPipe = j; nearT = pj.T; nearQ = pj.Q; }
            }
            // 관이 바로 앞(도로까지보다 가깝고 · 그 도로의 관이거나 10 m 안)이면 그 관에 바로 붙인다
            bool direct = node >= 0 && nearPipe >= 0 && nearD <= RawPipe.Dist(at, nodes[node]) + 1.0 && (nearPipe == srcPipe[node] || nearD <= 10);
            if (node >= 0 && !direct)
            {
                var path = new List<P2> { at };
                int cur = node, guard = 0;
                while (cur >= 0 && guard++ < 100000) { path.Add(nodes[cur]); if (parent[cur] < 0) break; cur = parent[cur]; }
                path.Add(srcQ[node]);
                res.Add(new MeterLink(m, srcPipe[node], srcT[node], RawPipe.Dist(at, nodes[node]) + dist[node], true, path));
            }
            else if (nearPipe >= 0 && nearD <= o.MeterRange)
                res.Add(new MeterLink(m, nearPipe, nearT, nearD, false, new List<P2> { at, nearQ }));
        }
        return res;
    }

    /// <summary>급수관 나무의 줄기들(겹치는 토막은 하나로) — 그릴 때 쓴다. 계량기에서 도로까지의 인입선은 따로(Stubs).</summary>
    public static (List<(P2 A, P2 B)> Trunks, List<(P2 A, P2 B)> Stubs) ServiceLines(IEnumerable<MeterLink> links)
    {
        var seen = new HashSet<(long, long, long, long)>();
        var trunks = new List<(P2, P2)>();
        var stubs = new List<(P2, P2)>();
        foreach (var l in links)
        {
            if (l.Path.Count < 2) continue;
            // [JACK 1210] 인입선도 한 번만 — 다른 계량기가 그 인입선에 붙으면 같은 토막이 그 계량기의 길에도 들어 있다(ServiceTree)
            for (int k = 0; k + 1 < l.Path.Count; k++)
            {
                P2 a = l.Path[k], b2 = l.Path[k + 1];
                var key = a.X < b2.X || (a.X == b2.X && a.Y <= b2.Y)
                    ? ((long)Math.Round(a.X * 100), (long)Math.Round(a.Y * 100), (long)Math.Round(b2.X * 100), (long)Math.Round(b2.Y * 100))
                    : ((long)Math.Round(b2.X * 100), (long)Math.Round(b2.Y * 100), (long)Math.Round(a.X * 100), (long)Math.Round(a.Y * 100));
                if (!seen.Add(key)) continue;
                if (k == 0) stubs.Add((a, b2)); else trunks.Add((a, b2));
            }
        }
        return (trunks, stubs);
    }

    /// <summary>
    /// ★[JACK 1211 «급수관이 꺾인 부분마다 모두 끊어져 있는데 최대한 다 연결관으로 — 객체의 절대 개수를 줄여 · 가지 급수관은 가장 긴 관을 하나의 관으로 연결하고 나머지는 거기에 닿는 식»]
    /// 급수관 나무를 이어진 선(꺾은선)으로 — 긴 길부터 한 줄로 긋고, 그 뒤의 길은 이미 그은 선에 닿는 데까지만 한 줄로.
    /// </summary>
    public static List<List<P2>> ServicePolys(IEnumerable<MeterLink> links) => ServicePolysOf(links).Select(q => q.Pts).ToList();

    /// <summary>이어진 선마다 — 그 선이 딸린 배수관(번호).</summary>
    public static List<(List<P2> Pts, int Pipe)> ServicePolysOf(IEnumerable<MeterLink> links) => ServicePolysWith(links).Select(q => (q.Pts, q.Pipe)).ToList();

    /// <summary>이어진 선마다 — 딸린 배수관(번호) · 그 선을 낸 계량기(번호). [JACK 1214] 급수관 객체 자료(구경 · 행정구역)를 그 계량기에서 가져온다.</summary>
    public static List<(List<P2> Pts, int Pipe, int Meter)> ServicePolysWith(IEnumerable<MeterLink> links)
    {
        static double Len(List<P2> q) { double s = 0; for (int k = 0; k + 1 < q.Count; k++) s += RawPipe.Dist(q[k], q[k + 1]); return s; }
        var seen = new HashSet<(long, long, long, long)>();
        var res = new List<(List<P2> Pts, int Pipe, int Meter)>();
        foreach (var (l, _, main, meter) in links.Where(q => q.Path.Count >= 2).Select(q => (q.Path, L: Len(q.Path), q.Pipe, q.Meter)).OrderByDescending(q => q.L))
        {
            List<P2>? run = null;
            for (int k = 0; k + 1 < l.Count; k++)
            {
                P2 a = l[k], b2 = l[k + 1];
                if (RawPipe.Dist(a, b2) < 1e-9) continue;
                // [검토 1211 낮음 8] 차례는 cm 로 반올림한 값으로 견준다(날값으로 견주면 거의 세로인 토막이 (A,B) / (B,A) 로 갈려 두 번 그어질 수 있음)
                long ax = (long)Math.Round(a.X * 100), ay = (long)Math.Round(a.Y * 100), bx = (long)Math.Round(b2.X * 100), by = (long)Math.Round(b2.Y * 100);
                if (ax == bx && ay == by) continue;
                var key = ax < bx || (ax == bx && ay <= by) ? (ax, ay, bx, by) : (bx, by, ax, ay);
                if (!seen.Add(key)) { if (run != null) { res.Add((run, main, meter)); run = null; } continue; }      // 이미 그은 토막 — 여기서 닿고 끝
                if (run == null) run = new List<P2> { a };
                run.Add(b2);
            }
            if (run != null) res.Add((run, main, meter));
        }
        return res;
    }

    /// <summary>만든 관망 + 원본과의 짝(관망 관 → 불러온 관 번호 · 절점 → 자리).</summary>
    public sealed class Built
    {
        public HydroNet Net { get; } = new();
        public List<int> PipeOf { get; } = new();
        public List<MeterLink> Links { get; set; } = new();
        /// <summary>[JACK 1210] 끊긴 기존 급수관을 물길까지 이어 그린 선(ServiceTree) — 그릴 때만 쓴다.</summary>
        public List<List<P2>> Joins { get; set; } = new();
        /// <summary>[JACK 1210] 계량기(번호) → 그 수요를 실은 절점의 이름 — 진단의 절점별 급수전 수가 같은 절점을 쓰게.</summary>
        public Dictionary<int, string> LinkNode { get; } = new();
        public List<string> Notes { get; } = new();
        /// <summary>[검토 1208] 표고를 못 읽어 0 으로 들어간 절점의 이름 — ELV 분석기가 따로 다시 판정하지 않고 이것을 쓴다.</summary>
        public HashSet<string> NoElev { get; } = new();
        /// <summary>[JACK 1210] 이웃 절점의 표고 평균으로 메운 절점의 이름(둘레에 등고선이 없던 곳) — 화면이 «어림»으로 보인다.</summary>
        public HashSet<string> ElevGuess { get; } = new();
        public double DemandTotal { get; set; }
        public double DemandLost { get; set; }
        /// <summary>공급 점과 이어지지 않아 해석에서 뺀 관(불러온 관 번호) · 그 길이의 합.</summary>
        public List<int> Cut { get; } = new();
        public double CutLength { get; set; }
    }

    /// <summary>
    /// 보정한 자료로 해석용 관망을 만든다.
    ///   · 절점 = 관의 끝점(오차범위 안은 한 점) · 표고 = elevAt(자리) − depth(관 중심 깊이) — 지표면이 없으면 0
    ///   · 수요 = 계량기의 수요량을 붙은 관의 양 끝 절점에 나눔(가까운 쪽에 더 많이 — 관 위의 자리 비율)
    ///   · 공급 점 = 가장 가까운 절점을 수두 고정 점으로
    /// </summary>
    public static Built Build(RawNet raw, RepairOptions o, Func<P2, double?>? elevAt = null, double depth = 1.5, NodeBook? book = null, bool keepCut = false)
    {
        var b = new Built();
        var (ends, nodes) = Nodes(raw, o.Tol);
        // 종단이 있는 관(신설 노선)의 끝 높이 — 절점 표고는 이것이 먼저(여럿이 만나면 평균)
        var zSum = new double[nodes.Count]; var zN = new int[nodes.Count];
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            if (ends[i].A < 0) continue;
            if (raw.Pipes[i].ZFrom is double za) { zSum[ends[i].A] += za; zN[ends[i].A]++; }
            if (raw.Pipes[i].ZTo is double zb) { zSum[ends[i].B] += zb; zN[ends[i].B]++; }
        }
        int noElev = 0;
        var nid = new string[nodes.Count];
        var noneIx = new List<int>();
        var taken = new HashSet<int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            nid[i] = "N" + (book != null ? book.At(nodes[i], o.Tol, taken) : i + 1);
            double elev;
            if (zN[i] > 0) elev = zSum[i] / zN[i];
            else
            {
                double? g = elevAt?.Invoke(nodes[i]);
                if (g == null) { noElev++; b.NoElev.Add(nid[i]); noneIx.Add(i); }
                elev = (g ?? 0) - (g == null ? 0 : depth);
            }
            b.Net.Nodes.Add(new HydroNode { Id = nid[i], X = nodes[i].X, Y = nodes[i].Y, Elev = elev, Label = nid[i] });
        }
        // ★[JACK 1210 «누락 없이 GL 을 채우는 방법 — 해외 DEM 말고 등고선으로»] 그래도 못 읽은 절점(둘레에 등고선이 전혀 없음)은 관으로 이어진 이웃 절점의 표고 평균으로 메운다
        //   — 읽힌 절점에서 바깥으로 한 겹씩 퍼뜨림. 지반고 자료가 아예 없을 때(elevAt == null)는 하지 않는다. 메운 절점은 ElevGuess 에 적어 화면이 «어림»으로 보인다.
        if (elevAt != null && noneIx.Count > 0 && noneIx.Count < nodes.Count)
        {
            var none = new bool[nodes.Count];
            foreach (int i in noneIx) none[i] = true;
            var near = new List<int>[nodes.Count];
            foreach (var (ea, eb) in ends)
            {
                if (ea < 0 || eb < 0 || ea == eb) continue;
                if (none[ea]) (near[ea] ??= new()).Add(eb);
                if (none[eb]) (near[eb] ??= new()).Add(ea);
            }
            var left = noneIx.ToList();
            for (int round = 0; round < 10000 && left.Count > 0; round++)
            {
                var got = new List<(int I, double Z)>();
                foreach (int i in left)
                {
                    if (near[i] == null) continue;
                    double sum = 0; int cnt = 0;
                    foreach (int j in near[i]) if (!none[j]) { sum += b.Net.Nodes[j].Elev; cnt++; }
                    if (cnt > 0) got.Add((i, sum / cnt));
                }
                if (got.Count == 0) break;
                foreach (var (i, z) in got) { b.Net.Nodes[i].Elev = z; none[i] = false; b.NoElev.Remove(nid[i]); b.ElevGuess.Add(nid[i]); noElev--; }
                left = left.Where(i => none[i]).ToList();
            }
            if (b.ElevGuess.Count > 0) b.Notes.Add($"둘레에 등고선이 없는 절점 {b.ElevGuess.Count}곳 → 이웃 절점의 표고 평균으로 메움(어림)");
        }
        if (elevAt == null && noElev > 0) b.Notes.Add(noElev == nodes.Count ? "지반고 없음 → 절점 표고를 0 으로(압력 = 수두)" : $"지반고 없음 → 종단이 없는 절점 {noElev}곳의 표고 0");
        else if (noElev > 0) b.Notes.Add($"지반고를 못 읽은 절점 {noElev}곳 → 표고 0");
        int noDia = 0, selfLoop = 0;
        for (int i = 0; i < raw.Pipes.Count; i++)
        {
            var p = raw.Pipes[i];
            if (ends[i].A >= 0 && ends[i].A == ends[i].B && p.Length > o.Tol) selfLoop++;
            if (ends[i].A < 0 || ends[i].A == ends[i].B || p.Length <= o.Tol) continue;
            if (p.DiaMm < 1 && p.Kind != "Pump") noDia++;
            b.Net.Pipes.Add(new HydroPipe
            {
                Id = "P" + (p.Uid.Length > 0 ? p.Uid : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)), From = nid[ends[i].A], To = nid[ends[i].B], Length = p.HydLength, DiaMm = p.DiaMm, Rough = p.Rough,
                Source = p.Source, Existing = p.Existing, Label = p.Label, Kind = p.Kind, Props = p.Props,
            });
            b.PipeOf.Add(i);
        }
        if (noDia > 0) b.Notes.Add($"관경 없는 관 {noDia}개 → 해석 불가(관경을 넣을 것)");
        if (selfLoop > 0) b.Notes.Add($"시점과 종점이 한 절점인 관 {selfLoop:N0}개는 빼고 해석(저절로 못 나눈 닫힌 선 — 아주 짧거나 끝이 거의 붙은 고리 · 한 점에서 끊을 것)");      // 재검토 1205 보통 1 — 전에는 말없이 빠졌다
        // 수요
        if ((raw.RoadAreas.Count > 0 || raw.Services.Count > 0) && raw.Pipes.Count > 0)
        {
            var tree = ServiceTree.Cached(raw, o);      // [JACK 1210] 계량기 · 급수관 · 길이 그대로면 앞의 계산을 다시 씀(연동 중 관 하나에 16초 걸리던 것)
            b.Links = tree.Links; b.Joins = tree.Joins; b.Notes.AddRange(tree.Notes);
        }
        else b.Links = LinkMeters(raw, o);
        var linked = new HashSet<int>();
        // 공급 점이 될 절점(아래 «공급 점»과 같은 규칙 — 가장 가까운 절점) — 수요를 거기에 싣지 않으려고 미리 안다
        var supplyAt = new HashSet<int>();
        foreach (var s0 in raw.Sources)
        {
            if (nodes.Count == 0) break;
            int bi = 0; double bdist = double.MaxValue;
            for (int i = 0; i < nodes.Count; i++) { double d = RawPipe.Dist(nodes[i], s0.At); if (d < bdist) { bdist = d; bi = i; } }
            supplyAt.Add(bi);
        }
        foreach (var l in b.Links)
        {
            double q = raw.Meters[l.Meter].Demand;
            if (ends[l.Pipe].A < 0) continue;
            linked.Add(l.Meter);
            // ★[JACK 1210 «급수관 없이 해석할 때 계량기 사용량은 단순히 가까운 절점에 합해지는 게 원칙 · 급수관이 있으면 급수관을 따라 배수관 위치까지 와서
            //   그 배수관의 시 · 종점 중 가장 가까운 절점으로»] 전: 붙은 자리의 비율로 양 끝 절점에 나눠 실음 → 한 절점에 통째로
            //   · 급수관(도로 · 기존 급수관)을 따라온 것 = 닿은 자리에서 관을 따라 가까운 끝(T < 0.5 = 시점)
            //   · 곧게 붙인 것 = 계량기에서 곧은 거리로 가장 가까운 절점(그 관의 양 끝 가운데)
            int na = ends[l.Pipe].A, nb = ends[l.Pipe].B, to;
            if (l.ByRoad) to = l.T < 0.5 ? na : nb;
            else
            {
                P2 at = raw.Meters[l.Meter].At;
                var ja = b.Net.Nodes[na]; var jb = b.Net.Nodes[nb];
                to = RawPipe.Dist(at, new P2(ja.X, ja.Y)) <= RawPipe.Dist(at, new P2(jb.X, jb.Y)) ? na : nb;
            }
            // 가까운 끝이 공급 점(배수지 · 탱크)이면 수요를 실을 수 없다(거기 실으면 통째로 빠짐) → 그 관의 다른 끝으로
            if (supplyAt.Contains(to)) { int other = to == na ? nb : na; if (!supplyAt.Contains(other)) to = other; }
            b.Net.Nodes[to].Demand += q;
            b.LinkNode[l.Meter] = b.Net.Nodes[to].Id;
            b.DemandTotal += q;
        }
        for (int m = 0; m < raw.Meters.Count; m++) if (!linked.Contains(m)) b.DemandLost += raw.Meters[m].Demand;
        int lost = raw.Meters.Count - linked.Count;
        if (lost > 0) b.Notes.Add($"관에 못 붙인 계량기 {lost}개(수요 {b.DemandLost:0.###} L/s 빠짐)");
        int noUse = raw.Meters.Count(m => m.NoUsage);
        if (noUse > 0) b.Notes.Add($"사용량 표에 없는 계량기 {noUse}개(수요 0)");
        // 공급 점
        // ★[중간 점검 1209] 공급 점을 거리 제한 없이 가장 가까운 절점에 붙이면서 말이 없었다 — 임계값은 두지 않고, 붙인 거리(가장 먼 것)와 «두 공급 점이 같은 절점에 붙음»을 알린다.
        double farD = 0; string farLabel = ""; var srcOnNode = new Dictionary<int, string>(); var sameNode = new List<string>();
        foreach (var s in raw.Sources)
        {
            if (nodes.Count == 0) break;
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < nodes.Count; i++) { double d = RawPipe.Dist(nodes[i], s.At); if (d < bd) { bd = d; best = i; } }
            if (bd > farD) { farD = bd; farLabel = s.Label; }
            if (srcOnNode.TryGetValue(best, out string? prevLabel)) sameNode.Add($"{prevLabel} · {s.Label}"); else srcOnNode[best] = s.Label;
            var n = b.Net.Nodes[best];
            n.Kind = HydroNodeKind.Reservoir; n.Head = s.Level; n.Label = s.Label; n.Tank = s.Tank; n.Props = s.Tank ? s.Props : new Dictionary<string, string>(s.Props);
            if (n.Demand > 0) { b.Notes.Add($"공급 점 {s.Label} 의 수요 {n.Demand:0.###} L/s 는 뺌"); b.DemandTotal -= n.Demand; n.Demand = 0; }
        }
        // ★[중간 점검 1209 독립 검토 14] 거리가 0 만 넘어도(3 cm) 알림이 붙어 «관망 구성 완료» 가 매번 경고색이었다 → 이음 허용 거리(Gap)를 넘을 때만
        if (farD > Math.Max(o.Gap, o.Tol)) b.Notes.Add($"공급 점을 가장 가까운 절점에 붙임 — 가장 먼 것 {farLabel} 은 {farD:0.#} m 떨어짐");
        if (sameNode.Count > 0) b.Notes.Add($"두 공급 점이 같은 절점에 붙음({string.Join(" / ", sameNode)}) — 뒤의 것이 앞의 것을 덮음");
        // ★[JACK 1202 스샷 «해석을 눌러도 결과를 볼 수 없어» — 끊긴 관이 몇 개만 있어도 해석 전체가 거절됐다]
        //   공급 점과 이어지지 않은 덩어리는 빼고 나머지를 해석한다(뺀 관 · 빠진 수요는 알림 — 고치려면 [검증] · [자동 보정]).
        // keepCut = 파일(.net)로 쓸 관망 — 끊긴 덩어리도 빼지 않는다(★검토 1203 높음: 저장하면 끊긴 부분이 파일에서 사라졌다)
        if (!keepCut && raw.Sources.Count > 0 && b.Net.Pipes.Count > 0)
        {
            var adj = new Dictionary<string, List<string>>();
            foreach (var p in b.Net.Pipes)
            {
                (adj.TryGetValue(p.From, out var a1) ? a1 : adj[p.From] = new()).Add(p.To);
                (adj.TryGetValue(p.To, out var a2) ? a2 : adj[p.To] = new()).Add(p.From);
            }
            var seen = new HashSet<string>();
            var todo = new Stack<string>(b.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir).Select(n => n.Id));
            while (todo.Count > 0) { string id = todo.Pop(); if (!seen.Add(id)) continue; if (adj.TryGetValue(id, out var nb)) foreach (string q in nb) todo.Push(q); }
            double lostQ = 0;
            for (int i = b.Net.Pipes.Count - 1; i >= 0; i--)
            {
                if (seen.Contains(b.Net.Pipes[i].From)) continue;
                b.Cut.Add(b.PipeOf[i]); b.CutLength += b.Net.Pipes[i].Length;
                b.Net.Pipes.RemoveAt(i); b.PipeOf.RemoveAt(i);
            }
            foreach (var n in b.Net.Nodes.Where(n => !seen.Contains(n.Id))) lostQ += n.Demand;
            if (b.Cut.Count > 0)
            {
                b.DemandTotal -= lostQ; b.DemandLost += lostQ;
                b.Notes.Add($"공급 점과 안 이어진 관 {b.Cut.Count:N0}개({b.CutLength:N0} m · 수요 {lostQ:0.###} L/s)는 빼고 해석 → [검증] · [자동 보정]으로 이으면 함께 해석");
            }
        }
        // 관이 하나도 안 붙은 절점은 뺀다
        var used = new HashSet<string>(b.Net.Pipes.SelectMany(p => new[] { p.From, p.To }));
        // ★[중간 점검 1209] 해석에서 빠지는 관(자기 고리 · 길이 0)에만 붙은 계량기 수요가 그 절점이 지워질 때 말없이 사라지는데 DemandTotal 에는 남았다 — 지우고 남은 절점 수요로 합계를 다시 맞추고 차이를 알린다.
        b.Net.Nodes.RemoveAll(n => !used.Contains(n.Id));
        double kept = b.Net.Nodes.Sum(n => n.Demand);
        if (Math.Abs(b.DemandTotal - kept) > 1e-9 * Math.Max(1, Math.Abs(b.DemandTotal)))      // ★[독립 검토 15] 큰 관망의 덧셈 순서 오차로 «빠진 수요 0 L/s» 헛알림이 나지 않게 상대 허용치
        {
            double gone = b.DemandTotal - kept;
            b.Notes.Add($"해석에서 빠진 절점의 수요 {gone:0.###} L/s — 합계에서 뺌");
            b.DemandTotal = kept; b.DemandLost += gone;
        }
        return b;
    }
}
