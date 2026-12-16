using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// 다른 도구(IntelliJ, SourceTree)가 잠깐 잠금 파일을 잡고 있을 때 쓰기 명령이 알아서 다시 하는지
public class LockRetryTests
{
    [Theory]
    [InlineData("fatal: Unable to create 'C:/Project/CAS/.git/index.lock': File exists.\n\nAnother git process seems to be running in this repository", true)]
    [InlineData("error: cannot lock ref 'refs/remotes/origin/main': is at 1a2b but expected 3c4d", true)]
    [InlineData("fatal: Unable to create '/repo/.git/HEAD.lock': File exists.", true)]
    [InlineData("error: cannot lock ref 'refs/heads/a/b': 'refs/heads/a' exists; cannot create 'refs/heads/a/b'", false)]
    [InlineData("CONFLICT (content): Merge conflict in a.txt", false)]
    [InlineData("fatal: Authentication failed for 'https://bitbucket.org/x/y.git/'", false)]
    public void Recognizes_lock_busy_messages(string message, bool busy)
        => Assert.Equal(busy, GitRunner.IsLockBusy(message));

    [Fact]
    public async Task Write_waits_for_a_short_lock_from_another_tool()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("a.txt", "a\n");
        var lockFile = Path.Combine(t.Repo.GitDir, "index.lock");
        await File.WriteAllTextAsync(lockFile, "");
        var release = Task.Run(async () =>
        {
            await Task.Delay(400);
            File.Delete(lockFile);
        });

        var r = await t.Repo.StageAllAsync();
        await release;
        Assert.True(r.Ok, r.Message);
        var status = await t.Repo.GetStatusAsync();
        Assert.Contains(status.Staged, f => f.Path == "a.txt");
    }

    [Fact]
    public async Task Write_gives_up_when_the_lock_stays()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("a.txt", "a\n");
        var lockFile = Path.Combine(t.Repo.GitDir, "index.lock");
        await File.WriteAllTextAsync(lockFile, "");
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var r = await t.Repo.StageAllAsync();
            Assert.False(r.Ok);
            Assert.True(GitRunner.IsLockBusy(r.Message), r.Message);
            Assert.True(watch.ElapsedMilliseconds >= 1500, $"다시 해 보지 않고 바로 포기함 ({watch.ElapsedMilliseconds}ms)");
        }
        finally
        {
            File.Delete(lockFile);
        }
    }
}
