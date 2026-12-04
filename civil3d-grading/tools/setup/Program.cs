using System.IO.Compression;
using System.Reflection;

// DH.Grading 단일 exe 설치 프로그램(JACK 0728) — 설치.ps1과 동일한 일을 한다:
//   ① 내장 번들 zip → %APPDATA%\Autodesk\ApplicationPlugins\DH.Grading.bundle 압축 해제(덮어씀)
//   ② 한국 좌표계 9종: 사용자 사전 없으면 신규 설치 / 있으면 포함 검사 / 남의 사전이면 안 덮고 안내
// 숨김 테스트 인자: --target <번들대상폴더> --usercs <좌표계폴더> --scan <옛 판을 찾을 폴더;폴더> (자동 검증용 — 사용자 안내에는 없음)
// ★[JACK 1201 «설치를 해도 예전 애드인이 뜬다 → 설치 파일이 옛 판을 정리 · 진행 표시 · 제거»]
//   · 다른 자리(ProgramData · Program Files · 같은 폴더의 사본)의 옛 판을 찾아 지운다(권한이 없으면 알리기만)
//   · ① 은 «풀기 n/N · 옮기기 n/N» 진행을 찍는다(290 MB 라 백신 검사 중에는 몇 분 — 멈춘 줄 알고 닫던 것)
//   · 새 판에 없는 옛 프로그램 파일은 지운다 · 애드인 본체를 먼저 옮기고 큰 튜토리얼 도면은 뒤에
//   · --remove = 제거(애드인 폴더만 지움 · 좌표계 · 도면은 그대로)

Console.OutputEncoding = System.Text.Encoding.UTF8;
string? argTarget = null, argUserCs = null, argScan = null;
bool removeMode = args.Contains("--remove");
for (int i = 0; i + 1 < args.Length; i++)
{
    if (args[i] == "--target") argTarget = args[i + 1];
    if (args[i] == "--usercs") argUserCs = args[i + 1];
    if (args[i] == "--scan") argScan = args[i + 1];
}
bool testMode = argTarget != null || argUserCs != null;

