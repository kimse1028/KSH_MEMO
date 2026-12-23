namespace KshMahjong.Core;

// 컴퓨터 상대: 자기 자리에서 보이는 것만 보고 Policy 로 고름 (남의 손패·산은 안 봄)
public sealed class Bot
{
    private readonly Policy _policy = new();
    private readonly Player[] _seats = { new(), new(), new(), new() };
    private readonly Board _board = new();

    public Act Choose(GameView view, Ask ask)
    {
        Load(view, _seats, _board);
        var me = _seats[0];
        int draws = Draws(view);
        if (ask.MyTurn) return Turn(view, ask, me, draws);

        foreach (var a in ask.Acts) if (a.Kind == ActKind.Ron) return a;
        int kind = Tiles.Kind(ask.Tile);
        _policy.Settle(me, _board);
        // 버려진 패는 이미 Seen 에 들어 있음
        if (_policy.Call(_seats, 0, _board, kind, ask.Acts.Any(a => a.Kind == ActKind.Chi), draws, Tiles.IsRed(ask.Tile)) is { } call)
        {
            // 적5 를 내놓을 수 있으면 내놓음 (도라 수는 같고, 손에 남은 5 가 버리기 쉬움)
            var fits = ask.Acts.Where(a => a.Kind == (call.Run ? ActKind.Chi : ActKind.Pon) && Tiles.Kind(a.A) == call.A && Tiles.Kind(a.B) == call.B)
                .OrderByDescending(a => (Tiles.IsRed(a.A) ? 1 : 0) + (Tiles.IsRed(a.B) ? 1 : 0)).ToList();
            if (fits.Count > 0) return fits[0];
        }
        return new Act(ActKind.Pass);
    }

    private Act Turn(GameView view, Ask ask, Player me, int draws)
    {
        foreach (var a in ask.Acts) if (a.Kind == ActKind.Tsumo) return a;
        foreach (var a in ask.Acts)
        {
            // 아홉 종류 이상이어도 국사가 가까우면(10종 이상 + 머리) 계속
            if (a.Kind == ActKind.NineKinds && Shanten.ThirteenOrphans(me.C) > 2) return a;
            if (a.IsKan && _policy.WantsKan(_seats, 0, _board, Tiles.Kind(a.Tile), draws)) return a;
        }
        ulong banned = ~0UL;
        foreach (var a in ask.Acts) if (a.Kind == ActKind.Discard) banned &= ~(1UL << Tiles.Kind(a.Tile));
        var pick = _policy.Discard(_seats, 0, _board, draws, banned);
        int tile = -1;
        foreach (var a in ask.Acts)
            if (a.Kind == ActKind.Discard && Tiles.Kind(a.Tile) == pick.Kind && (tile < 0 || Tiles.IsRed(tile))) tile = a.Tile;   // 적5 는 남김
        // 뽑은 패와 같은 종류면 뽑은 걸 버림
        if (view.Drawn && Tiles.Kind(view.Hand[^1]) == pick.Kind && !Tiles.IsRed(view.Hand[^1])) tile = view.Hand[^1];
        return pick.Riichi && ask.Acts.Contains(new Act(ActKind.Riichi, tile)) ? new Act(ActKind.Riichi, tile) : new Act(ActKind.Discard, tile);
    }

    internal static int Draws(GameView v) => (v.WallLeft + 3) / 4;

    // 보이는 판 -> 계산용 상태. 자리는 나 기준. 남의 손은 비워 둠
    internal static void Load(GameView view, Player[] seats, Board board)
    {
        Array.Clear(board.Seen);
        Array.Clear(board.Dora);
        foreach (int id in view.Visible) board.Seen[Tiles.Kind(id)]++;
        foreach (int id in view.DoraIndicators) board.Dora[Tiles.DoraFrom(id)]++;
        board.RoundWind = view.RoundWind;
        board.WallLeft = view.WallLeft;
        board.Bonus = view.Honba * 300 + view.Sticks * 1000;
        for (int q = 0; q < 4; q++)
        {
            var s = seats[q];
            Array.Clear(s.C);
            s.Reds = s.MeldCount = s.MeldDora = 0;
            s.Closed = true;
            s.Riichi = view.Riichi[q];
            s.Ippatsu = s.Dama = false;
            s.Wind = view.WindOf(q);
            s.Dealer = s.Wind == Tiles.East;
            s.Missed = q == 0 && view.Furiten;
            s.Shanten = 9;
            s.Accepts = s.Waits = 0;
            s.River = 0;
            foreach (var t in view.Rivers[q]) s.River |= 1UL << Tiles.Kind(t.Tile);
            s.Safe = s.River | view.Passed(q);
            if (s.Riichi) foreach (int k in DangerMap.SafeTiles(view, q)) s.Safe |= 1UL << k;
            foreach (var m in view.Melds[q])
            {
                int dora = 0;
                foreach (int id in m.Tiles) dora += board.Dora[Tiles.Kind(id)] + (Tiles.IsRed(id) ? 1 : 0);
                s.AddMeld(m.Shape, dora);
            }
        }
        foreach (int id in view.Hand) seats[0].Take(id);
    }
}
