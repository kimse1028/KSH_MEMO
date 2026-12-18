using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 저장소 탭의 원격 쪽: 푸시 미리보기, PR 만들기, 열린 PR 목록, PR 서비스 로그인
public partial class RepoView
{
    // 점검 모드: 인터넷(PR 목록, 로그인 조회)을 안 씀
    public static bool Offline { get; set; }

    // ===================== 원격 서비스 =====================

    private RemoteHost? _host;
    private string? _hostRemote;

    // PR 을 만들 서비스 (origin 이 GitHub/Bitbucket/GitLab 이면 그것, 아니면 그런 원격 중 첫째)
    public RemoteHost? Host => _host;
    public string? HostRemote => _hostRemote;

    public string? WebUrl
    {
        get
        {
            if (_host != null) return _host.WebUrl;
            var remote = Remotes.FirstOrDefault(r => r.Name == "origin") ?? Remotes.FirstOrDefault();
            return remote == null ? null : GitRepo.WebUrl(remote.FetchUrl);
        }
    }

    private void UpdateHost()
    {
        RemoteHost? best = null;
        string? bestRemote = null;
        foreach (var r in Remotes.OrderByDescending(r => r.Name == "origin"))
        {
            var h = RemoteHost.Parse(r.FetchUrl);
            if (h == null) continue;
            if (best == null || (!best.SupportsPullRequests && h.SupportsPullRequests))
            {
                best = h;
                bestRemote = r.Name;
            }
        }
        if (best == _host && bestRemote == _hostRemote) return;
        _host = best;
        _hostRemote = bestRemote;
        _prs = new();
        _prState = PrState.None;
        _prLoadedAt = DateTime.MinValue;
        PrButton.Visibility = best?.SupportsPullRequests == true ? Visibility.Visible : Visibility.Collapsed;
        PrButtonText.Text = best?.PullRequestWord ?? "PR";
        PrButton.ToolTip = best == null ? null : $"{best.Name} 에 {best.PullRequestWord} 만들기 · Ctrl+Alt+P";
        // PR 탭: 앱에서 볼 수 있는 서비스(GitHub / Bitbucket)일 때만
        Review.Clear();
        PrTab.Visibility = best?.HasApi == true ? Visibility.Visible : Visibility.Collapsed;
        PrTabText.Text = best?.PullRequestWord ?? "PR";
        PrTab.ToolTip = $"열린 {best?.PullRequestWord ?? "PR"} 보기, 댓글, 승인, Merge · Ctrl+3";
        if (PrTab.IsChecked == true && best?.HasApi != true) ShowChanges();
    }

    // 로그인 정보: 앱에 저장한 토큰 -> git 이 기억하는 로그인(Git Credential Manager, SourceTree). 창은 안 띄움
    private async Task<HostCredential?> FindCredentialAsync(RemoteHost host)
    {
        if (Offline) return null;
        var saved = CredentialStore.Read(host.CredentialKey);
        if (saved != null) return saved;
        try
        {
            return await Repo.GetCredentialAsync(host, interactive: false);
        }
        catch
        {
            return null;
        }
    }

    // ===================== 열린 PR 목록 (사이드바) =====================

    private enum PrState { None, NeedsLogin, Loaded, Error }

    private List<PullRequestInfo> _prs = new();
    private PrState _prState = PrState.None;
    private DateTime _prLoadedAt = DateTime.MinValue;
    private bool _prLoading;
    private string? _prError;

    public async Task LoadPullRequestsAsync(bool force = false)
    {
        var host = _host;
        if (host == null || !host.HasApi || Offline)
        {
            FillPullRequests();
            return;
        }
        if (_prLoading || (!force && DateTime.UtcNow - _prLoadedAt < TimeSpan.FromSeconds(60))) return;
        _prLoading = true;
        try
        {
            var cred = await FindCredentialAsync(host);
            if (cred == null && host.Kind != HostKind.GitHub)
            {
                _prState = PrState.NeedsLogin;
                return;
            }
            var list = await new PullRequestClient(host, cred).ListOpenAsync();
            if (!ReferenceEquals(host, _host)) return;
            _prs = list.OrderByDescending(p => p.Updated ?? DateTimeOffset.MinValue).ToList();
            _prState = PrState.Loaded;
            _prLoadedAt = DateTime.UtcNow;
        }
        catch (HostApiException ex) when (ex.IsAuth || ex.IsNotFound)
        {
            // 비공개 저장소는 로그인 없이 404 가 옴
            _prState = PrState.NeedsLogin;
        }
        catch (Exception ex)
        {
            _prState = PrState.Error;
            _prError = ex.Message;
        }
        finally
        {
            _prLoading = false;
            if (!_disposed) FillPullRequests();
        }
    }

    private void FillPullRequests()
    {
        var host = _host;
        bool show = host?.SupportsPullRequests == true;
        PrHeader.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            PrList.Visibility = Visibility.Collapsed;
            PrHint.Visibility = Visibility.Collapsed;
            return;
        }
        PrTitle.Text = host!.PullRequestWord;
        bool closed = _collapsed.Contains("pr");
        var branchNames = Refs.Where(r => r.Kind == RefKind.LocalBranch).Select(r => r.Name).ToHashSet();
        var items = _prState == PrState.Loaded
            ? _prs.Select(p => new SideItem
            {
                Kind = SideKind.PullRequest, Text = p.Title, Glyph = "", Pr = p, Dim = p.Draft,
                Badge = $"#{p.Number}",
                Tip = $"#{p.Number} {p.Title}\n{p.Source} → {p.Target}" + (p.Author.Length > 0 ? $"\n{p.Author}" : "")
                      + (p.Updated is { } u ? $" · {Ui.When(u)}" : "") + (p.Draft ? "\n초안" : "")
                      + (branchNames.Contains(p.Source) ? "\n\n내 PC 에도 있는 Branch" : "")
                      + (host.HasApi ? "\n\n누르면 PR 화면에서 봄 · 두 번 누르면 브라우저" : "\n\n두 번 누르면 브라우저에서 엶"),
            }).ToList()
            : new List<SideItem>();
        _fillingSide = true;
        try { Fill(PrList, items); }
        finally { _fillingSide = false; }
        PrCount.Text = items.Count > 0 ? $"  {items.Count}" : "";

