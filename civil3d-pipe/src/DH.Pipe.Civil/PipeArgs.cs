namespace DH.Pipe.Civil;

/// <summary>
/// 도킹 창이 명령에 넘기는 값(JACK 1130 «마우스 선택창 말고 부지정지처럼 모든 기능이 도킹 창에»).
/// 창의 칸에서 고른 것(관종 · 관경 · 방식 · 치수 …)을 여기 두고 명령을 보내면, 명령은 명령줄에서 묻지 않고 이 값을 쓴다.
/// 도면에서 찍어야 하는 것(점 · 선 고르기)만 마우스로 남는다. 명령줄에 직접 친 명령은 예전처럼 묻는다.
/// </summary>
internal static class PipeArgs
{
    /// <summary>
    /// ★[검토 1206 칸 재검토] 값은 그 명령 이름에 붙인다(명령 이름 → 값 · 둔 때) — 전: 전역 한 몫이라 넣기 단추를 빠르게 두 번 누르면 둘째 명령이 값 없이 기본으로 돌고,
    /// 한가할 때 저절로 도는 명령(SYNC · PULL · ADDON)이 먼저 돌아 값을 가져갔다.
    /// ★[검토 1206 L2] 같은 명령을 빠르게 두 번 보내면 둘째 값이 첫째 값을 덮어 첫 명령이 둘째 값으로 · 둘째는 값 없이 돌았다 → 명령마다 줄(먼저 둔 것 먼저 · 3개까지).
    /// 줄인 이름(acad.pgp 별칭)은 따로 안 다룬다 — 창은 늘 온 명령 이름을 보내고, 명령줄에 직접 친 명령(별칭 포함)은 값 없이 묻는 것이 맞다.
    /// </summary>
    private static readonly Dictionary<string, Queue<(Dictionary<string, string> Args, DateTime At)>> _args = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>보낸 글에서 명령 이름만(앞의 Esc(^C) · «_» · «.» · 빈칸을 떼고 첫 낱말 · 대문자).</summary>
    private static string Key(string? cmd) => (cmd ?? "").Trim().TrimStart('\u0003', '_', '.', '\'', ' ').Split(' ', '\t')[0].ToUpperInvariant();

    /// <summary>
    /// 값을 둔다 — cmd = 바로 뒤에 보내는 명령(그 명령 한 번 몫). "" = 화면 없는 시험이 명령 함수를 곧바로 부를 때만(다음 명령 아무거나 — 실제 캐드에서는 안 가져감).
    /// </summary>
    public static void Set(string cmd, Dictionary<string, string> args)
    {
        lock (_args)
        {
            string k = Key(cmd);
            if (!_args.TryGetValue(k, out var q)) _args[k] = q = new();
            if (k.Length == 0) q.Clear();      // 화면 없는 시험이 곧바로 부를 때 — 늘 마지막 것 하나(전과 같음)
            q.Enqueue((args, DateTime.UtcNow));
            while (q.Count > 3) q.Dequeue();
        }
    }

    /// <summary>
    /// 그 명령의 값을 가져가며 비운다(cmd = 명령의 이름 · alt = 지금 도는 명령 이름 — 둘 중 맞는 것). 오래된 것(10초)은 버린다 — 명령이 안 돌고 남은 값이 다음에 섞이지 않게.
    /// </summary>
    public static Dictionary<string, string>? Take(string cmd, string alt = "")
    {
        lock (_args)
        {
            foreach (var q in _args.Values) while (q.Count > 0 && (DateTime.UtcNow - q.Peek().At).TotalSeconds >= 10) q.Dequeue();
            var keys = new List<string>();
            if (Key(cmd) is { Length: > 0 } a) keys.Add(a);
            if (Key(alt) is { Length: > 0 } b && b != Key(cmd)) keys.Add(b);
            if (PipeLog.Headless) keys.Add("");
            foreach (string k in keys)
                if (_args.TryGetValue(k, out var q) && q.Count > 0) return q.Dequeue().Args;
            return null;
        }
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
        "④ 수량 · 3D", "⑤ 도면화", "기준값", "현황 — 기존 시설물",
    };

    /// <summary>리본 · 창 머리에 적는 짧은 이름.</summary>
    internal static readonly string[] Short = { "원지반", "지장물", "평면도", "종평면도", "횡단면도", "④ 수량", "⑤ 도면화", "기준값", "현황" };

    /// <summary>따로 뜨는 창의 머리 아래 한 줄.</summary>
    internal static readonly string[] Hint =
    {
        "지표면 고르기 · 가져오기", "SHP · 그리기 · 고르기 → 지장물", "계획노선 · 측점 · 분기 · 밸브 · 포장",
        "종단 · 곡관 라벨 · 밸브 · 종평면도", "구간 공법 · 터파기 설정 · 단면 · 횡단면도", "토적표 · 3D", "배치탭 도면", "이 노선의 기준값",
        "포장 · 연석 · 측구 · 석축 · 옹벽 · 담장",
    };

    internal const int Obst = 1, Plan = 2;

    /// <summary>
    /// ★[JACK 1130 «차근차근 — 설치형 버전엔 원지반 · 평면도 관련 외엔 빌드하지 마»] 설치본에 보이는 단계.
    /// 종단 · 횡단 · 수량 · 도면화 · 기준값 · 지층은 코드에 그대로 있지만 리본 · 창에 안 보이고 명령도 막는다. 단계를 열 때 여기에 더한다.
    /// </summary>
    internal static readonly int[] Shown = { 0, 2, 3, 8, 4 };          // 1201: 현황(8) · 횡단면도(4)를 열었다
    internal const int Ground = 0, Prof = 3, Xsec = 4, Exist = 8;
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
        "DHPIPESTRATA", "DHPIPE3D",
        "DHPIPEBOREPICK", "DHPIPEBORE",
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
        try { Changed?.Invoke(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }
}
