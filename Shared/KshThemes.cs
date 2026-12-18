// v3.4: KSH Note Mac 판(Avalonia, KSHNote/)도 같은 파일을 씀. KSH_AVALONIA 면 Avalonia 의 Color/Bitmap, 아니면 WPF 그대로
#if KSH_AVALONIA
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
#else
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif

namespace Ksh.Themes;

// 캐릭터 테마 하나: 그림(Shared/Themes/<Key>/, 앱 안에서는 /Assets/Themes/<Key>/) + 캐릭터 톤에 맞춘 밝은 색
//  - Series: 설정 화면에서 묶어 보여줄 작품 이름
//  - LaneLight/LaneDark: Source 의 커밋 그래프에서 이 캐릭터 색 (밝은/어두운 바탕용). Note, Client 는 안 씀
public sealed record CharacterTheme(string Key, string Name, string FullName, string Series,
    IReadOnlyDictionary<string, string> Colors, string LaneLight, string LaneDark);

// KSH Note / KSH Source / KSH Client 가 같이 쓰는 캐릭터 테마 목록과 색 (v3.0).
// 원래는 StickyTodo/Services/ThemeManager.cs 와 HinamizawaGit/.../ThemeManager.cs 에 같은 색을 따로 적었음 (v2.10, Git v0.1~0.7).
// 앱마다 다른 것(기본 캐릭터, 그림 진하기, Source 의 diff/그래프 색)은 각 앱 ThemeManager 에 그대로 둠
public static class ThemePalette
{
    public const string Higurashi = "쓰르라미 울 적에";
    public const string GirlsBandCry = "걸즈 밴드 크라이";

    // 설정 화면에 보여주는 묶음 순서
    public static readonly IReadOnlyList<string> SeriesOrder = new[] { Higurashi, GirlsBandCry };

    // 상태 색: 대기(회색) / 작업중·수정됨(노랑) / 종료·추가됨(초록) / 홀드·삭제됨(빨강). 캐릭터가 바뀌어도 뜻이 같아야 해서 캐릭터 테마끼리 같은 색.
    // 밝은 바탕에선 원래 노랑/초록이 흐려 보여서 한 단계 진하게, 상태 글자는 더 진하게 (작은 글자도 읽히게)
    private static readonly Dictionary<string, string> LightShared = new()
    {
        ["OnAccent"] = "#FFFCF5",       // 강조색(선택한 날짜 원, 주 버튼) 위 글자
        ["Progress"] = "#E3A31F",       // 작업중 / 수정됨
        ["ProgressText"] = "#9C6A00",
        ["Done"] = "#4E9E68",           // 종료 / 추가됨
        ["DoneText"] = "#2E7A49",
        ["Hold"] = "#D9584A",           // 홀드 / 삭제됨
        ["HoldText"] = "#B5402F",
        ["Danger"] = "#D9534A",         // 닫기 버튼 빨강
        ["Sun"] = "#CC5A4C",            // 달력 일요일
        ["Sat"] = "#3D72B4",            // 달력 토요일 / 이름 바뀜(파랑)
    };

    // 다크 모드 = 노트 앱 v2.9까지의 원래 색 그대로 (웜 다크 + 앰버). 그림은 고른 캐릭터 그대로
    public static readonly IReadOnlyDictionary<string, string> DarkColors = new Dictionary<string, string>
    {
        ["Bg"] = "#1C1B19", ["Surface"] = "#262421", ["Hover"] = "#2F2C28", ["Pressed"] = "#38342F",
        ["GridLine"] = "#2C2A26", ["Line"] = "#34312C",
        ["Text"] = "#EEE8DC", ["Secondary"] = "#B3AA9C", ["Muted"] = "#8C8478", ["Waiting"] = "#5F5950",
        ["Accent"] = "#E8B04B", ["AccentSoft"] = "#2E2618", ["AccentLine"] = "#5A4622", ["OnAccent"] = "#1C1B19",
        ["Progress"] = "#E8B04B", ["ProgressText"] = "#E8B04B",   // 원래는 작업중 = 강조색(앰버)
        ["Done"] = "#7DB386", ["DoneText"] = "#7DB386",
        ["Hold"] = "#E06A5C", ["HoldText"] = "#E06A5C",
        ["OnStatus"] = "#1C1B19",
        ["Danger"] = "#D9695C", ["Sun"] = "#E0806F", ["Sat"] = "#79A8DB",
    };