        string? hint = !host.HasApi ? "브라우저에서 보기"
            : _prState switch
            {
                // v3.3.1 말투. 원래: "로그인하면 열린 PR 이 보임" / "목록을 못 읽음 · 다시 시도" / "열린 PR 없음"
                PrState.NeedsLogin => KshVoice.Say("source.hint.prLoginSide"),
                PrState.Error => KshVoice.Say("source.hint.prError") + " · 다시 시도",
                PrState.Loaded when items.Count == 0 => KshVoice.Say("source.hint.prNone", "PR"),
                _ => null,
            };
        PrHint.Text = hint ?? "";
        PrHint.ToolTip = _prState == PrState.Error ? _prError : null;
        PrHint.Cursor = _prState == PrState.Loaded && host.HasApi ? Cursors.Arrow : Cursors.Hand;
        PrHint.Visibility = !closed && hint != null ? Visibility.Visible : Visibility.Collapsed;
        PrList.Visibility = closed || items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PrHeader.Opacity = closed ? 0.7 : 1;

        // PR 탭 (같은 목록)
        PrTabCount.Text = _prState == PrState.Loaded && _prs.Count > 0 ? _prs.Count.ToString("N0") : "";
        if (host.HasApi)
        {
            var (emptyText, actionText, action) = _prState switch
            {
                // v3.3.1 말투. 원래: $"{host.Name} 에 로그인하면 열린 {word} 가 보임" / $"목록을 못 읽음\n{_prError}" / $"열린 {word} 없음" / "불러오는 중…"
                PrState.NeedsLogin => (KshVoice.Say("source.hint.prLogin", host.Name, host.PullRequestWord), "로그인", (Action?)(() => _ = SignInAsync())),
                PrState.Error => (KshVoice.Say("source.hint.prError") + $"\n{_prError}", "다시 시도", () => _ = LoadPullRequestsAsync(force: true)),
                PrState.None => (Offline ? KshVoice.Say("source.hint.prNone", host.PullRequestWord) : KshVoice.Say("source.hint.prLoading"), null, null),
                _ => (KshVoice.Say("source.hint.prNone", host.PullRequestWord), $"{host.PullRequestWord} 만들기", () => _ = CreatePullRequestAsync()),
            };
            Review.UpdateList(_prState == PrState.Loaded ? _prs : Array.Empty<PullRequestInfo>(), emptyText, actionText, action);
        }
    }

    private void PrHint_Click(object sender, MouseButtonEventArgs e)
    {
        var host = _host;
        if (host == null) return;
        if (!host.HasApi) Ui.OpenUrl(host.PullRequestsUrl);
        else if (_prState == PrState.NeedsLogin) _ = SignInAsync();
        else if (_prState == PrState.Error) _ = LoadPullRequestsAsync(force: true);
    }

    private void NewPr_Click(object sender, RoutedEventArgs e) => _ = CreatePullRequestAsync();

    private void Pr_Click(object sender, RoutedEventArgs e) => _ = CreatePullRequestAsync();

    private void OpenPullRequest(PullRequestInfo pr)
    {
        if (pr.Url.Length > 0) Ui.OpenUrl(pr.Url);
        else if (_host != null) Ui.OpenUrl(_host.PullRequestsUrl);
    }

    // PR 의 보내는 브랜치를 내 PC 로 (있으면 바꾸기, 없으면 원격에서 만들어 바꾸기)
    internal async Task CheckoutPullRequestAsync(PullRequestInfo pr)
    {
        if (Refs.Any(r => r.Kind == RefKind.LocalBranch && r.Name == pr.Source))
        {
            await CheckoutAsync(pr.Source);
            return;
        }
        var remote = Refs.FirstOrDefault(r => r.Kind == RefKind.RemoteBranch && r.Remote == _hostRemote && r.ShortName == pr.Source);
        if (remote == null && _hostRemote != null)
        {
            await FetchAsync(_hostRemote);
            remote = Refs.FirstOrDefault(r => r.Kind == RefKind.RemoteBranch && r.Remote == _hostRemote && r.ShortName == pr.Source);
        }
        if (remote != null) await CheckoutRemoteAsync(remote);
        else Main.ShowToast("Branch를 못 찾음", KshVoice.Say("source.tip.prNoBranch", pr.Source), say: KshVoice.SayOrNull("source.pr.noBranch"));   // 원래 설명: $"{pr.Source} 가 Remote에 없음 (다른 저장소에서 온 PR 일 수 있음)"
    }

    // ===================== 로그인 =====================

    private sealed record AuthFields(StackPanel Group, TextBox? User, PasswordBox Token)
    {
        public HostCredential? Read() => Token.Password.Trim().Length == 0 ? null : new HostCredential(User?.Text.Trim() ?? "", Token.Password.Trim());
    }

    private static AuthFields BuildAuth(Sheet sheet, RemoteHost host, bool visible)
    {
        var group = sheet.Group(visible);
        sheet.Into = group;
        try
        {
            // v3.3.1 말투. 원래: "GitHub 토큰이 필요함. 'repo' 권한으로 ..." / "Bitbucket API 토큰이 필요함 (...)" / "Bitbucket 의 HTTP 액세스 토큰이 필요함. ..."
            //   + " 한 번 넣으면 Windows 자격 증명 관리자에 저장해 둠" (지금은 키마다 끝 문장까지 한 대사)
            var explain = host.Kind switch
            {
                HostKind.GitHub => KshVoice.Say("source.auth.github"),
                HostKind.BitbucketCloud => KshVoice.Say("source.auth.bitbucket"),
                _ => KshVoice.Say("source.auth.server"),
            };
            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12) };
            box.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
            var inner = new StackPanel();
            var t = new TextBlock { Text = explain, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            inner.Children.Add(t);
            if (host.TokenPageUrl is { } page)
            {
                var link = new Button { Content = "토큰 만드는 곳 열기", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 4, 0, -6) };
                link.SetResourceReference(FrameworkElement.StyleProperty, "TextButton");
                link.Click += (_, _) => Ui.OpenUrl(page);
                inner.Children.Add(link);
            }
            box.Child = inner;
            sheet.Add(box, 12);
            TextBox? user = host.Kind switch
            {
                HostKind.BitbucketCloud => sheet.Field("Atlassian 계정 이메일", "", "me@company.com"),
                HostKind.BitbucketServer => sheet.Field("사용자 이름 (토큰만 써도 됨)", host.UserName ?? "", "비워도 됨"),
                _ => null,
            };
            var token = sheet.Secret(host.Kind == HostKind.BitbucketCloud ? "API 토큰" : "토큰", "붙여 넣기");
            return new AuthFields(group, user, token);
        }
        finally
        {
            sheet.Into = null;
        }
    }

    public async Task<bool> SignInAsync()
    {
        var host = _host;
        if (host == null || !host.HasApi) return false;
        var sheet = new Sheet($"{host.Name} 로그인")
        {
            Message = KshVoice.Say("source.auth.why", host.Host), PrimaryText = "로그인", Width = 500,   // 원래: $"{host.Host} 의 열린 PR 을 보고, 앱에서 PR 을 만들 때 씀"
        };
        var auth = BuildAuth(sheet, host, visible: true);
        sheet.Focus(auth.User != null && host.Kind == HostKind.BitbucketCloud ? auth.User : auth.Token);
        sheet.OnConfirm = async () =>
        {
            var cred = auth.Read();
            // 원래: "토큰을 넣어야 함" / "Atlassian 계정 이메일도 넣어야 함"
            if (cred == null) return KshVoice.Say("source.auth.needToken");
            if (host.Kind == HostKind.BitbucketCloud && cred.User.Length == 0) return KshVoice.Say("source.auth.needEmail");
            try
            {
                var list = await new PullRequestClient(host, cred).ListOpenAsync();
                CredentialStore.Save(host.CredentialKey, cred);
                _prs = list.OrderByDescending(p => p.Updated ?? DateTimeOffset.MinValue).ToList();
                _prState = PrState.Loaded;
                _prLoadedAt = DateTime.UtcNow;
                FillPullRequests();
                return null;
            }
            catch (HostApiException ex)
            {
                return ex.Message;
            }
        };
        bool ok = await Main.ShowSheetAsync(sheet);
        if (ok) Main.ShowToast($"{host.Name} 로그인함", _prs.Count > 0 ? $"열린 PR {_prs.Count}개" : "열린 PR 없음", ToastKind.Success, say: KshVoice.SayOrNull("source.host.signedIn", host.Name));
        return ok;
    }

    // ===================== PR 만들기 =====================

    private static readonly Regex IssueKey = new(@"^([A-Z][A-Z0-9]+-\d+)[-_ ]*(.*)$");

    // feature/CAS-123-grab-retry -> "CAS-123 grab retry"
    public static string TitleFromBranch(string branch)
    {
        var last = branch.Contains('/') ? branch[(branch.LastIndexOf('/') + 1)..] : branch;
        var m = IssueKey.Match(last);
        string key = m.Success ? m.Groups[1].Value : "";
        string rest = (m.Success ? m.Groups[2].Value : last).Replace('-', ' ').Replace('_', ' ').Trim();
        if (rest.Length > 0 && key.Length == 0) rest = char.ToUpperInvariant(rest[0]) + rest[1..];
        return (key + " " + rest).Trim();
    }

    // 받는 브랜치 기본값: feature/·bugfix/ 는 develop 이 있으면 develop (git-flow), 아니면 원격 기본 브랜치, main, master, develop
    private static string PickTarget(string source, List<string> targets, string? remoteDefault)
    {
        bool flow = source.StartsWith("feature/") || source.StartsWith("bugfix/");
        if (flow && targets.Contains("develop")) return "develop";
        if (remoteDefault != null && targets.Contains(remoteDefault)) return remoteDefault;
        foreach (var name in new[] { "main", "master", "develop" })
            if (targets.Contains(name)) return name;
        return targets[0];
    }

    public async Task CreatePullRequestAsync(string? branchName = null)
    {
        var host = _host;
        var remote = _hostRemote;
        if (host == null || remote == null || !host.SupportsPullRequests)
        {
            Main.ShowToast("PR 을 만들 곳이 없음", Remotes.Count == 0 ? KshVoice.Say("source.tip.addRemote") : KshVoice.Say("source.tip.notHost"), say: KshVoice.SayOrNull("source.pr.noHost"));
            return;
        }
        var branch = branchName ?? Status.Branch;
        if (branch == null)
        {
            Main.ShowToast("Branch 밖에서는 PR 을 만들 수 없음", KshVoice.Say("source.tip.backToBranch"), say: KshVoice.SayOrNull("source.detached", "PR 을 만들"));
            return;
        }
        var found = Refs.FirstOrDefault(r => r.Kind == RefKind.LocalBranch && r.Name == branch);
        if (found == null) return;
        GitRef local = found;

        // 원격에서의 이름: 같은 원격을 추적하면 그 이름, 아니면 같은 이름으로 올림
        string remoteBranch = branch;
        bool tracksHost = local.Upstream is { } up && !local.UpstreamGone && up.StartsWith(remote + "/");
        if (tracksHost) remoteBranch = local.Upstream![(remote.Length + 1)..];
        bool onRemote = Refs.Any(r => r.Kind == RefKind.RemoteBranch && r.Remote == remote && r.ShortName == remoteBranch);
        var unpushed = await Repo.GetOutgoingAsync(branch, onRemote ? $"{remote}/{remoteBranch}" : null, 101);
        bool needPush = !onRemote || unpushed.Count > 0;

        var targets = Refs.Where(r => r.Kind == RefKind.RemoteBranch && r.Remote == remote && r.ShortName != remoteBranch)
            .Select(r => r.ShortName).ToList();
        if (targets.Count == 0)
        {
            Main.ShowToast("받을 Branch가 없음", KshVoice.Say("source.tip.noBranches", remote), ToastKind.Info, "Fetch", () => _ = FetchAsync(remote), say: KshVoice.SayOrNull("source.noBranches"));
            return;
        }
        var remoteDefault = await Repo.GetRemoteDefaultBranchAsync(remote);
        string target = PickTarget(branch, targets, remoteDefault);
        targets = targets.OrderByDescending(t => t == remoteDefault).ThenByDescending(t => t is "main" or "master" or "develop")
            .ThenBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

        var commits = await Repo.GetCommitsBetweenAsync($"{remote}/{target}", "refs/heads/" + branch, 101);
        string title = commits.Count == 1 ? commits[0].Subject : TitleFromBranch(branch);
        string body = commits.Count == 1 ? await Repo.GetCommitBodyAsync(commits[0].Sha)
            : string.Join("\n", commits.AsEnumerable().Reverse().Take(30).Select(c => "- " + c.Subject));

        var cred = host.HasApi ? await FindCredentialAsync(host) : null;
        string word = host.PullRequestWord;
        string MakeText() => !host.HasApi ? (needPush ? "Push하고 브라우저에서 만들기" : "브라우저에서 만들기") : needPush ? $"Push하고 {word} 만들기" : $"{word} 만들기";

        var sheet = new Sheet($"{word} 만들기")
        {
            Message = $"{host.Name} · {host.Owner}/{host.Repo}",
            // 원래: Width = 580 (설명 칸이 좁아 보였음) -> 창 너비를 따라 580~880
            PrimaryText = MakeText(), Width = Math.Clamp(Main.ActualWidth - 120, 580, 880),
            ExtraText = host.HasApi ? "브라우저에서 열기" : null,
        };

        // 보내는 브랜치 -> 받는 브랜치 (받는 쪽은 눌러서 바꿈)
        var targetName = new TextBlock { Text = target, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        targetName.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var targetChip = Chip(targetName, "받는 Branch", chevron: true);
        var menu = new ContextMenu { PlacementTarget = targetChip, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        targetChip.ContextMenu = menu;
        var sourceName = new TextBlock { Text = branch, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        sourceName.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        sheet.Add(Route(Chip(sourceName, branch == remoteBranch ? "보내는 Branch" : $"보내는 Branch · {remote}/{remoteBranch}"), targetChip), 8);

        var pushNote = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        pushNote.SetResourceReference(TextBlock.ForegroundProperty, "ProgressTextBrush");
        void UpdatePushNote()
        {
            // 원래: $"아직 {remote} 에 없는 Branch. 만들 때 같이 Push함" / $"올리지 않은 Commit {n}개를 먼저 Push함"
            pushNote.Text = !onRemote ? KshVoice.Say("source.sheet.pushNew", remote)
                : unpushed.Count > 0 ? KshVoice.Say("source.sheet.pushFirst", unpushed.Count) : "";
            pushNote.Visibility = pushNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdatePushNote();
        sheet.Add(pushNote, 14);

        var titleBox = sheet.Field("제목", title);
        bool titleEdited = false;
        titleBox.TextChanged += (_, _) => titleEdited = true;
        // 원래: sheet.Field("설명", body, "무엇을 왜 바꿨는지", multiline: true) (높이 76~160 고정, 서식 없음)
        // -> GitHub 식 글쓰기 칸. 처음 높이는 창 높이를 따라가고, 손잡이로 바꾸면 기억함
        double fitted = Math.Clamp(Main.ActualHeight - 520, 160, 340);
        var bodyBox = sheet.Markdown("설명", body, KshVoice.Say("source.sheet.bodyHint"), fitted);   // 원래 힌트: "무엇을 왜 바꿨는지 · 마크다운으로 꾸밀 수 있음"
        bodyBox.MaxEditorHeight = Math.Max(240, Main.ActualHeight - 340);
        bodyBox.EditorHeight = AppSettings.Current.PrBodyHeight ?? fitted;
        bodyBox.HeightCommitted += h =>
        {
            AppSettings.Current.PrBodyHeight = Math.Abs(h - fitted) < 1 ? null : h;   // 두 번 눌러 처음 높이로 돌리면 기억도 지움
            AppSettings.Save();
        };

        CheckBox? closeSource = null, draft = null;
        if (host.Kind == HostKind.BitbucketCloud) closeSource = sheet.Check($"Merge하면 {remoteBranch} Branch 지우기", AppSettings.Current.PrCloseSourceBranch);
        if (host.Kind == HostKind.GitHub) draft = sheet.Check("초안(Draft)으로 만들기");

        // 리뷰어 (Bitbucket: 저장소 기본 리뷰어를 웹에서 만들 때처럼 넣음)
        var reviewersNote = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        reviewersNote.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        sheet.Add(reviewersNote, 12);
        List<Reviewer> reviewers = new();

        // 들어갈 커밋
        var commitsHost = new StackPanel();
        sheet.Add(commitsHost, 4);
        void ShowCommits()
        {
            commitsHost.Children.Clear();
            var caption = Caption(commits.Count == 0 ? KshVoice.Say("source.hint.nothingToSend", target)   // 원래: $"{target} 에 없는 Commit이 없음 (보낼 내용이 없음)"
                : commits.Count > 100 ? $"들어갈 Commit 100개 넘음" : $"들어갈 Commit {commits.Count}개");
            caption.Margin = new Thickness(0, 0, 0, 6);
            commitsHost.Children.Add(caption);
            if (commits.Count > 0) commitsHost.Children.Add(CommitList(commits.Take(100).ToList(), commits.Count, 150));
        }
        ShowCommits();

        var auth = host.HasApi ? BuildAuth(sheet, host, visible: cred == null) : null;

        async Task LoadReviewersAsync()
        {
            reviewers = new();
            reviewersNote.Visibility = Visibility.Collapsed;
            if (!host.IsBitbucket || Offline) return;
            var c = cred ?? auth?.Read();
            if (c == null) return;
            try
            {
                var found = await new PullRequestClient(host, c).GetDefaultReviewersAsync(remoteBranch, target);
                reviewers = found;
                if (found.Count > 0)
                {
                    reviewersNote.Text = $"리뷰어 (저장소 기본값): {string.Join(", ", found.Select(r => r.DisplayName))}";
                    reviewersNote.Visibility = Visibility.Visible;
                }
            }
            catch
            {
                // 기본 리뷰어를 못 읽어도 PR 은 만들 수 있음 (서버가 기본 리뷰어 기능이 없는 버전 등)
            }
        }

        async Task ChangeTargetAsync(string t)
        {
            target = t;
            targetName.Text = t;
            commits = await Repo.GetCommitsBetweenAsync($"{remote}/{target}", "refs/heads/" + branch, 101);
            if (!titleEdited)
            {
                titleBox.Text = commits.Count == 1 ? commits[0].Subject : TitleFromBranch(branch);
                titleEdited = false;
            }
            ShowCommits();
            await LoadReviewersAsync();
        }

        targetChip.MouseLeftButtonUp += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var t in targets.Take(40))
            {
                var mi = new MenuItem { Header = t, IsCheckable = true, IsChecked = t == target };
                var chosen = t;
                mi.Click += async (_, _) => await ChangeTargetAsync(chosen);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        };

        // 푸시가 필요하면 먼저 (추적 연결도 같이)
        async Task<string?> EnsurePushedAsync()
        {
            if (!needPush) return null;
            sheet.Progress($"{remote} 에 Push 중…");
            bool setUpstream = local.Upstream == null || local.UpstreamGone;
            var r = await RunRemoteAsync("Push", p => Repo.PushAsync(new PushOptions(remote, branch, remoteBranch, setUpstream), p));
            await RefreshAsync(full: true);
            if (!r.Ok)
            {
                return r.Message.Contains("[rejected]") || r.Message.Contains("non-fast-forward") || r.Message.Contains("fetch first")
                    ? KshVoice.Say("source.err.rejected", $"{remote}/{remoteBranch}")   // 원래: $"Push가 거절됨: {remote}/{remoteBranch} 에 내 PC 에 없는 Commit이 있음. Pull 한 뒤 다시 해야 함"
                    : "Push 실패: " + Ui.Explain(r.Message);
            }
            needPush = false;
            onRemote = true;
            unpushed = new();
            UpdatePushNote();
            sheet.SetPrimaryText(MakeText());
            return null;
        }

        string Body() => bodyBox.Text.Replace("\r\n", "\n").Trim();

        PullRequestInfo? created = null;
        sheet.OnExtra = async () =>
        {
            var error = await EnsurePushedAsync();
            if (error != null) return error;
            Ui.OpenUrl(host.NewPullRequestUrl(remoteBranch, target, titleBox.Text.Trim(), Body()));
            return null;
        };
        sheet.OnConfirm = async () =>
        {
            var t = titleBox.Text.Trim();
            // 원래: "제목을 써야 함" / "보내는 Branch와 받는 Branch가 같음" / $"{branch} 에 {target} 에 없는 Commit이 없음. 보낼 내용이 없음"
            if (t.Length == 0) return KshVoice.Say("source.err.needTitle");
            if (target == remoteBranch) return KshVoice.Say("source.err.sameBranch");
            if (commits.Count == 0) return KshVoice.Say("source.err.nothing", branch, target);

            HostCredential? useCred = cred;
            bool typed = auth != null && auth.Group.Visibility == Visibility.Visible;
            if (typed)
            {
                useCred = auth!.Read();
                // 원래: "토큰을 넣어야 함 (아래 칸)" / "Atlassian 계정 이메일도 넣어야 함 (아래 칸)"
                string? missing = useCred == null ? KshVoice.Say("source.auth.needToken") + " (아래 칸)"
                    : host.Kind == HostKind.BitbucketCloud && useCred.User.Length == 0 ? KshVoice.Say("source.auth.needEmail") + " (아래 칸)" : null;
                if (missing != null)
                {
                    // 아래로 스크롤해서 빈 칸에 커서
                    FrameworkElement focus = useCred == null ? auth.Token : auth.User!;
                    auth.Group.BringIntoView();
                    focus.Focus();
                    return missing;
                }
            }

            var pushError = await EnsurePushedAsync();
            if (pushError != null) return pushError;

            if (!host.HasApi)
            {
                Ui.OpenUrl(host.NewPullRequestUrl(remoteBranch, target, t, Body()));
                return null;
            }

            sheet.Progress($"{word} 만드는 중…");
            if (typed && reviewers.Count == 0 && host.IsBitbucket)
            {
                cred = useCred;
                await LoadReviewersAsync();
            }
            try
            {
                created = await new PullRequestClient(host, useCred).CreateAsync(
                    new NewPullRequest(t, Body(), remoteBranch, target, closeSource?.IsChecked == true, draft?.IsChecked == true, reviewers));
                if (typed) CredentialStore.Save(host.CredentialKey, useCred!);
                if (closeSource != null)
                {
                    AppSettings.Current.PrCloseSourceBranch = closeSource.IsChecked == true;
                    AppSettings.Save();
                }
                return null;
            }
            catch (HostApiException ex) when (ex.IsAuth && auth != null)
            {
                auth.Group.Visibility = Visibility.Visible;
                auth.Group.BringIntoView();
                return ex.Message + (typed ? "" : "\n" + KshVoice.Say("source.auth.retry"));   // 원래: "\n아래에 토큰을 넣고 다시 누르면 됨"
            }
            catch (HostApiException ex)
            {
                return ex.Message;
            }
        };

        _prSheet = sheet;
        var shown = Main.ShowSheetAsync(sheet);
        _ = LoadReviewersAsync();
        bool ok = await shown;
        _prSheet = null;
        if (!ok) return;
        if (created != null)
        {
            Main.ShowToast($"{word} #{created.Number} 만듦", created.Title, ToastKind.Success, "열기", () => OpenPullRequest(created),
                say: KshVoice.SayOrNull("source.pr.made", word, created.Number));
            _ = LoadPullRequestsAsync(force: true);
        }
        else if (!host.HasApi) Main.ShowToast("브라우저에서 이어서 만들면 됨", $"{remoteBranch} → {target}", ToastKind.Info, say: KshVoice.SayOrNull("source.pr.browser"));
    }

    private Sheet? _prSheet;

    // ===================== 푸시 (미리보기) =====================

    // preview: 올라갈 커밋을 먼저 보여줌 (null = 설정값). 커밋 후 바로 푸시, 강제 푸시는 안 보여줌
    public async Task PushAsync(bool force = false, bool? preview = null)
    {
        if (_remoteBusy > 0) return;
        var s = Status;
        if (s.Branch == null)
        {
            Main.ShowError("Branch 밖에서는 Push할 수 없음", KshVoice.Say("source.tip.newBranchPush"), say: KshVoice.SayOrNull("source.detached", "Push할"));
            return;
        }
        if (s.IsUnborn)
        {
            Main.ShowToast("아직 Commit이 없음", KshVoice.Say("source.tip.firstCommit"), say: KshVoice.SayOrNull("source.noCommits"));
            return;
        }
        if (Remotes.Count == 0)
        {
            if (!await AddRemoteAsync()) return;
        }

        string branch = Status.Branch!;
        var options = await PreparePushAsync(branch, force, !force && (preview ?? AppSettings.Current.PushPreview));
        if (options == null) return;

        var r = await RunRemoteAsync(force ? "강제 Push" : "Push", p => Repo.PushAsync(options, p));
        await RefreshAsync(full: true);
        if (r.Ok)
        {
            bool nothing = r.Message.Contains("Everything up-to-date");
            Main.ShowToast(nothing ? "올릴 Commit이 없음" : force ? "강제 Push 완료" : "Push 완료", nothing ? null : $"{options.Remote}/{options.RemoteBranch ?? options.LocalBranch}", ToastKind.Success,
                say: nothing ? KshVoice.SayOrNull("source.push.none") : force ? KshVoice.SayOrNull("source.push.force") : KshVoice.SayOrNull("source.push"));
        }
        else if (r.Message.Contains("[rejected]") || r.Message.Contains("non-fast-forward") || r.Message.Contains("fetch first"))
            Main.ShowGitError("Push 거절됨", r, "Pull 하기", () => _ = PullAsync(), KshVoice.SayOrNull("source.push.rejected"));
        else Main.ShowGitError("Push 실패", r, say: KshVoice.SayOrNull("source.failed", "Push"));
    }

    private async Task<PushOptions?> PreparePushAsync(string branch, bool force, bool preview)
    {
        var local = Refs.FirstOrDefault(r => r.Kind == RefKind.LocalBranch && r.Name == branch);
        if (local?.Upstream is { } up && !local.UpstreamGone)
        {
            var remote = Remotes.Select(r => r.Name).OrderByDescending(n => n.Length).FirstOrDefault(n => up.StartsWith(n + "/")) ?? DefaultRemote;
            var options = new PushOptions(remote, branch, up.Length > remote.Length ? up[(remote.Length + 1)..] : branch, SetUpstream: false, ForceWithLease: force);
            if (!preview) return options;

            var commits = await Repo.GetOutgoingAsync(branch, up, 101);
            if (commits.Count == 0)
            {
                Main.ShowToast("올릴 Commit이 없음", KshVoice.Say("source.tip.sameAs", up), say: KshVoice.SayOrNull("source.push.none"));   // 원래 설명: $"{up} 와 같음"
                return null;
            }
            // v0.7: Pull 과 같은 큰 창 (Commit 을 누르면 메시지·바뀐 파일이 펼쳐짐). 원래: 560 너비 시트에 한 줄씩 목록
            var outFiles = await Repo.GetOutgoingChangesAsync(branch, up);
            var outLines = await Repo.GetOutgoingLineStatsAsync(branch, up);
            var sheet = new Sheet("Push") { PrimaryText = "Push", Large = true };
            sheet.Add(Route(Chip(BigName(branch), "내 Branch"), Chip(BigName(up), RemoteLabel(remote))), 0);
            sheet.Fill = new CommitTimeline(Repo, commits.Take(100).ToList(), commits.Count, Array.Empty<string>(), outFiles, outLines) { AutoOpenSingle = true };
            if (local.Behind > 0)
            {
                sheet.Into = sheet.Footer;
                var warn = sheet.Note(KshVoice.Say("source.msg.behind", up, local.Behind), muted: false);
                warn.SetResourceReference(TextBlock.ForegroundProperty, "ProgressTextBrush");
                sheet.Into = null;
            }
            return await Main.ShowSheetAsync(sheet) ? options : null;
        }

        // 처음 올리기: 원격과 이름을 고르고 추적 연결 (올라갈 커밋도 같이 보여줌)
        var first = new Sheet("처음 Push")
        {
            Message = KshVoice.Say("source.msg.firstPush", branch),
            PrimaryText = "Push", Width = 560,
        };
        var choices = new List<(RadioButton Button, string Name)>();
        if (Remotes.Count > 1)
            foreach (var rm in Remotes)
                choices.Add((first.Choice(rm.Name, rm.PushUrl, rm.Name == DefaultRemote, "remote"), rm.Name));
        var name = first.Field("Remote Branch 이름", branch);
        var fresh = await Repo.GetOutgoingAsync(branch, null, 101);
        if (fresh.Count > 0)
        {
            var caption = fresh.Count > 100 ? "Remote에 없는 Commit 100개 넘음" : $"Remote에 없는 Commit {fresh.Count}개";
            first.Add(new CommitTimeline(Repo, fresh.Take(100).ToList(), fresh.Count, Array.Empty<string>(), caption: caption) { MaxHeight = 260 }, 0);
        }
        string? chosenRemote = null, chosenName = null;
        first.OnConfirm = () =>
        {
            var n = name.Text.Trim();
            if (n.Length == 0) return Task.FromResult<string?>(KshVoice.Say("source.err.needName"));   // 원래: "이름을 써야 함"
            chosenRemote = choices.FirstOrDefault(c => c.Button.IsChecked == true).Name ?? DefaultRemote;
            chosenName = n;
            return Task.FromResult<string?>(null);
        };
        if (!await Main.ShowSheetAsync(first)) return null;
        return new PushOptions(chosenRemote!, branch, chosenName, SetUpstream: true, ForceWithLease: force);
    }

    // ===================== 풀 미리보기 (v0.6) =====================

    // 먼저 그 원격만 페치 -> 들어올 커밋과 바뀌는 파일 수를 시트로 보여줌 -> [풀] 이면 페치해 둔 것을 합침 (다시 안 받음).
    // 받을 게 없으면 시트 없이 "이미 최신". 내 커밋도 있으면(갈라짐) 병합/리베이스를 시트에서 고름 (고른 것은 설정에 기억)
    private async Task PullWithPreviewAsync(string branch, string up)
    {
        var remote = Remotes.Select(r => r.Name).OrderByDescending(n => n.Length).FirstOrDefault(n => up.StartsWith(n + "/")) ?? DefaultRemote;
        var fetched = await RunRemoteAsync("Pull", p => Repo.FetchAsync(remote, p));
        await RefreshAsync(full: true);
        if (!fetched.Ok)
        {
            Main.ShowGitError("Pull 실패", fetched, say: KshVoice.SayOrNull("source.failed", "Pull"));
            return;
        }
        var s = Status;
        if (s.Branch != branch || s.Upstream != up) return;   // 그사이 브랜치가 바뀜

        var incoming = await Repo.GetIncomingAsync(branch, up, 101);
        if (incoming.Count == 0)
        {
            if (s.Ahead > 0) Main.ShowToast("이미 최신", KshVoice.Say("source.tip.aheadOnly", s.Ahead), ToastKind.Success, "Push", () => _ = PushAsync(), say: KshVoice.SayOrNull("source.latest"));
            else Main.ShowToast("이미 최신", KshVoice.Say("source.tip.sameAs", up), ToastKind.Success, say: KshVoice.SayOrNull("source.latest"));   // 원래 설명: $"{up} 와 같음"
            return;
        }
        // v0.7 큰 창: [Commit | 파일] 탭 + 타임라인 (누르면 메시지·작성자·바뀐 파일이 아래로 펼쳐짐).
        // 원래(v0.6): 560 너비 시트에 "받을 커밋 n개 · 바뀌는 파일 m개" + 한 줄짜리 목록
        var files = await Repo.GetIncomingChangesAsync(branch, up);
        var lines = await Repo.GetIncomingLineStatsAsync(branch, up);
        var working = s.Staged.Concat(s.Unstaged).Concat(s.Conflicted).Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var overlap = files.Select(f => f.Path).Where(working.Contains).ToList();
        int total = Math.Max(incoming.Count > 100 ? 101 : incoming.Count, s.Behind);   // 페치 뒤 상태의 '뒤' 수가 정확함
        bool diverged = s.Ahead > 0;
        bool rebase = AppSettings.Current.PullRebase;

        var sheet = new Sheet("Pull") { PrimaryText = diverged ? (rebase ? "Pull · Rebase" : "Pull · Merge") : "Pull", Large = true };
        // Push 와 반대 방향: Remote -> 내 Branch
        sheet.Add(Route(Chip(BigName(up), RemoteLabel(remote)), Chip(BigName(branch), "내 Branch")), 0);
        sheet.Fill = new CommitTimeline(Repo, incoming.Take(100).ToList(), total, working, files, lines) { AutoOpenSingle = true };

        RadioButton? rebaseChoice = null;
        if (diverged)
        {
            // 내 Commit 도 있으면 합치는 방법을 버튼 줄 왼쪽에서 고름 (설정의 "Pull 할 때 Rebase" 와 같은 값).
            // 원래(v0.6): 설명이 붙은 큰 고르기 칸 두 개를 위아래로
            var (bar, rb) = PullModeBar(s.Ahead, rebase, sheet);
            rebaseChoice = rb;
            sheet.BottomLeft = bar;
        }
        sheet.Into = sheet.Footer;
        if (overlap.Count > 0)
        {
            // 원래: $"작업 중인 파일 {n}개가 받는 Commit에서도 바뀜 (파일 탭 맨 위에 표시). Commit 안 한 변경은 잠깐 치웠다가 다시 꺼내는데, 같은 곳을 고쳤으면 충돌이 날 수 있음"
            var warn = sheet.Note(KshVoice.Say("source.sheet.overlap", overlap.Count), muted: false);
            warn.SetResourceReference(TextBlock.ForegroundProperty, "ProgressTextBrush");
            warn.Margin = new Thickness(0);
        }
        else if (s.TotalChanges > 0)
            sheet.Note(KshVoice.Say("source.msg.autostash")).Margin = new Thickness(0);
        sheet.Into = null;

        if (!await Main.ShowSheetAsync(sheet)) return;
        if (rebaseChoice != null)
        {
            bool chosen = rebaseChoice.IsChecked == true;
            if (chosen != AppSettings.Current.PullRebase)
            {
                AppSettings.Current.PullRebase = chosen;
                AppSettings.Save();
            }
            rebase = chosen;
        }
        else rebase = false;   // 내 커밋이 없으면 빨리 감기 (병합/리베이스 결과가 같음)

        var r = await RunRemoteAsync("Pull", p => Repo.IntegrateFetchedAsync(up, rebase, p));
        await RefreshAsync(full: true);
        if (r.Ok)
        {
            // 원래 설명: $"Commit {total:N0}개를 {Rebase로|Merge로} 합침" / $"{up} 에서 Commit {total:N0}개 받음"
            Main.ShowToast("Pull 완료", diverged ? KshVoice.Say("source.tip.pulledMode", total.ToString("N0"), rebase ? "Rebase로" : "Merge로") : KshVoice.Say("source.tip.pulledFrom", up, total.ToString("N0")), ToastKind.Success,
                say: KshVoice.SayOrNull("source.pull"));
        }
        else ReportFailure("Pull", r);
    }

    // ===================== 시트 안 조각 =====================

    // 원격 설명 한 줄: "Bitbucket · ws/repo", 알 수 없는 곳이면 주소
    private string RemoteLabel(string remote)
    {
        var info = Remotes.FirstOrDefault(r => r.Name == remote);
        if (info == null) return "Remote";
        var host = RemoteHost.Parse(info.PushUrl);
        if (host != null && host.Kind != HostKind.Other) return $"{host.Name} · {host.Owner}/{host.Repo}";
        // 내 PC 폴더나 네트워크 공유가 원격이면 긴 경로 대신 원격 이름 (원래: 경로를 그대로 보여서 잘렸음)
        bool folder = info.PushUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || (!info.PushUrl.Contains("://") && !info.PushUrl.Contains('@') && System.IO.Path.IsPathRooted(info.PushUrl));
        return folder ? $"{remote} · 폴더" : info.PushUrl;
    }

    // 둥근 칸: 큰 글자(브랜치 이름) + 작은 설명
    private static Border Chip(TextBlock name, string sub, bool chevron = false)
    {
        var subText = new TextBlock { Text = sub, FontSize = 11, Margin = new Thickness(0, 0, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis };
        subText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var stack = new StackPanel();
        stack.Children.Add(subText);
        stack.Children.Add(name);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(stack);
        var chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 9), BorderThickness = new Thickness(1), Child = grid };
        chip.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        chip.SetResourceReference(Border.BorderBrushProperty, "BgBrush");
        if (chevron)
        {
            var arrow = new TextBlock { Text = "", FontSize = 10, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 3) };
            arrow.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            arrow.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Grid.SetColumn(arrow, 1);
            grid.Children.Add(arrow);
            chip.Cursor = Cursors.Hand;
            chip.ToolTip = "눌러서 받는 Branch 바꾸기";
            chip.MouseEnter += (_, _) => chip.SetResourceReference(Border.BorderBrushProperty, "AccentLineBrush");
            chip.MouseLeave += (_, _) => chip.SetResourceReference(Border.BorderBrushProperty, "BgBrush");
        }
        return chip;
    }

    // [보내는 쪽] → [받는 쪽]
    private static Grid Route(FrameworkElement from, FrameworkElement to)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(from);
        var arrow = new TextBlock { Text = "", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        arrow.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        Grid.SetColumn(arrow, 1);
        grid.Children.Add(arrow);
        Grid.SetColumn(to, 2);
        grid.Children.Add(to);
        return grid;
    }

    // [Merge | Rebase] + 고른 쪽 한 줄 설명. 고르면 주 버튼 글자도 "Pull · Merge" / "Pull · Rebase" 로 바뀜
    private static (FrameworkElement Bar, RadioButton Rebase) PullModeBar(int ahead, bool rebase, Sheet sheet)
    {
        // 원래: $"받은 Commit과 내 Commit {ahead}개를 Merge Commit 하나로 묶음 · 기록이 있는 그대로 남음" / $"내 Commit {ahead}개를 받은 Commit 위로 다시 쌓음 · 기록이 한 줄로 남음"
        string mergeText = KshVoice.Say("source.sheet.pullMerge", ahead);
        string rebaseText = KshVoice.Say("source.sheet.pullRebase", ahead);
        RadioButton Seg(string text, bool on)
        {
            var r = new RadioButton { Content = new TextBlock { Text = text }, IsChecked = on, GroupName = "pull-mode" };
            r.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
            return r;
        }
        var merge = Seg("Merge", !rebase);
        var re = Seg("Rebase", rebase);
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        seg.Children.Add(merge);
        seg.Children.Add(re);
        var segBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = seg, VerticalAlignment = VerticalAlignment.Center };
        segBox.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        var note = new TextBlock { Text = rebase ? rebaseText : mergeText, FontSize = 11.5, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        note.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = note });
        merge.Checked += (_, _) => { note.Text = mergeText; sheet.SetPrimaryText("Pull · Merge"); };
        re.Checked += (_, _) => { note.Text = rebaseText; sheet.SetPrimaryText("Pull · Rebase"); };
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.Children.Add(segBox);
        Grid.SetColumn(note, 1);
        bar.Children.Add(note);
        return (bar, re);
    }

    // 둥근 칸 안 큰 글자 (Branch 이름)
    private static TextBlock BigName(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        return t;
    }

    private static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        return t;
    }

    // 커밋 목록 (해시 · 제목 · 누가/언제)
    private static Border CommitList(IReadOnlyList<CommitInfo> commits, int total, double maxHeight)
    {
        var stack = new StackPanel();
        foreach (var c in commits)
        {
            var row = new Grid { Height = 26, Background = Brushes.Transparent, ToolTip = $"{c.Subject}\n{c.Author} · {Ui.FullTime(c.Time)}\n{c.Sha}" };
            ToolTipService.SetInitialShowDelay(row, 700);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sha = new TextBlock { Text = c.ShortSha, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            sha.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            sha.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
            var subject = new TextBlock { Text = c.Subject, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            subject.SetResourceReference(TextBlock.ForegroundProperty, c.IsMerge ? "MutedBrush" : "TextBrush");
            var meta = new TextBlock { Text = $"{c.Author} · {Ui.When(c.Time)}", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            meta.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Grid.SetColumn(subject, 1);
            Grid.SetColumn(meta, 2);
            row.Children.Add(sha);
            row.Children.Add(subject);
            row.Children.Add(meta);
            stack.Children.Add(row);
        }
        if (total > commits.Count)
        {
            var more = new TextBlock { Text = $"그 밖에 {total - commits.Count}개 더", FontSize = 11, Margin = new Thickness(64, 4, 0, 2) };
            more.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            stack.Children.Add(more);
        }
        var scroll = new ScrollViewer { Content = stack, MaxHeight = maxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var card = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 5, 12, 5), Child = scroll };
        card.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        return card;
    }

    // ===================== 점검 모드용 =====================

    public void SetPullRequestsForTest(List<PullRequestInfo> prs)
    {
        _prs = prs;
        _prState = PrState.Loaded;
        FillPullRequests();
    }

    public int PullRequestCountForTest => (PrList.ItemsSource as List<SideItem>)?.Count ?? 0;
    public bool IsPrSheetOpenForTest => _prSheet != null && Main.IsSheetOpen;
}
