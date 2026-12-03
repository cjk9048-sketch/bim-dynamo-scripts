using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(DH.Grading.Civil.RibbonApp))]
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.CreateGradingCommand))]
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.GradingSettingsCommand))]
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.MiscSettingsCommand))]                     // DHMISCSET(옛 기타 설정 → v117.19 [공통설정] «기타» 칸을 엶)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SurfaceIntersectionCommand))] // DHXSEC(지표면 교선 TEST)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SlopeLineCommand))]           // DHSLOPELINE(노리선 수동, 레거시)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.NoriCommand))]                // DHNORI(노리선 버튼 — 번들 기반)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.WallPickCommand))]            // DHWALL(옹벽 변환 — 사면선/소단선 선택, §75)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.WallCompositeCommand))]       // DHWALLCOMP(옹벽 합성 — 합성지표면_DH = max(정지면, min(옹벽, 원지반)), §89)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SlopeReleaseCommand))]        // DHSLOPE(사면 변환 — 옹벽선 선택해 그 단부터 사면 복귀)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.InfraworksCommand))]          // DHINFRA(INFRAWORKS SHP 내보내기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.Web3DCommand))]               // DH3D(3D 보기 — Civil 안 3D 창 · v107)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ViewSurfaceCommand))]         // DHVIEW(지표면 보기 전환)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.GroundOffCommand))]          // ★[v117.18.5 · JACK 1116 «원지반 삭제 안 돼»] DHGROUNDOFF — v105.1.3부터 등록이 빠져 «알 수 없는 명령»이었음
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ExcavCommand))]              // DHEXCAV(터파기 지표면 — 지하구조물)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ResetCommand))]               // DHRESET(전체 초기화) · DHGRADERESET(계획지표면 초기화) · DHROADRESET(진입도로 초기화)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.BasemapCommand))]             // DHMAP/DHMAPOFF(위성 배경지도 켜기·끄기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SectionCommand))]             // DHSECTION(종단·횡단 생성)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ProfileCommand))]             // DHPROFILE(종단도 — 노선 직접 그리기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ImportGisCommand))]
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ParcelOffCommand))]        // DHPARCELOFF(지적도 삭제)           // DHCONTOUR/DHPARCEL(등고선·지적도 가져오기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.CoordSysProbeCommand))]       // DHCS(좌표계 API 진단 — 임시)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.BandInfoCommand))]            // DHBANDINFO(밴드 검토 — 읽기 전용 진단)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.StationCommand))]             // DHSTATION(측점 추가·삭제 — 밸브실 등)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SampleLineCommand))]          // DHSAMPLE(단면검토선 — 측점 목록대로 생성)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SheetCommand))]               // DHSHEET(도곽 — A1 배치·모형 도곽범위)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.XsecViewCommand))]            // DHXVIEW(횡단도 — 옹벽·가시설은 (전)(후) 두 장)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SheetSettingsCommand))]       // DHSHEETSET(도면 설정 — 횡단·원지반굴곡·표·배경지도)
[assembly: CommandClass(typeof(DH.Grading.Civil.StrataPalette))]                       // DHSTRATA(지층 구성 — 우측 도킹바)
[assembly: CommandClass(typeof(DH.Grading.Civil.StrataDraw))]                          // DHSTRATAPICK(평면에서 시추 위치 찍기)
[assembly: CommandClass(typeof(DH.Grading.Civil.PickCommands))]                       // DHPICKPLAN/GROUND/EXCAV/CLEAR/STATUS(도킹창이 부르는 찍기)
[assembly: CommandClass(typeof(DH.Grading.Civil.GradingPalette))]
[assembly: CommandClass(typeof(DH.Grading.Civil.ExcavPalette))]
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ExcavResetCommand))]            // DHEXCAVRESET(터파기 초기화)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ExcavWallCommand))]           // DHEXCAVWALL/SLOPE/WALLCLEAR(가시설 구간)                       // DHEXCAVPANEL(구조물 터파기 도킹창)                     // DHGRADEPANEL(계획부지 정지 도킹창)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.MapPickCommand))]            // DHMAPPICK(지도에서 범위 고르기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.MapPickArea))]               // ★[v117.44.5 · JACK 1203 «도면 노선 눌러도 고를 수 있게 되지가 않아»] DHCONTOURPICK — 이 줄이 빠져 «알 수 없는 명령»이었다
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.MapPalette))]                // DHCONTOURBOX(지도 도킹바가 넘긴 범위로 지표면 가져오기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.NgiiCommand))]               // DHNGII(수치지도 DXF → 원지반)
[assembly: CommandClass(typeof(DH.Grading.Civil.GroundPalette))]                       // ★[JACK 1121] DHGROUNDPANEL(원지반 가져오기 도킹창 — 리본 스플릿 대신)
[assembly: CommandClass(typeof(DH.Grading.Civil.StructPalette))]                       // ★[JACK 1123] DHSTRUCTPANEL(구조물 도킹창 — 리본 스플릿 대신)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.RevitAddinCommand))]          // ★[JACK 1123] DHREVITADDIN(구조물 창 [Revit 애드인 설치] — 번들 RevitAddin → Revit 2026 애드인 폴더)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SurveyFixCommand))]          // ★[JACK 1121] DHSURVEYFIX(측량도 보정 — 백판 위 측량 범위만 바꿔 원지반 새로)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.RoadSmoothCommand))]         // ★[JACK 1122] DHROADSMOOTH(원지반 도로 다듬기 — 수치지도 · 측량도 도로선으로 도로 울퉁불퉁 보정)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.GroundContourCommand))]      // ★[v113.0] DHGNDCONTOUR(도면의 등고선 → 원지반)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.CropGroundCommand))]         // DHCROP(원지형 자르기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SelfCheckCommand))]          // DHSELFCHECK(자가점검 — 읽기만 · v103.1.7)
[assembly: CommandClass(typeof(DH.Grading.Civil.AboutCommand))]                          // ★[v117.19 · 사내 배포] DHABOUT(정보 — 판 · 지문 · 바뀐 점 · 새 판 확인)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.RoadCommand))]               // ★[v110] DHROAD · DHROADWALL · DHROADREDRAFT · DHROADOFF(진입도로) · ★[v111.6] DHROADPANEL(진입도로 창)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.AltCommand))]                // ★[v112.1] DHALT(대안 — 도면 사본 저장 · 수량표 · 열기 · 지우기)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.SheetBookCommand))]          // ★[v112.0] DHSHEETBOOK(도킹창 «도면화») · DHSHEETMAKE([작성하기] — 배치탭 · 도곽 · 표제란)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.ProfileFlipCommand))]        // ★[v113.1] DHPROFILEREV · DHROADREV(종단 시점 ↔ 종점 바꾸기)
[assembly: CommandClass(typeof(DH.Grading.Civil.UndoGuard))]                          // ★[v114.2] DHUNDOCLR(명령 뒤 되돌리기 기록 비움 — Civil 결함 회피)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.StructBoxCommand))]          // ★[v117.19 · JACK 1121] DHSTRUCTBOX(팝업) · DHSTRUCTBOXADD · DHSTRUCTBOXEDIT(명령줄) — 박스 구조물
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.StructCommand))]           // ★[v115 · JACK 1105] DHSTRUCT · DHSTRUCTPTS(v116.9 좌표계 내보내기) · DHSTRUCTOFF(Revit 구조물)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.RoadviewCommand))]         // ★[v117.44 · JACK 1126] DHROADVIEW(찍은 자리 위 작은 창에 카카오 로드뷰)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.UDitchCommand))]             // ★[배수지 U형 측구 1단계] DHUDITCH(창) · -DHUDITCH(명령줄)
[assembly: CommandClass(typeof(DH.Grading.Civil.WallSetCommand))]                         // ★[JACK 1124] DHWALLSET · DHWALLSETROAD(옹벽 설정 팝업) · DHWALLSETAPPLY([적용] — 명령 밖 창이 넘긴 값)
[assembly: CommandClass(typeof(DH.Grading.Civil.SectionPalette))]                         // ★[JACK 1112] DHSECPANEL · DHROADSECPANEL(종횡단도 도킹창 — 종단도 · 횡단도 단추를 하나로)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.WallMigrateCommand))]        // ★[v117.9] DHWALLMIGRATE(옛 옹벽 옮기기 — 키트에서 «알 수 없는 명령»으로 찾음)
[assembly: CommandClass(typeof(DH.Grading.Civil.Commands.QtyXlsxCommand))]                // ★[수량산출서] DHQTYXLSX(토공 수량산출서 엑셀)

namespace DH.Grading.Civil;

/// <summary>
/// 애드인 진입점 — "DH 정지" 리본 탭 + [정지 설정]·[정지면 생성] 버튼.
/// 리본이 아직 준비 안 됐으면 Idle 시점에 한 번 더 시도한다.
/// </summary>
public sealed class RibbonApp : IExtensionApplication
{
    internal const string TabId = "DH_GRADING_TAB";   // ★[튜토리얼] 튜토리얼이 탭을 앞으로 · 단추를 찾는다
    private const string TabTitle = "DH 정지";

    public void Initialize()
    {
        // [재시작 보존 0805] 사면형상(직각/라운드) 마지막 저장값 복원 — 첫 명령 전에 끝나야 하므로 여기서(레지스트리 1회 읽기라 부하 없음).
        GradingSettings.LoadUserPrefs();
        if (ComponentManager.Ribbon != null) BuildRibbon();
        else AcadApp.Idle += OnIdleBuild;
        // [배포 0728] 한국 좌표계 9종 자동 검사·설치 — 시작 부하를 피해 Idle 1회로 미룬다.
        AcadApp.Idle += OnIdleCoordSys;
        // [JACK 0730] 작업공간(제도 및 주석 ↔ Civil 3D 등) 전환 시 리본이 CUI 기준으로 재구성되며
        //   코드로 만든 탭이 사라짐 → WSCURRENT 변경을 감지해 다음 Idle에 탭 재생성(FindTab이 중복 방지).
        AcadApp.SystemVariableChanged += OnSysVarChanged;
        // ★[v112.6 · JACK 1104] 전체 계획평면도 배치탭으로 가면 «평면 꾸미기» 창
        try { PlanOptsWindow.Hook(); } catch { }

        // ★★[JACK 0825] 보기 버튼 켜고 끄기 — 배선은 <b>Idle로 미룬다</b>.
        //   ★[JACK 0826] 종전엔 여기서 바로 했다. <b>Initialize는 AutoCAD 시작 도중</b>이라
        //   그 시점에 DocumentManager를 순회하거나 트랜잭션을 여는 것은 위험하다 —
        //   리본 만들기·좌표계 검사도 같은 이유로 이미 Idle에 넘기고 있었는데 이것만 규칙을 벗어났다.
        AcadApp.Idle += OnIdleHookDocs;

        // ★★[JACK 0831 "civil3d를 키면 바로 지층구성 도킹바가 떠 있는데 지층구성을 눌러야만 뜨게 해줘"]
        //   GUID를 뗀 것으로 끝날 일이지만, <b>제멋대로 뜨지 않는다</b>는 것은 JACK이 직접 말한 요건이라
        //   시작이 끝난 뒤 <b>한 번 더 확인한다</b>. 여기(Initialize)가 아니라 Idle인 이유는 위와 같다 —
        //   시작 도중에는 창을 만지는 것도 위험하다.
        AcadApp.Idle += OnIdleCloseStrata;

        // ★★★[v103.1.5 · JACK 1012 «지금 바로 고침»] 옛 판(v100.3~v103.1.4)의 고정 이름 XML 원본을 물린다(이름 바꾸기) — 시작 뒤 한 번.
        //   옛 판이 지은 옹벽 합성 · 순수옹벽은 재작성 때 그 파일을 다시 읽는데, 파일은 실행마다 덮어써서 대부분 «남의 내용»이다(1012 실측 — XmlStore.RetireLegacy 설명).
        //   명령을 하나도 안 돌린 도면에서 손으로 «재작성»을 눌러도 틀린 모양이 되지 않게, 첫 명령이 아니라 여기서 한다(파일 이름만 바꾼다 — 도면은 안 건드린다).
        //   (잰 것은 화면 없는 Civil의 API Rebuild — 파일이 없으면 «파일 없음»으로 끝나고 삼각형은 남는다. 화면의 «재작성» 버튼이 같은 길인지는 못 쟀다)
        AcadApp.Idle += OnIdleRetireXml;
        // ★[v117.14.1 · JACK 1112 «아래 명령창에 메뉴 있잖아. 그거 마우스 옆에 띄우는 걸 디폴트로»] 동적 입력(커서 옆 묻는 글 · 고르기 메뉴) 켬 — 처음 한 번만
        AcadApp.Idle += OnIdleDynPrompt;

        // ★★★[v103.1.7 · JACK 1014 «최대한 현장확인말고 로그로 확인할수있게 해줘»] 자가점검 세션 — 지난 세션이 정상 종료됐나 · 끝나지 않은 작업(그 도중에 Civil이 죽었다)이 있나를
        //   DH_자가점검.log 첫 줄로 · 어느 빌드가 도는지(DLL 지문)도. 시작 도중이 아니라 첫 Idle에(위 다른 일들과 같은 까닭)
        AcadApp.Idle += OnIdleSelfCheck;
        // ★[v117.19 · 사내 배포 1123 · JACK 1121 «새 판을 올리면 설치한 사람에게 알림»] 시작 뒤 첫 Idle — 확인은 뒤 실에서(하루 한 번 · 3초 · 실패는 로그만 · 화면 없는 Civil은 안 함)
        AcadApp.Idle += OnIdleUpdate;
        // ★[v114.2 · JACK 1105 «명령 뒤 되돌리기 기록 비움»] 화면 없는 Civil은 Idle이 안 와서 HookDoc이 안 불린다 — NETLOAD(도면이 열린 뒤)라 여기서 바로 단다
        if (SelfCheckLog.Headless) try { foreach (Document d0 in AcadApp.DocumentManager) UndoGuard.Hook(d0); } catch { }
        // ★[v103.1.7 · 검토 열린 물음 2] 끝내기 들머리에서도 세션 끝을 적는다(Terminate가 안 불리는 끝내기가 있어도 «비정상 종료»로 잘못 알리지 않게) · 끝내기를 무르면 지운다
        try
        {
            AcadApp.BeginQuit += (_, _) => { try { SelfCheckLog.SessionEnd(); } catch { } };
            AcadApp.QuitAborted += (_, _) => { try { SelfCheckLog.SessionReopen(); } catch { } };
        }
        catch { }
    }

