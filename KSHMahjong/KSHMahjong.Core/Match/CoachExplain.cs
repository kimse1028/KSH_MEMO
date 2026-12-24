namespace KshMahjong.Core;

// 대국 훈수의 이유 글: 추천과 다른 선택 하나를 비교해서 "왜" 를 두세 줄로. 전부 계산에서 나온 값만 씀
public static class CoachExplain
{
    // 선택 이름: "8만 버리기", "리치 (8만)", "퐁"
    public static string Name(Act a) => a.Kind switch
    {
        ActKind.Discard => Explain.N(a.Tile) + " 버리기",
        ActKind.Riichi => $"{Explain.N(a.Tile)} 버리고 리치",
        ActKind.Tsumo => "쯔모",
        ActKind.Ron => "론",
        ActKind.Pon => "퐁",
        ActKind.Chi => $"{Tiles.Particle(Pair(a), "으로", "로")} 치",
        ActKind.NineKinds => "구종구패로 유국",
        ActKind.Pass => "넘기기",
        _ => "깡",
    };

    // 표에 적는 짧은 이름 (v3.11): 옆에 패 그림이 있고 다 같은 "버리기" 라서 그 말은 뺌. "7만", "7만 리치", "3·4만 치", "넘기기"
    public static string Short(Act a) => a.Kind switch
    {
        ActKind.Discard => Explain.N(a.Tile),
        ActKind.Riichi => Explain.N(a.Tile) + " 리치",
        ActKind.Chi => Pair(a) + " 치",
        ActKind.NineKinds => "구종구패",
        _ => Name(a),
    };

    // 이미 고른 것 (v3.11): "7만 버림", "넘김". 나머지는 짧은 이름 그대로
    public static string Did(Act a) => a.Kind switch
    {
        ActKind.Discard => Explain.N(a.Tile) + " 버림",
        ActKind.Pass => "넘김",
        _ => Short(a),
    };

    // "3·4만" (적5 가 끼면 "4만·적5만")
    private static string Pair(Act a) => Tiles.IsRed(a.A) || Tiles.IsRed(a.B) ? $"{Explain.N(a.A)}·{Explain.N(a.B)}" : $"{Tiles.Number(a.A)}·{Explain.N(a.B)}";

    // "~하면" 꼴
    private static string If(Act a) => a.Kind switch
    {
        ActKind.Discard => Explain.Drop(a.Tile),
        ActKind.Riichi => "리치하면",
        ActKind.Pass => "넘기면",
        ActKind.Pon => "퐁하면", ActKind.Chi => "치하면",
        ActKind.NineKinds => "유국하면",
        ActKind.Tsumo or ActKind.Ron => "나면",
        _ => "깡하면",
    };

    // 비교할 상대: 고른 것이 있고 추천과 다르면 그것, 아니면 추천 다음으로 헷갈리는 것
    public static Choice? Rival(Advice advice, Act? mine = null)
    {
        if (mine is { } m && advice.Of(m) is { } c && c != advice.Best) return c;
        // 다른 종류의 선택(울기 대 넘기기, 리치 대 다마)이 있으면 그쪽이 배울 게 많음
        var best = advice.Best;
        return advice.Choices.Skip(1).FirstOrDefault(x => best.Act.IsDiscard && x.Act.IsDiscard && x.Act.Tile == best.Act.Tile)
            ?? advice.Choices.Skip(1).FirstOrDefault(x => !advice.IsGood(x) && x.Runs >= best.Runs / 3)
            ?? advice.Choices.Skip(1).FirstOrDefault();
    }

