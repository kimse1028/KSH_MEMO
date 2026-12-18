using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 서버에서 읽은 PR 하나 (상세 + 댓글). 댓글을 못 읽었으면 CommentsError
public sealed record PrReview(PullRequestDetail Detail, List<PrComment> Comments, string? CommentsError = null);

// 내 PC 에서 본 PR (페치해 둔 원격 브랜치로 계산): 들어갈 커밋, 바뀐 파일, 충돌 미리 확인
public sealed record PrLocal(string? HeadSha, string? TargetSha, string? BaseSha, List<CommitInfo> Commits, List<FileChange> Files, MergeCheck? Check)
{
    public static readonly PrLocal Empty = new(null, null, null, new(), new(), null);
    public bool Missing => HeadSha == null || TargetSha == null;
}

// 저장소 탭의 PR 보기 쪽: 서버에서 읽기, 댓글, 승인, 병합 시트 (v0.4)
public partial class RepoView
{
    // 점검 모드: 인터넷 대신 이 가짜 서버로 (null 이면 진짜 서버)
    public static HttpMessageHandler? HttpForTest { get; set; }

    // 앱 안에서 PR 을 볼 수 있나 (GitHub / Bitbucket 은 API 가 있음, GitLab 은 브라우저로)
    public bool CanReview => _host?.HasApi == true;

    public IReadOnlyList<PullRequestInfo> OpenPullRequests => _prs;

    private async Task<PullRequestClient> ReviewClientAsync()
    {
        var host = _host ?? throw new InvalidOperationException("PR 서비스가 연결된 Remote가 없음");
        if (HttpForTest != null) return new PullRequestClient(host, new HostCredential("snapshot", "token"), HttpForTest);
        var cred = await FindCredentialAsync(host);
        if (cred == null && host.Kind != HostKind.GitHub) throw new HostApiException(401, $"{host.Name} 로그인이 필요함");
        return new PullRequestClient(host, cred);
    }

    public async Task<PrReview> LoadReviewAsync(int number)
    {
        var client = await ReviewClientAsync();
        var detailTask = client.GetDetailAsync(number);
        var commentsTask = client.GetCommentsAsync(number);
        var detail = await detailTask;
        try
        {
            return new PrReview(detail, await commentsTask);
        }
        catch (HostApiException ex)
        {
            // 댓글만 못 읽음 (권한 등): PR 내용은 보여줌
            return new PrReview(detail, new List<PrComment>(), ex.Message);
        }
    }

    // 페치해 둔 원격 브랜치로 PR 을 계산 (서버에 안 물어봄)
    public async Task<PrLocal> LoadPrLocalAsync(PullRequestInfo pr)
    {
        var remote = _hostRemote;
        if (remote == null) return PrLocal.Empty;
        var headTask = Repo.ResolveCommitAsync($"refs/remotes/{remote}/{pr.Source}");
        var targetTask = Repo.ResolveCommitAsync($"refs/remotes/{remote}/{pr.Target}");
        var head = await headTask;
        var target = await targetTask;
        if (head == null || target == null) return new PrLocal(head, target, null, new(), new(), null);

        var commitsTask = Repo.GetCommitsBetweenAsync(target, head, 251);
        var baseTask = Repo.GetMergeBaseAsync(target, head);
        var checkTask = Repo.CheckMergeAsync(target, head);
        var commits = await commitsTask;
        var mergeBase = await baseTask;
        var check = await checkTask;
        var files = new List<FileChange>();
        if (mergeBase != null)
        {
            try { files = await Repo.GetCommitFilesAsync(head, mergeBase); }
            catch (GitException) { }
        }
        return new PrLocal(head, target, mergeBase, commits, files, check);
    }

    public async Task<FileDiff?> GetPrFileDiffAsync(PrLocal local, FileChange file)
        => local.HeadSha == null ? null : await Repo.GetCommitFileDiffAsync(local.HeadSha, local.BaseSha, file);

    // 서버 오류를 알림으로. 로그인 문제면 로그인 버튼
    private void ShowReviewError(string title, Exception ex)
    {
        if (ex is HostApiException { IsAuth: true } && _host != null && HttpForTest == null)
            Main.ShowToast(title, ex.Message, ToastKind.Error, "로그인", () => _ = SignInAsync());
        else Main.ShowError(title, ex.Message);
    }

    // ===================== 댓글 / 승인 =====================

