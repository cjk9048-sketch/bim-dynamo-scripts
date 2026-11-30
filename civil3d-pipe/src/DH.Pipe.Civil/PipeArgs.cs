namespace DH.Pipe.Civil;

/// <summary>
/// 도킹 창이 명령에 넘기는 값(JACK 1130 «마우스 선택창 말고 부지정지처럼 모든 기능이 도킹 창에»).
/// 창의 칸에서 고른 것(관종 · 관경 · 방식 · 치수 …)을 여기 두고 명령을 보내면, 명령은 명령줄에서 묻지 않고 이 값을 쓴다.
/// 도면에서 찍어야 하는 것(점 · 선 고르기)만 마우스로 남는다. 명령줄에 직접 친 명령은 예전처럼 묻는다.
/// </summary>
internal static class PipeArgs
{
    private static Dictionary<string, string>? _args;
    private static DateTime _at;

    /// <summary>값을 둔다(바로 뒤에 보내는 명령 한 번 몫).</summary>
    public static void Set(Dictionary<string, string> args)
    {
        _args = args;
        _at = DateTime.UtcNow;
    }

    /// <summary>둔 값을 가져가며 비운다. 오래된 것(10초)은 버린다 — 명령이 안 돌고 남은 값이 다음 명령에 섞이지 않게.</summary>
    public static Dictionary<string, string>? Take()
    {
        var a = _args;
        _args = null;
        return a != null && (DateTime.UtcNow - _at).TotalSeconds < 10 ? a : null;
    }
}

/// <summary>
/// 설계 단계(JACK 1130 «맨 앞 큰 드롭박스로 단계를 고르면 뒤가 그 단계의 단추로») — 리본과 도킹 창이 같은 값을 본다.
/// 차례 = 설계 흐름: 준비(조사 자료) → 평면 → 종단 → 횡단 → 수량 → 도면화. 기준값은 맨 뒤.
/// </summary>
internal static class PipeStage
{
    internal static readonly string[] Names =
    {
        "준비 — 원지반 · 지층", "지장물 — SHP · 그리기 · 고르기", "① 평면 — 계획노선 · 곡관 · 분기 · 밸브", "② 종단 — 관저고 · 밸브 제안", "③ 횡단 — 구간 공법 · 단면",
        "④ 수량 · 3D", "⑤ 도면화", "기준값",
    };

    /// <summary>리본 · 창 머리에 적는 짧은 이름.</summary>
    internal static readonly string[] Short = { "준비", "지장물", "① 평면", "② 종단", "③ 횡단", "④ 수량", "⑤ 도면화", "기준값" };

    /// <summary>따로 뜨는 창의 머리 아래 한 줄.</summary>
    internal static readonly string[] Hint =
    {
        "원지반 · 지층", "SHP · 그리기 · 고르기 → 지장물", "계획노선 · 측점 · 곡관 · 분기 · 밸브",
        "관저고 종단 · 검사 · 밸브 자리 제안", "구간 공법 · 단면 · 횡단도", "토적표 · 3D", "배치탭 도면", "이 노선의 기준값",
    };

    internal const int Obst = 1, Plan = 2;

    /// <summary>
    /// ★[JACK 1130 «차근차근 — 설치형 버전엔 원지반 · 평면도 관련 외엔 빌드하지 마»] 설치본에 보이는 단계.
    /// 종단 · 횡단 · 수량 · 도면화 · 기준값 · 지층은 코드에 그대로 있지만 리본 · 창에 안 보이고 명령도 막는다. 단계를 열 때 여기에 더한다.
    /// </summary>
    internal static readonly int[] Shown = { 0, 1, 2 };
    internal const bool PlanOnly = true;

    /// <summary>
    /// ★[JACK 1130 «2D 처럼 노선은 자유롭게 잡고 종단에서 알맞은 곡관 수량 · 라벨만»] 평면에서 곡관을 판정할까 — 안 한다.
    /// 샘플 종평면도(계획선 꺾인 점의 85 % 가 규격 각이 아님 · 곡관 표기는 종단의 «수평곡관 · 수직곡관» 지시선)와 같은 길.
    /// 평면 = 굽은 점의 번호 · 측점 · 꺾인 각만. 곡관 고르기 · 라벨 · 수량은 종단 단계에서(판정 엔진 Fitting/ 은 그때 쓴다).
    /// 켜면 v0.7.0 의 평면 판정(⚠ · 옮기기 · 나누기 · 이음 형식)이 다시 나온다.
    /// </summary>
    internal static readonly bool BendInPlan = false;
    internal static bool IsShown(int stage) => Array.IndexOf(Shown, stage) >= 0;

    /// <summary>아직 안 여는 명령(화면에서 직접 쳐도 안 돈다 · 화면 없는 시험은 그대로 돈다).</summary>
    internal static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        "DHPIPEPROFILE", "DHPIPECHECK", "DHPIPEGUIDE", "DHPIPEPROFSHEET", "DHPIPEMETHOD", "DHPIPEMETHODDEL", "DHPIPESTRATA", "DHPIPEXSEC", "DHPIPEQTY", "DHPIPE3D",
        "DHPIPEGRADING", "DHPIPEBOREPICK", "DHPIPEBORE", "DHPIPESHEET", "DHPIPESHEETDEL", "DHPIPEFRAME",
    };

    /// <summary>도움말 애니메이션을 보일까(끄면 모든 관로 창에서 접힌다 · 이번 실행 동안).</summary>
    internal static bool HelpOn { get; set; } = true;

    private static int _current = 2;
    internal static int Current => _current;
    internal static event Action? Changed;

    internal static void Set(int stage)
    {
        stage = Math.Clamp(stage, 0, Names.Length - 1);
        if (!IsShown(stage)) return;
        if (stage == _current) return;
        _current = stage;
        try { Changed?.Invoke(); } catch { }
    }
}
