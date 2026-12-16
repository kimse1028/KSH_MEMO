using System.Net;
using System.Text.Json.Nodes;
using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// v0.4: PR 상세 / 코멘트 / 승인 / 병합 (서비스 응답 모양은 각 서비스 API 문서 예시 기준)
public class PullRequestReviewTests
{

    private static readonly RemoteHost GitHub = RemoteHost.Parse("https://github.com/kim/inspection.git")!;

    private static readonly RemoteHost Cloud = RemoteHost.Parse("https://bitbucket.org/hinamizawa/cas.git")!;

    private static readonly RemoteHost Server = RemoteHost.Parse("https://git.company.com/scm/CAS/vision.git")!;

    [Theory]
    [InlineData(HostKind.GitHub, "merge", MergeKind.MergeCommit)]
    [InlineData(HostKind.GitHub, "squash", MergeKind.Squash)]
    [InlineData(HostKind.GitHub, "rebase", MergeKind.Rebase)]
    [InlineData(HostKind.BitbucketCloud, "merge_commit", MergeKind.MergeCommit)]
    [InlineData(HostKind.BitbucketCloud, "fast_forward", MergeKind.FastForwardOnly)]
    [InlineData(HostKind.BitbucketCloud, "squash_fast_forward", MergeKind.SquashFastForwardOnly)]
    [InlineData(HostKind.BitbucketCloud, "rebase_merge", MergeKind.RebaseMerge)]
    [InlineData(HostKind.BitbucketServer, "no-ff", MergeKind.MergeCommit)]
    [InlineData(HostKind.BitbucketServer, "ff", MergeKind.FastForwardOrMerge)]
    [InlineData(HostKind.BitbucketServer, "rebase-ff-only", MergeKind.Rebase)]
    [InlineData(HostKind.BitbucketServer, "squash-ff-only", MergeKind.SquashFastForwardOnly)]
    [InlineData(HostKind.BitbucketServer, "something-new", MergeKind.Other)]
    public void Merge_strategy_ids_map_to_meaning(HostKind host, string id, MergeKind kind)
    {
        Assert.Equal(kind, MergeStrategies.KindOf(host, id));
        Assert.False(string.IsNullOrWhiteSpace(new MergeOption(id, kind, false).Summary));
    }

    [Fact]
    public void GitHub_detail_votes_options_and_block()
    {
        var pr = JsonNode.Parse("""
                {"number":12,"title":"CAS-12 spc upload","body":"설명","state":"open","merged":false,"draft":false,
                "html_url":"https://github.com/kim/inspection/pull/12","updated_at":"2026-12-16T10:00:00Z",
                "user":{"login":"lee"},"head":{"ref":"feature/x","sha":"abc123","repo":{"full_name":"kim/inspection"}},
                "base":{"ref":"main","repo":{"full_name":"kim/inspection"}},
                "mergeable":false,"mergeable_state":"dirty","requested_reviewers":[{"login":"park"}]}
            """)!;
        var reviews = JsonNode.Parse("""
                [{"id":1,"user":{"login":"kim"},"state":"CHANGES_REQUESTED","body":"고쳐줘"},
                {"id":2,"user":{"login":"kim"},"state":"APPROVED","body":""},
                {"id":3,"user":{"login":"choi"},"state":"COMMENTED","body":"질문"}]
            """);
        var repo = JsonNode.Parse("""{"allow_merge_commit":false,"allow_squash_merge":true,"allow_rebase_merge":true,"delete_branch_on_merge":true}""");
        var d = PullRequestClient.ParseGitHubDetail(GitHub, pr, reviews, repo, "kim");
        Assert.Equal("OPEN", d.State);
        Assert.Equal("abc123", d.HeadSha);
        Assert.True(d.ApprovedByMe);   // 마지막 리뷰가 승인
        Assert.Equal(1, d.Approvals);
        Assert.Contains(d.Participants, p => p.Id == "park" && p.Vote == PrVote.None);
        Assert.Equal(new[] { "squash", "rebase" }, d.MergeOptions.Select(o => o.Id));
        Assert.True(d.MergeOptions[0].IsDefault);
        Assert.False(d.Mergeable);
        Assert.Equal("충돌이 있음", d.Blocked);
        Assert.True(d.CanDeleteSource);
        Assert.True(d.DeleteSourceDefault);
    }

