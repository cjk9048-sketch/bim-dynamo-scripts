using System.Globalization;

namespace DH.Pipe.Core.Hydro;

public enum HydroNodeKind { Junction, Reservoir }

/// <summary>관망 절점 — 접합점(수요) 또는 배수지 · 수원(수두 고정).</summary>
public sealed class HydroNode
{
    /// <summary>해석용 이름(EPANET ID · 영문 숫자 31자 안).</summary>
    public string Id { get; set; } = "";
    public HydroNodeKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>절점 표고(m) — 압력을 재는 기준. 관 중심고를 쓴다(지반고가 아니다).</summary>
    public double Elev { get; set; }
    /// <summary>수요량(L/s) — 접합점만.</summary>
    public double Demand { get; set; }
    /// <summary>수두(m) — 배수지 · 수원만(수위 표고).</summary>
    public double Head { get; set; }
    /// <summary>화면에 보일 이름(«배수지» · «No.3+12.0» …).</summary>
    public string Label { get; set; } = "";
    /// <summary>
    /// ★[JACK 1203 스샷(EPANET 의 Tank · Junction 속성 창)] 탱크인가(Kind 는 Reservoir — 물을 대는 절점) · 그 밖의 속성
    /// (탱크: Elev · InitLevel · MinLevel · MaxLevel · Diameter · MinVol · VolCurve … / 절점: Emitter · Pattern · InitQual …).
    /// </summary>
    public bool Tank { get; set; }
    public Dictionary<string, string> Props { get; set; } = new();
    /// <summary>
    /// ★[JACK 1208 «수요 카테고리 셋(사용량 · 배경누수량 · 파열누수량) + 패턴 둘»] 수요 범주 여러 줄 — 접합점만.
    /// 비어 있으면 지금처럼 Demand 한 줄. 비어 있지 않으면 INP 에는 Demand 대신 이것을 쓴다([JUNCTIONS] 에 첫 줄 · [DEMANDS] 에 줄마다 — Demand 값은 그대로 둔다).
    /// </summary>
    public List<HydroDemand> Demands { get; set; } = new();
}

/// <summary>
/// 절점 수요 한 줄(EPANET 의 수요 범주 — INP [DEMANDS] 한 줄) — Base = 기본 수요(L/s · INP 에는 흐름 단위로 바꿔 씀) ·
/// Pattern = 패턴 이름(빈 글 = 기본 패턴) · Category = 범주 이름(INP 에는 «;» 뒤 꼬리말 — EPANET 의 Category).
/// </summary>
public sealed record HydroDemand(double Base, string Pattern, string Category)
{
    /// <summary>범주 이름(ASCII — 엔진이 한글을 못 읽을 수 있음): 사용량 · 배경누수 · 파열누수.</summary>
    public const string Use = "USE", BgLeak = "BGLEAK", Burst = "BURST";
    /// <summary>패턴 처음 이름(ASCII): 사용량 패턴 · 누수량 패턴.</summary>
    public const string UsePattern = "USE", LeakPattern = "LEAK";

    /// <summary>
    /// INP 에 쓸 ASCII 이름 — 한글 범주 · 패턴 이름(사용량 · 배경누수(량) · 파열누수(량) · 파손누수량 · 누수(량))은 위의 이름으로,
    /// 그 밖의 ASCII 가 아닌 글자 · 공백 · «;» · 따옴표는 «_»(31자로 자름 · 쓸 글자가 하나도 없으면 빈 글).
    /// </summary>
    public static string InpName(string? name)
    {
        string s = (name ?? "").Trim();
        switch (s)
        {
            case "사용량": return Use;
            case "배경누수" or "배경누수량": return BgLeak;
            case "파열누수" or "파열누수량" or "파손누수" or "파손누수량": return Burst;
            case "누수" or "누수량": return LeakPattern;
        }
        string a = new string(s.Select(c => c > 32 && c < 127 && c != ';' && c != '"' ? c : '_').ToArray());
        if (a.Length > 31) a = a[..31];
        return a.Any(char.IsLetterOrDigit) ? a : "";
    }
}

/// <summary>관망의 관 한 토막(절점에서 절점까지).</summary>
public sealed class HydroPipe
{
    /// <summary>종류: "" = 관 · "Valve" · "Pump"(선 꼴의 객체 — RawPipe.Kind 와 같다) · 그 속성.</summary>
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Props { get; set; } = new();
    public string Prop(string key) => Props.TryGetValue(key, out var v) ? (v ?? "").Trim() : "";
    public string Id { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>길이(m) — 종단을 따라 잰 실제 길이.</summary>
    public double Length { get; set; }
    /// <summary>안지름(mm).</summary>
    public double DiaMm { get; set; }
    /// <summary>조도(Hazen-Williams C).</summary>
    public double Rough { get; set; } = 110;
    /// <summary>★[검토 1204] 이 관에 조도를 따로 넣었는가(넣은 값 Edits) — 그러면 INP 의 «일괄 조도»(Options.RoughAll)보다 이 관의 값이 앞선다(전에는 일괄 조도가 덮어 넣은 값이 사라졌다).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool RoughFixed { get; set; }
    /// <summary>원본(도면 객체 핸들 · 노선 이름) · 그 원본 안의 측점 범위 — 결과를 도면으로 되돌릴 때 쓴다.</summary>
    public string Source { get; set; } = "";
    public double StaFrom { get; set; }
    public double StaTo { get; set; }
    /// <summary>기존 관인가(신설이 아닌).</summary>
    public bool Existing { get; set; }
    public string Label { get; set; } = "";
    /// <summary>부손실 계수(Loss Coeff.) · 처음 상태(Initial Status: Open / Closed / CV).</summary>
    public double Loss { get; set; }
    public string Status { get; set; } = "Open";
}

/// <summary>
/// EPANET 모드에서 사용자가 넣은 값 — 관망은 켤 때마다 다시 만들므로(신설 노선은 늘 지금 상태) 넣은 값은 이름으로 따로 기억했다가 덮어쓴다.
/// 이름은 흔들리지 않는다(관 = 고유 번호 · 절점 = 자리). 나뉘어 생긴 토막(«P12_1»)은 제 값이 없으면 원래 관(«P12»)의 값을 받는다.
/// </summary>
public sealed class HydroEdits
{
    public sealed class NodeEdit
    {
        public double? Elev { get; set; }
        /// <summary>기본 수요(L/s) — 넣으면 계량기에서 온 수요를 갈음한다.</summary>
        public double? Demand { get; set; }
        public string Description { get; set; } = "";
        public string Tag { get; set; } = "";
        /// <summary>EPANET 속성 창의 나머지 줄(Demand Pattern · Emitter Coeff. · Initial Quality …) — 이름 → 값.</summary>
        public Dictionary<string, string> Extra { get; set; } = new();
        /// <summary>
        /// ★[검토 1204] 값을 넣을 때의 자리(«x,y» · m) — 비어 있으면 안 봄. 이름이 자리 차례 · 측점으로 매겨져 설계 평면선을 고치면 같은 이름이 다른 절점을 가리킬 수 있다
        /// → 지금 그 이름의 절점이 이 자리(0.5 m 안)가 아니면 덮어쓰지 않고 «주인 잃은 값»으로 알린다.
        /// </summary>
        public string At { get; set; } = "";
        public bool IsEmpty => Elev == null && Demand == null && Description.Length == 0 && Tag.Length == 0 && Extra.Count == 0;
    }

