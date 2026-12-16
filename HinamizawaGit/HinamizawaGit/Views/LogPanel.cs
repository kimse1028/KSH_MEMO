using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HinamizawaGit.Core;

namespace HinamizawaGit.Views;

// 창 아래 "git 기록" (Ctrl+L): 앱이 실행한 git 명령과 결과. 무슨 일이 있었는지 숨기지 않고 보여줌
public sealed class LogPanel : Border
{
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private const int Max = 300;

    public LogPanel()
    {
        BorderThickness = new Thickness(0, 1, 0, 0);
        SetResourceReference(BorderBrushProperty, "LineBrush");
        SetResourceReference(BackgroundProperty, "SurfaceBrush");

        var header = new Grid { Margin = new Thickness(16, 8, 8, 4) };
        var title = new TextBlock { Text = "GIT 기록", VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(StyleProperty, "SectionHeader");
        header.Children.Add(title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var clear = new Button { Content = "지우기" };
        clear.SetResourceReference(StyleProperty, "TextButton");
        clear.Click += (_, _) => _list.Children.Clear();
        var close = new Button { Content = "", FontSize = 9, Width = 24, Height = 24, ToolTip = "닫기 (Ctrl+L)" };
        close.SetResourceReference(StyleProperty, "IconButton");
        close.Click += (_, _) => Visibility = Visibility.Collapsed;
        buttons.Children.Add(clear);
        buttons.Children.Add(close);
        header.Children.Add(buttons);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Padding = new Thickness(16, 0, 16, 8) };
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(_scroll);
        Child = dock;
    }

    public void Add(GitCommandLog log)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var time = Mono(log.Time.ToString("HH:mm:ss"), "WaitingBrush");
        row.Children.Add(time);

        var body = new StackPanel();
        body.Children.Add(Mono(log.CommandLine, "TextBrush", wrap: true));
        if (log.ExitCode != 0 && log.Error.Length > 0)
            body.Children.Add(Mono(log.Error.Length > 600 ? log.Error[..600] + "…" : log.Error, "DangerBrush", wrap: true));
        Grid.SetColumn(body, 1);
        row.Children.Add(body);

        var result = Mono(log.ExitCode == 0 ? $"{log.Elapsed.TotalMilliseconds:0} ms" : $"실패 {log.ExitCode}", log.ExitCode == 0 ? "WaitingBrush" : "DangerBrush");
        result.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(result, 2);
        row.Children.Add(result);

        _list.Children.Add(row);
        while (_list.Children.Count > Max) _list.Children.RemoveAt(0);
        if (IsVisible) _scroll.ScrollToEnd();
    }

    public void ScrollToEnd() => _scroll.ScrollToEnd();

    private static TextBlock Mono(string text, string brush, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = 11.5, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
}
