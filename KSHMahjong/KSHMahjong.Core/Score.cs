namespace KshMahjong.Core;

public sealed record YakuItem(string Name, int Han);

// 화료 점수. Total = 받는 점수 합 (본장·리치봉 빼고)
public sealed record WinResult(int Han, int Fu, int Total, bool Yakuman, IReadOnlyList<YakuItem> Yaku)
{
    public string Limit => Yakuman ? Han > 13 ? $"{Han / 13}배 역만" : "역만" : Han >= 13 ? "헤아림 역만" : Han >= 11 ? "삼배만" : Han >= 8 ? "배만" : Han >= 6 ? "하네만"
        : Han == 5 || Total >= 8000 ? "만관" : "";
}

// 손패의 역·부·점수. 작혼 4인전 규칙(적5 세 장, 뒷도라, 헤아림 역만, 끊어올림 만관 없음, 쿠이탕 있음)
public static class Score
{
    // Ippatsu 일발, DoubleRiichi 더블리치, Last 마지막 패(하이테이·호테이), Rinshan 영상개화, Chankan 창깡, First 첫 순(천화·지화)
    public readonly record struct Context(bool Dealer, int RoundWind, int SeatWind, bool Riichi, bool Tsumo,
        bool Ippatsu = false, bool DoubleRiichi = false, bool Last = false, bool Rinshan = false, bool Chankan = false, bool First = false);

    // counts: 화료패까지 넣은 14장 (몸통을 내놓았으면 손에 든 것만). dora: 이미 센 도라 장수(도라·적도라·뒷도라). 역이 없으면 null
    public static WinResult? Evaluate(ReadOnlySpan<int> counts, int winKind, in Context ctx, int dora) => Evaluate(counts, winKind, ctx, dora, default);

    public static WinResult? Evaluate(ReadOnlySpan<int> counts, int winKind, in Context ctx, int dora, ReadOnlySpan<MeldShape> melds)
    {
        if (Yakuman(counts, winKind, ctx, melds) is { } big) return big;

        WinResult? best = null;
        var groups = new List<Group>(5);
        var c = counts.ToArray();
        var hand = new Hand(4 - melds.Length, melds.ToArray());
        for (int head = 0; head < 34; head++)
        {
            if (c[head] < 2) continue;
            c[head] -= 2;
            groups.Clear();
            Split(c, 0, groups, head, winKind, ctx, dora, hand, ref best);
            c[head] += 2;
        }

        if (melds.Length == 0 && best is null or { Han: < 4 } && Shanten.SevenPairs(counts) == -1)
        {
            var pairs = SevenPairs(counts, ctx, dora);
            if (best == null || pairs.Total > best.Total) best = pairs;
        }
        return best;
    }

    // Run 이면 Kind 부터 순쯔, 아니면 커쯔. Open = 울어서 내놓은 것, Kan = 깡
    private readonly record struct Group(int Kind, bool Run, bool Open = false, bool Kan = false);
    // 손 안에서 만들 몸통 수 + 이미 내놓은 몸통
    private sealed record Hand(int Need, MeldShape[] Melds)
    {
        public bool Closed { get; } = Melds.All(m => !m.Open);
    }

    private static void Split(int[] c, int from, List<Group> groups, int head, int win, in Context ctx, int dora, Hand hand, ref WinResult? best)
    {
        while (from < 34 && c[from] == 0) from++;
        if (from == 34)
        {
            if (groups.Count == hand.Need) Judge(groups, head, win, ctx, dora, hand, ref best);
            return;
        }
        if (c[from] >= 3)
        {
            c[from] -= 3;
            groups.Add(new Group(from, false));
            Split(c, from, groups, head, win, ctx, dora, hand, ref best);
            groups.RemoveAt(groups.Count - 1);
            c[from] += 3;
        }
        if (from < 27 && from % 9 <= 6 && c[from + 1] > 0 && c[from + 2] > 0)
        {
            c[from]--; c[from + 1]--; c[from + 2]--;
            groups.Add(new Group(from, true));
            Split(c, from, groups, head, win, ctx, dora, hand, ref best);
            groups.RemoveAt(groups.Count - 1);
            c[from]++; c[from + 1]++; c[from + 2]++;
        }
    }

