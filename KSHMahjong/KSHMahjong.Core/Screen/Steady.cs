namespace KshMahjong.Core.Screen;

// 앞 장면들을 기억해 두고, 지금 안 보이거나 헷갈리는 곳을 채움 (v3.9.3)
//  작혼 화면은 잠깐씩 자꾸 가려짐: 패를 버리는 손, 대기 안내, 말풍선, 메뉴, 태블릿 알림줄, 누른 패와 같은 패를 칠하는 색
//  그런데 한 국 안에서는 놓인 버림패와 운 패가 그대로 있음 (마지막 버림패를 누가 울어 가는 것만 빼고)
//   -> 뚜렷하게 본 것은 그대로 있다고 보고, 다르게 보이면 몇 번 이어서 그럴 때만 바꿈
//  새 국은 손패가 통째로 바뀐 것으로 앎
//   원래(Follower.NewRound): 버림패가 두 장 넘게 줄거나 도라가 다르게 보이면 새 국 -> 메뉴만 떠도 새 국으로 셌음
public sealed class Steady
{
    private sealed class Cell
    {
        public required Seen Now;
        public int Looks = 1;                   // 이대로 몇 번 봤는지
        public Seen? Rival;                     // 다르게 보인 것과, 그게 몇 번 이어졌는지
        public int Times, Flips;
        public int Gone;                        // 안 보인 지 몇 번째인지
        public int? Wrong;                      // 사람이 "이게 아님" 이라고 고친 답. 또 그렇게 읽혀도 안 바꿈
    }

    private sealed class Group
    {
        public required SeenMeld Now;
        public int Looks = 1, Times, Gone;
        public SeenMeld? Rival;
        public bool Guess;                      // 못 읽어서 손패로 알아낸 것
    }

    private readonly List<Cell>[] _rivers = { new(), new(), new(), new() };
    private readonly List<Group>[] _melds = { new(), new(), new(), new() };
    private readonly List<Cell> _dora = new();
    // 두 번 이어서 똑같이 본 마지막 손패 (뽑은 패까지). River = 그때 놓여 있던 내 버림패, Taken = 그때까지 남이 울어 간 내 버림패
    private sealed record Held(List<int> Tiles, bool Drawn, Cell[] River, List<int> Taken);
    private Held? _hand;
    private Seen? _drew;                                                // 그때 뽑아 들고 있던 패
    private (int Seat, Seen Tile, int Ago)? _taken;                     // 방금 울려 나간 버림패
    private int _dealer = -1, _otherDealer, _new, _odd, _doubt;

    public int Round { get; private set; }      // 새 국을 볼 때마다 1씩
    public List<int> Lost { get; } = new();     // 운 게 분명한데 운 패가 안 보이는 자리들 (Reader 가 넓게 찾아봄)
    public int Known => _rivers.Sum(r => r.Count);

    public void Reset()
    {
        Clear();
        Round = 0;
    }

    // 지금 국을 처음부터 다시 봄 (국 수는 그대로)
    public void Restart() => Clear();

    // 사람이 알려 준 칸 (버림패, 도라). 이 국에서는 그대로 믿음
    public void Fix(Quad at, int tile)
    {
        var (x, y) = (at.Center.X, at.Center.Y);
        if (_rivers.SelectMany(r => r).Concat(_dora).FirstOrDefault(c => Math.Abs(c.Now.At.Center.X - x) + Math.Abs(c.Now.At.Center.Y - y) < 0.01) is not { } cell) return;
        cell.Wrong = cell.Now.Tile;
        cell.Now = cell.Now with { Tile = tile, Sure = 1 };
        (cell.Rival, cell.Times, cell.Looks) = (null, 0, 3);
    }

    private void Clear()
    {
        foreach (var r in _rivers) r.Clear();
        foreach (var m in _melds) m.Clear();
        _dora.Clear();
        _hand = null;
        _drew = null;
        _taken = null;
        _dealer = -1;
        _otherDealer = _new = _odd = _doubt = 0;
    }

