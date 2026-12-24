namespace KshMahjong.Core;

// 정해진 세계(World)에서 내 선택 하나를 두고 판이 끝날 때까지 돌려 봄. 그 뒤는 네 명 다 Policy 로 둠
//  규칙은 Round 와 같은 점수·리치·후리텐·유국. 드물고 느린 것만 뺐음: 남의 깡, 도중유국, 더블론(먼저 앉은 사람만), 책임지불
internal sealed class Rollout
{
    public struct Outcome
    {
        public int Winner, Loser;               // -1 = 유국 / 쯔모
        public int Points;                      // 난 사람 점수 (본장·공탁 빼고)
        public bool Riichi;                     // 내가 리치했는지
        public bool Ready;                      // 끝났을 때 내가 텐파이였는지 (났으면 true)
        public int AtOnce;                      // 첫 버림패로 바로 쏘였으면 그 자리, 아니면 0
        public int D0, D1, D2, D3;              // 자리마다 점수 이동 (나 기준 0~3)
        public ulong Yaku;                      // 내가 났으면 붙은 역 (YakuBits)
    }

    private readonly Player[] _seats = { new(), new(), new(), new() };
    private readonly Board _board = new();
    private readonly Policy _policy = new();
    private readonly int[] _delta = new int[4];
    private World _world = null!;
    private int _next, _doraShown, _honba;
    private Outcome _out;
    private bool _first;

    public Outcome Run(World world, Board root, in Act act, int from, int honba, int doraShown)
    {
        _world = world;
        for (int q = 0; q < 4; q++) _seats[q].CopyFrom(world.Seats[q]);
        _board.CopyFrom(root);
        _next = 0;
        _first = false;
        _honba = honba;
        _doraShown = doraShown;
        Array.Clear(_delta);
        _out = new Outcome { Winner = -1, Loser = -1 };
        var me = _seats[0];
        bool over;
        switch (act.Kind)
        {
            case ActKind.Discard:
            case ActKind.Riichi:
                me.Remove(act.Tile);
                _policy.Settle(me, _board);
                me.Dama = me.Waits != 0 && act.Kind == ActKind.Discard;
                _first = true;
                over = After(0, act.Tile, act.Kind == ActKind.Riichi);
                break;
            case ActKind.Chi:
            case ActKind.Pon:
            {
                int k = Tiles.Kind(act.Tile);
                me.Remove(act.A);
                me.Remove(act.B);
                Meld(0, act.Kind == ActKind.Chi, Tiles.Kind(act.A), Tiles.Kind(act.B), act.Tile, (Tiles.IsRed(act.A) ? 1 : 0) + (Tiles.IsRed(act.B) ? 1 : 0), out ulong banned);
                over = Throw(0, banned);
                break;
            }
            case ActKind.OpenKan:
            case ActKind.ClosedKan:
            case ActKind.AddedKan:
                over = Kan(act);
                break;
            case ActKind.Tsumo:
                over = Win(0, -1, Tiles.Kind(act.Tile), false);
                break;
            case ActKind.Ron:
                over = Win(0, from, Tiles.Kind(act.Tile), Tiles.IsRed(act.Tile));
                break;
            case ActKind.NineKinds:
                over = true;
                break;
            default:     // 넘기기. 패가 없으면(-1) 고를 것 없이 상대 차례를 기다리는 자리
                if (act.Tile < 0) me.Dama = me.Closed && me.Waits != 0;
                else if ((me.Waits >> Tiles.Kind(act.Tile) & 1) != 0) me.Missed = true;
                over = Next((from + 1) % 4);
                break;
        }
        _ = over;
        _out.D0 = _delta[0]; _out.D1 = _delta[1]; _out.D2 = _delta[2]; _out.D3 = _delta[3];
        _out.Riichi = me.Riichi;
        _out.Ready = _out.Winner == 0 || me.Waits != 0;
        return _out;
    }

    private int DrawsLeft => (_board.WallLeft + 3) / 4;

    // ----- 차례 돌리기: 꼬리를 물고 부르지 않게 반복문으로 -----
    private int _turn;

