using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshClient.Views;

// 캐릭터 고르기 (WPF 판 Views/ThemeGrid.cs 와 같은 카드): 작품 이름 + 5명 한 줄씩.
//  - 큰 것(설정, 앱 테마 시트): 원형 얼굴 56 + 이름 + 전체 이름
//  - 작은 것(설치 시트): 원형 얼굴 40 + 이름
// 고르면 Chosen 이벤트. 고른 표시는 강조색 고리 + 체크
public sealed class ThemeGrid : StackPanel
{
    private readonly List<(CharacterTheme Theme, Border Card, Ellipse Ring, Border Check)> _cards = new();
    private readonly bool _compact;
    public CharacterTheme Selected { get; private set; }
    public event Action<CharacterTheme>? Chosen;

    public ThemeGrid(CharacterTheme selected, bool compact)
    {
        Selected = selected;
        _compact = compact;
        foreach (var series in ThemePalette.SeriesOrder)
        {
            var title = new TextBlock { Text = series, FontSize = 11, Margin = new Thickness(2, Children.Count == 0 ? 0 : 10, 0, 4) }
                .Res(TextBlock.ForegroundProperty, "WaitingBrush");
            Children.Add(title);
            var row = new UniformGrid { Columns = 5, Margin = new Thickness(-4, 0, -4, 0) };
            foreach (var theme in ThemePalette.All.Where(t => t.Series == series)) row.Children.Add(BuildCard(theme));
            Children.Add(row);
        }
        Paint();
    }

    public void Select(CharacterTheme theme)
    {
        Selected = theme;
        Paint();
    }

    // 점검 모드: 카드를 누른 것과 같게
    public void ChooseForTest(string key)
    {
        var theme = ThemePalette.TryFind(key)!;
        Select(theme);
        Chosen?.Invoke(theme);
    }

    public bool IsCheckShownForTest(string key) => _cards.First(c => c.Theme.Key == key).Check.IsVisible;

    private Border BuildCard(CharacterTheme theme)
    {
        double face = _compact ? 40 : 56, ringSize = face + 12;
        var ring = new Ellipse { Width = ringSize, Height = ringSize, StrokeThickness = 2 };
        var image = new Ellipse
        {
            Width = face, Height = face, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Fill = new ImageBrush(ThemePalette.Image(theme, "profile-144.png")) { Stretch = Stretch.UniformToFill },
        };
        var mark = new TextBlock
        {
            Text = "\uE73E", FontSize = _compact ? 8 : 9, FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        }.Res(TextBlock.FontFamilyProperty, "IconFont").Res(TextBlock.ForegroundProperty, "OnAccentBrush");
        double checkSize = _compact ? 18 : 20;
        var check = new Border
        {
            Width = checkSize, Height = checkSize, CornerRadius = new CornerRadius(checkSize / 2), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = mark, IsVisible = false,
        }.Res(Border.BackgroundProperty, "AccentBrush").Res(Border.BorderBrushProperty, "SurfaceBrush");

        var photo = new Grid { Width = ringSize, Height = ringSize, HorizontalAlignment = HorizontalAlignment.Center };
        photo.Children.Add(ring);
        photo.Children.Add(image);
        photo.Children.Add(check);

        var stack = new StackPanel();
        stack.Children.Add(photo);
        var name = new TextBlock
        {
            Text = theme.Name, FontSize = _compact ? 12 : 13, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, _compact ? 5 : 8, 0, 0),
        }.Res(TextBlock.ForegroundProperty, "TextBrush");
        stack.Children.Add(name);
        if (!_compact)
        {
            var full = new TextBlock { Text = theme.FullName, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) }
                .Res(TextBlock.ForegroundProperty, "MutedBrush");
            // 이름과 같으면(하뉴, 루파) 두 번 쓰지 않음. 자리는 남겨서 칸 높이를 맞춤
            if (theme.FullName == theme.Name) full.Opacity = 0;
            stack.Children.Add(full);
        }

        var card = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(12), Margin = new Thickness(4, 0, 4, 0),
            Padding = _compact ? new Thickness(2, 8, 2, 8) : new Thickness(2, 10, 2, 10),
            Cursor = KshUi.Hand,
        };
        ToolTip.SetTip(card, $"{theme.FullName} 테마");
        ToolTip.SetShowDelay(card, 600);
        card.PointerEntered += (_, _) => Paint();
        card.PointerExited += (_, _) => Paint();
        card.PointerPressed += (_, e) => e.Handled = true;
        card.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left || !card.IsPointerOver) return;
            Select(theme);
            Chosen?.Invoke(theme);
        };
        _cards.Add((theme, card, ring, check));
        return card;
    }

    // 색은 늘 자원 이름으로 묶음 (투명도 TransparentBrush). 직접 넣은 값은 테마가 바뀔 때 남아 있던 묶음에 덮여서
    // 고른 적 없는 얼굴에 고리가 다시 생겼음 (Avalonia 는 ClearValue 로 묶음이 안 풀림)
    private void Paint()
    {
        foreach (var (theme, card, ring, check) in _cards)
        {
            bool selected = theme == Selected;
            card.Res(Border.BackgroundProperty, selected ? "BgBrush" : card.IsPointerOver ? "HoverBrush" : "TransparentBrush");
            ring.Res(Shape.StrokeProperty, selected ? "AccentBrush" : "TransparentBrush");
            check.IsVisible = selected;
        }
    }
}