    public sealed class PipeEdit
    {
        public double? Length { get; set; }
        public double? DiaMm { get; set; }
        public double? Rough { get; set; }
        public double? Loss { get; set; }
        public string Status { get; set; } = "";
        public string Description { get; set; } = "";
        public string Tag { get; set; } = "";
        /// <summary>EPANET 속성 창의 나머지 줄(Bulk Coeff. · Wall Coeff. · Pattern · Effic. Curve …) — 이름 → 값.</summary>
        public Dictionary<string, string> Extra { get; set; } = new();
        /// <summary>★[검토 1204] 값을 넣을 때 관의 양 끝(«x1,y1;x2,y2» · m) — 비어 있으면 안 봄. 지금 그 이름의 관 양 끝이 다르면(0.5 m 넘게 · 방향 무관) 덮어쓰지 않고 «주인 잃은 값»으로.</summary>
        public string At { get; set; } = "";
        /// <summary>★[재검토 1204] 값을 넣을 때 관의 원본(«DWG:손잡이» 등 — HydroPipe.Source). 양 끝이 옮겨졌어도(설계 평면선의 IP 를 끈 경우) 그 원본에서 나온 관이 하나뿐이면 같은 관으로 보고 지문을 새 자리로.</summary>
        public string Src { get; set; } = "";
        public bool IsEmpty => Extra.Count == 0 && Length == null && DiaMm == null && Rough == null && Loss == null && Status.Length == 0 && Description.Length == 0 && Tag.Length == 0;
    }

    /// <summary>자리 지문 글(«x,y» · «x1,y1;x2,y2»).</summary>
    public static string AtText(params (double X, double Y)[] pts) => string.Join(";", pts.Select(p => p.X.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>자리 지문 글을 점으로(못 읽는 조각은 뺌).</summary>
    public static List<(double X, double Y)> ParseAt(string at)
    {
        var res = new List<(double, double)>();
        foreach (string part in at.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = part.Split(',');
            if (xy.Length == 2 && double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)
                && double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double y)) res.Add((x, y));
        }
        return res;
    }

