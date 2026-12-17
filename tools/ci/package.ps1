# 앱 하나: 단일 exe publish -> (zip) -> Inno Setup 설치 파일 (ksh.yml 의 package, 그리고 .iss 를 고친 PR 의 check)
#  - publish\<Key>\        단일 exe (.NET 설치 없이 실행)
#  - <Prefix>-<ver>-win-x64-portable.zip   (-Zip 일 때)
#  - installer-out\<Prefix>-Setup-<ver>.exe
#  - selftest-bin\KSHClient.exe            (Client 만: integration 이 이걸로 진짜 설치 점검)
param(
    [Parameter(Mandatory)] [string] $Key,
    [Parameter(Mandatory)] [string] $Project,
    [Parameter(Mandatory)] [string] $Iss,
    [Parameter(Mandatory)] [string] $IssPublish,
    [Parameter(Mandatory)] [string] $Version,
    [switch] $Zip,
    [string] $Prefix = ''
)
$ErrorActionPreference = 'Stop'
$out = "publish\$Key"
dotnet publish $Project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:Version=$Version -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Zip) { Compress-Archive -Path "$out/*" -DestinationPath "$Prefix-$Version-win-x64-portable.zip" -Force }

if ($Key -eq 'client') {
    New-Item -ItemType Directory -Force selftest-bin | Out-Null
    Copy-Item "$out\KSHClient.exe" selftest-bin\
}

# Inno Setup: 러너에 이미 있으면 그대로, 없으면 설치 (원래는 매번 choco install)
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (-not (Test-Path $iscc)) {
    choco install innosetup -y --no-progress | Out-Null
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
& $iscc /Q "/DMyAppVersion=$Version" "/DPublishDir=$IssPublish" ($Iss -replace '/', '\')
exit $LASTEXITCODE
