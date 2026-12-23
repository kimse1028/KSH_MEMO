# 앱을 점검 모드가 아니라 진짜 창으로 한 번 켜 봄 (KSH Mahjong: 최소화·닫기 단추를 운영체제가 그려서 점검 모드 캡처에는 안 나옴)
#  - 창이 뜨면 바탕화면을 찍어 <Out>\real-window.png 로 남기고, KSH Client 가 업데이트 전에 하는 것처럼 창 닫기로 끄기
#  - 창이 안 뜨거나, 닫아도 8초 안에 안 꺼지면 실패
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Out,
    [string] $Title = 'Real window'
)
$ErrorActionPreference = 'Stop'
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$p = Start-Process -FilePath $Exe -PassThru
$null = $p.Handle
for ($i = 0; $i -lt 60 -and -not $p.HasExited; $i++) { $p.Refresh(); if ($p.MainWindowHandle -ne 0) { break }; Start-Sleep -Milliseconds 250 }
if ($p.HasExited) { Write-Output "::error title=$Title::켜자마자 꺼짐 (exit $($p.ExitCode))"; exit 1 }
if ($p.MainWindowHandle -eq 0) { $p.Kill(); Write-Output "::error title=$Title::15초 안에 창이 안 뜸"; exit 1 }
Start-Sleep -Seconds 2
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$shot = [System.Drawing.Bitmap]::new($area.Width, $area.Height)
$g = [System.Drawing.Graphics]::FromImage($shot)
$g.CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
$g.Dispose()
$shot.Save("$Out\real-window.png")
$shot.Dispose()
$name = $p.MainWindowTitle
$null = $p.CloseMainWindow()
if (-not $p.WaitForExit(8000)) { $p.Kill(); Write-Output "::error title=$Title::창을 닫아도 안 꺼짐"; exit 1 }
Write-Output "::notice title=$Title::'$name' 뜨고 닫힘 · 화면 $($area.Width)x$($area.Height)"
exit 0
