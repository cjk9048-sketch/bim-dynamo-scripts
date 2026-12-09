using Autodesk.AutoCAD.ApplicationServices;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «스샷(EPANET 의 Map Options › Background)처럼 원래 기능을 복원 — 디폴트도 스샷처럼 흰색»] EPANET 모드의 화면 바탕색.
/// EPANET 의 네 가지(흰색 · 옅은 노랑 · 옅은 회색 · 검정) 가운데 고른 것을 모형 화면의 바탕색으로 쓴다 — 모드 동안만. 모드를 끄면 사용자가 쓰던 색으로 돌아간다.
/// 캐드의 바탕색은 도면이 아니라 프로그램 설정이라, 쓰던 색을 파일에 적어 둔다.
/// ★[JACK 1204 «EPANET 모드에서 종료하면 배경 옵션이 바뀐 채로 종료가 돼»] 바탕색은 «지금 보는 도면»을 따른다:
///   · 캐드를 닫기 시작하면(BeginQuit) 쓰던 색으로 — 캐드가 설정을 적기 전에. 닫기를 그만두면(QuitAborted) 다시 그 도면에 맞춘다.
///   · 도면을 바꾸면(DocumentActivated) · 도면을 닫으면(DocumentDestroyed): EPANET 모드인 도면 = 그 도면의 Background · 아니면 쓰던 색.
///   · 지난번에 모드를 켠 채 캐드가 비정상으로 꺼졌으면(적어 둔 색이 남음) 애드인이 올라온 뒤 처음 한가할 때 쓰던 색으로(Leftover).
/// </summary>
internal static class EpaBackground
{
    /// <summary>EPANET 의 바탕색 넷(R, G, B) — 0 흰색(기본) · 1 옅은 노랑 · 2 옅은 회색 · 3 검정.</summary>
    internal static readonly (byte R, byte G, byte B)[] Colors = { (255, 255, 255), (255, 255, 225), (240, 240, 240), (0, 0, 0) };

