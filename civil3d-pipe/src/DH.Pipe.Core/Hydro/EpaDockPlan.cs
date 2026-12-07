namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1206 «도킹팝업창 비워두지말고 위에 버튼들을 관로애드인처럼 배치시켜 그스타일로 · 그외 EPANET과 캐드 연동사이에서 할수있는 기능들을 여기 도킹팝업창에 버튼으로»]
/// EPANET 도킹 칸의 단추 목록 · 지금 쓸 수 있는가(못 쓰면 그 까닭) · 칸에 카드를 보일지(도킹이면 EPANET 이 칸을 덮는다).
/// 화면(WPF)은 화면 없는 시험에서 못 띄운다 → 규칙만 여기 떼어 두고 엔진 시험으로 잰다.
/// </summary>
public static class EpaDockPlan
{
    public const string CardLink = "연동 · 창", CardDemand = "수요 · 누수 · 패턴", CardResult = "해석 · 결과", CardEdit = "캐드에서 관망 고치기", CardData = "자료 · 점검";

    /// <summary>
    /// 단추 하나 — Command 가 비어 있으면 칸에서 바로 하는 일(EPANET 창 다루기 · 연동 켜고 끄기). Args = 명령에 넘길 값(«키=값», 여럿이면 «;»).
    /// Quick = 도킹으로 EPANET 이 칸을 덮을 때도 위 띠에 남는 단추.
    /// </summary>
    public sealed record Item(string Key, string Card, string Text, string Command, string Icon, string Tip, string Args = "", bool Quick = false, bool Primary = false);

