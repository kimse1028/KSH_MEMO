using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// v0.2: 폴더 안 저장소 찾기, SSH(PuTTY) 판단, 푸시 미리보기/PR 에 쓰는 조회
public class RemoteToolsTests
{
    [Fact]
    public async Task Scanner_finds_repos_inside_a_plain_folder()
    {
        using var a = await TestRepo.CreateAsync();
        var root = a.NewTempDir("scan");
        Directory.CreateDirectory(root);
        try
        {
            foreach (var name in new[] { "CAS.Vision", "CAS.Ui", "tools/Deploy" })
            {
                var dir = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(dir);
                await TestRepo.ShIn(dir, "init", "-q");
            }
            // 건너뛰는 곳: node_modules 안, 숨김 폴더 안, 저장소 안의 저장소
            Directory.CreateDirectory(Path.Combine(root, "node_modules", "x"));
            await TestRepo.ShIn(Path.Combine(root, "node_modules", "x"), "init", "-q");
            Directory.CreateDirectory(Path.Combine(root, "CAS.Ui", "inner"));
            await TestRepo.ShIn(Path.Combine(root, "CAS.Ui", "inner"), "init", "-q");
            Directory.CreateDirectory(Path.Combine(root, "docs", "notes"));

            var found = RepoScanner.Find(root).Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).ToList();
            Assert.Equal(new[] { "CAS.Ui", "CAS.Vision", "tools/Deploy" }, found);
            Assert.DoesNotContain(RepoScanner.Find(root, maxDepth: 1), p => p.Contains("Deploy"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Ssh_failure_and_plink_command()
    {
        Assert.True(GitRunner.IsSshKeyFailure("git@bitbucket.org: Permission denied (publickey).\nfatal: Could not read from remote repository."));
        Assert.True(GitRunner.IsSshKeyFailure("Host key verification failed.\r\nfatal: Could not read from remote repository."));
        Assert.False(GitRunner.IsSshKeyFailure("fatal: repository 'https://x/y.git/' not found"));
        Assert.Equal("\"C:/Users/kim/AppData/Local/SourceTree/app-3.4.20/tools/putty/plink.exe\" -batch",
            GitRunner.PlinkCommand(@"C:\Users\kim\AppData\Local\SourceTree\app-3.4.20\tools\putty\plink.exe"));
    }

    [Fact]
    public async Task Ssh_auto_retries_with_putty_only_when_key_rejected()
    {
        // 가짜 plink: 실행되면 "ok" 를 남기고 성공 (git 이 SSH 로 부름)
        using var t = await TestRepo.CreateAsync();
        if (OperatingSystem.IsWindows()) return;   // 셸 스크립트 가짜 plink 는 리눅스 CI(컨테이너)에서만
        var bin = t.NewTempDir("plink");
        Directory.CreateDirectory(bin);
        var plink = Path.Combine(bin, "plink");
        var marker = Path.Combine(bin, "called");
        File.WriteAllText(plink, $"#!/bin/sh\necho called > '{marker}'\nexit 1\n");
        File.SetUnixFileMode(plink, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var git = new GitRunner(TestRepo.Git.GitPath) { PlinkPath = plink, PageantRunning = () => true };
        bool switched = false;
        git.SwitchedToPutty += () => switched = true;
        // 존재하지 않는 호스트: OpenSSH 실패 문구가 키 문제가 아니므로 PuTTY 로 다시 안 함
        var r = await git.RunAsync(t.Dir, new[] { "ls-remote", "ssh://git@127.0.0.1:1/x/y.git" }, new GitRunOptions { NonInteractive = true });
        Assert.False(r.Ok);
        Assert.False(File.Exists(marker));
        Assert.False(switched);

        // PuTTY 로 고정하면 git 이 plink 를 부름
        git.Ssh = SshClient.Putty;
        r = await git.RunAsync(t.Dir, new[] { "ls-remote", "ssh://git@127.0.0.1:1/x/y.git" }, new GitRunOptions { NonInteractive = true });
        Assert.False(r.Ok);
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public async Task Outgoing_commits_and_pr_range()
    {
        using var t = await TestRepo.CreateAsync();
        var bare = t.NewTempDir("origin");
        await TestRepo.ShIn(Path.GetTempPath(), "init", "-q", "--bare", "--initial-branch=main", bare);
        await t.Sh("remote", "add", "origin", bare);
        await t.Sh("push", "-q", "-u", "origin", "main");
        await t.Sh("remote", "set-head", "origin", "main");
        Assert.Equal("main", await t.Repo.GetRemoteDefaultBranchAsync("origin"));
        Assert.Null(await t.Repo.GetRemoteDefaultBranchAsync("nope"));

        t.WriteFile("a.txt", "1\n");
        await t.Sh("add", "-A");
        await t.Sh("commit", "-q", "-m", "하나");
        t.WriteFile("a.txt", "2\n");
        await t.Sh("commit", "-q", "-am", "둘", "-m", "본문 줄");
        var outgoing = await t.Repo.GetOutgoingAsync("main", "origin/main");
        Assert.Equal(new[] { "둘", "하나" }, outgoing.Select(c => c.Subject));
        Assert.Equal("본문 줄", await t.Repo.GetCommitBodyAsync(outgoing[0].Sha));

        // 아직 안 올린 새 브랜치: 어느 원격에도 없는 커밋만
        await t.Sh("switch", "-q", "-c", "feature/x");
        t.WriteFile("b.txt", "b\n");
        await t.Sh("add", "-A");
        await t.Sh("commit", "-q", "-m", "셋");
        var fresh = await t.Repo.GetOutgoingAsync("feature/x", null);
        Assert.Equal(new[] { "셋", "둘", "하나" }, fresh.Select(c => c.Subject));
        var pr = await t.Repo.GetCommitsBetweenAsync("origin/main", "feature/x");
        Assert.Equal(3, pr.Count);
        var none = await t.Repo.GetCommitsBetweenAsync("feature/x", "main");
        Assert.Empty(none);
    }

    // v0.3 자동 페치: 다른 사람이 원격에 올리면 Changed + 뒤처짐이 보이고, 바뀐 게 없으면 Changed 아님
    [Fact]
    public async Task Background_fetch_sees_new_remote_commits()
    {
        using var t = await TestRepo.CreateAsync();
        var bare = t.NewTempDir("origin");
        var other = t.NewTempDir("other");
        await TestRepo.ShIn(Path.GetTempPath(), "init", "-q", "--bare", "--initial-branch=main", bare);
        await t.Sh("remote", "add", "origin", bare);
        await t.Sh("push", "-q", "-u", "origin", "main");

        var first = await t.Repo.FetchInBackgroundAsync();
        Assert.True(first.Ok);
        Assert.False(first.Changed);
        Assert.NotNull(t.Repo.LastFetchTimeUtc);

        await TestRepo.ShIn(Path.GetTempPath(), "clone", "-q", bare, other);
        await TestRepo.ShIn(other, "config", "user.name", "Dev Lee");
        await TestRepo.ShIn(other, "config", "user.email", "lee@example.com");
        File.WriteAllText(Path.Combine(other, "new.txt"), "새 파일\n");
        await TestRepo.ShIn(other, "add", "-A");
        await TestRepo.ShIn(other, "commit", "-q", "-m", "다른 사람 커밋");
        await TestRepo.ShIn(other, "push", "-q", "origin", "main");

        var second = await t.Repo.FetchInBackgroundAsync();
        Assert.True(second.Ok);
        Assert.True(second.Changed);
        Assert.False(second.NeedsLogin);
        var status = await t.Repo.GetStatusAsync();
        Assert.Equal(1, status.Behind);
        // 작업 폴더/내 브랜치는 그대로
        Assert.False(File.Exists(Path.Combine(t.Dir, "new.txt")));

        var third = await t.Repo.FetchInBackgroundAsync();
        Assert.False(third.Changed);
    }

    [Fact]
    public async Task Background_fetch_reports_missing_remote_without_login()
    {
        using var t = await TestRepo.CreateAsync();
        await t.Sh("remote", "add", "origin", Path.Combine(t.NewTempDir("gone"), "nope.git"));
        var r = await t.Repo.FetchInBackgroundAsync();
        Assert.False(r.Ok);
        Assert.False(r.NeedsLogin);   // 주소가 없는 건 로그인 문제가 아님
    }

    [Theory]
    [InlineData("remote: Invalid username or password.\nfatal: Authentication failed for 'https://bitbucket.org/ws/cas.git/'", true)]
    [InlineData("fatal: could not read Username for 'https://bitbucket.org': terminal prompts disabled", true)]
    [InlineData("git@bitbucket.org: Permission denied (publickey).\nfatal: Could not read from remote repository.", true)]
    [InlineData("fatal: unable to access 'https://github.com/a/b.git/': The requested URL returned error: 403", true)]
    [InlineData("FATAL ERROR: Cannot confirm a host key in batch mode\r\nfatal: Could not read from remote repository.", true)]
    [InlineData("fatal: unable to access 'https://bitbucket.org/ws/cas.git/': Could not resolve host: bitbucket.org", false)]
    [InlineData("ssh: connect to host bitbucket.org port 22: Connection timed out\nfatal: Could not read from remote repository.", false)]
    public void Auth_failure_is_told_apart_from_network(string message, bool auth)
        => Assert.Equal(auth, GitRunner.IsAuthFailure(message));
}
