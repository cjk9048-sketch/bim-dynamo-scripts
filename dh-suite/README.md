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

## 아직 안 한 것

- 사내 배포용 설치 프로그램(EXE · zip) · 새 판 알림은 아직 부지정지 묶음만 싼다(`civil3d-grading/tools/setup/mkbundle.py`) → 배포본을 만들 때 이 묶음(out)을 싸게 바꿔야 한다.
- 판 번호는 두 애드인이 따로(정지 v117.x · 관로 v0.x). 새 판 알림은 정지의 판만 본다.
