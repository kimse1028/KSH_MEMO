using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 파일 목록 한 줄 (화면용)
public sealed class FileRow
{
    public required FileChange Change { get; init; }
    public string FileName => Change.FileName;
    public string FolderSuffix => Change.Folder.Length > 0 ? "   " + Change.Folder : "";
    public string Letter => Change.Letter;
    public string Tip => Change.OldPath != null ? $"{Change.OldPath} → {Change.Path}\n{Change.KindText}" : $"{Change.Path}\n{Change.KindText}";
    public string ToggleGlyph => Change.Kind == ChangeKind.Conflicted ? "" : Change.Staged ? "" : "";
    public string ToggleTip => Change.Kind == ChangeKind.Conflicted ? "해결됨으로 표시" : Change.Staged ? "내리기 (Stage에서 빼기)" : "올리기 (Stage에 넣기)";
    public string Key => (Change.Staged ? "S:" : Change.Kind == ChangeKind.Conflicted ? "C:" : "U:") + Change.Path;
    // Mac 판(Avalonia): WPF DataTrigger(Letter = M/A/?/D/R/!) 대신 글자 색 class 를 켜는 값
    public bool IsModified => Letter == "M";
    public bool IsAdded => Letter is "A" or "?";
    public bool IsDeleted => Letter == "D";
    public bool IsRenamed => Letter == "R";
    public bool IsConflict => Letter == "!";
}

public partial class ChangesView : UserControl
{
    private RepoView _owner = null!;
    private ListBox? _focusList;          // 마지막으로 누른 목록 (diff 는 여기서 고른 파일)
    private string? _amendLoaded;         // "마지막 커밋 고치기"로 불러온 메시지 (끄면 다시 비우려고)
    private bool _updating;
    private ConflictSides? _sides;        // 충돌 양쪽 이름 (병합/리베이스마다 다름)
    private bool _raw;                    // 충돌 파일을 요약 카드 말고 <<<<<<< 표시 그대로 봄
    private string? _cardKey;             // 지금 그려 둔 요약 카드 (새로 읽기마다 다시 안 그리게)

    private bool _unborn;

    public ChangesView()
    {
        InitializeComponent();
        // v3.2 캐릭터 말투: 바뀐 파일 없을 때 한 줄 (설정에서 말투·캐릭터를 바꾸면 바로)
        Loaded += (_, _) => { KshVoice.Changed -= ShowCleanText; KshVoice.Changed += ShowCleanText; ShowCleanText(); };
        Unloaded += (_, _) => KshVoice.Changed -= ShowCleanText;
        PushCheck.IsChecked = AppSettings.Current.PushAfterCommit;
        LeftPane.SizeChanged += (_, _) => FitDescription();
        Diff.OnAction = OnDiffAction;
    }

    public void Attach(RepoView owner) => _owner = owner;

    // 원래: CleanSub.Text = s.IsUnborn ? "아직 Commit이 없음. 파일을 만들면 여기 보임" : "작업 폴더가 마지막 Commit과 같음";
    private void ShowCleanText()
    {
        CleanSub.Text = _unborn ? "아직 Commit이 없음. 파일을 만들면 여기 보임" : KshVoice.Say("source.clean");
        StagedEmpty.Text = KshVoice.Say("source.hint.stagedEmpty");   // v3.3. 원래: XAML 의 "Commit할 파일을 아래에서 올리기 (+)"
    }

    public string CleanTextForTest => CleanSub.Text;

    private GitRepo Repo => _owner.Repo;
    private RepoStatus Status => _owner.Status;

    // ===================== 목록 그리기 =====================

    public async Task UpdateAsync()
    {
        var s = Status;
        _updating = true;
        try
        {
            Fill(ConflictList, s.Conflicted);
            Fill(StagedList, s.Staged);
            Fill(UnstagedList, s.Unstaged);
        }
        finally { _updating = false; }

        ConflictHeader.Visibility = ConflictList.Visibility = s.Conflicted.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConflictCount.Text = $"  {s.Conflicted.Count}";
        StagedCount.Text = s.Staged.Count > 0 ? $"  {s.Staged.Count}" : "";
        UnstagedCount.Text = s.Unstaged.Count > 0 ? $"  {s.Unstaged.Count}" : "";
        UnstageAllButton.Visibility = s.Staged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StageAllButton.Visibility = s.Unstaged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StagedEmpty.Visibility = s.Staged.Count == 0 && s.Unstaged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CleanState.Visibility = s.IsClean ? Visibility.Visible : Visibility.Collapsed;
        _unborn = s.IsUnborn;
        ShowCleanText();

        if (s.Conflicted.Count > 0)
        {
            try { _sides = await Repo.GetConflictSidesAsync(s); }
            catch { _sides = null; }
        }
        else
        {
            _sides = null;
            _cardKey = null;
        }

        if (s.State == RepoState.Merging && SummaryBox.Text.Length == 0 && DescriptionBox.Text.Length == 0)
        {
            var msg = Repo.ReadMergeMessage();
            if (!string.IsNullOrEmpty(msg)) SetMessage(msg);
        }
        UpdateCommitButton();
        await ShowSelectedDiffAsync();
    }

