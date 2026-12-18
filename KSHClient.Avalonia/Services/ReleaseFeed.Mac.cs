namespace KshClient.Services;

// Mac 판: 릴리스에서 그 앱의 Mac dmg 고르기 (WPF 판 ReleaseFeed.Latest 는 Windows 설치 파일 KSHNote-Setup-<버전>.exe 를 봄)
// 파일 이름 = tools/ci/package-mac.sh 가 만드는 이름: KSHNote-3.5.0-mac-arm64.dmg / KSHNote-3.5.0-mac-x64.dmg
// Windows 설치 파일만 먼저 올라간 릴리스(3.3 이하)는 건너뜀 -> Mac 에서 받을 게 없는 버전을 새 버전으로 알리지 않음
public static partial class ReleaseFeed
{
    public static string MacAssetName(string assetPrefix, string version, string arch) => $"{assetPrefix}-{version}-mac-{arch}.dmg";

    public static (Release Release, ReleaseAsset Asset)? LatestMac(IEnumerable<Release> releases, string assetPrefix, string arch)
    {
        foreach (var r in releases.OrderByDescending(r => r.Version))
            if (r.Asset(MacAssetName(assetPrefix, r.VersionText, arch)) is { } asset)
                return (r, asset);
        return null;
    }
}
