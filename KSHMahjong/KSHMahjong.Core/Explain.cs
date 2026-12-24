using System.Globalization;

namespace KshMahjong.Core;

// 이유 한 줄: 굵은 제목 + 풀이 + (있으면) 같이 보여 줄 패
//  OnTable: 그 패들이 판에 놓여 있는 게 이유임 (현물, 스지, 벽) -> 판에서도 테두리로 짚어 줌
//   원래(v3.10): 받는 패처럼 아직 안 나온 패도 똑같이 짚어서, 방금 버린 패에 두르는 테두리와 헷갈렸음
public sealed record Reason(string Title, string Detail, IReadOnlyList<int> Tiles, bool OnTable = false);

// 정답과 비교할 값 하나 (막대로 그림). Best/Other 는 0~1 로 맞춘 길이
public sealed record CompareRow(string Label, string BestText, string OtherText, double Best, double Other, bool BestWins);

// OtherTile: Rows 에서 정답과 비교한 패 (틀렸으면 고른 패, 맞혔으면 헷갈리기 쉬운 오답)
public sealed record Explanation(IReadOnlyList<Reason> Reasons, IReadOnlyList<CompareRow> Rows, string Lesson, int OtherTile);

// 정답과 고른 패(맞혔으면 헷갈리기 쉬운 오답)를 비교해서 "왜" 를 만듦. 전부 계산에서 나온 값만 씀
public static class Explain
{
    public static Explanation For(Problem p, Option chosen)
    {
        var best = p.Best;
        // 맞혔으면 헷갈리기 쉬운 오답과 비교
        var other = chosen.Grade == Grade.Miss ? chosen : p.Rival ?? p.Options[^1];
        var (reasons, rows) = p.Mode switch
        {
            Mode.Attack => Attack(p, best, other),
            Mode.Defense => Defense(p, best, other),
            _ => Judge(p, best, other),
        };
        return new Explanation(reasons.Take(3).ToList(), rows, Lesson(p.Skill), p.Mode == Mode.Judge ? Against(p, best, other).Tile : other.Tile);
    }

    // 기억할 것 한 줄
    public static string Lesson(Skill skill) => skill switch
    {
        Skill.Loner => "옆에 붙는 패가 없는 외톨이부터 버림. 보통 객풍, 1·9, 역패 순서",
        Skill.Accept => "버리기 전에 받는 패 장수를 셈. 몸통 후보가 넘치면 변짱, 간짱부터 끊음",
        Skill.Shape => "텐파이가 조금 늦어도 마지막에 양면이 남는 쪽이 더 잘 남",
        Skill.Value => "빠르기가 비슷하면 도라와 역이 남는 쪽",
        Skill.Genbutsu => "리치가 오면 그 사람 버림패부터 봄. 거기 있는 패는 쏘일 일이 없음",
        Skill.Suji => "상대가 4를 버렸으면 1과 7은 양면에 안 걸림. 간짱·샤보는 남아서 100%는 아님",
        Skill.Honor => "자패는 보이는 장수를 셈. 많이 보일수록 안전하고, 3장 보이면 거의 안전",
        Skill.Wall => "4장 다 보인 숫자를 찾음. 그 패가 필요한 양면은 못 만듦. 끝패일수록 덜 걸림",
        Skill.Push => "텐파이이거나 비싸고 빠른 손이면 위험패 한 장은 밈",
        _ => "느리거나 싼 손이면 리치에 맞서지 않음. 안전패로 돌리면서 기회를 봄",
    };

    public static string SkillName(Skill skill) => skill switch
    {
        Skill.Loner => "외톨이 정리",
        Skill.Accept => "받는 패 넓히기",
        Skill.Shape => "좋은 대기 남기기",
        Skill.Value => "점수 살리기",
        Skill.Genbutsu => "현물 찾기",
        Skill.Suji => "스지 보기",
        Skill.Honor => "자패 세기",
        Skill.Wall => "벽과 끝패 보기",
        Skill.Push => "밀 때 밀기",
        _ => "접을 때 접기",
    };

