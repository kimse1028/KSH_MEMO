using System.Text;
using KshClient.Services;

namespace KshClient;

// 자체 점검 (KSHClient --selftest <dmg 폴더> <결과 폴더>, macOS CI 에서 dmg 를 다 만든 뒤):
// 진짜 dmg 로 임시 응용 프로그램 폴더에 설치 -> 버전 읽기 -> 서명 확인 -> 로그인 항목 -> 같은 자리 다시 설치(업데이트) -> 제거.
// 사용자 Mac 의 /Applications 는 안 건드림. 창 없음. 성공하면 ok.txt + 0, 실패하면 error.txt + 1 (selftest.txt 에 단계별 기록)
// WPF 판 SelfTest.cs (Windows 설치 파일로 설치·제거) 의 Mac 판
public static class SelfTest
{
    public static async Task<int> RunAsync(string dmgFolder, string outFolder)
    {
        Directory.CreateDirectory(outFolder);
        var log = new StringBuilder();
        void Log(string line)
        {
            log.AppendLine($"{DateTime.Now:HH:mm:ss} {line}");
            Console.WriteLine(line);
        }
        var root = Path.Combine(Path.GetTempPath(), "ksh-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Mac 에서만 돌릴 수 있음 (hdiutil, ditto)");
            MacApps.SystemApps = Path.Combine(root, "Applications");
            MacApps.UserApps = Path.Combine(root, "UserApplications");
            MacApps.LaunchAgents = Path.Combine(root, "LaunchAgents");
            MacApps.UseTrash = false;
            Directory.CreateDirectory(MacApps.SystemApps);
            Log($"칩 {MacApps.Arch}, 임시 폴더 {root}");

            var apps = MacApps.Supported.Select(p => (Prefix: p.AssetPrefix, Bundle: MacApps.Of(p).Bundle, Exe: p.ProcessName, Product: (Product?)p))
                .Append(("KSHClient", MacApps.ClientBundle, "KSHClient", null)).ToList();
            int tested = 0;
            foreach (var (prefix, bundle, exe, product) in apps)
            {
                // v3.9: 앱마다 따로 릴리스라 이번에 만든 dmg 만 있음 -> 없는 앱은 건너뜀 (원래: 하나라도 없으면 실패)
                var dmg = Directory.GetFiles(dmgFolder, $"{prefix}-*-mac-{MacApps.Arch}.dmg").OrderBy(f => f).LastOrDefault();
                if (dmg == null)
                {
                    Log($"[{prefix}] 이번엔 dmg 없음 -> 건너뜀");
                    continue;
                }
                tested++;
                var name = Path.GetFileName(dmg);
                var version = name[(prefix.Length + 1)..name.IndexOf("-mac-", StringComparison.Ordinal)];
                Log($"[{prefix}] {name}");

                var placed = await MacApps.InstallBundleAsync(dmg, bundle);
                Check(placed == Path.Combine(MacApps.SystemApps, bundle), $"엉뚱한 곳에 넣음: {placed}");
                var found = MacApps.FindBundle(bundle);
                Check(found?.Version == version, $"버전을 못 읽음: {found?.Version} (dmg {version})");
                Check(File.Exists(Path.Combine(placed, "Contents", "MacOS", exe)), $"실행 파일 {exe} 이 없음");
                var sign = MacApps.Run("/usr/bin/codesign", 60_000, "--verify", "--deep", "--strict", placed);
                Check(sign.Code == 0, "복사한 앱 서명이 깨짐: " + sign.Err.Trim());
                Log($"  설치 {found!.Version}, 서명 확인");

                if (product != null && MacApps.Of(product).Options.Any(o => o.Task == "startup"))
                {
                    MacApps.SetLoginItem(product, placed, true);
                    var lint = MacApps.Run("/usr/bin/plutil", 10_000, "-lint", MacApps.LoginItemPath(product));
                    Check(lint.Code == 0, "로그인 항목 plist 가 틀림: " + lint.Out + lint.Err);
                    Log("  로그인 항목 plist 확인");
                }

                // 같은 자리 다시 설치 (업데이트와 같은 길): 옛 앱을 치우고 새 앱 하나만 남아야 함
                await MacApps.InstallBundleAsync(dmg, bundle);
                var leftovers = Directory.GetDirectories(MacApps.SystemApps).Select(Path.GetFileName).Where(n => n!.StartsWith('.')).ToList();
                Check(leftovers.Count == 0, "다시 설치한 뒤 찌꺼기가 남음: " + string.Join(", ", leftovers));
                Check(MacApps.FindBundle(bundle)?.Version == version, "다시 설치한 뒤 버전을 못 읽음");
                Log("  다시 설치 확인");

                if (product != null)
                {
                    int code = await MacApps.UninstallAsync(product, MacApps.FindBundle(bundle)!);
                    Check(code == 0 && MacApps.Find(product) == null && !MacApps.HasLoginItem(product), $"제거가 안 됨 (코드 {code})");
                    Log("  제거 확인");
                }
            }
            Check(tested > 0, $"{MacApps.Arch} dmg 가 하나도 없음 ({dmgFolder})");
            Check(!Directory.GetDirectories("/Volumes").Any(v => v.Contains("KSH-mount")), "dmg 가 열린 채 남음");
            File.WriteAllText(Path.Combine(outFolder, "selftest.txt"), log.ToString());
            File.WriteAllText(Path.Combine(outFolder, "ok.txt"), "ok\n");
            return 0;
        }
        catch (Exception ex)
        {
            Log("실패: " + ex.Message);
            File.WriteAllText(Path.Combine(outFolder, "selftest.txt"), log.ToString());
            File.WriteAllText(Path.Combine(outFolder, "error.txt"), ex.ToString());
            return 1;
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