    [Fact]
    public void Cloud_detail_uses_branch_merge_strategies()
    {
        var pr = JsonNode.Parse("""
                {"id":7,"title":"CAS-11 grab timeout","description":"타임아웃","state":"OPEN","close_source_branch":true,
                "author":{"display_name":"Dev Lee"},"links":{"html":{"href":"https://bitbucket.org/hinamizawa/cas/pull-requests/7"}},
                "source":{"branch":{"name":"feature/CAS-11"},"commit":{"hash":"f00"},"repository":{"full_name":"hinamizawa/cas"}},
                "destination":{"branch":{"name":"develop","merge_strategies":["merge_commit","squash","fast_forward"],"default_merge_strategy":"squash"},
                "repository":{"full_name":"hinamizawa/cas"}},
                "participants":[{"user":{"uuid":"{me}","display_name":"Kim"},"role":"REVIEWER","approved":true,"state":"approved"},
                {"user":{"uuid":"{p}","display_name":"Park"},"role":"REVIEWER","approved":false,"state":"changes_requested"},
                {"user":{"uuid":"{c}","display_name":"Choi"},"role":"PARTICIPANT","approved":false,"state":null}]}
            """)!;
        var d = PullRequestClient.ParseCloudDetail(Cloud, pr, "{me}");
        Assert.Equal("squash", d.MergeOptions[0].Id);
        Assert.True(d.MergeOptions[0].IsDefault);
        Assert.Equal(3, d.MergeOptions.Count);
        Assert.True(d.ApprovedByMe);
        Assert.Equal(1, d.ChangesRequested);
        Assert.Equal(2, d.Participants.Count);   // 댓글만 단 참여자는 뺌
        Assert.True(d.DeleteSourceDefault);
        Assert.Equal("feature/CAS-11", d.Info.Source);
    }

    [Fact]
    public void Server_detail_reads_merge_check_and_enabled_strategies()
    {
        var pr = JsonNode.Parse("""
                {"id":3,"version":5,"title":"Vision 개선","description":"","state":"OPEN",
                "author":{"user":{"name":"lee","displayName":"Dev Lee"}},
                "fromRef":{"displayId":"feature/v","latestCommit":"aaa","repository":{"slug":"vision","project":{"key":"CAS"}}},
                "toRef":{"displayId":"develop","repository":{"slug":"vision","project":{"key":"CAS"}}},
                "reviewers":[{"user":{"name":"kim","displayName":"Kim"},"approved":false,"status":"NEEDS_WORK"}],
                "links":{"self":[{"href":"https://git.company.com/projects/CAS/repos/vision/pull-requests/3"}]}}
            """)!;
        var check = JsonNode.Parse("""{"canMerge":false,"conflicted":false,"vetoes":[{"summaryMessage":"승인 2개 필요"}]}""");
        var settings = JsonNode.Parse("""
                {"mergeConfig":{"defaultStrategy":{"id":"no-ff"},"strategies":[
                {"id":"no-ff","enabled":true},{"id":"ff","enabled":false},{"id":"squash","enabled":true},{"id":"rebase-ff-only","enabled":true}]}}
            """);
        var d = PullRequestClient.ParseServerDetail(Server, pr, check, settings, "kim");
        Assert.Equal(5, d.Version);
        Assert.Equal(new[] { "no-ff", "squash", "rebase-ff-only" }, d.MergeOptions.Select(o => o.Id));
        Assert.False(d.Mergeable);
        Assert.Equal("승인 2개 필요", d.Blocked);
        Assert.Equal(PrVote.ChangesRequested, d.Participants[0].Vote);
        Assert.True(d.CanDeleteSource);
        // 설정을 못 읽으면 서버 기본 하나 (전략 이름 없이 보냄)
        var fallback = PullRequestClient.ParseServerDetail(Server, pr, null, null, null);
        Assert.Single(fallback.MergeOptions);
        Assert.Equal("", fallback.MergeOptions[0].Id);
    }