    // 밝은 캐릭터 색. 사용자가 만든 캐릭터 컨셉 시트(크림 바탕 + 캐릭터 색 글자/띠)에서 뽑음:
    //   바탕 = 크림 #FFFCF5 (차가운 색 캐릭터는 푸른 흰색)에 시트 왼쪽 띠 색 34%, 글자 = 시트 제목 색, 강조 = 시트 영문 이름 색 근처
    //   나머지는 바탕/글자/강조를 섞어 만듦 (카드 = 흰색+띠 10%, 마우스 올림 = 바탕+띠 66%, 보조 글자 = 글자+바탕 22% ...)
    // 대비(바탕 대비): 본문 11 : 1 이상, 보조 5.9 이상, 흐린 글자 4.0 이상, 강조 4.3 이상. 각 앱 점검 모드가 매 빌드마다 다시 확인
    private static Dictionary<string, string> Light(string bg, string surface, string hover, string pressed, string gridLine,
        string line, string text, string secondary, string muted, string waiting, string accent, string accentSoft,
        string accentLine, string onStatus)
    {
        return new Dictionary<string, string>(LightShared)
        {
            ["Bg"] = bg, ["Surface"] = surface, ["Hover"] = hover, ["Pressed"] = pressed,
            ["GridLine"] = gridLine, ["Line"] = line,
            ["Text"] = text, ["Secondary"] = secondary, ["Muted"] = muted, ["Waiting"] = waiting,
            ["Accent"] = accent, ["AccentSoft"] = accentSoft, ["AccentLine"] = accentLine, ["OnStatus"] = onStatus,
        };
    }

    public static readonly IReadOnlyList<CharacterTheme> All = new[]
    {
        // ===== 쓰르라미 울 적에 (v2.10, 색은 v2.10 그대로) =====
        // 미온: 민트 바탕 + 깊은 초록 (초록 머리, 노란 조끼, 분홍 치마)
        new CharacterTheme("mion", "미온", "소노자키 미온", Higurashi, Light(
            "#F2F7ED", "#FBFDFC", "#E1F0E3", "#CBE0D1", "#DEE6DC", "#D3DDD2",
            "#183C2B", "#486556", "#667F71", "#8EA194", "#2E7D57", "#DAE8DB", "#86B49A", "#122D20"), "#2E7D57", "#6CC596"),
        // 레나: 복숭아 바탕 + 갈색 글자 + 녹슨 주황 강조 (주황 머리, 하늘색 세일러)
        new CharacterTheme("rena", "레나", "류구 레나", Higurashi, Light(
            "#FDF4E8", "#FEFCFA", "#FAE8D7", "#ECD6C2", "#ECE2D6", "#E3D9CD",
            "#443025", "#6D5B50", "#87776B", "#A89A8E", "#B9572A", "#F5E1D1", "#D89E80", "#33241C"), "#C4612F", "#E8925F"),
        // 리카: 연보라빛 하늘 바탕 + 남보라 (남색 긴 머리, 무녀복)
        new CharacterTheme("rika", "리카", "후루데 리카", Higurashi, Light(
            "#F1F3FC", "#FCFCFE", "#E6E9F8", "#D3D7EA", "#DFE0EC", "#D5D6E3",
            "#292447", "#55526F", "#716F88", "#9594A9", "#4F4A9A", "#DEDFF0", "#9896C6", "#1F1B35"), "#5B55B0", "#9C97E8"),
        // 하뉴: 라일락 바탕 + 자두색 (보라 머리, 붉은 무녀복)
        new CharacterTheme("hanyu", "하뉴", "하뉴", Higurashi, Light(
            "#F8F2FB", "#FDFCFE", "#F1E6F6", "#E2D3E8", "#E7E0EB", "#DED6E2",
            "#3E2848", "#67546F", "#817188", "#A295A9", "#7A4A93", "#E9DEEF", "#B396C2", "#2E1E36"), "#8A55A6", "#C38FDC"),
        // 사토코: 버터 바탕 + 짙은 갈색 (노란 머리, 초록 원피스, 빨간 가방)
        new CharacterTheme("satoko", "사토코", "호조 사토코", Higurashi, Light(
            "#FEF6E3", "#FFFDF9", "#FCEFCC", "#EDDEB5", "#ECE4D2", "#E2DBC8",
            "#393225", "#645D4F", "#807969", "#A39C8C", "#93561E", "#F1E3CB", "#C39E77", "#2B261C"), "#A8661F", "#D9A35E"),

        // ===== 걸즈 밴드 크라이 (v3.0, 사용자 묶음 Girls-Band-Cry-Themes.zip) =====
        // 니나: 벚꽃 바탕 + 자줏빛 글자 + 장미색 강조 (자주색 단발, 남색 점퍼, 체크 치마)
        new CharacterTheme("nina", "니나", "이세리 니나", GirlsBandCry, Light(
            "#FBF1F1", "#FEFCFC", "#F6E4E7", "#E6D0D6", "#EADEE0", "#E1D4D6",
            "#401F33", "#694D5D", "#836B77", "#A5909A", "#A63F5B", "#F1DCDF", "#CC8F9E", "#301726"), "#B54563", "#E88AA0"),
        // 모모카: 하늘 바탕 + 남색 글자 + 스틸 블루 (밀크티색 긴 머리, 검은 니트, 청바지)
        new CharacterTheme("momoka", "모모카", "카와라기 모모카", GirlsBandCry, Light(
            "#F1F6FB", "#FCFDFE", "#E5EEF6", "#D2DDE8", "#DEE4EB", "#D4DAE2",
            "#213049", "#4F5C70", "#6C7789", "#919BA9", "#3D6595", "#DBE5EF", "#8EA6C3", "#192437"), "#4673A8", "#86AEDD"),
        // 스바루: 라벤더 바탕 + 남보라 글자 + 바이올렛 (검은 긴 머리, 흰 블라우스, 베이지 치마)
        new CharacterTheme("subaru", "스바루", "아와 스바루", GirlsBandCry, Light(
            "#F5F3FC", "#FDFCFE", "#ECE8F9", "#DBD6EB", "#E3E0EC", "#D9D6E4",
            "#2F254D", "#5B5274", "#766F8C", "#9A94AC", "#6247A6", "#E3DEF2", "#A494CD", "#231C3A"), "#6E52B8", "#A891E6"),
        // 토모: 모브 바탕 + 검붉은 글자 + 와인 (회색 웨이브 머리, 검은 원피스, 붉은 리본)
        new CharacterTheme("tomo", "토모", "에비즈카 토모", GirlsBandCry, Light(
            "#F9F1F3", "#FDFCFC", "#F2E4EA", "#E2D0DA", "#E8DEE2", "#DFD4D8",
            "#3D2334", "#66505E", "#816D79", "#A3929B", "#87304D", "#EBDADF", "#BA8798", "#2E1A27"), "#96324F", "#D9707F"),
        // 루파: 버터 바탕 + 올리브 글자 + 올리브 금색 (카키색 머리, 베이지 트렌치코트)
        new CharacterTheme("rupa", "루파", "루파", GirlsBandCry, Light(
            "#FBF5E5", "#FEFDF9", "#F5ECD1", "#E5DABB", "#E9E4D3", "#E0DACA",
            "#373422", "#625E4D", "#7E7968", "#A19C8B", "#6E6324", "#EAE3CE", "#ADA57B", "#29271A"), "#7D7029", "#CFC071"),
    };

