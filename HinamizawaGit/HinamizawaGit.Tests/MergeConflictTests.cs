using System.Text;
using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class MergeConflictTests
{
    private static string[] L(string s) => s.Length == 0 ? Array.Empty<string>() : s.Split(' ');

    private static string Kinds(List<MergeChunk> chunks) => string.Join(",", chunks.Select(c => c.Kind));

    [Fact]
    public void Matching_blocks_find_common_lines()
    {
        var blocks = LineDiff.MatchingBlocks(L("a b c d"), L("a x c d e"));
        Assert.Equal(new[] { new LineDiff.Block(0, 0, 1), new LineDiff.Block(2, 2, 2), new LineDiff.Block(4, 5, 0) }, blocks);
        Assert.Equal(new[] { new LineDiff.Block(0, 0, 0) }, LineDiff.MatchingBlocks(L(""), L("")));
        Assert.Equal(new[] { new LineDiff.Block(3, 0, 0) }, LineDiff.MatchingBlocks(L("a b c"), L("")));
    }

    [Fact]
    public void Changes_on_different_lines_merge_without_conflict()
    {
        var chunks = Merge3.Compute(L("1 2 3 4 5"), L("1 2a 3 4 5"), L("1 2 3 4b 5"));
        Assert.Equal("Unchanged,Ours,Unchanged,Theirs,Unchanged", Kinds(chunks));
        Assert.DoesNotContain(chunks, c => c.Kind == MergeChunkKind.Conflict);
    }

    [Fact]
    public void Same_line_changed_differently_is_conflict()
    {
        var chunks = Merge3.Compute(L("1 2 3"), L("1 X 3"), L("1 Y 3"));
        Assert.Equal("Unchanged,Conflict,Unchanged", Kinds(chunks));
        var c = chunks[1];
        Assert.Equal((1, 1, 1, 1, 1, 1), (c.BaseStart, c.BaseCount, c.OursStart, c.OursCount, c.TheirsStart, c.TheirsCount));
    }

    [Fact]
    public void Lines_both_sides_share_are_moved_out_of_conflict()
    {
        var chunks = Merge3.Compute(L("1 2 3"), L("1 A X B 3"), L("1 A Y B 3"));
        Assert.Equal("Unchanged,Same,Conflict,Same,Unchanged", Kinds(chunks));
        var c = chunks[2];
        Assert.Equal((2, 1, 2, 1), (c.OursStart, c.OursCount, c.TheirsStart, c.TheirsCount));
        Assert.Equal((1, 1), (c.BaseStart, c.BaseCount));
    }

    [Fact]
    public void Both_added_file_and_identical_changes()
    {
        // 양쪽에서 새로 만든 파일 (기준 없음)
        Assert.Equal("Same,Conflict", Kinds(Merge3.Compute(L(""), L("a b"), L("a c"))));
        // 양쪽이 똑같이 고침
        Assert.Equal("Unchanged,Same,Unchanged", Kinds(Merge3.Compute(L("1 2 3"), L("1 Z 3"), L("1 Z 3"))));
        // 한쪽은 지우고 한쪽은 다른 곳을 고침
        Assert.Equal("Unchanged,Ours,Unchanged,Theirs", Kinds(Merge3.Compute(L("1 2 3 4"), L("1 3 4"), L("1 2 3 4x"))));
        // 한쪽은 지우고 한쪽은 같은 줄을 고침 = 충돌
        Assert.Equal("Unchanged,Conflict,Unchanged", Kinds(Merge3.Compute(L("1 2 3"), L("1 3"), L("1 2x 3"))));
    }

    // 줄이 겹치지 않는 코드 같은 파일에서 git merge-file 과 같은 결과인지 (충돌 여부와 합친 내용)
    [Fact]
    public async Task Agrees_with_git_merge_file()
    {
        using var t = await TestRepo.CreateAsync(withCommit: false);
        var rnd = new Random(20261216);
        int compared = 0;
        for (int round = 0; round < 60; round++)
        {
            var baseLines = Enumerable.Range(1, 30).Select(i => $"line {i}").ToList();
            List<string> Edit(string tag)
            {
                var l = new List<string>(baseLines);
                int edits = rnd.Next(1, 4);
                for (int e = 0; e < edits; e++)
                {
                    int at = rnd.Next(0, l.Count);
                    switch (rnd.Next(3))
                    {
                        case 0: l[at] = $"{l[at]} {tag}{e}"; break;
                        case 1: l.Insert(at, $"new {tag}{e} {round}"); break;
                        default: if (l.Count > 5) l.RemoveAt(at); break;
                    }
                }
                return l;
            }
            var ours = Edit("o");
            var theirs = Edit("t");
            File.WriteAllText(Path.Combine(t.Dir, "base.txt"), string.Join("\n", baseLines) + "\n");
            File.WriteAllText(Path.Combine(t.Dir, "ours.txt"), string.Join("\n", ours) + "\n");
            File.WriteAllText(Path.Combine(t.Dir, "theirs.txt"), string.Join("\n", theirs) + "\n");
            var r = await TestRepo.Git.RunAsync(t.Dir, new[] { "merge-file", "-p", "ours.txt", "base.txt", "theirs.txt" },
                new GitRunOptions { OkExitCodes = Enumerable.Range(1, 100).ToArray() }, default);
            bool gitConflict = r.Output.Contains("<<<<<<<");

            var chunks = Merge3.Compute(baseLines, ours, theirs);
            bool ourConflict = chunks.Any(c => c.Kind == MergeChunkKind.Conflict);
            Assert.True(gitConflict == ourConflict, $"{round}: git 충돌 {gitConflict}, 우리 {ourConflict}\n{r.Output}");
            if (!gitConflict)
            {
                var merged = new List<string>();
                foreach (var c in chunks)
                {
                    if (c.Kind == MergeChunkKind.Theirs) merged.AddRange(theirs.Skip(c.TheirsStart).Take(c.TheirsCount));
                    else if (c.Kind == MergeChunkKind.Unchanged) merged.AddRange(baseLines.Skip(c.BaseStart).Take(c.BaseCount));
                    else merged.AddRange(ours.Skip(c.OursStart).Take(c.OursCount));
                }
                Assert.Equal(r.Output, string.Join("\n", merged) + "\n");
                compared++;
            }
        }
        Assert.True(compared > 10, $"충돌 없는 경우가 너무 적음: {compared}");
    }

    [Fact]
    public void Text_keeps_line_endings_bom_and_korean_encoding()
    {
        var crlf = TextContent.Decode(Encoding.UTF8.GetBytes("﻿첫 줄\r\n둘째\r\n"));
        Assert.True(crlf.HasBom);
        Assert.Equal("\r\n", crlf.Eol);
        Assert.Equal(new[] { "첫 줄", "둘째" }, crlf.Lines);
        Assert.Equal(Encoding.UTF8.GetBytes("﻿첫 줄\r\n고침\r\n"), crlf.Encode(new[] { "첫 줄", "고침" }));

        var noFinal = TextContent.Decode(Encoding.UTF8.GetBytes("a\nb"));
        Assert.False(noFinal.FinalNewline);
        Assert.Equal("a\nb\nc", Encoding.UTF8.GetString(noFinal.Encode(new[] { "a", "b", "c" })));

        var cp949 = GitText.Korean.GetBytes("검사 시작\n");
        var k = TextContent.Decode(cp949);
        Assert.True(k.IsKorean);
        Assert.Equal("검사 시작", k.Lines[0]);
        Assert.Equal(cp949, k.Encode(k.Lines));

        Assert.Equal(2, TextContent.CountMarkers(new[] { "<<<<<<< HEAD", "a", "=======", "b", ">>>>>>> side" }));
        Assert.Equal("side", GitRepo.MergeSourceName("Merge branch 'side'\n\n# Conflicts:"));
        Assert.Equal("origin/main", GitRepo.MergeSourceName("Merge remote-tracking branch 'origin/main' into feature/x"));
        Assert.Null(GitRepo.MergeSourceName("고침"));
    }

    private static async Task<TestRepo> ConflictRepoAsync()
    {
        var t = await TestRepo.CreateAsync(withCommit: false);
        static string Plc(string port, string timeout, string name)
            => $"class Plc\n{{\n    int Port = {port};\n\n    int Timeout = {timeout};\n\n    string Name = \"{name}\";\n}}\n";
        t.WriteFile("Plc.cs", Plc("502", "1000", "PLC"));
        await t.CommitAll("처음");
        await t.Sh("checkout", "-q", "-b", "side");
        t.WriteFile("Plc.cs", Plc("5020", "1000", "PLC-2"));
        await t.CommitAll("side 고침");
        await t.Sh("checkout", "-q", "main");
        t.WriteFile("Plc.cs", Plc("502", "3000", "PLC-1"));
        await t.CommitAll("main 고침");
        return t;
    }

    [Fact]
    public async Task Load_conflict_names_sides_and_save_result()
    {
        using var t = await ConflictRepoAsync();
        Assert.False((await t.Repo.MergeAsync("side", MergeMode.Default)).Ok);
        var s = await t.Repo.GetStatusAsync();
        var file = Assert.Single(s.Conflicted);

        var cf = await t.Repo.LoadConflictAsync(file);
        Assert.True(cf.CanMerge);
        Assert.Equal(1, cf.ConflictCount);   // Name 줄
        Assert.Equal(2, cf.AutoCount);       // Port(받는 쪽), Timeout(내 쪽)
        Assert.Equal("    string Name = \"PLC-1\";", cf.Ours!.Lines[6]);
        Assert.Equal(1, await t.Repo.CountConflictMarkersAsync(file.Path));

        var sides = await t.Repo.GetConflictSidesAsync(s);
        Assert.Equal(("main", "side"), (sides.Ours, sides.Theirs));

        // 자동으로 합칠 곳은 그대로, 충돌은 받는 쪽으로
        var lines = new List<string>();
        foreach (var c in cf.Chunks)
        {
            if (c.Kind is MergeChunkKind.Theirs or MergeChunkKind.Conflict) lines.AddRange(cf.Theirs!.Lines.Skip(c.TheirsStart).Take(c.TheirsCount));
            else lines.AddRange(cf.Ours.Lines.Skip(c.OursStart).Take(c.OursCount));
        }
        await t.Repo.SaveMergedAsync(file.Path, cf.Encode(lines), resolved: true);
        Assert.Equal("class Plc\n{\n    int Port = 5020;\n\n    int Timeout = 3000;\n\n    string Name = \"PLC-2\";\n}\n", t.ReadFile("Plc.cs"));
        s = await t.Repo.GetStatusAsync();
        Assert.Empty(s.Conflicted);
        Assert.Equal(0, await t.Repo.CountConflictMarkersAsync(file.Path));
        Assert.True((await t.Repo.ContinueAsync(RepoState.Merging)).Ok);
    }

    [Fact]
    public async Task Rebase_conflict_sides_are_named_by_role()
    {
        using var t = await ConflictRepoAsync();
        await t.Sh("checkout", "-q", "side");
        Assert.False((await t.Repo.RebaseAsync("main")).Ok);
        var s = await t.Repo.GetStatusAsync();
        Assert.Equal(RepoState.Rebasing, s.State);
        var sides = await t.Repo.GetConflictSidesAsync(s);
        Assert.Equal("main", sides.Ours);
        Assert.StartsWith("내 Commit ", sides.Theirs);
        Assert.Equal("side 고침", sides.TheirsRole);
        var cf = await t.Repo.LoadConflictAsync(Assert.Single(s.Conflicted));
        Assert.Equal("    int Timeout = 3000;", cf.Ours!.Lines[4]);   // 리베이스: ours = 이미 반영된 main
    }

    [Fact]
    public async Task Deleted_on_one_side_cannot_be_merged_line_by_line()
    {
        using var t = await ConflictRepoAsync();
        await t.Sh("rm", "-q", "Plc.cs");
        await t.CommitAll("main 에서 지움");
        Assert.False((await t.Repo.MergeAsync("side", MergeMode.Default)).Ok);
        var file = Assert.Single((await t.Repo.GetStatusAsync()).Conflicted);
        Assert.Equal(ConflictKind.DeletedByUs, file.Conflict);
        var cf = await t.Repo.LoadConflictAsync(file);
        Assert.Null(cf.Ours);
        Assert.NotNull(cf.Theirs);
        Assert.False(cf.CanMerge);
    }
}
