using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using KSHNote.Services;
using StickyTodo.Services;

namespace KSHNote.Views;

// 설정 패널 (WPF 판 StickyTodo/Views/SettingsPanel.xaml.cs 를 옮김): 캐릭터 테마 고르기 + 다크 모드 + 캐릭터 말투.
// 고르는 즉시 적용하고 저장 (TodoStore.Data.Theme / DarkMode / Voice). 카드 모양은 Classes(selected) + axaml 스타일
public partial class SettingsPanel : UserControl
{
    private readonly List<(CharacterTheme Theme, Border Card, Border Check)> _cards = new();

    public event Action? CloseRequested;

    public SettingsPanel()
    {
        InitializeComponent();
        VersionText.Text = $"{AppInfo.Name} {AppInfo.Version}";
        BuildCards();
        ThemeManager.Changed += Sync;
        Sync();

        Header.PointerPressed += (_, e) => MainWindow.Of(this)?.BeginDrag(e);
        // 줄 아무 데나 눌러도 켜고 끔 (스위치만 누르기엔 작음. 스위치를 누르면 스위치가 먼저 받아서 두 번 안 바뀜)
        DarkRow.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left) SetDark(!ThemeManager.IsDark);
        };
        VoiceRow.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left) SetVoice(!KshVoice.Enabled);
        };
    }

    // 열 때: 지금 상태로 표시 맞춤
    public void Activate() => Sync();

    // 작품 이름(작은 흐린 글자) + 카드 5개 한 줄. 작품이 늘어도 줄만 늘어남
    private void BuildCards()
    {
        foreach (var series in ThemePalette.SeriesOrder)
        {
            var title = new TextBlock
            {
                Text = series, FontSize = 11, Margin = new Thickness(4, ThemeCards.Children.Count == 0 ? 0 : 12, 0, 4)
            };
            title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("WaitingBrush"));
            ThemeCards.Children.Add(title);
            var row = new UniformGrid { Columns = 5 };
            foreach (var theme in ThemeManager.All.Where(t => t.Series == series)) row.Children.Add(BuildCard(theme));
            ThemeCards.Children.Add(row);
        }
    }

    private Border BuildCard(CharacterTheme theme)
    {
        // 원형 얼굴 64 + 바깥 고리 (고르면 강조색)
        var ring = new Ellipse { Width = 76, Height = 76, StrokeThickness = 2 };
        ring.Classes.Add("ring");
        var face = new Image
        {
            Source = ThemePalette.Image(theme, "profile-144.png"), Width = 64, Height = 64,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapInterpolationMode(face, BitmapInterpolationMode.HighQuality);

        // 고른 표시: 오른쪽 아래 작은 체크 원 (바탕색 테두리로 얼굴과 띄움)
        var mark = new GlyphIcon
        {
            Data = (Geometry?)Application.Current!.FindResource("Icon.Check"), Width = 12, Height = 12,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        mark.Bind(GlyphIcon.ForegroundProperty, mark.GetResourceObservable("OnAccentBrush"));
        var check = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 1, 1), Child = mark
        };
        check.Classes.Add("check");
        check.Bind(Border.BackgroundProperty, check.GetResourceObservable("AccentBrush"));

        var photo = new Panel { Width = 76, Height = 76, HorizontalAlignment = HorizontalAlignment.Center };
        photo.Children.Add(ring);
        photo.Children.Add(face);
        photo.Children.Add(check);

        var name = new TextBlock
        {
            Text = theme.Name, FontSize = 13, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0)
        };
        name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("TextBrush"));
        var full = new TextBlock
        {
            Text = theme.FullName, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0)
        };
        full.Bind(TextBlock.ForegroundProperty, full.GetResourceObservable("MutedBrush"));
        // 이름과 같으면(하뉴, 루파) 두 번 쓰지 않음. 자리는 남겨서 칸 높이를 맞춤
        if (theme.FullName == theme.Name) full.Opacity = 0;

        var stack = new StackPanel();
        stack.Children.Add(photo);
        stack.Children.Add(name);
        stack.Children.Add(full);

        var card = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(14), Padding = new Thickness(4, 10, 4, 10),
            Margin = new Thickness(0, 0, 6, 0), Cursor = new Cursor(StandardCursorType.Hand), Tag = theme
        };
        card.Classes.Add("theme");
        ToolTip.SetTip(card, $"{theme.FullName} 테마");
        ToolTip.SetShowDelay(card, 600);
        card.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left) Choose(theme.Key);
        };

        _cards.Add((theme, card, check));
        return card;
    }

    private void Sync()
    {
        foreach (var (theme, card, _) in _cards) card.Classes.Set("selected", theme == ThemeManager.Current);
        DarkSwitch.IsChecked = ThemeManager.IsDark;
        VoiceSwitch.IsChecked = KshVoice.Enabled;
        VoiceDetail.Text = VoiceText(KshVoice.Enabled, ThemeManager.Current.Key);
        SubtitleText.Text = KshVoice.Say("note.set.sub");
        ThemeNote.Text = Platform.Words(KshVoice.Say("note.set.theme"));
        DarkNote.Text = KshVoice.Say("note.set.dark");
    }

    // 켜짐: “부활동 회칙! ...” (지금 캐릭터 한 마디) / 꺼짐: 무엇이 바뀌는지
    public static string VoiceText(bool on, string character)
        => on ? $"“{KshVoice.Sample(character)}”" : "빈 날, 다 끝냈을 때, 알림 글을 캐릭터 말투로";

    // ---------- 바꾸기 + 저장 ----------

    private void Choose(string key)
    {
        if (ThemeManager.Current.Key != key) ThemeManager.Apply(key, ThemeManager.IsDark);
        Save();   // 이미 고른 캐릭터를 또 눌러도 저장 (처음 실행이라 저장된 값이 없을 때도 기록되게)
    }

    private void SetDark(bool dark)
    {
        if (ThemeManager.IsDark != dark) ThemeManager.Apply(ThemeManager.Current.Key, dark);
        DarkSwitch.IsChecked = dark;
        Save();
    }

    private static void Save()
    {
        TodoStore.Data.Theme = ThemeManager.Current.Key;
        TodoStore.Data.DarkMode = ThemeManager.IsDark;
        TodoStore.Save();
    }

    public void ChooseForTest(string key) => Choose(key);
    public void SetDarkForTest(bool dark) => SetDark(dark);
    public bool IsCheckShownForTest(string key) => _cards.First(c => c.Theme.Key == key).Check.IsVisible;

    private void DarkSwitch_Click(object? sender, RoutedEventArgs e) => SetDark(DarkSwitch.IsChecked == true);

    // 캐릭터 말투 켜고 끄기 (KshVoice.Changed 가 할 일 패널·툴팁 글자를 다시 그림)
    private void SetVoice(bool on)
    {
        KshVoice.Use(ThemeManager.Current.Key, on);
        TodoStore.Data.Voice = on;
        TodoStore.Save();
        Sync();
    }

    public void SetVoiceForTest(bool on) => SetVoice(on);
    public string VoiceDetailForTest => VoiceDetail.Text ?? "";

    private void VoiceSwitch_Click(object? sender, RoutedEventArgs e) => SetVoice(VoiceSwitch.IsChecked == true);

    private void Close_Click(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
