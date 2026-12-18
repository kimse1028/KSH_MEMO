using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 가로로 넘치는 글자 칸: 자식은 원래 너비대로 두고 Offset 만큼 왼쪽으로 밀어서 보여줌 (세 칸이 같이 움직임)
public sealed class HScrollPanel : Decorator
{
    private double _offset;

    public HScrollPanel() => ClipToBounds = true;

    public double Offset
    {
        get => _offset;
        set
        {
            if (Math.Abs(_offset - value) < 0.5) return;
            _offset = value;
            InvalidateArrange();
        }
    }

    public double ContentWidth => Child?.DesiredSize.Width ?? 0;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child == null) return default;
        Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var d = Child.DesiredSize;
        return new Size(double.IsInfinity(constraint.Width) ? d.Width : Math.Min(d.Width, constraint.Width), d.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(-_offset, 0, Math.Max(Child.DesiredSize.Width, size.Width + _offset), size.Height));
        return size;
    }
}

// 덩어리 결과 상태
internal enum PieceState
{
    Unresolved,       // 충돌, 아직 안 고름
    Auto,             // 한쪽만 바꾼 곳을 자동으로 받음 (변경 없음 포함)
    Ours,             // 왼쪽 받음
    Theirs,           // 오른쪽 받음
    OursThenTheirs,   // 둘 다 (왼쪽 다음 오른쪽)
    TheirsThenOurs,   // 둘 다 (오른쪽 다음 왼쪽)
    Base,             // 원래 내용 (양쪽 변경 다 버림)
    Edited,           // 가운데를 직접 고침
}

// 화면 한 줄 = 병합 덩어리 하나 (변경 없는 긴 구간은 앞뒤 3줄 + 접힌 가운데로 나눔)
internal sealed class MergePiece
{
    public MergeChunkKind Kind { get; init; }
    public required string[] Ours { get; init; }
    public required string[] Theirs { get; init; }
    public required string[] Base { get; init; }
    public int OursNo { get; init; }
    public int TheirsNo { get; init; }
    public bool Folded { get; set; }
    public PieceState State { get; set; }
    public string[] Lines { get; set; } = Array.Empty<string>();   // 결과 줄
    public PieceState FirstState { get; init; }
    public string[] FirstLines { get; init; } = Array.Empty<string>();

    public bool IsChange => Kind != MergeChunkKind.Unchanged;
    public bool IsConflict => Kind == MergeChunkKind.Conflict;
    public bool Unresolved => State == PieceState.Unresolved;

    // 이 쪽 내용이 결과에 들어가 있음
    public bool Has(bool ours) => State switch
    {
        PieceState.Auto => Kind == MergeChunkKind.Same || Kind == (ours ? MergeChunkKind.Ours : MergeChunkKind.Theirs)
                           || (!IsChange),
        PieceState.Ours => ours,
        PieceState.Theirs => !ours,
        PieceState.OursThenTheirs or PieceState.TheirsThenOurs => true,
        _ => false,
    };

    // 화면
    public Border? OursCell, TheirsCell, ResultCell, Ring;
    public TextBox? Box;
    public TextBlock? ResultNos, Hint;
    public Button? TakeOurs, TakeTheirs;
}

public partial class MergeView : UserControl
{
    private const double LineH = 20;
    private const int Context = 3;

    private RepoView _owner = null!;
    private FileChange? _change;
    private ConflictFile? _file;
    private ConflictSides _sides = new("내 쪽", "", "받는 쪽", "");
    private readonly List<MergePiece> _pieces = new();
    private readonly List<HScrollPanel> _panels = new();
    private readonly Stack<(MergePiece Piece, PieceState State, string[] Lines)> _undo = new();
    private MergePiece? _current;
    private bool _dirty, _setting, _saving, _hbarQueued;

    public MergeView()
    {
        InitializeComponent();
        // 원래(WPF): XAML PreviewMouseWheel="Scroll_PreviewMouseWheel"
        Scroll.AddHandler(PointerWheelChangedEvent, Scroll_PreviewMouseWheel, RoutingStrategies.Tunnel);
    }

    public void Attach(RepoView owner) => _owner = owner;

    private static MainWindow Main => MainWindow.Current;
    public bool IsOpen => this.Visibility == Visibility.Visible;
    public string? OpenPath => _change?.Path;

    // 3단으로 풀 수 있는 충돌 (지운 파일 충돌은 한쪽 고르기만)
    public static bool CanOpen(FileChange f) => f.Kind == ChangeKind.Conflicted && f.Conflict is ConflictKind.BothModified or ConflictKind.BothAdded;

    // ===================== 열기 / 닫기 =====================

