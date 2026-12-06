# EPANET 2.2 화면 프로그램 — Lazarus 판

미국 EPA의 EPANET 2.2 화면 프로그램(EPANET2W, Delphi VCL, MIT 라이선스)을
무료 도구 **Lazarus 4.8 / FPC 3.2.2**로 옮긴 것입니다. 화면 · 메뉴 · 단추 ·
대화창 · 동작은 원본 그대로 두는 것을 목표로 했고, 해석은 원본과 같은
엔진(`epanet2.dll`, 32비트)을 씁니다.

여기에 **DH 관로 애드인(Civil 3D)과 실시간으로 주고받는 통로**(`DhLink.pas`)를
더했습니다. 통로는 `/dhlink=` 인자로 켤 때만 살아나고, 이 인자 없이 켜면 원본과
똑같이 동작합니다(아래 «DH 연동 통로»).

- 원본 소스: `참고자료\EPANET2.2-2.2.0\Delphi_GUI` (읽기만 함)
- 원본 실행 파일(비교용): `참고자료\epanet2.2\Epanet2w.exe`
- 라이선스: `LICENSE` (원본 MIT 그대로)

## 빌드

```
build.cmd
```

- 결과: `bin\Epanet2w_DH.exe` (32비트 i386-win32) — 같은 폴더에 원본 `epanet2.dll`
- `build.cmd` 는 `lazbuild src\epanet2w\Epanet2w.lpi` 를 부른 뒤, 실행에 필요한
  `epanet2.dll` · `EPANET2.chm` · `Tutorial.chm` 이 `bin` 에 없으면
  `참고자료\epanet2.2` 에서 복사합니다.
- 필요한 Lazarus 패키지: LCL, TAChartLazarusPkg(그래프), Printer4Lazarus(인쇄) —
  모두 Lazarus에 들어 있습니다.