    public async Task<bool> AddPrCommentAsync(int number, string text, PrComment? replyTo)
    {
        try
        {
            var client = await ReviewClientAsync();
            await client.AddCommentAsync(number, text, replyTo);
            return true;
        }
        catch (Exception ex)
        {
            ShowReviewError("댓글을 못 달았음", ex);
            return false;
        }
    }

    public async Task<bool> SetApprovalAsync(PullRequestDetail detail, bool approve)
    {
        try
        {
            var client = await ReviewClientAsync();
            await client.ApproveAsync(detail, approve);
            Main.ShowToast(approve ? $"#{detail.Info.Number} 승인함" : $"#{detail.Info.Number} 승인 취소함", detail.Info.Title, ToastKind.Success,
                say: approve ? KshVoice.SayOrNull("source.pr.approved", detail.Info.Number) : KshVoice.SayOrNull("source.pr.unapproved", detail.Info.Number));
            return true;
        }
        catch (Exception ex)
        {
            ShowReviewError(approve ? "승인 못 함" : "승인 취소 못 함", ex);
            return false;
        }
    }

    // ===================== 병합 시트 =====================

    private Sheet? _mergeSheet;
    private Action? _resolveFromSheetForTest;
    public Task PrResolveTask { get; private set; } = Task.CompletedTask;
    private Action<MergeKind>? _chooseMergeForTest;
    private Action? _toggleGuideForTest;

    // 병합하면 true. local 은 PR 화면이 계산해 둔 것 (충돌 미리 확인)
    public async Task<bool> MergePullRequestAsync(PrReview review, PrLocal? local)
    {
        var host = _host;
        var d = review.Detail;
        var pr = d.Info;
        if (host == null) return false;
        string word = host.PullRequestWord;

        var sheet = new Sheet($"{word} Merge")
        {
            Message = $"#{pr.Number} {pr.Title}", Width = 600, PrimaryText = "Merge",
            ExtraText = pr.Url.Length > 0 ? "브라우저에서 열기" : null,
            OnExtra = pr.Url.Length > 0 ? () => { Ui.OpenUrl(pr.Url); return Task.FromResult<string?>(null); } : null,
        };

        TextBlock Bold(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return t;
        }
        sheet.Add(Route(Chip(Bold(pr.Source), "보내는 Branch"), Chip(Bold(pr.Target), "받는 Branch")), 14);

        // ---------- 지금 상태 (충돌, 서버가 막은 이유, 승인) ----------
        var status = new StackPanel();
        void Say(string glyph, string text, string brush)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var g = new TextBlock { Text = glyph, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
            g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            g.SetResourceReference(TextBlock.ForegroundProperty, brush);
            var t = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush == "DoneTextBrush" ? "SecondaryBrush" : brush);
            Grid.SetColumn(t, 1);
            row.Children.Add(g);
            row.Children.Add(t);
            status.Children.Add(row);
        }
        bool outdated = local is { HeadSha: { } lh } && d.HeadSha is { Length: > 0 } sh && !lh.StartsWith(sh, StringComparison.OrdinalIgnoreCase) && !sh.StartsWith(lh, StringComparison.OrdinalIgnoreCase);
        if (local?.Check is { } check)
        {
            if (check.Clean) Say("", outdated ? KshVoice.Say("source.check.cleanOld") : KshVoice.Say("source.check.clean"), "DoneTextBrush");   // 원래: "충돌 없음 (마지막 Fetch 기준)" / "충돌 없음 (내 PC 에서 미리 합쳐 봄)"
            else
            {
                Say("", $"충돌 나는 파일 {check.Conflicts.Count}개: {string.Join(", ", check.Conflicts.Take(4).Select(System.IO.Path.GetFileName))}"
                + (check.Conflicts.Count > 4 ? " …" : "") + "\n" + KshVoice.Say("source.check.fixFirst", pr.Source, pr.Target), "DangerBrush");   // 원래 둘째 줄: $"먼저 {pr.Source} 에 {pr.Target} 을 Merge해서 충돌을 풀고 Push해야 Merge됨"
                // 내 PC 에서 바로: 보내는 브랜치로 바꾸고 받는 브랜치를 병합 -> 3단 화면
                var fix = new Button { Content = "내 PC 에서 충돌 풀기", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, -3, 0, 6) };
                fix.SetResourceReference(FrameworkElement.StyleProperty, "TextButton");
                fix.ToolTip = $"{pr.Source} 로 바꾸고 최신 {pr.Target} 을 Merge해서 충돌 풀기 화면을 엶";
                fix.Click += (_, _) =>
                {
                    Main.CancelSheetForTest();
                    PrResolveTask = ResolvePrConflictsAsync(pr);
                };
                status.Children.Add(fix);
                _resolveFromSheetForTest = () => fix.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
        }
        else if (local?.Missing != false) Say("", KshVoice.Say("source.check.needFetch"), "MutedBrush");   // 원래: "충돌 여부는 Fetch한 뒤에 미리 확인할 수 있음"
        else Say("", KshVoice.Say("source.check.oldGit"), "MutedBrush");   // 원래: "이 PC 의 git 은 충돌 미리 확인을 못 함 (git 2.38 이상 필요). 서버가 Merge할 때 확인함"
        if (outdated) Say("", KshVoice.Say("source.check.stale", pr.Source), "ProgressTextBrush");   // 원래: $"Remote {pr.Source} 에 내 PC 에 없는 Commit이 있음. 서버는 최신 Commit으로 Merge함"
        if (d.Blocked is { } blocked) Say("", "서버: " + blocked, "ProgressTextBrush");
        else if (d.Mergeable == false) Say("", KshVoice.Say("source.check.notMergeable"), "ProgressTextBrush");   // 원래: "서버가 아직 Merge할 수 없다고 함"
        int reviewers = d.Participants.Count(p => p.IsReviewer);
        if (d.Approvals > 0 || reviewers > 0)
            Say(d.ChangesRequested > 0 ? "" : "", $"승인 {d.Approvals}" + (reviewers > 0 ? $" / 리뷰어 {reviewers}" : "")
                + (d.ChangesRequested > 0 ? $" · 변경 요청 {d.ChangesRequested}" : ""), d.ChangesRequested > 0 ? "HoldTextBrush" : "DoneTextBrush");
        sheet.Add(status, 12);

