using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 마크다운 글을 화면 조각으로 (PR 설명·댓글, 쓰기 칸 미리보기). 색은 전부 테마 붓을 따라감.
// 원래: PullRequestView.Body() 가 문단 + ``` 코드 + > 인용만 그렸음 -> 제목, 굵게/기울임, 링크, 목록, 할 일, 표까지
public static class MarkdownView
{
    public static StackPanel Render(string? text, bool muted = false)
    {
        var panel = new StackPanel();
        AddBlocks(panel, Markdown.Parse(text), muted ? "WaitingBrush" : "TextBrush", 0);
        return panel;
    }

    private static void AddBlocks(Panel panel, IReadOnlyList<MdBlock> blocks, string brush, int depth)
    {
        foreach (var block in blocks)
        {
            var element = Block(block, brush, depth);
            if (element is FrameworkElement fe && panel.Children.Count > 0)
            {
                // 블록 사이 간격: 제목 위는 넓게, 목록 안은 좁게
                double gap = block is MdHeading ? 14 : depth > 0 && block is MdList ? 2 : 8;
                fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top + gap, fe.Margin.Right, fe.Margin.Bottom);
            }
            panel.Children.Add(element);
        }
    }

    private static UIElement Block(MdBlock block, string brush, int depth)
    {
        switch (block)
        {
            case MdHeading h:
            {
                var t = Text(h.Inlines, brush, h.Level switch { 1 => 18, 2 => 16, 3 => 14.5, _ => 13.5 }, h.Level <= 2 ? 24 : 21);
                t.FontWeight = FontWeights.SemiBold;
                return t;
            }
            case MdParagraph p:
                return Text(p.Inlines, brush, 13, 20);
            case MdCode c:
            {
                var t = new TextBlock { Text = c.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
                t.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
                t.SetResourceReference(TextBlock.ForegroundProperty, brush);
                var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Child = t };
                box.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
                return box;
            }
            case MdQuote q:
            {
                var inner = new StackPanel();
                AddBlocks(inner, q.Blocks, brush == "TextBrush" ? "SecondaryBrush" : brush, depth);
                var bar = new Border { BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Child = inner };
                bar.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
                return bar;
            }
            case MdList list:
                return List(list, brush, depth);
            case MdRule:
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
                line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
                return line;
            }
            case MdTable table:
                return Table(table, brush);
            default:
                return new TextBlock();
        }
    }

    // 목록: 표시 칸 + 내용 칸. 할 일은 체크 상자 그림, 안쪽 목록은 표시 모양을 바꿈 (점, 빈 동그라미, 네모)
    private static UIElement List(MdList list, string brush, int depth)
    {
        var stack = new StackPanel();
        int number = list.Start;
        double markWidth = list.Ordered ? Math.Max(20, 8 + 7 * (list.Start + list.Items.Count - 1).ToString().Length) : 16;
        foreach (var item in list.Items)
        {
            var row = new Grid { Margin = new Thickness(0, stack.Children.Count > 0 ? 3 : 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(item.Checked != null ? 22 : markWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock mark;
            if (item.Checked is bool done)
            {
                mark = new TextBlock { Text = done ? "\uE73A" : "\uE739", FontSize = 13, Margin = new Thickness(0, 3, 0, 0) };
                mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                mark.SetResourceReference(TextBlock.ForegroundProperty, done ? "DoneBrush" : "MutedBrush");
            }
            else
            {
                mark = new TextBlock
                {
                    Text = list.Ordered ? $"{number}." : (depth % 3) switch { 0 => "\u2022", 1 => "\u25E6", _ => "\u25AA" },
                    FontSize = 13, LineHeight = 20,
                };
                mark.SetResourceReference(TextBlock.ForegroundProperty, list.Ordered ? "MutedBrush" : "SecondaryBrush");
            }
            number++;
            var content = new StackPanel();
            AddBlocks(content, item.Blocks, brush, depth + 1);
            if (item.Checked == true)
                foreach (var t in content.Children.OfType<TextBlock>()) t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Grid.SetColumn(content, 1);
            row.Children.Add(mark);
            row.Children.Add(content);
            stack.Children.Add(row);
        }
        return stack;
    }

    // 표: 칸은 내용만큼 (긴 글은 줄바꿈), 머리 줄은 굵게, 줄마다 가는 선
    private static UIElement Table(MdTable table, string brush)
    {
        var grid = new Grid();
        int cols = table.Header.Count;
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void AddRow(IReadOnlyList<IReadOnlyList<MdInline>> cells, int r, bool header)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
            {
                var t = Text(c < cells.Count ? cells[c] : Array.Empty<MdInline>(), brush, 12.5, 18);
                t.MaxWidth = 360;
                if (header) t.FontWeight = FontWeights.SemiBold;
                t.TextAlignment = table.Align[c] switch { MdAlign.Center => TextAlignment.Center, MdAlign.Right => TextAlignment.Right, _ => TextAlignment.Left };
                var cell = new Border { Padding = new Thickness(10, 5, 10, 6), BorderThickness = new Thickness(c == 0 ? 0 : 1, 0, 0, header ? 1 : r < table.Rows.Count ? 1 : 0), Child = t };
                cell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                if (header) cell.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        AddRow(table.Header, 0, true);
        for (int r = 0; r < table.Rows.Count; r++) AddRow(table.Rows[r], r + 1, false);
        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = grid, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
        frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return frame;
    }

    private static TextBlock Text(IReadOnlyList<MdInline> inlines, string brush, double size, double lineHeight)
    {
        var t = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, LineHeight = lineHeight };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        foreach (var inline in inlines) t.Inlines.Add(Inline(inline, size));
        return t;
    }

    private static Inline Inline(MdInline md, double size)
    {
        Span Children(Span span)
        {
            foreach (var c in md.Children ?? Array.Empty<MdInline>()) span.Inlines.Add(Inline(c, size));
            return span;
        }
        switch (md.Kind)
        {
            case MdInlineKind.Bold:
                return Children(new Bold());
            case MdInlineKind.Italic:
                return Children(new Italic());
            case MdInlineKind.Strike:
            {
                var s = Children(new Span());
                s.TextDecorations = TextDecorations.Strikethrough;
                return s;
            }
            case MdInlineKind.Code:
            {
                // 글자 앞뒤에 얇은 공백을 둬서 바탕색이 글자에 딱 붙지 않게
                var r = new Run("\u2009" + md.Text + "\u2009") { FontSize = size - 1 };
                r.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                r.SetResourceReference(TextElement.BackgroundProperty, "HunkBgBrush");
                return r;
            }
            case MdInlineKind.Link:
            case MdInlineKind.Image:
            {
                Hyperlink link;
                if (md.Kind == MdInlineKind.Image)
                {
                    // 그림은 불러오지 않고 링크로 (PR 첨부 그림은 로그인이 필요한 주소가 많음)
                    var icon = new Run("\uE91B ") { FontSize = size - 1 };
                    icon.SetResourceReference(TextElement.FontFamilyProperty, "IconFont");
                    link = new Hyperlink(icon);
                    link.Inlines.Add(new Run(md.Text.Length > 0 ? md.Text : "그림"));
                }
                else
                {
                    link = new Hyperlink();
                    foreach (var c in md.Children ?? Array.Empty<MdInline>()) link.Inlines.Add(Inline(c, size));
                }
                if (md.Kind == MdInlineKind.Link && link.Inlines.Count == 0) link.Inlines.Add(new Run(md.Url));
                link.TextDecorations = null;
                link.Cursor = Cursors.Hand;
                link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
                var url = md.Url ?? "";
                link.ToolTip = url;
                link.PointerEntered += (_, _) => link.TextDecorations = TextDecorations.Underline;
                link.PointerExited += (_, _) => link.TextDecorations = null;
                link.Click += (_, _) =>
                {
                    if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        Ui.OpenUrl(url);
                };
                return link;
            }
            case MdInlineKind.Break:
                return new LineBreak();
            case MdInlineKind.Mention:
            {
                var r = new Run(md.Text) { FontWeight = FontWeights.SemiBold };
                r.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
                return r;
            }
            default:
                return new Run(md.Text);
        }
    }
}