    private bool Next(int p)
    {
        _turn = p;
        while (true)
        {
            if (_board.WallLeft <= 0) { Exhausted(); return true; }
            _board.WallLeft--;
            int q = _turn, id = _world.Wall[_next++], k = Tiles.Kind(id);
            var s = _seats[q];
            if (!s.Riichi) s.Missed = false;
            s.Take(id);
            if ((s.Waits >> k & 1) != 0 && Win(q, -1, k, false)) return true;
            bool over;
            if (s.Riichi)
            {
                s.Remove(id);
                over = After(q, id, false, loop: true);
            }
            else over = Throw(q, 0, loop: true);
            if (over) return true;
        }
    }

    // 고르고 버림
    private bool Throw(int p, ulong banned, bool loop = false)
    {
        var s = _seats[p];
        var pick = _policy.Discard(_seats, p, _board, DrawsLeft, banned);
        int id = s.Drop(pick.Kind);
        Policy.Settle(s, pick);
        if (p == 0 && s.Dama && s.Waits == 0) s.Dama = false;
        return After(p, id, pick.Riichi, loop);
    }

    // 버린 뒤: 론 -> 리치 성립 -> 퐁·치 -> 다음 사람. loop 면 다음 차례만 정해 두고 돌아감 (false = 안 끝남)
    private bool After(int p, int id, bool riichi, bool loop = false)
    {
        int k = Tiles.Kind(id);
        ulong bit = 1UL << k;
        var s = _seats[p];
        _board.Seen[k]++;
        s.River |= bit;
        s.Ippatsu = false;
        if (s.Riichi) s.Safe |= bit; else { s.Safe = s.River; s.Missed = false; }

        for (int i = 1; i < 4; i++)
        {
            int q = (p + i) % 4;
            var o = _seats[q];
            if ((o.Waits & bit) != 0)
            {
                if (!o.Missed && (o.Waits & o.River) == 0 && Win(q, p, k, Tiles.IsRed(id)))
                {
                    if (_first) _out.AtOnce = q;
                    return true;
                }
                o.Missed = true;
            }
            o.Safe |= bit;
        }
        _first = false;
        if (riichi)
        {
            s.Riichi = s.Ippatsu = true;
            _delta[p] -= 1000;
            _board.Bonus += 1000;
        }

        if (_board.WallLeft > 0)
        {
            int caller = -1;
            (bool Run, int A, int B) call = default;
            for (int i = 1; i < 4; i++)
            {
                int q = (p + i) % 4;
                var o = _seats[q];
                if (o.Riichi || o.MeldCount == 4 || i > 1 && o.C[k] < 2) continue;
                if (o.Accepts == 0 && o.Shanten >= 9) _policy.Settle(o, _board);
                if (_policy.Call(_seats, q, _board, k, i == 1, DrawsLeft, Tiles.IsRed(id)) is not { } c) continue;
                if (caller >= 0 && c.Run) continue;
                caller = q;
                call = c;
                if (!c.Run) break;          // 퐁이 치보다 먼저
            }
            if (caller >= 0)
            {
                var o = _seats[caller];
                int reds = (Tiles.IsRed(o.Drop(call.A)) ? 1 : 0) + (Tiles.IsRed(o.Drop(call.B)) ? 1 : 0);
                Meld(caller, call.Run, call.A, call.B, id, reds, out ulong banned);
                return Throw(caller, banned, loop);
            }
        }
        _turn = (p + 1) % 4;
        return loop ? false : Next(_turn);
    }

    private void Meld(int p, bool run, int a, int b, int called, int reds, out ulong banned)
    {
        int k = Tiles.Kind(called), low = run ? Math.Min(k, Math.Min(a, b)) : k;
        _seats[p].AddMeld(new MeldShape(low, run, true, false), _board.Dora[k] + _board.Dora[a] + _board.Dora[b] + reds + (Tiles.IsRed(called) ? 1 : 0));
        _board.Seen[a]++;
        _board.Seen[b]++;
        foreach (var s in _seats) s.Ippatsu = false;
        banned = 1UL << k;
        if (run && k == low && k % 9 <= 5) banned |= 1UL << (k + 3);
        if (run && k == low + 2 && k % 9 >= 3) banned |= 1UL << (k - 3);
    }

