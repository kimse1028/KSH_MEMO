using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace HinamizawaGit.Core;

// ===================== PR 보기 / 코멘트 / 승인 / 병합 (v0.4) =====================

public enum PrVote { None, Approved, ChangesRequested }

// 리뷰어/참여자 한 명
public sealed record PrParticipant(string Id, string Name, PrVote Vote, bool IsReviewer);

// 코멘트 하나. Path/Line 이 있으면 파일 줄에 단 코멘트. ParentId 가 있으면 답글
//  Kind: GitHub 는 답글 다는 곳이 달라서 구분 (issue = 대화, review-comment = 줄 코멘트, review = 리뷰 요약)
public sealed record PrComment(string Id, string Author, string Body, DateTimeOffset? Created,
    string? Path = null, int? Line = null, string? ParentId = null, PrVote Vote = PrVote.None, string Kind = "comment");

// 병합 방식. 서비스마다 이름(id)이 달라서 뜻으로 묶음
public enum MergeKind
{
    MergeCommit,            // 병합 커밋 (git merge --no-ff)
    FastForwardOrMerge,     // 되면 패스트포워드, 안 되면 병합 커밋 (Bitbucket DC "ff")
    FastForwardOnly,        // 패스트포워드만
    Rebase,                 // 리베이스 후 패스트포워드 (GitHub Rebase and merge)
    RebaseMerge,            // 리베이스 후 병합 커밋
    Squash,                 // 스쿼시
    SquashFastForwardOnly,  // 스쿼시, 뒤처져 있으면 거절
    Other,
}

public sealed record MergeOption(string Id, MergeKind Kind, bool IsDefault)
{
    public string Name => MergeStrategies.Name(Kind, Id);
    public string Summary => MergeStrategies.Summary(Kind);
    // 이 방식이 새 커밋 메시지를 쓰나 (메시지 칸을 보여줄지)
    public bool WritesCommit => Kind is MergeKind.MergeCommit or MergeKind.FastForwardOrMerge or MergeKind.RebaseMerge
        or MergeKind.Squash or MergeKind.SquashFastForwardOnly or MergeKind.Other;
}

public static class MergeStrategies
{
    public static MergeKind KindOf(HostKind host, string id) => (host, id) switch
    {
        (HostKind.GitHub, "merge") => MergeKind.MergeCommit,
        (HostKind.GitHub, "squash") => MergeKind.Squash,
        (HostKind.GitHub, "rebase") => MergeKind.Rebase,
        // Bitbucket Cloud
        (_, "merge_commit") => MergeKind.MergeCommit,
        (_, "fast_forward") => MergeKind.FastForwardOnly,
        (_, "squash_fast_forward") => MergeKind.SquashFastForwardOnly,
        (_, "rebase_fast_forward") => MergeKind.Rebase,
        (_, "rebase_merge") => MergeKind.RebaseMerge,
        // Bitbucket Data Center
        (_, "no-ff") => MergeKind.MergeCommit,
        (_, "ff") => MergeKind.FastForwardOrMerge,
        (_, "ff-only") => MergeKind.FastForwardOnly,
        (_, "rebase-no-ff") => MergeKind.RebaseMerge,
        (_, "rebase-ff-only") => MergeKind.Rebase,
        (_, "squash-ff-only") => MergeKind.SquashFastForwardOnly,
        (_, "squash") => MergeKind.Squash,
        _ => MergeKind.Other,
    };

    public static string Name(MergeKind kind, string id) => kind switch
    {
        MergeKind.MergeCommit => "Merge Commit",
        MergeKind.FastForwardOrMerge => "Fast-forward (안 되면 Merge Commit)",
        MergeKind.FastForwardOnly => "Fast-forward",
        MergeKind.Rebase => "Rebase",
        MergeKind.RebaseMerge => "Rebase + Merge Commit",
        MergeKind.Squash => "Squash",
        MergeKind.SquashFastForwardOnly => "Squash (뒤처지면 막음)",
        _ => id,
    };