    // 몸통 4 + 머리로 나눈 모양 하나: 화료패가 어느 자리에 들어갔는지도 바꿔 가며 제일 비싼 것
    private static void Judge(List<Group> closed, int head, int win, in Context ctx, int dora, Hand hand, ref WinResult? best)
    {
        var g = closed;
        if (hand.Melds.Length > 0)
        {
            g = new List<Group>(closed);
            foreach (var m in hand.Melds) g.Add(new Group(m.Kind, m.Run, m.Open, m.Kan));
        }
        // -1 = 머리(단기), 0~3 = 그 몸통 (내놓은 몸통에는 화료패가 들어갈 수 없음)
        for (int at = -1; at < closed.Count; at++)
        {
            if (at == -1) { if (head != win) continue; }
            else if (g[at].Run ? win < g[at].Kind || win > g[at].Kind + 2 : win != g[at].Kind) continue;

            var result = JudgeAt(g, head, win, at, ctx, dora, hand.Closed);
            if (result != null && (best == null || result.Total > best.Total || result.Total == best.Total && result.Han > best.Han)) best = result;
        }
    }

    private static WinResult? JudgeAt(List<Group> g, int head, int win, int at, in Context ctx, int dora, bool closed)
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
        bool pinfu = closed && runs == 4 && openWait && !valueHead;
        int less = closed ? 0 : 1;      // 울면 한 판 깎이는 역

        AddSituation(yaku, ctx, closed);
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
        int same = 0;      // 이페코·량페코는 멘젠만
        Span<int> runCount = stackalloc int[27];
        foreach (var x in g) if (x.Run) runCount[x.Kind]++;
        if (closed) for (int i = 0; i < 27; i++) same += runCount[i] / 2;
        if (same == 2) yaku.Add(new("량페코", 3));
        else if (same == 1) yaku.Add(new("이페코", 1));

        // 역패
        int triplets = 0, closedTriplets = 0, dragons = 0, kans = 0;
        for (int i = 0; i < 4; i++)
        {
            var x = g[i];
            if (x.Run) continue;
            triplets++;
            if (x.Kan) kans++;
            if (!x.Open && (ctx.Tsumo || i != at)) closedTriplets++;
            if (Tiles.IsDragon(x.Kind)) { dragons++; yaku.Add(new("역패 " + Tiles.Name(x.Kind), 1)); }
            if (x.Kind == ctx.RoundWind) yaku.Add(new("장풍 " + Tiles.Name(x.Kind), 1));
            if (x.Kind == ctx.SeatWind) yaku.Add(new("자풍 " + Tiles.Name(x.Kind), 1));
        }
        if (dragons == 2 && Tiles.IsDragon(head)) yaku.Add(new("소삼원", 2));

        for (int n = 0; n < 7; n++)
            if (runCount[n] > 0 && runCount[9 + n] > 0 && runCount[18 + n] > 0) { yaku.Add(new("삼색동순", 2 - less)); break; }
        for (int s = 0; s < 27; s += 9)
            if (runCount[s] > 0 && runCount[s + 3] > 0 && runCount[s + 6] > 0) { yaku.Add(new("일기통관", 2 - less)); break; }
        for (int n = 0; n < 9; n++)
            if (HasTriplet(g, n) && HasTriplet(g, 9 + n) && HasTriplet(g, 18 + n)) { yaku.Add(new("삼색동각", 2)); break; }

        if (triplets == 4) yaku.Add(new("또이또이", 2));
        if (closedTriplets == 3) yaku.Add(new("산안커", 2));
        if (kans == 3) yaku.Add(new("산깡쯔", 2));

        if (allYaochu && anyHonor) yaku.Add(new("혼노두", 2));
        else if (hasYaochuEach && runs > 0) yaku.Add(anyHonor ? new("찬타", 2 - less) : new("준찬타", 3 - less));

        if ((suits & (suits - 1)) == 0) yaku.Add(anyHonor ? new("혼일색", 3 - less) : new("청일색", 6 - less));

        int han = 0;
        foreach (var y in yaku) han += y.Han;
        if (han == 0) return null;
        if (dora > 0) { yaku.Add(new("도라", dora)); han += dora; }

