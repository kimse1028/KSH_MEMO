namespace KshMahjong.Core;

// 선택 하나를 끝까지 여러 번 둬 본 결과
public sealed record Choice(Act Act, int Runs)
{
    public double WinRate { get; init; }            // 이 국에서 내가 날 확률
    public double DealInRate { get; init; }         // 내가 쏘일 확률
    public double LoseToTsumoRate { get; init; }    // 남이 쯔모해서 나도 내는 확률
    public double DrawRate { get; init; }           // 유국
    public double Points { get; init; }             // 이 국 평균 점수 이동
    public double WinPoints { get; init; }          // 났을 때 평균 점수
    public double RiichiRate { get; init; }
    public double FirstRisk { get; init; }          // 지금 버리는 패가 바로 쏘일 확률
    public IReadOnlyList<double> Rank { get; init; } = Array.Empty<double>();   // 마지막에 1~4위로 끝날 확률
    public double Value { get; init; }              // 순위까지 친 점수 (이걸로 줄 세움)
    public double Behind { get; init; }             // 제일 좋은 선택보다 모자란 만큼 (0 이상)
    public double Error { get; init; }              // Behind 의 오차 (표준오차)
    public double AverageRank => Rank.Count == 4 ? Rank[0] + 2 * Rank[1] + 3 * Rank[2] + 4 * Rank[3] : 0;
}

public sealed record Advice(IReadOnlyList<Choice> Choices, bool Done)
{
    public Choice Best => Choices[0];
    public Choice? Of(Act act) => Choices.FirstOrDefault(c => c.Act == act);

    // 이만큼 차이는 같은 답으로 침 (오차 안이거나, 한 판 점수로 티가 안 나는 정도)
    //  Far: 적게 둬 봐서 오차가 큰 선택까지 "비슷함" 이 되지 않게 막는 한도
    public const double Close = 90, Far = 150;
    public bool IsGood(Choice c) => c == Best || c.Behind <= Math.Clamp(1.3 * c.Error, Close, Far);
    // 멈춰서 짚어 줄 만큼 뚜렷하게 아쉬운 선택
    public bool IsMiss(Choice c) => !IsGood(c) && c.Behind >= Math.Max(200, 2 * c.Error);
}

// 실시간 훈수: 할 수 있는 선택마다 "안 보이는 패를 그럴듯하게 정하고 끝까지 두기" 를 수백 번 되풀이해 평균을 냄
//  - 모든 선택을 같은 세계(같은 산, 같은 상대 손)에서 비교 -> 적은 횟수로도 차이가 보임
//  - 단계마다 뚜렷하게 뒤진 선택은 그만 돌리고, 비슷한 것끼리 더 돌림
//  - 순위까지 봄: 국이 끝난 점수로 마지막 순위 확률을 어림해서 점수에 더함 (Ranking)
public sealed class Coach
{
    private static readonly int[] Stages = { 200, 640, 1600 };

    private sealed class Worker
    {
        public readonly World World = new();
        public readonly Rollout Rollout = new();
    }

    private readonly GameView _view;
    private readonly Player[] _seats = { new(), new(), new(), new() };
    private readonly Board _board = new();
    private readonly int[] _unseen;
    private readonly int _reds, _from, _seed;
    private readonly DangerMap?[] _danger = new DangerMap?[4];
    private readonly IReadOnlyList<(DangerMap.Threat, int[])>?[] _threats = new IReadOnlyList<(DangerMap.Threat, int[])>?[4];
    private readonly double[] _totals = new double[4];
    private readonly int[] _turns = new int[4];
    private readonly int[] _order = new int[4];
    private readonly double _scale;
    private readonly List<Act> _acts;
    private readonly Act _habit;            // 컴퓨터 상대라면 고를 것 (패 효율·수비 기본기)

    public GameView View => _view;
    // 리치한 사람마다 위험 지도 (이유 글에 씀)
    public DangerMap? Danger(int seat) => _danger[seat];