    public static readonly Item[] Items =
    {
        new("link", CardLink, "EPANET 연동하기", "", "epanet", "켜면 모형 탭에서 관로를 그리거나 · 고치거나 · 지울 때마다 EPANET 에 골격만 바로 보냄(해석은 [해석 돌리기]) · 끄면 [다시 보내기] 때만 — 끌 때 도면의 관망해석 객체(결과 색 · 글 · 범례 · 펌프 · 밸브 기호)를 걷음(관 · 넣은 값은 그대로)", Quick: true, Primary: true),
        new("send", CardLink, "다시 보내기", "DHEPADOCK", "refresh", "도면의 지금 관망으로 INP 를 다시 만들어 EPANET 으로 엶 — EPANET 이 다른 도면과 이어져 있었으면 이 도면으로 옮김", Quick: true),
        new("front", CardLink, "EPANET 앞으로", "", "toplan", "따로 떠 있는 EPANET 을 앞으로(최소화돼 있으면 되살려서 · 화면 밖이면 끌어와서)"),
        new("dock", CardLink, "창 분리", "", "panel", "창 분리 = EPANET 을 캐드와 따로인 보통 창으로(옮기기 · 크기 · 다른 모니터 자유) · 여기에 붙이기 = 이 칸에 겹쳐 따라감 · 연동은 어느 쪽이든 그대로"),
        new("close", CardLink, "EPANET 닫기", "", "off", "EPANET 을 닫음(저장 물음은 EPANET 이 물음 · 닫는 중에 한 번 더 누르면 강제로) · 명령 줄에서는 DHEPADOCKOFF"),

        // ★[0.72 · JACK 1206 «INP 작성기 자체를 없애고 도킹 팝업창에서 … 수요량 배분 · 누수량 검토 · 패턴 만들기»] 수요 · 누수 · 패턴 카드 — 창에서 값을 정하고 [넣기]
        new("prep", CardDemand, "수요 넣기(계량기 · 수요점)", "DHEPADOCKPREP", "station", "관망해석 작성기의 «사용량 설정»(수요점 · 계량기)을 엶 — 닫으면 연동 중일 때 바로 다시 보냄"),
        new("demand", CardDemand, "수요 배분", "DHEPADOCKDEMAND", "station", "총 수요를 접합점에 나눠 넣음 — 관 길이 비례(총 수요 L/s) · 계획 급수량 × 비율(일최대급수량 ㎥/일 × 몫 × 시간계수) · 관경 범위로 받을 관을 고름 · 바꾸기 / 더하기 · 창에서 [넣기] — U 한 번에 되돌아감"),
        new("leak", CardDemand, "누수 배분", "DHEPADOCKLEAK", "crit", "누수량을 절점 emitter 로 넣음(사용량 패턴과 따로 수압에 따라 움직임) — 일괄(총누수 ㎥/일 ÷ 접합점 수) · 배경누수(BABE: 관 길이 · 급수전 · 옥내관 × ICF) · 지수 N1 · 기준 수압 = 받은 해석 결과(없으면 평균 수압) · 다시 넣으면 앞 누수를 갈음 — U 한 번에 되돌아감"),
        new("pattern", CardDemand, "패턴 만들기", "DHEPADOCKPATTERN", "info", "유량계 기록(CSV: 시각, 유량)으로 공급 · 사용 · 누수 패턴(24시간 곱수)을 만들어 이 도면의 패턴에 더함 — 야간최소유량(MNF) − 야간사용량 = 야간누수 · 평일 / 주말 · EPANET 의 Patterns 에서 고름"),

        new("run", CardResult, "해석 돌리기", "DHEPADOCKRUN", "check", "캐드에서 EPANET 해석(Run)을 돌려 결과를 받아 도면에 색 · 글 — EPANET 이 꺼져 있으면 열어서 · EPANET 이 없으면 같은 엔진(EPANET 2.2 툴킷)으로 바로", Quick: true, Primary: true),
        new("draw", CardResult, "결과 색 그리기", "DHEPADOCKDRAW", "info", "받은 결과를 도면에 다시 그림 — 고른 보기 항목(절점 · 관)의 값으로 다섯 색(EPANET 지도처럼 · 글 없음) · 시간을 고르면 그 시각으로"),
        new("clear", CardResult, "결과 지우기", "DHEPADOCKCLEAR", "del", "도면에 그린 수리검토 결과(색 · 글 · 범례)를 지움"),
        new("legend", CardResult, "범례 넣기", "DHEPADOCKLEGEND", "info", "판정 색 · 기준 · 시각 · 단위를 적은 범례를 도면에(자리 찍기) · 있으면 뺌"),
        new("view", CardResult, "보기 항목(절점 · 관)", "DHEPADOCKVIEW", "info", "EPANET Browser 의 Map 쪽처럼 절점(Nodes) · 관(Links)의 보기 항목을 고르면 도면의 결과가 그 값으로 다섯 색(파랑 → 빨강 · 범례 구간) — EPANET 에서 같은 항목을 고르면 같은 그림"),
        new("time", CardResult, "시간 고르기", "DHEPADOCKDRAW", "info", "연장 시간 해석(보고 시각 여럿)에서 그릴 시각 — «가장 나쁜 값» = 시각마다 가장 나쁜 압력 · 유속으로 판정"),
        new("crit", CardResult, "기준 적용 · 넘는 곳 목록", "DHEPADOCKCRIT", "crit", "위 기준값(압력 · 유속)을 이 도면에 저장하고 결과를 다시 판정 — 압력 부족 · 유속 초과인 곳 목록(누르면 도면 확대 + EPANET 에서 고름)"),
        new("xlsx", CardResult, "수리계산서 엑셀", "DHEPADOCKXLSX", "xlsx", "받은 결과로 수리계산서 엑셀(.xlsx) — 요약 · 절점 · 관 · 펌프 · 밸브 시트(지금 그린 시각)"),

        new("join", CardEdit, "자동 분할", "DHEPADOCKJOIN", "branch", "켬: 선 끝을 기존 관 위에 놓으면 그 자리에서 관이 나뉘고 절점이 생김(분기) · 끔: 캐드처럼 자유롭게(정확히 겹친 끝점만 하나로) · 도면마다 저장"),
        new("junc", CardEdit, "관 위에 절점 넣기", "DHEPADOCKPUT", "pick", "도면에서 관 위를 찍으면 그 자리에서 관을 나눠 절점을 넣음(설계 평면선도 그 자리에서 자름) — EPANET 에서 넣는 것(ADDON)과 같은 길 · 여러 번 찍기(Enter = 끝) — 한 번 누른 넣기는 U 한 번에 함께 되돌아감", "kind=JUNC"),
        new("pump", CardEdit, "관 위에 펌프 넣기", "DHEPADOCKPUT", "pick", "도면에서 관 위를 찍으면 관을 나눠 펌프(절점 둘 사이)를 넣음 — 끊어진 관 길이는 자리 비율로 · EPANET 의 ADDON 과 같은 길 · 여러 번 찍기(Enter = 끝) — 한 번 누른 넣기는 U 한 번에 함께 되돌아감", "kind=PUMP"),
        new("valve", CardEdit, "관 위에 밸브 넣기", "DHEPADOCKPUT", "valve", "도면에서 관 위를 찍으면 관을 나눠 밸브(절점 둘 사이 · 처음 값 PRV)를 넣음 — EPANET 의 ADDON 과 같은 길 · 여러 번 찍기(Enter = 끝) — 한 번 누른 넣기는 U 한 번에 함께 되돌아감", "kind=VALVE"),
        new("res", CardEdit, "절점에 배수지 놓기", "DHEPADOCKPUT", "pick", "도면에서 절점을 찍으면 그 절점을 배수지(Reservoir)로 — 수두는 EPANET 속성 창에서 · 여러 번 찍기(Enter = 끝) — 한 번 누른 넣기는 U 한 번에 함께 되돌아감", "kind=RES"),
        new("tank", CardEdit, "절점에 탱크 놓기", "DHEPADOCKPUT", "pick", "도면에서 절점을 찍으면 그 절점을 탱크(Tank)로 — 바닥 표고 = 그 절점 표고 · 여러 번 찍기(Enter = 끝) — 한 번 누른 넣기는 U 한 번에 함께 되돌아감", "kind=TANK"),
        // ★[JACK 1206 «관위에 절점넣기가있으면 절점지우기(지워지면 앞뒤관이 연결되어야됨), 밸브, 펌프 지우기도 있어야해»]
        new("dropj", CardEdit, "관 위 절점 지우기", "DHEPADOCKDROP", "del", "도면에서 두 관 사이의 절점을 찍으면 절점을 지우고 앞뒤 관을 하나로(그 자리 = 꺾인 점 · 수리 길이 = 합 · 설계 평면선도 하나로) — 끝 · 분기 · 배수지 · 탱크 · 펌프 · 밸브가 붙은 절점은 안 지움 · 수요가 있으면 물어봄 · 여러 번 찍기(Enter = 끝) — 한 번 누른 지우기는 U 한 번에 함께 되돌아감", "kind=JUNC"),
        new("drops", CardEdit, "펌프 · 밸브 지우기", "DHEPADOCKDROP", "del", "도면에서 펌프 · 밸브(기호)를 찍으면 지우고 앞뒤 관을 하나로(두 절점 자리 = 꺾인 점 · 수리 길이 = 합 · 설계 평면선도 하나로) — 끝이 분기 · 배수지 · 탱크면 펌프 · 밸브만 뺌 · 기호 블록을 캐드에서 지워도 같음 · 여러 번 찍기(Enter = 끝) — 한 번 누른 지우기는 U 한 번에 함께 되돌아감", "kind=SPECIAL"),
        new("reverse", CardEdit, "방향 뒤집기(관 · 펌프 · 밸브)", "DHEPADOCKREVERSE", "ipmove", "도면에서 관(설계 평면선) · 펌프 · 밸브 기호를 고르면 시점 · 종점을 바꿈(캐드 선 · 기호의 방향도) — 유량 부호 · 꺾인 점 차례 · 펌프가 미는 쪽이 바뀜 · EPANET 에서 뒤집은 펌프 · 밸브도 캐드에 그대로 옴"),
        new("find", CardEdit, "이름으로 찾기", "DHEPADOCKFIND", "coord", "EPANET 의 이름(ID)으로 도면을 그 자리로 확대하고 EPANET 에서도 고름"),

        new("gl", CardData, "절점 표고 다시 읽기", "DHEPADOCKGL", "ground", "절점 표고를 지표면(원지반 · 없으면 서버 등고선)에서 다시 읽어 보냄 — EPANET 에서 넣은 표고는 버림"),
        new("check", CardData, "관망 점검", "DHEPADOCKCHECK", "check", "안 이어진 곳(독립 관로 · 안 닿은 끝 · 공급 점과 안 이어진 관) · 아주 짧은 관 · 겹친 관을 찾아 목록(누르면 그 자리로)"),
        new("sat", CardData, "위성지도 켜기 · 끄기", "DHEPADOCKBACK", "sat", "관망 범위에 위성지도를 깖(부지정지의 위성지도 추가) · 깔려 있으면 지움"),
        new("inp", CardData, "INP 저장", "DHEPADOCKSAVE", "inp", "도면의 지금 관망을 EPANET 입력 파일(.inp)로 저장 — 보낸 연동은 그대로(EPANET 에 안 보냄)"),
        // ★[JACK 1206 «도킹팝업에 inp파일부르기기능넣어줘 inp부르면 관망도로 들어오게» · 관망이 있으면 «더하기»]
        new("load", CardData, "INP 불러오기", "DHEPADOCKLOAD", "inp", "EPANET 파일(.inp · .net)을 골라 이 도면의 관망에 더함(지금 관망은 그대로) — 관 = 파일 이름 레이어의 폴리선 · 펌프 · 밸브 = 기호 블록 · 빈 관망이면 파일의 옵션 · 이름이 겹치면 새 이름 · 같은 자리 절점은 이음 · 연동 중이면 곧바로 EPANET 에 · 아니면 보내고 EPANET 을 엶 — U 한 번에 함께 되돌아감"),
    };

