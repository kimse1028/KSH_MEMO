namespace KshMahjong.Core.Screen;

// 지금 내가 골라야 하는 자리 하나 (훈수에 넣을 것)
//  Put = 그때까지 내가 버린 장수 (못 읽은 패까지)
public sealed record Spot(GameView View, Ask Ask, Shot Shot, string Round, int Rounds, int Put)
{
    // 같은 자리인지 (점수를 늦게 읽는 것 정도로는 다시 계산하지 않음)
    public string Key => Shot.Key + "|" + Ask.From + "|" + Ask.Tile + "|" + string.Join(',', Ask.Acts);
}

// 화면을 이어서 보면서 판을 따라감: 누가 언제 버렸는지, 누가 울었는지, 지금 내 차례인지
//  - 화면 한 장에는 버린 순서와 울려 나간 패가 안 보임. 앞 장면과 견줘서 채움
//  - 중간부터 보기 시작했으면 순서는 자리 차례대로 어림함 (다음 국부터는 정확함)
public sealed class Follower
{
    private readonly List<RiverTile>[] _rivers = { new(), new(), new(), new() };
    private readonly HashSet<string> _melds = new(), _kans = new();
    private int _shown;                                 // 앞 장면에 놓여 있던 버림패 수
    private int _order, _last = -1, _next = -1, _dora = -1, _dealer = -1, _firstDealer = -1, _wind = Tiles.East, _number, _honba;
    private int _myCallAt = -1, _myKanAt = -1;          // 이번 순에 울었음 / 깡했음 (그때까지 내가 버린 장수)
    private int[] _scores = { 25000, 25000, 25000, 25000 };
    private int _sticks;                                // 놓인 리치봉: 10만 점에서 모자란 만큼
    private bool _started;
    private int? _round;                                // 앞 장면이 몇 번째 국이었는지 (Shot.Round)
    private bool _again;                                // 다음에 읽은 판으로 이 국을 처음부터 (Refresh)
    private readonly HashSet<int> _taken = new();       // 울려 나갔는데 누가 울었는지 아직 못 본 버림패 (RiverTile.Order)
    public bool ScoresKnown { get; private set; }       // 점수판을 한 번이라도 제대로 읽었는지 (아니면 25,000점씩으로 어림)

    public bool South { get; set; } = true;             // 반장전인지 (화면에 남장이 보이면 저절로 반장전)
    public int Dealer => _dealer;
    public int Last => _last;                           // 마지막으로 버린 사람. 그 패가 울려 나갔으면 -1 (v3.13)
    public IReadOnlyList<RiverTile> River(int seat) => _rivers[seat];
    public string RoundName => (_wind == Tiles.East ? "동" : _wind == Tiles.South ? "남" : "서") + Math.Max(1, _number) + "국" + (_honba > 0 ? $" {_honba}본장" : "");
    public GameView? View { get; private set; }         // 마지막으로 읽은 판
    public int Rounds { get; private set; }             // 새 국을 볼 때마다 1씩

    public void Reset()
    {
        Clear();
        _firstDealer = _dealer = -1;
        _wind = Tiles.East;
        _number = _honba = 0;
        _scores = new[] { 25000, 25000, 25000, 25000 };
        _sticks = 0;
        ScoresKnown = false;
        View = null;
        _round = null;
        _again = false;
    }

    // 이 국을 지금 보이는 판으로 처음부터 다시 따라감 (점수와 국 이름은 그대로). 버린 순서는 어림이 됨
    public void Restart()
    {
        Clear();
        _started = true;
        View = null;
    }

    // 사람이 [다시 읽기] 를 누름 (v3.13): 다음에 읽은 판으로 처음부터. 못 읽는 사이에 다음 국으로 넘어갔으면 새 국으로 셈
    public void Refresh() => _again = true;

    private void Clear()
    {
        foreach (var r in _rivers) r.Clear();
        _melds.Clear();
        _kans.Clear();
        _taken.Clear();
        _order = _shown = 0;
        _last = _next = -1;
        _dora = -1;
        _myCallAt = _myKanAt = -1;
        _started = false;
    }

