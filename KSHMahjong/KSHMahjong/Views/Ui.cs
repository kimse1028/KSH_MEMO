using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 화면 코드에서 자주 쓰는 글자 만들기
internal static class Ui
{
    // 글자 크기 (v3.11). 애플 iOS 글자 표를 그대로 씀: 큰 제목 34, 제목 28·22·20, 본문 17, 보조 15, 각주 13. 한눈에 봐야 하는 답(Hero)만 더 큼
    //  - 두는 동안 읽는 글은 Sub 아래로 안 내려감. Foot 은 안 읽어도 되는 것만 (버전, 단축키)
    //  - 읽어야 하는 글의 색은 TextBrush, SecondaryBrush 둘뿐. MutedBrush 는 테마에 따라 대비가 4.5 보다 낮고 WaitingBrush 는 장식용
    //  원래(v3.10): 11 ~ 14.5 가 대부분이고 흐린 색을 많이 썼음
    public const double Hero = 42, Large = 34, Title = 28, Title2 = 22, Title3 = 20, Body = 17, Sub = 15, Foot = 13;

    public static readonly (Mode Mode, string Name, string Line)[] Modes =
    {
        (Mode.Attack, "패 효율", "제일 빨리, 제일 비싸게 나는 버림패"),
        (Mode.Defense, "수비", "리치 앞에서 제일 안전한 패"),
        (Mode.Judge, "밀기·접기", "지금 밀 손인지 접을 손인지"),
    };

    public static string NameOf(Mode mode) => Modes.First(m => m.Mode == mode).Name;
    public static string NameOf(Session s) => s.IsReview ? "틀린 문제 다시 풀기" : s.Only is { } only ? NameOf(only) : "오늘의 순간판단";

    public static TextBlock Text(string text, double size, string brush = "TextBrush", FontWeight weight = FontWeight.Normal, Thickness margin = default)
    {
        var t = new KeepWords { Text = text, FontSize = size, FontWeight = weight, Margin = margin };
        t.Res(TextBlock.ForegroundProperty, brush);
        return t;
    }

    // 한 줄 안에서 크기가 다른 글자를 이어 붙임 (밑줄이 저절로 맞음): "화료 19%"
    public static TextBlock Runs(params (string Text, double Size, string Brush, FontWeight Weight)[] parts)
    {
        var t = new TextBlock();
        foreach (var (text, size, brush, weight) in parts)
        {
            var run = new Run(text) { FontSize = size, FontWeight = weight };
            run.Bind(TextElement.ForegroundProperty, t.GetResourceObservable(brush));
            t.Inlines!.Add(run);
        }
        return t;
    }

