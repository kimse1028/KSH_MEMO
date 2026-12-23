namespace KshMahjong.Core;

public enum Mode { Attack, Defense, Judge }     // 패 효율 / 수비 / 밀기·접기

// 문제가 가르치는 것 (약점 기록 단위)
public enum Skill
{
    Loner,       // 외톨이 정리
    Accept,      // 받는 패 넓히기
    Shape,       // 좋은 대기 남기기
    Value,       // 점수 살리기
    Genbutsu,    // 현물 찾기
    Suji,        // 스지
    Honor,       // 자패 세기
    Wall,        // 보이는 패 세기 (벽, 끝패)
    Push,        // 밀 때
    Fold,        // 접을 때
}

public enum Grade { Best, Good, Miss }           // 정답 / 거의 같은 답(맞은 것으로 침) / 틀림

// 고를 수 있는 패 하나의 평가. Value 가 클수록 좋음 (문제 종류마다 단위가 다름)
public sealed record Option(int Tile, double Value, Grade Grade)
{
    public HandSolver.Choice? Hand { get; init; }           // 패 효율
    public double GoodWait { get; init; }                   // 이샹텐: 양면 이상(5장+)으로 텐파이할 비율
    public double Risk { get; init; }                       // 수비, 밀기·접기: 이 패가 쏘일 확률
    public PushFold.Line? Push { get; init; }               // 밀기·접기: 밀었을 때
    public PushFold.Line? Fold { get; init; }               //            접었을 때
    public bool PushIsBetter => Push != null && (Fold == null || Push.Points >= Fold.Points);
}

public sealed class Problem
{
    public required Mode Mode { get; init; }
    public required int Level { get; init; }                // 1(쉬움) ~ 4(어려움)
    public required Skill Skill { get; init; }
    public required HandView View { get; init; }
    public int ThreatSeat { get; init; } = -1;              // 리치한 자리 (1 하가, 2 대면, 3 상가)
    public required IReadOnlyList<Option> Options { get; init; }   // 좋은 순
    public DangerMap? Danger { get; init; }
    public HandSolver? Solver { get; init; }                // 패 효율: 이유 글에서 노리는 역을 볼 때 다시 씀
    public int Shanten { get; init; }                       // 지금 샹텐 (14장)

    public Option Best => Options[0];
    public Option OptionOf(int tile) => Options.First(o => o.Tile == tile);
    // 헷갈리기 쉬운 오답 (맞혔을 때 비교 대상). 밀기·접기는 반대로 했을 때의 패
    public int RivalTile { get; init; } = -1;
    public Option? Rival => RivalTile >= 0 ? OptionOf(RivalTile) : Options.FirstOrDefault(o => o.Grade == Grade.Miss);
}