    public static IReadOnlyList<Reason> For(Coach coach, Advice advice, Choice? other)
    {
        var v = coach.View;
        var best = advice.Best;
        var list = new List<Reason>();
        if (other == null)
        {
            list.Add(new("고를 게 하나뿐", "", Array.Empty<int>()));
            return list;
        }
        // 순위 때문에 갈린 자리면 그게 첫째 이유. 점수로도 갈리는 자리면 오라스에서만 끝에 덧붙임
        var rank = Score(v, best, other);
        bool forRank = rank != null && best.Points <= other.Points + 0.35 * other.Behind;
        if (forRank) list.Add(rank!);
        switch (best.Act.Kind, other.Act.Kind)
        {
            case (ActKind.Tsumo or ActKind.Ron, _):
                list.Insert(0, new($"지금 나면 {Explain.Points(best.WinPoints)}점", $"{If(other.Act)} 다시 날 확률은 {Explain.Percent(other.WinRate)}", Array.Empty<int>()));
                break;
            case (_, ActKind.Tsumo or ActKind.Ron):
                list.Insert(0, new($"지금 나면 {Explain.Points(other.WinPoints)}점뿐", $"{If(best.Act)} 순위를 올릴 기회가 남음", Array.Empty<int>()));
                break;
            case (ActKind.Riichi, ActKind.Discard) when best.Act.Tile == other.Act.Tile: Riichi(v, best, other, list); break;
            case (ActKind.Discard, ActKind.Riichi) when best.Act.Tile == other.Act.Tile: Dama(v, best, other, list); break;
            case (ActKind.Discard or ActKind.Riichi, ActKind.Discard or ActKind.Riichi): Discards(coach, best, other, list); break;
            case (ActKind.Chi or ActKind.Pon or ActKind.OpenKan, ActKind.Pass): Call(v, best, other, list); break;
            case (ActKind.Pass, _) when advice.IsGood(other):
                list.Add(new("거의 같은 선택", $"화료 {Explain.Percent(best.WinRate)}, {If(other.Act)} {Explain.Percent(other.WinRate)}. 비슷하면 안 우는 쪽: 손패가 남아야 나중에 리치도 하고 지키기도 함", Array.Empty<int>()));
                break;
            case (ActKind.Pass, _): Pass(v, best, other, list); break;
            default: break;
        }
        if (best.Act.IsKan && best.Act.Kind != ActKind.OpenKan)
            list.Add(new("도라가 한 장 더 열리고 한 번 더 뽑음", $"났을 때 평균 {Explain.Points(best.WinPoints)}점, {If(other.Act)} {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));
        else if (other.Act.IsKan)
            list.Add(new("깡은 상대 도라도 늘림", $"깡하면 쏘일 확률 {Explain.Percent(other.DealInRate)}, {If(best.Act)} {Explain.Percent(best.DealInRate)}", Array.Empty<int>()));
        if (rank != null && !forRank && v.RoundIndex >= v.LastRound && list.Count < 3) list.Add(rank);
        // 원래(v3.10): 이유가 하나뿐이면 늘 "끝까지 두면 더 자주 남 · 화료 19%, 쏘임 14% ..." 를 덧붙였음 -> 바로 위 표의 숫자를 되풀이할 뿐이라 뺌
        if (list.Count == 0) list.Add(Outcome(best, other));
        return list.Take(3).ToList();
    }

    // 끝까지 둬 본 결과로 한 줄 (다른 이유가 모자랄 때)
    private static Reason Outcome(Choice best, Choice other)
    {
        string win = $"화료 {Explain.Percent(best.WinRate)}, 쏘임 {Explain.Percent(best.DealInRate)}. {If(other.Act)} 화료 {Explain.Percent(other.WinRate)}, 쏘임 {Explain.Percent(other.DealInRate)}";
        return best.WinRate - other.WinRate >= 0.01 ? new("끝까지 두면 더 자주 남", win, Array.Empty<int>())
            : other.DealInRate - best.DealInRate >= 0.01 ? new("끝까지 두면 덜 쏘임", win, Array.Empty<int>())
            : new(other.Behind <= Advice.Close ? "거의 같은 선택" : "평균 점수가 더 높음", win, Array.Empty<int>());
    }

    // 순위 때문에 갈리는 자리 (마지막 두세 국)
    private static Reason? Score(GameView v, Choice best, Choice other)
    {
        if (v.RoundIndex < v.LastRound - 2 || other.AverageRank - best.AverageRank < 0.05) return null;
        int me = v.Scores[0], rank = 1 + v.Scores.Skip(1).Count(s => s > me);
        int above = v.Scores.Skip(1).Where(s => s > me).DefaultIfEmpty(0).Min(), below = v.Scores.Skip(1).Where(s => s <= me).DefaultIfEmpty(0).Max();
        string gap = v.Scores.Skip(1).Contains(me) ? "같은 점수가 있음" : rank == 4 ? $"3위와 {above - me:#,0}점 차" : rank == 1 ? $"2위와 {me - below:#,0}점 차" : $"위로 {above - me:#,0}점, 아래로 {me - below:#,0}점 차";
        double last = other.Rank[3] - best.Rank[3], first = best.Rank[0] - other.Rank[0];
        string detail = last >= first
            ? $"4위로 끝날 확률 {Explain.Percent(best.Rank[3])}, {If(other.Act)} {Explain.Percent(other.Rank[3])}"
            : $"1위로 끝날 확률 {Explain.Percent(best.Rank[0])}, {If(other.Act)} {Explain.Percent(other.Rank[0])}";
        return new($"지금 {rank}위, {gap}", detail, Array.Empty<int>());
    }

    // ================= 리치 · 다마 =================
    private static (int[] Kinds, int Tiles) Wait(GameView v, int discard)
    {
        var c = Tiles.Counts(v.Hand);
        c[Tiles.Kind(discard)]--;
        var unseen = v.UnseenKinds();
        var kinds = Explain.Kinds(Shanten.Accepts(c, out _, 4 - v.Melds[0].Count)).Where(k => unseen[k] > 0).ToArray();
        return (kinds, kinds.Sum(k => unseen[k]));
    }

    private static void Riichi(GameView v, Choice best, Choice dama, List<Reason> list)
    {
        var (kinds, tiles) = Wait(v, best.Act.Tile);
        list.Add(new($"리치하면 났을 때 평균 {Explain.Points(best.WinPoints)}점, 다마는 {(dama.WinPoints > 0 ? Explain.Points(dama.WinPoints) + "점" : "거의 못 남")}",
            "리치 1판에 일발과 뒷도라가 더 붙음. 역이 없는 손도 론으로 날 수 있게 됨", Array.Empty<int>()));
        string win = best.WinRate < dama.WinRate - 0.02 ? $"상대가 접어서 화료는 {Explain.Percent(dama.WinRate)}에서 {Explain.Percent(best.WinRate)}로 줄지만, 났을 때 점수가 그보다 크게 늘어남"
            : best.DealInRate > dama.DealInRate + 0.005 ? $"뽑은 패를 그대로 버려야 해서 쏘일 확률은 {Explain.Percent(dama.DealInRate)}에서 {Explain.Percent(best.DealInRate)}로 늘지만 점수 이득이 더 큼"
            : "리치하면 다른 사람이 접어서 판이 조용해짐";
        list.Add(new($"{tiles}장 대기, 화료 확률 {Explain.Percent(best.WinRate)}", win, kinds));
    }

    private static void Dama(GameView v, Choice best, Choice riichi, List<Reason> list)
    {
        var (kinds, tiles) = Wait(v, best.Act.Tile);
        list.Add(new(best.WinRate >= riichi.WinRate + 0.01 ? $"조용히 기다리면 더 자주 남" : "리치 안 해도 충분함",
            $"다마 화료 {Explain.Percent(best.WinRate)}, 리치 {Explain.Percent(riichi.WinRate)}. 리치하면 상대가 접어서 론이 줄어듦", Array.Empty<int>()));
        list.Add(new($"{tiles}장 대기", $"더 좋은 모양이 오면 바꿀 수 있고, 위험하면 접을 수도 있음. 쏘일 확률 {Explain.Percent(best.DealInRate)}, 리치하면 {Explain.Percent(riichi.DealInRate)}", kinds));
    }

    // ================= 버림패 둘 비교 =================
    private static void Discards(Coach coach, Choice best, Choice other, List<Reason> list)
    {
        var v = coach.View;
        int b = best.Act.Tile, o = other.Act.Tile;
        var unseen = v.UnseenKinds();
        var (sb, ab) = Reach(v, b);
        var (so, ao) = Reach(v, o);
        int tb = Explain.Kinds(ab).Sum(k => unseen[k]), to = Explain.Kinds(ao).Sum(k => unseen[k]);

        // 접을 자리인지: 누가 리치했고 내 손은 멀거나 느림
        int threat = Enumerable.Range(1, 3).Where(q => v.Riichi[q]).OrderByDescending(q => coach.Danger(q)!.Rate(Tiles.Kind(o)) - coach.Danger(q)!.Rate(Tiles.Kind(b))).FirstOrDefault();
        if (threat > 0)
        {
            var map = coach.Danger(threat)!;
            double rb = map.Rate(Tiles.Kind(b)), ro = map.Rate(Tiles.Kind(o));
            if (ro - rb >= 0.012)
            {
                bool fold = best.WinRate < 0.08;
                if (fold) list.Add(new("지금은 접을 손", $"{(sb == 0 ? "텐파이지만" : sb >= NoWay ? "만들 수 있는 역이 없어서" : $"텐파이까지 {sb}장 남아서")} 밀어도 화료 {Explain.Percent(Math.Max(best.WinRate, other.WinRate))}뿐. 쏘이면 {(v.WindOf(threat) == Tiles.East ? "오야라 평균 8,800점" : "평균 5,900점")}쯤 잃음", Array.Empty<int>()));
                list.Add(Safe(coach, best, threat));
                list.Add(Explain.WhyDanger(map, o, threat));
                return;
            }
            if (rb - ro >= 0.012 && sb < NoWay)
                list.Add(new($"{Tiles.Particle(Explain.N(b), "은", "는")} {Explain.Percent(rb)} 위험하지만 밀 값어치가 있음",
                    sb == 0 ? $"텐파이라 {tb}장 대기. 화료 확률 {Explain.Percent(best.WinRate)}, 났을 때 평균 {Explain.Points(best.WinPoints)}점" : $"텐파이까지 {sb}장, 받는 패 {tb}장, 났을 때 {Explain.Points(best.WinPoints)}점",      // 옆에 패가 아홉 장까지 놓여서 짧게
                    Explain.Kinds(ab).Where(k => unseen[k] > 0).Take(9).ToArray()));
        }

        if (so >= NoWay && sb < NoWay)
            list.Add(new($"{Explain.Drop(o)} 역이 없어짐", "한 번 울었으니 역이 있어야 나는데, 남은 패로 만들 수 있는 역이 없음", Array.Empty<int>()));
        else if (so > sb)
            list.Add(Explain.Back(b, sb, tb, o, so));
        else if (sb == so && tb - to >= 2)
        {
            var lost = Explain.Kinds(ab & ~ao).Where(k => unseen[k] > 0).ToArray();
            list.Add(new(sb == 0 ? $"대기가 {tb - to}장 더 많음" : $"받는 패가 {tb - to}장 더 많음", $"{Explain.Drop(b)} {tb}장, {Explain.Drop(o)} {to}장", lost.Take(9).ToArray()));
        }
        else if (sb > so && sb < NoWay)
            list.Add(new("한 걸음 돌아가지만 더 좋은 손", $"{Explain.Drop(o)} 텐파이는 빠르지만 났을 때 {Explain.Points(other.WinPoints)}점, {Explain.Drop(b)} {Explain.Points(best.WinPoints)}점", Array.Empty<int>()));

        int db = v.DoraCount(b), dO = v.DoraCount(o);
        if (dO > db && best.WinPoints > other.WinPoints * 1.03)
            list.Add(new($"{Tiles.Particle(Explain.N(o), "은", "는")} {(Tiles.IsRed(o) && dO == 1 ? "적도라" : "도라")}", $"버리면 {dO - db}판이 사라짐. 났을 때 평균 {Explain.Points(best.WinPoints)}점, {Explain.Drop(o)} {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));
        else if (best.WinPoints > other.WinPoints * 1.05 && other.WinPoints > 0 && MoreOften(best, other) is { } yaku)
            list.Add(new($"{Tiles.Particle(yaku.Name, "이", "가")} 더 자주 붙음", $"났을 때 {Explain.Percent(yaku.Mine)}, {Explain.Drop(o)} {Explain.Percent(yaku.Theirs)}. 평균 {Explain.Points(best.WinPoints)}점과 {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));
        else if (best.WinPoints > other.WinPoints * 1.1 && other.WinPoints > 0)
            list.Add(new("났을 때 점수가 더 높음", $"평균 {Explain.Points(best.WinPoints)}점, {Explain.Drop(o)} {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));

        if (list.Count < 2 && v.Closed && v.Hand.Count == 14 && ProblemMaker.IsLoner(v, b) && !ProblemMaker.IsLoner(v, o))
            list.Add(new($"{Tiles.Particle(Explain.N(b), "은", "는")} 외톨이", Tiles.IsHonor(Tiles.Kind(b)) ? "자패는 옆 숫자가 없어서 같은 패가 와야만 쓸모가 생김" : "옆에 이어지는 패가 없어서 몸통이 되려면 두 장이 더 와야 함", Array.Empty<int>()));
        if (list.Count < 2 && other.FirstRisk - best.FirstRisk >= 0.02)
            list.Add(new($"{Tiles.Particle(Explain.N(o), "이", "가")} 바로 쏘일 확률 {Explain.Percent(other.FirstRisk)}", $"{Tiles.Particle(Explain.N(b), "은", "는")} {Explain.Percent(best.FirstRisk)}. 리치 안 한 사람도 텐파이일 수 있음", Array.Empty<int>()));
    }

    // 추천대로 두면 났을 때 뚜렷이 더 자주 붙는 역. 난 횟수가 적어서 생긴 차이(오차 세 배 안)는 뺌
    private static (string Name, double Mine, double Theirs)? MoreOften(Choice best, Choice other)
    {
        Outlook a = best.Outlook, b = other.Outlook;
        if (!a.Clear || !b.Clear) return null;
        var (name, mine) = a.Yaku.MaxBy(y => y.Rate - b.Rate(y.Name));
        double theirs = b.Rate(name), noise = Math.Sqrt(mine * (1 - mine) / a.Wins + theirs * (1 - theirs) / b.Wins);
        return mine - theirs >= Math.Max(0.15, 3 * noise) ? (name, mine, theirs) : null;
    }

    // 버릴 패가 덜 위험한 까닭. 위험 지도는 리치한 사람 하나씩이라, 나머지에게는 어떤지도 이어서 적음
    //  원래(v3.9.2): 한 사람 것만 적었음 -> "론을 못 함" 이라는데 손패 밑에는 2.9% 로 나오는 자리가 있었음 (리치 안 하고 두 번 운 오야 몫)
    private static Reason Safe(Coach coach, Choice best, int threat)
    {
        var v = coach.View;
        int k = Tiles.Kind(best.Act.Tile);
        var more = new List<string>();
        foreach (int q in Enumerable.Range(1, 3).Where(q => q != threat && v.Riichi[q]))
            more.Add(coach.Danger(q)!.IsSafe(k) ? $"{Explain.SeatName(q)}에게도 현물" : $"{Explain.SeatName(q)}에게는 {Explain.Percent(coach.Danger(q)!.Rate(k))}");
        if (best.Quiet.Rate >= 0.005) more.Add($"리치 안 한 {Explain.SeatName(best.Quiet.Seat)}에게는 {Explain.Percent(best.Quiet.Rate)}");
        var why = Explain.WhySafe(v, coach.Danger(threat)!, threat, best.Act.Tile, more.Count > 0);
        return more.Count == 0 ? why : why with { Detail = $"{why.Detail}. {string.Join(", ", more)}" };
    }

    private const int NoWay = 9;            // 역이 남는 길이 없음 (Policy.Settle)

    // 버린 뒤 샹텐과 받는 패 (울었으면 역이 남는 길로만 셈). discard -1 = 버릴 것 없이 지금 손 13장 그대로
    internal static (int Shanten, ulong Accepts) Reach(GameView v, int discard)
    {
        // 안 운 손은 모양 그대로: 역은 리치로 됨
        //  원래(v3.10): 두는 법(Settle)이 쓰는 값을 그대로 썼음 -> 혼일색처럼 돌아가는 길까지 섞여서, 열 번에 한 번은 텐파이까지 한 장 더 멀다고 나왔음
        if (v.Closed)
        {
            var c = Tiles.Counts(v.Hand);
            if (discard >= 0) c[Tiles.Kind(discard)]--;
            ulong shape = Shanten.Accepts(c, out int sh, 4 - v.Melds[0].Count);
            return (sh, shape);
        }
        var seats = new Player[] { new(), new(), new(), new() };
        var board = new Board();
        Bot.Load(v, seats, board);
        if (discard >= 0) seats[0].Remove(discard);
        new Policy().Settle(seats[0], board);
        return (seats[0].Shanten, seats[0].Accepts);
    }

    // 상대 차례에 보여 줄 내 손 13장 (v3.11): 텐파이까지 몇 장, 어떤 패가 오면 한 걸음 가까워지는지(텐파이면 대기), 그 패가 안 보이는 곳에 몇 장 남았는지
    //  Shanten -1 = 남은 패로 만들 수 있는 역이 없음
    public static (int Shanten, IReadOnlyList<int> Kinds, int Tiles) Standing(GameView v)
    {
        if (v.Hand.Count % 3 != 1) throw new ArgumentException("내 차례의 손");
        var (sh, accepts) = Reach(v, -1);
        if (sh >= NoWay) return (-1, Array.Empty<int>(), 0);
        var unseen = v.UnseenKinds();
        var kinds = Explain.Kinds(accepts).Where(k => unseen[k] > 0).ToArray();
        return (sh, kinds, kinds.Sum(k => unseen[k]));
    }

    // ================= 울기 =================
    private static string YakuOf(GameView v, Act call)
    {
        int k = Tiles.Kind(call.Tile);
        if (call.Kind != ActKind.Chi && (Tiles.IsDragon(k) || k == v.RoundWind || k == v.SeatWind)) return $"{Tiles.Particle(Explain.N(k), "은", "는")} 역패라 이걸로 역이 생김";
        var melds = v.Melds[0].Where(m => m.Open).ToList();
        if (melds.Any(m => !m.Run && (Tiles.IsDragon(m.Kind) || m.Kind == v.RoundWind || m.Kind == v.SeatWind))) return "역패가 이미 있어서 아무 모양이나 됨";
        int own = Enumerable.Range(27, 7).FirstOrDefault(x => (Tiles.IsDragon(x) || x == v.RoundWind || x == v.SeatWind) && v.Hand.Count(t => Tiles.Kind(t) == x) >= 3, -1);
        if (own >= 0) return $"{Tiles.Particle(Explain.N(own), "이", "가")} 이미 세 장이라 역이 있음";
        int pair = Enumerable.Range(27, 7).FirstOrDefault(x => (Tiles.IsDragon(x) || x == v.RoundWind || x == v.SeatWind) && v.Hand.Count(t => Tiles.Kind(t) == x) == 2, -1);
        if (pair >= 0) return $"{Tiles.Particle(Explain.N(pair), "이", "가")} 두 장 있어서 한 장만 더 오면 역이 생김";
        var used = v.Hand.Select(Tiles.Kind).Append(k).Concat(melds.SelectMany(m => m.Tiles).Select(Tiles.Kind)).ToArray();
        if (used.Count(Tiles.IsYaochu) <= 3 && !Tiles.IsYaochu(k) && (call.Kind != ActKind.Chi || !Tiles.IsYaochu(Tiles.Kind(call.A)) && !Tiles.IsYaochu(Tiles.Kind(call.B)))) return "1·9와 자패를 안 쓰는 탕야오로 감";
        var suits = used.Where(x => x < 27).GroupBy(x => x / 9).OrderByDescending(g => g.Count()).ToArray();
        if (suits.Length > 0 && used.Length - suits[0].Count() - used.Count(Tiles.IsHonor) <= 3) return "한 가지 색으로 모으는 혼일색으로 감";
        return "역이 남는 모양";
    }

    private static void Call(GameView v, Choice best, Choice pass, List<Reason> list)
    {
        list.Add(new($"{If(best.Act)} 화료 확률이 {Explain.Percent(pass.WinRate)}에서 {Explain.Percent(best.WinRate)}로 {(best.WinRate >= pass.WinRate ? "오름" : "줆")}", YakuOf(v, best.Act), Array.Empty<int>()));
        if (v.Closed && pass.WinPoints > best.WinPoints * 1.05)
            list.Add(new("싸지지만 빠른 게 더 이득", $"리치를 못 해서 났을 때 점수는 {Explain.Points(pass.WinPoints)}점에서 {Explain.Points(best.WinPoints)}점으로 줆", Array.Empty<int>()));
        else if (best.WinPoints >= pass.WinPoints)
            list.Add(new("울어도 점수가 안 깎임", $"났을 때 평균 {Explain.Points(best.WinPoints)}점, 넘기면 {Explain.Points(pass.WinPoints)}점", Array.Empty<int>()));
    }

    private static void Pass(GameView v, Choice best, Choice call, List<Reason> list)
    {
        if (call.WinRate < 0.02 && best.WinRate >= 0.02)
            list.Add(new("울면 역이 없음", $"역패, 탕야오, 한 색 어느 쪽으로도 멀어서 화료 확률이 {Explain.Percent(best.WinRate)}에서 {Explain.Percent(call.WinRate)}로 떨어짐", Array.Empty<int>()));
        else if (call.WinRate <= best.WinRate + 0.015)
            list.Add(new("울어도 더 자주 나지 않음", $"화료 확률 {Explain.Percent(best.WinRate)}, {If(call.Act)} {Explain.Percent(call.WinRate)}" + (v.Closed ? ". 울면 리치를 못 해서 역을 따로 만들어야 함" : ""), Array.Empty<int>()));
        else
            list.Add(new("빨라지는 것보다 싸지는 게 더 큼", $"{If(call.Act)} 화료는 {Explain.Percent(best.WinRate)}에서 {Explain.Percent(call.WinRate)}로 늘지만, 났을 때 {Explain.Points(best.WinPoints)}점이 {Explain.Points(call.WinPoints)}점이 됨", Array.Empty<int>()));
        if (call.DealInRate - best.DealInRate >= 0.015)
            list.Add(new("손패가 줄면 지키기 어려움", $"버릴 수 있는 패가 적어져서 쏘일 확률이 {Explain.Percent(best.DealInRate)}에서 {Explain.Percent(call.DealInRate)}로 늘어남", Array.Empty<int>()));
    }
}