    // 병합하면 받는 브랜치 기록이 어떻게 남는지 (화면 설명. 원래 "대상 브랜치" -> 화면 말과 맞춰 "받는 브랜치")
    public static string Summary(MergeKind kind) => kind switch
    {
        MergeKind.MergeCommit => "PR Commit이 전부 그대로 남고 Merge Commit 1개가 더 생김. 갈라졌다 합쳐진 모양이 기록에 보여서 내역이 다 남음",
        MergeKind.FastForwardOrMerge => "받는 Branch가 그사이 안 움직였으면 앞으로 옮기기만 하고, 움직였으면 Merge Commit을 만듦",
        MergeKind.FastForwardOnly => "받는 Branch를 PR 끝 Commit으로 옮기기만 함. 새 Commit 없이 해시 그대로. 받는 Branch가 그사이 움직였으면 안 됨",
        MergeKind.Rebase => "PR Commit을 받는 Branch 끝에 하나씩 다시 붙임 (해시는 새로 생김). Merge Commit 없이 한 줄로, Commit은 다 남음",
        MergeKind.RebaseMerge => "Rebase로 한 줄로 만든 뒤 Merge Commit을 하나 더 붙임. 한 줄 기록과 PR 묶음 표시를 둘 다 가짐",
        MergeKind.Squash => "PR Commit을 하나로 합쳐 새 Commit 1개로 올림. 받는 Branch에는 PR 하나 = Commit 하나. 중간 Commit은 PR 페이지에만 남음",
        MergeKind.SquashFastForwardOnly => "Squash와 같음. 다만 보내는 Branch가 뒤처져 있으면 막음",
        _ => "서버에 설정된 방식",
    };
}

public sealed record PullRequestDetail(
    PullRequestInfo Info,
    string Description,
    string State,                               // OPEN / MERGED / DECLINED (GitHub 는 open/closed/merged 를 맞춰 씀)
    string? HeadSha,
    int Version,                                // Bitbucket DC 병합/승인에 필요한 버전
    IReadOnlyList<PrParticipant> Participants,
    string? Me,                                 // 내 아이디 (승인 표시)
    bool? Mergeable,                            // 서버가 본 병합 가능 여부 (모르면 null)
    string? Blocked,                            // 병합이 막힌 이유 (서버가 알려준 것)
    IReadOnlyList<MergeOption> MergeOptions,
    bool CanDeleteSource,                       // 보내는 브랜치가 같은 저장소에 있어서 지울 수 있나
    bool DeleteSourceDefault)
{
    public bool IsOpen => State == "OPEN";
    public bool ApprovedByMe => Me != null && Participants.Any(p => p.Id == Me && p.Vote == PrVote.Approved);
    public int Approvals => Participants.Count(p => p.Vote == PrVote.Approved);
    public int ChangesRequested => Participants.Count(p => p.Vote == PrVote.ChangesRequested);
}

public sealed record MergeRequest(string? StrategyId, string? Title, string? Message, bool DeleteSourceBranch);

public sealed record MergeOutcome(string? Sha, string? Note);

public sealed partial class PullRequestClient
{
    // Bitbucket Cloud 병합이 오래 걸릴 때 진행 상황을 묻는 간격 (테스트에서 줄임)
    public TimeSpan MergePollInterval { get; set; } = TimeSpan.FromSeconds(2);

    // GitHub 사용자/저장소 API 뿌리 (https://api.github.com 또는 https://ghe/api/v3)
    private string GitHubRoot => Host.ApiBase[..Host.ApiBase.IndexOf("/repos/", StringComparison.Ordinal)];

    private string Item(int number) => Host.Kind switch
    {
        HostKind.GitHub => $"{Host.ApiBase}/pulls/{number}",
        HostKind.BitbucketCloud => $"{Host.ApiBase}/pullrequests/{number}",
        HostKind.BitbucketServer => $"{Host.ApiBase}/pull-requests/{number}",
        _ => throw new NotSupportedException($"{Host.Name} 는 앱에서 PR 을 못 봄"),
    };

