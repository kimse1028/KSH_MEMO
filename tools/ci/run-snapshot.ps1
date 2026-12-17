# 앱을 점검 모드(--snapshot <폴더>)로 실제 실행하고 결과를 Actions 에 표시 (KSH Note / Source / Client 공용)
#  - 앱이 화면 캡처 + 동작 점검을 하고 ok.txt 를 쓰면 통과. 실패하면 error.txt 내용을 오류로 띄움
#  - layout.txt: 크기 줄은 notice, 글자 잘림/창 밖 요소는 warning
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Out,
    [int] $TimeoutSec = 180,
    [string] $Title = 'UI smoke test'
)
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$p = Start-Process -FilePath $Exe -ArgumentList @('--snapshot', "`"$Out`"") -PassThru
$null = $p.Handle
if (-not $p.WaitForExit($TimeoutSec * 1000)) { $p.Kill(); Write-Output "::error title=$Title::timeout ($TimeoutSec s)"; exit 1 }
if ($p.ExitCode -ne 0 -or -not (Test-Path "$Out\ok.txt")) {
    $msg = if (Test-Path "$Out\error.txt") { (Get-Content "$Out\error.txt" -Raw) -replace "`r?`n", ' | ' } else { "exit $($p.ExitCode)" }
    Write-Output "::error title=$Title::$msg"
    exit 1
}
Get-ChildItem $Out | Select-Object Name, Length | Format-Table -AutoSize | Out-String | Write-Output
if (Test-Path "$Out\layout.txt") {
    $lines = Get-Content "$Out\layout.txt"
    $sizes = $lines | Where-Object { $_ -match '\] size ' }
    $issues = $lines | Where-Object { $_ -notmatch '\] size ' -and $_.Trim() }
    Write-Output "::notice title=$Title layout sizes::$($sizes -join ' | ')"
    if ($issues) { Write-Output "::warning title=$Title layout issues ($(@($issues).Count))::$($issues -join ' | ')" }
    else { Write-Output "::notice title=$Title layout issues::none" }
}
if (Test-Path "$Out\version.txt") { Write-Output "::notice title=$Title version::$(Get-Content "$Out\version.txt" -Raw)" }
exit 0
