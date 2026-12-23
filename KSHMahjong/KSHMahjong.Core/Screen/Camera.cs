namespace KshMahjong.Core.Screen;

// 화면 위 점. 단위는 "게임 화면 높이 = 1", 가운데가 (0,0). 창 크기나 폰 비율이 달라도 같은 숫자를 씀
public readonly record struct Pt(double X, double Y);

// 네모 칸 하나 (글자가 바로 서 보이는 순서: 왼위, 오위, 오아래, 왼아래)
public readonly record struct Quad(Pt A, Pt B, Pt C, Pt D)
{
    public Pt Center => new((A.X + B.X + C.X + D.X) / 4, (A.Y + B.Y + C.Y + D.Y) / 4);

    // 네모 안 (s, t) 자리. 0~1 밖이면 그만큼 바깥
    public Pt At(double s, double t)
    {
        double a = (1 - s) * (1 - t), b = s * (1 - t), c = s * t, d = (1 - s) * t;
        return new(A.X * a + B.X * b + C.X * c + D.X * d, A.Y * a + B.Y * b + C.Y * c + D.Y * d);
    }

    public Quad Grow(double m) => new(At(-m, -m), At(1 + m, -m), At(1 + m, 1 + m), At(-m, 1 + m));
    public Quad Move(double x, double y) => new(new(A.X + x, A.Y + y), new(B.X + x, B.Y + y), new(C.X + x, C.Y + y), new(D.X + x, D.Y + y));
    public static Quad Box(double x, double y, double w, double h) => new(new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h));
}

// 게임 화면이 캡처 그림 어디에 얼마만 하게 있는지
public readonly record struct Fit(double Scale, double X, double Y)
{
    public Pt At(Pt p) => new(X + p.X * Scale, Y + p.Y * Scale);
}

// 작혼 판을 내려다보는 카메라
//  - 작혼 4인전은 카메라가 늘 같은 자리에 있음. 그래서 판 위 자리(버림패 몇 번째 칸, 운 패 자리)를 한 번만 재 두면
//    PC 든 폰이든 화면 높이로만 크기를 맞추면 됨 (폰은 양옆이 더 보일 뿐)
//  - 숫자는 공개된 작혼 화면(PC 1920x1080 두 장, 폰 네 장)에서 패 모서리를 재서 맞춘 값. 1080p 기준 평균 1.4 픽셀 안에서 맞음
//  - 판 위 길이 단위는 패 한 장의 너비. 가운데 (0,0), x 는 내 오른쪽, y 는 내 쪽, z 는 위
//  - 자리 0 = 나, 1 = 하가(오른쪽), 2 = 대면, 3 = 상가(왼쪽)
public static class Camera
{
    private const double Focal = 2.08046, Pitch = 0.81885, EyeX = 0.04924, EyeY = 29.88503, EyeZ = 29.11298;
    public const double Long = 1.32541;             // 패 세로 (가로 = 1)
    private const double Face = 0.8;                // 누운 패 앞면의 높이
    private const double RiverX = -3.17908, RiverY = 3.4975, RiverGapX = 0.05351, RiverGapY = 0.06977;
    private static readonly double[] RiverShift = { 0, -0.04193, -0.18024, 0.00722 };
    private static readonly (double X, double Y)[] MeldAt = { (12.444, 12.942), (11.535, 13.267), (12.374, 11.649), (11.556, 13.156) };
    private const double MeldGap = 0.04102;
    private const double Board = 0.3237;            // 가운데 점수판 높이

    private static readonly double Cos = Math.Cos(Pitch), Sin = Math.Sin(Pitch);

    public static Pt Project(int seat, double x, double y, double z)
    {
        (x, y) = seat switch { 1 => (y, -x), 2 => (-x, -y), 3 => (-y, x), _ => (x, y) };
        double dx = x - EyeX, dy = y - EyeY, dz = z - EyeZ;
        double deep = -dy * Cos - dz * Sin;
        return new(Focal * dx / deep, Focal * (dy * Sin - dz * Cos) / deep);
    }

    private static Quad Flat(int seat, double x, double y, double w, double h, double z)
        => new(Project(seat, x, y, z), Project(seat, x + w, y, z), Project(seat, x + w, y + h, z), Project(seat, x, y + h, z));

    // 옆으로 누운 패: 패 위쪽이 왼쪽을 봄
    private static Quad Side(Quad q) => new(q.D, q.A, q.B, q.C);

