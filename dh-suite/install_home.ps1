# DH 설계 애드인(부지정지 + 관로) 한 묶음을 이 PC 의 Civil 3D 에 설치 — 집 PC 용(파이썬 없이). install.py 와 같은 일.
#   · Civil 3D(acad.exe)가 켜져 있으면 멈춤
#   · 깔려 있던 DH.Grading.bundle · DH.Pipe.bundle 은 바탕화면\AI\설치백업 으로 옮긴 뒤 지움(관로는 정지와 한 묶음 — 따로 남으면 두 번 올라옴)
#   · 복사한 뒤 모든 파일의 지문(SHA-256)이 묶음과 같은지 확인 · 내려받은 파일 표시(차단) 풂
# 쓰기: 바탕화면\AI\DH설계_설치.cmd 를 두 번 눌러 실행(이 파일을 부름)
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Here 'out\DH.Grading.bundle'
$Plug = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins'
$Dst = Join-Path $Plug 'DH.Grading.bundle'
$OldPipe = Join-Path $Plug 'DH.Pipe.bundle'
$Backup = Join-Path (Split-Path -Parent $Here) '설치백업'

function Stop-Here([string]$m) { Write-Host ""; Write-Host "[멈춤] $m" -ForegroundColor Yellow; exit 2 }
function Get-Files([string]$base) {
  $h = @{}
  if (Test-Path -LiteralPath $base) { Get-ChildItem -LiteralPath $base -Recurse -File -Force | ForEach-Object { $h[$_.FullName.Substring($base.Length + 1)] = $_.FullName } }
  return $h
}
function Compare-Bundle {
  $s = Get-Files $Src; $d = Get-Files $Dst
  $bad = @($s.Keys | Where-Object { -not $d.ContainsKey($_) -or (Get-FileHash -LiteralPath $s[$_] -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $d[$_] -Algorithm SHA256).Hash })
  $extra = @($d.Keys | Where-Object { -not $s.ContainsKey($_) })
  return @{ Src = $s; Bad = $bad; Extra = $extra }
}

Write-Host ""
Write-Host " [DH 설계 애드인 설치]  $env:COMPUTERNAME / $env:USERNAME" -ForegroundColor Cyan
if (-not (Test-Path -LiteralPath (Join-Path $Src 'PackageContents.xml'))) { Stop-Here "묶음 없음 — $Src (NAS 에서 받기를 먼저)" }
$ver = ''
try { $x = [xml](Get-Content -LiteralPath (Join-Path $Src 'PackageContents.xml') -Encoding UTF8); $ver = $x.ApplicationPackage.AppVersion } catch { }
Write-Host "   묶음: $Src  $ver"

if ($Check) {
  $c = Compare-Bundle
  Write-Host ("   묶음 파일 {0}개 · 다른 것 {1}개 · 설치본에만 있는 것 {2}개 · 따로 깔린 관로 묶음 {3}" -f $c.Src.Count, $c.Bad.Count, $c.Extra.Count, $(if (Test-Path -LiteralPath $OldPipe) { '있음' } else { '없음' }))
  exit $(if ($c.Bad.Count -gt 0) { 1 } else { 0 })
}

if (Get-Process -Name acad -ErrorAction SilentlyContinue) { Stop-Here "Civil 3D(acad.exe)가 켜져 있음 → 닫고 다시 실행" }

$stamp = Get-Date -Format 'yyyyMMdd_HHmm'
New-Item -ItemType Directory -Force $Backup | Out-Null
foreach ($pair in @(@($Dst, 'DH정지백업_'), @($OldPipe, 'DH관로백업_'))) {
  $old = $pair[0]; if (-not (Test-Path -LiteralPath $old)) { continue }
  $bk = Join-Path $Backup ($pair[1] + $stamp); $k = 2
  while (Test-Path -LiteralPath $bk) { $bk = Join-Path $Backup ($pair[1] + $stamp + "_$k"); $k++ }
  & robocopy $old $bk /E /XD Tutorial template /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
  Write-Host "   백업: $bk"
  Get-ChildItem -LiteralPath $old -Recurse -Force -File | ForEach-Object { if ($_.IsReadOnly) { $_.IsReadOnly = $false } }
  Remove-Item -LiteralPath $old -Recurse -Force
}
& robocopy $Src $Dst /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Stop-Here "복사 실패(robocopy $LASTEXITCODE)" }
Get-ChildItem -LiteralPath $Dst -Recurse -File -Force | Unblock-File -ErrorAction SilentlyContinue      # 내려받은 파일 표시 풂(DLL 을 못 올리는 일 막기)

$c = Compare-Bundle
Write-Host "   설치: $Dst"
Write-Host ("   파일 {0}개 · 지문 다른 것 {1}개" -f $c.Src.Count, $c.Bad.Count)
foreach ($n in 'DH.Grading.Civil.dll', 'DH.Pipe.Civil.dll', '2027\DH.Grading.Civil.dll', '2027\DH.Pipe.Civil.dll', 'Epanet\EPANET2.2\Epanet2w.exe') {
  $p = Join-Path $Dst "Contents\$n"
  $h = if (Test-Path -LiteralPath $p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.Substring(0, 8).ToLower() } else { '없음' }
  Write-Host "     $n $h"
}
if ($c.Bad.Count -gt 0) { Write-Host "[확인 필요] 지문이 다른 파일이 있음 — 다시 실행" -ForegroundColor Yellow; exit 1 }
Write-Host " [끝] 설치했습니다. Civil 3D 를 켜면 리본 «DH 설계»가 나옵니다." -ForegroundColor Green
exit 0
