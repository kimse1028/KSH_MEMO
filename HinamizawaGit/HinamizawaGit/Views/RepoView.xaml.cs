using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

public enum SideKind { Local, Remote, RemoteOnly, Tag, Stash, PullRequest }

// 사이드바 한 줄 (화면용)
public sealed class SideItem
{
    public required SideKind Kind { get; init; }
    public required string Text { get; init; }
    public string Glyph { get; init; } = "";
    public string Badge { get; init; } = "";
    public string Tip { get; init; } = "";
    public bool IsHead { get; init; }
    public bool IsBranch => Kind == SideKind.Local;
    public bool Dim { get; init; }
    public GitRef? Ref { get; init; }
    public StashInfo? Stash { get; init; }
    public RemoteInfo? Remote { get; init; }
    public PullRequestInfo? Pr { get; init; }
    public string Key => Kind + ":" + (Ref?.FullName ?? Stash?.Sha ?? Remote?.Name ?? (Pr != null ? "#" + Pr.Number : Text));
    public string Look => Key + "|" + Text + "|" + Badge + "|" + IsHead + "|" + Dim;
}

// 저장소 탭 하나. 읽어 온 상태를 들고 있고, 변경사항/히스토리 화면과 사이드바·툴바를 같이 맞춤
public partial class RepoView : UserControl, IDisposable
{
    private const int PageSize = 1500;

    public GitRepo Repo { get; }
    public RepoStatus Status { get; private set; } = new();
    public List<GitRef> Refs { get; private set; } = new();
    public List<RemoteInfo> Remotes { get; private set; } = new();
    public List<StashInfo> Stashes { get; private set; } = new();

    private List<CommitInfo> _commits = new();
    private int _logLimit = PageSize;
    private string _logKey = "", _historyKey = "";
    private bool _loaded;
    private bool _disposed;
    private string? _lastRefreshError;