    internal static string N(int id) => Tiles.Name(id);
    internal static string Points(double v) => Math.Round(v / 10) * 10 is var r && r == 0 ? "0" : r.ToString("#,0", CultureInfo.InvariantCulture);
    internal static string Signed(double v) => Math.Round(v / 10) * 10 is var r && r == 0 ? "0" : r.ToString("+#,0;−#,0", CultureInfo.InvariantCulture);
    internal static string Percent(double v) => v is > 0 and < 0.0005 ? "0.1%" : v < 0.0995 && v > 0 ? (v * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%" : (v * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
    internal static int[] Kinds(ulong mask) => Shanten.Each(mask).ToArray();
    internal static string Drop(int id) => Tiles.Particle(N(id), "을", "를") + " 버리면";

    // ================= 패 효율 =================
    private static (List<Reason>, List<CompareRow>) Attack(Problem p, Option best, Option other)
    {
        var b = best.Hand!;
        var o = other.Hand!;
        var v = p.View;
        var reasons = new List<Reason>();
        var unseen = v.UnseenKinds();
        bool back = o.Shanten > b.Shanten;

        if (back)
            reasons.Add(Back(best.Tile, b.Shanten, b.AcceptTiles, other.Tile, o.Shanten));

        // 받는 패
        ulong lost = b.Accepts & ~o.Accepts;
        int diff = b.AcceptTiles - o.AcceptTiles;
        if (!back && diff >= 2)
        {
            var lostKinds = Kinds(lost).Where(k => unseen[k] > 0).ToArray();
            int lostTiles = lostKinds.Sum(k => unseen[k]);
            reasons.Add(new($"받는 패가 {diff}장 더 많음",
                lostKinds.Length is > 0 and <= 6
                    ? $"{Drop(other.Tile)} {(lostKinds.Length > 1 ? "이 패들" : "이 패")}({lostTiles}장)을 못 받게 됨. {b.AcceptTiles}장과 {o.AcceptTiles}장 차이"
                    : $"{Drop(best.Tile)} {b.AcceptKinds}종 {b.AcceptTiles}장, {Drop(other.Tile)} {o.AcceptKinds}종 {o.AcceptTiles}장",
                lostKinds.Length is > 0 and <= 6 ? lostKinds : Kinds(b.Accepts).Where(k => unseen[k] > 0).Take(9).ToArray()));
        }

        // 외톨이
        bool bestLoner = ProblemMaker.IsLoner(v, best.Tile), otherLoner = ProblemMaker.IsLoner(v, other.Tile);
        if (bestLoner && !otherLoner)
        {
            int k = Tiles.Kind(best.Tile), seen = 3 - unseen[k];
            string tail = seen >= 2 ? $". 같은 패도 이미 {seen}장 보여서 겹치기 어려움" : "";
            reasons.Add(new($"{Tiles.Particle(N(best.Tile), "은", "는")} 외톨이",
                (Tiles.IsHonor(k) ? "자패는 옆 숫자가 없어서 같은 패가 와야만 쓸모가 생김" : "옆에 이어지는 패가 없어서 몸통이 되려면 두 장이 더 와야 함") + tail,
                Array.Empty<int>()));
        }

        // 대기 모양
        if (!back && b.Shanten == 1 && best.GoodWait - other.GoodWait >= 0.1)
            reasons.Add(new("텐파이했을 때 대기가 더 좋음",
                $"양면 이상으로 기다리게 될 확률 {Percent(best.GoodWait)}. {Drop(other.Tile)} {Percent(other.GoodWait)}", Array.Empty<int>()));

        // 점수
        if (b.AverageWin > o.AverageWin * 1.07 && o.AverageWin > 0)
        {
            string why = "";
            if (v.DoraCount(other.Tile) > v.DoraCount(best.Tile))
                why = $"{Tiles.Particle(N(other.Tile), "은", "는")} {(Tiles.IsRed(other.Tile) && v.DoraCount(other.Tile) == 1 ? "적도라" : "도라")}라서 버리면 1판이 사라짐. ";
            else if (!back && MainYaku(p, best.Tile, other.Tile) is { } y)
                why = $"{Tiles.Particle(y.Name, "이", "가")} 붙을 확률 {Percent(y.Best)}, {Drop(other.Tile)} {Percent(y.Other)}. ";
            reasons.Add(new("났을 때 점수가 더 높음", $"{why}평균 {Points(b.AverageWin)}점, {Drop(other.Tile)} {Points(o.AverageWin)}점", Array.Empty<int>()));
        }

        // 받는 패는 적은데 정답인 까닭
        if (!back && diff <= -2)
            reasons.Add(new($"받는 패만 세면 {Tiles.Particle(N(other.Tile), "이", "가")} {-diff}장 더 많음",
                b.WinRate >= o.WinRate
                    ? $"그래도 끝까지 가 보면 화료 확률은 {Percent(b.WinRate)}로 더 높음. 텐파이 다음까지 봐야 함"
                    : $"화료 확률 {Percent(o.WinRate - b.WinRate)}p 손해보다 점수 이득이 더 큼", Array.Empty<int>()));

        if (reasons.Count < 2 && b.WinRate > o.WinRate)
            reasons.Add(new("끝까지 가면 더 자주 남", $"화료 확률 {Percent(b.WinRate)}, {Drop(other.Tile)} {Percent(o.WinRate)}", Array.Empty<int>()));
        if (reasons.Count < 2)
            reasons.Add(new("기대 점수가 더 높음", $"화료 확률과 점수를 곱하면 {Points(b.ExpectedPoints)}점, {Drop(other.Tile)} {Points(o.ExpectedPoints)}점", Array.Empty<int>()));

        var rows = new List<CompareRow> { Row("받는 패", $"{b.AcceptTiles}장", $"{o.AcceptTiles}장", b.AcceptTiles, o.AcceptTiles) };
        if (!back)
        {
            rows.Add(Row("화료 확률", Percent(b.WinRate), Percent(o.WinRate), b.WinRate, o.WinRate));
            rows.Add(Row("났을 때 점수", Points(b.AverageWin), Points(o.AverageWin), b.AverageWin, o.AverageWin));
            rows.Add(Row("기대 점수", Points(b.ExpectedPoints), Points(o.ExpectedPoints), b.ExpectedPoints, o.ExpectedPoints));
        }
        else rows.Insert(0, Row("텐파이까지", $"{b.Shanten}장", $"{o.Shanten}장", b.Shanten, o.Shanten, lowerIsBetter: true));
        return (reasons, rows);
    }

    // 다른 패를 버리면 텐파이가 더 멀어짐. shanten, tiles: 추천대로 버렸을 때 텐파이까지 몇 장과 받는 패(텐파이면 대기) 장수
    //  원래(v3.10): "텐파이에서 한 걸음 멀어짐 · 지금은 2장만 더 맞으면 텐파이인데 ..." -> 어느 쪽이 멀어지는지 제목만 보고는 몰랐음
    internal static Reason Back(int best, int shanten, int tiles, int other, int otherShanten) => shanten == 0
        ? new($"{Drop(other)} 텐파이가 풀림", $"{Drop(best)} 바로 텐파이, {tiles}장 대기", Array.Empty<int>())
        : new($"{Drop(other)} 텐파이가 멀어짐", $"텐파이까지 {shanten}장이면 되는데 {otherShanten}장이 필요해짐", Array.Empty<int>());

    // 두 선택에서 붙는 비율 차이가 제일 큰 역 (판수까지 곱해서). 뚜렷하지 않으면 null
    private static (string Name, double Best, double Other)? MainYaku(Problem p, int best, int other)
    {
        if (p.Solver == null) return null;
        var a = p.Solver.YakuRates(best);
        var b = p.Solver.YakuRates(other);
        var top = a.Keys.Where(k => k is not ("도라" or "리치" or "멘젠쯔모"))
            .Select(k => (Name: k, Best: a[k], Other: b.GetValueOrDefault(k)))
            .OrderByDescending(x => (x.Best - x.Other) * YakuHan(x.Name)).FirstOrDefault();
        return top.Name != null && top.Best - top.Other >= 0.12 ? top : null;
    }

    private static int YakuHan(string name) => name switch
    {
        "청일색" => 6, "혼일색" or "준찬타" or "량페코" => 3,
        "삼색동순" or "일기통관" or "찬타" or "또이또이" or "산안커" or "치또이쯔" or "삼색동각" or "소삼원" or "혼노두" => 2,
        _ => 1,
    };

    internal static CompareRow Row(string label, string bestText, string otherText, double best, double other, bool lowerIsBetter = false)
    {
        double max = Math.Max(Math.Abs(best), Math.Abs(other));
        return new CompareRow(label, bestText, otherText, max <= 0 ? 0 : Math.Max(0, best) / max, max <= 0 ? 0 : Math.Max(0, other) / max,
            lowerIsBetter ? best <= other : best >= other);
    }

    // ================= 수비 =================
    private static (List<Reason>, List<CompareRow>) Defense(Problem p, Option best, Option other)
    {
        var map = p.Danger!;
        var reasons = new List<Reason> { WhySafe(p, best.Tile), WhyDanger(p, other.Tile) };
        int b = Tiles.Kind(best.Tile), o = Tiles.Kind(other.Tile);
        if (map.PassedSuji >= 9 && other.Risk >= 0.08)
            reasons.Add(new($"스지 18줄 중 {map.PassedSuji}줄이 지나감", "남은 줄이 적을수록 안 지나간 패 한 장이 더 위험해짐", Array.Empty<int>()));

        var rows = new List<CompareRow>
        {
            Row("쏘일 확률", Percent(best.Risk), Percent(other.Risk), best.Risk, other.Risk, lowerIsBetter: true),
            Row("양면에 걸릴 확률", Percent(map.RateOf(b, DangerMap.Shape.Ryanmen)), Percent(map.RateOf(o, DangerMap.Shape.Ryanmen)),
                map.RateOf(b, DangerMap.Shape.Ryanmen), map.RateOf(o, DangerMap.Shape.Ryanmen), lowerIsBetter: true),
        };
        return (reasons, rows);
    }

    private static readonly string[] SeatNames = { "나", "하가", "대면", "상가" };
    public static string SeatName(int seat) => SeatNames[seat];

    private static Reason WhySafe(Problem p, int id) => WhySafe(p.View, p.Danger!, p.ThreatSeat, id);

    // seat: 리치한 사람. map: 그 사람의 위험 지도. whose: 누구에게 안전한지도 적고 짧게 (뒤에 다른 사람 이야기가 이어질 때)
    internal static Reason WhySafe(HandView view, DangerMap map, int seat, int id, bool whose = false)
    {
        int k = Tiles.Kind(id);
        string name = N(id), to = whose ? SeatNames[seat] + "에게 " : "";
        if (map.IsSafe(k))
        {
            bool own = view.Rivers[seat].Any(t => Tiles.Kind(t.Tile) == k);
            return new($"{Tiles.Particle(name, "은", "는")} {to}현물", own
                ? $"{Tiles.Particle(SeatNames[seat], "이", "가")} 직접 버린 패라 이걸로는 론을 못 함 (후리텐)"
                : whose ? "리치 뒤에 지나간 패라 론을 못 함" : "리치 뒤에 다른 사람이 버려서 그냥 지나간 패. 이걸로는 론을 못 함", new[] { k }, OnTable: true);
        }
        if (Tiles.IsHonor(k))
        {
            int seen = 4 - map.Unseen(k);
            return new($"{Tiles.Particle(name, "은", "는")} {seen}장 보임",
                map.Unseen(k) switch
                {
                    0 => "네 장이 다 보여서 국사무쌍 말고는 걸릴 수가 없음",
                    1 => "남은 한 장으로 단기 대기일 때만 걸림. 거의 안전함",
                    2 => "샤보나 단기일 때만 걸림. 자패는 양면·간짱이 없음",
                    _ => "많이 안 보였지만 자패라 양면·간짱에는 안 걸림",
                }, new[] { k }, OnTable: true);
        }
        int number = k % 9;
        if (map.SujiOf(k) == DangerMap.Suji.Full)
        {
            var passed = new[] { -3, 3 }.Where(d => number + d is >= 0 and <= 8 && map.IsSafe(k + d)).Select(d => k + d).ToArray();
            string who = string.Join("·", passed.Select(N));
            return new($"{Tiles.Particle(name, "은", "는")} {to}스지", $"{Tiles.Particle(who, "이", "가")} 이미 지나가서, 같은 줄인 {N(k)} 양면 대기는 없음 (후리텐)", passed, OnTable: true);
        }
        if (WallTiles(map, k) is { Length: > 0 } wall && map.RateOf(k, DangerMap.Shape.Ryanmen) == 0)
            return new($"{Tiles.Particle(string.Join("·", wall.Select(N)), "이", "가")} 벽", $"네 장이 다 보여서 {N(k)}에 걸리는 양면을 만들 수 없음", wall, OnTable: true);
        if (map.SujiOf(k) == DangerMap.Suji.Half)
        {
            int side = number >= 3 && map.IsSafe(k - 3) ? k - 3 : k + 3;
            return new($"{to}한쪽 줄은 막힘", $"{Tiles.Particle(N(side), "이", "가")} 지나가서 양면 두 줄 중 한 줄에만 걸림", new[] { side }, OnTable: true);
        }
        if (Tiles.IsTerminal(k))
            return new($"{Tiles.Particle(name, "은", "는")} 끝패", "걸리는 양면이 한 줄뿐이라 가운데 패보다 훨씬 덜 걸림", new[] { k });
        return new($"{Tiles.Particle(name, "이", "가")} 그나마 제일 덜 걸림",
            $"확실한 안전패가 없음. 옆 패가 많이 보여서 만들 수 있는 모양이 적음 ({Percent(map.Rate(k))})", new[] { k });
    }

    // 이 패 바깥쪽 양면을 막는, 네 장 다 보인 패
    private static int[] WallTiles(DangerMap map, int k)
    {
        int n = k % 9;
        return new[] { -2, -1, 1, 2 }.Where(d => n + d is >= 0 and <= 8 && map.Unseen(k + d) == 0).Select(d => k + d).ToArray();
    }

    private static Reason WhyDanger(Problem p, int id) => WhyDanger(p.Danger!, id);

    // seat: 여럿이 상대인 대국에서 누구에게 쏘이는지 (훈련 문제는 리치가 한 명뿐이라 안 적음)
    internal static Reason WhyDanger(DangerMap map, int id, int seat = 0)
    {
        int k = Tiles.Kind(id);
        string name = N(id);
        if (map.IsSafe(k)) return new($"{Tiles.Particle(name, "도", "도")} 현물", "이것도 안 쏘임. 다만 도라·필요한 패는 나중에 버리는 게 나음", new[] { k }, OnTable: true);
        var threats = map.Threats(k).OrderByDescending(t => t.Weight).ToArray();
        var ryanmen = threats.Where(t => t.Shape == DangerMap.Shape.Ryanmen).ToArray();
        string title = $"{Tiles.Particle(name, "이", "가")} {(seat > 0 ? SeatNames[seat] + "에게 " : "")}쏘일 확률 {Percent(map.Rate(k))}";
        if (ryanmen.Length > 0)
        {
            var hold = ryanmen.SelectMany(t => new[] { t.A, t.B }).ToArray();
            string shapes = string.Join(", ", ryanmen.Select(t => $"{Tiles.Number(t.A)}·{N(t.B)}"));
            return new(title, ryanmen.Length == 2
                ? $"양면 두 줄에 다 걸림. 상대가 {shapes} 중 하나만 들고 있어도 끝"
                : $"상대가 {Tiles.Particle(shapes, "을", "를")} 들고 있으면 양면에 걸림", hold);
        }
        string kinds = string.Join(", ", threats.Select(t => t.Shape).Distinct().Select(ShapeName));
        return new(title, kinds.Length == 0 ? "걸리는 모양이 거의 없음" : $"양면은 아니지만 {Tiles.Particle(kinds, "이", "가")} 남아 있음", new[] { k });
    }

    private static string ShapeName(DangerMap.Shape s) => s switch
    {
        DangerMap.Shape.Ryanmen => "양면", DangerMap.Shape.Kanchan => "간짱", DangerMap.Shape.Penchan => "변짱",
        DangerMap.Shape.Shanpon => "샤보", _ => "단기",
    };

    // ================= 밀기·접기 =================
    private static Option Against(Problem p, Option best, Option other)
        => (p.Skill == Skill.Push) == (best.Risk >= 0.02) && p.RivalTile >= 0 && other.Grade != Grade.Miss ? p.OptionOf(p.RivalTile) : other;

    private static (List<Reason>, List<CompareRow>) Judge(Problem p, Option best, Option other)
    {
        var v = p.View;
        bool push = p.Skill == Skill.Push;
        // 미는 패 / 접는 패 (정답이 어느 쪽이든 둘을 비교해서 설명)
        var against = Against(p, best, other);
        var pushSide = push ? best : p.RivalTile >= 0 ? p.OptionOf(p.RivalTile) : other;
        var foldSide = push ? p.RivalTile >= 0 ? p.OptionOf(p.RivalTile) : other : best;
        var pushLine = pushSide.Push!;
        var foldLine = foldSide.PushIsBetter ? foldSide.Push! : foldSide.Fold!;
        bool detour = foldSide.PushIsBetter && foldLine.WinRate >= 0.05;      // 안전패로 돌리면서 손도 살림
        var reasons = new List<Reason>();
        int left = v.DrawsLeft;

        string foldName = detour ? "안전패로 돌리면" : "접으면";
        reasons.Add(push
            ? new($"밀면 평균 {Signed(pushLine.Points)}점, {foldName} {Signed(foldLine.Points)}점",
                $"{Tiles.Particle(N(pushSide.Tile), "을", "를")} 버리고 끝까지 가면 화료 {Percent(pushLine.WinRate)}, 방총 {Percent(pushLine.DealInRate)}", Array.Empty<int>())
            : new($"{foldName} 평균 {Signed(foldLine.Points)}점, 밀면 {Signed(pushLine.Points)}점",
                $"{Drop(pushSide.Tile).Replace("버리면", "버리고 밀면")} " + (pushLine.WinRate <= foldLine.WinRate - 0.01
                    ? $"화료는 {Percent(foldLine.WinRate)}에서 {Percent(pushLine.WinRate)}로 줄고 방총은 {Percent(foldLine.DealInRate)}에서 {Percent(pushLine.DealInRate)}로 늘어남"
                    : pushLine.WinRate <= foldLine.WinRate + 0.04 && foldLine.WinRate > 0.05
                        ? $"화료 확률은 {Percent(pushLine.WinRate)}로 비슷한데 방총만 {Percent(foldLine.DealInRate)}에서 {Percent(pushLine.DealInRate)}로 늘어남"
                        : pushLine.DealInRate >= pushLine.WinRate
                            ? $"화료는 {Percent(pushLine.WinRate)}인데 방총이 {Percent(pushLine.DealInRate)}나 됨"
                            : $"화료 {Percent(pushLine.WinRate)}, 방총 {Percent(pushLine.DealInRate)}. 쏘였을 때 잃는 점수가 더 큼"), Array.Empty<int>()));

        // 내 손
        var c = Tiles.Counts(v.Hand);
        c[Tiles.Kind(pushSide.Tile)]--;
        ulong accepts = Shanten.Accepts(c, out int sh);
        var unseen = v.UnseenKinds();
        var kinds = Kinds(accepts).Where(k => unseen[k] > 0).ToArray();
        int tiles = kinds.Sum(k => unseen[k]);
        if (sh == 0)
        {
            int reds = HandSolver.Reds(v.Hand);
            if (Tiles.IsRed(pushSide.Tile)) reds &= ~(1 << (pushSide.Tile - 34));
            double value = new HandSolver(v, left).AverageOfTenpai(c, reds);
            reasons.Add(new(push ? $"이미 텐파이, {tiles}장 대기" : $"텐파이지만 {tiles}장 대기뿐", $"리치해서 나면 평균 {Points(value)}점", kinds));
        }
        else
            reasons.Add(new($"텐파이까지 한 장, 받는 패 {tiles}장",
                push ? $"{v.Turn}순이라 뽑을 기회가 {left}번 남아 있음" : $"텐파이해도 거기서 또 기다려야 함. 남은 기회는 {left}번", kinds.Take(9).ToArray()));

        reasons.Add(push ? WhyDanger(p, pushSide.Tile) with { Title = $"{Tiles.Particle(N(pushSide.Tile), "이", "가")} 쏘일 확률은 {Percent(pushSide.Risk)}" } : WhySafe(p, foldSide.Tile));

        var l1 = best.PushIsBetter ? best.Push! : best.Fold!;
        var l2 = against.PushIsBetter ? against.Push! : against.Fold!;
        // 접는 게 정답인 문제에서 고른 패가 위험패면, 그 패를 버리고 계속 미는 쪽과 비교
        if (!push && against.Push!.ShantenAfter <= p.Shanten) l2 = against.Push!;
        var rows = new List<CompareRow>
        {
            new("평균 점수", Signed(l1.Points), Signed(l2.Points), Share(l1.Points, l1.Points, l2.Points), Share(l2.Points, l1.Points, l2.Points), l1.Points >= l2.Points),
            Row("화료 확률", Percent(l1.WinRate), Percent(l2.WinRate), l1.WinRate, l2.WinRate),
            Row("방총 확률", Percent(l1.DealInRate), Percent(l2.DealInRate), l1.DealInRate, l2.DealInRate, lowerIsBetter: true),
            Row("이 패가 쏘일 확률", Percent(best.Risk), Percent(against.Risk), best.Risk, against.Risk, lowerIsBetter: true),
        };
        return (reasons, rows);
    }

    // 음수가 섞인 점수를 막대 길이로: 제일 낮은 값을 조금 남기고 위로 채움
    private static double Share(double v, double a, double b)
    {
        double low = Math.Min(Math.Min(a, b), 0) , high = Math.Max(Math.Max(a, b), 0);
        double span = Math.Max(1, high - low);
        return Math.Clamp(0.08 + 0.92 * (v - low) / span, 0, 1);
    }
}
