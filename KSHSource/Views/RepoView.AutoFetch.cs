using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 자동 페치 (v0.3): 열어 둔 저장소를 뒤에서 주기적으로 페치해서, 원격에 새 커밋이 왔는지 늘 최신으로 보여줌
//  - MainWindow 가 1분마다 + 창이 앞으로 올 때 부름. 설정한 간격(기본 10분)이 안 지났으면 그냥 넘어감
//  - 마지막 페치 = 이 앱에서 한 것과 .git/FETCH_HEAD 시각 중 늦은 쪽 (SourceTree·터미널·IDE 에서 한 페치도 셈)
//  - 내 브랜치와 작업 폴더는 안 건드림 (페치는 origin/... 같은 원격 브랜치만 바꿈)
//  - 로그인 창은 절대 안 띄움. 로그인이 필요하면 이 저장소만 쉬고 한 번만 알림. 직접 페치/풀/푸시가 성공하면 다시 켬
//  - 네트워크가 끊겼으면 조용히 다음 간격에 다시
public partial class RepoView
{
    // 탭이 많아도 동시에 2개까지만 (저장소 모음 폴더에서 여러 개를 열어 둔 경우)
    private static readonly SemaphoreSlim AutoFetchGate = new(2);

    private DateTime _lastFetchUtc = DateTime.MinValue;     // 이 앱에서 페치에 성공한 때 (자동/직접)
    private DateTime _lastAutoTryUtc = DateTime.MinValue;   // 자동 페치를 마지막으로 해본 때 (실패해도 간격만큼 쉼)
    private Task? _autoFetch;
    private bool _autoFetchRunning;
    private bool _autoFetchPaused;                          // 로그인 문제로 쉬는 중
    private string? _autoFetchError;                        // 마지막 자동 페치가 안 된 이유 (툴팁)

    public static TimeSpan AutoFetchInterval
        => AppSettings.Current.AutoFetchMinutes > 0 ? TimeSpan.FromMinutes(AppSettings.Current.AutoFetchMinutes) : TimeSpan.Zero;

    public DateTime? LastFetchUtc
    {
        get
        {
            var t = Repo.LastFetchTimeUtc is { } disk && disk > _lastFetchUtc ? disk : _lastFetchUtc;
            return t == DateTime.MinValue ? null : t;
        }
    }

    public bool IsAutoFetchPausedForTest => _autoFetchPaused;
    public string FetchAgeForTest => FetchAgeLabel.Text;

    // 1분마다 (MainWindow): "n분 전 확인" 글자를 새로 쓰고, 때가 됐으면 자동 페치
    public void OnMinuteTick()
    {
        if (_disposed || !_loaded) return;
        UpdateHeader();
        UpdateToolbar();
        _ = AutoFetchAsync();
    }

    public Task AutoFetchAsync()
    {
        var interval = AutoFetchInterval;
        if (Offline || _disposed || !_loaded || interval == TimeSpan.Zero) return Task.CompletedTask;
        if (Remotes.Count == 0 || _autoFetchPaused || _autoFetchRunning || _remoteBusy > 0 || _busy > 0) return Task.CompletedTask;
        var now = DateTime.UtcNow;
        if (LastFetchUtc is { } last && now - last < interval) return Task.CompletedTask;
        if (now - _lastAutoTryUtc < interval) return Task.CompletedTask;
        return _autoFetch = RunAutoFetchAsync();
    }

    // 점검 모드: 간격/인터넷 설정과 상관없이 지금 한 번
    public Task AutoFetchNowForTestAsync() => _autoFetch = RunAutoFetchAsync();

