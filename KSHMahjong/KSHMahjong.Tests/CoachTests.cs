namespace KSHMahjong.Tests;

// 실시간 훈수: 답이 뻔한 자리에서 뻔한 답을 내는지, 같은 자리에선 늘 같은 답인지, 어떤 자리에서도 멈추지 않는지
public class CoachTests
{
    private static readonly int[] Even = { 25000, 25000, 25000, 25000 };

    // 컴퓨터 넷이 두는 판에서 자리 0 이 골라야 하는 자리들
    private static IEnumerable<(GameView View, Ask Ask)> Spots(int seed, Func<GameView, Ask, bool> want)
    {
        var bot = new Bot();
        var r = new Round(seed, Even, seed % 8, 7, seed % 4);
        foreach (var s in r.Play())
        {
            if (s is not Ask a) continue;
            var v = r.View(a.Seat);
            a.Answer = bot.Choose(v, a);
            if (a.Seat == 0 && want(v, a)) yield return (v, a);
        }
    }

    private static (GameView View, Ask Ask) First(Func<GameView, Ask, bool> want)
        => Enumerable.Range(1, 3000).SelectMany(seed => Spots(seed, want)).First();

    [Fact]
    public void WinningIsBetterThanPassing()
    {
        // 오라스가 아니면 쯔모·론은 늘 추천이어야 함
        foreach (var kind in new[] { ActKind.Tsumo, ActKind.Ron })
        {
            var (v, a) = First((v, a) => v.RoundIndex < 4 && a.Can(kind));
            Assert.Equal(kind, new Coach(v, a).Solve(stages: 2).Best.Act.Kind);
        }
    }

    [Fact]
    public void SameSeedGivesSameAnswer()
    {
        var (v, a) = First((v, a) => a.MyTurn && v.Turn >= 6);
        var x = new Coach(v, a, 7).Solve(stages: 1);
        var y = new Coach(v, a, 7).Solve(stages: 1);
        Assert.Equal(x.Choices.Select(c => (c.Act, c.WinRate, c.DealInRate)), y.Choices.Select(c => (c.Act, c.WinRate, c.DealInRate)));
    }

    // 확률은 확률답게: 0~1, 네 순위 합 1, 난 판 + 쏘인 판 + 남 쯔모 + 유국이 전체를 안 넘음 (남끼리 쏜 판이 나머지)
    [Fact]
    public void RatesAddUp()
    {
        foreach (var (v, a) in Enumerable.Range(1, 6).SelectMany(s => Spots(s, (v, a) => v.Turn % 5 == 2)))
        {
            var advice = new Coach(v, a).Solve(stages: 1);
            Assert.Equal(a.Acts.Count, advice.Choices.Count);
            Assert.Equal(0, advice.Best.Behind);
            Assert.Equal(1, advice.Choices.Sum(c => c.Share), 6);
            Assert.InRange(advice.Expert, advice.Best.Share, 1 + 1e-9);
            foreach (var c in advice.Choices)
            {
                Assert.InRange(c.WinRate + c.DealInRate + c.LoseToTsumoRate + c.DrawRate, 0, 1 + 1e-9);
                Assert.Equal(1, c.Rank.Sum(), 6);
                Assert.InRange(c.FirstRisk, 0, 1);
                Assert.InRange(c.Pick, 0, advice.Best.Pick);        // 고수가 제일 많이 고르는 것이 추천 (원래 v3.11: 끝까지 둬 본 점수로 정해서 Behind >= 0 을 봤음)
            }
        }
    }

    // 바로 나오는 추천(First)과 다 둬 본 뒤의 추천(Solve)은 순서까지 같아야 함 -> 보고 있는 동안 추천이 바뀌지 않음
    [Fact]
    public void TheFirstAnswerStays()
    {
        foreach (var (v, a) in Enumerable.Range(1, 4).SelectMany(s => Spots(s, (v, a) => v.Turn % 6 == 3)))
        {
            var coach = new Coach(v, a);
            Advice first = coach.First(), last = coach.Solve(stages: 2);
            Assert.False(first.Done);
            Assert.True(last.Done);
            Assert.Equal(first.Choices.Select(c => (c.Act, c.Pick)), last.Choices.Select(c => (c.Act, c.Pick)));
            Assert.All(first.Choices, c => Assert.Equal(0, c.Runs));
        }
    }

