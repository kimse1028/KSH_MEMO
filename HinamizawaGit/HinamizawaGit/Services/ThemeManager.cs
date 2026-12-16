using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HinamizawaGit.Services;

// 캐릭터 테마 하나: 그림(Assets/Themes/<Key>/) + 캐릭터 톤에 맞춘 밝은 색
public sealed record CharacterTheme(string Key, string Name, string FullName, IReadOnlyDictionary<string, string> Colors,
    string LaneLight, string LaneDark);

// 캐릭터 테마 5개 + 다크 모드. Hinamizawa Note(StickyTodo/Services/ThemeManager.cs)와 같은 색, 같은 그림.
// 노트 앱과 다른 점: 기본 캐릭터가 하뉴 (v0.3, 사용자 "노트는 미온이 메인이면 깃 관리는 하뉴로". v0.2 까지는 리카),
// diff/그래프/선택 색을 테마 색에서 계산해 추가로 넣음
// 바꾸는 방법: Application.Resources 의 "...Brush" 를 새 붓으로 갈아 끼움. XAML 은 전부 DynamicResource 라 바로 바뀜
public static class ThemeManager
{
    public const string DefaultKey = "hanyu";   // 원래 값: "rika" (v0.1~0.2)

    // 상태 색 (캐릭터 테마끼리 같음: 색의 뜻이 바뀌면 안 돼서)
    private static readonly Dictionary<string, string> LightShared = new()
    {
        ["OnAccent"] = "#FFFCF5",
        ["Progress"] = "#E3A31F",       // 노랑: 수정됨
        ["ProgressText"] = "#9C6A00",
        ["Done"] = "#4E9E68",           // 초록: 추가됨
        ["DoneText"] = "#2E7A49",
        ["Hold"] = "#D9584A",           // 빨강: 삭제됨
        ["HoldText"] = "#B5402F",
        ["Danger"] = "#D9534A",
        ["Sun"] = "#CC5A4C",
        ["Sat"] = "#3D72B4",            // 파랑: 이름 바뀜
    };

    // 다크 모드 = 노트 앱 원래 색 (웜 다크 + 앰버)
    private static readonly Dictionary<string, string> DarkColors = new()
    {
        ["Bg"] = "#1C1B19", ["Surface"] = "#262421", ["Hover"] = "#2F2C28", ["Pressed"] = "#38342F",
        ["GridLine"] = "#2C2A26", ["Line"] = "#34312C",
        ["Text"] = "#EEE8DC", ["Secondary"] = "#B3AA9C", ["Muted"] = "#8C8478", ["Waiting"] = "#5F5950",
        ["Accent"] = "#E8B04B", ["AccentSoft"] = "#2E2618", ["AccentLine"] = "#5A4622", ["OnAccent"] = "#1C1B19",
        ["Progress"] = "#E8B04B", ["ProgressText"] = "#E8B04B",
        ["Done"] = "#7DB386", ["DoneText"] = "#7DB386",
        ["Hold"] = "#E06A5C", ["HoldText"] = "#E06A5C",
        ["OnStatus"] = "#1C1B19",
        ["Danger"] = "#D9695C", ["Sun"] = "#E0806F", ["Sat"] = "#79A8DB",
    };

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

    // 색은 노트 앱과 똑같이 (컨셉 시트에서 뽑은 값). LaneLight/LaneDark = 커밋 그래프에서 이 캐릭터 색 (밝은/어두운 바탕용)
    public static readonly IReadOnlyList<CharacterTheme> All = new[]
    {
        new CharacterTheme("mion", "미온", "소노자키 미온", Light(
            "#F2F7ED", "#FBFDFC", "#E1F0E3", "#CBE0D1", "#DEE6DC", "#D3DDD2",
            "#183C2B", "#486556", "#667F71", "#8EA194", "#2E7D57", "#DAE8DB", "#86B49A", "#122D20"), "#2E7D57", "#6CC596"),
        new CharacterTheme("rena", "레나", "류구 레나", Light(
            "#FDF4E8", "#FEFCFA", "#FAE8D7", "#ECD6C2", "#ECE2D6", "#E3D9CD",
            "#443025", "#6D5B50", "#87776B", "#A89A8E", "#B9572A", "#F5E1D1", "#D89E80", "#33241C"), "#C4612F", "#E8925F"),
        new CharacterTheme("rika", "리카", "후루데 리카", Light(
            "#F1F3FC", "#FCFCFE", "#E6E9F8", "#D3D7EA", "#DFE0EC", "#D5D6E3",
            "#292447", "#55526F", "#716F88", "#9594A9", "#4F4A9A", "#DEDFF0", "#9896C6", "#1F1B35"), "#5B55B0", "#9C97E8"),
        new CharacterTheme("hanyu", "하뉴", "하뉴", Light(
            "#F8F2FB", "#FDFCFE", "#F1E6F6", "#E2D3E8", "#E7E0EB", "#DED6E2",
            "#3E2848", "#67546F", "#817188", "#A295A9", "#7A4A93", "#E9DEEF", "#B396C2", "#2E1E36"), "#8A55A6", "#C38FDC"),
        new CharacterTheme("satoko", "사토코", "호조 사토코", Light(
            "#FEF6E3", "#FFFDF9", "#FCEFCC", "#EDDEB5", "#ECE4D2", "#E2DBC8",
            "#393225", "#645D4F", "#807969", "#A39C8C", "#93561E", "#F1E3CB", "#C39E77", "#2B261C"), "#A8661F", "#D9A35E"),
    };

    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    // 커밋 그래프 선 색. 첫 칸(보통 main) = 고른 캐릭터 색, 그다음 다른 캐릭터들 색, 그다음 보조 색
    public static Brush[] LaneBrushes { get; private set; } = Array.Empty<Brush>();
    public static Brush NodeRingBrush { get; private set; } = Brushes.White;

