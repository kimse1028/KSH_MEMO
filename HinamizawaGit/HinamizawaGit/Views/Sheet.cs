using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace HinamizawaGit.Views;

// 창 가운데 뜨는 대화상자 (macOS 시트처럼 뒤를 살짝 어둡게). Windows 기본 메시지 상자 대신 전부 이걸 씀
// 쓰는 법: var s = new Sheet("새 브랜치") { PrimaryText = "만들기" }; var name = s.Field("이름");
//          s.OnConfirm = async () => { ...; return null; /* 오류면 문구 */ }; await MainWindow.Current.ShowSheetAsync(s);
public sealed class Sheet
{
    public string Title { get; }
    public string? Message { get; init; }
    public string PrimaryText { get; init; } = "확인";
    public string? CancelText { get; init; } = "취소";
    public bool Danger { get; init; }
    public double Width { get; init; } = 460;

    // v0.7 큰 창 (IntelliJ 병합 창처럼 창 크기에 맞춰 큼직하게). 크기는 MainWindow 가 창에 맞춰 정함 (Width 는 안 씀)
    public bool Large { get; init; }

    // 큰 창의 가운데: 남는 높이를 다 차지함 (예: Commit 타임라인). 본문(Add 로 넣은 것)은 그 위, Footer 는 그 아래
    public FrameworkElement? Fill { get; set; }
    public StackPanel Footer { get; } = new();

    // 버튼 줄 왼쪽 (큰 창의 [Merge | Rebase] 고르기처럼 버튼과 같이 봐야 하는 것). 남는 너비를 다 씀
    public FrameworkElement? BottomLeft { get; set; }

    // 확인을 눌렀을 때. null 을 돌려주면 닫힘, 문구를 돌려주면 그 문구를 빨갛게 보여주고 안 닫힘
    public Func<Task<string?>>? OnConfirm { get; set; }

    // 왼쪽 아래 보조 동작 (예: 브라우저에서 열기). null 을 돌려주면 시트를 취소로 닫음
    public string? ExtraText { get; init; }
    public Func<Task<string?>>? OnExtra { get; set; }

    private readonly StackPanel _body = new();
    private TextBlock? _error;
    private Button? _primary, _cancel, _extra;
    private FrameworkElement? _firstInput;

    public Sheet(string title) => Title = title;

    // ---------- 내용 넣기 ----------

