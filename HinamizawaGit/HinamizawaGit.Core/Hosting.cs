using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HinamizawaGit.Core;

public enum HostKind { GitHub, BitbucketCloud, BitbucketServer, GitLab, Other }

// 원격 주소 하나를 웹 서비스 기준으로 읽은 것 (어느 서비스, 어느 저장소)
//  GitHub        https://github.com/owner/repo.git, git@github.com:owner/repo.git
//  Bitbucket     https://user@bitbucket.org/workspace/repo.git, git@bitbucket.org:workspace/repo.git
//  Bitbucket DC  https://host[/context]/scm/KEY/repo.git, ssh://git@host:7999/KEY/repo.git
//  GitLab        https://gitlab.com/group/sub/repo.git
public sealed record RemoteHost
{
    public required HostKind Kind { get; init; }
    public required string Host { get; init; }          // 웹 호스트 (포트 없음)
    public required string Scheme { get; init; }        // 웹 주소의 https / http
    public required string Owner { get; init; }         // GitHub 소유자, Bitbucket 워크스페이스, Bitbucket DC 프로젝트 키(~개인), GitLab 그룹
    public required string Repo { get; init; }          // 저장소 이름(슬러그)
    public string ContextPath { get; init; } = "";      // Bitbucket DC 가 https://host/bitbucket 처럼 하위 경로에 있을 때 "/bitbucket"
    public string? UserName { get; init; }              // 원격 주소에 든 로그인 이름 (https://kim@bitbucket.org/...)

    public string Name => Kind switch
    {
        HostKind.GitHub => "GitHub",
        HostKind.BitbucketCloud => "Bitbucket",
        HostKind.BitbucketServer => "Bitbucket",
        HostKind.GitLab => "GitLab",
        _ => Host,
    };

    public bool IsBitbucket => Kind is HostKind.BitbucketCloud or HostKind.BitbucketServer;

    // 앱 안에서 PR 을 만들고 목록을 볼 수 있는 곳 (GitLab 과 그 밖은 브라우저로)
    public bool HasApi => Kind is HostKind.GitHub or HostKind.BitbucketCloud or HostKind.BitbucketServer;

    public bool SupportsPullRequests => Kind != HostKind.Other;

    public string PullRequestWord => Kind == HostKind.GitLab ? "MR" : "PR";

    // 서버 첫 주소 (https://host[/context])
    public string SiteBase => $"{Scheme}://{Host}{ContextPath}";

    private bool PersonalProject => Owner.StartsWith('~');

    // 저장소 웹 주소
    public string WebUrl => Kind == HostKind.BitbucketServer
        ? PersonalProject ? $"{SiteBase}/users/{Esc(Owner[1..])}/repos/{Esc(Repo)}" : $"{SiteBase}/projects/{Esc(Owner)}/repos/{Esc(Repo)}"
        : $"{SiteBase}/{Owner}/{Repo}";

    // API 첫 주소
    public string ApiBase => Kind switch
    {
        HostKind.GitHub => Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            ? $"https://api.github.com/repos/{Owner}/{Repo}"
            : $"{SiteBase}/api/v3/repos/{Owner}/{Repo}",
        HostKind.BitbucketCloud => $"https://api.bitbucket.org/2.0/repositories/{Owner}/{Repo}",
        HostKind.BitbucketServer => $"{SiteBase}/rest/api/1.0/projects/{Esc(Owner)}/repos/{Esc(Repo)}",
        HostKind.GitLab => $"{SiteBase}/api/v4/projects/{Uri.EscapeDataString(Owner + "/" + Repo)}",
        _ => "",
    };

    // 로그인 정보를 저장할 때 쓰는 이름 (같은 서버의 저장소끼리 같이 씀)
    public string CredentialKey => $"HinamizawaGit:{Host}{ContextPath}";

    // ---------- 웹 주소 ----------

    public string PullRequestsUrl => Kind switch
    {
        HostKind.GitHub => $"{WebUrl}/pulls",
        HostKind.GitLab => $"{WebUrl}/-/merge_requests",
        _ => $"{WebUrl}/pull-requests",
    };

