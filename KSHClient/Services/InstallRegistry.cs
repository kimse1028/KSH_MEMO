using System.IO;
using Microsoft.Win32;

namespace KshClient.Services;

// 설치된 앱 정보 (Inno Setup 이 Windows 설치 목록에 쓰는 값)
public sealed record Installed(string Version, string Folder, string ExePath, string? Uninstaller);

// HKCU(관리자 권한 없이 설치)\Software\Microsoft\Windows\CurrentVersion\Uninstall\{AppId}_is1
// 혹시 관리자 권한으로 깐 것도 찾게 HKLM 64/32 비트도 봄
public static class InstallRegistry
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    public static string KeyName(string appId) => "{" + appId + "}_is1";

    public static Installed? Find(string appId, string exeName)
    {
        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.CurrentUser, RegistryView.Default),
                     (RegistryHive.LocalMachine, RegistryView.Registry64),
                     (RegistryHive.LocalMachine, RegistryView.Registry32),
                 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(UninstallKey + KeyName(appId));
                if (key == null) continue;
                var folder = (key.GetValue("InstallLocation") as string) ?? (key.GetValue("Inno Setup: App Path") as string) ?? "";
                folder = folder.Trim().Trim('"');
                if (folder.Length == 0) continue;
                var exe = Path.Combine(folder, exeName);
                if (!File.Exists(exe)) continue;   // 목록에만 남고 파일은 없음 = 안 깔린 것으로 봄
                var version = (key.GetValue("DisplayVersion") as string) ?? "0.0.0";
                var uninstaller = UninstallerPath(key.GetValue("UninstallString") as string);
                return new Installed(version, folder, exe, uninstaller);
            }
            catch
            {
                // 못 읽는 곳은 건너뜀
            }
        }
        return null;
    }

    // "C:\...\unins000.exe" (따옴표 포함, 뒤에 인수가 붙기도 함) -> 실행 파일 경로만
    public static string? UninstallerPath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }
        int exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : command;
    }

    public static bool KeyExists(RegistryHive hive, string subKey)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = root.OpenSubKey(subKey);
            return key != null;
        }
        catch
        {
            return false;
        }
    }
}
