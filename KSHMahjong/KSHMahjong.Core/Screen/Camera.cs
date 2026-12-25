namespace KshMahjong.Core.Screen;

// 화면 위 점. 단위는 "16:9 게임 화면 높이 = 1", 가운데가 (0,0). 창 크기나 폰 비율이 달라도 같은 숫자를 씀
//  (16:9 보다 네모난 태블릿은 너비의 9/16 이 1. 손패와 도라판이 그 크기로 나옴)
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
//  Tall = 화면이 얼마나 네모난지. 0 = 16:9 와 그보다 긴 화면(PC, 폰), 1 = 4:3 (아이패드)
public readonly record struct Fit(double Scale, double X, double Y, double Tall = 0)
{
    public Pt At(Pt p) => new(X + p.X * Scale, Y + p.Y * Scale);
    public Camera View => Camera.Of(Tall);

    // 게임 화면이 이 네모를 꽉 채울 때
    public static Fit Fill(double left, double top, double width, double height)
        => new(Math.Min(height, width * 9 / 16), left + width / 2, top + height / 2, Math.Clamp((height / width * 16 / 9 - 1) * 3, 0, 1));
}

// 작혼 판을 내려다보는 카메라
//  - 작혼 4인전은 카메라가 늘 같은 자리에 있음. 그래서 판 위 자리(버림패 몇 번째 칸, 운 패 자리)를 한 번만 재 두면
//    PC 든 폰이든 화면 높이로만 크기를 맞추면 됨 (폰은 양옆이 더 보일 뿐)
//  - 숫자는 공개된 작혼 화면(PC 1920x1080 두 장, 폰 네 장)에서 패 모서리를 재서 맞춘 값. 1080p 기준 평균 1.4 픽셀 안에서 맞음
//  - 16:9 보다 네모난 화면(태블릿)에서는 작혼이 카메라를 뒤로 물리고 조금 더 위에서 내려다봄. 손패, 도라판, 이름표도 자리가 옮겨감
//    -> 16:9 와 4:3 두 벌을 재 두고, 그 사이 비율(3:2, 16:10)은 둘을 섞음 (사이 비율은 아직 진짜 화면으로 못 봄)
//  - 판 위 길이 단위는 패 한 장의 너비. 가운데 (0,0), x 는 내 오른쪽, y 는 내 쪽, z 는 위
//  - 자리 0 = 나, 1 = 하가(오른쪽), 2 = 대면, 3 = 상가(왼쪽)
public sealed class Camera
{
    // 16:9. 화각은 화면 높이에 맞춰져 있어서 4:3 에서도 그대로고, 높이가 늘어난 만큼 숫자가 커짐
    private const double Focal = 2.08046, Pitch = 0.81885, EyeX = 0.04924, EyeY = 29.88503, EyeZ = 29.11298;
    // 4:3. 실제 태블릿 공유 화면에서 책상 테두리 선 아홉 개로 맞춘 값
    private const double TallPitch = 0.8558, TallEyeY = 35.92, TallEyeZ = 38.43;
    public const double Long = 1.32541;             // 패 세로 (가로 = 1)
    private const double Face = 0.8;                // 누운 패 앞면의 높이
    private const double RiverX = -3.17908, RiverY = 3.4975, RiverGapX = 0.05351, RiverGapY = 0.06977;
    private static readonly double[] RiverShift = { 0, -0.04193, -0.18024, 0.00722 };
    private static readonly (double X, double Y)[] MeldAt = { (12.444, 12.942), (11.535, 13.267), (12.374, 11.649), (11.556, 13.156) };
    private const double MeldGap = 0.04102;
    private const double Board = 0.3237;            // 가운데 점수판 높이

    // 같은 비율이면 같은 것을 돌려 씀 (비율은 1/100 단위)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Camera> Made = new();
    public static Camera Of(double tall) => Made.GetOrAdd((int)Math.Round(Math.Clamp(tall, 0, 1.2) * 100), t => new Camera(t / 100.0));

