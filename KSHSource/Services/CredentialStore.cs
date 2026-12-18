using HinamizawaGit.Core;

namespace HinamizawaGit.Services;

// PR 용 토큰 저장. 이름은 WPF 판과 같게 "HinamizawaGit:서버".
// WPF 판: Windows 자격 증명 관리자 (CredRead/CredWrite). Mac 판: 키체인 (키체인 접근 앱에서 보이고 지울 수 있음).
// 실제 저장은 네 앱 공용 Shared/Avalonia/SecretStore.cs (Mac 키체인 / Windows 자격 증명 / 그 밖은 사용자만 읽는 파일)
public static class CredentialStore
{
    public static HostCredential? Read(string target)
        => SecretStore.Read(target) is { } c && c.Secret.Length > 0 ? new HostCredential(c.User, c.Secret) : null;

    public static bool Save(string target, HostCredential credential)
        => SecretStore.Save(target, credential.User, credential.Secret);

    public static void Delete(string target) => SecretStore.Delete(target);
}
