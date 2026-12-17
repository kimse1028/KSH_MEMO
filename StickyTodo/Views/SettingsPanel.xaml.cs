using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 설정 패널 (v2.10): 캐릭터 테마 고르기 + 다크 모드 (+ v3.2 캐릭터 말투). 고르는 즉시 적용하고 저장 (TodoStore.Data.Theme / DarkMode)
// 색은 전부 SetResourceReference / DynamicResource 라 테마를 바꾸면 이 패널도 같이 바뀜
public partial class SettingsPanel : UserControl
{
    private readonly List<(CharacterTheme Theme, Border Card, Ellipse Ring, Border Check)> _cards = new();

    public event Action? CloseRequested;

    public SettingsPanel()
    {
        InitializeComponent();
        VersionText.Text = $"{AppInfo.Name} {AppInfo.Version}";
        BuildCards();
        ThemeManager.Changed += Sync;
        Sync();
    }

    // 열 때: 지금 상태로 표시 맞춤
    public void Activate() => Sync();

    // v3.0: 작품 이름(작은 흐린 글자) + 카드 5개 한 줄. 작품이 늘어도 줄만 늘어남
    private void BuildCards()
    {
        foreach (var series in ThemePalette.SeriesOrder)
        {
            var title = new TextBlock
            {
                Text = series, FontSize = 11, Margin = new Thickness(4, ThemeCards.Children.Count == 0 ? 0 : 12, 0, 4)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
            ThemeCards.Children.Add(title);
            var row = new UniformGrid { Columns = 5 };
            foreach (var theme in ThemeManager.All.Where(t => t.Series == series)) row.Children.Add(BuildCard(theme));
            ThemeCards.Children.Add(row);
        }
    }

    private Border BuildCard(CharacterTheme theme)
    {
        // 원형 얼굴 64 + 바깥 고리 (고르면 강조색)
        var ring = new Ellipse { Width = 76, Height = 76, StrokeThickness = 2, Stroke = Brushes.Transparent };
        var face = new Image
        {
            Source = ThemeManager.Image(theme, "profile-144.png"), Width = 64, Height = 64,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);

        // 고른 표시: 오른쪽 아래 작은 체크 원 (바탕색 테두리로 얼굴과 띄움)
        var mark = new TextBlock
        {
            Text = "", FontSize = 9, FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        mark.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
        var check = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 1, 1), Child = mark, Visibility = Visibility.Collapsed
        };
        check.SetResourceReference(Border.BackgroundProperty, "AccentBrush");

        var photo = new Grid { Width = 76, Height = 76, HorizontalAlignment = HorizontalAlignment.Center };
        photo.Children.Add(ring);
        photo.Children.Add(face);
        photo.Children.Add(check);

        var name = new TextBlock
        {
            Text = theme.Name, FontSize = 13, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 9, 0, 0)
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var full = new TextBlock
        {
            Text = theme.FullName, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0)
        };
        full.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        // v3.0: 이름과 같으면(하뉴, 루파) 두 번 쓰지 않음. 자리는 남겨서 칸 높이를 맞춤 (원래: 항상 보임)
        if (theme.FullName == theme.Name) full.Visibility = Visibility.Hidden;

        var stack = new StackPanel();
        stack.Children.Add(photo);
        stack.Children.Add(name);
        stack.Children.Add(full);

        var card = new Border
        {
            // v3.0: 두 줄이 돼서 위아래 여백 조금 줄임 (원래 Padding 4,14,4,12)
            Child = stack, CornerRadius = new CornerRadius(14), Padding = new Thickness(4, 10, 4, 10),
            Margin = new Thickness(0, 0, 6, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = $"{theme.FullName} 테마", Tag = theme
        };
        ToolTipService.SetInitialShowDelay(card, 600);
        card.MouseEnter += (_, _) => PaintCard(theme);
        card.MouseLeave += (_, _) => PaintCard(theme);
        card.MouseLeftButtonUp += (_, _) => Choose(theme.Key);

        _cards.Add((theme, card, ring, check));
        return card;
    }

    // 카드 모양: 고른 것 = 카드 바탕 + 강조색 고리 + 체크, 마우스 올림 = 옅은 바탕
    private void PaintCard(CharacterTheme theme)
    {
        var (_, card, ring, check) = _cards.First(c => c.Theme == theme);
        bool selected = theme == ThemeManager.Current;
        if (selected) card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        else if (card.IsMouseOver) card.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        else card.Background = Brushes.Transparent;

        if (selected) ring.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        else ring.Stroke = Brushes.Transparent;
        check.SetResourceReference(Border.BorderBrushProperty, selected ? "SurfaceBrush" : "BgBrush");
        check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Sync()
    {
        foreach (var c in _cards) PaintCard(c.Theme);
        DarkSwitch.IsChecked = ThemeManager.IsDark;
        VoiceSwitch.IsChecked = KshVoice.Enabled;
        VoiceDetail.Text = VoiceText(KshVoice.Enabled, ThemeManager.Current.Key);
        // v3.3: 설명 줄도 캐릭터 말투 (원래 글은 XAML 의 Text)
        SubtitleText.Text = KshVoice.Say("note.set.sub");
        ThemeNote.Text = KshVoice.Say("note.set.theme");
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
    public bool IsCheckShownForTest(string key) => _cards.First(c => c.Theme.Key == key).Check.Visibility == Visibility.Visible;

    private void DarkSwitch_Click(object sender, RoutedEventArgs e) => SetDark(DarkSwitch.IsChecked == true);

    // v3.2 캐릭터 말투 켜고 끄기 (KshVoice.Changed 가 할 일 패널·툴팁 글자를 다시 그림)
    private void SetVoice(bool on)
    {
        KshVoice.Use(ThemeManager.Current.Key, on);
        TodoStore.Data.Voice = on;
        TodoStore.Save();
        Sync();
    }

    public void SetVoiceForTest(bool on) => SetVoice(on);
    public string VoiceDetailForTest => VoiceDetail.Text;

    private void VoiceSwitch_Click(object sender, RoutedEventArgs e) => SetVoice(VoiceSwitch.IsChecked == true);
    // 줄 아무 데나 눌러도 켜고 끔 (다크 모드 줄과 같이. 스위치 자체를 누르면 스위치가 이벤트를 먹어서 두 번 안 바뀜)
    private void VoiceRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => SetVoice(!KshVoice.Enabled);

    // 줄 아무 데나 눌러도 켜고 끔 (스위치만 누르기엔 작음)
    private void DarkRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => SetDark(!ThemeManager.IsDark);

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow w) w.BeginDrag(e);
    }
}