    [Fact]
    public void Comments_are_read_with_threads_and_lines()
    {
        var gh = PullRequestClient.ParseGitHubComments(
        JsonNode.Parse("""[{"id":10,"user":{"login":"lee"},"body":"좋음","created_at":"2026-12-16T10:00:00Z"}]"""),
            JsonNode.Parse("""
                [{"id":20,"user":{"login":"kim"},"body":"여기","path":"src/A.cs","line":12,"created_at":"2026-12-16T10:01:00Z"},
                {"id":21,"user":{"login":"lee"},"body":"고침","path":"src/A.cs","line":12,"in_reply_to_id":20,"created_at":"2026-12-16T10:02:00Z"}]
            """),
            JsonNode.Parse("""
                [{"id":30,"user":{"login":"park"},"state":"APPROVED","body":"","submitted_at":"2026-12-16T10:03:00Z"},
                {"id":31,"user":{"login":"park"},"state":"COMMENTED","body":"","submitted_at":"2026-12-16T10:04:00Z"}]
            """)).ToList();
        Assert.Equal(4, gh.Count);   // 빈 COMMENTED 리뷰는 뺌
        Assert.Equal("r20", gh.Single(c => c.Id == "r21").ParentId);
        Assert.Equal(12, gh.Single(c => c.Id == "r20").Line);
        Assert.Equal(PrVote.Approved, gh.Single(c => c.Kind == "review").Vote);

        var cloud = PullRequestClient.ParseCloudComments(JsonNode.Parse("""
                {"values":[{"id":1,"content":{"raw":"질문"},"user":{"display_name":"Kim"},"created_on":"2026-12-16T10:00:00Z"},
                {"id":2,"content":{"raw":"답"},"user":{"display_name":"Lee"},"parent":{"id":1},"created_on":"2026-12-16T10:01:00Z"},
                {"id":3,"content":{"raw":"줄"},"user":{"display_name":"Lee"},"inline":{"path":"a.cs","to":5,"from":null}},
                {"id":4,"content":{"raw":""},"user":{"display_name":"Lee"},"deleted":true}]}
            """
        )).ToList();
        Assert.Equal(3, cloud.Count);
        Assert.Equal("1", cloud.Single(c => c.Id == "2").ParentId);
        Assert.Equal(("a.cs", (int?)5), (cloud.Single(c => c.Id == "3").Path, cloud.Single(c => c.Id == "3").Line));
        var server = PullRequestClient.ParseServerComments(JsonNode.Parse("""
                {"values":[
                {"action":"APPROVED"},
                {"action":"COMMENTED","comment":{"id":100,"text":"전체 의견","author":{"displayName":"Kim"},"createdDate":1765879200000,
                "comments":[{"id":101,"text":"답글","author":{"displayName":"Lee"},"createdDate":1765879260000,"comments":[]}]}},
                {"action":"COMMENTED","commentAnchor":{"path":"src/B.cs","line":7},"comment":{"id":102,"text":"이 줄","author":{"name":"park"},"createdDate":1765879300000}}]}
            """
        )).ToList();
        Assert.Equal(3, server.Count);
        Assert.Equal("100", server.Single(c => c.Id == "101").ParentId);
        Assert.Equal("src/B.cs", server.Single(c => c.Id == "102").Path);
        Assert.Equal("park", server.Single(c => c.Id == "102").Author);
    }

    [Fact]
    public void Merge_bodies_per_service()
    {
        var gh = PullRequestClient.ParseGitHubDetail(GitHub, JsonNode.Parse("""
                {"number":12,"title":"t","state":"open","head":{"ref":"x","sha":"abc","repo":{"full_name":"a/b"}},"base":{"ref":"main","repo":{"full_name":"a/b"}}}
            """
        )!, null, null, null);
        var body = JsonNode.Parse(PullRequestClient.BuildMergeBody(GitHub, gh, new MergeRequest("squash", "t (#12)", "", true)))!;
        Assert.Equal("squash", (string?)body["merge_method"]);
        Assert.Equal("t (#12)", (string?)body["commit_title"]);
        Assert.Equal("abc", (string?)body["sha"]);
        Assert.Null(body["commit_message"]);
        var cloud = PullRequestClient.ParseCloudDetail(Cloud, JsonNode.Parse("""{"id":7,"title":"t","state":"OPEN"}""")!, null);
        body = JsonNode.Parse(PullRequestClient.BuildMergeBody(Host(HostKind.BitbucketCloud), cloud, new MergeRequest("squash", "제목", "본문", true)))!;
        Assert.Equal("pullrequest", (string?)body["type"]);
        Assert.Equal("squash", (string?)body["merge_strategy"]);
        Assert.Equal("제목\n\n본문", (string?)body["message"]);
        Assert.True((bool)body["close_source_branch"]!);

        var server = PullRequestClient.ParseServerDetail(Server, JsonNode.Parse("""{"id":3,"version":2,"title":"t","state":"OPEN"}""")!, null, null, null);
        body = JsonNode.Parse(PullRequestClient.BuildMergeBody(Server, server, new MergeRequest("", null, null, false)))!;
        Assert.Null(body["strategyId"]);   // 서버 기본
        Assert.Null(body["message"]);
    }

    private static RemoteHost Host(HostKind kind) => kind == HostKind.BitbucketCloud ? Cloud : kind == HostKind.GitHub ? GitHub : Server;

    [Fact]
    public async Task GitHub_merge_then_deletes_branch()
    {
        var handler = new Fake(r => r.Method == HttpMethod.Put
            ? (HttpStatusCode.OK, """{"sha":"m123","merged":true}""")
            : (HttpStatusCode.NoContent, ""));
        var client = new PullRequestClient(GitHub, new HostCredential("", "t"), handler);
        var pr = PullRequestClient.ParseGitHubDetail(GitHub, JsonNode.Parse("""
                {"number":12,"title":"t","state":"open","head":{"ref":"feature/a b","sha":"abc","repo":{"full_name":"kim/inspection"}},"base":{"ref":"main","repo":{"full_name":"kim/inspection"}}}
            """
        )!, null, null, null);
        var outcome = await client.MergeAsync(pr, new MergeRequest("merge", null, null, true));
        Assert.Equal("m123", outcome.Sha);
        Assert.Null(outcome.Note);
        Assert.Equal("https://api.github.com/repos/kim/inspection/pulls/12/merge", handler.Calls[0]);
        Assert.Equal("DELETE https://api.github.com/repos/kim/inspection/git/refs/heads/feature/a%20b", handler.Methods[1] + " " + handler.Calls[1]);
    }

