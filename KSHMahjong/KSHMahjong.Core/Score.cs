namespace KshMahjong.Core;

public sealed record YakuItem(string Name, int Han);

// 화료 점수. Total = 받는 점수 합 (본장·리치봉 빼고)
public sealed record WinResult(int Han, int Fu, int Total, bool Yakuman, IReadOnlyList<YakuItem> Yaku)
{
    public string Limit => Yakuman ? "역만" : Han >= 13 ? "헤아림 역만" : Han >= 11 ? "삼배만" : Han >= 8 ? "배만" : Han >= 6 ? "하네만"
        : Han == 5 || Total >= 8000 ? "만관" : "";
}

// 멘젠(안 울고 만든) 손패의 역·부·점수. 작혼 4인전 규칙(적5 세 장, 뒷도라, 헤아림 역만, 끊어올림 만관 없음)
public static class Score
{
    public readonly record struct Context(bool Dealer, int RoundWind, int SeatWind, bool Riichi, bool Tsumo);

    // counts: 화료패까지 넣은 14장. dora: 이미 센 도라 장수(도라·적도라·뒷도라). 역이 없으면 null
    public static WinResult? Evaluate(ReadOnlySpan<int> counts, int winKind, in Context ctx, int dora)
    {
        if (Yakuman(counts, winKind, ctx) is { } big) return big;

        WinResult? best = null;
        var groups = new List<Group>(5);
        var c = counts.ToArray();
        for (int head = 0; head < 34; head++)
        {
            if (c[head] < 2) continue;
            c[head] -= 2;
            groups.Clear();
            Split(c, 0, groups, head, winKind, ctx, dora, ref best);
            c[head] += 2;
        }

        if (best == null && Shanten.SevenPairs(counts) == -1 || best is { Han: < 4 } && Shanten.SevenPairs(counts) == -1)
        {
            var pairs = SevenPairs(counts, ctx, dora);
            if (best == null || pairs.Total > best.Total) best = pairs;
        }
        return best;
    }

    private readonly record struct Group(int Kind, bool Run);   // Run 이면 Kind 부터 순쯔, 아니면 커쯔

    private static void Split(int[] c, int from, List<Group> groups, int head, int win, in Context ctx, int dora, ref WinResult? best)
    {
        while (from < 34 && c[from] == 0) from++;
        if (from == 34)
        {
            if (groups.Count == 4) Judge(groups, head, win, ctx, dora, ref best);
            return;
        }
        if (c[from] >= 3)
        {
            c[from] -= 3;
            groups.Add(new Group(from, false));
            Split(c, from, groups, head, win, ctx, dora, ref best);
            groups.RemoveAt(groups.Count - 1);
            c[from] += 3;
        }
        if (from < 27 && from % 9 <= 6 && c[from + 1] > 0 && c[from + 2] > 0)
        {
            c[from]--; c[from + 1]--; c[from + 2]--;
            groups.Add(new Group(from, true));
            Split(c, from, groups, head, win, ctx, dora, ref best);
            groups.RemoveAt(groups.Count - 1);
            c[from]++; c[from + 1]++; c[from + 2]++;
        }
    }

    // 몸통 4 + 머리로 나눈 모양 하나: 화료패가 어느 자리에 들어갔는지도 바꿔 가며 제일 비싼 것
    private static void Judge(List<Group> g, int head, int win, in Context ctx, int dora, ref WinResult? best)
    {
        // -1 = 머리(단기), 0~3 = 그 몸통
        for (int at = -1; at < 4; at++)
        {
            if (at == -1) { if (head != win) continue; }
            else if (g[at].Run ? win < g[at].Kind || win > g[at].Kind + 2 : win != g[at].Kind) continue;

            var result = JudgeAt(g, head, win, at, ctx, dora);
            if (result != null && (best == null || result.Total > best.Total || result.Total == best.Total && result.Han > best.Han)) best = result;
        }
    }

