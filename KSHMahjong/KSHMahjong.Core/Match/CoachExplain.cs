namespace KshMahjong.Core;

// 대국 훈수의 이유 글: 추천과 다른 선택 하나를 비교해서 "왜" 를 두세 줄로. 전부 계산에서 나온 값만 씀
//  v3.12: 추천은 강한 AI 가 고르므로, 끝까지 둬 본 숫자가 추천 편이 아닐 때도 있음 -> 숫자를 대는 이유는 그 숫자가 정말 추천 쪽이 나을 때만
public static class CoachExplain
{
    // 선택 이름: "8만 버리기", "리치하고 8만 버리기", "퐁"
    public static string Name(Act a) => a.Kind switch
    {
        ActKind.Discard => Explain.N(a.Tile) + " 버리기",
        ActKind.Riichi => $"리치하고 {Explain.N(a.Tile)} 버리기",       // 원래(v3.12): "8만 버리고 리치" -> 리치를 하는지 마는지가 맨 뒤에 있어서 한눈에 안 들어옴
        ActKind.Tsumo => "쯔모",
        ActKind.Ron => "론",
        ActKind.Pon => "퐁",
        ActKind.Chi => $"{Tiles.Particle(Pair(a), "으로", "로")} 치",
        ActKind.NineKinds => "구종구패로 유국",
        ActKind.Pass => "넘기기",
        _ => "깡",
    };

    // 리치할 수 있는 자리에서는 리치를 하는지 마는지부터 말함 (v3.13): "리치하고 " / "리치하지 말고 ". 다른 자리는 빈 글
    //  원래(v3.12): 버릴 바로 그 패로 리치할 수 있을 때만 "리치 말고". 다른 패로 리치할 수 있는 자리는 그냥 "8만 버리기" 라서, 리치 단추를 눌러야 하는지 헷갈렸음
    public static string Lead(Act a, Ask ask) => !ask.Can(ActKind.Riichi) ? "" : a.Kind switch { ActKind.Riichi => "리치하고 ", ActKind.Discard => "리치하지 말고 ", _ => "" };

    // 리치 말까지 붙인 이름: "리치하고 8만 버리기", "리치하지 말고 8만 버리기"
    public static string Name(Act a, Ask ask) => a.Kind == ActKind.Riichi ? Name(a) : Lead(a, ask) + Name(a);

    // 비교 표의 한 줄 이름 (v3.13): "리치하고 7만", "리치 말고 7만". 리치할 수 없는 자리는 짧은 이름 그대로.  원래(v3.12): "7만 리치", "7만 다마"
    public static string Label(Act a, Ask ask) => !ask.Can(ActKind.Riichi) ? Short(a) : a.Kind switch
    {
        ActKind.Riichi => "리치하고 " + Explain.N(a.Tile),
        ActKind.Discard => "리치 말고 " + Explain.N(a.Tile),
        _ => Short(a),
    };

    // 이유 머리글에서 견주는 것 (v3.13): "리치 안 하는 것", "리치 말고 3만 버리는 것", "3만"
    public static string Against(Act other, Act best, Ask ask) => !ask.Can(ActKind.Riichi) || !other.IsDiscard ? Short(other)
        : other.Tile == best.Tile && best.IsDiscard ? other.Kind == ActKind.Riichi ? "리치하는 것" : "리치 안 하는 것"
        : Label(other, ask) + " 버리는 것";

