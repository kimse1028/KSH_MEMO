namespace KshMahjong.Core;

// 대국 하나 (동풍전 = 동4국까지, 반장전 = 남4국까지). 25,000점으로 시작
//  - 오라스가 끝났는데 30,000점 넘은 사람이 없으면 한 바람 더 (서든데스: 누가 30,000 넘으면 끝)
//  - 오라스 오야가 30,000점 넘는 1위로 나거나 텐파이면 거기서 끝
//  - 누가 0점 밑으로 내려가면 끝 (들통)
public sealed class Match
{
    // 지금 국이 시작될 때의 상태 (이어서 두기 저장용). 같은 상태면 같은 산이 나옴
    public sealed record State(int Seed, bool South, int[] Scores, int RoundIndex, int Honba, int Sticks, int Played);

    public const int StartScore = 25000, GoalScore = 30000;

    public int Seed { get; }
    public bool South { get; }                          // 반장전
    public int LastRound => South ? 7 : 3;
    public int[] Scores { get; private set; } = { StartScore, StartScore, StartScore, StartScore };
    public int RoundIndex { get; private set; }
    public int Honba { get; private set; }
    public int Sticks { get; private set; }
    public int Played { get; private set; }             // 지금까지 끝난 국 수
    public int FirstDealer { get; }                     // 동1국 오야 자리 (0 = 나)
    public bool Over { get; private set; }
    public Round Current { get; private set; }

    public Match(int seed, bool south)
    {
        Seed = seed;
        South = south;
        FirstDealer = new Random(seed ^ 0x5EA7).Next(4);
        Current = Deal();
    }

    public Match(State s)
    {
        Seed = s.Seed;
        South = s.South;
        FirstDealer = new Random(s.Seed ^ 0x5EA7).Next(4);
        Scores = (int[])s.Scores.Clone();
        RoundIndex = s.RoundIndex;
        Honba = s.Honba;
        Sticks = s.Sticks;
        Played = s.Played;
        Current = Deal();
    }

    // 이 국을 처음부터 다시 (같은 산)
    public void Redeal() => Current = Deal();

    public State Save() => new(Seed, South, (int[])Scores.Clone(), RoundIndex, Honba, Sticks, Played);

    private Round Deal() => new(unchecked(Seed * 7919 + Played * 104729 + 17), Scores, RoundIndex, LastRound, DealerSeat, Honba, Sticks);

    public int DealerSeat => (FirstDealer + RoundIndex) % 4;

    // 지금 국이 끝났을 때 다음으로. 대국이 끝났으면 false
    public bool Next()
    {
        var r = Current.Result ?? throw new InvalidOperationException("아직 안 끝난 국");
        Scores = (int[])Current.Scores.Clone();
        Sticks = Current.Sticks;
        Played++;
        int dealer = DealerSeat;
        bool draw = r.Kind is EndKind.Draw or EndKind.Abort;
        Honba = r.DealerStays || draw ? Honba + 1 : 0;

        bool last = RoundIndex >= LastRound, goal = Scores.Max() >= GoalScore;
        if (Scores.Min() < 0) Over = true;
        else if (last && goal)
            // 오야가 이어서 할 수 있어도 1위면 그만둠. 1위가 아니면 계속
            Over = !r.DealerStays || r.Kind != EndKind.Abort && Rank(dealer) == 0;
        if (!r.DealerStays)
        {
            RoundIndex++;
            if (RoundIndex > LastRound + 4) Over = true;
        }
        if (Over)
        {
            // 남은 리치봉은 1위에게
            if (Sticks > 0) Scores[Enumerable.Range(0, 4).First(s => Rank(s) == 0)] += Sticks * 1000;
            Sticks = 0;
            return false;
        }
        Current = Deal();
        return true;
    }

    // 0 = 1위. 같은 점수면 첫 오야에 가까운 자리가 위
    public int Rank(int seat)
    {
        int rank = 0;
        for (int q = 0; q < 4; q++)
            if (q != seat && (Scores[q] > Scores[seat] || Scores[q] == Scores[seat] && (q - FirstDealer + 4) % 4 < (seat - FirstDealer + 4) % 4)) rank++;
        return rank;
    }

    public static string RoundName(int index) => $"{Tiles.Name(Tiles.East + index / 4)}{index % 4 + 1}국";
}
