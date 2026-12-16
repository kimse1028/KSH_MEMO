using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace HinamizawaGit;

// 점검 모드용 가짜 Bitbucket Cloud (인터넷 안 씀).
// PR #14 (댓글 4개, 리뷰어 2명, 병합 방식 6개)와 #13 (충돌 나는 PR) 을 흉내 내고, 받은 요청을 Calls 에 남김
internal sealed class SnapshotFakeBitbucket : HttpMessageHandler
{
    private const string Api = "https://api.bitbucket.org/2.0/repositories/hinamizawa/inspection-app";

    public List<(string Method, string Url, string Body)> Calls { get; } = new();
    public bool Merged14 { get; private set; }

    private readonly string _head14, _head13;
    private readonly List<JsonObject> _comments14 = new();
    private bool _approved;
    private int _nextId = 200;

    public SnapshotFakeBitbucket(string head14, string head13)
    {
        _head14 = head14;
        _head13 = head13;
        var now = DateTimeOffset.Now;
        _comments14.Add(Comment(101, "Dev Park", "타임아웃을 레시피 파일에서도 읽음? 라인마다 카메라가 달라서 값이 다를 수 있음", now.AddHours(-2)));
        _comments14.Add(Comment(102, "Dev Lee", "응, Recipe 에 같이 저장되게 했음. 없으면 기본 3초", now.AddMinutes(-104), parent: 101));
        _comments14.Add(Comment(103, "Dev Park", "```csharp\npublic int TimeoutMs { get; set; } = 3000;\n```\n3000 은 상수로 빼면 좋겠음",
            now.AddMinutes(-95), path: "src/Inspection/Grabber.cs", line: 6));
        _comments14.Add(Comment(104, "Dev Lee", "좋음. 다음 Commit에서 정리하겠음", now.AddMinutes(-80), parent: 103));
    }

    private static JsonObject Comment(long id, string who, string text, DateTimeOffset when, long? parent = null, string? path = null, int? line = null)
    {
        var c = new JsonObject
        {
            ["id"] = id, ["content"] = new JsonObject { ["raw"] = text }, ["user"] = new JsonObject { ["display_name"] = who },
            ["created_on"] = when.ToString("o"), ["deleted"] = false,
        };
        if (parent != null) c["parent"] = new JsonObject { ["id"] = parent.Value };
        if (path != null) c["inline"] = new JsonObject { ["path"] = path, ["to"] = line, ["from"] = null };
        return c;
    }

    private static JsonObject Pr(int id, string title, string description, string state, string author, string source, string target, string head,
        JsonArray strategies, string defaultStrategy, JsonArray participants, DateTimeOffset updated) => new()
    {
        ["id"] = id, ["title"] = title, ["description"] = description, ["state"] = state, ["close_source_branch"] = false,
        ["author"] = new JsonObject { ["display_name"] = author }, ["updated_on"] = updated.ToString("o"),
        ["links"] = new JsonObject { ["html"] = new JsonObject { ["href"] = $"https://bitbucket.org/hinamizawa/inspection-app/pull-requests/{id}" } },
        ["source"] = new JsonObject
        {
            ["branch"] = new JsonObject { ["name"] = source }, ["commit"] = new JsonObject { ["hash"] = head },
            ["repository"] = new JsonObject { ["full_name"] = "hinamizawa/inspection-app" },
        },
        ["destination"] = new JsonObject
        {
            ["branch"] = new JsonObject { ["name"] = target, ["merge_strategies"] = strategies, ["default_merge_strategy"] = defaultStrategy },
            ["repository"] = new JsonObject { ["full_name"] = "hinamizawa/inspection-app" },
        },
        ["participants"] = participants,
    };

