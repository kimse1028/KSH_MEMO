using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HinamizawaGit.Core;

namespace HinamizawaGit.Views;

// GitHub 댓글 칸처럼 쓰는 글쓰기 칸 (PR 설명, PR 댓글).
//  - 위: [쓰기 | 미리보기] + 서식 단추 (제목, 굵게, 기울임, 코드, 링크, 인용, 글머리, 번호, 할 일)
//  - 단축키: Ctrl+B 굵게, Ctrl+I 기울임, Ctrl+E 코드, Ctrl+K 링크, Ctrl+Shift+8 글머리, Ctrl+Shift+7 번호, Ctrl+Shift+. 인용, Ctrl+Shift+P 미리보기
//  - Enter: 목록·인용 이어 쓰기 (빈 항목에서 누르면 목록 끝). Tab / Shift+Tab: 목록 들여쓰기 / 내어쓰기
//  - 글자를 고르고 주소를 붙여넣으면 [글자](주소)
//  - 아래 손잡이를 끌어 높이를 바꿈 (두 번 누르면 처음 높이). 바뀐 높이는 HeightCommitted 로 알려서 설정에 기억
public sealed class MarkdownEditor : Border
{
    public TextBox Box { get; }
    private readonly Grid _body;
    private readonly ScrollViewer _preview;
    private readonly RadioButton _writeTab;
    private readonly RadioButton _previewTab;
    private readonly StackPanel _tools;

    public event Action? Submit;               // Ctrl+Enter (시트 밖에서 쓸 때. 시트 안은 시트가 확인으로 받음)
    public event Action? CancelRequested;      // Esc
    public event Action<double>? HeightCommitted;
    public event TextChangedEventHandler? TextChanged;

    public double DefaultHeight { get; set; } = 160;
    public double MinEditorHeight { get; set; } = 72;
    public double MaxEditorHeight { get; set; } = 720;