    // 리치 앞에서 현물 버리기는 바로 쏘일 확률 0 (다른 리치가 없을 때)
    [Fact]
    public void GenbutsuCannotDealIntoTheRiichi()
    {
        var (v, a) = First((v, a) => a.MyTurn && Enumerable.Range(1, 3).Count(q => v.Riichi[q]) == 1
            && v.Hand.Any(t => v.Rivers[Enumerable.Range(1, 3).First(q => v.Riichi[q])].Any(x => Tiles.Kind(x.Tile) == Tiles.Kind(t))));
        int seat = Enumerable.Range(1, 3).First(q => v.Riichi[q]);
        var coach = new Coach(v, a);
        foreach (int t in v.Hand.Where(t => v.Rivers[seat].Any(x => Tiles.Kind(x.Tile) == Tiles.Kind(t)))) Assert.Equal(0, coach.Danger(seat)!.Rate(Tiles.Kind(t)));
        Assert.Contains(coach.Solve(stages: 1).Choices, c => c.Act.IsDiscard && c.FirstRisk > 0);
    }

    // 치·퐁한 직후엔 못 버리는 패(쿠이카에)가 있음. 그 패가 제일 버리고 싶은 패여도 다른 패를 골라야 함
    // (여기서 버릴 패를 못 찾아 멈추던 것을 고침)
    [Fact]
    public void CallingWithSwapTilesNeverGetsStuck()
    {
        int asked = 0;
        foreach (var (v, a) in Enumerable.Range(1, 60).SelectMany(s => Spots(s, (v, a) => a.Can(ActKind.Chi) && v.Melds[0].Count >= 1)))
        {
            var advice = new Coach(v, a).Solve(stages: 1);
            Assert.All(advice.Choices, c => Assert.True(c.Runs > 0));
            asked++;
        }
        Assert.True(asked >= 5, $"치를 물은 자리가 {asked}번뿐");
    }

