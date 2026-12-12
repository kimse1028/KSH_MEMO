using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StickyTodo.Services;

// 캐릭터 테마 하나: 그림(Assets/Themes/<Key>/) + 캐릭터 톤에 맞춘 밝은 색
public sealed record CharacterTheme(string Key, string Name, string FullName, IReadOnlyDictionary<string, string> Colors);

// v2.10 캐릭터 테마 + 다크 모드 (설정 화면, SettingsPanel)
//  - 캐릭터 테마 5개: 미온/레나/리카/하뉴/사토코. 그림(상단 바 얼굴, 달력 뒤 전신, SD, 아이콘)과 색이 같이 바뀜
//    색은 사용자가 만든 캐릭터 컨셉 시트(크림 바탕 + 캐릭터 색 글자/띠)에서 뽑음
//  - 다크 모드: 그림은 고른 캐릭터 그대로, 색만 v2.9까지의 원래 어두운 색 (웜 다크 + 앰버)
//  - 밝은 기본 모드는 따로 없음 (캐릭터 테마가 곧 밝은 모드)
// 바꾸는 방법: Application.Resources 의 "...Brush" 를 새 붓으로 갈아 끼움. XAML 은 전부 DynamicResource 라 바로 바뀜.
// 코드로 그리는 곳(달력 칸, 검색 결과 줄 등)은 Changed 이벤트에서 다시 그림 (MainWindow.OnThemeChanged)
public static class ThemeManager
{
    public const string DefaultKey = "mion";

    // 상태 색: 대기(회색) / 작업중(노랑) / 종료(초록) / 홀드(빨강). 캐릭터가 바뀌어도 뜻이 같아야 해서 캐릭터 테마끼리 같은 색.
    // 밝은 바탕에선 원래 노랑/초록이 흐려 보여서 한 단계 진하게, 상태 글자는 더 진하게 (작은 글자도 읽히게)
    private static readonly Dictionary<string, string> LightShared = new()
    {
        ["OnAccent"] = "#FFFCF5",       // 강조색(선택한 날짜 원) 위 글자
        ["Progress"] = "#E3A31F",       // 작업중 (버튼, 달력 선, 진행 막대)
        ["ProgressText"] = "#9C6A00",   // 작업중 상태 글자
        ["Done"] = "#4E9E68",
        ["DoneText"] = "#2E7A49",
        ["Hold"] = "#D9584A",
        ["HoldText"] = "#B5402F",
        ["Danger"] = "#D9534A",         // 닫기 버튼 빨강
        ["Sun"] = "#CC5A4C",            // 달력 일요일
        ["Sat"] = "#3D72B4",            // 달력 토요일
    };

    // 다크 모드 = v2.9까지의 원래 색 그대로 (App.xaml 기본값과 같음)
    private static readonly Dictionary<string, string> DarkColors = new()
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

    // 밝은 캐릭터 색 (바탕은 크림 #FFFCF5 에 컨셉 시트 왼쪽 띠 색을 34% 섞음. 글자는 컨셉 시트 제목 색)
    // 대비(바탕 대비): 본문 11~13 : 1, 보조 5.9 이상, 흐린 글자 4.0 이상, 강조 4.3 이상. 점검 모드가 매 빌드마다 다시 확인 (Snapshot.CheckThemes)
    private static Dictionary<string, string> Light(string bg, string surface, string hover, string pressed, string gridLine,
        string line, string text, string secondary, string muted, string waiting, string accent, string accentSoft,
        string accentLine, string onStatus)
    {
        var d = new Dictionary<string, string>(LightShared)
        {
            ["Bg"] = bg, ["Surface"] = surface, ["Hover"] = hover, ["Pressed"] = pressed,
            ["GridLine"] = gridLine, ["Line"] = line,
            ["Text"] = text, ["Secondary"] = secondary, ["Muted"] = muted, ["Waiting"] = waiting,
            ["Accent"] = accent, ["AccentSoft"] = accentSoft, ["AccentLine"] = accentLine, ["OnStatus"] = onStatus,
        };
        return d;
    }

