# DH.Grading 애드인 설치 스크립트 (JACK 0723, 0728 갱신)
#   ① .bundle 폴더를 Civil3D 자동로드 위치로 복사
#   ② 한국 좌표계 정의(KOREA_GRS80/BESSEL ###TM + UTM-K, 9종)가 없으면 사용자 좌표계 사전에 설치(딱 한 번)
#      ※ v12.1부터 애드인 자체도 시작 시 좌표계를 검사·설치하므로(계정별 자동), 이 스크립트를 못 쓴
#        경우에도 번들 폴더만 복사돼 있으면 좌표계는 첫 실행 때 자동으로 채워진다.
# 사용법: 설치.bat 더블클릭(권장) 또는  powershell -ExecutionPolicy Bypass -File 설치.ps1

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
function Say($m, $c='White'){ Write-Host $m -ForegroundColor $c }

Say "==== DH 설계(정지 · 관로) 애드인 설치 ====" 'Cyan'

# ★★[JACK 0915 배포판] Civil3D가 켜져 있으면 <b>아무것도 안 하고 멈춘다</b>.
#   종전엔 경고만 하고 Enter를 받으면 그대로 복사했다. 그런데 robocopy는 잠긴 파일을
#   <b>조용히 건너뛴다</b> — 그러면 옛 DLL과 새 DLL이 섞인 채로 "복사 완료"가 뜬다.
#   exe 설치기는 이 '부분 설치'를 막으려고 잠김 사전검사를 넣어 뒀는데(0728),
#   같은 일을 하는 이 스크립트에는 그 처방이 안 퍼져 있었다.
if (Get-Process -Name acad -ErrorAction SilentlyContinue) {
    Say "! Civil3D(acad.exe)가 실행 중입니다." 'Red'
    Say "  파일이 잠겨 <옛 것과 새 것이 섞인 채로> 설치될 수 있어 중단합니다." 'Yellow'
    Say "  Civil3D를 완전히 닫은 뒤 다시 실행해 주세요." 'Yellow'
    exit 1
}

# ── ⓪ [JACK 1125] Civil 3D 2026은 2026.1 업데이트 이상이어야 한다(애드인을 2026.1로 빌드 — 첫 판에서는 안 열릴 수 있음)
#    2026이 있는데 모두 2026.1 미만이면 아무것도 안 바꾸고 멈춘다 · 2026이 아예 없으면 그대로 진행(설치 exe와 같음)
$minAecc = [version]'13.8.946.0'
$c26 = @()
try {
    foreach ($k in Get-ChildItem 'HKLM:\SOFTWARE\Autodesk\AutoCAD\R25.1' -ErrorAction Stop) {
        $loc = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).AcadLocation
        if (-not $loc) { continue }
        $dll = Join-Path $loc 'C3D\AeccDbMgd.dll'
        if (-not (Test-Path -LiteralPath $dll)) { continue }
        $fv = (Get-Item -LiteralPath $dll).VersionInfo
        $c26 += [pscustomobject]@{ Name = (Get-ItemProperty $k.PSPath).ProductName; Ver = [version]("{0}.{1}.{2}.{3}" -f $fv.FileMajorPart, $fv.FileMinorPart, $fv.FileBuildPart, $fv.FilePrivatePart) }
    }
} catch { }
# ★[1125 · Civil 3D 2027] 같은 묶음이 2027(R26.0)도 받는다 — 업데이트 검사는 2026에만 · 2027도 있으면 막지 않고 깐다(아래 ④에서 알림)
function Test-Civil([string]$series) {
    try {
        foreach ($k in Get-ChildItem "HKLM:\SOFTWARE\Autodesk\AutoCAD\$series" -ErrorAction Stop) {
            $loc = (Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue).AcadLocation
            if ($loc -and (Test-Path -LiteralPath (Join-Path $loc 'C3D\AeccDbMgd.dll'))) { return $true }
        }
    } catch { }
    return $false
}
$has27 = Test-Civil 'R26.0'
$old26 = $c26.Count -gt 0 -and -not ($c26 | Where-Object { $_.Ver -ge $minAecc })
if ($old26 -and -not $has27) {
    Say "! Civil 3D 2026 업데이트가 필요합니다." 'Red'
    foreach ($c in $c26) { Say ("  이 PC: {0} · Civil 판 {1}" -f $c.Name, $c.Ver) 'Yellow' }
    Say "  필요: Civil 3D 2026.1 업데이트 이상(Civil 판 $minAecc 이상)" 'Yellow'
    Say "  Civil 3D를 닫고 Autodesk Access → 업데이트에서 «Civil 3D 2026.1 Update»를 설치한 뒤 다시 실행하세요." 'Yellow'
    Say "  설치 중단(아무것도 변경하지 않았습니다)." 'Yellow'
    exit 1
}