    /// <summary>★[JACK 1207] 보기 항목 — EPANET Browser 의 Map 쪽 Nodes · Links 와 같은 이름(우리 자료에 값이 있는 것만).</summary>
    public static readonly string[] NodeViews = { "No View", "Elevation", "Base Demand", "Demand", "Head", "Pressure", "Quality" };
    public static readonly string[] LinkViews = { "No View", "Length", "Diameter", "Roughness", "Flow", "Velocity", "Unit Headloss", "Friction Factor", "Reaction Rate", "Quality" };

    public static Item Get(string key) => Items.First(i => i.Key == key);

    /// <summary>단추에 띄우는 도움말 — 관로 칸처럼 끝에 명령 이름(칸에서 바로 하는 일은 그렇게 적음).</summary>
    public static string Tip(Item i) => i.Tip + (i.Command.Length > 0 ? $" ({i.Command})" : " (칸에서 바로)");

    /// <summary>
    /// 지금 상태(칸이 1초마다 읽음).
    /// Connected = 이 도면을 보냈고 EPANET 연동 대상이 이 도면 · Other = 연동 대상이 다른 도면(이름 OtherName) ·
    /// Alive = EPANET 창이 떠 있음 · Running = EPANET 프로그램이 돌고 있음(켜는 중 포함) · HasResult = 이 도면에 지금 관망의 결과 · Stale = 결과는 있는데 그 뒤 다시 보냄 ·
    /// Periods = 결과의 보고 시각 수 · Legend = 범례가 그려져 있음 · Join = 자동 분할 켬.
    /// </summary>
    public sealed record State(bool HasDoc, bool EpaMode, bool Linked, bool Connected, bool Other, string OtherName, bool Alive, bool Running, bool Free,
        bool HasResult, bool Stale, int Periods, bool Legend, bool Join);