    private static bool Near((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) <= 0.5 && Math.Abs(a.Y - b.Y) <= 0.5;

    public Dictionary<string, NodeEdit> Nodes { get; set; } = new();
    public Dictionary<string, PipeEdit> Pipes { get; set; } = new();

    public NodeEdit? Node(string id) => Nodes.TryGetValue(id, out var e) ? e : null;

    /// <summary>그 관의 값 — 제 이름에 없으면 원래 관(«_» 앞)의 값.</summary>
    public PipeEdit? Pipe(string id)
    {
        if (Pipes.TryGetValue(id, out var e)) return e;
        if (!Inherit) return null;
        int k = id.LastIndexOf('_');
        return k > 1 && Pipes.TryGetValue(id[..k], out e) ? e : null;
    }

    /// <summary>
    /// «_» 앞 이름의 값을 물려받는가 — 안쪽 이름(P12_3 = 관 12 의 셋째 토막)을 그대로 쓸 때만. EPANET 식 이름 · 파일에서 온 이름(«MAIN_2»)에는 끈다
    /// (★검토 1203: MAIN_2 가 MAIN 의 값을 물려받았다).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Inherit { get; set; } = true;

    /// <summary>만든 관망에 넣은 값을 덮어쓴다. 돌려줌 = 주인을 못 찾은 값의 이름(노선이 옮겨져 그 절점 · 관이 사라짐).</summary>
    public List<string> Apply(HydroNet net)
    {
        var lost = new List<string>();
        var nodes = new Dictionary<string, HydroNode>();
        foreach (var n0 in net.Nodes) nodes[n0.Id] = n0;      // 이름이 겹쳐도(자료 오류) 여기서 죽지 않는다 — 겹침은 Validate 가 알린다
        foreach (var (id, e) in Nodes)
        {
            if (!nodes.TryGetValue(id, out var n)) { if (!e.IsEmpty) lost.Add(id); continue; }
            if (e.At.Length > 0 && ParseAt(e.At) is { Count: 1 } na && !Near(na[0], (n.X, n.Y))) { if (!e.IsEmpty) lost.Add(id); continue; }      // 이름이 다른 자리로 옮겨 감
            if (e.Elev is double z) n.Elev = z;
            if (e.Demand is double q && n.Kind == HydroNodeKind.Junction) n.Demand = q;
            if (!n.Tank) foreach (var (k, v) in e.Extra) n.Props[k] = v;      // 탱크의 속성은 공급 점 자료에 있다
        }
        var seen = new HashSet<string>();
        var srcCount = new Dictionary<string, int>();
        foreach (var q in net.Pipes) if (q.Source.Length > 0) srcCount[q.Source] = srcCount.TryGetValue(q.Source, out int c0) ? c0 + 1 : 1;
        // ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할»] 한 원본(설계 평면선)이 닿은 관에서 토막 여럿으로 나뉘었는데 그 원본의 양 끝은 그대로면
        //   (값을 넣을 때의 양 끝이 토막들의 끝 가운데 둘 다 있음) 그 값은 «통째의 관»에 넣은 것 → 토막 모두에(길이는 빼고).
        //   양 끝까지 옮겨지고 나뉜 것은 어느 관인지 모름 → 전처럼 안 붙임(주인 잃은 값).
        var splitOf = new Dictionary<string, (string Id, PipeEdit E)>();
        // ★[중간 점검 1209] 고친 값마다 전체 관을 훑었다(편집 3천 × 관 3만) — 원본 이름별로 한 번만 묶어 둔다.
        var bySrc = net.Pipes.ToLookup(q => q.Source);
        foreach (var (id, e0) in Pipes)
        {
            if (e0.Src.Length == 0 || !srcCount.TryGetValue(e0.Src, out int n0) || n0 < 2 || ParseAt(e0.At) is not { Count: 2 } at0) continue;
            var ends = new List<(double X, double Y)>();
            bool piece = false;
            foreach (var q in bySrc[e0.Src])
                if (nodes.TryGetValue(q.From, out var qa) && nodes.TryGetValue(q.To, out var qb))
                {
                    ends.Add((qa.X, qa.Y)); ends.Add((qb.X, qb.Y));
                    // ★[검토 1205 높음 — EPANET 에서 관 위에 펌프 · 밸브(ADDON)] 값의 양 끝이 토막 하나의 양 끝과 같으면 그 토막 제 값이지 «통째의 관» 값이 아니다
                    //   (전: 토막 값도 «토막들의 끝 가운데 둘 다 있음»에 걸려 길이가 버려지고 관경이 옆 토막으로 번졌다)
                    if ((Near((qa.X, qa.Y), at0[0]) && Near((qb.X, qb.Y), at0[1])) || (Near((qa.X, qa.Y), at0[1]) && Near((qb.X, qb.Y), at0[0]))) piece = true;
                }
            if (!piece && ends.Any(x => Near(x, at0[0])) && ends.Any(x => Near(x, at0[1]))) splitOf[e0.Src] = (id, e0);
        }
        foreach (var p in net.Pipes)
        {
            var e = Pipe(p.Id);
            bool fromSplit = false;
            if ((e == null || (e.At.Length > 0 && Pipes.ContainsKey(p.Id) && splitOf.TryGetValue(p.Source, out var own) && ReferenceEquals(own.E, e)))
                && p.Source.Length > 0 && splitOf.TryGetValue(p.Source, out var sp))
            {
                e = sp.E; fromSplit = true;
                seen.Add(sp.Id);
            }
            if (e == null) continue;
            if (fromSplit)
            {
                if (p.Kind.Length > 0) continue;
                if (e.DiaMm is double sd && sd > 0) p.DiaMm = sd;
                if (e.Rough is double sr && sr > 0) { p.Rough = sr; p.RoughFixed = true; }
                if (e.Loss is double sk) p.Loss = sk;
                if (e.Status.Length > 0) p.Status = e.Status;
                if (e.Extra.Count > 0) { p.Props = new Dictionary<string, string>(p.Props); foreach (var kv in e.Extra) p.Props[kv.Key] = kv.Value; }
                continue;
            }
            // 제 이름의 값에 자리 지문이 있으면 지금 관의 양 끝과 견준다(물려받는 토막 값은 안 봄 — 토막은 끝이 원래 관과 다르다)
            if (e.At.Length > 0 && Pipes.ContainsKey(p.Id) && ParseAt(e.At) is { Count: 2 } ends && nodes.TryGetValue(p.From, out var nf) && nodes.TryGetValue(p.To, out var nt))
            {
                var f = (nf.X, nf.Y); var t = (nt.X, nt.Y);
                bool same = (Near(ends[0], f) && Near(ends[1], t)) || (Near(ends[0], t) && Near(ends[1], f));
                // 끝이 옮겨졌어도 같은 원본에서 나온 관이 이것 하나뿐이면 같은 관(설계 평면선을 고친 경우) — 지문을 새 자리로
                if (!same && e.Src.Length > 0 && p.Source == e.Src && srcCount.TryGetValue(p.Source, out int sc) && sc == 1) { e.At = AtText(f, t); same = true; }
                if (!same) { seen.Add(p.Id); if (!e.IsEmpty) lost.Add(p.Id); continue; }
            }
            if (p.Kind.Length > 0) { if (e.Loss is double vk) p.Loss = vk; seen.Add(p.Id); continue; }      // 밸브의 부손실(★검토 1203: 다시 만들면 사라졌다)
            // 관의 나머지 줄(Bulk · Wall Coeff.) — 관 자료의 묶음을 더럽히지 않게 새 묶음에
            if (e.Extra.Count > 0) { p.Props = new Dictionary<string, string>(p.Props); foreach (var kv in e.Extra) p.Props[kv.Key] = kv.Value; }
            seen.Add(Pipes.ContainsKey(p.Id) ? p.Id : p.Id[..p.Id.LastIndexOf('_')]);
            // 나뉜 토막은 길이를 물려받지 않는다(길이는 토막마다 다르다)
            if (e.Length is double l && l > 0 && Pipes.ContainsKey(p.Id)) p.Length = l;
            if (e.DiaMm is double d && d > 0) p.DiaMm = d;
            if (e.Rough is double r && r > 0) { p.Rough = r; p.RoughFixed = true; }
            if (e.Loss is double k) p.Loss = k;
            if (e.Status.Length > 0) p.Status = e.Status;
        }
        foreach (var (id, e) in Pipes) if (!seen.Contains(id) && !e.IsEmpty) lost.Add(id);
        return lost;
    }
}

/// <summary>검사에서 나온 것 하나.</summary>
public sealed record HydroIssue(bool Fatal, string Where, string Text);

/// <summary>
/// ★[JACK 1202 «관망해석을 Civil 3D 안에서 — 기존관은 부적절한 관로를, 신설은 해석이 OK 인 노선을 실시설계»]
/// 표준 관망 자료 — Civil 의 객체(노선 · 기존 관 선)와 EPANET 사이에 두는 것. 여기서 연결을 검사하고 INP 를 쓴다.
/// 단위: 길이 m · 지름 mm · 유량 L/s · 수두 · 압력 m(수주).
/// </summary>
/// <summary>EPANET 해석 옵션([OPTIONS]) — INP 를 만들 때 쓴다.</summary>
public sealed class HydroOptions
{
    /// <summary>손실 수두 공식: H-W(Hazen-Williams) · D-W(Darcy-Weisbach) · C-M(Chezy-Manning).</summary>
    public string Headloss { get; set; } = "H-W";
    /// <summary>수요 배수 — 모든 절점의 수요에 곱한다(시간계수를 여기서 줄 수도 있다).</summary>
    public double DemandMultiplier { get; set; } = 1;
    public int Trials { get; set; } = 100;
    public double Accuracy { get; set; } = 0.0001;
    /// <summary>흐름 단위(Flow Units) — 미터계만: LPS · LPM · MLD · CMH · CMD. 압력 m · 길이 m · 관경 mm.</summary>
    public string FlowUnits { get; set; } = "LPS";
    public double SpecificGravity { get; set; } = 1;
    public double Viscosity { get; set; } = 1;
    /// <summary>풀리지 않을 때(If Unbalanced): Stop · Continue.</summary>
    public string Unbalanced { get; set; } = "Continue";
    /// <summary>수요 모형(Demand Model): DDA(수요 고정) · PDA(압력에 따라 수요가 줄어듦).</summary>
    public string DemandModel { get; set; } = "DDA";
    public double MinPressure { get; set; }
    public double RequiredPressure { get; set; } = 0.1;
    public double PressureExponent { get; set; } = 0.5;
    public double HeadError { get; set; }
    public double FlowChange { get; set; }

    /// <summary>사본(옵션 사전도 따로) — 진단 해석처럼 잠깐 다른 값으로 풀 때.</summary>
    public HydroOptions Clone() { var o = (HydroOptions)MemberwiseClone(); o.Extra = new Dictionary<string, string>(Extra); return o; }

