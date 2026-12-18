using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Threading;
using HinamizawaGit.Core;

namespace HinamizawaGit.Views;

public enum DiffMode
{
    None,
    Unstaged,    // 작업 폴더 변경 (올리기, 버리기)
    Staged,      // 스테이지된 변경 (내리기)
    Untracked,   // 새 파일 (통째로 올리기, 휴지통)
    Conflict,    // 충돌 파일 (내 것/상대 것/해결됨)
    ReadOnly,    // 커밋, 스태시 (보기만)
}

public enum DiffAction { Stage, Unstage, Discard, UseOurs, UseTheirs, MarkResolved, OpenFile, OpenMerge, ShowSummary }

public enum DiffRowKind { Line, Hunk, Notice }

// diff 목록 한 줄 (화면용)
public sealed class DiffRow
{
    public DiffRowKind RowKind { get; init; }
    public DiffLineKind Kind { get; init; }
    public string OldNo { get; init; } = "";
    public string NewNo { get; init; } = "";
    public string Sign { get; init; } = "";
    public string Text { get; init; } = "";
    public DiffHunk? Hunk { get; init; }
    public DiffLine? Line { get; init; }
    public bool IsConflictMarker { get; init; }
    // 원래(WPF): StageVisibility / UnstageVisibility / DiscardVisibility (Visibility)
    public bool ShowStage { get; init; }
    public bool ShowUnstage { get; init; }
    public bool ShowDiscard { get; init; }
    public bool IsChange => Line?.IsChange == true;
    // Mac 판: WPF DataTrigger(Kind = Added/Removed/NoNewline) 대신 class
    public bool IsAdded => RowKind == DiffRowKind.Line && Kind == DiffLineKind.Added;
    public bool IsRemoved => RowKind == DiffRowKind.Line && Kind == DiffLineKind.Removed;
    public bool IsNoNewline => RowKind == DiffRowKind.Line && Kind == DiffLineKind.NoNewline;
}

// 원래(WPF): DataTemplateSelector. Avalonia 는 IDataTemplate 하나로 (Match + Build)
public sealed class DiffTemplateSelector : Avalonia.Controls.Templates.IDataTemplate
{
    public Avalonia.Controls.Templates.IDataTemplate? Line { get; set; }
    public Avalonia.Controls.Templates.IDataTemplate? Hunk { get; set; }
    public Avalonia.Controls.Templates.IDataTemplate? Notice { get; set; }

    public bool Match(object? data) => data is DiffRow;

    public Control? Build(object? param) => param is DiffRow r
        ? (r.RowKind switch { DiffRowKind.Hunk => Hunk, DiffRowKind.Notice => Notice, _ => Line })?.Build(param)
        : null;
}

public partial class DiffView : UserControl
{
    // 버튼을 누르면 (hunk = null 이면 파일 통째로, lines = null 이면 덩어리 통째로)
    public Func<DiffAction, DiffHunk?, ISet<DiffLine>?, Task>? OnAction { get; set; }

    public FileDiff? Diff { get; private set; }
    public DiffMode Mode { get; private set; }
    public string? ShownPath => Diff?.Path;
    private bool _busy;

    public DiffView()
    {
        InitializeComponent();
    }

    public void Clear(string? emptyText = null)
    {
        Diff = null;
        Mode = DiffMode.None;
        Lines.ItemsSource = null;
        Header.Visibility = Visibility.Collapsed;
        SelectionBar.Visibility = Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        EmptyText.Text = emptyText ?? KshVoice.Say("source.hint.diff");   // 원래: "파일을 고르면 바뀐 내용이 보임"
    }

