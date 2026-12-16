using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 목록 한 줄 (화면용)
public sealed class PrRow
{
    public required PullRequestInfo Pr { get; init; }
    public string Title => Pr.Title;
    public string Route => $"{Pr.Source}  →  {Pr.Target}";
    public string Meta => $"#{Pr.Number}" + (Pr.Author.Length > 0 ? $" · {Pr.Author}" : "") + (Pr.Updated is { } u ? $" · {Ui.When(u)}" : "");
    public bool Draft => Pr.Draft;
    public string Tip => $"#{Pr.Number} {Pr.Title}\n{Pr.Source} → {Pr.Target}" + (Pr.Draft ? "\n초안" : "") + "\n\n두 번 누르면 브라우저에서 엶";
    public string Look => $"{Pr.Number}|{Pr.Title}|{Pr.Source}|{Pr.Target}|{Pr.Author}|{Pr.Updated}|{Pr.Draft}";
}

public sealed class PrCommitRow
{
    public required CommitInfo Commit { get; init; }
    public string Subject => Commit.Subject;
    public string Meta => $"{Commit.Author} · {Ui.When(Commit.Time)}";
    public string ShortSha => Commit.ShortSha;
    public string Tip => $"{Commit.Subject}\n{Commit.Author} · {Ui.FullTime(Commit.Time)}\n{Commit.Sha}\n\n두 번 누르면 히스토리에서 봄";
}

public sealed class PrFileRow
{
    public required FileChange Change { get; init; }
    public int CommentCount { get; init; }
    public bool HasComments => CommentCount > 0;
    public string FileName => Change.FileName;
    public string FolderSuffix => Change.Folder.Length > 0 ? "   " + Change.Folder : "";
    public string Letter => Change.Letter;
    public string Tip => (Change.OldPath != null ? $"{Change.OldPath} → {Change.Path}" : Change.Path) + $"\n{Change.KindText}"
                         + (CommentCount > 0 ? $"\n댓글 {CommentCount}개" : "");
}

// PR 화면: 왼쪽 열린 PR, 오른쪽 고른 PR 의 대화 / 커밋 / 파일 + 댓글 쓰기, 승인, 병합
public partial class PullRequestView : UserControl
{
    private RepoView _owner = null!;
    private PullRequestInfo? _pr;          // 고른 PR (목록에서 온 정보)
    private PrReview? _review;             // 서버에서 읽은 상세 + 댓글
    private PrLocal _local = PrLocal.Empty;
    private string? _error;
    private bool _needsLogin, _loading, _busy, _sending, _filling;
    private int _loadId;
    private int? _wanted;                  // 목록이 오기 전에 고르려던 번호 (사이드바에서 누름)
    private PrComment? _replyTo;
    private string _listKey = "", _filesKey = "";
    private Action? _listEmptyAction, _bodyNoteAction;