        int fu;
        if (pinfu) fu = ctx.Tsumo ? 20 : 30;
        else
        {
            fu = 20 + waitFu + (ctx.Tsumo ? 2 : closed ? 10 : 0);
            for (int i = 0; i < 4; i++)
            {
                if (g[i].Run) continue;
                int f = Tiles.IsYaochu(g[i].Kind) ? 4 : 2;
                if (!g[i].Open && (ctx.Tsumo || i != at)) f *= 2;   // 안커
                if (g[i].Kan) f *= 4;
                fu += f;
            }
            if (Tiles.IsDragon(head)) fu += 2;
            if (head == ctx.RoundWind) fu += 2;
            if (head == ctx.SeatWind) fu += 2;
            fu = Math.Max(30, (fu + 9) / 10 * 10);      // 울어서 부가 하나도 없는 모양도 30부 (핑후쯔모만 20부)
        }
        return new WinResult(han, fu, Points(han, fu, ctx.Dealer, ctx.Tsumo), false, yaku);
    }

    // 손 모양과 상관없는 역
    private static void AddSituation(List<YakuItem> yaku, in Context ctx, bool closed)
    {
        if (ctx.DoubleRiichi) yaku.Add(new("더블리치", 2));
        else if (ctx.Riichi) yaku.Add(new("리치", 1));
        if (ctx.Ippatsu) yaku.Add(new("일발", 1));
        if (ctx.Tsumo && closed) yaku.Add(new("멘젠쯔모", 1));
        if (ctx.Rinshan) yaku.Add(new("영상개화", 1));
        else if (ctx.Last) yaku.Add(ctx.Tsumo ? new("하이테이", 1) : new("호테이", 1));
        if (ctx.Chankan) yaku.Add(new("창깡", 1));
    }

    private static bool HasTriplet(List<Group> g, int kind)
    {
        foreach (var x in g) if (!x.Run && x.Kind == kind) return true;
        return false;
    }

    private static WinResult SevenPairs(ReadOnlySpan<int> c, in Context ctx, int dora)
    {
        var yaku = new List<YakuItem>(6);
        AddSituation(yaku, ctx, true);
        yaku.Add(new("치또이쯔", 2));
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

    // 역만. 작혼처럼 겹치면 더하고, 스안커 단기·국사 13면·순정구련·대사희는 두 배
    private static WinResult? Yakuman(ReadOnlySpan<int> closed, int win, in Context ctx, ReadOnlySpan<MeldShape> melds)
    {
        Span<int> c = stackalloc int[34];
        closed.CopyTo(c);
        int kans = 0;
        bool open = false;
        foreach (var m in melds)
        {
            if (m.Kan) kans++;
            if (m.Open) open = true;
            if (m.Run) { c[m.Kind]++; c[m.Kind + 1]++; c[m.Kind + 2]++; }
            else c[m.Kind] += 3;                 // 깡도 몸통 하나로 셈
        }
        int triplets = 0, dragons = 0, winds = 0, windPairs = 0, honors = 0, terminals = 0, green = 0;
        for (int k = 0; k < 34; k++)
        {
            if (c[k] == 0) continue;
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
        List<YakuItem>? big = null;
        void Add(string name, int times = 1) => (big ??= new()).Add(new YakuItem(name, 13 * times));

        if (melds.Length == 0 && Shanten.ThirteenOrphans(c) == -1) Add(c[win] == 2 ? "국사무쌍 13면" : "국사무쌍", c[win] == 2 ? 2 : 1);
        else
        {
            bool standard = Shanten.Normal(c) == -1;
            if (honors == 14) Add("자일색");         // 칠대성(자패 치또이쯔)도 자일색
            if (standard)
            {
                if (dragons == 3) Add("대삼원");
                if (winds == 4) Add("대사희", 2);
                else if (winds == 3 && windPairs == 1) Add("소사희");
                if (terminals == 14) Add("청노두");
                if (green == 14) Add("녹일색");
                if (kans == 4) Add("스깡쯔");
                if (!open && triplets == 4 && AllTriplets(c))
                {
                    if (c[win] == 2) Add("스안커 단기", 2);
                    else if (ctx.Tsumo) Add("스안커");
                }
                if (melds.Length == 0 && NineGates(c, out int suit))
                {
                    int n = win - suit, extra = c[win] - (n is 0 or 8 ? 3 : 1);
                    Add(extra == 1 ? "순정구련보등" : "구련보등", extra == 1 ? 2 : 1);
                }
            }
        }
        if (ctx.First && ctx.Tsumo) Add(ctx.Dealer ? "천화" : "지화");
        if (big == null) return null;
        int han = big.Sum(y => y.Han), basic = 8000 * (han / 13);
        return new WinResult(han, 0, basic * (ctx.Dealer ? 6 : 4), true, big);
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

    private static bool NineGates(ReadOnlySpan<int> c, out int suit)
    {
        suit = 0;
        for (int s = 0; s < 27; s += 9)
        {
            int sum = 0;
            bool ok = c[s] >= 3 && c[s + 8] >= 3;
            for (int i = 0; i < 9; i++) { sum += c[s + i]; if (c[s + i] == 0) ok = false; }
            if (ok && sum == 14) { suit = s; return true; }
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
    // 오야 몫은 전체에서 나머지 둘을 뺀 것 (3.6 까지는 Up(total / 2): 300/500 같은 싼 손에서 오야가 100점 더 냈음)
    public static int TsumoShare(int total, bool winnerDealer, bool payerIsDealer)
        => winnerDealer ? total / 3 : payerIsDealer ? total - 2 * Up(total / 4) : Up(total / 4);

    private static int Up(int x) => (x + 99) / 100 * 100;
}
