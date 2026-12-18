using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// v0.7.1: git 이 없거나 오래된 PC 안내 (버전 읽기, PATH 다시 읽기)
public class GitLocatorTests
{
    [Theory]
    [InlineData("git version 2.47.1.windows.2", 2, 47, 1)]
    [InlineData("git version 2.20.1\n", 2, 20, 1)]
    [InlineData("git version 2.39.3 (Apple Git-145)", 2, 39, 3)]
    [InlineData("git version 2.27", 2, 27, 0)]
    public void ParseVersion_reads_git_version_output(string output, int major, int minor, int build)
    {
        Assert.Equal(new Version(major, minor, build), GitLocator.ParseVersion(output));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("'git' is not recognized as an internal or external command")]
    public void ParseVersion_returns_null_when_not_git(string? output)
    {
        Assert.Null(GitLocator.ParseVersion(output));
    }

    [Fact]
    public void MinimumVersion_is_where_merge_autostash_came_in()
    {
        Assert.True(GitLocator.ParseVersion("git version 2.26.2")! < GitLocator.MinimumVersion);
        Assert.False(GitLocator.ParseVersion("git version 2.27.0")! < GitLocator.MinimumVersion);
    }

    [Fact]
    public async Task Runner_git_is_new_enough_and_found_on_path()
    {
        var path = GitLocator.Find();
        Assert.NotNull(path);
        var r = await new GitRunner(path!).RunAsync(Path.GetTempPath(), "--version");
        Assert.True(r.Ok, r.Message);
        var v = GitLocator.ParseVersion(r.Output);
        Assert.NotNull(v);
        Assert.True(v >= GitLocator.MinimumVersion, $"테스트 PC 의 git 이 {v}");
        Assert.Equal(GitLocator.PathDirs().Count(), GitLocator.PathDirs().Distinct().Count());
    }
}

// v3.5 Mac: Finder 에서 켠 앱은 PATH 가 짧아서 git 자리를 직접 봄
public class GitLocatorUnixTests
{
    [Fact]
    public void Unix_candidates_put_the_xcode_shim_last()
    {
        var list = GitLocator.UnixGitCandidates().ToList();
        Assert.Equal("/opt/homebrew/bin/git", list[0]);
        Assert.Equal("/usr/bin/git", list[^1]);
    }

    [Fact]
    public void Extended_path_adds_homebrew_only_on_mac()
    {
        var path = GitLocator.ExtendedPath("/usr/bin:/bin");
        if (OperatingSystem.IsMacOS())
        {
            Assert.StartsWith("/usr/local/bin:", path);
            Assert.Contains("/opt/homebrew/bin", path);
            Assert.Equal(path.Split(':').Length, path.Split(':').Distinct().Count());
        }
        else Assert.Equal("/usr/bin:/bin", path);
    }
}