    private static WinResult? JudgeAt(List<Group> g, int head, int win, int at, in Context ctx, int dora)
    {
        var yaku = new List<YakuItem>(6);
        int runs = 0;
        foreach (var x in g) if (x.Run) runs++;

        bool openWait = false;    // 양면
        int waitFu = 0;
        if (at == -1) waitFu = 2;
        else if (g[at].Run)
        {
            int low = g[at].Kind;
            if (win == low + 1) waitFu = 2;                                                      // 간짱
            else if ((win == low && low % 9 == 6) || (win == low + 2 && low % 9 == 0)) waitFu = 2; // 변짱
            else openWait = true;
        }

        bool valueHead = Tiles.IsDragon(head) || head == ctx.RoundWind || head == ctx.SeatWind;
        bool pinfu = runs == 4 && openWait && !valueHead;

        if (ctx.Riichi) yaku.Add(new("리치", 1));
        if (ctx.Tsumo) yaku.Add(new("멘젠쯔모", 1));
        if (pinfu) yaku.Add(new("핑후", 1));

        bool allSimple = !Tiles.IsYaochu(head), hasYaochuEach = Tiles.IsYaochu(head), anyHonor = Tiles.IsHonor(head), allYaochu = Tiles.IsYaochu(head);
        int suits = Tiles.IsHonor(head) ? 0 : 1 << Tiles.Suit(head);
        foreach (var x in g)
        {
            bool edge = x.Run ? x.Kind % 9 == 0 || x.Kind % 9 == 6 : Tiles.IsYaochu(x.Kind);
            if (edge) allSimple = false; else hasYaochuEach = false;
            if (x.Run || !Tiles.IsYaochu(x.Kind)) allYaochu = false;
            if (Tiles.IsHonor(x.Kind)) anyHonor = true; else suits |= 1 << Tiles.Suit(x.Kind);
        }
        if (allSimple) yaku.Add(new("탕야오", 1));

        // 같은 순쯔
        int same = 0;
        Span<int> runCount = stackalloc int[27];
        foreach (var x in g) if (x.Run) runCount[x.Kind]++;
        for (int i = 0; i < 27; i++) same += runCount[i] / 2;
        if (same == 2) yaku.Add(new("량페코", 3));
        else if (same == 1) yaku.Add(new("이페코", 1));

        // 역패
        int triplets = 0, closedTriplets = 0, dragons = 0;
        foreach (var x in g)
        {
            if (x.Run) continue;
            triplets++;
            if (ctx.Tsumo || g.IndexOf(x) != at) closedTriplets++;
            if (Tiles.IsDragon(x.Kind)) { dragons++; yaku.Add(new("역패 " + Tiles.Name(x.Kind), 1)); }
            if (x.Kind == ctx.RoundWind) yaku.Add(new("장풍 " + Tiles.Name(x.Kind), 1));
            if (x.Kind == ctx.SeatWind) yaku.Add(new("자풍 " + Tiles.Name(x.Kind), 1));
        }
        if (dragons == 2 && Tiles.IsDragon(head)) yaku.Add(new("소삼원", 2));

        for (int n = 0; n < 7; n++)
            if (runCount[n] > 0 && runCount[9 + n] > 0 && runCount[18 + n] > 0) { yaku.Add(new("삼색동순", 2)); break; }
        for (int s = 0; s < 27; s += 9)
            if (runCount[s] > 0 && runCount[s + 3] > 0 && runCount[s + 6] > 0) { yaku.Add(new("일기통관", 2)); break; }
        for (int n = 0; n < 9; n++)
            if (HasTriplet(g, n) && HasTriplet(g, 9 + n) && HasTriplet(g, 18 + n)) { yaku.Add(new("삼색동각", 2)); break; }

        if (triplets == 4) yaku.Add(new("또이또이", 2));
        if (closedTriplets == 3) yaku.Add(new("산안커", 2));

        if (allYaochu && anyHonor) yaku.Add(new("혼노두", 2));
        else if (hasYaochuEach && runs > 0) yaku.Add(anyHonor ? new("찬타", 2) : new("준찬타", 3));

        if ((suits & (suits - 1)) == 0) yaku.Add(anyHonor ? new("혼일색", 3) : new("청일색", 6));

        int han = 0;
        foreach (var y in yaku) han += y.Han;
        if (han == 0) return null;
        if (dora > 0) { yaku.Add(new("도라", dora)); han += dora; }

        int fu;
        if (pinfu) fu = ctx.Tsumo ? 20 : 30;
        else
        {
            fu = 20 + waitFu + (ctx.Tsumo ? 2 : 10);
            for (int i = 0; i < 4; i++)
            {
                if (g[i].Run) continue;
                int f = Tiles.IsYaochu(g[i].Kind) ? 4 : 2;
                if (ctx.Tsumo || i != at) f *= 2;   // 안커
                fu += f;
            }
            if (Tiles.IsDragon(head)) fu += 2;
            if (head == ctx.RoundWind) fu += 2;
            if (head == ctx.SeatWind) fu += 2;
            fu = (fu + 9) / 10 * 10;
        }
        return new WinResult(han, fu, Points(han, fu, ctx.Dealer, ctx.Tsumo), false, yaku);
    }

    private static bool HasTriplet(List<Group> g, int kind)
    {
        foreach (var x in g) if (!x.Run && x.Kind == kind) return true;
        return false;
    }