    private async Task RunAutoFetchAsync()
    {
        _autoFetchRunning = true;
        _lastAutoTryUtc = DateTime.UtcNow;
        string? upstream = Status.Upstream;
        int behindBefore = Status.Behind;
        UpdateHeader();
        UpdateToolbar();

        BackgroundFetchResult? r = null;
        await AutoFetchGate.WaitAsync();
        try
        {
            if (!_disposed)
            {
                // 서버가 답이 없으면 90초에 끊음 (다음 간격에 다시)
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                r = await Repo.FetchInBackgroundAsync(cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            _autoFetchError = "서버가 90초 안에 답하지 않음";
        }
        catch (Exception ex)
        {
            _autoFetchError = ex.Message;
        }
        finally
        {
            AutoFetchGate.Release();
            _autoFetchRunning = false;
        }
        if (_disposed) return;

        if (r is { Ok: false, NeedsLogin: true })
        {
            _autoFetchPaused = true;
            _autoFetchError = "로그인이 필요해서 쉬는 중";
            UpdateHeader();
            UpdateToolbar();
            Main.ShowToast("자동 Fetch를 쉬는 중",
                KshVoice.Say("source.tip.autofetch", Repo.Name),
                ToastKind.Info, "Fetch", () => _ = FetchAsync(null), say: KshVoice.SayOrNull("source.autofetch.paused"));
            return;
        }
        if (r != null)
        {
            if (r.Ok)
            {
                _lastFetchUtc = DateTime.UtcNow;
                _autoFetchError = null;
            }
            else _autoFetchError = FirstLine(Ui.Explain(r.Result.Message));
            // 원격이 여러 개면 하나가 실패해도 나머지는 받아졌을 수 있음
            if (r.Changed)
            {
                await RefreshAsync(full: false);
                _ = LoadPullRequestsAsync();
            }
        }
        UpdateHeader();
        UpdateToolbar();
        if (_disposed || upstream == null || Status.Upstream != upstream || Status.Behind <= behindBefore) return;
        await NotifyNewCommitsAsync(upstream, Status.Behind - behindBefore);
    }

    // 지금 브랜치가 따라가는 원격 브랜치에 새 커밋: 누가 무엇을 올렸는지 + 풀 버튼
    private async Task NotifyNewCommitsAsync(string upstream, int count)
    {
        string? detail = null;
        try
        {
            var newest = await Repo.GetCommitsBetweenAsync("HEAD", upstream, 1);
            if (newest.Count > 0)
            {
                var c = newest[0];
                detail = $"{c.Author} · {c.Subject}" + (count > 1 ? $" 외 {count - 1}개" : "");
            }
        }
        catch
        {
            // 커밋 정보는 없어도 알림은 띄움
        }
        if (_disposed) return;
        bool here = Main.ActiveRepo == this;
        var where = here ? "" : $"{Repo.Name} · ";
        var title = where + $"{upstream} 에 새 Commit {count}개";
        var say = KshVoice.SayOrNull("source.newCommits", upstream, count) is { } line ? where + line : null;   // v3.2 캐릭터 말투 (다른 저장소면 이름은 그대로 앞에)
        if (here) Main.ShowToast(title, detail, ToastKind.Info, "Pull", () => _ = PullAsync(), say: say);
        else Main.ShowToast(title, detail, ToastKind.Info, "보기", () => Main.Activate(this), say: say);
    }

    // 직접 한 페치/풀/푸시가 성공: 로그인이 됐다는 뜻이라 자동 페치를 다시 켬
    // (페치/풀 시각은 .git/FETCH_HEAD 로 알 수 있어서 따로 안 적음)
    private void OnRemoteSucceeded()
    {
        _autoFetchPaused = false;
        _autoFetchError = null;
    }

    // 브랜치 카드 둘째 줄 오른쪽 "3분 전 확인"
    private string? FetchAge()
    {
        if (_autoFetchRunning) return "확인 중";
        if (_autoFetchPaused) return "자동 Fetch 쉼";
        if (LastFetchUtc is not { } t) return null;
        return Ago(DateTime.UtcNow - t) + " 확인";
    }

    private string FetchTooltip()
    {
        var lines = new List<string> { "Remote에서 새 Commit 가져오기 (내 Branch는 그대로) · Ctrl+Shift+F" };
        if (LastFetchUtc is { } t) lines.Add($"마지막 확인: {t.ToLocalTime():HH:mm} ({Ago(DateTime.UtcNow - t)})");
        var interval = AutoFetchInterval;
        if (_autoFetchPaused) lines.Add("자동 Fetch: 로그인이 필요해서 쉬는 중. 한 번 직접 Fetch하면 다시 켜짐");
        else if (interval == TimeSpan.Zero) lines.Add("자동 Fetch: 꺼짐 (설정에서 켤 수 있음)");
        else lines.Add($"자동 Fetch: {interval.TotalMinutes:0}분마다");
        if (_autoFetchError != null && !_autoFetchPaused) lines.Add($"마지막 자동 Fetch 실패: {_autoFetchError}");
        return string.Join("\n", lines);
    }

    private static string Ago(TimeSpan span)
        => span.TotalMinutes < 1 ? "방금"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes}분 전"
            : span.TotalDays < 1 ? $"{(int)span.TotalHours}시간 전"
            : $"{(int)span.TotalDays}일 전";

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 120 ? line[..120] + "…" : line;
    }
}
