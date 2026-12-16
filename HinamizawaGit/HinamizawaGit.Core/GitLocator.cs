namespace HinamizawaGit.Core;

// PC 에 깔린 git 찾기. 순서: PATH -> Git for Windows 기본 설치 위치 -> GitHub Desktop 에 들어 있는 git
public static class GitLocator
{
    public static string? Find(string? preferred = null)
    {
        if (!string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred)) return preferred;

        bool windows = OperatingSystem.IsWindows();
        string exe = windows ? "git.exe" : "git";

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // PATH 에 이상한 글자가 든 항목은 건너뜀
            }
        }

        if (!windows) return null;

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
