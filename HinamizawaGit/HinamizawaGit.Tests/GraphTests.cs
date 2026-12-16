using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class GraphTests
{
    private static CommitInfo C(string sha, params string[] parents) => new()
    {
        Sha = sha, Parents = parents, Author = "a", Email = "e", Time = DateTimeOffset.UnixEpoch, Subject = sha,
    };

    [Fact]
    public void Linear_history_stays_in_first_column()
    {
        var rows = GraphBuilder.Build(new[] { C("c", "b"), C("b", "a"), C("a") });
        Assert.All(rows, r => Assert.Equal(0, r.Column));
        Assert.False(rows[0].HasIncoming);
        Assert.True(rows[1].HasIncoming);
        Assert.DoesNotContain(rows[2].Edges, e => e.Part == EdgePart.Bottom);   // 뿌리는 아래로 안 나감
        Assert.All(rows, r => Assert.Equal(1, r.Width));
    }

    [Fact]
    public void Branch_and_merge_use_second_column_and_converge()
    {
        //   m (merge of b2 into a2)
        //   |\
        //   a2 b2
        //   |  b1
        //   | /
        //   a1
        var rows = GraphBuilder.Build(new[]
        {
            C("m", "a2", "b2"), C("a2", "a1"), C("b2", "b1"), C("b1", "a1"), C("a1"),
        });
        Assert.Equal(0, rows[0].Column);
        Assert.Equal(2, rows[0].Edges.Count(e => e.Part == EdgePart.Bottom));
        Assert.Contains(rows[0].Edges, e => e.Part == EdgePart.Bottom && e.From == 0 && e.To == 1);
        Assert.Equal(0, rows[1].Column);   // a2 는 첫 칸
        Assert.Equal(1, rows[2].Column);   // b2 는 둘째 칸
        Assert.Contains(rows[2].Edges, e => e.Part == EdgePart.Pass && e.From == 0);   // 첫 칸 선이 옆을 지나감
        // a1 에서 두 칸이 하나로 모임
        Assert.Equal(0, rows[4].Column);
        Assert.Contains(rows[4].Edges, e => e.Part == EdgePart.Top && e.From == 1 && e.To == 0);
        // 브랜치 선은 끝까지 같은 색
        int branchColor = rows[2].Color;
        Assert.Equal(branchColor, rows[3].Color);
        Assert.NotEqual(rows[0].Color, branchColor);
    }

    [Fact]
    public async Task Graph_from_real_log()
    {
        using var t = await TestRepo.CreateAsync();
        await t.Sh("checkout", "-b", "feature");
        t.WriteFile("f.txt", "f\n");
        await t.CommitAll("f1");
        await t.Sh("checkout", "main");
        t.WriteFile("m.txt", "m\n");
        await t.CommitAll("m1");
        await t.Sh("merge", "--no-ff", "-m", "병합", "feature");

        var log = await t.Repo.GetLogAsync(100);
        Assert.Equal(4, log.Count);
        var rows = GraphBuilder.Build(log);
        Assert.Equal(2, rows.Max(r => r.Width));
        Assert.True(log[0].IsMerge);
    }
}