    // 방금 읽은 장면에 기억을 더함. 그래도 손패나 도라를 모르면 Problem 이 남음
    public Shot Merge(Shot raw)
    {
        Lost.Clear();
        if (raw.Hand.Count == 0) return raw;
        bool vagueDraw = Doubt(raw);
        bool whole = raw.Hand.Count == 13 - 3 * raw.Melds[0].Count;
        // 손패 장수는 한 국 안에서 줄기만 함 (울 때마다 석 장씩) -> 늘었으면 새 국
        if (Round == 0 || _hand is { } was && whole && (Changed(raw) >= 4 || raw.Hand.Count > was.Tiles.Count - (was.Drawn ? 1 : 0)))
        {
            // 첫 장면이거나 손패가 통째로 바뀜. 한 번 더 봐서도 그러면 새 국
            if (Round > 0 && ++_new < 2)
            {
                raw.Problem = "패를 나누는 중";
                return raw;
            }
            Clear();
            Round++;
        }
        else _new = 0;

        if (_taken is { } old) _taken = old.Ago > 15 ? null : old with { Ago = old.Ago + 1 };
        Melds(raw);
        Rivers(raw);
        Row(_dora, raw.Dora);
        if (raw.Dealer >= 0)
        {
            // 국 안에서 오야는 안 바뀜
            if (_dealer < 0 || raw.Dealer != _dealer && ++_otherDealer >= 4) _dealer = raw.Dealer;
            if (raw.Dealer == _dealer) _otherDealer = 0;
        }

        var shot = new Shot { Dealer = _dealer, Turn = raw.Turn, Drawn = raw.Drawn, RoundWind = raw.RoundWind, RoundNumber = raw.RoundNumber, Honba = raw.Honba, Sticks = raw.Sticks, HandSeen = raw.HandSeen, Round = Round };
        raw.Scores.CopyTo(shot.Scores, 0);
        shot.Hand.AddRange(raw.Hand);
        Fill(shot);
        Mine(shot);
        for (int s = 0; s < 4; s++)
        {
            shot.Rivers[s].AddRange(_rivers[s].Select(c => c.Now));
            shot.Melds[s].AddRange(_melds[s].Select(m => m.Now));
        }
        shot.Dora.AddRange(_dora.Select(c => c.Now));
        Reader.Mend(shot);
        if (vagueDraw) shot.Problem ??= "뽑은 패를 못 읽음";
        if (shot.Dora.Count == 0) shot.Problem ??= "도라가 안 보임";
        return shot;
    }

    // 두 번 이어서 똑같이 본 장면
    public void Confirm(Shot shot)
    {
        _hand = new(shot.Hand.Concat(shot.Drawn is { } d ? new[] { d } : Array.Empty<Seen>()).Select(t => t.Tile).ToList(), shot.Drawn != null, _rivers[0].ToArray(), FromMe(Groups));
        _drew = shot.Drawn;
    }

    private IEnumerable<IEnumerable<SeenMeld>> Groups => _melds.Select(g => g.Select(m => m.Now));

    // 남이 울어 간 내 버림패
    private static List<int> FromMe(IEnumerable<IEnumerable<SeenMeld>> melds)
        => melds.SelectMany((g, q) => g.Where(m => q > 0 && m.Meld.Called >= 0 && (q + m.Meld.From) % 4 == 0).Select(m => m.Meld.Called)).ToList();

    // 그 뒤로 내가 버린 패: 내 줄에 새로 놓인 것과, 놓자마자 남이 울어 간 것
    private List<int> Put(Held was)
    {
        var taken = FromMe(Groups);
        foreach (int t in was.Taken.Concat(was.River.Except(_rivers[0]).Select(c => c.Now.Tile))) taken.Remove(t);
        return _rivers[0].Except(was.River).Select(c => c.Now.Tile).Concat(taken).ToList();
    }