    private static JsonObject Person(string uuid, string name, string role, bool approved, string? state = null) => new()
    {
        ["user"] = new JsonObject { ["uuid"] = uuid, ["display_name"] = name }, ["role"] = role, ["approved"] = approved, ["state"] = state,
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Calls) Calls.Add((request.Method.Method, url, body));
        await Task.Delay(60, ct);   // 진짜 서버처럼 조금 늦게

        var path = url.StartsWith(Api, StringComparison.Ordinal) ? url[Api.Length..] : url;
        var bare = path.Contains('?') ? path[..path.IndexOf('?')] : path;
        int status = 200;
        string json;
        switch ((request.Method.Method, bare))
        {
            case ("GET", "https://api.bitbucket.org/2.0/user"):
                json = new JsonObject { ["uuid"] = "{kim}", ["display_name"] = "Dev Kim" }.ToJsonString();
                break;
            case ("GET", "/pullrequests/14"):
                json = Pr(14, "CAS-11 그랩 타임아웃 설정",
                    "그랩이 응답 없이 멈추면 **정해진 시간 뒤** 다시 시도하게 함.\n\n### 바꾼 것\n- 타임아웃 기본 3초 (`Recipe.TimeoutMs` 로 레시피마다 바꿀 수 있음)\n- 다시 시도는 2번까지\n\n### 확인\n- [x] 1 라인 카메라로 시험\n- [ ] 2 라인 카메라로 시험",
                    Merged14 ? "MERGED" : "OPEN", "Dev Lee", "feature/CAS-11-grab-timeout", "develop", _head14,
                    new JsonArray("merge_commit", "squash", "fast_forward", "squash_fast_forward", "rebase_fast_forward", "rebase_merge"), "merge_commit",
                    new JsonArray(
                        Person("{lee}", "Dev Lee", "PARTICIPANT", false),
                        Person("{park}", "Dev Park", "REVIEWER", true, "approved"),
                        Person("{kim}", "Dev Kim", "REVIEWER", _approved, _approved ? "approved" : null)),
                    DateTimeOffset.Now.AddHours(-3)).ToJsonString();
                break;
            case ("GET", "/pullrequests/13"):
                json = Pr(13, "PLC 시간 표시 수정", "밀리초를 빼서 화면에 짧게 보이게 함", "OPEN", "Dev Kim", "fix/plc-time", "main", _head13,
                    new JsonArray("merge_commit", "squash"), "squash",
                    new JsonArray(Person("{lee}", "Dev Lee", "REVIEWER", false, "changes_requested")),
                    DateTimeOffset.Now.AddDays(-1)).ToJsonString();
                break;
            case ("GET", "/pullrequests/14/comments"):
                json = new JsonObject { ["values"] = new JsonArray(_comments14.Select(c => (JsonNode)c.DeepClone()).ToArray()) }.ToJsonString();
                break;
            case ("GET", "/pullrequests/13/comments"):
                json = """{"values":[]}""";
                break;
            case ("POST", "/pullrequests/14/comments"):
            {
                var sent = JsonNode.Parse(body);
                var parent = sent?["parent"]?["id"]?.GetValue<long>();
                var c = Comment(_nextId++, "Dev Kim", sent?["content"]?["raw"]?.GetValue<string>() ?? "", DateTimeOffset.Now, parent);
                _comments14.Add(c);
                json = c.ToJsonString();
                status = 201;
                break;
            }
            case ("POST", "/pullrequests/14/approve"):
                _approved = true;
                json = """{"approved":true}""";
                break;
            case ("DELETE", "/pullrequests/14/approve"):
                _approved = false;
                json = "";
                status = 204;
                break;
            case ("POST", "/pullrequests/14/merge"):
                Merged14 = true;
                json = """{"state":"MERGED","merge_commit":{"hash":"5e1f00d4c0ffee"}}""";
                break;
            default:
                status = 404;
                json = new JsonObject { ["type"] = "error", ["error"] = new JsonObject { ["message"] = $"가짜 서버에 없는 주소: {request.Method} {bare}" } }.ToJsonString();
                break;
        }
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