    // 고른 것보다 나은 추천 (v3.13): "6삭이", "리치하는 게", "리치 안 하는 게", "리치하고 6삭이", "리치 말고 6삭이" (뒤에 "나음" 을 붙여 씀)
    public static string Better(Act mine, Act best)
    {
        bool did = mine.Kind == ActKind.Riichi, should = best.Kind == ActKind.Riichi;
        if (mine.IsDiscard && best.IsDiscard && did != should)
            return mine.Tile == best.Tile ? should ? "리치하는 게" : "리치 안 하는 게" : (should ? "리치하고 " : "리치 말고 ") + Tiles.Particle(Explain.N(best.Tile), "이", "가");
        return Tiles.Particle(Short(best), "이", "가");
    }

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
            ?? advice.Choices.Skip(1).Take(3).FirstOrDefault(x => !advice.IsGood(x))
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
                // 원래(v3.11): "거의 같은 선택 · 화료 15%, 치하면 8.4%. 비슷하면 안 우는 쪽 ..." -> 고수가 갈리는 것이지 화료가 같은 것은 아님
                list.Add(new("고수도 갈리는 자리", $"넘기기 {Explain.Percent(best.Pick)}, {Short(other.Act)} {Explain.Percent(other.Pick)}. 안 울면 손패가 남아서 나중에 리치도 하고 지키기도 쉬움", Array.Empty<int>()));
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
        if (list.Count == 0) list.Add(Outcome(advice, best, other));
        return list.Take(3).ToList();
    }

    // 끝까지 둬 본 결과로 한 줄 (다른 이유가 모자랄 때)
    private static Reason Outcome(Advice advice, Choice best, Choice other)
    {
        string win = $"화료 {Explain.Percent(best.WinRate)}, 쏘임 {Explain.Percent(best.DealInRate)}. {If(other.Act)} 화료 {Explain.Percent(other.WinRate)}, 쏘임 {Explain.Percent(other.DealInRate)}";
        // 1,600번 둬 본 비율은 1%p 쯤은 우연으로도 갈림 -> 그보다 뚜렷할 때만 까닭으로 댐
        return best.WinRate - other.WinRate >= 0.018 ? new("끝까지 두면 더 자주 남", win, Array.Empty<int>())
            : other.DealInRate - best.DealInRate >= 0.015 ? new("끝까지 두면 덜 쏘임", win, Array.Empty<int>())
            : other.Behind >= Math.Max(60, 2 * other.Error) ? new("평균 점수가 더 높음", win, Array.Empty<int>())      // 원래(v3.11): 90점 안이면 "거의 같은 선택", 넘으면 이것
            : advice.IsGood(other) ? new("거의 같은 선택", $"고수도 갈리는 자리. {Explain.Percent(best.Pick)}와 {Explain.Percent(other.Pick)}", Array.Empty<int>())
            : new(Leans(best), $"{If(other.Act)} 끝까지 둔 숫자는 비슷하지만, 고르는 사람은 {Explain.Percent(other.Pick)}뿐", Array.Empty<int>());
    }

    private static string Leans(Choice best) => $"고수는 {(best.Pick >= 0.6 ? "거의 이쪽" : "이쪽을 더 고름")} ({Explain.Percent(best.Pick)})";

    // 났을 때 평균 점수가 정말 더 높은지. 난 횟수가 적으면 평균도 흔들림 (난 점수의 흩어짐은 평균의 0.75배쯤) -> 그 흔들림보다 커야 함
    private static bool Richer(Choice a, Choice b, double times)
    {
        double na = a.WinRate * a.Runs, nb = b.WinRate * b.Runs;
        if (na < 20 || nb < 20 || a.WinPoints <= b.WinPoints * times) return false;
        return a.WinPoints - b.WinPoints >= 1.5 * 0.75 * Math.Sqrt(a.WinPoints * a.WinPoints / na + b.WinPoints * b.WinPoints / nb);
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
        // 다마로는 역이 없는 손은 모양이 바뀐 비싼 손으로만 나서 평균 점수가 리치와 비슷하게 나오기도 함 -> 그때는 나는 횟수를 댐 (원래 v3.11: 늘 점수)
        if (dama.WinPoints == 0 || best.WinPoints > dama.WinPoints * 1.03)
            list.Add(new($"리치하면 났을 때 평균 {Explain.Points(best.WinPoints)}점, 안 하면 {(dama.WinPoints > 0 ? Explain.Points(dama.WinPoints) + "점" : "거의 못 남")}",       // 원래(v3.12): "다마는"
                "리치 1판에 일발과 뒷도라가 더 붙음. 역이 없는 손도 론으로 날 수 있게 됨", Array.Empty<int>()));
        else if (best.WinRate > dama.WinRate + 0.015)
            list.Add(new($"리치하면 화료 {Explain.Percent(best.WinRate)}, 안 하면 {Explain.Percent(dama.WinRate)}", "리치가 역이 되어서 기다리는 패가 나오면 바로 론할 수 있음", Array.Empty<int>()));
        else list.Add(new(Leans(best), "리치하면 1판이 늘고, 다른 사람은 접느라 손이 느려짐", Array.Empty<int>()));
        string win = best.WinRate < dama.WinRate - 0.02 ? $"상대가 접어서 화료는 {Explain.Percent(dama.WinRate)}에서 {Explain.Percent(best.WinRate)}로 줄지만, " + (best.WinRate * best.WinPoints > dama.WinRate * dama.WinPoints ? "났을 때 점수가 그보다 크게 늘어남" : "상대를 접게 만드는 값어치도 있음")
            : best.DealInRate > dama.DealInRate + 0.005 ? $"뽑은 패를 그대로 버려야 해서 쏘일 확률은 {Explain.Percent(dama.DealInRate)}에서 {Explain.Percent(best.DealInRate)}로 늘지만 점수 이득이 더 큼"
            : "리치하면 다른 사람이 접어서 판이 조용해짐";
        list.Add(new($"{tiles}장 대기, 화료 확률 {Explain.Percent(best.WinRate)}", win, kinds));
    }

    private static void Dama(GameView v, Choice best, Choice riichi, List<Reason> list)
    {
        var (kinds, tiles) = Wait(v, best.Act.Tile);
        list.Add(new(best.WinRate >= riichi.WinRate + 0.01 ? "조용히 기다리면(다마) 더 자주 남" : "리치 안 해도(다마) 충분함",
            $"화료 {Explain.Percent(best.WinRate)}, 리치하면 {Explain.Percent(riichi.WinRate)}. 리치하면 상대가 접어서 론이 줄어듦", Array.Empty<int>()));     // 원래(v3.12): "다마 화료 40%, 리치 35%"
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

        if (Drawn(v, best, other) is { } drawn) list.Add(drawn);
        else if (so >= NoWay && sb < NoWay)
            list.Add(new($"{Explain.Drop(o)} 역이 없어짐", "한 번 울었으니 역이 있어야 나는데, 남은 패로 만들 수 있는 역이 없음", Array.Empty<int>()));
        else if (so > sb)
            list.Add(Explain.Back(b, sb, tb, o, so));
        else if (sb == so && tb - to >= Math.Max(2, tb * 0.06))        // 원래(v3.11): 두 장만 많아도. 아직 먼 손은 90장 넘게 받아서 두세 장은 차이가 아님
        {
            var lost = Explain.Kinds(ab & ~ao).Where(k => unseen[k] > 0).ToArray();
            list.Add(new(sb == 0 ? $"대기가 {tb - to}장 더 많음" : $"받는 패가 {tb - to}장 더 많음", $"{Explain.Drop(b)} {tb}장, {Explain.Drop(o)} {to}장", lost.Take(9).ToArray()));
        }
        else if (OneSuit(v, best, other) is { } suit) list.Add(suit);
        else if (sb > so && sb < NoWay)
            list.Add(Richer(best, other, 1.03)
                ? new("한 걸음 돌아가지만 더 좋은 손", $"{Explain.Drop(o)} 텐파이는 빠르지만 났을 때 {Explain.Points(other.WinPoints)}점, {Explain.Drop(b)} {Explain.Points(best.WinPoints)}점", Array.Empty<int>())
                : new("한 걸음 돌아가는 쪽", other.FirstRisk > best.FirstRisk + 0.005 ? $"{Explain.Drop(o)} 텐파이는 빠르지만 바로 쏘일 확률 {Explain.Percent(other.FirstRisk)}. {Tiles.Particle(Explain.N(b), "은", "는")} {Explain.Percent(best.FirstRisk)}" : $"{Explain.Drop(o)} 텐파이까지 {so}장, {Explain.Drop(b)} {sb}장. 빠르기보다 모양을 고름", Array.Empty<int>()));

        int db = v.DoraCount(b), dO = v.DoraCount(o);
        if (dO > db && !Richer(other, best, 1))         // 도라를 버리는 쪽이 오히려 비싼 손(한 색으로 가는 길 따위)이면 할 말이 아님. 평균 점수는 차이가 뚜렷할 때만 붙임
            list.Add(new($"{Tiles.Particle(Explain.N(o), "은", "는")} {(Tiles.IsRed(o) && dO == 1 ? "적도라" : "도라")}", $"버리면 {dO - db}판이 사라짐" + (Richer(best, other, 1.03) ? $". 났을 때 평균 {Explain.Points(best.WinPoints)}점, {Explain.Drop(o)} {Explain.Points(other.WinPoints)}점" : ""), Array.Empty<int>()));
        else if (best.WinPoints > other.WinPoints * 1.05 && other.WinPoints > 0 && MoreOften(best, other) is { } yaku)
            list.Add(new($"{Tiles.Particle(yaku.Name, "이", "가")} 더 자주 붙음", $"났을 때 {Explain.Percent(yaku.Mine)}, {Explain.Drop(o)} {Explain.Percent(yaku.Theirs)}. 평균 {Explain.Points(best.WinPoints)}점과 {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));
        else if (Richer(best, other, 1.1))
            list.Add(new("났을 때 점수가 더 높음", $"평균 {Explain.Points(best.WinPoints)}점, {Explain.Drop(o)} {Explain.Points(other.WinPoints)}점", Array.Empty<int>()));

        if (list.Count < 2 && v.Closed && v.Hand.Count == 14) Alone(v, b, o, unseen, list);
        if (list.Count < 2 && other.FirstRisk - best.FirstRisk >= 0.02)
            list.Add(new($"{Tiles.Particle(Explain.N(o), "이", "가")} 바로 쏘일 확률 {Explain.Percent(other.FirstRisk)}", $"{Tiles.Particle(Explain.N(b), "은", "는")} {Explain.Percent(best.FirstRisk)}. 리치 안 한 사람도 텐파이일 수 있음", Array.Empty<int>()));
    }

    // 날 가망은 거의 없고 유국까지 갈 자리 (v3.12): 역이 없어도 모양만 텐파이면 노텐인 사람에게서 점수를 받음. 고수는 여기까지 챙김
    private static Reason? Drawn(GameView v, Choice best, Choice other)
    {
        if (best.WinRate >= 0.05 || best.DrawRate < 0.4 || v.WallLeft > 24) return null;
        int b = Shape(v, best.Act), o = Shape(v, other.Act);
        if (b >= o || b > 1) return null;
        return new(b == 0 ? "텐파이로 유국하기" : "유국 전에 텐파이를 노림", $"날 가망은 거의 없어도 유국할 때 텐파이면 노텐인 사람에게서 점수를 받음. {If(best.Act)} {(b == 0 ? "텐파이" : "1장 남음")}, {If(other.Act)} {o}장 남음", Array.Empty<int>());
    }

    // 이걸 고른 뒤 텐파이까지 몇 장인지. 역은 안 따지고 모양만
    private static int Shape(GameView v, Act a)
    {
        var c = Tiles.Counts(v.Hand);
        int sets = 4 - v.Melds[0].Count;
        if (a.Kind is ActKind.Chi or ActKind.Pon)
        {
            c[Tiles.Kind(a.A)]--;
            c[Tiles.Kind(a.B)]--;
            return Shanten.Normal(c, sets - 1);
        }
        if (a.IsDiscard) c[Tiles.Kind(a.Tile)]--;
        Shanten.Accepts(c, out int shanten, sets);
        return shanten;
    }

    // 한 가지 색으로 모으는 중 (v3.12): 그 색과 자패가 아홉 장 넘고, 추천은 그 밖의 패, 다른 쪽은 그 안의 패. 혼일색·청일색으로 정말 나는 손일 때만
    //  빠르기만 보면 한 걸음 돌아가는 것처럼 보이는 자리의 까닭은 거의 이것임
    private static Reason? OneSuit(GameView v, Choice best, Choice other)
    {
        int b = Tiles.Kind(best.Act.Tile), o = Tiles.Kind(other.Act.Tile);
        if (Tiles.IsHonor(b) || !best.Outlook.Clear) return null;
        double rate = best.Outlook.Rate("혼일색") + best.Outlook.Rate("청일색");
        if (rate < 0.25) return null;
        var mine = v.Hand.Concat(v.Melds[0].SelectMany(m => m.Tiles)).Select(Tiles.Kind).ToArray();
        for (int s = 0; s < 3; s++)
        {
            bool In(int k) => Tiles.IsHonor(k) || Tiles.Suit(k) == s;
            int n = mine.Count(In);
            if (n >= 9 && !In(b) && In(o)) return new($"{"만통삭"[s]}수와 자패가 {n}장", $"한 색으로 모으는 손. 났을 때 {Explain.Percent(rate)}는 혼일색이나 청일색이라, {Tiles.Particle(Explain.N(other.Act.Tile), "은", "는")} 남겨 둠", Array.Empty<int>());
        }
        return null;
    }

    // 둘 다 지금은 텐파이에 도움이 안 되는 패일 때 어느 쪽부터인지 (v3.12): 초반 버리기의 까닭은 거의 이것임
    //  원래(v3.11): 추천만 외톨이일 때 "외톨이" 한 가지. 둘 다 외톨이면(북과 6통) 할 말이 없었음
    private static void Alone(GameView v, int b, int o, int[] unseen, List<Reason> list)
    {
        int kb = Tiles.Kind(b), ko = Tiles.Kind(o), lb = Links(unseen, kb), lo = Links(unseen, ko);
        bool alone = ProblemMaker.IsLoner(v, b), both = alone && ProblemMaker.IsLoner(v, o);
        bool Yakuhai(int k) => Tiles.IsDragon(k) || k >= Tiles.East && (k == v.RoundWind || k == v.SeatWind);
        string nb = Explain.N(b), no = Explain.N(o);
        if (alone && !both)
            list.Add(new($"{Tiles.Particle(nb, "은", "는")} 외톨이", Tiles.IsHonor(kb) ? "자패는 옆 숫자가 없어서 같은 패가 와야만 쓸모가 생김" : "옆에 이어지는 패가 없어서 몸통이 되려면 두 장이 더 와야 함", Array.Empty<int>()));
        else if (both && lo - lb >= 4)
            list.Add(new($"{Tiles.Particle(nb, "은", "는")} 이어질 패가 {lb}장뿐", $"{Tiles.Particle(no, "은", "는")} {Around(ko)} {lo}장 가운데 하나만 와도 몸통 재료가 됨", Array.Empty<int>()));
        else if (both && Yakuhai(ko) && !Yakuhai(kb) && unseen[ko] >= 2)       // 겹칠 것 한 장, 퐁할 것 한 장
            list.Add(Tiles.IsHonor(kb) ? new($"{Tiles.Particle(nb, "은", "는")} 겹쳐도 역이 안 됨", $"{Tiles.Particle(no, "은", "는")} 한 장만 겹치면 퐁해서 역을 만들 수 있음", Array.Empty<int>())
                : new($"{Tiles.Particle(no, "은", "는")} 겹치면 역이 되는 패", $"한 장만 더 오면 퐁해서 역을 만들 수 있음. {Tiles.Particle(nb, "은", "는")} 몸통이 돼도 역은 안 생김", Array.Empty<int>()));
        else if (both && Tiles.IsHonor(kb) && Tiles.IsHonor(ko) && Yakuhai(kb) && !Yakuhai(ko))
            list.Add(new($"{Tiles.Particle(nb, "은", "는")} 남에게도 역이 되는 패", "늦게 버릴수록 두 장 모은 사람이 퐁하기 쉬움. 버릴 거면 일찍", Array.Empty<int>()));
        else if (both && Tiles.IsHonor(kb) && Tiles.IsHonor(ko) && lb < lo)
            list.Add(new($"{Tiles.Particle(nb, "은", "는")} 겹칠 패가 {(lb == 0 ? "없음" : $"{lb}장뿐")}", $"{Tiles.Particle(no, "은", "는")} 아직 {lo}장 남음. 외톨이 자패끼리면 적게 남은 쪽부터", Array.Empty<int>()));
        if (list.Count >= 2) return;

        // 도라가 이어질 자리인지
        int Dora(int k) => k >= 27 ? -1 : v.DoraIndicators.Select(Tiles.DoraFrom).FirstOrDefault(d => d < 27 && d / 9 == k / 9 && d != k && Math.Abs(d - k) <= 2 && unseen[d] > 0, -1);
        if (Dora(ko) is >= 0 and var near && Dora(kb) < 0)
            list.Add(new($"{Tiles.Particle(no, "은", "는")} 도라 {Explain.N(near)} 옆", "도라가 오면 바로 이어 붙일 수 있음", Array.Empty<int>()));
        // 많이 보인 자패는 누가 리치해도 버릴 수 있어서 손에 쥐고 감
        else if (Tiles.IsHonor(ko) && (!Tiles.IsHonor(kb) || unseen[kb] >= 2) && v.Turn >= 5 && unseen[ko] <= 1)
            list.Add(new($"{Tiles.Particle(no, "은", "는")} 안전패로 쥐고 감", $"{4 - unseen[ko]}장이 보여서 누가 리치해도 거의 안 쏘임. {Tiles.Particle(nb, "은", "는")} 늦게 버릴수록 위험해짐", Array.Empty<int>()));
    }

    // 이 패와 이어질 수 있는 패(같은 패, 옆, 하나 건너)가 안 보이는 곳에 몇 장 남았는지
    private static int Links(int[] unseen, int k)
    {
        if (k >= 27) return unseen[k];
        int n = 0;
        for (int d = -2; d <= 2; d++) if (k % 9 + d is >= 0 and <= 8) n += unseen[k + d];
        return n;
    }

    // "4~8통"
    private static string Around(int k) => k >= 27 ? Explain.N(k) : $"{Math.Max(1, k % 9 - 1)}~{Explain.N(k / 9 * 9 + Math.Min(8, k % 9 + 2))}";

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
        if (best.WinRate < 0.03)
        {
            list.Add(Drawn(v, best, pass) ?? new(Leans(best), $"어느 쪽이든 나기 어려운 자리. 화료 {Explain.Percent(best.WinRate)}, 넘기면 {Explain.Percent(pass.WinRate)}", Array.Empty<int>()));
            return;
        }
        // 원래(v3.11): 줄어들 때도 "...로 줆" 을 첫째 이유로 댔음
        list.Add(best.WinRate >= pass.WinRate
            ? new($"{If(best.Act)} 화료 확률이 {Explain.Percent(pass.WinRate)}에서 {Explain.Percent(best.WinRate)}로 오름", YakuOf(v, best.Act), Array.Empty<int>())
            : new(Leans(best), $"{YakuOf(v, best.Act)}. 화료는 {Explain.Percent(best.WinRate)}, 넘기면 {Explain.Percent(pass.WinRate)}", Array.Empty<int>()));
        if (v.Closed && best.WinRate > pass.WinRate && pass.WinPoints > best.WinPoints * 1.05)
            list.Add(new("싸지지만 빠른 게 더 이득", $"리치를 못 해서 났을 때 점수는 {Explain.Points(pass.WinPoints)}점에서 {Explain.Points(best.WinPoints)}점으로 줆", Array.Empty<int>()));
        else if (best.WinPoints >= pass.WinPoints && best.WinRate * best.Runs >= 20 && pass.WinRate * pass.Runs >= 20)
            list.Add(new("울어도 점수가 안 깎임", $"났을 때 평균 {Explain.Points(best.WinPoints)}점, 넘기면 {Explain.Points(pass.WinPoints)}점", Array.Empty<int>()));
    }

    private static void Pass(GameView v, Choice best, Choice call, List<Reason> list)
    {
        if (call.WinRate < 0.03 && best.WinRate < 0.03)
            list.Add(new("어느 쪽이든 나기 어려움", "울면 손패만 줄어서 지킬 때 버릴 패가 모자라게 됨", Array.Empty<int>()));
        else if (call.WinRate < 0.02)
            list.Add(new("울면 역이 없음", $"역패, 탕야오, 한 색 어느 쪽으로도 멀어서 화료 확률이 {Explain.Percent(best.WinRate)}에서 {Explain.Percent(call.WinRate)}로 떨어짐", Array.Empty<int>()));
        else if (call.WinRate <= best.WinRate + 0.015)
            list.Add(new(call.WinRate < best.WinRate - 0.01 ? "울면 화료가 오히려 줄어듦" : "울어도 화료는 거의 그대로", $"화료 확률 {Explain.Percent(best.WinRate)}, {If(call.Act)} {Explain.Percent(call.WinRate)}" + (v.Closed ? ". 울면 리치를 못 해서 역을 따로 만들어야 함" : ""), Array.Empty<int>()));
        else if (call.WinPoints < best.WinPoints * 0.97)
            list.Add(new("빨라지는 것보다 싸지는 게 더 큼", $"{If(call.Act)} 화료는 {Explain.Percent(best.WinRate)}에서 {Explain.Percent(call.WinRate)}로 늘지만, 났을 때 {Explain.Points(best.WinPoints)}점이 {Explain.Points(call.WinPoints)}점이 됨", Array.Empty<int>()));
        if (call.DealInRate - best.DealInRate >= 0.015)
            list.Add(new("손패가 줄면 지키기 어려움", $"버릴 수 있는 패가 적어져서 쏘일 확률이 {Explain.Percent(best.DealInRate)}에서 {Explain.Percent(call.DealInRate)}로 늘어남", Array.Empty<int>()));
        else if (list.Count == 0)
            list.Add(new("조금 빨라지는 값으로 손을 드러냄", $"{If(call.Act)} 화료는 {Explain.Percent(best.WinRate)}에서 {Explain.Percent(call.WinRate)}. 대신 손패가 {(v.Closed ? "줄고 리치도 못 함" : "줄어듦")}", Array.Empty<int>()));
    }
}