    // 손패에서 까닭 없이 사라진 장수 (그사이 내가 버리거나 울어서 내놓은 것은 뺌)
    private int Changed(Shot raw)
    {
        var left = new List<int>(_hand!.Tiles);
        foreach (var t in raw.Hand.Append(raw.Drawn ?? new(-1, 0, default))) left.Remove(t.Tile);
        foreach (var g in left.GroupBy(Tiles.Kind).Where(g => g.Count() == 4).ToArray()) left.RemoveAll(t => Tiles.Kind(t) == g.Key);        // 안깡
        int put = Math.Max(Put(_hand).Count, raw.Rivers[0].Count - _hand.River.Length), called = raw.Melds[0].Skip(_melds[0].Count).Sum(m => m.Meld.Tiles.Count);
        return left.Count - raw.Hand.Count(t => t.Tile < 0) - put - called;
    }

    // ================= 버림패 =================
    private void Rivers(Shot raw)
    {
        // 새로 보이는 몸통이 데려간 버림패는 바로 뺌
        foreach (var (seat, m) in _melds.SelectMany((g, q) => g.Where(m => m.Looks == 1 && m.Now.Meld.Called >= 0).Select(m => ((q + m.Now.Meld.From) % 4, m.Now.Meld))))
        {
            var (mine, now) = (_rivers[seat], raw.Rivers[seat]);
            if (mine.Count == 0 || now.Count > mine.Count || mine[^1].Now.Tile >= 0 && Tiles.Kind(mine[^1].Now.Tile) != Tiles.Kind(m.Called)) continue;
            if (now.Count < mine.Count || now[^1].Tile != mine[^1].Now.Tile) Take(seat);
        }
        int lost = Enumerable.Range(0, 4).Sum(s => Math.Max(0, _rivers[s].Count - raw.Rivers[s].Count));
        for (int s = 0; s < 4; s++)
        {
            var (mine, now) = (_rivers[s], raw.Rivers[s]);
            for (int i = 0; i < now.Count; i++)
                if (i < mine.Count) Meet(mine[i], now[i], i == mine.Count - 1);
                else mine.Add(new Cell { Now = now[i] });
            if (mine.Count == now.Count) continue;
            foreach (var c in mine.Skip(now.Count)) c.Gone++;
            bool clean = raw.Ends[s] > 0.8;                 // 그 자리가 비어 있는 게 뚜렷함 (아니면 뭔가에 가려진 것)
            // 한 번밖에 못 본 것은 날아가던 패나 헛것
            while (clean && mine.Count > now.Count && mine[^1].Looks < 2) mine.RemoveAt(mine.Count - 1);
            if (mine.Count == now.Count) continue;
            // 딱 한 장만 없어졌고 그 자리가 깨끗하면 누가 울어 간 것. 여러 장이 한꺼번에 없어졌으면 뭔가에 가려진 것
            if (lost == 1 && clean && mine[^1].Gone >= 3)
            {
                Take(s);
                for (int q = 1; q < 4; q++) if (q != s && raw.Melds[q].Count == 0) Lost.Add(q);
            }
            else if (clean && mine[^1].Gone >= 24) mine.RemoveRange(now.Count, mine.Count - now.Count);
        }
    }

    private void Take(int seat)
    {
        _taken = (seat, _rivers[seat][^1].Now, 0);
        _rivers[seat].RemoveAt(_rivers[seat].Count - 1);
    }

    private static void Row(List<Cell> mine, List<Seen> now)
    {
        for (int i = 0; i < now.Count; i++)
            if (i < mine.Count) Meet(mine[i], now[i], false);
            else mine.Add(new Cell { Now = now[i] });
        while (mine.Count > now.Count && now.Count > 0 && mine[^1].Looks < 2) mine.RemoveAt(mine.Count - 1);
    }

