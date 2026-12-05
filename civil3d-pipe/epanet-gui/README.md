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
| `Uimport.pas` | FPC `TStringList.Find` 는 `Sorted` 가 거짓이면 예외(원본은 `Sort` 만) → Import Map · Scenario 의 오류 창 |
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
  (`Application.QueueAsyncCall`). 해석 중이거나 대화창(모달)이 떠 있으면 명령은 끝날 때까지
  기다렸다가 차례로 합니다(PING 은 바로 PONG).
- `/dhlink` 가 없으면 창 처리기를 바꾸지 않고, 아래 알림도 보내지 않습니다.

| EPANET → 캐드 | 언제 |
|---|---|
| `HELLO <주 창 핸들 16진>` | 파일을 열고 주 창이 뜬 뒤 한 번(주 창 = 주 메뉴가 달린 `MainForm`) |
| `CAPS RELOADRUN EXPORT PIN` | `HELLO` 바로 뒤 한 번 — 처음 명령 묶음 밖에 이 판이 아는 명령(낱말 단위로 읽음). 받지 못하면(옛 판) 캐드는 `RELOAD` 뒤 `RUN` 을 받아질 때까지 다시 보냄 · EXPORT 를 모르면 EPANET 에서 고친 것은 Run 때만 캐드로 · PIN 을 모르면 «창 분리» 때도 지도 · Browser 가 고정된 채(0.70) |
| `EXPORTED <INP 전체 경로>` | `EXPORT` 를 다 쓴 뒤 |
| `EXPORTFAIL <까닭>` | `EXPORT` 를 못 씀 |
| `SEL LINK <ID>` · `SEL NODE <ID>` · `SEL NONE` | 고른 것이 바뀔 때(지도 클릭 · Browser · 찾기 — 모두 `TBrowserForm.UpdateBrowser` 에서). 같은 것을 연달아 보내지 않음 · 파일을 열 때 저절로 고른 것은 보내지 않음 |
| `RUN <임시 INP 전체 경로>\|<결과 파일 전체 경로>` | 해석 성공(경고 포함) 뒤 — 결과를 읽고 지도를 새로 그린 다음 |
| `RUNFAIL <상태 글>` | 해석 실패 — Run Status 창에 찍힌 글 그대로, 결과가 정해지는 순간 |
| `CHANGED` | 고침 표시(HasChanged)가 거짓 → 참으로 바뀔 때 한 번 |
| `ADDON PUMP\|VALVE <x> <y> <gap> <관 ID>` | 펌프 · 밸브 도구로 절점이 아닌 관(Pipe) 위를 찍었을 때 — EPANET 은 링크를 만들지 않고 부탁만(관을 끊어 절점 둘 사이에 넣는 일은 캐드 · 다시 보낸 INP 를 읽으면 생김). x · y = 찍은 자리를 관(꺾인 점 포함) 위로 내린 지도 좌표 · gap = 화면 16 px 길이(프로토콜 호환으로 계속 보내지만 **캐드는 무시하고 고정 0.1 m** 를 씀 — 펌프 · 밸브 기호는 링크 가운데에 고정 픽셀 크기로 그려지므로 모두 같은 크기가 되게) · 숫자는 소수점 «.» · 도구는 그대로(1205) |
| `ADDON JUNC <x> <y> 0 <관 ID>` | 절점 도구로 관 위(절점 아님 · Pipe)를 찍었을 때 — 자유 절점을 만들지 않고 부탁만. x · y = 관 위로 내린 점. 캐드가 관(과 캐드 선)을 그 점에서 끊고 RELOAD. 빈 곳은 막힘 — 새 절점 없이 안내만(아래 «연동 중 모양 편집 막음» · 0.70) |
| `ADDON RES\|TANK <x> <y> 0 <절점 ID>` | 배수지 · 탱크 도구로 기존 절점(Junction)을 찍었을 때 — 새로 만들지 않고 부탁만. x · y = 그 절점 좌표. 캐드가 그 절점을 배수지 · 탱크로 바꾸고 RELOAD. 빈 곳 · 절점이 아닌 노드 위는 막힘 — 안내만(0.70) |
| `PONG` | `PING` 에 대한 답 |
| `BYE` | 꺼질 때 |