    private static WinResult SevenPairs(ReadOnlySpan<int> c, in Context ctx, int dora)
    {
        var yaku = new List<YakuItem> { new("치또이쯔", 2) };
        if (ctx.Riichi) yaku.Insert(0, new("리치", 1));
        if (ctx.Tsumo) yaku.Add(new("멘젠쯔모", 1));
        bool simple = true, yaochu = true, honor = false;
        int suits = 0;
        for (int k = 0; k < 34; k++)
        {
            if (c[k] == 0) continue;
            if (Tiles.IsYaochu(k)) simple = false; else yaochu = false;
            if (Tiles.IsHonor(k)) honor = true; else suits |= 1 << Tiles.Suit(k);
        }
        if (simple) yaku.Add(new("탕야오", 1));
        if (yaochu) yaku.Add(new("혼노두", 2));
        if ((suits & (suits - 1)) == 0) yaku.Add(honor ? new("혼일색", 3) : new("청일색", 6));
        if (dora > 0) yaku.Add(new("도라", dora));
        int han = yaku.Sum(y => y.Han);
        return new WinResult(han, 25, Points(han, 25, ctx.Dealer, ctx.Tsumo), false, yaku);
    }

    // 멘젠에서 나오는 역만만 (배수 역만은 한 배로 셈)
    private static WinResult? Yakuman(ReadOnlySpan<int> c, int win, in Context ctx)
    {
        string? name = null;
        int triplets = 0, dragons = 0, winds = 0, windPairs = 0, honors = 0, terminals = 0, green = 0, tiles = 0;
        for (int k = 0; k < 34; k++)
        {
            if (c[k] == 0) continue;
            tiles += c[k];
            if (c[k] >= 3)
            {
                triplets++;
                if (Tiles.IsDragon(k)) dragons++;
                if (Tiles.IsWind(k)) winds++;
            }
            else if (c[k] == 2 && Tiles.IsWind(k)) windPairs++;
            if (Tiles.IsHonor(k)) honors += c[k];
            if (Tiles.IsTerminal(k)) terminals += c[k];
            if (k is 19 or 20 or 21 or 23 or 25 or Tiles.Green) green += c[k];   // 2 3 4 6 8 삭 + 발
        }
        bool standard = Shanten.Normal(c) == -1;
        if (Shanten.ThirteenOrphans(c) == -1) name = "국사무쌍";
        else if (honors == 14) name = "자일색";
        else if (standard)
        {
            if (dragons == 3) name = "대삼원";
            else if (winds == 4) name = "대사희";
            else if (winds == 3 && windPairs == 1) name = "소사희";
            else if (terminals == 14) name = "청노두";
            else if (green == 14) name = "녹일색";
            else if (triplets == 4 && AllTriplets(c) && (ctx.Tsumo || c[win] == 2)) name = "스안커";
            else if (NineGates(c)) name = "구련보등";
        }
        if (name == null) return null;
        int basic = 8000, total = ctx.Dealer ? basic * 6 : basic * 4;
        return new WinResult(13, 0, total, true, new[] { new YakuItem(name, 13) });
    }

    private static bool AllTriplets(ReadOnlySpan<int> c)
    {
        int pairs = 0;
        for (int k = 0; k < 34; k++)
        {
            if (c[k] is 1 or 4) return false;
            if (c[k] == 2) pairs++;
        }
        return pairs == 1;
    }

    private static bool NineGates(ReadOnlySpan<int> c)
    {
        for (int s = 0; s < 27; s += 9)
        {
            int sum = 0;
            bool ok = c[s] >= 3 && c[s + 8] >= 3;
            for (int i = 0; i < 9; i++) { sum += c[s + i]; if (c[s + i] == 0) ok = false; }
            if (ok && sum == 14) return true;
        }
        return false;
    }

    // 판·부 -> 받는 점수 합 (쯔모는 세 명이 내는 합)
    public static int Points(int han, int fu, bool dealer, bool tsumo)
    {
        int basic = han >= 13 ? 8000 : han >= 11 ? 6000 : han >= 8 ? 4000 : han >= 6 ? 3000 : han >= 5 ? 2000
            : Math.Min(2000, fu << (2 + han));
        if (!tsumo) return Up(basic * (dealer ? 6 : 4));
        return dealer ? Up(basic * 2) * 3 : Up(basic * 2) + Up(basic) * 2;
    }

    // 쯔모 때 한 사람이 내는 점수 (payerIsDealer: 내는 사람이 오야)
    public static int TsumoShare(int total, bool winnerDealer, bool payerIsDealer)
        => winnerDealer ? total / 3 : payerIsDealer ? Up(total / 2) : Up(total / 4);

    private static int Up(int x) => (x + 99) / 100 * 100;
}
