# 폴더를 zip 으로 묶어 비공개 초안 릴리스(<Name>)에 올림: 아티팩트를 못 받는 곳에서도 화면 캡처를 볼 수 있게.
# 초안이라 Releases 목록에는 저장소 관리자에게만 보이고, 매번 지우고 새로 만듦. 필요: GH_TOKEN, contents: write
param(
    [Parameter(Mandatory)] [string] $Folder,
    [Parameter(Mandatory)] [string] $Name,
    [string] $Notes = 'KSH CI'
)
if (-not (Test-Path $Folder)) { Write-Output "no $Folder"; exit 0 }
$zip = (Split-Path $Folder -Leaf) + '.zip'
Compress-Archive -Path "$Folder/*" -DestinationPath $zip -Force
$repo = $env:GITHUB_REPOSITORY
$jq = '.[] | select(.draft and .name == "' + $Name + '") | .id'
$ids = gh api "repos/$repo/releases?per_page=100" --jq $jq
foreach ($id in $ids) { if ($id) { gh api -X DELETE "repos/$repo/releases/$id" | Out-Null } }
gh release create $Name $zip --draft --title $Name --target $env:GITHUB_SHA --notes "$Notes ($env:GITHUB_SHA)"
exit $LASTEXITCODE