    public static CharacterTheme Find(string? key)
        => All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase))
           ?? All.First(t => t.Key == DefaultKey);

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var res = Application.Current.Resources;
        var colors = new Dictionary<string, Color>();
        foreach (var (name, hex) in dark ? DarkColors : theme.Colors)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            colors[name] = color;
            res[name + "Brush"] = Frozen(color);
        }

        // 테마 색에서 계산하는 색: diff 바탕, 선택 바탕, 시트 뒤 어둡게
        Color surface = colors["Surface"], bg = colors["Bg"], accent = colors["Accent"];
        double k = dark ? 1.25 : 1.0;
        res["DiffAddBgBrush"] = Frozen(Mix(surface, colors["Done"], 0.13 * k));
        res["DiffDelBgBrush"] = Frozen(Mix(surface, colors["Hold"], 0.11 * k));
        res["DiffAddGutterBrush"] = Frozen(Mix(surface, colors["Done"], 0.22 * k));
        res["DiffDelGutterBrush"] = Frozen(Mix(surface, colors["Hold"], 0.19 * k));
        res["DiffSelectedBrush"] = Frozen(Mix(surface, accent, 0.22 * k));
        res["HunkBgBrush"] = Frozen(Mix(surface, accent, 0.06 * k));
        res["SelectionBrush"] = Frozen(Mix(surface, accent, 0.14 * k));
        res["SidebarSelectionBrush"] = Frozen(Mix(bg, accent, 0.15 * k));
        res["ConflictBgBrush"] = Frozen(Mix(surface, colors["Danger"], 0.14 * k));
        res["MergeChangeBgBrush"] = Frozen(Mix(surface, colors["Sat"], 0.10 * k));   // 충돌 풀기: 한쪽만 바꾼 곳 (파랑)
        res["ScrimBrush"] = Frozen(Color.FromArgb((byte)(dark ? 110 : 64), 0, 0, 0));

        // 그래프 색
        var lanes = new List<string> { dark ? theme.LaneDark : theme.LaneLight };
        lanes.AddRange(All.Where(t => t != theme).Select(t => dark ? t.LaneDark : t.LaneLight));
        lanes.AddRange(dark ? new[] { "#79A8DB", "#4FC1C3", "#E58AAE" } : new[] { "#3D72B4", "#0F8B8D", "#C2557A" });
        LaneBrushes = lanes.Select(h => (Brush)Frozen((Color)ColorConverter.ConvertFromString(h))).ToArray();
        NodeRingBrush = Frozen(surface);

        res["MascotHeadImage"] = Image(theme, "head-48.png");
        res["MascotSdImage"] = Image(theme, "sd-384.png");
        res["MascotFullImage"] = Image(theme, "full-760.png");
        res["MascotProfileImage"] = Image(theme, "profile-144.png");
        res["BackdropOpacity"] = dark ? 0.09 : 0.12;
        res["PanelMascotOpacity"] = dark ? 0.12 : 0.16;
        res["EmptyMascotOpacity"] = dark ? 0.5 : 0.7;

        bool changed = Current != theme || IsDark != dark || !_applied;
        Current = theme;
        IsDark = dark;
        _applied = true;
        if (changed) Changed?.Invoke();
    }

    private static bool _applied;

    public static Brush Lane(int index) => LaneBrushes.Length == 0 ? Brushes.Gray : LaneBrushes[index % LaneBrushes.Length];

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static IEnumerable<string> ColorNames => DarkColors.Keys;

    public static Color ColorOf(CharacterTheme theme, bool dark, string name)
        => (Color)ColorConverter.ConvertFromString((dark ? DarkColors : theme.Colors)[name]);

    public static Uri PackUri(CharacterTheme theme, string file)
        => new($"pack://application:,,,/Assets/Themes/{theme.Key}/{file}", UriKind.Absolute);

    public static Uri IconUri(CharacterTheme theme) => PackUri(theme, "icon.ico");

    private static readonly Dictionary<string, BitmapImage> Images = new();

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

    // 글자 대비 (WCAG). 점검 모드에서 테마마다 확인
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