| 캐드 → EPANET | 하는 일 |
|---|---|
| `SELECT LINK <ID>` · `SELECT NODE <ID>` | 찾기(View › Find)와 같은 일을 창 없이: 고르기 모드 · 지도에서 보이게 옮김 · Browser 현재 객체. 없는 ID 는 조용히 무시 · `SEL` 을 되돌려 보내지 않음 |
| `RELOAD <INP 전체 경로>` | 저장 물음 없이 다시 열기. 지도 확대 범위 유지(새 망이 그 범위와 안 겹치면 전체 보기) · Browser 종류와 고른 것 유지 · 최근 파일 목록 안 바꿈 · 끝나면 고침 표시 없음 |
| `RUN` | Project › Run Analysis 와 같음. 성공하면 Run Status 창이 저절로 닫힘 · 실패하면 창이 남음 |
| `EXPORT <INP 전체 경로>` | 지금 관망을 지도까지(File › Export › Network 와 같음 · 좌표 = Map Dimensions 의 자릿수) 그 파일에 쓰고 `EXPORTED` · 고침 표시를 끔(다음 고침에 `CHANGED` 를 다시 보내게). 캐드는 `CHANGED` 를 받으면 0.4초 모아 보내고, 받은 INP 를 보낸 관망과 견줘 값 · 모양을 도면에 넣음(1205) |
| `RELOADRUN <INP 전체 경로>` | `RELOAD` 다음 `RUN` 을 한 명령으로(차례로). 큰 관망에서 `RELOAD` 뒤 따로 보낸 `RUN` 은 EPANET 이 다시 읽는 동안 보내는 쪽 1초 제한을 넘겨 사라졌다(2026-12-04 · 관 59,513 · 9번 중 9번 해석 안 됨) — 캐드는 `CAPS` 로 이 명령을 아는 판에만 씀 |
| `ARRANGE` | Window › Arrange 와 같음(주 메뉴에 `WM_COMMAND` 를 보내도 같은 일을 함) |
| `PIN 0` · `PIN 1` | Network Map · Browser 고정 끄기 · 켜기(JACK 1205 «창 분리»). `PIN 0` = 원본처럼 마우스로 옮기고 크기 바꿈(`DhPin` 의 창 처리는 남되 아무것도 안 막음) · `PIN 1` = 다시 고정. 기본(HELLO 때) = 고정 · 마지막 상태가 그 뒤 고정되는 창에도 그대로. 캐드가 «창 분리»면 연결 직후 `PIN 0`. `0` · `1` 밖의 값은 무시(0.70) |
| `PING` | `PONG` 을 돌려줌 |

- 해석 중에 온 `WM_CLOSE` 는 해석(과 RUN/RUNFAIL 알림)이 끝난 뒤에 처리합니다.
- `/dhlink` 로 띄우면 지도에서 휠 = 캐드처럼 확대 · 축소(커서 밑 점 고정 · 한 칸 1.25배 · 전체 보기 ~ 원본 한도) · 휠 버튼 끌기 = 화면 이동(고른 도구는 그대로). 원본 휠(두 배 · 앞 단계로만)은 혼자 띄울 때 그대로(JACK 1205).
  - 휠 좌표: LCL 은 `OnMouseWheel` 의 `MousePos` 를 이미 클라이언트 좌표로 줌(VCL 은 화면 좌표) — 원본처럼 `ScreenToClient` 를 또 하면 창이 화면 왼쪽 위가 아닐 때 기준점이 어긋나고 도킹 자리(화면 오른쪽)에서는 아예 확대가 안 됐음 → 두 경우(연동 · 혼자) 모두 `MousePos` 그대로(1205).
