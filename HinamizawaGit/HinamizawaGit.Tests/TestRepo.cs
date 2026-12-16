using System.Text;
using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// 테스트마다 임시 폴더에 진짜 git 저장소를 만듦. 끝나면 지움
public sealed class TestRepo : IDisposable
{
    public static readonly GitRunner Git = new(GitLocator.Find() ?? throw new InvalidOperationException("git 이 없음"));

    public string Dir { get; }
    public GitRepo Repo { get; private set; } = null!;
    private readonly List<string> _cleanup = new();

    private TestRepo(string dir)
    {
        Dir = dir;
        _cleanup.Add(dir);
    }

    public static async Task<TestRepo> CreateAsync(bool withCommit = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "hgit-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var t = new TestRepo(dir);
        await t.Sh("init", "--initial-branch=main");
        await t.Sh("config", "user.name", "테스트");
        await t.Sh("config", "user.email", "test@example.com");
        await t.Sh("config", "commit.gpgsign", "false");
        await t.Sh("config", "core.autocrlf", "false");
        t.Repo = (await GitRepo.OpenAsync(Git, dir))!;
        if (withCommit)
        {
            t.WriteFile("README.md", "첫 줄\n둘째 줄\n");
            await t.Sh("add", "-A");
            await t.Sh("commit", "-m", "처음");
        }
        return t;
    }

    // 같은 테스트 안에서 만든 다른 폴더(원격, 클론)도 끝나면 지움
    public string NewTempDir(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "hgit-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        _cleanup.Add(dir);
        return dir;
    }

    public async Task<string> Sh(params string[] args) => await ShIn(Dir, args);

    public static async Task<string> ShIn(string dir, params string[] args)
    {
        var r = await Git.RunAsync(dir, args);
        if (!r.Ok) throw new InvalidOperationException($"{r.CommandLine} 실패: {r.Message}");
        return r.Output;
    }

    public void WriteFile(string path, string content, Encoding? encoding = null)
    {
        var full = Path.Combine(Dir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, (encoding ?? new UTF8Encoding(false)).GetBytes(content));
    }

    public string ReadFile(string path) => File.ReadAllText(Path.Combine(Dir, path));

    public async Task CommitAll(string message)
    {
        await Sh("add", "-A");
        await Sh("commit", "-m", message);
    }

    public void Dispose()
    {
        foreach (var dir in _cleanup)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);   // .git/objects 는 읽기 전용이라 Windows 에서 지울 때 막힘
                Directory.Delete(dir, true);
            }
            catch
            {
                // 지우기 실패는 테스트 결과와 상관없음
            }
        }
    }
}