    private readonly double _cos, _sin, _focal, _eyeY, _eyeZ;
    public double Tall { get; }
    public double Half => 0.5 * (1 + Tall / 3);         // 화면 가운데에서 위 끝까지

    // 점검용: 카메라가 재 놓은 것과 조금 다른 기기. 돌려준 숫자를 Tall 로 주면 그 카메라로 그림
    internal static double Odd(double tall, double turn, double y, double z)
    {
        Made[120] = new Camera(tall, turn, y, z);
        return 1.2;
    }

    private Camera(double tall, double turn = 0, double y = 0, double z = 0)
    {
        Tall = tall;
        double pitch = Mix(Pitch, TallPitch) + turn;
        (_cos, _sin) = (Math.Cos(pitch), Math.Sin(pitch));
        _focal = Focal * (1 + tall / 3);
        (_eyeY, _eyeZ) = (Mix(EyeY, TallEyeY) + y, Mix(EyeZ, TallEyeZ) + z);
        _outline = new(() => Lines().ToArray());
    }
    private double Mix(double wide, double tall) => wide + (tall - wide) * Tall;

    public Pt Project(int seat, double x, double y, double z)
    {
        (x, y) = seat switch { 1 => (y, -x), 2 => (-x, -y), 3 => (-y, x), _ => (x, y) };
        double dx = x - EyeX, dy = y - _eyeY, dz = z - _eyeZ;
        double deep = -dy * _cos - dz * _sin;
        return new(_focal * dx / deep, _focal * (dy * _sin - dz * _cos) / deep);
    }

    private Quad Flat(int seat, double x, double y, double w, double h, double z)
        => new(Project(seat, x, y, z), Project(seat, x + w, y, z), Project(seat, x + w, y + h, z), Project(seat, x, y + h, z));

    // 옆으로 누운 패: 패 위쪽이 왼쪽을 봄
    private static Quad Side(Quad q) => new(q.D, q.A, q.B, q.C);

    // 버림패. x = 그 줄 왼쪽 끝에서 얼마나 갔는지 (한 장 = Step(false))
    //  리치로 눕힌 패는 그 줄의 위아래 한가운데에 놓임 (v3.13. 진짜 리치가 두 군데 있는 화면에서 재 봄: 줄 위끝에서 0.15 ~ 0.18, 한가운데는 0.163)
    //  원래(v3.12): top + Long - 1 = 운 패처럼 줄 아래에 붙음 -> 패 높이의 16% 가 어긋나서 눕힌 패부터 그 뒤가 다 안 읽혔음
    public Quad River(int seat, int row, double x, bool side)
    {
        double left = RiverX + x, top = RiverY + RiverShift[seat] + row * (Long + RiverGapY);
        return side ? Side(Flat(seat, left, top + (Long - 1) / 2, Long, 1, Face)) : Flat(seat, left, top, 1, Long, Face);
    }
    public static double RiverStep(bool side) => (side ? Long : 1) + RiverGapX;

    // 내놓은 몸통. x = 오른쪽 끝에서 왼쪽으로 얼마나 갔는지. up = 가깡으로 위에 붙인 패
    public Quad Meld(int seat, double x, bool side, bool up = false)
    {
        var (right, bottom) = MeldAt[seat];
        double w = side ? Long : 1, h = side ? 1 : Long;
        if (up) bottom -= 1 + MeldGap;
        var q = Flat(seat, right - x - w, bottom - h, w, h, Face);
        return side ? Side(q) : q;
    }
    public static double MeldStep(bool side) => (side ? Long : 1) + MeldGap;

    // 내 손패: 판과 따로 늘 정면으로 보임. drawn = 방금 뽑아서 조금 떨어져 있는 패
    private const double HandX = -0.6826, HandStep = 0.08768, HandWide = 0.0845, HandGap = 0.0303, HandTop = 0.368, HandHigh = 0.1255, TallHandTop = 0.397;
    public Quad Hand(int i, bool drawn) => Quad.Box(HandX + i * HandStep + (drawn ? HandGap : 0), Mix(HandTop, TallHandTop), HandWide, HandHigh);
    public (double Left, double Step, double Top) HandGrid => (HandX, HandStep, Mix(HandTop, TallHandTop));