    // 한 사람에게 현물이어도 다른 사람에게는 쏘일 수 있음 -> 나머지에게는 어떤지 다 적혀 있어야 손패 밑의 위험 숫자와 말이 맞음
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SafeAgainstOneStillTellsAboutTheOthers(int riichis)
    {
        int told = 0;
        foreach (var (v, a) in Enumerable.Range(1, 3000).SelectMany(s => Spots(s, (v, a) => a.MyTurn && Enumerable.Range(1, 3).Count(q => v.Riichi[q]) == riichis)))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            var best = advice.Best;
            if (!best.Act.IsDiscard) continue;
            int kind = Tiles.Kind(best.Act.Tile);
            foreach (var other in advice.Choices.Skip(1).Where(c => c.Act.IsDiscard))
                foreach (var why in CoachExplain.For(coach, advice, other).Where(r => r.Title.EndsWith("현물")))
                {
                    double rest = 1;            // 글에 안 적힌 사람이 있으면 여기서 어긋남
                    foreach (int q in Enumerable.Range(1, 3).Where(q => v.Riichi[q] && !coach.Danger(q)!.IsSafe(kind)))
                    {
                        Assert.Contains($"{Explain.SeatName(q)}에게는 {Explain.Percent(coach.Danger(q)!.Rate(kind))}", why.Detail);
                        rest *= 1 - coach.Danger(q)!.Rate(kind);
                    }
                    if (best.Quiet.Rate >= 0.005) Assert.EndsWith($"리치 안 한 {Explain.SeatName(best.Quiet.Seat)}에게는 {Explain.Percent(best.Quiet.Rate)}", why.Detail);
                    Assert.InRange(1 - (1 - best.FirstRisk) / rest, best.Quiet.Rate - 1e-9, best.Quiet.Rate * 2 + 0.005);         // 리치 안 한 사람은 둘까지
                    if (why.Detail.Contains("에게는")) told++;
                }
            if (told >= 5) return;
        }
        Assert.Fail($"다른 사람 이야기까지 한 자리가 {told}번뿐");
    }

    // 추천이 더 비싼 까닭이 역이면 그 역 이름을 댐. 말한 역은 진짜로 추천 쪽에 뚜렷이 더 자주 붙어 있어야 함
    [Fact]
    public void NamesTheYakuThatMakesTheHandWorthMore()
    {
        int named = 0;
        foreach (var (v, a) in Enumerable.Range(200, 40).SelectMany(s => Spots(s, (v, a) => a.MyTurn && v.Closed && v.Turn is >= 3 and <= 7)))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            foreach (var other in advice.Choices.Skip(1).Take(5).Where(c => c.Act.IsDiscard && advice.Best.Act.IsDiscard))
                foreach (var why in CoachExplain.For(coach, advice, other).Where(r => r.Title.EndsWith("더 자주 붙음")))
                {
                    var yaku = advice.Best.Outlook.Yaku.Single(y => why.Title.StartsWith(Tiles.Particle(y.Name, "이", "가") + " "));
                    Assert.True(yaku.Rate - other.Outlook.Rate(yaku.Name) >= 0.15, why.Title);
                    Assert.True(advice.Best.WinPoints > other.WinPoints);
                    named++;
                }
            if (named >= 5) return;
        }
        Assert.Fail($"역을 이유로 댄 자리가 {named}번뿐");
    }

    // 상대 차례에 보여 주는 "텐파이까지 n장 · 받는 패": 안 운 손은 모양 그대로 센 것과 같아야 함
    // (3.10 까지는 돌아가는 길까지 섞여서 열 번에 한 번은 한 장 더 멀다고 나왔음)
    [Fact]
    public void StandingCountsTheHandAsItIs()
    {
        int closed = 0, called = 0, stuck = 0;
        foreach (var (v, _) in Enumerable.Range(1, 200).SelectMany(s => Spots(s, (_, a) => !a.MyTurn)))
        {
            var (shanten, kinds, tiles) = CoachExplain.Standing(v);
            var unseen = v.UnseenKinds();
            Assert.Equal(kinds.Sum(k => unseen[k]), tiles);
            Assert.All(kinds, k => Assert.True(unseen[k] > 0));
            var counts = Tiles.Counts(v.Hand);
            int melds = 4 - v.Melds[0].Count;
            int At() => melds == 4 ? Shanten.Of(counts) : Shanten.Normal(counts, melds);
            int shape = At();
            if (!v.Closed)
            {
                called++;
                if (shanten < 0) stuck++;
                else Assert.True(shanten >= shape);         // 역까지 있어야 하니 모양보다 가까울 수는 없음
                continue;
            }
            closed++;
            Assert.Equal(shape, shanten);
            for (int k = 0; k < Tiles.Kinds; k++)           // 받는 패를 하나씩 더해 봄: 가까워지는 것만 적혀 있어야 함
            {
                if (counts[k] == 4 || unseen[k] == 0) continue;
                counts[k]++;
                bool closer = At() < shape;
                counts[k]--;
                Assert.Equal(closer, kinds.Contains(k));
            }
        }
        Assert.True(closed >= 300 && called >= 40, $"안 운 손 {closed}, 운 손 {called} (역 없음 {stuck})");
    }

    // "텐파이가 멀어짐": 어느 패를 버렸을 때인지 제목에 있고, 장수가 손 모양과 맞아야 함
    [Fact]
    public void SaysWhichDiscardMovesAwayFromTenpai()
    {
        int told = 0;
        foreach (var (v, a) in Enumerable.Range(300, 40).SelectMany(s => Spots(s, (v, a) => a.MyTurn && v.Closed && v.Turn is >= 4 and <= 10)))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            if (!advice.Best.Act.IsDiscard) continue;
            int After(Act act)
            {
                var c = Tiles.Counts(v.Hand);
                c[Tiles.Kind(act.Tile)]--;
                return v.Melds[0].Count == 0 ? Shanten.Of(c) : Shanten.Normal(c, 4 - v.Melds[0].Count);
            }
            int near = After(advice.Best.Act);
            foreach (var other in advice.Choices.Skip(1).Where(c => c.Act.IsDiscard))
                foreach (var why in CoachExplain.For(coach, advice, other).Where(r => r.Title.Contains("텐파이가")))
                {
                    Assert.StartsWith(Explain.Drop(other.Act.Tile), why.Title);
                    Assert.True(After(other.Act) > near);
                    if (near == 0) Assert.EndsWith("풀림", why.Title);
                    else Assert.Contains($"{near}장이면 되는데 {After(other.Act)}장", why.Detail);
                    told++;
                }
            if (told >= 20) return;
        }
        Assert.Fail($"텐파이 이야기를 한 자리가 {told}번뿐");
    }

    // 판에 테두리로 짚어 주는 이유(OnTable)는 그 패가 정말 보이는 자리에 있어야 함
    [Fact]
    public void PointsOnlyAtTilesThatAreThere()
    {
        int pointed = 0;
        foreach (var (v, a) in Enumerable.Range(1, 3000).SelectMany(s => Spots(s, (v, a) => a.MyTurn && v.Riichi.Skip(1).Any(r => r))))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            var unseen = v.UnseenKinds();
            foreach (var other in advice.Choices.Skip(1).Where(c => c.Act.IsDiscard))
                foreach (var why in CoachExplain.For(coach, advice, other).Where(r => r.OnTable))
                {
                    Assert.NotEmpty(why.Tiles);
                    Assert.All(why.Tiles, t => Assert.True(unseen[Tiles.Kind(t)] < 4, why.Title));
                    pointed++;
                }
            if (pointed >= 30) return;
        }
        Assert.Fail($"판을 짚은 이유가 {pointed}번뿐");
    }

    // 리치할 수 있는 자리에서는 리치를 하는지 마는지부터, 무엇을 버리는지까지 한 문장으로 (v3.13, "리치 하지말고 XX해 / 리치 하고 X버려 이렇게 알려주는게 좋음")
    [Fact]
    public void SaysWhetherToRiichiFirst()
    {
        var (_, can) = First((v, a) => a.MyTurn && a.Can(ActKind.Riichi));
        var (_, not) = First((v, a) => a.MyTurn && !a.Can(ActKind.Riichi));
        Act riichi = new(ActKind.Riichi, 6), drop = new(ActKind.Discard, 6), other = new(ActKind.Discard, 23);
        Assert.Equal(("리치하고 7만 버리기", "리치하지 말고 7만 버리기", "7만 버리기"), (CoachExplain.Name(riichi, can), CoachExplain.Name(drop, can), CoachExplain.Name(drop, not)));
        Assert.Equal(("리치하고 7만", "리치 말고 6삭", "6삭"), (CoachExplain.Label(riichi, can), CoachExplain.Label(other, can), CoachExplain.Label(other, not)));
        // 고르는 자리마다: 버리는 것에는 꼭 붙고, 쯔모나 깡에는 안 붙음. 앞에 색을 내는 글(Lead)은 이름의 앞부분이어야 함
        foreach (var a in can.Acts)
        {
            string name = CoachExplain.Name(a, can), lead = CoachExplain.Lead(a, can);
            Assert.StartsWith(lead, name);
            Assert.Equal(a.IsDiscard, lead != "");
            Assert.Equal(a.Kind == ActKind.Riichi, name.StartsWith("리치하고 "));
        }
        Assert.All(not.Acts, a => Assert.DoesNotContain("리치", CoachExplain.Name(a, not) + CoachExplain.Label(a, not)));
        // "... 보다 나은 이유"
        Assert.Equal("리치 안 하는 것", CoachExplain.Against(drop, riichi, can));
        Assert.Equal("리치하는 것", CoachExplain.Against(riichi, drop, can));
        Assert.Equal("리치 말고 6삭 버리는 것", CoachExplain.Against(other, riichi, can));
        Assert.Equal("6삭", CoachExplain.Against(other, drop, not));
        // "... 나음"
        Assert.Equal("리치하는 게", CoachExplain.Better(drop, riichi));
        Assert.Equal("리치 안 하는 게", CoachExplain.Better(riichi, drop));
        Assert.Equal("리치하고 7만이", CoachExplain.Better(other, riichi));
        Assert.Equal("리치 말고 6삭이", CoachExplain.Better(riichi, other));
        Assert.Equal("6삭이", CoachExplain.Better(drop, other));
    }

    // 이유 글: 어떤 자리에서도 한 줄 이상, 세 줄 이하, 빈 자리({0} 같은 것)나 NaN 이 안 남음
    [Fact]
    public void ReasonsAreAlwaysReadable()
    {
        foreach (var (v, a) in Enumerable.Range(100, 14).SelectMany(s => Spots(s, (v, a) => !a.MyTurn || v.Turn % 4 == 1)))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            foreach (var other in advice.Choices.Skip(1).Take(4))
            {
                var why = CoachExplain.For(coach, advice, other);
                Assert.InRange(why.Count, 1, 3);
                Assert.All(why, r =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(r.Title));
                    Assert.DoesNotContain("NaN", r.Title + r.Detail);
                    Assert.DoesNotContain("{", r.Title + r.Detail);
                });
                Assert.Equal(why.Count, why.Select(r => r.Title).Distinct().Count());
            }
        }
    }
}
