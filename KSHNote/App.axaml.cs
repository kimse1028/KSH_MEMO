using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using KSHNote.Services;
using StickyTodo.Services;

namespace KSHNote;

public partial class App : Application
{
    // "--snapshot <폴더>" 로 실행하면 점검 모드: 예시 데이터로 화면을 캡처하고 기본 동작을 돌려본 뒤 종료 (Program.cs)
    public static string? SnapshotDir { get; set; }

    // "--settings": 설정부터 열고 시작 (떠 있는 앱이 있으면 그 앱이 설정을 엶)
    public static bool OpenSettingsOnStart { get; set; }

    public static MainWindow? Window { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // 글꼴: Windows Segoe UI + 맑은 고딕, Mac Apple SD Gothic Neo (Services/Platform.cs)
        Resources["UiFont"] = Platform.UiFont;

        TodoStore.Load();   // 달력이 그려지기 전에 데이터부터
        // 꺼져 있는 동안 KSH Client 에서 테마를 바꿨으면 그걸로 (Windows 에서 같이 쓸 때. 점검 모드는 임시 폴더)
        if (ThemeRequest.Take(ThemeRequest.Note) is { } letter)
        {
            ApplyThemeLetter(letter);
            TodoStore.Save();
        }
        // 화면을 만들기 전에 테마 색/그림부터 (저장된 캐릭터 + 다크 모드. 처음엔 미온) + 캐릭터 말투 켜고 끄기
        KshVoice.Use(null, TodoStore.Data.Voice);
        ThemeManager.Apply(TodoStore.Data.Theme, TodoStore.Data.DarkMode);

        if (SnapshotDir != null)
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                Snapshot.Fail(e.Exception);
                e.Handled = true;
            };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 창을 닫아도(숨겨도) 앱은 알림 영역 / 메뉴 막대·Dock 에서 계속 실행. 끄는 건 메뉴 "종료"·⌘Q 로만
            desktop.ShutdownMode = SnapshotDir != null ? ShutdownMode.OnMainWindowClose : ShutdownMode.OnExplicitShutdown;
            Window = new MainWindow();
            desktop.MainWindow = Window;
            // ⌘Q, 로그아웃, 컴퓨터 끄기: 숨기지 말고 저장 후 종료
            desktop.ShutdownRequested += (_, _) => Window?.PrepareExit();
        }

        // Mac: Dock 아이콘을 누르면 (창이 숨어 있어도) 다시 보임
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            activatable.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen) Window?.ShowWidget();
            };

        base.OnFrameworkInitializationCompleted();
    }

    // 진짜 종료 (메뉴 "종료", 새로 켠 앱이 이전 것을 닫을 때). 창이 저장하고 닫힘
    public static void Quit()
    {
        Window?.ExitApp();
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }

    // KSH Client 테마 편지. 모르는 캐릭터 이름이면 캐릭터는 그대로 두고 다크 모드만
    internal static void ApplyThemeLetter(ThemeRequest.Letter letter)
    {
        if (ThemePalette.TryFind(letter.Theme) is { } theme) TodoStore.Data.Theme = theme.Key;
        TodoStore.Data.DarkMode = letter.DarkMode;
    }

    // Mac 앱 메뉴 [설정…] (⌘,)
    private void SettingsMenu_Click(object? sender, EventArgs e) => Window?.ShowSettings();
}