    // 아는 칸을 다시 봄. last = 그 사람의 마지막 버림패 (울려 나가고 그 자리에 다음 패가 놓일 수 있음)
    private static void Meet(Cell m, Seen now, bool last)
    {
        m.Gone = 0;
        if (now.Tile < 0 || now.Tile == m.Wrong) return;
        if (now.Tile == m.Now.Tile && now.Side == m.Now.Side)
        {
            m.Now = now.Sure >= m.Now.Sure ? now : m.Now with { At = now.At };
            (m.Rival, m.Times) = (null, 0);
            if (++m.Looks >= 3) m.Flips = 0;
            return;
        }
        if (m.Rival is { } v && v.Tile == now.Tile && v.Side == now.Side) m.Times++;
        else (m.Rival, m.Times) = (now, 1);
        // 사람이 알려 준 칸(1)은 바로, 처음 보는 칸이나 마지막 칸은 금방, 전부터 알던 칸은 세 번 이어서 그래야
        int need = now.Sure >= 1 ? 1 : m.Flips >= 6 ? 3 : m.Now.Tile < 0 || m.Looks < 2 ? 1 : last ? now.Sure > 0.9 ? 1 : 2 : m.Now.Sure < 0.6 && now.Sure > 0.9 ? 2 : 3;
        if (m.Times < need) return;
        // 볼 때마다 다르게 읽히는 칸은 "모름" 으로 두고 넘어감 (안 그러면 같은 장면이 두 번 안 나와서 훈수가 막힘)
        m.Now = ++m.Flips == 6 ? now with { Tile = -1 } : now;
        (m.Rival, m.Times, m.Looks) = (null, 0, 1);
    }

    // ================= 운 패 =================
    private void Melds(Shot raw)
    {
        for (int q = 0; q < 4; q++)
        {
            var (mine, now) = (_melds[q], raw.Melds[q]);
            for (int i = 0; i < now.Count; i++)
            {
                if (i >= mine.Count)
                {
                    mine.Add(new Group { Now = now[i] });
                    continue;
                }
                var m = mine[i];
                var (a, b) = (m.Now.Meld, now[i].Meld);
                m.Gone = 0;
                bool same = a.Kind == b.Kind && a.Run == b.Run && a.From == b.From;
                if (same && (a.Type == b.Type || a.Type == MeldKind.AddedKan && b.Type == MeldKind.Pon))
                {
                    if (a.Type == b.Type) m.Now = now[i];
                    (m.Rival, m.Times, m.Guess) = (null, 0, false);
                    m.Looks++;
                    continue;
                }
                m.Times = m.Rival is { } v && v.Meld.Kind == b.Kind && v.Meld.Type == b.Type && v.Meld.From == b.From ? m.Times + 1 : 1;
                m.Rival = now[i];
                // 퐁에 한 장을 더한 깡은 바로
                if (m.Times < (m.Looks < 2 || m.Guess || same && b.Type == MeldKind.AddedKan ? 1 : 3)) continue;
                (m.Now, m.Rival, m.Times, m.Looks, m.Guess) = (now[i], null, 0, same ? 2 : 1, false);
            }
            for (int i = now.Count; i < mine.Count; i++) mine[i].Gone++;
            // 운 패는 안 없어짐. 한 번만 보였거나, 자리가 빈 채로 오래 가면 헛것이었음
            while (mine.Count > now.Count && !mine[^1].Guess && (mine[^1].Looks < 2 || mine[^1].Gone >= 30 && !raw.Blurred[q])) mine.RemoveAt(mine.Count - 1);
        }
    }

    // 내 손패 장수와 내가 운 몸통 수를 맞춤: 몸통을 못 읽었으면 손에서 나간 두 장과 울려 나간 버림패로 알아냄
    private void Mine(Shot shot)
    {
        int need = (13 - shot.Hand.Count) / 3;
        if (_melds[0].Count == need) { _odd = 0; return; }
        _odd++;
        if (_melds[0].Count < need)
        {
            if (_odd is 1 or 6 or 20 || _odd % 60 == 0) Lost.Add(0);
            if (_melds[0].Count == need - 1 && _odd >= 2 && shot.Problem == null && Called(shot) is { } meld)
            {
                _melds[0].Add(new Group { Now = new(meld, meld.Tiles.Select(t => new Seen(t, 1, default)).ToArray()), Guess = true, Looks = 2 });
                return;
            }
        }
        // 손패로 센 것이 몇 번 이어서 맞으면 몸통 쪽이 헛것
        else if (_odd >= 6 && shot.HandSeen >= shot.Hand.Count)
        {
            _melds[0].RemoveRange(need, _melds[0].Count - need);
            return;
        }
        shot.Problem ??= "내가 운 패를 못 읽음";
    }

