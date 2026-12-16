using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

// 덩어리/줄 단위 올리기, 내리기, 버리기
public class PatchTests
{
    private static string Lines(int from, int to, Func<int, string>? f = null)
        => string.Concat(Enumerable.Range(from, to - from + 1).Select(i => (f?.Invoke(i) ?? $"줄 {i}") + "\n"));

    // 20줄 파일에서 2번 줄과 18번 줄을 바꿈 -> 덩어리 2개
    private static async Task<TestRepo> TwoHunks()
    {
        var t = await TestRepo.CreateAsync();
        t.WriteFile("f.txt", Lines(1, 20));
        await t.CommitAll("20줄");
        t.WriteFile("f.txt", Lines(1, 20, i => i == 2 ? "둘째 바뀜" : i == 18 ? "열여덟 바뀜" : $"줄 {i}"));
        return t;
    }

    [Fact]
    public async Task Stage_one_hunk_of_two()
    {
        using var t = await TwoHunks();
        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]))!;
        Assert.Equal(2, diff.Hunks.Count);

        var patch = PatchBuilder.Build(diff, diff.Hunks[1], null, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);

        var index = await t.Sh("show", ":f.txt");
        Assert.Contains("열여덟 바뀜", index);
        Assert.DoesNotContain("둘째 바뀜", index);
        Assert.Contains("둘째 바뀜", t.ReadFile("f.txt"));   // 작업 폴더는 그대로
    }

    [Fact]
    public async Task Unstage_one_hunk_then_discard_other_from_worktree()
    {
        using var t = await TwoHunks();
        await t.Sh("add", "f.txt");
        var s = await t.Repo.GetStatusAsync();
        var staged = (await t.Repo.GetWorkingDiffAsync(s.Staged[0]))!;
        Assert.Equal(2, staged.Hunks.Count);

        // 스테이지에서 첫 덩어리만 내림
        var patch = PatchBuilder.Build(staged, staged.Hunks[0], null, reverse: true)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: true);
        var index = await t.Sh("show", ":f.txt");
        Assert.DoesNotContain("둘째 바뀜", index);
        Assert.Contains("열여덟 바뀜", index);

        // 작업 폴더에서 그 덩어리(이제 스테이지 안 된 쪽)를 버림
        s = await t.Repo.GetStatusAsync();
        var unstaged = (await t.Repo.GetWorkingDiffAsync(s.Unstaged.Single()))!;
        var discard = PatchBuilder.Build(unstaged, unstaged.Hunks[0], null, reverse: true)!;
        await t.Repo.ApplyPatchAsync(discard, cached: false, reverse: true);
        Assert.DoesNotContain("둘째 바뀜", t.ReadFile("f.txt"));
        Assert.Contains("열여덟 바뀜", t.ReadFile("f.txt"));
    }

    [Fact]
    public async Task Stage_selected_lines_only()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("f.txt", Lines(1, 5));
        await t.CommitAll("5줄");
        // 3번 줄을 지우고 그 자리에 두 줄 넣음
        t.WriteFile("f.txt", "줄 1\n줄 2\n새 A\n새 B\n줄 4\n줄 5\n");
        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]))!;
        var hunk = Assert.Single(diff.Hunks);

        // "새 A" 추가만 고름 (줄 3 삭제, 새 B 는 안 고름)
        var pick = new HashSet<DiffLine>(hunk.Lines.Where(l => l.Text == "새 A"));
        var patch = PatchBuilder.Build(diff, hunk, pick, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);
        Assert.Equal("줄 1\n줄 2\n줄 3\n새 A\n줄 4\n줄 5\n", await t.Sh("show", ":f.txt"));

        // 이번엔 줄 3 삭제만 고름
        s = await t.Repo.GetStatusAsync();
        diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged.Single()))!;
        hunk = diff.Hunks.Single();
        pick = new HashSet<DiffLine>(hunk.Lines.Where(l => l.Kind == DiffLineKind.Removed));
        patch = PatchBuilder.Build(diff, hunk, pick, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);
        Assert.Equal("줄 1\n줄 2\n새 A\n줄 4\n줄 5\n", await t.Sh("show", ":f.txt"));
    }

    [Fact]
    public async Task Unstage_selected_lines_only()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("f.txt", Lines(1, 5));
        await t.CommitAll("5줄");
        t.WriteFile("f.txt", "줄 1\n줄 2\n새 A\n새 B\n줄 4\n줄 5\n");
        await t.Sh("add", "f.txt");

        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Staged[0]))!;
        var hunk = diff.Hunks.Single();
        // 스테이지에서 "새 B" 만 내림
        var pick = new HashSet<DiffLine>(hunk.Lines.Where(l => l.Text == "새 B"));
        var patch = PatchBuilder.Build(diff, hunk, pick, reverse: true)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: true);
        Assert.Equal("줄 1\n줄 2\n새 A\n줄 4\n줄 5\n", await t.Sh("show", ":f.txt"));
        Assert.Equal("줄 1\n줄 2\n새 A\n새 B\n줄 4\n줄 5\n", t.ReadFile("f.txt"));
    }

    [Fact]
    public async Task Discard_selected_lines_from_worktree()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("f.txt", Lines(1, 5));
        await t.CommitAll("5줄");
        t.WriteFile("f.txt", "줄 1\n줄 2\n새 A\n새 B\n줄 4\n줄 5\n");
        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]))!;
        var hunk = diff.Hunks.Single();
        // "새 A" 추가와 "줄 3" 삭제를 버림 -> 줄 3 돌아오고 새 B 만 남음
        var pick = new HashSet<DiffLine>(hunk.Lines.Where(l => l.Text == "새 A" || l.Kind == DiffLineKind.Removed));
        var patch = PatchBuilder.Build(diff, hunk, pick, reverse: true)!;
        await t.Repo.ApplyPatchAsync(patch, cached: false, reverse: true);
        Assert.Equal("줄 1\n줄 2\n줄 3\n새 B\n줄 4\n줄 5\n", t.ReadFile("f.txt"));
    }

    [Fact]
    public async Task No_newline_at_end_is_kept()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("f.txt", "a\nb");
        await t.CommitAll("끝 줄바꿈 없음");
        t.WriteFile("f.txt", "a\nc");
        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]))!;
        var patch = PatchBuilder.Build(diff, diff.Hunks[0], null, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);
        Assert.Equal("a\nc", await t.Sh("show", ":f.txt"));
    }

    [Fact]
    public void Nothing_selected_gives_no_patch()
    {
        var file = new FileDiff { Path = "x" };
        var hunk = new DiffHunk { OldStart = 1, OldCount = 1, NewStart = 1, NewCount = 1 };
        hunk.Lines.Add(new DiffLine { Kind = DiffLineKind.Added, Text = "a", Raw = "a"u8.ToArray() });
        file.Hunks.Add(hunk);
        Assert.Null(PatchBuilder.Build(file, hunk, new HashSet<DiffLine>(), reverse: false));
    }
}
