using System.Net;
using System.Text.Json.Nodes;
using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class HostingTests
{
    [Theory]
    [InlineData("https://github.com/kimse1028/KSH_MEMO.git", HostKind.GitHub, "github.com", "kimse1028", "KSH_MEMO", "https://github.com/kimse1028/KSH_MEMO")]
    [InlineData("git@github.com:kimse1028/KSH_MEMO.git", HostKind.GitHub, "github.com", "kimse1028", "KSH_MEMO", "https://github.com/kimse1028/KSH_MEMO")]
    [InlineData("ssh://git@ssh.github.com:443/a/b.git", HostKind.GitHub, "github.com", "a", "b", "https://github.com/a/b")]
    [InlineData("https://kim@bitbucket.org/cas-team/cas-inspection.git", HostKind.BitbucketCloud, "bitbucket.org", "cas-team", "cas-inspection", "https://bitbucket.org/cas-team/cas-inspection")]
    [InlineData("git@bitbucket.org:cas-team/cas-inspection.git", HostKind.BitbucketCloud, "bitbucket.org", "cas-team", "cas-inspection", "https://bitbucket.org/cas-team/cas-inspection")]
    [InlineData("https://bitbucket.company.co.kr/scm/cas/inspection.git", HostKind.BitbucketServer, "bitbucket.company.co.kr", "CAS", "inspection", "https://bitbucket.company.co.kr/projects/CAS/repos/inspection")]
    [InlineData("https://dev.company.com:7990/bitbucket/scm/cas/inspection.git", HostKind.BitbucketServer, "dev.company.com:7990", "CAS", "inspection", "https://dev.company.com:7990/bitbucket/projects/CAS/repos/inspection")]
    [InlineData("ssh://git@git.company.com:7999/cas/inspection.git", HostKind.BitbucketServer, "git.company.com", "CAS", "inspection", "https://git.company.com/projects/CAS/repos/inspection")]
    [InlineData("https://bitbucket.company.com/scm/~kim/tools.git", HostKind.BitbucketServer, "bitbucket.company.com", "~kim", "tools", "https://bitbucket.company.com/users/kim/repos/tools")]
    [InlineData("https://gitlab.com/group/sub/repo.git", HostKind.GitLab, "gitlab.com", "group/sub", "repo", "https://gitlab.com/group/sub/repo")]
    [InlineData("https://git.example.com/team/repo", HostKind.Other, "git.example.com", "team", "repo", "https://git.example.com/team/repo")]
    public void Parse_remote_urls(string url, HostKind kind, string host, string owner, string repo, string web)
    {
        var h = RemoteHost.Parse(url);
        Assert.NotNull(h);
        Assert.Equal(kind, h!.Kind);
        Assert.Equal(host, h.Host);
        Assert.Equal(owner, h.Owner);
        Assert.Equal(repo, h.Repo);
        Assert.Equal(web, h.WebUrl);
    }

    [Theory]
    [InlineData(@"C:\Project\CAS\origin.git")]
    [InlineData("/tmp/origin.git")]
    [InlineData("../origin.git")]
    [InlineData("file:///tmp/origin.git")]
    [InlineData("")]
    public void Local_paths_are_not_hosts(string url) => Assert.Null(RemoteHost.Parse(url));

    [Fact]
    public void User_name_kept_only_for_https()
    {
        Assert.Equal("kim", RemoteHost.Parse("https://kim@bitbucket.org/ws/r.git")!.UserName);
        Assert.Null(RemoteHost.Parse("git@bitbucket.org:ws/r.git")!.UserName);
    }

    [Fact]
    public void New_pull_request_urls()
    {
        var gh = RemoteHost.Parse("git@github.com:o/r.git")!;
        Assert.Equal("https://github.com/o/r/compare/main...feature/login?expand=1&title=%EB%A1%9C%EA%B7%B8%EC%9D%B8",
            gh.NewPullRequestUrl("feature/login", "main", "로그인"));

        var cloud = RemoteHost.Parse("git@bitbucket.org:ws/r.git")!;
        Assert.Equal("https://bitbucket.org/ws/r/pull-requests/new?source=feature%2Flogin&dest=develop",
            cloud.NewPullRequestUrl("feature/login", "develop", "무시됨"));

        var server = RemoteHost.Parse("https://bb.company.com/scm/cas/app.git")!;
        Assert.Equal("https://bb.company.com/projects/CAS/repos/app/pull-requests?create&sourceBranch=refs%2Fheads%2Ffeature%2Fx&targetBranch=refs%2Fheads%2Fmaster",
            server.NewPullRequestUrl("feature/x", "master"));

        Assert.Equal("https://bb.company.com/rest/api/1.0/projects/CAS/repos/app", server.ApiBase);
        Assert.Equal("https://api.bitbucket.org/2.0/repositories/ws/r", cloud.ApiBase);
        Assert.Equal("https://api.github.com/repos/o/r", gh.ApiBase);
        Assert.Equal("https://bb.company.com/projects/CAS/repos/app/commits/abc", server.CommitUrl("abc"));
        Assert.Equal("https://github.com/o/r/tree/feature/login", gh.BranchUrl("feature/login"));
    }

    [Fact]
    public void Create_body_shapes()
    {
        var pr = new NewPullRequest("제목", "설명", "feature/a", "main", CloseSourceBranch: true,
            Reviewers: new[] { new Reviewer("{u-1}", "이") });

        var cloud = JsonNode.Parse(PullRequestClient.BuildCreateBody(RemoteHost.Parse("git@bitbucket.org:ws/r.git")!, pr))!;
        Assert.Equal("feature/a", cloud["source"]!["branch"]!["name"]!.GetValue<string>());
        Assert.Equal("main", cloud["destination"]!["branch"]!["name"]!.GetValue<string>());
        Assert.True(cloud["close_source_branch"]!.GetValue<bool>());
        Assert.Equal("{u-1}", cloud["reviewers"]![0]!["uuid"]!.GetValue<string>());

        var server = JsonNode.Parse(PullRequestClient.BuildCreateBody(RemoteHost.Parse("https://bb.c.com/scm/cas/app.git")!, pr with { Reviewers = new[] { new Reviewer("lee", "이") } }))!;
        Assert.Equal("refs/heads/feature/a", server["fromRef"]!["id"]!.GetValue<string>());
        Assert.Equal("CAS", server["toRef"]!["repository"]!["project"]!["key"]!.GetValue<string>());
        Assert.Equal("app", server["toRef"]!["repository"]!["slug"]!.GetValue<string>());
        Assert.Equal("lee", server["reviewers"]![0]!["user"]!["name"]!.GetValue<string>());

        var gh = JsonNode.Parse(PullRequestClient.BuildCreateBody(RemoteHost.Parse("git@github.com:o/r.git")!, pr))!;
        Assert.Equal("feature/a", gh["head"]!.GetValue<string>());
        Assert.Equal("main", gh["base"]!.GetValue<string>());
    }

    [Fact]
    public void Parse_pull_request_lists()
    {
        var gh = PullRequestClient.ParseList(RemoteHost.Parse("git@github.com:o/r.git")!,
            """[{"number":12,"title":"로그인 재시도","head":{"ref":"feature/login"},"base":{"ref":"main"},"user":{"login":"kim"},"html_url":"https://github.com/o/r/pull/12","updated_at":"2026-12-16T10:00:00Z","draft":false}]""");
        Assert.Single(gh);
        Assert.Equal(12, gh[0].Number);
        Assert.Equal("feature/login", gh[0].Source);
        Assert.Equal("https://github.com/o/r/pull/12", gh[0].Url);
        Assert.NotNull(gh[0].Updated);

        var cloud = PullRequestClient.ParseList(RemoteHost.Parse("git@bitbucket.org:ws/r.git")!,
            """{"values":[{"id":7,"title":"SPC","source":{"branch":{"name":"feature/spc"}},"destination":{"branch":{"name":"develop"}},"author":{"display_name":"김세훈"},"links":{"html":{"href":"https://bitbucket.org/ws/r/pull-requests/7"}},"updated_on":"2026-12-16T01:02:03.000000+00:00"}],"pagelen":50}""");
        Assert.Equal(7, cloud[0].Number);
        Assert.Equal("develop", cloud[0].Target);
        Assert.Equal("김세훈", cloud[0].Author);

        var server = PullRequestClient.ParseList(RemoteHost.Parse("https://bb.c.com/scm/cas/app.git")!,
            """{"values":[{"id":3,"title":"Grab","fromRef":{"displayId":"feature/grab"},"toRef":{"displayId":"master"},"author":{"user":{"displayName":"Lee"}},"links":{"self":[{"href":"https://bb.c.com/projects/CAS/repos/app/pull-requests/3"}]},"updatedDate":1765850000000}]}""");
        Assert.Equal(3, server[0].Number);
        Assert.Equal("feature/grab", server[0].Source);
        Assert.Equal("https://bb.c.com/projects/CAS/repos/app/pull-requests/3", server[0].Url);
        Assert.NotNull(server[0].Updated);
    }

    [Fact]
    public void Error_messages_read_from_each_service()
    {
        Assert.Contains("A pull request already exists", PullRequestClient.ErrorMessage(422,
            """{"message":"Validation Failed","errors":[{"resource":"PullRequest","code":"custom","message":"A pull request already exists for o:feature."}]}"""));
        Assert.Contains("branch not found", PullRequestClient.ErrorMessage(400, """{"type":"error","error":{"message":"branch not found"}}"""));
        Assert.Contains("Only one pull request", PullRequestClient.ErrorMessage(409, """{"errors":[{"message":"Only one pull request may be open for a given source and target branch"}]}"""));
        Assert.StartsWith("로그인이 필요함", PullRequestClient.ErrorMessage(401, "<html>nope</html>"));
    }

    [Fact]
    public async Task Basic_then_bearer_when_unauthorized()
    {
        var handler = new FakeHandler(req =>
            req.Headers.Authorization?.Scheme == "Bearer"
                ? (HttpStatusCode.OK, """{"values":[]}""")
                : (HttpStatusCode.Unauthorized, """{"type":"error","error":{"message":"Unauthorized"}}"""));
        var client = new PullRequestClient(RemoteHost.Parse("git@bitbucket.org:ws/r.git")!, new HostCredential("kim", "tok"), handler);
        var list = await client.ListOpenAsync();
        Assert.Empty(list);
        Assert.Equal(new[] { "Basic", "Bearer" }, handler.Schemes);
        Assert.Equal("https://api.bitbucket.org/2.0/repositories/ws/r/pullrequests?state=OPEN&pagelen=50", handler.Urls[0]);
    }

    [Fact]
    public async Task Forbidden_is_reported_without_retry()
    {
        var handler = new FakeHandler(_ => (HttpStatusCode.Forbidden, """{"message":"Resource not accessible by personal access token"}"""));
        var client = new PullRequestClient(RemoteHost.Parse("git@github.com:o/r.git")!, new HostCredential("", "tok"), handler);
        var ex = await Assert.ThrowsAsync<HostApiException>(() => client.CreateAsync(new NewPullRequest("t", "", "a", "main")));
        Assert.True(ex.IsAuth);
        Assert.Contains("not accessible", ex.Message);
        Assert.Single(handler.Schemes);
    }

    [Fact]
    public async Task Server_default_reviewers_skip_me()
    {
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/repos/app")) return (HttpStatusCode.OK, """{"id":42,"slug":"app"}""");
            if (url.Contains("/default-reviewers/")) return (HttpStatusCode.OK, """[{"name":"kim","displayName":"김"},{"name":"lee","displayName":"이"}]""");
            return (HttpStatusCode.NotFound, "{}");
        }, me: "kim");
        var client = new PullRequestClient(RemoteHost.Parse("https://bb.c.com/scm/cas/app.git")!, new HostCredential("", "tok"), handler);
        var reviewers = await client.GetDefaultReviewersAsync("feature/x", "master");
        Assert.Single(reviewers);
        Assert.Equal("lee", reviewers[0].Id);
        Assert.Contains(handler.Urls, u => u.Contains("sourceRepoId=42") && u.Contains("targetRefId=refs%2Fheads%2Fmaster"));
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, (HttpStatusCode, string)> _respond;
        private readonly string? _me;
        public List<string> Schemes { get; } = new();
        public List<string> Urls { get; } = new();

        public FakeHandler(Func<HttpRequestMessage, (HttpStatusCode, string)> respond, string? me = null)
        {
            _respond = respond;
            _me = me;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Schemes.Add(request.Headers.Authorization?.Scheme ?? "");
            Urls.Add(request.RequestUri!.ToString());
            var (status, body) = _respond(request);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (_me != null) response.Headers.Add("X-AUSERNAME", _me);
            return Task.FromResult(response);
        }
    }
}