    // 칸보다 길면 다음 줄로 (낱말 사이에서만. KeepWords)
    public static TextBlock Wrap(this TextBlock t)
    {
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children)
        {
            c.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(c);
        }
        return row;
    }

    public static T At<T>(this T child, int row = 0, int column = 0) where T : Control
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    // 이유 한 줄: 굵은 결론 + 근거, 오른쪽에 관련된 패 (정답 화면, 대국 훈수)
    //  원래(v3.10): 결론 14, 근거 12.5, 패 24. 패가 많으면 여섯 장씩 두 줄이라 글이 그 가운데 높이로 내려갔음 -> 한 줄로
    public static Control Reason(Reason r)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        text.Children.Add(Text(r.Title, Body, "TextBrush", FontWeight.SemiBold).Wrap());
        if (r.Detail.Length > 0) text.Children.Add(Text(r.Detail, Sub, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)).Wrap());
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        line.Children.Add(text);
        if (r.Tiles.Count > 0)
        {
            var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 5, 0, 0) };
            foreach (int id in r.Tiles.Take(9)) tiles.Children.Add(new TileView(id, 26));
            line.Children.Add(tiles.At(0, 1));
        }
        return line;
    }

    // 화면마다 창 제목 줄에 놓는 한 줄 (v3.11): 왼쪽 나가기 · 화면 이름(과 상태), 오른쪽 가끔 쓰는 단추
    //  원래(v3.10): 화면 안에 44 ~ 52 높이로 따로 있었음 -> 제목 줄과 겹쳐서 위가 두 줄이고, 그만큼 판과 글자가 작았음
    public static Grid Bar(string backTip, Action back, Control title, params Control[] right)
    {
        var leave = new Button { Content = "\uE72B", FontSize = 15, Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center }.Themed("IconButton");
        leave.Res(Button.ForegroundProperty, "SecondaryBrush");
        ToolTip.SetTip(leave, backTip);
        leave.Click += (_, _) => back();
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(8, 0, 16, 0);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(10, 0, 8, 0), IsVisible = false };
        bar.Children.Add(Press(leave));
        bar.Children.Add(title.At(0, 1));
        bar.Children.Add(Press(Row(10, right)).At(0, 2));
        return bar;
    }

    // 제목 줄에 있어도 창 끌기가 아니라 누르기로 받게 (안에 든 것까지)
    public static T Press<T>(this T control) where T : Control
    {
        WindowDecorationProperties.SetElementRole(control, WindowDecorationsElementRole.User);
        return control;
    }

    // 여럿 중 하나 고르기. 값마다 단추를 radios 에 넣어 주면 부르는 쪽이 지금 값에 맞춰 IsChecked 를 정함
    public static Control Segments<T>(string group, IDictionary<T, RadioButton> radios, IEnumerable<(T Value, string Name, string? Tip)> choices, Action<T> picked)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (value, name, tip) in choices)
        {
            var radio = new RadioButton { Content = name, GroupName = group, FontSize = Foot }.Themed("Segment");       // 원래: 12
            if (tip != null) ToolTip.SetTip(radio, tip);
            radio.IsCheckedChanged += (_, _) => { if (radio.IsChecked == true) picked(value); };
            radios[value] = radio;
            row.Children.Add(radio);
        }
        var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = row };
        box.Res(Border.BackgroundProperty, "HoverBrush");
        return box;
    }

    // 결과 화면 왼쪽의 큰 숫자: "2 위", "7 / 10"
    public static Control Big(string number, string unit)
    {
        var small = Text(unit, Large, "SecondaryBrush", margin: new Thickness(10, 0, 0, 17));
        small.VerticalAlignment = VerticalAlignment.Bottom;
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 0, 0, 0), Children = { Text(number, 96, "TextBrush", FontWeight.Bold), small } };
    }

    // 결과 화면의 단추 둘: 앞의 것이 하던 것을 이어 감
    public static Control Choices(string main, Action onMain, string other, Action onOther)
    {
        var first = Push(main, onMain, primary: true);
        var second = Push(other, onOther);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 30, 0, 0), Children = { first, second } };
    }

    // 큰 단추. 원래(v3.10): 화면마다 40 ~ 44 높이, 글자 14 ~ 15
    public static Button Push(string text, Action click, bool primary = false, string? tip = null)
    {
        var b = new Button { Content = text, Height = 48, MinWidth = 92, FontSize = Body, Padding = new Thickness(primary ? 28 : 20, 0) }.Themed(primary ? "PrimaryButton" : "SecondaryButton");
        if (tip != null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    public static string Seconds(double s) => $"{s:0.0}초";

    // 이 너비로 놓으면 얼마나 높은지
    public static double Tall(this Control c, double width)
    {
        c.InvalidateMeasure();
        c.Measure(new Size(width, double.PositiveInfinity));
        return c.DesiredSize.Height;
    }
}

// 줄을 낱말 사이에서만 바꾸는 글 (v3.11). Avalonia 는 한글을 글자마다 끊어서 "괜 / 찮음" 처럼 낱말 가운데서 줄이 바뀌었음
//  낱말 가운데서 끊긴 줄이 있으면 그 앞 빈칸에서 줄을 바꿔 다시 놓음. Text 는 안 건드림
internal sealed class KeepWords : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override TextLayout CreateTextLayout(string? text)
    {
        var layout = base.CreateTextLayout(text);
        if (TextWrapping == TextWrapping.NoWrap || string.IsNullOrEmpty(text)) return layout;
        var room = GetMaxSizeFromConstraint();
        for (int gap; (gap = Broken(layout, text)) >= 0;)
        {
            text = text[..gap] + "\n" + text[(gap + 1)..];
            layout.Dispose();
            layout = new TextLayout(text, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, Foreground, TextAlignment, TextWrapping, TextTrimming,
                maxWidth: room.Width, maxHeight: room.Height, lineHeight: LineHeight, letterSpacing: LetterSpacing, maxLines: MaxLines);
        }
        return layout;
    }

    // 낱말 가운데서 끊긴 첫 줄에서 대신 끊을 빈칸 자리. 없으면 -1 (한 낱말이 한 줄보다 길면 어쩔 수 없음)
    internal static int Broken(TextLayout layout, string text)
    {
        foreach (var line in layout.TextLines.SkipLast(1))
        {
            int start = line.FirstTextSourceIndex, end = start + line.Length;
            if (end <= start || end >= text.Length || char.IsWhiteSpace(text[end - 1])) continue;
            int gap = text.LastIndexOf(' ', end - 1, end - start);
            if (gap > start) return gap;
        }
        return -1;
    }
}

// 놓일 자리에 맞춰 스스로 줄임: 넘치면 덜 중요한 것부터 뺌 (글이 잘리거나 손패를 덮지 않게)
internal interface IFits
{
    void Ready(Size room);
}