    // 멈춘 장면 하나를 넣음 (앞뒤가 맞는 것만). 내가 고를 게 있으면 그 자리를 돌려줌
    public Spot? Feed(Shot shot)
    {
        if (!shot.Ok) return null;
        // 원래(v3.9.2): 늘 NewRound 로만. 이어서 읽을 때는 이제 Steady 가 셈
        bool next = shot.Round is { } round ? round != _round : NewRound(shot);
        if (_again)
        {
            _again = false;
            next = next || NewRound(shot);              // 기억(Steady)도 지워서 거기서는 새 국인지 모름
            if (!next) Restart();
        }
        if (next)
        {
            Clear();
            _dealer = -1;                               // 원래: 앞 국 오야를 그대로 뒀음 (새 국에서 못 읽으면 바람이 틀림)
            // 모두 25,000점으로 돌아갔으면 새 대국: 첫 오야부터 다시 셈
            if (_scores.Any(s => s != 25000) && shot.Scores.All(s => s == 25000)) (_firstDealer, _wind, _number, _honba) = (-1, Tiles.East, 0, 0);
        }
        _round = shot.Round;
        _dora = shot.Dora[0].Tile;
        if (shot.Dealer >= 0) _dealer = shot.Dealer;
        // 오야 칸은 못 읽었어도 "동3국" 은 읽었으면 앎
        else if (_dealer < 0 && _firstDealer >= 0 && shot.RoundNumber > 0) _dealer = (_firstDealer + shot.RoundNumber - 1) % 4;
        if (_dealer < 0)
        {
            View = null;
            return null;
        }
        Name(shot);
        Calls(shot);
        Discards(shot);
        _started = true;
        _shown = shot.Rivers.Sum(r => r.Count);
        Money(shot);

        // ----- 내가 고를 게 있는지 -----
        bool mine = Mine(shot);
        int from = -1, tile = -1;
        if (!mine)
        {
            // 불이 켜진 사람 = 방금 버린 사람. 다음 사람이 뽑으면 불이 넘어가고 그 패는 못 부름
            if (_last > 0 && (shot.Turn < 0 || shot.Turn == _last) && _rivers[_last].LastOrDefault() is { Called: false, Tile: >= 0 } put) (from, tile) = (_last, put.Tile);
        }
        bool called = mine && _myCallAt == _rivers[0].Count, kan = mine && _myKanAt == _rivers[0].Count;
        View = Build(shot, mine, called, from);
        if (!mine && from < 0) return null;
        var ask = Asking(View, tile, from, kan);
        return ask == null ? null : new Spot(View, ask, shot, RoundName, Rounds, _rivers[0].Count);
    }

    private static bool Mine(Shot shot) => (shot.Hand.Count + (shot.Drawn != null ? 1 : 0)) % 3 == 2;
    private Ask? Asking(GameView view, int tile, int from, bool kan) => Round.AskFor(view, tile, from, from < 0 ? 0 : Passed(0, view.Riichi[0], skipLast: true), kan);

    // 마지막 버림패가 사실은 tile 이었다면 내가 부를 수 있는지 (v3.13, Watcher.Guess)
    public bool Callable(Shot shot, int tile)
    {
        if (Mine(shot) || _last <= 0 || _rivers[_last].Count == 0 || _rivers[_last][^1].Called) return false;
        var river = _rivers[_last];
        var was = river[^1];
        river[^1] = was with { Tile = tile };
        try { return Asking(Build(shot, false, false, _last), tile, _last, false) != null; }
        finally { river[^1] = was; }
    }

    private bool NewRound(Shot shot)
    {
        if (!_started) return false;
        if (shot.Dora[0].Tile != _dora) return true;
        if (shot.Dealer >= 0 && shot.Dealer != _dealer) return true;
        // 울면 한 장 줄어들 뿐이라, 두 장 넘게 줄거나 몸통이 없어지면 새 국
        return shot.Rivers.Sum(r => r.Count) <= _shown - 2 || shot.Melds.Sum(m => m.Count) < _melds.Count;
    }