    public async Task OpenAsync(FileChange file)
    {
        this.Visibility = Visibility.Visible;
        _change = file;
        _file = null;
        _dirty = false;
        _undo.Clear();
        _current = null;
        _pieces.Clear();
        _panels.Clear();
        Body.Children.Clear();
        Body.RowDefinitions.Clear();
        SetTitle(file.Path);
        StatusText.Text = KshVoice.Say("source.hint.loading");   // 원래: "읽는 중…"
        SaveButton.IsEnabled = false;
        ShowEmpty(null);
        Focus();

        ConflictFile cf;
        try
        {
            var sidesTask = _owner.Repo.GetConflictSidesAsync(_owner.Status);
            cf = await _owner.Repo.LoadConflictAsync(file);
            _sides = await sidesTask;
        }
        catch (Exception ex)
        {
            if (_change != file) return;
            StatusText.Text = "";
            // 원래: "충돌 파일을 읽지 못함\n" + 메시지
            ShowEmpty(KshVoice.Say("source.err.read", "충돌 파일을") + "\n" + (ex is GitException ge ? Ui.Explain(ge.Result.Message) : ex.Message));
            return;
        }
        if (_change != file) return;   // 그사이 다른 파일을 엶
        _file = cf;
        ApplySides();
        if (!cf.CanMerge)
        {
            Close();
            _owner.ShowConflict(file);
            // 원래 설명: "바이너리 파일이라 줄 단위로 합칠 수 없음" / "파일이 너무 커서 3단으로 열지 않음" / "한쪽에서 파일을 지웠음"
            Main.ShowToast("한쪽을 골라야 하는 충돌", cf.IsBinary ? KshVoice.Say("source.tip.pickBinary") : cf.TooLarge ? KshVoice.Say("source.tip.pickLarge") : KshVoice.Say("source.tip.pickDeleted"), say: KshVoice.SayOrNull("source.pick.conflict"));
            return;
        }
        BuildPieces();
        Rebuild();
        SaveButton.IsEnabled = true;
        UpdateStatus();
        Dispatcher.BeginInvoke(() => Go(+1, fromTop: true), DispatcherPriority.Loaded);
    }

    // 저장 안 한 고른 내용이 있으면 물어보고 닫음. 닫았으면 true
    public async Task<bool> CloseAsync(bool ask = true)
    {
        if (!IsOpen) return true;
        if (ask && _dirty)
        {
            var sheet = new Sheet(KshVoice.Say("source.ask.leave"))
            {
                Message = KshVoice.Say("source.msg.leave"),
                PrimaryText = "나가기", Danger = true,
            };
            if (!await Main.ShowSheetAsync(sheet)) return false;
        }
        Close();
        return true;
    }

    private void Close()
    {
        this.Visibility = Visibility.Collapsed;
        _dirty = false;
        _change = null;
        _file = null;
        _current = null;
        _pieces.Clear();
        _panels.Clear();
        Body.Children.Clear();
        Body.RowDefinitions.Clear();
        _owner.ShowChanges();
        _owner.FocusMain();
    }

    private void SetTitle(string path)
    {
        TitleText.Inlines.Clear();
        int slash = path.LastIndexOf('/');
        TitleText.Inlines.Add(new Run(slash >= 0 ? path[(slash + 1)..] : path));
        if (slash > 0)
        {
            var folder = new Run("   " + path[..slash]) { FontSize = 11.5, FontWeight = FontWeights.Normal };
            folder.SetResourceReference(TextElement.ForegroundProperty, "WaitingBrush");
            TitleText.Inlines.Add(folder);
        }
        TitleText.ToolTip = path;
    }

    private void ApplySides()
    {
        OursName.Text = _sides.Ours;
        OursRole.Text = _sides.OursRole;
        TheirsName.Text = _sides.Theirs;
        TheirsRole.Text = _sides.TheirsRole;
        OursName.ToolTip = $"{_sides.Ours} · {_sides.OursRole}";
        TheirsName.ToolTip = $"{_sides.Theirs} · {_sides.TheirsRole}";
    }

    private void ShowEmpty(string? text)
    {
        Empty.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = text ?? "";
        Scroll.Visibility = text == null ? Visibility.Visible : Visibility.Hidden;
    }

    // ===================== 덩어리 만들기 =====================

    private void BuildPieces()
    {
        var cf = _file!;
        var z = (cf.Base ?? TextContent.Empty).Lines;
        var a = cf.Ours!.Lines;
        var b = cf.Theirs!.Lines;
        static string[] Slice(string[] src, int start, int count) => src.AsSpan(start, count).ToArray();

        for (int i = 0; i < cf.Chunks.Count; i++)
        {
            var c = cf.Chunks[i];
            if (c.Kind == MergeChunkKind.Unchanged)
            {
                int n = c.OursCount;
                int head = i == 0 ? 0 : Context, tail = i == cf.Chunks.Count - 1 ? 0 : Context;
                void Plain(int from, int count, bool folded)
                {
                    var lines = Slice(a, c.OursStart + from, count);
                    _pieces.Add(new MergePiece
                    {
                        Kind = MergeChunkKind.Unchanged, Ours = lines, Theirs = lines, Base = lines,
                        OursNo = c.OursStart + from + 1, TheirsNo = c.TheirsStart + from + 1, Folded = folded,
                        State = PieceState.Auto, FirstState = PieceState.Auto, Lines = lines, FirstLines = lines,
                    });
                }
                if (n <= head + tail + 4) { Plain(0, n, false); continue; }
                if (head > 0) Plain(0, head, false);
                Plain(head, n - head - tail, true);
                if (tail > 0) Plain(n - tail, tail, false);
                continue;
            }
            var ours = Slice(a, c.OursStart, c.OursCount);
            var theirs = Slice(b, c.TheirsStart, c.TheirsCount);
            var state = c.Kind == MergeChunkKind.Conflict ? PieceState.Unresolved : PieceState.Auto;
            var result = c.Kind switch
            {
                MergeChunkKind.Conflict => Array.Empty<string>(),
                MergeChunkKind.Theirs => theirs,
                _ => ours,
            };
            _pieces.Add(new MergePiece
            {
                Kind = c.Kind, Ours = ours, Theirs = theirs, Base = Slice(z, c.BaseStart, c.BaseCount),
                OursNo = c.OursStart + 1, TheirsNo = c.TheirsStart + 1,
                State = state, FirstState = state, Lines = result, FirstLines = result,
            });
        }
    }