    // 같은 파일을 다시 보여줄 때(자동 새로고침)는 스크롤 위치를 그대로 둠
    public void Show(FileDiff diff, DiffMode mode, string? title = null)
    {
        bool same = Diff != null && Diff.Path == diff.Path && Mode == mode;
        double v = 0, h = 0;
        var sv = FindScroll();
        if (same && sv != null) { v = sv.VerticalOffset; h = sv.HorizontalOffset; }

        Diff = diff;
        Mode = mode;
        Empty.Visibility = Visibility.Collapsed;
        Header.Visibility = Visibility.Visible;
        // 파일 이름을 앞에 크게, 폴더는 뒤에 흐리게 (좁으면 폴더부터 잘림)
        var full = title ?? (diff.IsRename ? $"{diff.OldPath} → {diff.Path}" : diff.Path);
        PathText.Inlines.Clear();
        int slash = diff.Path.LastIndexOf('/');
        if (title == null && !diff.IsRename && slash > 0)
        {
            PathText.Inlines.Add(new Run(diff.Path[(slash + 1)..]));
            var folder = new Run("   " + diff.Path[..slash]) { FontSize = 11, FontWeight = FontWeights.Normal };
            folder.SetResourceReference(TextElement.ForegroundProperty, "WaitingBrush");
            PathText.Inlines.Add(folder);
        }
        else PathText.Inlines.Add(new Run(full));
        PathText.ToolTip = full;

        int added = diff.Added, removed = diff.Removed;
        AddedRun.Text = added > 0 || removed > 0 ? $"+{added}" : "";
        RemovedRun.Text = added > 0 || removed > 0 ? $"  −{removed}" : "";
        var info = new List<string>();
        if (mode == DiffMode.Untracked) info.Add("새 파일");
        else if (diff.IsNewFile) info.Add("추가된 파일");
        if (diff.IsDeleted) info.Add("삭제된 파일");
        if (diff.IsBinary) info.Add("바이너리");
        if (diff.ModeChange != null) info.Add("권한 " + diff.ModeChange);
        if (diff.EncodingName != "UTF-8") info.Add(diff.EncodingName);
        if (mode == DiffMode.Conflict) info.Add("충돌 표시 그대로 · <<<<<<< 내 쪽 ======= 받는 쪽 >>>>>>>");
        InfoRun.Text = (added > 0 || removed > 0) && info.Count > 0 ? "  ·  " + string.Join(" · ", info) : string.Join(" · ", info);

        BuildFileButtons();
        Lines.ItemsSource = BuildRows(diff, mode);
        SelectionBar.Visibility = Visibility.Collapsed;

        if (same && sv != null)
            Dispatcher.BeginInvoke(() => { sv.ScrollToVerticalOffset(v); sv.ScrollToHorizontalOffset(h); }, DispatcherPriority.Loaded);
        else
            Dispatcher.BeginInvoke(() => FindScroll()?.ScrollToHome(), DispatcherPriority.Loaded);
    }

    private List<DiffRow> BuildRows(FileDiff diff, DiffMode mode)
    {
        var rows = new List<DiffRow>();
        if (diff.IsBinary)
        {
            rows.Add(new DiffRow { RowKind = DiffRowKind.Notice, Text = KshVoice.Say("source.hint.binary") });   // 원래: "바이너리 파일이라 내용을 비교해서 보여줄 수 없음"
            return rows;
        }
        if (diff.Hunks.Count == 0)
        {
            rows.Add(new DiffRow
            {
                RowKind = DiffRowKind.Notice,
                Text = diff.ModeChange != null ? "내용은 같고 파일 권한만 바뀜" : diff.IsRename ? "내용은 같고 이름만 바뀜" : KshVoice.Say("source.hint.noContent"),   // 원래: "보여줄 변경 내용이 없음 (빈 파일이거나 줄바꿈만 바뀜)"
            });
            return rows;
        }

        bool partial = diff.CanPartial;
        foreach (var hunk in diff.Hunks)
        {
            if (mode != DiffMode.Conflict && mode != DiffMode.Untracked)
            {
                var header = hunk.Header;
                rows.Add(new DiffRow
                {
                    RowKind = DiffRowKind.Hunk, Hunk = hunk, Text = header,
                    ShowStage = partial && mode == DiffMode.Unstaged,
                    ShowUnstage = partial && mode == DiffMode.Staged,
                    ShowDiscard = partial && mode == DiffMode.Unstaged,
                });
            }
            foreach (var line in hunk.Lines)
            {
                rows.Add(new DiffRow
                {
                    RowKind = DiffRowKind.Line, Kind = line.Kind, Hunk = hunk, Line = line,
                    OldNo = mode == DiffMode.Conflict ? "" : line.OldNo?.ToString() ?? "",
                    NewNo = line.NewNo?.ToString() ?? "",
                    Sign = line.Kind switch { DiffLineKind.Added => "+", DiffLineKind.Removed => "−", _ => "" },
                    Text = line.Text.Replace("\t", "    "),
                    IsConflictMarker = mode == DiffMode.Conflict && IsMarker(line.Text),
                });
            }
        }
        if (diff.Truncated)
            rows.Add(new DiffRow { RowKind = DiffRowKind.Notice, Text = KshVoice.Say("source.hint.tooLong", DiffParser.MaxLines.ToString("N0")) });   // 원래: $"너무 길어서 앞부분 {N:N0}줄만 보여줌. 이 파일은 통째로만 올리고 내릴 수 있음"
        return rows;
    }

    private static bool IsMarker(string text)
        => text.StartsWith("<<<<<<<") || text.StartsWith(">>>>>>>") || text == "=======" || text.StartsWith("=======") || text.StartsWith("|||||||");

