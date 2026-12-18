using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace Ksh.Ui;

// KSH 앱 공용 화면 도우미 (Avalonia 판, 3.5)
//  - Fonts: UiFont(운영체제 글꼴) · IconFont(KSH Icons, Segoe Fluent Icons 자리 번호) · MonoFont
//  - Apply: 캐릭터 테마 색을 "...Brush" 이름으로 Application.Resources 에 넣음 (WPF 판 ThemeManager 와 같은 이름)
//           + Fluent 기본 컨트롤(툴팁, 오른쪽 클릭 메뉴)이 쓰는 색 이름도 같은 색으로
//  - Res: WPF SetResourceReference 자리 (코드로 만든 컨트롤에 DynamicResource)
public static class KshUi
{
    // 아이콘 글꼴: 앱 csproj 에서 Shared/Avalonia/KshIcons.ttf 를 Assets/Fonts/KshIcons.ttf 로 링크
    public static void Fonts(Application app)
    {
        var asm = app.GetType().Assembly.GetName().Name;
        app.Resources["UiFont"] = Platform.UiFont;
        app.Resources["IconFont"] = new FontFamily($"avares://{asm}/Assets/Fonts#KSH Icons");
        app.Resources["MonoFont"] = Platform.MonoFont;
    }

    public static void Apply(Application app, CharacterTheme theme, bool dark)
    {
        var res = app.Resources;
        var colors = dark ? ThemePalette.DarkColors : theme.Colors;
        foreach (var (name, hex) in colors)
            res[name + "Brush"] = Solid(hex);

        var accent = Color.Parse(colors["Accent"]);
        // 입력칸 글자 선택 = 강조색 35% (WPF SelectionOpacity 0.35)
        res["TextSelectionBrush"] = new ImmutableSolidColorBrush(Color.FromArgb(0x59, accent.R, accent.G, accent.B));
        res["ScrimBrush"] = new ImmutableSolidColorBrush(Color.FromArgb((byte)(dark ? 110 : 64), 0, 0, 0));
        res["TransparentBrush"] = new ImmutableSolidColorBrush(Colors.Transparent);
        res["ShadowColor"] = Color.FromArgb((byte)(dark ? 107 : 41), 0, 0, 0);

        // Fluent 테마의 툴팁·메뉴 색 이름 (이 이름들로 그림)
        res["ToolTipBackground"] = res["SurfaceBrush"];
        res["ToolTipForeground"] = res["TextBrush"];
        res["ToolTipBorderBrush"] = res["LineBrush"];
        res["MenuFlyoutPresenterBackground"] = res["SurfaceBrush"];
        res["MenuFlyoutPresenterBorderBrush"] = res["LineBrush"];
        res["MenuFlyoutItemBackground"] = res["TransparentBrush"];
        res["MenuFlyoutItemBackgroundPointerOver"] = res["HoverBrush"];
        res["MenuFlyoutItemBackgroundPressed"] = res["PressedBrush"];
        res["MenuFlyoutItemForeground"] = res["TextBrush"];
        res["MenuFlyoutItemForegroundPointerOver"] = res["TextBrush"];
        res["MenuFlyoutItemForegroundPressed"] = res["TextBrush"];
        res["MenuFlyoutItemForegroundDisabled"] = res["WaitingBrush"];
        res["MenuFlyoutItemKeyboardAcceleratorTextForeground"] = res["MutedBrush"];
        res["MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver"] = res["MutedBrush"];
        res["MenuFlyoutItemKeyboardAcceleratorTextForegroundPressed"] = res["MutedBrush"];

        res["MascotHeadImage"] = ThemePalette.Image(theme, "head-48.png");
        res["MascotSdImage"] = ThemePalette.Image(theme, "sd-384.png");
        res["MascotProfileImage"] = ThemePalette.Image(theme, "profile-144.png");

        // Fluent 기본 컨트롤(입력칸 오른쪽 클릭 메뉴 등)도 밝기를 맞춤
        app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    public static IBrush Solid(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));