    public static readonly string[] Units = { "LPS", "LPM", "MLD", "CMH", "CMD" };
    public static string UnitName(string u) => Array.IndexOf(Units, u) >= 0 ? u : "LPS";
    /// <summary>1 L/s 가 그 단위로 얼마인가.</summary>
    public static double PerLps(string u) => UnitName(u) switch { "LPM" => 60, "MLD" => 0.0864, "CMH" => 3.6, "CMD" => 86.4, _ => 1 };
    /// <summary>관의 조도를 한꺼번에 바꿀 값(0 = 관마다의 값 그대로). H-W 는 C · D-W 는 mm · C-M 은 n.</summary>
    public double RoughAll { get; set; }
    /// <summary>EPANET 옵션 창의 나머지 줄(Default Pattern · Emitter Exponent · Status Report · CHECKFREQ · MAXCHECK · DAMPLIMIT · Quality · Reactions · Times · Energy) — 이름 → 값.</summary>
    public Dictionary<string, string> Extra { get; set; } = new();
    public string Ex(string key, string fallback = "") => Extra.TryGetValue(key, out var v) && (v ?? "").Trim().Length > 0 ? v.Trim() : fallback;
}

public sealed class HydroNet
{
    public string Title { get; set; } = "";
    public HydroOptions Options { get; set; } = new();
    public List<HydroNode> Nodes { get; } = new();
    public List<HydroPipe> Pipes { get; } = new();
    /// <summary>곡선(펌프 곡선 …) — EPANET 의 [CURVES].</summary>
    public List<HydroCurve> Curves { get; set; } = new();
    /// <summary>시간 패턴 · 제어(Simple Controls) · 규칙(Rule-Based Controls) — EPANET 의 [PATTERNS] · [CONTROLS] · [RULES].</summary>
    public List<HydroPattern> Patterns { get; set; } = new();
    public string Controls { get; set; } = "";
    public string Rules { get; set; } = "";

    public HydroNode? Node(string id) => Nodes.FirstOrDefault(n => n.Id == id);

    /// <summary>해석 전에 걸러야 할 것들 — Fatal 이 하나라도 있으면 해석하지 않는다.</summary>
    public List<HydroIssue> Validate()
    {
        var res = new List<HydroIssue>();
        var ids = new HashSet<string>();
        foreach (var n in Nodes)
        {
            if (!ValidId(n.Id)) res.Add(new(true, n.Id, "절점 이름을 EPANET 이 못 읽음(영문 · 숫자 31자 안)"));
            if (!ids.Add(n.Id)) res.Add(new(true, n.Id, "절점 이름 겹침"));
        }
        var lids = new HashSet<string>();
        var adj = new Dictionary<string, List<string>>();
        foreach (var p in Pipes)
        {
            if (!ValidId(p.Id)) res.Add(new(true, p.Id, "관 이름을 EPANET 이 못 읽음"));
            if (!lids.Add(p.Id)) res.Add(new(true, p.Id, "관 이름 겹침"));
            if (!ids.Contains(p.From) || !ids.Contains(p.To)) { res.Add(new(true, p.Id, "끝 절점 없음")); continue; }
            if (p.From == p.To) res.Add(new(true, p.Id, "양 끝이 같은 절점"));
            if (p.Kind.Length == 0 && p.Length < 0.01) res.Add(new(true, p.Id, "길이 0"));
            if (p.Kind != "Pump" && p.DiaMm < 1) res.Add(new(true, p.Id, "관경 없음"));
            if (p.Kind.Length == 0 && p.Rough <= 0) res.Add(new(true, p.Id, "조도 없음"));
            if (p.Kind == "Pump" && p.Prop("Curve").Length == 0 && p.Prop("Power").Length == 0) res.Add(new(true, p.Id, "펌프 곡선 · 동력 없음 → 속성 창에서 Pump Curve 나 Power"));
            if (p.Kind == "Pump" && p.Prop("Curve").Length > 0 && Curves.All(c => c.Id != p.Prop("Curve"))) res.Add(new(true, p.Id, $"펌프 곡선 «{p.Prop("Curve")}» 없음 → Browser 의 Curves 에서 만들 것"));
            (adj.TryGetValue(p.From, out var a) ? a : adj[p.From] = new()).Add(p.To);
            (adj.TryGetValue(p.To, out var b) ? b : adj[p.To] = new()).Add(p.From);
        }
        var sources = Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir).ToList();
        if (sources.Count == 0) res.Add(new(true, "", "배수지 · 수원 없음 → 공급 점을 하나 이상"));
        // 수원에서 닿지 않는 절점(끊긴 관망) — EPANET 은 이런 관망을 풀지 못한다
        var seen = new HashSet<string>();
        var todo = new Stack<string>(sources.Select(n => n.Id));
        while (todo.Count > 0)
        {
            string id = todo.Pop();
            if (!seen.Add(id)) continue;
            if (adj.TryGetValue(id, out var nb)) foreach (string q in nb) todo.Push(q);
        }
        foreach (var n in Nodes) if (!seen.Contains(n.Id) && sources.Count > 0) res.Add(new(true, n.Id, "수원과 이어지지 않음(끊긴 관망)"));
        if (Nodes.All(n => n.Kind != HydroNodeKind.Junction || (n.Demand <= 0 && n.Demands.All(d => d.Base <= 0)))) res.Add(new(false, "", "수요량이 모두 0 — 물이 흐르지 않음"));
        // ★[검토 1206 M3] 제어 · 규칙이 관망에 없는 이름을 가리킴(지운 펌프 · 밸브 · 절점 …) — 치명 아님
        //   ★[검토 1206 2차 M3] 그 줄(규칙은 묶음 통째)은 INP 에 안 넣음(ToInp · Sendable) — 알림은 한 줄(UnsentNote)
        var miss = HydroControlRefs.Missing(Controls, Rules, ids, lids);
        if (miss.Count > 0 && UnsentNote() is { Length: > 0 } unsent) res.Add(new(false, string.Join(" · ", miss.Take(5).Select(m => m.Id)) + (miss.Count > 5 ? " …" : ""), unsent));
        return res;
    }

    /// <summary>
    /// ★[검토 1206 2차 M3] INP 로 보낼 제어 · 규칙 — 관망에 없는 이름(절점 · 관 · 펌프 · 밸브)을 가리키는 줄 · RULE 묶음은 뺌(Error 203 · 204 막기).
    /// 이 관망 글(Controls · Rules)과 관 자료는 그대로. 도킹 보내기 · INP 저장 · 툴킷 해석이 모두 ToInp 로 이것을 쓴다.
    /// </summary>
    public (string Controls, string Rules, int Lines, int RulesDropped) Sendable()
        => HydroControlRefs.KeepKnown(Controls, Rules, new HashSet<string>(Nodes.Select(n => n.Id), StringComparer.Ordinal), new HashSet<string>(Pipes.Select(p => p.Id), StringComparer.Ordinal));

    /// <summary>★[검토 1206 2차 M3] «관망에 없는 이름이라 안 보낸 제어 · 규칙 n줄 …» — 뺀 것이 없으면 "".</summary>
    public string UnsentNote()
    {
        var (_, _, nl, nr) = Sendable();
        if (nl + nr == 0) return "";
        var miss = HydroControlRefs.Missing(Controls, Rules, Nodes.Select(n => n.Id), Pipes.Select(p => p.Id));
        return $"관망에 없는 이름이라 안 보낸 제어 · 규칙 {nl + nr}줄(제어 줄 {nl} · RULE 묶음 {nr} — 이름 {string.Join(" · ", miss.Take(5).Select(m => m.Id))}{(miss.Count > 5 ? " …" : "")} · 관 자료엔 남음)";
    }