    public string BranchUrl(string branch) => Kind switch
    {
        HostKind.BitbucketCloud => $"{WebUrl}/branch/{EscPath(branch)}",
        HostKind.BitbucketServer => $"{WebUrl}/browse?at={Uri.EscapeDataString("refs/heads/" + branch)}",
        HostKind.GitLab => $"{WebUrl}/-/tree/{EscPath(branch)}",
        _ => $"{WebUrl}/tree/{EscPath(branch)}",
    };

    public string CommitUrl(string sha) => Kind switch
    {
        HostKind.BitbucketCloud or HostKind.BitbucketServer => $"{WebUrl}/commits/{sha}",
        HostKind.GitLab => $"{WebUrl}/-/commit/{sha}",
        _ => $"{WebUrl}/commit/{sha}",
    };

    // 브라우저로 PR 만들기 화면 (가능한 곳은 제목/설명까지 채워서)
    public string NewPullRequestUrl(string source, string target, string? title = null, string? body = null)
    {
        var q = new List<string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) q.Add(Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(value));
        }
        switch (Kind)
        {
            case HostKind.GitHub:
                q.Add("expand=1");
                Add("title", title);
                Add("body", body);
                return $"{WebUrl}/compare/{EscPath(target)}...{EscPath(source)}?{string.Join('&', q)}";
            case HostKind.BitbucketCloud:
                Add("source", source);
                Add("dest", target);
                return $"{WebUrl}/pull-requests/new?{string.Join('&', q)}";
            case HostKind.BitbucketServer:
                Add("sourceBranch", "refs/heads/" + source);
                Add("targetBranch", "refs/heads/" + target);
                return $"{WebUrl}/pull-requests?create&{string.Join('&', q)}";
            case HostKind.GitLab:
                Add("merge_request[source_branch]", source);
                Add("merge_request[target_branch]", target);
                Add("merge_request[title]", title);
                Add("merge_request[description]", body);
                return $"{WebUrl}/-/merge_requests/new?{string.Join('&', q)}";
            default:
                return WebUrl;
        }
    }

    // 로그인 토큰을 만드는 곳
    public string? TokenPageUrl => Kind switch
    {
        HostKind.GitHub => $"{SiteBase}/settings/tokens/new?scopes=repo&description=Hinamizawa%20Git",
        HostKind.BitbucketCloud => "https://id.atlassian.com/manage-profile/security/api-tokens",
        HostKind.BitbucketServer => $"{SiteBase}/plugins/servlet/access-tokens/manage",
        HostKind.GitLab => $"{SiteBase}/-/user_settings/personal_access_tokens",
        _ => null,
    };

    private static string Esc(string s) => Uri.EscapeDataString(s);

    // 브랜치 이름의 / 는 그대로 (feature/login)
    private static string EscPath(string s) => string.Join('/', s.Split('/').Select(Uri.EscapeDataString));

    // ---------- 원격 주소 읽기 ----------

    public static RemoteHost? Parse(string? remoteUrl)
    {
        if (string.IsNullOrWhiteSpace(remoteUrl)) return null;
        var url = remoteUrl.Trim();
        string scheme, host, path;
        string? user = null;
        int? port = null;

        int sep = url.IndexOf("://", StringComparison.Ordinal);
        if (sep > 0)
        {
            scheme = url[..sep].ToLowerInvariant();
            if (scheme is not ("https" or "http" or "ssh" or "git" or "git+ssh" or "ssh+git")) return null;
            var rest = url[(sep + 3)..];
            int slash = rest.IndexOf('/');
            if (slash < 0) return null;
            var authority = rest[..slash];
            path = rest[slash..];
            int at = authority.LastIndexOf('@');
            if (at >= 0)
            {
                var info = authority[..at];
                int colon = info.IndexOf(':');
                user = Uri.UnescapeDataString(colon >= 0 ? info[..colon] : info);
                authority = authority[(at + 1)..];
            }
            int portColon = authority.LastIndexOf(':');
            if (portColon >= 0 && !authority.EndsWith(']'))
            {
                if (int.TryParse(authority[(portColon + 1)..], out int p)) port = p;
                authority = authority[..portColon];
            }
            host = authority;
        }
        else
        {
            // scp 모양: git@bitbucket.org:workspace/repo.git  (C:\ 같은 로컬 경로는 아님)
            int colon = url.IndexOf(':');
            if (colon <= 1 || url.Contains('\\')) return null;
            var left = url[..colon];
            if (left.Contains('/')) return null;
            int at = left.LastIndexOf('@');
            if (at >= 0)
            {
                user = left[..at];
                left = left[(at + 1)..];
            }
            scheme = "ssh";
            host = left;
            path = "/" + url[(colon + 1)..];
        }

        host = host.ToLowerInvariant();
        if (host.Length == 0 || host == "localhost") return null;
        if (host == "altssh.bitbucket.org") host = "bitbucket.org";
        if (host == "ssh.github.com") host = "github.com";

        path = path.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (segments.Count < 2) return null;

        string webScheme = scheme == "http" ? "http" : "https";
        bool sshLike = scheme is "ssh" or "git" or "git+ssh" or "ssh+git";
        // 로그인 이름: ssh 의 git@ 는 계정이 아님
        string? userName = sshLike ? null : user;

        int scm = segments.FindIndex(s => s.Equals("scm", StringComparison.OrdinalIgnoreCase));
        HostKind kind;
        if (host == "bitbucket.org") kind = HostKind.BitbucketCloud;
        else if (host == "github.com" || host.StartsWith("github.")) kind = HostKind.GitHub;
        else if (!sshLike && scm >= 0 && segments.Count - scm == 3) kind = HostKind.BitbucketServer;
        else if (sshLike && port == 7999) kind = HostKind.BitbucketServer;
        else if (host.Contains("bitbucket")) kind = HostKind.BitbucketServer;
        else if (host.Contains("gitlab")) kind = HostKind.GitLab;
        else if (host.Contains("github")) kind = HostKind.GitHub;
        else kind = HostKind.Other;

        // 웹 주소의 포트: https 에 적힌 포트는 그대로 둠 (사내 서버 :7990 등), ssh 포트는 웹과 상관없음
        var webHost = !sshLike && port is int wp && wp != 443 && wp != 80 ? $"{host}:{wp}" : host;

        string context = "";
        if (kind == HostKind.BitbucketServer)
        {
            if (!sshLike && scm >= 0)
            {
                context = scm > 0 ? "/" + string.Join('/', segments.Take(scm)) : "";
                segments = segments.Skip(scm + 1).ToList();
            }
            if (segments.Count != 2) return null;
            return new RemoteHost
            {
                Kind = kind, Host = webHost, Scheme = webScheme, ContextPath = context,
                Owner = segments[0].StartsWith('~') ? segments[0] : segments[0].ToUpperInvariant(), Repo = segments[1], UserName = userName,
            };
        }

        return new RemoteHost
        {
            Kind = kind, Host = webHost, Scheme = webScheme,
            Owner = string.Join('/', segments.Take(segments.Count - 1)), Repo = segments[^1], UserName = userName,
        };
    }
}