    // 도라 표시패 다섯 칸. 이 판은 화면 왼쪽 끝에 붙어 있어서 폰마다 자리가 다름 -> 찾아서 (x, y) 를 줌 (첫 칸 왼위)
    public const double DoraStep = 0.05183, DoraWide = 0.0472, DoraHigh = 0.0700;
    public static Quad Dora(Pt at, int i) => Quad.Box(at.X + i * DoraStep, at.Y, DoraWide, DoraHigh);
    // 찾아볼 높이. 원래: -0.468 ~ -0.415 (16:9). 4:3 은 화면이 위로 더 길어서 그만큼 올라감
    // v3.10: 카메라가 조금 다른 기기는 비율(Tall)이 0.8 쯤으로 맞춰지기도 하는데 도라판은 진짜 비율대로 놓임 -> 위아래로 조금 더 봄
    //  (원래는 여유가 없어서 첫 패가 범위 끝에 걸리면 도라를 한참 못 찾았음)
    public (double From, double To) DoraRows => (Mix(-0.468, -0.634) - 0.0075 - 0.0225 * Tall * (Tall < 1 ? 1 : 0), Mix(-0.415, -0.581) + 0.0075);

    // 상대 이름표 자리: 대면은 글자 한 줄, 옆 둘은 화면 끝에 붙어 있어서 높이만 (v3.9.2 부터는 안 읽음. 점검용 그림에 이름을 그릴 때만 씀)
    public Quad NameTop => Quad.Box(0.335, Mix(-0.3555, -0.3905), 0.184, Mix(0.028, 0.033));
    public (double From, double High) NameSides => (Mix(-0.172, -0.300), Mix(0.1, 0.115));

    // 가운데 점수판: 자리마다 점수와 바람, 가운데 국·남은 패, 차례 불
    private const double BoardShift = 0.0030;       // 점수판은 판 가운데에서 아주 조금 오른쪽
    private Pt OnBoard(int seat, double x, double y)
    {
        var p = Project(seat, x, y, Board);
        return new(p.X + BoardShift, p.Y);
    }
    private Quad BoardBox(int seat, double x, double y, double w, double h)
        => new(OnBoard(seat, x - w / 2, y - h / 2), OnBoard(seat, x + w / 2, y - h / 2), OnBoard(seat, x + w / 2, y + h / 2), OnBoard(seat, x - w / 2, y + h / 2));
    public Quad Score(int seat) => BoardBox(seat, 0, 1.55, 2.4, 0.62);
    public Quad Wind(int seat) => BoardBox(seat, -2.42, 2.4, 0.9, 0.9);
    public Quad RoundName => BoardBox(0, 0, -0.5, 1.75, 0.8);
    public Quad WallLeft => BoardBox(0, 0, 0.52, 1.75, 0.68);
    public Quad TurnLight(int seat) => BoardBox(seat, 0, 2.13, 1.4, 0.2);     // 차례인 사람 쪽에 노란 불

    // 점수판에서 뚜렷한 선들 (게임 화면이 어디 있는지 찾을 때 씀). 네 방향이 같은 모양
    private static readonly (double X0, double Y0, double X1, double Y1)[] Edges =
    {
        (-0.95, 2.0, 0.95, 2.0), (-0.7, 1.05, 0.7, 1.05),
        (-3.0, 1.9, -3.0, 2.8), (-2.85, 2.9, -1.85, 2.9), (-1.6, 2.8, 1.4, 2.8), (-1.55, 2.33, 1.55, 2.33),
    };
    private readonly Lazy<(Pt From, Pt To)[]> _outline;
    internal IReadOnlyList<(Pt From, Pt To)> Outline => _outline.Value;
    private IEnumerable<(Pt From, Pt To)> Lines()
    {
        for (int s = 0; s < 4; s++)
            foreach (var e in Edges) yield return (OnBoard(s, e.X0, e.Y0), OnBoard(s, e.X1, e.Y1));
    }
}