    /// <summary>EPANET 창 일이라 도면 · EPANET 모드와 상관없이 쓰는 단추.</summary>
    private static bool Window(string key) => key is "front" or "dock" or "close";

    /// <summary>지금 못 쓰면 그 까닭(단추를 흐리게 하고 도움말에 «지금 못 씀 — 까닭») · 쓸 수 있으면 null.</summary>
    public static string? Why(string key, State s)
    {
        if (!Window(key))
        {
            if (!s.HasDoc) return "열린 도면 없음";
            if (s.EpaMode) return "이 도면은 EPANET 모드가 켜져 있음 → 모드를 끄고 다시(모드에는 리본의 단추)";
        }
        string other = $"EPANET 은 «{s.OtherName}» 과 연동 중 — 그 도면에서(또는 [다시 보내기]로 이 도면을 보냄)";
        string? Result() => s.Other ? other : s.HasResult ? null : s.Stale ? "결과가 지난 것(그 뒤 관망을 다시 보냄) → [해석 돌리기]" : "결과 없음 → [해석 돌리기]";
        string? Shape() => s.Other ? other : !s.Linked ? "[EPANET 연동하기]를 켠 뒤에 — EPANET 에서 넣는 것(ADDON)과 같은 길이라 연동 중에만" : !s.Connected ? "보낸 관망 없음 → [다시 보내기]부터" : null;
        return key switch
        {
            "link" => s.Other ? $"EPANET 은 «{s.OtherName}» 과 연동 중 — 그 도면에서 켜고 끔" : null,
            "front" => !s.Alive ? "EPANET 이 꺼져 있음 → [다시 보내기]로 열기" : !s.Free ? "도킹 중 — EPANET 은 이 칸에 붙어 있음" : null,
            "close" => !s.Running ? "EPANET 이 꺼져 있음" : null,
            "draw" or "xlsx" => Result(),
            "view" => s.Other ? other : null,
            "legend" => s.Legend ? null : Result(),
            "time" => Result() ?? (s.Periods <= 1 ? "고를 시각 없음(보고 시각 1개 — 정상 상태 · 시간 통계)" : null),
            "junc" or "pump" or "valve" or "res" or "tank" => Shape(),
            "dropj" or "drops" => s.Other ? other : !s.Linked ? "[EPANET 연동하기]를 켠 뒤에 — 지우면 곧바로 EPANET 에 보냄(연동 중에만)" : !s.Connected ? "보낸 관망 없음 → [다시 보내기]부터" : null,
            "find" => s.Other ? other : !s.Connected ? "보낸 관망 없음 → [다시 보내기]부터" : null,
            _ => null,
        };
    }