    // 목록을 새로 채우되, 고른 파일은 그대로 고른 상태로
    private static void Fill(ListBox list, List<FileChange> files)
    {
        var selected = list.SelectedItems.OfType<FileRow>().Select(r => r.Key).ToHashSet();
        var rows = files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Select(f => new FileRow { Change = f }).ToList();
        var current = list.ItemsSource as List<FileRow>;
        if (current != null && current.Select(r => r.Key + r.Letter).SequenceEqual(rows.Select(r => r.Key + r.Letter))) return;   // 그대로면 안 건드림 (깜빡임 없음)
        list.ItemsSource = rows;
        foreach (var r in rows.Where(r => selected.Contains(r.Key))) list.SelectedItems.Add(r);
    }

    private FileRow? FocusedRow
    {
        get
        {
            foreach (var list in new[] { _focusList, ConflictList, UnstagedList, StagedList })
                if (list?.SelectedItem is FileRow r) return r;
            return null;
        }
    }

    private async Task ShowSelectedDiffAsync()
    {
        var row = FocusedRow;
        if (row == null)
        {
            HideCard();
            Diff.Clear(Status.IsClean ? KshVoice.Say("source.hint.noChanges") : null);   // v3.3.1. 원래: Status.IsClean ? "바뀐 파일이 없음" : "파일을 고르면 바뀐 내용이 보임" (null 이면 source.hint.diff)
            return;
        }
        if (row.Change.Kind == ChangeKind.Conflicted && !_raw)
        {
            await ShowCardAsync(row.Change);
            return;
        }
        HideCard();
        try
        {
            var diff = await Repo.GetWorkingDiffAsync(row.Change);
            if (FocusedRow?.Key != row.Key) return;   // 그사이 다른 파일을 고름
            if (diff == null) { Diff.Clear(); return; }
            var mode = row.Change.Kind switch
            {
                ChangeKind.Conflicted => DiffMode.Conflict,
                ChangeKind.Untracked => DiffMode.Untracked,
                _ => row.Change.Staged ? DiffMode.Staged : DiffMode.Unstaged,
            };
            Diff.Show(diff, mode);
        }
        catch (Exception ex)
        {
            Diff.Clear(KshVoice.Say("source.err.read", "diff 를") + "\n" + (ex is GitException ge ? Ui.Explain(ge.Result.Message) : ex.Message));   // 원래: "diff 를 읽지 못함: " + 메시지
        }
    }