    private static bool ValidId(string id) => HydroNames.Valid(id);

    /// <summary>EPANET 입력 글(INP) — 정상 상태 한 번(Duration 0) · L/s · Hazen-Williams.</summary>
    /// <param name="allControls">★[검토 1206 2차 M3] 제어 · 규칙을 거르지 않고 다 씀 — 칸만 견줄 때(절점 · 관 없이 만든 관망 · 도킹 받기의 «지금 캐드 칸»). 보낼 INP 는 거름(처음 값).</param>
    public string ToInp(bool allControls = false)
    {
        string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        // 제목: 영문 · 숫자가 아닌 글은 엔진이 못 읽을 수 있어 물음표로(파일의 글 꼴은 UTF-8)
        sb.AppendLine("[TITLE]").AppendLine(Title.Trim().Length > 0 ? new string(Title.Trim().Select(c => c < 128 ? c : '?').ToArray()) : "DH Pipe").AppendLine();
        sb.AppendLine("[JUNCTIONS]");
        // 수요는 안에서 늘 L/s 로 들고, 고른 흐름 단위(Flow Units)로 바꿔 쓴다 — 결과의 유량 · 수요도 그 단위로 돌아온다
        double qf = HydroOptions.PerLps(Options.FlowUnits);
        // ★[JACK 1208] 수요 범주(Demands)의 패턴 — 모델에 있으면 그 이름 그대로, 없으면 ASCII 이름(HydroDemand.InpName)으로 쓰고 곱수 1 로 [PATTERNS] 에 함께 적는다
        //   (없는 패턴 이름을 적으면 엔진이 입력 오류를 낸다)
        var addPats = new List<string>();
        string DemPat(string pat)
        {
            pat = (pat ?? "").Trim();
            if (pat.Length == 0 || Patterns.Any(p => p.Id == pat)) return pat;
            string a = HydroDemand.InpName(pat);
            if (a.Length > 0 && !Patterns.Any(p => p.Id == a) && !addPats.Contains(a)) addPats.Add(a);
            return a;
        }
        foreach (var n in Nodes.Where(n => n.Kind == HydroNodeKind.Junction))
        {
            // 범주가 있으면 [JUNCTIONS] 에는 첫 줄(EPANET 이 저장하는 꼴) — 아래 [DEMANDS] 가 이것을 갈음한다(EPANET 규칙)
            if (n.Demands.Count > 0) { string p0 = DemPat(n.Demands[0].Pattern); sb.AppendLine($"{n.Id}\t{F(n.Elev)}\t{F(n.Demands[0].Base * qf)}" + (p0.Length > 0 ? "\t" + p0 : "")); continue; }
            sb.AppendLine($"{n.Id}\t{F(n.Elev)}\t{F(n.Demand * qf)}" + (HydroInpExtras.Pat(this, n.Props.TryGetValue("Pattern", out var jp) ? (jp ?? "").Trim() : "") is { Length: > 0 } jpat ? "\t" + jpat : ""));
        }
        sb.AppendLine().AppendLine("[RESERVOIRS]");
        foreach (var n in Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir && !n.Tank)) sb.AppendLine($"{n.Id}\t{F(n.Head)}" + (HydroInpExtras.Pat(this, n.Props.TryGetValue("Pattern", out var rp) ? (rp ?? "").Trim() : "") is { Length: > 0 } rpat ? "\t" + rpat : ""));
        var tanks = Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir && n.Tank).ToList();
        if (tanks.Count > 0)
        {
            sb.AppendLine().AppendLine("[TANKS]");
            foreach (var n in tanks)
            {
                string P(string k, string d) => n.Props.TryGetValue(k, out var v) && (v ?? "").Trim().Length > 0 ? v.Trim() : d;
                string line = $"{n.Id}\t{P("Elev", "0")}\t{P("InitLevel", "10")}\t{P("MinLevel", "0")}\t{P("MaxLevel", "20")}\t{P("Diameter", "50")}\t{P("MinVol", "0")}";
                bool over = P("Overflow", "No").Equals("Yes", StringComparison.OrdinalIgnoreCase);
                if (P("VolCurve", "").Length > 0) line += "\t" + P("VolCurve", "");
                else if (over) line += "\t*";
                if (over) line += "\tYES";      // ★검토 1203: 넘침(Overflow) 설정이 빠졌다
                sb.AppendLine(line);
            }
        }
        var emit = Nodes.Where(n => n.Kind == HydroNodeKind.Junction && n.Props.TryGetValue("Emitter", out var ev) && double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out double ec) && ec > 0).ToList();
        if (emit.Count > 0)
        {
            sb.AppendLine().AppendLine("[EMITTERS]");
            foreach (var n in emit) sb.AppendLine($"{n.Id}\t{n.Props["Emitter"].Trim()}");
        }
        // ★[JACK 1208] 수요 범주 — 범주마다 한 줄 «절점 · 기본 수요 · 패턴 ;범주»(범주 이름은 ASCII 꼬리말)
        var multi = Nodes.Where(n => n.Kind == HydroNodeKind.Junction && n.Demands.Count > 0).ToList();
        if (multi.Count > 0)
        {
            sb.AppendLine().AppendLine("[DEMANDS]");
            foreach (var n in multi)
                foreach (var d in n.Demands)
                {
                    string cat = HydroDemand.InpName(d.Category);
                    sb.AppendLine($"{n.Id}\t{F(d.Base * qf)}\t{DemPat(d.Pattern)}" + (cat.Length > 0 ? "\t;" + cat : ""));
                }
        }
        sb.AppendLine().AppendLine("[PIPES]");
        foreach (var p in Pipes.Where(p => p.Kind.Length == 0)) sb.AppendLine($"{p.Id}\t{p.From}\t{p.To}\t{F(p.Length)}\t{F(p.DiaMm)}\t{F(Options.RoughAll > 0 && !p.RoughFixed ? Options.RoughAll : p.Rough)}\t{F(Math.Max(0, p.Loss))}\t{(p.Status is "Closed" or "CV" ? p.Status : "Open")}");
        // 펌프 · 밸브(선 꼴의 객체 — 길이 없음)
        var pumps = Pipes.Where(p => p.Kind == "Pump").ToList();
        if (pumps.Count > 0)
        {
            sb.AppendLine().AppendLine("[PUMPS]");
            foreach (var p in pumps)
            {
                string curve = p.Prop("Curve"), power = p.Prop("Power"), speed = p.Prop("Speed");
                string spec = curve.Length > 0 ? "HEAD " + curve : "POWER " + (power.Length > 0 ? power : "1");
                if (speed.Length > 0 && speed != "1") spec += " SPEED " + speed;
                if (HydroInpExtras.Pat(this, p.Prop("Pattern")).Length > 0) spec += " PATTERN " + p.Prop("Pattern");
                sb.AppendLine($"{p.Id}\t{p.From}\t{p.To}\t{spec}");
            }
        }
        var valves = Pipes.Where(p => p.Kind == "Valve").ToList();
        if (valves.Count > 0)
        {
            sb.AppendLine().AppendLine("[VALVES]");
            foreach (var p in valves)
            {
                string type = p.Prop("Type"); if (type.Length == 0) type = "PRV";
                string setting = p.Prop("Setting"); if (setting.Length == 0) setting = "0";
                sb.AppendLine($"{p.Id}\t{p.From}\t{p.To}\t{F(p.DiaMm)}\t{type}\t{setting}\t{F(Math.Max(0, p.Loss))}");
            }
        }
        var fixedStatus = Pipes.Where(p => (p.Kind == "Valve" && p.Prop("Status") is "Open" or "Closed") || (p.Kind == "Pump" && p.Prop("Status") == "Closed")).ToList();
        if (fixedStatus.Count > 0)
        {
            sb.AppendLine().AppendLine("[STATUS]");
            foreach (var p in fixedStatus) sb.AppendLine($"{p.Id}\t{p.Prop("Status")}");
        }
        if (Curves.Count > 0)
        {
            sb.AppendLine().AppendLine("[CURVES]");
            foreach (var c in Curves) foreach (var q in c.Pts) if (q.Length >= 2) sb.AppendLine($"{c.Id}\t{F(q[0])}\t{F(q[1])}");
        }
        sb.AppendLine().AppendLine("[COORDINATES]");
        foreach (var n in Nodes) sb.AppendLine($"{n.Id}\t{F(n.X)}\t{F(n.Y)}");
        string hl = Options.Headloss is "D-W" or "C-M" ? Options.Headloss : "H-W";
        sb.AppendLine().AppendLine("[OPTIONS]").AppendLine("Units\t" + HydroOptions.UnitName(Options.FlowUnits)).AppendLine("Headloss\t" + hl).AppendLine("Trials\t" + Math.Clamp(Options.Trials, 1, 10000))
            .AppendLine("Accuracy\t" + F(Math.Clamp(Options.Accuracy, 1e-8, 0.1))).AppendLine("Demand Multiplier\t" + F(Options.DemandMultiplier > 0 ? Options.DemandMultiplier : 1))
            .AppendLine("Specific Gravity\t" + F(Options.SpecificGravity > 0 ? Options.SpecificGravity : 1)).AppendLine("Viscosity\t" + F(Options.Viscosity > 0 ? Options.Viscosity : 1))
            .AppendLine("Unbalanced\t" + (Options.Unbalanced == "Stop" ? "Stop" : "Continue " + Options.Ex("Unbalanced N", "10")))      // ★[검토 1206 M3] EPANET 에서 고친 N 도 왕복
            .AppendLine("Demand Model\t" + (Options.DemandModel == "PDA" ? "PDA" : "DDA"));
        if (Options.DemandModel == "PDA")
            sb.AppendLine("Minimum Pressure\t" + F(Options.MinPressure)).AppendLine("Required Pressure\t" + F(Math.Max(Options.RequiredPressure, Options.MinPressure + 0.1))).AppendLine("Pressure Exponent\t" + F(Options.PressureExponent > 0 ? Options.PressureExponent : 0.5));
        if (Options.Ex("Emitter Exponent").Length > 0) sb.AppendLine("Emitter Exponent	" + Options.Ex("Emitter Exponent"));
        foreach (string k in new[] { "CHECKFREQ", "MAXCHECK", "DAMPLIMIT" }) if (Options.Ex(k).Length > 0) sb.AppendLine(k + "	" + Options.Ex(k));
        if (Options.HeadError > 0) sb.AppendLine("HEADERROR\t" + F(Options.HeadError));
        if (Options.FlowChange > 0) sb.AppendLine("FLOWCHANGE\t" + F(Options.FlowChange));
        HydroInpExtras.Options(sb, this);
        if (addPats.Count == 0) HydroInpExtras.Sections(sb, this, allControls);
        else
        {
            // 모델에 없는 범주 패턴을 이번 글에만 더해 [PATTERNS] 를 한 번에 쓴다(관망의 패턴 목록은 그대로 되돌림)
            var keep = Patterns;
            Patterns = keep.Concat(addPats.Select(id => new HydroPattern { Id = id, Mult = new List<double> { 1 } })).ToList();
            try { HydroInpExtras.Sections(sb, this, allControls); }
            finally { Patterns = keep; }
        }
        sb.AppendLine().AppendLine("[END]");
        return sb.ToString();
    }
}

