using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HinamizawaGit.Services;

// 캐릭터 테마 10개(쓰르라미 울 적에 5 + 걸즈 밴드 크라이 5, v3.0) + 다크 모드. 목록·색·그림은 KSH 세 앱 공용 Shared/KshThemes.cs (ThemePalette).
// v0.7 까지는 이 파일에 노트 앱과 같은 색을 따로 적었음 (CharacterTheme 레코드, LightShared, DarkColors, Light(), All)
// 노트 앱과 다른 점: 기본 캐릭터가 하뉴 (v0.3, 사용자 "노트는 미온이 메인이면 깃 관리는 하뉴로". v0.2 까지는 리카),
// diff/그래프/선택 색을 테마 색에서 계산해 추가로 넣음
// 바꾸는 방법: Application.Resources 의 "...Brush" 를 새 붓으로 갈아 끼움. XAML 은 전부 DynamicResource 라 바로 바뀜
public static class ThemeManager
{
    public const string DefaultKey = "hanyu";   // 원래 값: "rika" (v0.1~0.2)

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;

    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    // 커밋 그래프 선 색. 첫 칸(보통 main) = 고른 캐릭터 색, 그다음 다른 캐릭터들 색, 그다음 보조 색
    public static Brush[] LaneBrushes { get; private set; } = Array.Empty<Brush>();
    public static Brush NodeRingBrush { get; private set; } = Brushes.White;

    public static CharacterTheme Find(string? key)
        => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var res = Application.Current.Resources;
        var colors = new Dictionary<string, Color>();
        foreach (var (name, hex) in dark ? ThemePalette.DarkColors : theme.Colors)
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
        // v3.2: 말투도 같은 캐릭터로 (Shared/Voice)
        KshVoice.Use(theme.Key, KshVoice.Enabled);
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

    public static IEnumerable<string> ColorNames => ThemePalette.ColorNames;

    public static Color ColorOf(CharacterTheme theme, bool dark, string name) => ThemePalette.ColorOf(theme, dark, name);

    public static Uri PackUri(CharacterTheme theme, string file) => ThemePalette.PackUri(theme, file);

    public static Uri IconUri(CharacterTheme theme) => ThemePalette.IconUri(theme);

    public static BitmapImage Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);

    // 글자 대비 (WCAG). 점검 모드에서 테마마다 확인
    public static double Contrast(Color a, Color b) => ThemePalette.Contrast(a, b);
}