    // ================= 국 이름 =================
    private void Name(Shot shot)
    {
        if (!_started) Rounds++;
        if (shot.RoundNumber > 0) _firstDealer = (_dealer - (shot.RoundNumber - 1) + 4) % 4;
        else if (_firstDealer < 0) _firstDealer = _dealer;
        int number = (_dealer - _firstDealer + 4) % 4 + 1;
        // 바람 글자를 못 읽어도 4국 다음에 1국이 오면 다음 바람
        if (shot.RoundWind is Tiles.East or Tiles.South or Tiles.West) _wind = shot.RoundWind;
        else if (_number == 4 && number == 1) _wind = Math.Min(Tiles.West, _wind + 1);
        _number = number;
        if (shot.Honba >= 0) _honba = shot.Honba;
    }

    private int LastRound => South || _wind != Tiles.East ? 7 : 3;

    // 네 점수에 리치봉까지 더하면 늘 10만 점. 안 맞으면 잘못 읽었거나 움직이는 중이니 앞 점수를 그대로 씀
    private void Money(Shot shot)
    {
        if (shot.Scores.Any(s => s == null)) return;
        var now = shot.Scores.Select(s => s!.Value).ToArray();
        int sum = now.Sum();
        if (now.Any(s => s % 100 != 0) || sum > 100000 || (100000 - sum) % 1000 != 0 || 100000 - sum > 12000) return;
        _scores = now;
        _sticks = (100000 - sum) / 1000;
        ScoresKnown = true;
    }

    // ================= 버림패 이어 붙이기 =================
    private void Calls(Shot shot)
    {
        for (int q = 0; q < 4; q++)
            foreach (var seen in shot.Melds[q])
            {
                var m = seen.Meld;
                if (m.Kan && q == 0 && _kans.Add($"{m.Kind}")) _myKanAt = _started ? _rivers[0].Count : -1;
                if (m.Called < 0 || !_melds.Add($"{q} {m.Kind} {m.Run} {Tiles.Kind(m.Called)} {m.From} {shot.Melds[q].IndexOf(seen)}")) continue;
                int d = (q + m.From) % 4;
                int at = _rivers[d].FindLastIndex(t => !t.Called && t.Tile == m.Called);
                // 못 읽었거나 잘못 읽은 버림패가 울려 나갔으면 이제 무슨 패인지 앎
                // 원래: 못 읽은 것(Tile < 0)만 이렇게 찾았음 -> 잘못 읽은 패가 울려 나가면 버린 장수가 그 국 내내 하나 모자랐음
                if (at < 0 && _rivers[d].Count > 0 && !_rivers[d][^1].Called && _rivers[d].Count(t => !t.Called) > shot.Rivers[d].Count) at = _rivers[d].Count - 1;
                int gone = _rivers[d].FindLastIndex(t => _taken.Contains(t.Order) && (t.Tile < 0 || Tiles.Kind(t.Tile) == Tiles.Kind(m.Called)));
                if (gone >= 0) _taken.Remove(_rivers[d][gone].Order);          // 없어진 것만 봤던 패를 이 사람이 울었음
                else if (at >= 0 && at == _rivers[d].Count - 1) _rivers[d][at] = _rivers[d][at] with { Tile = m.Called, Called = true };
                else
                {
                    // 버리는 걸 못 보고 이미 울려 나간 패: 리치 앞에, 아니면 끝에
                    int riichi = _rivers[d].FindIndex(t => t.Riichi);
                    _rivers[d].Insert(riichi >= 0 ? riichi : _rivers[d].Count, new RiverTile(m.Called, Called: true, Order: ++_order));
                }
                _last = -1;
                _next = q;                                  // 운 사람이 이어서 버림
                if (q == 0 && !m.Kan && _started) _myCallAt = _rivers[0].Count;
            }
    }