- `/dhlink` 로 띄우면 Esc(초점이 지도 · Browser · 속성 창 · 다른 MDI 창 어디든): 그리던 관 · 펌프 · 밸브 · 영역 취소 · 강조 풂 · 도구 = Select Object(단추 눌림까지) · 캐드에 `SEL NONE`(캐드 강조도 지움). 그 뒤 캐드가 `RELOAD` 해도 다시 고르지 않음(무엇을 고를 때까지). 키는 그대로 흘려 원본의 Esc 일도 함(속성 목록의 Esc = 속성 창 닫기). 속성 창에서 값을 고치는 중(글 칸 · 고르기 칸)이면 원본대로 그 편집 취소만 · 모달 창과 주 창 밖에 뜬 창(찾기 등)의 Esc 는 원본 그대로(1205).
- `/dhlink` 로 띄우면 `RELOAD` 뒤에도 추가 도구(절점 · 배수지 · 탱크 · 펌프 · 밸브)는 그대로 둠(원본은 다시 열면 Select Object) — `ADDON` 뒤 캐드가 나눠 다시 보내도 다음 관에 이어 찍게(1205). 관 도구는 연동 중 흐림이라 남기지 않음(0.70).
- `/dhlink` 로 띄우면 Network Map · Browser 창은 마우스로 옮기거나 크기를 바꿀 수 없습니다(`DhPin` — 제목줄 · 크기 테두리가 `HTBORDER` · 창 메뉴의 Move/Size 막음). Arrange · 프로그램이 놓는 자리는 그대로. 도킹 경계 바로 옆이라 잘못 끄는 일이 잦았음(JACK 1205). 캐드가 «창 분리»(EPANET 을 보통 창으로 따로 띄움)면 `PIN 0` 으로 풀어 원본처럼 쓰고, `PIN 1` 로 다시 고정(0.70).
- `/dhlink` 로 띄우면 **연동 중 모양 편집 막음**(JACK 1205 «모양의 주인 = 캐드» · 0.70): EPANET 에서는 값 · 해석만, 모양(좌표 · 꺾인 점 · 이음 · 개수)은 캐드에서 고칩니다. 캐드는 받은 INP 에서 값만 가져가므로(`TakeEdits`) 여기서 바꾼 모양은 말없이 사라지던 것을 앞에서 막음.
  - 막는 것: 지도에서 절점 끌기(이름표는 원본대로 옮김) · 꺾인 점(Select Vertex 도구 단추 · Edit 메뉴 · 오른쪽 메뉴 Vertices 흐림 · 눌러도 안 바뀜) · 새 링크 그리기(관 도구 흐림 · 펌프 · 밸브 도구로 절점을 찍으면 링크를 시작하지 않고 안내만 · 관 위는 `ADDON` 그대로) · 절점 · 배수지 · 탱크 도구로 빈 곳 찍기(관 위 `ADDON JUNC` · 절점 위 `ADDON RES/TANK` 는 그대로) · 지우기 모든 길(Edit › Delete · Del 키 · 오른쪽 메뉴 Delete · Browser [Delete] · 영역 고른 뒤 지우기 — 모두 `TBrowserForm.BtnDeleteClick` 로 모임 · 이름표 · 패턴 · 곡선 · 절점이 하나도 없는 영역은 원본) · Browser [Add](Insert 키 포함 · 절점 · 링크 목록일 때 · 패턴 · 곡선은 원본) · 속성 창의 ID(0줄 — 캐드와 맞추는 열쇠) · X · Y 좌표 · 양 끝 절점(Start/End Node) 줄 = 읽기만 · 오른쪽 메뉴 Reverse(방향 바꾸기) 흐림 · File › Import › Map 흐림 · File › Import › Scenario 의 `[COORDINATES]` · `[VERTICES]` 구역은 건너뜀(나머지 구역은 읽음) · 끌기 뒤 관 길이 다시 재기(Auto-Length) 안 함.
  - 막지 않는 것: 이름표(더하기 · 옮기기 · 지우기) · 보기(확대 · 이동 · 전체 보기) · 고르기 · 값 편집(속성 창 · Group Edit · Import Scenario 의 수요 · 조도 · 관경 · 수질 · 반응 — 시나리오의 나머지 구역은 기존 객체 값만 바꾸고 새 절점 · 링크를 만들지 않음 · 이름표 · 배경도 원본대로) · 해석 · 보고서 · 그래프 · 파일 열기 · 저장. 혼자 띄운 EPANET 은 모두 원본 그대로.
  - 알림: 대화 창 없이 상태 표시줄 X,Y 칸 뒤에 «모양은 캐드에서 고칩니다(연동 중)» 를 4초(같은 글을 쌓지 않고 한 줄 · 시나리오는 «시나리오의 좌표 · 꺾인 점은 안 읽음(모양은 캐드에서)» 를 한 번). 막힌 편집은 관망을 바꾸지 않고 `CHANGED` 도 보내지 않음(시나리오는 읽은 값 구역 때문에 원본대로 보냄). 흐린 단추 · 메뉴 · 읽기만 줄은 아무 일 없음.
  - 자리: 눌러서 들어오는 길(지도 끌기 · 그리기 · 찍기 · Browser [Add] · [Delete] · Import Map · 관 · 꺾인 점 도구)은 `TMapForm.DhShapeLocked`(판정만 · 연동이 아니면 False = 원본 그대로)로 묻고 막으면 `TMapForm.DhShapeNote`(상태 표시줄 안내)를 부름. 처음부터 흐리게 · 읽기만으로 두는 것(관 · 꺾인 점 도구 단추 · Edit › Select Vertex · 오른쪽 메뉴 Reverse · Vertices · Delete · Import Map · 속성 창 줄)과 Auto-Length · 시나리오 좌표 구역 건너뛰기는 `DhLink.DhActive` 를 바로 봄(Fmain FormShow · Fmap `ChangeHiliteObject` · `PopupMenu1Popup` · `EndSelecting` · Uimport `ParseImportLine`). 흐린 단추 · 메뉴 처리기 안의 막음은 안전띠(LCL 은 흐린 메뉴의 `Click` 을 부르지 않고 도구 단추는 창이 없어 창 메시지로도 못 누름).
