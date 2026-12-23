namespace KshMahjong.Core;

public enum ActKind { Discard, Riichi, Tsumo, Ron, Chi, Pon, OpenKan, AddedKan, ClosedKan, NineKinds, Pass }

// 한 번의 선택. Tile = 버리는 패 / 깡하는 패, A·B = 치·퐁에 내 손에서 내놓는 두 장 (패 id)
public readonly record struct Act(ActKind Kind, int Tile = -1, int A = -1, int B = -1)
{
    public bool IsCall => Kind is ActKind.Chi or ActKind.Pon or ActKind.OpenKan;
    public bool IsKan => Kind is ActKind.OpenKan or ActKind.AddedKan or ActKind.ClosedKan;
    public bool IsDiscard => Kind is ActKind.Discard or ActKind.Riichi;

    // 저장용 숫자 하나 (이어서 두기)
    public int Code => (int)Kind | (Tile + 1) << 4 | (A + 1) << 10 | (B + 1) << 16;
    public static Act From(int code) => new((ActKind)(code & 15), (code >> 4 & 63) - 1, (code >> 10 & 63) - 1, (code >> 16 & 63) - 1);

    public override string ToString() => Kind + (Tile >= 0 ? " " + Tiles.Name(Tile) : "") + (A >= 0 ? $" ({Tiles.Name(A)} {Tiles.Name(B)})" : "");
}

// 판에서 일어난 일 하나. 화면은 이걸 차례로 받아 그림
public abstract record Step;
public sealed record Drew(int Seat, int Tile, bool Rinshan) : Step;
public sealed record Discarded(int Seat, int Tile, bool Riichi) : Step;
public sealed record CalledMeld(int Seat, Meld Meld) : Step;
public sealed record NewDora(int Tile) : Step;
public sealed record Ended(RoundResult Result) : Step;

// 누군가 골라야 함. Answer 를 채우고 다음으로 넘기면 됨
public sealed record Ask(int Seat, IReadOnlyList<Act> Acts, int Tile, int From) : Step      // From: 누가 버린 패인지 (-1 = 내 차례)
{
    public bool MyTurn => From < 0;
    public Act? Answer { get; set; }
    public bool Can(ActKind kind) => Acts.Any(a => a.Kind == kind);
}

public enum EndKind { Tsumo, Ron, Draw, Abort }     // 유국(패 다 씀) / 도중유국

public sealed record WinInfo(int Seat, int From, int Tile, WinResult Result, IReadOnlyList<int> Hand, IReadOnlyList<Meld> Melds, bool Riichi);

public sealed record RoundResult(EndKind Kind, IReadOnlyList<WinInfo> Wins, int Loser, string Reason, int[] Delta, bool[] Tenpai, bool DealerStays,
    IReadOnlyList<int> Dora, IReadOnlyList<int> Ura, int SticksLeft);

// 대국 중 한 자리에서 보이는 전부 (자리 번호는 모두 나 기준)
public sealed class GameView : HandView
{
    public required int[] Scores { get; init; }
    public required int RoundIndex { get; init; }        // 0 동1국 .. 3 동4국, 4 남1국 ..
    public required int LastRound { get; init; }         // 오라스 번호 (동풍전 3, 반장전 7)
    public int Honba { get; init; }
    public int Sticks { get; init; }
    public int WallLeft { get; init; }                   // 앞으로 뽑을 수 있는 패 수 (네 명 합)
    public required bool[] Riichi { get; init; }
    public bool Drawn { get; init; } = true;             // 손의 마지막 패가 방금 뽑은 패인지 (울고 나서 버릴 땐 아님)
    public bool Furiten { get; init; }                   // 지금 론을 못 하는 상태
    public ulong PassedSafe1 { get; init; }              // 하가·대면·상가가 자기 마지막 버림 뒤로 론 안 한 패 (이번 순엔 안전)
    public ulong PassedSafe2 { get; init; }
    public ulong PassedSafe3 { get; init; }

    public int DealerSeat => (Tiles.East - SeatWind + 4) % 4;
    public bool Closed => Melds[0].All(m => !m.Open);
    public ulong Passed(int seat) => seat switch { 1 => PassedSafe1, 2 => PassedSafe2, 3 => PassedSafe3, _ => 0 };
}
