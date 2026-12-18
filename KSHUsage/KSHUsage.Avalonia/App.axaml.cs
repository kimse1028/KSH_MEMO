using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using KshUsage.Services;

namespace KshUsage;

public partial class App : Application
{
    // "--snapshot <폴더>": 점검 모드. 가짜 사용량으로 화면을 캡처하고 동작을 돌려본 뒤 종료 (CI 용, 실제 설정·로그인은 안 건드림)
    public static string? SnapshotDir { get; set; }

    public static MainWindow? Window { get; private set; }

    private IDisposable? _letters;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        KshUi.Fonts(this);

        UsageSettings.Load();
        var s = UsageSettings.Current;
        // KSH Client 가 꺼져 있을 때 보낸 테마 편지가 있으면 먼저 적용·저장
        if (SnapshotDir == null && ThemeRequest.Take(ThemeRequest.Usage) is { } letter)
        {
            s.Theme = ThemePalette.TryFind(letter.Theme)?.Key ?? s.Theme;
            s.DarkMode = letter.DarkMode;
            UsageSettings.Save();
        }
        KshVoice.Use(null, s.Voice);
        ThemeManager.Apply(s.Theme, s.DarkMode);

        if (SnapshotDir != null)
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                SnapshotKit.Fail(e.Exception);
                e.Handled = true;
            };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 창을 숨겨도 앱은 알림 영역 / 메뉴 막대에서 계속. 끄는 건 메뉴 "종료"·⌘Q
            desktop.ShutdownMode = SnapshotDir != null ? ShutdownMode.OnMainWindowClose : ShutdownMode.OnExplicitShutdown;
            Window = new MainWindow();
            desktop.MainWindow = Window;
            desktop.ShutdownRequested += (_, _) => Window?.PrepareExit();
            if (SnapshotDir == null)
            {
                Window.Tray = new TrayHost(Window);
                _letters = ThemeRequest.Watch(ThemeRequest.Usage, l => Dispatcher.UIThread.Post(() => Window?.ApplyThemeLetter(l)));
                desktop.Exit += (_, _) => _letters?.Dispose();
            }
        }

        // Mac: Dock 아이콘을 누르면 (창이 숨어 있어도) 다시 보임
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            activatable.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen) Window?.ShowWidget();
            };

        base.OnFrameworkInitializationCompleted();
    }

    private void SettingsMenu_Click(object? sender, EventArgs e) => Window?.ShowSettings();
    private void RefreshMenu_Click(object? sender, EventArgs e) => _ = Window?.RefreshAsync(userAsked: true);
}