    private Meld? Called(Shot shot)
    {
        if (_hand is not { } was) return null;
        var gone = new List<int>(was.Tiles);
        foreach (var t in shot.Hand.Append(shot.Drawn ?? new(-1, 0, default))) gone.Remove(t.Tile);
        foreach (int t in Put(was)) gone.Remove(t);
        var kinds = gone.Select(Tiles.Kind).Order().ToArray();
        if (gone.Count == 4 && kinds[0] == kinds[3]) return new Meld(MeldKind.ClosedKan, gone, -1, 0);
        var taken = _taken is { Seat: > 0, Tile.Tile: >= 0 } t0 ? t0 : (Seat: 0, Tile: new Seen(-1, 0, default), Ago: 0);
        int tile = taken.Tile.Tile, kind = Tiles.Kind(tile);
        // 똑같은 패 석 장이 나갔는데 울어 온 패가 없으면 방금 뽑은 넷째 패로 안깡
        if (gone.Count == 3 && kinds[0] == kinds[2] && kinds[0] != kind)
        {
            int red = Tiles.RedOf(kinds[0]);
            return new Meld(MeldKind.ClosedKan, gone.Append(red >= 0 && !gone.Contains(red) ? red : kinds[0]).ToArray(), -1, 0);
        }
        if (gone.Count is not (2 or 3) || taken.Seat == 0) return null;
        var tiles = gone.Append(tile).ToArray();
        if (kinds.All(k => k == kind)) return new Meld(gone.Count == 3 ? MeldKind.OpenKan : MeldKind.Pon, tiles, tile, taken.Seat);
        var run = kinds.Append(kind).Order().ToArray();
        bool chi = gone.Count == 2 && taken.Seat == 3 && run[2] < 27 && run[0] / 9 == run[2] / 9 && run[1] == run[0] + 1 && run[2] == run[0] + 2;
        return chi ? new Meld(MeldKind.Chi, tiles, tile, 3) : null;
    }

    // ================= 손패 =================
    // 손패를 읽힌 그대로 믿어도 되는지. 손가락에 반쯤 가리면 엉뚱한 패로 읽히기도 함 (작혼은 패를 손가락으로 끌어서 버림)
    //  - 앞 손패에 있던 패면 믿음
    //  - 어렴풋이 읽혔거나, 혼자 순서에 안 맞게 놓였거나, 내가 버리지도 울지도 않았는데 한두 장만 딴 패로 바뀌었으면
    //    잠깐 "모름" 으로 둠 (아래 Fill 이 앞 손패로 채움). 뽑은 패도 마찬가지로 앞에 본 것을 그대로 둠
    //  - 2초쯤 그대로면 읽힌 대로 (늘 어렴풋한 패 스킨도 있을 수 있고, 버린 것을 못 봤을 수도 있음)
    //  돌려주는 것 = 뽑은 패가 무엇인지 모르는지
    private bool Doubt(Shot raw)
    {
        const double clear = 0.6, sure = 0.9;           // 다 보이는 손패는 거의 0.95 를 넘음 (재 봄)
        var known = new List<int>(_hand?.Tiles ?? new());
        int odd = Misplaced(raw.Hand);
        var fresh = Enumerable.Range(0, raw.Hand.Count).OrderBy(i => i == odd).Where(i => raw.Hand[i].Tile >= 0 && !known.Remove(raw.Hand[i].Tile)).ToList();
        // 그 뒤로 내가 버리지도 울지도 않았음. 메뉴에 가려진 사이에 버렸거나 버리자마자 울려 나갔을 수도 있어서 기억과 남의 운 패까지 봄
        bool still = _hand is { } was && Put(was).Count == 0 && raw.Rivers[0].Count <= _rivers[0].Count && FromMe(raw.Melds).Count <= FromMe(Groups).Count
            && raw.Melds[0].Count <= _melds[0].Count && fresh.Count <= 2;
        fresh.RemoveAll(i => raw.Hand[i].Sure >= (still ? sure : clear) && i != odd);
        // 앞에서 뽑아 둔 패 하나만 안 맞음: 가렸거나 방금 버려서 날아가는 중
        bool hid = still && _drew is { } drew && known.Count == 1 && known[0] == drew.Tile && !(raw.Drawn is { } d0 && (d0.Tile == drew.Tile || d0.Sure >= sure));
        bool vague = !hid && raw.Drawn is { Sure: < clear } d && !known.Contains(d.Tile);
        _doubt = fresh.Count > 0 || hid || vague ? _doubt + 1 : 0;
        if (_doubt is 0 or > 6) return false;
        foreach (int i in fresh) raw.Hand[i] = raw.Hand[i] with { Tile = -1, Sure = 0 };
        if (hid) raw.Drawn = _drew! with { Sure = 0.5 };
        return vague;
    }