// ===================== PR =====================

public sealed record PullRequestInfo(int Number, string Title, string Source, string Target, string Author, string Url,
    DateTimeOffset? Updated, bool Draft);

public sealed record NewPullRequest(string Title, string Description, string Source, string Target,
    bool CloseSourceBranch = false, bool Draft = false, IReadOnlyList<Reviewer>? Reviewers = null);

// 리뷰어: Bitbucket Cloud 는 uuid, Bitbucket DC 는 사용자 이름(name)으로 지정
public sealed record Reviewer(string Id, string DisplayName);

// 로그인 정보. User 가 비면 토큰만 (Bearer)
public sealed record HostCredential(string User, string Secret);

public sealed class HostApiException : Exception
{
    public int Status { get; }
    public bool IsAuth => Status is 401 or 403;
    public bool IsNotFound => Status == 404;
    public HostApiException(int status, string message) : base(message) => Status = status;
}

// GitHub / Bitbucket Cloud / Bitbucket DC 의 PR API
public sealed partial class PullRequestClient
{
    private static readonly HttpClient SharedHttp = CreateHttp(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });

    private readonly HttpClient _http;
    public RemoteHost Host { get; }
    public HostCredential? Credential { get; }

    public PullRequestClient(RemoteHost host, HostCredential? credential, HttpMessageHandler? handler = null)
    {
        Host = host;
        Credential = credential;
        _http = handler == null ? SharedHttp : CreateHttp(handler);
    }

    private static HttpClient CreateHttp(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("HinamizawaGit", "1.0"));
        return http;
    }

    // ---------- 열린 PR 목록 ----------

    public async Task<List<PullRequestInfo>> ListOpenAsync(CancellationToken ct = default)
    {
        var url = Host.Kind switch
        {
            HostKind.GitHub => $"{Host.ApiBase}/pulls?state=open&per_page=50",
            HostKind.BitbucketCloud => $"{Host.ApiBase}/pullrequests?state=OPEN&pagelen=50",
            HostKind.BitbucketServer => $"{Host.ApiBase}/pull-requests?state=OPEN&limit=50",
            _ => throw new NotSupportedException($"{Host.Name} 는 PR 목록을 앱에서 못 봄"),
        };
        var (_, json) = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
        return ParseList(Host, json);
    }

    // ---------- PR 만들기 ----------

    public async Task<PullRequestInfo> CreateAsync(NewPullRequest pr, CancellationToken ct = default)
    {
        string url = Host.Kind switch
        {
            HostKind.GitHub => $"{Host.ApiBase}/pulls",
            HostKind.BitbucketCloud => $"{Host.ApiBase}/pullrequests",
            HostKind.BitbucketServer => $"{Host.ApiBase}/pull-requests",
            _ => throw new NotSupportedException($"{Host.Name} 는 앱에서 PR 을 못 만듦"),
        };
        var (_, json) = await SendAsync(HttpMethod.Post, url, BuildCreateBody(Host, pr), ct).ConfigureAwait(false);
        return ParseOne(Host, JsonNode.Parse(json)!) ?? throw new HostApiException(0, "PR 은 만들어졌는데 응답을 못 읽음");
    }

    // ---------- 기본 리뷰어 (Bitbucket: API 로 만들면 저장소 기본 리뷰어가 자동으로 안 붙어서 직접 넣음) ----------

    public async Task<List<Reviewer>> GetDefaultReviewersAsync(string source, string target, CancellationToken ct = default)
    {
        var list = new List<Reviewer>();
        if (Host.Kind == HostKind.BitbucketCloud)
        {
            var (_, json) = await SendAsync(HttpMethod.Get, $"{Host.ApiBase}/effective-default-reviewers?pagelen=100", null, ct).ConfigureAwait(false);
            string? me = null;
            try
            {
                var (_, meJson) = await SendAsync(HttpMethod.Get, "https://api.bitbucket.org/2.0/user", null, ct).ConfigureAwait(false);
                me = JsonNode.Parse(meJson)?["uuid"]?.GetValue<string>();
            }
            catch (HostApiException)
            {
                // 내 정보를 못 읽는 토큰이면 빼지 않고 그대로 (나를 넣으면 서버가 거절하므로 아래에서 한 번 더 걸러짐)
            }
            foreach (var v in Items(JsonNode.Parse(json)?["values"]))
            {
                var uuid = Str(v?["user"]?["uuid"]);
                if (uuid.Length == 0 || uuid == me) continue;
                list.Add(new Reviewer(uuid, Str(v?["user"]?["display_name"])));
            }
        }
        else if (Host.Kind == HostKind.BitbucketServer)
        {
            var (headers, repoJson) = await SendAsync(HttpMethod.Get, Host.ApiBase, null, ct).ConfigureAwait(false);
            var me = headers.TryGetValues("X-AUSERNAME", out var values) ? values.FirstOrDefault() : null;
            var id = JsonNode.Parse(repoJson)?["id"]?.GetValue<int>() ?? 0;
            var projectPart = $"projects/{Uri.EscapeDataString(Host.Owner)}/repos/{Uri.EscapeDataString(Host.Repo)}";
            var url = $"{Host.SiteBase}/rest/default-reviewers/1.0/{projectPart}/reviewers?sourceRepoId={id}&targetRepoId={id}" +
                      $"&sourceRefId={Uri.EscapeDataString("refs/heads/" + source)}&targetRefId={Uri.EscapeDataString("refs/heads/" + target)}";
            var (_, json) = await SendAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            foreach (var u in Items(JsonNode.Parse(json)))
            {
                var name = Str(u?["name"]);
                if (name.Length == 0 || string.Equals(name, me, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new Reviewer(name, Str(u?["displayName"]) is { Length: > 0 } d ? d : name));
            }
        }
        return list;
    }

    // ---------- 보내기 ----------

    // 로그인 방식: 이름이 있으면 Basic(이름:비밀) 먼저, 401 이면 Bearer(토큰)로 한 번 더
    //  - Bitbucket Cloud: API 토큰은 Basic(이메일:토큰) 또는 Bearer, OAuth 토큰(Git Credential Manager)은 Bearer
    //  - Bitbucket DC: 비밀번호/토큰 Basic, HTTP 액세스 토큰 Bearer
    //  - GitHub: 토큰 Bearer
    private async Task<(HttpResponseHeaders Headers, string Json)> SendAsync(HttpMethod method, string url, string? body, CancellationToken ct)
    {
        var styles = new List<AuthenticationHeaderValue?>();
        if (Credential is { } c && c.Secret.Length > 0)
        {
            if (Host.Kind != HostKind.GitHub && c.User.Length > 0)
                styles.Add(new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.User}:{c.Secret}"))));
            styles.Add(new AuthenticationHeaderValue("Bearer", c.Secret));
        }
        else styles.Add(null);

        HostApiException? last = null;
        foreach (var auth in styles)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (Host.Kind == HostKind.GitHub)
            {
                request.Headers.Accept.Clear();
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            }
            if (Host.Kind == HostKind.BitbucketServer) request.Headers.Add("X-Atlassian-Token", "no-check");
            request.Headers.Authorization = auth;
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new HostApiException(0, $"{Host.Host} 에 연결 못 함: {ex.Message}");
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new HostApiException(0, $"{Host.Host} 응답이 없음 (30초)");
            }
            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return (response.Headers, text);
                last = new HostApiException((int)response.StatusCode, ErrorMessage((int)response.StatusCode, text));
                if (response.StatusCode != HttpStatusCode.Unauthorized) throw last;
            }
        }
        throw last!;
    }

    // ---------- JSON (테스트에서 바로 부름) ----------

    public static string BuildCreateBody(RemoteHost host, NewPullRequest pr)
    {
        JsonObject body;
        switch (host.Kind)
        {
            case HostKind.GitHub:
                body = new JsonObject
                {
                    ["title"] = pr.Title, ["head"] = pr.Source, ["base"] = pr.Target, ["body"] = pr.Description, ["draft"] = pr.Draft,
                };
                break;
            case HostKind.BitbucketCloud:
                body = new JsonObject
                {
                    ["title"] = pr.Title,
                    ["description"] = pr.Description,
                    ["source"] = new JsonObject { ["branch"] = new JsonObject { ["name"] = pr.Source } },
                    ["destination"] = new JsonObject { ["branch"] = new JsonObject { ["name"] = pr.Target } },
                    ["close_source_branch"] = pr.CloseSourceBranch,
                };
                if (pr.Draft) body["draft"] = true;
                if (pr.Reviewers is { Count: > 0 } rc)
                    body["reviewers"] = new JsonArray(rc.Select(r => (JsonNode)new JsonObject { ["uuid"] = r.Id }).ToArray());
                break;
            case HostKind.BitbucketServer:
                JsonObject Ref(string branch) => new()
                {
                    ["id"] = "refs/heads/" + branch,
                    ["repository"] = new JsonObject { ["slug"] = host.Repo, ["project"] = new JsonObject { ["key"] = host.Owner } },
                };
                body = new JsonObject
                {
                    ["title"] = pr.Title, ["description"] = pr.Description, ["fromRef"] = Ref(pr.Source), ["toRef"] = Ref(pr.Target),
                };
                if (pr.Draft) body["draft"] = true;
                if (pr.Reviewers is { Count: > 0 } rs)
                    body["reviewers"] = new JsonArray(rs.Select(r => (JsonNode)new JsonObject { ["user"] = new JsonObject { ["name"] = r.Id } }).ToArray());
                break;
            default:
                throw new NotSupportedException();
        }
        return body.ToJsonString();
    }

    public static List<PullRequestInfo> ParseList(RemoteHost host, string json)
    {
        var root = JsonNode.Parse(json);
        var items = host.Kind == HostKind.GitHub ? root : root?["values"];
        return Items(items).Select(n => n == null ? null : ParseOne(host, n)).Where(p => p != null).Select(p => p!).ToList();
    }

    public static PullRequestInfo? ParseOne(RemoteHost host, JsonNode n)
    {
        switch (host.Kind)
        {
            case HostKind.GitHub:
                return new PullRequestInfo(Int(n["number"]), Str(n["title"]), Str(n["head"]?["ref"]), Str(n["base"]?["ref"]),
                    Str(n["user"]?["login"]), Str(n["html_url"]), Time(n["updated_at"]), n["draft"]?.GetValue<bool>() == true);
            case HostKind.BitbucketCloud:
                return new PullRequestInfo(Int(n["id"]), Str(n["title"]), Str(n["source"]?["branch"]?["name"]),
                    Str(n["destination"]?["branch"]?["name"]), Str(n["author"]?["display_name"]), Str(n["links"]?["html"]?["href"]),
                    Time(n["updated_on"]), n["draft"]?.GetValue<bool>() == true);
            case HostKind.BitbucketServer:
                var self = Items(n["links"]?["self"]).FirstOrDefault();
                var updated = n["updatedDate"] is JsonValue v && v.TryGetValue(out long ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : (DateTimeOffset?)null;
                return new PullRequestInfo(Int(n["id"]), Str(n["title"]), Str(n["fromRef"]?["displayId"]), Str(n["toRef"]?["displayId"]),
                    Str(n["author"]?["user"]?["displayName"]), Str(self?["href"]), updated, n["draft"]?.GetValue<bool>() == true);
            default:
                return null;
        }
    }

    // 서버가 보낸 오류 문구 꺼내기 (GitHub message/errors, Bitbucket Cloud error.message, Bitbucket DC errors[].message)
    public static string ErrorMessage(int status, string json)
    {
        string? text = null;
        try
        {
            var root = JsonNode.Parse(json);
            if (root is JsonObject o)
            {
                var parts = new List<string>();
                if (o["error"] is JsonObject e)
                {
                    if (Str(e["message"]) is { Length: > 0 } m) parts.Add(m);
                    if (e["fields"] is JsonObject fields)
                        foreach (var (key, value) in fields)
                            parts.Add($"{key}: {(value is JsonArray a ? string.Join(", ", a.Select(Str)) : Str(value))}");
                }
                if (Str(o["message"]) is { Length: > 0 } msg) parts.Add(msg);
                foreach (var item in Items(o["errors"]))
                {
                    var m = item is JsonValue ? Str(item) : Str(item?["message"]);
                    if (m.Length > 0 && !parts.Contains(m)) parts.Add(m);
                }
                text = parts.Count > 0 ? string.Join("\n", parts) : null;
            }
        }
        catch (JsonException)
        {
        }
        text ??= json.Length > 0 && json.Length < 300 && !json.TrimStart().StartsWith('<') ? json.Trim() : null;
        var head = status switch
        {
            401 => "로그인이 필요함 (토큰이 없거나 만료됨)",
            403 => "권한이 없음 (토큰 권한에 PR 쓰기가 있어야 함)",
            404 => "저장소를 찾지 못함 (주소 또는 읽기 권한 확인)",
            409 => "이미 같은 PR 이 있음",
            422 => "서버가 거절함",
            _ => $"서버 오류 ({status})",
        };
        return text == null ? head : $"{head}\n{text}";
    }

    private static IEnumerable<JsonNode?> Items(JsonNode? node) => node is JsonArray a ? a : Enumerable.Empty<JsonNode?>();

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";

    private static int Int(JsonNode? n) => n is JsonValue v && v.TryGetValue(out int i) ? i : 0;

    private static DateTimeOffset? Time(JsonNode? n) => DateTimeOffset.TryParse(Str(n), out var t) ? t : null;
}
