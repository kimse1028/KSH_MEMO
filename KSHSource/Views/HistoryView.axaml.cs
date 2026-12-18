using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

public enum RefChipKind { Head, Local, Remote, Tag }

public sealed class RefChip
{
    public required string Text { get; init; }
    public required RefChipKind Kind { get; init; }
    public string Tip { get; init; } = "";
    // 원격과 같은 커밋을 가리키는 내 브랜치: 원격 꼬리표를 따로 안 달고 구름 표시로 합침
    public bool Synced { get; init; }
    public string Glyph => Synced ? "\uE753" : Kind == RefChipKind.Tag ? "\uE8EC" : Kind == RefChipKind.Remote ? "\uE774" : "";
    // Mac 판: WPF DataTrigger(Kind = Head/Local/Tag) 대신 class
    public bool IsHeadKind => Kind == RefChipKind.Head;
    public bool IsLocalKind => Kind == RefChipKind.Local;
    public bool IsTagKind => Kind == RefChipKind.Tag;
}

public sealed class CommitRow
{
    public required CommitInfo Commit { get; init; }
    public required GraphRow Graph { get; init; }
    public List<RefChip> Refs { get; init; } = new();
    public string Subject { get; init; } = "";
    public string Author => Commit.IsWorking ? "" : Commit.Author;
    public string When => Commit.IsWorking ? "" : Ui.When(Commit.Time);
    public string FullTime => Commit.IsWorking ? "" : Ui.FullTime(Commit.Time);
    public string ShortSha => Commit.IsWorking ? "" : Commit.ShortSha;
    public bool IsHead { get; init; }
    public bool IsWorking => Commit.IsWorking;
    public bool IsMerge => Commit.IsMerge;
    public GridLength GraphLength { get; set; }
}

public partial class HistoryView : UserControl
{
    private RepoView _owner = null!;
    private List<CommitRow> _rows = new();
    private string? _detailSha;          // 지금 아래에 보여주는 커밋 (또는 스태시 해시)
    private StashInfo? _stash;           // 스태시를 보는 중이면
    private CommitDetail? _detail;
    private bool _loadingMore;
    private string _countText = "";

    public HistoryView()
    {
        InitializeComponent();
        // 그래프 색 다시 그리기 (원래(WPF): Commits.Items.Refresh())
        ThemeManager.Changed += () =>
        {
            foreach (var row in Commits.GetRealizedContainers())
                foreach (var cell in row.GetVisualDescendants().OfType<GraphCell>()) cell.InvalidateVisual();
        };
        // 원래(WPF): XAML ScrollViewer.ScrollChanged="Commits_ScrollChanged"
        Commits.AddHandler(ScrollViewer.ScrollChangedEvent, Commits_ScrollChanged);
        DetailEmpty.Text = KshVoice.Say("source.hint.commitPick");   // v3.3.1. 원래: XAML 의 "Commit을 고르면 내용이 보임"
    }

    public void Attach(RepoView owner) => _owner = owner;

    private GitRepo Repo => _owner.Repo;

    // ===================== 목록 =====================

