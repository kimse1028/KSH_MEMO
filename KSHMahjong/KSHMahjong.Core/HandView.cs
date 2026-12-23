namespace KshMahjong.Core;

// 버림패 하나
public sealed record RiverTile(int Tile, bool Riichi = false, bool Drawn = false);   // Drawn = 쯔모기리 (뽑자마자 버림)

// 내 자리에서 보이는 판 (문제 하나의 바탕)
//  자리 0 = 나, 1 = 하가(오른쪽), 2 = 대면, 3 = 상가(왼쪽)
public sealed class HandView
{
    public required IReadOnlyList<int> Hand { get; init; }              // 14장 (마지막이 방금 뽑은 패)
    public required IReadOnlyList<IReadOnlyList<RiverTile>> Rivers { get; init; }
    public required IReadOnlyList<int> DoraIndicators { get; init; }     // 도라 표시패 (id)
    public int RoundWind { get; init; } = Tiles.East;
    public int SeatWind { get; init; } = Tiles.South;
    public int Turn { get; init; } = 1;                                  // 몇 순째 (내 차례 번호)

    // 보이는 패 전부 (버림패 + 도라 표시패). 내 손은 뺌
    public IEnumerable<int> Visible => Rivers.SelectMany(r => r).Select(t => t.Tile).Concat(DoraIndicators);

    public int[] UnseenKinds()
    {
        var u = new int[34];
        Array.Fill(u, 4);
        foreach (int id in Hand) u[Tiles.Kind(id)]--;
        foreach (int id in Visible) u[Tiles.Kind(id)]--;
        for (int k = 0; k < 34; k++) u[k] = Math.Max(0, u[k]);
        return u;
    }

    // 앞으로 내가 뽑을 수 있는 횟수 (한 판에 보통 18순)
    public int DrawsLeft => Math.Max(1, 18 - Turn);

    public int DoraCount(int id)
    {
        int n = Tiles.IsRed(id) ? 1 : 0;
        foreach (int ind in DoraIndicators) if (Tiles.DoraFrom(ind) == Tiles.Kind(id)) n++;
        return n;
    }

    public int RiichiIndex(int seat)
    {
        for (int i = 0; i < Rivers[seat].Count; i++) if (Rivers[seat][i].Riichi) return i;
        return -1;
    }

    // 자리 seat 의 바람 (나 기준으로 오른쪽이 다음 바람)
    public int WindOf(int seat) => Tiles.East + (SeatWind - Tiles.East + seat) % 4;
}