    /// <summary>상태에 따라 바뀌는 단추 글.</summary>
    public static string Text(string key, State s) => key switch
    {
        "link" => s.Linked ? "● 연동 중 — 끊기" : "EPANET 연동하기",
        "dock" => s.Free ? "여기에 붙이기(도킹)" : "창 분리",
        "legend" => s.Legend ? "범례 빼기" : "범례 넣기",
        "join" => s.Join ? "자동 분할 켬" : "자동 분할 끔",
        _ => Get(key).Text,
    };

    /// <summary>
    /// 칸에 카드를 보일까 — 창 분리 · EPANET 이 아직 안 떴거나 꺼짐 · 다른 도면(도킹 EPANET 은 숨김)이면 카드.
    /// 도킹으로 이 도면의 EPANET 이 칸에 겹쳐 있으면 카드를 비운다(그때는 위 띠의 빠른 단추 · «☰ 모든 기능» 메뉴로 다 씀).
    /// </summary>
    public static bool Cards(bool free, bool shown, bool away) => free || !shown || away;

    /// <summary>위 띠에 남는 빠른 단추(나머지는 «☰ 모든 기능» 메뉴 · 카드).</summary>
    public static IEnumerable<Item> Quick => Items.Where(i => i.Quick);

    /// <summary>«키=값;키=값» → 사전(명령에 넘길 값).</summary>
    public static Dictionary<string, string> ArgsOf(string args)
    {
        var d = new Dictionary<string, string>();
        foreach (string kv in args.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = kv.IndexOf('=');
            if (eq > 0) d[kv[..eq].Trim()] = kv[(eq + 1)..].Trim();
        }
        return d;
    }

    /// <summary>보고 시각(초) → «h:mm».</summary>
    public static string Clock(int seconds) => $"{seconds / 3600}:{seconds % 3600 / 60:00}";
}
