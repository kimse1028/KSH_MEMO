namespace KshMahjong.Core;

// 리치한 사람에게 이 패를 버리면 쏘일 확률
//  상대가 가질 수 있는 대기 모양을 전부 세어 봄: 양면 2·3 -> 1·4, 간짱, 변짱, 샤보, 단기.
//  모양마다 "안 보이는 패로 만들 수 있는 가짓수 x 실제 리치에서 그 모양이 나오는 정도" 를 무게로 두고,
//  이 패에 걸리는 무게 / 전체 무게 = 방총 확률.
//  현물·스지·벽이 저절로 들어감: 현물로 론이 되는 모양은 통째로 빠지고(후리텐), 4장 다 보인 패로는 모양을 못 만듦
//  무게는 천봉 상위권 통계(지나간 스지 수별 무스지·스지 방총률)에 맞춤 -> DangerTests
public sealed class DangerMap
{
    public const double RyanmenWeight = 3.9, KanchanWeight = 1.5, PenchanWeight = 2.8, ShanponWeight = 2.6, TankiWeight = 0.9, HonorTankiWeight = 2.2;
    // 양면은 바깥 줄(1-4, 6-9)일수록 실제 리치 대기에 더 많이 남음 (가운데 패는 몸통으로 쓰여서)
    private static readonly double[] RyanmenLine = { 1.25, 1.15, 1.05, 1.05, 1.15, 1.25 };

    public enum Shape { Ryanmen, Kanchan, Penchan, Shanpon, Tanki }

    // 이 패에 걸리는 모양 하나: 상대가 A·B 를 들고 있을 때
    public sealed record Threat(Shape Shape, int A, int B, double Weight);

    private readonly double[] _weight = new double[34];
    private readonly List<Threat>[] _threats = new List<Threat>[34];
    private readonly bool[] _safe = new bool[34];
    private readonly int[] _unseen;
    public double Total { get; private set; }
    public int Seat { get; }

    // 모양 전체 목록 (밀기·접기 계산에서 상대 대기를 하나 뽑을 때 씀)
    public IReadOnlyList<(Threat Threat, int[] Waits)> All { get; }

    public DangerMap(HandView view, int seat) : this(view.UnseenKinds(), SafeTiles(view, seat), seat) { }

    public DangerMap(int[] unseen, IReadOnlyCollection<int> safe, int seat = 1)
    {
        Seat = seat;
        _unseen = unseen;
        foreach (int k in safe) _safe[k] = true;
        for (int k = 0; k < 34; k++) _threats[k] = new List<Threat>();
        var all = new List<(Threat, int[])>();

        void Add(Shape shape, int a, int b, double weight, params int[] waits)
        {
            if (weight <= 0) return;
            foreach (int w in waits) if (_safe[w]) return;   // 자기가 버린 패(또는 리치 뒤 지나간 패)로 나는 대기는 없음
            var t = new Threat(shape, a, b, weight);
            all.Add((t, waits));
            foreach (int w in waits) { _weight[w] += weight; _threats[w].Add(t); }
            Total += weight;
        }

        for (int s = 0; s < 27; s += 9)
        {
            for (int i = 0; i <= 7; i++)
            {
                int a = s + i, b = a + 1;
                double n = unseen[a] * unseen[b];
                if (i == 0) Add(Shape.Penchan, a, b, n * PenchanWeight, s + 2);
                else if (i == 7) Add(Shape.Penchan, a, b, n * PenchanWeight, s + 6);
                else Add(Shape.Ryanmen, a, b, n * RyanmenWeight * RyanmenLine[i - 1], a - 1, b + 1);
            }
            for (int i = 0; i <= 6; i++) Add(Shape.Kanchan, s + i, s + i + 2, unseen[s + i] * unseen[s + i + 2] * KanchanWeight, s + i + 1);
        }
        for (int k = 0; k < 34; k++)
        {
            int n = unseen[k];
            Add(Shape.Shanpon, k, k, n * (n - 1) / 2.0 * ShanponWeight, k);
            Add(Shape.Tanki, k, k, n * (Tiles.IsHonor(k) ? HonorTankiWeight : TankiWeight), k);
        }
        All = all;
    }

    // 샤보는 두 종류로 기다리는데 위에선 한 종류씩 셌음 -> 전체 무게에서 절반으로 봄
    private double Whole
    {
        get
        {
            double shanpon = 0;
            foreach (var (t, _) in All) if (t.Shape == Shape.Shanpon) shanpon += t.Weight;
            return Math.Max(1, Total - shanpon / 2);
        }
    }

    private double? _whole;
    public double Rate(int kind) => _weight[kind] / (_whole ??= Whole);
    public bool IsSafe(int kind) => _safe[kind];
    public IReadOnlyList<Threat> Threats(int kind) => _threats[kind];
    public int Unseen(int kind) => _unseen[kind];

    // 이 모양의 비율 (이유 글: "양면에 걸릴 확률")
    public double RateOf(int kind, Shape shape) => _threats[kind].Where(t => t.Shape == shape).Sum(t => t.Weight) / (_whole ??= Whole);

    // 한 번에 쏘이지 않는다고 아는 패: 리치한 사람이 버린 패 + 리치 뒤에 아무나 버려서 지나간 패
    public static HashSet<int> SafeTiles(HandView view, int seat)
    {
        var safe = new HashSet<int>();
        foreach (var t in view.Rivers[seat]) safe.Add(Tiles.Kind(t.Tile));
        int r = view.RiichiIndex(seat);
        if (r < 0) return safe;
        int order = view.WindOf(seat), when = view.Rivers[seat][r].Order;
        for (int q = 0; q < 4; q++)
        {
            if (q == seat) continue;
            for (int i = 0; i < view.Rivers[q].Count; i++)
                if (when > 0) { if (view.Rivers[q][i].Order > when) safe.Add(Tiles.Kind(view.Rivers[q][i].Tile)); }   // 대국: 울기가 끼면 순 번호가 안 맞아서 버린 차례로 봄
                else if (i > r || i == r && view.WindOf(q) > order) safe.Add(Tiles.Kind(view.Rivers[q][i].Tile));
        }
        return safe;
    }

    // 지나간 스지 수 (18개 중). 많이 지나갈수록 남은 무스지가 위험해짐
    public int PassedSuji
    {
        get
        {
            int n = 0;
            for (int s = 0; s < 27; s += 9)
                for (int i = 0; i < 6; i++)
                    if (_safe[s + i] || _safe[s + i + 3]) n++;
            return n;
        }
    }

    // 스지 종류: 이 패로 나는 양면이 후리텐으로 막혔는지
    public enum Suji { None, Half, Full, NotNumber }

    public Suji SujiOf(int kind)
    {
        if (kind >= 27) return Suji.NotNumber;
        int n = kind % 9;
        bool low = n - 3 >= 0, high = n + 3 <= 8;
        bool lowSafe = low && _safe[kind - 3], highSafe = high && _safe[kind + 3];
        if (low && high) return lowSafe && highSafe ? Suji.Full : lowSafe || highSafe ? Suji.Half : Suji.None;
        return lowSafe || highSafe ? Suji.Full : Suji.None;
    }

    // 벽: 이 패로 나는 양면을 만들 재료가 다 보여서 양면이 불가능
    public bool Walled(int kind)
        => kind < 27 && SujiOf(kind) != Suji.Full && RateOf(kind, Shape.Ryanmen) == 0 && !_safe[kind];
}
