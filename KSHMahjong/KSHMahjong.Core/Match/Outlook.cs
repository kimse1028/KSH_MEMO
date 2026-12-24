using System.Numerics;

namespace KshMahjong.Core;

// 역 하나가 났을 때 붙어 있을 확률 (0~1)
public readonly record struct YakuOdds(string Name, double Rate);

// 지금 손으로 이대로 가면: 이 국을 날 확률과, 났을 때 어떤 역이 붙어 있는지 (많은 순)
//  Wins = 둬 본 것 가운데 난 횟수. 적으면 역 비율을 믿을 수 없음
public sealed record Outlook(double WinRate, int Wins, IReadOnlyList<YakuOdds> Yaku)
{
    public static readonly Outlook None = new(0, 0, Array.Empty<YakuOdds>());
    public const int Enough = 20;                   // 이만큼은 나 봐야 비율을 보여 줌
    public bool Clear => Wins >= Enough;
    // 이미 붙은 역: 리치를 걸었거나 역패를 울어 놓음. 비율이 1 이라도 아직 안 건 리치는 여기 없음
    public IReadOnlyList<string> Fixed { get; init; } = Array.Empty<string>();

    public double Rate(string name)
    {
        foreach (var y in Yaku) if (y.Name == name) return y.Rate;
        return 0;
    }

    // 지금 노릴 역 이름: 났을 때 반 넘게 붙는 것들. 없으면 제일 잘 붙는 것 하나
    //  리치는 어떤 모양으로 모을지 알려 주지 않으니, 모양으로 만드는 역의 첫째도 넷에 한 번 넘게 붙으면 같이 넣음
    public IReadOnlyList<string> Aims
    {
        get
        {
            if (!Clear) return Array.Empty<string>();
            string? top = Yaku.FirstOrDefault().Name, shape = Yaku.FirstOrDefault(y => y.Name != "리치" && y.Rate >= 0.25).Name;
            return Yaku.Where(y => y.Rate >= 0.5 || y.Name == top || y.Name == shape).Select(y => y.Name).ToArray();
        }
    }

    // 같은 손을 다시 본 것이면 앞에 본 것과 반씩 섞음 (둬 볼 때마다 몇 % 씩 흔들리는 것을 줄임)
    public Outlook Blend(Outlook last)
    {
        if (!Clear || !last.Clear) return this;
        return new((WinRate + last.WinRate) / 2, Wins,
            Yaku.Select(y => y.Name).Union(last.Yaku.Select(y => y.Name)).Select(n => new YakuOdds(n, (Rate(n) + last.Rate(n)) / 2)).OrderByDescending(y => y.Rate).ToArray()) { Fixed = Fixed };
    }
}

// 노릴 수 있는 역마다 비트 하나. 일발·쯔모·하이테이·도라처럼 운으로 붙는 것은 뺌
internal static class YakuBits
{
    private static readonly string[] Names =
    {
        "리치", "탕야오", "핑후", "이페코", "삼색동순", "일기통관", "또이또이", "치또이쯔", "혼일색", "청일색", "찬타", "준찬타", "산안커", "량페코", "혼노두", "소삼원", "삼색동각", "산깡쯔",
        "역패 동", "역패 남", "역패 서", "역패 북", "역패 백", "역패 발", "역패 중",
        "국사무쌍", "스안커", "대삼원", "소사희", "대사희", "자일색", "녹일색", "청노두", "구련보등", "스깡쯔",
    };
    public static int Count => Names.Length;
    public const string Riichi = "리치";
    public static string Honor(int kind) => "역패 " + Tiles.Name(kind);
    private static readonly Dictionary<string, int> ByName = Build();

    private static Dictionary<string, int> Build()
    {
        var map = new Dictionary<string, int>();
        for (int i = 0; i < Names.Length; i++) map[Names[i]] = i;
        map["더블리치"] = map[Riichi];
        for (int k = Tiles.East; k <= Tiles.North; k++) map["장풍 " + Tiles.Name(k)] = map["자풍 " + Tiles.Name(k)] = map[Honor(k)];
        map["국사무쌍 13면"] = map["국사무쌍"];
        map["스안커 단기"] = map["스안커"];
        map["순정구련보등"] = map["구련보등"];
        return map;
    }

    public static ulong Of(WinResult r)
    {
        ulong bits = 0;
        foreach (var y in r.Yaku) if (ByName.TryGetValue(y.Name, out int i)) bits |= 1UL << i;
        return bits;
    }

    public static void Add(int[] counts, ulong bits)
    {
        for (; bits != 0; bits &= bits - 1) counts[BitOperations.TrailingZeroCount(bits)]++;
    }

    public static Outlook Outlook(int[] counts, int wins, int runs)
        => new(runs == 0 ? 0 : wins / (double)runs, wins, wins == 0 ? Array.Empty<YakuOdds>()
            : Enumerable.Range(0, Count).Where(i => counts[i] > 0).Select(i => new YakuOdds(Names[i], counts[i] / (double)wins)).OrderByDescending(y => y.Rate).ToArray());
}
