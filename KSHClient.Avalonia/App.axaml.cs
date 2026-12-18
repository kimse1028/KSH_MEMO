using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using KshClient.Services;

namespace KshClient;

// WPF 판 App.xaml.cs 를 옮긴 것. 켜는 순서(설정 -> 말투 -> 테마 -> 창)는 같음.
// 하나만 실행·[업데이트] 요청 넘기기는 Program.cs (AppPipe "KSHClient.Instance")
public partial class App : Application
{
    // --snapshot <폴더>: 점검 모드. 가짜 설치 상태로 화면을 캡처하고 동작을 돌려본 뒤 끝냄 (CI)
    public static string? SnapshotDir { get; set; }

    public static MainWindow? Window { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        KshUi.Fonts(this);
        // Mac: 대사표의 "알림 영역", "바로가기와 시작 메뉴", "설치 프로그램" 을 Mac 이름으로 (Platform.MacWords + Client 몫)
        KshVoice.Filter = Platform.IsMac ? MacClientWords : null;

        if (SnapshotDir != null)
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                Snapshot.Fail(e.Exception);
                e.Handled = true;
            };

        ClientSettings.Load();
        KshVoice.Use(null, ClientSettings.Current.Voice);   // v3.2 캐릭터 말투 켜고 끄기
        ThemeManager.Apply(ClientSettings.Current.Theme, ClientSettings.Current.DarkMode);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 설치 관리 앱이라 창을 닫으면 끝 (Note·Usage 처럼 메뉴 막대에 남지 않음)
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Window = new MainWindow();
            desktop.MainWindow = Window;
        }

        // Mac: Dock 아이콘을 누르면 창을 앞으로
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            activatable.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen) Window?.BringForward();
            };

        base.OnFrameworkInitializationCompleted();
    }

    // 공용 Mac 낱말(⌘, Finder, 메뉴 막대) + Client 대사의 Windows 설치 이야기
    //  "바로가기와 시작 메뉴도 같이 없어져" -> "로그인 항목도 같이 없어져" (Mac 판은 로그인할 때 실행 항목을 같이 지움)
    //  "설치 프로그램을 여는 중" -> "새 버전을 여는 중" (Mac 판은 설치 프로그램 없이 새 앱을 바로 켬)
    public static string MacClientWords(string text)
        => Platform.MacWords(text)
            .Replace("바로가기와 시작 메뉴도", "로그인 항목도").Replace("바로가기랑 시작 메뉴도", "로그인 항목도")
            .Replace("설치 프로그램을", "새 버전을").Replace("설치 프로그램", "새 버전");

    private void SettingsMenu_Click(object? sender, EventArgs e) => Window?.ShowSettingsSheet();
    private void RefreshMenu_Click(object? sender, EventArgs e) => Window?.RefreshAll();
}
