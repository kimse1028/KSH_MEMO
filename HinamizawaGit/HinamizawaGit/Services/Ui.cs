using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using HinamizawaGit.Core;

namespace HinamizawaGit.Services;

// 화면 여기저기서 쓰는 작은 도구 (시간 표시, 휴지통, 탐색기/터미널 열기, git 오류 풀어쓰기)
public static partial class Ui
{
    public static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    // "방금", "5분 전", "오늘 14:20", "어제 09:10", "12월 3일", "2025. 3. 2."
    public static string When(DateTimeOffset time)
    {
        var local = time.LocalDateTime;
        var now = DateTime.Now;
        var span = now - local;
        if (span.TotalSeconds < 0) return local.ToString("M월 d일 HH:mm", Ko);
        if (span.TotalMinutes < 1) return "방금";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}분 전";
        if (local.Date == now.Date) return "오늘 " + local.ToString("HH:mm", Ko);
        if (local.Date == now.Date.AddDays(-1)) return "어제 " + local.ToString("HH:mm", Ko);
        if (local.Year == now.Year) return local.ToString("M월 d일", Ko);
        return local.ToString("yyyy. M. d.", Ko);
    }

    public static string FullTime(DateTimeOffset time) => time.LocalDateTime.ToString("yyyy년 M월 d일 (ddd) HH:mm", Ko);

    // git 진행 줄에서 % 뽑기 ("Writing objects:  43% (3/7)")
    [GeneratedRegex(@"(\d{1,3})%")]
    private static partial Regex Percent();

    public static (string Stage, int? Percent) ParseProgress(string line)
    {
        var m = Percent().Match(line);
        int colon = line.IndexOf(':');
        string stage = colon > 0 ? line[..colon].Trim() : line.Trim();
        stage = stage switch
        {
            "Enumerating objects" => "개체 세는 중",
            "Counting objects" => "개체 세는 중",
            "Compressing objects" => "압축하는 중",
            "Writing objects" => "올리는 중",
            "Receiving objects" => "받는 중",
            "Resolving deltas" => "정리하는 중",
            "Updating files" => "파일 쓰는 중",
            _ => stage.StartsWith("remote") ? "Remote 준비 중" : stage,
        };
        return (stage, m.Success ? int.Parse(m.Groups[1].Value) : null);
    }

    // 자주 나오는 git 오류를 알아듣기 쉬운 한 줄로. 원문은 "자세히"에서 그대로 보여줌
    // v3.3: 풀이 글은 캐릭터 말투 (KshVoice source.why.*). 말투를 끄면 원래 글 그대로 (원래 글은 Shared/Voice/Voice.Source.cs 의 두 번째 인자)
    public static string Explain(string error)
    {
        string e = error;
        bool Has(string s) => e.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("Please tell me who you are") || Has("empty ident name")) return KshVoice.Say("source.why.identity");
        if (Has("Authentication failed") || Has("could not read Username") || Has("terminal prompts disabled") || Has("Invalid username or password"))
            return KshVoice.Say("source.why.auth");
        if (Has("Permission denied (publickey)")) return KshVoice.Say("source.why.ssh");
        if (Has("Could not resolve host") || Has("unable to access") && Has("resolve")) return KshVoice.Say("source.why.host");
        if (Has("[rejected]") && (Has("fetch first") || Has("non-fast-forward")))
            return KshVoice.Say("source.why.rejected");
        if (Has("stale info")) return KshVoice.Say("source.why.stale");
        if (Has("would be overwritten by")) return KshVoice.Say("source.why.overwrite");
        if (Has("Need to specify how to reconcile divergent branches") || Has("Not possible to fast-forward"))
            return KshVoice.Say("source.why.diverged");
        if (Has("CONFLICT")) return KshVoice.Say("source.why.conflict");
        if (Has("not fully merged")) return KshVoice.Say("source.why.unmerged");
        // 원래: "다른 git 작업이 진행 중 (index.lock). 다른 도구를 닫고 다시 해야 함"
        if (Has("index.lock")) return KshVoice.Say("source.why.lock");
        if (GitRunner.IsLockBusy(e)) return KshVoice.Say("source.why.lockBusy");
        if (Has("nothing to commit")) return KshVoice.Say("source.why.nothing");
        if (Has("has no upstream branch")) return KshVoice.Say("source.why.noUpstream");
        if (Has("does not appear to be a git repository")) return KshVoice.Say("source.why.badRemote");
        if (Has("already exists")) return KshVoice.Say("source.why.exists");
        if (Has("not a valid branch name") || Has("is not a valid")) return KshVoice.Say("source.why.badName");
        if (Has("hook") && Has("declined") || Has("pre-commit")) return KshVoice.Say("source.why.hook");
        var first = e.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .FirstOrDefault(l => !l.StartsWith("hint:")) ?? e.Trim();
        if (first.StartsWith("fatal: ")) first = first[7..];
        if (first.StartsWith("error: ")) first = first[7..];
        return first.Length > 160 ? first[..160] + "…" : first;
    }

    public static bool IsIdentityError(GitResult r) => r.Message.Contains("Please tell me who you are") || r.Message.Contains("empty ident name");

    // ---------- 바깥 프로그램 ----------

    public static void OpenFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    public static void RevealFile(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    public static void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    // 터미널: Git Bash -> Windows Terminal -> 명령 프롬프트
    public static void OpenTerminal(string folder, string gitPath)
    {
        try
        {
            var bash = GitLocator.FindGitBash(gitPath);
            if (bash != null)
            {
                Process.Start(new ProcessStartInfo(bash, $"--cd=\"{folder}\"") { UseShellExecute = true, WorkingDirectory = folder });
                return;
            }
        }
        catch { }
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{folder}\"") { UseShellExecute = true });
            return;
        }
        catch { }
        try { Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true, WorkingDirectory = folder }); } catch { }
    }

    // ---------- 휴지통 ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    // 추적 안 하는 파일 "버리기"는 휴지통으로 (실수해도 되살릴 수 있게). 안 되면 그냥 지움
    public static Task SendToRecycleBin(string path)
    {
        try
        {
            const uint FO_DELETE = 3;
            const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = path + "\0\0",
                fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI,
            };
            if (SHFileOperation(ref op) == 0 && !File.Exists(path)) return Task.CompletedTask;
        }
        catch
        {
        }
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