    public void Update(List<CommitInfo> commits, List<GitRef> refs, RepoStatus status, bool reachedLimit)
    {
        var list = new List<CommitInfo>(commits.Count + 1);
        // 커밋 안 한 변경이 있으면 맨 위에 한 줄 (HEAD 위에 점선 점)
        if (!status.IsClean && status.HeadSha != null)
        {
            list.Add(new CommitInfo
            {
                Sha = CommitInfo.WorkingSha, Parents = new[] { status.HeadSha }, Author = "", Email = "",
                Time = DateTimeOffset.Now, Subject = $"Commit 안 한 변경 · 파일 {status.TotalChanges}개",
            });
        }
        list.AddRange(commits);
        var graph = GraphBuilder.Build(list);

        // 커밋별 꼬리표
        var chips = new Dictionary<string, List<RefChip>>();
        void AddChip(string sha, RefChip chip)
        {
            if (!chips.TryGetValue(sha, out var l)) chips[sha] = l = new List<RefChip>();
            l.Add(chip);
        }
        // 같은 커밋에 같은 이름의 내 브랜치가 있는 원격 브랜치 (main + origin/main) -> 내 브랜치 꼬리표 하나로 합침
        var synced = refs.Where(r => r.Kind == RefKind.RemoteBranch
                                     && refs.Any(l => l.Kind == RefKind.LocalBranch && l.Name == r.ShortName && l.Target == r.Target))
                         .ToList();
        foreach (var r in refs.Where(r => r.Kind == RefKind.LocalBranch).OrderByDescending(r => r.IsHead))
        {
            var same = synced.Where(x => x.ShortName == r.Name).Select(x => x.Name).ToList();
            AddChip(r.Target, new RefChip
            {
                Text = r.Name, Kind = r.IsHead ? RefChipKind.Head : RefChipKind.Local, Synced = same.Count > 0,
                Tip = (r.IsHead ? $"{r.Name} (지금 Branch)" : r.Name) + (same.Count > 0 ? $"\n{string.Join(", ", same)} 과 같음" : ""),
            });
        }
        foreach (var r in refs.Where(r => r.Kind == RefKind.RemoteBranch && !synced.Contains(r)))
            AddChip(r.Target, new RefChip { Text = r.Name, Kind = RefChipKind.Remote, Tip = $"Remote {r.Name}" });
        foreach (var r in refs.Where(r => r.Kind == RefKind.Tag))
            AddChip(r.Target, new RefChip { Text = r.Name, Kind = RefChipKind.Tag, Tip = $"Tag {r.Name}" + (r.Subject.Length > 0 ? $"\n{r.Subject}" : "") });

        int maxWidth = Math.Min(graph.Count == 0 ? 1 : graph.Max(g => g.Width), 18);
        var length = new GridLength(GraphCell.LeftPad + maxWidth * GraphCell.LaneWidth + 6);
        string? head = status.HeadSha;
        var rows = new List<CommitRow>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i];
            rows.Add(new CommitRow
            {
                Commit = c, Graph = graph[i], Subject = c.Subject,
                Refs = chips.TryGetValue(c.Sha, out var cl) ? cl : new List<RefChip>(),
                IsHead = c.Sha == head && status.IsClean, GraphLength = length,
            });
        }

        var keep = (Commits.SelectedItem as CommitRow)?.Commit.Sha;
        _rows = rows;
        _loadingMore = false;
        ApplyFilter(keep);
        _countText = commits.Count == 0 ? "" : reachedLimit ? $"Commit {commits.Count:N0}개 (아래로 내리면 더)" : $"Commit {commits.Count:N0}개";
        CountText.Text = _countText;
        NoCommits.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoCommitsText.Text = KshVoice.Say(status.IsUnborn ? "source.hint.noCommitsUnborn" : "source.hint.noCommits");   // v3.3.1. 원래: "아직 Commit이 없음. Changes에서 첫 Commit을 만들면 여기 보임" : "Commit이 없음"
    }

    private void ApplyFilter(string? keepSha)
    {
        var q = SearchBox.Text.Trim();
        List<CommitRow> shown;
        if (q.Length == 0) shown = _rows;
        else
        {
            shown = _rows.Where(r => !r.IsWorking && (
                r.Commit.Subject.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Commit.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Commit.Email.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Commit.Sha.StartsWith(q, StringComparison.OrdinalIgnoreCase)
                || r.Refs.Any(c => c.Text.Contains(q, StringComparison.OrdinalIgnoreCase)))).ToList();
        }
        // 찾는 중엔 그래프가 끊겨 보이니 숨김
        var hidden = new GridLength(8);
        foreach (var r in _rows) r.GraphLength = q.Length == 0 ? r.GraphLength.Value > 8 ? r.GraphLength : RestoreLength() : hidden;
        Commits.ItemsSource = shown;
        if (keepSha != null)
        {
            var again = shown.FirstOrDefault(r => r.Commit.Sha == keepSha);
            if (again != null) Commits.SelectedItem = again;
        }
        CountText.Text = q.Length > 0 ? $"찾은 Commit {shown.Count:N0}개" : _countText;
    }

    private GridLength RestoreLength()
    {
        int maxWidth = Math.Min(_rows.Count == 0 ? 1 : _rows.Max(r => r.Graph.Width), 18);
        return new GridLength(GraphCell.LeftPad + maxWidth * GraphCell.LaneWidth + 6);
    }

    private void Search_TextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter((Commits.SelectedItem as CommitRow)?.Commit.Sha);

    private void Search_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SearchBox.Text = "";
            Commits.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down || e.Key == Key.Enter)
        {
            if (Commits.Items.Count > 0 && Commits.SelectedIndex < 0) Commits.SelectedIndex = 0;
            (Commits.ContainerFromIndex(Math.Max(0, Commits.SelectedIndex)) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private async void Commits_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_loadingMore || (SearchBox.Text ?? "").Length > 0 || e.Source is not ScrollViewer sv) return;
        if (sv.Offset.Y + sv.Viewport.Height >= sv.Extent.Height - 20 && _owner.CanLoadMore)
        {
            _loadingMore = true;
            await _owner.LoadMoreAsync();
        }
    }

    // 브랜치/태그를 누르면 그 커밋으로
    public bool SelectCommit(string sha)
    {
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        var row = _rows.FirstOrDefault(r => r.Commit.Sha == sha);
        if (row == null) return false;
        Commits.SelectedItem = row;
        Commits.ScrollIntoView(row);
        return true;
    }

    public CommitRow? SelectedRow => Commits.SelectedItem as CommitRow;

    // ===================== 아래 내용 =====================

    private async void Commits_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Commits.SelectedItem is not CommitRow row) return;
        if (row.IsWorking)
        {
            ShowNothing(KshVoice.Say("source.hint.workingRow"));   // 원래: "Commit 안 한 변경은 'Changes'에서 봄 (두 번 누르면 이동)"
            return;
        }
        _stash = null;
        await ShowCommitAsync(row.Commit.Sha);
    }

    private void Commits_MouseDoubleClick(object? sender, TappedEventArgs e)
    {
        if (Commits.SelectedItem is CommitRow { IsWorking: true }) _owner.ShowChanges();
    }

    private void ShowNothing(string text)
    {
        _detailSha = null;
        _detail = null;
        DetailSubject.Text = DetailBody.Text = DetailMeta.Text = FilesHeader.Text = "";
        Files.ItemsSource = null;
        DetailEmpty.Text = text;
        DetailEmpty.Visibility = Visibility.Visible;
        Diff.Clear();
    }

    private async Task ShowCommitAsync(string sha)
    {
        _detailSha = sha;
        try
        {
            var detail = await Repo.GetCommitDetailAsync(sha);
            if (_detailSha != sha) return;
            _detail = detail;
            DetailEmpty.Visibility = Visibility.Collapsed;
            DetailSubject.Text = detail.Subject;
            DetailBody.Text = detail.Body;
            DetailBody.Visibility = detail.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var meta = $"{detail.Author}  ·  {Ui.FullTime(detail.AuthorTime)}\nCommit {detail.Sha[..Math.Min(10, detail.Sha.Length)]}";
            if (detail.Parents.Length > 0) meta += "   부모 " + string.Join(", ", detail.Parents.Select(p => p[..Math.Min(7, p.Length)]));
            if (detail.Committer != detail.Author) meta += $"\nCommit한 사람 {detail.Committer}";
            DetailMeta.Text = meta;
            DetailMeta.ToolTip = $"{detail.Author} <{detail.AuthorEmail}>\n{detail.Sha}";
            ShowFiles(detail.Files, detail.Parents.Length > 1 ? "첫 번째 부모와 비교" : null);
        }
        catch (Exception ex)
        {
            ShowNothing(KshVoice.Say("source.err.read", "Commit을") + "\n" + ex.Message);   // 원래: "Commit을 읽지 못함: " + 메시지
        }
    }

    public async Task ShowStashAsync(StashInfo stash)
    {
        Commits.UnselectAll();
        _stash = stash;
        _detailSha = stash.Sha;
        try
        {
            var files = await Repo.GetStashFilesAsync(stash);
            if (_detailSha != stash.Sha) return;
            _detail = null;
            DetailEmpty.Visibility = Visibility.Collapsed;
            DetailSubject.Text = stash.Message;
            DetailBody.Text = "";
            DetailBody.Visibility = Visibility.Collapsed;
            DetailMeta.Text = $"Stash {stash.Name}" + (stash.Branch != null ? $"  ·  {stash.Branch} 에서" : "") + $"  ·  {Ui.FullTime(stash.Time)}";
            DetailMeta.ToolTip = stash.Sha;
            ShowFiles(files, null);
        }
        catch (Exception ex)
        {
            ShowNothing(KshVoice.Say("source.err.read", "Stash를") + "\n" + ex.Message);   // 원래: "Stash를 읽지 못함: " + 메시지
        }
    }

    private void ShowFiles(List<FileChange> files, string? note)
    {
        FilesHeader.Text = $"파일 {files.Count}개" + (note != null ? $" · {note}" : "");
        var rows = files.Select(f => new FileRow { Change = f }).ToList();
        Files.ItemsSource = rows;
        if (rows.Count > 0) Files.SelectedIndex = 0;
        else Diff.Clear(KshVoice.Say("source.hint.noChanges"));   // 원래: "바뀐 파일이 없음"
    }

    private async void Files_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Files.SelectedItem is not FileRow row) return;
        var sha = _detailSha;
        try
        {
            FileDiff? diff = _stash != null
                ? await Repo.GetStashFileDiffAsync(_stash, row.Change)
                : _detail != null ? await Repo.GetCommitFileDiffAsync(_detail.Sha, _detail.Parents.FirstOrDefault(), row.Change) : null;
            if (sha != _detailSha || Files.SelectedItem != row) return;
            if (diff == null) Diff.Clear();
            else Diff.Show(diff, DiffMode.ReadOnly);
        }
        catch (Exception ex)
        {
            Diff.Clear(KshVoice.Say("source.err.read", "diff 를") + "\n" + ex.Message);   // 원래: "diff 를 읽지 못함: " + 메시지
        }
    }

    private void Files_ContextMenuOpening(object? sender, ContextRequestedEventArgs e)
    {
        var menu = Files.ContextMenu!;
        menu.Items.Clear();
        if (Files.SelectedItem is not FileRow row) { e.Handled = true; return; }
        var full = Path.Combine(Repo.Root, row.Change.Path);
        void Item(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        Item("파일 열기 (지금 작업 폴더)", () => Ui.OpenFile(full));
        Item("탐색기에서 보기", () => Ui.RevealFile(full));
        Item("경로 복사", () => { try { Clipboard.SetText(row.Change.Path); } catch { } });
    }

    // ===================== 오른쪽 클릭 =====================

    private void Commits_ContextMenuOpening(object? sender, ContextRequestedEventArgs e)
    {
        var menu = Commits.ContextMenu!;
        menu.Items.Clear();
        if (Commits.SelectedItem is not CommitRow row || row.IsWorking)
        {
            e.Handled = true;
            return;
        }
        var c = row.Commit;
        void Item(string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        bool hasBranch = _owner.Status.Branch != null;
        Item("이 Commit Checkout (Branch 밖으로)", () => _ = _owner.CheckoutCommitAsync(c));
        Item("여기서 새 Branch…", () => _ = _owner.NewBranchAsync(c.Sha, c.ShortSha));
        Item("Tag 붙이기…", () => _ = _owner.NewTagAsync(c));
        menu.Items.Add(new Separator());
        Item($"Cherry-pick ({_owner.Status.Branch ?? "HEAD"} 에 이 Commit 적용)", () => _ = _owner.CherryPickAsync(c), c.Sha != _owner.Status.HeadSha);
        Item("되돌리는 Commit 만들기 (revert)", () => _ = _owner.RevertAsync(c));
        Item($"{_owner.Status.Branch ?? "HEAD"} 을 여기로 Reset…", () => _ = _owner.ResetAsync(c), hasBranch || _owner.Status.IsDetached);
        menu.Items.Add(new Separator());
        Item("해시 복사", () => { try { Clipboard.SetText(c.Sha); } catch { } });
        Item("메시지 복사", () => { try { Clipboard.SetText(_detail?.Sha == c.Sha ? _detail.Message : c.Subject); } catch { } });
        if (_owner.Host is { } host) Item($"{host.Name} 에서 보기", () => Ui.OpenUrl(host.CommitUrl(c.Sha)));
        else if (_owner.WebUrl is { } web) Item("웹에서 보기", () => Ui.OpenUrl($"{web}/commit/{c.Sha}"));
    }

    public int RowCountForTest => _rows.Count;
    public int ShownRowCountForTest => Commits.Items.Count;
    public void SearchForTest(string q) => SearchBox.Text = q;
    public int FileCountForTest => Files.Items.Count;
    public DiffView DiffViewForTest => Diff;
}
