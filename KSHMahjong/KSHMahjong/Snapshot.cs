using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using KshMahjong.Core.Screen;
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
            CheckTitleBar(w);
            Session.Factory.Seed = mode => Next[mode]++;
            Aims.Runs = 200;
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

            // ---------- 7) 컴퓨터와 대국 ----------
            await MatchAsync(w);

            // ---------- 8) 작혼 같이 보기 (그린 화면을 디스코드 창인 척 넣음) ----------
            await WatchAsync(w);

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

    // 정해진 판을 끝까지: 바로 보기 -> 울기 -> 리치 앞 -> 국 결과 -> 이어서 두기 -> 고른 뒤 보기(멈춤) -> 대국 끝
    //  훈수는 화면에 나올 때마다 진짜로 계산함. 찍을 것 없는 자리는 컴퓨터처럼 골라서 빨리 넘김
    private static async Task MatchAsync(MainWindow w)
    {
        Views.MatchView.Pace = 0;
        MainWindow.MatchSeed = () => 51;            // 처음 두 국 안에 울기·리치·리치 앞이 다 나오고 네 국 만에 끝나는 판 (원래: 49, v3.11: 311. 상대가 두는 법이 바뀌면 다시 고를 것. v3.12 부터 상대 = 고수)
        Settings.Current.South = false;
        Settings.Current.CoachAfter = false;
        var view = w.MatchForTest;
        var bot = new Bot();
        w.ShowHome();
        await Settle();
        Check(w.HomeForTest.MatchButtonForTest == "컴퓨터와 대국", "대국 단추: " + w.HomeForTest.MatchButtonForTest);
        w.StartMatch();
        Check(w.Showing == MainWindow.Screen.Match, "대국 화면이 안 열림");

        async Task<Game.Moment> Turn()
        {
            await Until(() => view.NowForTest != null || view.SpaceForTest || view.EndedForTest, "내 차례가 안 옴");
            return view.NowForTest!;
        }
        async Task Advised() => await Until(() => view.ReadyForTest, "훈수가 안 나옴");

        var want = new HashSet<string> { "turn", "call", "riichi", "threat", "melds" };
        int rounds = 0, asks = 0;
        while (rounds < 40 && !view.EndedForTest)
        {
            var m = await Turn();
            if (view.EndedForTest) break;
            if (m == null && view.ButtonForTest("그대로 두기") is { } keep)
            {
                await Settle(3);
                Click(w, keep);
                continue;
            }
            if (m == null)
            {
                // 국 끝
                rounds++;
                await Settle();
                Check(!view.SideForTest.Strip.IsVisible, "국이 끝났는데 노릴 역이 남아 있음");
                var result = view.Game!.Round.Result!;
                Save(w, $"3{Math.Min(rounds, 9)}-match-round-{rounds}-{result.Kind.ToString().ToLowerInvariant()}.png");
                Check(view.ButtonForTest("다음") != null, "국이 끝났는데 다음 단추가 없음");
                if (rounds == 1)
                {
                    // 나갔다가 이어서 두기: 끝난 국 결과가 그대로 나와야 함
                    var scores = view.Game.Round.Scores.ToArray();
                    w.LeaveMatch();
                    await Settle();
                    Check(w.HomeForTest.MatchButtonForTest == "대국 이어서 두기", "이어서 두기 단추가 없음");
                    Save(w, "40-home-resume.png");
                    w.ResumeMatch();
                    await Until(() => view.SpaceForTest, "이어서 두기가 안 됨");
                    Check(view.Game!.Round.Scores.SequenceEqual(scores), "이어서 두니 점수가 다름");
                }
                w.MouseMove(new Point(4, 400));
                Press(w, Key.Space, true);
                if (rounds == 2)
                {
                    // 원래: Settings.Current.CoachAfter = true. 진짜 단추를 눌러야 지금 자리의 훈수와 노릴 역도 숨음
                    Click(w, Button(w, "고른 뒤 보기"));      // 창 제목 줄에 있음 (v3.11)
                    Check(Settings.Current.CoachAfter, "고른 뒤 보기로 안 바뀜");
                }
                w.MatchForTest.Render();
                continue;
            }
            asks++;
            // 찍는 동안만 실제와 같은 횟수로 계산
            Views.MatchView.Stages = rounds < 2 || Settings.Current.CoachAfter && !want.Contains("miss-looked") ? 3 : 1;
            var v = m.View;
            string? shot = Settings.Current.CoachAfter ? null
                : m.Ask.Can(ActKind.Riichi) && want.Remove("riichi") ? "riichi"
                : !m.Ask.MyTurn && want.Remove("call") ? "call"
                : m.Ask.MyTurn && Enumerable.Range(1, 3).Any(q => v.Riichi[q]) && want.Remove("threat") ? "threat"
                : v.Melds[0].Count > 0 && m.Ask.MyTurn && want.Remove("melds") ? "melds"
                : m.Ask.MyTurn && v.Turn >= 4 && want.Remove("turn") ? "turn" : null;
            var act = bot.Choose(v, m.Ask);
            if (shot != null)
            {
                if (shot == "turn")
                {
                    await Settle(3);
                    Save(w, "30-match-thinking.png");
                }
                await Advised();
                await Settle();
                var strip = view.SideForTest.Strip;
                // 손이 그대로면(뽑은 패 버리기, 넘기기) 앞에 본 값과 반씩 섞여 나옴 (Aims.Put) -> 훈수 값의 반보다 작을 수는 없음. 원래: 늘 같은 것인지 봐서, 추천이 넘기기인 판이 걸리면 틀렸음
                Check(strip is { IsVisible: true, Opacity: 1 } && m.Advice!.Best.Outlook is var aim && (strip.Shown == aim || aim.Yaku.All(y => strip.Shown.Rate(y.Name) >= y.Rate / 2 - 1e-9)), "노릴 역이 훈수와 다름");
                CheckAdvised(view.SideForTest, view.HandForTest, m);
                bool risks = m.Ask.MyTurn && Enumerable.Range(1, 3).Any(q => v.Riichi[q]);
                Check(view.HandForTest.LegendForTest == (risks ? "쏘일 확률" : ""), "손패 밑 숫자가 무엇인지 안 적힘: " + view.HandForTest.LegendForTest);
                Save(w, $"30-match-{shot}.png");
                if (shot == "threat") await CheckCompare(w, view.SideForTest);
                if (shot == "turn")
                {
                    // 진짜 마우스로 버리기
                    act = m.Ask.Acts.Last(a => a.Kind == ActKind.Discard);
                    Click(w, view.HandForTest.CellForTest(act.Tile));
                    Check(view.NowForTest != m, "패를 눌러도 안 버려짐");
                    continue;
                }
                if (shot == "riichi" && act.Kind == ActKind.Riichi)
                {
                    // 리치 단추 -> 선언패가 하나면 바로, 여럿이면 고른 뒤에
                    Click(w, view.ButtonForTest("리치")!);
                    if (view.NowForTest == m)
                    {
                        await Settle(3);
                        Check(view.ButtonForTest("리치 취소") != null, "리치할 패를 고르는 상태가 아님");
                        Click(w, view.HandForTest.CellForTest(act.Tile));
                    }
                    Check(view.NowForTest != m && view.Game!.Round.RiverOf(0).Any(t => t.Riichi), "리치가 안 됨");
                    continue;
                }
            }
            else if (Settings.Current.CoachAfter && want.Add("miss-looked"))
            {
                // 고른 뒤 보기: 일부러 제일 나쁜 걸 골라서 멈추는지
                await Settle();
                Check(view.SideForTest.Strip.Opacity == 0 && view.SideForTest.PanelForTest == null && view.HandForTest.RaisedForTest < 0, "혼자 고르는 중인데 답이나 노릴 역이 보임");
                Save(w, "41-match-after-ask.png");
                await Advised();
                var worst = m.Advice!.Choices[^1];
                if (!m.Advice.IsMiss(worst)) want.Remove("miss-looked");
                else
                {
                    view.PickForTest(worst.Act);
                    await Settle();
                    Check(view.SideForTest.Strip is { IsVisible: true, Opacity: 1, Shown.Clear: true }, "고른 뒤에 노릴 역이 안 보임");
                    Save(w, "42-match-after-miss.png");
                    w.SetTheme(ThemeManager.Current.Key, true);
                    await Settle();
                    Save(w, "44-match-dark.png");
                    w.SetTheme(ThemeManager.Current.Key, false);
                    await Settle(3);
                    Check(view.ButtonForTest("다시 고르기") != null && view.Game!.Waiting != null, "아쉬운 선택인데 안 멈춤");
                    Press(w, Key.Space, true);
                    Check(view.NowForTest == m, "다시 고르기가 안 됨");
                    view.PickForTest(m.Advice.Best.Act);
                    await Settle();
                    continue;
                }
            }
            view.PickForTest(act);
        }
        Check(view.EndedForTest, "대국이 안 끝남");
        await Settle();
        Save(w, "43-match-end.png");
        Check(MatchLog.All.Count == 1 && !Game.HasSaved, "끝난 대국이 기록에 안 남음");
        Note("match", $"국 {rounds}, 고른 자리 {asks}, 남은 캡처 {string.Join(",", want)}");
        w.LeaveMatch();
        await Settle();
        Check(w.HomeForTest.FactsForTest.Contains("최근 대국 1판"), "첫 화면 대국 기록: " + w.HomeForTest.FactsForTest);
        Settings.Current.CoachAfter = false;
        Views.MatchView.Stages = 3;
    }

    // 점검용 창: 규칙 엔진으로 두는 판을 작혼 화면처럼 그려서 디스코드 창인 것처럼 내줌
    private sealed class PaintedWindow : IWindows
    {
        public static readonly Pt DoraAt = new(-0.87, -0.445);
        private readonly Painter _painter = new(id => Avalonia.Platform.AssetLoader.Open(new Uri($"avares://KSHMahjong/Assets/Tiles/{id}.png")));
        private readonly Fit _fit = new(760, 830, 424);
        public bool Hidden, Open = true, Tray;                      // 내려가 있음 / 창이 있음 / 알림 영역에만 있음
        public string Over = "";                                    // 다 가린 창
        public int Brought;
        private volatile Frame? _frame;

        public IReadOnlyList<ScreenWindow> All() => Open ? new ScreenWindow[] { new(1, "#마작 | Discord", "Discord"), new(2, "제목 없음 - 메모장", "notepad") } : Array.Empty<ScreenWindow>();
        public bool Minimized(ScreenWindow w) => Hidden;
        public Frame? Grab(ScreenWindow w) => w.Handle == 1 && Open ? _frame : null;
        public void Tell(ScreenWindow w, Frame frame, bool game) { }
        Cover IWindows.Over(ScreenWindow w) => Over == "" ? Cover.None : new(true, true, Over);
        public bool DiscordHidden => Tray;
        public void Bring(ScreenWindow? w, nint front)
        {
            Brought++;
            (Hidden, Tray, Open, Over) = (false, false, true, "");
        }
        public void Thin(nint ours, bool on) { }
        public void Rest() { }

        // finger = 왼쪽에서 몇 번째 손패가 손가락에 가렸는지
        public void Show(Round r, bool covered = false, int finger = -1)
        {
            var f = _painter.Draw(Painter.ShotOf(r, DoraAt), DoraAt, 1600, 900, _fit, "AI(Easy)", "KIM", "LEO");       // 이름은 무엇이든 상관없어야 함
            // 국 결과 창이 가운데를 덮은 것처럼
            if (covered) for (int y = 500; y < 860; y++) for (int x = 200; x < 1500; x++) f.Data[(y * 1600 + x) * 4 + 1] = f.Data[(y * 1600 + x) * 4 + 2] = 40;
            if (finger >= 0)
            {
                var at = _fit.View.Hand(finger, false).Center;
                var (cx, cy) = ((int)(_fit.X + at.X * _fit.Scale), (int)(_fit.Y + at.Y * _fit.Scale));
                for (int y = cy - 70; y < Math.Min(900, cy + 90); y++)
                    for (int x = cx - 36; x < cx + 36; x++)
                        if (Math.Pow((x - cx) / 36.0, 2) + (y < cy ? Math.Pow((y - cy) / 70.0, 2) : 0) < 1)
                            (f.Data[(y * 1600 + x) * 4], f.Data[(y * 1600 + x) * 4 + 1], f.Data[(y * 1600 + x) * 4 + 2]) = (132, 166, 214);
            }
            _frame = f;
        }

        public void Nothing()
        {
            var f = new Frame(1600, 900);
            for (int i = 0; i < f.Data.Length; i++) f.Data[i] = (byte)(i % 4 == 0 ? 56 : 49);
            _frame = f;
        }
    }

    private static async Task WatchAsync(MainWindow w)
    {
        var phone = new PaintedWindow { Open = false };
        Watch.Windows = phone;
        Watch.Pace = 30;
        Settings.Current.South = false;
        var view = w.WatchForTest;
        w.ShowHome();
        await Settle(3);
        Press(w, Key.Enter, true);                      // 첫 화면의 큰 단추 (v3.11). 원래: w.StartWatch()
        Check(w.Showing == MainWindow.Screen.Watch, "작혼 같이 보기가 안 열림");
        await Settle();
        Check(view.WaitingForTest == "seek", "처음 안내가 아님: " + view.WaitingForTest);
        Save(w, "50-watch-seek.png");

        // 디스코드는 있는데 작혼이 안 보임 -> 내려가 있음 -> 닫혀 있음 -> 가려져 있음
        phone.Nothing();
        phone.Open = true;
        await Until(() => view.WaitingForTest == "small", "작혼이 안 보일 때 안내가 안 나옴");
        await Settle();
        Save(w, "51-watch-small.png");
        // 미리보기는 읽기와 따로 돌아야 함: 그림이 그대로라 훑기를 쉬는 동안에도 계속 새로 옴 (1초에 열다섯 장쯤)
        int previews = view.PreviewsForTest;
        await Until(() => view.PreviewsForTest >= previews + 10, "미리보기가 안 움직임");
        phone.Hidden = true;
        await Until(() => view.WaitingForTest == "minimized", "창이 내려갔을 때 안내가 안 나옴");
        // 내려감 · 닫힘 · 다 가려짐: 까닭이 나오고, 단추를 누르면 도로 이어짐 (원래: phone.Hidden = false)
        Watch.StillFor = TimeSpan.FromMilliseconds(100);
        await Settle();
        Save(w, "60-watch-minimized.png");
        Click(w, Button(view, "이 창 뒤에 띄우기"));
        await Until(() => phone.Brought == 1 && view.WaitingForTest == "small", "내려간 창을 띄운 뒤 안 이어짐");
        (phone.Open, phone.Tray) = (false, true);
        await Until(() => view.WaitingForTest == "closed", "디스코드를 닫았을 때 안내가 안 나옴: " + view.WaitingForTest);
        await Settle();
        Save(w, "61-watch-closed.png");
        Click(w, Button(view, "디스코드 열기"));
        await Until(() => phone.Brought == 2 && view.WaitingForTest == "small", "디스코드를 연 뒤 안 이어짐");
        phone.Over = "KSH_MEMO - Microsoft Visual Studio";
        await Until(() => view.WaitingForTest == "covered", "다 가려졌을 때 안내가 안 나옴: " + view.WaitingForTest);
        await Settle();
        Save(w, "62-watch-covered.png");
        Click(w, Button(view, "이 창 뒤에 띄우기"));
        await Until(() => phone.Brought == 3 && view.WaitingForTest == "small", "가려진 창을 꺼낸 뒤 안 이어짐");

        var match = new Core.Match(36, false);          // 첫 국에 찍을 것이 다 나오는 판 (원래: 11)
        var bot = new Bot();
        var steps = match.Current.Play().GetEnumerator();
        // 다음에 내가 고를 자리까지. false = 국이 끝남
        Ask? ask = null;
        bool Next()
        {
            while (steps.MoveNext())
                if (steps.Current is Ask a)
                {
                    if (a.Seat == 0) { ask = a; return true; }
                    a.Answer = bot.Choose(match.Current.View(a.Seat), a);
                }
            return false;
        }
        Check(Next(), "첫 차례가 없음");
        // 판이 보이면 바로 훈수. 한 국을 끝까지 읽음 (원래: 이름표로 상대가 컴퓨터인지 확인한 다음에만. 52·53번 캡처였음)
        var want = new HashSet<string> { "turn", "call", "miss", "threat", "fix" };
        int asks = 0, judged = 0;
        do
        {
            var truth = match.Current.View(0);
            phone.Show(match.Current);
            await Until(() => view.SpotForTest is { } s && s.Ask.Tile == ask!.Tile && s.Ask.From == ask.From && s.View.Hand.Order().SequenceEqual(truth.Hand.Order()) && s.View.WallLeft == truth.WallLeft, $"내 차례를 못 읽음 ({asks}번째, {view.WaitingForTest})");
            Check(view.SpotForTest!.Ask.Acts.Count == ask!.Acts.Count, "고를 수 있는 것이 다름");
            Check(view.SpotForTest.View.Scores.SequenceEqual(truth.Scores) && view.SpotForTest.View.Sticks == truth.Sticks, "점수나 리치봉이 다름: " + string.Join(",", view.SpotForTest.View.Scores));
            Views.WatchView.Stages = 2;
            asks++;
            await Until(() => view.ReadyForTest, "훈수가 안 나옴");
            var m = view.NowForTest!;
            var act = bot.Choose(truth, ask);
            string? shot = !ask.MyTurn && want.Remove("call") ? "call"
                : ask.MyTurn && Enumerable.Range(1, 3).Any(q => truth.Riichi[q]) && want.Remove("threat") ? "threat"
                : ask.MyTurn && truth.Turn >= 4 && want.Remove("turn") ? "turn" : null;
            if (shot != null)
            {
                await Settle();
                Check(view.SideForTest.Strip.IsVisible && view.SideForTest.Strip.Shown.Yaku.Count > 0, "노릴 역이 안 보임");
                CheckAdvised(view.SideForTest, view.HandForTest, m);
                Save(w, $"54-watch-{shot}.png");
            }
            if (shot == "turn")
            {
                await CheckCompare(w, view.SideForTest);
                // 판을 읽던 중에 다른 창이 다 가림: 판과 훈수는 그대로, 위에 한 줄
                phone.Over = "KSH_MEMO - Microsoft Visual Studio";
                await Until(() => view.StatusForTest.Contains("화면이 멈춤"), "판을 읽던 중에 가려졌을 때 안내가 안 나옴");
                await Settle();
                Check(view.NowForTest == m && view.WaitingForTest == "", "가려졌다고 판이 사라짐");
                Save(w, "63-watch-stuck.png");
                await CheckNarrow(w, "67-watch-narrow.png");
                Click(w, Button(w, "꺼내기"));                // 창 제목 줄에 있음 (v3.11)
                await Until(() => phone.Brought == 4 && !view.StatusForTest.Contains("화면이 멈춤"), "꺼낸 뒤에도 멈췄다고 나옴");
                // F5 로 처음부터 다시 읽기: 읽는 동안에도 판은 그대로 있고, 같은 자리로 도로 읽힘. 이번 국에서 고른 것은 안 지워짐 (v3.13)
                int total = view.TotalForTest;
                Press(w, Key.F5, true);
                Check(view.RereadingForTest && view.StatusForTest == "다시 읽는 중" && view.WaitingForTest == "", "F5 를 눌러도 다시 안 읽음: " + view.StatusForTest);
                await Until(() => !view.RereadingForTest && view.NowForTest != m && view.ReadyForTest && view.StatusForTest == "읽는 중", "다시 읽기가 안 끝남: " + view.StatusForTest);
                Check(view.TotalForTest == total && view.SpotForTest!.View.Hand.Order().SequenceEqual(truth.Hand.Order()), "다시 읽으니 다른 자리가 됨");
                m = view.NowForTest!;
            }
            if (ask.MyTurn && asks >= 2 && want.Remove("fix"))
            {
                // 손패를 눌러 고치기: 딴 패라고 알려 주면 그렇게 읽히고, 맞는 패로 도로 고치면 원래대로 (원래: 같은 패로 답해서 기억에 안 남았음)
                int tile = truth.Hand[0], other = Enumerable.Range(27, 7).First(k => !truth.Hand.Contains(k) && truth.Rivers.SelectMany(r => r).Count(t => t.Tile == k) < 2);
                foreach (var (from, to) in new[] { (tile, other), (other, tile) })
                {
                    Click(w, view.HandForTest.CellForTest(from));
                    await Settle();
                    Check(view.FixingForTest, "패를 눌러도 고치기가 안 열림");
                    if (to == other) Save(w, "55-watch-fix.png");
                    Click(w, ((Views.TilePicker)view.SideForTest.CoverForTest.Children[0]).CellForTest(to));
                    await Until(() => !view.FixingForTest && view.ReadyForTest && view.NowForTest!.View.Hand.Contains(to) && !view.NowForTest.View.Hand.Contains(from), "알려 준 패로 안 읽힘");
                }
                Check(Watch.Remembered() == 1, "고쳐 준 패가 하나로 안 남음: " + Watch.Remembered());
            }
            if (ask.MyTurn && truth.Turn >= 3 && want.Contains("miss") && m.Advice!.Choices.LastOrDefault(c => c.Act.Kind == ActKind.Discard && m.Advice.IsMiss(c)) is { } worst && ask.Acts.Contains(worst.Act))
            {
                want.Remove("miss");
                act = worst.Act;
            }
            ask.Answer = act;
            int before = view.TotalForTest;
            bool wrong = m.Advice!.Of(act) is { } mine && m.Advice.IsMiss(mine);
            // 내가 버린 바로 뒤의 화면을 한 번 보여 줌 (폰에서 고른 것을 알아채는지)
            if (ask.MyTurn && act.IsDiscard && steps.MoveNext())
            {
                var aims = view.SideForTest.Strip.Shown;
                phone.Show(match.Current);
                await Until(() => view.TotalForTest == before + 1, "고른 것을 못 알아챔");
                judged++;
                // 상대 차례: 남은 13장으로 노릴 역을 새로 셈
                await Until(() => view.SideForTest.Strip.Shown != aims, "상대 차례에 노릴 역을 새로 안 셈");
                // 큰 패 그림은 내가 할 일이 있을 때만 (v3.11). 지난 추천이 남아 있으면 지금 버리라는 말로 보임
                Check(!view.SideForTest.Head.ActsForTest && view.HandForTest.RaisedForTest < 0, "상대 차례인데 지난 추천이 남아 있음");
                if (!wrong && want.Add("theirShot"))
                {
                    await Settle();
                    Check(view.SideForTest.Strip.IsVisible, "상대 차례에 노릴 역이 안 보임");
                    Save(w, "66-watch-their-turn.png");
                }
                if (wrong && !want.Contains("missShot"))
                {
                    want.Add("missShot");
                    await Settle();
                    Save(w, "56-watch-miss.png");
                    Click(w, view.SideForTest.PanelForTest!.TitleForTest);
                    await Settle();
                    Check(Texts(view).Contains("지금 판으로"), "지난 자리로 안 돌아감");
                    Save(w, "57-watch-look-back.png");
                    Press(w, Key.Space, true);
                }
                if (steps.Current is Ask other && other.Seat != 0) other.Answer = bot.Choose(match.Current.View(other.Seat), other);
                else if (steps.Current is Ask) Check(false, "내가 버린 다음에 또 내 차례");
            }
        } while (Next());
        phone.Show(match.Current, covered: true);
        await Until(() => Texts(view).Any(t => t.Contains("추천대로") && t.Contains($"{view.TotalForTest}번 중")) && view.AtEndForTest, "국이 끝난 뒤 정리가 안 나옴");
        await Settle();
        Check(!view.SideForTest.Strip.IsVisible, "국이 끝났는데 노릴 역이 남아 있음");
        Save(w, "58-watch-round-end.png");
        Note("watch", $"고른 자리 {asks}, 알아챈 것 {judged}, 추천대로 {view.GoodForTest}/{view.TotalForTest}, 남은 캡처 {string.Join(",", want.Where(x => !x.EndsWith("Shot")))}");

        // 다음 국이 시작됐는데 손패 한 장이 손가락에 가렸음: 까닭이 위에 한 줄로 나오고, 치우면 저절로 이어짐. 앞 국 정리는 아래 한 줄로 남음 (v3.10)
        int past = view.TotalForTest;
        Views.WatchView.TellAfter = TimeSpan.FromSeconds(3);
        Check(match.Next(), "다음 국이 없음");
        steps = match.Current.Play().GetEnumerator();
        while (Next() && !ask!.MyTurn) ask.Answer = ask.Acts.First(a => a.Kind == ActKind.Pass);
        phone.Show(match.Current, finger: 4);
        await Until(() => view.StatusForTest.StartsWith("손패를 못 읽음") && view.TellForTest.IsVisible, "못 읽는 까닭이 안 나옴: " + view.StatusForTest);
        await Settle();
        Save(w, "64-watch-blocked.png");
        // 못 읽을 때 [다시 읽기]. 그래도 가려져 있으면 치우자마자 이어짐
        Click(w, view.AgainForTest);
        await Until(() => view.StatusForTest == "다시 읽는 중", "[다시 읽기] 를 눌러도 그대로임: " + view.StatusForTest);
        await Settle();
        Save(w, "68-watch-reread.png");
        phone.Show(match.Current);
        await Until(() => view.ReadyForTest && !view.AtEndForTest && !view.TellForTest.IsVisible, "가렸던 것이 치워져도 안 이어짐: " + view.StatusForTest);
        await Settle();
        Check(Texts(view.SideForTest.FootForTest).Any(t => t.Contains($"{past}번 중")), "앞 국 정리가 아래에 안 남음");
        Save(w, "65-watch-past.png");
        Click(w, view.SideForTest.FootForTest.Children[0]);
        await Settle();
        Check(view.AtEndForTest && Texts(view).Contains("내 차례가 옴 · 지금 판으로"), "앞 국 정리가 안 펼쳐짐");
        Press(w, Key.Space, true);
        Check(!view.AtEndForTest && view.ReadyForTest, "지금 판으로 안 돌아감");

        // 찍힌 화면 저장, 고쳐 준 것 지우기
        Watch.PictureFolder = Path.Combine(Settings.FolderPath, "pictures");
        Check(view.KeepForTest.IsVisible, "화면 저장 단추가 안 보임");
        Click(w, view.KeepForTest);
        await Settle();
        Check(Directory.GetFiles(Watch.PictureFolder, "*.png") is [var kept] && new Avalonia.Media.Imaging.Bitmap(kept).PixelSize.Width == 1600, "찍힌 화면이 저장되지 않음");
        w.OpenSettings();
        await Settle();
        Check(w.Showing == MainWindow.Screen.Settings && Watch.Remembered() == 1, "고쳐 준 패가 기억에 없음: " + Watch.Remembered());
        Save(w, "59-watch-settings.png");
        Click(w, Button(w, "지우기"));
        await Settle();
        Check(Watch.Remembered() == 0 && !Texts(w).Contains("작혼 화면에서 배운 것"), "배운 것이 안 지워짐");
        w.CloseSettings();
        Check(w.Showing == MainWindow.Screen.Home, "나가기가 안 됨");
        Watch.StillFor = TimeSpan.FromSeconds(4);
        Watch.Windows = new DesktopWindows();
        Views.WatchView.Stages = 3;
        Views.WatchView.TellAfter = TimeSpan.FromSeconds(8);
    }

    // 내 차례 화면: 추천이 큰 그림으로 있고, 손패에서도 그 패가 들려 있음 (v3.11)
    private static void CheckAdvised(Views.CoachSide side, Views.HandRow hand, Game.Moment m)
    {
        var best = m.Advice!.Best.Act;
        Check(side.Head.ActsForTest && Texts(side.Head).Any(t => t.EndsWith(CoachExplain.Name(best))), "추천이 맨 위에 없음: " + CoachExplain.Name(best));
        Check(!m.Ask.MyTurn || hand.RaisedForTest == (best.IsDiscard ? best.Tile : -1), "손패에서 추천한 패가 안 들려 있음");
    }

    // 비교 줄을 누르면 이유가 그 선택과 견준 것으로 바뀜
    private static async Task CheckCompare(MainWindow w, Views.CoachSide side)
    {
        var panel = side.PanelForTest!;
        string was = panel.WhyForTest;
        var rows = panel.RowsForTest.ToList();
        if (rows.Count < 2) return;
        foreach (var row in rows)
        {
            Click(w, row);
            await Settle(3);
            if (panel.WhyForTest != was) return;
        }
        Check(false, "비교 줄을 눌러도 이유가 안 바뀜: " + was);
    }

    // 제일 작은 창. 화면은 통째로 줄지만 제목 줄은 안 줄어서, 단추끼리 겹치거나 창 단추 자리를 덮지 않는지 봄
    private static async Task CheckNarrow(MainWindow w, string name)
    {
        var (wide, high) = (w.Width, w.Height);
        (w.Width, w.Height) = (w.MinWidth, w.MinHeight);
        await Settle();
        // SnapshotKit.Save 는 통째로 줄인 화면을 늘 "창 밖으로 나감" 으로 적어서 그림만 저장
        using (var shot = new RenderTargetBitmap(new PixelSize((int)w.Width * 2, (int)w.Height * 2), new Vector(192, 192)))
        {
            shot.Render(w);
            shot.Save(Path.Combine(Dir, name), PngBitmapEncoderOptions.Default);
        }
        var bar = w.FindControl<Grid>("TitleBar")!;
        double last = 0;
        foreach (var (b, at) in bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => (b, new Rect(b.TranslatePoint(default, bar)!.Value, b.Bounds.Size))).OrderBy(x => x.Item2.X))
        {
            Check(at.Left >= last - 0.5, "제목 줄 단추가 겹침: " + b.Content);
            last = at.Right;
        }
        Check(last <= bar.Bounds.Width - 140, "제목 줄 단추가 창 단추 자리를 덮음");
        (w.Width, w.Height) = (wide, high);
        await Settle();
    }

    // 찍을 때마다 글자도 봄. SnapshotKit.Save 자리에 이것이 불림
    private static void Save(MainWindow w, string name)
    {
        CheckText(w, name);
        SnapshotKit.Save(w, name);
    }

    // 글자끼리 붙거나 겹친 곳, 낱말 가운데서 바뀐 줄, 끝이 … 로 잘린 글 (v3.11)
    //  Windows 글꼴(맑은 고딕)은 Linux 글꼴보다 8% 쯤 넓어서 Windows 점검에서만 나오는 것이 있음: "삼색동순35%"
    private static void CheckText(MainWindow w, string screen)
    {
        var seen = new List<(string Text, Rect At)>();
        foreach (var t in w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0))
        {
            string text = string.IsNullOrEmpty(t.Text) ? string.Concat(t.Inlines?.OfType<Run>().Select(r => r.Text) ?? []) : t.Text;
            if (string.IsNullOrWhiteSpace(text) || t.TransformToVisual(w) is not { } where) continue;
            var lines = t.TextLayout.TextLines;
            Check(!lines.Any(l => l.HasCollapsed), $"{screen}: 글 끝이 잘림: {text}");
            Check(t.TextWrapping == TextWrapping.NoWrap || Views.KeepWords.Broken(t.TextLayout, text) < 0, $"{screen}: 낱말 가운데서 줄이 바뀜: {text}");
            double left = lines.Min(l => l.Start), right = lines.Max(l => l.Start + l.Width), slack = t.TextLayout.Height * 0.2;      // 줄 위아래 여백은 겹쳐도 됨
            var at = new Rect(left, slack, right - left, t.TextLayout.Height - slack * 2).TransformToAABB(where);
            foreach (var (other, place) in seen) Check(!at.Inflate(new Thickness(1.5, 0)).Intersects(place), $"{screen}: 글자가 붙어 있음: {other} | {text}");
            seen.Add((text, at));
        }
    }

    // 창 제목 줄에 있는 단추는 모두 "누르는 것" 으로 적혀 있어야 함. 빠뜨리면 Windows 에서는 눌러도 창만 끌림 (여기서는 눌러지므로 따로 봄)
    private static void CheckTitleBar(MainWindow w)
    {
        var bar = w.FindControl<Grid>("TitleBar")!;
        var buttons = bar.GetVisualDescendants().OfType<Button>().ToList();
        Check(buttons.Count >= 10, "제목 줄 단추가 다 안 보임: " + buttons.Count);
        foreach (var b in buttons)
            Check(b.GetSelfAndVisualAncestors().TakeWhile(v => v != bar).OfType<Control>().Any(c => WindowDecorationProperties.GetElementRole(c) == WindowDecorationsElementRole.User), $"제목 줄에서 안 눌리는 단추: {b.Name} {b.Content}");
    }

    private static string Name(this int tile) => Tiles.Name(tile);

    private static Answer? LastWrong(MainWindow w) => w.FinishedForTest?.Answers.FirstOrDefault(a => a.Chosen != null && !a.Right);

    private static void Click(MainWindow w, Control at)
    {
        var p = at.TranslatePoint(new Point(at.Bounds.Width / 2, at.Bounds.Height / 2), w) ?? default;
        w.MouseMove(p);
        w.MouseDown(p, MouseButton.Left);
        w.MouseUp(p, MouseButton.Left);
        w.MouseMove(new Point(4, 400));             // 캡처에 마우스 올린 모습이 안 남게
    }

    private static Button Button(Visual root, string text)
        => root.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == text);

    private static void Press(MainWindow w, Key key, bool release)
    {
        var physical = key switch { Key.Right => PhysicalKey.ArrowRight, Key.Space => PhysicalKey.Space, Key.F5 => PhysicalKey.F5, _ => PhysicalKey.Enter };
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
            Check(C("Text", "Bg") >= 7 && C("Text", "Surface") >= 7 && C("Secondary", "Bg") >= 4.5 && C("Muted", "Bg") >= 3 && C("Accent", "Bg") >= 3.5
                && C("Secondary", "Surface") >= 4.5 && C("DoneText", "Surface") >= 4.5 && C("HoldText", "Surface") >= 4.5,       // 고른 줄, 점수판 위 글자 (v3.11)
                $"{theme.Key} 글자 대비가 모자람 (dark={dark})");
        }
    }
}