    public MarkdownEditor()
    {
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(BorderBrushProperty, "LineBrush");
        IsKeyboardFocusWithinChanged += (_, _) => SetResourceReference(BorderBrushProperty, IsKeyboardFocusWithin ? "AccentLineBrush" : "LineBrush");

        Box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(12, 10, 12, 10),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---------- 위: 쓰기/미리보기 + 서식 단추 ----------
        var header = new DockPanel { Margin = new Thickness(5, 5, 6, 5), LastChildFill = false };
        string group = "md-" + Guid.NewGuid().ToString("N");
        _writeTab = Tab("쓰기", group, true);
        _previewTab = Tab("미리보기", group, false);
        _writeTab.Checked += (_, _) => ShowWrite();
        _previewTab.Checked += (_, _) => ShowPreview();
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_writeTab);
        tabs.Children.Add(_previewTab);
        var tabFrame = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = tabs, VerticalAlignment = VerticalAlignment.Center };
        tabFrame.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        DockPanel.SetDock(tabFrame, Dock.Left);
        header.Children.Add(tabFrame);

        _tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _tools.Children.Add(TextTool("H", "제목", FontWeights.Bold, FontStyles.Normal, () => Prefix(LinePrefix.Heading)));
        _tools.Children.Add(TextTool("B", "굵게 (Ctrl+B)", FontWeights.Bold, FontStyles.Normal, () => Wrap("**")));
        _tools.Children.Add(TextTool("I", "기울임 (Ctrl+I)", FontWeights.Normal, FontStyles.Italic, () => Wrap("_")));
        _tools.Children.Add(Divider());
        _tools.Children.Add(GlyphTool("\uE943", "코드 (Ctrl+E)", Code));
        _tools.Children.Add(GlyphTool("\uE71B", "링크 (Ctrl+K)", Link));
        _tools.Children.Add(Divider());
        // 인용: 왼쪽 막대 + 글줄
        _tools.Children.Add(PathTool("M3,3 L3,13 M6,4.5 L13.5,4.5 M6,8 L13.5,8 M6,11.5 L11,11.5", "인용 (Ctrl+Shift+.)", () => Prefix(LinePrefix.Quote)));
        // 글머리: 점 3개 + 글줄
        _tools.Children.Add(PathTool("M2.6,4 L2.7,4 M2.6,8 L2.7,8 M2.6,12 L2.7,12 M6,4 L13.5,4 M6,8 L13.5,8 M6,12 L13.5,12", "글머리 목록 (Ctrl+Shift+8)", () => Prefix(LinePrefix.Bullet), 2.2));
        // 번호: 1, 2 + 글줄
        _tools.Children.Add(PathTool("M2,3.2 L3.2,2.6 L3.2,6.4 M2.1,9.6 C2.2,8.6 4.3,8.6 4.2,9.8 C4.1,10.7 2.2,11.6 2,13 L4.4,13 M7,4.5 L13.5,4.5 M7,11 L13.5,11", "번호 목록 (Ctrl+Shift+7)", () => Prefix(LinePrefix.Numbered)));
        // 할 일: 체크한 네모 + 빈 네모
        _tools.Children.Add(PathTool("M2,2.5 L6,2.5 L6,6.5 L2,6.5 Z M2.9,4.6 L3.8,5.5 L5.2,3.6 M2,9.5 L6,9.5 L6,13.5 L2,13.5 Z M8.5,4.5 L14,4.5 M8.5,11.5 L14,11.5", "할 일 목록", () => Prefix(LinePrefix.Task)));
        DockPanel.SetDock(_tools, Dock.Right);
        header.Children.Add(_tools);
        // 칸이 좁으면(PR 댓글 칸 등) 덜 쓰는 단추부터 숨김. 숨겨도 단축키는 그대로
        // 원래: 다 늘어놓아서 좁을 때 오른쪽 단추(번호, 할 일)가 잘렸음
        header.SizeChanged += (_, _) => FitTools(header.ActualWidth - tabFrame.ActualWidth - 16);
        root.Children.Add(header);

        var line = new Border { Height = 1 };
        line.SetResourceReference(Border.BackgroundProperty, "GridLineBrush");
        Grid.SetRow(line, 1);
        root.Children.Add(line);

        // ---------- 가운데: 글 칸 / 미리보기 (같은 자리, 같은 높이) ----------
        _body = new Grid { Height = DefaultHeight };
        Box.SetResourceReference(StyleProperty, "BareField");
        Box.PreviewKeyDown += (_, e) => { if (HandleKey(e)) e.Handled = true; };
        Box.TextChanged += (s, e) => TextChanged?.Invoke(s, e);
        DataObject.AddPastingHandler(Box, OnPaste);
        _preview = new ScrollViewer
        {
            Padding = new Thickness(14, 11, 14, 11), Visibility = Visibility.Collapsed, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _body.Children.Add(Box);
        _body.Children.Add(_preview);
        Grid.SetRow(_body, 2);
        root.Children.Add(_body);

        // ---------- 아래: 높이 손잡이 ----------
        var grip = new Thumb { Height = 12, Cursor = Cursors.SizeNS, ToolTip = "끌어서 높이 바꾸기 · 두 번 누르면 처음 높이", Focusable = false };
        ToolTipService.SetInitialShowDelay(grip, 900);
        var gripFactory = new FrameworkElementFactory(typeof(Grid));
        gripFactory.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        var handle = new FrameworkElementFactory(typeof(Border));
        handle.SetValue(WidthProperty, 32.0);
        handle.SetValue(HeightProperty, 3.0);
        handle.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
        handle.SetValue(OpacityProperty, 0.55);
        handle.SetResourceReference(Border.BackgroundProperty, "WaitingBrush");
        gripFactory.AppendChild(handle);
        grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = gripFactory };
        grip.DragDelta += (_, e) => EditorHeight = _body.Height + e.VerticalChange;
        grip.DragCompleted += (_, _) => HeightCommitted?.Invoke(_body.Height);
        grip.MouseDoubleClick += (_, _) =>
        {
            EditorHeight = DefaultHeight;
            HeightCommitted?.Invoke(_body.Height);
        };
        Grid.SetRow(grip, 3);
        root.Children.Add(grip);

        Child = root;
    }

    public string Text
    {
        get => Box.Text;
        set => Box.Text = (value ?? "").Replace("\r\n", "\n");
    }

    public string Hint
    {
        get => Box.Tag as string ?? "";
        set => Box.Tag = value;
    }

    public bool IsReadOnly
    {
        get => Box.IsReadOnly;
        set
        {
            Box.IsReadOnly = value;
            _tools.IsEnabled = !value;
        }
    }

    public double EditorHeight
    {
        get => _body.Height;
        set => _body.Height = Math.Clamp(double.IsNaN(value) ? DefaultHeight : value, MinEditorHeight, MaxEditorHeight);
    }

    public bool IsPreview => _previewTab.IsChecked == true;

    public void FocusEditor()
    {
        if (IsPreview) _writeTab.IsChecked = true;
        Box.Focus();
        Box.CaretIndex = Box.Text.Length;
    }

    public void ShowPreviewForTest() => _previewTab.IsChecked = true;

    // 포커스가 이 칸 안에 있으면 그 편집기 (창 단축키보다 먼저 서식 단축키를 받으려고)
    public static MarkdownEditor? FromFocus()
    {
        DependencyObject? d = Keyboard.FocusedElement as DependencyObject;
        while (d != null)
        {
            if (d is MarkdownEditor editor) return editor;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    // ===================== 쓰기 / 미리보기 =====================

    private void ShowWrite()
    {
        _preview.Visibility = Visibility.Collapsed;
        _preview.Content = null;
        Box.Visibility = Visibility.Visible;
        _tools.Opacity = 1;
        _tools.IsHitTestVisible = true;
        Dispatcher.BeginInvoke(() => Box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ShowPreview()
    {
        if (Box.Text.Trim().Length == 0)
        {
            var empty = new TextBlock { Text = KshVoice.Say("source.hint.noPreview"), FontSize = 13 };   // 원래: "미리 볼 내용이 없음"
            empty.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
            _preview.Content = empty;
        }
        else _preview.Content = MarkdownView.Render(Box.Text);
        _preview.ScrollToTop();
        Box.Visibility = Visibility.Hidden;   // 자리는 그대로 (높이 안 바뀜)
        _preview.Visibility = Visibility.Visible;
        _tools.Opacity = 0.35;                // 미리보기 중엔 서식 단추를 흐리게 (누르면 쓰기로 돌아가서 적용)
    }

    // ===================== 단축키 =====================

    public bool HandleKey(KeyEventArgs e)
    {
        if (!Box.IsKeyboardFocusWithin && !IsKeyboardFocusWithin) return false;
        return HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }

    // 점검 모드: 키보드 없이 단축키 흉내
    public bool HandleKeyForTest(Key key, ModifierKeys mods) => HandleKey(key, mods);

    private bool HandleKey(Key key, ModifierKeys mods)
    {
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);

        if (ctrl && shift && !alt && key == Key.P)
        {
            if (IsPreview) _writeTab.IsChecked = true;
            else _previewTab.IsChecked = true;
            return true;
        }
        if (key == Key.Escape && CancelRequested != null)
        {
            CancelRequested();
            return true;
        }
        if (ctrl && !shift && !alt && key == Key.Enter && Submit != null)
        {
            Submit();
            return true;
        }
        if (Box.IsReadOnly || IsPreview || alt) return false;

        if (ctrl && !shift)
        {
            switch (key)
            {
                case Key.B: Wrap("**"); return true;
                case Key.I: Wrap("_"); return true;
                case Key.E: Code(); return true;
                case Key.K: Link(); return true;
            }
            return false;
        }
        if (ctrl && shift)
        {
            switch (key)
            {
                case Key.D8: case Key.Multiply: Prefix(LinePrefix.Bullet); return true;
                case Key.D7: Prefix(LinePrefix.Numbered); return true;
                case Key.OemPeriod: Prefix(LinePrefix.Quote); return true;
            }
            return false;
        }
        if (key == Key.Enter && !shift && !ctrl)
        {
            var (text, start, _) = Snapshot();
            if (Box.SelectionLength > 0) return false;
            if (MarkdownEdit.Enter(text, start) is { } edit)
            {
                Apply(edit);
                return true;
            }
            return false;
        }
        if (key == Key.Tab && !ctrl)
        {
            var (text, start, length) = Snapshot();
            if (MarkdownEdit.Indent(text, start, length, outdent: shift) is { } edit)
            {
                Apply(edit);
                return true;
            }
        }
        return false;
    }

    // 고른 글자 + 주소 붙여넣기 = [글자](주소)
    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (Box.IsReadOnly || !e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true)) return;
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string pasted) return;
        var (text, start, length) = Snapshot();
        if (MarkdownEdit.PasteLink(text, start, length, pasted) is { } edit)
        {
            e.CancelCommand();
            Apply(edit);
        }
        else if (pasted.Contains('\r'))
        {
            // 줄바꿈은 \n 하나로 (목록 이어쓰기·서식 단추가 줄을 똑같이 셈)
            e.DataObject = new DataObject(DataFormats.UnicodeText, pasted.Replace("\r\n", "\n").Replace('\r', '\n'));
        }
    }

    // ===================== 고치기 =====================

    private void Wrap(string marker)
    {
        var (text, start, length) = Snapshot();
        Apply(MarkdownEdit.Wrap(text, start, length, marker));
    }

    private void Prefix(LinePrefix kind)
    {
        var (text, start, length) = Snapshot();
        Apply(MarkdownEdit.Prefix(text, start, length, kind));
    }

    private void Code()
    {
        var (text, start, length) = Snapshot();
        Apply(MarkdownEdit.Code(text, start, length));
    }

    private void Link()
    {
        var (text, start, length) = Snapshot();
        Apply(MarkdownEdit.Link(text, start, length));
    }

    // 글 칸의 줄바꿈이 \r\n 이 섞여 있어도 \n 기준 글자/위치로 바꿔서 넘김
    private (string Text, int Start, int Length) Snapshot() => Snapshot(Box);

    internal static (string Text, int Start, int Length) Snapshot(TextBox box)
    {
        var raw = box.Text;
        int start = box.SelectionStart, length = box.SelectionLength;
        if (!raw.Contains('\r')) return (raw, start, length);
        int Map(int index)
        {
            int crs = 0;
            for (int i = 0; i < index && i < raw.Length; i++) if (raw[i] == '\r') crs++;
            return index - crs;
        }
        int s = Map(start), end = Map(start + length);
        return (raw.Replace("\r\n", "\n").Replace("\r", ""), s, end - s);
    }

    private void Apply(TextEdit edit)
    {
        if (IsPreview) _writeTab.IsChecked = true;
        Apply(Box, edit);
    }

    // 바뀐 곳만 골라서 바꿈 (Ctrl+Z 로 한 번에 되돌릴 수 있게. Text 를 통째로 바꾸면 되돌리기 기록이 끊김).
    // 글 칸에 \r\n 이 있었으면 앞뒤 같은 곳을 뺀 나머지가 바뀌어서 결과는 edit.Text 와 똑같아짐
    internal static void Apply(TextBox box, TextEdit edit)
    {
        var old = box.Text;
        var neu = edit.Text;
        int p = 0;
        while (p < old.Length && p < neu.Length && old[p] == neu[p]) p++;
        int q = 0;
        while (q < old.Length - p && q < neu.Length - p && old[old.Length - 1 - q] == neu[neu.Length - 1 - q]) q++;
        box.BeginChange();
        try
        {
            box.Select(p, old.Length - p - q);
            box.SelectedText = neu.Substring(p, neu.Length - p - q);
        }
        finally
        {
            box.EndChange();
        }
        box.Select(Math.Min(edit.SelectionStart, box.Text.Length), Math.Min(edit.SelectionLength, Math.Max(0, box.Text.Length - edit.SelectionStart)));
        box.Focus();
    }

    // 보통 글 칸(커밋 설명)에서도 Enter 로 목록 이어쓰기. 해당 없으면 false (보통 Enter)
    public static bool TryContinueList(TextBox box)
    {
        if (box.IsReadOnly || box.SelectionLength > 0) return false;
        var (text, start, _) = Snapshot(box);
        if (MarkdownEdit.Enter(text, start) is not { } edit) return false;
        Apply(box, edit);
        return true;
    }

    // 숨기는 순서: 제목, 인용, 할 일, 번호, 기울임 (굵게·코드·링크·글머리는 끝까지 남김)
    private static readonly int[] DropOrder = { 0, 7, 10, 9, 2 };

    private void FitTools(double available)
    {
        if (available <= 0) return;
        var items = _tools.Children.OfType<FrameworkElement>().ToList();
        foreach (var item in items) item.Visibility = Visibility.Visible;
        double Width() => items.Where(i => i.Visibility == Visibility.Visible).Sum(i => (double.IsNaN(i.Width) ? 0 : i.Width) + i.Margin.Left + i.Margin.Right);
        foreach (var index in DropOrder)
        {
            if (Width() <= available) break;
            if (index < items.Count) items[index].Visibility = Visibility.Collapsed;
        }
        // 구분선은 양쪽에 보이는 단추가 있을 때만
        for (int k = 0; k < items.Count; k++)
        {
            if (items[k] is not Border divider) continue;
            bool left = items.Take(k).Any(i => i is Button && i.Visibility == Visibility.Visible);
            bool right = items.Skip(k + 1).TakeWhile(i => i is not Border).Any(i => i.Visibility == Visibility.Visible);
            divider.Visibility = left && right ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public int VisibleToolCountForTest => _tools.Children.OfType<Button>().Count(b => b.Visibility == Visibility.Visible);

    // ===================== 조각 =====================

    private static RadioButton Tab(string text, string group, bool on)
    {
        var tab = new RadioButton { Content = text, GroupName = group, IsChecked = on };
        tab.SetResourceReference(StyleProperty, "Segment");
        return tab;
    }

    private Button Tool(object content, string tip, Action action)
    {
        var b = new Button { Content = content, Width = 28, Height = 26, ToolTip = tip };
        b.SetResourceReference(StyleProperty, "IconButton");
        ToolTipService.SetInitialShowDelay(b, 500);
        b.Click += (_, _) =>
        {
            if (Box.IsReadOnly) return;
            if (IsPreview) _writeTab.IsChecked = true;
            action();
        };
        return b;
    }

    private Button TextTool(string letter, string tip, FontWeight weight, FontStyle style, Action action)
    {
        var t = new TextBlock { Text = letter, FontSize = 13.5, FontWeight = weight, FontStyle = style };
        if (style == FontStyles.Italic) t.FontFamily = new FontFamily("Georgia, Times New Roman");   // 기울임 I 는 세리프가 알아보기 쉬움
        else t.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
        return Tool(t, tip, action);
    }

    private Button GlyphTool(string glyph, string tip, Action action)
    {
        var b = Tool(glyph, tip, action);
        b.FontSize = 13;
        return b;
    }

    private Button PathTool(string data, string tip, Action action, double thickness = 1.35)
    {
        var path = new Path { Data = Geometry.Parse(data), StrokeThickness = thickness };
        path.SetResourceReference(StyleProperty, "GlyphPath");
        path.StrokeThickness = thickness;
        return Tool(path, tip, action);
    }

    private static Border Divider()
    {
        var d = new Border { Width = 1, Height = 14, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        d.SetResourceReference(Border.BackgroundProperty, "LineBrush");
        return d;
    }
}