    private async Task<JsonNode?> GetJsonAsync(string url, CancellationToken ct)
    {
        var (_, json) = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
        return JsonNode.Parse(json);
    }

    // 있으면 좋은 정보 (내 아이디, 저장소 설정): 권한이 없어서 실패해도 PR 은 보여줌
    private async Task<JsonNode?> TryGetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            return await GetJsonAsync(url, ct).ConfigureAwait(false);
        }
        catch (HostApiException)
        {
            return null;
        }
    }

    // ===================== 상세 =====================

    public async Task<PullRequestDetail> GetDetailAsync(int number, CancellationToken ct = default)
    {
        switch (Host.Kind)
        {
            case HostKind.GitHub:
            {
                var prTask = GetJsonAsync(Item(number), ct);
                var reviewsTask = TryGetJsonAsync($"{Item(number)}/reviews?per_page=100", ct);
                var repoTask = TryGetJsonAsync(Host.ApiBase, ct);
                var meTask = Credential == null ? Task.FromResult<JsonNode?>(null) : TryGetJsonAsync($"{GitHubRoot}/user", ct);
                await Task.WhenAll(prTask, reviewsTask, repoTask, meTask).ConfigureAwait(false);
                return ParseGitHubDetail(Host, prTask.Result!, reviewsTask.Result, repoTask.Result, Str(meTask.Result?["login"]) is { Length: > 0 } me ? me : null);
            }
            case HostKind.BitbucketCloud:
            {
                var prTask = GetJsonAsync(Item(number), ct);
                var meTask = Credential == null ? Task.FromResult<JsonNode?>(null) : TryGetJsonAsync("https://api.bitbucket.org/2.0/user", ct);
                await Task.WhenAll(prTask, meTask).ConfigureAwait(false);
                return ParseCloudDetail(Host, prTask.Result!, Str(meTask.Result?["uuid"]) is { Length: > 0 } me ? me : null);
            }
            case HostKind.BitbucketServer:
            {
                var (headers, json) = await SendAsync(HttpMethod.Get, Item(number), null, ct).ConfigureAwait(false);
                var me = headers.TryGetValues("X-AUSERNAME", out var values) ? values.FirstOrDefault() : null;
                var checkTask = TryGetJsonAsync($"{Item(number)}/merge", ct);
                var settingsTask = TryGetJsonAsync($"{Host.ApiBase}/settings/pull-requests", ct);
                await Task.WhenAll(checkTask, settingsTask).ConfigureAwait(false);
                return ParseServerDetail(Host, JsonNode.Parse(json)!, checkTask.Result, settingsTask.Result, me);
            }
            default:
                throw new NotSupportedException($"{Host.Name} 는 앱에서 PR 을 못 봄");
        }
    }

    public static PullRequestDetail ParseGitHubDetail(RemoteHost host, JsonNode pr, JsonNode? reviews, JsonNode? repo, string? me)
    {
        var info = ParseOne(host, pr)!;
        bool merged = Bool(pr["merged"]);
        string state = merged ? "MERGED" : Str(pr["state"]) == "open" ? "OPEN" : "DECLINED";

        // 사람마다 마지막 리뷰 상태 (댓글만 단 리뷰는 상태를 안 바꿈)
        var votes = new Dictionary<string, PrVote>();
        foreach (var r in Items(reviews))
        {
            var who = Str(r?["user"]?["login"]);
            var vote = Str(r?["state"]) switch { "APPROVED" => PrVote.Approved, "CHANGES_REQUESTED" => PrVote.ChangesRequested, "DISMISSED" => PrVote.None, _ => (PrVote?)null };
            if (who.Length > 0 && vote != null) votes[who] = vote.Value;
        }
        var people = new List<PrParticipant>();
        foreach (var r in Items(pr["requested_reviewers"]))
        {
            var login = Str(r?["login"]);
            if (login.Length > 0 && !votes.ContainsKey(login)) people.Add(new PrParticipant(login, login, PrVote.None, true));
        }
        people.InsertRange(0, votes.Select(v => new PrParticipant(v.Key, v.Key, v.Value, true)));

        // 저장소 설정에서 켠 방식만. 설정을 못 읽으면(권한) 셋 다
        bool Allow(string key) => repo?[key] is not JsonValue v || !v.TryGetValue(out bool b) || b;
        var options = new List<MergeOption>();
        foreach (var (id, key) in new[] { ("merge", "allow_merge_commit"), ("squash", "allow_squash_merge"), ("rebase", "allow_rebase_merge") })
            if (Allow(key)) options.Add(new MergeOption(id, MergeStrategies.KindOf(host.Kind, id), options.Count == 0));

        bool? mergeable = pr["mergeable"] is JsonValue mv && mv.TryGetValue(out bool m) ? m : null;
        string? blocked = Str(pr["mergeable_state"]) switch
        {
            "dirty" => "충돌이 있음",
            "blocked" => "필수 리뷰나 검사가 아직 안 끝남",
            "behind" => "받는 Branch보다 뒤처져 있음 (Branch 보호 규칙)",
            "draft" => "초안 PR",
            _ => null,
        };
        bool sameRepo = Str(pr["head"]?["repo"]?["full_name"]) == Str(pr["base"]?["repo"]?["full_name"]);
        return new PullRequestDetail(info, Str(pr["body"]), state, Str(pr["head"]?["sha"]), 0, people, me, mergeable, blocked, options,
            sameRepo, repo != null && Bool(repo["delete_branch_on_merge"]));
    }

    public static PullRequestDetail ParseCloudDetail(RemoteHost host, JsonNode pr, string? me)
    {
        var info = ParseOne(host, pr)!;
        var people = Items(pr["participants"]).Select(p =>
        {
            var vote = Bool(p?["approved"]) ? PrVote.Approved : Str(p?["state"]) == "changes_requested" ? PrVote.ChangesRequested : PrVote.None;
            return new PrParticipant(Str(p?["user"]?["uuid"]), Str(p?["user"]?["display_name"]), vote, Str(p?["role"]) == "REVIEWER");
        }).Where(p => p.IsReviewer || p.Vote != PrVote.None).ToList();

        // 대상 브랜치에서 허용된 방식 (없으면 예전부터 있던 셋)
        var branch = pr["destination"]?["branch"];
        var ids = Items(branch?["merge_strategies"]).Select(Str).Where(s => s.Length > 0).ToList();
        if (ids.Count == 0) ids = new List<string> { "merge_commit", "squash", "fast_forward" };
        var def = Str(branch?["default_merge_strategy"]) is { Length: > 0 } d && ids.Contains(d) ? d : ids[0];
        var options = ids.Select(id => new MergeOption(id, MergeStrategies.KindOf(host.Kind, id), id == def))
            .OrderByDescending(o => o.IsDefault).ToList();

        bool sameRepo = Str(pr["source"]?["repository"]?["full_name"]) is var s && (s.Length == 0 || s == Str(pr["destination"]?["repository"]?["full_name"]));
        return new PullRequestDetail(info, Str(pr["description"]), Str(pr["state"]), Str(pr["source"]?["commit"]?["hash"]), 0, people, me,
            null, null, options, sameRepo, Bool(pr["close_source_branch"]));
    }

    public static PullRequestDetail ParseServerDetail(RemoteHost host, JsonNode pr, JsonNode? check, JsonNode? settings, string? me)
    {
        var info = ParseOne(host, pr)!;
        var people = Items(pr["reviewers"]).Select(r =>
        {
            var vote = Str(r?["status"]) switch { "APPROVED" => PrVote.Approved, "NEEDS_WORK" => PrVote.ChangesRequested, _ => PrVote.None };
            var name = Str(r?["user"]?["name"]);
            return new PrParticipant(name, Str(r?["user"]?["displayName"]) is { Length: > 0 } dn ? dn : name, vote, true);
        }).ToList();

        // 병합 방식: 저장소 설정의 켜진 것 (못 읽으면 서버 기본 하나만)
        var options = new List<MergeOption>();
        var config = settings?["mergeConfig"];
        var def = Str(config?["defaultStrategy"]?["id"]);
        foreach (var st in Items(config?["strategies"]))
        {
            var id = Str(st?["id"]);
            if (id.Length == 0 || st?["enabled"] is JsonValue ev && ev.TryGetValue(out bool en) && !en) continue;
            options.Add(new MergeOption(id, MergeStrategies.KindOf(host.Kind, id), id == def));
        }
        if (options.Count == 0) options.Add(new MergeOption(def.Length > 0 ? def : "", def.Length > 0 ? MergeStrategies.KindOf(host.Kind, def) : MergeKind.Other, true));
        options = options.OrderByDescending(o => o.IsDefault).ToList();
        if (!options.Any(o => o.IsDefault)) options[0] = options[0] with { IsDefault = true };

        bool? mergeable = check?["canMerge"] is JsonValue cv && cv.TryGetValue(out bool can) ? can : null;
        string? blocked = null;
        if (check != null && Bool(check["conflicted"])) blocked = "충돌이 있음";
        var vetoes = Items(check?["vetoes"]).Select(v => Str(v?["summaryMessage"])).Where(v => v.Length > 0).ToList();
        if (vetoes.Count > 0) blocked = string.Join(" · ", blocked == null ? vetoes : vetoes.Prepend(blocked));

        string Repo(string side) => Str(pr[side]?["repository"]?["project"]?["key"]) + "/" + Str(pr[side]?["repository"]?["slug"]);
        return new PullRequestDetail(info, Str(pr["description"]), Str(pr["state"]), Str(pr["fromRef"]?["latestCommit"]), Int(pr["version"]),
            people, me, mergeable, blocked, options, Repo("fromRef") == Repo("toRef"), false);
    }

    // ===================== 코멘트 =====================

    public async Task<List<PrComment>> GetCommentsAsync(int number, CancellationToken ct = default)
    {
        var list = new List<PrComment>();
        switch (Host.Kind)
        {
            case HostKind.GitHub:
            {
                var issueTask = GetJsonAsync($"{Host.ApiBase}/issues/{number}/comments?per_page=100", ct);
                var lineTask = GetJsonAsync($"{Item(number)}/comments?per_page=100", ct);
                var reviewTask = GetJsonAsync($"{Item(number)}/reviews?per_page=100", ct);
                await Task.WhenAll(issueTask, lineTask, reviewTask).ConfigureAwait(false);
                list.AddRange(ParseGitHubComments(issueTask.Result, lineTask.Result, reviewTask.Result));
                break;
            }
            case HostKind.BitbucketCloud:
            {
                string? url = $"{Item(number)}/comments?pagelen=100";
                for (int page = 0; url != null && page < 5; page++)
                {
                    var root = await GetJsonAsync(url, ct).ConfigureAwait(false);
                    list.AddRange(ParseCloudComments(root));
                    url = Str(root?["next"]) is { Length: > 0 } next ? next : null;
                }
                break;
            }
            case HostKind.BitbucketServer:
            {
                var root = await GetJsonAsync($"{Item(number)}/activities?limit=200", ct).ConfigureAwait(false);
                list.AddRange(ParseServerComments(root));
                break;
            }
            default:
                throw new NotSupportedException();
        }
        return list.OrderBy(c => c.Created ?? DateTimeOffset.MinValue).ToList();
    }

    public static IEnumerable<PrComment> ParseGitHubComments(JsonNode? issue, JsonNode? lines, JsonNode? reviews)
    {
        foreach (var c in Items(issue))
            yield return new PrComment("i" + Long(c?["id"]), Str(c?["user"]?["login"]), Str(c?["body"]), Time(c?["created_at"]), Kind: "issue");
        foreach (var c in Items(lines))
        {
            var line = c?["line"] is JsonValue lv && lv.TryGetValue(out int l) ? l : c?["original_line"] is JsonValue ov && ov.TryGetValue(out int o) ? o : (int?)null;
            var parent = Long(c?["in_reply_to_id"]) is long p and > 0 ? "r" + p : null;
            yield return new PrComment("r" + Long(c?["id"]), Str(c?["user"]?["login"]), Str(c?["body"]), Time(c?["created_at"]),
                Str(c?["path"]), line, parent, Kind: "review-comment");
        }
        foreach (var r in Items(reviews))
        {
            var state = Str(r?["state"]);
            var body = Str(r?["body"]);
            var vote = state switch { "APPROVED" => PrVote.Approved, "CHANGES_REQUESTED" => PrVote.ChangesRequested, _ => PrVote.None };
            if (body.Length == 0 && vote == PrVote.None) continue;   // 줄 코멘트만 담은 리뷰 껍데기
            yield return new PrComment("v" + Long(r?["id"]), Str(r?["user"]?["login"]), body, Time(r?["submitted_at"]), Vote: vote, Kind: "review");
        }
    }

    public static IEnumerable<PrComment> ParseCloudComments(JsonNode? root)
    {
        foreach (var c in Items(root?["values"]))
        {
            if (Bool(c?["deleted"])) continue;
            var inline = c?["inline"];
            int? line = inline?["to"] is JsonValue tv && tv.TryGetValue(out int t) ? t : inline?["from"] is JsonValue fv && fv.TryGetValue(out int f) ? f : null;
            var parent = c?["parent"]?["id"] is { } pid ? pid.ToString() : null;
            yield return new PrComment(Long(c?["id"]).ToString(), Str(c?["user"]?["display_name"]), Str(c?["content"]?["raw"]), Time(c?["created_on"]),
                inline == null ? null : Str(inline["path"]), line, parent);
        }
    }

    public static IEnumerable<PrComment> ParseServerComments(JsonNode? root)
    {
        var seen = new Dictionary<string, PrComment>();
        void Walk(JsonNode? c, string? parent, string? path, int? line)
        {
            if (c == null) return;
            var id = Long(c["id"]).ToString();
            var created = c["createdDate"] is JsonValue v && v.TryGetValue(out long ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : (DateTimeOffset?)null;
            seen[id] = new PrComment(id, Str(c["author"]?["displayName"]) is { Length: > 0 } n ? n : Str(c["author"]?["name"]), Str(c["text"]), created,
                path, line, parent);
            foreach (var reply in Items(c["comments"])) Walk(reply, id, path, line);
        }
        foreach (var a in Items(root?["values"]))
        {
            if (Str(a?["action"]) != "COMMENTED") continue;
            var anchor = a?["commentAnchor"];
            var path = anchor == null ? null : Str(anchor["path"]) is { Length: > 0 } p ? p : null;
            int? line = anchor?["line"] is JsonValue lv && lv.TryGetValue(out int l) ? l : null;
            Walk(a?["comment"], null, path, line);
        }
        return seen.Values;
    }

    // 댓글 달기. replyTo 가 있으면 그 코멘트에 답글
    public async Task AddCommentAsync(int number, string text, PrComment? replyTo, CancellationToken ct = default)
    {
        switch (Host.Kind)
        {
            case HostKind.GitHub:
                if (replyTo is { Kind: "review-comment" })
                {
                    // 줄 코멘트 답글은 그 줄 대화에 이어 붙음
                    var root = replyTo.ParentId ?? replyTo.Id;
                    await SendAsync(HttpMethod.Post, $"{Item(number)}/comments/{root[1..]}/replies", new JsonObject { ["body"] = text }.ToJsonString(), ct).ConfigureAwait(false);
                }
                else
                {
                    // GitHub 대화 댓글은 답글 구조가 없어서 인용으로
                    var body = replyTo == null ? text : $"> @{replyTo.Author}: {FirstLine(replyTo.Body)}\n\n{text}";
                    await SendAsync(HttpMethod.Post, $"{Host.ApiBase}/issues/{number}/comments", new JsonObject { ["body"] = body }.ToJsonString(), ct).ConfigureAwait(false);
                }
                break;
            case HostKind.BitbucketCloud:
            {
                var body = new JsonObject { ["content"] = new JsonObject { ["raw"] = text } };
                if (replyTo != null && long.TryParse(replyTo.Id, out var pid)) body["parent"] = new JsonObject { ["id"] = pid };
                await SendAsync(HttpMethod.Post, $"{Item(number)}/comments", body.ToJsonString(), ct).ConfigureAwait(false);
                break;
            }
            case HostKind.BitbucketServer:
            {
                var body = new JsonObject { ["text"] = text };
                if (replyTo != null && long.TryParse(replyTo.Id, out var pid)) body["parent"] = new JsonObject { ["id"] = pid };
                await SendAsync(HttpMethod.Post, $"{Item(number)}/comments", body.ToJsonString(), ct).ConfigureAwait(false);
                break;
            }
            default:
                throw new NotSupportedException();
        }
    }

    // ===================== 승인 =====================

    public async Task ApproveAsync(PullRequestDetail pr, bool approve, CancellationToken ct = default)
    {
        int n = pr.Info.Number;
        switch (Host.Kind)
        {
            case HostKind.GitHub:
                if (!approve) throw new HostApiException(0, "GitHub 는 승인 취소를 앱에서 못 함 (브라우저에서 리뷰를 취소해야 함)");
                await SendAsync(HttpMethod.Post, $"{Item(n)}/reviews", new JsonObject { ["event"] = "APPROVE" }.ToJsonString(), ct).ConfigureAwait(false);
                break;
            case HostKind.BitbucketCloud:
                await SendAsync(approve ? HttpMethod.Post : HttpMethod.Delete, $"{Item(n)}/approve", null, ct).ConfigureAwait(false);
                break;
            case HostKind.BitbucketServer:
            {
                var me = pr.Me ?? throw new HostApiException(0, "내 사용자 이름을 몰라서 승인 못 함 (로그인 다시)");
                var body = new JsonObject
                {
                    ["user"] = new JsonObject { ["name"] = me }, ["approved"] = approve, ["status"] = approve ? "APPROVED" : "UNAPPROVED",
                };
                await SendAsync(HttpMethod.Put, $"{Item(n)}/participants/{Uri.EscapeDataString(me.ToLowerInvariant())}", body.ToJsonString(), ct).ConfigureAwait(false);
                break;
            }
            default:
                throw new NotSupportedException();
        }
    }

    // ===================== 병합 =====================

    public async Task<MergeOutcome> MergeAsync(PullRequestDetail pr, MergeRequest request, CancellationToken ct = default)
    {
        int n = pr.Info.Number;
        string? sha = null, note = null;
        switch (Host.Kind)
        {
            case HostKind.GitHub:
            {
                var (_, json) = await SendAsync(HttpMethod.Put, $"{Item(n)}/merge", BuildMergeBody(Host, pr, request), ct).ConfigureAwait(false);
                sha = Str(JsonNode.Parse(json)?["sha"]);
                if (request.DeleteSourceBranch && pr.CanDeleteSource)
                {
                    try
                    {
                        await SendAsync(HttpMethod.Delete, $"{Host.ApiBase}/git/refs/heads/{EscapePath(pr.Info.Source)}", null, ct).ConfigureAwait(false);
                    }
                    catch (HostApiException ex) when (ex.Status == 422)
                    {
                        // 저장소 설정(병합하면 자동 삭제)이 이미 지움
                    }
                    catch (HostApiException ex)
                    {
                        note = $"Merge는 됐는데 {pr.Info.Source} Branch는 못 지움: {FirstLine(ex.Message)}";
                    }
                }
                break;
            }
            case HostKind.BitbucketCloud:
            {
                var (headers, json) = await SendAsync(HttpMethod.Post, $"{Item(n)}/merge", BuildMergeBody(Host, pr, request), ct).ConfigureAwait(false);
                JsonNode? result = JsonNode.Parse(json.Length > 0 ? json : "{}");
                // 오래 걸리는 병합은 202 + 진행 주소를 줌 -> 끝날 때까지 물어봄 (최대 2분)
                if (headers.Location is { } location && Str(result?["state"]) != "MERGED")
                {
                    var deadline = DateTime.UtcNow.AddMinutes(2);
                    while (true)
                    {
                        await Task.Delay(MergePollInterval, ct).ConfigureAwait(false);
                        var status = await GetJsonAsync(location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri(Host.ApiBase), location).ToString(), ct).ConfigureAwait(false);
                        var task = Str(status?["task_status"]);
                        if (task == "SUCCESS")
                        {
                            result = status?["merge_result"];
                            break;
                        }
                        if (task is "FAILED" or "ERROR") throw new HostApiException(0, "Merge 실패: " + (Str(status?["error"]?["message"]) is { Length: > 0 } m ? m : task));
                        if (DateTime.UtcNow > deadline) throw new HostApiException(0, "Merge가 아직 진행 중임. 잠시 뒤 PR 을 다시 열어 보면 됨");
                    }
                }
                sha = Str(result?["merge_commit"]?["hash"]);
                break;
            }
            case HostKind.BitbucketServer:
            {
                var (_, json) = await SendAsync(HttpMethod.Post, $"{Item(n)}/merge?version={pr.Version}", BuildMergeBody(Host, pr, request), ct).ConfigureAwait(false);
                sha = Str(JsonNode.Parse(json)?["properties"]?["mergeCommit"]?["id"]);
                if (request.DeleteSourceBranch && pr.CanDeleteSource)
                {
                    var url = $"{Host.SiteBase}/rest/branch-utils/1.0/projects/{Uri.EscapeDataString(Host.Owner)}/repos/{Uri.EscapeDataString(Host.Repo)}/branches";
                    try
                    {
                        await SendAsync(HttpMethod.Delete, url, new JsonObject { ["name"] = "refs/heads/" + pr.Info.Source, ["dryRun"] = false }.ToJsonString(), ct).ConfigureAwait(false);
                    }
                    catch (HostApiException ex)
                    {
                        note = $"Merge는 됐는데 {pr.Info.Source} Branch는 못 지움: {FirstLine(ex.Message)}";
                    }
                }
                break;
            }
            default:
                throw new NotSupportedException();
        }
        return new MergeOutcome(sha is { Length: > 0 } ? sha : null, note);
    }

    public static string BuildMergeBody(RemoteHost host, PullRequestDetail pr, MergeRequest request)
    {
        var body = new JsonObject();
        bool hasTitle = !string.IsNullOrWhiteSpace(request.Title), hasMessage = !string.IsNullOrWhiteSpace(request.Message);
        switch (host.Kind)
        {
            case HostKind.GitHub:
                if (request.StrategyId is { Length: > 0 } m) body["merge_method"] = m;
                if (hasTitle) body["commit_title"] = request.Title!.Trim();
                if (hasMessage) body["commit_message"] = request.Message!.Trim();
                if (pr.HeadSha is { Length: > 0 } sha) body["sha"] = sha;   // 그사이 누가 푸시했으면 병합 안 함
                break;
            case HostKind.BitbucketCloud:
                body["type"] = "pullrequest";
                if (request.StrategyId is { Length: > 0 } s) body["merge_strategy"] = s;
                body["close_source_branch"] = request.DeleteSourceBranch && pr.CanDeleteSource;
                var text = string.Join("\n\n", new[] { request.Title, request.Message }.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()));
                if (text.Length > 0) body["message"] = text;
                break;
            case HostKind.BitbucketServer:
                if (request.StrategyId is { Length: > 0 } id) body["strategyId"] = id;
                var msg = string.Join("\n\n", new[] { request.Title, request.Message }.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()));
                if (msg.Length > 0) body["message"] = msg;
                break;
            default:
                throw new NotSupportedException();
        }
        return body.ToJsonString();
    }

    private static string EscapePath(string branch) => string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > 80 ? line[..80] + "…" : line;
    }

    private static bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue(out bool b) && b;

    private static long Long(JsonNode? n) => n is JsonValue v && v.TryGetValue(out long l) ? l : 0;
}
