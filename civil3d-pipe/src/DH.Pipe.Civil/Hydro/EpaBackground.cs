using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «스샷(EPANET 의 Map Options › Background)처럼 원래 기능을 복원 — 디폴트도 스샷처럼 흰색»] EPANET 모드의 화면 바탕색.
/// EPANET 의 네 가지(흰색 · 옅은 노랑 · 옅은 회색 · 검정) 가운데 고른 것을 모형 화면의 바탕색으로 쓴다 — 모드 동안만. 모드를 끄면 사용자가 쓰던 색으로 돌아간다.
/// 캐드의 바탕색은 도면이 아니라 프로그램 설정이라, 쓰던 색을 파일에 적어 둔다(모드를 켠 채 캐드가 꺼져도 다음에 끌 때 되돌릴 수 있게).
/// </summary>
internal static class EpaBackground
{
    /// <summary>EPANET 의 바탕색 넷(R, G, B) — 0 흰색(기본) · 1 옅은 노랑 · 2 옅은 회색 · 3 검정.</summary>
    internal static readonly (byte R, byte G, byte B)[] Colors = { (255, 255, 255), (255, 255, 225), (240, 240, 240), (0, 0, 0) };

    private static string KeepFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "epa_background.txt");

    private static uint Get() { dynamic pref = AcadApp.Preferences; return Convert.ToUInt32(pref.Display.GraphicsWinModelBackgrndColor); }
    private static void Set(uint ole) { dynamic pref = AcadApp.Preferences; pref.Display.GraphicsWinModelBackgrndColor = ole; }

    /// <summary>모드의 바탕색을 건다(쓰던 색은 처음 한 번만 적어 둔다).</summary>
    internal static void Apply(int index)
    {
        if (PipeLog.Headless) return;
        try
        {
            var c = Colors[Math.Clamp(index, 0, Colors.Length - 1)];
            uint want = (uint)(c.R | (c.G << 8) | (c.B << 16));
            uint now = Get();
            if (!System.IO.File.Exists(KeepFile))
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(KeepFile)!);
                System.IO.File.WriteAllText(KeepFile, now.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            if (now != want) Set(want);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 바탕색 — " + ex.Message); }
    }

    /// <summary>사용자가 쓰던 바탕색으로 되돌린다(모드를 끌 때).</summary>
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
}