    // ★[중간 점검 1209] 보관 파일을 모든 Civil(2026 · 2027 · 함께 띄운 둘)이 한 이름으로 같이 써서, 다른 Civil 이 올라오며 그 파일을 «남은 것»으로 읽고 지우면
    //   이 Civil 은 모드를 꺼도 되돌릴 색이 없어 흰 바탕이 그대로 남았다 → 파일 이름에 판(ACADVER) · 프로세스 번호를 붙인다.
    //   남은 파일(비정상 종료)은 같은 판이고 그 프로세스가 없을 때만 넘겨받는다(Adopt). 옛 이름(epa_background.txt)은 전처럼 남은 것으로 본다.
    private static string KeepDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe");
    private static string LegacyFile => System.IO.Path.Combine(KeepDir, "epa_background.txt");
    private static string? _ver;
    /// <summary>판 — 바탕색은 판마다 따로인 프로그램 설정이다(예: «25.1»).</summary>
    private static string Ver
    {
        get
        {
            if (_ver != null) return _ver;
            string v = "0";
            try { v = new string((Convert.ToString(AcadApp.GetSystemVariable("ACADVER")) ?? "").TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return _ver = v.Length > 0 ? v : "0";
        }
    }
    private static string KeepFile => System.IO.Path.Combine(KeepDir, $"epa_background_{Ver}_{Environment.ProcessId}.txt");

    /// <summary>
    /// 남은 파일(같은 판 · 그 프로세스가 없음 · 옛 이름)을 이 프로세스의 파일로 넘겨받는다 — 쓰던 색은 가장 먼저 남은 것 하나만(이 프로세스 파일이 이미 있으면 그대로) · 나머지는 지운다.
    /// 반환 = 이 프로세스의 파일이 있는가.
    /// </summary>
    private static bool Adopt()
    {
        try
        {
            if (!System.IO.Directory.Exists(KeepDir)) return System.IO.File.Exists(KeepFile);
            string me = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string myName;
            using (var cur = System.Diagnostics.Process.GetCurrentProcess()) myName = cur.ProcessName;
            var left = new List<string>();
            // ★[중간 점검 1209 독립 검토 L-11] 옛 이름(판 · 프로세스 번호 없음)은 주인을 몰라 늘 넘겨받아 지웠다 — 옛 애드인을 띄운 다른 Civil 이 모드 중이면 그 쓰던 색을 빼앗음
            //   → 같은 이름의 다른 프로그램(다른 Civil)이 떠 있지 않을 때(비정상 종료로 남은 것이 뻔함) · 떠 있으면 마지막 쓰기가 1시간 넘은 것만 넘겨받는다
            if (System.IO.File.Exists(LegacyFile))
            {
                bool others;
                try
                {
                    var same = System.Diagnostics.Process.GetProcessesByName(myName);
                    others = same.Any(q => q.Id != Environment.ProcessId);
                    foreach (var q in same) q.Dispose();
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); others = true; }      // 알 수 없으면 떠 있다고 봄(시각으로만 가림)
                if (!others || DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(LegacyFile) > TimeSpan.FromHours(1)) left.Add(LegacyFile);
            }
            foreach (string f in System.IO.Directory.GetFiles(KeepDir, $"epa_background_{Ver}_*.txt"))
            {
                string pid = System.IO.Path.GetFileNameWithoutExtension(f)[$"epa_background_{Ver}_".Length..];
                if (pid == me || !int.TryParse(pid, out int id)) continue;
                bool alive;
                try { using var p = System.Diagnostics.Process.GetProcessById(id); alive = p.ProcessName.Equals(myName, StringComparison.OrdinalIgnoreCase); }      // 번호가 다른 프로그램에 다시 쓰였으면 떠난 것
                catch (ArgumentException) { alive = false; }                 // 그 번호의 프로세스가 없음
                catch (InvalidOperationException) { alive = false; }         // 그새 끝남
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); alive = true; }      // 알 수 없으면 남의 것을 건드리지 않는다
                if (!alive) left.Add(f);
            }
            foreach (string f in left.OrderBy(System.IO.File.GetLastWriteTimeUtc))
            {
                if (!System.IO.File.Exists(KeepFile)) System.IO.File.Copy(f, KeepFile);
                System.IO.File.Delete(f);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 남은 바탕색 넘겨받기 — " + ex.Message); }
        return System.IO.File.Exists(KeepFile);
    }

    private static uint Get() { dynamic pref = AcadApp.Preferences; return Convert.ToUInt32(pref.Display.GraphicsWinModelBackgrndColor); }
    private static void Set(uint ole) { dynamic pref = AcadApp.Preferences; pref.Display.GraphicsWinModelBackgrndColor = ole; }

    private static bool _hooked, _quitting;

    /// <summary>모드의 바탕색을 건다(쓰던 색은 처음 한 번만 적어 둔다).</summary>
    internal static void Apply(int index)
    {
        if (PipeLog.Headless) return;
        Hook();
        if (_quitting) return;      // 닫는 중에는 다시 바꾸지 않는다
        try
        {
            var c = Colors[Math.Clamp(index, 0, Colors.Length - 1)];
            uint want = (uint)(c.R | (c.G << 8) | (c.B << 16));
            uint now = Get();
            // 지난번 비정상 종료로 남은 쓰던 색이 있으면 그것을 넘겨받는다(지금 색은 그때의 EPANET 바탕색일 수 있다) — ★[중간 점검 1209]
            if (!System.IO.File.Exists(KeepFile) && !Adopt())
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(KeepFile)!);
                System.IO.File.WriteAllText(KeepFile, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            if (now != want) Set(want);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 — " + ex.Message); }
    }

    /// <summary>사용자가 쓰던 바탕색으로 되돌린다(모드를 끌 때 · 캐드를 닫을 때 · 모드가 아닌 도면으로 갈 때).</summary>
    internal static void Restore()
    {
        if (PipeLog.Headless) return;
        try
        {
            if (!System.IO.File.Exists(KeepFile)) return;
            if (uint.TryParse(System.IO.File.ReadAllText(KeepFile).Trim(), out uint ole)) Set(ole);
            System.IO.File.Delete(KeepFile);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 되돌리기 — " + ex.Message); }
    }

    /// <summary>애드인이 올라올 때 한 번 — 지난번에 남은 바탕색(모드를 켠 채 비정상 종료)을 처음 한가할 때 되돌리고, 닫기 · 도면 바꾸기를 지켜본다.</summary>
    internal static void Leftover()
    {
        if (PipeLog.Headless) return;
        Hook();
        void Once(object? sender, EventArgs e)
        {
            AcadApp.Idle -= Once;
            try
            {
                // ★[중간 점검 1209] 남은 파일 = 같은 판이고 그 프로세스가 없는 것만(함께 띄운 다른 Civil 의 파일은 안 건드림) — 이 프로세스의 파일로 넘겨받는다
                if (!Adopt()) return;
                // 모드를 켠 채 저장한 도면을 열어 모드가 이미 다시 켜졌으면 그대로 둔다(그 도면의 바탕색 · 쓰던 색은 넘겨받아 모드를 끌 때 되돌림)
                foreach (Document d in AcadApp.DocumentManager) if (EpaMode.Of(d) != null) return;
                Restore();
                PipeLog.Line("[EPANET] 바탕색 — 지난번에 남은 EPANET 바탕색을 쓰던 색으로 되돌림");
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET] 남은 바탕색 — " + ex.Message); }
        }
        AcadApp.Idle += Once;
    }

    private static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        try
        {
            AcadApp.BeginQuit += (_, _) => { _quitting = true; Restore(); };
            AcadApp.QuitAborted += (_, _) => { _quitting = false; Follow(AcadApp.DocumentManager.MdiActiveDocument); };
            var dm = AcadApp.DocumentManager;
            dm.DocumentActivated += (_, e) => Follow(e.Document);
            // ★[JACK 1205 스샷 «닫으려고 하니 에러» — 윈도 기록: AccessViolation · EpaBackground.Set ← Follow ← DocumentDestroyed] 도면이 부서지는 도중에
            //   COM 설정(Preferences)을 바꾸면 캐드가 죽는다(.NET 에서 못 잡는 오류) → 그 뒤 처음 한가할 때 맞춘다(캐드가 꺼지는 중이면 한가할 때가 안 옴)
            dm.DocumentDestroyed += (_, _) => FollowLater();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 지켜보기 — " + ex.Message); }
    }

    private static bool _later;

    /// <summary>처음 한가할 때 지금 도면에 맞춘다(한 번).</summary>
    private static void FollowLater()
    {
        if (_later || _quitting) return;
        _later = true;
        void Once(object? sender, EventArgs e)
        {
            AcadApp.Idle -= Once;
            _later = false;
            if (_quitting) return;
            try { if (AcadApp.DocumentManager.Count > 0) Follow(AcadApp.DocumentManager.MdiActiveDocument); }
            catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 맞추기(나중) — " + ex.Message); }
        }
        AcadApp.Idle += Once;
    }

    /// <summary>바탕색을 그 도면에 맞춘다: EPANET 모드인 도면이면 그 도면의 Background · 아니면 쓰던 색.</summary>
    private static void Follow(Document? doc)
    {
        if (_quitting) { Restore(); return; }
        try
        {
            var s = doc == null ? null : EpaMode.Of(doc);
            if (s != null) Apply(s.P.Map.Background); else Restore();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 맞추기 — " + ex.Message); }
    }
}