/// <summary>곡선 하나(EPANET 의 Curve) — 종류 PUMP · EFFICIENCY · VOLUME · HEADLOSS.</summary>
public sealed class HydroCurve
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "PUMP";
    public string Description { get; set; } = "";
    public List<double[]> Pts { get; set; } = new();
}

/// <summary>해석 결과 — 절점(수두 · 압력) · 관(유량 · 유속 · 손실 수두).</summary>
public sealed class HydroResult
{
    public sealed record NodeOut(double Head, double Pressure, double Demand, double Quality = 0);
    /// <param name="Flow">L/s(From → To 가 +).</param>
    /// <param name="Headloss">그 관 전체의 손실 수두(m).</param>
    /// <param name="Status">엔진의 상태 값(0 ~ 2 닫힘 · 3 열림 · 4 조절 중 · 5 ~ 7 열림(한계)).</param>
    public sealed record PipeOut(double Flow, double Velocity, double Headloss, double Quality = 0, int Status = 3, double Setting = 0, double Reaction = 0, double Friction = 0);

    /// <summary>엔진의 이진 결과(시간마다의 값 · 펌프 에너지 …) — 시간 모의 · 수질 · 표 · 그래프가 여기서 읽는다. 옛 방식(글 결과)이면 null.</summary>
    public EpaOutFile? Out { get; set; }
    /// <summary>지금 Nodes · Pipes 에 올려 둔 보고 시각의 번호(0 부터).</summary>
    public int Period { get; private set; }
    /// <summary>엔진이 쓴 보고서 글(Status Report).</summary>
    public string Report { get; set; } = "";
    /// <summary>관의 길이(이름 → m) — 이진 결과의 단위 손실(m/km)을 관 전체의 손실 수두로 바꾸는 데 쓴다.</summary>
    public Dictionary<string, double> Lengths { get; } = new();