    public TextBox Field(string label, string text = "", string hint = "", bool multiline = false, bool mono = false)
    {
        AddLabel(label);
        var box = new TextBox { Text = text, Tag = hint };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Field");
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MinHeight = 76;
            box.MaxHeight = 160;
            box.VerticalContentAlignment = VerticalAlignment.Top;
        }
        if (mono) box.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
        Add(box, 12);
        _firstInput ??= box;
        return box;
    }

    // GitHub 식 글쓰기 칸 (서식 단추, 쓰기/미리보기, 목록 이어쓰기). PR 설명처럼 긴 글
    public MarkdownEditor Markdown(string label, string text = "", string hint = "", double height = 180)
    {
        AddLabel(label);
        var editor = new MarkdownEditor { Text = text, Hint = hint, DefaultHeight = height, EditorHeight = height };
        Add(editor, 12);
        _firstInput ??= editor.Box;
        return editor;
    }

    // 비밀 글자 칸 (토큰). Field 와 같은 모양
    public PasswordBox Secret(string label, string hint = "")
    {
        AddLabel(label);
        var box = new PasswordBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 13, Padding = new Thickness(2, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "TextBrush");
        box.SetResourceReference(PasswordBox.SelectionBrushProperty, "AccentBrush");
        var hintText = new TextBlock { Text = hint, FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        hintText.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        box.PasswordChanged += (_, _) => hintText.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var grid = new Grid();
        grid.Children.Add(hintText);
        grid.Children.Add(box);
        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 6), MinHeight = 32, Child = grid };
        frame.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        box.GotKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
        box.LostKeyboardFocus += (_, _) => frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Add(frame, 12);
        return box;
    }

    // 라벨 + 칸 묶음을 한꺼번에 숨기고 보이게 할 때: 이 안에 넣음
    public StackPanel Group(bool visible = true)
    {
        var panel = new StackPanel { Visibility = visible ? Visibility.Visible : Visibility.Collapsed };
        _body.Children.Add(panel);
        return panel;
    }

    // 이후 Field/Check/Note 등이 들어갈 곳 (null = 본문)
    public Panel? Into { get; set; }

    public CheckBox Check(string text, bool on = false)
    {
        var c = new CheckBox { Content = text, IsChecked = on };
        Add(c, 10);
        return c;
    }

    public RadioButton Choice(string title, string? description, bool on, string group)
    {
        var stack = new StackPanel();
        var t = new TextBlock { Text = title, FontSize = 13 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        stack.Children.Add(t);
        if (!string.IsNullOrEmpty(description))
        {
            var d = new TextBlock { Text = description, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            stack.Children.Add(d);
        }
        var r = new RadioButton { Content = stack, IsChecked = on, GroupName = group };
        Add(r, 6);
        return r;
    }

    public TextBlock Note(string text, bool muted = true)
    {
        var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, muted ? "MutedBrush" : "SecondaryBrush");
        Add(t, 10);
        return t;
    }

    // 읽기 전용 고정폭 글자 상자 (git 출력 원문)
    public void Mono(string text, double maxHeight = 280)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12, MaxHeight = maxHeight,
            VerticalContentAlignment = VerticalAlignment.Top, Tag = "",
        };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Field");
        box.SetResourceReference(Control.FontFamilyProperty, "MonoFont");
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        Add(box, 10);
    }

    public void Add(UIElement element, double gapAfter = 12)
    {
        if (element is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 0, gapAfter);
        (Into ?? _body).Children.Add(element);
    }

    private void AddLabel(string label)
    {
        if (string.IsNullOrEmpty(label)) return;
        var t = new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        (Into ?? _body).Children.Add(t);
    }

    public void Focus(FrameworkElement element) => _firstInput = element;

    // ---------- 그리기 ----------

    // maxBodyHeight: 창이 낮으면 본문만 스크롤 (제목과 버튼은 항상 보이게)
    public FrameworkElement? Pinned { get; set; }

    internal FrameworkElement Build(Func<Task> confirm, Action cancel, double maxBodyHeight = double.PositiveInfinity)
    {
        // 큰 창: [제목·본문] 위, [Footer·오류·버튼] 아래, 가운데는 Fill 이 남는 높이를 다 씀. 원래(작은 시트)는 전부 한 줄로 쌓음
        var stack = new StackPanel();
        var bottom = Fill != null ? new StackPanel() : stack;

        var title = new TextBlock { Text = Title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        stack.Children.Add(title);

        if (!string.IsNullOrEmpty(Message))
        {
            var msg = new TextBlock { Text = Message, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = 19 };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            stack.Children.Add(msg);
        }

        // 스크롤 안 되는 줄 (설정의 [일반][테마] 탭처럼 본문을 내려도 늘 보여야 하는 것)
        if (Pinned != null)
        {
            Pinned.Margin = new Thickness(0, 16, 0, 0);
            stack.Children.Add(Pinned);
        }

        if (_body.Children.Count > 0 && Fill != null)
        {
            _body.Margin = new Thickness(0, 18, 0, 0);
            stack.Children.Add(_body);
        }
        else if (_body.Children.Count > 0)
        {
            var scroll = new ScrollViewer
            {
                Content = _body, MaxHeight = maxBodyHeight, Margin = new Thickness(0, 18, -10, 0), Padding = new Thickness(0, 0, 10, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
            };
            stack.Children.Add(scroll);
        }

        if (Fill != null && Footer.Children.Count > 0)
        {
            Footer.Margin = new Thickness(0, 14, 0, 0);
            bottom.Children.Add(Footer);
        }

        _error = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        bottom.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var buttonRow = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        buttonRow.Children.Add(buttons);
        if (BottomLeft != null)
        {
            buttonRow.ColumnDefinitions.Add(new ColumnDefinition());
            buttonRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(buttons, 1);
            BottomLeft.VerticalAlignment = VerticalAlignment.Center;
            BottomLeft.Margin = new Thickness(0, 0, 16, 0);
            buttonRow.Children.Add(BottomLeft);
        }
        if (ExtraText != null && OnExtra != null)
        {
            _extra = new Button { Content = ExtraText, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-8, 0, 0, 0) };
            _extra.SetResourceReference(FrameworkElement.StyleProperty, "TextButton");
            _extra.Click += async (_, _) =>
            {
                SetBusy(true);
                string? error;
                try { error = await OnExtra(); }
                catch (Exception ex) { error = ex.Message; }
                SetBusy(false);
                if (error == null) cancel();
                else ShowError(error);
            };
            buttonRow.Children.Add(_extra);
        }
        if (CancelText != null)
        {
            _cancel = new Button { Content = CancelText, MinWidth = 80 };
            _cancel.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButton");
            _cancel.Click += (_, _) => cancel();
            buttons.Children.Add(_cancel);
        }
        _primary = new Button { Content = PrimaryText, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0), IsDefault = false };
        _primary.SetResourceReference(FrameworkElement.StyleProperty, Danger ? "DangerButton" : "PrimaryButton");
        _primary.Click += async (_, _) => await confirm();
        buttons.Children.Add(_primary);
        bottom.Children.Add(buttonRow);

        FrameworkElement content = stack;
        if (Fill != null)
        {
            var dock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(stack, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            Fill.Margin = new Thickness(0, 16, 0, 0);
            dock.Children.Add(stack);
            dock.Children.Add(bottom);
            dock.Children.Add(Fill);
            content = dock;
        }

        var card = new Border
        {
            Width = Width, CornerRadius = new CornerRadius(14), Padding = Large ? new Thickness(28, 24, 28, 22) : new Thickness(24, 22, 24, 20), Child = content,
            BorderThickness = new Thickness(1), RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 10, Direction = 270, Opacity = 0.25, Color = Colors.Black },
            RenderTransform = new ScaleTransform(0.97, 0.97),
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;   // 카드 안을 눌러도 뒤(어둡게 한 곳) 클릭으로 안 넘어가게
        card.Loaded += (_, _) =>
        {
            if (_firstInput is TextBox tb)
            {
                tb.Focus();
                tb.CaretIndex = tb.Text.Length;
                if (!tb.AcceptsReturn) tb.SelectAll();
            }
            else if (_firstInput is PasswordBox pb) pb.Focus();
            else _primary.Focus();
        };
        return card;
    }

    // 확인 버튼 글자를 나중에 바꿈 (상황에 따라 "푸시하고 PR 만들기" 등)
    public void SetPrimaryText(string text)
    {
        if (_primary != null) _primary.Content = text;
    }

    internal bool IsMultilineFocused => Keyboard.FocusedElement is TextBox { AcceptsReturn: true };

    // 오래 걸리는 확인 작업(클론 등) 중 진행 상황 글자
    public void Progress(string text) => SetBusy(true, text);

    internal void SetBusy(bool busy, string? text = null)
    {
        if (_primary != null) _primary.IsEnabled = !busy;
        if (_cancel != null) _cancel.IsEnabled = !busy;
        if (_extra != null) _extra.IsEnabled = !busy;
        _body.IsEnabled = !busy;
        if (_error == null) return;
        if (busy && text != null)
        {
            _error.Text = text;
            _error.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _error.Visibility = Visibility.Visible;
        }
        else if (!busy) _error.Visibility = Visibility.Collapsed;
    }

    internal void ShowError(string text)
    {
        if (_error == null) return;
        _error.Text = text;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        _error.Visibility = Visibility.Visible;
    }
}