    public PullRequestView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            if (_pr == null && _wanted == null && List.Items.Count > 0) List.SelectedIndex = 0;
        };
    }

    public void Attach(RepoView owner) => _owner = owner;

    public PullRequestInfo? Current => _review?.Detail.Info ?? _pr;

    private string Word => _owner.Host?.PullRequestWord ?? "PR";

    // ===================== 목록 =====================

    public void UpdateList(IReadOnlyList<PullRequestInfo> prs, string? emptyText, string? actionText, Action? action)
    {
        CountText.Text = prs.Count > 0 ? $"열린 {Word}  {prs.Count}" : $"열린 {Word}";
        NewButton.ToolTip = $"{Word} 만들기 (Ctrl+Alt+P)";
        var rows = prs.Select(p => new PrRow { Pr = p }).ToList();
        var key = string.Join("\n", rows.Select(r => r.Look));
        if (key != _listKey)
        {
            _listKey = key;
            _filling = true;
            try
            {
                List.ItemsSource = rows;
                int? keep = _pr?.Number;
                List.SelectedItem = keep == null ? null : rows.FirstOrDefault(r => r.Pr.Number == keep);
            }
            finally { _filling = false; }
        }

        ListEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ListEmptyText.Text = emptyText ?? $"열린 {Word} 없음";
        _listEmptyAction = action;
        ListEmptyButton.Content = actionText;
        ListEmptyButton.Visibility = actionText != null && action != null ? Visibility.Visible : Visibility.Collapsed;
        if (_pr == null) DetailEmptyText.Text = rows.Count == 0 ? (emptyText ?? $"열린 {Word} 없음") : $"왼쪽에서 {Word} 를 고르면 대화와 바뀐 내용이 보임";

        if (_wanted is int n && rows.FirstOrDefault(r => r.Pr.Number == n) is { } wanted)
        {
            _wanted = null;
            List.SelectedItem = wanted;
            List.ScrollIntoView(wanted);
        }
        else if (_pr == null && _wanted == null && rows.Count > 0 && IsVisible) List.SelectedIndex = 0;
    }

    // 사이드바에서 누른 PR 고르기 (목록이 아직 없으면 오면 고름)
    public void Select(int number)
    {
        var row = (List.ItemsSource as List<PrRow>)?.FirstOrDefault(r => r.Pr.Number == number);
        if (row == null)
        {
            _wanted = number;
            return;
        }
        _wanted = null;
        if (ReferenceEquals(List.SelectedItem, row))
        {
            if (_pr?.Number != number) _ = LoadAsync(row.Pr);
            return;
        }
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    // 원격이 바뀌어서 PR 을 못 보게 됨
    public void Clear()
    {
        _loadId++;
        _pr = null;
        _review = null;
        _local = PrLocal.Empty;
        _wanted = null;
        _listKey = "";
        _filesKey = "";
        List.ItemsSource = null;
        Diff.Clear();
        Render();
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || List.SelectedItem is not PrRow row) return;
        if (_pr?.Number == row.Pr.Number && (_review != null || _loading)) return;
        _ = LoadAsync(row.Pr);
    }

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is ListBoxItem { DataContext: PrRow row } && row.Pr.Url.Length > 0)
            Ui.OpenUrl(row.Pr.Url);
    }

    private void ListEmptyButton_Click(object sender, RoutedEventArgs e) => _listEmptyAction?.Invoke();

    private void Reload_Click(object sender, RoutedEventArgs e) => _ = ReloadAllAsync();

    private void New_Click(object sender, RoutedEventArgs e) => _ = _owner.CreatePullRequestAsync();

    // F5: 목록 + 고른 PR 다시 읽기
    public async Task ReloadAllAsync()
    {
        var list = _owner.LoadPullRequestsAsync(force: true);
        await ReloadAsync();
        await list;
    }

    // ===================== 읽기 =====================

    public Task ReloadAsync() => _pr == null ? Task.CompletedTask : LoadAsync(_pr, quiet: true);

    private async Task LoadAsync(PullRequestInfo pr, bool quiet = false)
    {
        int id = ++_loadId;
        bool same = _pr?.Number == pr.Number;
        _pr = pr;
        if (!same)
        {
            _review = null;
            _local = PrLocal.Empty;
            _error = null;
            _needsLogin = false;
            _replyTo = null;
            _filesKey = "";
            CommentBox.Text = "";
            ShowReply();
            Diff.Clear();
            TalkScroll.ScrollToTop();
        }
        _loading = true;
        if (!quiet || !same) Render();
        else LoadingText.Text = "새로 읽는 중…";

        var localTask = _owner.LoadPrLocalAsync(pr);
        try
        {
            var review = await _owner.LoadReviewAsync(pr.Number);
            if (id != _loadId) return;
            _review = review;
            _error = null;
            _needsLogin = false;
        }
        catch (HostApiException ex) when (ex.IsAuth)
        {
            if (id != _loadId) return;
            _needsLogin = true;
            _error = ex.Message;
        }
        catch (Exception ex)
        {
            if (id != _loadId) return;
            _error = ex.Message;
        }
        PrLocal local;
        try { local = await localTask; }
        catch { local = PrLocal.Empty; }
        if (id != _loadId) return;
        _local = local;
        _loading = false;
        double offset = TalkScroll.VerticalOffset;
        Render();
        if (quiet && same) TalkScroll.ScrollToVerticalOffset(offset);
    }

    // 페치로 원격 브랜치가 움직였으면 커밋/파일만 다시 계산 (서버엔 안 물어봄)
    public void RefsChanged()
    {
        if (_pr == null || _loading) return;
        var (head, target) = _owner.RemoteHeadsOf(_pr);
        if (head == _local.HeadSha && target == _local.TargetSha) return;
        _ = ReloadLocalAsync();
    }

    private async Task ReloadLocalAsync()
    {
        if (_pr == null) return;
        int id = _loadId;
        PrLocal local;
        try { local = await _owner.LoadPrLocalAsync(_pr); }
        catch { return; }
        if (id != _loadId) return;
        _local = local;
        Render();
    }

    private bool IsStale => _review?.Detail.HeadSha is { Length: > 0 } server && _local.HeadSha is { } mine
                            && !mine.StartsWith(server, StringComparison.OrdinalIgnoreCase) && !server.StartsWith(mine, StringComparison.OrdinalIgnoreCase);

    // ===================== 그리기 =====================

    private void Render()
    {
        var pr = Current;
        DetailPane.Visibility = pr == null ? Visibility.Collapsed : Visibility.Visible;
        DetailEmpty.Visibility = pr == null ? Visibility.Visible : Visibility.Collapsed;
        if (pr == null) return;
        var d = _review?.Detail;

        TitleText.Text = pr.Title;
        TitleText.ToolTip = pr.Title;
        RouteSource.Text = pr.Source;
        RouteTarget.Text = pr.Target;
        MetaRest.Text = $"      #{pr.Number}" + (pr.Author.Length > 0 ? $" · {pr.Author}" : "") + (pr.Updated is { } u ? $" · {Ui.When(u)}" : "");
        MetaText.ToolTip = $"{pr.Source} → {pr.Target}" + (pr.Updated is { } t ? $"\n마지막 수정 {Ui.FullTime(t)}" : "");
        LoadingText.Text = _loading ? "불러오는 중…" : "";
        RenderPills(d);

        BrowserButton.IsEnabled = pr.Url.Length > 0;
        bool open = d?.IsOpen == true;
        MergeButton.Visibility = d == null || open ? Visibility.Visible : Visibility.Collapsed;
        MergeButton.IsEnabled = open && !_busy;
        MergeButton.ToolTip = d == null ? null : d.Blocked != null ? $"서버: {d.Blocked}" : $"{pr.Source} 를 {pr.Target} 에 병합 (방식 고르기)";
        bool github = _owner.Host?.Kind == HostKind.GitHub;
        bool approved = d?.ApprovedByMe == true;
        ApproveButton.Visibility = d == null || open ? Visibility.Visible : Visibility.Collapsed;
        ApproveText.Text = approved ? "승인함" : "승인";
        ApproveIcon.SetResourceReference(TextBlock.ForegroundProperty, approved ? "DoneTextBrush" : "SecondaryBrush");
        ApproveButton.IsEnabled = open && !_busy && !(approved && github);
        ApproveButton.ToolTip = approved ? (github ? "승인함 (GitHub 는 브라우저에서 리뷰를 취소해야 함)" : "승인함 · 누르면 승인 취소") : "이 PR 승인";

        int talk = _review?.Comments.Count ?? 0;
        TalkCount.Text = talk > 0 ? talk.ToString("N0") : "";
        CommitsCount.Text = _local.Missing ? "" : _local.Commits.Count > 250 ? "250+" : _local.Commits.Count.ToString("N0");
        FilesCount.Text = _local.Missing ? "" : _local.Files.Count.ToString("N0");

        StaleText.Text = $"원격 {pr.Source} 에 내 PC 에 없는 새 커밋이 있음. 페치하면 맞춰짐";
        RenderTalk();
        RenderCommits();
        RenderFiles();
        ApplyTab();
    }

    private string Tab => CommitsTab.IsChecked == true ? "commits" : FilesTab.IsChecked == true ? "files" : "talk";

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_owner == null) return;
        ApplyTab();
    }

    private void ApplyTab()
    {
        var tab = Tab;
        var pr = Current;
        string? note = null, button = null;
        Action? act = null;
        if (pr == null) return;
        if (tab == "talk")
        {
            if (_review == null && !_loading && _error != null)
            {
                note = _needsLogin ? $"{_owner.Host?.Name} 에 로그인하면 대화를 보고 댓글을 달 수 있음" : $"{Word} 를 못 읽음\n{_error}";
                button = _needsLogin ? "로그인" : "다시 시도";
                act = _needsLogin ? async () => { if (await _owner.SignInAsync()) await ReloadAsync(); } : () => _ = ReloadAsync();
            }
        }
        else if (!_loading)
        {
            if (_local.Missing)
            {
                var remote = _owner.HostRemote ?? "원격";
                string which = _local.HeadSha == null ? pr.Source : pr.Target;
                note = $"내 PC 에 {remote}/{which} 가 없음. 페치하면 커밋과 바뀐 파일이 보임\n(다른 저장소(포크)에서 온 {Word} 면 브라우저에서 봐야 함)";
                button = "페치";
                act = () => _ = FetchAsync();
            }
            else if (tab == "commits" && _local.Commits.Count == 0) note = $"{pr.Target} 에 없는 커밋이 없음 (이미 다 들어감)";
            else if (tab == "files" && _local.Files.Count == 0) note = "바뀐 파일이 없음";
        }

        TalkScroll.Visibility = tab == "talk" && note == null ? Visibility.Visible : Visibility.Collapsed;
        CommitList.Visibility = tab == "commits" && note == null ? Visibility.Visible : Visibility.Collapsed;
        FilesPane.Visibility = tab == "files" && note == null ? Visibility.Visible : Visibility.Collapsed;
        BodyNote.Visibility = note != null ? Visibility.Visible : Visibility.Collapsed;
        BodyNoteText.Text = note ?? "";
        _bodyNoteAction = act;
        BodyNoteButton.Content = button;
        BodyNoteButton.Visibility = button != null ? Visibility.Visible : Visibility.Collapsed;
        Composer.Visibility = tab == "talk" && _review != null ? Visibility.Visible : Visibility.Collapsed;
        StaleBar.Visibility = tab != "talk" && IsStale ? Visibility.Visible : Visibility.Collapsed;
        if (tab == "files" && note == null && FileList.SelectedItem == null && FileList.Items.Count > 0) FileList.SelectedIndex = 0;
    }

    private void BodyNoteButton_Click(object sender, RoutedEventArgs e) => _bodyNoteAction?.Invoke();

    private void Fetch_Click(object sender, RoutedEventArgs e) => _ = FetchAsync();

    private async Task FetchAsync()
    {
        await _owner.FetchHostRemoteAsync();
        await ReloadLocalAsync();
    }

    // ---------- 상태 알약 (병합됨, 승인, 충돌 ...) ----------

    private void RenderPills(PullRequestDetail? d)
    {
        Pills.Children.Clear();
        if (d == null) return;
        if (d.State == "MERGED") Pill("", "병합됨", "AccentBrush", null);
        else if (!d.IsOpen) Pill("", "닫힘", "MutedBrush", null);
        if (d.Info.Draft) Pill(null, "초안", "MutedBrush", "초안: 아직 리뷰를 받을 준비가 안 됨");
        foreach (var p in d.Participants.Where(p => p.Vote != PrVote.None).Take(4))
        {
            bool ok = p.Vote == PrVote.Approved;
            Pill(ok ? "" : "", p.Name, ok ? "DoneTextBrush" : "HoldTextBrush", ok ? $"{p.Name} 승인함" : $"{p.Name} 변경 요청");
        }
        var waiting = d.Participants.Where(p => p.IsReviewer && p.Vote == PrVote.None).ToList();
        if (waiting.Count > 0) Pill("", $"리뷰 대기 {waiting.Count}", "MutedBrush", string.Join("\n", waiting.Select(w => w.Name)));
        if (!d.IsOpen) return;
        if (_local.Check is { } c)
        {
            if (c.Clean) Pill("", "충돌 없음", "DoneTextBrush", $"내 PC 에서 {d.Info.Target} 에 미리 합쳐 봄 (마지막 페치 기준)");
            else Pill("", $"충돌 {c.Conflicts.Count}", "DangerBrush", "충돌 나는 파일\n" + string.Join("\n", c.Conflicts));
        }
        if (d.Blocked is { } b) Pill("", b.Length > 26 ? b[..26] + "…" : b, "ProgressTextBrush", "서버: " + b);
    }

    private void Pill(string? glyph, string text, string brush, string? tip)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null)
        {
            var g = new TextBlock { Text = glyph, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 5, 0) };
            g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            g.SetResourceReference(TextBlock.ForegroundProperty, brush);
            stack.Children.Add(g);
        }
        var t = new TextBlock { Text = text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush == "MutedBrush" ? "SecondaryBrush" : brush);
        stack.Children.Add(t);
        var pill = new Border { CornerRadius = new CornerRadius(10), Height = 22, Padding = new Thickness(8, 0, 9, 0), Margin = new Thickness(0, 0, 6, 4), Child = stack, ToolTip = tip };
        pill.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        Pills.Children.Add(pill);
    }

    // ===================== 대화 =====================

    private void RenderTalk()
    {
        TalkPanel.Children.Clear();
        var pr = Current;
        if (pr == null) return;
        var d = _review?.Detail;

        // 설명 (맨 위)
        string desc = d == null ? (_loading ? "불러오는 중…" : "") : d.Description.Trim();
        TalkPanel.Children.Add(Entry(pr.Author.Length > 0 ? pr.Author : "?", null, desc.Length > 0 ? desc : "설명 없음", null, reply: false,
            label: "설명", muted: desc.Length == 0 || d == null));
        if (_review == null) return;

        var comments = _review.Comments;
        if (_review.CommentsError != null) TalkPanel.Children.Add(Muted($"댓글을 못 읽음: {_review.CommentsError}", 8));
        else if (comments.Count == 0) TalkPanel.Children.Add(Muted("아직 댓글이 없음. 아래에 첫 댓글을 남기면 됨", 14));

        // 답글은 첫 댓글 밑에 모음 (답글의 답글도 한 단계로)
        var byId = comments.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        string RootOf(PrComment c)
        {
            var cur = c;
            for (int guard = 0; cur.ParentId != null && byId.TryGetValue(cur.ParentId, out var parent) && guard < 50; guard++) cur = parent;
            return cur.Id;
        }
        var threads = comments.GroupBy(RootOf)
            .Select(g => (Root: byId[g.Key], Replies: g.Where(c => c.Id != g.Key).OrderBy(c => c.Created ?? DateTimeOffset.MinValue).ToList()))
            .OrderBy(t => t.Root.Created ?? DateTimeOffset.MinValue);
        foreach (var (root, replies) in threads)
        {
            var thread = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            thread.Children.Add(root.Body.Trim().Length == 0 && root.Vote != PrVote.None ? VoteLine(root) : Entry(root.Author, root.Created, root.Body, root, reply: false));
            if (replies.Count > 0)
            {
                var replyPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (var r in replies) replyPanel.Children.Add(Entry(r.Author, r.Created, r.Body, r, reply: true));
                var rule = new Border { BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0), Margin = new Thickness(13, 0, 0, 0), Child = replyPanel };
                rule.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                thread.Children.Add(rule);
            }
            TalkPanel.Children.Add(thread);
        }
    }

    // 승인/변경 요청만 한 리뷰 (본문 없음): 한 줄
    private FrameworkElement VoteLine(PrComment c)
    {
        bool ok = c.Vote == PrVote.Approved;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var circle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left };
        circle.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        var g = new TextBlock { Text = ok ? "" : "", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        g.SetResourceReference(TextBlock.ForegroundProperty, ok ? "DoneTextBrush" : "HoldTextBrush");
        circle.Child = g;
        var text = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(Txt(c.Author, "TextBrush", bold: true));
        text.Inlines.Add(Txt(ok ? " 님이 승인함" : " 님이 변경을 요청함", "SecondaryBrush"));
        if (c.Created is { } when) text.Inlines.Add(Txt($" · {Ui.When(when)}", "MutedBrush", size: 11.5));
        Grid.SetColumn(text, 1);
        grid.Children.Add(circle);
        grid.Children.Add(text);
        return grid;
    }

    // 댓글 하나: [얼굴] 이름 · 언제 ............ 답글
    //                   (파일:줄)
    //                   본문
    private FrameworkElement Entry(string author, DateTimeOffset? when, string body, PrComment? comment, bool reply, string? label = null, bool muted = false)
    {
        double face = reply ? 22 : 28;
        var grid = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, reply ? 12 : 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(face + 10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Avatar(author, face));

        var content = new StackPanel();
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        var header = new DockPanel { LastChildFill = true, MinHeight = reply ? 20 : 24 };
        Button? replyButton = null;
        if (comment != null)
        {
            replyButton = new Button { Content = "답글", FontSize = 11.5, Padding = new Thickness(7, 2, 7, 2), Opacity = 0, VerticalAlignment = VerticalAlignment.Center };
            replyButton.SetResourceReference(FrameworkElement.StyleProperty, "TextButton");
            replyButton.Click += (_, _) => StartReply(comment);
            DockPanel.SetDock(replyButton, Dock.Right);
            header.Children.Add(replyButton);
        }
        var who = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        who.Inlines.Add(Txt(author, "TextBrush", bold: true, size: reply ? 12 : 12.5));
        if (label != null) who.Inlines.Add(Txt($" · {label}", "MutedBrush", size: 11.5));
        if (comment?.Vote == PrVote.Approved) who.Inlines.Add(Txt("  승인함", "DoneTextBrush", size: 11.5));
        else if (comment?.Vote == PrVote.ChangesRequested) who.Inlines.Add(Txt("  변경 요청", "HoldTextBrush", size: 11.5));
        if (when is { } w)
        {
            var time = Txt($" · {Ui.When(w)}", "MutedBrush", size: 11.5);
            who.Inlines.Add(time);
            who.ToolTip = Ui.FullTime(w);
            ToolTipService.SetInitialShowDelay(who, 900);
        }
        header.Children.Add(who);
        content.Children.Add(header);

        // 파일 줄에 단 댓글: 어느 파일 몇째 줄
        if (comment?.Path is { Length: > 0 } path && comment.ParentId == null)
        {
            var name = path.Contains('/') ? path[(path.LastIndexOf('/') + 1)..] : path;
            var where = new TextBlock { Text = comment.Line is int line ? $"{name} : {line}" : name, FontSize = 11 };
            where.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            where.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            var chip = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(0, 3, 0, 2), HorizontalAlignment = HorizontalAlignment.Left, Child = where, Cursor = Cursors.Hand, ToolTip = $"{path}\n눌러서 파일 보기" };
            chip.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
            chip.MouseLeftButtonUp += (_, _) => ShowFile(path);
            content.Children.Add(chip);
        }

        var bodyView = Body(body, muted);
        bodyView.Margin = new Thickness(0, 2, 0, 0);
        content.Children.Add(bodyView);

        // 답글 버튼은 마우스를 올렸을 때만 (조용한 화면)
        if (replyButton != null)
        {
            grid.MouseEnter += (_, _) => replyButton.Opacity = 1;
            grid.MouseLeave += (_, _) => replyButton.Opacity = 0;
            var menu = new ContextMenu();
            var replyItem = new MenuItem { Header = "답글 달기" };
            replyItem.Click += (_, _) => StartReply(comment!);
            var copyItem = new MenuItem { Header = "본문 복사" };
            copyItem.Click += (_, _) => Copy(body);
            menu.Items.Add(replyItem);
            menu.Items.Add(copyItem);
            grid.ContextMenu = menu;
        }
        return grid;
    }

    private static Run Txt(string text, string brush, bool bold = false, double size = 12.5)
    {
        var r = new Run(text) { FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        r.SetResourceReference(TextElement.ForegroundProperty, brush);
        return r;
    }

    private static Border Avatar(string name, double size)
    {
        var letter = name.Trim().Length > 0 ? char.ToUpperInvariant(name.Trim()[0]).ToString() : "?";
        var t = new TextBlock { Text = letter, FontSize = Math.Round(size * 0.42), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = t, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = name };
        b.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        return b;
    }

    private static TextBlock Muted(string text, double top)
    {
        var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(38, top, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        return t;
    }

    // 본문: 문단 + ``` 코드 블록 + > 인용 (마크다운은 이 정도만)
    private static StackPanel Body(string text, bool muted)
    {
        var panel = new StackPanel();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var buf = new List<string>();
        bool code = false;

        void Paragraphs()
        {
            if (buf.Count == 0) return;
            var blocks = string.Join("\n", buf).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
            buf.Clear();
            foreach (var raw in blocks)
            {
                var block = raw.Trim('\n');
                if (block.Trim().Length == 0) continue;
                bool quote = block.Split('\n').All(l => l.TrimStart().StartsWith('>'));
                var t = new TextBlock
                {
                    Text = quote ? string.Join("\n", block.Split('\n').Select(l => l.TrimStart().TrimStart('>').TrimStart())) : block,
                    FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, panel.Children.Count > 0 ? 8 : 0, 0, 0),
                };
                t.SetResourceReference(TextBlock.ForegroundProperty, muted ? "WaitingBrush" : quote ? "SecondaryBrush" : "TextBrush");
                if (quote)
                {
                    t.FontSize = 12.5;
                    var bar = new Border { BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Margin = t.Margin, Child = t };
                    t.Margin = new Thickness(0);
                    bar.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
                    panel.Children.Add(bar);
                }
                else panel.Children.Add(t);
            }
        }
        void Code()
        {
            var t = new TextBlock { Text = string.Join("\n", buf), FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            buf.Clear();
            t.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, panel.Children.Count > 0 ? 8 : 0, 0, 0), Child = t };
            box.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
            panel.Children.Add(box);
        }
        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```"))
            {
                if (code) Code();
                else Paragraphs();
                code = !code;
                continue;
            }
            buf.Add(line);
        }
        if (code) Code();
        else Paragraphs();
        return panel;
    }

    // ---------- 댓글 쓰기 ----------

    private void StartReply(PrComment comment)
    {
        _replyTo = comment;
        ShowReply();
        TalkTab.IsChecked = true;
        Dispatcher.BeginInvoke(() => CommentBox.Focus(), DispatcherPriority.Input);
    }

    private void ShowReply()
    {
        if (_replyTo is { } c)
        {
            // 원래: 인용(>)만 빼고 첫 줄 -> 코드 블록(```)으로 시작하면 "```csharp" 가 보여서 코드 블록 안쪽도 뺌
            var first = FirstProseLine(c.Body);
            ReplyText.Text = $"{c.Author} 에게 답글" + (first.Length > 0 ? $" · {first}" : "");
            ReplyChip.Visibility = Visibility.Visible;
        }
        else ReplyChip.Visibility = Visibility.Collapsed;
        CommentBox.Tag = _replyTo != null ? "답글 쓰기 · Ctrl+Enter 로 보내기, Esc 로 그만" : "댓글 쓰기 · Ctrl+Enter 로 보내기";
    }

    // 답글 칩에 보여줄 첫 글 줄 (인용, 코드 블록, 빈 줄 건너뜀)
    internal static string FirstProseLine(string body)
    {
        var inCode = false;
        foreach (var raw in body.Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith("```")) { inCode = !inCode; continue; }
            if (inCode || l.Length == 0 || l.StartsWith('>')) continue;
            return l;
        }
        return "";
    }

    private void CancelReply_Click(object sender, RoutedEventArgs e)
    {
        _replyTo = null;
        ShowReply();
    }

    private void CommentBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateSend();

    private void UpdateSend() => SendButton.IsEnabled = !_sending && CommentBox.Text.Trim().Length > 0;

    private void CommentBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            _ = SendAsync();
        }
        else if (e.Key == Key.Escape && _replyTo != null)
        {
            e.Handled = true;
            _replyTo = null;
            ShowReply();
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => _ = SendAsync();

    public async Task<bool> SendAsync()
    {
        var text = CommentBox.Text.Replace("\r\n", "\n").Trim();
        var pr = Current;
        if (text.Length == 0 || pr == null || _sending) return false;
        _sending = true;
        UpdateSend();
        CommentBox.IsReadOnly = true;
        SendButton.Content = "보내는 중…";
        var replyTo = _replyTo;
        bool ok = await _owner.AddPrCommentAsync(pr.Number, text, replyTo);
        _sending = false;
        CommentBox.IsReadOnly = false;
        SendButton.Content = "보내기";
        if (ok)
        {
            CommentBox.Text = "";
            _replyTo = null;
            ShowReply();
            await LoadAsync(pr, quiet: true);
            if (replyTo == null) TalkScroll.ScrollToEnd();
        }
        UpdateSend();
        return ok;
    }

    // ===================== 커밋 / 파일 =====================

    private void RenderCommits()
    {
        var rows = _local.Commits.Take(250).Select(c => new PrCommitRow { Commit = c }).ToList();
        if (CommitList.ItemsSource is List<PrCommitRow> old && old.Select(r => r.Commit.Sha).SequenceEqual(rows.Select(r => r.Commit.Sha))) return;
        CommitList.ItemsSource = rows;
    }

    private void CommitList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CommitList.SelectedItem is PrCommitRow row) _owner.ShowCommitInHistory(row.Commit.Sha);
    }

    private void RenderFiles()
    {
        var counts = (_review?.Comments ?? new List<PrComment>()).Where(c => c.Path != null).GroupBy(c => c.Path!).ToDictionary(g => g.Key, g => g.Count());
        var rows = _local.Files.Select(f => new PrFileRow { Change = f, CommentCount = counts.GetValueOrDefault(f.Path) }).ToList();
        var key = _local.HeadSha + "|" + string.Join(",", rows.Select(r => r.Change.Path + ":" + r.CommentCount));
        if (key == _filesKey) return;
        _filesKey = key;
        var selected = (FileList.SelectedItem as PrFileRow)?.Change.Path;
        FileList.ItemsSource = rows;
        var again = rows.FirstOrDefault(r => r.Change.Path == selected);
        if (again != null) FileList.SelectedItem = again;
        else Diff.Clear(rows.Count > 0 ? "파일을 고르면 바뀐 내용이 보임" : null);
    }

    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FileList.SelectedItem is not PrFileRow row) return;
        var local = _local;
        try
        {
            var diff = await _owner.GetPrFileDiffAsync(local, row.Change);
            if (!ReferenceEquals(FileList.SelectedItem, row)) return;
            if (diff == null) Diff.Clear();
            else Diff.Show(diff, DiffMode.ReadOnly);
        }
        catch (Exception ex)
        {
            Diff.Clear("diff 를 읽지 못함: " + ex.Message);
        }
    }

    private void ShowFile(string path)
    {
        FilesTab.IsChecked = true;
        var row = (FileList.ItemsSource as List<PrFileRow>)?.FirstOrDefault(r => r.Change.Path == path);
        if (row != null)
        {
            FileList.SelectedItem = row;
            FileList.ScrollIntoView(row);
        }
    }

    // ===================== 버튼 =====================

    private void Browser_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { Url.Length: > 0 } pr) Ui.OpenUrl(pr.Url);
    }

    private void Approve_Click(object sender, RoutedEventArgs e) => _ = ToggleApprovalAsync();

    public async Task ToggleApprovalAsync()
    {
        if (_review?.Detail is not { } d || _busy || _pr == null) return;
        bool approve = !d.ApprovedByMe;
        if (!approve && _owner.Host?.Kind == HostKind.GitHub) return;
        _busy = true;
        Render();
        bool ok = await _owner.SetApprovalAsync(d, approve);
        _busy = false;
        if (ok) await LoadAsync(_pr, quiet: true);
        else Render();
    }

    private void Merge_Click(object sender, RoutedEventArgs e) => _ = MergeAsync();

    public async Task MergeAsync()
    {
        if (_review == null || _busy || _pr == null) return;
        _busy = true;
        Render();
        bool merged;
        try { merged = await _owner.MergePullRequestAsync(_review, _local); }
        finally { _busy = false; }
        if (merged) await LoadAsync(_pr, quiet: true);
        else Render();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var pr = Current;
        if (pr == null) return;
        var menu = MoreButton.ContextMenu!;
        menu.Items.Clear();
        void Item(string header, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        Item($"{pr.Source} 브랜치로 바꾸기", () => _ = _owner.CheckoutPullRequestAsync(pr), _owner.Status.Branch != pr.Source);
        Item("히스토리에서 보기", () => { if (_local.HeadSha != null) _owner.ShowCommitInHistory(_local.HeadSha); }, _local.HeadSha != null);
        menu.Items.Add(new Separator());
        Item("링크 복사", () => Copy(pr.Url), pr.Url.Length > 0);
        Item("새로 읽기 (F5)", () => _ = ReloadAllAsync());
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static void Copy(string text)
    {
        try { Clipboard.SetText(text); } catch { }
    }

    // ===================== 점검 모드용 =====================

    public bool IsLoadingForTest => _loading;
    public int ListCountForTest => List.Items.Count;
    public int? SelectedNumberForTest => Current?.Number;
    public int CommentCountForTest => _review?.Comments.Count ?? -1;
    public int ThreadCountForTest => TalkPanel.Children.Count;
    public int CommitCountForTest => _local.Commits.Count;
    public int FileCountForTest => FileList.Items.Count;
    public MergeCheck? MergeCheckForTest => _local.Check;
    public PrReview? ReviewForTest => _review;
    public DiffView DiffViewForTest => Diff;
    public string ApproveTextForTest => ApproveText.Text;
    public IReadOnlyList<string> PillsForTest => Pills.Children.OfType<Border>()
        .Select(b => ((StackPanel)b.Child).Children.OfType<TextBlock>().Last().Text).ToList();   // 아이콘 글자 빼고 글자만

    public async Task SelectForTest(int number)
    {
        Select(number);
        for (int i = 0; i < 100 && (_loading || Current?.Number != number); i++) await Task.Delay(50);
    }

    public void ShowTabForTest(string tab) => (tab == "files" ? FilesTab : tab == "commits" ? CommitsTab : TalkTab).IsChecked = true;

    public void ReplyToForTest(PrComment c) => StartReply(c);

    public string ReplyChipForTest => ReplyChip.Visibility == Visibility.Visible ? ReplyText.Text : "";

    public void SetCommentForTest(string text) => CommentBox.Text = text;
}
