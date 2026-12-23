using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using KshMahjong.Services;

namespace KshMahjong;

public partial class App : Application
{
    // "--snapshot <폴더>": 점검 모드 (임시 폴더에 기록, 늘 같은 문제, 화면 없이 그림). CI 용
    public static string? SnapshotDir { get; set; }
    public static bool PaintOnly { get; set; }              // --paint-window: 그린 대국 화면만 띄움 (CaptureCheck)
    public static MainWindow? Window { get; private set; }

    private IDisposable? _letters;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (PaintOnly)
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime only) only.MainWindow = CaptureCheck.PaintWindow();
            base.OnFrameworkInitializationCompleted();
            return;
        }
        KshUi.Fonts(this);
        Settings.Load();
        Records.Load();
        MatchLog.Load();
        var s = Settings.Current;
        // KSH Client 가 이 앱이 꺼져 있을 때 보낸 테마 편지
        if (SnapshotDir == null && ThemeRequest.Take(ThemeRequest.Mahjong) is { } letter)
        {
            s.Theme = ThemePalette.TryFind(letter.Theme)?.Key ?? s.Theme;
            s.DarkMode = letter.DarkMode;
            Settings.Save();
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
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = Window = new MainWindow();
            if (SnapshotDir == null)
            {
                _letters = ThemeRequest.Watch(ThemeRequest.Mahjong, l => Window?.ApplyThemeLetter(l));
                desktop.Exit += (_, _) => _letters?.Dispose();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void SettingsMenu_Click(object? sender, EventArgs e) => Window?.OpenSettings();
}