    public static IBrush Brush(string key)
        => Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) && value is IBrush b
            ? b : Brushes.Magenta;

    // WPF SetResourceReference 자리: 테마가 바뀌면 같이 바뀜
    public static T Res<T>(this T element, AvaloniaProperty property, string key) where T : Control
    {
        element.Bind(property, element.GetResourceObservable(key));
        return element;
    }

    // 공용 컨트롤 모양 (KshControls.axaml 의 ControlTheme). 코드로 만든 버튼에
    public static Avalonia.Styling.ControlTheme? Theme(string key)
        => Application.Current!.TryGetResource(key, null, out var value) ? value as Avalonia.Styling.ControlTheme : null;

    public static T Themed<T>(this T control, string key) where T : StyledElement
    {
        control.Theme = Theme(key);
        return control;
    }

    public static readonly Avalonia.Input.Cursor Hand = new(Avalonia.Input.StandardCursorType.Hand);

    // 누를 수 있는 판 (설정의 테마 줄, 얼굴 칸): 올리면 HoverBrush, 누르면 click. 창 끌기와 안 겹치게 누름은 여기서 끝냄
    public static T Clickable<T>(this T panel, Action click, string? hoverBrush = "HoverBrush") where T : Panel
    {
        panel.Cursor = Hand;
        panel.Background ??= Brushes.Transparent;
        var normal = panel.Background;
        if (hoverBrush != null)
        {
            // 올렸을 때 색 묶음은 내릴 때 풀어야 함 (ClearValue 만 하면 테마가 바뀔 때 묶음이 다시 살아나 올린 색이 남았음)
            IDisposable? hover = null;
            panel.PointerEntered += (_, _) => { hover?.Dispose(); hover = panel.Bind(Panel.BackgroundProperty, panel.GetResourceObservable(hoverBrush)); };
            panel.PointerExited += (_, _) => { hover?.Dispose(); hover = null; panel.Background = normal; };
        }
        panel.PointerPressed += (_, e) => e.Handled = true;
        panel.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
            if (!panel.IsPointerOver) return;
            click();
        };
        return panel;
    }

    public static Border Clickable(this Border border, Action click, string? hoverBrush = "HoverBrush")
    {
        border.Cursor = Hand;
        border.Background ??= Brushes.Transparent;
        var normal = border.Background;
        if (hoverBrush != null)
        {
            // 올렸을 때 색 묶음은 내릴 때 풀어야 함 (ClearValue 만 하면 테마가 바뀔 때 묶음이 다시 살아나 올린 색이 남았음)
            IDisposable? hover = null;
            border.PointerEntered += (_, _) => { hover?.Dispose(); hover = border.Bind(Border.BackgroundProperty, border.GetResourceObservable(hoverBrush)); };
            border.PointerExited += (_, _) => { hover?.Dispose(); hover = null; border.Background = normal; };
        }
        border.PointerPressed += (_, e) => e.Handled = true;
        border.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left) return;
            if (!border.IsPointerOver) return;
            click();
        };
        return border;
    }

    // 아이콘 한 글자 ("\uE713" 같은 Segoe Fluent Icons 번호)
    public static TextBlock Icon(string glyph, double size = 12, string brush = "MutedBrush")
    {
        var t = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        t.Res(TextBlock.FontFamilyProperty, "IconFont");
        t.Res(TextBlock.ForegroundProperty, brush);
        return t;
    }

    // 브라우저로 열기 (Windows: 기본 브라우저, Mac: open, Linux: xdg-open)
    public static void OpenUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    // 운영체제 알림 한 줄 (Mac: 알림 센터. osascript 로 띄워서 처음엔 "스크립트 편집기" 이름으로 보일 수 있음)
    // Windows·Linux Avalonia 판은 알림 영역 풍선이 없어서 조용히 넘어감 (Windows 릴리스는 WPF 판이 알림을 띄움)
    public static void Notify(string title, string message)
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
            var psi = new ProcessStartInfo("osascript") { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add($"display notification \"{Esc(message)}\" with title \"{Esc(title)}\"");
            Process.Start(psi)?.Dispose();
        }
        catch { }
    }

    // 창이 있는 화면의 작업 영역 (작업표시줄·메뉴 막대·Dock 을 뺀 곳). 창 Position 과 같은 화면 픽셀 단위
    public static PixelRect WorkArea(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        return screen?.WorkingArea ?? new PixelRect(0, 0, 1440, 900);
    }

    // 논리 크기(창 Bounds) -> 화면 픽셀
    public static int Px(Window window, double dip) => (int)Math.Round(dip * window.DesktopScaling);

    // 저장해 둔 위치가 지금 연결된 화면 안쪽인지 (모니터를 뺐으면 처음 자리로)
    public static bool OnSomeScreen(Window window, PixelPoint p)
    {
        var q = p + new PixelPoint(60, 20);
        return window.Screens.All.Any(s =>
        {
            var a = s.WorkingArea;
            return q.X >= a.X - 40 && q.Y >= a.Y - 40 && q.X <= a.Right + 40 && q.Y <= a.Bottom + 40;
        });
    }
}