    // 머리 오른쪽 파일 단위 버튼
    private void BuildFileButtons()
    {
        FileButtons.Children.Clear();
        void Add(string text, DiffAction action, bool primary = false)
        {
            var b = new Button { Content = text, Height = 28, FontSize = 12, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(6, 0, 0, 0) };
            b.Theme = KshUi.Theme(primary ? "PrimaryButton" : "SecondaryButton");
            b.Click += async (_, _) => await Do(action, null, null);
            FileButtons.Children.Add(b);
        }
        switch (Mode)
        {
            case DiffMode.Unstaged:
                Add("변경 버리기", DiffAction.Discard);
                Add("파일 올리기", DiffAction.Stage, true);
                break;
            case DiffMode.Untracked:
                Add("휴지통으로", DiffAction.Discard);
                Add("파일 올리기", DiffAction.Stage, true);
                break;
            case DiffMode.Staged:
                Add("파일 내리기", DiffAction.Unstage, true);
                break;
            case DiffMode.Conflict:
                // 원래: [편집기로 열기] [내 것으로] [상대 것으로] [해결됨으로 표시] -> 한쪽 고르기는 요약 카드로, 여기선 3단 화면으로 가는 길만
                Add("요약으로", DiffAction.ShowSummary);
                Add("충돌 풀기", DiffAction.OpenMerge, true);
                break;
        }
    }

    private async Task Do(DiffAction action, DiffHunk? hunk, ISet<DiffLine>? lines)
    {
        if (_busy || OnAction == null) return;
        _busy = true;
        try { await OnAction(action, hunk, lines); }
        finally { _busy = false; }
    }

    private static DiffRow? RowOf(object sender) => (sender as FrameworkElement)?.Tag as DiffRow;

    private async void StageHunk_Click(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { Hunk: { } h }) await Do(DiffAction.Stage, h, null);
    }

    private async void UnstageHunk_Click(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { Hunk: { } h }) await Do(DiffAction.Unstage, h, null);
    }

    private async void DiscardHunk_Click(object? sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { Hunk: { } h }) await Do(DiffAction.Discard, h, null);
    }

    // ---------- 줄 고르기 ----------

    public List<DiffRow> SelectedChangeRows => Lines.SelectedItems.OfType<DiffRow>().Where(r => r.IsChange).ToList();

    private void Lines_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 덩어리 머리줄/안내 줄은 고르지 않음
        foreach (var r in e.AddedItems.OfType<DiffRow>().Where(r => r.RowKind != DiffRowKind.Line).ToList())
            Lines.SelectedItems.Remove(r);

        var picked = SelectedChangeRows;
        bool can = Diff?.CanPartial == true && (Mode == DiffMode.Unstaged || Mode == DiffMode.Staged);
        if (!can || picked.Count == 0)
        {
            SelectionBar.Visibility = Visibility.Collapsed;
            return;
        }
        SelectionText.Text = $"바뀐 줄 {picked.Count}개 선택";
        StageLinesButton.Visibility = Mode == DiffMode.Unstaged ? Visibility.Visible : Visibility.Collapsed;
        DiscardLinesButton.Visibility = Mode == DiffMode.Unstaged ? Visibility.Visible : Visibility.Collapsed;
        UnstageLinesButton.Visibility = Mode == DiffMode.Staged ? Visibility.Visible : Visibility.Collapsed;
        SelectionBar.Visibility = Visibility.Visible;
    }

    private void Lines_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Lines.SelectedItems.Count > 0)
        {
            Lines.UnselectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var text = string.Join("\n", Lines.SelectedItems.OfType<DiffRow>().Where(r => r.RowKind == DiffRowKind.Line)
                .OrderBy(r => Lines.Items.IndexOf(r)).Select(r => r.Line!.Text));
            try { Clipboard.SetText(text); } catch { }
            e.Handled = true;
        }
    }

    // 고른 줄을 덩어리별로 묶어서 아래 덩어리부터 처리 (위쪽 줄 번호가 안 밀리게)
    private async Task DoLines(DiffAction action)
    {
        var groups = SelectedChangeRows.GroupBy(r => r.Hunk!).OrderByDescending(g => g.Key.OldStart).ToList();
        if (groups.Count == 0) return;
        if (_busy || OnAction == null) return;
        _busy = true;
        try
        {
            foreach (var g in groups)
                await OnAction(action, g.Key, new HashSet<DiffLine>(g.Select(r => r.Line!)));
        }
        finally { _busy = false; }
    }

    private async void StageLines_Click(object? sender, RoutedEventArgs e) => await DoLines(DiffAction.Stage);
    private async void UnstageLines_Click(object? sender, RoutedEventArgs e) => await DoLines(DiffAction.Unstage);
    private async void DiscardLines_Click(object? sender, RoutedEventArgs e) => await DoLines(DiffAction.Discard);

    // 점검 모드용
    public void SelectRowsForTest(Func<DiffRow, bool> pick)
    {
        Lines.SelectedItems.Clear();
        foreach (var r in Lines.Items.OfType<DiffRow>().Where(pick)) Lines.SelectedItems.Add(r);
    }

    public Task StageSelectedForTest() => DoLines(DiffAction.Stage);
    public bool IsSelectionBarShown => SelectionBar.Visibility == Visibility.Visible;
    public int RowCount => Lines.Items.Count;

    private ScrollViewer? FindScroll()
    {
        return FindChild<ScrollViewer>(Lines);
    }

    private static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(d);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            var found = FindChild<T>(c);
            if (found != null) return found;
        }
        return null;
    }
}
