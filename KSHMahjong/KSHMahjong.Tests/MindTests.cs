using System.Collections.Concurrent;

namespace KSHMahjong.Tests;

// 강한 AI 의 판단(Mind)과 거기 넣는 숫자(Sight)
//  두는 법(Policy)이나 Sight 를 고치면 신경망이 보는 것도 달라짐 -> MostlyAgreesWithC3 이 떨어지면 다시 가르쳐야 함
public class MindTests
{
    // Games/c3.bin: 본뜬 AI(c3) 넷이 둔 반장전. 씨앗과 고른 것만 적혀 있어서, 규칙대로 다시 두면 자리마다 c3 의 답이 나옴
    //  가르칠 때 안 쓴 판 (씨앗 900001 부터)
    private static List<(GameView View, Ask Ask, Act Answer)> Taped()
    {
        using var r = new BinaryReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Games", "c3.bin")));
        Assert.Equal("KMG1"u8.ToArray(), r.ReadBytes(4));
        var all = new List<(GameView, Ask, Act)>();
        for (int games = r.ReadInt32(); games > 0; games--)
        {
            var match = new Match(r.ReadInt32(), south: true);
            int left = r.ReadInt32();
            do
                foreach (var s in match.Current.Play())
                {
                    if (s is not Ask a) continue;
                    a.Answer = Act.From(r.ReadInt32());
                    left--;
                    Assert.Contains(a.Answer.Value, a.Acts);            // 규칙이 바뀌면 여기서 어긋남
                    all.Add((match.Current.View(a.Seat), a, a.Answer.Value));
                }
            while (match.Next());
            Assert.Equal(0, left);
        }
        return all;
    }

    // 본뜬 AI 와 같은 것을 고르는지. 못 본 판에서 잰 값은 README "고수의 판단" 에
    [Theory]
    [InlineData(1, 2, 0.92)]
    [InlineData(6, 5, 0.9)]
    public void MostlyAgreesWithC3(int looks, int every, double least)
    {
        var spots = Taped().Where(s => s.Ask.Acts.Count > 1).Where((_, i) => i % every == 0).ToList();
        int same = 0;
        Parallel.ForEach(spots, s =>
        {
            if (Mind.Shared.Choose(s.View, s.Ask, looks) == s.Answer) Interlocked.Increment(ref same);
        });
        Assert.True(spots.Count > 100, $"자리가 {spots.Count}개뿐");
        Assert.True(same >= spots.Count * least, $"{spots.Count}자리 중 {same}번 같음 ({100.0 * same / spots.Count:0.0}%)");
    }

    // 확률은 확률답게: 선택마다 하나씩, 0 ~ 1, 합 1. 같은 자리에서는 늘 같은 값
    [Fact]
    public void ChancesAddUp()
    {
        Parallel.ForEach(Taped().Where((_, i) => i % 23 == 0), s =>
        {
            var chance = Mind.Shared.Chances(s.View, s.Ask, looks: 2);
            Assert.Equal(s.Ask.Acts.Count, chance.Length);
            Assert.All(chance, c => Assert.InRange(c, 0, 1 + 1e-9));
            Assert.Equal(1, chance.Sum(), 6);
            Assert.Equal(chance, Mind.Shared.Chances(s.View, s.Ask, looks: 2));
        });
    }

    // 두 패로 똑같이 갈리는 리치는 합쳐서 견줌. 나머지 선택은 그대로
    [Fact]
    public void RiichiIsWeighedAsOneChoice()
    {
        var acts = new[] { new Act(ActKind.Discard, 0), new Act(ActKind.Discard, 1), new Act(ActKind.Riichi, 0), new Act(ActKind.Riichi, 1) };
        Assert.Equal(new[] { 0.4, 0.1, 0.5, 0.25 }, Mind.Weigh(acts, new[] { 0.4, 0.1, 1 / 3.0, 1 / 6.0 }).Select(x => Math.Round(x, 9)));
        Assert.Equal(new[] { 0.4, 0.1, 0.5 }, Mind.Weigh(acts[..3], new[] { 0.4, 0.1, 0.5 }));
    }

    // 만·통·삭 자리를 바꿔서 보면 (Suits) 답도 같이 바뀌어 돌아와야 함: 바뀐 판을 그대로 본 것과 같은 값
    [Fact]
    public void SwappedSuitsComeBackInPlace()
    {
        int[] suits = { 1, 2, 0 };
        int From(int k) => k < 27 ? suits[k / 9] * 9 + k % 9 : k < 34 ? k : 34 + suits[k - 34];
        foreach (var s in Taped().Where((_, i) => i % 301 == 7))
        {
            var sight = new Sight();
            sight.Look(s.View, s.Ask);
            var moved = new float[sight.Planes.Length];
            for (int p = 0; p < Sight.PlaneCount; p++) for (int k = 0; k < 34; k++) moved[p * 34 + k] = sight.Planes[p * 34 + From(k)];
            var plain = Mind.Shared.Run(moved, sight.Whole);
            var back = Mind.Shared.Run(sight.Planes, sight.Whole, suits);
            for (int i = 0; i < Mind.Slots; i++) Assert.Equal(plain[i], back[i < 37 ? From(i) : i], 3);
        }
    }

    // 숫자판: 앞에 본 자리의 찌꺼기가 안 남고, 신경망이 배운 크기 안의 값만 나옴
    [Fact]
    public void SightStartsCleanEveryTime()
    {
        var used = new Sight();
        foreach (var s in Taped().Where((_, i) => i % 7 == 0))
        {
            var clean = new Sight();
            used.Look(s.View, s.Ask);
            clean.Look(s.View, s.Ask);
            Assert.Equal(clean.Planes, used.Planes);
            Assert.Equal(clean.Whole, used.Whole);
            Assert.All(clean.Planes, x => Assert.InRange(x, -1f, 3f));
            Assert.All(clean.Whole, x => Assert.InRange(x, -1.5f, 6f));
        }
    }

    // 앱 안 대국의 "고수" 는 끝까지 규칙대로 둠 (못 하는 것을 고르면 Round 가 예외를 냄)
    [Fact]
    public void PlaysAWholeRound()
    {
        var kinds = new ConcurrentDictionary<ActKind, int>();
        Parallel.For(0, 4, seed =>
        {
            var r = new Round(seed + 40, new[] { 31000, 24000, 18000, 27000 }, seed + 3, 7, seed % 4);
            foreach (var s in r.Play())
            {
                if (s is not Ask a) continue;
                a.Answer = Mind.Shared.Choose(r.View(a.Seat), a);
                Assert.Contains(a.Answer.Value, a.Acts);
                kinds.AddOrUpdate(a.Answer.Value.Kind, 1, (_, n) => n + 1);
            }
            Assert.NotNull(r.Result);
        });
        Assert.True(kinds[ActKind.Discard] > 60);
    }
}