    // 내 깡 (첫 선택일 때만): 도라를 하나 더 열고 영상패를 뽑음
    private bool Kan(in Act act)
    {
        var me = _seats[0];
        int k = Tiles.Kind(act.Tile), red = Tiles.RedOf(k), inHand = me.C[k];
        me.C[k] = 0;
        if (red >= 0) me.Reds &= ~(1 << (red - Tiles.Kinds));
        if (act.Kind == ActKind.AddedKan)
        {
            for (int i = 0; i < me.MeldCount; i++) if (!me.Melds[i].Run && me.Melds[i].Kind == k) me.Melds[i] = me.Melds[i] with { Kan = true };
            me.MeldDora += _board.Dora[k] + (Tiles.IsRed(act.Tile) ? 1 : 0);
        }
        else me.AddMeld(new MeldShape(k, false, act.Kind == ActKind.OpenKan, true), _board.Dora[k] * 4 + (red >= 0 ? 1 : 0));
        _board.Seen[k] += inHand;
        foreach (var s in _seats) s.Ippatsu = false;

        int extra = Tiles.DoraFrom(_world.Wall[_world.WallCount - 1 - 2 * _doraShown]);      // 새 도라 표시패
        _board.Dora[extra]++;
        _board.Seen[Tiles.Kind(_world.Wall[_world.WallCount - 1 - 2 * _doraShown])]++;
        _doraShown++;
        foreach (var s in _seats)
            for (int i = 0; i < s.MeldCount; i++)
                s.MeldDora += s.Melds[i].Run ? (extra >= s.Melds[i].Kind && extra <= s.Melds[i].Kind + 2 ? 1 : 0) : s.Melds[i].Kind == extra ? s.Melds[i].Kan ? 4 : 3 : 0;

        _board.WallLeft--;
        me.Waits = Shanten.Accepts(me.C, out int sh, me.Need);
        if (sh != 0) me.Waits = 0;
        int id = _world.Wall[_next++], dk = Tiles.Kind(id);
        me.Take(id);
        if ((me.Waits >> dk & 1) != 0 && Win(0, -1, dk, false, rinshan: true)) return true;
        if (me.Riichi) { me.Remove(id); return After(0, id, false); }
        return Throw(0, 0);
    }

    // 날 수 있으면 점수를 나누고 true. 쯔모면 화료패가 이미 손에 있음
    private bool Win(int p, int loser, int kind, bool redTile, bool rinshan = false)
    {
        var s = _seats[p];
        bool tsumo = loser < 0;
        if (!tsumo) s.C[kind]++;
        int dora = s.MeldDora + s.RedCount + (redTile ? 1 : 0);
        for (int k = 0; k < 34; k++) if (s.C[k] > 0) dora += s.C[k] * _board.Dora[k];
        if (s.Riichi)
            for (int i = 0; i < _doraShown; i++)
            {
                int u = Tiles.DoraFrom(_world.Wall[_world.WallCount - 2 - 2 * i]);
                dora += s.C[u];
                for (int m = 0; m < s.MeldCount; m++) if (s.Melds[m].Kind == u) dora += 4;        // 리치한 손의 몸통은 안깡뿐
            }
        var ctx = new Score.Context(s.Dealer, _board.RoundWind, s.Wind, s.Riichi, tsumo, s.Ippatsu, false, _board.WallLeft == 0 && !rinshan, rinshan);
        var r = Score.Evaluate(s.C, kind, ctx, dora, s.Melds.AsSpan(0, s.MeldCount));
        if (!tsumo) s.C[kind]--;
        if (r == null) return false;

        _out.Winner = p;
        _out.Loser = loser;
        _out.Points = r.Total;
        if (p == 0) _out.Yaku = YakuBits.Of(r);
        int sticks = _board.Bonus - _honba * 300;
        if (tsumo)
            for (int i = 1; i < 4; i++)
            {
                int q = (p + i) % 4;
                _delta[q] -= Score.TsumoShare(r.Total, s.Dealer, _seats[q].Dealer) + _honba * 100;
            }
        else _delta[loser] -= r.Total + _honba * 300;
        _delta[p] += r.Total + _honba * 300 + sticks;
        return true;
    }

    private void Exhausted()
    {
        int n = 0;
        foreach (var s in _seats) if (s.Waits != 0) n++;
        if (n is 0 or 4) return;
        for (int q = 0; q < 4; q++) _delta[q] += _seats[q].Waits != 0 ? 3000 / n : -3000 / (4 - n);
    }
}