    /// <summary>그 보고 시각의 값을 Nodes · Pipes 에 올린다.</summary>
    public void Show(int period)
    {
        if (Out == null || Out.Periods == 0) return;
        period = Math.Clamp(period, 0, Out.Periods - 1);
        Period = period;
        Nodes.Clear(); Pipes.Clear();
        for (int i = 0; i < Out.NodeCount; i++)
            Nodes[Out.NodeIds[i]] = new NodeOut(Out.Node(period, EpaOutFile.NHead, i), Out.Node(period, EpaOutFile.NPressure, i), Out.Node(period, EpaOutFile.NDemand, i), Out.Node(period, EpaOutFile.NQuality, i));
        for (int i = 0; i < Out.LinkCount; i++)
        {
            string id = Out.LinkIds[i];
            double hl = Out.Link(period, EpaOutFile.LHeadloss, i);
            // 관(종류 0 · 1)은 단위 손실(m/km)로 적혀 있다 → 관 전체의 손실 수두(m). 펌프 · 밸브는 손실 수두 그대로
            if (Out.LinkTypes[i] <= 1) hl = Lengths.TryGetValue(id, out double len) ? hl * len / 1000 : 0;
            Pipes[id] = new PipeOut(Out.Link(period, EpaOutFile.LFlow, i), Out.Link(period, EpaOutFile.LVelocity, i), hl, Out.Link(period, EpaOutFile.LQuality, i),
                (int)Math.Round(Out.Link(period, EpaOutFile.LStatus, i)), Out.Link(period, EpaOutFile.LSetting, i), Out.Link(period, EpaOutFile.LReaction, i), Out.Link(period, EpaOutFile.LFriction, i));
        }
    }

    /// <summary>상태 값 → EPANET 화면의 글.</summary>
    public static string StatusText(int code) => code switch { 0 or 1 or 2 => "Closed", 4 => "Active", _ => "Open" };

    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public List<string> Warnings { get; } = new();
    public Dictionary<string, NodeOut> Nodes { get; } = new();
    public Dictionary<string, PipeOut> Pipes { get; } = new();

    /// <summary>도우미 프로그램이 쓴 결과 글을 읽는다(줄마다 «N|L|E|W 탭 값들»).</summary>
    public static HydroResult Parse(string text)
    {
        var r = new HydroResult();
        var inv = CultureInfo.InvariantCulture;
        foreach (string line in text.Split('\n'))
        {
            var p = line.TrimEnd('\r').Split('\t');
            if (p.Length < 2) continue;
            try
            {
                switch (p[0])
                {
                    // ★[중간 점검 1209] 끊긴 줄(«N	J1	12.3»)이면 p[3] 에서 IndexOutOfRange 로 죽었다(FormatException 만 잡음) — 칸이 모자란 줄은 알리고 건너뛴다.
                    case "N" or "L" when p.Length < 5: r.Warnings.Add("결과 줄의 칸이 모자람: " + line.Trim()); break;
                    case "N": r.Nodes[p[1]] = new NodeOut(double.Parse(p[2], inv), double.Parse(p[3], inv), double.Parse(p[4], inv)); break;
                    case "L": r.Pipes[p[1]] = new PipeOut(double.Parse(p[2], inv), double.Parse(p[3], inv), double.Parse(p[4], inv)); break;
                    case "E": r.Error = p[1]; break;
                    case "W": r.Warnings.Add(p[1]); break;
                    case "OK": r.Ok = true; break;
                }
            }
            catch (FormatException) { r.Warnings.Add("결과 줄을 못 읽음: " + line.Trim()); }
        }
        if (!r.Ok && r.Error.Length == 0) r.Error = "해석 결과 없음";
        return r;
    }
}

/// <summary>
/// 설계 검토 기준 — 해석 결과(계산)와 적합 판정을 나눈다. 값은 과업마다 정한다(여기 처음 값은 출발점일 뿐 — 기준 출처를 확인해 고칠 것).
/// </summary>
public sealed class HydroCriteria
{
    /// <summary>최소 · 최대 압력(m 수주).</summary>
    public double MinPressure { get; set; } = 15;
    public double MaxPressure { get; set; } = 70;
    /// <summary>최소 · 최대 유속(m/s). 최소는 0 이면 안 본다.</summary>
    public double MinVelocity { get; set; }
    public double MaxVelocity { get; set; } = 3.0;
    /// <summary>허용 동수경사(m/km). 0 이면 안 본다.</summary>
    public double MaxGradient { get; set; }

    public sealed record Verdict(string Id, bool IsPipe, bool Ok, string Why);

    public List<Verdict> Judge(HydroNet net, HydroResult res)
    {
        var list = new List<Verdict>();
        foreach (var n in net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction))
        {
            if (!res.Nodes.TryGetValue(n.Id, out var o)) { list.Add(new(n.Id, false, false, "결과 없음")); continue; }
            string why = o.Pressure < MinPressure - 1e-9 ? $"압력 {o.Pressure:0.0} m < 최소 {MinPressure:0.#}" : o.Pressure > MaxPressure + 1e-9 ? $"압력 {o.Pressure:0.0} m > 최대 {MaxPressure:0.#}" : "";
            list.Add(new(n.Id, false, why.Length == 0, why));
        }
        foreach (var p in net.Pipes)
        {
            if (!res.Pipes.TryGetValue(p.Id, out var o)) { list.Add(new(p.Id, true, false, "결과 없음")); continue; }
            double v = Math.Abs(o.Velocity), grad = p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0;
            string why = v > MaxVelocity + 1e-9 ? $"유속 {v:0.00} m/s > 최대 {MaxVelocity:0.##}"
                : MinVelocity > 0 && v < MinVelocity - 1e-9 ? $"유속 {v:0.00} m/s < 최소 {MinVelocity:0.##}"
                : MaxGradient > 0 && grad > MaxGradient + 1e-9 ? $"동수경사 {grad:0.0} m/km > 허용 {MaxGradient:0.#}" : "";
            list.Add(new(p.Id, true, why.Length == 0, why));
        }
        return list;
    }
}

