using System.Numerics;

namespace KshMahjong.Core;

// 문제 만들기: 연습 판(SelfPlay)을 돌리다가 쓸 만한 순간이 나오면 채점까지 해서 문제로
//  쓸 만한 순간 = 답이 분명하고(1등과 오답 사이 차이가 있음) 너무 뻔하지 않은 순간
public static class ProblemMaker
{
    public const int Levels = 4;

    // 맞은 것으로 치는 차이
    private const double AttackTolerance = 0.03;     // 기대 점수 3% 안
    private const double DefenseTolerance = 0.004;   // 방총 확률 0.4%p 안
    private const double JudgeTolerance = 150;       // 평균 150점 안

    // 단계에 맞는 문제 하나. 못 찾으면 가장 가까운 단계 (seed 가 같으면 같은 문제)
    public static Problem Make(Mode mode, int level, int seed, CancellationToken cancel = default, int maxGames = 400)
    {
        Problem? nearest = null;
        // 밀기·접기는 순간 하나를 채점하는 데 0.1초쯤 걸려서, 오래 찾지 않고 가까운 단계로 만족함
        //  원래(v3.11): 30판. 강한 AI 와 생각이 다른 판을 거르고부터(Agreed) 고른 단계의 문제가 드물어져서 두 배로 늘림
        if (mode == Mode.Judge) maxGames = Math.Min(maxGames, 60);
        for (int n = 0; ; n++)
        {
            cancel.ThrowIfCancellationRequested();
            var p = FromGame(mode, level, unchecked(seed * 7919 + n), (seed & 1) == 0);
            if (p != null)
            {
                if (p.Level == level) return p;
                if (nearest == null || Math.Abs(p.Level - level) < Math.Abs(nearest.Level - level)) nearest = p;
            }
            if (n >= maxGames && nearest != null) return nearest;
        }
    }

    // 연습 판 하나에서 첫 번째로 맞는 문제
    internal static Problem? FromGame(Mode mode, int level, int seed, bool wantPush = true)
    {
        Problem? found = null;
        int tried = 0;
        var rng = new Random(seed);
        int from = mode == Mode.Attack ? rng.Next(3, 10) : 1;
        var game = new SelfPlay(seed)
        {
            OnTurn = (seat, view) =>
            {
                if (view.Turn < from || view.RiichiIndex(0) >= 0) return false;
                if (tried >= 3) return true;
                if (!Fits(mode, level, view)) return false;
                tried++;
                var p = mode == Mode.Judge ? Agreed(PushOrFold(view, wantPush)) : Judge(mode, view);
                if (p == null || p.Level != level && rng.Next(3) != 0) { from = view.Turn + 1; return false; }
                found = p;
                return true;
            },
        };
        game.Play();
        return found;
    }

    // 채점하기 전에 빠르게 거르기
    private static bool Fits(Mode mode, int level, HandView v)
    {
        int threats = Enumerable.Range(1, 3).Count(s => v.RiichiIndex(s) >= 0);
        int shanten = Shanten.Of(Tiles.Counts(v.Hand));
        switch (mode)
        {
            case Mode.Attack:
                return threats == 0 && v.Turn <= 12 && (shanten == 1 || shanten == 2 && v.Turn <= 9);
            case Mode.Defense:
                if (threats != 1 || shanten < 2 || v.Turn > 15) return false;
                int seat = Threat(v);
                var safe = DangerMap.SafeTiles(v, seat);
                int safeInHand = v.Hand.Select(Tiles.Kind).Distinct().Count(safe.Contains);
                return level == 1 ? safeInHand is 1 or 2 : safeInHand == 0;
            default:
                return threats == 1 && shanten is (0 or 1) && v.Turn is >= 5 and <= 14
                       && Splits(v, new DangerMap(v, Threat(v)), out _, out _);
        }
    }

    private static int Threat(HandView v) => Enumerable.Range(1, 3).First(s => v.RiichiIndex(s) >= 0);

    // 저장해 둔 판을 다시 채점 (오답 다시 풀기). 문제로 쓸 수 없는 판이면 null
    public static Problem? Judge(Mode mode, HandView view) => Agreed(mode switch
    {
        Mode.Attack => Attack(view),
        Mode.Defense => Defense(view),
        _ => PushOrFold(view),
    });