    /// <summary>시작 직후 한 번 — 자가점검 세션을 열고 · 도면이 없어진 XML 원본 폴더를 치운다.</summary>
    private void OnIdleSelfCheck(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleSelfCheck;
        try
        {
            var (ok, text) = SelfCheckLog.SessionStart(SelfCheck.BuildStamp());
            SelfCheckLog.Line("Civil 시작", ok, text);
            if (!ok) SelfCheck.Warn(AcadApp.DocumentManager.MdiActiveDocument, text);
        }
        catch { }
        // ★[v103.1.7 · 검토 중간 4] 도면이 없어진 원본 폴더 치우기는 <b>뒤 실에서</b> — 네트워크 경로를 묻다 시작이 멈춘 듯 보이지 않게(XmlStore는 Autodesk 형을 안 쓴다).
        //   지금 열린 도면(.dwg를 두 번 눌러 켰다 · 옮긴 뒤 열었다)이 무는 폴더는 건너뛴다 — 그 목록은 여기(주 실)에서 미리 모은다
        try
        {
            var openDirs = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            bool allRead = true;
            foreach (Document d0 in AcadApp.DocumentManager)
            {
                var fl = GradingBuilder.XmlFilesInDb(d0.Database, out bool okD);
                if (!okD) allRead = false;
                foreach (string f in fl)
                    try { string? dd = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(f)); if (!string.IsNullOrEmpty(dd)) openDirs.Add(dd); } catch { }
            }
            // ★[v103.1.7 · 확인 검토 낮음 6] 열린 도면 중 정의를 다 못 읽은 것이 있으면 이번 시작에는 치우지 않는다(그 도면이 무는 폴더가 목록에서 빠질 수 있다)
            if (!allRead) { SelfCheckLog.Line("XML 원본 정리(시작)", '–', "건너뜀 — 열린 도면 중 면의 정의를 다 못 읽은 것이 있다(다음 시작 때 다시)"); return; }
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    string sw = XmlStore.SweepOrphansSkipping(openDirs);
                    if (sw.Length > 0) { SelfCheckLog.Line("XML 원본 정리(시작)", !sw.Contains('⚠'), sw); DiagLog.Append($"\n■ {System.DateTime.Now:HH:mm:ss} 시작 — {sw}\n"); }
                }
                catch { }
            });
        }
        catch { }
    }

    private void OnIdleUpdate(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleUpdate;
        try { UpdateUi.StartupCheck(); } catch { }
    }

    /// <summary>★[v117.14.1 · JACK 1112 «명령창 메뉴를 마우스 옆에 띄우는 걸 디폴트로»] 동적 입력 켬 — DYNMODE(0이면 3 · F12로 끈 음수면 양수로) · DYNPROMPT 1(커서 옆 묻는 글 · ↓ 고르기 메뉴).
    /// <para>이 PC에서 <b>처음 한 번만</b>(HKCU\Software\DHGrading «DynPromptSet») — 그 뒤 사용자가 F12로 끄면 그대로 둔다(취향을 매번 덮지 않음).
    /// 화면 없는 Civil(시험)은 건드리지 않는다(사용자 설정 · 레지스트리 무변화 규칙).</para></summary>
    private void OnIdleDynPrompt(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleDynPrompt;
        if (SelfCheckLog.Headless) return;
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\DHGrading"))
                if (k?.GetValue("DynPromptSet") is int done && done == 1) return;
            int mode = System.Convert.ToInt32(AcadApp.GetSystemVariable("DYNMODE"));
            int prompt = System.Convert.ToInt32(AcadApp.GetSystemVariable("DYNPROMPT"));
            int want = mode < 0 ? -mode : mode == 0 ? 3 : mode;
            if (want != mode) AcadApp.SetSystemVariable("DYNMODE", want);
            if (prompt != 1) AcadApp.SetSystemVariable("DYNPROMPT", 1);
            GradingSettings.SaveUserPrefInt("DynPromptSet", 1);
            DiagLog.Append($"\n■ {System.DateTime.Now:HH:mm:ss} 동적 입력 켬(처음 한 번) — DYNMODE {mode} → {want} · DYNPROMPT {prompt} → 1 · 끄기 = F12\n");
        }
        catch (System.Exception ex) { try { DiagLog.Append("\n■ 동적 입력 켜기 실패 — " + ex.Message + "\n"); } catch { } }
    }

    /// <summary>시작 직후 한 번 — 옛 판의 고정 이름 XML 원본을 «.옛판.xml»로.</summary>
    private void OnIdleRetireXml(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleRetireXml;
        try { string r = XmlStore.RetireLegacy(); if (r.Length > 0) DiagLog.Append($"\n■ {System.DateTime.Now:HH:mm:ss} 시작 — {r}\n"); } catch { }
    }

    /// <summary>시작 직후 한 번 — 사용자가 안 눌렀는데 떠 있는 지층 구성 창을 닫는다.</summary>
    private void OnIdleCloseStrata(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleCloseStrata;
        try { StrataPalette.CloseIfNotAsked(); } catch { }
    }

    /// <summary>★[JACK 0826] 시작이 끝난 뒤(첫 Idle) 문서 이벤트를 단다 — 한 번만.</summary>
    private void OnIdleHookDocs(object? sender, System.EventArgs e)
    {
        AcadApp.Idle -= OnIdleHookDocs;
        try
        {
            AcadApp.DocumentManager.DocumentActivated += (_, _) => RefreshEnabled();
            AcadApp.DocumentManager.DocumentCreated += (_, e2) => HookDoc(e2.Document);
            foreach (Document d0 in AcadApp.DocumentManager) HookDoc(d0);
            HookPickLock();   // ★[검토 0909 H2] Busy가 바뀔 때 리본이 다시 칠해지게
            RefreshEnabled();
        }
        catch { }
    }

    /// <summary>그 도면의 명령이 끝날 때마다 보기 버튼 상태를 다시 본다 — <c>DH</c>로 시작하는 것만.</summary>
    private static void HookDoc(Document? d)
    {
        if (d == null) return;
        UndoGuard.Hook(d);   // ★[v114.2 · JACK 1105 «명령 뒤 되돌리기 기록 비움»]
        try
        {
            d.CommandEnded += (_, e3) =>
            {
                string c3 = (e3.GlobalCommandName ?? "").ToUpperInvariant();
                if (c3.StartsWith("DH", System.StringComparison.Ordinal))
                {
                    RefreshEnabled();
                    // ★[v111.10] 정지 창 [계획지표면 초기화] · 진입도로 창 [진입도로 초기화] 켜짐(창이 떠 있을 때만)
                    GradingPalette.RefreshReset();
                    RoadPalette.RefreshReset();
                    SheetBookPalette.Refresh();   // ★[v112.0] 도면화 창 — 장 수 · 축척 · 옛것(창이 보일 때만)
                    GroundPalette.Refresh();      // ★[JACK 1121] 원지반 가져오기 창 — [측량도 보정하기] 켜짐 · 지금 원지반(창이 보일 때만)
                    UDitchPalette.Refresh();      // ★[JACK 1122] U형 측구 창 — 도면 기록 다시 읽기(창이 보일 때만)
                    StructPalette.Refresh();      // ★[JACK 1123] 구조물 창 — [구조물 지우기] 켜짐 · 지금 구조물(창이 보일 때만)
                }
                // ★[v111.10 · 계획 3.5] 초기화를 U로 되돌려도 단추가 꺼진 채 남지 않게 — 실행 취소 · 다시 실행도(RefreshEnabled는 빼고)
                else if (c3 == "U" || c3 == "UNDO" || c3 == "REDO" || c3 == "MREDO")
                {
                    GradingPalette.RefreshReset();
                    RoadPalette.RefreshReset();
                    SheetBookPalette.Refresh();   // ★[v112.0] 도면화 창 — 장 수 · 축척 · 옛것(창이 보일 때만)
                    GroundPalette.Refresh();      // ★[JACK 1121] 되돌려 원지반이 생기거나 없어져도 [측량도 보정하기]가 따라감
                    UDitchPalette.Refresh();      // ★[JACK 1122] 되돌린 측구 기록을 창에
                    StructPalette.Refresh();      // ★[JACK 1123] 되돌린 구조물 기록을 창에
                }
            };
        }
        catch { }
        // ★[JACK 1124 «시연 녹화 → 대기 구간 줄이고 설명 넣은 영상»] DH 명령 시작 · 끝 시각 — %LOCALAPPDATA%\DHGrading\cmdtime.log(탭 구분 · 영상 편집용)
        try
        {
            static void T(string ev, string? cmd)
            {
                string c = (cmd ?? "").ToUpperInvariant();
                if (!c.StartsWith("DH", System.StringComparison.Ordinal)) return;
                try
                {
                    string dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "DHGrading");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "cmdtime.log"), $"{System.DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t{ev}\t{c}{System.Environment.NewLine}");
                }
                catch { }
            }
            d.CommandWillStart += (_, e5) => T("시작", e5.GlobalCommandName);
            d.CommandEnded += (_, e5) => T("끝", e5.GlobalCommandName);
            d.CommandCancelled += (_, e5) => T("취소", e5.GlobalCommandName);
            d.CommandFailed += (_, e5) => T("실패", e5.GlobalCommandName);
        }
        catch { }
        // ★★[v103.1.7 · JACK 1014] 자가점검 — 우리 긴 명령마다 진행 표지(Civil이 그 도중에 죽으면 남는다) · 끝/취소/실패와 걸린 시간 한 줄
        try
        {
            d.CommandWillStart += (_, e4) => SelfCheckCmd.Start(d, e4.GlobalCommandName);
            d.CommandEnded += (_, e4) => SelfCheckCmd.Stop(d, e4.GlobalCommandName, '–', "끝");
            d.CommandCancelled += (_, e4) => SelfCheckCmd.Stop(d, e4.GlobalCommandName, '–', "취소");
            d.CommandFailed += (_, e4) => SelfCheckCmd.Stop(d, e4.GlobalCommandName, '⚠', "실패(예외로 끝남)");
        }
        catch { }
        // ★★[v103.1.7 · 검토 1012 중간 2 · JACK 1014] 저장 직후 — 그 도면이 <b>제 폴더 밖</b>의 XML 원본(이름 없이 만들고 저장 · 다른 이름으로 저장)을 물면 그 폴더에 적어 둔다(1일 정리가 안 지우게)
        try
        {
            d.Database.SaveComplete += (_, e5) =>
            {
                try
                {
                    // ★[v103.1.7 · 검토 낮음 11] 자동 저장(.sv$) · 다른 꼴로 내보내기는 먼저 거른다 — 면의 정의를 훑기 전에
                    string fn = e5.FileName ?? "";
                    if (!fn.EndsWith(".dwg", System.StringComparison.OrdinalIgnoreCase)) return;
                    var files = GradingBuilder.XmlFilesInDb(d.Database, out bool readAll);
                    // ①제 폴더: 지금 무는 원본의 «안 물림» 기록을 지운다(되돌리기 뒤 저장 — 검토 낮음 8) ②남의 폴더: 무는 것을 적는다(적는 것은 지키는 쪽 — 못 읽은 면이 있어도 읽힌 것은 적는다)
                    //   ③이 도면이 남의 폴더에 적어 둔 «물림» 손보기는 <b>모든 면을 읽었을 때만</b>(못 읽은 면이 무는 파일을 «안 문다»로 보면 놓아 버린다)
                    string ms = XmlStore.MarkSaved(fn, files);
                    string cl = files.Count > 0 ? XmlStore.ClaimSaved(fn, files) : "";
                    string rc = readAll ? XmlStore.ReleaseClaims(fn, files) : "";
                    string all = string.Join(" · ", new[] { ms, cl, rc }.Where(x => x.Length > 0));
                    if (all.Length > 0) { SelfCheckLog.Line("도면 저장 — XML 원본", !all.Contains('⚠'), all, fn); DiagLog.Append($"\n■ {System.DateTime.Now:HH:mm:ss} 저장 — {all}\n"); }
                }
                catch { }
            };
        }
        catch { }
    }

    /// <summary>WSCURRENT 후 Idle 재확인 잔여 횟수 — 리본 재구성이 첫 Idle보다 늦게 끝나
    /// FindTab이 '곧 지워질 옛 탭'을 보고 no-op하는 레이스 대비(리뷰 0730 ①안).</summary>
    private int _recheck;

    private void OnSysVarChanged(object? sender, Autodesk.AutoCAD.ApplicationServices.SystemVariableChangedEventArgs e)
    {
        if (!string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase)) return;
        _recheck = 3;
        AcadApp.Idle -= OnIdleBuild;   // 재구독 전 해제 — 빠르게 연속 전환해도 중복 구독 없음
        AcadApp.Idle += OnIdleBuild;
    }

    private void OnIdleCoordSys(object? sender, EventArgs e)
    {
        AcadApp.Idle -= OnIdleCoordSys;
        CoordSysInstaller.EnsureInstalled();
        EnsureRasterDetachMode();
    }

    /// <summary>[JACK 0731] Raster Design '이미지 분리 방식'을 "항상 분리(1)"로 — 배경지도 삭제/갱신 때마다
    /// "이미지를 분리할까요?" 창이 뜨는 것을 근본 차단(설정 0=물어보기가 원인, 코드 우회 불가).
    /// 레지스트리 값이라 다음 세션부터 확실히 적용. RD 미설치 PC에선 무해한 키만 생김.</summary>
    private static void EnsureRasterDetachMode()
    {
        try
        {
            string root = Autodesk.AutoCAD.DatabaseServices.HostApplicationServices.Current.UserRegistryProductRootKey;
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root + @"\Applications\AeciIbApi\Options");
            if (key == null) return;
            key.SetValue("ImageDetachMode", 1, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("TmpImageDetachMode", 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch { }
    }

    // ★[v103.1.7] 정상 종료 — 자가점검 세션에 끝을 적는다(다음 시작이 «정상 종료됐다»로 읽는다)
    public void Terminate() { try { SelfCheckLog.SessionEnd(); } catch { } }

    private void OnIdleBuild(object? sender, EventArgs e)
    {
        if (ComponentManager.Ribbon == null) return;   // 리본 준비 전 — 구독 유지한 채 다음 Idle 대기
        BuildRibbon();                                  // 탭이 살아있으면 FindTab이 no-op
        if (_recheck-- > 0) return;                     // 작업공간 전환 직후엔 몇 번 더 지켜봄(늦은 재구성 대비)
        _recheck = 0;
        AcadApp.Idle -= OnIdleBuild;
    }

    private void BuildRibbon()
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return;
            if (ribbon.FindTab(TabId) != null) return; // 이미 있음

            var tab = new RibbonTab { Title = TabTitle, Id = TabId };
            ribbon.Tabs.Add(tab);

            // [리본 분류 — JACK 0724/0731] 부지정지 / 도면화 / 가져오기 / 내보내기 / 기타.
            // ★★[v111.6 · JACK 1102 «계획지표면과 진입도로 둘 다 종단 · 횡단이 나온다 — 그 둘로 정리»] 계획지표면 / 진입도로 / 공통 / 내보내기 / 기타
            //   (옛 «부지정지» · «도면화» 패널과 [종단] 스플릿은 없앰 — 종단도 · 횡단도는 패널이 곧 «무엇의» 종단 · 횡단인지 말한다)
            var pGrade = new RibbonPanelSource { Title = "계획지표면" };
            // ★★★[계획 8단계 · JACK 지시 1·8·14] <b>설정은 이제 도킹창이다.</b>
            //   종전 [정지 옵션] 팝업 하나에 다섯 덩어리가 섞여 있었다 —
            //   정지 제원은 <b>일하면서 계속 고치는 값</b>이라 창이 떠 있어야 하고(도킹창),
            //   좌표계·표시는 <b>한 번 정하면 거의 안 바꾸는</b> 값이라 [기타]로 갔다.
            var btnSet = MakeButton(
                "정지\n창", "DHGRADEPANEL ", "계획부지 정지 도킹창 — 대상 선택·절성토 제원·대소단·사면 수정", "설정");
            // ★★[JACK 0910 · 검토 H-1] <b>여기가 화면에 뜨는 글이다.</b> 위 <c>MakeButton</c>의
            //   셋째 인자는 <b>이 줄에서 덮어써진다</b> — 그것만 고치면 아무것도 안 바뀐다.
            btnSet.ToolTip = MakeTip("계획부지 정지 창 (DHGRADEPANEL)",
                "오른쪽에 <b>도킹창</b>이 열립니다. 이 안에서 전부 합니다:\n" +
                // ★[검토 0915 · 보통] <b>화면에 뜨는 글이 실제와 달랐다.</b>
                //   없어진 이름(<c>1. 대상</c>·<c>[지표면 생성]</c>)과 0910에 지운 <c>[값 저장]</c>을
                //   아직 안내하고 있었다 — 창을 처음 여는 사람이 <b>없는 단추를 찾게</b> 된다.
                "· [계획 경계 선택] → [원지반 선택] → 값을 정하고 → [계획부지생성하기]\n" +
                "· 절토/성토 제원과 예시 그림 · 산지 대소단\n" +
                "· 옹벽 — 절토·성토 옹벽 형태 · 뒷채움 터파기(종단·횡단·수량)\n" +
                "· 계획부지 수정(옹벽 변환 / 사면 변환 / 옹벽 추가)", null);
            var btnExcPanel = MakeButton(
                "터파기\n창", "DHEXCAVPANEL ", "구조물 터파기 도킹창 — 기준면 선택·터파기선 선택·굴착 구배·가시설 구간", "터파기");       // ★글리프는 있는 이름으로 — 없는 이름은 밋밋한 기본 그림이 된다
            btnExcPanel.ToolTip = MakeTip("구조물 터파기 창 (DHEXCAVPANEL)",
                "오른쪽에 <b>터파기 도킹창</b>이 열립니다:\n" +
                "· <b>기준면</b>(계획지표면 / 원지반)을 고르고 [이 면만 보기]로 그 면 위에서 작업\n" +
                "· [터파기선 선택] → [터파기 지표면 생성]\n" +
                "· 굴착 구배 · <b>가시설 구간</b>(둘레의 한 구간만 수직으로)", null);
            // ★★[JACK 0824] <b>지표면 생성 = 스플릿 버튼.</b> 계획지표면과 터파기 지표면을 한 자리에 둔다.
            //   기본(윗부분 클릭)은 계획지표면 — 지금까지 하던 그것. 드롭다운에서 터파기를 고른다.
            // ★★★[JACK 0910 "정지옵션을 누르면 켜지는데 그게아니라 스플릿버튼의
            //   계획부지정지를 누르면 켜지는거야"] <b>이 항목이 도킹창을 연다.</b>
            //
            //   <para>종전엔 <c>DHGRADE</c>(명령창 흐름)를 돌렸고, 창은 옆의 [정지 창] 단추로 따로 열었다.
            //   그런데 <b>일은 전부 창 안에서</b> 한다(찍기·값·생성) — 그러면 <b>일하러 들어가는 문</b>이
            //   [계획부지 정지] 하나여야 맞다. 리본의 [정지 창] 단추는 그래서 뺐다.</para>
            //
            //   <para>★<c>DHGRADE</c> 명령은 <b>그대로 산다</b> — 손에 익은 사람이 있고,
            //   안내문 여러 곳이 그 이름을 부른다. 리본 단추가 부르는 것만 바뀐다
            //   (사면수정을 리본에서 뺄 때 쓴 규칙과 같다).</para>
            var btnPlan = MakeButton(
                "계획부지\n정지", "DHGRADEPANEL ", "계획부지 정지 창을 엽니다 — 대상 선택·절성토 값·생성", "정지면");
            btnPlan.ToolTip = MakeTip("계획부지 정지 (창)",
                "오른쪽에 <b>계획부지 정지 창</b>이 열립니다. 이 안에서 전부 합니다:\n" +
                "· [계획 경계 선택] → [원지반 선택] → 값을 정하고 → [지표면 생성]\n" +
                "· 절토성토 옵션(예시 그림 · 산지 대소단) · 사면 수정", null);
            // ★[JACK 0910] 같은 규칙 — 이 항목도 <b>터파기 창</b>을 연다(<c>DHEXCAV</c> 명령은 그대로 산다).
            var btnExc = MakeButton(
                "구조물\n터파기", "DHEXCAVPANEL ", "구조물 터파기 창을 엽니다 — 기준면·터파기선·굴착 구배·가시설", "터파기");
            btnExc.ToolTip = MakeTip("구조물 터파기 (창)",
                "오른쪽에 <b>구조물 터파기 창</b>이 열립니다 — 배수지·정수장 같은 지하구조물의 터파기.\n" +
                "· <b>기준면</b>(계획지표면 / 원지반)을 고르고 [이 면만 보기]로 그 면 위에서 작업\n" +
                "· [터파기선 선택] → 굴착 구배 → [터파기 지표면 생성]\n" +
                "· <b>가시설 구간</b>(둘레의 한 구간만 수직으로) — 이 창에만 있습니다\n\n" +
                "절토부는 이미 깎아 둔 계획면에서, 성토부는 원지반에서 팝니다(시공 순서).\n" +
                "결과는 굴착 형상만(바닥+법면)이라 종단에도 구조물 위에만 나옵니다.", null);
            var splitSurf = new RibbonSplitButton
            {
                Text = "계획부지\n생성",
                ShowText = true,
                ShowImage = true,
                // ★[JACK 0824] 스플릿 버튼은 **자기 이미지를 따로 줘야** 한다 —
                //   목록 항목의 이미지를 자동으로 물려받지 않아 아이콘 자리가 비어 보인다.
                LargeImage = MakeGlyph("계획부지"),
                Image = MakeGlyph("계획부지"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("지표면 생성",
                    "**계획부지 정지** — 부지 정지(지금까지 하던 그것).\n" +
                    "**구조물 터파기** — 배수지·정수장 같은 지하구조물의 굴착.\n" +
                    "아래 화살표를 눌러 고릅니다.", null),
            };
            splitSurf.Items.Add(btnPlan);
            splitSurf.Items.Add(btnExc);
            splitSurf.Current = btnPlan;

            // ★[JACK 0824] 보기 전환은 **별도 버튼**으로 뺀다 — 생성 명령이 화면을 껐다 켜는 부작용을
            //   품으면, 명령이 중간에 실패하거나 Esc를 누를 때 지표면이 꺼진 채로 남는다("사라졌다"로 보인다).
            //   상태가 눈에 보이고 언제든 되돌릴 수 있는 쪽이 안전하다.
            // ★[JACK 0824] 보기도 스플릿 버튼 — 누를 때마다 묻지 않고 **바로** 바뀐다.
            // ★★[v113.3 · JACK 1105 «보기 기능도 진입도로까지 고려해서 · 그 안에 측점 보기 안 보기»] 전부 · 원지반 · 계획지표면 · 진입도로 · 최종지표면 · 터파기 + 측점 보기/숨기기
            var vAll = MakeButton("전부\n보기", "DHVIEWALL ", "최종지표면(부지 + 진입도로) · 터파기 · 선을 모두 표시", "보기전부");
            var vGnd = MakeButton("원지반\n만", "DHVIEWG ", "원지반만 표시(계획 · 진입도로 · 터파기 숨김)", "보기원지반");
            var vPln = MakeButton("계획\n지표면", "DHVIEWP ", "부지 계획지표면만 표시(진입도로 뺌)", "보기계획");
            // ★[JACK 1123 «겹침 풀기»] 진입도로 · 최종지표면은 제 그림(전엔 [진입도로 생성] · «계획지표면»과 같은 그림)
            var vRoad = MakeButton("진입\n도로", "DHVIEWR ", "진입도로 지표면 + 아래 바탕면 표시", "보기도로");
            var vFin = MakeButton("최종\n지표면", "DHVIEWF ", "부지 + 진입도로를 합친 최종지표면만 표시(선 없이)", "보기최종");
            var vExc = MakeButton("터파기\n만", "DHVIEWE ", "터파기 지표면만 표시", "보기터파기");
            var vStn = MakeButton("측점\n보기/숨기기", "DHVIEWSTN ", "부지 · 진입도로 검토선과 측점 글자를 켜고 끕니다(다른 보기와 따로)", "측점추가");

            // ★★[JACK 0825] <b>없는 것은 누를 수 없게 한다.</b>
            //   JACK: <i>"계획지표면이나 터파기 등을 수행하지 않았을 때는 버튼이 비활성화되게 해주고."</i>
            //   종전엔 눌러야 "아직 없습니다"를 알려 줬다 — 눌러 보기 전엔 알 수 없었다.
            _btnViewPlan = vPln; _btnViewExcav = vExc;   // 상태 갱신은 첫 Idle에서(OnIdleHookDocs)
            var splitView = new RibbonSplitButton
            {
                Text = "보기",
                ShowText = true,
                ShowImage = true,
                LargeImage = MakeGlyph("보기"),
                Image = MakeGlyph("보기"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("지표면 보기",
                    "화면에 **무엇을 보일지**만 바꿉니다 — 지표면 형상은 건드리지 않습니다.\n" +
                    "전부 · 원지반 · 계획지표면 · 진입도로 · 최종지표면 · 터파기 · **측점 보기/숨기기**(따로 켜고 끔).\n" +
                    "터파기를 만들 때 계획지표면이 겹쳐 보여 헷갈리면 여기서 끄면 됩니다.\n" +
                    "작업용 중간 산물(목표면·가상면)은 언제나 숨겨 둡니다.", null),
            };
            splitView.Items.Add(vAll);
            splitView.Items.Add(vGnd);
            splitView.Items.Add(vPln);
            splitView.Items.Add(vRoad);
            splitView.Items.Add(vFin);
            splitView.Items.Add(vExc);
            splitView.Items.Add(vStn);
            splitView.Current = vAll;
            // [§75 — JACK 0728/0729 개명] 옹벽변환은 부지정지 패널, 정지면 생성 오른쪽(별도 '옹벽' 중분류 없음).
            //   [JACK 0729] 툴팁에 개념도 이미지(확장 툴팁) — 마우스를 올려두면 그림까지 표시.
            var btnWall = MakeButton(
                "옹벽\n변환", "DHWALL ", "옹벽이 시작될 선을 클릭하면 그 선부터 바깥 단이 옹벽으로 전환", "옹벽");
            btnWall.ToolTip = MakeTip("옹벽 변환 (DHWALL)",
                "시안색 선(옹벽이 시작될 선 — 절토=소단선·성토=사면선)을 클릭하면\n" +
                "그 선부터 바깥(데이라잇 방향) 단이 전부 옹벽으로 바뀝니다.\n" +
                "Enter=적용 · 재사용해도 기존 옹벽 유지(같은 구간은 교체) · '전체해제'로 전부 초기화.",
                MakeTipImage(toWall: true));
            // [사면변환 — JACK 0729] 옹벽의 역방향: 옹벽선을 선택하면 그 단부터 바깥이 다시 사면.
            var btnSlope = MakeButton(
                "사면\n변환", "DHSLOPE ", "옹벽선을 클릭하면 그 단부터 바깥이 다시 사면으로 복귀", "사면");
            btnSlope.ToolTip = MakeTip("사면 변환 (DHSLOPE)",
                "옹벽선을 클릭하면 그 단부터 바깥(데이라잇 방향)이 다시 사면으로 돌아갑니다.\n" +
                "절토 옹벽의 마지막 단 사면 마무리, 성토 사면-옹벽-사면 구성에 사용. Enter=적용.",
                MakeTipImage(toWall: false));

            // ★★[v111.6 · JACK 1102] 옛 «도면화» 패널 → «공통»(계획지표면 · 진입도로가 함께 쓰는 것)
            var pCommon = new RibbonPanelSource { Title = "공통" };
            var pRoad = new RibbonPanelSource { Title = "진입도로" };
            // ★★[v32.28 · JACK 0813] <b>도면 설정을 정지옵션에서 떼어 여기로.</b>
            //   JACK: <i>"어차피 이름은 정지옵션인데 횡단이나 종단같이 도면화관련내용이 많은데,
            //   아예 도면화챕터에 도면설정을 별도로 단추를 만들고 새로 팝업을 띄워서 관리하는건 어때?"</i>
            //   가른 기준: <b>흙의 모양을 바꾸는가(정지옵션), 도면의 모양을 바꾸는가(여기).</b>
            // ★[v111.6 · JACK 1102] 창 안이 «1. 계획지표면 · 2. 진입도로 · 3. 공통»으로 갈렸다 — 풍선 글도 그 차례로
            var btnSheetSet = MakeButton(
                "공통\n설정", "DHSHEETSET ", "노리선 · 배경지도 화질 · 등고선 간격 · 좌표계 · VWorld 키 · 임상도", "도면설정");   // ★[JACK 1119] 이름 = 공통설정 · 도곽은 [도면생성] 창(명령 · 아이콘 키 그대로)
            btnSheetSet.ToolTip = MakeTip("공통설정 (DHSHEETSET)",
                "**노리선 · 결과지표면만 표시 · 지적 속성 · 임상도 수목**\n" +
                "**배경지도 화질 · 좌표계 · 등고선 간격 · VWorld 키** — 흙 모양(정지옵션)과 별개\n\n" +
                "축척 · 배치 · 측점 간격 · 층따기 → 종횡단도 창(부지 · 진입도로)\n" +
                "도곽 → [도면생성] 창\n" +
                "정지면 다시 만들 필요 없음", null);
            var btnNori = MakeButton(
                "노리선", "DHNORI ", "정지 결과(번들)로 사면선·소단선·노리선을 한 번에 작도 — DHGRADE 실행 후 사용", "노리선");
            // [JACK 0731] 배경지도·지도끄기는 도면화 중분류로 이동(별도 패널 폐지).
            var btnMap = MakeButton(
                "위성지도\n추가", "DHMAP ", "두 점으로 범위를 찍으면 그 범위의 위성사진을 도면 좌표계에 맞춰 깔아줍니다(화질=공통설정)", "지도");
            btnMap.ToolTip = MakeTip("배경지도 (DHMAP)",
                "범위 두 모서리를 클릭하면 브이월드 위성사진을 받아\n" +
                "도면 좌표계([공통설정]의 좌표계)에 정확히 맞춰 깔아줍니다.\n" +
                "여러 번 눌러 여러 곳에 깔 수 있고, 화질은 [공통설정]에서 선택합니다.", null);
            var btnMapOff = MakeButton(
                "지도끄기", "DHMAPOFF ", "이 기능으로 깐 위성사진을 한 번에 전부 제거", "지도끄기");
            btnMapOff.ToolTip = MakeTip("지도끄기 (DHMAPOFF)",
                "배경지도로 깔아둔 위성사진을 한 번에 모두 제거합니다.\n" +
                "직접 붙이신 다른 이미지는 그대로 둡니다.", null);
            // ★[종단도 — JACK 0807] **버튼을 누르면 노선을 직접 그린다**(노란 꺾은 선) → 그 노선으로 종단면도.
            //   종전엔 다른 명령으로 선을 먼저 그려 두고 골라야 해서 손이 두 번 갔다.
            //   횡단은 아직 옆 버튼(DHSECTION)에 있다 — 종단도가 말끔해지면 같은 방식으로 옮긴다.
            // ★★[v111.6 · JACK 1102 «종단 · 횡단 단추가 부지 것인지 도로 것인지 안 보인다»] «종단 생성» → [계획지표면] 패널의 [종단도](진입도로 패널에 같은 이름의 도로 단추)
            var btnProf = MakeButton(
                "종단도\n생성", "DHPROFILE ", "계획지표면 종단도 — 노선을 직접 그리면(노란 선) 그 노선을 따라 종단면도를 만듭니다", "종단");
            btnProf.ToolTip = MakeTip("계획지표면 종단도 (DHPROFILE)",
                "**계획지표면**(정지면)의 종단도입니다 — 진입도로 종단도는 [진입도로] 패널에 있습니다.\n" +
                "버튼을 누르고 **화면에 노선을 직접 그립니다**.\n" +
                "점을 연달아 찍고 Enter로 끝냅니다(U=마지막 점 취소, Esc=전체 취소).\n" +
                "그 노선을 따라 원지반·정지면의 종단면도를 만듭니다.\n" +
                "그린 노란 선은 도면에 남아, 나중에 고쳐서 다시 돌릴 수 있습니다.", null);

            // ★[측점 — JACK 0810] 종단도와 횡단도가 **같은 측점**을 쓰게 하는 두 버튼.
            //   측점 목록 한 곳에 모으고([측점]), 그 목록대로 횡단 위치를 놓는다([단면검토선]).
            //   종전엔 종단은 종단대로 횡단은 횡단대로 만들어 두 도면의 측점이 어긋날 수 있었다.
            var btnStn = MakeButton(
                "측점\n추가", "DHSTATION ", "밸브실처럼 원하는 자리에 측점을 더하거나 지웁니다(목록도 여기서 봅니다)", "측점추가");
            btnStn.ToolTip = MakeTip("측점 (DHSTATION)",
                "노선 위 원하는 자리를 클릭해 **측점을 더합니다**(밸브실·밸브 등).\n" +
                "노선 꺾임점과 계획면 구배변화점은 **자동으로 잡히므로** 더할 필요가 없습니다.\n" +
                "측점은 도면에 그려지지 않고 노선에 숨겨 저장됩니다 — 목록은 이 명령에서 봅니다.\n" +
                "여기서 정한 측점이 종단도 밴드와 단면검토선에 그대로 쓰입니다.", null);

            // ★★★[JACK 0828 "측점 기능을 스플릿 버튼으로 바꾸고 그 안에
            //   현재 측점 버튼하고 새로 전/후 측점 버튼을 만들어 줘"]
            //   두 명령은 <b>손놀림이 같다</b>(찍고·지우고·목록 보고) — 다른 것은 결과뿐이라
            //   나란히 놓기보다 <b>한 자리에 겹쳐 두는 것</b>이 맞다.
            //   ※[JACK 0824 교훈] 스플릿 버튼은 <b>자기 이미지를 따로 줘야</b> 한다 —
            //     목록 항목의 아이콘을 물려받지 않아 자리가 비어 보인다.
            // ★★★[JACK 0902 "종단 스플릿버튼안에 측점 삭제기능도 만들어야해"]
            var btnStnDel = MakeButton(
                "측점\n삭제", "DHSTATIONDEL ", "지울 측점 근처를 클릭하면 그 측점을 지웁니다(횡단에서도 사라집니다)", "측점전후");
            btnStnDel.ToolTip = MakeTip("측점 삭제 (DHSTATIONDEL)",
                "종단도나 노선에서 지울 측점 근처를 클릭하면 <b>가장 가까운 수동 측점</b>을 지웁니다.\n" +
                "· <b>자동 측점</b>(정측점·보조측점·굴곡부·옹벽)은 지울 수 없습니다 — 모양에서 저절로 나오는 것입니다.\n" +
                "· 지우면 종단도·횡단면도가 다시 그려지고, <b>밴드도 기준대로 다시 배치</b>됩니다.\n" +
                "· 명령창에서 <b>전체삭제(A)</b>도 고를 수 있습니다.", null);

            var btnStnFb = MakeButton(
                "전/후\n측점", "DHSTATIONFB ", "찍은 자리를 횡단면도에서만 (전)(후) 두 장으로 만듭니다", "측점전후");
            btnStnFb.ToolTip = MakeTip("전/후 측점 (DHSTATIONFB)",
                "노선 위를 클릭하면 **종단도에는 측점 하나**가 서고,\n" +
                "**횡단면도만 (전)(후) 두 장**으로 나옵니다 — 측점 기준 좌우 **5cm**.\n" +
                "옹벽·가시설은 형상에서 저절로 (전)(후)가 나오므로 여기서 찍을 필요가 없습니다.\n" +
                "**구조물이 아직 모델에 없는 자리**를 앞뒤로 보여야 할 때 씁니다.\n" +
                "주로 **구조물을 투영한 자리**에 찍습니다.", null);


            // ★★[JACK 0826] <b>[단면검토선]·[종단·횡단] 버튼을 없앴다</b> — 쓸 일이 없어졌다.
            //   검토선은 [종단도]가 측점과 함께 알아서 놓고, 종단·횡단을 한 번에 만들던 옛 명령은
            //   [종단도]·[횡단도]로 갈렸다. 명령(DHSAMPLE·DHSECTION) 자체는 남겨 둔다 —
            //   버튼만 뺀 것이라 옛 스크립트나 손버릇이 깨지지 않는다.
            // ★★★[JACK 0828] <b>지층 구성 — 우측 도킹바.</b>
            //   토적표의 풍화암·연암 칸을 채우려면 지층이 있어야 한다.
            //   팝업이 아니라 도킹바인 이유: 평면도를 보면서 <b>여러 번 찍어야</b> 하기 때문이다.
            var btnStrata = MakeButton(
                "지층\n구성", "DHSTRATA ", "시추주상도를 보고 지층을 만듭니다(우측 도킹창)", "지층");
            btnStrata.ToolTip = MakeTip("지층 구성 (DHSTRATA)",
                "우측에 도킹창이 열립니다.\n" +
                "**① 지층**을 정하고(이름은 조사보고서 그대로, 수량 분류는 다섯 중 하나)\n" +
                "**② 평면에서 찍기**로 시추 위치를 클릭하면 `BH1`부터 차례로 표에 들어갑니다.\n" +
                "지반고는 **원지반에서 자동으로 읽습니다** — 사람이 치는 것은 **각 층의 두께**뿐입니다.\n" +
                "**[확인]**을 누르면 지층면이 만들어집니다(평면에서는 숨겨 둡니다 — 종단·횡단에서만 보입니다).", null);

            // ★★[JACK 1124 «옹벽 설정 버튼을 별도로 공통 카테고리에도»] [공통]의 [옹벽 설정] — 계획부지 수정 탭 · 진입도로 수정 탭 단추와 같은 팝업(계획부지 탭부터 · 열린 도로가 있으면 진입도로 칸도)
            var btnWallSet = MakeButton(
                "옹벽\n설정", "DHWALLSET ", "계획부지 · 진입도로 절성토 옹벽 단면 · 뒷채움 터파기", "옹벽");
            btnWallSet.ToolTip = MakeTip("옹벽 설정 (DHWALLSET)",
                "계획부지 · 진입도로 절성토 옹벽 단면 · 뒷채움 터파기\n" +
                "**[적용]** = 저장 → 그려 둔 종단도 · 횡단도 · 진입도로 횡단도 다시", null);

            // ★[v111.6 · JACK 1102] «횡단» → [계획지표면] 패널의 [횡단도]
            var btnXsec = MakeButton(
                "횡단도", "DHXVIEW ", "계획지표면 횡단도 — 종단도에서 정한 측점대로 횡단면도를 만듭니다(옹벽·가시설은 (전)(후) 두 장)", "횡단");
            btnXsec.ToolTip = MakeTip("계획지표면 횡단도 (DHXVIEW)",
                "**계획지표면**(정지면)의 횡단도입니다 — 진입도로 횡단도는 [진입도로] 패널에 있습니다.\n" +
                "**계획지표면 [종단도]를 먼저 돌린 뒤** 이 버튼을 누릅니다." + "\n" +
                "놓을 자리를 클릭하면 그 자리에서 횡단면도를 늘어놓습니다." + "\n" +
                "옹벽·가시설 자리는 **(전)(후) 두 장**이 나옵니다 — 한쪽엔 벽이 있고 한쪽엔 없습니다." + "\n" +
                "배치·축척은 아직 손보는 중입니다(초안).", null);

            // [가져오기 — JACK 0731] 사내 지형·지적 DB에서 도면 좌표계로 바로 받아온다. 내보내기 바로 앞에 배치.
            // ★[JACK 0901] 가져오기 → <b>기타</b>. 원지반 가져오기가 부지정지로 올라가면서
            //   여기 남는 것은 보조 기능뿐이 됐다.
            var pMisc = new RibbonPanelSource { Title = "기타" };
            // ★★[v117.19 · JACK 1121] [기타 설정] 단추 없앰 — 좌표계 · 표시 · VWorld 키 · 임상도는 [공통설정] «기타» 칸(DHMISCSET은 남겨 그 칸을 엶)
            var btnParcel = MakeButton(
                "지적도", "DHPARCEL ", "두 점으로 범위를 찍으면 그 범위 필지 경계 · 지번 · 국공유지를 도면 좌표계로 가져옵니다", "지적");
            btnParcel.ToolTip = MakeTip("지적도 가져오기 (DHPARCEL)",
                "범위 두 모서리를 클릭하면 그 사각 범위대로 잘라서\n" +
                "필지 경계를 가져옵니다. 지번 · 지목은 별도 레이어(DH-지번),\n" +
                "소유 구분은 옅은 색 칠입니다(국공유 하늘 · 일부 국공유 옅은 하늘 · 사유 모래 · 자료 없음 회색).\n" +
                "필지를 고르면 특성 창에 소유 구분 · 공시지가가 보입니다.\n" +
                "출처: VWorld(연속지적 · 토지소유정보)", null);
            // ★★★[JACK 0901] 원지반을 얻는 길(서버 지표면 DHCONTOUR · 수치지도 DXF DHNGII · ★[v113.0] 등고선으로 작성 DHGNDCONTOUR · ★[v105.1.3] 원지반 삭제 DHGROUNDOFF)을 스플릿 하나로 묶었었다.
            // ★★[JACK 1121 «스플릿이 아니라 단추 하나 → 누르면 도킹 팝업 · 그 안에 수치지도 DXF · 서버 · 등고선 단추 · 단추마다 애니메이션으로 설명 · 원지반 삭제는 창 아래 작은 단추»]
            //   단추 하나 → [원지반 가져오기] 도킹창(<see cref="GroundPalette"/> · DHGROUNDPANEL). 창 안 단추는 옛 명령을 그대로 보낸다(명령 · 명령줄 · 튜토리얼 감시 그대로).
            //   창 네 번째 단추 = 새 [측량도 보정하기](DHSURVEYFIX — 원지반이 있을 때만 켜짐).
            //   ★글자 «원지반\n가져오기»는 그대로 — 튜토리얼 빛 테가 이 글자로 단추를 찾는다(TutorialRun).
            var btnGround = MakeButton(
                "원지반\n가져오기", "DHGROUNDPANEL ", "원지반 가져오기 창 — 수치지도 DXF · 서버 · 등고선으로 작성 · 측량도 보정 · 원지반 삭제", "원지반");
            btnGround.ToolTip = MakeTip("원지반 가져오기 (DHGROUNDPANEL)",
                "누르면 오른쪽에 <b>원지반 가져오기 창</b>이 열립니다 — 단추에 마우스를 올리면 그림으로 설명합니다.\n" +
                "**수치지도 DXF 가져오기** — 브이월드에서 내려받은 파일로 만듭니다(사내망 없어도 됨).\n" +
                "**서버에서 가져오기** — 지도에서 범위를 골라 사내 서버에서 받습니다(VPN 필요).\n" +
                "**등고선으로 작성하기** — 도면에 가져온 표고 든 등고선을 골라 만듭니다.\n" +
                "**측량도 보정하기** — 만든 원지반(백판) 위에 측량도를 얹어 그 범위만 측량 자료로 바꿉니다.\n\n" +
                "결과는 같은 '원지반' 지표면입니다 — 이후 공정은 똑같습니다.\n" +
                "**원지반 삭제**는 창 아래 작은 단추입니다.", null);

            var pExport = new RibbonPanelSource { Title = "내보내기" };
            // ★★★[v107 · JACK 1027 «인프라웍스 내보내기기능을 3D 웹뷰 기능으로 업그레이드»] INFRA WORKS → 3D 보기(InfraWorks 파일은 3D 창 [저장] 안에서)
            var btnInfra = MakeButton(
                "3D\n보기", "DH3D ", "3D 보기 — 정지 결과(지형 · 위성 · 옹벽 무늬 · 사면 · 소단 · 토공량)를 Civil 안 3D 창으로. 창 [저장]에서 3D 파일 · InfraWorks 파일. DHGRADE 후 사용", "3d");

            // ★★★[JACK 0901 "수치지도를 불러 버리면 계획지역보다 너무 클 수 있어서"]
            //   도엽 한 장이 2×3km인데 현장은 200m다 — 삼각형 수만 개가 계산을 매번 따라다닌다.
            // ★[JACK 0901] 위성지도 켜기·끄기를 <b>한 자리</b>로 — 나란히 두면 자리만 먹는다.
            var splitMap = new RibbonSplitButton
            {
                Text = "위성지도\n삽입",
                ShowText = true,
                ShowImage = true,
                LargeImage = MakeGlyph("위성지도"),
                Image = MakeGlyph("위성지도"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("위성지도 삽입",
                    "**위성지도 추가** — 두 점을 찍으면 그 범위의 위성사진을 도면 좌표계에 맞춰 깝니다.\n" +
                    "**지도끄기** — 깔아 둔 위성사진을 한 번에 모두 제거합니다.\n" +
                    "아래 화살표를 눌러 고릅니다.", null),
            };
            splitMap.Items.Add(btnMap);
            splitMap.Items.Add(btnMapOff);
            splitMap.Current = btnMap;

            // ★★★[JACK 0902 <i>"지적도도 위성지도 삽입처럼 스플릿버튼으로 지적도라고 만들고
            //   안에 지적도 삽입버튼하고 지적도삭제 버튼 만들어줘"</i>]
            //   위성지도와 <b>같은 모양</b>으로 묶는다 — 넣는 자리와 빼는 자리를 한 단추에.
            var btnParcelOff = MakeButton(
                "지적도\n삭제", "DHPARCELOFF ", "가져온 지적도(필지 경계·지번)를 레이어 통째로 지웁니다", "지적삭제");   // ★[JACK 1123] 필지 + 빨강 ×(삽입과 겹치지 않게)
            btnParcelOff.ToolTip = MakeTip("지적도 삭제 (DHPARCELOFF)",
                "[지적도 삽입]으로 가져온 것을 <b>레이어 통째로</b> 지웁니다 — 필지 경계와 지번 글씨.\n" +
                "· 레이어 자체는 남겨 다음에 다시 씁니다.\n" +
                "· [전체 초기화]는 <b>가져온 자료까지 함께</b> 지웁니다 — 지적도만 따로 버리고 싶을 때 쓰는 단추입니다.", null);

            var splitParcel = new RibbonSplitButton
            {
                Text = "지적도",
                ShowText = true,
                ShowImage = true,
                LargeImage = MakeGlyph("지적"),
                Image = MakeGlyph("지적"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("지적도",
                    "**지적도 삽입** — 두 점으로 범위를 찍으면 그 범위 필지 경계와 지번을 가져옵니다.\n" +
                    "**지적도 삭제** — 가져온 지적도를 레이어 통째로 지웁니다.\n" +
                    "아래 화살표를 눌러 고릅니다.", null),
            };
            splitParcel.Items.Add(btnParcel);
            splitParcel.Items.Add(btnParcelOff);
            splitParcel.Current = btnParcel;

            var btnCrop = MakeButton(
                "원지형\n자르기", "DHCROP ", "드래그로 박스를 그리면 그 안의 지형만 남기고 나머지는 지웁니다", "자르기");
            btnCrop.ToolTip = MakeTip("원지형 자르기 (DHCROP)",
                "드래그로 <b>남길 범위</b>를 그리면 그 안의 지형만 남습니다.\n\n" +
                "수치지도 도엽은 한 장이 2×3km라 현장보다 훨씬 넓습니다 —\n" +
                "잘라 두면 종단·횡단·수량이 눈에 띄게 빨라집니다.\n\n" +
                "· <b>먼저 잘라 보고, 쓸 만한지 확인한 뒤에</b> 원본을 지웁니다 —\n" +
                "  범위가 지형 밖이면 아무것도 지우지 않습니다.\n" +
                "· 범위 밖에 통째로 있는 원본 등고선·표고점도 같이 정리합니다.", null);

            // ★[v111.10 · JACK 1103 «리본 [초기화]는 없애지 않고 전체 초기화로»] 하는 일은 그대로 — 계획지표면 · 진입도로만 지우는 단추는 각 창 맨 끝(주황)
            var btnReset = MakeButton(
                "전체\n초기화", "DHRESET ", "정지면 생성 전(원지반+계획폴리곤) 상태로 초기화 — DH가 만든 지표면·선을 모두 삭제", "초기화");
            btnReset.ToolTip = MakeTip("전체 초기화 (DHRESET)",
                "정지 지표면(정지면_DH 등)과 사면선·소단선·노리선·옹벽선, 진입도로, 가져온 지적도 등\n" +
                "DH가 만든 객체를 모두 지워 '정지면 생성 전' 상태로 되돌립니다.\n" +
                "원지반과 계획폴리곤은 그대로 유지 — 부지를 바꿔 다시 검토할 때 사용.\n" +
                "· 계획지표면만 · 진입도로만 지우려면 각 창 맨 끝 [계획지표면 초기화] · [진입도로 초기화].", null);

            // ★★★[JACK 0901 UI 재배치] <b>일하는 순서대로</b> 늘어놓는다 —
            //   정지옵션 → 원지반 가져오기 → 계획부지 생성 → 사면 수정 → 보기.
            //   단추를 만드는 자리와 <b>늘어놓는 자리를 갈랐다</b>: 순서를 바꿀 때
            //   설명문 수십 줄을 통째로 옮기지 않아도 여기 한 곳만 고치면 된다.
            // ★★★[계획 8단계 · JACK 지시 3] <b>[사면 수정] 스플릿은 없앴다.</b>
            //   기능은 <b>도킹창 안</b>으로 갔다 — 정지는 [정지 창] §5, 터파기는 [터파기 창] §4.
            //   ★<c>btnWall</c>/<c>btnSlope</c>는 <b>만들기만 하고 안 쓴다</b> — 명령
            //     <c>DHWALL</c>/<c>DHSLOPE</c>는 그대로 살아 있고(도킹창 단추가 그것을 부른다)
            //     타이핑으로도 된다. 여기 두 개는 <b>리본 단추 객체</b>일 뿐이라 아무도 안 본다.
            //     지우지 않는 이유는 툴팁 문구가 나중에 다시 쓰일 수 있어서다.

            // ★★[v111.6 · JACK 1102] 옛 [종단] 스플릿(지층 · 종단 생성 · 측점 셋)을 풀었다 — [종단도]는 단추 하나로 · 측점 셋은 [측점] 스플릿 · 지층은 [공통]
            // ★★[v113.3 · JACK 1105 «계획지표면의 종단도는 스플릿 버튼으로 만들고 그 안에 종단도 생성이랑 지금의 측점 스플릿 버튼을 넣어»] [종단도] 스플릿 = 종단도 생성 · 측점 넷
            //   (스플릿 안에 스플릿은 못 넣는다 — 측점 스플릿의 항목을 그대로 이 스플릿에 · 머리 = [종단도 생성])
            var splitStn = new RibbonSplitButton
            {
                Text = "종단도",
                ShowText = true,
                ShowImage = true,
                LargeImage = MakeGlyph("종단"),   // ★스플릿 버튼은 자기 이미지를 따로 줘야 한다(JACK 0824 교훈)
                Image = MakeGlyph("종단"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("계획지표면 종단도",
                    "**종단도 생성** — 노선을 그려 계획지표면 종단도를 만듭니다.\n" +
                    "**측점 추가** — 밸브실처럼 원하는 자리에 측점을 더합니다.\n" +
                    "**전/후 측점** — 횡단만 (전)(후) 두 장으로.\n" +
                    "**측점 삭제** — 찍은 자리의 수동 측점을 지웁니다(횡단도 같이).\n" +
                    "아래 화살표를 눌러 고릅니다.", null),
            };
            // ★★[v113.1 · JACK 1104 «종단 방향 변경»] 계획지표면 종단 시점 ↔ 종점 — 계획부지 정지 창에는 종단 단추가 없어(v111.10 리본으로) 측점 묶음에
            var btnRev = MakeButton(
                "시점↔\n종점", "DHPROFILEREV ", "계획지표면 종단의 시점과 종점을 바꿉니다 — 모양 그대로 · 측점 0이 반대쪽 끝 · 다시 누르면 처음으로", "측점추가");
            btnRev.ToolTip = MakeTip("시점↔종점 바꾸기 (DHPROFILEREV)",
                "**계획지표면** 종단의 방향을 뒤집습니다 — 노선 모양 그대로, 측점 No.0이 반대쪽 끝에서 시작합니다.\n" +
                "수동 측점 · 지운 측점은 같은 자리로 옮겨지고, 종단도 · 횡단도를 그 자리에 다시 그립니다.\n" +
                "다시 누르면 처음 방향으로 돌아옵니다.", null);
            splitStn.Items.Add(btnProf);
            splitStn.Items.Add(btnStn);
            splitStn.Items.Add(btnStnFb);
            splitStn.Items.Add(btnStnDel);
            splitStn.Items.Add(btnRev);
            splitStn.Current = btnProf;

            // ★★[v111.6 · JACK 1102 «진입도로 도킹창에 따로 종단 · 횡단 단추가 있어 통일이 안 된다»] [진입도로] 패널 — 창 · 종단도 · 횡단도(도킹창 ■ 도면과 같은 이름 · 같은 명령)
            //   열린 진입도로가 없으면 명령이 «열린 진입도로가 없습니다»로 물러난다 — 리본에서는 끄지 않는다(도로는 도면이 아니라 세션에 열린다)
            var btnRoadPanel = MakeButton(
                "진입도로\n창", "DHROADPANEL ", "열린 진입도로의 도킹창을 엽니다 — 횡단 · 사면 · 종단 · 옹벽 값과 결과", "설정");
            btnRoadPanel.ToolTip = MakeTip("진입도로 창 (DHROADPANEL)",
                "오른쪽에 **진입도로 도킹창**이 열립니다 — 지금 열린 진입도로의 값 · 결과 · 도면.\n" +
                "열린 도로가 없으면 창에 «열린 도로 없음»이 뜹니다 — [진입도로 생성]으로 도로부터 만드세요.", null);
            var btnRoadSheet = MakeButton(
                "종단도", "DHROADSHEET ", "진입도로 종단도 — 열린 진입도로의 종단도(도곽 · 밴드)를 지우고 새로 그립니다", "종단");
            btnRoadSheet.ToolTip = MakeTip("진입도로 종단도 (DHROADSHEET)",
                "**지금 열린 진입도로**의 종단도입니다 — 계획지표면 종단도는 [계획지표면] 패널에 있습니다.\n" +
                "지금 종단 · 축척으로 종단도(도곽 · 밴드)를 지우고 새로 그립니다.\n" +
                "놓을 자리를 찍습니다(Enter = 지난 자리 · Esc = 그만).", null);
            var btnRoadXsec = MakeButton(
                "횡단도", "DHROADXSEC ", "진입도로 횡단도 — 열린 진입도로의 종단도 측점마다 횡단면도를 그립니다", "횡단");
            btnRoadXsec.ToolTip = MakeTip("진입도로 횡단도 (DHROADXSEC)",
                "**지금 열린 진입도로**의 횡단도입니다 — 계획지표면 횡단도는 [계획지표면] 패널에 있습니다.\n" +
                "종단도 측점마다 횡단면도(도곽 · 밴드 · 토량표)를 그립니다.\n" +
                "진입도로 [종단도]와 진입도로 지표면이 먼저 있어야 합니다.\n" +
                "놓을 자리를 찍습니다(Enter = 지난 자리 · Esc = 그만).", null);

            // ★★[JACK 1112 «종단도 · 횡단도 단추를 종횡단도 하나로 — 누르면 도킹창 · 1.종단도 2.횡단도 · 노리선 단추는 없애»]
            //   옛 단추(btnProf · btnStn · btnStnFb · btnStnDel · btnRev · btnXsec · btnRoadSheet · btnRoadXsec)는 <b>만들어만 두고 안 얹는다</b> — 명령은 그대로 살아 있고
            //   종횡단도 창 안 단추가 같은 명령을 부른다. 노리선 단추(btnNori)도 리본에서만 뺐다(DHNORI 명령은 남음).
            var btnSecSite = MakeButton(
                "종횡단도", "DHSECPANEL ", "계획지표면 종단도 · 횡단도 창 — 열고 닫기", "종단");
            btnSecSite.ToolTip = MakeTip("계획지표면 종횡단도 (DHSECPANEL)",
                "오른쪽에 **종횡단도 창**이 열립니다(다시 누르면 닫힘).\n" +
                "1. 종단도 — 종단도 · 측점 추가 · 전후 측점 추가 · 측점 지우기 · 시점↔종점\n" +
                "2. 횡단도 — 횡단도 그리기", null);
            var btnSecRoad = MakeButton(
                "종횡단도", "DHROADSECPANEL ", "진입도로 종단도 · 횡단도 창 — 열고 닫기", "횡단");
            btnSecRoad.ToolTip = MakeTip("진입도로 종횡단도 (DHROADSECPANEL)",
                "오른쪽에 **진입도로 종횡단도 창**이 열립니다(다시 누르면 닫힘).\n" +
                "1. 종단도 · 2. 횡단도 — 열린 진입도로 기준", null);

            // ── 무엇이 있어야 눌 수 있나(JACK 0901) ───────────────────────────
            //   여기 한 곳만 보면 <b>일하는 순서</b>가 그대로 읽힌다.
            _needGround.Clear(); _needPlan.Clear(); _all.Clear(); _needRoad.Clear(); _needAny.Clear();
            _needGround.Add(btnCrop);        // 원지형 자르기 — 자를 지형이 있어야
            _needGround.Add(btnStrata);      // 지층 구성 — 지반고를 원지반에서 읽는다
            //   ※[계획부지 생성] 스플릿은 <b>안 끈다</b> — 통째로 끄면 그 안의
            //     [계획부지 정지]까지 못 눌러 아무것도 시작할 수 없다.
            //   ★[JACK 0910] 안의 [구조물 터파기]도 <b>이제 안 끈다</b> — 그것은 실행 단추가 아니라
            //     <b>창을 여는 문</b>이 되었다(아래 참조). 옛 주석("안의 [구조물 터파기]만 끈다")은 지웠다.
            // ★★★[JACK 0910] <b>btnExc를 잠금 목록에서 뺐다.</b>
            //   이 단추는 이제 <b>터파기 창을 여는 문</b>이지 실행 단추가 아니다.
            //   창은 <b>계획면이 없을 때를 위해</b> 만든 화면이라(8단계 검토 높음1) 잠그면
            //   ①계획면이 없을 때만 뜨는 안내문을 영영 못 보고 ②[가시설 변환]은 이 창에만 있어
            //   통째로 손이 안 닿는다. <b>실행을 막는 관문은 창 안에 그대로 있다</b> —
            //   `ExcavPanel`이 계획지표면 라디오를 잠그고, `DoExcav`가 만들 때 다시 가린다.
            // ★[8단계] 사면 수정 스플릿은 리본에서 빠졌다 — 대신 <b>터파기 창</b>이 목표면을 탄다.
            // ★★★[8단계 검토 · 높음1] <b>터파기 창은 잠그지 않는다.</b>
            //   내가 붙였던 주석("계획면이 있어야 기준면을 고를 수 있다")은 <b>사실과 반대</b>였다 —
            //   이 창은 <b>계획면이 없을 때를 위해</b> 만든 화면이다:
            //     · 창은 이미 제 안에서 잠근다(<c>_basePlan.IsEnabled = hasPlan</c>, 원지반 라디오는 늘 켜짐)
            //     · 계획면이 없을 때만 뜨는 안내문이 창에 따로 쓰여 있다 — 잠그면 <b>영영 못 본다</b>
            //     · 7단계 [가시설 변환]은 <b>리본에 없고 이 창에만</b> 있다 — 잠그면 통째로 손이 안 닿는다
            //   ★JACK 지시 6("정지가 끝나면 터파기 활성화")은 <b>[구조물 터파기] 실행</b> 단추 얘기였다.
            //     ★[JACK 0910] 그 단추가 <b>창을 여는 문</b>이 되면서 잠글 자리가 없어졌다 —
            //     실행을 막는 관문은 <c>ExcavPanel</c>(계획지표면 라디오)과 <c>DoExcav</c>에 그대로 있다.
            //   ※btnWall/btnSlope는 리본에 안 얹히므로 잠금 목록에서도 뺀다 — 헛돈다.
            _needPlan.Add(btnSecSite);       // ★[JACK 1112] 종횡단도 — 계획지표면이 있어야(옛 종단도 · 횡단도 단추와 같은 규칙)
            //   ★[v111.6 · JACK 1102] 진입도로 단추(창 · 종단도 · 횡단도)는 어느 목록에도 안 넣는다 — 열린 도로가 없으면 명령이 물러난다
            //   ★[JACK 1124 «진입도로의 종횡단도도 진입도로 생성 전엔 비활성»] 단 [종횡단도](진입도로)는 도면에 진입도로가 하나라도 있어야 켬
            _needRoad.Add(btnSecRoad);

            // ★[계획 §4] 찍는 중에 한꺼번에 잠글 목록 — <b>둘의 합집합</b>이면 충분하다.
            //   (여기 없는 항목은 찍기를 죽여도 사용자가 곧 알아차리는 것들이다.)
            _all.AddRange(_needGround); _all.AddRange(_needPlan); _all.AddRange(_needRoad);
            // ★★[검토 0910 · 보통3] <b>창 여는 단추도 찍는 중에는 잠근다.</b>
            //   리본 단추는 <c>^C^C</c>를 앞세워 보내므로(<see cref="RelayCommand"/>),
            //   찍는 도중에 눌리면 <b>그 찍기가 죽는다</b>. 계획면 잠금(<c>_needPlan</c>)에서 뺀 것과
            //   <b>다른 이야기</b>다 — 그것은 "계획면이 없어도 열려야 한다"는 뜻이었다.
            //   ★그리고 <b>켜는 목록에도</b> 넣는다 — 안 넣으면 한 번 꺼진 뒤 못 살아난다(0910 실측).
            _always.Clear();
            _always.Add(btnExc);
            _always.Add(btnPlan);
            _always.Add(btnWallSet);   // ★[JACK 1124] 창 여는 단추 — 찍는 중엔 잠그고 끝나면 다시 켬(위 btnExc · btnPlan과 같음)
            _all.AddRange(_always);

            // ── 패널 늘어놓기 ─────────────────────────────────────────────────
            // ★★[v111.7 · JACK 1102 «원지반 작성 패널을 맨 앞에»] 원지반 작성 · 계획지표면 · 진입도로 · 공통 · 내보내기 · 기타 —
            //   [원지반 가져오기] 스플릿을 [공통]에서 새 첫 패널로(켜고 끄는 목록에는 원래 없음 — 늘 켜짐 그대로)
            var pGround = new RibbonPanelSource { Title = "원지반 작성" };
            tab.Panels.Add(new RibbonPanel { Source = pGround });
            pGround.Items.Add(Spacer());
            pGround.Items.Add(btnGround);
            pGround.Items.Add(Spacer());

            tab.Panels.Add(new RibbonPanel { Source = pGrade });
            pGrade.Items.Add(Spacer());
            // ★★[JACK 0910] <b>[정지 창]·[터파기 창] 단추는 리본에서 뺐다.</b>
            //   같은 창을 여는 문이 <b>둘씩</b>이 되기 때문이다 —
            //   이제 [계획부지 생성] 스플릿의 두 항목이 각각 그 창을 연다.
            //   ★<c>btnSet</c>/<c>btnExcPanel</c> 객체는 <b>만들어만 두고 안 얹는다</b>
            //     (btnWall/btnSlope와 같은 처리 — 툴팁 문구가 나중에 다시 쓰일 수 있다).
            //     명령 <c>DHGRADEPANEL</c>·<c>DHEXCAVPANEL</c>은 타이핑으로도 그대로 된다.
            // ★★[v111.6 · JACK 1102] [계획지표면] = 계획부지 생성 · 종단도 · 횡단도 · 측점 · 보기 (원지반 가져오기는 ★[v111.7] 새 첫 패널 [원지반 작성]으로)
            pGrade.Items.Add(splitSurf);
            pGrade.Items.Add(Spacer());
            // ★★[v113.3 · JACK 1105] [종단도] 스플릿(종단도 생성 · 측점 넷) — 옛 [종단도] 단추 · [측점] 스플릿 자리를 하나로
            pGrade.Items.Add(btnSecSite);
            pGrade.Items.Add(Spacer());
            // ★★[v110 · JACK 1028 «진입도로 — 인프라웍스처럼»] 노선(폴리선 · Civil 노선) → 종단 초안 → 실시간 미리보기 + 도킹창
            // ★★[v110.2 · JACK 1029 «진입도로 버튼은 스플릿버튼 — 첫째 경로 그리기(직접 눌러 그리면 선형) · 둘째 지금처럼 폴리선 선택»]
            var btnRoadDraw = MakeButton("경로\n그리기", "DHROADDRAW ", "점을 차례로 찍고 Enter — 꺾인 곳은 곡선으로 노선이 되고 종단 · 사면 · 토공량을 바로 봅니다", "노리선");
            btnRoadDraw.ToolTip = MakeTip("경로 그리기 (DHROADDRAW)",
                "도면에 꺾인 점을 차례로 찍고 Enter — 꺾인 곳은 도킹창 «곡선 반경»으로 곡선이 됩니다.\n" +
                "· U = 마지막 점 빼기 · Esc = 그만\n" +
                "· 끝나면 노선 · 종단도 · 사면 미리보기 · 도킹창", null);
            var btnRoad = MakeButton("폴리선\n선택", "DHROAD ", "진입도로 — 폴리선(또는 Civil 노선)을 고르면 종단 · 사면 · 토공량을 바로 봅니다", "노리선");
            btnRoad.ToolTip = MakeTip("폴리선 선택 (DHROAD)",
                "폴리선(또는 Civil 노선)을 고르면 노선 · 종단도를 만들고 사면 · 옹벽 · 토공량을 바로 보여 줍니다.\n" +
                "· 종단뷰에서 계획 종단 PVI를 옮기거나 노선 · 창 값을 바꾸면 바로 다시 계산\n" +
                "· 빨강 = 옹벽 · 사면 충돌 · 회색 = 사면선 · 소단선", null);
            var splitRoad = new RibbonSplitButton
            {
                Text = "진입도로",
                ShowText = true,
                ShowImage = true,
                LargeImage = MakeGlyph("노리선"),
                Image = MakeGlyph("노리선"),
                Size = RibbonItemSize.Large,
                Orientation = System.Windows.Controls.Orientation.Vertical,
                IsSplit = true,
                IsSynchronizedWithCurrentItem = false,
                ListStyle = RibbonSplitButtonListStyle.List,
                ToolTip = MakeTip("진입도로",
                    "**경로 그리기** — 점을 찍어 노선을 그립니다.\n" +
                    "**폴리선 선택** — 그려 둔 폴리선(또는 Civil 노선)을 고릅니다.\n" +
                    "아래 화살표를 눌러 고릅니다.", null),
            };
            splitRoad.Items.Add(btnRoadDraw);
            splitRoad.Items.Add(btnRoad);
            splitRoad.Current = btnRoadDraw;
            // ★★[v113.3 · JACK 1105 «스플릿으로 하지 말고 그냥 진입도로 생성 — 누르면 진입도로 창이 뜨고 창에 도로 그리기랑 폴리선 선택 · 별도 팝업 말고 · 기존 진입도로 창 버튼은 없애»]
            //   리본에는 단추 하나(스플릿 · [진입도로 창]은 만들어만 두고 안 얹음 — 명령 DHROADDRAW · DHROAD · DHROADPANEL은 그대로 산다)
            var btnRoadNew = MakeButton("진입도로\n생성", "DHROADNEW ", "진입도로 창을 엽니다 — 도로 설정을 정하고 [진입도로 생성](경로 그리기 / 폴리선 선택)으로 만듭니다", "진입도로");   // ★[JACK 1123] 원근 도로 + ★
            btnRoadNew.ToolTip = MakeTip("진입도로 생성 (DHROADNEW)",
                "**진입도로 창**이 열립니다.\n" +
                "창 «진입도로 생성» 탭에서 도로 설정(곡선 반경 · 횡단 · 포장 · 사면)을 정한 뒤\n" +
                "[진입도로 생성] — **경로 그리기**(점을 찍어 노선) 또는 **폴리선 선택**(그려 둔 폴리선 · Civil 노선)으로 만듭니다.\n" +
                "· 처음 값은 이 도면에서 마지막에 만든 도로의 값입니다", null);
            // ★★[계획 8단계 · JACK 지시 3 "UI에서 사면수정버튼은 없애고"]
            //   사면 수정은 <b>도킹창 안</b>으로 들어갔다 — 정지는 [정지 창], 터파기는 [터파기 창].
            //   ★명령(DHWALL/DHSLOPE)은 <b>그대로 산다</b> — 손에 익은 사람이 있고,
            //     도킹창의 단추도 결국 그 명령을 부른다. 리본에서만 뺀다.
            pGrade.Items.Add(splitView);
            pGrade.Items.Add(Spacer());
            // ★★[배수지 U형 측구 1단계] 부지 배수 — 강우 · 측구 선 · 규격 · 수리검토 · 3D 모델
            var btnUDitch = MakeButton("U형\n측구", "DHUDITCH ", "측구 선을 따라 U형 측구 — 강우 · 규격 · 바닥고 · 수리검토 · 3D 모델", "U형측구");
            btnUDitch.ToolTip = MakeTip("U형 측구 (DHUDITCH)",
                "오른쪽에 **U형 측구 도킹창**이 열립니다(단추에 마우스 → 그림 설명).\n" +
                "· 측구 선(고르기 · 그리기 · 도면에서 보기) · 규격 · 덮개 · 바닥고 · 지표면 맞춤\n" +
                "· 집수면적(칸 · [면적 고르기]) · 강우(수동 · CSV) · [추천 규격 적용]\n" +
                "· [측구 생성] = 평면 U 선(선종류 DH_U측구) · 3D 보기 실제 모양 · 지표면 안 바꿈 · 보고서(도면 옆 _U형측구.txt)\n" +
                "· 수리검토는 모델과 따로 — 부족 = 빨강 · 주의 = 노랑", null);
            pGrade.Items.Add(btnUDitch);
            pGrade.Items.Add(Spacer());

            // ★★[v111.6 · JACK 1102] [진입도로] = 노선 고르기 · 창 · 종단도 · 횡단도
            tab.Panels.Add(new RibbonPanel { Source = pRoad });
            pRoad.Items.Add(Spacer());
            pRoad.Items.Add(btnRoadNew);
            pRoad.Items.Add(Spacer());
            pRoad.Items.Add(btnSecRoad);
            pRoad.Items.Add(Spacer());

            // ★★[v111.6 · JACK 1102] [공통] = 둘이 함께 쓰는 것 — 도면설정 · 노리선 · 지층 · ★[v111.7] 원지반 가져오기는 [원지반 작성]으로
            // ★★[JACK 1123 «위성지도 삽입은 기타로 · 구조물은 공통으로»] 공통설정 · 지층 구성 · 구조물 · 대안 (위성지도 삽입 → [기타] 지적도 옆)
            //   [구조물] = 스플릿 대신 단추 하나 → [구조물] 도킹창(<see cref="StructPalette"/> · DHSTRUCTPANEL). 창 안 단추는 옛 명령(DHSTRUCT · DHSTRUCTBOX · DHSTRUCTPTS · DHSTRUCTOFF)을 그대로 보낸다.
            var btnStruct = MakeButton("구조물", "DHSTRUCTPANEL ", "구조물 창 — 불러오기 · 박스 구조물 배치 · 좌표계 내보내기 · Revit 애드인 설치 · 지우기", "구조물");
            btnStruct.ToolTip = MakeTip("구조물 (DHSTRUCTPANEL)",
                "누르면 오른쪽에 <b>구조물 창</b>이 열립니다 — 단추에 마우스를 올리면 그림으로 설명합니다.\n" +
                "**구조물 불러오기** — Revit 3D DWG · IFC(공유 좌표)를 붙여 평면 · 종단 · 횡단에 자른 면을 넣습니다.\n" +
                "**박스 구조물 배치** — Revit 모델 없이 평면 외곽 × 높이로 직접(같은 수량 · 그림).\n" +
                "**좌표계 내보내기** — 구조물 배치 경계의 기준점 두 곳 + 땅 범위를 파일로 → Revit 애드인이 그 파일 기준으로 모델 좌표를 맞춥니다.\n" +
                "**Revit 애드인 설치** — 그 Revit 애드인(DH 좌표)을 이 PC Revit 2026에 설치합니다.\n" +
                "**구조물 지우기** — 그린 것 · xref · 기록을 지웁니다(원본 파일은 그대로).", null);
            tab.Panels.Add(new RibbonPanel { Source = pCommon });
            pCommon.Items.Add(Spacer());
            pCommon.Items.Add(btnSheetSet);
            pCommon.Items.Add(Spacer());
            pCommon.Items.Add(btnStrata);
            pCommon.Items.Add(Spacer());
            pCommon.Items.Add(btnStruct);
            pCommon.Items.Add(Spacer());
            pCommon.Items.Add(btnWallSet);
            pCommon.Items.Add(Spacer());
            // ★★[v112.1 · JACK 1104 «대안 저장»] 지금 설계를 도면 사본으로 · 대안끼리 수량표
            var btnAlt = MakeButton("대안", "DHALT ", "지금 설계(계획지표면 + 진입도로)를 도면 사본으로 저장하고 대안끼리 수량을 견줍니다", "대안");
            btnAlt.ToolTip = MakeTip("대안 (DHALT)",
                "지금 설계를 **도면 사본**으로 저장합니다(도면 옆 «도면이름_대안» 폴더).\n\n" +
                "· 대안마다 절토 · 성토 · 순토량 · 옹벽 길이 · 사면 넓이 · 도로 길이 · 메모\n" +
                "· [열기] = 그 사본을 엽니다\n" +
                "· 저장할 때 도면에 바뀐 것이 있으면 도면도 저장합니다", null);
            pCommon.Items.Add(btnAlt);
            pCommon.Items.Add(Spacer());

            tab.Panels.Add(new RibbonPanel { Source = pExport });
            // ★★★[v112.0 · 계획_도면화.md 4.10 · JACK 1103 «도면화 단추 새로»] «내보내기» 맨 앞 — 도킹창 «도면화»(표제란 값 → [작성하기])
            var btnBook = MakeButton("도면생성", "DHSHEETBOOK ", "모형의 종단도 · 횡단도로 배치탭(도곽 · 표제란)을 만듭니다", "도면화");
            btnBook.ToolTip = MakeTip("도면생성 (DHSHEETBOOK)",
                "모형의 종단도 · 횡단도로 **배치탭(도곽 · 표제란)**을 만듭니다.\n\n" +
                "· 탭 = 전체 계획평면도 · 부지 종단면도 · 부지 횡단면도 · 진입도로 종단면도 · 진입도로 횡단면도\n" +
                "· 장마다 페이지 설정(A1 · A3 맞춤)\n" +
                "· 도곽 고르기 · 추가 = 창 안 ■ 도곽", null);
            pExport.Items.Add(Spacer());
            pExport.Items.Add(btnBook);
            pExport.Items.Add(Spacer());
            // ★[수량산출서 · JACK 1116] 토공 수량산출서(엑셀) — 도면화 옆
            var btnQty = MakeButton("수량\n산출서", "DHQTYXLSX ", "토공 수량산출서(엑셀) — 토공집계표 · 시설 토적표 · 수로관 · 임목폐기물", "수량산출");   // ★[JACK 1123] 표 종이 + Σ([도면생성]과 겹치지 않게)
            btnQty.ToolTip = MakeTip("수량산출서 (DHQTYXLSX)",
                "마지막 [횡단도] 수량 · U형 측구 · 벌개제근으로 **토공 수량산출서(엑셀)**를 만듭니다.\n\n" +
                "· 시트 = 토공집계표 · 1)시설 토적표 · 수로관산근 · 임목폐기물 둘\n" +
                "· 터파기 구분 H(기본 4.5 m)는 횡단 수량표와 같은 값\n" +
                "· 도면 옆 «도면이름_토공수량산출서.xlsx»", null);
            pExport.Items.Add(btnQty);
            pExport.Items.Add(Spacer());
            // ★[JACK 1124 «도면생성 · 수량산출서도 계획부지든 진입도로든 하나도 안 한 처음 상태는 비활성»] 계획지표면 또는 진입도로가 있어야 켬 · 찍는 중엔 잠금
            _needAny.Add(btnBook); _needAny.Add(btnQty);
            _all.Add(btnBook); _all.Add(btnQty);
            pExport.Items.Add(btnInfra);
            pExport.Items.Add(Spacer());

            tab.Panels.Add(new RibbonPanel { Source = pMisc });
            pMisc.Items.Add(Spacer());
            // ★[튜토리얼 · JACK 1117 «게임처럼 따라 하기 · 리본 단추로만 시작»] 새 빈 도면 → 원지반 가져오기 → 계획부지 생성
            var btnTut = MakeButton("튜토리얼", "DHTUTORIAL ", "단원 고르기 → 원지반 가져오기 · 계획부지 생성 · 진입도로 생성 · 도면화 따라 하기", "튜토리얼");   // ★[JACK 1123] 펼친 책 + ▶([계획부지 생성]과 겹치지 않게)
            btnTut.ToolTip = MakeTip("튜토리얼 (DHTUTORIAL)",
                "**단원 고르기** → 1 원지반 가져오기 · 2 계획부지 생성 · 3 진입도로 생성 · 4 도면화\n" +
                "늘 새 도면 · 자료 사본에서 — 지금 도면은 그대로\n" +
                "· 누를 곳만 밝게 · 하면 다음 단계로 · [그만두기]로 끝", null);
            pMisc.Items.Add(btnCrop);
            pMisc.Items.Add(Spacer());
            pMisc.Items.Add(splitParcel);
            pMisc.Items.Add(Spacer());
            // ★★[JACK 1123 «위성지도 삽입 단추를 기타로 · 구조물은 공통으로»] [위성지도 삽입] 스플릿 = 지적도 옆(둘 다 VWorld에서 받아 깔기) · 옛 [구조물] 스플릿 자리
            //   ★[v115 · JACK 1105]부터 여기 있던 [구조물] 스플릿(불러오기 · 박스 배치 · 좌표계 내보내기 · 지우기)은 [공통]의 단추 하나 + 도킹창으로
            pMisc.Items.Add(splitMap);
            pMisc.Items.Add(Spacer());
            // ★★[v117.44 · JACK 1126 «기타 카테고리에 로드뷰 · 위치를 찍으면 그 위에 작은 팝업 · 그 자리 로드뷰»] 지도 단추 옆(셋 다 바깥 지도 자료)
            var btnRoadview = MakeButton("로드뷰", "DHROADVIEW ", "도면에서 위치를 찍으면 그 자리 위 작은 창에 로드뷰", "로드뷰");
            btnRoadview.ToolTip = MakeTip("로드뷰 (DHROADVIEW)",
                "도면에서 **위치를 찍으면** 그 자리 위 작은 창에 카카오 로드뷰\n" +
                "· 계속 찍기 — 찍을 때마다 창이 따라옴 · **Esc** = 끝 + 창 닫기 · Enter = 창 남김\n" +
                "· 창 가장자리 끌어 크기 조절(다음에도 그 크기)\n" +
                "· 창을 끌어 옮기면 그 자리 고정(어디를 찍어도) · 핀 단추로 풀기\n" +
                "· 찍은 점이 화면 밖이면 창 숨김 · 다시 보이면 다시\n" +
                "· 보는 방향 = 도면의 주황 부채꼴(임시 · 창 닫으면 사라짐)\n" +
                "· 카카오 지도 키 = [공통설정] «기타»", null);
            pMisc.Items.Add(btnRoadview);
            pMisc.Items.Add(Spacer());
            pMisc.Items.Add(btnReset);
            pMisc.Items.Add(Spacer());
            // ★[v117.19 · 사내 배포 1123] [정보] — 지금 판 · 지문 · 이번 판 바뀐 점 · 업데이트 확인(새 판이 있으면 주황 점 · «새 판»)
            _btnInfo = MakeButton("정보", "DHABOUT ", "Version · What's New · Check for Updates", "default");
            _btnInfo.ToolTip = MakeTip("정보 (DHABOUT)",
                "**Version** · **What's New**(이번 버전 수정 내용)\n" +
                "**Check for Updates** — 새 버전이 있으면 여기서 설치 파일을 엽니다(Civil 3D를 닫고 설치).\n" +
                "배포 위치가 정해지면 Civil 3D를 켤 때 하루 한 번 저절로 확인합니다.", null);
            MarkUpdate(UpdateUi.RibbonNewer);
            pMisc.Items.Add(_btnInfo);
            pMisc.Items.Add(Spacer());
            // ★[JACK 1124 «튜토리얼 단추를 정보 오른쪽 — 가장 마지막»]
            pMisc.Items.Add(btnTut);
            pMisc.Items.Add(Spacer());
            try { ToneRibbon(tab); } catch { }   // ★[v117.12 · JACK 1112] 칸마다 색 계열 하나(모양 그대로)
            // ★[v117.45.0 · JACK 1203 «DH 설계 — 부지설계 · 관로설계 · 맨 뒤에 홈»] 리본에는 «DH 설계» 하나 — 홈에서 [부지설계]를 눌러야 이 단추들이 보인다
            DhHome.Attach(tab);
        }
        catch
        {
            // 리본 구성 실패해도 명령(DHGRADE/DHGRADESET)은 직접 입력으로 동작
        }
    }

    private static RibbonButton? _btnInfo;

    /// <summary>★[v117.19 · 사내 배포] [정보] 단추에 «새 판» 표시(주 실에서만 — <see cref="UpdateUi"/>가 부른다).</summary>
    internal static void MarkUpdate(bool newer)
    {
        var b = _btnInfo;
        if (b == null) return;
        try
        {
            b.Text = newer ? "정보\n새 판" : "정보";
            b.LargeImage = InfoGlyph(newer);
        }
        catch { }
    }

    /// <summary>[정보] 그림 — 파란 원 + i · 새 판이 있으면 오른쪽 위 주황 점(<see cref="RibbonIcons"/>의 «정보» · «정보+» — 칸 색 안 입힘).</summary>
    private static ImageSource? InfoGlyph(bool dot)
    {
        try { return Bake(RibbonIcons.Get(dot ? "정보+" : "정보"), 32); }
        catch { return null; }
    }

    /// <summary>버튼 사이 빈 여백(선 없는 Spacer) — 리본 버튼이 다닥다닥 붙는 것 방지(JACK 0724).</summary>
    private static RibbonSeparator Spacer() => new() { SeparatorStyle = RibbonSeparatorStyle.Spacer };

    private static RibbonButton MakeButton(string text, string command, string tooltip, string glyph)
    {
        return new RibbonButton
        {
            Text = text,
            ShowText = true,
            ShowImage = true,
            LargeImage = MakeGlyph(glyph),
            Size = RibbonItemSize.Large,
            Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = tooltip,
            CommandHandler = new RelayCommand(command),
            CommandParameter = command,
        };
    }

    /// <summary>버튼 아이콘을 런타임에 그려 각 명령을 직관적으로 구분(PNG 리소스 대신, JACK 요청).
    /// 설정=슬라이더 / 정지면=계단 / 노리선=사면+빗금 / infra=상자+내보내기 화살표.</summary>
    /// <summary>눈 모양 하나 — 보기 계열이 같이 쓴다(가로폭 w, 중심 cx,cy).</summary>
    private static void DrawEye(DrawingContext dc, Pen pen, double cx, double cy, double w)
    {
        var eye = new StreamGeometry();
        using (var g = eye.Open())
        {
            g.BeginFigure(new Point(cx - w, cy), false, false);
            g.QuadraticBezierTo(new Point(cx, cy - w * 0.92), new Point(cx + w, cy), true, false);
            g.QuadraticBezierTo(new Point(cx, cy + w * 0.92), new Point(cx - w, cy), true, false);
        }
        eye.Freeze();
        dc.DrawGeometry(null, pen, eye);
        dc.DrawEllipse(Brushes.Transparent, pen, new Point(cx, cy), w * 0.33, w * 0.33);
    }

    /// <summary>★[v117.10 · JACK 1112 «UI 단추 그림을 전문 프로그램 수준으로» · 고른 스타일 E(아이소메트릭)] 벡터 그림을 비트맵으로 굽는다 —
    /// 리본이 BitmapSource를 기대하는 자리(흐린 단추 · 툴팁)에서도 안전하게 · 2배 해상도(높은 DPI 화면에서 안 흐림 · 크기는 그대로 <paramref name="dip"/>).</summary>
    private static ImageSource? Bake(ImageSource? img, int dip)
    {
        if (img == null) return null;
        try
        {
            const double k = 2;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, dip, dip));
            var rtb = new RenderTargetBitmap((int)(dip * k), (int)(dip * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }

    /// <summary>작은 단추(16) 그림 — 새 그림의 16 단순판 · 없으면 큰 그림.</summary>
    private static ImageSource? MakeGlyphSmall(string kind)
    {
        var img = Bake(RibbonIcons.Get(kind, true) ?? RibbonIcons.Get("default", true), 16);
        if (img != null) { _kindOf.AddOrUpdate(img, new GlyphKey(kind, true)); return img; }
        return MakeGlyph(kind);
    }

    /// <summary>★[v117.12] 구운 그림 → 그 그림의 이름(칸 색으로 다시 구울 때 — <see cref="ToneRibbon"/>).</summary>
    private sealed record GlyphKey(string Kind, bool Small);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, GlyphKey> _kindOf = new();

    /// <summary>★[v117.12 · JACK 1112 «카테고리별로 모양은 유지 · 색상을 공통된 느낌으로 구분감»] 리본 칸마다 그 칸 색으로 단추 그림을 다시 굽는다(<see cref="RibbonTone"/>) — 못 하면 그 단추는 그대로.</summary>
    private static void ToneRibbon(RibbonTab tab)
    {
        foreach (var panel in tab.Panels)
        {
            double? hue = RibbonTone.HueOf(panel.Source?.Title);
            if (hue == null || panel.Source == null) continue;
            foreach (var it in panel.Source.Items) ToneItem(it, hue.Value);
        }
    }

    private static void ToneItem(RibbonItem it, double hue)
    {
        try
        {
            if (it is RibbonButton rb)
            {
                ImageSource? Re(ImageSource? img)
                {
                    if (img == null || !_kindOf.TryGetValue(img, out var k)) return img;
                    // ★[JACK 1123 Civil 느낌 그림] 칸 색은 그림의 강조색만(흙 · 풀 · 종이 · 배지 색은 그대로) — RibbonIcons가 hue로 직접 그린다
                    var src = RibbonIcons.Get(k.Kind, k.Small, hue) ?? RibbonIcons.Get("default", k.Small, hue);
                    return Bake(src, k.Small ? 16 : 32) ?? img;
                }
                rb.LargeImage = Re(rb.LargeImage);
                rb.Image = Re(rb.Image);
            }
            if (it is RibbonListButton lb) foreach (var c in lb.Items) ToneItem(c, hue);
        }
        catch { }
    }

    private static ImageSource? MakeGlyph(string kind)
    {
        // ★[v117.10 · JACK 1112] 새 그림(스타일 E) 먼저 — 모르는 이름은 새 그림의 default · 새 그림이 안 되면(예외) 아래 옛 선 그림
        var neo = Bake(RibbonIcons.Get(kind) ?? RibbonIcons.Get("default"), 32);
        if (neo != null) { _kindOf.AddOrUpdate(neo, new GlyphKey(kind, false)); return neo; }
        try
        {
            const int S = 32;
            Pen P(byte r, byte g, byte b) => new(new SolidColorBrush(Color.FromRgb(r, g, b)), 2.2)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, S, S)); // 투명 배경
                // ★★★[JACK 0901 "UI에 그림들이 좀 중복되는 애들이 많은데 직관적인 UI 그림으로
                //   다시 다 만들어 줘. 중복되지 않게"]
                //
                //   <b>원인: 이름이 13개인데 단추가 23개였다.</b> 없는 이름은 전부 default로 떨어져
                //   다섯 단추가 <b>똑같은 '내보내기 상자'</b>를 달고 있었다. 그림이 이름을 못 따라간 것이다.
                //   이제 <b>단추마다 제 이름</b>을 갖고, 아래 switch가 그 전부를 그린다.
                //
                //   색으로도 갈래를 읽게 한다 —
                //   <b>갈색=땅(원지반) · 초록=계획(정지) · 파랑=보기 · 주황=도면 · 회색=보조</b>
                switch (kind)
                {
                    // ── 부지정지 ─────────────────────────────────────────────
                    case "설정": // 슬라이더 3줄 + 노브 — 값을 정하는 곳
                        var gy = P(0x9e, 0xb0, 0xc4);
                        for (int i = 0; i < 3; i++)
                        {
                            double y = 8 + i * 8;
                            dc.DrawLine(gy, new Point(5, y), new Point(27, y));
                            dc.DrawEllipse(Brushes.White, gy, new Point(9 + i * 7, y), 2.6, 2.6);
                        }
                        break;

                    case "원지반": // 등고선이 감긴 언덕 — 있는 그대로의 땅
                        var gnd = P(0x8d, 0x6e, 0x48);
                        var hill = new StreamGeometry();
                        using (var g = hill.Open())
                        {
                            g.BeginFigure(new Point(3, 27), false, false);
                            g.QuadraticBezierTo(new Point(11, 8), new Point(19, 20), true, false);
                            g.QuadraticBezierTo(new Point(24, 27), new Point(29, 22), true, false);
                        }
                        hill.Freeze();
                        dc.DrawGeometry(null, gnd, hill);
                        dc.DrawLine(P(0xc0, 0xa0, 0x80), new Point(7, 22), new Point(15, 22));
                        dc.DrawLine(P(0xc0, 0xa0, 0x80), new Point(9, 17), new Point(14, 17));
                        break;

                    case "수치지도": // 접힌 도면 한 장 + 그 안의 등고선 — 파일에서 읽는다
                        var dxf = P(0x8d, 0x6e, 0x48);
                        var sheet = new StreamGeometry();
                        using (var g = sheet.Open())
                        {
                            g.BeginFigure(new Point(7, 4), false, true);
                            g.LineTo(new Point(20, 4), true, false);
                            g.LineTo(new Point(25, 9), true, false);
                            g.LineTo(new Point(25, 28), true, false);
                            g.LineTo(new Point(7, 28), true, false);
                        }
                        sheet.Freeze();
                        dc.DrawGeometry(null, dxf, sheet);
                        dc.DrawLine(dxf, new Point(20, 4), new Point(20, 9));   // 접힌 모서리
                        dc.DrawLine(dxf, new Point(20, 9), new Point(25, 9));
                        var thin = P(0xc0, 0xa0, 0x80);
                        dc.DrawLine(thin, new Point(10, 22), new Point(22, 22));
                        dc.DrawLine(thin, new Point(11, 18), new Point(21, 18));
                        dc.DrawLine(thin, new Point(13, 14), new Point(19, 14));
                        break;

                    case "서버지표면": // 구름 + 내려받기 화살표 — 서버에서 받는다
                        var srv = P(0x8d, 0x6e, 0x48);
                        dc.DrawEllipse(null, srv, new Point(12, 12), 6.0, 5.0);
                        dc.DrawEllipse(null, srv, new Point(21, 13), 5.0, 4.2);
                        dc.DrawLine(srv, new Point(16, 18), new Point(16, 28));  // 화살 축
                        dc.DrawLine(srv, new Point(11, 23), new Point(16, 28));  // 화살촉
                        dc.DrawLine(srv, new Point(21, 23), new Point(16, 28));
                        break;

                    case "등고선작성": // ★[v113.0] 겹친 등고선 고리 + 고르기 네모 — 도면에 있는 선으로 만든다
                        var ctr = P(0x8d, 0x6e, 0x48);
                        var ctrThin = P(0xc0, 0xa0, 0x80);
                        dc.DrawEllipse(null, ctr, new Point(14, 15), 11.0, 9.0);
                        dc.DrawEllipse(null, ctrThin, new Point(14, 15), 6.5, 5.0);
                        dc.DrawEllipse(null, ctrThin, new Point(14, 15), 2.2, 1.6);
                        dc.DrawRectangle(Brushes.Transparent, P(0x9e, 0xb0, 0xc4), new Rect(21, 21, 8, 8));
                        break;

                    case "계획부지": // 다듬어진 평지 + 양쪽 사면 — 만들려는 부지
                        var pad = P(0x3f, 0xa8, 0x5e);
                        dc.DrawLine(pad, new Point(9, 16), new Point(23, 16));   // 평지
                        dc.DrawLine(pad, new Point(3, 26), new Point(9, 16));    // 왼쪽 사면
                        dc.DrawLine(pad, new Point(23, 16), new Point(29, 26));  // 오른쪽 사면
                        dc.DrawLine(P(0xb8, 0xd8, 0xc0), new Point(2, 26), new Point(30, 26)); // 지반선
                        break;

                    case "정지면": // 계단(초록) — 절성토 계단 정지면
                        var gr = P(0x6a, 0xc8, 0x7a);
                        var st = new[] { new Point(4, 27), new Point(4, 21), new Point(12, 21),
                            new Point(12, 15), new Point(20, 15), new Point(20, 9), new Point(28, 9) };
                        for (int i = 0; i + 1 < st.Length; i++) dc.DrawLine(gr, st[i], st[i + 1]);
                        break;

                    case "터파기": // 파인 구덩이(갈색) — 바닥 + 양쪽 법면
                        var ex = P(0xb0, 0x7a, 0x46);
                        var pit = new[] { new Point(3, 9), new Point(11, 24), new Point(21, 24), new Point(29, 9) };
                        for (int i = 0; i + 1 < pit.Length; i++) dc.DrawLine(ex, pit[i], pit[i + 1]);
                        dc.DrawLine(P(0x8a, 0x8a, 0x8a), new Point(2, 9), new Point(30, 9));   // 목표면(지표)
                        break;

                    case "사면수정": // 사면 ↔ 옹벽 — 서로 바꾸는 두 방향 화살표
                        var sw = P(0x9b, 0x6b, 0xd6);
                        dc.DrawLine(sw, new Point(3, 26), new Point(12, 9));       // 사면 쪽
                        dc.DrawLine(sw, new Point(22, 9), new Point(22, 26));      // 옹벽 쪽(수직)
                        dc.DrawLine(sw, new Point(22, 26), new Point(29, 26));
                        dc.DrawLine(sw, new Point(13, 15), new Point(19, 15));     // 화살표 →
                        dc.DrawLine(sw, new Point(17, 12), new Point(19, 15));
                        dc.DrawLine(sw, new Point(17, 18), new Point(19, 15));
                        break;

                    case "옹벽": // 쌓은 블록 벽(회청색) — 수직 벽면
                        var wl = P(0x6b, 0x86, 0xa8);
                        dc.DrawLine(wl, new Point(10, 5), new Point(10, 27));
                        dc.DrawLine(wl, new Point(22, 5), new Point(22, 27));
                        for (int i = 0; i <= 3; i++) dc.DrawLine(wl, new Point(10, 5 + i * 7.3), new Point(22, 5 + i * 7.3));
                        dc.DrawLine(P(0x8a, 0x8a, 0x8a), new Point(3, 27), new Point(29, 27)); // 지반
                        break;

                    case "사면": // 비탈 + 빗금 — 흙으로 돌아간다
                        var sl = P(0xd2, 0x8c, 0x3c);
                        dc.DrawLine(sl, new Point(4, 27), new Point(26, 7));
                        for (int i = 1; i <= 3; i++)
                        {
                            double t = i / 4.0;
                            var bp = new Point(4 + 22 * t, 27 - 20 * t);
                            dc.DrawLine(sl, bp, new Point(bp.X + 4.0, bp.Y + 4.0));
                        }
                        dc.DrawLine(P(0x8a, 0x8a, 0x8a), new Point(3, 28), new Point(29, 28));
                        break;

                    // ── 보기(전부 파랑 계열, 무엇을 보이느냐만 다르다) ─────────
                    case "보기": // 눈 — 무엇을 보일지
                        DrawEye(dc, P(0x4a, 0x90, 0xd9), 16, 16, 12);
                        break;

                    case "보기전부": // 눈 + 세 겹 — 전부 보기
                        DrawEye(dc, P(0x4a, 0x90, 0xd9), 16, 10, 11);
                        var al = P(0x4a, 0x90, 0xd9);
                        for (int i = 0; i < 3; i++) dc.DrawLine(al, new Point(7, 21 + i * 4), new Point(25, 21 + i * 4));
                        break;

                    case "보기원지반": // 언덕만
                        var vg = P(0x4a, 0x90, 0xd9);
                        var vh = new StreamGeometry();
                        using (var g = vh.Open())
                        {
                            g.BeginFigure(new Point(3, 25), false, false);
                            g.QuadraticBezierTo(new Point(13, 7), new Point(22, 19), true, false);
                            g.QuadraticBezierTo(new Point(26, 24), new Point(29, 21), true, false);
                        }
                        vh.Freeze();
                        dc.DrawGeometry(null, vg, vh);
                        dc.DrawLine(P(0xb0, 0xcc, 0xe8), new Point(3, 29), new Point(29, 29));
                        break;

                    case "보기계획": // 평지만
                        var vp = P(0x4a, 0x90, 0xd9);
                        dc.DrawLine(vp, new Point(9, 14), new Point(23, 14));
                        dc.DrawLine(vp, new Point(3, 24), new Point(9, 14));
                        dc.DrawLine(vp, new Point(23, 14), new Point(29, 24));
                        dc.DrawLine(P(0xb0, 0xcc, 0xe8), new Point(3, 29), new Point(29, 29));
                        break;

                    case "보기터파기": // 구덩이만
                        var ve = P(0x4a, 0x90, 0xd9);
                        var vpit = new[] { new Point(4, 11), new Point(12, 25), new Point(20, 25), new Point(28, 11) };
                        for (int i = 0; i + 1 < vpit.Length; i++) dc.DrawLine(ve, vpit[i], vpit[i + 1]);
                        dc.DrawLine(P(0xb0, 0xcc, 0xe8), new Point(3, 11), new Point(29, 11));
                        break;

                    // ── 도면화 ───────────────────────────────────────────────
                    case "도면화": // ★[v112.0] 겹친 종이 두 장 + 표제란 띠 — 배치탭
                        var bk = P(0x1f, 0x8a, 0x8e);
                        dc.DrawRectangle(null, P(0xb0, 0xcc, 0xe8), new Rect(8, 3, 21, 16));
                        dc.DrawRectangle(Brushes.White, bk, new Rect(3, 10, 22, 17));
                        dc.DrawLine(bk, new Point(3, 22), new Point(25, 22));
                        dc.DrawLine(bk, new Point(16, 22), new Point(16, 27));
                        dc.DrawLine(P(0xf0, 0xa8, 0x3a), new Point(7, 15), new Point(20, 15));
                        break;

                    case "대안": // ★[v112.1] 겹친 도면 세 장 + 저울 눈금 — 대안 견주기
                        var alt = P(0x1f, 0x8a, 0x8e);
                        dc.DrawRectangle(null, P(0xb0, 0xcc, 0xe8), new Rect(11, 3, 17, 14));
                        dc.DrawRectangle(null, P(0x7f, 0xb3, 0xd9), new Rect(7, 7, 17, 14));
                        dc.DrawRectangle(Brushes.White, alt, new Rect(3, 11, 17, 14));
                        dc.DrawLine(P(0xf0, 0xa8, 0x3a), new Point(6, 21), new Point(9, 17));
                        dc.DrawLine(P(0xf0, 0xa8, 0x3a), new Point(9, 17), new Point(13, 19));
                        dc.DrawLine(P(0xf0, 0xa8, 0x3a), new Point(13, 19), new Point(17, 15));
                        break;

                    case "도면설정": // 도곽 + 톱니 — 도면을 어떻게 그릴지
                        var ds = P(0xf0, 0xa8, 0x3a);
                        dc.DrawRectangle(null, ds, new Rect(4, 6, 17, 20));
                        dc.DrawLine(ds, new Point(7, 11), new Point(18, 11));
                        dc.DrawLine(ds, new Point(7, 16), new Point(18, 16));
                        dc.DrawEllipse(null, ds, new Point(24, 23), 4.5, 4.5);   // 톱니(설정)
                        for (int i = 0; i < 4; i++)
                        {
                            double a = i * System.Math.PI / 2 + 0.4;
                            dc.DrawLine(ds, new Point(24 + 4.5 * System.Math.Cos(a), 23 + 4.5 * System.Math.Sin(a)),
                                            new Point(24 + 7.5 * System.Math.Cos(a), 23 + 7.5 * System.Math.Sin(a)));
                        }
                        break;

                    case "노리선": // 사면(대각선) + 빗금 틱
                        var or_ = P(0xf0, 0xa8, 0x3a);
                        dc.DrawLine(or_, new Point(6, 27), new Point(27, 6));
                        for (int i = 1; i <= 3; i++)
                        {
                            double t = i / 4.0;
                            var bp = new Point(6 + 21 * t, 27 - 21 * t);
                            dc.DrawLine(or_, bp, new Point(bp.X + 4.5, bp.Y + 4.5));
                        }
                        break;

                    case "종단": // 도곽 안의 종단선 — 세로로 자른 그림
                        var pf = P(0xe0, 0x7b, 0x39);
                        dc.DrawRectangle(null, P(0xd8, 0xc0, 0xa8), new Rect(3, 6, 26, 21));
                        var pg = new StreamGeometry();
                        using (var g = pg.Open())
                        {
                            g.BeginFigure(new Point(5, 22), false, false);
                            g.QuadraticBezierTo(new Point(12, 9), new Point(18, 17), true, false);
                            g.QuadraticBezierTo(new Point(23, 23), new Point(27, 12), true, false);
                        }
                        pg.Freeze();
                        dc.DrawGeometry(null, pf, pg);
                        break;

                    case "지층": // 세 겹 띠 — 토사·풍화암·연암
                        dc.DrawLine(P(0xc8, 0xa8, 0x70), new Point(4, 10), new Point(28, 10));
                        dc.DrawLine(P(0xa8, 0x86, 0x58), new Point(4, 17), new Point(28, 17));
                        dc.DrawLine(P(0x78, 0x66, 0x50), new Point(4, 24), new Point(28, 24));
                        dc.DrawEllipse(Brushes.White, P(0x50, 0x50, 0x50), new Point(9, 7), 2.2, 2.2); // 시추공
                        break;

                    case "종단생성": // 꺾은 노선 + 꼭짓점 — 선을 직접 그린다
                        var rt = P(0xe0, 0x7b, 0x39);
                        var route = new[] { new Point(4, 24), new Point(12, 12), new Point(20, 20), new Point(28, 7) };
                        for (int i = 0; i + 1 < route.Length; i++) dc.DrawLine(rt, route[i], route[i + 1]);
                        foreach (var q in route) dc.DrawEllipse(Brushes.White, rt, q, 2.2, 2.2);
                        break;

                    case "측점추가": // 노선 위 눈금 + 더하기
                        var stn = P(0xe0, 0x7b, 0x39);
                        dc.DrawLine(stn, new Point(3, 20), new Point(29, 20));
                        for (int i = 0; i < 3; i++) dc.DrawLine(stn, new Point(6 + i * 8, 16), new Point(6 + i * 8, 24));
                        dc.DrawLine(stn, new Point(26, 6), new Point(26, 14));   // +
                        dc.DrawLine(stn, new Point(22, 10), new Point(30, 10));
                        break;

                    case "측점전후": // 눈금 하나 + 앞뒤 화살표
                        var fb = P(0xe0, 0x7b, 0x39);
                        dc.DrawLine(fb, new Point(3, 20), new Point(29, 20));
                        dc.DrawLine(fb, new Point(16, 13), new Point(16, 27));   // 측점
                        dc.DrawLine(fb, new Point(4, 9), new Point(12, 9));      // ← 전
                        dc.DrawLine(fb, new Point(4, 9), new Point(7, 6));
                        dc.DrawLine(fb, new Point(4, 9), new Point(7, 12));
                        dc.DrawLine(fb, new Point(20, 9), new Point(28, 9));     // 후 →
                        dc.DrawLine(fb, new Point(28, 9), new Point(25, 6));
                        dc.DrawLine(fb, new Point(28, 9), new Point(25, 12));
                        break;

                    case "횡단": // 원지반선 + 그 위 계획단면 — 가로로 자른 그림
                        var xs = P(0xe0, 0x7b, 0x39);
                        var grd = new StreamGeometry();
                        using (var g = grd.Open())
                        {
                            g.BeginFigure(new Point(2, 24), false, false);
                            g.QuadraticBezierTo(new Point(10, 14), new Point(17, 20), true, false);
                            g.QuadraticBezierTo(new Point(24, 26), new Point(30, 17), true, false);
                        }
                        grd.Freeze();
                        dc.DrawGeometry(null, P(0xb8, 0xa0, 0x88), grd);
                        dc.DrawLine(xs, new Point(10, 12), new Point(22, 12));   // 계획 평지
                        dc.DrawLine(xs, new Point(5, 21), new Point(10, 12));
                        dc.DrawLine(xs, new Point(22, 12), new Point(27, 21));
                        break;

                    // ── 기타 ─────────────────────────────────────────────────
                    case "위성지도": // 지도 위의 위성 — 위성사진을 깐다
                        var sm = P(0x3f, 0x8f, 0xd8);
                        dc.DrawRectangle(null, P(0x9c, 0xc4, 0xe8), new Rect(3, 14, 26, 15));  // 지면(지도)
                        dc.DrawLine(P(0x9c, 0xc4, 0xe8), new Point(12, 14), new Point(12, 29));
                        dc.DrawEllipse(Brushes.White, sm, new Point(16, 8), 3.4, 3.4);          // 위성 본체
                        dc.DrawLine(sm, new Point(8, 5), new Point(12, 8));                     // 날개
                        dc.DrawLine(sm, new Point(20, 8), new Point(24, 5));
                        dc.DrawLine(sm, new Point(16, 12), new Point(16, 14));                  // 내려보내는 신호
                        break;

                    case "자르기": // 언덕 위에 점선 네모 + 가위 — 남길 자리만 오려낸다
                        var cg = P(0xb8, 0xa0, 0x88);
                        var ch = new StreamGeometry();
                        using (var g = ch.Open())
                        {
                            g.BeginFigure(new Point(2, 26), false, false);
                            g.QuadraticBezierTo(new Point(11, 10), new Point(19, 20), true, false);
                            g.QuadraticBezierTo(new Point(25, 27), new Point(30, 18), true, false);
                        }
                        ch.Freeze();
                        dc.DrawGeometry(null, cg, ch);
                        // 남길 범위 — 점선 네모(빨강)
                        var cut = P(0xd8, 0x5a, 0x4a);
                        cut.DashStyle = new DashStyle(new double[] { 2.2, 1.8 }, 0);
                        dc.DrawRectangle(null, cut, new Rect(8, 8, 15, 15));
                        break;

                    case "U형측구": // ★[배수지 U형 측구] 지반선 아래 U자 콘크리트(회색) + 물(파랑)
                        dc.DrawLine(P(0x8d, 0x6e, 0x48), new Point(3, 10), new Point(29, 10));   // 지반선
                        var ug = P(0x9a, 0xa8, 0xb8);
                        dc.DrawLine(ug, new Point(8, 10), new Point(8, 26)); dc.DrawLine(ug, new Point(8, 26), new Point(24, 26)); dc.DrawLine(ug, new Point(24, 26), new Point(24, 10));
                        dc.DrawLine(ug, new Point(12, 10), new Point(12, 22)); dc.DrawLine(ug, new Point(12, 22), new Point(20, 22)); dc.DrawLine(ug, new Point(20, 22), new Point(20, 10));
                        dc.DrawLine(P(0x3f, 0x8f, 0xd8), new Point(13.5, 18), new Point(18.5, 18));   // 물
                        break;

                    case "구조물": // ★[v115] 땅 위아래로 걸친 상자(회색) + 빈칸 — 자른 구조물
                        var sg = P(0x9a, 0xa8, 0xb8);
                        dc.DrawLine(P(0x8d, 0x6e, 0x48), new Point(3, 13), new Point(29, 13));   // 지반선
                        dc.DrawRectangle(null, sg, new Rect(8, 7, 16, 20));
                        dc.DrawRectangle(null, P(0xc8, 0xd0, 0xd8), new Rect(12, 12, 8, 10));
                        break;

                    case "지적": // 필지 경계(노랑) — 나뉜 땅
                        var pc = P(0xe8, 0xc0, 0x4a);
                        dc.DrawRectangle(null, pc, new Rect(4, 6, 24, 20));
                        dc.DrawLine(pc, new Point(15, 6), new Point(15, 26));
                        dc.DrawLine(pc, new Point(15, 16), new Point(28, 16));
                        break;

                    case "지도": // 지구본(파랑) — 배경 위성지도
                        var mp = P(0x3f, 0x8f, 0xd8);
                        dc.DrawEllipse(null, mp, new Point(16, 16), 12.0, 12.0);
                        dc.DrawEllipse(null, mp, new Point(16, 16), 5.0, 12.0);
                        dc.DrawLine(mp, new Point(4, 16), new Point(28, 16));
                        break;

                    case "지도끄기": // 지구본 + 빗금 — 끈다
                        var mo = P(0xd0, 0x5a, 0x5a);
                        dc.DrawEllipse(null, mo, new Point(16, 16), 11.0, 11.0);
                        dc.DrawLine(mo, new Point(7, 25), new Point(25, 7));
                        break;

                    case "원지반삭제": // [원지반] 언덕 + 빨간 빗금 — 지운다([지도끄기]와 같은 빗금)
                        var gOff = P(0x8d, 0x6e, 0x48);
                        var hillOff = new StreamGeometry();
                        using (var g = hillOff.Open())
                        {
                            g.BeginFigure(new Point(3, 27), false, false);
                            g.QuadraticBezierTo(new Point(11, 8), new Point(19, 20), true, false);
                            g.QuadraticBezierTo(new Point(24, 27), new Point(29, 22), true, false);
                        }
                        hillOff.Freeze();
                        dc.DrawGeometry(null, gOff, hillOff);
                        dc.DrawLine(P(0xd0, 0x5a, 0x5a), new Point(7, 25), new Point(25, 7));
                        break;

                    case "초기화": // 되돌리는 화살표 — <b>열린 고리 + 화살촉</b>
                        // ★★★[JACK 0902 "초기화 버튼 이미지 이상해" · "화살표가 이상해 잘렸어"]
                        //   <b>오프라인으로 그려 보았다</b>(32×32를 10배로 렌더해 눈으로 확인) — 원인이 둘이었다:
                        //     ① <c>ArcTo</c>의 <c>isLargeArc·SweepDirection</c> 조합이 <b>우리가 생각한 원과 다른 원</b>을
                        //       그려 고리가 <b>화면 밖으로 나갔다</b>(위쪽이 통째로 잘렸다).
                        //     ② 화살촉을 각도 식(<c>tan ± 0.62 + π</c>)으로 그려 날개 둘이 <b>71° 벌어져 옆을</b> 봤다.
                        //   → <b>각도를 짐작하지 않는다.</b> 원 위의 점을 직접 찍어 선으로 잉고,
                        //     화살촉도 <b>원 위의 두 자리</b>(밑변 −42° · 꼭지점 −70°)로 만든다.
                        //     고리 끝(−55°)을 <b>촉 아래로 넣어</b> 둥근 마감이 튀어나오는 이음매를 없앱다.
                        //   실측: 32×32 안에서 x 7.4~24.6 · y 9.2~25.6 (선굵기 반 1.2 포함) — 안 잘린다.
                        var rs = P(0x8a, 0x9a, 0xaa);
                        double cxr = 16, cyr = 17, rr = 8.6;
                        double tS = 245 * System.Math.PI / 180, tE = -55 * System.Math.PI / 180;
                        Point OnRing(double t) => new(cxr + rr * System.Math.Cos(t), cyr + rr * System.Math.Sin(t));
                        var rpts = new System.Collections.Generic.List<Point>();
                        for (int ri = 0; ri <= 64; ri++) rpts.Add(OnRing(tS + (tE - tS) * ri / 64.0));
                        var ring = new StreamGeometry();
                        using (var g = ring.Open())
                        {
                            g.BeginFigure(rpts[0], false, false);
                            g.PolyLineTo(rpts.GetRange(1, rpts.Count - 1), true, true);
                        }
                        ring.Freeze();
                        dc.DrawGeometry(null, rs, ring);

                        var pB = OnRing(-42 * System.Math.PI / 180);   // 밑변 중심
                        var pT = OnRing(-70 * System.Math.PI / 180);   // 꼭지점
                        double hvx = pT.X - pB.X, hvy = pT.Y - pB.Y;
                        double hvl = System.Math.Sqrt(hvx * hvx + hvy * hvy); hvx /= hvl; hvy /= hvl;
                        const double hHalf = 3.9;
                        var head = new StreamGeometry();
                        using (var g = head.Open())
                        {
                            g.BeginFigure(pT, true, true);
                            g.LineTo(new Point(pB.X - hvy * hHalf, pB.Y + hvx * hHalf), false, false);
                            g.LineTo(new Point(pB.X + hvy * hHalf, pB.Y - hvx * hHalf), false, false);
                        }
                        head.Freeze();
                        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x8a, 0x9a, 0xaa)), null, head);
                        break;

                    // ── 내보내기 ─────────────────────────────────────────────
                    case "3d": // ★[v107] 3D 보기 — 등각 상자(파랑 = 보기) + 윗면 비탈(초록 = 정지)
                        var c3 = P(0x4a, 0x90, 0xe2);
                        var top3 = new StreamGeometry();
                        using (var g = top3.Open())
                        {
                            g.BeginFigure(new Point(16, 4), false, true);
                            g.LineTo(new Point(27, 10), true, true);
                            g.LineTo(new Point(16, 16), true, true);
                            g.LineTo(new Point(5, 10), true, true);
                        }
                        top3.Freeze();
                        dc.DrawGeometry(null, c3, top3);
                        dc.DrawLine(c3, new Point(5, 10), new Point(5, 22));
                        dc.DrawLine(c3, new Point(27, 10), new Point(27, 22));
                        dc.DrawLine(c3, new Point(16, 16), new Point(16, 28));
                        dc.DrawLine(c3, new Point(5, 22), new Point(16, 28));
                        dc.DrawLine(c3, new Point(27, 22), new Point(16, 28));
                        dc.DrawLine(P(0x5c, 0xa8, 0x4a), new Point(9, 10), new Point(17, 6));
                        break;

                    default: // infra: 상자 + 내보내기 화살표(파랑)
                        var bl = P(0x4a, 0x90, 0xe2);
                        dc.DrawRectangle(null, bl, new Rect(5, 13, 13, 14));
                        dc.DrawLine(bl, new Point(15, 8), new Point(28, 8));
                        dc.DrawLine(bl, new Point(24, 4), new Point(28, 8));
                        dc.DrawLine(bl, new Point(24, 12), new Point(28, 8));
                        break;
                }
            }
            var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }

    /// <summary>[JACK 0729] 확장 툴팁(제목+설명+개념도 이미지) — 마우스를 올려두면 그림까지 표시.</summary>
    private static RibbonToolTip MakeTip(string title, string content, ImageSource? image)
    {
        var tip = new RibbonToolTip
        {
            Title = title,
            Content = content,
            IsHelpEnabled = false,
        };
        if (image != null)
        {
            tip.ExpandedContent = "개념도: 사선=사면 · 수직 계단=옹벽 · ●=클릭한 선";
            tip.ExpandedImage = image;
        }
        return tip;
    }

    /// <summary>[JACK 0729] 옹벽변환/사면변환 툴팁 개념도 — 코드 벡터로 그린 전/후 단면.
    /// 왼쪽=클릭 전 상태(●=클릭 지점), 가운데 화살표, 오른쪽=적용 후. toWall=true면 사면→옹벽.</summary>
    private static ImageSource? MakeTipImage(bool toWall)
    {
        try
        {
            const int W = 360, H = 150;
            var slope = new Pen(new SolidColorBrush(Color.FromRgb(0x2e, 0xa8, 0x4c)), 3)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var wall = new Pen(new SolidColorBrush(Color.FromRgb(0xd8, 0x2c, 0x2c)), 3)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var baseP = new Pen(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)), 2);
            var arrowP = new Pen(new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)), 3)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H));

                // 4단 단면 — 단마다 (경사부 or 수직부) + 소단. [wallFrom..wallTo] 단이 옹벽. 반환=클릭 표식 좌표.
                Point Steps(double x0, double y0, int wallFrom, int wallTo, int markBench)
                {
                    double x = x0, y = y0;
                    var mark = new Point(x0, y0);
                    const double run = 20, rise = 24, bench = 9;
                    dc.DrawLine(baseP, new Point(x - 12, y), new Point(x, y));   // 바닥
                    for (int i = 0; i < 4; i++)
                    {
                        bool w = i >= wallFrom && i <= wallTo;
                        double nx = w ? x : x + run;
                        dc.DrawLine(w ? wall : slope, new Point(x, y), new Point(nx, y - rise));
                        x = nx; y -= rise;
                        if (i == markBench) mark = new Point(x, y);
                        dc.DrawLine(w ? wall : slope, new Point(x, y), new Point(x + bench, y));
                        x += bench;
                    }
                    dc.DrawLine(baseP, new Point(x, y), new Point(x + 12, y));   // 상단 지반
                    return mark;
                }

                // 왼쪽 = 클릭 전(●=클릭한 선) / 오른쪽 = 적용 후.
                //   옹벽변환: 사면 4단 → 클릭 단부터 옹벽.  사면변환: 전부 옹벽 → 클릭 단부터 사면 복귀.
                var mk = toWall
                    ? Steps(28, 128, wallFrom: 99, wallTo: 99, markBench: 1)   // 전: 전부 사면
                    : Steps(28, 128, wallFrom: 0, wallTo: 99, markBench: 1);   // 전: 전부 옹벽
                if (toWall) Steps(232, 128, wallFrom: 2, wallTo: 99, markBench: -1);   // 후: 2단 위부터 옹벽
                else Steps(232, 128, wallFrom: 0, wallTo: 1, markBench: -1);           // 후: 2단까지 옹벽, 위는 사면

                // 클릭 표식(노란 점 + 검정 테두리) — 왼쪽 그림의 클릭한 선 위치.
                dc.DrawEllipse(Brushes.Gold, new Pen(Brushes.Black, 1.4), mk, 6, 6);

                // 가운데 화살표.
                dc.DrawLine(arrowP, new Point(178, 75), new Point(210, 75));
                dc.DrawLine(arrowP, new Point(202, 68), new Point(210, 75));
                dc.DrawLine(arrowP, new Point(202, 82), new Point(210, 75));
            }
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }

    /// <summary>★[JACK 0825] 상태에 따라 켜고 꺼야 하는 보기 버튼 — 만들 때 여기 담아 둔다.</summary>
    private static RibbonButton? _btnViewPlan, _btnViewExcav;

    /// <summary>★★★[JACK 0901 "계획부지정지가 수행되지 않은 상태면 비활성"]
    /// <para><b>순서가 있는 일이다.</b> 원지반이 있어야 정지를 하고, 정지를 해야 사면을 고치고
    /// 노리선·종단·횡단을 그린다. 순서를 모르는 사람은 <b>눌러 보고 나서야</b> 안 된다는 것을 알게 되는데,
    /// 꺼 두면 <b>누를 수 있는 것만 보인다</b> — 그것이 곧 순서 안내다.</para>
    /// <para>★단추 상태는 <b>편의</b>이지 안전장치가 아니다 — 명령 자체도 없으면 안내하고 물러난다.</para></summary>
    private static readonly System.Collections.Generic.List<RibbonItem> _needPlan = new();

    /// <summary>리본 항목 전부 — 찍는 중에 한꺼번에 잠그기 위해 들고 있는다(계획 §4).</summary>
    private static readonly System.Collections.Generic.List<RibbonItem> _all = new();

    /// <summary>★[JACK 0910] <b>늘 켜져 있어야 하는 것</b> — 찍는 중에만 잠깐 꺼진다.
    /// <para>[계획부지 정지]·[구조물 터파기]는 이제 <b>창을 여는 문</b>이라 조건이 없다.
    /// <c>_all</c>에만 넣고 여기 안 넣으면 <b>한 번 꺼진 뒤 되살릴 자리가 없다</b>.</para></summary>
    private static readonly System.Collections.Generic.List<RibbonItem> _always = new();

    /// <summary>찍기 상태가 바뀔 때 리본을 다시 칠하도록 <b>한 번만</b> 잇는다.
    /// <para>★[검토 0909] 안 이으면 <c>Busy==true</c>인 순간에 <see cref="RefreshEnabled"/>가
    /// <b>도는 경로가 하나도 없어</b> 잠금이 영영 안 걸린다 — 주석만 그렇게 하겠다고 적혀 있었다.</para></summary>
    private static bool _pickHooked;
    internal static void HookPickLock()
    {
        if (_pickHooked) return;
        _pickHooked = true;
        try { PickSession.Changed += RefreshEnabled; } catch { _pickHooked = false; }
    }
    private static readonly System.Collections.Generic.List<RibbonItem> _needGround = new();
    /// <summary>★[JACK 1124] 진입도로가 하나라도 있어야(진입도로 [종횡단도]) · 계획지표면 또는 진입도로가 있어야([도면생성] · [수량산출서]).</summary>
    private static readonly System.Collections.Generic.List<RibbonItem> _needRoad = new(), _needAny = new();

    /// <summary>★★[JACK 0825] <b>계획지표면·터파기가 없으면 그 보기 버튼을 끈다.</b>
    ///
    /// <para>도면을 바꾸거나 우리 명령이 끝날 때마다 부른다. 실패해도 조용히 넘어간다 —
    /// 버튼 상태는 <b>편의</b>이지 안전장치가 아니다(명령 자체도 없으면 안내하고 물러난다).</para></summary>
    internal static void RefreshEnabled()
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            bool hasPlan = false, hasExc = false;
            if (doc != null)
            {
                var (pp, ee) = Commands.ViewSurfaceCommand.WhatExists(doc.Database);
                hasPlan = pp; hasExc = ee;
            }
            bool hasGround = doc != null && Commands.ImportGisCommand.HasGroundSurface(doc.Database);
            if (_btnViewPlan != null) _btnViewPlan.IsEnabled = hasPlan;
            if (_btnViewExcav != null) _btnViewExcav.IsEnabled = hasExc;
            foreach (var it in _needPlan) if (it != null) it.IsEnabled = hasPlan;
            foreach (var it in _needGround) if (it != null) it.IsEnabled = hasGround;
            // ★[JACK 1124] 진입도로 있음(싸게 — 노선 목록 · 설계 기록 · 면 이름) · 계획지표면 또는 진입도로
            bool hasRoad = doc != null && Commands.ResetCommand.AnyRoad(doc.Database);
            foreach (var it in _needRoad) if (it != null) it.IsEnabled = hasRoad;
            foreach (var it in _needAny) if (it != null) it.IsEnabled = hasPlan || hasRoad;
            // ★★★[JACK 0910 "계획지표면을 생성하니깐 스플릿버튼 모두 비활성화가 되었어"]
            //   <b>끄는 자리만 있고 켜는 자리가 없었다.</b>
            //
            //   <para>같은 판에서 [계획부지 정지]·[구조물 터파기]를 <c>_needPlan</c>에서 빼고
            //   <c>_all</c>(찍는 중 잠금)에만 넣었다. 그런데 이 함수가 다시 켜는 것은
            //   <c>_needPlan</c>·<c>_needGround</c>에 든 것뿐이라 —
            //   <b>정지면을 만드는 동안 꺼진 뒤 영영 안 켜졌다</b>. 스플릿의 기본 항목이 꺼지면
            //   스플릿 단추 자체가 죽은 것처럼 보인다.</para>
            //
            //   <para>★<b>끄는 목록에 넣었으면 켜는 목록에도 넣어야 한다</b> — 이 저장소가
            //   "고침이 낸 구멍"으로 여러 번 값을 치른 그 모양이다(§75 ⑤ · §77 ④).</para>
            foreach (var it in _always) if (it != null) it.IsEnabled = true;
            SectionPalette.RefreshAll(hasPlan);   // ★[JACK 1112] 종횡단도 창 단추도 같은 규칙(찍는 중 잠금은 창 안에서 Busy를 읽음)

            // ★★★[계획 §4 · 검토 0909 H2] <b>찍는 중에는 리본을 잠근다 — 맨 끝에서.</b>
            //   리본 단추는 명령 앞에 <c>^C^C</c>를 붙여 보낸다 — 그것이 <b>진행 중인 찍기를 죽인다</b>.
            //   사용자는 "단추가 고장 났다"고 볼 뿐 이유를 알 수 없다.
            //   ★<b>맨 끝이라야 한다</b> — 종전엔 잠금을 위에 두어 바로 아래 줄이 절반을 되살렸다.
            //   ★그리고 <c>Busy</c>가 <b>바뀔 때</b> 이 함수가 돌아야 한다 — 아래 <c>Changed</c> 구독.
            if (PickSession.Busy)
                foreach (var it in _all) if (it != null) it.IsEnabled = false;
        }
        catch { }
    }

    /// <summary>리본 버튼 → 명령줄로 명령 문자열 전송.
    ///
    /// <para>★★★[JACK 0904 "측점 삭제로 작업하다가 측점 추가를 눌러도 계속 삭제 상태고,
    /// 꼭 ESC를 누르고 다시 눌러야 해 — 반대일 때도 마찬가지"]
    /// <b>돌고 있는 명령을 먼저 취소한다.</b></para>
    ///
    /// <para>종전엔 명령 문자열만 보냈다. 그런데 측점 추가·삭제처럼 <b>스스로 물어보며 도는 명령</b>은
    /// 입력을 기다리는 중이라, 새 명령 문자열은 <b>그 물음의 답으로 먹히거나 줄에 쌓여</b>
    /// 사용자가 ESC를 누를 때까지 시작되지 않는다 — 커서는 앞 명령의 모양(네모) 그대로다.</para>
    ///
    /// <para>→ AutoCAD 매크로가 예부터 쓰는 방식대로 <b>ESC 두 번</b>(<c>^C^C</c>)을 앞에 붙인다.
    /// 돌던 명령이 있으면 끊고, 없으면 아무 일도 안 한다(빈 명령줄에서 ESC는 무해하다).</para></summary>
    private sealed class RelayCommand(string command) : ICommand
    {
        /// <summary>ESC 두 번 — AutoCAD 매크로의 <c>^C^C</c>와 같은 것(0x03 = Ctrl+C).</summary>
        private const string CancelPrefix = "\u0003\u0003";

        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            doc?.SendStringToExecute(CancelPrefix + command, true, false, true);
        }
    }
}
