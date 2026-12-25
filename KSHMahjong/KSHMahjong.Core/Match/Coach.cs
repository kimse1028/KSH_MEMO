namespace KshMahjong.Core;

// 선택 하나를 끝까지 여러 번 둬 본 결과
//  v3.12: 줄 세우기와 추천은 Pick (강한 AI 의 판단), 나머지 숫자는 그 까닭을 보여 주는 몫
public sealed record Choice(Act Act, int Runs)
{
    public double Pick { get; init; }               // 고수라면 이걸 고를 확률 (Mind). 리치는 제일 나은 패에 "리치를 걸 확률" 을 다 줌 (Mind.Weigh)
    public double Share { get; init; }              // 같은 확률인데 리치도 패마다 나눈 것. 선택끼리 다 더하면 1
    public double WinRate { get; init; }            // 이 국에서 내가 날 확률
    public double DealInRate { get; init; }         // 내가 쏘일 확률
    public double LoseToTsumoRate { get; init; }    // 남이 쯔모해서 나도 내는 확률
    public double DrawRate { get; init; }           // 유국
    public double Points { get; init; }             // 이 국 평균 점수 이동
    public double WinPoints { get; init; }          // 났을 때 평균 점수
    public double RiichiRate { get; init; }
    public double FirstRisk { get; init; }          // 지금 버리는 패가 바로 쏘일 확률
    public (int Seat, double Rate) Quiet { get; init; }         // 그 가운데 리치 안 한 사람: 제일 잘 쏘이는 자리와 그 확률
    public IReadOnlyList<double> Rank { get; init; } = Array.Empty<double>();   // 마지막에 1~4위로 끝날 확률
    public double Value { get; init; }              // 순위까지 친 점수 (원래 v3.11: 이걸로 줄 세움)
    public double Behind { get; init; }             // 끝까지 둬 봤을 때 추천보다 모자란 점수. 추천 쪽이 모자라게 나오면 0 보다 작음 (원래 v3.11: 추천을 이걸로 정해서 늘 0 이상)
    public double Error { get; init; }              // Behind 의 오차 (표준오차)
    public Outlook Outlook { get; init; } = Outlook.None;       // 이걸 고르면 어떤 역으로 나게 되는지
    public double AverageRank => Rank.Count == 4 ? Rank[0] + 2 * Rank[1] + 3 * Rank[2] + 4 * Rank[3] : 0;
}

public sealed record Advice(IReadOnlyList<Choice> Choices, bool Done)
{
    public Choice Best => Choices[0];
    public Choice? Of(Act act) => Choices.FirstOrDefault(c => c.Act == act);

    // 고를 확률이 추천의 몇 분의 1 인지로 가름 (v3.12)
    //  AI 가 매긴 비율대로 고르는 상위권이라면: 3분의 1 안에서 89%, 12분의 1 밖은 3%. 원래 훈수(v3.11)를 이 잣대로 재면 12분의 1 밖이 14%
    //  원래(v3.11): 끝까지 둬 본 점수 차이로. 90 ~ 150점 안이면 비슷함, 200점과 오차 두 배를 넘으면 아쉬움
    public const double Near = 3, Wrong = 12;
    public bool IsGood(Choice c) => c == Best || c.Pick * Near >= Best.Pick;
    // 멈춰서 짚어 줄 만큼 뚜렷하게 아쉬운 선택
    public bool IsMiss(Choice c) => c.Pick * Wrong < Best.Pick;
    // 얼마나 아쉬운지 (아까운 선택을 줄 세울 때). 0 = 추천만큼, 클수록 고수가 안 고르는 것
    public double Far(Choice c) => Math.Log(Math.Max(1e-12, Best.Pick) / Math.Max(1e-12, c.Pick));
    // 고수가 이 자리에서 추천이나 비슷한 것을 고를 확률. 여러 자리를 더하면 "고수라면 몇 번"
    public double Expert => Choices.Where(IsGood).Sum(c => c.Share);
}