    // ===================== 그리기 =====================

    // 이 화면 XAML 에만 있는 모양 (CodeBox, TakeButton). 원래(WPF): (Style)FindResource(...)
    private Avalonia.Styling.ControlTheme? LocalTheme(string key)
        => Resources.TryGetResource(key, null, out var v) ? v as Avalonia.Styling.ControlTheme : KshUi.Theme(key);

    private FontFamily Mono => this.FindResource("MonoFont") as FontFamily ?? Platform.MonoFont;

    private void Rebuild()
    {
        double v = Scroll.VerticalOffset;
        Body.Children.Clear();
        Body.RowDefinitions.Clear();
        _panels.Clear();
        for (int row = 0; row < _pieces.Count; row++)
        {
            var p = _pieces[row];
            Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = p.IsChange ? LineH : 0 });
            if (p.Folded) BuildFold(p, row);
            else BuildRow(p, row);
        }
        Renumber();
        foreach (var p in _pieces) UpdateVisual(p);
        if (_current?.Ring != null) _current.Ring.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() =>
        {
            Scroll.ScrollToVerticalOffset(v);
            UpdateHBar();
        }, DispatcherPriority.Loaded);
    }

    private T Place<T>(T element, int row, int col, int span = 1) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, col);
        Grid.SetColumnSpan(element, span);
        Body.Children.Add(element);
        return element;
    }

    private TextBlock Numbers()
    {
        var t = new TextBlock
        {
            FontFamily = Mono, FontSize = 11, LineHeight = LineH,
            TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        return t;
    }

    private static string NumberText(int first, int count) => count <= 0 ? "" : string.Join("\n", Enumerable.Range(first, count));

    private HScrollPanel Panel(UIElement child)
    {
        var panel = new HScrollPanel { Child = child, Offset = HBar.Value };
        _panels.Add(panel);
        return panel;
    }

    // 양옆 칸 (번호 + 글자). 바뀐 덩어리인데 줄이 없으면 "줄 없음"
    private Border Side(string[] lines, int firstNo, bool change, MergePiece p)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var nos = Numbers();
        nos.Text = NumberText(firstNo, lines.Length);
        grid.Children.Add(nos);
        UIElement content;
        if (lines.Length == 0 && change)
        {
            var none = new TextBlock { Text = "줄 없음", FontSize = 11, FontStyle = FontStyles.Italic, Margin = new Thickness(8, 2, 0, 0) };
            none.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
            content = none;
        }
        else
        {
            var text = new TextBlock
            {
                Text = string.Join("\n", lines), FontFamily = Mono, FontSize = 12, LineHeight = LineH, Padding = new Thickness(8, 0, 24, 0),
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            content = Panel(text);
        }
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        var cell = new Border { Child = grid, Background = Brushes.Transparent };
        if (change)
        {
            cell.ContextMenu = new ContextMenu();
            cell.ContextRequested += (_, e) => { if (!FillPieceMenu(cell.ContextMenu, p, null)) e.Handled = true; };
            cell.PointerPressed += (_, _) => SetCurrent(p, scroll: false);
        }
        return cell;
    }

    private void BuildRow(MergePiece p, int row)
    {
        // 왼쪽 / 오른쪽
        p.OursCell = Place(Side(p.Ours, p.OursNo, p.IsChange, p), row, 0, 2);
        p.TheirsCell = Place(Side(p.Theirs, p.TheirsNo, p.IsChange, p), row, 6, 2);

        // 가운데 결과: 번호 + 고칠 수 있는 글상자
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(37) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        p.ResultNos = Numbers();
        grid.Children.Add(p.ResultNos);
        var box = new TextBox { Text = "", Theme = LocalTheme("CodeBox"), Padding = new Thickness(8, 0, 24, 0), MinWidth = 40 };
        _setting = true;
        box.Text = string.Join("\n", p.Lines);
        _setting = false;
        box.TextChanged += (_, _) => Box_TextChanged(p);
        // 원래(WPF): SelectionChanged
        box.PropertyChanged += (_, e) => { if (e.Property == TextBox.CaretIndexProperty) FollowCaret(box); };
        box.GotFocus += (_, _) => { if (p.IsChange) SetCurrent(p, scroll: false); };
        box.ContextMenu = new ContextMenu();
        box.ContextRequested += (_, _) => FillPieceMenu(box.ContextMenu, p, box);
        p.Box = box;
        var panel = Panel(box);
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        if (p.IsConflict)
        {
            p.Hint = new TextBlock
            {
                // 원래: $"← {_sides.Ours}  또는  {_sides.Theirs} →  고르기, 아니면 여기에 직접 쓰기" (좁은 창에서 잘림. 이름은 머리글에 있음)
                Text = KshVoice.Say("source.hint.mergeHint"),   // v3.3.1. 원래: "←  한쪽을 고르거나 여기에 직접 쓰기  →"
                FontSize = 11.5, Margin = new Thickness(8, 2, 8, 0), IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            p.Hint.SetResourceReference(TextBlock.ForegroundProperty, "HoldTextBrush");
            Grid.SetColumn(p.Hint, 1);
            grid.Children.Add(p.Hint);
        }
        p.ResultCell = Place(new Border { Child = grid, Background = Brushes.Transparent }, row, 3, 2);

        // 화살표
        if (p.IsChange)
        {
            p.TakeOurs = Place(TakeButton(p, ours: true), row, 2);
            p.TakeTheirs = Place(TakeButton(p, ours: false), row, 5);
            p.Ring = Place(new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 1), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            }, row, 0, 8);
            p.Ring.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
        }
    }

    private Button TakeButton(MergePiece p, bool ours)
    {
        var b = new Button { Theme = LocalTheme("TakeButton") };
        ToolTipService.SetShowOnDisabled(b, true);
        b.Click += (_, _) => Take(p, ours);
        return b;
    }

    private void BuildFold(MergePiece p, int row)
    {
        var label = new TextBlock();
        label.Inlines.Add(new Run($"같은 줄 {p.Lines.Length}개  "));
        var open = new Run("펼치기") { FontWeight = FontWeights.SemiBold };
        open.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        label.Inlines.Add(open);
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        label.FontSize = 11.5;
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
        button.Theme = KshUi.Theme("TextButton");
        button.Click += (_, _) =>
        {
            p.Folded = false;
            Rebuild();
        };
        var bar = new Border { Child = button, Margin = new Thickness(0, 2, 0, 2) };
        bar.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
        Place(bar, row, 0, 8);
    }

    // 덩어리 색과 화살표 모양을 상태에 맞게
    private void UpdateVisual(MergePiece p)
    {
        if (p.Folded || p.OursCell == null || p.TheirsCell == null || p.ResultCell == null) return;
        string? Bg(bool ours) => p.Kind switch
        {
            MergeChunkKind.Conflict => "ConflictBgBrush",
            MergeChunkKind.Same => "MergeChangeBgBrush",
            MergeChunkKind.Ours => ours ? "MergeChangeBgBrush" : null,
            MergeChunkKind.Theirs => ours ? null : "MergeChangeBgBrush",
            _ => null,
        };
        Paint(p.OursCell, Bg(true));
        Paint(p.TheirsCell, Bg(false));
        double dim = p.IsConflict && !p.Unresolved ? 0.55 : 1;
        p.OursCell.Opacity = p.TheirsCell.Opacity = dim;

        (string? bg, string? bar) = !p.IsChange ? (null, null) : p.State switch
        {
            PieceState.Unresolved => ("ConflictBgBrush", "DangerBrush"),
            _ when p.IsConflict => ("DiffAddBgBrush", "DoneBrush"),
            PieceState.Edited => ("DiffAddBgBrush", "DoneBrush"),
            PieceState.Auto => ("MergeChangeBgBrush", "SatBrush"),
            _ => (null, "WaitingBrush"),   // 한쪽만 바꾼 곳을 원래대로 되돌림
        };
        Paint(p.ResultCell, bg);
        if (bar != null)
        {
            p.ResultCell.BorderThickness = new Thickness(3, 0, 0, 0);
            p.ResultCell.SetResourceReference(Border.BorderBrushProperty, bar);
        }
        else p.ResultCell.BorderThickness = new Thickness(0);
        if (p.Hint != null) p.Hint.Visibility = p.Unresolved && p.Lines.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (p.TakeOurs != null) SetTake(p.TakeOurs, p, ours: true);
        if (p.TakeTheirs != null) SetTake(p.TakeTheirs, p, ours: false);
    }

    private static void Paint(Border cell, string? brush)
    {
        if (brush == null) cell.Background = Brushes.Transparent;
        else cell.SetResourceReference(Border.BackgroundProperty, brush);
    }

    private void SetTake(Button b, MergePiece p, bool ours)
    {
        string name = ours ? _sides.Ours : _sides.Theirs;
        if (p.Has(ours))
        {
            b.Content = "";
            b.IsEnabled = false;
            b.ToolTip = $"{name} 쪽이 결과에 들어가 있음";
            return;
        }
        b.IsEnabled = true;
        bool append = p.IsConflict && p.Has(!ours) && p.State != PieceState.Edited;
        if (append)
        {
            b.Content = "";
            b.ToolTip = $"{name} 쪽도 아래에 이어 붙이기 (둘 다 남김)";
        }
        else
        {
            b.Content = ours ? "" : "";
            bool changedHere = p.Kind == MergeChunkKind.Same || p.Kind == (ours ? MergeChunkKind.Ours : MergeChunkKind.Theirs);
            b.ToolTip = p.IsConflict ? $"{name} 쪽 받기 ({(ours ? "Alt+←" : "Alt+→")})"
                : changedHere ? $"{name} 쪽 변경 받기" : "원래대로 (이 변경 빼기)";
        }
    }

    // 결과 줄 번호 (위에서부터 이어서)
    private void Renumber()
    {
        int n = 1;
        foreach (var p in _pieces)
        {
            if (p.ResultNos != null) p.ResultNos.Text = NumberText(n, p.Lines.Length);
            n += p.Lines.Length;
        }
    }

    private void UpdateStatus()
    {
        int conflicts = _pieces.Count(p => p.IsConflict);
        int left = _pieces.Count(p => p.Unresolved);
        int auto = _pieces.Count(p => p.IsChange && !p.IsConflict);
        string autoText = auto > 0 ? $" · 자동으로 합친 곳 {auto}" : "";
        StatusText.Text = conflicts == 0 ? "충돌 나는 줄 없음" + autoText + " · 저장하면 해결됨으로 표시"
            : left > 0 ? $"충돌 {conflicts}곳 중 {left}곳 남음" + autoText
            : $"충돌 {conflicts}곳 다 고름" + autoText + " · 저장하면 해결됨으로 표시";
        SaveText.Text = left > 0 ? $"다음 충돌 · {left}곳 남음" : "저장하고 해결됨 표시";
        SaveButton.ToolTip = left > 0 ? "아직 안 고른 충돌로 감 (F7)" : "Ctrl+S";
        AllOursButton.Visibility = AllTheirsButton.Visibility = conflicts > 0 ? Visibility.Visible : Visibility.Collapsed;
        AllOursButton.IsEnabled = AllTheirsButton.IsEnabled = left > 0;
        bool any = _pieces.Any(p => p.IsChange);
        PrevButton.IsEnabled = NextButton.IsEnabled = any;
    }

    // ===================== 고르기 =====================

    private void Push(MergePiece p) => _undo.Push((p, p.State, p.Lines));

    private void Take(MergePiece p, bool ours)
    {
        if (!p.IsChange || p.Has(ours)) return;
        Push(p);
        var lines = ours ? p.Ours : p.Theirs;
        if (p.IsConflict && p.Has(!ours) && p.State != PieceState.Edited)
        {
            p.Lines = p.Lines.Concat(lines).ToArray();
            p.State = ours ? PieceState.TheirsThenOurs : PieceState.OursThenTheirs;
        }
        else
        {
            p.Lines = lines;
            bool auto = !p.IsConflict && (p.Kind == MergeChunkKind.Same || p.Kind == (ours ? MergeChunkKind.Ours : MergeChunkKind.Theirs));
            p.State = auto ? PieceState.Auto : ours ? PieceState.Ours : PieceState.Theirs;
        }
        Changed(p);
        SetCurrent(p, scroll: false);
        Focus();
    }

    private void Set(MergePiece p, PieceState state, string[] lines)
    {
        Push(p);
        p.State = state;
        p.Lines = lines;
        Changed(p);
        SetCurrent(p, scroll: false);
    }

    private void Changed(MergePiece p)
    {
        if (p.Box != null)
        {
            _setting = true;
            p.Box.Text = string.Join("\n", p.Lines);
            _setting = false;
        }
        _dirty = true;
        UpdateVisual(p);
        Renumber();
        UpdateStatus();
        QueueHBar();
    }

    private void Box_TextChanged(MergePiece p)
    {
        if (_setting || p.Box == null) return;
        var text = p.Box.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (p.IsChange && p.State != PieceState.Edited) Push(p);
        p.Lines = text.Length == 0 ? Array.Empty<string>() : text.Split('\n');
        if (p.IsChange) p.State = PieceState.Edited;
        _dirty = true;
        UpdateVisual(p);
        Renumber();
        UpdateStatus();
        QueueHBar();
    }

    private void Undo()
    {
        if (_undo.Count == 0) return;
        var (p, state, lines) = _undo.Pop();
        p.State = state;
        p.Lines = lines;
        Changed(p);
        SetCurrent(p, scroll: true);
    }

    private void TakeAll(bool ours)
    {
        foreach (var p in _pieces.Where(p => p.Unresolved).ToList()) Take(p, ours);
    }

    private void ResetAll()
    {
        foreach (var p in _pieces)
        {
            p.State = p.FirstState;
            p.Lines = p.FirstLines;
        }
        _undo.Clear();
        _dirty = false;
        Rebuild();
        UpdateStatus();
    }

    // 덩어리 오른쪽 클릭 메뉴 (box 가 있으면 잘라내기/복사/붙여넣기도)
    private bool FillPieceMenu(ContextMenu menu, MergePiece p, TextBox? box)
    {
        menu.Items.Clear();
        void Item(string header, Action action, bool enabled = true, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        if (box != null)
        {
            // 원래(WPF): ApplicationCommands.Cut/Copy/Paste + CommandTarget
            Item("잘라내기", box.Cut, box.CanCut, "Ctrl+X");
            Item("복사", box.Copy, box.CanCopy, "Ctrl+C");
            Item("붙여넣기", box.Paste, !box.IsReadOnly, "Ctrl+V");
        }
        if (!p.IsChange) return box != null;
        if (box != null) menu.Items.Add(new Separator());
        Item($"{_sides.Ours} 쪽 받기", () => Take(p, true), !p.Has(true), "Alt+←");
        Item($"{_sides.Theirs} 쪽 받기", () => Take(p, false), !p.Has(false), "Alt+→");
        if (p.IsConflict)
        {
            Item($"둘 다: {_sides.Ours} 다음 {_sides.Theirs}", () => Set(p, PieceState.OursThenTheirs, p.Ours.Concat(p.Theirs).ToArray()));
            Item($"둘 다: {_sides.Theirs} 다음 {_sides.Ours}", () => Set(p, PieceState.TheirsThenOurs, p.Theirs.Concat(p.Ours).ToArray()));
            Item("원래 내용으로 (양쪽 변경 다 버림)", () => Set(p, PieceState.Base, p.Base));
        }
        menu.Items.Add(new Separator());
        Item("처음 상태로", () => Set(p, p.FirstState, p.FirstLines), p.State != p.FirstState || !p.Lines.SequenceEqual(p.FirstLines));
        return true;
    }

    // ===================== 이동 =====================

    private void SetCurrent(MergePiece p, bool scroll)
    {
        if (_current?.Ring != null) _current.Ring.Visibility = Visibility.Collapsed;
        _current = p;
        if (p.Ring != null) p.Ring.Visibility = Visibility.Visible;
        if (!scroll || p.ResultCell == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (p.ResultCell == null || !p.ResultCell.IsLoaded) return;
            if (p.ResultCell.TranslatePoint(new Point(0, 0), Body) is not { } at) return;
            var y = at.Y;
            double h = p.ResultCell.ActualHeight;
            if (y >= Scroll.VerticalOffset + 20 && y + Math.Min(h, Scroll.ViewportHeight * 0.6) <= Scroll.VerticalOffset + Scroll.ViewportHeight - 20) return;
            Scroll.ScrollToVerticalOffset(Math.Max(0, y - Scroll.ViewportHeight * 0.3));
        }, DispatcherPriority.Loaded);
    }

    // 다음/이전 충돌. 안 고른 충돌이 없으면 바뀐 곳 전부를 돎
    private void Go(int dir, bool fromTop = false)
    {
        var targets = _pieces.Where(p => p.Unresolved).ToList();
        if (targets.Count == 0) targets = _pieces.Where(p => p.IsChange).ToList();
        if (targets.Count == 0) return;
        int at = fromTop || _current == null ? -1 : _pieces.IndexOf(_current);
        MergePiece? next = dir > 0
            ? targets.FirstOrDefault(p => _pieces.IndexOf(p) > at) ?? targets[0]
            : targets.LastOrDefault(p => _pieces.IndexOf(p) < at) ?? targets[^1];
        SetCurrent(next, scroll: true);
    }

    // ===================== 저장 =====================

    private List<string> Compose(bool withMarkers)
    {
        var list = new List<string>();
        foreach (var p in _pieces)
        {
            if (p.Unresolved && withMarkers)
            {
                list.Add("<<<<<<< " + _sides.Ours);
                list.AddRange(p.Ours);
                list.Add("=======");
                list.AddRange(p.Theirs);
                list.Add(">>>>>>> " + _sides.Theirs);
            }
            else list.AddRange(p.Lines);
        }
        return list;
    }

    private int Left => _pieces.Count(p => p.Unresolved);

    private async Task SaveAsync(bool resolved)
    {
        if (_file == null || _change == null || _saving) return;
        var file = _file;
        _saving = true;
        SaveButton.IsEnabled = false;
        try
        {
            await _owner.Repo.SaveMergedAsync(file.Path, file.Encode(Compose(withMarkers: !resolved)), resolved);
        }
        catch (Exception ex)
        {
            if (ex is GitException ge) Main.ShowGitError("저장하지 못함", ge.Result, say: KshVoice.SayOrNull("source.couldnt", "저장하지"));
            else Main.ShowError("저장하지 못함", ex.Message, say: KshVoice.SayOrNull("source.couldnt", "저장하지"));
            return;
        }
        finally
        {
            _saving = false;
            SaveButton.IsEnabled = true;
        }
        _dirty = false;
        var name = Path.GetFileName(file.Path);
        await _owner.RefreshAsync(full: false);
        if (!resolved)
        {
            Close();
            Main.ShowToast($"{name} 저장함", KshVoice.Say("source.tip.mergeSaved"), say: KshVoice.SayOrNull("source.saved", name));
            return;
        }
        var rest = _owner.Status.Conflicted.Where(f => f.Path != file.Path).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var next = rest.FirstOrDefault(CanOpen);
        if (next != null)
        {
            Main.ShowToast($"{name} 해결함", $"다음 파일 {Path.GetFileName(next.Path)} · 남은 충돌 파일 {rest.Count}개", ToastKind.Success, say: KshVoice.SayOrNull("source.fileSolved", name));
            await OpenAsync(next);
            return;
        }
        Close();
        if (rest.Count > 0)
        {
            _owner.ShowConflict(rest[0]);
            // 원래 설명: $"남은 {rest.Count}개는 한쪽을 골라야 하는 충돌"
            Main.ShowToast($"{name} 해결함", KshVoice.Say("source.tip.leftPick", rest.Count), ToastKind.Success, say: KshVoice.SayOrNull("source.fileSolved", name));
        }
        else if (_owner.Status.State != RepoState.Clean)
            Main.ShowToast("충돌을 다 풀었음", KshVoice.Say("source.tip.solved"), ToastKind.Success, "이어가기", () => _ = _owner.ContinueOperationAsync(), say: KshVoice.SayOrNull("source.solved"));
        else Main.ShowToast("충돌을 다 풀었음", null, ToastKind.Success, say: KshVoice.SayOrNull("source.solved"));
    }

    // 저장 단추: 안 고른 충돌이 남았으면 그리로 가고, 다 골랐으면 저장
    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (Left > 0) Go(+1);
        else await SaveAsync(resolved: true);
    }

    // Ctrl+S: 남은 충돌이 있으면 표시를 남기고 저장할지 물어봄
    private async Task SaveShortcutAsync()
    {
        if (_file == null) return;
        if (Left == 0)
        {
            await SaveAsync(resolved: true);
            return;
        }
        var sheet = new Sheet($"충돌 {Left}곳을 아직 안 고름")
        {
            Message = KshVoice.Say("source.msg.partial"),
            PrimaryText = "표시 남기고 저장",
        };
        if (await Main.ShowSheetAsync(sheet)) await SaveAsync(resolved: false);
    }

    // ===================== 단추, 키 =====================

    private async void Back_Click(object? sender, RoutedEventArgs e) => await CloseAsync();

    private void Prev_Click(object? sender, RoutedEventArgs e) => Go(-1);

    private void Next_Click(object? sender, RoutedEventArgs e) => Go(+1);

    private void AllOurs_Click(object? sender, RoutedEventArgs e) => TakeAll(ours: true);

    private void AllTheirs_Click(object? sender, RoutedEventArgs e) => TakeAll(ours: false);

    private void More_Click(object? sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu!;
        menu.Items.Clear();
        void Item(string header, Action action, bool enabled = true, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Item("고른 것 되돌리기", Undo, _undo.Count > 0, "Ctrl+Z");
        Item("처음 상태로 (고른 것 모두 취소)", ResetAll, _dirty);
        menu.Items.Add(new Separator());
        Item("충돌 표시 남기고 저장", () => _ = SaveAsync(resolved: false), _file != null && Left > 0);
        Item("파일 열기 (다른 편집기)", () => { if (_change != null) Ui.OpenFile(Path.Combine(_owner.Repo.Root, _change.Path)); });
        menu.Items.Add(new Separator());
        Item("푸는 법", ShowHelp);
        menu.Placement = PlacementMode.Bottom;
        menu.Open(MoreButton);
    }

    private void ShowHelp()
    {
        var sheet = new Sheet("충돌 푸는 법") { CancelText = null, PrimaryText = "알겠음", Width = 520 };
        // v3.3.1 말투 (단축키 줄은 그대로). 원래: $"왼쪽은 {Ours} ({OursRole}), 오른쪽은 {Theirs} ({TheirsRole}), 가운데는 저장될 결과."
        //   / "빨간 곳 = 양쪽이 같은 곳을 다르게 고친 충돌. ... 가운데를 직접 고쳐도 됨." / "파란 곳 = 한쪽만 바꾼 곳이라 자동으로 받아 둠. ... 원래대로 돌아감."
        sheet.Note(KshVoice.Say("source.sheet.helpSides", _sides.Ours, _sides.OursRole, _sides.Theirs, _sides.TheirsRole), muted: false);
        sheet.Note(KshVoice.Say("source.sheet.helpRed"));
        sheet.Note(KshVoice.Say("source.sheet.helpBlue"));
        sheet.Note("F7 / Shift+F7 다음·이전 충돌 · Alt+← / Alt+→ 지금 덩어리에서 왼쪽·오른쪽 받기 · Ctrl+Z 고른 것 되돌리기 · Ctrl+S 저장");
        _ = Main.ShowSheetAsync(sheet);
    }

    // 창 단축키 (RepoView 가 열려 있을 때 넘겨줌). 처리했으면 true
    public bool HandleKey(KeyEventArgs e)
    {
        var key = e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);
        if (key == Key.Escape) { _ = CloseAsync(); return true; }
        if (key == Key.F7) { Go(shift ? -1 : +1); return true; }
        if (ctrl && key == Key.S) { _ = SaveShortcutAsync(); return true; }
        if (alt && !ctrl && key is Key.Left or Key.Right && _current != null)
        {
            Take(_current, key == Key.Left);
            return true;
        }
        if (ctrl && !shift && key == Key.Z && (Keyboard.FocusedElement is not TextBox tb || !tb.CanUndo))
        {
            Undo();
            return true;
        }
        return false;
    }

    // ===================== 스크롤 =====================

    private void Scroll_PreviewMouseWheel(object? sender, PointerWheelEventArgs e)
    {
        // 원래(WPF): Delta 120 = 한 칸, Shift 면 가로. Avalonia 는 한 칸 = 1, Mac 트랙패드는 가로(X)도 바로 옴
        e.Handled = true;
        double dx = e.Delta.X, dy = e.Delta.Y;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && dx == 0) { dx = dy; dy = 0; }
        if (dx != 0) HBar.Value = Math.Clamp(HBar.Value - dx * 72, 0, HBar.Maximum);
        if (dy != 0) Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset - dy * 3 * LineH);
    }

    private void Body_SizeChanged(object? sender, SizeChangedEventArgs e) => QueueHBar();

    private void QueueHBar()
    {
        if (_hbarQueued) return;
        _hbarQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _hbarQueued = false;
            UpdateHBar();
        }, DispatcherPriority.Background);
    }

    private void UpdateHBar()
    {
        double view = Body.ColumnDefinitions[1].ActualWidth;
        double max = _panels.Count == 0 ? 0 : _panels.Max(p => p.ContentWidth);
        double over = Math.Max(0, max - view + 8);
        HBar.Maximum = over;
        HBar.ViewportSize = Math.Max(1, view);
        HBar.IsVisible = over > 1;   // ScrollBar 는 Visibility 가 다른 뜻(스크롤 막대 보이기)이라 IsVisible
        if (HBar.Value > over) HBar.Value = over;
    }

    private void HBar_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        foreach (var p in _panels) p.Offset = e.NewValue;
    }

    // 글상자에서 커서가 보이게 (가로는 세 칸 같이, 세로는 바깥 스크롤)
    private void FollowCaret(TextBox box)
    {
        if (!box.IsFocused) return;
        Dispatcher.BeginInvoke(() =>
        {
            var r = box.GetRectFromCharacterIndex(box.CaretIndex);
            if (r == default) return;
            UpdateHBar();
            double view = Body.ColumnDefinitions[4].ActualWidth - 40;
            if (r.X > HBar.Value + view - 24) HBar.Value = Math.Min(HBar.Maximum, r.X - view + 48);
            else if (r.X < HBar.Value + 8) HBar.Value = Math.Max(0, r.X - 24);
            box.BringIntoView(new Rect(r.X, r.Y - LineH, 1, r.Height + LineH * 2));
        }, DispatcherPriority.Background);
    }

    // ===================== 점검 모드 =====================

    public int ConflictCountForTest => _pieces.Count(p => p.IsConflict);
    public int LeftForTest => Left;
    public int AutoCountForTest => _pieces.Count(p => p.IsChange && !p.IsConflict);
    public string SaveTextForTest => SaveText.Text;
    public string SidesForTest => $"{OursName.Text}|{TheirsName.Text}";
    public string ResultForTest => string.Join("\n", Compose(withMarkers: false));
    public bool IsLoadedForTest => _file != null && _pieces.Count > 0;

    public void TakeForTest(int conflict, bool ours) => Take(_pieces.Where(p => p.IsConflict).ElementAt(conflict), ours);

    public void EditForTest(int conflict, string text)
    {
        var p = _pieces.Where(p => p.IsConflict).ElementAt(conflict);
        SetCurrent(p, scroll: true);
        p.Box!.Text = text;
    }

    public void GoForTest(int conflict) => SetCurrent(_pieces.Where(p => p.IsConflict).ElementAt(conflict), scroll: true);

    public Task SaveForTest() => SaveAsync(resolved: true);

    // 결과 칸 글상자 줄 높이가 양옆 글자(20)와 같은지 (줄이 어긋나지 않는지).
    // 글상자가 원하는 높이 / 줄 수로 잼. 원래: GetRectFromCharacterIndex 로 두 줄 위치 차이
    // (글자 칸 위치는 BlockLineHeight 줄에서 실제 그려진 줄과 달라서 15, 13.3 처럼 틀리게 나옴. 캡처로는 20 으로 맞음)
    public double ResultLineHeightForTest
    {
        get
        {
            var p = _pieces.FirstOrDefault(x => x.Box != null && !x.Folded && x.Lines.Length >= 2);
            if (p?.Box == null || p.Box.LineCount <= 0) return 0;
            return p.Box.DesiredSize.Height / p.Box.LineCount;
        }
    }

    public string LineDiagForTest
    {
        get
        {
            var p = _pieces.FirstOrDefault(x => x.Box != null && !x.Folded && x.Lines.Length >= 2);
            if (p?.Box == null) return "글상자 없음";
            var b = p.Box;
            return $"줄 {b.LineCount}, 원하는 높이 {b.DesiredSize.Height}, 실제 높이 {b.Bounds.Height}, 전체 {b.ExtentHeight}";
        }
    }
}