        // ---------- 병합 방식 (서버에서 켠 것만) ----------
        // [병합 방식 ........ 고르는 법] : 누르면 고르는 기준이 펼쳐짐
        var caption = Caption("Merge 방식");
        caption.FontWeight = FontWeights.SemiBold;
        caption.VerticalAlignment = VerticalAlignment.Center;
        var guideButton = new Button { Content = "고르는 법", FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -4, -8, -4) };
        guideButton.SetResourceReference(FrameworkElement.StyleProperty, "TextButton");
        var captionRow = new Grid();
        captionRow.Children.Add(caption);
        captionRow.Children.Add(guideButton);
        sheet.Add(captionRow, 8);
        var guide = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 11), Visibility = Visibility.Collapsed };
        guide.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
        var guideText = new StackPanel();
        foreach (var (head, text) in MergeGuide)
        {
            var t = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, guideText.Children.Count > 0 ? 6 : 0, 0, 0) };
            var h = new System.Windows.Documents.Run(head) { FontWeight = FontWeights.SemiBold };
            h.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
            var r = new System.Windows.Documents.Run("  " + text);
            r.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "SecondaryBrush");
            t.Inlines.Add(h);
            t.Inlines.Add(r);
            guideText.Children.Add(t);
        }
        guide.Child = guideText;
        sheet.Add(guide, 8);
        _toggleGuideForTest = () => guideButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        guideButton.Click += (_, _) =>
        {
            bool show = guide.Visibility != Visibility.Visible;
            guide.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            guideButton.Content = show ? "접기" : "고르는 법";
        };
        var cards = new List<(RadioButton Button, MergeOption Option)>();
        foreach (var option in d.MergeOptions)
        {
            var name = new TextBlock { Text = option.Name, FontSize = 13, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(name);
            if (option.IsDefault)
            {
                var tag = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                tag.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                var tagText = new TextBlock { Text = "저장소 기본", FontSize = 10.5, FontWeight = FontWeights.SemiBold };
                tagText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                tag.Child = tagText;
                head.Children.Add(tag);
            }
            var summary = new TextBlock { Text = MergeSummary(option), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, LineHeight = 17, Margin = new Thickness(0, 3, 0, 0) };
            summary.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(head);
            text.Children.Add(summary);
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(text);
            var diagram = new MergeDiagram(option.Kind) { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(diagram, 1);
            content.Children.Add(diagram);
            var button = new RadioButton { Content = content, GroupName = "merge-" + pr.Number, IsChecked = option.IsDefault, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            DescribeOption(button, option);
            sheet.Add(button, 6);
            cards.Add((button, option));
        }

        // ---------- 커밋 메시지 (새 커밋을 만드는 방식만). 비우면 서버 기본 메시지 ----------
        var messageGroup = sheet.Group();
        sheet.Into = messageGroup;
        var spacer = new Border { Height = 6 };
        sheet.Add(spacer, 0);
        TextBox? titleBox = null;
        TextBox messageBox;
        if (host.Kind == HostKind.GitHub)
        {
            titleBox = sheet.Field("Commit 제목", "", "");
            messageBox = sheet.Field("Commit 설명", "", "", multiline: true);
        }
        else messageBox = sheet.Field("Commit 메시지", "", "", multiline: true);
        sheet.Into = null;

        CheckBox? delete = null;
        if (d.CanDeleteSource)
        {
            delete = sheet.Check($"Merge 뒤 Remote의 {pr.Source} Branch 지우기", d.DeleteSourceDefault || AppSettings.Current.PrCloseSourceBranch);
            delete.ToolTip = "서버의 Branch만 지움. 내 PC 의 같은 이름 Branch는 그대로 둠";
        }

        // 글자 칸이 아니라 [병합] 버튼에 포커스 (메시지는 고칠 때만)
        if (cards.Count > 0) sheet.Focus(cards[0].Button);

        MergeOption Chosen() => cards.FirstOrDefault(c => c.Button.IsChecked == true).Option ?? d.MergeOptions[0];
        void OnChosen()
        {
            var o = Chosen();
            messageGroup.Visibility = o.WritesCommit ? Visibility.Visible : Visibility.Collapsed;
            // 비워 두면 들어갈 메시지를 흐린 글자로 보여줌
            string squashTitle = $"{pr.Title} (#{pr.Number})";
            (string title, string body) hint = (host.Kind, o.Kind) switch
            {
                (HostKind.GitHub, MergeKind.Squash) => (squashTitle, KshVoice.Say("source.sheet.squashHint")),   // 원래: "비우면 Commit 메시지들을 모아서 씀"
                (HostKind.GitHub, _) => ($"Merge pull request #{pr.Number} from {host.Owner}/{pr.Source}", pr.Title),
                (HostKind.BitbucketCloud, _) => ("", $"비우면 Bitbucket 기본 메시지 (Merged in {pr.Source} (pull request #{pr.Number}) …)"),
                _ => ("", $"비우면 Bitbucket 기본 메시지 (Pull request #{pr.Number}: {pr.Title} …)"),
            };
            if (titleBox != null) titleBox.Tag = hint.title;
            messageBox.Tag = hint.body;
            sheet.SetPrimaryText(o.Kind switch
            {
                MergeKind.Squash or MergeKind.SquashFastForwardOnly => "Squash Merge",
                MergeKind.Rebase => "Rebase Merge",
                MergeKind.FastForwardOnly => "Fast-forward Merge",
                _ => "Merge",
            });
        }
        foreach (var (button, _) in cards) button.Checked += (_, _) => OnChosen();
        _chooseMergeForTest = kind =>
        {
            var card = cards.FirstOrDefault(c => c.Option.Kind == kind);
            if (card.Button != null) card.Button.IsChecked = true;
        };

        MergeOutcome? outcome = null;
        MergeOption? used = null;
        sheet.OnConfirm = async () =>
        {
            used = Chosen();
            sheet.Progress($"{used.Name} 하는 중…");
            try
            {
                var client = await ReviewClientAsync();
                if (HttpForTest == null) client.MergePollInterval = TimeSpan.FromSeconds(2);
                outcome = await client.MergeAsync(d, new MergeRequest(used.Id.Length > 0 ? used.Id : null,
                    used.WritesCommit ? titleBox?.Text : null, used.WritesCommit ? messageBox.Text.Replace("\r\n", "\n") : null, delete?.IsChecked == true));
                if (delete != null)
                {
                    AppSettings.Current.PrCloseSourceBranch = delete.IsChecked == true;
                    AppSettings.Save();
                }
                return null;
            }
            catch (HostApiException ex)
            {
                return ex.Message;
            }
        };

        _mergeSheet = sheet;
        var shown = Main.ShowSheetAsync(sheet);
        OnChosen();
        bool ok = await shown;
        _mergeSheet = null;
        _chooseMergeForTest = null;
        _toggleGuideForTest = null;
        if (!ok || outcome == null || used == null) return false;

        // 목록에서 바로 빼고, 원격을 페치해서 내 PC 기록에도 보이게
        _prs = _prs.Where(p => p.Number != pr.Number).ToList();
        FillPullRequests();
        bool onTarget = Status.Branch == pr.Target;
        var detail = $"{used.Name} · {pr.Source} → {pr.Target}" + (outcome.Note != null ? "\n" + outcome.Note : "");
        Main.ShowToast($"#{pr.Number} Merge 완료", detail, outcome.Note != null ? ToastKind.Info : ToastKind.Success,
            onTarget ? "Pull" : null, onTarget ? () => _ = PullAsync() : null, say: KshVoice.SayOrNull("source.pr.merged", pr.Number));
        if (HttpForTest == null && _hostRemote is { } remote) _ = AfterMergeAsync(remote);
        return true;
    }

    // 병합 시트의 "고르는 법"
    // v3.3.1 말투: 고정 배열(static readonly)이던 것을 열 때마다 만듦 (말투 스위치·캐릭터를 바로 따라감). 원래 글은 source.guide.* 의 plain
    private static (string Head, string Text)[] MergeGuide => new[]
    {
        ("기능 Branch → develop", KshVoice.Say("source.guide.squash")),
        ("develop → main (배포)", KshVoice.Say("source.guide.mergeCommit")),
        ("Rebase / Fast-forward", KshVoice.Say("source.guide.rebase")),
    };

    // v3.3.1 말투: Merge 방식 카드 설명. 말투를 끄면 Core 의 원래 글(option.Summary) 그대로
    private static string MergeSummary(MergeOption option) => option.Kind switch
    {
        MergeKind.MergeCommit => KshVoice.SayOrNull("source.mergeKind.mergeCommit"),
        MergeKind.FastForwardOrMerge => KshVoice.SayOrNull("source.mergeKind.ffOrMerge"),
        MergeKind.FastForwardOnly => KshVoice.SayOrNull("source.mergeKind.ffOnly"),
        MergeKind.Rebase => KshVoice.SayOrNull("source.mergeKind.rebase"),
        MergeKind.RebaseMerge => KshVoice.SayOrNull("source.mergeKind.rebaseMerge"),
        MergeKind.Squash => KshVoice.SayOrNull("source.mergeKind.squash"),
        MergeKind.SquashFastForwardOnly => KshVoice.SayOrNull("source.mergeKind.squashFfOnly"),
        _ => KshVoice.SayOrNull("source.mergeKind.server"),
    } ?? option.Summary;

    // ===================== PR 충돌을 내 PC 에서 풀기 =====================
    // 1) (작업 중 변경은 스태시) 2) 페치 3) 보내는 브랜치로 바꾸고 원격과 맞춤 4) 원격 받는 브랜치를 병합 -> 충돌이면 3단 화면
    // 다 풀고 [이어가기] -> 병합 커밋 -> 알림의 [푸시] 로 PR 에 반영
    internal async Task ResolvePrConflictsAsync(PullRequestInfo pr)
    {
        if (Status.State != RepoState.Clean || Status.Conflicted.Count > 0)
        {
            ShowChanges();
            Main.ShowToast("이미 진행 중인 작업이 있음", KshVoice.Say("source.tip.finishFirst"), say: KshVoice.SayOrNull("source.busy"));
            return;
        }
        var remote = _hostRemote ?? DefaultRemote;
        int dirty = Status.Staged.Count + Status.Unstaged.Count(f => f.Kind != ChangeKind.Untracked);
        var sheet = new Sheet($"#{pr.Number} 충돌을 내 PC 에서 풀기")
        {
            Message = KshVoice.Say("source.msg.prResolve", pr.Source, pr.Target),
            PrimaryText = dirty > 0 ? "Stash하고 시작" : "시작", Width = 500,
        };
        var steps = new StackPanel();
        string[] lines =
        {
            $"{remote} 에서 Fetch",
            Status.Branch == pr.Source ? $"지금 Branch {pr.Source} 그대로" : $"{pr.Source} 로 바꾸기 (Remote보다 뒤처졌으면 맞춤)",
            $"{remote}/{pr.Target} 을 Merge → 충돌 풀기 화면",
            "다 풀면 위의 [이어가기] → [Push]",
        };
        for (int k = 0; k < lines.Length; k++)
        {
            var row = new TextBlock { Text = $"{k + 1}.  {lines[k]}", FontSize = 12.5, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            row.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            steps.Children.Add(row);
        }
        sheet.Add(steps, dirty > 0 ? 10 : 0);
        if (dirty > 0) sheet.Note(KshVoice.Say("source.msg.prStash", dirty));
        if (!await Main.ShowSheetAsync(sheet)) return;

        if (dirty > 0 && !await RunAsync("Stash", () => Repo.StashPushAsync($"PR #{pr.Number} 충돌 풀기 전", includeUntracked: false))) return;
        await FetchHostRemoteAsync();
        if (Status.Branch != pr.Source)
        {
            await CheckoutPullRequestAsync(pr);
            if (Status.Branch != pr.Source) return;   // 못 바꿈 (알림은 이미 뜸)
        }
        if (Status.Behind > 0 && Status.Upstream is { } upstream)
        {
            if (Status.Ahead > 0)
            {
                Main.ShowToast($"{pr.Source} 가 Remote와 갈라져 있음", KshVoice.Say("source.tip.pullFirst"), ToastKind.Error, "Pull", () => _ = PullAsync(), say: KshVoice.SayOrNull("source.diverged", pr.Source));
                return;
            }
            if (!await RunAsync("Remote와 맞추기", () => Repo.MergeAsync(upstream, MergeMode.FastForwardOnly))) return;
        }
        var target = $"{remote}/{pr.Target}";
        if (await RunAsync("Merge", () => Repo.MergeAsync(target, MergeMode.Default)))
        {
            Main.ShowToast("충돌 없이 합쳐짐", KshVoice.Say("source.tip.pushToPr", pr.Number), ToastKind.Success, "Push", () => _ = PushAsync(), say: KshVoice.SayOrNull("source.cleanMerge"));
            return;
        }
        if (Status.Conflicted.Count > 0) await OpenMergeAsync();
    }

    private async Task AfterMergeAsync(string remote)
    {
        await RunRemoteAsync("Fetch", p => Repo.FetchAsync(remote, p));
        await RefreshAsync(full: true);
        await LoadPullRequestsAsync(force: true);
    }

    private static void DescribeOption(RadioButton button, MergeOption option)
    {
        System.Windows.Automation.AutomationProperties.SetName(button, option.Name);
        button.ToolTip = option.Id.Length > 0 ? $"{option.Name} ({option.Id})" : option.Name;
        ToolTipService.SetInitialShowDelay(button, 1200);
    }

    // 원격 브랜치 끝 커밋 (PR 화면이 페치로 바뀐 걸 알아챔)
    public (string? Head, string? Target) RemoteHeadsOf(PullRequestInfo pr)
    {
        string? Find(string branch) => Refs.FirstOrDefault(r => r.Kind == RefKind.RemoteBranch && r.Remote == _hostRemote && r.ShortName == branch)?.Target;
        return (Find(pr.Source), Find(pr.Target));
    }

    // PR 화면의 [페치]: PR 서비스 원격만
    public async Task FetchHostRemoteAsync()
    {
        if (_hostRemote is not { } remote || _remoteBusy > 0) return;
        if (HttpForTest != null) return;   // 점검 모드의 가짜 원격은 페치 못 함
        var r = await RunRemoteAsync("Fetch", p => Repo.FetchAsync(remote, p));
        await RefreshAsync(full: true);
        if (!r.Ok) Main.ShowGitError("Fetch 실패", r, say: KshVoice.SayOrNull("source.failed", "Fetch"));
    }

    public void ShowCommitInHistory(string sha)
    {
        ShowHistory();
        if (!History.SelectCommit(sha))
            // 원래 설명: $"불러온 Commit {n:N0}개 밖에 있음. History를 아래로 내리면 더 불러옴"
            Main.ShowToast("목록에 없는 Commit", KshVoice.Say("source.tip.outOfList", _commits.Count.ToString("N0")), say: KshVoice.SayOrNull("source.notListed"));
    }

    // ===================== PR 화면 열기 =====================

    public void ShowPullRequest(PullRequestInfo pr)
    {
        ShowReview();
        Review.Select(pr.Number);
    }

    // ===================== 점검 모드용 =====================

    public void SelectSidebarPrForTest(int number)
    {
        if ((PrList.ItemsSource as List<SideItem>)?.FirstOrDefault(i => i.Pr?.Number == number) is { } item) PrList.SelectedItem = item;
    }

    public bool IsMergeSheetOpenForTest => _mergeSheet != null && Main.IsSheetOpen;
    public void ChooseMergeForTest(MergeKind kind) => _chooseMergeForTest?.Invoke(kind);
    public void ToggleMergeGuideForTest() => _toggleGuideForTest?.Invoke();
    public void ResolveFromMergeSheetForTest() => _resolveFromSheetForTest?.Invoke();
    public PullRequestView ReviewForTest => Review;
}
