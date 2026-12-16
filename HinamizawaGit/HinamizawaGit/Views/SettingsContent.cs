using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 설정 시트 안쪽: 캐릭터 테마 5개 (노트 앱 설정과 같은 카드) + 다크 모드 + 풀 방식 + git 위치
public sealed class SettingsContent : StackPanel
{
    private readonly List<(CharacterTheme Theme, Border Card, Ellipse Ring, Border Check)> _cards = new();
    private readonly ToggleButton _dark;

    public SettingsContent()
    {
        Children.Add(Header("캐릭터 테마"));
        var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-4, 0, -4, 0) };
        foreach (var theme in ThemeManager.All) grid.Children.Add(BuildCard(theme));
        Children.Add(grid);
        Children.Add(Muted("색, 그림, 창 아이콘이 같이 바뀜. 노트 앱(Hinamizawa Note)과 같은 캐릭터 색", new Thickness(0, 8, 0, 0)));

        Children.Add(Header("화면", 22));
        _dark = new ToggleButton { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        _dark.SetResourceReference(StyleProperty, "Switch");
        _dark.Click += (_, _) => SetDark(_dark.IsChecked == true);
        Children.Add(Row("다크 모드", "캐릭터 그림은 그대로, 색만 어두운 노트 앱 원래 모습으로", _dark, () => SetDark(!ThemeManager.IsDark)));

        Children.Add(Header("Git", 22));
        var rebase = new ToggleButton { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, IsChecked = AppSettings.Current.PullRebase };
        rebase.SetResourceReference(StyleProperty, "Switch");
        void SetRebase(bool on)
        {
            AppSettings.Current.PullRebase = on;
            rebase.IsChecked = on;
            AppSettings.Save();
        }
        rebase.Click += (_, _) => SetRebase(rebase.IsChecked == true);
        Children.Add(Row("풀 할 때 리베이스", "끄면 병합(merge). 켜면 내 커밋을 받아온 커밋 위로 다시 올림 (기록이 한 줄로)", rebase, () => SetRebase(!AppSettings.Current.PullRebase)));

        var preview = new ToggleButton { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, IsChecked = AppSettings.Current.PushPreview };
        preview.SetResourceReference(StyleProperty, "Switch");
        void SetPreview(bool on)
        {
            AppSettings.Current.PushPreview = on;
            preview.IsChecked = on;
            AppSettings.Save();
        }
        preview.Click += (_, _) => SetPreview(preview.IsChecked == true);
        var previewRow = Row("푸시 전에 올라갈 커밋 보기", "IntelliJ 처럼 푸시를 누르면 목록을 먼저 보여줌. Ctrl+Shift+K 는 이 설정과 상관없이 항상 보여줌", preview, () => SetPreview(!AppSettings.Current.PushPreview));
        previewRow.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(previewRow);

        // SSH: 자동 / OpenSSH / PuTTY
        var plink = App.Git?.PlinkPath;
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        var current = App.Git?.Ssh ?? Core.SshClient.Auto;
        foreach (var (label, value) in new[] { ("자동", Core.SshClient.Auto), ("OpenSSH", Core.SshClient.OpenSsh), ("PuTTY", Core.SshClient.Putty) })
        {
            var rb = new RadioButton { Content = new TextBlock { Text = label }, GroupName = "ssh", IsChecked = value == current, IsEnabled = value != Core.SshClient.Putty || plink != null };
            rb.SetResourceReference(StyleProperty, "Segment");
            rb.Checked += (_, _) => App.ApplySsh(value);
            segments.Children.Add(rb);
        }
        var segmentFrame = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = segments, VerticalAlignment = VerticalAlignment.Center };
        segmentFrame.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        var sshText = "자동: 보통은 OpenSSH(~/.ssh 키). 키가 거절되면 SourceTree 처럼 PuTTY(Pageant 키)로 다시 해봄. "
                      + (plink != null ? $"plink: {plink}" : "plink 를 못 찾음 (SourceTree 나 PuTTY 를 깔면 생김)");
        var sshRow = Row("SSH 연결", sshText, segmentFrame, null);
        sshRow.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(sshRow);

        var gitPath = App.Git?.GitPath ?? "찾지 못함 · Git for Windows 를 설치해야 함";
        var gitRow = Row("git 위치", gitPath, null, null);
        gitRow.Margin = new Thickness(0, 8, 0, 0);
        Children.Add(gitRow);

        var version = Muted($"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", new Thickness(2, 18, 0, 0));
        Children.Add(version);

        ThemeManager.Changed += Sync;
        Unloaded += (_, _) => ThemeManager.Changed -= Sync;
        Sync();
    }

    private static TextBlock Header(string text, double top = 0)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(2, top, 0, 10) };
        t.SetResourceReference(StyleProperty, "SectionHeader");
        return t;
    }

    private static TextBlock Muted(string text, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = 11, Margin = margin, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        return t;
    }

    private static Border Row(string title, string description, FrameworkElement? right, Action? click)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var d = new TextBlock { Text = description, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        text.Children.Add(t);
        text.Children.Add(d);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        if (right != null)
        {
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        var row = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 12, 12), Child = grid };
        row.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        if (click != null)
        {
            row.Cursor = Cursors.Hand;
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d0 && FindParent<ToggleButton>(d0) != null) return;
                click();
            };
        }
        return row;
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private Border BuildCard(CharacterTheme theme)
    {
        var ring = new Ellipse { Width = 68, Height = 68, StrokeThickness = 2, Stroke = Brushes.Transparent };
        var face = new Image
        {
            Source = ThemeManager.Image(theme, "profile-144.png"), Width = 56, Height = 56,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);
        var mark = new TextBlock { Text = "", FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        mark.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
        var check = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = mark, Visibility = Visibility.Collapsed,
        };
        check.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        check.SetResourceReference(Border.BorderBrushProperty, "SurfaceBrush");

        var photo = new Grid { Width = 68, Height = 68, HorizontalAlignment = HorizontalAlignment.Center };
        photo.Children.Add(ring);
        photo.Children.Add(face);
        photo.Children.Add(check);

        var name = new TextBlock { Text = theme.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var full = new TextBlock { Text = theme.FullName, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        full.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var stack = new StackPanel();
        stack.Children.Add(photo);
        stack.Children.Add(name);
        stack.Children.Add(full);

        var card = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(12), Padding = new Thickness(2, 12, 2, 10), Margin = new Thickness(4, 0, 4, 0),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"{theme.FullName} 테마",
        };
        ToolTipService.SetInitialShowDelay(card, 600);
        card.MouseEnter += (_, _) => Paint(theme);
        card.MouseLeave += (_, _) => Paint(theme);
        card.MouseLeftButtonUp += (_, _) => Choose(theme.Key);
        _cards.Add((theme, card, ring, check));
        return card;
    }

    private void Paint(CharacterTheme theme)
    {
        var (_, card, ring, check) = _cards.First(c => c.Theme == theme);
        bool selected = theme == ThemeManager.Current;
        if (selected) card.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        else if (card.IsMouseOver) card.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        else card.Background = Brushes.Transparent;
        if (selected) ring.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        else ring.Stroke = Brushes.Transparent;
        check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Sync()
    {
        foreach (var c in _cards) Paint(c.Theme);
        _dark.IsChecked = ThemeManager.IsDark;
    }

    public void Choose(string key)
    {
        if (ThemeManager.Current.Key != key) ThemeManager.Apply(key, ThemeManager.IsDark);
        Save();
    }

    public void SetDark(bool dark)
    {
        if (ThemeManager.IsDark != dark) ThemeManager.Apply(ThemeManager.Current.Key, dark);
        _dark.IsChecked = dark;
        Save();
    }

    private static void Save()
    {
        AppSettings.Current.Theme = ThemeManager.Current.Key;
        AppSettings.Current.DarkMode = ThemeManager.IsDark;
        AppSettings.Save();
    }
}