    private async void List_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        var list = (ListBox)sender;
        if (e.AddedItems.Count > 0)
        {
            _focusList = list;
            _raw = false;
            // 한 번에 한 목록에서만 고름
            _updating = true;
            foreach (var other in new[] { ConflictList, StagedList, UnstagedList }.Where(l => l != list)) other.UnselectAll();
            _updating = false;
        }
        await ShowSelectedDiffAsync();
    }

    // ===================== 올리기 / 내리기 / 버리기 =====================

    private List<FileRow> RowsFor(FileRow row)
    {
        // 누른 줄이 여러 개 고른 것 중 하나면 고른 것 전부
        foreach (var list in new[] { ConflictList, StagedList, UnstagedList })
        {
            var selected = list.SelectedItems.OfType<FileRow>().ToList();
            if (selected.Any(r => r.Key == row.Key)) return selected;
        }
        return new List<FileRow> { row };
    }

    private async void Toggle_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is FileRow row) await ToggleAsync(RowsFor(row));
    }

    private async void List_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        if (e.Source is DependencyObject d && ItemsControl.ContainerFromElement((ListBox)sender, d) is ListBoxItem { DataContext: FileRow row })
        {
            // 충돌 파일 두 번 누르기 = 충돌 풀기 (원래: 해결됨 표시. 표시가 남은 채로 해결되는 일이 많아서 바꿈)
            if (row.Change.Kind == ChangeKind.Conflicted) await _owner.OpenMergeAsync(row.Change);
            else await ToggleAsync(new List<FileRow> { row });
        }
    }

    private async void List_KeyDown(object? sender, KeyEventArgs e)
    {
        var rows = ((ListBox)sender).SelectedItems.OfType<FileRow>().ToList();
        if (rows.Count == 0) return;
        if (e.Key == Key.Enter && rows[0].Change.Kind == ChangeKind.Conflicted)
        {
            e.Handled = true;
            await _owner.OpenMergeAsync(rows[0].Change);
        }
        else if (e.Key is Key.Space or Key.Enter)
        {
            e.Handled = true;
            await ToggleAsync(rows);
        }
        else if (e.Key == Key.Delete && !rows[0].Change.Staged)
        {
            e.Handled = true;
            await DiscardAsync(rows.Select(r => r.Change).ToList());
        }
    }

    public async Task ToggleAsync(List<FileRow> rows)
    {
        if (rows.Count == 0) return;
        var first = rows[0].Change;
        if (first.Kind == ChangeKind.Conflicted)
        {
            if (!await ConfirmResolvedAsync(rows.Select(r => r.Change).ToList())) return;
            foreach (var r in rows) await _owner.RunAsync("해결됨 표시", () => Repo.MarkResolvedAsync(r.Change), refresh: false);
            await _owner.RefreshAsync(full: false);
        }
        else if (first.Staged)
            await _owner.RunAsync("내리기", () => Repo.UnstageAsync(rows.Select(r => r.Change), Status.IsUnborn), full: false);
        else
            await _owner.RunAsync("올리기", () => Repo.StageAsync(rows.Select(r => r.Change.Path)), full: false);
    }

    private async void StageAll_Click(object? sender, RoutedEventArgs e) => await StageAllAsync();

    public Task StageAllAsync() => _owner.RunAsync("모두 올리기", () => Repo.StageAllAsync(), full: false);

    private async void UnstageAll_Click(object? sender, RoutedEventArgs e)
        => await _owner.RunAsync("모두 내리기", () => Repo.UnstageAllAsync(Status.IsUnborn), full: false);

    public async Task DiscardAsync(List<FileChange> files)
    {
        files = files.Where(f => !f.Staged && f.Kind != ChangeKind.Conflicted).ToList();
        if (files.Count == 0) return;
        int untracked = files.Count(f => f.Kind == ChangeKind.Untracked);
        var what = files.Count == 1 ? files[0].FileName : $"파일 {files.Count}개";
        var sheet = new Sheet(KshVoice.Say("source.ask.discard", what))
        {
            Message = KshVoice.Say("source.msg.discard")
                      + (untracked > 0 ? "\n" + KshVoice.Say("source.msg.discardNew", untracked) : ""),   // 원래 덧붙임: $"\n새 파일 {untracked}개는 휴지통으로 감."
            PrimaryText = "버리기",
            Danger = true,
        };
        if (!await MainWindow.Current.ShowSheetAsync(sheet)) return;
        try
        {
            await Repo.DiscardAsync(files);
        }
        catch (GitException ex)
        {
            MainWindow.Current.ShowGitError("버리지 못함", ex.Result, say: KshVoice.SayOrNull("source.couldnt", "버리지"));
        }
        await _owner.RefreshAsync(full: false);
    }

    // diff 쪽 버튼 (파일/덩어리/줄)
    private async Task OnDiffAction(DiffAction action, DiffHunk? hunk, ISet<DiffLine>? lines)
    {
        var row = FocusedRow;
        var diff = Diff.Diff;
        if (row == null || diff == null) return;
        var file = row.Change;
        try
        {
            switch (action)
            {
                case DiffAction.OpenFile:
                    Ui.OpenFile(Path.Combine(Repo.Root, file.Path));
                    return;
                case DiffAction.UseOurs:
                case DiffAction.UseTheirs:
                    await Repo.ResolveWithAsync(file, action == DiffAction.UseOurs ? ConflictSide.Ours : ConflictSide.Theirs);
                    break;
                case DiffAction.MarkResolved:
                    if (!await ConfirmResolvedAsync(new List<FileChange> { file })) return;
                    await Repo.MarkResolvedAsync(file);
                    break;
                case DiffAction.OpenMerge:
                    await _owner.OpenMergeAsync(file);
                    return;
                case DiffAction.ShowSummary:
                    _raw = false;
                    await ShowSelectedDiffAsync();
                    return;
                case DiffAction.Stage when hunk == null:
                    await _owner.RunAsync("올리기", () => Repo.StageAsync(new[] { file.Path }), refresh: false);
                    break;
                case DiffAction.Unstage when hunk == null:
                    await _owner.RunAsync("내리기", () => Repo.UnstageAsync(new[] { file }, Status.IsUnborn), refresh: false);
                    break;
                case DiffAction.Discard when hunk == null:
                    await DiscardAsync(new List<FileChange> { file });
                    return;
                default:
                {
                    // 덩어리/줄: 패치를 만들어 git apply
                    bool reverse = action != DiffAction.Stage;
                    bool cached = action != DiffAction.Discard;
                    var patch = PatchBuilder.Build(diff, hunk!, lines, reverse);
                    if (patch == null) return;
                    if (action == DiffAction.Discard && lines == null)
                    {
                        var ok = await MainWindow.Current.ShowSheetAsync(new Sheet(KshVoice.Say("source.ask.discardHunk"))
                        {
                            Message = KshVoice.Say("source.msg.discardHunk"), PrimaryText = "버리기", Danger = true,
                        });
                        if (!ok) return;
                    }
                    await Repo.ApplyPatchAsync(patch, cached, reverse);
                    break;
                }
            }
        }
        catch (GitException ex)
        {
            MainWindow.Current.ShowGitError("적용하지 못함", ex.Result, say: KshVoice.SayOrNull("source.couldnt", "적용하지"));
        }
        await _owner.RefreshAsync(full: false);
    }

    // ===================== 오른쪽 클릭 메뉴 =====================

    private void List_ContextMenuOpening(object? sender, ContextRequestedEventArgs e)
    {
        var list = (ListBox)sender;
        var menu = list.ContextMenu!;
        menu.Items.Clear();
        var rows = list.SelectedItems.OfType<FileRow>().ToList();
        if (rows.Count == 0)
        {
            e.Handled = true;
            return;
        }
        var first = rows[0].Change;
        var full = Path.Combine(Repo.Root, first.Path);
        void Item(string header, Action action, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }

        if (first.Kind == ChangeKind.Conflicted)
        {
            // 원래: 내 것으로 (ours) / 상대 것으로 (theirs) -> 브랜치 이름으로 (리베이스면 ours/theirs 뜻이 뒤바뀌어서 헷갈림)
            if (rows.Count == 1 && MergeView.CanOpen(first)) Item("충돌 풀기 (3단 화면)", () => _ = _owner.OpenMergeAsync(first), "Enter");
            Item($"{_sides?.Ours ?? "내"} 쪽 그대로", () => _ = ResolveAsync(rows, ConflictSide.Ours));
            Item($"{_sides?.Theirs ?? "받는"} 쪽 그대로", () => _ = ResolveAsync(rows, ConflictSide.Theirs));
            Item("해결됨으로 표시", () => _ = ToggleAsync(rows), "Space");
        }
        else if (first.Staged) Item(rows.Count > 1 ? $"내리기 ({rows.Count}개)" : "내리기", () => _ = ToggleAsync(rows), "Space");
        else
        {
            Item(rows.Count > 1 ? $"올리기 ({rows.Count}개)" : "올리기", () => _ = ToggleAsync(rows), "Space");
            Item("변경 버리기…", () => _ = DiscardAsync(rows.Select(r => r.Change).ToList()), "Del");
        }
        menu.Items.Add(new Separator());
        Item("파일 열기", () => Ui.OpenFile(full));
        Item("탐색기에서 보기", () => Ui.RevealFile(full));
        Item("경로 복사", () => { try { Clipboard.SetText(string.Join("\n", rows.Select(r => r.Change.Path))); } catch { } });
        if (first.Kind == ChangeKind.Untracked)
        {
            menu.Items.Add(new Separator());
            Item("무시하기 (.gitignore 에 추가)", () => _ = IgnoreAsync(rows.Select(r => r.Change.Path).ToList()));
            var ext = Path.GetExtension(first.Path);
            if (ext.Length > 0) Item($"*{ext} 전부 무시하기", () => _ = IgnoreAsync(new List<string> { "*" + ext }));
        }
    }

    private async Task ResolveAsync(List<FileRow> rows, ConflictSide side)
    {
        if (!await ConfirmSideAsync(rows.Select(r => r.Change).ToList(), side)) return;
        foreach (var r in rows) await _owner.RunAsync("충돌 해결", () => Repo.ResolveWithAsync(r.Change, side), refresh: false);
        await _owner.RefreshAsync(full: false);
    }

    // ===================== 충돌 요약 카드 =====================

    public void SelectConflict(string path)
    {
        if (ConflictList.ItemsSource is not List<FileRow> rows || rows.FirstOrDefault(r => r.Change.Path == path) is not { } row) return;
        _focusList = ConflictList;
        _raw = false;
        if (ConflictList.SelectedItem == row) _ = ShowSelectedDiffAsync();
        else
        {
            ConflictList.UnselectAll();
            ConflictList.SelectedItem = row;
        }
        ConflictList.ScrollIntoView(row);
    }

    private void HideCard()
    {
        ConflictCard.Visibility = Visibility.Collapsed;
        Diff.Visibility = Visibility.Visible;
        _cardKey = null;
    }

    private static bool DeletedOn(FileChange f, bool ours) => ours
        ? f.Conflict is ConflictKind.DeletedByUs or ConflictKind.BothDeleted or ConflictKind.AddedByThem
        : f.Conflict is ConflictKind.DeletedByThem or ConflictKind.BothDeleted or ConflictKind.AddedByUs;

    private async Task ShowCardAsync(FileChange f)
    {
        Diff.Visibility = Visibility.Hidden;
        ConflictCard.Visibility = Visibility.Visible;
        var sides = _sides ?? new ConflictSides("내", "", "받는", "");
        var key = $"{f.Path}|{f.Conflict}|{Status.State}|{sides}";
        if (_cardKey == key) return;
        _cardKey = key;

        ConflictFile? cf = null;
        if (MergeView.CanOpen(f))
        {
            try { cf = await Repo.LoadConflictAsync(f); }
            catch { cf = null; }
            if (_cardKey != key) return;
        }
        CardPanel.Children.Clear();

        TextBlock Text(string text, double size, string brush, double top = 0, bool bold = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), LineHeight = size + 6 };
            if (bold) t.FontWeight = FontWeights.SemiBold;
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            CardPanel.Children.Add(t);
            return t;
        }

        // 제목: 파일 이름 + 폴더
        var title = Text(f.FileName, 20, "TextBrush", bold: true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.ToolTip = f.Path;
        if (f.Folder.Length > 0) Text(f.Folder, 12, "WaitingBrush", 2);

        string o = sides.Ours, t = sides.Theirs;
        // v3.3.1 말투. 원래: "양쪽에서 같은 이름의 파일을 따로 만들었음" / $"{o} 쪽에서는 지웠고, {t} 쪽에서는 고쳤음" / $"{o} 쪽에서는 고쳤고, {t} 쪽에서는 지웠음"
        //   / $"{o|t} 쪽에만 있는 파일 (다른 쪽에서 이름을 바꾸거나 지움)" / "양쪽에서 지웠음 (이름을 서로 다르게 바꿨을 수 있음)" / "양쪽에서 같은 곳을 다르게 고쳤음"
        Text(f.Conflict switch
        {
            ConflictKind.BothAdded => KshVoice.Say("source.kind.bothAdded"),
            ConflictKind.DeletedByUs => KshVoice.Say("source.kind.deletedByUs", o, t),
            ConflictKind.DeletedByThem => KshVoice.Say("source.kind.deletedByThem", o, t),
            ConflictKind.AddedByUs => KshVoice.Say("source.kind.onlyOne", o),
            ConflictKind.AddedByThem => KshVoice.Say("source.kind.onlyOne", t),
            ConflictKind.BothDeleted => KshVoice.Say("source.kind.bothDeleted"),
            _ => KshVoice.Say("source.kind.bothModified"),
        }, 13, "SecondaryBrush", 14);
        if (cf != null)
        {
            // v3.3.1 말투 (원래 글자는 source.hint.conflictBinary / conflictLarge / conflictNoLines 의 plain)
            string counts = cf.IsBinary ? KshVoice.Say("source.hint.conflictBinary")
                : cf.TooLarge ? KshVoice.Say("source.hint.conflictLarge")
                : cf.ConflictCount == 0 ? KshVoice.Say("source.hint.conflictNoLines")
                : $"충돌 {cf.ConflictCount}곳" + (cf.AutoCount > 0 ? $" · 자동으로 합칠 곳 {cf.AutoCount}곳" : "");
            Text(counts, 12, cf.CanMerge && cf.ConflictCount > 0 ? "HoldTextBrush" : "MutedBrush", 4);
        }

        // 양쪽 (왼쪽 = ours, 오른쪽 = theirs)
        Border SideBox(bool ours)
        {
            var stack = new StackPanel();
            var name = new TextBlock { Text = ours ? o : t, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var role = new TextBlock { Text = ours ? sides.OursRole : sides.TheirsRole, FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            role.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var detail = new TextBlock
            {
                Text = DeletedOn(f, ours) ? "파일을 지움" : cf is { CanMerge: true } ? $"{cf.ChangedLines(ours)}줄 바꿈" : "고침",
                FontSize = 11.5, Margin = new Thickness(0, 8, 0, 0),
            };
            detail.SetResourceReference(TextBlock.ForegroundProperty, DeletedOn(f, ours) ? "HoldTextBrush" : "SecondaryBrush");
            stack.Children.Add(name);
            stack.Children.Add(role);
            stack.Children.Add(detail);
            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 14, 12), Child = stack, ToolTip = $"{name.Text} · {role.Text}" };
            box.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
            return box;
        }
        var pair = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        var left = SideBox(true);
        var right = SideBox(false);
        Grid.SetColumn(right, 2);
        pair.Children.Add(left);
        pair.Children.Add(right);
        CardPanel.Children.Add(pair);

        // 주 버튼: 충돌 풀기
        if (cf is { CanMerge: true })
        {
            var open = new Button { Content = "충돌 풀기", Height = 38, Margin = new Thickness(0, 20, 0, 0), ToolTip = $"왼쪽 {o} · 가운데 결과 · 오른쪽 {t} (Enter)" };
            open.Theme = KshUi.Theme("PrimaryButton");
            open.Click += async (_, _) => await _owner.OpenMergeAsync(f);
            CardPanel.Children.Add(open);
        }

        // 단추 글자: 이름이 길면 이름만 … 으로 줄임
        static DockPanel PickLabel(string name, string tail)
        {
            var dock = new DockPanel();
            var end = new TextBlock { Text = tail };
            DockPanel.SetDock(end, Dock.Right);
            dock.Children.Add(end);
            dock.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
            return dock;
        }

        // 한쪽 그대로
        var picks = new Grid { Margin = new Thickness(0, cf is { CanMerge: true } ? 8 : 20, 0, 0) };
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        picks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        picks.ColumnDefinitions.Add(new ColumnDefinition());
        Button Pick(bool ours)
        {
            var who = ours ? o : t;
            // 원래: 글자 한 줄 $"{who} 쪽 그대로" (브랜치 이름이 길면 "그대로"가 잘림) -> 이름만 줄이고 뒷말은 남김
            var b = new Button { Content = PickLabel(who, DeletedOn(f, ours) ? " 쪽처럼 지우기" : " 쪽 그대로"), Height = 34 };
            b.Theme = KshUi.Theme("SecondaryButton");
            b.ToolTip = DeletedOn(f, ours) ? $"{who} 쪽처럼 이 파일을 지움" : $"파일 전체를 {who} 쪽 내용으로 (다른 쪽에서 바꾼 건 안 들어감)";
            b.Click += async (_, _) =>
            {
                var row = (ConflictList.ItemsSource as List<FileRow>)?.FirstOrDefault(r => r.Change.Path == f.Path);
                if (row != null) await ResolveAsync(new List<FileRow> { row }, ours ? ConflictSide.Ours : ConflictSide.Theirs);
            };
            return b;
        }
        var pickRight = Pick(false);
        Grid.SetColumn(pickRight, 2);
        picks.Children.Add(Pick(true));
        picks.Children.Add(pickRight);
        CardPanel.Children.Add(picks);

        // 글자 버튼: 표시 그대로 보기 · 다른 편집기로 열기
        var links = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        void Link(string text, Action action)
        {
            var b = new Button { Content = text, FontSize = 11.5 };
            b.Theme = KshUi.Theme("TextButton");
            b.Click += (_, _) => action();
            links.Children.Add(b);
        }
        var full = Path.Combine(Repo.Root, f.Path);
        if (File.Exists(full) && cf is not { IsBinary: true })
            Link("충돌 표시 그대로 보기", () =>
            {
                _raw = true;
                _ = ShowSelectedDiffAsync();
            });
        if (File.Exists(full)) Link("다른 편집기로 열기", () => Ui.OpenFile(full));
        if (links.Children.Count > 0) CardPanel.Children.Add(links);

        // 안내
        // v3.3.1 말투. 원래: "충돌 풀기에서 덩어리마다 ... 직접 고칠 수 있음" / "한쪽을 고르면 해결됨으로 표시됨"
        string help = KshVoice.Say(cf is { CanMerge: true } ? "source.hint.conflictHelp" : "source.hint.conflictPickOne");
        if (Status.State == RepoState.Rebasing) help += "\n" + KshVoice.Say("source.hint.conflictRebase", o);   // 원래: $"\nRebase 중이라 왼쪽이 이미 반영된 {o}, 오른쪽이 옮기는 내 Commit"
        var note = Text(help, 11.5, "WaitingBrush", 16);
        note.TextAlignment = TextAlignment.Center;
    }

    // 한쪽 그대로: 다른 쪽에서 바꾼 내용이 빠진다고 확인
    private async Task<bool> ConfirmSideAsync(List<FileChange> files, ConflictSide side)
    {
        bool ours = side == ConflictSide.Ours;
        var who = (ours ? _sides?.Ours : _sides?.Theirs) ?? (ours ? "내" : "받는");
        var other = (ours ? _sides?.Theirs : _sides?.Ours) ?? (ours ? "받는" : "내");
        var what = files.Count == 1 ? files[0].FileName : $"파일 {files.Count}개";
        var sheet = new Sheet($"{what}을 {who} 쪽 그대로 둘까?")
        {
            // 원래: $"{who} 쪽처럼 지움. {other} 쪽에서 고친 내용은 이 파일에 안 남음" / $"{other} 쪽에서 바꾼 내용은 이 파일에 안 들어감. 덩어리마다 고르려면 충돌 풀기를 쓰면 됨"
            Message = files.All(f => DeletedOn(f, ours)) ? KshVoice.Say("source.msg.keepDeleted", who, other)
                : KshVoice.Say("source.msg.keepOther", other),
            PrimaryText = $"{who} 쪽 그대로",
        };
        return await MainWindow.Current.ShowSheetAsync(sheet);
    }

    // 해결됨 표시 전에 <<<<<<< 표시가 남았는지 확인
    private async Task<bool> ConfirmResolvedAsync(List<FileChange> files)
    {
        var left = new List<(FileChange File, int Count)>();
        foreach (var f in files)
        {
            int n = await Repo.CountConflictMarkersAsync(f.Path);
            if (n > 0) left.Add((f, n));
        }
        if (left.Count == 0) return true;
        var names = string.Join(", ", left.Take(3).Select(x => x.File.FileName)) + (left.Count > 3 ? " …" : "");
        var first = left[0].File;
        var sheet = new Sheet("아직 충돌 표시가 남아 있음")
        {
            Message = KshVoice.Say("source.msg.markers", names, left.Sum(x => x.Count)),   // 원래: $"{names} 에 <<<<<<< 표시가 {n}곳 있음. 이대로 해결됨으로 하면 표시가 코드에 그대로 Commit됨"
            PrimaryText = "그래도 해결됨 표시", Danger = true,
            ExtraText = MergeView.CanOpen(first) ? "충돌 풀기" : null,
            OnExtra = () =>
            {
                _ = _owner.OpenMergeAsync(first);
                return Task.FromResult<string?>(null);
            },
        };
        return await MainWindow.Current.ShowSheetAsync(sheet);
    }

    // 점검 모드
    public bool IsConflictCardShownForTest => ConflictCard.Visibility == Visibility.Visible;
    public string ConflictCardTextForTest => string.Join(" | ", CardPanel.Children.OfType<TextBlock>().Select(t => t.Text));

    private async Task IgnoreAsync(List<string> patterns)
    {
        try
        {
            var path = Path.Combine(Repo.Root, ".gitignore");
            var existing = File.Exists(path) ? await File.ReadAllTextAsync(path) : "";
            var add = string.Join("\n", patterns.Select(p => "/" + p.TrimStart('/')).Select(p => p.StartsWith("/*") ? p[1..] : p));
            var text = existing.Length == 0 || existing.EndsWith('\n') ? existing + add + "\n" : existing + "\n" + add + "\n";
            await File.WriteAllTextAsync(path, text);
            MainWindow.Current.ShowToast(".gitignore 에 추가함", string.Join(", ", patterns), ToastKind.Success, say: KshVoice.SayOrNull("source.gitignore"));
        }
        catch (Exception ex)
        {
            MainWindow.Current.ShowError(".gitignore 를 고치지 못함", ex.Message, say: KshVoice.SayOrNull("source.couldnt", ".gitignore 를 고치지"));
        }
        await _owner.RefreshAsync(full: false);
    }

    // ===================== 커밋 =====================

    private void SetMessage(string message)
    {
        var lines = message.Replace("\r\n", "\n").Split('\n');
        SummaryBox.Text = lines[0];
        DescriptionBox.Text = string.Join("\n", lines.Skip(1)).Trim('\n');
    }

    private string ComposeMessage()
    {
        var summary = SummaryBox.Text.Trim();
        var body = DescriptionBox.Text.Replace("\r\n", "\n").TrimEnd();
        return body.Trim().Length > 0 ? summary + "\n\n" + body : summary;
    }

    private void Message_TextChanged(object? sender, TextChangedEventArgs e)
    {
        int n = SummaryBox.Text.Length;
        SummaryCount.Text = n > 0 ? n.ToString() : "";
        SummaryCount.SetResourceReference(TextBlock.ForegroundProperty, n > 72 ? "ProgressTextBrush" : "WaitingBrush");
        SummaryCount.ToolTip = n > 72 ? "요약은 72자 안쪽이 보기 좋음 (GitHub 등에서 잘림)" : null;
        UpdateCommitButton();
    }

    private void CommitBox_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _ = CommitAsync();
        }
        else if (e.Key == Key.Enter && sender == SummaryBox && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            DescriptionBox.Focus();   // 요약에서 Enter = 설명 칸으로
        }
        else if (e.Key == Key.Enter && sender == DescriptionBox && Keyboard.Modifiers == ModifierKeys.None && MarkdownEditor.TryContinueList(DescriptionBox))
            e.Handled = true;         // "- " / "1. " 줄에서 Enter = 다음 항목 (빈 항목이면 목록 끝)
    }

    // ===================== 설명 칸 높이 (v0.6) =====================
    // 원래: 64~160 사이에서 글 길이만큼 늘어남 -> 처음 120, 커밋 상자 위 경계를 끌어서 바꿈. 바꾼 높이는 설정에 기억

    private const double DescriptionDefault = 120;
    private double _descriptionWanted = AppSettings.Current.CommitBodyHeight ?? DescriptionDefault;

    // 파일 목록 자리(머리 + 몇 줄)를 남기도록 왼쪽 높이에 맞춰 줄임
    private void FitDescription()
    {
        double max = Math.Max(64, LeftPane.ActualHeight - 330);
        DescriptionBox.Height = Math.Clamp(_descriptionWanted, 64, LeftPane.ActualHeight > 0 ? max : 640);
    }

    private void CommitGrip_DragDelta(object? sender, VectorEventArgs e)
    {
        _descriptionWanted = DescriptionBox.ActualHeight - e.Vector.Y;   // 위로 끌면 커짐
        FitDescription();
        _descriptionWanted = DescriptionBox.Height;
    }

    private void CommitGrip_DragCompleted(object? sender, VectorEventArgs e) => SaveDescriptionHeight();

    private void CommitGrip_DoubleClick(object? sender, TappedEventArgs e)
    {
        _descriptionWanted = DescriptionDefault;
        FitDescription();
        SaveDescriptionHeight();
    }

    private void SaveDescriptionHeight()
    {
        AppSettings.Current.CommitBodyHeight = Math.Abs(_descriptionWanted - DescriptionDefault) < 1 ? null : Math.Round(_descriptionWanted);
        AppSettings.Save();
    }

    public double DescriptionHeightForTest => DescriptionBox.ActualHeight;
    public TextBox DescriptionBoxForTest => DescriptionBox;

    private async void Amend_Click(object? sender, RoutedEventArgs e)
    {
        if (AmendCheck.IsChecked == true)
        {
            if (Status.IsUnborn)
            {
                AmendCheck.IsChecked = false;
                return;
            }
            if (SummaryBox.Text.Trim().Length == 0)
            {
                _amendLoaded = await Repo.GetLastCommitMessageAsync();
                SetMessage(_amendLoaded);
            }
        }
        else if (_amendLoaded != null && ComposeMessage() == _amendLoaded.Trim())
        {
            SummaryBox.Text = "";
            DescriptionBox.Text = "";
            _amendLoaded = null;
        }
        UpdateCommitButton();
    }

    private void PushCheck_Click(object? sender, RoutedEventArgs e)
    {
        AppSettings.Current.PushAfterCommit = PushCheck.IsChecked == true;
        AppSettings.Save();
    }

    private (string Text, bool CanCommit, bool StageAll) CommitPlan()
    {
        var s = Status;
        bool amend = AmendCheck.IsChecked == true;
        bool hasMessage = SummaryBox.Text.Trim().Length > 0;
        if (s.Conflicted.Count > 0) return ($"충돌 {s.Conflicted.Count}개를 먼저 해결해야 함", false, false);
        if (s.State == RepoState.Merging) return ("Merge Commit", hasMessage, false);
        if (amend) return (s.Staged.Count > 0 ? $"마지막 Commit 고치기 · 파일 {s.Staged.Count}개 더함" : "마지막 Commit 메시지 고치기", hasMessage, false);
        if (s.Staged.Count > 0) return ($"Commit · 파일 {s.Staged.Count}개", hasMessage, false);
        if (s.Unstaged.Count > 0) return ($"전부 올리고 Commit · 파일 {s.Unstaged.Count}개", hasMessage, true);
        return ("Commit할 변경 없음", false, false);
    }

    private void UpdateCommitButton()
    {
        if (_owner == null) return;
        var (text, can, _) = CommitPlan();
        CommitText.Text = text;
        CommitButton.IsEnabled = can;
        CommitButton.ToolTip = can ? "Ctrl+Enter" : SummaryBox.Text.Trim().Length == 0 ? "Commit 메시지를 먼저 써야 함" : null;
    }

    private async void Commit_Click(object? sender, RoutedEventArgs e) => await CommitAsync();

    public async Task<bool> CommitAsync()
    {
        var (_, can, stageAll) = CommitPlan();
        if (!can)
        {
            if (SummaryBox.Text.Trim().Length == 0) SummaryBox.Focus();
            return false;
        }
        bool amend = AmendCheck.IsChecked == true;
        var message = ComposeMessage();
        CommitButton.IsEnabled = false;
        try
        {
            if (stageAll)
            {
                var staged = await Repo.StageAllAsync();
                if (!staged.Ok)
                {
                    MainWindow.Current.ShowGitError("올리지 못함", staged, say: KshVoice.SayOrNull("source.couldnt", "올리지"));
                    return false;
                }
            }
            var r = await Repo.CommitAsync(message, amend);
            if (!r.Ok && Ui.IsIdentityError(r) && await _owner.AskIdentityAsync())
                r = await Repo.CommitAsync(message, amend);
            if (!r.Ok)
            {
                MainWindow.Current.ShowGitError("Commit하지 못함", r, say: KshVoice.SayOrNull("source.couldnt", "Commit하지"));
                await _owner.RefreshAsync(full: false);
                return false;
            }

            SummaryBox.Text = "";
            DescriptionBox.Text = "";
            AmendCheck.IsChecked = false;
            _amendLoaded = null;
            await _owner.RefreshAsync(full: true);
            var head = Status.HeadSha is { } sha ? sha[..Math.Min(7, sha.Length)] : "";
            MainWindow.Current.ShowToast(amend ? "Commit 고침" : "Commit 완료", $"{head}  {message.Split('\n')[0]}", ToastKind.Success,
                say: KshVoice.SayOrNull(amend ? "source.amend" : "source.commit"));
            if (PushCheck.IsChecked == true) await _owner.PushAsync(preview: false);   // 커밋하면서 이미 골랐으니 미리보기 없이
            return true;
        }
        finally
        {
            UpdateCommitButton();
        }
    }

    public void FocusMessage() => SummaryBox.Focus();

    // 점검 모드용
    public void SetMessageForTest(string summary, string description = "")
    {
        SummaryBox.Text = summary;
        DescriptionBox.Text = description;
    }

    public void SelectForTest(string path, bool staged)
    {
        var list = staged ? StagedList : UnstagedList;
        var row = (list.ItemsSource as List<FileRow>)?.FirstOrDefault(r => r.Change.Path == path)
                  ?? throw new InvalidOperationException($"목록에 없음: {path}");
        list.SelectedItem = row;
        _focusList = list;
    }

    public DiffView DiffViewForTest => Diff;
    public int StagedCountForTest => (StagedList.ItemsSource as List<FileRow>)?.Count ?? 0;
    public int UnstagedCountForTest => (UnstagedList.ItemsSource as List<FileRow>)?.Count ?? 0;
    public string CommitButtonTextForTest => CommitText.Text;
}
