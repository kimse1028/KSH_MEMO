using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Ksh.Ui;

// 비밀 값(토큰, 세션 키) 저장 (Avalonia 판 공용, 3.5)
//  - Mac: 키체인 (security 명령. "키체인 접근" 앱에서 보이고 지울 수 있음). 값은 표준 입력으로 넘겨서 ps 에 안 보임
//  - Windows: 자격 증명 관리자 (WPF 판 KSH Source 의 CredentialStore 와 같은 곳·같은 이름이라 저장한 토큰이 이어짐)
//  - 그 밖(Linux 점검용): 사용자만 읽는 파일
public static class SecretStore
{
    // 점검 모드에서 실제 키체인을 안 건드리게 (설정하면 이 폴더의 파일로)
    public static string? FileFolder { get; set; }

    public static (string User, string Secret)? Read(string target)
    {
        try
        {
            if (FileFolder == null && OperatingSystem.IsMacOS()) return MacRead(target);
            if (FileFolder == null && OperatingSystem.IsWindows()) return WinRead(target);
            return FileRead(target);
        }
        catch
        {
            return null;
        }
    }

    public static bool Save(string target, string user, string secret)
    {
        try
        {
            if (FileFolder == null && OperatingSystem.IsMacOS()) return MacSave(target, user, secret);
            if (FileFolder == null && OperatingSystem.IsWindows()) return WinSave(target, user, secret);
            return FileSave(target, user, secret);
        }
        catch
        {
            return false;
        }
    }

    public static void Delete(string target)
    {
        try
        {
            if (FileFolder == null && OperatingSystem.IsMacOS()) Run("security", new[] { "delete-generic-password", "-s", target }, null);
            else if (FileFolder == null && OperatingSystem.IsWindows()) CredDelete(target, 1, 0);
            else File.Delete(FilePath(target));
        }
        catch { }
    }

    // ---------- Mac 키체인 ----------
    private static (string, string)? MacRead(string target)
    {
        var (code, output) = Run("security", new[] { "find-generic-password", "-s", target, "-g" }, null, stderr: true);
        if (code != 0) return null;
        // -g 는 비밀번호를 표준 오류에 password: "..." 로, 계정은 "acct"<blob>="..." 로 씀
        string user = "", secret = "";
        foreach (var line in output.Split('\n'))
        {
            var l = line.Trim();
            if (l.StartsWith("\"acct\"<blob>=\"")) user = l["\"acct\"<blob>=\"".Length..].TrimEnd('"');
            else if (l.StartsWith("password: \"")) secret = l["password: \"".Length..].TrimEnd('"');
            else if (l.StartsWith("password: 0x"))
            {
                // 영어가 아닌 글자가 있으면 16진수로 옴: password: 0x4142...  "AB..."
                var hex = l["password: 0x".Length..].Split(' ')[0];
                secret = Encoding.UTF8.GetString(Convert.FromHexString(hex));
            }
        }
        return secret.Length > 0 ? (user, secret) : null;
    }

    private static bool MacSave(string target, string user, string secret)
    {
        // -w 를 맨 끝에 값 없이 주면 표준 입력에서 비밀번호를 두 번 읽음 (명령줄에 비밀이 안 보이게)
        var (code, _) = Run("security", new[] { "add-generic-password", "-U", "-s", target, "-a", user.Length > 0 ? user : "token", "-l", target, "-w" },
            secret + "\n" + secret + "\n");
        return code == 0;
    }

    private static (int Code, string Output) Run(string file, string[] args, string? input, bool stderr = false)
    {
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardInput = input != null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        if (input != null)
        {
            p.StandardInput.Write(input);
            p.StandardInput.Close();
        }
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(10000))
        {
            try { p.Kill(); } catch { }
            return (-1, "");
        }
        return (p.ExitCode, stderr ? outTask.Result + "\n" + errTask.Result : outTask.Result);
    }

    // ---------- Windows 자격 증명 관리자 ----------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    private static (string, string)? WinRead(string target)
    {
        if (!CredRead(target, 1, 0, out var ptr)) return null;
        try
        {
            var c = Marshal.PtrToStructure<Credential>(ptr);
            var secret = c.CredentialBlobSize > 0 && c.CredentialBlob != IntPtr.Zero
                ? Marshal.PtrToStringUni(c.CredentialBlob, c.CredentialBlobSize / 2)
                : "";
            return secret.Length > 0 ? (c.UserName ?? "", secret) : null;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    private static bool WinSave(string target, string user, string secret)
    {
        var blob = Encoding.Unicode.GetBytes(secret);
        var ptr = Marshal.AllocHGlobal(Math.Max(1, blob.Length));
        try
        {
            Marshal.Copy(blob, 0, ptr, blob.Length);
            var c = new Credential
            {
                Type = 1,
                TargetName = target,
                Comment = "KSH",
                CredentialBlobSize = blob.Length,
                CredentialBlob = ptr,
                Persist = 2,
                UserName = user.Length > 0 ? user : null,
            };
            return CredWrite(ref c, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    // ---------- 파일 (점검 모드, Linux) ----------
    private static string FilePath(string target)
    {
        var folder = FileFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSH", "secrets");
        Directory.CreateDirectory(folder);
        var name = Convert.ToHexString(Encoding.UTF8.GetBytes(target));
        return Path.Combine(folder, name + ".txt");
    }

    private static (string, string)? FileRead(string target)
    {
        var path = FilePath(target);
        if (!File.Exists(path)) return null;
        var lines = File.ReadAllLines(path);
        return lines.Length >= 2 && lines[1].Length > 0 ? (lines[0], lines[1]) : null;
    }

    private static bool FileSave(string target, string user, string secret)
    {
        var path = FilePath(target);
        File.WriteAllLines(path, new[] { user, secret });
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return true;
    }
}
