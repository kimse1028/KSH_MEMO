using System.Diagnostics;
using System.Text.RegularExpressions;

namespace HinamizawaGit.Core;

// PC 에 깔린 git 찾기. 순서: PATH -> Git for Windows 기본 설치 위치 -> SourceTree 내장 git -> GitHub Desktop 에 들어 있는 git
public static class GitLocator
{
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string? Find(string? preferred = null)
    {
        if (!string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred)) return preferred;

        bool windows = OperatingSystem.IsWindows();
        string exe = windows ? "git.exe" : "git";

        // 원래: 이 앱이 켜질 때 받은 PATH 만 봄 -> 켜 둔 채 Git 을 설치하면 다시 켜야 찾았음
        foreach (var dir in PathDirs())
        {
            // Mac 의 /usr/bin/git 은 껍데기 -> Homebrew 등 진짜 git 을 먼저 (아래 UnixGitCandidates 맨 뒤에서 봄)
            if (OperatingSystem.IsMacOS() && dir.TrimEnd('/') == "/usr/bin") continue;
            try
            {
                var candidate = Path.Combine(dir, exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // PATH 에 이상한 글자가 든 항목은 건너뜀
            }
        }

        // v3.5 Mac: Finder 에서 켠 앱은 PATH 가 /usr/bin:/bin 뿐이라 Homebrew git 을 못 봄 -> 자리를 직접 봄.
        // /usr/bin/git 은 Xcode 명령줄 도구가 없으면 설치 창을 띄우는 껍데기라 맨 뒤 (git --version 확인에서 Broken 으로 걸러짐)
        if (!windows)
        {
            foreach (var candidate in UnixGitCandidates())
                if (File.Exists(candidate)) return candidate;
            return null;
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
        {
            var candidate = Path.Combine(root, "Git", "cmd", "git.exe");
            if (File.Exists(candidate)) return candidate;
        }

        // SourceTree 의 "내장 Git" (SourceTree 만 깔고 Git for Windows 는 안 깐 PC)
        foreach (var candidate in SourceTreeGitCandidates())
            if (File.Exists(candidate)) return candidate;

        // GitHub Desktop 안에 든 git (Git for Windows 를 따로 안 깔았어도 이게 있는 경우가 많음)
        try
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitHubDesktop");
            if (Directory.Exists(desktop))
            {
                foreach (var app in Directory.GetDirectories(desktop, "app-*").OrderByDescending(d => d))
                {
                    var candidate = Path.Combine(app, "resources", "app", "git", "cmd", "git.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch
        {
            // 못 찾으면 null
        }
        return null;
    }

    // PATH 폴더들: 이 앱의 PATH + (Windows) 레지스트리의 지금 시스템/사용자 PATH.
    // 설치 프로그램이 PATH 를 바꿔도 이미 켜진 앱의 PATH 는 그대로라서, 새 값을 직접 읽어야 다시 안 켜고 찾음
    public static IEnumerable<string> PathDirs()
    {
        var sources = new List<string?> { Environment.GetEnvironmentVariable("PATH") };
        if (OperatingSystem.IsWindows())
        {
            try { sources.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)); } catch { }
            try { sources.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)); } catch { }
        }
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var source in sources)
        {
            foreach (var raw in (source ?? "").Split(Path.PathSeparator))
            {
                var dir = raw.Trim().Trim('"');
                if (dir.Length == 0) continue;
                if (OperatingSystem.IsWindows()) dir = Environment.ExpandEnvironmentVariables(dir);
                if (seen.Add(dir)) yield return dir;
            }
        }
    }

    // 이 앱이 쓰는 git 기능의 최소 버전: Pull 미리보기 뒤 합칠 때 쓰는 merge --autostash 가 2.27 부터
    public static readonly Version MinimumVersion = new(2, 27);

    // "git version 2.47.1.windows.2" -> 2.47.1 (못 읽으면 null)
    public static Version? ParseVersion(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var m = Regex.Match(output, @"git version (\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return null;
        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    // Mac·Linux 에서 git 이 흔히 있는 자리 (Homebrew Apple 칩 -> Homebrew Intel·직접 설치 -> MacPorts -> Xcode 도구 -> 시스템)
    public static IEnumerable<string> UnixGitCandidates()
    {
        yield return "/opt/homebrew/bin/git";
        yield return "/usr/local/bin/git";
        yield return "/opt/local/bin/git";
        yield return "/Library/Developer/CommandLineTools/usr/bin/git";
        yield return "/usr/bin/git";
    }

    // Mac 에서 Finder 로 켠 앱이 git 을 부를 때 더할 PATH (훅이 node·python 등을 Homebrew 에서 찾게)
    public static string ExtendedPath(string? current)
    {
        if (!OperatingSystem.IsMacOS()) return current ?? "";
        var dirs = (current ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var extra in new[] { "/opt/homebrew/bin", "/opt/homebrew/sbin", "/usr/local/bin" })
            if (!dirs.Contains(extra)) dirs.Insert(0, extra);
        foreach (var basic in new[] { "/usr/bin", "/bin", "/usr/sbin", "/sbin" })
            if (!dirs.Contains(basic)) dirs.Add(basic);
        return string.Join(':', dirs);
    }

    public static IEnumerable<string> SourceTreeGitCandidates()
    {
        var root = Path.Combine(LocalAppData, "Atlassian", "SourceTree", "git_local");
        yield return Path.Combine(root, "cmd", "git.exe");
        yield return Path.Combine(root, "bin", "git.exe");
        yield return Path.Combine(root, "mingw64", "bin", "git.exe");
        yield return Path.Combine(root, "mingw32", "bin", "git.exe");
    }

    // PuTTY 의 plink (SourceTree 에서 SSH 를 PuTTY 로 쓰는 경우 .ppk 키가 Pageant 에 올라가 있음)
    // 순서: SourceTree 안에 든 것(최신 버전) -> PuTTY 설치 폴더 -> PATH
    public static string? FindPlink()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var st = Path.Combine(LocalAppData, "SourceTree");
            if (Directory.Exists(st))
            {
                foreach (var app in Directory.GetDirectories(st, "app-*").OrderByDescending(d => d, VersionOrder.Instance))
                {
                    var candidate = Path.Combine(app, "tools", "putty", "plink.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch
        {
        }
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
        {
            foreach (var candidate in new[]
                     {
                         Path.Combine(root, "PuTTY", "plink.exe"),
                         Path.Combine(root, "Atlassian", "SourceTree", "tools", "putty", "plink.exe"),
                     })
                if (File.Exists(candidate)) return candidate;
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), "plink.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    // Pageant(PuTTY 키 보관 프로그램)가 떠 있나. SourceTree 를 켜 두면 SourceTree 가 띄워 둠
    public static bool IsPageantRunning()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var list = Process.GetProcessesByName("pageant");
            foreach (var p in list) p.Dispose();
            return list.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // app-3.4.9 < app-3.4.20 이 되게 숫자로 비교
    private sealed class VersionOrder : IComparer<string>
    {
        public static readonly VersionOrder Instance = new();
        public int Compare(string? a, string? b)
        {
            static Version V(string? s)
            {
                var name = Path.GetFileName(s ?? "");
                var dash = name.IndexOf('-');
                return Version.TryParse(dash >= 0 ? name[(dash + 1)..] : name, out var v) ? v : new Version(0, 0);
            }
            int c = V(a).CompareTo(V(b));
            return c != 0 ? c : string.CompareOrdinal(a, b);
        }
    }

    // Git Bash (터미널 열기 버튼). git.exe 위치에서 거슬러 올라가 찾음
    public static string? FindGitBash(string gitPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(gitPath);
            for (int i = 0; i < 3 && dir != null; i++)
            {
                var candidate = Path.Combine(dir, "git-bash.exe");
                if (File.Exists(candidate)) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch
        {
        }
        return null;
    }
}