    // seed: 같으면 늘 같은 답
    public Coach(GameView view, Ask ask, int seed = 1)
    {
        _view = view;
        _seed = seed;
        _from = ask.From < 0 ? -1 : (ask.From - ask.Seat + 4) % 4;
        Bot.Load(view, _seats, _board);
        if (view.Hand.Count % 3 == 1) new Policy().Settle(_seats[0], _board);
        _unseen = view.UnseenKinds();
        for (int s = 0; s < 3; s++) if (!view.Hand.Contains(34 + s) && !view.Visible.Contains(34 + s) && _unseen[Tiles.Kind(34 + s)] > 0) _reds |= 1 << s;
        for (int q = 0; q < 4; q++)
        {
            _turns[q] = view.Rivers[q].Count;
            // 같은 점수면 동1국 오야에 가까운 자리가 위
            _order[q] = (view.WindOf(q) - Tiles.East + view.RoundIndex) % 4;
            if (q == 0 || !view.Riichi[q]) continue;
            var map = new DangerMap(view, q);
            _danger[q] = map;
            _threats[q] = map.All;
            _totals[q] = map.Total;
        }
        // 넘기기에도 버려진 패를 적어 둠 (넘기면 이번 순 후리텐)
        _acts = ask.Acts.Select(a => a.Kind == ActKind.Pass ? a with { Tile = ask.Tile } : a).ToList();
        _scale = Scale(view.LastRound);
        _habit = new Bot().Choose(view, ask);
    }

    // 처음(모두 25,000점)일 때 점수 1점이 순위 가치로 얼마인지 -> 값을 "점수" 단위로 되돌리는 비율
    private static double Scale(int lastRound)
    {
        Span<double> s = stackalloc double[4] { 26000, 25000, 25000, 25000 }, rank = stackalloc double[4];
        Span<int> order = stackalloc int[4] { 0, 1, 2, 3 };
        Ranking.Chances(s, order, lastRound, rank);
        double up = Ranking.Value(rank);
        s[0] = 24000;
        Ranking.Chances(s, order, lastRound, rank);
        return 1000 / (1 + (up - Ranking.Value(rank)) / 2);
    }

    private sealed class Tally
    {
        public required Act Act;
        public int Runs, Wins, Deals, Tsumos, Draws, Riichis, Hidden;     // Hidden: 리치 안 한 사람에게 바로 쏘임
        public double Points, WinPoints, Value;
        public readonly double[] Rank = new double[4];
        public readonly float[] Each = new float[Stages[^1]];
        public bool Alive = true;
    }

    public Advice Solve(Action<Advice>? progress = null, CancellationToken cancel = default, int stages = 3)
    {
        var all = _acts.Select(a => new Tally { Act = a }).ToArray();
        int done = 0;
        Advice advice = null!;
        for (int stage = 0; stage < stages; stage++)
        {
            var live = all.Where(t => t.Alive).ToArray();
            Play(live, done, Stages[stage], cancel);
            done = Stages[stage];
            advice = Sum(all, done, stage == stages - 1);
            if (live.Length == 1 || stage == stages - 1) break;
            cancel.ThrowIfCancellationRequested();
            progress?.Invoke(advice);
            // 뒤진 선택은 그만: 오차 세 배 밖이면. 화면에 보이는 다섯은 끝까지 둬 봐야 "비슷함" 과 "아쉬움" 이 갈림
            int keep = stage == 0 ? 8 : 5;
            // (추천은 늘 맨 앞이라 안 빠짐)
            for (int i = keep; i < advice.Choices.Count; i++) all.First(t => t.Act == Back(advice.Choices[i].Act)).Alive = false;
            for (int i = 2; i < Math.Min(keep, advice.Choices.Count); i++)
                if (advice.Choices[i].Behind > 3 * advice.Choices[i].Error + 60) all.First(t => t.Act == Back(advice.Choices[i].Act)).Alive = false;
        }
        return advice with { Done = true };
    }

