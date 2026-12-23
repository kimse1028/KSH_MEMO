namespace KshMahjong.Core;

public enum MeldKind { Chi, Pon, OpenKan, AddedKan, ClosedKan }

// 점수 계산에 필요한 몸통 모양만 (Kind 부터 순쯔 / 커쯔 / 깡쯔)
public readonly record struct MeldShape(int Kind, bool Run, bool Open, bool Kan);

// 울거나 깡한 몸통. Tiles = 패 id (울어 온 패까지), Called = 울어 온 패 (안깡은 -1), From = 누구 것인지 (자기 기준 1 하가 2 대면 3 상가, 안깡은 0)
public sealed record Meld(MeldKind Type, IReadOnlyList<int> Tiles, int Called, int From)
{
    public int Kind { get; } = Tiles.Min(Core.Tiles.Kind);      // 순쯔는 제일 작은 패
    public bool Run => Type == MeldKind.Chi;
    public bool Open => Type != MeldKind.ClosedKan;
    public bool Kan => Type is MeldKind.OpenKan or MeldKind.AddedKan or MeldKind.ClosedKan;
    public MeldShape Shape => new(Kind, Run, Open, Kan);

    // 가깡: 퐁에 네 번째 패를 붙임
    public Meld Add(int tile) => new(MeldKind.AddedKan, Tiles.Append(tile).ToArray(), Called, From);

    public string Name => Type switch { MeldKind.Chi => "치", MeldKind.Pon => "퐁", _ => "깡" };
}
