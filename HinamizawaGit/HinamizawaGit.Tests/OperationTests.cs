using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class OperationTests
{
    [Fact]
    public async Task Commit_korean_multiline_message_and_amend()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("a.txt", "a\n");
        await t.Repo.StageAllAsync();
        var r = await t.Repo.CommitAsync("검사 로직 추가\n\n#12 이슈 관련\n- 두 번째 줄", amend: false);
        Assert.True(r.Ok, r.Message);

        var log = await t.Repo.GetLogAsync(10);
        Assert.Equal("검사 로직 추가", log[0].Subject);
        var detail = await t.Repo.GetCommitDetailAsync(log[0].Sha);
        Assert.Equal("검사 로직 추가", detail.Subject);
        Assert.Contains("#12 이슈 관련", detail.Body);   // # 로 시작하는 줄도 지워지면 안 됨
        Assert.Equal("테스트", detail.Author);
        var file = Assert.Single(detail.Files);
        Assert.Equal(ChangeKind.Added, file.Kind);

        Assert.True((await t.Repo.CommitAsync("고친 메시지", amend: true)).Ok);
        log = await t.Repo.GetLogAsync(10);
        Assert.Equal(2, log.Count);
        Assert.Equal("고친 메시지", log[0].Subject);
        Assert.Equal("고친 메시지", await t.Repo.GetLastCommitMessageAsync());
    }

    [Fact]
    public async Task Stage_unstage_discard_files()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("README.md", "바뀜\n");
        t.WriteFile("new file.txt", "새\n");
        var s = await t.Repo.GetStatusAsync();
        Assert.True((await t.Repo.StageAsync(s.Unstaged.Select(f => f.Path))).Ok);
        s = await t.Repo.GetStatusAsync();
        Assert.Equal(2, s.Staged.Count);
        Assert.Empty(s.Unstaged);

        Assert.True((await t.Repo.UnstageAsync(s.Staged, unborn: false)).Ok);
        s = await t.Repo.GetStatusAsync();
        Assert.Empty(s.Staged);
        Assert.Equal(2, s.Unstaged.Count);

        await t.Repo.DiscardAsync(s.Unstaged);
        s = await t.Repo.GetStatusAsync();
        Assert.True(s.IsClean);
        Assert.Equal("첫 줄\n둘째 줄\n", t.ReadFile("README.md"));
        Assert.False(File.Exists(Path.Combine(t.Dir, "new file.txt")));
    }

    [Fact]
    public async Task Branch_create_checkout_rename_delete()
    {
        using var t = await TestRepo.CreateAsync();
        Assert.True(await t.Repo.IsValidBranchNameAsync("feature/검사"));
        Assert.False(await t.Repo.IsValidBranchNameAsync("bad..name"));

        Assert.True((await t.Repo.CreateBranchAsync("feature/a", null, checkout: true)).Ok);
        Assert.Equal("feature/a", (await t.Repo.GetStatusAsync()).Branch);
        Assert.True((await t.Repo.RenameBranchAsync("feature/a", "feature/b")).Ok);
        Assert.True((await t.Repo.CheckoutAsync("main")).Ok);
        var refs = await t.Repo.GetRefsAsync();
        Assert.Contains(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "feature/b");
        Assert.Contains(refs, r => r.Name == "main" && r.IsHead);
        Assert.True((await t.Repo.DeleteBranchAsync("feature/b", force: false)).Ok);
        Assert.DoesNotContain(await t.Repo.GetRefsAsync(), r => r.Name == "feature/b");

        var head = (await t.Repo.GetStatusAsync()).HeadSha!;
        Assert.True((await t.Repo.CheckoutDetachedAsync(head)).Ok);
        Assert.True((await t.Repo.GetStatusAsync()).IsDetached);
    }

    [Fact]
    public async Task Merge_conflict_resolve_and_continue()
    {
        using var t = await TestRepo.CreateAsync();
        await t.Sh("checkout", "-b", "other");
        t.WriteFile("README.md", "첫 줄\n상대 쪽\n");
        await t.CommitAll("상대");
        await t.Sh("checkout", "main");
        t.WriteFile("README.md", "첫 줄\n내 쪽\n");
        await t.CommitAll("나");

        var r = await t.Repo.MergeAsync("other", MergeMode.Default);
        Assert.False(r.Ok);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal(RepoState.Merging, s.State);
        var conflict = Assert.Single(s.Conflicted);
        Assert.Equal(ConflictKind.BothModified, conflict.Conflict);
        Assert.NotNull(t.Repo.ReadMergeMessage());

        var view = await t.Repo.GetWorkingDiffAsync(conflict);
        Assert.Contains(view!.Hunks[0].Lines, l => l.Text.StartsWith("<<<<<<<"));

        await t.Repo.ResolveWithAsync(conflict, ConflictSide.Theirs);
        s = await t.Repo.GetStatusAsync();
        Assert.Empty(s.Conflicted);
        Assert.True((await t.Repo.ContinueAsync(RepoState.Merging)).Ok);
        s = await t.Repo.GetStatusAsync();
        Assert.Equal(RepoState.Clean, s.State);
        Assert.Equal("첫 줄\n상대 쪽\n", t.ReadFile("README.md"));
        var log = await t.Repo.GetLogAsync(10);
        Assert.True(log[0].IsMerge);
    }

    [Fact]
    public async Task Merge_abort_restores_clean_state()
    {
        using var t = await TestRepo.CreateAsync();
        await t.Sh("checkout", "-b", "other");
        t.WriteFile("README.md", "x\n");
        await t.CommitAll("x");
        await t.Sh("checkout", "main");
        t.WriteFile("README.md", "y\n");
        await t.CommitAll("y");
        await t.Repo.MergeAsync("other", MergeMode.Default);
        Assert.True((await t.Repo.AbortAsync(RepoState.Merging)).Ok);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal(RepoState.Clean, s.State);
        Assert.True(s.IsClean);
    }

    [Fact]
    public async Task Rebase_conflict_shows_branch_and_aborts()
    {
        using var t = await TestRepo.CreateAsync();
        await t.Sh("checkout", "-b", "feature");
        t.WriteFile("README.md", "feature\n");
        await t.CommitAll("f");
        await t.Sh("checkout", "main");
        t.WriteFile("README.md", "main\n");
        await t.CommitAll("m");
        await t.Sh("checkout", "feature");
        var r = await t.Repo.RebaseAsync("main");
        Assert.False(r.Ok);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal(RepoState.Rebasing, s.State);
        Assert.Equal("feature", s.RebaseBranch);
        Assert.True((await t.Repo.AbortAsync(RepoState.Rebasing)).Ok);
        Assert.Equal("feature", (await t.Repo.GetStatusAsync()).Branch);
    }

    [Fact]
    public async Task Stash_push_list_files_apply_drop()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("README.md", "바뀜\n");
        t.WriteFile("new.txt", "새 파일\n");
        Assert.True((await t.Repo.StashPushAsync("작업 중 보관", includeUntracked: true)).Ok);
        Assert.True((await t.Repo.GetStatusAsync()).IsClean);

        var stash = Assert.Single(await t.Repo.GetStashesAsync());
        Assert.Equal(0, stash.Index);
        Assert.Equal("작업 중 보관", stash.Message);
        Assert.Equal("main", stash.Branch);

        var files = await t.Repo.GetStashFilesAsync(stash);
        Assert.Contains(files, f => f.Path == "README.md" && f.Kind == ChangeKind.Modified);
        Assert.Contains(files, f => f.Path == "new.txt" && f.Kind == ChangeKind.Untracked);
        var diff = await t.Repo.GetStashFileDiffAsync(stash, files.Single(f => f.Path == "new.txt"));
        Assert.Equal("새 파일", diff!.Hunks[0].Lines[0].Text);

        Assert.True((await t.Repo.StashApplyAsync(0, pop: false)).Ok);
        Assert.Equal(2, (await t.Repo.GetStatusAsync()).Unstaged.Count);
        Assert.True((await t.Repo.StashDropAsync(0)).Ok);
        Assert.Empty(await t.Repo.GetStashesAsync());
    }

    [Fact]
    public async Task Tag_cherry_pick_revert_reset()
    {
        using var t = await TestRepo.CreateAsync();
        var first = (await t.Repo.GetStatusAsync()).HeadSha!;
        Assert.True((await t.Repo.CreateTagAsync("v1.0.0", first, null)).Ok);
        Assert.True((await t.Repo.CreateTagAsync("v1.0.1", first, "주석 태그")).Ok);
        var tags = (await t.Repo.GetRefsAsync()).Where(r => r.Kind == RefKind.Tag).ToList();
        Assert.Equal(2, tags.Count);
        Assert.All(tags, tag => Assert.Equal(first, tag.Target));   // 주석 태그도 커밋을 가리킴

        await t.Sh("checkout", "-b", "side");
        t.WriteFile("side.txt", "s\n");
        await t.CommitAll("옆 작업");
        var side = (await t.Repo.GetStatusAsync()).HeadSha!;
        await t.Sh("checkout", "main");
        Assert.True((await t.Repo.CherryPickAsync(side, isMerge: false)).Ok);
        Assert.True(File.Exists(Path.Combine(t.Dir, "side.txt")));

        var picked = (await t.Repo.GetStatusAsync()).HeadSha!;
        Assert.True((await t.Repo.RevertAsync(picked, isMerge: false)).Ok);
        Assert.False(File.Exists(Path.Combine(t.Dir, "side.txt")));

        Assert.True((await t.Repo.ResetAsync(first, ResetMode.Hard)).Ok);
        Assert.Equal(first, (await t.Repo.GetStatusAsync()).HeadSha);
        Assert.True((await t.Repo.DeleteTagAsync("v1.0.0")).Ok);
    }

    [Fact]
    public async Task Pull_preview_lists_incoming_then_integrates_fetched()
    {
        using var t = await TestRepo.CreateAsync();
        var bare = t.NewTempDir("remote");
        Directory.CreateDirectory(bare);
        await TestRepo.ShIn(bare, "init", "--bare", "--initial-branch=main");
        Assert.True((await t.Repo.AddRemoteAsync("origin", bare)).Ok);
        Assert.True((await t.Repo.PushAsync(new PushOptions("origin", "main", null, SetUpstream: true), null)).Ok);

        var other = t.NewTempDir("clone");
        Assert.True((await GitRepo.CloneAsync(TestRepo.Git, bare, other, null)).Ok);
        await TestRepo.ShIn(other, "config", "user.name", "다른 사람");
        await TestRepo.ShIn(other, "config", "user.email", "other@example.com");
        File.WriteAllText(Path.Combine(other, "a.txt"), "1\n");
        await TestRepo.ShIn(other, "add", "-A");
        await TestRepo.ShIn(other, "commit", "-m", "첫째");
        File.WriteAllText(Path.Combine(other, "README.md"), "첫 줄\n둘째 줄\n셋째 줄\n");
        await TestRepo.ShIn(other, "commit", "-am", "둘째");
        await TestRepo.ShIn(other, "push");

        Assert.Empty(await t.Repo.GetIncomingAsync("main", "origin/main"));   // 페치 전엔 모름
        Assert.True((await t.Repo.FetchAsync("origin", null)).Ok);
        var incoming = await t.Repo.GetIncomingAsync("main", "origin/main");
        Assert.Equal(new[] { "둘째", "첫째" }, incoming.Select(c => c.Subject));
        Assert.Equal(new[] { "README.md", "a.txt" }, (await t.Repo.GetIncomingFilesAsync("main", "origin/main")).OrderBy(f => f, StringComparer.Ordinal));
        // v0.7 Pull 창: 파일 종류와 줄 수
        var changes = (await t.Repo.GetIncomingChangesAsync("main", "origin/main")).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { ("README.md", ChangeKind.Modified), ("a.txt", ChangeKind.Added) }, changes.Select(f => (f.Path, f.Kind)));
        var lines = await t.Repo.GetIncomingLineStatsAsync("main", "origin/main");
        Assert.Equal(new LineStat(1, 0), lines["a.txt"]);
        Assert.Equal(new LineStat(1, 0), lines["README.md"]);
        var newest = incoming[0];
        var perCommit = await t.Repo.GetCommitLineStatsAsync(newest.Sha, newest.Parents[0]);
        Assert.Equal(new[] { "README.md" }, perCommit.Keys);
        Assert.Empty(await t.Repo.GetOutgoingChangesAsync("main", "origin/main"));   // 내 쪽에만 있는 건 아직 없음

        // 내 커밋 + 안 올린 변경이 있어도: 병합하고 변경은 다시 꺼내 둠
        t.WriteFile("mine.txt", "m\n");
        await t.CommitAll("내 커밋");
        t.WriteFile("work.txt", "작업 중\n");
        Assert.Equal(new[] { "README.md", "a.txt" }, (await t.Repo.GetIncomingFilesAsync("main", "origin/main")).OrderBy(f => f, StringComparer.Ordinal));
        Assert.Equal(new[] { ("mine.txt", ChangeKind.Added) }, (await t.Repo.GetOutgoingChangesAsync("main", "origin/main")).Select(f => (f.Path, f.Kind)));
        Assert.Equal(new LineStat(1, 0), (await t.Repo.GetOutgoingLineStatsAsync("main", "origin/main"))["mine.txt"]);
        var merge = await t.Repo.IntegrateFetchedAsync("origin/main", rebase: false, null);
        Assert.True(merge.Ok, merge.Message);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal((2, 0), (s.Ahead, s.Behind));   // 내 커밋 + 병합 커밋
        Assert.True(File.Exists(Path.Combine(t.Dir, "a.txt")));
        Assert.Equal("작업 중\n", t.ReadFile("work.txt"));
        Assert.Empty(await t.Repo.GetIncomingAsync("main", "origin/main"));
        Assert.Contains("Merge", (await t.Repo.GetLogAsync(1, allBranches: false)).Single().Subject);

        // 리베이스: 내 커밋을 위로 다시 쌓음 (병합 커밋 없음)
        await t.Sh("reset", "--hard", "HEAD~1");
        await t.Sh("reset", "--hard", "HEAD~1");
        Assert.Equal("처음", (await t.Repo.GetLogAsync(1, allBranches: false)).Single().Subject);
        t.WriteFile("mine.txt", "m\n");
        await t.CommitAll("내 커밋");
        var rebase = await t.Repo.IntegrateFetchedAsync("origin/main", rebase: true, null);
        Assert.True(rebase.Ok, rebase.Message);
        Assert.Equal(new[] { "내 커밋", "둘째", "첫째", "처음" }, (await t.Repo.GetLogAsync(10, allBranches: false)).Select(c => c.Subject));
    }

    [Fact]
    public async Task Push_fetch_pull_with_local_remote_and_clone()
    {
        using var t = await TestRepo.CreateAsync();
        var bare = t.NewTempDir("remote");
        Directory.CreateDirectory(bare);
        await TestRepo.ShIn(bare, "init", "--bare", "--initial-branch=main");
        Assert.True((await t.Repo.AddRemoteAsync("origin", bare)).Ok);

        var progress = new List<string>();
        var push = await t.Repo.PushAsync(new PushOptions("origin", "main", null, SetUpstream: true), progress.Add);
        Assert.True(push.Ok, push.Message);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal("origin/main", s.Upstream);
        Assert.Equal(0, s.Ahead);

        // 다른 곳에서 클론해서 커밋하고 푸시
        var other = t.NewTempDir("clone");
        var clone = await GitRepo.CloneAsync(TestRepo.Git, bare, other, progress.Add);
        Assert.True(clone.Ok, clone.Message);
        await TestRepo.ShIn(other, "config", "user.name", "다른 사람");
        await TestRepo.ShIn(other, "config", "user.email", "other@example.com");
        File.WriteAllText(Path.Combine(other, "from-other.txt"), "x\n");
        await TestRepo.ShIn(other, "add", "-A");
        await TestRepo.ShIn(other, "commit", "-m", "다른 곳에서");
        await TestRepo.ShIn(other, "push");

        // 내 쪽도 커밋 하나 -> 앞 1, 뒤 1
        t.WriteFile("mine.txt", "m\n");
        await t.CommitAll("내 커밋");
        Assert.True((await t.Repo.FetchAsync(null, progress.Add)).Ok);
        s = await t.Repo.GetStatusAsync();
        Assert.Equal(1, s.Ahead);
        Assert.Equal(1, s.Behind);
        var main = (await t.Repo.GetRefsAsync()).Single(r => r.Name == "main");
        Assert.Equal(1, main.Ahead);
        Assert.Equal(1, main.Behind);
        Assert.Contains(await t.Repo.GetRefsAsync(), r => r.Kind == RefKind.RemoteBranch && r.Name == "origin/main" && r.Remote == "origin");

        var pull = await t.Repo.PullAsync(new PullOptions(null, null, Rebase: true, AutoStash: true), progress.Add);
        Assert.True(pull.Ok, pull.Message);
        s = await t.Repo.GetStatusAsync();
        Assert.Equal(1, s.Ahead);
        Assert.Equal(0, s.Behind);
        Assert.True(File.Exists(Path.Combine(t.Dir, "from-other.txt")));

        Assert.True((await t.Repo.PushAsync(new PushOptions("origin", "main", null, SetUpstream: false), progress.Add)).Ok);
        Assert.Equal(0, (await t.Repo.GetStatusAsync()).Ahead);

        // 태그 푸시, 원격 브랜치 삭제
        Assert.True((await t.Repo.CreateTagAsync("v9", s.HeadSha!, null)).Ok);
        Assert.True((await t.Repo.PushTagAsync("origin", "v9")).Ok);
        Assert.Contains("v9", await TestRepo.ShIn(bare, "tag"));
        await t.Sh("push", "origin", "main:extra");
        Assert.True((await t.Repo.DeleteRemoteBranchAsync("origin", "extra", null)).Ok);

        var remotes = await t.Repo.GetRemotesAsync();
        Assert.Equal("origin", Assert.Single(remotes).Name);
    }

    [Fact]
    public async Task Init_new_repo()
    {
        using var t = await TestRepo.CreateAsync();
        var dir = t.NewTempDir("init");
        Assert.True((await GitRepo.InitAsync(TestRepo.Git, dir)).Ok);
        var repo = await GitRepo.OpenAsync(TestRepo.Git, dir);
        Assert.NotNull(repo);
        Assert.True((await repo!.GetStatusAsync()).IsUnborn);
        Assert.Null(await GitRepo.OpenAsync(TestRepo.Git, Path.GetTempPath()));
    }

    [Fact]
    public void Web_url_from_remote()
    {
        Assert.Equal("https://github.com/kimse1028/KSH_MEMO", GitRepo.WebUrl("git@github.com:kimse1028/KSH_MEMO.git"));
        Assert.Equal("https://github.com/a/b", GitRepo.WebUrl("https://user@github.com/a/b.git"));
        Assert.Equal("https://gitlab.com/a/b", GitRepo.WebUrl("ssh://git@gitlab.com:22/a/b.git"));
        Assert.Null(GitRepo.WebUrl("/local/path"));
    }

    [Fact]
    public void NumStat_ReadsRenamesAndBinary()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("3\t1\tsrc/a.cs\0-\t-\timg/logo.png\00\t0\t\0old/b.cs\0new/b.cs\012\t0\t문서/설치.md\0");
        var map = GitRepo.ParseNumStat(bytes);
        Assert.Equal(new LineStat(3, 1), map["src/a.cs"]);
        Assert.True(map["img/logo.png"].IsBinary);
        Assert.Equal(new LineStat(0, 0), map["new/b.cs"]);
        Assert.False(map.ContainsKey("old/b.cs"));
        Assert.Equal(new LineStat(12, 0), map["문서/설치.md"]);
    }
}