    // 점검용: 뽑은 세계에서 상대 손 샹텐 평균 [q], 텐파이 비율 [q + 4], 이샹텐 이하 비율 [q + 8]
    internal double[] SampleForLab(int runs)
    {
        var w = new World();
        var r = new double[12];
        for (int n = 0; n < runs; n++)
        {
            w.Deal(new Random(n), _seats, _board, _unseen, _reds, _threats, _totals, _turns);
            for (int q = 1; q < 4; q++)
            {
                int s = w.Seats[q].Riichi ? 0 : Shanten.Of(w.Seats[q].C);
                r[q] += s / (double)runs;
                if (s <= 0) r[q + 4] += 1.0 / runs;
                if (s <= 1) r[q + 8] += 1.0 / runs;
            }
        }
        return r;
    }

    // 리치한 사람은 위험 지도로 정확히, 안 리치한 사람은 둬 본 비율로
    private double FirstRisk(int kind, double hidden)
    {
        double safe = 1 - hidden;
        for (int q = 1; q < 4; q++) if (_danger[q] is { } map) safe *= 1 - map.Rate(kind);
        return 1 - safe;
    }

    private Act Back(Act a) => a.Kind == ActKind.Pass ? _acts.First(x => x.Kind == ActKind.Pass) : a;

    private void Play(Tally[] live, int from, int to, CancellationToken cancel)
    {
        int threads = Math.Clamp(Environment.ProcessorCount - 1, 1, 12);        // 한 칸은 화면 몫
        var gate = new object();
        Parallel.For(from, to, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancel }, () => (new Worker(), live.Select(t => new Tally { Act = t.Act }).ToArray()),
            (n, _, local) =>
            {
                var (w, sums) = local;
                w.World.Deal(new Random(unchecked(_seed * 1000003 + n * 7)), _seats, _board, _unseen, _reds, _threats, _totals, _turns);
                Span<double> score = stackalloc double[4], rank = stackalloc double[4];
                for (int i = 0; i < live.Length; i++)
                {
                    var o = w.Rollout.Run(w.World, _board, live[i].Act, _from, _view.Honba, _view.DoraIndicators.Count);
                    var t = sums[i];
                    double value = Judge(o, live[i].Act, score, rank);
                    live[i].Each[n] = (float)value;
                    t.Runs++;
                    t.Value += value;
                    t.Points += o.D0;
                    for (int r = 0; r < 4; r++) t.Rank[r] += rank[r];
                    if (o.Winner == 0) { t.Wins++; t.WinPoints += o.Points; }
                    else if (o.Winner > 0 && o.Loser == 0) t.Deals++;
                    else if (o.Winner > 0 && o.Loser < 0) t.Tsumos++;
                    else if (o.Winner < 0) t.Draws++;
                    if (o.Riichi) t.Riichis++;
                    if (o.AtOnce > 0 && !_view.Riichi[o.AtOnce]) t.Hidden++;
                }
                return local;
            },
            local =>
            {
                lock (gate)
                    for (int i = 0; i < live.Length; i++)
                    {
                        Tally a = live[i], b = local.Item2[i];
                        a.Runs += b.Runs; a.Wins += b.Wins; a.Deals += b.Deals; a.Tsumos += b.Tsumos; a.Draws += b.Draws; a.Riichis += b.Riichis; a.Hidden += b.Hidden;
                        a.Points += b.Points; a.WinPoints += b.WinPoints; a.Value += b.Value;
                        for (int r = 0; r < 4; r++) a.Rank[r] += b.Rank[r];
                    }
            });
    }

    // 이 결과의 값 = (점수 + 순위 가치) 를 점수 단위로
    private double Judge(in Rollout.Outcome o, in Act act, Span<double> score, Span<double> rank)
    {
        score[0] = _view.Scores[0] + o.D0;
        score[1] = _view.Scores[1] + o.D1;
        score[2] = _view.Scores[2] + o.D2;
        score[3] = _view.Scores[3] + o.D3;
        int dealer = _view.DealerSeat;
        bool draw = o.Winner < 0;
        bool stays = draw ? act.Kind == ActKind.NineKinds || dealer == 0 && o.Ready || dealer != 0 && (dealer == 1 ? o.D1 : dealer == 2 ? o.D2 : o.D3) > 0 : o.Winner == dealer;
        double top = Math.Max(Math.Max(score[0], score[1]), Math.Max(score[2], score[3])), low = Math.Min(Math.Min(score[0], score[1]), Math.Min(score[2], score[3]));
        double left = _view.LastRound - _view.RoundIndex + (stays ? 1 : 0);
        if (low < 0) left = 0;
        else if (_view.RoundIndex >= _view.LastRound)
        {
            bool goal = top >= Match.GoalScore;
            left = goal && (!stays || score[dealer] == top) ? 0 : 1;
        }
        Ranking.Chances(score, _order, left, rank);
        return (o.D0 / 1000.0 + Ranking.Value(rank)) * _scale;
    }

    private Advice Sum(Tally[] all, int runs, bool done)
    {
        var best = all.Where(t => t.Alive).OrderByDescending(t => t.Value / t.Runs).First();
        // 오차만큼 우연히 앞서 보이는 선택을 매번 따라가면 조금씩 손해가 쌓임 -> 뚜렷이 앞설 때만 기본기를 뒤집음
        //  상대의 진짜 손패를 놓고 다시 둬 본 845 자리: 버리기끼리는 1.5배면 계산 +264 인데 실제 -17 (3배부터 남음, +184),
        //  울기·넘기기·리치 여부는 2배면 실제로도 뚜렷이 이득 (+400 ~ +1,400) -> 버리기끼리만 더 엄하게
        //  이 기준을 정한 뒤 새로 둔 570 자리에서 다시 잼: 뒤집은 33번의 실제 평균 +450 (오차 113), 79% 가 더 나음
        //  (넘기기는 _acts 안에서 버려진 패를 적어 두므로 종류로만 견줌)
        if (all.FirstOrDefault(t => t.Alive && (t.Act == _habit || t.Act.Kind == ActKind.Pass && _habit.Kind == ActKind.Pass)) is { } habit && habit != best)
        {
            var (ahead, noise) = Gap(best, habit);
            bool swap = best.Act.Kind == ActKind.Discard && habit.Act.Kind == ActKind.Discard;
            if (ahead < (swap ? Math.Max(150, 3 * noise) : Math.Max(Advice.Close, 2 * noise))) best = habit;
        }
        var list = new List<Choice>();
        foreach (var t in all)
        {
            var (mean, error) = Gap(best, t);
            double n = t.Runs;
            list.Add(new Choice(t.Act.Kind == ActKind.Pass ? new Act(ActKind.Pass) : t.Act, t.Runs)
            {
                WinRate = t.Wins / n, DealInRate = t.Deals / n, LoseToTsumoRate = t.Tsumos / n, DrawRate = t.Draws / n,
                Points = t.Points / n, WinPoints = t.Wins == 0 ? 0 : t.WinPoints / t.Wins, RiichiRate = t.Riichis / n, FirstRisk = t.Act.IsDiscard ? FirstRisk(Tiles.Kind(t.Act.Tile), t.Hidden / n) : 0,
                Rank = t.Rank.Select(r => r / n).ToArray(), Value = t.Value / n,
                Behind = t == best ? 0 : Math.Max(0, mean), Error = error,
            });
        }
        return new Advice(list.OrderBy(c => c.Act == (best.Act.Kind == ActKind.Pass ? new Act(ActKind.Pass) : best.Act) ? -1 : c.Behind).ThenByDescending(c => c.Value).ToList(), done);
    }

    // 같은 세계끼리 뺀 차이의 평균과 오차
    private static (double Mean, double Error) Gap(Tally best, Tally t)
    {
        double sum = 0, square = 0;
        for (int i = 0; i < t.Runs; i++)
        {
            double d = best.Each[i] - t.Each[i];
            sum += d;
            square += d * d;
        }
        double mean = sum / t.Runs;
        return (mean, Math.Sqrt(Math.Max(0, square / t.Runs - mean * mean) / Math.Max(1, t.Runs - 1)));
    }
}
