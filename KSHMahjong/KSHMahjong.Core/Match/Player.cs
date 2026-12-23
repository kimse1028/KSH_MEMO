using System.Numerics;

namespace KshMahjong.Core;

// 한 사람의 상태 (시뮬레이션과 컴퓨터 상대가 같이 씀)
internal sealed class Player
{
    public readonly int[] C = new int[34];          // 손에 든 패
    public int Reds;                                // 손에 든 적5 (비트 0 만 1 통 2 삭)
    public readonly MeldShape[] Melds = new MeldShape[4];
    public int MeldCount, MeldDora;                 // 내놓은 몸통 수, 거기 든 도라(적도라까지)
    public bool Closed = true, Riichi, Ippatsu, Dama, Dealer;
    public int Wind;
    public ulong River;                             // 자기가 버린 종류
    public ulong Safe;                              // 이 사람에게 안전한 종류 (자기 버림패 + 리치 뒤 지나간 패)
    public bool Missed;                             // 론을 못 하는 상태 (이번 순 지나감, 리치 뒤 지나감)
    public int Shanten;                             // 버리고 난 13장 기준
    public ulong Accepts;                           // 받는 패 (역이 남는 길만)
    public ulong Waits;                             // 모양으로 나는 패 (텐파이일 때)
    public int Need => 4 - MeldCount;

    public void CopyFrom(Player p)
    {
        p.C.AsSpan().CopyTo(C);
        p.Melds.AsSpan().CopyTo(Melds);
        Reds = p.Reds; MeldCount = p.MeldCount; MeldDora = p.MeldDora;
        Closed = p.Closed; Riichi = p.Riichi; Ippatsu = p.Ippatsu; Dama = p.Dama; Dealer = p.Dealer;
        Wind = p.Wind; River = p.River; Safe = p.Safe; Missed = p.Missed;
        Shanten = p.Shanten; Accepts = p.Accepts; Waits = p.Waits;
    }

    public void Take(int id)
    {
        C[Tiles.Kind(id)]++;
        if (id >= Tiles.Kinds) Reds |= 1 << (id - Tiles.Kinds);
    }

    // 종류 하나를 버림. 적5 는 그냥 5 가 있으면 남김. 버린 패의 id 를 돌려줌
    public int Drop(int kind)
    {
        int red = Tiles.RedOf(kind);
        bool useRed = red >= 0 && C[kind] == 1 && (Reds & 1 << (red - Tiles.Kinds)) != 0;
        C[kind]--;
        if (useRed) Reds &= ~(1 << (red - Tiles.Kinds));
        return useRed ? red : kind;
    }

    public void Remove(int id)
    {
        C[Tiles.Kind(id)]--;
        if (id >= Tiles.Kinds) Reds &= ~(1 << (id - Tiles.Kinds));
    }

    public void AddMeld(MeldShape m, int dora)
    {
        Melds[MeldCount++] = m;
        MeldDora += dora;
        if (m.Open) Closed = false;
    }

    public int RedCount => BitOperations.PopCount((uint)Reds);
}

// 판 전체에서 모두가 아는 것
internal sealed class Board
{
    public readonly int[] Seen = new int[34];       // 버림패 + 내놓은 몸통 + 도라 표시패
    public readonly int[] Dora = new int[34];       // 이 종류 한 장이 도라 몇 개인지
    public int RoundWind;
    public int WallLeft;
    public int Bonus;                               // 본장 + 공탁 점수 (먼저 나는 사람이 가져감)

    public void CopyFrom(Board b)
    {
        b.Seen.AsSpan().CopyTo(Seen);
        b.Dora.AsSpan().CopyTo(Dora);
        RoundWind = b.RoundWind; WallLeft = b.WallLeft; Bonus = b.Bonus;
    }

    public bool Valued(int kind, int wind) => kind >= 31 || kind == RoundWind || kind == wind;
}