/// <summary>
/// 해석 실행 — EPANET 툴킷(32비트 DLL)은 64비트인 Civil 안에서 못 부른다 → 도우미 프로그램(DH.Pipe.Epanet.exe · 32비트)을 따로 띄워 돌린다.
/// 도우미가 죽어도 Civil 은 멀쩡하다(개발방향 글이 권한 «독립 해석 프로세스»).
/// </summary>
public static class HydroRunner
{
    /// <summary>EPANET 프로그램이 INP 를 읽고 쓰는 글자표 — 윈도우의 ANSI 코드 페이지(한국어 윈도우 = 949). 못 구하면 949.</summary>
    public static System.Text.Encoding InpEncoding()
    {
        try
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            int cp = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return System.Text.Encoding.GetEncoding(cp > 0 ? cp : 949);
        }
        catch { try { return System.Text.Encoding.GetEncoding(949); } catch { return new System.Text.UTF8Encoding(false); } }
    }

    /// <summary>Run 이 그 작업 폴더에 남기는 이진 결과 파일(EPANET .out) — 파일 이름에 프로세스 번호가 붙으므로 부르는 쪽은 이름을 짐작하지 말고 이것을 쓴다.</summary>
    public static string BinPath(string workDir) => Path.Combine(workDir, "net_" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".out");

    /// <summary>
    /// ★[독립 검토 11] 파일 이름에 프로세스 번호가 붙어 Civil 을 켤 때마다 한 벌씩(시간 모의 bin 은 수십 MB) 쌓였다 →
    /// 그 폴더를 이 프로세스에서 처음 쓸 때 «끝난 프로세스»의 net_번호.* 를 지운다(살아 있거나 알 수 없으면 둠).
    /// </summary>
    private static void SweepDead(string workDir)
    {
        lock (Swept) if (!Swept.Add(Path.GetFullPath(workDir))) return;
        try
        {
            foreach (string f in Directory.GetFiles(workDir, "net_*"))
            {
                string name = Path.GetFileName(f);
                int dot = name.IndexOf('.', 4);
                if (dot <= 4 || !int.TryParse(name.AsSpan(4, dot - 4), NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id == Environment.ProcessId || Alive(id)) continue;
                try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    private static readonly HashSet<string> Swept = new(StringComparer.OrdinalIgnoreCase);
    private static bool Alive(int id)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(id); return !p.HasExited; }
        catch (ArgumentException) { return false; }                  // 그 번호의 프로세스 없음
        catch (Exception) { return true; }                           // 권한 없음 등 — 알 수 없으면 지우지 않음
    }

    /// <summary>★[JACK 1210 남은 일 E7] 해석 시간 한도(ms) — 작성기 · 진단 · 도킹 칸 모두 이 한 값(전: 엔진 60초 · 도킹 120초). 120초 = 긴 시간 모의 · 수질까지 넉넉히(내 판단).</summary>
    public const int TimeoutMs = 120000;

    public static HydroResult Run(HydroNet net, string exePath, string workDir, int timeoutMs = TimeoutMs)
    {
        var issues = net.Validate();
        if (issues.Any(i => i.Fatal)) return new HydroResult { Error = "입력 오류 — " + string.Join(" · ", issues.Where(i => i.Fatal).Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)) };
        if (!File.Exists(exePath)) return new HydroResult { Error = "해석 도우미 없음 — " + exePath };
        Directory.CreateDirectory(workDir);
        SweepDead(workDir);
        // ★[중간 점검 1209] 작업 폴더가 고정 이름이라 Civil 두 개가 동시에 풀면 서로의 INP · 결과를 덮었다 → 파일 이름에 프로세스 번호를 붙인다(이 파일 이름을 따로 가정해 읽는 곳 없음 — 확인함).
        string pid = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        string inp = Path.Combine(workDir, "net_" + pid + ".inp"), outp = Path.Combine(workDir, "net_" + pid + ".out.txt");
        // ★[JACK 1204 «똑같은 INP 인데 EPANET 은 Run Successful · 우리는 해석 못 함» · 원인(그 실행의 INP 와 보고서로 확인): Error 252 invalid ID name]
        //   EPANET 의 이름 한도는 31 «바이트». EPANET 프로그램은 INP 를 윈도우의 글자표(한국어 = CP949 · 한글 2바이트)로 읽고 쓰는데,
        //   우리는 엔진에 넘기는 INP 를 UTF-8(한글 3바이트)로 적었다 → 한글 11자짜리 패턴 이름이 22바이트 → 33바이트가 돼 한도를 넘었다.
        //   → EPANET 과 같은 글자표로 적는다.
        // ★[중간 점검 1209 독립 검토 11] 시간 초과로 죽인 도우미가 5초 안에 안 끝나면 다음 해석의 INP 쓰기 · 결과 지우기가 IOException 을 그대로 던졌다 → 알림으로
        try
        {
            File.WriteAllText(inp, net.ToInp(), InpEncoding());
            if (File.Exists(outp)) File.Delete(outp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new HydroResult { Error = "해석 파일을 못 씀(앞 해석이 아직 끝나지 않았거나 다른 프로그램이 열고 있음) — " + ex.Message }; }
        var psi = new System.Diagnostics.ProcessStartInfo(exePath) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exePath)! };
        // EPANET 과 같은 차례(수리 → 수질 → 보고)로 풀고 이진 결과 파일을 남기게 한다 — 시간 모의 · 수질 · 에너지까지 그 파일에서 읽는다
        string bin = BinPath(workDir), rpt = Path.ChangeExtension(outp, ".rpt");
        // ★[중간 점검 1209] 지난 결과 파일을 못 지운 채(다른 창이 열고 있음 등) 해석이 그 파일을 못 덮으면, 지난 결과를 이번 결과로 읽었다(말없이 틀린 값)
        //   → 결과 파일을 못 지우면 해석하지 않고 알린다 · 보고서는 이번에 새로 쓴 것만 읽는다
        try { if (File.Exists(bin)) File.Delete(bin); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new HydroResult { Error = "지난 해석 결과 파일을 못 지움(다른 프로그램이 열고 있음) — " + ex.Message }; }
        // ★[독립 검토 10] 보고서를 못 지우면 이번 회차는 보고서를 읽지 않는다(시각 비교의 2초 여유 안에 끝난 앞 회차 보고서를 이번 것으로 읽을 수 있었다)
        bool rptOld = false;
        try { if (File.Exists(rpt)) File.Delete(rpt); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rptOld = true; }
        var started = DateTime.UtcNow.AddSeconds(-2);
        psi.ArgumentList.Add(inp); psi.ArgumentList.Add(outp); psi.ArgumentList.Add(bin);
        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc == null) return new HydroResult { Error = "해석 도우미를 못 띄움" };
        if (!proc.WaitForExit(timeoutMs)) { /* ★[중간 점검 1209] Kill 뒤 끝나기를 안 기다려 다음 실행의 File.Delete 가 IOException → 자식까지 죽이고 5초 기다린다 */ try { proc.Kill(true); proc.WaitForExit(5000); } catch { } return new HydroResult { Error = $"해석이 {timeoutMs / 1000}초 안에 안 끝남" }; }
        if (!File.Exists(outp)) return new HydroResult { Error = $"해석 도우미가 결과를 안 씀(끝 값 {proc.ExitCode})" };
        var res = HydroResult.Parse(File.ReadAllText(outp));
        if (rptOld) res.Warnings.Add("보고서(.rpt) — 지난 회차 것을 못 지워 이번 보고서는 안 읽음");
        else try { if (File.Exists(rpt) && File.GetLastWriteTimeUtc(rpt) >= started) res.Report = File.ReadAllText(rpt); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { res.Warnings.Add("보고서(.rpt)를 못 읽음 — " + ex.Message); }
        if (res.Ok)
        {
            try
            {
                res.Out = EpaOutFile.Read(bin);
                foreach (var p in net.Pipes) res.Lengths[p.Id] = p.Length;
                if (res.Out.Periods == 0) { res.Ok = false; res.Error = "결과가 비어 있음(보고 시각 0개)"; }
                else res.Show(0);
            }
            catch (Exception ex) { res.Ok = false; res.Error = "결과 파일을 못 읽음 — " + ex.Message; }
        }
        foreach (var i in issues.Where(i => !i.Fatal)) res.Warnings.Add(i.Text);
        return res;
    }
}