    private void Discards(Shot shot)
    {
        var fresh = new Queue<RiverTile>[4];
        for (int s = 0; s < 4; s++)
        {
            fresh[s] = new();
            var seen = shot.Rivers[s];
            var known = _rivers[s];
            int k = 0;
            for (int i = 0; i < known.Count; i++)
            {
                if (known[i].Called) continue;
                if (k >= seen.Count)
                {
                    // 끝 패 하나만 없어졌으면 누가 울어 간 것 (운 패를 아직 못 읽었을 뿐). 원래(v3.9.2): 늘 잘못 봤던 패로 보고 뺐음
                    if (shot.Round != null && i == known.Count - 1 && known[i].Tile >= 0)
                    {
                        known[i] = known[i] with { Called = true };
                        _taken.Add(known[i].Order);
                        if (_last == s) _last = -1;
                    }
                    else
                    {
                        // 잘못 봤던 패. 원래(v3.9.2): 그 뒤를 다 지웠음 -> 울려 나간 것까지 없어짐
                        for (int j = known.Count - 1; j >= i; j--) if (!known[j].Called) known.RemoveAt(j);
                        // 원래(v3.9.2): _last 를 그대로 둬서, 한 장뿐이던 버림패가 빠지면 아래에서 예외 -> 다음 패가 놓일 때까지 "못 찾음" 으로 나왔음
                        if (_last == s) _last = -1;
                    }
                    break;
                }
                if (known[i].Tile != seen[k].Tile || known[i].Riichi != seen[k].Side) known[i] = known[i] with { Tile = seen[k].Tile, Riichi = seen[k].Side };
                k++;
            }
            // 울려 나간 줄 알았는데 아무도 안 울었고 그 자리에 그대로 다시 보임: 잠깐 가려졌던 것 (v3.10)
            if (k < seen.Count && known.Count > 0 && known[^1] is { Called: true } back && _taken.Contains(back.Order) && back.Tile == seen[k].Tile)
            {
                known[^1] = back with { Called = false };
                _taken.Remove(back.Order);
                if (back.Order == _order) (_last, _next) = (s, (s + 1) % 4);
                k++;
            }
            for (; k < seen.Count; k++) fresh[s].Enqueue(new RiverTile(seen[k].Tile, seen[k].Side));
        }
        // 새로 놓인 패들: 마지막에 버린 사람 다음(누가 울었으면 그 사람)부터 차례로
        int turn = _next >= 0 ? _next : _dealer, fed = 0;
        for (int guard = 0; fresh.Any(q => q.Count > 0) && guard < 200; guard++, turn = (turn + 1) % 4)
        {
            if (fresh[turn].Count == 0) continue;
            _rivers[turn].Add(fresh[turn].Dequeue() with { Order = ++_order });
            _last = turn;
            _next = (turn + 1) % 4;
            fed |= 1 << turn;
        }
        // 그사이 누가 울어서 차례가 건너뛰었으면 어림이 틀림 -> 불이 켜진 사람이 방금 버린 것이 마지막
        if (shot.Turn >= 0 && shot.Turn != _last && (fed >> shot.Turn & 1) != 0)
        {
            var river = _rivers[shot.Turn];
            river[^1] = river[^1] with { Order = ++_order };
            _last = shot.Turn;
            _next = (_last + 1) % 4;
        }
    }

    // seat 가 마지막으로 버린 뒤 (all = 리치한 뒤) 남들이 버린 패
    private ulong Passed(int seat, bool all = false, bool skipLast = false)
    {
        int since = all && _rivers[seat].FindIndex(t => t.Riichi) is >= 0 and var r ? _rivers[seat][r].Order : _rivers[seat].Count > 0 ? _rivers[seat].Max(t => t.Order) : 0;
        ulong passed = 0;
        for (int q = 0; q < 4; q++)
            if (q != seat)
                foreach (var t in _rivers[q])
                    if (t.Tile >= 0 && t.Order > since && !(skipLast && t.Order == _order)) passed |= 1UL << Tiles.Kind(t.Tile);
        return passed;
    }