    // 강한 AI(Mind)도 같은 생각인 판만 문제로 씀 (v3.12): 정답이 AI 가 보기에도 괜찮고, AI 가 고를 패도 맞은 것으로 채점돼야 함
    //  원래(v3.11)는 이 확인이 없어서, 어려운 단계에서는 AI 가 고를 패를 열에 넷쯤 틀렸다고 했음
    private static Problem? Agreed(Problem? p)
    {
        if (p == null) return null;
        var (view, ask) = Table(p.View);
        var chance = Mind.Shared.Chances(view, ask, looks: 1);
        var tiles = ask.Acts.Select((a, i) => (a.Tile, Chance: chance[i])).GroupBy(x => x.Tile).ToDictionary(g => g.Key, g => g.Sum(x => x.Chance));     // 리치하며 버리기와 그냥 버리기는 같은 답
        var top = tiles.MaxBy(t => t.Value);
        return p.OptionOf(top.Key).Grade != Grade.Miss && tiles[p.Best.Tile] * Advice.Near >= top.Value ? p : null;
    }

    // 훈련 문제의 판을 대국의 한 자리로: 모두 25,000점인 반장전 둘째 국, 아무도 안 울었음
    internal static (GameView View, Ask Ask) Table(HandView v)
    {
        var riichi = Enumerable.Range(0, 4).Select(q => v.RiichiIndex(q) >= 0).ToArray();
        var view = new GameView
        {
            Hand = v.Hand, Rivers = v.Rivers, Melds = v.Melds, DoraIndicators = v.DoraIndicators, RoundWind = v.RoundWind, SeatWind = v.SeatWind, Turn = v.Turn,
            Scores = new[] { 25000, 25000, 25000, 25000 }, RoundIndex = v.RoundWind == Tiles.East ? 1 : 5, LastRound = 7,
            Sticks = riichi.Count(r => r), Riichi = riichi, WallLeft = Math.Max(0, 69 - v.Rivers.Sum(r => r.Count)),
        };
        var acts = v.Hand.Distinct().Select(t => new Act(ActKind.Discard, t)).ToList();
        var c = Tiles.Counts(v.Hand);
        foreach (int t in v.Hand.Distinct())
        {
            c[Tiles.Kind(t)]--;
            if (Shanten.Of(c) == 0) acts.Add(new Act(ActKind.Riichi, t));
            c[Tiles.Kind(t)]++;
        }
        return (view, new Ask(0, acts, -1, -1));
    }

    // ================= 패 효율 =================
    private static Problem? Attack(HandView v)
    {
        int shanten = Shanten.Of(Tiles.Counts(v.Hand));
        var solver = new HandSolver(v, v.DrawsLeft);
        var choices = solver.Solve(includeStepBack: false);
        double best = choices[0].ExpectedPoints;
        if (best <= 0) return null;

        var options = choices.Select(c => new Option(c.Tile, c.ExpectedPoints,
                c == choices[0] ? Grade.Best : c.ExpectedPoints >= best * (1 - AttackTolerance) ? Grade.Good : Grade.Miss)
            { Hand = c, GoodWait = c.Shanten == 1 && shanten == 1 ? GoodWaitShare(v, c.Tile) : 0 }).ToList();

        // 정답이 셋 넘게 겹치면 고르는 재미가 없음 (외톨이가 여러 장인 손)
        if (options.Count(o => o.Grade != Grade.Miss) > 2) return null;
        var miss = options.FirstOrDefault(o => o.Grade == Grade.Miss && o.Hand!.Shanten == shanten);
        if (miss == null) return null;
        double gap = 1 - miss.Value / best;
        if (gap < 0.05) return null;

        var b = options[0].Hand!;
        int widest = choices.Where(c => c.Shanten == shanten).Max(c => c.AcceptTiles);
        int next = choices.Where(c => c.Shanten == shanten && options.First(o => o.Tile == c.Tile).Grade == Grade.Miss).Max(c => c.AcceptTiles);
        bool loner = IsLoner(v, b.Tile);
        var m = miss.Hand!;
        Skill skill = loner ? Skill.Loner
            : b.AverageWin > m.AverageWin * 1.12 && b.WinRate < m.WinRate * 1.06 ? Skill.Value
            : options[0].GoodWait > miss.GoodWait + 0.12 && b.AcceptTiles <= m.AcceptTiles + 2 ? Skill.Shape
            : Skill.Accept;
        // 1: 외톨이 버리기  2: 받는 패가 확실히 많음  3: 차이가 작거나 모양·점수를 봐야 함  4: 받는 패가 제일 많은 답이 정답이 아님
        int level = b.AcceptTiles < widest ? 4 : loner && gap > 0.15 ? 1 : b.AcceptTiles - next >= 4 && skill == Skill.Accept ? 2 : 3;
        return new Problem { Mode = Mode.Attack, Level = level, Skill = skill, View = v, Options = options, Shanten = shanten, Solver = solver };
    }