# ── ① 번들 복사 ──────────────────────────────────────────────
$candidates = @(
    (Join-Path $scriptDir 'DH.Grading.bundle'),
    (Join-Path $scriptDir '..\src\DH.Grading.Civil\DH.Grading.bundle')
)
$bundleSrc = $candidates | Where-Object { Test-Path (Join-Path $_ 'PackageContents.xml') } | Select-Object -First 1
$pluginDir = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\DH.Grading.bundle'

if ($bundleSrc) {
    Say "번들 복사: $bundleSrc" 'Gray'
    Say "      → $pluginDir" 'Gray'
    # /E=하위폴더 포함 복사(삭제 안 함). 로그 최소화.
    $rc = robocopy $bundleSrc $pluginDir /E /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { Say "  번들 복사 실패(코드 $LASTEXITCODE) — Civil3D를 닫고 재시도하세요." 'Red' }
    else {
        # ★[배포 점검 1123] 인터넷 · 메신저로 받은 ZIP을 풀면 파일마다 «웹에서 받은 파일» 표시가 붙고 robocopy가 그대로 옮긴다 — 설치된 우리 파일에서만 지운다
        Get-ChildItem -LiteralPath $pluginDir -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue
        Say "  번들 복사 완료" 'Green'
        # ★[JACK 1204] 관로는 이 묶음 안에 같이 들어 있다 — 예전에 따로 깐 관로 묶음(DH.Pipe.bundle)이 남으면 관로가 두 번 올라온다 → 지운다
        #   새 묶음 복사가 된 «뒤»에만 · 관로가 든 묶음을 깔 때만(부지정지만 든 묶음이면 손대지 않는다)
        $oldPipe = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\DH.Pipe.bundle'
        if ((Test-Path (Join-Path $pluginDir 'Contents\DH.Pipe.Civil.dll')) -and (Test-Path -LiteralPath $oldPipe)) {
            try { Remove-Item -LiteralPath $oldPipe -Recurse -Force -ErrorAction Stop; Say "  옛 관로 묶음 지움: $oldPipe" 'Gray' }
            catch { Say "! 옛 관로 묶음을 못 지움 — 이 폴더를 직접 지워 주세요(안 지우면 관로가 두 번 올라옵니다): $oldPipe" 'Yellow' }
        }
    }
} else {
    Say "번들 소스를 못 찾음 — 좌표계 정의만 확인/설치합니다." 'Yellow'
}

# ── ② 한국 좌표계 정의 설치(없을 때만) ──────────────────────────
$coordSrc = Join-Path $pluginDir 'Contents\coordsys'
if (-not (Test-Path (Join-Path $coordSrc 'Coordsys.CSD')) -and $bundleSrc) {
    $coordSrc = Join-Path $bundleSrc 'Contents\coordsys'
}
$srcCoord = Join-Path $coordSrc 'Coordsys.CSD'
$srcCat   = Join-Path $coordSrc 'Category.CSD'
$userCs    = Join-Path $env:LOCALAPPDATA 'Autodesk\User Geospatial Coordinate Systems'
$dstCoord  = Join-Path $userCs 'Coordsys.CSD'
$dstCat    = Join-Path $userCs 'Category.CSD'

if (-not (Test-Path $srcCoord)) {
    Say "좌표계 정의 파일을 못 찾음 — 좌표계 설치 생략." 'Yellow'
}
elseif (-not (Test-Path $dstCoord)) {
    # 사용자 좌표계 사전이 아예 없음 → 신규 설치(가장 흔한 경우)
    New-Item -ItemType Directory -Force $userCs | Out-Null
    Copy-Item $srcCoord $dstCoord -Force
    Copy-Item $srcCat   $dstCat   -Force
    Say "좌표계 정의 설치 완료(신규): KOREA_GRS80/BESSEL 125·127·129·131TM" 'Green'
}
else {
    # 사용자 사전이 이미 있음 → 한국 정의 포함 여부 확인(바이너리 ASCII 검색)
    $txt = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($dstCoord))
    if ($txt.Contains('KOREA_GRS80')) {
        Say "좌표계 정의 이미 설치됨 — 생략." 'Green'
    } else {
        # 다른 사용자 정의가 있어 자동 병합 불가 → 덮어쓰지 않고 백업만(데이터 보호)
        Copy-Item $dstCoord "$dstCoord.dhbak" -Force
        Say "주의: 기존 사용자 좌표계 사전이 있어 자동 병합을 하지 않았습니다." 'Yellow'
        Say "      백업: $dstCoord.dhbak" 'Yellow'
        Say "      한국 좌표계가 필요하면 Civil3D에서 MAPCSLIBRARY 명령 → 가져오기로 아래 파일을 선택하세요:" 'Yellow'
        Say "      $coordSrc\CSLibrary.xml" 'Yellow'
    }
}