- 지도에서 펌프 · 밸브 기호 가운데 ±(SYMBOLSIZE + 선 굵기) px 안을 찍으면 절점보다 먼저 그 링크가 잡힙니다(`DhFindSymbol` · 1205). 그래서 0.1 m 펌프 · 밸브의 양 끝 절점(화면에서 한 점에 겹침)은 지도 클릭이 아니라 Browser 목록으로 고릅니다.
- Lazarus(LCL)는 앱이 뒤로 갈 때 제 창들의 맨 위(TOPMOST)를 스스로 풉니다(`RemoveStayOnTopFlags` — 원본 델파이는 안 그럼). 캐드가 도킹 자리에 맨 위로 겹쳐 둔 창이 캐드 뒤로 숨던 까닭이라, 캐드 쪽(`EpaDock.Track`)이 풀린 것을 보면 다시 겁니다. EPANET 쪽도 `DhAppProc`(숨은 앱 창의 `WM_ACTIVATEAPP 0` 을 가로챔)가, 앞으로 가는 앱이 통로 상대(캐드)이고 캐드에 모달 창이 없으면 LCL 이 푼 맨 위를 같은 메시지 안에서 바로 되걸고(그사이 그림 없음 = 깜박임 없음), 다른 프로그램으로 가면 원본대로 풉니다(0.69). 되거는 것은 도킹(`PIN 1` · 기본) 때만 — 창 분리(`PIN 0`)면 맨 위 폼(속성 창 · 개관 지도 · 찾기 · 질의 · 그래프 · 표 선택)이 캐드 위에, 이어 다른 프로그램 위에까지 남으므로 원본대로 풂. 앞 창이 없을 때(`GetForegroundWindow` = 0 — 작업표시줄 · Alt+Tab 처럼 다른 스레드가 일으킨 전환)도 되걸지 않음(도킹이면 캐드 따라가기가 0.3초 안에 다시 걺 · 0.70).
- 같은 `RELOADRUN <파일>` 이 이미 큐에서 기다리고 있으면 새로 온 것은 버립니다(캐드는 한 파일 이름으로 갈아 쓰므로 기다리는 쪽이 실행될 때 최신 내용을 읽음). `RUN` 도 `RUN` · `RELOADRUN` 이 기다리고 있으면 버립니다 — 같은 해석을 거듭하지 않게.