    // 옆에 붙는 패가 하나도 없는 패
    public static bool IsLoner(HandView v, int id)
    {
        var c = Tiles.Counts(v.Hand);
        int k = Tiles.Kind(id);
        if (c[k] > 1) return false;
        if (Tiles.IsHonor(k)) return true;
        for (int d = -2; d <= 2; d++)
        {
            int n = k % 9 + d;
            if (d != 0 && n is >= 0 and <= 8 && c[k + d] > 0) return false;
        }
        return true;
    }

    // 이 패를 버린 이샹텐이 다음에 5장 이상 기다리는 텐파이가 될 비율
    internal static double GoodWaitShare(HandView v, int discard)
    {
        var c = Tiles.Counts(v.Hand);
        var unseen = v.UnseenKinds();
        c[Tiles.Kind(discard)]--;
        double all = 0, good = 0;
        foreach (int k in Shanten.Each(Shanten.Accepts(c)))
        {
            if (unseen[k] == 0) continue;
            c[k]++;
            int widest = 0;
            for (int d = 0; d < 34; d++)
            {
                if (c[d] == 0) continue;
                c[d]--;
                ulong waits = Shanten.Accepts(c, out int sh);
                if (sh == 0) widest = Math.Max(widest, Shanten.Each(waits).Sum(w => w == k ? unseen[w] - 1 : unseen[w]));
                c[d]++;
            }
            c[k]--;
            all += unseen[k];
            if (widest >= 5) good += unseen[k];
        }
        return all > 0 ? good / all : 0;
    }

    // ================= 수비 =================
    private static Problem? Defense(HandView v)
    {
        int seat = Threat(v);
        var map = new DangerMap(v, seat);
        var rated = v.Hand.Distinct().Select(id => (Id: id, Rate: map.Rate(Tiles.Kind(id)), Dora: v.DoraCount(id)))
            .OrderBy(x => x.Rate).ThenBy(x => x.Dora).ToList();
        double best = rated[0].Rate;
        var options = rated.Select((x, i) => new Option(x.Id, -x.Rate * 100,
                i == 0 ? Grade.Best : x.Rate <= best + DefenseTolerance ? Grade.Good : Grade.Miss)
            { Risk = x.Rate }).ToList();
        int right = options.Count(o => o.Grade != Grade.Miss);
        if (right > 2 || options.Count - right < 6) return null;
        double gap = options.First(o => o.Grade == Grade.Miss).Risk - best;
        if (gap < 0.008) return null;

        int k = Tiles.Kind(options[0].Tile);
        Skill skill = map.IsSafe(k) ? Skill.Genbutsu
            : Tiles.IsHonor(k) ? Skill.Honor
            : map.SujiOf(k) == DangerMap.Suji.Full ? Skill.Suji
            : map.Walled(k) || Tiles.IsTerminal(k) ? Skill.Wall
            : map.SujiOf(k) == DangerMap.Suji.Half ? Skill.Suji : Skill.Wall;
        // 1: 현물이 있음  2: 자패·스지로 확실히 구별됨  3: 차이가 작음  4: 다 위험해서 덜 위험한 걸 골라야 함
        int level = best == 0 ? 1 : best > 0.03 ? 4 : gap >= 0.02 ? 2 : 3;
        return new Problem
        {
            Mode = Mode.Defense, Level = level, Skill = skill, View = v, ThreatSeat = seat, Options = options, Danger = map,
            Shanten = Shanten.Of(Tiles.Counts(v.Hand)),
        };
    }

    // ================= 밀기·접기 =================

