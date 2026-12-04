# DH 애드인 한 묶음(정지 + 관로)

JACK 1203: 부지정지(DH 정지)와 관로(DH 관로)를 **하나의 애드인 묶음 · 하나의 설치본**으로 낸다. Civil 3D 를 켜면 두 탭이 같이 올라온다.

- 묶음 폴더는 하나: `%APPDATA%\Autodesk\ApplicationPlugins\DH.Grading.bundle`(설치 프로그램 · 새 판 알림 · 코드가 이 이름을 쓴다).
  그 안의 `Contents` 에 두 DLL(DH.Grading.* · DH.Pipe.*)과 공통 DLL · 도곽 · 좌표계 · 관망해석 도우미가 같이 있고, `PackageContents.xml` 하나에 두 애드인이 적혀 있다.
- 소스는 그대로 두 폴더(`civil3d-grading` · `civil3d-pipe`) — 합치는 것은 «설치본»이다.
- 공통 DLL(ClosedXML · Npgsql · WebView2 …)은 두 쪽의 판이 같아야 한다. 다르면 `mksuite.py` 가 멈춘다.

## 순서

1. 두 애드인을 Release 로 빌드(2026 · `-p:CivilYear=2027`) · 각자의 `tools/setup/pkg.py`
2. `python -X utf8 mksuite.py` → `out/DH.Grading.bundle`
3. Civil 3D 를 닫고 `python -X utf8 install.py`(확인만: `--check`)
   - 깔려 있던 `DH.Grading.bundle` · `DH.Pipe.bundle` 은 `AI\설치백업` 으로 백업한 뒤 지운다. 옛 관로 묶음이 따로 남으면 관로가 두 번 올라온다.

`civil3d-pipe/tools/setup/install.py` 는 이 도구를 부르기만 한다.

## 집 PC 설치(파이썬 없이 · JACK 1204)

1. `AI\NAS에서_받기.cmd` — 회사에서 `NAS로_보내기.cmd` 로 올린 작업 폴더를 받는다(묶음 `dh-suite\out\DH.Grading.bundle` 포함 · 빌드 안 해도 됨).
2. Civil 3D 를 닫고 `AI\DH설계_설치.cmd` 를 두 번 눌러 실행 → `install_home.ps1` 이 `install.py` 와 같은 일(켜져 있으면 멈춤 · 옛 묶음 백업 후 지움 · 복사 · 지문 확인)을 하고, 내려받은 파일 표시(차단)도 푼다.
   - 확인만: `DH설계_설치.cmd -Check`

## 사내 배포본(EXE · 수동 설치 zip) — JACK 1204

- `civil3d-grading/tools/setup` 의 `mkbundle.py`(EXE 속 묶음) · `mkzip.py`(수동 설치 zip) · `relnote.py`(안내문)가 이 묶음을 싼다(`suite.py` — 쌀 때마다 `mksuite.py` 를 다시 돌림).
  관로 DLL(2026 · 2027) · 관망해석 도우미 · 커스텀 EPANET(`Epanet2w_DH.exe`)이 빠지거나 관로 DLL 이 옛 판이면 멈춘다.
- 받는 사람은 Lazarus 가 필요 없다 — `Epanet2w_DH.exe` 는 다 만든 프로그램으로 묶음에 들어 있다.
- 설치 EXE · `설치.ps1` · `제거.bat` 은 따로 깔린 옛 관로 묶음(`DH.Pipe*`)도 지운다(남으면 관로가 두 번 올라온다).
- 파일 이름(`DH정지플러그인_…`)은 새 판 알림 · 안내문과 맞춰 그대로 둔다.

## 아직 안 한 것

- 판 번호는 두 애드인이 따로(정지 v117.x · 관로 v0.x). 새 판 알림은 정지의 판만 본다 → 관로만 바뀐 판은 정지 판도 올려야 알림이 뜬다.
- `Epanet2w_DH.exe` 는 코드 서명이 없다 — 다른 PC 의 백신 · Smart App Control 이 막을 수 있다.
  관로 v0.64.0 부터는 실행이 막히거나(예외) 켜지자마자(15초 안 · 통로 인사 전) 꺼지면 그 캐드가 꺼질 때까지 원본(`Epanet2w.exe`)으로 바꿔 띄운다
  (`EpaDock.UseOriginal` · 기록 «커스텀 EPANET 못 씀 → 원본»). 원본일 때 연동은 다시 열기 방식이라 확대 상태가 처음으로 돌아간다. 실제로 막는 PC 에서 시험은 아직 못 함.
- 2027 판 DLL 은 Civil 3D 2027 이 있는 PC 에서만 빌드된다 — 집 PC(2026 만)에서 만든 묶음의 `Contents\2027` 은 회사에서 마지막으로 빌드한 것이다. 사내 배포본은 회사에서 2027 까지 다시 빌드한 뒤 싼다.
