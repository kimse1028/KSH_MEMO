using System.Runtime.InteropServices;
using System.Text;
using HinamizawaGit.Core;

namespace HinamizawaGit.Services;

// PR 용 토큰을 Windows 자격 증명 관리자에 저장 (git 의 로그인과 같은 곳, 이름만 "HinamizawaGit:서버")
// 제어판 > 자격 증명 관리자 > Windows 자격 증명 에서 보이고 지울 수 있음
public static class CredentialStore
{
    private const int CredTypeGeneric = 1;
    private const int CredPersistLocalMachine = 2;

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

    public static HostCredential? Read(string target)
    {
        try
        {
            if (!CredRead(target, CredTypeGeneric, 0, out var ptr)) return null;
            try
            {
                var c = Marshal.PtrToStructure<Credential>(ptr);
                var secret = c.CredentialBlobSize > 0 && c.CredentialBlob != IntPtr.Zero
                    ? Marshal.PtrToStringUni(c.CredentialBlob, c.CredentialBlobSize / 2)
                    : "";
                return secret.Length > 0 ? new HostCredential(c.UserName ?? "", secret) : null;
            }
            finally
            {
                CredFree(ptr);
            }
        }
        catch
        {
            return null;
        }
    }

    public static bool Save(string target, HostCredential credential)
    {
        var blob = Encoding.Unicode.GetBytes(credential.Secret);
        var ptr = Marshal.AllocHGlobal(Math.Max(1, blob.Length));
        try
        {
            Marshal.Copy(blob, 0, ptr, blob.Length);
            var c = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = target,
                Comment = "KSH Source (PR 만들기/목록)",   // 원래 "Hinamizawa Git (...)". 저장 이름(HinamizawaGit:서버)은 그대로라 저장한 토큰이 이어짐
                CredentialBlobSize = blob.Length,
                CredentialBlob = ptr,
                Persist = CredPersistLocalMachine,
                UserName = credential.User.Length > 0 ? credential.User : null,
            };
            return CredWrite(ref c, 0);
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public static void Delete(string target)
    {
        try { CredDelete(target, CredTypeGeneric, 0); }
        catch { }
    }
}