    // 밀 때 버릴 패(손이 제일 빨라지는 것)와 접을 때 버릴 패(제일 안전한 것)가 갈리는 순간인지만 빠르게
    private static bool Splits(HandView v, DangerMap map, out int pushTile, out int foldTile)
    {
        var c = Tiles.Counts(v.Hand);
        var unseen = v.UnseenKinds();
        int best = int.MinValue;
        pushTile = foldTile = -1;
        double safest = double.MaxValue;
        foreach (int id in v.Hand.Distinct())
        {
            int k = Tiles.Kind(id);
            c[k]--;
            ulong acc = Shanten.Accepts(c, out int sh);
            c[k]++;
            int value = -1000 * sh + 2 * Shanten.Each(acc).Sum(a => unseen[a]) - 5 * v.DoraCount(id);
            if (value > best) { best = value; pushTile = id; }
            double rate = map.Rate(k) + 0.0001 * v.DoraCount(id);
            if (rate < safest) { safest = rate; foldTile = id; }
        }
        return Tiles.Kind(pushTile) != Tiles.Kind(foldTile) && map.Rate(Tiles.Kind(pushTile)) >= 0.045 && safest < 0.02;
    }

    // want: null = 아무거나, true = 밀 때, false = 접을 때 (둘이 비슷하게 나오게 문제마다 번갈아 찾음)
    internal static Problem? PushOrFold(HandView v, bool? want = null)
    {
        int seat = Threat(v);
        var game = new PushFold(v, seat);
        if (!Splits(v, game.Danger, out _, out _)) return null;
        // 적은 횟수로 먼저 보고, 원하는 쪽이 아니거나 차이가 작으면 넘어감
        if (want is { } w)
        {
            var quick = Read(v, game.Solve(200));
            if (quick is not { } q || q.Push != w || q.Margin < 200) return null;
        }
        var options = Options(game.Solve());
        if (Read(v, options) is not { } read || read.Margin < 250) return null;

        // 같은 태도에서 패만 조금 다르게 고른 건 (밀기와 접기 차이의 1/3 안) 맞은 것으로 침
        double best = options[0].Value, tolerance = Math.Max(JudgeTolerance, read.Margin / 3);
        options = options.Select((o, i) => o with { Grade = i == 0 ? Grade.Best : o.Value >= best - tolerance ? Grade.Good : Grade.Miss }).ToList();
        if (options.Count(o => o.Grade != Grade.Miss) > 4) return null;
        int level = read.Margin >= 1200 ? 1 : read.Margin >= 700 ? 2 : read.Margin >= 420 ? 3 : 4;
        return new Problem
        {
            Mode = Mode.Judge, Level = level, Skill = read.Push ? Skill.Push : Skill.Fold, View = v, ThreatSeat = seat, Options = options,
            RivalTile = read.Other, Danger = game.Danger, Shanten = Shanten.Of(Tiles.Counts(v.Hand)),
        };
    }

    private static List<Option> Options(List<PushFold.Line> lines) => lines.GroupBy(l => l.Tile).Select(g =>
    {
        var push = g.First(l => l.Attitude == PushFold.Attitude.Push);
        var fold = g.First(l => l.Attitude == PushFold.Attitude.Fold);
        return new Option(g.Key, Math.Max(push.Points, fold.Points), Grade.Miss) { Push = push, Fold = fold, Risk = push.FirstRisk };
    }).OrderByDescending(o => o.Value).ToList();

    private static (bool Push, double Margin, int Other)? Read(HandView v, List<PushFold.Line> lines) => Read(v, Options(lines));

    // 정답이 미는 쪽인지 접는 쪽인지, 반대로 했을 때와 몇 점 차이인지
    private static (bool Push, double Margin, int Other)? Read(HandView v, List<Option> options)
    {
        int shanten = Shanten.Of(Tiles.Counts(v.Hand));
        var best = options[0];
        bool push = best.Risk >= 0.04 && best.PushIsBetter && best.Push!.ShantenAfter == shanten;
        bool fold = best.Risk < 0.02 && best.Push!.ShantenAfter > shanten;
        if (push)
        {
            var other = options.Where(o => o.Risk < 0.02).MaxBy(o => o.Value);
            return other == null ? null : (true, best.Value - other.Value, other.Tile);
        }
        if (fold)
        {
            var other = options.Where(o => o.Risk >= 0.04 && o.Push!.ShantenAfter == shanten).MaxBy(o => o.Push!.Points);
            return other == null ? null : (false, best.Value - other.Push!.Points, other.Tile);
        }
        return null;
    }
}
