namespace KshMahjong.Core;

// 패 번호
//  - 종류(kind) 0~33: 0~8 만, 9~17 통, 18~26 삭, 27~30 동남서북, 31~33 백발중
//  - 패(id) 0~36: 0~33 은 종류와 같고 34·35·36 은 적5만·적5통·적5삭 (작혼 4인전은 색마다 한 장)
public static class Tiles
{
    public const int Kinds = 34;
    public const int Ids = 37;
    public const int East = 27, South = 28, West = 29, North = 30, White = 31, Green = 32, Red = 33;

    public static int Kind(int id) => id < Kinds ? id : 4 + (id - Kinds) * 9;
    public static bool IsRed(int id) => id >= Kinds;
    public static int RedOf(int kind) => kind < 27 && kind % 9 == 4 ? Kinds + kind / 9 : -1;

    public static bool IsHonor(int kind) => kind >= 27;
    public static bool IsDragon(int kind) => kind >= 31;
    public static bool IsWind(int kind) => kind is >= 27 and <= 30;
    public static int Suit(int kind) => kind / 9;            // 0 만 1 통 2 삭 3 자패
    public static int Number(int kind) => kind % 9 + 1;      // 수패 1~9
    public static bool IsTerminal(int kind) => kind < 27 && (kind % 9 == 0 || kind % 9 == 8);
    public static bool IsYaochu(int kind) => IsHonor(kind) || IsTerminal(kind);
    internal const ulong YaochuMask = 0x101UL | 0x101UL << 9 | 0x101UL << 18 | 0x7FUL << 27;     // 요구패(1·9·자패)인 종류

    private static readonly string[] SuitNames = { "만", "통", "삭" };
    private static readonly string[] HonorNames = { "동", "남", "서", "북", "백", "발", "중" };

    // 화면·이유 글에 쓰는 이름: "3만", "적5통", "발"
    public static string Name(int id)
    {
        int k = Kind(id);
        if (IsHonor(k)) return HonorNames[k - 27];
        return (IsRed(id) ? "적" : "") + Number(k) + SuitNames[Suit(k)];
    }

    // 도라 표시패 -> 도라 (9 다음 1, 북 다음 동, 중 다음 백)
    public static int DoraFrom(int indicator)
    {
        int indicatorKind = Kind(indicator);   // 표시패가 적5 면 그냥 5 로 (도라는 6)
        if (indicatorKind < 27) return indicatorKind / 9 * 9 + (indicatorKind % 9 + 1) % 9;
        if (indicatorKind <= North) return indicatorKind == North ? East : indicatorKind + 1;
        return indicatorKind == Red ? White : indicatorKind + 1;
    }

    // "123m406p77s1234z" (0 = 적5) -> 패 번호 목록. 테스트·기록용
    public static List<int> Parse(string text)
    {
        var result = new List<int>();
        var digits = new List<int>();
        foreach (char c in text)
        {
            if (char.IsDigit(c)) { digits.Add(c - '0'); continue; }
            int suit = c switch { 'm' => 0, 'p' => 1, 's' => 2, 'z' => 3, _ => -1 };
            if (suit < 0) continue;
            foreach (int d in digits)
                result.Add(d == 0 && suit < 3 ? Kinds + suit : suit * 9 + d - 1);
            digits.Clear();
        }
        return result;
    }

    public static string Format(IEnumerable<int> ids)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var group in ids.OrderBy(SortKey).GroupBy(id => Suit(Kind(id))))
        {
            foreach (int id in group) sb.Append(IsRed(id) ? "0" : (IsHonor(Kind(id)) ? Kind(id) - 26 : Number(Kind(id))).ToString());
            sb.Append("mpsz"[group.Key]);
        }
        return sb.ToString();
    }

    // 손패 늘어놓는 순서 (적5 는 그냥 5 앞)
    public static int SortKey(int id) => Kind(id) * 2 + (IsRed(id) ? 0 : 1);

    public static int[] Counts(IEnumerable<int> ids)
    {
        var c = new int[Kinds];
        foreach (int id in ids) c[Kind(id)]++;
        return c;
    }

    // 이유 글 조사: "9통이" / "3만이" 처럼 받침에 맞게
    public static string With(int id, string afterConsonant, string afterVowel) => Particle(Name(id), afterConsonant, afterVowel);

    public static string Particle(string word, string afterConsonant, string afterVowel)
    {
        if (word.Length == 0) return word;
        char last = word[^1];
        bool closed = last is >= '가' and <= '힣' && (last - '가') % 28 != 0;
        // "으로/로" 는 ㄹ 받침이면 "로" ("발로")
        if (closed && afterConsonant == "으로" && (last - '가') % 28 == 8) closed = false;
        return word + (closed ? afterConsonant : afterVowel);
    }
}