    public static CharacterTheme? TryFind(string? key)
        => All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));

    // 색 이름 전체 (점검 모드: 캐릭터 테마마다 빠진 색이 없는지)
    public static IEnumerable<string> ColorNames => DarkColors.Keys;

#if KSH_AVALONIA
    public static Color ColorOf(CharacterTheme theme, bool dark, string name)
        => Color.Parse((dark ? DarkColors : theme.Colors)[name]);

    // Avalonia 판: csproj 에서 Shared/Themes 를 Assets/Themes 로 링크 -> avares://<실행 파일 이름>/Assets/Themes/...
    public static Uri PackUri(CharacterTheme theme, string file)
        => new($"avares://{typeof(ThemePalette).Assembly.GetName().Name}/Assets/Themes/{theme.Key}/{file}", UriKind.Absolute);

    public static Uri IconUri(CharacterTheme theme) => PackUri(theme, "icon.ico");

    private static readonly Dictionary<string, Bitmap> Images = new();

    // 그림은 한 번 읽어 두고 다시 씀 (테마를 여러 번 바꿔도 다시 안 읽음)
    public static Bitmap Image(CharacterTheme theme, string file)
    {
        string key = theme.Key + "/" + file;
        if (Images.TryGetValue(key, out var cached)) return cached;
        using var stream = AssetLoader.Open(PackUri(theme, file));
        var image = new Bitmap(stream);
        Images[key] = image;
        return image;
    }
#else
    public static Color ColorOf(CharacterTheme theme, bool dark, string name)
        => (Color)ColorConverter.ConvertFromString((dark ? DarkColors : theme.Colors)[name]);

    // 앱마다 csproj 에서 Shared/Themes 를 Assets/Themes 로 링크해 넣음 -> 셋 다 같은 주소
    public static Uri PackUri(CharacterTheme theme, string file)
        => new($"pack://application:,,,/Assets/Themes/{theme.Key}/{file}", UriKind.Absolute);

    public static Uri IconUri(CharacterTheme theme) => PackUri(theme, "icon.ico");

    private static readonly Dictionary<string, BitmapImage> Images = new();

    // 그림은 한 번 읽어 두고 다시 씀 (테마를 여러 번 바꿔도 다시 안 읽음)
    public static BitmapImage Image(CharacterTheme theme, string file)
    {
        string key = theme.Key + "/" + file;
        if (Images.TryGetValue(key, out var cached)) return cached;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = PackUri(theme, file);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        Images[key] = image;
        return image;
    }
#endif

    // 글자 대비 (WCAG). 점검 모드에서 테마마다 글자가 바탕에 묻히지 않는지 확인용
    public static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Ch(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