    public RepoView(GitRepo repo)
    {
        Repo = repo;
        InitializeComponent();
        Focusable = true;
        FocusVisualStyle = null;
        Changes.Attach(this);
        History.Attach(this);
        Review.Attach(this);
        Merge.Attach(this);
        RepoName.Text = repo.Name;
        RepoPath.Text = repo.Root;
        RepoPath.ToolTip = repo.Root;

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            if (_disposed) return;
            if (!IsVisible || _busy > 0 || DateTime.UtcNow < _quietUntil) { _missed = true; return; }
            _ = RefreshAsync(full: false);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _missed) { _missed = false; _ = RefreshAsync(full: false); }
        };
        StartWatching();
    }

    public bool HasChanges => !Status.IsClean;
    public bool CanLoadMore => _commits.Count >= _logLimit;

    private string DefaultRemote => (Remotes.FirstOrDefault(r => r.Name == "origin") ?? Remotes.FirstOrDefault())?.Name ?? "origin";

    private static MainWindow Main => MainWindow.Current;

    // ===================== 새로 읽기 =====================

    private Task? _refreshLoop;
    private bool _pending, _pendingFull;

    // 여러 곳에서 동시에 불러도 한 번에 하나씩. 진행 중이면 끝난 뒤 한 번 더 (기다리면 최신 상태가 보장됨)
    public Task RefreshAsync(bool full)
    {
        if (_disposed) return Task.CompletedTask;
        _pending = true;
        _pendingFull |= full;
        if (_refreshLoop == null || _refreshLoop.IsCompleted) _refreshLoop = RefreshLoopAsync();
        return _refreshLoop;
    }

    private async Task RefreshLoopAsync()
    {
        while (_pending && !_disposed)
        {
            bool full = _pendingFull;
            _pending = _pendingFull = false;
            try
            {
                await RefreshOnceAsync(full);
                _lastRefreshError = null;
            }
            catch (Exception ex)
            {
                var msg = ex is GitException ge ? Ui.Explain(ge.Result.Message) : ex.Message;
                if (msg != _lastRefreshError)
                {
                    _lastRefreshError = msg;
                    if (!Directory.Exists(Repo.Root)) Main.ShowError("저장소 폴더가 없음", Repo.Root);
                    else Main.ShowError("저장소를 읽지 못함", msg, ex.ToString());
                }
            }
        }
    }

    private async Task RefreshOnceAsync(bool full)
    {
        var statusTask = Repo.GetStatusAsync();
        var refsTask = Repo.GetRefsAsync();
        var stashTask = Repo.GetStashesAsync();
        var remotesTask = full || !_loaded ? Repo.GetRemotesAsync() : null;
        await Task.WhenAll(statusTask, refsTask, stashTask, remotesTask ?? Task.CompletedTask);
        if (_disposed) return;

        bool hadChanges = HasChanges;
        int behindBefore = Status.Behind;
        Status = statusTask.Result;
        Refs = refsTask.Result;
        Stashes = stashTask.Result;
        if (remotesTask != null)
        {
            Remotes = remotesTask.Result;
            UpdateHost();
        }

        var key = (Status.HeadSha ?? "-") + "|" + string.Join(",", Refs.Select(r => r.FullName + "=" + r.Target));
        bool logChanged = full || key != _logKey || !_loaded;
        if (logChanged)
        {
            var commits = await Repo.GetLogAsync(_logLimit);
            if (_disposed) return;
            _commits = commits;
            _logKey = key;
        }

        UpdateHeader();
        FillSidebar();
        FillPullRequests();
        Review.RefsChanged();
        UpdateToolbar();
        UpdateBanner();
        if (full || !_loaded) _ = LoadPullRequestsAsync();

        var historyKey = _logKey + "|" + _commits.Count + "|" + Status.TotalChanges + "|" + Status.HeadSha;
        if (logChanged || historyKey != _historyKey)
        {
            _historyKey = historyKey;
            History.Update(_commits, Refs, Status, CanLoadMore);
        }
        _loaded = true;
        await Changes.UpdateAsync();
        if (hadChanges != HasChanges || behindBefore != Status.Behind || full) Main.RefreshTabs();
    }

    public async Task LoadMoreAsync()
    {
        _logLimit += PageSize;
        _commits = await Repo.GetLogAsync(_logLimit);
        _historyKey = "";
        History.Update(_commits, Refs, Status, CanLoadMore);
    }

    // ===================== 명령 실행 =====================

    private int _busy;
    private DateTime _quietUntil;

    // git 쓰기 명령 하나: 실패하면 알림, 끝나면 새로 읽기. 충돌이 나면 변경사항 화면으로
    public async Task<bool> RunAsync(string title, Func<Task<GitResult>> action, bool full = true, bool refresh = true)
    {
        GitResult r;
        _busy++;
        try
        {
            r = await action();
        }
        catch (GitException ge)
        {
            r = ge.Result;
        }
        catch (Exception ex)
        {
            Main.ShowError($"{title} 실패", ex.Message, ex.ToString());
            return false;
        }
        finally
        {
            _busy--;
            _quietUntil = DateTime.UtcNow.AddMilliseconds(500);
        }

        if (refresh || !r.Ok) await RefreshAsync(full);
        if (!r.Ok) ReportFailure(title, r);
        return r.Ok;
    }

    private void ReportFailure(string title, GitResult r)
    {
        if (Status.Conflicted.Count > 0 && (r.Message.Contains("CONFLICT") || r.Output.Contains("CONFLICT") || Status.State != RepoState.Clean))
        {
            ShowChanges();
            // 원래: 안내만 ("파일마다 정리하고 위의 '이어가기'를 누르면 됨") -> 바로 3단 화면으로 가는 [충돌 풀기]
            Main.ShowToast($"충돌 {Status.Conflicted.Count}개", "양쪽에서 같은 곳을 고쳤음. 충돌을 다 풀면 위에서 이어가면 됨",   // 원래: "...충돌을 풀고 위의 '이어가기'를 누르면 됨"
                ToastKind.Error, "충돌 풀기", () => _ = OpenMergeAsync(), fullText: $"$ {r.CommandLine}\n\n{r.Output}\n{r.Message}".Trim());
            return;
        }
        Main.ShowGitError($"{title} 실패", r);
    }

    // 페치/풀/푸시: 툴바에 진행 상황, 버튼 잠금
    private int _remoteBusy;

    public async Task<GitResult> RunRemoteAsync(string title, Func<Action<string>, Task<GitResult>> action)
    {
        _remoteBusy++;
        _busy++;
        UpdateToolbar();
        SetProgress(title, null);
        GitResult r;
        try
        {
            // 뒤에서 자동 페치가 돌고 있으면 끝날 때까지 기다림 (같은 원격 브랜치를 동시에 고치지 않게)
            if (_autoFetch is { IsCompleted: false } running)
            {
                try { await running; } catch { }
            }
            r = await action(line => Dispatcher.BeginInvoke(() => SetProgress(title, line)));
            if (r.Ok) OnRemoteSucceeded();
        }
        catch (GitException ge)
        {
            r = ge.Result;
        }
        finally
        {
            _remoteBusy--;
            _busy--;
            _quietUntil = DateTime.UtcNow.AddMilliseconds(500);
            if (_remoteBusy == 0) SetProgress(null, null);
            UpdateToolbar();
        }
        return r;
    }

    private void SetProgress(string? title, string? line)
    {
        if (title == null)
        {
            BusyText.Text = "";
            ProgressFill.BeginAnimation(WidthProperty, null);
            ProgressFill.Visibility = Visibility.Collapsed;
            ProgressFill.RenderTransform = null;
            return;
        }
        var (stage, percent) = line == null ? ("", (int?)null) : Ui.ParseProgress(line);
        BusyText.Text = stage.Length == 0 ? $"{title} 중…" : percent is int p ? $"{title} · {stage} {p}%" : $"{title} · {stage}";
        ProgressFill.Visibility = Visibility.Visible;
        double total = Math.Max(0, ((FrameworkElement)ProgressFill.Parent).ActualWidth);
        if (percent is int pc)
        {
            ProgressFill.RenderTransform = null;
            ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(total * pc / 100.0, TimeSpan.FromMilliseconds(160)));
        }
        else if (ProgressFill.RenderTransform is not TranslateTransform)
        {
            // 퍼센트를 모를 때: 짧은 막대가 왼쪽에서 오른쪽으로 계속 지나감
            ProgressFill.BeginAnimation(WidthProperty, null);
            ProgressFill.Width = Math.Max(60, total * 0.22);
            var move = new TranslateTransform(-ProgressFill.Width, 0);
            ProgressFill.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-ProgressFill.Width, total, TimeSpan.FromSeconds(1.3))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
        }
    }

    // ===================== 화면 맞추기 =====================

    private void UpdateHeader()
    {
        var s = Status;
        string shortHead = s.HeadSha is { } h ? h[..Math.Min(7, h.Length)] : "";
        BranchName.Text = s.State == RepoState.Rebasing && s.RebaseBranch != null ? s.RebaseBranch
            : s.Branch ?? (s.IsDetached ? $"브랜치 밖 · {shortHead}" : "(알 수 없음)");
        string upstream;
        if (s.State == RepoState.Rebasing) upstream = "리베이스 중";
        else if (s.IsUnborn) upstream = "아직 커밋 없음";
        else if (s.IsDetached) upstream = "커밋을 직접 보는 중";
        else if (s.HasUpstream)
        {
            var local = Refs.FirstOrDefault(r => r.Kind == RefKind.LocalBranch && r.IsHead);
            upstream = local?.UpstreamGone == true ? $"{s.Upstream} (원격에서 지워짐)"
                : s.Ahead == 0 && s.Behind == 0 ? $"{s.Upstream} 과 같음"
                : $"{s.Upstream}" + (s.Ahead > 0 ? $"  ↑{s.Ahead}" : "") + (s.Behind > 0 ? $"  ↓{s.Behind}" : "");
        }
        else upstream = Remotes.Count > 0 ? "원격에 아직 안 올림" : "원격 없음";
        UpstreamText.Text = upstream;
        // 원격을 언제 마지막으로 봤나 (자동 페치). "같음" 이 몇 분 전 기준인지 알 수 있게
        FetchAgeLabel.Text = s.HasUpstream && Remotes.Count > 0 ? FetchAge() ?? "" : "";
        FetchAgeLabel.ToolTip = FetchAgeLabel.Text.Length > 0 ? FetchTooltip() : null;
    }

    private void UpdateToolbar()
    {
        var s = Status;
        ChangesCount.Text = s.TotalChanges > 0 ? s.TotalChanges.ToString("N0") : "";
        bool idle = _remoteBusy == 0;
        bool hasRemote = Remotes.Count > 0;
        FetchButton.IsEnabled = idle && hasRemote;
        FetchButton.ToolTip = FetchTooltip();
        PullButton.IsEnabled = idle && hasRemote && s.Branch != null && s.State == RepoState.Clean;
        PushButton.IsEnabled = idle && s.Branch != null && !s.IsUnborn && s.State == RepoState.Clean;
        PrButton.IsEnabled = idle && s.Branch != null && !s.IsUnborn;

        BehindBadge.Visibility = s.Behind > 0 ? Visibility.Visible : Visibility.Collapsed;
        BehindText.Text = s.Behind.ToString("N0");
        AheadBadge.Visibility = s.Ahead > 0 ? Visibility.Visible : Visibility.Collapsed;
        AheadText.Text = s.Ahead.ToString("N0");

        string mode = AppSettings.Current.PullRebase ? "리베이스" : "병합";
        PullButton.ToolTip = s.HasUpstream
            ? $"{s.Upstream} 의 새 커밋을 받아 합침 ({mode}) · Ctrl+Shift+L" + (s.Behind > 0 ? $"\n받을 커밋 {s.Behind}개" : "") + (AppSettings.Current.PullPreview ? "\n누르면 받을 커밋을 먼저 보여줌" : "")
            : "원격 추적 브랜치가 없음 (먼저 푸시)";
        PushButton.ToolTip = s.HasUpstream
            ? $"{s.Upstream} 로 올리기 · Ctrl+Shift+P" + (s.Ahead > 0 ? $"\n올릴 커밋 {s.Ahead}개" : "") + (AppSettings.Current.PushPreview ? "\n누르면 올라갈 커밋을 먼저 보여줌" : "")
            : hasRemote ? "원격에 처음 올리기 · Ctrl+Shift+P" : "원격을 먼저 추가해야 함";
        StashButton.IsEnabled = !s.IsClean && !s.IsUnborn && s.Conflicted.Count == 0;
    }

    private void UpdateBanner()
    {
        var s = Status;
        BannerButtons.Children.Clear();
        Button Add(string text, string style, Func<Task> act)
        {
            var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Height = 28, Padding = new Thickness(12, 0, 12, 0) };
            b.SetResourceReference(StyleProperty, style);
            b.Click += async (_, _) => await act();
            BannerButtons.Children.Add(b);
            return b;
        }

        int conflicts = s.Conflicted.Count;
        string remain = conflicts > 0 ? $"충돌 파일 {conflicts}개를 정리하면 이어갈 수 있음" : "충돌을 다 정리함. 이어가기를 누르면 끝남";
        Banner.SetResourceReference(Border.BackgroundProperty, conflicts > 0 ? "ConflictBgBrush" : "HunkBgBrush");
        BannerIcon.SetResourceReference(TextBlock.ForegroundProperty, conflicts > 0 ? "DangerBrush" : "AccentBrush");
        BannerIcon.Text = conflicts > 0 ? "" : "";

        // 주 버튼: 충돌이 남았으면 [충돌 풀기], 다 풀면 [이어가기] (원래: 충돌 중엔 [이어가기]를 흐리게만 함)
        void Next(string continueText)
        {
            if (conflicts > 0) Add("충돌 풀기", "PrimaryButton", () => OpenMergeAsync());
            else Add(continueText, "PrimaryButton", () => ContinueAsync());
        }
        switch (s.State)
        {
            case RepoState.Merging:
                BannerTitle.Text = "병합 중";
                BannerText.Text = remain;
                Add("병합 그만두기", "SecondaryButton", () => AbortAsync());
                Next("이어가기 (병합 커밋)");
                break;
            case RepoState.Rebasing:
                BannerTitle.Text = s.RebaseBranch != null ? $"리베이스 중 · {s.RebaseBranch}" : "리베이스 중";
                BannerText.Text = remain;
                Add("이 커밋 건너뛰기", "SecondaryButton", () => RunAsync("건너뛰기", () => Repo.SkipRebaseCommitAsync()));
                Add("리베이스 그만두기", "SecondaryButton", () => AbortAsync());
                Next("이어가기");
                break;
            case RepoState.CherryPicking:
                BannerTitle.Text = "체리픽 중";
                BannerText.Text = remain;
                Add("그만두기", "SecondaryButton", () => AbortAsync());
                Next("이어가기");
                break;
            case RepoState.Reverting:
                BannerTitle.Text = "되돌리기(revert) 중";
                BannerText.Text = remain;
                Add("그만두기", "SecondaryButton", () => AbortAsync());
                Next("이어가기");
                break;
            default:
                if (s.IsDetached)
                {
                    Banner.SetResourceReference(Border.BackgroundProperty, "HunkBgBrush");
                    BannerIcon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                    BannerIcon.Text = "";
                    BannerTitle.Text = "브랜치 밖에 있음";
                    BannerText.Text = "지금 커밋을 직접 보는 중. 여기서 커밋하려면 새 브랜치를 만들어야 남음";
                    Add("새 브랜치 만들기", "SecondaryButton", () => NewBranchAsync(null, null));
                    var back = Refs.Where(r => r.Kind == RefKind.LocalBranch).OrderByDescending(r => r.Name is "main" or "master").FirstOrDefault();
                    if (back != null) Add($"{back.Name} 로 돌아가기", "PrimaryButton", () => CheckoutAsync(back.Name));
                }
                else if (conflicts > 0)
                {
                    // 스태시 꺼내기 등에서 난 충돌 (진행 중인 작업 없음)
                    BannerTitle.Text = $"충돌 {conflicts}개";
                    BannerText.Text = "꺼낸 변경이 지금 파일과 겹침. 풀고 나면 해결됨으로 표시됨";
                    Add("충돌 풀기", "PrimaryButton", () => OpenMergeAsync());
                }
                else
                {
                    Banner.Visibility = Visibility.Collapsed;
                    return;
                }
                break;
        }
        Banner.Visibility = Visibility.Visible;
    }

    public Task ContinueOperationAsync() => ContinueAsync();

    private async Task ContinueAsync()
    {
        var state = Status.State;
        if (await RunAsync("이어가기", () => Repo.ContinueAsync(state)))
        {
            var done = state switch { RepoState.Merging => "병합 끝", RepoState.Rebasing => Status.State == RepoState.Clean ? "리베이스 끝" : null, _ => "끝남" };
            if (done == null) return;
            // 원격보다 앞섰으면 바로 푸시할 수 있게 (PR 브랜치면 PR 에 반영된다고 알려줌)
            var pr = Status.Branch is { } b ? _prs.FirstOrDefault(p => p.Source == b) : null;
            if (Status.Ahead > 0 && Status.HasUpstream && state != RepoState.Rebasing)
                Main.ShowToast(done, pr != null ? $"푸시하면 #{pr.Number} PR 에 반영됨" : "푸시하면 원격에도 올라감", ToastKind.Success, "푸시", () => _ = PushAsync());
            else Main.ShowToast(done, null, ToastKind.Success);
        }
    }

    // ===================== 충돌 풀기 =====================

    // 3단 화면으로. file 이 없으면 첫 충돌 파일. 지운 파일 충돌이면 변경사항에서 한쪽 고르기
    public async Task OpenMergeAsync(FileChange? file = null)
    {
        file ??= Status.Conflicted.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(MergeView.CanOpen)
                 ?? Status.Conflicted.FirstOrDefault();
        if (file == null) return;
        if (!MergeView.CanOpen(file))
        {
            ShowConflict(file);
            return;
        }
        Main.DismissToasts(t => t.StartsWith("충돌 "));   // 충돌 알림은 3단 화면을 가리기만 함
        await Merge.OpenAsync(file);
    }

    // 변경사항 화면에서 이 충돌 파일을 고름 (요약 카드가 보임)
    public void ShowConflict(FileChange file)
    {
        ShowChanges();
        Changes.SelectConflict(file.Path);
    }

    private async Task AbortAsync()
    {
        var state = Status.State;
        var what = state switch { RepoState.Merging => "병합", RepoState.Rebasing => "리베이스", RepoState.CherryPicking => "체리픽", _ => "되돌리기" };
        var sheet = new Sheet($"{what} 그만두기")
        {
            Message = $"{what} 하기 전 상태로 돌아감. 충돌을 정리하던 내용은 사라짐",
            PrimaryText = "그만두기", Danger = true,
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (await RunAsync("그만두기", () => Repo.AbortAsync(state))) Main.ShowToast($"{what} 그만둠", null, ToastKind.Info);
    }

    // ===================== 사이드바 =====================

    private bool _fillingSide;
    private readonly HashSet<string> _collapsed = new();

    private void FillSidebar()
    {
        _fillingSide = true;
        try
        {
            var locals = Refs.Where(r => r.Kind == RefKind.LocalBranch)
                .OrderByDescending(r => r.IsHead).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new SideItem
                {
                    Kind = SideKind.Local, Text = r.Name, Ref = r, IsHead = r.IsHead,
                    Badge = r.UpstreamGone ? "원격 없음" : (r.Ahead > 0 ? $"↑{r.Ahead} " : "") + (r.Behind > 0 ? $"↓{r.Behind}" : ""),
                    Tip = r.Name + (r.Upstream != null ? $"\n추적: {r.Upstream}" + (r.UpstreamGone ? " (지워짐)" : "") : "\n원격에 안 올림")
                          + (r.Subject.Length > 0 ? $"\n\n{r.Subject}" : "") + (r.IsHead ? "" : "\n\n두 번 누르면 이 브랜치로 바꿈"),
                }).ToList();
            Fill(LocalList, locals);
            LocalCount.Text = locals.Count > 0 ? $"  {locals.Count}" : "";

            var remotes = new List<SideItem>();
            foreach (var remote in Remotes)
            {
                var branches = Refs.Where(r => r.Kind == RefKind.RemoteBranch && r.Remote == remote.Name)
                    .OrderBy(r => r.ShortName, StringComparer.OrdinalIgnoreCase).ToList();
                if (branches.Count == 0)
                    remotes.Add(new SideItem { Kind = SideKind.RemoteOnly, Text = remote.Name, Glyph = "", Remote = remote, Dim = true, Tip = $"{remote.FetchUrl}\n아직 페치 안 함" });
                foreach (var b in branches)
                    remotes.Add(new SideItem { Kind = SideKind.Remote, Text = b.Name, Glyph = "", Ref = b, Remote = remote, Tip = $"{b.Name}\n{remote.FetchUrl}" + (b.Subject.Length > 0 ? $"\n\n{b.Subject}" : "") });
            }
            Fill(RemoteList, remotes);
            RemoteCount.Text = remotes.Count(i => i.Kind == SideKind.Remote) is int rc and > 0 ? $"  {rc}" : "";
            NoRemoteText.Visibility = Remotes.Count == 0 && !_collapsed.Contains("remote") ? Visibility.Visible : Visibility.Collapsed;

            var tags = Refs.Where(r => r.Kind == RefKind.Tag).OrderByDescending(r => r.Date ?? DateTimeOffset.MinValue).ThenByDescending(r => r.Name)
                .Select(r => new SideItem
                {
                    Kind = SideKind.Tag, Text = r.Name, Glyph = "", Ref = r,
                    Badge = r.Date is { } d ? Ui.When(d) : "",
                    Tip = r.Name + (r.Subject.Length > 0 ? $"\n{r.Subject}" : ""),
                }).ToList();
            Fill(TagList, tags);
            TagCount.Text = tags.Count > 0 ? $"  {tags.Count}" : "";
            TagHeader.Visibility = tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            var stashes = Stashes.Select(st => new SideItem
            {
                Kind = SideKind.Stash, Text = st.Message.Length > 0 ? st.Message : st.Name, Glyph = "", Stash = st,
                Badge = Ui.When(st.Time),
                Tip = $"{st.Name}" + (st.Branch != null ? $" · {st.Branch} 에서" : "") + $"\n{Ui.FullTime(st.Time)}\n\n두 번 누르면 다시 꺼내 적용함 (스태시는 남음)",
            }).ToList();
            Fill(StashList, stashes);
            StashCount.Text = stashes.Count > 0 ? $"  {stashes.Count}" : "";
        }
        finally { _fillingSide = false; }
        ApplyCollapsed();
    }

    private static void Fill(ListBox list, List<SideItem> items)
    {
        var current = list.ItemsSource as List<SideItem>;
        if (current != null && current.Select(i => i.Look).SequenceEqual(items.Select(i => i.Look))) return;
        var selected = (list.SelectedItem as SideItem)?.Key;
        list.ItemsSource = items;
        if (selected != null) list.SelectedItem = items.FirstOrDefault(i => i.Key == selected);
    }

    private void ApplyCollapsed()
    {
        foreach (var (header, list) in new[] { (LocalHeader, LocalList), (RemoteHeader, RemoteList), (TagHeader, TagList), (StashHeader, StashList) })
        {
            bool closed = _collapsed.Contains((string)header.Tag);
            list.Visibility = closed ? Visibility.Collapsed : Visibility.Visible;
            header.Opacity = closed ? 0.7 : 1;
        }
    }

    private void SectionHeader_Click(object sender, MouseButtonEventArgs e)
    {
        var key = (string)((FrameworkElement)sender).Tag;
        if (!_collapsed.Add(key)) _collapsed.Remove(key);
        ApplyCollapsed();
        FillPullRequests();
        NoRemoteText.Visibility = Remotes.Count == 0 && !_collapsed.Contains("remote") ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<ListBox> SideLists => new[] { LocalList, PrList, RemoteList, TagList, StashList };

    private async void Side_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingSide || e.AddedItems.Count == 0 || e.AddedItems[0] is not SideItem item) return;
        _fillingSide = true;
        foreach (var other in SideLists.Where(l => l != sender)) other.UnselectAll();
        _fillingSide = false;

        // 누르면 히스토리에서 그 커밋으로. PR 은 PR 화면에서 (GitLab 처럼 앱에서 못 보면 보내는 브랜치 끝 커밋)
        if (item.Pr is { } pr)
        {
            if (CanReview)
            {
                ShowPullRequest(pr);
                return;
            }
            var head = Refs.FirstOrDefault(r => r.Kind == RefKind.RemoteBranch && r.Remote == HostRemote && r.ShortName == pr.Source)
                       ?? Refs.FirstOrDefault(r => r.Kind == RefKind.LocalBranch && r.Name == pr.Source);
            if (head != null)
            {
                ShowHistory();
                History.SelectCommit(head.Target);
            }
        }
        else if (item.Stash is { } stash)
        {
            ShowHistory();
            await History.ShowStashAsync(stash);
        }
        else if (item.Ref is { } r)
        {
            ShowHistory();
            if (!History.SelectCommit(r.Target))
                Main.ShowToast("목록에 없는 커밋", $"{r.Name} 은 불러온 커밋 {_commits.Count:N0}개 밖에 있음. 히스토리를 아래로 내리면 더 불러옴");
        }
    }

    private async void Side_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement((ListBox)sender, d) is ListBoxItem { DataContext: SideItem item })
            await OpenItemAsync(item);
    }

    private async void Side_KeyDown(object sender, KeyEventArgs e)
    {
        if (((ListBox)sender).SelectedItem is not SideItem item) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await OpenItemAsync(item);
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            if (item.Kind == SideKind.Local && !item.IsHead) await DeleteBranchAsync(item.Ref!);
            else if (item.Kind == SideKind.Tag) await DeleteTagAsync(item.Ref!);
            else if (item.Kind == SideKind.Stash) await DropStashAsync(item.Stash!);
        }
    }

    private Task OpenItemAsync(SideItem item) => item.Kind switch
    {
        SideKind.Local when !item.IsHead => CheckoutAsync(item.Ref!.Name),
        SideKind.Remote => CheckoutRemoteAsync(item.Ref!),
        SideKind.Tag => CheckoutCommitAsync(item.Ref!.Target, $"태그 {item.Ref!.Name}"),
        SideKind.Stash => ApplyStashAsync(item.Stash!, pop: false),
        SideKind.PullRequest => Run(() => OpenPullRequest(item.Pr!)),
        _ => Task.CompletedTask,
    };

    private static Task Run(Action act)
    {
        act();
        return Task.CompletedTask;
    }

    private void Side_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var list = (ListBox)sender;
        var menu = list.ContextMenu!;
        menu.Items.Clear();
        // 오른쪽 클릭한 줄을 고름 (고르면 히스토리로 가는 동작은 건너뜀)
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(list, d) is ListBoxItem { DataContext: SideItem clicked })
        {
            _fillingSide = true;
            foreach (var other in SideLists.Where(l => l != list)) other.UnselectAll();
            list.SelectedItem = clicked;
            _fillingSide = false;
        }
        if (list.SelectedItem is not SideItem item) { e.Handled = true; return; }

        void Item(string header, Func<Task> act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += async (_, _) => await act();
            menu.Items.Add(mi);
        }
        void Sync(string header, Action act, bool enabled = true) => Item(header, () => { act(); return Task.CompletedTask; }, enabled);
        void Line() => menu.Items.Add(new Separator());

        var s = Status;
        string current = s.Branch ?? "HEAD";
        bool canMergeHere = s.Branch != null && s.State == RepoState.Clean;
        switch (item.Kind)
        {
            case SideKind.Local:
            {
                var r = item.Ref!;
                Item("이 브랜치로 바꾸기", () => CheckoutAsync(r.Name), !r.IsHead);
                Line();
                Item($"{current} 에 병합…", () => MergeAsync(r.Name), canMergeHere && !r.IsHead);
                Item($"{current} 를 이 위로 리베이스…", () => RebaseAsync(r.Name), canMergeHere && !r.IsHead);
                Line();
                Item("여기서 새 브랜치…", () => NewBranchAsync(r.Name, r.Name));
                Item("이름 바꾸기…", () => RenameBranchAsync(r));
                if (r.IsHead) Item("푸시", () => PushAsync());
                if (Host?.SupportsPullRequests == true) Item($"{Host.PullRequestWord} 만들기…", () => CreatePullRequestAsync(r.Name));
                Line();
                Item("삭제…", () => DeleteBranchAsync(r), !r.IsHead);
                Sync("이름 복사", () => Copy(r.Name));
                break;
            }
            case SideKind.Remote:
            {
                var r = item.Ref!;
                Item("내 브랜치로 만들어 바꾸기", () => CheckoutRemoteAsync(r));
                Line();
                Item($"{current} 에 병합…", () => MergeAsync(r.Name), canMergeHere);
                Item($"{current} 를 이 위로 리베이스…", () => RebaseAsync(r.Name), canMergeHere);
                Line();
                Item("여기서 새 브랜치…", () => NewBranchAsync(r.Name, r.Name));
                Item($"{r.Remote} 에서 이 브랜치 삭제…", () => DeleteRemoteBranchAsync(r));
                Line();
                Item($"{r.Remote} 페치", () => FetchAsync(r.Remote));
                if (item.Remote != null && RemoteHost.Parse(item.Remote.FetchUrl) is { } host)
                    Sync("웹에서 보기", () => Ui.OpenUrl(host.BranchUrl(r.ShortName)));
                Sync("이름 복사", () => Copy(r.Name));
                break;
            }
            case SideKind.RemoteOnly:
            {
                var remote = item.Remote!;
                Item($"{remote.Name} 페치", () => FetchAsync(remote.Name));
                Sync("주소 복사", () => Copy(remote.FetchUrl));
                Line();
                Item("원격 삭제…", () => RemoveRemoteAsync(remote));
                break;
            }
            case SideKind.Tag:
            {
                var r = item.Ref!;
                Item("이 태그 체크아웃 (브랜치 밖으로)", () => CheckoutCommitAsync(r.Target, $"태그 {r.Name}"));
                Item("여기서 새 브랜치…", () => NewBranchAsync(r.Name, $"태그 {r.Name}"));
                Line();
                Item($"{DefaultRemote} 에 푸시", () => PushTagAsync(r.Name), Remotes.Count > 0);
                Item("삭제…", () => DeleteTagAsync(r));
                Sync("이름 복사", () => Copy(r.Name));
                break;
            }
            case SideKind.PullRequest:
            {
                var pr = item.Pr!;
                Sync("브라우저에서 열기", () => OpenPullRequest(pr));
                Item($"{pr.Source} 브랜치로 바꾸기", () => CheckoutPullRequestAsync(pr), pr.Source != s.Branch);
                Line();
                Sync("링크 복사", () => Copy(pr.Url), pr.Url.Length > 0);
                Item("목록 새로 읽기", () => LoadPullRequestsAsync(force: true));
                break;
            }
            case SideKind.Stash:
            {
                var st = item.Stash!;
                Item("적용 (스태시는 남김)", () => ApplyStashAsync(st, pop: false));
                Item("꺼내기 (적용하고 스태시 지움)", () => ApplyStashAsync(st, pop: true));
                Line();
                Item("삭제…", () => DropStashAsync(st));
                break;
            }
        }
    }

    private static void Copy(string text)
    {
        try { Clipboard.SetText(text); } catch { }
    }

    private void RepoName_Click(object sender, MouseButtonEventArgs e) => Ui.OpenFolder(Repo.Root);

    private void BranchCard_Click(object sender, MouseButtonEventArgs e) => _ = SwitchBranchAsync();

    private void BranchButton_Click(object sender, RoutedEventArgs e) => _ = SwitchBranchAsync();

    private void NewBranch_Click(object sender, RoutedEventArgs e) => _ = NewBranchAsync(null, null);

    private void AddRemote_Click(object sender, RoutedEventArgs e) => _ = AddRemoteAsync();

    // ===================== 보기 전환 =====================

    private void ViewTab_Checked(object sender, RoutedEventArgs e)
    {
        if (Changes == null || History == null || Review == null) return;
        Changes.Visibility = ChangesTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        History.Visibility = HistoryTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Review.Visibility = PrTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (PrTab.IsChecked == true) _ = LoadPullRequestsAsync();
    }

    public void ShowChanges() => ChangesTab.IsChecked = true;

    public void ShowHistory() => HistoryTab.IsChecked = true;

    // PR 화면 (원격이 GitHub / Bitbucket 일 때만)
    public void ShowReview()
    {
        if (CanReview) PrTab.IsChecked = true;
    }

    public bool IsHistoryShown => HistoryTab.IsChecked == true;

    public bool IsReviewShown => PrTab.IsChecked == true;

    public void FocusMain() => Keyboard.Focus(this);

    // ===================== 단축키 =====================

    public bool HandleKey(KeyEventArgs e)
    {
        if (Merge.IsOpen) return Merge.HandleKey(e);   // 충돌 풀기 화면이 떠 있으면 그 화면 키만
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (ctrl && !shift && (key == Key.D1 || key == Key.NumPad1)) { ShowChanges(); return true; }
        if (ctrl && !shift && (key == Key.D2 || key == Key.NumPad2)) { ShowHistory(); return true; }
        if (ctrl && !shift && (key == Key.D3 || key == Key.NumPad3) && CanReview) { ShowReview(); return true; }
        if (key == Key.F5)
        {
            _ = RefreshAsync(full: true);
            if (IsReviewShown) _ = Review.ReloadAllAsync();
            return true;
        }
        bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (ctrl && alt && key == Key.P) { _ = CreatePullRequestAsync(); return true; }
        if (ctrl && shift && key == Key.P) { _ = PushAsync(); return true; }
        if (ctrl && shift && key == Key.K) { _ = PushAsync(preview: true); return true; }
        if (ctrl && !shift && key == Key.K)
        {
            ShowChanges();
            Dispatcher.BeginInvoke(Changes.FocusMessage, DispatcherPriority.Input);
            return true;
        }
        if (ctrl && shift && key == Key.L) { _ = PullAsync(); return true; }
        if (ctrl && shift && key == Key.F) { _ = FetchAsync(null); return true; }
        if (ctrl && shift && key == Key.S) { _ = StashAsync(); return true; }
        if (ctrl && shift && key == Key.N) { _ = NewBranchAsync(null, null); return true; }
        if (ctrl && !shift && key == Key.B) { _ = SwitchBranchAsync(); return true; }
        if (ctrl && !shift && key == Key.F)
        {
            ShowHistory();
            Dispatcher.BeginInvoke(History.FocusSearch, DispatcherPriority.Input);
            return true;
        }
        return false;
    }

    // ===================== 원격: 페치 / 풀 / 푸시 =====================

    private void Fetch_Click(object sender, RoutedEventArgs e) => _ = FetchAsync(null);

    private void Pull_Click(object sender, RoutedEventArgs e) => _ = PullAsync();

    private void Push_Click(object sender, RoutedEventArgs e) => _ = PushAsync();

    public async Task FetchAsync(string? remote)
    {
        if (_remoteBusy > 0) return;
        if (Remotes.Count == 0)
        {
            Main.ShowToast("원격이 없음", "사이드바의 원격 + 로 주소를 추가해야 함");
            return;
        }
        int behindBefore = Status.Behind;
        var r = await RunRemoteAsync("페치", p => Repo.FetchAsync(remote, p));
        await RefreshAsync(full: true);
        if (!r.Ok)
        {
            Main.ShowGitError("페치 실패", r);
            return;
        }
        var detail = Status.Behind > 0 ? $"{Status.Upstream} 에 받을 커밋 {Status.Behind}개. 풀 하면 합쳐짐"
            : Status.Behind == behindBefore && r.Message.Trim().Length == 0 ? "새 커밋 없음" : null;
        Main.ShowToast("페치함", detail, ToastKind.Success);
    }

    // preview: null = 설정 따름 (기본 켜짐: 먼저 받을 커밋을 보여줌), false = 바로 git pull
    public async Task PullAsync(bool? preview = null)
    {
        if (_remoteBusy > 0) return;
        var s = Status;
        if (s.Branch == null)
        {
            Main.ShowError("브랜치 밖에서는 풀 할 수 없음", "브랜치로 돌아간 뒤 해야 함");
            return;
        }
        if (!s.HasUpstream)
        {
            if (Remotes.Count == 0) Main.ShowToast("원격이 없음", "사이드바의 원격 + 로 주소를 추가해야 함");
            else Main.ShowToast("원격 추적 브랜치가 없음", $"{s.Branch} 를 아직 원격에 안 올렸음. 먼저 푸시하면 연결됨", ToastKind.Info, "푸시", () => _ = PushAsync());
            return;
        }
        if (preview ?? AppSettings.Current.PullPreview)
        {
            await PullWithPreviewAsync(s.Branch, s.Upstream!);
            return;
        }
        bool rebase = AppSettings.Current.PullRebase;
        var r = await RunRemoteAsync("풀", p => Repo.PullAsync(new PullOptions(null, null, rebase, AutoStash: true), p));
        await RefreshAsync(full: true);
        if (r.Ok)
        {
            bool upToDate = r.Output.Contains("Already up to date") || r.Output.Contains("Already up-to-date") || r.Message.Contains("is up to date");
            Main.ShowToast(upToDate ? "이미 최신" : "풀 함", upToDate ? null : $"{s.Upstream} 의 커밋을 {(rebase ? "리베이스로" : "병합으로")} 합침", ToastKind.Success);
        }
        else ReportFailure("풀", r);
    }

    private async Task ForcePushAsync()
    {
        if (Status.Branch == null || !Status.HasUpstream)
        {
            Main.ShowToast("강제 푸시할 수 없음", "원격에 올라간 브랜치에서만 씀");
            return;
        }
        var sheet = new Sheet("강제 푸시")
        {
            Message = $"원격의 {Status.Upstream} 을 내 {Status.Branch} 로 덮어씀. 원격에만 있는 커밋은 사라짐.\n" +
                      "리베이스나 커밋 고치기 뒤에만 씀. 그사이 다른 사람이 올린 커밋이 있으면 멈춤 (force-with-lease)",
            PrimaryText = "강제 푸시", Danger = true,
        };
        if (await Main.ShowSheetAsync(sheet)) await PushAsync(force: true);
    }

    // ===================== 이름 / 이메일 =====================

    public async Task<bool> AskIdentityAsync()
    {
        var (name, email) = await Repo.GetIdentityAsync();
        var sheet = new Sheet("커밋에 남길 이름")
        {
            Message = "커밋마다 이름과 이메일이 남음. GitHub 계정 이메일과 같게 쓰면 프로필에 커밋이 잡힘",
            PrimaryText = "저장하고 계속",
        };
        var n = sheet.Field("이름", name ?? Environment.UserName);
        var m = sheet.Field("이메일", email ?? "", "me@example.com");
        var g = sheet.Check("이 PC 의 모든 저장소에 같이 쓰기", true);
        sheet.OnConfirm = async () =>
        {
            if (n.Text.Trim().Length == 0 || m.Text.Trim().Length == 0) return "이름과 이메일을 둘 다 써야 함";
            await Repo.SetIdentityAsync(n.Text.Trim(), m.Text.Trim(), g.IsChecked == true);
            return null;
        };
        return await Main.ShowSheetAsync(sheet);
    }

    // ===================== 브랜치 =====================

    // 브랜치 바꾸기: 찾기 칸 + 목록 (Ctrl+B)
    public async Task SwitchBranchAsync()
    {
        var sheet = new Sheet("브랜치 바꾸기") { PrimaryText = "바꾸기", Width = 480 };
        var search = sheet.Field("", "", "브랜치 찾기");
        var list = new ListBox { Height = 260, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "RoundRow");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

        var localNames = Refs.Where(r => r.Kind == RefKind.LocalBranch).Select(r => r.Name).ToHashSet();
        var all = Refs.Where(r => r.Kind == RefKind.LocalBranch).OrderByDescending(r => r.IsHead).ThenByDescending(r => r.Date)
            .Concat(Refs.Where(r => r.Kind == RefKind.RemoteBranch && !localNames.Contains(r.ShortName)).OrderByDescending(r => r.Date))
            .ToList();

        FrameworkElement Row(GitRef r)
        {
            var g = new Grid { Height = 32 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new TextBlock { Text = r.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, r.IsHead ? "AccentBrush" : "TextBrush");
            if (r.IsHead) t.FontWeight = FontWeights.SemiBold;
            var d = new TextBlock
            {
                Text = r.IsHead ? "지금" : r.Kind == RefKind.RemoteBranch ? "원격" : r.Date is { } dt ? Ui.When(dt) : "",
                FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            };
            d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Grid.SetColumn(d, 1);
            g.Children.Add(t);
            g.Children.Add(d);
            g.Tag = r;
            return g;
        }

        void Filter()
        {
            var q = search.Text.Trim();
            var shown = all.Where(r => q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Select(Row).ToList();
            list.ItemsSource = shown;
            list.SelectedIndex = shown.Count == 0 ? -1 : shown.Count > 1 && q.Length == 0 && ((GitRef)shown[0].Tag).IsHead ? 1 : 0;
        }
        Filter();
        search.TextChanged += (_, _) => Filter();
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.SelectedIndex < list.Items.Count - 1) { list.SelectedIndex++; list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Up && list.SelectedIndex > 0) { list.SelectedIndex--; list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
        };
        sheet.Add(list, 6);

        var newButton = new Button { Content = "새 브랜치 만들기…", HorizontalAlignment = HorizontalAlignment.Left };
        newButton.SetResourceReference(StyleProperty, "TextButton");
        bool wantNew = false;
        newButton.Click += (_, _) => { wantNew = true; Main.CancelSheetForTest(); };
        sheet.Add(newButton, 0);

        GitRef? picked = null;
        sheet.OnConfirm = () =>
        {
            picked = (list.SelectedItem as FrameworkElement)?.Tag as GitRef;
            return Task.FromResult<string?>(picked == null ? "고를 브랜치가 없음" : null);
        };
        bool doubleClicked = false;
        list.MouseDoubleClick += (_, _) =>
        {
            picked = (list.SelectedItem as FrameworkElement)?.Tag as GitRef;
            if (picked != null) { doubleClicked = true; Main.CancelSheetForTest(); }
        };

        bool ok = await Main.ShowSheetAsync(sheet);
        if (wantNew) { await NewBranchAsync(null, null); return; }
        if ((!ok && !doubleClicked) || picked == null || picked.IsHead) return;
        if (picked.Kind == RefKind.RemoteBranch) await CheckoutRemoteAsync(picked);
        else await CheckoutAsync(picked.Name);
    }

    public async Task CheckoutAsync(string branch)
    {
        if (branch == Status.Branch) return;
        GitResult r;
        _busy++;
        try { r = await Repo.CheckoutAsync(branch); }
        finally { _busy--; _quietUntil = DateTime.UtcNow.AddMilliseconds(500); }
        await RefreshAsync(full: true);
        if (r.Ok) return;
        if (r.Message.Contains("would be overwritten"))
        {
            Main.ShowToast("브랜치를 바꾸지 못함", "커밋 안 한 변경이 덮어써질 수 있음. 스태시로 치워두고 바꿀 수 있음", ToastKind.Error,
                "스태시하고 바꾸기", () => _ = StashThenAsync(() => CheckoutAsync(branch)), $"$ {r.CommandLine}\n\n{r.Message}");
            return;
        }
        Main.ShowGitError("브랜치를 바꾸지 못함", r);
    }

    private async Task StashThenAsync(Func<Task> next)
    {
        if (await RunAsync("스태시", () => Repo.StashPushAsync($"자동 · {Status.Branch ?? "HEAD"} 에서 치워둠", includeUntracked: true), full: false))
        {
            Main.ShowToast("변경을 스태시에 넣음", "사이드바 스태시에서 다시 꺼낼 수 있음", ToastKind.Info);
            await next();
        }
    }

    public async Task CheckoutRemoteAsync(GitRef remote)
    {
        var local = Refs.FirstOrDefault(r => r.Kind == RefKind.LocalBranch && r.Name == remote.ShortName);
        if (local != null)
        {
            await CheckoutAsync(local.Name);
            return;
        }
        if (await RunAsync("브랜치 만들기", () => Repo.CheckoutTrackingAsync(remote.Name, remote.ShortName)))
            Main.ShowToast($"{remote.ShortName} 브랜치를 만듦", $"{remote.Name} 을 따라감", ToastKind.Success);
    }

    // 히스토리 우클릭: 커밋으로 이동 (그 커밋을 가리키는 브랜치가 하나면 그 브랜치로)
    public Task CheckoutCommitAsync(CommitInfo c) => CheckoutCommitAsync(c.Sha, c.ShortSha + "  " + c.Subject);

    public async Task CheckoutCommitAsync(string sha, string label)
    {
        var branches = Refs.Where(r => r.Kind == RefKind.LocalBranch && r.Target == sha).ToList();
        if (branches.Count == 1)
        {
            await CheckoutAsync(branches[0].Name);
            return;
        }
        var sheet = new Sheet("브랜치 밖으로 이동")
        {
            Message = $"{label}\n\n작업 폴더를 이 커밋 상태로 바꿈. 둘러볼 때 씀. 여기서 커밋하려면 새 브랜치를 만들어야 남음",
            PrimaryText = "이동",
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        await RunAsync("이동", () => Repo.CheckoutDetachedAsync(sha));
    }

    public async Task NewBranchAsync(string? startPoint, string? label)
    {
        var from = label ?? (Status.Branch ?? (Status.HeadSha is { } h ? h[..Math.Min(7, h.Length)] : "지금 위치"));
        var sheet = new Sheet("새 브랜치") { Message = $"{from} 에서 시작", PrimaryText = "만들기" };
        var name = sheet.Field("이름", "", "예: feature/login");
        var go = sheet.Check("만들고 바로 이 브랜치로 바꾸기", true);
        string? made = null;
        sheet.OnConfirm = async () =>
        {
            var n = name.Text.Trim().Replace(' ', '-');
            if (n.Length == 0) return "이름을 써야 함";
            if (Refs.Any(r => r.Kind == RefKind.LocalBranch && r.Name == n)) return "같은 이름의 브랜치가 이미 있음";
            if (!await Repo.IsValidBranchNameAsync(n)) return "쓸 수 없는 이름 (~ ^ : ? * [ \\ 와 .. 은 못 씀)";
            var r = await Repo.CreateBranchAsync(n, startPoint, go.IsChecked == true);
            if (!r.Ok) return Ui.Explain(r.Message);
            made = n;
            return null;
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        await RefreshAsync(full: true);
        if (made != null && go.IsChecked != true) Main.ShowToast($"{made} 브랜치를 만듦", null, ToastKind.Success);
    }

    private async Task RenameBranchAsync(GitRef branch)
    {
        var sheet = new Sheet("브랜치 이름 바꾸기") { PrimaryText = "바꾸기" };
        var name = sheet.Field("새 이름", branch.Name);
        if (branch.Upstream != null) sheet.Note($"원격의 {branch.Upstream} 이름은 그대로임");
        sheet.OnConfirm = async () =>
        {
            var n = name.Text.Trim().Replace(' ', '-');
            if (n.Length == 0) return "이름을 써야 함";
            if (n == branch.Name) return null;
            if (!await Repo.IsValidBranchNameAsync(n)) return "쓸 수 없는 이름";
            var r = await Repo.RenameBranchAsync(branch.Name, n);
            return r.Ok ? null : Ui.Explain(r.Message);
        };
        if (await Main.ShowSheetAsync(sheet)) await RefreshAsync(full: true);
    }

    private async Task DeleteBranchAsync(GitRef branch)
    {
        var sheet = new Sheet("브랜치 삭제")
        {
            Message = $"{branch.Name} 을 지움. 커밋은 다른 브랜치에 병합됐으면 그대로 남음",
            PrimaryText = "삭제", Danger = true,
        };
        var force = sheet.Check("병합 안 된 커밋이 있어도 지우기 (그 커밋은 찾기 어려워짐)", false);
        CheckBox? remoteToo = null;
        if (branch.Upstream != null && !branch.UpstreamGone) remoteToo = sheet.Check($"원격의 {branch.Upstream} 도 지우기", false);
        sheet.OnConfirm = async () =>
        {
            var r = await Repo.DeleteBranchAsync(branch.Name, force.IsChecked == true);
            if (!r.Ok)
                return r.Message.Contains("not fully merged") ? "아직 병합 안 된 커밋이 있음. 그래도 지우려면 위 체크를 켜야 함" : Ui.Explain(r.Message);
            return null;
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (remoteToo?.IsChecked == true)
        {
            var remoteRef = Refs.FirstOrDefault(r => r.Kind == RefKind.RemoteBranch && r.Name == branch.Upstream);
            if (remoteRef != null) await DeleteRemoteBranchCoreAsync(remoteRef);
        }
        await RefreshAsync(full: true);
        Main.ShowToast($"{branch.Name} 브랜치를 지움", null, ToastKind.Success);
    }

    private async Task DeleteRemoteBranchAsync(GitRef remote)
    {
        var sheet = new Sheet("원격 브랜치 삭제")
        {
            Message = $"{remote.Remote} 서버에서 {remote.ShortName} 브랜치를 지움. 다른 사람도 못 보게 됨",
            PrimaryText = "원격에서 삭제", Danger = true,
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (await DeleteRemoteBranchCoreAsync(remote)) Main.ShowToast($"{remote.Name} 을 지움", null, ToastKind.Success);
        await RefreshAsync(full: true);
    }

    private async Task<bool> DeleteRemoteBranchCoreAsync(GitRef remote)
    {
        var r = await RunRemoteAsync("원격 브랜치 삭제", p => Repo.DeleteRemoteBranchAsync(remote.Remote!, remote.ShortName, p));
        if (!r.Ok) Main.ShowGitError("원격 브랜치를 지우지 못함", r);
        return r.Ok;
    }

    private async Task MergeAsync(string reference)
    {
        var target = Status.Branch ?? "HEAD";
        var sheet = new Sheet("병합") { Message = $"{reference} 의 커밋을 {target} 에 합침", PrimaryText = "병합" };
        var normal = sheet.Choice("기본", "앞으로 감기만 되면 감고, 아니면 병합 커밋을 만듦", true, "merge");
        var noff = sheet.Choice("항상 병합 커밋 만들기 (--no-ff)", "합친 흔적이 그래프에 남음", false, "merge");
        var squash = sheet.Choice("하나로 묶기 (--squash)", "변경만 가져와서 스테이지에 올림. 커밋은 직접", false, "merge");
        if (!await Main.ShowSheetAsync(sheet)) return;
        var mode = noff.IsChecked == true ? MergeMode.NoFastForward : squash.IsChecked == true ? MergeMode.Squash : MergeMode.Default;
        if (await RunAsync("병합", () => Repo.MergeAsync(reference, mode)))
        {
            if (mode == MergeMode.Squash)
            {
                ShowChanges();
                Main.ShowToast("변경을 가져옴", "변경사항에서 메시지를 쓰고 커밋하면 끝", ToastKind.Success);
            }
            else Main.ShowToast("병합함", $"{reference} → {target}", ToastKind.Success);
        }
    }

    private async Task RebaseAsync(string onto)
    {
        var branch = Status.Branch ?? "HEAD";
        var sheet = new Sheet("리베이스")
        {
            Message = $"{branch} 의 커밋을 {onto} 맨 위로 옮겨 다시 쌓음. 그래프가 한 줄이 됨.\n이미 푸시한 커밋이면 나중에 강제 푸시가 필요함",
            PrimaryText = "리베이스",
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (await RunAsync("리베이스", () => Repo.RebaseAsync(onto))) Main.ShowToast("리베이스 끝", $"{branch} 가 {onto} 위로 옮겨짐", ToastKind.Success);
    }

    // ===================== 히스토리 우클릭 =====================

    public async Task NewTagAsync(CommitInfo c)
    {
        var sheet = new Sheet("태그 붙이기") { Message = $"{c.ShortSha}  {c.Subject}", PrimaryText = "만들기" };
        var name = sheet.Field("이름", "", "예: v1.0.0");
        var message = sheet.Field("메시지 (쓰면 주석 태그)", "", "선택");
        CheckBox? push = Remotes.Count > 0 ? sheet.Check($"만들고 {DefaultRemote} 에도 푸시", false) : null;
        string? made = null;
        sheet.OnConfirm = async () =>
        {
            var n = name.Text.Trim();
            if (n.Length == 0) return "이름을 써야 함";
            if (Refs.Any(r => r.Kind == RefKind.Tag && r.Name == n)) return "같은 이름의 태그가 이미 있음";
            if (n.Contains(' ') || !await Repo.IsValidBranchNameAsync(n)) return "쓸 수 없는 이름";
            var r = await Repo.CreateTagAsync(n, c.Sha, message.Text.Trim().Length > 0 ? message.Text.Trim() : null);
            if (!r.Ok) return Ui.Explain(r.Message);
            made = n;
            return null;
        };
        if (!await Main.ShowSheetAsync(sheet) || made == null) return;
        await RefreshAsync(full: true);
        if (push?.IsChecked == true) await PushTagAsync(made);
        else Main.ShowToast($"태그 {made}", null, ToastKind.Success);
    }

    private async Task PushTagAsync(string tag)
    {
        var remote = DefaultRemote;
        var r = await RunRemoteAsync("태그 푸시", p => Repo.PushTagAsync(remote, tag, p));
        await RefreshAsync(full: false);
        if (r.Ok) Main.ShowToast($"태그 {tag} 푸시함", remote, ToastKind.Success);
        else Main.ShowGitError("태그를 푸시하지 못함", r);
    }

    private async Task DeleteTagAsync(GitRef tag)
    {
        var sheet = new Sheet("태그 삭제") { Message = $"{tag.Name} 태그를 지움. 커밋은 그대로", PrimaryText = "삭제", Danger = true };
        CheckBox? remoteToo = Remotes.Count > 0 ? sheet.Check($"{DefaultRemote} 에서도 지우기", false) : null;
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (!await RunAsync("태그 삭제", () => Repo.DeleteTagAsync(tag.Name))) return;
        if (remoteToo?.IsChecked == true)
        {
            var remote = DefaultRemote;
            var r = await RunRemoteAsync("원격 태그 삭제", p => Repo.DeleteRemoteTagAsync(remote, tag.Name, p));
            if (!r.Ok) Main.ShowGitError("원격 태그를 지우지 못함", r);
        }
        Main.ShowToast($"태그 {tag.Name} 지움", null, ToastKind.Success);
    }

    public async Task CherryPickAsync(CommitInfo c)
    {
        if (await RunAsync("체리픽", () => Repo.CherryPickAsync(c.Sha, c.IsMerge)))
            Main.ShowToast("체리픽함", $"{c.ShortSha}  {c.Subject}", ToastKind.Success);
    }

    public async Task RevertAsync(CommitInfo c)
    {
        var sheet = new Sheet("되돌리는 커밋 만들기")
        {
            Message = $"{c.ShortSha}  {c.Subject}\n\n이 커밋이 바꾼 내용을 반대로 하는 새 커밋을 만듦. 기록은 지워지지 않음",
            PrimaryText = "만들기",
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (await RunAsync("되돌리기", () => Repo.RevertAsync(c.Sha, c.IsMerge)))
            Main.ShowToast("되돌리는 커밋을 만듦", c.Subject, ToastKind.Success);
    }

    public async Task ResetAsync(CommitInfo c)
    {
        var branch = Status.Branch ?? "HEAD";
        var sheet = new Sheet("여기로 리셋") { Message = $"{branch} 가 {c.ShortSha}  {c.Subject} 를 가리키게 함", PrimaryText = "리셋" };
        var soft = sheet.Choice("커밋만 되돌리기 (soft)", "그 뒤 커밋들의 변경은 스테이지에 그대로 남음", false, "reset");
        var mixed = sheet.Choice("커밋과 스테이지 되돌리기 (mixed, 기본)", "변경은 작업 폴더에 남음. 다시 골라서 커밋할 때", true, "reset");
        var hard = sheet.Choice("전부 되돌리기 (hard)", "커밋 안 한 변경까지 지워짐. 되돌리기 어려움", false, "reset");
        if (!await Main.ShowSheetAsync(sheet)) return;
        var mode = soft.IsChecked == true ? ResetMode.Soft : hard.IsChecked == true ? ResetMode.Hard : ResetMode.Mixed;
        if (mode == ResetMode.Hard && !Status.IsClean)
        {
            var sure = new Sheet("커밋 안 한 변경이 사라짐")
            {
                Message = $"파일 {Status.TotalChanges}개의 변경이 지워짐. 계속할까?",
                PrimaryText = "지우고 리셋", Danger = true,
            };
            if (!await Main.ShowSheetAsync(sure)) return;
        }
        if (await RunAsync("리셋", () => Repo.ResetAsync(c.Sha, mode)))
            Main.ShowToast("리셋함", $"{branch} → {c.ShortSha}", ToastKind.Success);
    }

    // ===================== 스태시 =====================

    private void Stash_Click(object sender, RoutedEventArgs e) => _ = StashAsync();

    public async Task StashAsync()
    {
        if (Status.IsClean)
        {
            Main.ShowToast("치워둘 변경이 없음");
            return;
        }
        if (Status.IsUnborn)
        {
            Main.ShowToast("첫 커밋 전에는 스태시할 수 없음");
            return;
        }
        var sheet = new Sheet("스태시")
        {
            Message = $"커밋 안 한 변경 {Status.TotalChanges}개를 잠시 치워두고 작업 폴더를 깨끗하게 함. 나중에 다시 꺼낼 수 있음",
            PrimaryText = "치워두기",
        };
        var message = sheet.Field("메모 (선택)", "", "무엇을 하던 중인지");
        var untracked = sheet.Check("새 파일도 같이", true);
        sheet.OnConfirm = async () =>
        {
            var r = await Repo.StashPushAsync(message.Text.Trim(), untracked.IsChecked == true);
            return r.Ok ? null : Ui.Explain(r.Message);
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        await RefreshAsync(full: false);
        Main.ShowToast("스태시에 넣음", "사이드바 스태시에서 다시 꺼낼 수 있음", ToastKind.Success);
    }

    private async Task ApplyStashAsync(StashInfo stash, bool pop)
    {
        GitResult r;
        _busy++;
        try
        {
            r = await Repo.StashApplyAsync(stash.Index, pop);
            // 스테이지 상태까지는 못 살릴 때: 파일 내용만 다시
            if (!r.Ok && r.Message.Contains("--index")) r = await Repo.StashApplyAsync(stash.Index, pop, restoreIndex: false);
        }
        finally { _busy--; _quietUntil = DateTime.UtcNow.AddMilliseconds(500); }
        await RefreshAsync(full: false);
        if (r.Ok)
        {
            ShowChanges();
            Main.ShowToast(pop ? "스태시를 꺼냄" : "스태시를 적용함", stash.Message, ToastKind.Success);
        }
        else ReportFailure(pop ? "꺼내기" : "적용", r);
    }

    private async Task DropStashAsync(StashInfo stash)
    {
        var sheet = new Sheet("스태시 삭제") { Message = $"{stash.Message}\n\n치워둔 변경을 지움. 되돌리기 어려움", PrimaryText = "삭제", Danger = true };
        if (!await Main.ShowSheetAsync(sheet)) return;
        if (await RunAsync("스태시 삭제", () => Repo.StashDropAsync(stash.Index), full: false))
            Main.ShowToast("스태시를 지움", null, ToastKind.Success);
    }

    // ===================== 원격 추가 / 삭제 =====================

    public async Task<bool> AddRemoteAsync()
    {
        var sheet = new Sheet("원격 추가")
        {
            Message = "GitHub 같은 서버의 저장소 주소. 빈 저장소를 먼저 만들고 그 주소를 붙여넣으면 됨",
            PrimaryText = "추가",
        };
        var url = sheet.Field("주소", "", "https://github.com/me/repo.git");
        var name = sheet.Field("이름", Remotes.Count == 0 ? "origin" : "", "origin");
        sheet.Focus(url);
        sheet.OnConfirm = async () =>
        {
            var u = url.Text.Trim();
            var n = name.Text.Trim();
            if (u.Length == 0) return "주소를 써야 함";
            if (n.Length == 0 || n.Contains(' ')) return "이름을 써야 함 (띄어쓰기 없이)";
            if (Remotes.Any(r => r.Name == n)) return "같은 이름의 원격이 이미 있음";
            var r = await Repo.AddRemoteAsync(n, u);
            return r.Ok ? null : Ui.Explain(r.Message);
        };
        if (!await Main.ShowSheetAsync(sheet)) return false;
        await RefreshAsync(full: true);
        return true;
    }

    private async Task RemoveRemoteAsync(RemoteInfo remote)
    {
        var sheet = new Sheet("원격 삭제")
        {
            Message = $"{remote.Name} ({remote.FetchUrl}) 연결을 지움. 서버의 저장소는 그대로임",
            PrimaryText = "삭제", Danger = true,
        };
        if (!await Main.ShowSheetAsync(sheet)) return;
        await RunAsync("원격 삭제", () => Repo.RemoveRemoteAsync(remote.Name));
    }

    // ===================== 더 보기 메뉴 =====================

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu!;
        menu.Items.Clear();
        void Item(string header, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        Item("탐색기에서 열기", () => Ui.OpenFolder(Repo.Root));
        Item("터미널 열기", () => Ui.OpenTerminal(Repo.Root, Repo.Git.GitPath));
        if (WebUrl is { } web) Item("웹에서 열기", () => Ui.OpenUrl(web));
        if (Host is { SupportsPullRequests: true } host)
        {
            menu.Items.Add(new Separator());
            Item($"{host.PullRequestWord} 만들기… (Ctrl+Alt+P)", () => _ = CreatePullRequestAsync(), Status.Branch != null);
            Item($"웹에서 {host.PullRequestWord} 목록", () => Ui.OpenUrl(host.PullRequestsUrl));
            if (host.HasApi) Item($"{host.Name} 로그인…", () => _ = SignInAsync());
        }
        menu.Items.Add(new Separator());
        Item("새 브랜치…", () => _ = NewBranchAsync(null, null));
        Item("원격 추가…", () => _ = AddRemoteAsync());
        Item("풀 미리보기…", () => _ = PullAsync(preview: true), Status.Branch != null && Status.HasUpstream && Status.State == RepoState.Clean && _remoteBusy == 0);
        Item("푸시 미리보기… (Ctrl+Shift+K)", () => _ = PushAsync(preview: true), Status.Branch != null && _remoteBusy == 0);
        Item("강제 푸시…", () => _ = ForcePushAsync(), Status.HasUpstream && _remoteBusy == 0);
        menu.Items.Add(new Separator());
        Item("새로 읽기 (F5)", () => _ = RefreshAsync(full: true));
        Item("경로 복사", () => Copy(Repo.Root));
        Item("탭 닫기", () => Main.CloseTab(this));
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // ===================== 파일 감시 =====================

    private FileSystemWatcher? _watcher;
    private readonly DispatcherTimer _debounce;
    private bool _missed;

    private void StartWatching()
    {
        try
        {
            _watcher = new FileSystemWatcher(Repo.Root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Deleted += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.Error += (_, _) => Poke();
            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            _watcher = null;   // 감시 못 해도 창을 다시 볼 때 새로 읽음
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        var rel = e.FullPath.Length > Repo.Root.Length ? e.FullPath[(Repo.Root.Length + 1)..].Replace('\\', '/') : "";
        if (rel == ".git" || rel.StartsWith(".git/"))
        {
            var inner = rel.Length > 5 ? rel[5..] : "";
            if (inner.EndsWith(".lock") || inner.StartsWith("objects/") || inner.StartsWith("logs/") || inner == "FETCH_HEAD"
                || inner.StartsWith("modules/") || inner.Length == 0)
                return;
        }
        Poke();
    }

    private void Poke() => Dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        _debounce.Stop();
        _debounce.Start();
    });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounce.Stop();
        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    // ===================== 점검 모드용 =====================

    public ChangesView ChangesForTest => Changes;
    public HistoryView HistoryForTest => History;
    public int LocalBranchCountForTest => (LocalList.ItemsSource as List<SideItem>)?.Count ?? 0;
    public int StashCountForTest => (StashList.ItemsSource as List<SideItem>)?.Count ?? 0;
    public bool IsBannerShownForTest => Banner.Visibility == Visibility.Visible;
    public string BannerTitleForTest => BannerTitle.Text;
    public string BranchNameForTest => BranchName.Text;
    public Task<bool> MergeForTest(string reference) => RunAsync("병합", () => Repo.MergeAsync(reference, MergeMode.Default));
    public Task AbortForTest() => RunAsync("그만두기", () => Repo.AbortAsync(Status.State));
    public MergeView MergeViewForTest => Merge;
    public string BannerPrimaryForTest => BannerButtons.Children.OfType<Button>().LastOrDefault()?.Content as string ?? "";
}