    [Fact]
    public async Task Cloud_merge_waits_for_long_running_task()
    {
        int polls = 0;
        var handler = new Fake(r =>
        {
            if (r.Method == HttpMethod.Post) return (HttpStatusCode.Accepted, "");
            return ++polls < 2 ? (HttpStatusCode.OK,
            """{"task_status":"PENDING"}""")
                : (HttpStatusCode.OK, """{"task_status":"SUCCESS","merge_result":{"state":"MERGED","merge_commit":{"hash":"c0ffee"}}}""");
        }, location: "https://api.bitbucket.org/2.0/repositories/hinamizawa/cas/pullrequests/7/merge/task-status/1");
        var client = new PullRequestClient(Cloud, new HostCredential("me@x.com", "t"), handler) { MergePollInterval = TimeSpan.FromMilliseconds(10) };
        var pr = PullRequestClient.ParseCloudDetail(Cloud, JsonNode.Parse("""{"id":7,"title":"t","state":"OPEN"}""")!, null);
        var outcome = await client.MergeAsync(pr, new MergeRequest("squash", null, null, false));
        Assert.Equal("c0ffee", outcome.Sha);
        Assert.Equal(2, polls);
    }

    [Fact]
    public async Task Server_approve_and_reply()
    {
        var handler = new Fake(_ => (HttpStatusCode.OK, "{}"));
        var client = new PullRequestClient(Server, new HostCredential("Kim", "t"), handler);
        var pr = PullRequestClient.ParseServerDetail(Server, JsonNode.Parse("""{"id":3,"version":2,"title":"t","state":"OPEN"}""")!, null, null, "Kim");
        await client.ApproveAsync(pr, approve: true);
        Assert.Equal("PUT https://git.company.com/rest/api/1.0/projects/CAS/repos/vision/pull-requests/3/participants/kim", handler.Methods[0] + " " + handler.Calls[0]);
        Assert.Contains("\"APPROVED\"", handler.Bodies[0]);

        await client.AddCommentAsync(3, "확인함", new PrComment("100", "Lee", "질문", null));
        Assert.EndsWith("/pull-requests/3/comments", handler.Calls[1]);
        Assert.Equal(100, (int)JsonNode.Parse(handler.Bodies[1])!["parent"]!["id"]!);
    }

    [Fact]
    public async Task Merge_check_finds_conflicts_without_touching_files()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("a.txt", "기본\n");
        await t.CommitAll("기본");
        await t.Sh("switch", "-q", "-c", "feature");
        t.WriteFile("a.txt", "feature\n");
        await t.CommitAll("feature 수정");
        await t.Sh("switch", "-q", "-c", "clean", "main");
        t.WriteFile("b.txt", "다른 파일\n");
        await t.CommitAll("다른 파일");
        await t.Sh("switch", "-q", "main");
        t.WriteFile("a.txt", "main\n");
        await t.CommitAll("main 수정");

        var conflict = await t.Repo.CheckMergeAsync("main", "feature");
        Assert.NotNull(conflict);
        Assert.Equal(new[] { "a.txt" }, conflict!.Conflicts);
        var clean = await t.Repo.CheckMergeAsync("clean", "feature");
        Assert.True(clean!.Clean);
        Assert.Equal("main\n", t.ReadFile("a.txt"));   // 작업 폴더 그대로
        Assert.Null(await t.Repo.CheckMergeAsync("main", "nope"));

        Assert.NotNull(await t.Repo.GetMergeBaseAsync("main", "feature"));
        Assert.Null(await t.Repo.ResolveCommitAsync("origin/nope"));
    }

    private sealed class Fake : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, (HttpStatusCode, string)> _respond;
        private readonly string? _location;
        public List<string> Calls { get; } = new();
        public List<string> Methods { get; } = new();
        public List<string> Bodies { get; } = new();

        public Fake(Func<HttpRequestMessage, (HttpStatusCode, string)> respond, string? location = null)
        {
            _respond = respond;
            _location = location;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.RequestUri!.AbsoluteUri);
            Methods.Add(request.Method.Method);
            Bodies.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            var (status, body) = _respond(request);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (_location != null && status == HttpStatusCode.Accepted) response.Headers.Location = new Uri(_location);
            return response;
        }
    }
}