- 빌드 결과(`bin\`, `lib\`)는 `.gitignore` 로 git에서 뺍니다.

## 폴더

| 경로 | 내용 |
|---|---|
| `src\epanet2w\` | 화면 프로그램 유닛 59개 + 폼 LFM 39개, `Epanet2w.lpi/.lpr` |
| `src\components\` | 원본 자체 부품(NumEdit · OpenDlg · PgSetup · PSForm · VirtList · XPForm · Xprinter) — 패키지가 아닌 프로젝트 유닛으로 넣음 |
| `src\epanet2w\LazCompat.pas` | **새로 만든** 호환 유닛(아래) |
| `src\epanet2w\TeeLaz.pas` | **새로 만든** TeeChart → TAChart 호환층(아래) |
| `src\components\LazMetafile.pas` | **새로 만든** VCL TMetafile/TMetafileCanvas(EMF) |
| `src\epanet2w\DhLink.pas` | **새로 만든** DH 연동 통로(아래) |
| `tools\` | 변환 · 검사 · 시험 도구(아래) |
| `진행.md` | 진행 기록 |

## 옮긴 방법

### 1. 폼(DFM → LFM)
원본 DFM 42개는 이진 형식이라, FPC 로 만든 `tools\dfm2txt.pas`
(`Classes.ObjectResourceToText`)로 글로 바꾼 뒤 `tools\txt2lfm.py` 규칙으로
LFM 을 만듭니다. 한 번에 다시 만들기: `python tools\convert_forms.py <원본 Delphi_GUI 폴더>`

변환 규칙(요지):
- LCL 에 없는 VCL 속성 지움: `Explicit*`, `OldCreateOrder`, `TextHeight`, `Ctl3D`,
  `ParentCtl3D`, `BevelKind`, `DrawingStyle`, `WindowMenu`, `TListBox.TabWidth` 등.
  `PixelsPerInch` → `DesignTimePPI`.
- `TLinkLabel` → 파란 밑줄 `TLabel`(OnLinkClick → OnClick).
- 이름 없는 `TPage`(TNotebook 쪽) → `Page1..` 이름 붙임.
- **TGroupBox 자식 좌표**: VCL 은 상자 왼쪽 위 기준, LCL 은 제목 아래 안쪽 기준 →
  자식 Left/Top 에서 (2, 18) 을 뺌(Segoe UI -12 에서 잼).
- `BevelKind`(평평한 테두리) + `BorderStyle = bsNone` → `bsSingle`.
- 격자 포커스 테두리 색 검정, 파일 대화창 제목은 원본처럼 빈 값으로 시작.
- **TeeChart** → TAChart: 제목 · 범례 · 축 제목/글꼴/격자/축선 · 바깥 여백(% → 픽셀) ·
  계열 색 · 점 모양 · 계단식 면 · 눈금 숫자 형식 · 확대/끌기 허용을 옮김.
- 격자(`TStringGrid` · `TDrawGrid`) `DefaultRowHeight` = VCL 기본 24 + 격자선 1 = 25(DFM 에 값이 있으면 +1).

### 2. 소스
- uses 절 일괄 변환(`tools\fixuses.py`): `WinTypes/WinProcs` → `Windows`,
  `VCLTee.*` → TAChart, `FileCtrl` · `ColorGrd` · `Consts` · `System.IOUtils` 등 제거.
- 동작 차이를 메운 곳은 모두 `{$IFDEF FPC} … {$ELSE} 원본 {$ENDIF}` 로 갈라 두어,
  원본 코드가 그대로 보이게 했습니다.

### 3. 새 유닛
- **LazCompat.pas**
  - `HtmlHelp` (W판 — 한글 경로에서도 도움말 열림)
  - `AnsiOf` / `AnsiText` / `AnsiEncoding`: Delphi 10 처럼 글 파일과 엔진 DLL 경로를
    시스템 ANSI(한국어 Windows = cp949)로 — INP 의 한글 ID 가 원본과 같은 바이트가 됨
  - `THeader` (VCL 옛 머리 막대 — 속성 편집기의 "Property | Value")
  - MDI 자식 창 위치 보정(`FixMDIChildBounds`), VCL 기준 창 크기(`VCLWidth/SetVCLBounds`)
  - 도구 막대 비활성 그림(`MakeDisabledImages`), Delphi 식 `%g` 표기(`DelphiFormatG`)
- **TeeLaz.pas**: TeeChart 이름(TChart · TPointSeries · TFastLineSeries · TPieSeries,
  축 Minimum/Maximum/Increment/Automatic, 범례 · 표지 · 점 속성, 메타파일 저장 등)을
  TAChart 위에 얹은 얇은 층. 원본 차트 코드를 거의 그대로 쓰게 함.
- **LazMetafile.pas**: EMF(`TMetafile`, `TMetafileCanvas`) — 인쇄 미리보기 · 그림 복사 ·
  .emf/.wmf 배경 지도.

### 4. 원본 소스에서 크게 바꾼 곳

| 파일 | 바꾼 것 · 이유 |
|---|---|
| `Dchart.pas` | 그래프 옵션 대화창: TeeChart 계열 · 범례 · 표지 처리를 TAChart 판으로(FPC 블록) |
| `OpenDlg.pas` | 글 미리보기 열기 창: LCL 은 새 방식(IFileDialog)이라 미리보기 칸을 못 붙임 → 원본처럼 옛 탐색기 방식 + 틀 + 훅으로 직접 `GetOpenFileNameW` |
| `Fgraph.pas` | 계열 생성 · 기본값 저장 · 문자열 복사를 TAChart 판으로 |
| `Fmain.pas` | Window 메뉴 MDI 창 목록(VCL WindowMenu), 도구 막대 한 줄 · 비활성 그림, 임시 폴더, Arrange 크기 |
| `Uutils.pas` | 임시 파일 · 폴더 · 프로세스 실행을 W판 API로(한글 경로), 차트 → 그림 |
| `Xprinter.pas` | 프린터 DC · 글꼴 재기 · 미리보기 쪽 맞춤 |
| `PropEdit.pas` | THeader, 격자 높이 무한 반복(LCL) 막기, 칸 글자 위치 · 줄 높이 · 값 편집 칸이 열리자마자 닫히던 것(LCL 은 크기가 그대로여도 자식이 보이게 될 때 `Resize` 를 불러 원본의 `EditExit` 가 칸을 닫고 `SetFocus` 가 «Cannot focus a disabled or invisible window» 예외 — 속성 창에서 값을 하나도 못 고쳤음) → 편집 칸 닫기 · 다시 놓기는 크기가 실제로 바뀔 때만, 격자 맞춤(`ResizeGrid`)은 늘(LCL 은 크기가 바뀐 첫 `Resize` 때 격자가 아직 옛 너비 — 같은 크기로 한 번 더 부르는 `Resize` 에서 맞춰야 값 칸이 한 박자 늦지 않음 · 0.70) |
| `Ufileio.pas` | .net 저장의 문자열 형식을 Delphi 10 `TWriter.WriteString` 규칙 그대로(UTF-8 이 UTF-16 보다 짧으면 UTF-8 — 순 ASCII 는 `vaString` · 그 밖 `vaUTF8String` · 아니면 `vaWString`) → 원본과 바이트까지 같음 |
| `Uimport.pas` | FPC `TStringList.Find` 는 `Sorted` 가 거짓이면 예외(원본은 `Sort` 만) → Import Map · Scenario 의 오류 창. 시나리오의 `[COORDINATES]` 가 `[DEMANDS]` · `[QUALITY]` 보다 앞이면 절점 목록(NodeList)이 빈 채 정렬 표시 없음 → `ReadCoordData` 는 그때 목록을 건너뛰고 관망에서 찾음(델파이 `Find` 는 빈 목록이면 False — 같은 결과 · 1206) |
| `Udxf.pas` | DXF 실수 표기를 Delphi `Writeln(Single)` 꼴(`␠7.00000000000000E+0000`)로 |
| `Fenergy.pas` | `with` 안의 `Caption` 을 LCL 은 격자 것으로 잡음 → `Self.Caption`(Energy 둘째 줄) |
| `Fcontour.pas` | 글 복사 15자리 · 창 크기(Windows 기본 MDI 크기 → 지도 비율) · 인쇄(클립보드 거치지 않고 메타파일 직접 — 빈 쪽이던 것) |
| `Fcalib.pas` | 상관 그림 점을 X 오름차순으로(TeeChart 처럼) |
| `Dcalib1.pas` | 보정 자료 격자 높이(줄 25px 에 맞춤) |
| `TeeLaz.pas` | 범례 기호 폭 %(선 60 % → 12px · 파이 24 % → 16px) · 범례 그림자 · 한 줄 범례 배치 · 빈 범례 숨김 · 눈금 회색/길이 · 세로축 제목 거리 · 파이 범례 네모 · 표지 `38.99 %` · 면 계열 표지 |
| `Uexport.pas` · `Ureport.pas` | `%-16s` 폭을 Delphi 처럼 글자 수로(한글 ID 정렬) |
| `Fsimul.pas` | 엔진에 넘기는 파일 이름을 ANSI 로 |
| MDI 자식 8개 | `CreateWnd` 에서 LCL 의 MDI 위치 버그 보정 |
| `Fmain.pas` · `Fmap.pas` · `Fbrowser.pas` · `Fsimul.pas` · `Epanet2w.lpr` | DH 연동 통로 연결(아래 «DH 연동 통로» · 모두 `/dhlink` 가 있을 때만 일함) |

## 원본과 같은 것 / 다른 것

**같음(확인함)**
- Net1 · Net2 · Net3 및 한글 폴더 · 한글 ID INP: 해석용 INP · 보고서 · 이진 결과가
  원본과 바이트 단위로 같음(보고서의 날짜 · 시각 줄, 결과 파일 머리의 임시 파일 이름만 다름).
- 주 창 · 지도 · Browser 배치(픽셀까지), 도구 막대, 속성 편집기, 찾기, 표, 시계열 그래프,
  반응 파이, 에너지 표, 등고선, 패턴 · 곡선 편집기, 각종 대화창(격자 줄 높이 포함), 인쇄 미리보기.
- (2026-12-04 밤 대조) Save As(.net) · Export Network / Map(.map · DXF 3가지) / Scenario ·
  Import Network / Map / Scenario · 서로 저장한 .net 엇갈려 열기 — 바이트까지 같음(Net1 ~ 3 · 한글 폴더 · 한글 ID).
  Export Map EMF 는 그림이 픽셀까지 같음(파일 크기만 12 ~ 36바이트 다름).
- Copy To 글(Data): 지도 · 표 · 그래프 · Energy · 등고선 · 보정 세 쪽 같음(Status 는 해석 시각 줄만).
  Copy To 그림: 지도 EMF 같음 · BMP 는 시간 표지 글자 1px.
- 보정 보고서: 통계 글 · 평균 비교 글자까지 같음. 진짜 인쇄(PDF · 6개 창): 쪽 수 · 크기 같음.

**다름(알려진 것)**
- 그래프: TeeChart 대신 TAChart — 3D 보기는 근사(깊이만), 범례 체크 상자 없음, 막대 쌓기(Stacked) 없음
  (겹침/나란히만), 그라데이션 없음, 자동 눈금 간격은 TeeChart 규칙을 근사. 원본은 GDI+ 로 부드럽게
  (안티앨리어싱) 그려 틀 · 격자 · 그림자 · 글자가 1px 안팎 다름. 파이 크기(2px 작음 · 10px 아래) · 표지 위치는 근사,
  프로파일 표지는 원본보다 5px 아래(TAChart 표지 거리 최소 0). 원본과 견준 «구조 차이»(안티앨리어싱 뺀 픽셀):
  시계열 20,097 → 12,726 · 프로파일 22,775 → 17,360 · 시스템 흐름 21,080 → 13,905 · 빈도 30,135 → 27,000(`tools\cmp_graphs.py` + `imgdiff.py`).
- 보정 자료 창 격자의 고정 칸 색(원본 흰 바탕 · 옅은 선, 이식판 회색).
- 등고선 창 EMF · 인쇄에 엉뚱한 사선 하나(원본 EMF 에도 방향만 다른 사선이 있으나 원본 인쇄에는 안 보임 — 원인 못 잼).
- BMP 파일은 원본 32비트 · 이식판 24비트(그림은 같음).
- MDI 영역의 오목한 2px 테두리 없음(그래프 · 등고선 · 보정 창 크기 4px 차가 여기서 옴), 일부 콤보 상자의 'Default' 색 견본.
- 정방향 슬래시(`C:/…`) 경로로 열면 원본은 제목에 전체 경로, 이식판은 파일 이름만 표시.

## DH 연동 통로

```
Epanet2w_DH.exe "파일.inp" /dhlink=<캐드 쪽 받는 창 핸들(16진)>
```

- 통로: `WM_COPYDATA` · `dwData = $44480001` · `lpData` = UTF-8 글 한 줄(끝 0 없음) ·
  보낼 때 `SendMessageTimeout(SMTO_ABORTIFHUNG, 1000 ms)`.
- 받은 글은 창 처리기에서 **복사만 하고 바로 1을 돌려준 뒤**, 실제 일은 뒤에서 합니다
  (`Application.QueueAsyncCall`). 해석 중이거나 대화창(모달)이 떠 있거나 지도에서 손짓 중이면
  (절점 · 이름표 · 꺾인 점 끌기 · 관 그리기 · 영역 · 확대 네모 · 화면 이동 — `TMapForm.DhBusy`)
  명령은 끝날 때까지 기다렸다가 차례로 합니다(PING 은 바로 PONG · 0.2초마다 다시 봄). 끄는 도중
  `RELOAD` 가 끌던 것을 지워 놓아도 아무 일 없고 · `EXPORT` 가 중간 자리를 보내고 · `SELECT` 가
  도구를 바꿔 끌기를 끊던 것(0.71 검토). 끌기 · 확대 네모 · 화면 이동은 **누른 동안(마우스를 잡은
  동안)만** 기다립니다 — 놓기를 못 받고 잡음을 잃으면(`WM_CANCELMODE` · 다른 창이 잡음 등) 그 자리에서
  끌기를 마무리하고(Esc 때처럼) 명령을 곧 처리(0.71b 재검토 — 전: 끄는 표시가 남아 끝없이 기다림 ·
  휠 버튼 끌기도 누른 동안 마우스를 잡음). 관 · 영역 그리기는 손을 떼도 이어지므로 그동안 기다리는
  명령이 있으면 상태 표시줄에 «캐드 명령 대기 — 그리기를 끝내거나 Esc»(끝내면 곧 처리 · 알림 지움).
- `/dhlink` 가 없으면 창 처리기를 바꾸지 않고, 아래 알림도 보내지 않습니다.

| EPANET → 캐드 | 언제 |
|---|---|
| `HELLO <주 창 핸들 16진>` | 파일을 열고 주 창이 뜬 뒤 한 번(주 창 = 주 메뉴가 달린 `MainForm`) |
| `CAPS RELOADRUN EXPORT PIN TIME RELOADNO` | `HELLO` 바로 뒤 한 번 — 처음 명령 묶음 밖에 이 판이 아는 명령(낱말 단위로 읽음). 받지 못하면(옛 판) 캐드는 `RELOAD` 뒤 `RUN` 을 받아질 때까지 다시 보냄 · EXPORT 를 모르면 EPANET 에서 고친 것은 Run 때만 캐드로 · PIN 을 모르면 «창 분리» 때도 지도 · Browser 가 고정된 채(0.70) · TIME 을 모르면 보고 시각을 맞추지 않음(1206) · RELOADNO 를 모르면(옛 판) 고친 뒤에도 `RELOAD` 를 그대로 다시 읽음(0.71) |
| `EXPORTED <INP 전체 경로>` | `EXPORT` 를 다 쓴 뒤 |
| `EXPORTFAIL <까닭>` | `EXPORT` 를 못 씀 — 까닭은 한 줄(파일을 못 만들면 OS 가 말한 까닭 + 경로 · 0.71b — 전: 원본의 «File not open» 만 · 캐드가 읽는 중이라 약 10초 넘게 바꿔 넣지 못해도 OS 까닭 + 경로 — 원래 파일은 앞 것 그대로 · «캐드로 안 간 고침» 표시 그대로). 사람에게도 상태 표시줄 «EXPORT 실패 — 고친 것이 캐드로 못 감: …»(그동안 캐드의 `RELOAD` 는 `RELOADNO`) |
| `SEL LINK <ID>` · `SEL NODE <ID>` · `SEL NONE` | 고른 것이 바뀔 때(지도 클릭 · Browser · 찾기 — 모두 `TBrowserForm.UpdateBrowser` 에서). 같은 것을 연달아 보내지 않음 · 파일을 열 때 저절로 고른 것은 보내지 않음 |
| `RUN <임시 INP 전체 경로>\|<결과 파일 전체 경로>` | 해석 성공(경고 포함) 뒤 — 결과를 읽고 지도를 새로 그린 다음 |
| `RUNFAIL <상태 글>` | 해석 실패 — Run Status 창에 찍힌 글 그대로, 결과가 정해지는 순간 |
| `CHANGED` | 고침 표시(HasChanged)가 거짓 → 참으로 바뀔 때 한 번. 지도에서 손짓 중(끄는 중 등)이면 놓은 뒤 한 번(0.71 검토 — 전: 끄는 동안 0.25초마다 `CHANGED` → 캐드 `EXPORT` 가 거듭 끼어듦) · `RELOADNO` 바로 뒤에도 한 번 |
| `RELOADNO` | `RELOAD` · `RELOADRUN` 을 받았으나 마지막 `EXPORT`(또는 다시 읽기) 뒤에 고친 것(아직 캐드로 안 간 고침)이 있어 다시 읽지 않음 — `RELOADRUN` 이면 해석도 안 함 · 바로 뒤 `CHANGED`(캐드가 `EXPORT` 로 받아 가서 다시 보냄). 고침 기준은 고침 표시만이 아니라 «마지막 EXPORT 뒤 고침»(File › Save 가 고침 표시를 꺼도 남음 · `DhLink.DhDirty`). 손짓 중이라 미뤘던 `RELOAD` 도 놓은 뒤 같은 규칙. File › Save 는 감시(0.25초)가 아직 못 본 고침(고치고 곧바로 저장)도 남기고 `CHANGED` 를 보냄(`DhLink.DhSaving` · 0.71b). 속성 창 글 칸 · 고르기 칸에 치던 값(Enter 전)은 원본이 창을 떠날 때(`FormDeactivate`)처럼 먼저 확정 → 고친 것이라 `RELOADNO` · 잘못된 값이면 오류 창 없이 상태 표시줄 «속성 창 값이 틀림 — 고친 뒤 캐드가 다시 보냄» · 곧 `RELOADNO` · 치던 값은 편집 칸에 그대로(다시 읽어 말없이 버리지 않음 · 0.71b 3차 G4 — 오류 창이 캐드 뒤에 가려지면 사람이 닫을 때까지 `RELOADNO` 가 늦어졌음). 장면: 절점 하나를 끌고 곧 다른 것을 끄는 동안 캐드가 첫째를 받아 고쳐 다시 보내면(큰 망 몇 초) 둘째 고침이 다시 읽기에 말없이 사라지던 것(0.71 · 캐드와 같은 약속) |
| `ADDON PUMP\|VALVE <x> <y> <gap> <관 ID>` | 펌프 · 밸브 도구로 절점이 아닌 관(Pipe) 위를 찍었을 때 — EPANET 은 링크를 만들지 않고 부탁만(관을 끊어 절점 둘 사이에 넣는 일은 캐드 · 다시 보낸 INP 를 읽으면 생김). x · y = 찍은 자리를 관(꺾인 점 포함) 위로 내린 지도 좌표 · gap = 화면 16 px 길이(프로토콜 호환으로 계속 보내지만 **캐드는 무시하고 고정 0.1 m** 를 씀 — 펌프 · 밸브 기호는 링크 가운데에 고정 픽셀 크기로 그려지므로 모두 같은 크기가 되게) · 숫자는 소수점 «.» · 도구는 그대로(1205) |
| `ADDON JUNC <x> <y> 0 <관 ID>` | 절점 도구로 관 위(절점 아님 · Pipe)를 찍었을 때 — 자유 절점을 만들지 않고 부탁만. x · y = 관 위로 내린 점. 캐드가 관(과 캐드 선)을 그 점에서 끊고 RELOAD. 빈 곳은 원본대로 새 절점(`CHANGED` → 캐드가 `EXPORT` 로 받아 감 · 1206) |
| `ADDON RES\|TANK <x> <y> 0 <절점 ID>` | 배수지 · 탱크 도구로 기존 절점(Junction)을 찍었을 때 — 새로 만들지 않고 부탁만. x · y = 그 절점 좌표. 캐드가 그 절점을 배수지 · 탱크로 바꾸고 RELOAD. 빈 곳 · 절점이 아닌 노드 위는 원본대로 새 배수지 · 탱크(1206) |
| `TIME <k>` | 사람이 EPANET 에서 보고 시각을 바꿀 때(Browser 시각 목록 · 스크롤 막대 · 재생(Animate) · 되감기 — 모두 `TimeListBoxClick`). k = 시각 목록 차례(0 = 첫 보고 시각 · 원본 `CurrentPeriod`). 첫 바뀜에서 0.3초 뒤 그사이 마지막 값만(재생 중에도 0.3초에 한 번 · `DhLink.DhTimeChanged`). 캐드가 보낸 `TIME` 을 따른 것은 되보내지 않음(1206 «보고 시각 맞추기»). 보낼 때의 시각을 보내고 해석 결과가 없으면 안 보냄 · `RELOAD` · `RUN` 을 시작할 때 기다리던 것은 버림(0.71 검토 — 전: 바꾼 직후 온 RELOAD · RUN 뒤에 낡은 시각이 감) |
| `PONG` | `PING` 에 대한 답 |
| `BYE` | 꺼질 때(창 닫기 · File › Exit — `FormClose`). 보낸 뒤엔 캐드 명령을 하나도 처리하지 않음(줄도 비움 · 0.71b 3차 G1). 바꿔 넣기를 기다리는 `EXPORT` 가 있으면 닫기를 그 뒤로 미뤄 다 쓴 파일의 `EXPORTED` 가 늘 `BYE` 앞. 윈도 끄기 · `Application.Terminate` 처럼 폼을 닫지 않고 끝나면 `BYE` 를 보내지 않음(캐드는 창 · 프로세스가 사라진 것으로 앎) |

| 캐드 → EPANET | 하는 일 |
|---|---|
| `SELECT LINK <ID>` · `SELECT NODE <ID>` | 찾기(View › Find)와 같은 일을 창 없이: 고르기 모드 · 지도에서 보이게 옮김 · Browser 현재 객체. 없는 ID 는 조용히 무시 · `SEL` 을 되돌려 보내지 않음 |
| `RELOAD <INP 전체 경로>` | 저장 물음 없이 다시 열기. 지도 확대 범위 유지(새 망이 그 범위와 안 겹치면 전체 보기 · 휠로 전체 범위보다 줄인 화면도 그대로 — 확대 % 는 새 전체 범위 기준으로 다시 잼 · 1206) · Browser 종류와 고른 것 유지 · 최근 파일 목록 안 바꿈 · 끝나면 고침 표시 없음 · 꺾인 점 고치기(Select Vertex) 중이었고 같은 ID 링크가 남아 있으면 그 모드 그대로(고른 꺾인 점 차례까지 · 0.71 검토). **마지막 `EXPORT` 뒤에 고친 것이 있으면 다시 읽지 않고 `RELOADNO` + `CHANGED`**(0.71) |
| `RUN` | Project › Run Analysis 와 같음. 성공하면 Run Status 창이 저절로 닫힘 · 실패하면 창이 남음 |
| `EXPORT <INP 전체 경로>` | 지금 관망을 지도까지(File › Export › Network 와 같음 · 좌표 = Map Dimensions 의 자릿수) 그 파일에 쓰고 `EXPORTED` · 고침 표시를 끔(다음 고침에 `CHANGED` 를 다시 보내게). 캐드는 `CHANGED` 를 받으면 0.4초 모아 보내고, 받은 INP 를 보낸 관망과 견줘 값 · 모양을 도면에 넣음(1205). 같은 폴더의 `<이름>.tmp` 에 다 쓴 뒤 원래 이름으로 바꿔 넣음(`MoveFileEx`) — 읽는 쪽은 늘 `[END]` 까지 온전한 파일. 캐드가 원래 파일을 읽는 중이라 못 바꾸면(큰 망 · NAS) 0.1초마다 약 10초까지 다시 — 그동안 메시지를 돌려 화면은 멈추지 않고 PING 은 곧 답 · 다른 캐드 명령은 줄에서 기다리고 창 닫기는 끝난 뒤로 · 고침 표시는 쓰기 앞에 꺼 그사이 사람이 고친 것은 «캐드로 안 간 고침»(다음 `RELOAD` 는 `RELOADNO`) · 끝내 못 쓰면 `EXPORTFAIL` · .tmp 지움 · 앞 고침 표시를 되살림(0.71b 재검토 Q1 · 그사이 망이 그대로일 때만 — 3차 G1). 기다리는 동안 망을 바꾸는 메뉴(File › New · Open · 최근 파일 · Import › Network · Map · Scenario)는 막고 상태 표시줄 «캐드로 보내는 중 — 잠시 뒤 다시» · File › Exit · 창 닫기는 끝난 뒤로 · 저장 물음은 «보내는 중인 고침»도 고친 것으로 봄 · 윈도 끄기 물음엔 «아니오»(미룸) · 다른 일이 낸 예외는 원래처럼 오류 창으로 알리고 계속 기다림(전: 이 `EXPORT` 가 답 없이 끝남) · 그사이 모달 창(해석 · 메시지 창)이 뜨면 닫힐 때까지 10초 한도도 멈춤 — 캐드는 기다리고 다시 부탁함(3차 G1 · G3). 쓰는 중 예외에도 파일을 닫아 .tmp 가 남지 않음(3차 G2). 마지막 `EXPORT` 뒤 고친 것이 없고(`DhDirty` 아님) 그때 쓴 그 경로 파일이 그대로(크기 · 고친 시각)이며 그 뒤 망을 새로 열지 않았으면 다시 쓰지 않고 `EXPORTED` 만(0.71b 재검토 N1 — 캐드는 `EXPORTED` 를 받을 때까지 같은 `EXPORT` 를 다시 부탁함 · 전: 쓰는 사이 닿은 같은 부탁이 파일을 처음부터 다시 써 캐드가 잘린 INP 를 받을 수 있었음) |
| `RELOADRUN <INP 전체 경로>` | `RELOAD` 다음 `RUN` 을 한 명령으로(차례로). 큰 관망에서 `RELOAD` 뒤 따로 보낸 `RUN` 은 EPANET 이 다시 읽는 동안 보내는 쪽 1초 제한을 넘겨 사라졌다(2026-12-04 · 관 59,513 · 9번 중 9번 해석 안 됨) — 캐드는 `CAPS` 로 이 명령을 아는 판에만 씀. `RELOAD` 와 같은 `RELOADNO` 규칙(그때는 해석도 안 함 · 0.71) |
| `ARRANGE` | Window › Arrange 와 같음(주 메뉴에 `WM_COMMAND` 를 보내도 같은 일을 함) |
| `PIN 0` · `PIN 1` | Network Map · Browser 고정 끄기 · 켜기(JACK 1205 «창 분리»). `PIN 0` = 원본처럼 마우스로 옮기고 크기 바꿈(`DhPin` 의 창 처리는 남되 아무것도 안 막음) · `PIN 1` = 다시 고정. 기본(HELLO 때) = 고정 · 마지막 상태가 그 뒤 고정되는 창에도 그대로. 캐드가 «창 분리»면 연결 직후 `PIN 0`. `0` · `1` 밖의 값은 무시(0.70) |
| `TIME <k>` | 보고 시각을 k 번째로(0 = 첫 보고 시각 · 원본 `CurrentPeriod` · Browser 시각 목록 차례) — 사람이 목록에서 고를 때와 같은 길(`TBrowserForm.TimeListBoxClick`: 지도 색 · 흐름 화살표 · 시간 범례 · 질의 · 속성 창 값 · 그 뒤 여는 표 · 그래프의 시각). 해석 결과가 없거나 k 가 목록 밖 · 수가 아니면 무시. 따르는 동안 조용히(`DhBeginQuiet`) — `TIME` 을 되보내지 않고, 사람이 바로 앞에 바꿔 기다리던 값도 버림(`TMainForm.DhTime` · 1206) |
| `PING` | `PONG` 을 돌려줌 |

- 해석 중에 온 `WM_CLOSE` 는 해석(과 RUN/RUNFAIL 알림)이 끝난 뒤에 처리합니다.
- `/dhlink` 로 띄우면 지도에서 휠 = 캐드처럼 확대 · 축소(커서 밑 점 고정 · 한 칸 1.25배 · 전체 범위의 1% ~ 원본 확대 한도) · 휠 버튼 끌기 = 화면 이동(고른 도구는 그대로). 원본 휠(두 배 · 앞 단계로만 · 전체 범위에서 멈춤)은 혼자 띄울 때 그대로(JACK 1205).
  - 줄이기 한계(JACK 1206 «최초 디멘션 때문에 휠로 줌아웃이 한계»): 원본은 전체 범위(Map Dimensions — 처음 연 망의 좌표 범위)에서 멈춰, 그 밖에 놓은 절점은 다시 열 때까지 볼 수 없었음 → 연동 중 휠은 전체 범위의 1%(`DHMINZOOMRATIO` · 폭 100배)까지. 100% 를 건너가는 한 칸은 100% 에서 멈춤(전체 범위 배율로 돌아오게).
  - 확대 단계 맞춤(`TMapForm.DhSetZoom` — 휠 · `RELOAD`): `ZoomIndex` 0 = 전체 범위 배율 그대로일 때만(개관 지도의 빨간 네모 · 이름표 자리 · 확대 % 가 이것을 봄) · 그 밖은 1 이상이고 `ZoomFactor[ZoomIndex]` = 지금 배율 · 앞 단계 가운데 새 배율보다 덜 줄이지 않은 것은 버림. 전체 범위보다 줄였으면 확대 % 는 100 아래(예: 41%) · View › Zoom Out(도구 단추 · 메뉴)은 흐림 — 앞 단계(전체 범위)로 가면 오히려 확대라서(`UpdateZoomFactor` · `GoZoomOut` 이 같은 규칙 · 연동 중만). Zoom In 뒤의 Zoom Out 은 그 앞 단계(줄인 배율)로. Full Extent 는 원본대로 전체 범위. 개관 지도의 빨간 네모는 지금 화면 그대로 — 개관 지도를 다 덮으면(전체 범위보다 줄임) 숨김(어디를 눌러도 네모 끌기가 되던 것) · 반쯤 나가면 나간 변을 안쪽 끝에 그림(연동 중만 · 0.71 검토).
  - 휠 좌표: LCL 은 `OnMouseWheel` 의 `MousePos` 를 이미 클라이언트 좌표로 줌(VCL 은 화면 좌표) — 원본처럼 `ScreenToClient` 를 또 하면 창이 화면 왼쪽 위가 아닐 때 기준점이 어긋나고 도킹 자리(화면 오른쪽)에서는 아예 확대가 안 됐음 → 두 경우(연동 · 혼자) 모두 `MousePos` 그대로(1205).
- `/dhlink` 로 띄우면 Esc(초점이 지도 · Browser · 속성 창 · 다른 MDI 창 어디든): 그리던 관 · 펌프 · 밸브 · 영역 취소 · 강조 풂 · 도구 = Select Object(단추 눌림까지) · 캐드에 `SEL NONE`(캐드 강조도 지움). 그 뒤 캐드가 `RELOAD` 해도 다시 고르지 않음(무엇을 고를 때까지). 키는 그대로 흘려 원본의 Esc 일도 함(속성 목록의 Esc = 속성 창 닫기). 속성 창에서 값을 고치는 중(글 칸 · 고르기 칸)이면 원본대로 그 편집 취소만 · 모달 창과 주 창 밖에 뜬 창(찾기 등)의 Esc 는 원본 그대로(1205).
- `/dhlink` 로 띄우면 `RELOAD` 뒤에도 추가 도구(절점 · 배수지 · 탱크 · 관 · 펌프 · 밸브)는 그대로 둠(원본은 다시 열면 Select Object) — `ADDON` 뒤 캐드가 나눠 다시 보내도 다음 관에 이어 찍게(1205 · 관 도구는 1206 부터 다시).
- `/dhlink` 로 띄우면 Network Map · Browser 창은 마우스로 옮기거나 크기를 바꿀 수 없습니다(`DhPin` — 제목줄 · 크기 테두리가 `HTBORDER` · 창 메뉴의 Move/Size 막음). Arrange · 프로그램이 놓는 자리는 그대로. 도킹 경계 바로 옆이라 잘못 끄는 일이 잦았음(JACK 1205). 캐드가 «창 분리»(EPANET 을 보통 창으로 따로 띄움)면 `PIN 0` 으로 풀어 원본처럼 쓰고, `PIN 1` 로 다시 고정(0.70).
- `/dhlink` 로 띄워도 **EPANET 의 모양 편집은 원본 그대로**(JACK 1206 «EPANET의 원래기능은 다되어야해» · «epanet연동하기 모드면 양방향 링크되어야해»): 절점 끌기 · 꺾인 점(Select Vertex) · 관 · 펌프 · 밸브 그리기(절점 → 절점) · 빈 곳에 절점 · 배수지 · 탱크 · 지우기(Edit › Delete · Del · 오른쪽 메뉴 · Browser [Delete] · 영역 — 원본 확인 창) · Browser [Add] · 속성 창 ID · 좌표 · 양 끝 절점 · 방향 바꾸기(Reverse) · File › Import › Map · Scenario(좌표 · 꺾인 점 포함) · Auto-Length. 고치면 고침 표시(HasChanged) → `CHANGED` → 캐드가 `EXPORT` 로 지도까지 든 INP 를 받아 도면에 넣음(캐드 쪽 몫). 연동에만 있는 것은 위 `ADDON`(관 위 펌프 · 밸브 · 절점 · 절점 위 배수지 · 탱크 — 캐드가 관을 나눔) · Esc · 휠 · 고정(`PIN`)뿐.
  - 원본 버그 고침(0.71 검토 · 혼자 띄울 때도): File › Import › Map 이 끝에 모든 링크의 꺾인 점을 뒤집어(`ReverseVertexLists`) 지도 파일에 없는 관의 꺾인 점 차례가 바뀌던 것 · Import Scenario 의 `[VERTICES]` 가 옛 꺾인 점 앞에 거꾸로 붙던 것 → 두 길 모두 파일에 나온 링크만 그 링크의 꺾인 점을 파일 것으로 바꿈(파일 차례 · `Uimport.ReverseImported`). Auto-Length 의 `UpdatePipeLengths` — `if not ObjType in [...]`(괄호 없어 `(not ObjType) in` 으로 읽힘) 고침 · 길이가 바뀌면 고침 표시(캐드로 가게) · 절점을 실제로 옮겼을 때만 다시 셈(0.71b — 전: 고른 절점을 누르기만 해도 이어진 관 길이를 다시 재 바꿈). 놓기를 잃은 끌기(끄는 표시가 남음)에서 빈 곳을 누르고 놓으면 `UpdateBrowser(-1, -1)` → Access violation 창 → 새 누름은 새로 시작 · 강조 없는 것은 놓아도 처리 안 함(0.71b).
  - 0.70 은 «모양의 주인 = 캐드»로 이 편집들을 연동 중 막았으나(`DhShapeLocked` · 흐린 단추 · 읽기만 줄 · 시나리오 좌표 건너뛰기) JACK 1206 실사용에서 «노드를 움직이거나 하는게 안되»라 막는 코드를 모두 걷어냄. 0.70 의 다른 고침(속성 창 `Resize` · `DhAppProc` 깜박임 · `PIN` · 휠 · Esc · `ADDON` 넓힘 · 0.1 m 펌프 기호 고르기 · RELOAD 뒤 절점 표시 켤 때 대화 없음)은 그대로.
- 지도에서 펌프 · 밸브 기호 가운데 ±(SYMBOLSIZE + 선 굵기) px 안을 찍으면 절점보다 먼저 그 링크가 잡힙니다(`DhFindSymbol` · 1205). 그래서 0.1 m 펌프 · 밸브의 양 끝 절점(화면에서 한 점에 겹침)은 지도 클릭이 아니라 Browser 목록으로 고릅니다.
- Lazarus(LCL)는 앱이 뒤로 갈 때 제 창들의 맨 위(TOPMOST)를 스스로 풉니다(`RemoveStayOnTopFlags` — 원본 델파이는 안 그럼). 캐드가 도킹 자리에 맨 위로 겹쳐 둔 창이 캐드 뒤로 숨던 까닭이라, 캐드 쪽(`EpaDock.Track`)이 풀린 것을 보면 다시 겁니다. EPANET 쪽도 `DhAppProc`(숨은 앱 창의 `WM_ACTIVATEAPP 0` 을 가로챔)가, 앞으로 가는 앱이 통로 상대(캐드)이고 캐드에 모달 창이 없으면 LCL 이 푼 맨 위를 같은 메시지 안에서 바로 되걸고(그사이 그림 없음 = 깜박임 없음), 다른 프로그램으로 가면 원본대로 풉니다(0.69). 되거는 것은 도킹(`PIN 1` · 기본) 때만 — 창 분리(`PIN 0`)면 맨 위 폼(속성 창 · 개관 지도 · 찾기 · 질의 · 그래프 · 표 선택)이 캐드 위에, 이어 다른 프로그램 위에까지 남으므로 원본대로 풂. 앞 창이 없을 때(`GetForegroundWindow` = 0 — 작업표시줄 · Alt+Tab 처럼 다른 스레드가 일으킨 전환)도 되걸지 않음(도킹이면 캐드 따라가기가 0.3초 안에 다시 걺 · 0.70).
- 같은 `RELOADRUN <파일>` 이 이미 큐에서 기다리고 있으면 새로 온 것은 버립니다(캐드는 한 파일 이름으로 갈아 쓰므로 기다리는 쪽이 실행될 때 최신 내용을 읽음). `RUN` 도 `RUN` · `RELOADRUN` 이 기다리고 있으면 버립니다 — 같은 해석을 거듭하지 않게.

## 시험 도구

| 도구 | 하는 일 |
|---|---|
| `tools\lfmcheck` (`python tools\mklfmcheck.py` → `lazbuild tools\lfmcheck\lfmcheck.lpi`) | LFM 42개를 실제 폼 클래스로 읽어 없는 속성 · 잘못된 값 · 없는 이벤트 처리기를 찾음 |
| `tools\compare_run.py <net> <작업폴더>` | 원본 · 이식판으로 같은 파일을 해석해 INP · 보고서 · 결과를 비교 |
| `tools\smoke_run.py` · `smoke_ui.py` · `smoke_dialogs.py` · `smoke_charts.py` | 메뉴를 눌러 창을 캡처(원본 · 이식판 공통) |
| `tools\linktest.py <exe> <INP/net> <출력> <링크 ID> <노드 ID> [Find 링크 ID] [Find 노드 ID]` | DH 통로 전체: HELLO · SELECT(되돌림 없음 · 화면 캡처) · Find → SEL · 연달아 같은 것 금지 · RELOAD · RUN 두 경로 · Arrange(주 메뉴 WM_COMMAND 와 `ARRANGE`) · Map · Browser 고정(HTBORDER) · `CAPS` 의 PIN · `PIN 0` → 원본 끌기 자리(HTCAPTION · 크기 테두리) · RELOAD 뒤에도 풂 · `PIN 1` → 다시 고정 · CHANGED(속성 창에서 관경 고침 — 처음만 · RELOAD 뒤 다시 · 관망에 그 값만) · 고친 뒤 EXPORT 전 RELOAD → RELOADNO + CHANGED · 망 그대로 · 저장 물음 없음 · EXPORT 뒤 RELOAD → 다시 읽음 · 고친 뒤 RELOADRUN → RELOADNO · 해석 안 함(0.71) · CAPS 에 RELOADNO · PING · BYE · (1205) 휠 기준점(커서 밑 월드 좌표 = 상태 표시줄 X,Y) · 화면 오른쪽 아래(900×1000 도킹 크기)에서 휠 확대 · Esc(지도 · Browser 목록 · 그리던 밸브) → `SEL NONE` · Select Object · RELOAD 뒤 안 고름 · 펌프/밸브 도구로 관 위 → `ADDON` · 도구 그대로(RELOAD 뒤에도) · 절점 도구 관 위 → `ADDON JUNC` · 배수지/탱크 도구 절점 위 → `ADDON RES/TANK` · 0.1 m 펌프 기호 선택 · (1206) TIME: 해석 결과 없으면 무시 · CAPS 에 TIME · TIME 2 → 보고 시각 2(목록 · 스크롤 막대 · 지도 시간 범례) · 되보냄 없음 · 범위 밖 · 수 아님 · 빈 값 무시 · 사람이 스크롤 막대로 세 번 바꿈(WM_HSCROLL) → TIME 5 한 번(0.3초 묶음) · TIME 0 · (1206) 모양 편집 원본대로: 빈 곳 절점 · 배수지 · 탱크(찍은 자리) · 절점 끌기(놓은 자리) · 꺾인 점(Select Vertex + Insert 두 번) · 관 · 밸브 도구 절점 → 절점 · Browser [Delete] · 지도 Del · 영역 지우기(확인 창 Yes) · Browser [Add] · 속성 창 X 좌표 · ID(절점 · 관) · Start Node · Import Map(파일에 없는 관의 꺾인 점 셋 차례 그대로 · 파일의 꺾인 점 둘은 파일 차례로 그 관 것을 바꿈 · 0.71) · Import Scenario A([COORDINATES] 맨 앞 — 전: FPC 예외 · 꺾인 점 둘 파일 차례) · B([QUALITY] 뒤) — 편집마다 CHANGED · 앞뒤 EXPORT 를 견줘 바뀐 내용이 실림(기준을 매번 잼) · 다른 창 없음 · 끝나면 RELOAD · 절점 없는 영역 지우기 → 원본 확인 창 · 관경 고침 → 관경만 · (1206) 휠 줌 아웃: 100% → 80% · 1% 끝(폭 100배) · 커서 밑 점 고정 · 100% 에서 한 번 멈춤 · 전체 범위보다 줄이면 Zoom Out 흐림 · Zoom In → Zoom Out = 앞 단계 · 흐린 Zoom Out + 누름 → 그대로 · 전체 범위 밖 새 절점을 휠로 찾아가 고름 · RELOAD(같은 망 · 커진 망 — `[BACKDROP] DIMENSIONS` 를 빼 전체 범위가 정말 커짐을 먼저 잼)가 줄인 화면을 지킴 · 전체 범위(100%)에서 커진 망 RELOAD → 화면 그대로 · 확대 % 100 넘음 · Zoom Out 켜짐 · 확대 % = 새 전체 범위 기준 · 뒤로 갈 때 맨 위(숨은 앱 창 WM_ACTIVATEAPP 0: 상대 스레드 → 유지 · 작업표시줄 스레드 → 풂 · PIN 0 + 속성 창 → 상대로 가도 풂 · PIN 1 + 속성 창 → 유지 · 앞 창이 없거나 잠겼으면 «판정 못 함» — 통과로 안 셈) · 속성 창 크기(한 번에 넓힘 · 좁힘 · 조금씩 넓힘 · 열린 채 바꿈 → 칸 너비 = 격자 − 0열 − 1 · 예외 창 없음) · 창 메시지만(진짜 마우스 · 키보드 안 움직임) · 휠은 그 화면 점 밑이 시험이 띄운 EPANET 창일 때만 보냄(LCL 은 휠을 점 밑 창으로 넘김 — 다른 프로그램 창이 지도를 가리면 지도가 보이는 자리를 골라 씀 · 그런 자리가 없으면 안 보내고 «판정 못 함») · 휠 버튼 끌기 도중 진짜 마우스가 움직였으면 «판정 못 함» · (0.71 검토) 손짓 중 캐드 명령: 절점을 끄는 동안 CHANGED 없음 → 놓은 뒤 한 번 · 끄는 도중 EXPORT → 놓은 뒤 EXPORTED(놓은 자리) · 끄는 도중 RELOAD → 놓은 뒤 RELOADNO + CHANGED · 끈 자리 그대로 · 꺾인 점 Insert → 캐드 EXPORT · RELOAD → Insert = 둘(고치기 모드 이어짐) · 시험 창 맨 위(TOPMOST)는 도구 단추 누를 때 · 휠 보낼 때만 · 고친 망을 되돌릴 때는 EXPORT 다음 RELOAD(`cad_reload`) · (0.71b 재검토) Auto-Length(상태 표시줄 오른쪽 메뉴로 켬 — 파일을 열 때마다 원본이 끔): 끌면 다시 셈 · 다시 읽고 고른 절점을 누르기만 → 관 길이 그대로 · CHANGED 없음 · 시각을 바꾼 0.3초 안에 캐드 RUN → TIME 안 보냄 · 시각을 바꾸고 곧바로 Project › Run Analysis → 해석 중(Run Status 창)엔 TIME 안 보냄 · 속성 창 글 칸에 치던 중(Enter 전) RELOAD → 확정 · RELOADNO + CHANGED · 값 남음 · 잘못된 값 → 원본 오류 창 뒤 RELOADNO · File › Save(출력 폴더의 .net 복사본 — 시험 망이 .net 일 때) 뒤 RELOAD → RELOADNO · 고치고 곧바로 Save(감시 0.25초 사이) → CHANGED · RELOADNO · 없는 폴더로 EXPORT → `EXPORTFAIL <OS 까닭> <경로>` · 상태 표시줄 «EXPORT 실패» · 그리는 중(밸브 — 손 뗌) RELOAD · EXPORT → 기다림 · 상태 표시줄 «캐드 명령 대기» · Esc 뒤 곧 처리 · 알림 지움 · 개관 지도(찍은 그림 · 창 메시지): 전체 범위보다 줄이면 빨간 네모 숨김 · 끌어도 지도 그대로 · Zoom In 두 번 → 네모 · 네모 끌면 지도 옮김 · 화면을 전체 범위 왼쪽 밖으로 → 나간 변을 안쪽 끝에(세로 빨간 줄) · (N1) 고친 뒤 같은 EXPORT 를 곧바로 두 번 × 3 → 0.5 ms 마다 읽은 파일이 늘 `[END]` 로 끝남 · 파일을 열어 둔 채(캐드가 읽는 중처럼) EXPORT → 여는 동안 답 없음 · PING 곧 PONG · 화면 답함 · 그사이 속성 창에서 고침 → CHANGED · 파일 앞 것 그대로 · 닫으면 EXPORTED(고치기 전 값) · 이어 RELOAD → RELOADNO · (Q1) 10초 넘게 열어 두면 EXPORTFAIL · .tmp 안 남음 · RELOAD → RELOADNO(고침 표시 지킴) · 열어 둔 채 같은 EXPORT 를 한 번 더 → 끼어들지 않고 차례로 · 둘째는 다시 안 씀 · (3차 G1) 기다리는 동안 File › New · Open → 막힘 · 상태 표시줄 알림 · 창 안 뜸 · 캐드 파일 = 빈 망 아님 · 윈도 끄기 물음 → «아니오» · 끝난 뒤엔 원래 답 · 따로 띄운 EPANET 에서 기다리는 동안 File › Exit → 닫기 미룸 · 고친 값이 캐드 파일에 들어간 뒤 `BYE` · 종료 코드 0 · 오류 창 · .tmp 없음 · 잘못된 값(abc)을 치던 중 RELOAD → 오류 창 없이 상태 표시줄 알림 · 곧 RELOADNO · 치던 값 그대로(3차 G4) · 고친 것 없이 같은 EXPORT → 다시 안 씀(고친 시각 · 파일 번호 그대로) · 파일을 밖에서 바꾼 뒤 · 다시 읽은 뒤엔 다시 씀 · 누른 채 잡음을 잃음(`WM_CANCELMODE`) → EXPORT 곧(끈 자리) · RELOAD 곧 · 잃은 채 곧바로 빈 곳 누름 · 놓음 → 오류 창 없음 · 그림 견줌은 지도 그림 자리만(상태 표시줄 · 지도 창의 자식 창 — FlyOver 이름표 · 범례 — 빼고) · 깜박이는 강조는 Esc 로 풂 · 지도 X,Y 칸으로 견줄 땐 옆 점을 먼저 보냄(LCL 은 같은 자리 움직임을 버림) |
| `tools\linktest.py fail <exe> tools\linktest_fail.inp <출력>` | 해석 실패: RUNFAIL(창이 떠 있는 동안) · Run Status 창 남음 |
| `tools\linktest.py view <exe> tools\linktest_view.inp <출력>` | RELOAD 확대 범위: 겹치면 유지 · 안 겹치면 전체 보기 |
| `tools\linktest.py big <exe> <출력> [관 수]` | 큰 격자 관망(기본 6만 관): `CAPS` · `RELOADRUN` 한 명령으로 해석까지 · 해석은 한 번만 |
| `tools\linkbench.py <exe> <출력> [관 수 …]` | 관망 크기별 열기 · 다시 읽기 · 해석 시간(격자 관망을 만들어 통로로 잼) |
| `tools\smoke_files.py <작업폴더> [net …]` | Save As · Export · Import · 엇갈려 열기를 원본 · 이식판에 시켜 바이트로 견줌(EMF 는 그려서) · 망을 안 주면 Net1 ~ 3 + 한글 ID 망 · «한글 폴더» 안에서 |
| `tools\smoke_copy.py <작업폴더> [net] [--calib] [--clipboard]` | 6개 창의 Copy To(파일 × Bitmap · Metafile · Data) 견주기 · `--calib` = 보정 자료 등록 + 보고서 세 쪽 |
| `tools\smoke_print.py <작업폴더> [net]` | 기본 프린터가 «Microsoft Print to PDF» 일 때만 — 쪽 수 · 크기 · 글 조각 견주기(프린터 설정은 안 바꿈) |
| `tools\cmp_graphs.py <exe> <net> <출력> <작업폴더> [종류 …]` | 그래프 창을 640×440 으로 맞춰 캡처(원본 · 이식판 공통) |
| `tools\imgdiff.py <원본폴더> <이식판폴더> <출력>` | 같은 이름 PNG 의 다른 픽셀 · 구조 차이(안티앨리어싱 뺌) · 비교 그림(`CROP_TOP=31` = 제목 막대 뺌) |

- 화면을 쓰는 시험은 하나씩 돌립니다(둘을 동시에 돌리면 Net2 지도 축척이 흐트러진 일이 있었음).
- `lfmcheck` 는 `bin\tools\epanet2.dll` 이 있어야 돕니다(`bin\epanet2.dll` 을 복사).
- `smoke_copy --calib` · `smoke_print`(등고선 인쇄)는 사용자 클립보드를 비웁니다(원본도 등고선 인쇄 때 비움).

시험 도구는 APPDATA · TEMP 를 따로 두고 띄우므로 사용자의 `epanet2.ini` 를 건드리지 않습니다.