    // 손패는 종류 순서대로 놓임. 딱 한 장만 빼면 순서가 맞을 때 그 칸 (자동 정렬을 꺼 두면 여러 장이 안 맞으니 해당 없음). 없으면 -1
    private static int Misplaced(List<Seen> hand)
    {
        bool Sorted(int skip)
        {
            int last = int.MinValue;
            for (int i = 0; i < hand.Count; i++)
            {
                if (i == skip || hand[i].Tile < 0) continue;
                int key = Tiles.SortKey(hand[i].Tile);
                if (key < last) return false;
                last = key;
            }
            return true;
        }
        if (Sorted(-1)) return -1;
        var one = Enumerable.Range(0, hand.Count).Where(i => hand[i].Tile >= 0 && Sorted(i)).ToArray();
        return one.Length == 0 ? -1 : one.MinBy(i => hand[i].Sure);
    }

    // 손가락에 가렸거나 못 읽은 손패를 앞 손패로 채움: 앞 손패에서 지금 보이는 것과 그사이 버린 것을 빼면 남는 것
    private void Fill(Shot shot)
    {
        var blank = Enumerable.Range(0, shot.Hand.Count).Where(i => shot.Hand[i].Tile < 0).ToArray();
        if (blank.Length == 0) return;
        shot.Problem = "손패를 못 읽음";
        shot.Blank = shot.Hand[blank[0]].At;
        if (_hand is not { } was) return;
        var left = new List<int>(was.Tiles);
        foreach (var t in shot.Hand) left.Remove(t.Tile);
        // 뽑은 패를 들고 있던 그대로면 그것도 뺌. 새로 뽑은 패는 앞 손패에 없음
        if (was.Drawn && shot.Drawn is { } d) left.Remove(d.Tile);
        foreach (int t in Put(was)) left.Remove(t);
        left = left.OrderBy(Tiles.SortKey).ToList();
        if (left.Count != blank.Length)
        {
            // 여럿 남으면 양옆 패 사이에 들어갈 수 있는 것만 (손패는 순서대로 놓임)
            if (blank.Length != 1) return;
            int at = blank[0];
            int low = at > 0 ? Tiles.SortKey(shot.Hand[at - 1].Tile) : int.MinValue, high = at + 1 < shot.Hand.Count ? Tiles.SortKey(shot.Hand[at + 1].Tile) : int.MaxValue;
            left = left.Where(t => Tiles.SortKey(t) >= low && Tiles.SortKey(t) <= high).Distinct().ToList();
            if (left.Count != 1) return;
        }
        for (int i = 0; i < blank.Length; i++) shot.Hand[blank[i]] = shot.Hand[blank[i]] with { Tile = left[i], Sure = 0.5 };
        shot.Problem = null;
        shot.Blank = null;
    }
}