# ── ③ [v112.0 · 계획_도면화.md Q1 · JACK 1103] 기본 도곽(K-water) — 공개 저장소에 안 올림 → 이 PC의 참고자료에서 해시 확인 후 번들로 ──
#   해시가 다르면 복사하지 않고 알린다(JACK이 도곽을 고친 것 → 칸 숫자를 다시 재야 함). 없으면 도면화는 «단순 도곽»으로 된다.
$frameSha = '9D32ACFC8B85AF9D604BABFFD56D5F6195B9E57368E53B739898A6C23F5915E3'
$frameSrc = @(
    (Join-Path $scriptDir '..\..\참고자료\그레이딩 참고도면\xr-수자원공사(BOX)_토목.dwg'),
    (Join-Path $env:USERPROFILE 'Desktop\AI\참고자료\그레이딩 참고도면\xr-수자원공사(BOX)_토목.dwg')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
$frameDst = Join-Path $pluginDir 'Contents\Frames\KWATER.dwg'
# ★[배포 점검 1123] 설치 묶음(ZIP · EXE)에는 도곽이 이미 들어 있다 — 새 PC에는 참고자료가 없어 늘 «못 찾음»이 떴다(겁만 줌)
$frameOk = (Test-Path -LiteralPath $frameDst) -and ((Get-FileHash -LiteralPath $frameDst -Algorithm SHA256).Hash -eq $frameSha)
if ($frameOk) {
    Say "기본 도곽(K-water) 있음" 'Green'
}
elseif (-not $frameSrc) {
    Say "기본 도곽(K-water) 원본을 못 찾음 — 도면화는 «단순 도곽»으로 됩니다(도면설정 «4. 도곽»에서 고를 수 있음)." 'Yellow'
} else {
    $h = (Get-FileHash -LiteralPath $frameSrc -Algorithm SHA256).Hash
    if ($h -ne $frameSha) {
        Say "! 기본 도곽 해시가 다릅니다($($h.Substring(0,8))… ≠ 9D32ACFC…) — 복사하지 않습니다." 'Red'
        Say "  도곽 파일이 고쳐졌으면 표제란 칸 숫자(KWATER.frame.json)를 다시 재야 합니다." 'Yellow'
    } else {
        New-Item -ItemType Directory -Force (Split-Path -Parent $frameDst) | Out-Null
        Copy-Item -LiteralPath $frameSrc $frameDst -Force
        $h2 = (Get-FileHash -LiteralPath $frameDst -Algorithm SHA256).Hash
        if ($h2 -eq $frameSha) { Say "기본 도곽(K-water) 복사 완료" 'Green' } else { Say "! 기본 도곽 복사 뒤 해시가 다름 — 다시 설치하세요." 'Red' }
    }
}

# ── ④ [1125] Civil 3D 판 — 2026(R25.1) · 2027(R26.0) 둘 다 받는다(설치 exe ③과 같음) ──
$has26 = $c26.Count -gt 0
if ($has26) { if ($old26) { Say "Civil 3D 2026 있음 — ! 2026.1 업데이트 뒤에 뜹니다(Autodesk Access → 업데이트)" 'Yellow' } else { Say "Civil 3D 2026 있음" 'Green' } }
if ($has27) { Say "Civil 3D 2027 있음" 'Green' }
if (-not $has26 -and -not $has27) { Say "! Civil 3D 2026 · 2027을 못 찾았습니다 — 이 애드인은 Civil 3D 2026 · 2027용입니다(리본이 안 뜹니다)." 'Yellow' }

Say "==== 설치 종료 ====" 'Cyan'
Say "Civil3D를 실행하면 'DH 설계' 리본(홈 · 부지설계 · 관로설계)이 로드됩니다." 'Gray'
