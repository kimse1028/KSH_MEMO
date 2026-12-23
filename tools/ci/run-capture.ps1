# KSH Mahjong 창 캡처 점검: 그린 대국 화면을 진짜 창으로 띄우고, 앱이 그 창을 찍어서 끝까지 읽는지 (KSHMahjong --capture-check)
#  - v3.8.1 부터 디스코드와 같은 엔진인 브라우저 창을 가리고 내려 보면서 계속 읽히는지도 봄
#  - 점검 모드(run-snapshot.ps1)는 화면 없이 도는 것이라 Windows 창을 찍는 코드는 여기서만 돎
#  - 찍은 그림은 <Out>\capture-*.png
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Out,
    [string] $Title = 'Window capture'
)
$ErrorActionPreference = 'Stop'
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$p = Start-Process -FilePath $Exe -ArgumentList @('--capture-check', "`"$Out`"") -PassThru
$null = $p.Handle
# 원래: 120000 (2분)
if (-not $p.WaitForExit(240000)) { $p.Kill($true); Write-Output "::error title=$Title::4분 안에 안 끝남"; exit 1 }
if ($p.ExitCode -ne 0 -or -not (Test-Path "$Out\capture-ok.txt")) {
    $why = if (Test-Path "$Out\capture-error.txt") { Get-Content "$Out\capture-error.txt" -Raw } else { "exit $($p.ExitCode)" }
    Write-Output "::error title=$Title::$why"
    exit 1
}
Write-Output "::notice title=$Title::$(Get-Content "$Out\capture-ok.txt" -Raw)"
exit 0