    public static readonly IReadOnlyList<CharacterTheme> All = new[]
    {
        // 미온: 민트 바탕 + 깊은 초록 (초록 머리, 노란 조끼, 분홍 치마)
        new CharacterTheme("mion", "미온", "소노자키 미온", Light(
            "#F2F7ED", "#FBFDFC", "#E1F0E3", "#CBE0D1", "#DEE6DC", "#D3DDD2",
            "#183C2B", "#486556", "#667F71", "#8EA194", "#2E7D57", "#DAE8DB", "#86B49A", "#122D20")),
        // 레나: 복숭아 바탕 + 갈색 글자 + 녹슨 주황 강조 (주황 머리, 하늘색 세일러)
        new CharacterTheme("rena", "레나", "류구 레나", Light(
            "#FDF4E8", "#FEFCFA", "#FAE8D7", "#ECD6C2", "#ECE2D6", "#E3D9CD",
            "#443025", "#6D5B50", "#87776B", "#A89A8E", "#B9572A", "#F5E1D1", "#D89E80", "#33241C")),
        // 리카: 연보라빛 하늘 바탕 + 남보라 (남색 긴 머리, 무녀복)
        new CharacterTheme("rika", "리카", "후루데 리카", Light(
            "#F1F3FC", "#FCFCFE", "#E6E9F8", "#D3D7EA", "#DFE0EC", "#D5D6E3",
            "#292447", "#55526F", "#716F88", "#9594A9", "#4F4A9A", "#DEDFF0", "#9896C6", "#1F1B35")),
        // 하뉴: 라일락 바탕 + 자두색 (보라 머리, 붉은 무녀복)
        new CharacterTheme("hanyu", "하뉴", "하뉴", Light(
            "#F8F2FB", "#FDFCFE", "#F1E6F6", "#E2D3E8", "#E7E0EB", "#DED6E2",
            "#3E2848", "#67546F", "#817188", "#A295A9", "#7A4A93", "#E9DEEF", "#B396C2", "#2E1E36")),
        // 사토코: 버터 바탕 + 짙은 갈색 (노란 머리, 초록 원피스, 빨간 가방)
        new CharacterTheme("satoko", "사토코", "호조 사토코", Light(
            "#FEF6E3", "#FFFDF9", "#FCEFCC", "#EDDEB5", "#ECE4D2", "#E2DBC8",
            "#393225", "#645D4F", "#807969", "#A39C8C", "#93561E", "#F1E3CB", "#C39E77", "#2B261C")),
    };

    public static CharacterTheme Current { get; private set; } = All[0];
    public static bool IsDark { get; private set; } = true;

    // 테마가 바뀐 뒤 (코드로 그린 화면 다시 그리기, 창/알림 영역 아이콘 바꾸기)
    public static event Action? Changed;

    public static CharacterTheme Find(string? key)
        => All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    // 창 그림자 진하기: 어두운 바탕은 진하게, 밝은 바탕은 옅게 (밝은 바탕에 진한 그림자는 지저분해 보임)
    public static double WindowShadowOpacity => IsDark ? 0.38 : 0.2;

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var res = Application.Current.Resources;
        foreach (var (name, hex) in dark ? DarkColors : theme.Colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            res[name + "Brush"] = brush;
        }

        // 그림 (XAML 에서 DynamicResource MascotHeadImage 등으로 씀)
        res["MascotHeadImage"] = Image(theme, "head-48.png");
        res["MascotSdImage"] = Image(theme, "sd-384.png");
        res["MascotFullImage"] = Image(theme, "full-760.png");

        // 그림 진하기. 다크는 원래 값 (달력 뒤 9%, 패널 SD 14%, 빈 날 SD 55%).
        // 밝은 바탕에선 같은 값이면 너무 흐려서 조금씩 올림
        res["BackdropOpacity"] = dark ? 0.09 : 0.12;
        res["PanelMascotOpacity"] = dark ? 0.14 : 0.2;
        res["EmptyMascotOpacity"] = dark ? 0.55 : 0.75;

        bool changed = Current != theme || IsDark != dark;
        Current = theme;
        IsDark = dark;
        if (changed || !_applied) Changed?.Invoke();
        _applied = true;
    }

    private static bool _applied;

    // 색 이름 전체 (점검 모드: 캐릭터 테마마다 빠진 색이 없는지)
    public static IEnumerable<string> ColorNames => DarkColors.Keys;

    public static Color ColorOf(CharacterTheme theme, bool dark, string name)
        => (Color)ColorConverter.ConvertFromString((dark ? DarkColors : theme.Colors)[name]);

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
