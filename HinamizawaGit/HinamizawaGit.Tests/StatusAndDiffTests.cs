using System.Text;
using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class StatusAndDiffTests
{
    [Fact]
    public async Task Status_lists_staged_unstaged_untracked_with_korean_and_spaces()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("README.md", "첫 줄\n바뀐 줄\n");
        t.WriteFile("새 폴더/한글 파일.txt", "안녕\n");
        t.WriteFile("staged.txt", "a\n");
        await t.Sh("add", "staged.txt");

        var s = await t.Repo.GetStatusAsync();
        Assert.Equal("main", s.Branch);
        Assert.NotNull(s.HeadSha);
        Assert.False(s.HasUpstream);
        Assert.Equal(RepoState.Clean, s.State);

        var staged = Assert.Single(s.Staged);
        Assert.Equal("staged.txt", staged.Path);
        Assert.Equal(ChangeKind.Added, staged.Kind);

        Assert.Contains(s.Unstaged, f => f.Path == "README.md" && f.Kind == ChangeKind.Modified);
        var untracked = Assert.Single(s.Unstaged, f => f.Kind == ChangeKind.Untracked);
        Assert.Equal("새 폴더/한글 파일.txt", untracked.Path);
        Assert.Equal("한글 파일.txt", untracked.FileName);
        Assert.Equal("새 폴더", untracked.Folder);
    }

    [Fact]
    public async Task Status_detects_staged_rename_and_deletion()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("old.txt", "내용 1\n내용 2\n내용 3\n");
        await t.CommitAll("old");
        await t.Sh("mv", "old.txt", "new.txt");
        File.Delete(Path.Combine(t.Dir, "README.md"));

        var s = await t.Repo.GetStatusAsync();
        var rename = Assert.Single(s.Staged);
        Assert.Equal(ChangeKind.Renamed, rename.Kind);
        Assert.Equal("new.txt", rename.Path);
        Assert.Equal("old.txt", rename.OldPath);
        Assert.Contains(s.Unstaged, f => f.Path == "README.md" && f.Kind == ChangeKind.Deleted);
    }

    [Fact]
    public async Task Unborn_repo_status_and_unstage()
    {
        using var t = await TestRepo.CreateAsync(withCommit: false);
        t.WriteFile("a.txt", "a\n");
        await t.Sh("add", "a.txt");
        var s = await t.Repo.GetStatusAsync();
        Assert.True(s.IsUnborn);
        Assert.Equal("main", s.Branch);
        Assert.Single(s.Staged);

        Assert.True((await t.Repo.UnstageAsync(s.Staged, unborn: true)).Ok);
        s = await t.Repo.GetStatusAsync();
        Assert.Empty(s.Staged);
        Assert.Single(s.Unstaged);
        Assert.Empty(await t.Repo.GetLogAsync(100));
    }

    [Fact]
    public async Task Working_diff_has_line_numbers_and_counts()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("README.md", "첫 줄\n바뀐 줄\n셋째 줄\n");
        var s = await t.Repo.GetStatusAsync();
        var diff = await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]);
        Assert.NotNull(diff);
        Assert.Equal("README.md", diff!.Path);
        Assert.Equal(2, diff.Added);
        Assert.Equal(1, diff.Removed);
        Assert.True(diff.CanPartial);
        var hunk = Assert.Single(diff.Hunks);
        Assert.Equal(DiffLineKind.Context, hunk.Lines[0].Kind);
        Assert.Equal(1, hunk.Lines[0].OldNo);
        Assert.Contains(hunk.Lines, l => l.Kind == DiffLineKind.Removed && l.Text == "둘째 줄" && l.OldNo == 2);
        Assert.Contains(hunk.Lines, l => l.Kind == DiffLineKind.Added && l.Text == "셋째 줄" && l.NewNo == 3);
    }

    [Fact]
    public async Task Untracked_and_binary_files_are_shown()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("memo.txt", "하나\n둘");
        File.WriteAllBytes(Path.Combine(t.Dir, "image.bin"), new byte[] { 1, 2, 0, 3 });
        var s = await t.Repo.GetStatusAsync();

        var memo = await t.Repo.GetWorkingDiffAsync(s.Unstaged.Single(f => f.Path == "memo.txt"));
        Assert.True(memo!.IsUntracked);
        Assert.Equal(2, memo.Added);
        Assert.Equal(DiffLineKind.NoNewline, memo.Hunks[0].Lines[^1].Kind);
        Assert.False(memo.CanPartial);

        var bin = await t.Repo.GetWorkingDiffAsync(s.Unstaged.Single(f => f.Path == "image.bin"));
        Assert.True(bin!.IsBinary);
    }

    [Fact]
    public async Task Cp949_file_is_decoded_as_korean()
    {
        using var t = await TestRepo.CreateAsync();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cp949 = Encoding.GetEncoding(949);
        t.WriteFile("old.cpp", "// 검사 시작\nint a = 1;\n", cp949);
        await t.CommitAll("cp949");
        t.WriteFile("old.cpp", "// 검사 끝\nint a = 1;\n", cp949);
        var s = await t.Repo.GetStatusAsync();
        var diff = await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]);
        Assert.Equal("EUC-KR", diff!.EncodingName);
        Assert.Contains(diff.Hunks[0].Lines, l => l.Text == "// 검사 끝");

        // 줄 단위로 올려도 원래 바이트 그대로 들어가야 함
        var patch = PatchBuilder.Build(diff, diff.Hunks[0], null, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);
        s = await t.Repo.GetStatusAsync();
        Assert.Single(s.Staged);
        Assert.Empty(s.Unstaged);
    }

    [Fact]
    public async Task Crlf_lines_survive_partial_staging()
    {
        using var t = await TestRepo.CreateAsync();
        t.WriteFile("win.txt", "a\r\nb\r\nc\r\n");
        await t.CommitAll("crlf");
        t.WriteFile("win.txt", "a\r\nB\r\nc\r\n");
        var s = await t.Repo.GetStatusAsync();
        var diff = (await t.Repo.GetWorkingDiffAsync(s.Unstaged[0]))!;
        Assert.Contains(diff.Hunks[0].Lines, l => l.Text == "B");   // 화면 글자엔 \r 없음
        var patch = PatchBuilder.Build(diff, diff.Hunks[0], null, reverse: false)!;
        await t.Repo.ApplyPatchAsync(patch, cached: true, reverse: false);
        var staged = await t.Sh("show", ":win.txt");
        Assert.Equal("a\r\nB\r\nc\r\n", staged);
    }
}