    // ================= 훈수에 넣을 판 =================
    private GameView Build(Shot shot, bool mine, bool called, int from)
    {
        var hand = shot.Hand.Select(t => t.Tile).ToList();
        if (shot.Drawn is { } d) hand.Add(d.Tile);
        var melds = shot.Melds.Select(m => (IReadOnlyList<Meld>)m.Select(x => x.Meld).ToArray()).ToArray();
        int discards = _rivers.Sum(r => r.Count), kans = melds.Sum(m => m.Count(x => x.Kan));
        // 산에서 뽑은 장수 = 버린 장수 - 울고 버린 순 (치·퐁은 안 뽑고, 대명깡은 왕패에서 뽑음)
        int live = discards - melds.Sum(m => m.Count(x => x.Open)) + (mine ? 1 : 0);
        var riichi = _rivers.Select(r => r.Any(t => t.Riichi)).ToArray();
        // 지금 막 리치하며 버린 패: 아무도 안 부르고 지나가야 리치가 됨
        if (from > 0 && _rivers[from][^1].Riichi && _rivers[from].Count(t => t.Riichi) == 1) riichi[from] = false;
        return new GameView
        {
            Hand = hand,
            // 못 읽은 버림패(-1)는 훈수에는 안 넣음 (장수를 세는 데는 넣음)
            Rivers = _rivers.Select(r => (IReadOnlyList<RiverTile>)r.Where(t => t.Tile >= 0).ToArray()).ToArray(),
            Melds = melds,
            DoraIndicators = shot.Dora.Select(t => t.Tile).ToArray(),
            RoundWind = _wind, SeatWind = Tiles.East + (4 - _dealer) % 4,
            Turn = _rivers[0].Count + 1,
            Scores = (int[])_scores.Clone(),
            RoundIndex = (_wind - Tiles.East) * 4 + _number - 1, LastRound = LastRound, Honba = _honba,
            Sticks = Math.Max(_sticks, riichi.Count(r => r)),
            WallLeft = Math.Clamp(70 - live - kans, 0, 69),
            Riichi = riichi,
            Drawn = mine && !called,
            PassedSafe1 = Passed(1), PassedSafe2 = Passed(2), PassedSafe3 = Passed(3),
        };
    }

    // spot 에서 내가 실제로 고른 것: 그 뒤 판이 어떻게 바뀌었는지로 앎. 아직이거나 모르겠으면 null
    public Act? Answered(Spot spot)
    {
        if (View is not { } now || ReferenceEquals(now, spot.View) || spot.Rounds != Rounds) return null;
        var was = spot.View;
        Act? act = null;
        if (now.Melds[0].Count > was.Melds[0].Count)
        {
            var m = now.Melds[0][^1];
            // 화면의 몸통은 오른쪽부터 읽으므로 새로 생긴 것은 앞의 것들과 견줘서 찾음
            m = now.Melds[0].FirstOrDefault(x => !was.Melds[0].Any(y => y.Kind == x.Kind && y.Type == x.Type && y.Called == x.Called)) ?? m;
            var kind = m.Type switch { MeldKind.Chi => ActKind.Chi, MeldKind.Pon => ActKind.Pon, MeldKind.OpenKan => ActKind.OpenKan, _ => ActKind.ClosedKan };
            act = spot.Ask.Acts.Where(a => a.Kind == kind).Cast<Act?>().FirstOrDefault(a => kind == ActKind.ClosedKan ? Tiles.Kind(a!.Value.Tile) == m.Kind
                : kind == ActKind.OpenKan || m.Tiles.Contains(a!.Value.A) && m.Tiles.Contains(a.Value.B));
        }
        else if (now.Melds[0].FirstOrDefault(x => x.Type == MeldKind.AddedKan && !was.Melds[0].Any(y => y.Type == MeldKind.AddedKan && y.Kind == x.Kind)) is { } added)
            act = spot.Ask.Acts.Where(a => a.Kind == ActKind.AddedKan && Tiles.Kind(a.Tile) == added.Kind).Cast<Act?>().FirstOrDefault();
        else if (spot.Ask.MyTurn)
        {
            if (_rivers[0].Count <= spot.Put) return null;
            var t = _rivers[0][spot.Put];
            // 버린 패를 못 읽었으면 손에서 나간 패로 앎
            int tile = t.Tile >= 0 ? t.Tile : Gone(was.Hand, now.Hand) is { Count: 1 } gone ? gone[0] : -1;
            act = new Act(t.Riichi ? ActKind.Riichi : ActKind.Discard, tile);
        }
        else if (now.Hand.Count % 3 == 2 || now.Rivers.Sum(r => r.Count) > was.Rivers.Sum(r => r.Count) || now.Melds.Sum(m => m.Count) > was.Melds.Sum(m => m.Count)) act = new Act(ActKind.Pass);
        return act is { } done && spot.Ask.Acts.Contains(done) ? done : null;

        static List<int> Gone(IEnumerable<int> before, IEnumerable<int> after)
        {
            var left = before.ToList();
            foreach (int id in after) left.Remove(id);
            return left;
        }
    }
}
