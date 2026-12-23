using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using KshMahjong.Services;
using static Ksh.Ui.SnapshotKit;

namespace KshMahjong;

// 점검 모드 (KSHMahjong --snapshot <폴더>): 늘 같은 문제로 처음 -> 훈련 -> 정답·이유 -> 결과 -> 다시 보기 -> 오답 풀기 -> 설정·테마를 돌려 보고 캡처
// 계산이 맞는지는 KSHMahjong.Tests 가 봄. 여기서는 화면 흐름, 기록 저장, 글자 잘림을 봄
public static class Snapshot
{
    private static readonly Dictionary<Mode, int> Next = new() { [Mode.Attack] = 40, [Mode.Defense] = 70, [Mode.Judge] = 21 };

    public static async Task RunAsync(MainWindow w)
    {
        try
        {
            File.WriteAllText(Path.Combine(Dir, "version.txt"), AppInfo.OneLine);
            CheckIconFont();
            CheckThemes();
            Session.Factory.Seed = mode => Next[mode]++;
            Settings.Current.Seconds = 10;
            await Settle();

            // ---------- 1) 처음 켬 ----------
            Check(w.Showing == MainWindow.Screen.Home, "첫 화면이 아님");
            Check(ThemeManager.Current.Key == ThemeManager.DefaultKey, "기본 캐릭터가 사토코가 아님");
            Check(!w.HomeForTest.ReviewShownForTest, "오답이 없는데 다시 풀기가 보임");
            Save(w, "01-home-first.png");

            // ---------- 2) 며칠 쓴 뒤 ----------
            FillRecords();
            w.ShowHome();
            await Settle();
            Check(w.HomeForTest.ReviewShownForTest, "다시 풀 오답이 안 보임");
            Check(w.HomeForTest.FactsForTest.Contains("5일 연속") && w.HomeForTest.FactsForTest.Contains("스지 보기"), "기록 한 줄: " + w.HomeForTest.FactsForTest);
            w.ShowUpdate("9.9.9");
            await Settle();
            Save(w, "02-home.png");
            w.ShowUpdate(null);

            // ---------- 3) 섞어서 10문제 ----------
            var play = w.PlayForTest;
            w.StartSet(null);
            var done = new HashSet<string>();
            int wrong = 0;
            for (int i = 0; i < Session.Length; i++)
            {
                await Until(() => play.AskingForTest, "문제가 안 나옴 " + (i + 1));
                var p = play.ProblemForTest!;
                play.FreezeForTest(i == 2 ? 7.6 : 3.4);
                await Settle();
                string name = p.Mode.ToString().ToLowerInvariant();
                if (done.Add(name + "-ask")) Save(w, $"{2 + done.Count(d => d.EndsWith("ask")):00}a-{name}-ask.png");
                Check(play.HandForTest.CellCount == 14, "손패가 14장이 아님");

                // 처음 셋: 패 효율은 틀리고, 수비는 맞히고, 밀기·접기는 틀림. 다섯째는 시간 끝
                bool miss = i is 0 or 2 or 8;
                int? tile = i == 4 ? null : miss ? p.Options.First(o => o.Grade == Grade.Miss).Tile : p.Best.Tile;
                // 여섯째는 진짜 마우스 누르기, 일곱째는 키보드(화살표, Enter)로 고름
                if (i == 5) Click(w, play.HandForTest.CellForTest(tile!.Value));
                else if (i == 6) await PickByKeys(w, play, tile!.Value);
                else play.ChooseForTest(tile);
                Check(!play.AskingForTest, i == 5 ? "패를 눌러도 안 골라짐" : i == 6 ? "Enter 로 안 골라짐" : "안 골라짐");
                if (tile == null || miss) wrong++;
                await Until(() => Texts(play).Any(t => t == p.Best.Tile.Name()), "정답 화면이 안 나옴");
                await Settle();
                Check(play.HandForTest.NotesForTest.All(t => t.Length > 0), "손패 밑 값이 빔");
                if (i < 5) Save(w, $"{i + 3:00}b-{name}-{(tile == null ? "timeout" : miss ? "wrong" : "right")}.png");
                else CheckLayout(w, $"answer-{i + 1}-{name}");
                if (i == 5) Click(w, play.NextButtonForTest);
                else if (i == 6)
                {
                    Press(w, Key.Enter, false);
                    Check(play.ProblemForTest == p, "Enter 를 꾹 누르고 있으면 설명을 건너뜀");
                    w.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    Press(w, Key.Space, true);
                }
                else play.NextForTest();
                await Settle(2);
                Check(i == Session.Length - 1 || play.ProblemForTest != p || !play.AskingForTest, "다음 문제로 안 넘어감");
            }
            await Until(() => w.Showing == MainWindow.Screen.Result, "결과 화면이 안 나옴");
            await Settle();
            Save(w, "10-result.png");
            var saved = Progress.FromJson(File.ReadAllText(Records.FilePath));
            Check(saved != null && saved.Reviews.Count == Records.Current.Reviews.Count && saved.Reviews.Count >= wrong, "기록 파일이 화면과 다름");

            // ---------- 4) 틀린 문제 다시 보기 -> 뒤로 ----------
            var first = Records.Current;
            w.Look(LastWrong(w)!);
            await Until(() => Texts(play).Any(t => t == "결과로"), "다시 보기가 안 열림");
            await Settle();
            Save(w, "11-look-again.png");
            w.LeavePlay();
            Check(w.Showing == MainWindow.Screen.Result, "다시 보기에서 결과로 안 돌아옴");

            // ---------- 5) 오답 다시 풀기 ----------
            foreach (var r in first.Reviews) r.Due = DateTimeOffset.Now.AddMinutes(-1);
            int before = first.DueReviews(DateTimeOffset.Now).Count;
            w.StartReview();
            await Until(() => play.AskingForTest, "오답 문제가 안 나옴");
            play.FreezeForTest(1);
            var again = play.ProblemForTest!;
            play.ChooseForTest(again.Best.Tile);
            Check(first.DueReviews(DateTimeOffset.Now).Count == before - 1, "맞힌 오답이 뒤로 안 밀림");
            await Settle();
            w.LeavePlay();
            Check(w.Showing == MainWindow.Screen.Result, "중간에 나가면 푼 만큼 결과가 나와야 함");
            await Settle();
            Save(w, "12-result-all-right.png");

            // ---------- 6) 설정 · 다크 · 테마 ----------
            w.OpenSettings();
            await Settle();
            Save(w, "13-settings.png");
            w.SettingsForTest.PickSecondsForTest(20);
            Check(Settings.Current.Seconds == 20 && File.ReadAllText(Settings.FilePath).Contains("\"Seconds\": 20"), "제한 시간이 저장 안 됨");
            w.SettingsForTest.ToggleDarkForTest();
            await Settle();
            Check(ThemeManager.IsDark, "다크 모드가 안 켜짐");
            Save(w, "14-settings-dark.png");
            w.ShowHome();
            await Settle();
            Save(w, "15-home-dark.png");
            w.StartSet(Mode.Defense);
            await Until(() => play.AskingForTest, "다크 문제가 안 나옴");
            play.FreezeForTest(5);
            play.ChooseForTest(play.ProblemForTest!.Options.First(o => o.Grade == Grade.Miss).Tile);
            await Settle();
            Save(w, "16-defense-dark.png");
            w.LeavePlay();

            // KSH Client 의 테마 편지
            w.ApplyThemeLetter(new ThemeRequest.Letter("nina", false));
            Check(ThemeManager.Current.Key == "nina" && !ThemeManager.IsDark && Settings.Current.Theme == "nina", "Client 테마 편지가 안 먹음");

            foreach (var theme in ThemePalette.All)
            {
                w.SetTheme(theme.Key, false);
                w.ShowHome();
                await Settle(14);
                Save(w, $"20-home-{theme.Key}.png");
            }
            w.SetVoice(false);
            Check(Texts(w.HomeForTest).Contains(KshVoice.Plain("mahjong.hello")), "말투를 꺼도 캐릭터 인사가 남음");
            w.SetVoice(true);

            Done("문제 " + Session.Length + "개, 틀림 " + wrong);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private static string Name(this int tile) => Tiles.Name(tile);

    private static Answer? LastWrong(MainWindow w) => w.FinishedForTest?.Answers.FirstOrDefault(a => a.Chosen != null && !a.Right);

    private static void Click(MainWindow w, Control at)
    {
        var p = at.TranslatePoint(new Point(at.Bounds.Width / 2, at.Bounds.Height / 2), w) ?? default;
        w.MouseMove(p);
        w.MouseDown(p, MouseButton.Left);
        w.MouseUp(p, MouseButton.Left);
    }

    private static void Press(MainWindow w, Key key, bool release)
    {
        var physical = key switch { Key.Right => PhysicalKey.ArrowRight, Key.Space => PhysicalKey.Space, _ => PhysicalKey.Enter };
        w.KeyPress(key, RawInputModifiers.None, physical, null);
        if (release) w.KeyRelease(key, RawInputModifiers.None, physical, null);
    }

    // 오른쪽 화살표로 그 패까지 가서 Enter (떼지 않은 채로 둠)
    private static async Task PickByKeys(MainWindow w, Views.PlayView play, int tile)
    {
        w.MouseMove(new Point(4, 400));
        var row = play.HandForTest;
        for (int k = 0; k <= row.CellIndexForTest(tile); k++) Press(w, Key.Right, true);
        await Settle(8);
        Press(w, Key.Enter, false);
    }

    private static async Task Until(Func<bool> ready, string message)
    {
        for (int i = 0; i < 900 && !ready(); i++) await Settle(1);      // 길어야 15초쯤
        Check(ready(), message);
    }

    // 닷새 동안 쓴 것 같은 기록
    private static void FillRecords()
    {
        var r = Records.Current;
        var now = DateTimeOffset.Now;
        for (int d = 0; d < 5; d++) r.Days[now.AddDays(-d).ToString("yyyy-MM-dd")] = new DayRecord { Seen = 20, Right = 14 + d % 3, Seconds = 92 };
        void Skill(Skill s, int right, int all) => r.Skills[s] = new SkillRecord { Seen = all, Right = right, Recent = Enumerable.Range(0, all).Select(i => i < right ? 1 : 0).ToList() };
        Skill(Core.Skill.Accept, 12, 15);
        Skill(Core.Skill.Loner, 9, 9);
        Skill(Core.Skill.Suji, 5, 12);
        Skill(Core.Skill.Genbutsu, 10, 10);
        Skill(Core.Skill.Push, 7, 11);
        r.Of(Mode.Attack).Level = 3;
        r.Of(Mode.Defense).Level = 2;
        var p = ProblemMaker.Make(Mode.Defense, 2, 5);
        r.Reviews.Add(new ReviewItem { Mode = Mode.Defense, View = SavedView.From(p.View), Due = now.AddMinutes(-5) });
        Records.Save();
    }

    // 캐릭터 테마마다 글자가 바탕에 묻히지 않는지
    private static void CheckThemes()
    {
        foreach (var theme in ThemePalette.All)
        foreach (bool dark in new[] { false, true })
        {
            double C(string a, string b) => ThemePalette.Contrast(ThemePalette.ColorOf(theme, dark, a), ThemePalette.ColorOf(theme, dark, b));
            Check(C("Text", "Bg") >= 7 && C("Text", "Surface") >= 7 && C("Secondary", "Bg") >= 4.5 && C("Muted", "Bg") >= 3 && C("Accent", "Bg") >= 3.5,
                $"{theme.Key} 글자 대비가 모자람 (dark={dark})");
        }
    }
}