## 시험 도구

| 도구 | 하는 일 |
|---|---|
| `tools\lfmcheck` (`python tools\mklfmcheck.py` → `lazbuild tools\lfmcheck\lfmcheck.lpi`) | LFM 42개를 실제 폼 클래스로 읽어 없는 속성 · 잘못된 값 · 없는 이벤트 처리기를 찾음 |
| `tools\compare_run.py <net> <작업폴더>` | 원본 · 이식판으로 같은 파일을 해석해 INP · 보고서 · 결과를 비교 |
| `tools\smoke_run.py` · `smoke_ui.py` · `smoke_dialogs.py` · `smoke_charts.py` | 메뉴를 눌러 창을 캡처(원본 · 이식판 공통) |
| `tools\linktest.py <exe> <INP/net> <출력> <링크 ID> <노드 ID> [Find 링크 ID] [Find 노드 ID]` | DH 통로 전체: HELLO · SELECT(되돌림 없음 · 화면 캡처) · Find → SEL · 연달아 같은 것 금지 · RELOAD · RUN 두 경로 · Arrange(주 메뉴 WM_COMMAND 와 `ARRANGE`) · Map · Browser 고정(HTBORDER) · `CAPS` 의 PIN · `PIN 0` → 원본 끌기 자리(HTCAPTION · 크기 테두리) · RELOAD 뒤에도 풂 · `PIN 1` → 다시 고정 · CHANGED(속성 창에서 관경 고침 — 처음만 · RELOAD 뒤 다시 · 관망에 그 값만) · 고친 뒤 RELOAD → 저장 물음 없음 · PING · BYE · (1205) 휠 기준점(커서 밑 월드 좌표 = 상태 표시줄 X,Y) · 화면 오른쪽 아래(900×1000 도킹 크기)에서 휠 확대 · Esc(지도 · Browser 목록 · 그리던 밸브) → `SEL NONE` · Select Object · RELOAD 뒤 안 고름 · 펌프/밸브 도구로 관 위 → `ADDON` · 도구 그대로(RELOAD 뒤에도) · 절점 도구 관 위 → `ADDON JUNC` · 배수지/탱크 도구 절점 위 → `ADDON RES/TANK` · 0.1 m 펌프 기호 선택 · (0.70) 모양 막음: 빈 곳 절점 · 배수지 · 탱크 · 절점 끌기 · 꺾인 점(Select Vertex 흐림 + Insert) · 관 도구(흐림) · 밸브 도구 절점 → 절점 · Browser [Delete] · 지도 Del · 영역 지우기 · Browser [Add] · 속성 창 X 좌표 · ID(절점 · 관) · Start Node · Import Map — 시험마다 앞뒤 EXPORT 가 같음(기준을 매번 잼) · CHANGED 없음 · 창 없음 · 안내 한 번(안내 없는 새 글에서 시작) · 막지 않음: 관경 고침 → CHANGED · 절점 없는 영역 지우기 → 원본 확인 창 · Import Scenario(파일 창을 창 메시지로) → 좌표 · 꺾인 점 그대로 · 관경은 들어감 · CHANGED · 안내 · 뒤로 갈 때 맨 위(숨은 앱 창 WM_ACTIVATEAPP 0: 상대 스레드 → 유지 · 작업표시줄 스레드 → 풂 · PIN 0 + 속성 창 → 상대로 가도 풂 · PIN 1 + 속성 창 → 유지 · 앞 창이 없거나 잠겼으면 «풂» 기대) · 속성 창 크기(한 번에 넓힘 · 좁힘 · 조금씩 넓힘 · 열린 채 바꿈 → 칸 너비 = 격자 − 0열 − 1 · 예외 창 없음) · 창 메시지만(진짜 마우스 · 키보드 안 움직임) |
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