// 실시간 훈수. 무엇을 고를지는 강한 AI(Mind)가 바로 답하고 (First), 화료·쏘임·점수·노릴 역은 끝까지 둬 봐서 채움 (Solve)
//  - 할 수 있는 선택마다 "안 보이는 패를 그럴듯하게 정하고 끝까지 두기" 를 수백 번 되풀이해 평균을 냄
//  - 모든 선택을 같은 세계(같은 산, 같은 상대 손)에서 비교 -> 적은 횟수로도 차이가 보임
//  - 고수가 잘 안 고르는 선택은 조금만, 화면에 보이는 것은 끝까지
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
    // 고수라면 고를 확률 (_acts 와 같은 순서). 처음 쓸 때 셈
    //  원래(v3.11): 컴퓨터 상대(Bot)가 고를 것을 추천으로 두고, 끝까지 둬 봐서 뚜렷이 나은 것이 있을 때만 뒤집었음.
    //  강한 AI 와 같은 320 자리에서 재 보니 같은 것을 고른 비율이 62% 뿐이었고, 특히 초반에 외톨이 자패를 두고 가운데 패를 버리라는 일이 잦았음
    private readonly Lazy<(double[] Pick, double[] Share)> _chances;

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
        _chances = new(() => { var share = Mind.Shared.Chances(view, ask); return (Mind.Weigh(ask.Acts, share), share); });
    }

    // 신경망을 미리 읽어 둠 (12MB, 0.2초쯤). 대국이나 같이 보기를 켤 때 불러 두면 첫 추천도 바로 나옴
    public static void WarmUp() => Mind.Shared.Run(new float[Sight.PlaneCount * 34], new float[Sight.WholeCount]);

    // 상대 차례: 고를 것은 없고 지금 손(13장)이 어떤 역으로 갈지만 봄
    public static Outlook Look(GameView view, int seed = 1, int runs = 1000, CancellationToken cancel = default)
    {
        if (view.Hand.Count % 3 != 1) throw new ArgumentException("내 차례에는 Solve");
        // 마지막에 버린 사람 다음부터 뽑음 (아무도 안 버렸으면 오야부터)
        int last = view.DealerSeat + 3, order = 0;
        for (int q = 0; q < 4; q++) foreach (var t in view.Rivers[q]) if (t.Order > order) (order, last) = (t.Order, q);
        var coach = new Coach(view, new Ask(0, new[] { new Act(ActKind.Pass) }, -1, last % 4), seed);
        var tally = new Tally { Act = new Act(ActKind.Pass), Each = new float[runs * 3] };
        coach.Play(new[] { tally }, 0, runs, cancel);
        // 잘 안 나는 손은 난 횟수가 적어서 역 비율이 흔들림 -> 150번쯤 날 때까지 더 둬 봄 (세 배까지만)
        int more = Math.Min(runs * 3, runs * 150 / Math.Max(1, tally.Wins));
        if (tally.Wins > 0 && more > runs) coach.Play(new[] { tally }, runs, more, cancel);
        return coach.OutlookOf(tally);
    }

    private Outlook OutlookOf(Tally t) => YakuBits.Outlook(t.Yaku, t.Wins, t.Runs) with { Fixed = Fixed(t.Act).Distinct().ToArray() };

    // 이걸 고르고 나면 이미 붙어 있는 역. 나머지는 몇 번을 둬 봐도 다 붙었을 뿐, 앞으로 달라질 수 있음
    private IEnumerable<string> Fixed(Act act)
    {
        if (_view.Riichi[0] || act.Kind == ActKind.Riichi) yield return YakuBits.Riichi;
        var kinds = _view.Melds[0].Where(m => !m.Run).Select(m => m.Kind);
        if (act.Kind == ActKind.Pon || act.IsKan) kinds = kinds.Append(Tiles.Kind(act.Tile));
        foreach (int k in kinds) if (k >= Tiles.East && _board.Valued(k, _seats[0].Wind)) yield return YakuBits.Honor(k);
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
        public double Pick, Share;
        public int Runs, Wins, Deals, Tsumos, Draws, Riichis;
        public readonly int[] Hidden = new int[4];                        // 자리마다: 리치 안 했는데 첫 버림패로 바로 쏘임
        public double Points, WinPoints, Value;
        public readonly double[] Rank = new double[4];
        public float[] Each = new float[Stages[^1]];
        public readonly int[] Yaku = new int[YakuBits.Count];
        public bool Alive = true;
    }

    // 추천만 바로 (v3.12): 고를 확률만 있고, 끝까지 둬 봐야 아는 숫자는 아직 비어 있음 (Runs 0, Done 아님). Solve 가 끝나도 순서는 그대로
    public Advice First() => new(_acts.Select((a, i) => new Choice(Plain(a), 0) { Pick = _chances.Value.Pick[i], Share = _chances.Value.Share[i] }).OrderByDescending(c => c.Pick).ToList(), false);

    private static Act Plain(Act a) => a.Kind == ActKind.Pass ? new Act(ActKind.Pass) : a;

    public Advice Solve(Action<Advice>? progress = null, CancellationToken cancel = default, int stages = 3)
    {
        var (pick, share) = _chances.Value;
        var all = _acts.Select((a, i) => new Tally { Act = a, Pick = pick[i], Share = share[i] }).ToArray();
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
            // 화면에 보이는 다섯만 더, 마지막엔 서로 견주는 위의 셋만 (원래 v3.11: 점수로 뒤진 선택부터 그만)
            foreach (var t in all.OrderByDescending(t => t.Pick).Skip(stage == 0 ? 5 : 3)) t.Alive = false;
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
                    if (o.Winner == 0) { t.Wins++; t.WinPoints += o.Points; YakuBits.Add(t.Yaku, o.Yaku); }
                    else if (o.Winner > 0 && o.Loser == 0) t.Deals++;
                    else if (o.Winner > 0 && o.Loser < 0) t.Tsumos++;
                    else if (o.Winner < 0) t.Draws++;
                    if (o.Riichi) t.Riichis++;
                    if (o.AtOnce > 0 && !_view.Riichi[o.AtOnce]) t.Hidden[o.AtOnce]++;
                }
                return local;
            },
            local =>
            {
                lock (gate)
                    for (int i = 0; i < live.Length; i++)
                    {
                        Tally a = live[i], b = local.Item2[i];
                        a.Runs += b.Runs; a.Wins += b.Wins; a.Deals += b.Deals; a.Tsumos += b.Tsumos; a.Draws += b.Draws; a.Riichis += b.Riichis;
                        a.Points += b.Points; a.WinPoints += b.WinPoints; a.Value += b.Value;
                        for (int r = 0; r < 4; r++) { a.Rank[r] += b.Rank[r]; a.Hidden[r] += b.Hidden[r]; }
                        for (int y = 0; y < a.Yaku.Length; y++) a.Yaku[y] += b.Yaku[y];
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
        var best = all.MaxBy(t => t.Pick)!;
        // 원래(v3.11): 끝까지 둬 본 점수가 제일 높은 것. 기본기와 다르면 버리기끼리는 max(150, 3 x 오차), 울기·넘기기·리치는 max(90, 2 x 오차) 넘게 앞설 때만 뒤집었음
        var list = new List<Choice>();
        foreach (var t in all)
        {
            var (mean, error) = Gap(best, t);
            double n = t.Runs;
            int quiet = Array.IndexOf(t.Hidden, t.Hidden.Max());
            list.Add(new Choice(Plain(t.Act), t.Runs)
            {
                Pick = t.Pick,
                Share = t.Share,
                WinRate = t.Wins / n, DealInRate = t.Deals / n, LoseToTsumoRate = t.Tsumos / n, DrawRate = t.Draws / n,
                Points = t.Points / n, WinPoints = t.Wins == 0 ? 0 : t.WinPoints / t.Wins, RiichiRate = t.Riichis / n, FirstRisk = t.Act.IsDiscard ? FirstRisk(Tiles.Kind(t.Act.Tile), t.Hidden.Sum() / n) : 0, Quiet = (quiet, t.Hidden[quiet] / n),
                Rank = t.Rank.Select(r => r / n).ToArray(), Value = t.Value / n,
                Behind = t == best ? 0 : mean, Error = error,
                Outlook = OutlookOf(t),
            });
        }
        return new Advice(list.OrderByDescending(c => c.Pick).ToList(), done);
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
