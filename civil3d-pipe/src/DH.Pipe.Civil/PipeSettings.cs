using Microsoft.Win32;

namespace DH.Pipe.Civil;

/// <summary>애드인 판 · 사용자 기본값(레지스트리). 부지정지와 키를 따로 쓴다.</summary>
public static class PipeSettings
{
    /// <summary>판 — 도구가 이 줄을 읽는다(형식 유지).</summary>
    public const string Version = "v0.74.2 (2026-12-09)";

    public const string ProductName = "DH 관로";
    internal const string PrefsRegKey = @"Software\DHPipe";

    internal static int LoadInt(string name, int fallback)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(PrefsRegKey);
            return k?.GetValue(name) is int v ? v : fallback;
        }
        catch { return fallback; }
    }

    internal static void SaveInt(string name, int value)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(PrefsRegKey);
            k?.SetValue(name, value, RegistryValueKind.DWord);
        }
        catch (Exception ignored) { PipeLog.Swallow(ignored); }      // 설정 저장 실패 — 다음에 옛 값이 뜬다
    }

    internal static string LoadText(string name, string fallback)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(PrefsRegKey);
            return k?.GetValue(name) as string ?? fallback;
        }
        catch { return fallback; }
    }

    internal static void SaveText(string name, string value)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(PrefsRegKey);
            k?.SetValue(name, value, RegistryValueKind.String);
        }
        catch (Exception ignored) { PipeLog.Swallow(ignored); }      // 설정 저장 실패 — 다음에 옛 값이 뜬다
    }
}

/// <summary>진단 기록. 위치 = 환경변수 DH_PIPE_LOG_DIR(시험) 아니면 %LOCALAPPDATA%\DHPipe.</summary>
public static class PipeLog
{
    private static readonly object Gate = new();
    private static string? _path;

    public static bool Headless { get; } = DetectHeadless();

    private static bool DetectHeadless()
    {
        try { return System.Diagnostics.Process.GetCurrentProcess().ProcessName.Contains("accoreconsole", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static string FilePath
    {
        get
        {
            if (_path != null) return _path;
            string? dir = Environment.GetEnvironmentVariable("DH_PIPE_LOG_DIR");
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe");
            try { Directory.CreateDirectory(dir); } catch { }
            return _path = Path.Combine(dir, "DHPIPE_진단.log");
        }
    }

    public static void Append(string text)
    {
        try
        {
            lock (Gate)
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 5_000_000)
                {
                    string old = FilePath + ".old";
                    try { File.Delete(old); File.Move(FilePath, old); } catch { }
                }
                File.AppendAllText(FilePath, text.StartsWith('\n') ? text : "\n" + text);
            }
        }
        catch { }
    }

    public static void Line(string text) => Append($"\n[{DateTime.Now:MM-dd HH:mm:ss}] {text}");

    /// <summary>
    /// ★[중간 점검 1209 «두루뭉술하게 넘어간 부분»] 빈 catch 로 말없이 삼키던 오류를 기록에 남긴다 — 동작은 그대로(계속 넘어감)이되,
    /// 결과가 틀려도 흔적이 없던 것을 «[삼킨 오류] 파일:줄 함수 — 종류: 내용»으로 보이게. 자리마다 처음 3번만 적고 그 뒤는 세기만 한다(큰 관망의 되풀이에서 기록이 넘치지 않게).
    /// 이 함수는 절대 던지지 않는다(기록 실패도 삼킴 — 여기서 다시 Swallow 를 부르면 끝없이 돈다).
    /// </summary>
    public static void Swallow(Exception ex, [System.Runtime.CompilerServices.CallerFilePath] string file = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int line = 0, [System.Runtime.CompilerServices.CallerMemberName] string member = "")
    {
        try
        {
            int n = SwallowCount.AddOrUpdate((file, line), 1, (_, c) => c + 1);
            if (n > 3) return;
            Line($"[삼킨 오류] {Path.GetFileName(file)}:{line} {member} — {ex.GetType().Name}: {ex.Message}" + (n == 3 ? " (이 자리는 이후 기록 생략)" : ""));
        }
        catch { }
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, int Line), int> SwallowCount = new();

    /// <summary>이번 세션에 삼킨 오류(자리 · 횟수) — 많은 자리부터.</summary>
    public static IReadOnlyList<(string Where, int Count)> SwallowedSoFar()
        => SwallowCount.OrderByDescending(kv => kv.Value).Select(kv => (Path.GetFileName(kv.Key.File) + ":" + kv.Key.Line, kv.Value)).ToList();
}
