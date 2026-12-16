using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    public string ToggleTip => Change.Kind == ChangeKind.Conflicted ? "해결됨으로 표시" : Change.Staged ? "내리기 (스테이지에서 빼기)" : "올리기 (스테이지에 넣기)";
    public string Key => (Change.Staged ? "S:" : Change.Kind == ChangeKind.Conflicted ? "C:" : "U:") + Change.Path;
}

public partial class ChangesView : UserControl
{
    private RepoView _owner = null!;
    private ListBox? _focusList;          // 마지막으로 누른 목록 (diff 는 여기서 고른 파일)
    private string? _amendLoaded;         // "마지막 커밋 고치기"로 불러온 메시지 (끄면 다시 비우려고)
    private bool _updating;

    public ChangesView()
    {
        InitializeComponent();
        PushCheck.IsChecked = AppSettings.Current.PushAfterCommit;
        Diff.OnAction = OnDiffAction;
    }

    public void Attach(RepoView owner) => _owner = owner;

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
        CleanSub.Text = s.IsUnborn ? "아직 커밋이 없음. 파일을 만들면 여기 보임" : "작업 폴더가 마지막 커밋과 같음";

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
            Diff.Clear(Status.IsClean ? "바뀐 파일이 없음" : "파일을 고르면 바뀐 내용이 보임");
            return;
        }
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
            Diff.Clear("diff 를 읽지 못함: " + (ex is GitException ge ? Ui.Explain(ge.Result.Message) : ex.Message));
        }
    }

    private async void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        var list = (ListBox)sender;
        if (e.AddedItems.Count > 0)
        {
            _focusList = list;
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

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is FileRow row) await ToggleAsync(RowsFor(row));
    }

    private async void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement((ListBox)sender, d) is ListBoxItem { DataContext: FileRow row })
            await ToggleAsync(new List<FileRow> { row });
    }

    private async void List_KeyDown(object sender, KeyEventArgs e)
    {
        var rows = ((ListBox)sender).SelectedItems.OfType<FileRow>().ToList();
        if (rows.Count == 0) return;
        if (e.Key is Key.Space or Key.Enter)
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
            foreach (var r in rows) await _owner.RunAsync("해결됨 표시", () => Repo.MarkResolvedAsync(r.Change), refresh: false);
            await _owner.RefreshAsync(full: false);
        }
        else if (first.Staged)
            await _owner.RunAsync("내리기", () => Repo.UnstageAsync(rows.Select(r => r.Change), Status.IsUnborn), full: false);
        else
            await _owner.RunAsync("올리기", () => Repo.StageAsync(rows.Select(r => r.Change.Path)), full: false);
    }

    private async void StageAll_Click(object sender, RoutedEventArgs e) => await StageAllAsync();

    public Task StageAllAsync() => _owner.RunAsync("모두 올리기", () => Repo.StageAllAsync(), full: false);

    private async void UnstageAll_Click(object sender, RoutedEventArgs e)
        => await _owner.RunAsync("모두 내리기", () => Repo.UnstageAllAsync(Status.IsUnborn), full: false);

    public async Task DiscardAsync(List<FileChange> files)
    {
        files = files.Where(f => !f.Staged && f.Kind != ChangeKind.Conflicted).ToList();
        if (files.Count == 0) return;
        int untracked = files.Count(f => f.Kind == ChangeKind.Untracked);
        var what = files.Count == 1 ? files[0].FileName : $"파일 {files.Count}개";
        var sheet = new Sheet($"{what}의 변경을 버릴까?")
        {
            Message = "작업 폴더에서 아직 올리지 않은 변경이 사라짐. 되돌릴 수 없음"
                      + (untracked > 0 ? $"\n새 파일 {untracked}개는 휴지통으로 감." : ""),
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
            MainWindow.Current.ShowGitError("버리지 못함", ex.Result);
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
                    await Repo.MarkResolvedAsync(file);
                    break;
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
                        var ok = await MainWindow.Current.ShowSheetAsync(new Sheet("이 덩어리를 버릴까?")
                        {
                            Message = "작업 폴더에서 이 부분의 변경이 사라짐. 되돌릴 수 없음", PrimaryText = "버리기", Danger = true,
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
            MainWindow.Current.ShowGitError("적용하지 못함", ex.Result);
        }
        await _owner.RefreshAsync(full: false);
    }

    // ===================== 오른쪽 클릭 메뉴 =====================

    private void List_ContextMenuOpening(object sender, ContextMenuEventArgs e)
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
            Item("내 것으로 (ours)", () => _ = ResolveAsync(rows, ConflictSide.Ours));
            Item("상대 것으로 (theirs)", () => _ = ResolveAsync(rows, ConflictSide.Theirs));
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
        foreach (var r in rows) await _owner.RunAsync("충돌 해결", () => Repo.ResolveWithAsync(r.Change, side), refresh: false);
        await _owner.RefreshAsync(full: false);
    }

    private async Task IgnoreAsync(List<string> patterns)
    {
        try
        {
            var path = Path.Combine(Repo.Root, ".gitignore");
            var existing = File.Exists(path) ? await File.ReadAllTextAsync(path) : "";
            var add = string.Join("\n", patterns.Select(p => "/" + p.TrimStart('/')).Select(p => p.StartsWith("/*") ? p[1..] : p));
            var text = existing.Length == 0 || existing.EndsWith('\n') ? existing + add + "\n" : existing + "\n" + add + "\n";
            await File.WriteAllTextAsync(path, text);
            MainWindow.Current.ShowToast(".gitignore 에 추가함", string.Join(", ", patterns), ToastKind.Success);
        }
        catch (Exception ex)
        {
            MainWindow.Current.ShowError(".gitignore 를 고치지 못함", ex.Message);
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

    private void Message_TextChanged(object sender, TextChangedEventArgs e)
    {
        int n = SummaryBox.Text.Length;
        SummaryCount.Text = n > 0 ? n.ToString() : "";
        SummaryCount.SetResourceReference(TextBlock.ForegroundProperty, n > 72 ? "ProgressTextBrush" : "WaitingBrush");
        SummaryCount.ToolTip = n > 72 ? "요약은 72자 안쪽이 보기 좋음 (GitHub 등에서 잘림)" : null;
        UpdateCommitButton();
    }

    private void CommitBox_PreviewKeyDown(object sender, KeyEventArgs e)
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
    }

    private async void Amend_Click(object sender, RoutedEventArgs e)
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

    private void PushCheck_Click(object sender, RoutedEventArgs e)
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
        if (s.State == RepoState.Merging) return ("병합 커밋", hasMessage, false);
        if (amend) return (s.Staged.Count > 0 ? $"마지막 커밋 고치기 · 파일 {s.Staged.Count}개 더함" : "마지막 커밋 메시지 고치기", hasMessage, false);
        if (s.Staged.Count > 0) return ($"커밋 · 파일 {s.Staged.Count}개", hasMessage, false);
        if (s.Unstaged.Count > 0) return ($"전부 올리고 커밋 · 파일 {s.Unstaged.Count}개", hasMessage, true);
        return ("커밋할 변경 없음", false, false);
    }

    private void UpdateCommitButton()
    {
        if (_owner == null) return;
        var (text, can, _) = CommitPlan();
        CommitText.Text = text;
        CommitButton.IsEnabled = can;
        CommitButton.ToolTip = can ? "Ctrl+Enter" : SummaryBox.Text.Trim().Length == 0 ? "커밋 메시지를 먼저 써야 함" : null;
    }

    private async void Commit_Click(object sender, RoutedEventArgs e) => await CommitAsync();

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
                    MainWindow.Current.ShowGitError("올리지 못함", staged);
                    return false;
                }
            }
            var r = await Repo.CommitAsync(message, amend);
            if (!r.Ok && Ui.IsIdentityError(r) && await _owner.AskIdentityAsync())
                r = await Repo.CommitAsync(message, amend);
            if (!r.Ok)
            {
                MainWindow.Current.ShowGitError("커밋하지 못함", r);
                await _owner.RefreshAsync(full: false);
                return false;
            }

            SummaryBox.Text = "";
            DescriptionBox.Text = "";
            AmendCheck.IsChecked = false;
            _amendLoaded = null;
            await _owner.RefreshAsync(full: true);
            var head = Status.HeadSha is { } sha ? sha[..Math.Min(7, sha.Length)] : "";
            MainWindow.Current.ShowToast(amend ? "커밋 고침" : "커밋함", $"{head}  {message.Split('\n')[0]}", ToastKind.Success);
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