// ★[JACK 1204] 묶음 = DH 설계 한 묶음(정지 + 관로 + 커스텀 EPANET) — 따로 깔린 옛 관로 묶음(DH.Pipe*)도 옛 판으로 보고 지운다(남으면 관로가 두 번 올라온다)
Console.WriteLine(removeMode ? "==== DH 설계(정지 · 관로) 플러그인 제거 ====" : "==== DH 설계(정지 · 관로) 플러그인 설치 ====");
Console.WriteLine();
try
{
    // ── 제거(--remove): 애드인 폴더만 지운다. Civil 이 켜져 있으면 아무것도 안 한다.
    if (removeMode)
    {
        if (!testMode && System.Diagnostics.Process.GetProcessesByName("acad").Length > 0)
        {
            Pause("! Civil3D(acad.exe)가 실행 중입니다. 완전히 닫은 뒤 다시 실행하세요.(아무것도 변경하지 않았습니다)");
            return;
        }
        string own = argTarget ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins", "DH.Grading.bundle");
        var all = new List<string>();
        if (Directory.Exists(own)) all.Add(own);
        all.AddRange(OtherBundles(ScanRoots(argScan, testMode), own));
        if (all.Count == 0) Console.WriteLine("   지울 것이 없습니다.");
        foreach (string d in all)
        {
            string why = RemoveDir(d);
            Console.WriteLine(why.Length == 0 ? "   지움: " + d : $"   ! 못 지움({why}): {d}\n     → 이 폴더를 직접 지워 주세요.");
        }
        Console.WriteLine();
        Pause("==== 제거 끝 ==== 좌표계 정의와 도면은 그대로 둡니다.");
        return;
    }

    // Civil3D 실행 중이면 DLL이 잠겨 복사 실패 → 안내.
    if (!testMode && System.Diagnostics.Process.GetProcessesByName("acad").Length > 0)
    {
        Console.WriteLine("! Civil3D(acad.exe)가 실행 중입니다. 완전히 닫은 뒤 다시 실행하세요.");
        Console.Write("  그래도 계속하려면 Y, 중단하려면 다른 키: ");
        ConsoleKey key;
        try { key = Console.ReadKey().Key; Console.WriteLine(); }
        catch { key = ConsoleKey.Escape; }   // 입력 불가 환경(리다이렉트)이면 안전하게 중단
        if (key != ConsoleKey.Y) { Pause("중단했습니다. Civil3D를 닫고 다시 실행해 주세요."); return; }
    }

    // ── ⓪ [JACK 1125 «설치할 때 업데이트 후 설치되게»] Civil 3D 2026은 2026.1 업데이트 이상이어야 한다.
    //    애드인은 2026.1(AeccDbMgd 13.8.946)로 빌드 — Civil DLL의 어셈블리 판에 업데이트 번호까지 들어 있어
    //    업데이트 안 한 2026(첫 판)에서는 .NET이 낮은 판을 거부해 애드인이 안 열릴 수 있다 → 깔기 전에 막고 안내(아무것도 안 바꿈).
    //    2026이 아예 없으면 예전처럼 설치 뒤 ③에서 알림만. 시험 인자(--target)일 때는 건너뜀.
    //    ★[1125 · Civil 3D 2027] 이 검사는 2026에만 — 2027(R26.0)도 있으면 막지 않고 깐다(2027은 바로 됨 · 2026은 업데이트 뒤 뜬다고 알림).
    bool old2026 = false;
    if (!testMode && OperatingSystem.IsWindows())
    {
        var cv = FindCivilVersions();
        var c26 = cv.Where(c => c.Series == "R25.1").ToList();
        old2026 = c26.Count > 0 && c26.All(c => c.Aecc < MinAecc2026());
        if (old2026 && !cv.Exists(c => c.Series == "R26.0"))
        {
            Console.WriteLine("! Civil 3D 2026 업데이트가 필요합니다.");
            foreach (var c in c26) Console.WriteLine($"   이 PC: {c.Name} · Civil 판 {c.Aecc}");
            Console.WriteLine($"   필요: Civil 3D 2026.1 업데이트 이상(Civil 판 {MinAecc2026()} 이상)");
            Console.WriteLine();
            Console.WriteLine("   1) Civil 3D를 닫습니다.");
            Console.WriteLine("   2) Autodesk Access(작업 표시줄 오른쪽 Autodesk 아이콘) → 업데이트에서");
            Console.WriteLine("      «Civil 3D 2026.1 Update»(또는 그 뒤 업데이트)를 설치합니다.");
            Console.WriteLine("   3) 이 설치 파일을 다시 실행합니다.");
            Pause("설치 중단(아무것도 변경하지 않았습니다).");
            return;
        }
    }

    // ── ① 번들 설치 — 부분 설치 방지: 임시폴더 전량 추출 → 잠김 사전검사 → 일괄 반영 ──
    //    (잠긴 파일이 하나라도 있으면 아무것도 바꾸지 않고 중단 — 구DLL+신메타 혼재 방지, 리뷰 0728)
    string pluginDir = argTarget ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Autodesk", "ApplicationPlugins", "DH.Grading.bundle");
    string pluginRoot = Path.GetFullPath(pluginDir) + Path.DirectorySeparatorChar;

    Console.WriteLine("① 애드인 설치 → " + pluginDir);
    Console.WriteLine("   (290 MB — 백신이 검사하는 동안 몇 분 걸릴 수 있습니다. 창을 닫지 마세요)");

    string staging = Path.Combine(Path.GetTempPath(), "DHGradingSetup_" + Guid.NewGuid().ToString("N"));
    try
    {
        // 1) 임시폴더로 전량 추출(대상은 아직 안 건드림).
        var files = new List<string>();   // pluginDir 기준 상대경로
        var asm = Assembly.GetExecutingAssembly();
        string res = asm.GetManifestResourceNames().First(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        using (var zs = asm.GetManifestResourceStream(res)!)
        using (var za = new ZipArchive(zs, ZipArchiveMode.Read))
        {
            int total = za.Entries.Count(x => !string.IsNullOrEmpty(x.Name)), done = 0;
            foreach (var e in za.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;   // 폴더 엔트리
                Progress("풀기", ++done, total);
                string rel = e.FullName.Replace('/', Path.DirectorySeparatorChar);
                string dst = Path.GetFullPath(Path.Combine(pluginDir, rel));
                if (!dst.StartsWith(pluginRoot, StringComparison.OrdinalIgnoreCase)) continue; // 경로 방어
                string tmp = Path.Combine(staging, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
                e.ExtractToFile(tmp, overwrite: true);
                files.Add(rel);
            }
        }

        Console.WriteLine();
        // 2) 잠김 사전검사 — 덮어쓸 기존 파일을 전부 열어본다. 하나라도 잠겨 있으면 변경 0으로 중단.
        var locked = new List<string>();
        foreach (var rel in files)
        {
            string dst = Path.Combine(pluginDir, rel);
            if (!File.Exists(dst)) continue;
            try { using var fs = new FileStream(dst, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch { locked.Add(rel); }
        }
        if (locked.Count > 0)
        {
            Pause("설치 중단(아무것도 변경하지 않았습니다) — 아래 파일이 사용 중입니다:\n   " +
                  string.Join("\n   ", locked) +
                  "\nCivil3D를 완전히 닫고 다시 실행해 주세요.");
            return;
        }

        // 3) 새 판에 없는 옛 프로그램 파일을 지운다(이름이 바뀌거나 없어진 DLL 이 남아 옛 코드가 도는 것을 막는다).
        //    프로그램 파일 종류만 — 사용자가 둔 파일일 수 있는 것은 건드리지 않는다.
        if (Directory.Exists(pluginDir))
        {
            var keep = new HashSet<string>(files.Select(r => Path.GetFullPath(Path.Combine(pluginDir, r))), StringComparer.OrdinalIgnoreCase);
            var progExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".dll", ".pdb", ".lsp", ".cuix", ".exe" };
            int stale = 0;
            foreach (string f in Directory.EnumerateFiles(pluginDir, "*", SearchOption.AllDirectories))
            {
                if (keep.Contains(Path.GetFullPath(f)) || !progExt.Contains(Path.GetExtension(f))) continue;
                try { File.Delete(f); stale++; } catch { }
            }
            if (stale > 0) Console.WriteLine($"   옛 프로그램 파일 {stale}개 지움");
        }

        // 4) 일괄 반영 — 애드인 본체 먼저 · 큰 튜토리얼 도면은 뒤에.
        var order = files.OrderBy(r => r.Contains("Tutorial", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            string rel = order[i];
            Progress("옮기기", i + 1, order.Count);
            string dst = Path.Combine(pluginDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(Path.Combine(staging, rel), dst, overwrite: true);
        }
        Console.WriteLine();
    }
    finally
    {
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
    }
    Console.WriteLine("   완료 — Civil3D 시작 시 자동 로드됩니다.");
    // ── 옛 판 정리 — 다른 자리에 남은 DH.Grading 묶음 · 따로 깐 옛 관로 묶음은 Civil 이 같이 읽어 «설치했는데 예전 것이 뜬다» · «관로가 두 번»의 원인이 된다.
    //    ★[1204 검토] 새 묶음을 다 옮긴 «뒤»에 지운다 — 예전엔 먼저 지워서, 잠김 · 풀기 실패로 멈추면 «아무것도 안 바꿨다»면서 옛 관로만 사라질 수 있었다.
    {
        var others = OtherBundles(ScanRoots(argScan, testMode), pluginDir);
        if (others.Count > 0)
        {
            Console.WriteLine("◎ 다른 자리의 옛 판 정리");
            foreach (string d in others)
            {
                string why = RemoveDir(d);
                Console.WriteLine(why.Length == 0 ? "   지움: " + d : $"   ! 못 지움({why}): {d}\n     → 이 폴더를 직접 지워 주세요(안 지우면 옛 판이 뜰 수 있습니다).");
            }
        }
    }
    // ★[JACK 0915 배포판] <b>무엇을 깔았는지 찍는다.</b> 버전을 안 찍으면
    //   "설치했는데 예전 것이 도는 것 같다"를 확인할 길이 사용자 쪽에 없다.
    //   매니페스트의 AppVersion과 DLL 지문을 같이 보여 준다(우리가 재는 값과 같은 것).
    try
    {
        string pcx = Path.Combine(pluginDir, "PackageContents.xml");
        string ver = "?";
        if (File.Exists(pcx))
        {
            string x = File.ReadAllText(pcx);
            int a = x.IndexOf("AppVersion=\"", StringComparison.Ordinal);
            if (a >= 0) { a += 12; int b = x.IndexOf('"', a); if (b > a) ver = x.Substring(a, b - a); }
        }
        static string Fp(string dll)
        {
            if (!File.Exists(dll)) return "?";
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(dll))).Substring(0, 12).ToLowerInvariant();
        }
        string fp = Fp(Path.Combine(pluginDir, "Contents", "DH.Grading.Civil.dll"));
        string dll27 = Path.Combine(pluginDir, "Contents", "2027", "DH.Grading.Civil.dll");
        Console.WriteLine($"   버전 {ver} · 지문 {fp}" + (File.Exists(dll27) ? $" · 2027 지문 {Fp(dll27)}" : ""));
        string pipe = Path.Combine(pluginDir, "Contents", "DH.Pipe.Civil.dll");
        if (File.Exists(pipe))
            Console.WriteLine($"   관로 지문 {Fp(pipe)}" +
                (File.Exists(Path.Combine(pluginDir, "Contents", "Epanet", "EPANET2.2", "Epanet2w_DH.exe")) ? " · EPANET 화면 들어감" : " · ! EPANET 화면 없음"));
    }
    catch { }
    Console.WriteLine();

    // ── ② 한국 좌표계 9종(KOREA_GRS80/BESSEL 125·127·129·131TM + UTM-K) ──
    Console.WriteLine("② 한국 좌표계 정의 확인");
    string coordSrc = Path.Combine(pluginDir, "Contents", "coordsys");
    string srcCoord = Path.Combine(coordSrc, "Coordsys.CSD");
    string srcCat = Path.Combine(coordSrc, "Category.CSD");
    string userCs = argUserCs ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Autodesk", "User Geospatial Coordinate Systems");
    string dstCoord = Path.Combine(userCs, "Coordsys.CSD");

    if (!File.Exists(srcCoord))
        Console.WriteLine("   좌표계 정의 파일이 번들에 없음 — 생략");
    else if (!File.Exists(dstCoord))
    {
        Directory.CreateDirectory(userCs);
        File.Copy(srcCoord, dstCoord, true);
        if (File.Exists(srcCat)) File.Copy(srcCat, Path.Combine(userCs, "Category.CSD"), true);
        Console.WriteLine("   신규 설치 완료: KOREA_GRS80/BESSEL 125·127·129·131TM + UTM-K (9종)");
    }
    else if (ContainsAscii(dstCoord, "KOREA_GRS80"))
        Console.WriteLine("   이미 설치됨 — 생략");
    else
    {
        File.Copy(dstCoord, dstCoord + ".dhbak", true);   // 남의 사용자 정의 보호 — 덮지 않음
        Console.WriteLine("   주의: 기존 사용자 좌표계 사전이 있어 자동 병합하지 않았습니다.");
        Console.WriteLine("   백업: " + dstCoord + ".dhbak");
        Console.WriteLine("   한국 좌표계가 필요하면 Civil3D에서 MAPCSLIBRARY 명령 → 가져오기로 아래 파일을 선택:");
        Console.WriteLine("   " + Path.Combine(coordSrc, "CSLibrary.xml"));
    }

    Console.WriteLine();

    // ── ③ [배포 점검 1123] Civil 3D 판 — 매니페스트는 R25.1(2026)만 받고 DLL은 2026.1 것으로 빌드한다(★1125 R25.0 뺌).
    //    다른 판만 있는 PC는 설치는 «완료»인데 리본이 안 뜬다 → 여기서 미리 알린다(설치는 그대로 · 알림만).
    //    ★[1125] 2027(R26.0)도 받는다 — 매니페스트 둘째 묶음 · Contents\2027\ DLL.
    Console.WriteLine("③ Civil 3D 판 확인");
    var civ = OperatingSystem.IsWindows() ? FindCivil() : new List<(string Series, string Name)>();
    bool has26 = civ.Exists(c => c.Series == "R25.1"), has27 = civ.Exists(c => c.Series == "R26.0");
    if (has26) Console.WriteLine("   Civil 3D 2026 있음" + (old2026 ? " — ! 2026.1 업데이트 뒤에 뜹니다(Autodesk Access → 업데이트)" : ""));
    if (has27) Console.WriteLine("   Civil 3D 2027 있음");
    if (!has26 && !has27)
    {
        Console.WriteLine("   ! Civil 3D 2026 · 2027을 못 찾았습니다 — 이 애드인은 Civil 3D 2026 · 2027용입니다.");
        foreach (var c in civ)
            Console.WriteLine("     이 PC: " + c.Name + " — 리본이 안 뜹니다");
    }
    Console.WriteLine();
    Pause("==== 설치 완료 ==== Civil3D를 실행하면 'DH 설계' 리본(홈 · 부지설계 · 관로설계)이 나타납니다.");
}
catch (Exception ex)
{
    Pause("설치 실패: " + ex.Message + Environment.NewLine +
          "(Civil3D가 켜져 있으면 완전히 닫고 다시 실행해 주세요.)");
}

// 진행 한 줄(같은 줄을 고쳐 쓴다 · 출력을 파일로 돌린 환경에서는 열 번에 한 번만 새 줄로)
static void Progress(string what, int done, int total)
{
    if (Console.IsOutputRedirected) { if (done == total || done % 10 == 0) Console.WriteLine($"   {what} {done}/{total}"); return; }
    Console.Write($"\r   {what} {done}/{total}      ");
}

// 옛 판을 찾을 자리 — Civil 이 애드인 묶음을 읽는 폴더들(시험 인자 --scan 이 있으면 그것만 · 시험 때 인자가 없으면 찾지 않음)
static List<string> ScanRoots(string? argScan, bool testMode)
{
    if (argScan != null) return argScan.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
    var roots = new List<string>();
    if (testMode) return roots;
    void Add(Environment.SpecialFolder f)
    {
        string b = Environment.GetFolderPath(f);
        if (b.Length > 0) roots.Add(Path.Combine(b, "Autodesk", "ApplicationPlugins"));
    }
    Add(Environment.SpecialFolder.ApplicationData);
    Add(Environment.SpecialFolder.CommonApplicationData);
    Add(Environment.SpecialFolder.ProgramFiles);
    Add(Environment.SpecialFolder.ProgramFilesX86);
    return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

// 그 자리들에서 «DH.Grading…» · «DH.Pipe…» 묶음 폴더(지금 설치할 자리는 뺀다).
// ★[JACK 1204] 관로는 이제 이 묶음 안에 있다 — 따로 깔린 옛 관로 묶음(DH.Pipe.bundle)이 남으면 관로가 두 번 올라오므로 옛 판으로 본다.
static List<string> OtherBundles(List<string> roots, string self)
{
    var found = new List<string>();
    string selfFull = Path.GetFullPath(self).TrimEnd(Path.DirectorySeparatorChar);
    foreach (string root in roots)
    {
        try
        {
            if (!Directory.Exists(root)) continue;
            foreach (string name in new[] { "DH.Grading", "DH.Pipe" })
                foreach (string d in Directory.GetDirectories(root, name + "*"))
                {
                    if (string.Equals(Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar), selfFull, StringComparison.OrdinalIgnoreCase)) continue;
                    // ★[1204 검토] 관로는 이름이 비슷한 남의 애드인일 수 있어 우리 DLL(DH.Pipe.Civil.dll)이 든 것만 — 정지는 예전 그대로
                    bool ours = name == "DH.Pipe"
                        ? Directory.EnumerateFiles(d, "DH.Pipe.Civil.dll", SearchOption.AllDirectories).Any()
                        : File.Exists(Path.Combine(d, "PackageContents.xml")) || Directory.EnumerateFiles(d, name + "*.dll", SearchOption.AllDirectories).Any();
                    if (ours) found.Add(d);
                }
        }
        catch { }
    }
    return found;
}

// 폴더를 통째로 지운다. 돌려주는 값 = 못 지운 까닭(지웠으면 빈 글). 잠긴 파일이 있으면 하나도 안 지운다.
static string RemoveDir(string dir)
{
    try
    {
        foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try { using var fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (UnauthorizedAccessException) { return "관리자 권한 필요"; }
            catch (IOException) { return "파일 사용 중"; }
        }
        Directory.Delete(dir, recursive: true);
        return Directory.Exists(dir) ? "남아 있음" : "";
    }
    catch (UnauthorizedAccessException) { return "관리자 권한 필요"; }
    catch (Exception ex) { return ex.Message; }
}

static void Pause(string msg)
{
    Console.WriteLine(msg);
    Console.Write("아무 키나 누르면 창이 닫힙니다...");
    try { Console.ReadKey(); } catch { }   // 리다이렉트/자동실행 환경 대비
    Console.WriteLine();
}

// 설치된 Civil 3D(HKLM\SOFTWARE\Autodesk\AutoCAD\R*\ACAD-*) — AcadLocation\C3D\AeccDbMgd.dll 이 있는 것만. 읽기만 한다.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static List<(string Series, string Name)> FindCivil()
{
    var list = new List<(string Series, string Name)>();
    try
    {
        using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD");
        if (root == null) return list;
        foreach (var series in root.GetSubKeyNames())
        {
            using var s = root.OpenSubKey(series);
            if (s == null) continue;
            foreach (var prod in s.GetSubKeyNames())
            {
                using var p = s.OpenSubKey(prod);
                string loc = p?.GetValue("AcadLocation") as string ?? "";
                if (loc.Length > 0 && File.Exists(Path.Combine(loc, "C3D", "AeccDbMgd.dll")))
                    list.Add((series, p?.GetValue("ProductName") as string ?? series));
            }
        }
    }
    catch { }
    return list;
}

// ★[JACK 1125] 애드인을 빌드한 Civil 3D 2026.1의 AeccDbMgd 파일 판 — 이보다 낮으면 설치를 막는다(⓪)
static Version MinAecc2026() => new Version(13, 8, 946, 0);

// 설치된 Civil 3D마다 AeccDbMgd.dll 파일 판(업데이트를 반영) — 읽기만 한다.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static List<(string Series, string Name, Version Aecc)> FindCivilVersions()
{
    var list = new List<(string Series, string Name, Version Aecc)>();
    try
    {
        using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD");
        if (root == null) return list;
        foreach (var series in root.GetSubKeyNames())
        {
            using var s = root.OpenSubKey(series);
            if (s == null) continue;
            foreach (var prod in s.GetSubKeyNames())
            {
                using var p = s.OpenSubKey(prod);
                string loc = p?.GetValue("AcadLocation") as string ?? "";
                string dll = loc.Length > 0 ? Path.Combine(loc, "C3D", "AeccDbMgd.dll") : "";
                if (dll.Length == 0 || !File.Exists(dll)) continue;
                var fv = System.Diagnostics.FileVersionInfo.GetVersionInfo(dll);
                var v = new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart, fv.FilePrivatePart);
                list.Add((series, p?.GetValue("ProductName") as string ?? series, v));
            }
        }
    }
    catch { }
    return list;
}

static bool ContainsAscii(string path, string needle)
{
    try
    {
        byte[] bytes = File.ReadAllBytes(path);
        byte[] pat = System.Text.Encoding.ASCII.GetBytes(needle);
        for (int i = 0; i + pat.Length <= bytes.Length; i++)
        {
            int j = 0;
            while (j < pat.Length && bytes[i + j] == pat[j]) j++;
            if (j == pat.Length) return true;
        }
        return false;
    }
    catch { return true; }   // 못 읽으면 '있음' 취급 — 괜히 덮지 않게 보수적으로
}