    // 버림패. x = 그 줄 왼쪽 끝에서 얼마나 갔는지 (한 장 = Step(false))
    public static Quad River(int seat, int row, double x, bool side)
    {
        double left = RiverX + x, top = RiverY + RiverShift[seat] + row * (Long + RiverGapY);
        return side ? Side(Flat(seat, left, top + Long - 1, Long, 1, Face)) : Flat(seat, left, top, 1, Long, Face);
    }
    public static double RiverStep(bool side) => (side ? Long : 1) + RiverGapX;

    // 내놓은 몸통. x = 오른쪽 끝에서 왼쪽으로 얼마나 갔는지. up = 가깡으로 위에 붙인 패
    public static Quad Meld(int seat, double x, bool side, bool up = false)
    {
        var (right, bottom) = MeldAt[seat];
        double w = side ? Long : 1, h = side ? 1 : Long;
        if (up) bottom -= 1 + MeldGap;
        var q = Flat(seat, right - x - w, bottom - h, w, h, Face);
        return side ? Side(q) : q;
    }
    public static double MeldStep(bool side) => (side ? Long : 1) + MeldGap;

    // 내 손패: 판과 따로 늘 정면으로 보임. drawn = 방금 뽑아서 조금 떨어져 있는 패
    private const double HandX = -0.6826, HandStep = 0.08768, HandWide = 0.0845, HandGap = 0.0303, HandTop = 0.368, HandHigh = 0.1255;
    public static Quad Hand(int i, bool drawn) => Quad.Box(HandX + i * HandStep + (drawn ? HandGap : 0), HandTop, HandWide, HandHigh);
    public static (double Left, double Step, double Top) HandGrid => (HandX, HandStep, HandTop);

    // 도라 표시패 다섯 칸. 이 판은 화면 왼쪽 끝에 붙어 있어서 폰마다 자리가 다름 -> 찾아서 (x, y) 를 줌 (첫 칸 왼위)
    public const double DoraStep = 0.05183, DoraWide = 0.0472, DoraHigh = 0.0700;
    public static Quad Dora(Pt at, int i) => Quad.Box(at.X + i * DoraStep, at.Y, DoraWide, DoraHigh);

    // 가운데 점수판: 자리마다 점수와 바람, 가운데 국·남은 패, 차례 불
    private const double BoardShift = 0.0030;       // 점수판은 판 가운데에서 아주 조금 오른쪽
    private static Pt OnBoard(int seat, double x, double y)
    {
        var p = Project(seat, x, y, Board);
        return new(p.X + BoardShift, p.Y);
    }
    private static Quad BoardBox(int seat, double x, double y, double w, double h)
        => new(OnBoard(seat, x - w / 2, y - h / 2), OnBoard(seat, x + w / 2, y - h / 2), OnBoard(seat, x + w / 2, y + h / 2), OnBoard(seat, x - w / 2, y + h / 2));
    public static Quad Score(int seat) => BoardBox(seat, 0, 1.55, 2.4, 0.62);
    public static Quad Wind(int seat) => BoardBox(seat, -2.42, 2.4, 0.9, 0.9);
    public static Quad RoundName => BoardBox(0, 0, -0.5, 1.75, 0.8);
    public static Quad WallLeft => BoardBox(0, 0, 0.52, 1.75, 0.68);
    public static Quad TurnLight(int seat) => BoardBox(seat, 0, 2.13, 1.4, 0.2);     // 차례인 사람 쪽에 노란 불

    // 점수판에서 뚜렷한 선들 (게임 화면이 어디 있는지 찾을 때 씀). 네 방향이 같은 모양
    private static readonly (double X0, double Y0, double X1, double Y1)[] Edges =
    {
        (-0.95, 2.0, 0.95, 2.0), (-0.7, 1.05, 0.7, 1.05),
        (-3.0, 1.9, -3.0, 2.8), (-2.85, 2.9, -1.85, 2.9), (-1.6, 2.8, 1.4, 2.8), (-1.55, 2.33, 1.55, 2.33),
    };
    internal static IEnumerable<(Pt From, Pt To)> Outline()
    {
        for (int s = 0; s < 4; s++)
            foreach (var e in Edges) yield return (OnBoard(s, e.X0, e.Y0), OnBoard(s, e.X1, e.Y1));
    }
}
