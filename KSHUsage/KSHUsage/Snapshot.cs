using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KshUsage.Services;
using KshUsage.Views;

namespace KshUsage;

// 점검 모드 (KSHUsage.exe --snapshot <폴더>): 가짜 claude.ai 로 화면을 하나씩 만들어 캡처하고
// 로그인(세션 키) -> 사용량 -> 높은 사용량·알림 기록 -> 인터넷 끊김 -> 로그인 만료 -> 설정·테마·다크 -> Client 테마 편지 -> 로그아웃 흐름을 돌려 봄.
// 진짜 claude.ai 는 CI 에 계정이 없어서 못 봄 (응답 읽기는 KSHUsage.Tests 가 예시 응답으로 확인).
// 실패하면 error.txt + 종료 코드 1, 성공하면 ok.txt + 종료 코드 0. 글자 잘림/창 밖 요소는 layout.txt
public static class Snapshot
{
    private static readonly StringBuilder Layout = new();
    private static readonly FakeSource Fake = new();
    private static DateTimeOffset _now = DateTimeOffset.Now;

    public static void UseFakes()
    {
        _now = DateTimeOffset.Now;
        MainWindow.Source = Fake;
        MainWindow.Now = () => _now;
    }

    // ---------- 가짜 claude.ai ----------
    private sealed class FakeSource : IUsageSource
    {
        public bool Available { get; set; } = true;
        public string Body { get; set; } = "{}";
        public Exception? Failure { get; set; }
        public int UsageCalls { get; private set; }
        public bool LoginResult { get; set; }
        public int LoginCalls { get; private set; }
        public List<string> Keys { get; } = new();
        public bool SignedOut { get; private set; }

        public Task<IReadOnlyList<Organization>> OrganizationsAsync(CancellationToken ct)
            => Task.FromResult(UsageParser.ParseOrganizations("""
                [
                  { "uuid": "team-1", "name": "Acme Studio", "capabilities": ["chat", "claude_pro"], "raven_type": "team" },
                  { "uuid": "me-1", "name": "세훈", "capabilities": ["chat", "claude_max"] },
                  { "uuid": "api-1", "name": "API", "capabilities": ["api"] }
                ]
                """));

        public async Task<(UsageSnapshot Snapshot, string Body)> UsageAsync(string organizationId, CancellationToken ct)
        {
            UsageCalls++;
            await Task.Delay(30, ct);
            if (Failure != null) throw Failure;
            return (UsageParser.ParseUsage(Body), Body);
        }

        public Task<bool> LoginAsync(Window? owner)
        {
            LoginCalls++;
            return Task.FromResult(LoginResult);
        }

        public Task UseSessionKeyAsync(string key)
        {
            Keys.Add(key);
            return Task.CompletedTask;
        }

        public Task SignOutAsync()
        {
            SignedOut = true;
            return Task.CompletedTask;
        }
    }

    // 사용량 응답 (claude.ai 모양 그대로). 시각은 지금 기준 몇 분 뒤
    private static string Usage(double session, double? sessionMinutesLeft, double week, double weekHoursLeft,
        double? fable = null, double? opus = null, (long Used, long Limit)? extra = null)
    {
        string At(double minutes) => _now.AddMinutes(minutes).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fff+00:00", CultureInfo.InvariantCulture);
        var limits = new List<object>();
        if (fable is double f) limits.Add(new { kind = "weekly_scoped", percent = f, resets_at = At(weekHoursLeft * 60), scope = new { model = new { display_name = "Fable" } } });
        var body = new Dictionary<string, object?>
        {
            ["five_hour"] = new { utilization = session, resets_at = sessionMinutesLeft is double m ? At(m) : null },
            ["seven_day"] = new { utilization = week, resets_at = At(weekHoursLeft * 60) },
            ["seven_day_opus"] = opus is double o ? new { utilization = o, resets_at = At(weekHoursLeft * 60) } : null,
            ["seven_day_fable"] = null,
            ["extra_usage"] = extra is { } e
                ? new { is_enabled = true, monthly_limit = (long?)e.Limit, used_credits = (long?)e.Used, utilization = (double?)null, currency = "USD" }
                : new { is_enabled = false, monthly_limit = (long?)null, used_credits = (long?)null, utilization = (double?)null, currency = "USD" },
            ["limits"] = limits,
        };
        return JsonSerializer.Serialize(body);
    }

    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            File.WriteAllText(Path.Combine(dir, "version.txt"), AppInfo.OneLine);
            CheckThemes();
            CheckTooltip();
            CheckRefreshSettings();
            CheckTrayBadges(dir);
            var s = UsageSettings.Current;
            await Settle();

            // ---------- 1) 처음: 로그인 화면 ----------
            Expect(w.Showing == MainWindow.Screen.Login, "처음 켜면 로그인 화면이어야 함");
            Save(w, dir, "01-login.png");

            // 로그인 창을 닫으면 그대로
            Fake.LoginResult = false;
            await w.LoginForTest();
            Expect(Fake.LoginCalls == 1 && w.Showing == MainWindow.Screen.Login && s.OrganizationId == null, "로그인 창을 닫았는데 화면이 바뀜");

            // 세션 키가 너무 짧으면 안내
            w.ShowKeyRowForTest();
            w.SetKeyForTest("abc");
            await w.ConnectWithKeyForTest();
            Expect(w.LoginStatusForTest.Contains("세션 키"), "짧은 세션 키 안내가 없음: " + w.LoginStatusForTest);
            Expect(Fake.Keys.Count == 0, "짧은 키를 그대로 씀");
            await Settle();
            Save(w, dir, "01b-login-key.png");

            // ---------- 2) 세션 키로 연결 -> 사용량 (사용자 화면과 같은 값) ----------
            Fake.Body = Usage(17, 224, 69, 11 + 4 / 60.0, fable: 77);
            w.SetKeyForTest("sk-ant-sid01-" + new string('x', 40));
            await w.ConnectWithKeyForTest();
            await Settle();
            Expect(Fake.Keys.Count == 1, "세션 키를 안 넘김");
            Expect(w.Showing == MainWindow.Screen.Usage, "연결 뒤 사용량 화면이 아님 (" + w.LoginStatusForTest + ")");
            Expect(s.OrganizationId == "me-1", $"기본 조직은 개인 Max 여야 함 (지금 {s.OrganizationId})");
            Expect(s.Organizations.Count == 2, "API 전용 조직까지 저장함");
            Expect(w.RowsForTest.Keys.SequenceEqual(new[] { "five_hour", "seven_day", "seven_day_fable" }), "줄 순서가 다름: " + string.Join(",", w.RowsForTest.Keys));
            Expect(w.RowsForTest["five_hour"].PercentText == "17%" && w.RowsForTest["seven_day_fable"].PercentText == "77%", "퍼센트 글자가 다름");
            Expect(w.RowsForTest["five_hour"].SubText.EndsWith("3시간 44분 남음"), "세션 남은 시간: " + w.RowsForTest["five_hour"].SubText);
            Expect(w.RowsForTest["seven_day_fable"].Level == UsageLevel.Warn, "77% 는 노랑이어야 함");
            // 이번 주 69% · Fable 77% 라도 이 속도면 초기화 전에 100% 안 됨 -> claude.ai 처럼 "순조로움" (3.1.2, 원래 "여유 있음")
            // 3.2: 기본 캐릭터 레나 말투 (모든 캐릭터의 순조로움 설명은 "{날} 초기화까지 ..." 로 시작)
            Expect(KshVoice.Enabled && KshVoice.Character == "rena", $"말투 기본값이 다름 ({KshVoice.Character}, {KshVoice.Enabled})");
            Expect(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / ") && w.SummaryForTest.Contains("초기화까지"), "요약: " + w.SummaryForTest);
            Expect(w.UpdatedForTest == "방금 업데이트", "머리 오른쪽: " + w.UpdatedForTest);
            Expect(w.FooterForTest == "", "잘 읽었는데 아래 줄이 보임: " + w.FooterForTest);
            Expect(w.VersionForTest == AppInfo.Version, "머리 버전: " + w.VersionForTest);
            Expect(UsageSettings.LoadLastUsage("me-1") is { } cached && cached.Snapshot.Limits.Count == 3, "마지막 사용량을 저장 안 함");
            Save(w, dir, "02-usage.png");

            // 캐릭터 말투 끄면 3.1 글자 그대로
            w.SetVoice(false);
            await Settle();
            Expect(!KshVoice.Enabled && w.SummaryForTest.StartsWith("순조로움 / ") && w.SummaryForTest.EndsWith("초기화까지 여유 있게 쓸 수 있을 것 같음"), "말투 끔 요약: " + w.SummaryForTest);
            Expect(!UsageSettings.Current.Voice, "말투 끔이 저장 안 됨");
            Save(w, dir, "02c-voice-off.png");
            w.SetVoice(true);
            await Settle();
            Expect(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / "), "말투를 다시 켰는데 글자가 그대로: " + w.SummaryForTest);

            // 사용자 캡처와 같은 값 (2026-12-17): 세션 2%, 이번 주 82%, Fable 94%, 주 초기화 6시간 49분 전
            // claude.ai 는 "순조롭습니다" -> 우리도 순조로움 (원래 "이번 주 사용량 주의 / 지금 속도면 초기화 때 약 85%")
            Fake.Body = Usage(2, 269, 82, 6 + 49 / 60.0, fable: 94);
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / "), "높아도 이 속도면 괜찮은데 요약: " + w.SummaryForTest);
            Expect(w.RowsForTest["seven_day"].Level == UsageLevel.Warn && w.RowsForTest["seven_day_fable"].Level == UsageLevel.Danger, "막대 색은 그대로 노랑/빨강이어야 함");
            Save(w, dir, "02b-usage-on-pace.png");

            // ---------- 3) 많이 쓴 날: 노랑/빨강 + 모델 둘 + 추가 사용량 + 알림 기록 ----------
            Fake.Body = Usage(92, 48, 81, 50, fable: 100, opus: 41, extra: (1230, 5000));
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.RowsForTest["five_hour"].Level == UsageLevel.Danger && w.RowsForTest["seven_day"].Level == UsageLevel.Warn, "단계 색이 다름");
            Expect(w.RowsForTest.ContainsKey("extra_usage") && w.RowsForTest["extra_usage"].SubText.StartsWith("$12.30 / $50.00"), "추가 사용량 줄이 다름");
            Expect(w.SummaryForTest.StartsWith(KshVoice.Say("usage.maxed.title", "Fable") + " / "), "요약: " + w.SummaryForTest);
            Expect(s.Alerted.TryGetValue("five_hour", out var a) && a.EndsWith("|2"), "세션 90% 알림 기록이 없음");
            Expect(s.Alerted.TryGetValue("seven_day", out var b) && b.EndsWith("|1"), "이번 주 75% 알림 기록이 없음");
            Save(w, dir, "03-usage-high.png");

            // 같은 값으로 다시 읽어도 알림 기록은 그대로 (두 번 안 알림)
            var before = string.Join(";", s.Alerted.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
            await w.RefreshAsync(userAsked: true);
            Expect(before == string.Join(";", s.Alerted.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)), "같은 값인데 알림 기록이 바뀜");

            // ---------- 4) 인터넷 끊김: 지난 값 그대로 + 아래 줄에 이유 ----------
            Fake.Failure = new UsageFetchException(FetchErrorKind.Network, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Usage && w.RowsForTest.ContainsKey("five_hour"), "인터넷이 끊겼다고 값을 지움");
            Expect(w.FooterForTest == KshVoice.Say("usage.err.network"), "아래 줄: " + w.FooterForTest);
            Save(w, dir, "04-usage-offline.png");
            Fake.Failure = null;

            // ---------- 5) 새 버전 알약 ----------
            w.ShowUpdate("9.9.9");
            await Settle();
            Expect(w.UpdatePillShownForTest, "업데이트 알약이 안 보임");
            Expect(w.VersionForTest == "", "알약이 있는데 버전 글자도 보임");
            Save(w, dir, "05-update-pill.png");
            w.ShowUpdate(null);

            // ---------- 6) 설정 (조직 둘) ----------
            // 화면 아래쪽에 둔 창: 설정이 길어 잠깐 올라가도, 돌아오면 원래 자리 (사용자 "설정 갔다 오면 창이 위로 확 올라감")
            var area = SystemParameters.WorkArea;
            double homeLeft = w.Left, homeTop = w.Top;
            double lowTop = Math.Round(area.Bottom - 4 - w.ActualHeight + 16 - 10);
            w.MoveForTest(homeLeft, lowTop);
            await Settle();

            w.ShowScreen(MainWindow.Screen.Settings);
            await Settle();
            Expect(!w.SettingsForTest.OnThemePage && w.TitleForTest == "설정", "설정이 첫 화면부터 안 열림");
            Expect(w.SettingsForTest.ThemeRowForTest == "레나 / 쓰르라미 울 적에", "설정 테마 줄: " + w.SettingsForTest.ThemeRowForTest);
            Expect(w.SettingsForTest.ThemeSelectedForTest("rena"), "설정에서 기본 테마 레나가 선택돼 있지 않음");
            Expect(w.SettingsForTest.VoiceDetailForTest == $"“{KshVoice.Sample("rena")}”", "설정 말투 줄: " + w.SettingsForTest.VoiceDetailForTest);
            Expect(w.Top + w.ActualHeight - 16 <= area.Bottom - 3, $"설정이 화면 아래로 넘침 (top {w.Top:0}, 높이 {w.ActualHeight:0}, 작업 영역 아래 {area.Bottom:0})");
            Layout.AppendLine($"[position] usage top {lowTop:0} -> settings top {w.Top:0} (height {w.ActualHeight:0}, work area bottom {area.Bottom:0})");
            Save(w, dir, "06-settings.png");

            // 테마 화면 (설정 안쪽 한 단계)
            w.SettingsForTest.ShowPage(themes: true);
            await Settle();
            Expect(w.SettingsForTest.OnThemePage && w.TitleForTest == "테마", "테마 화면이 안 열림");
            Save(w, dir, "06b-settings-themes.png");

            // 테마 고르기 -> 저장 (테마 화면에 그대로 있음)
            w.SetTheme("nina", false);
            await Settle();
            Expect(s.Theme == "nina" && w.SettingsForTest.ThemeSelectedForTest("nina"), "테마를 골랐는데 저장/표시가 안 됨");
            Expect(w.SettingsForTest.OnThemePage, "테마를 고르니 테마 화면이 닫힘");
            w.SetTheme("rena", false);

            // 뒤로: 테마 -> 설정 -> 사용량, 창은 원래 자리로
            w.GoBackForTest();
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Settings && !w.SettingsForTest.OnThemePage && w.TitleForTest == "설정", "테마 화면에서 뒤로 가면 설정이어야 함");
            Expect(w.SettingsForTest.ThemeRowForTest.StartsWith("레나"), "테마 줄이 지금 테마를 안 따라감: " + w.SettingsForTest.ThemeRowForTest);
            w.GoBackForTest();
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Usage, "설정에서 뒤로 가면 사용량 화면이어야 함");
            Expect(Math.Abs(w.Top - lowTop) < 1 && Math.Abs(w.HomeTopForTest - lowTop) < 1, $"설정 갔다 왔더니 창 위치가 바뀜 ({lowTop:0} -> {w.Top:0})");
            w.MoveForTest(homeLeft, homeTop);
            await Settle();

            // 설정을 다시 열면 테마 화면이 아니라 첫 화면부터
            w.ShowScreen(MainWindow.Screen.Settings);
            w.SettingsForTest.ShowPage(themes: true);
            w.ShowScreen(MainWindow.Screen.Usage);
            w.ShowScreen(MainWindow.Screen.Settings);
            Expect(!w.SettingsForTest.OnThemePage, "설정을 다시 열었는데 테마 화면이 남아 있음");
            w.ShowScreen(MainWindow.Screen.Usage);

            // ---------- 7) 다크 ----------
            w.ShowScreen(MainWindow.Screen.Usage);
            w.SetTheme("rena", true);
            await Settle();
            Expect(s.DarkMode && ThemeManager.IsDark, "다크 모드 저장 안 됨");
            Save(w, dir, "07-dark.png");
            w.ShowScreen(MainWindow.Screen.Settings);
            await Settle();
            Save(w, dir, "07b-settings-dark.png");
            w.ShowScreen(MainWindow.Screen.Usage);

            // ---------- 8) 캐릭터 10명 (사용자 화면 값) ----------
            Fake.Body = Usage(17, 224, 69, 11 + 4 / 60.0, fable: 77);
            await w.RefreshAsync(userAsked: true);
            foreach (var theme in ThemePalette.All)
            {
                w.SetTheme(theme.Key, false);
                await Task.Delay(120);
                Save(w, dir, $"08-theme-{theme.Key}.png");
            }

            // ---------- 8b) 캐릭터 말투: 많이 쓴 날(Fable 다 씀) + 아래 오류 줄 (3.2) ----------
            Fake.Body = Usage(92, 48, 81, 50, fable: 100, opus: 41);
            await w.RefreshAsync(userAsked: true);
            Fake.Failure = new UsageFetchException(FetchErrorKind.RateLimited, "test");
            await w.RefreshAsync(userAsked: true);
            Fake.Failure = null;
            foreach (var theme in ThemePalette.All)
            {
                w.SetTheme(theme.Key, false);
                await Task.Delay(120);
                Expect(w.SummaryForTest.StartsWith(KshVoice.Line(theme.Key, "usage.maxed.title", "Fable")), $"{theme.Key} 말투 요약: " + w.SummaryForTest);
                Expect(w.FooterForTest == KshVoice.Line(theme.Key, "usage.err.rate"), $"{theme.Key} 말투 아래 줄: " + w.FooterForTest);
                Save(w, dir, $"08v-voice-{theme.Key}.png");
            }

            // ---------- 9) KSH Client 테마 편지 ----------
            ThemeRequest.Write(ThemeRequest.Usage, "satoko", true);
            Expect(ThemeRequest.Take(ThemeRequest.Usage) is { } letter && letter.Theme == "satoko", "편지를 못 읽음");
            ThemeRequest.Write(ThemeRequest.Usage, "satoko", true);
            if (ThemeRequest.Take(ThemeRequest.Usage) is { } l2) w.ApplyThemeLetter(l2);
            var saved = JsonDocument.Parse(File.ReadAllText(UsageSettings.FilePath)).RootElement;
            Expect(saved.GetProperty("Theme").GetString() == "satoko" && saved.GetProperty("DarkMode").GetBoolean(), "편지 테마가 settings.json 에 저장 안 됨 (Client 가 읽는 이름 Theme/DarkMode)");
            w.SetTheme("rena", false);

            // ---------- 10) 조직 바꾸기 ----------
            w.PickOrganization("team-1");
            await Settle();
            Expect(s.OrganizationId == "team-1" && w.Showing == MainWindow.Screen.Usage, "조직을 못 바꿈");

            // ---------- 11) 세션이 아직 시작 안 함 + 모델 없음 ----------
            Fake.Body = Usage(0, null, 3, 160);
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.RowsForTest["five_hour"].SubText == KshVoice.Say("usage.row.notStarted"), "시작 안 한 세션 글자: " + w.RowsForTest["five_hour"].SubText);
            Expect(!w.RowsForTest.ContainsKey("seven_day_fable"), "모델 줄이 남음");
            Save(w, dir, "09-usage-fresh.png");

            // ---------- 12) 로그인 만료 -> 로그인 화면 ----------
            Fake.Failure = new UsageFetchException(FetchErrorKind.SignedOut, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Login && w.LoginStatusForTest == KshVoice.Say("usage.login.expired"), "로그인 만료인데 로그인 화면이 아님: " + w.LoginStatusForTest);
            Save(w, dir, "10-signed-out.png");
            Fake.Failure = null;

            // 로그인 창에서 로그인 -> 다시 연결 (전에 고른 조직 그대로)
            Fake.LoginResult = true;
            Fake.Body = Usage(17, 224, 69, 11, fable: 77);
            await w.LoginForTest();
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Usage && s.OrganizationId == "team-1", "다시 로그인했는데 사용량 화면/조직이 다름");

            // ---------- 13) 로그아웃 ----------
            await w.SignOutAsync();
            await Settle();
            Expect(Fake.SignedOut && s.OrganizationId == null && w.Showing == MainWindow.Screen.Login, "로그아웃이 안 됨");
            Expect(UsageSettings.LoadLastUsage("team-1") == null, "로그아웃했는데 마지막 사용량이 남음");

            // ---------- 14) WebView2 없음 ----------
            Fake.Available = false;
            w.ShowScreen(MainWindow.Screen.Login);
            await Settle();
            Expect(w.LoginStatusForTest.Contains("WebView2"), "WebView2 없음 안내가 없음: " + w.LoginStatusForTest);
            Save(w, dir, "11-no-webview2.png");

            File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
            File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok");
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private static void Expect(bool ok, string failure)
    {
        if (!ok) throw new InvalidOperationException(failure);
    }

    private static void CheckThemes()
    {
        Expect(ThemePalette.All.Count == 10, "캐릭터 테마가 10개가 아님");
        foreach (var theme in ThemePalette.All)
            foreach (var res in new[] { "icon.ico", "head-48.png", "profile-144.png", "sd-384.png" })
                Expect(Application.GetResourceStream(ThemePalette.PackUri(theme, res)) != null, $"테마 {theme.Key}: {res} 그림 없음");
        Expect(ThemeManager.Current.Key == "rena", "기본 테마가 레나가 아님");
    }

    // 새로고침 간격: 30초/1분/5분/10분, 3.1.0 설정(RefreshMinutes)은 초로 옮김
    private static void CheckRefreshSettings()
    {
        Expect(UsageSettings.RefreshChoices.SequenceEqual(new[] { 30, 60, 300, 600 }), "새로고침 선택지가 다름");
        foreach (var (json, want) in new[] { ("""{"RefreshMinutes":1}""", 60), ("""{"RefreshMinutes":10}""", 600), ("{}", 300), ("""{"RefreshSeconds":30}""", 30), ("""{"RefreshSeconds":15}""", 300) })
        {
            var old = JsonSerializer.Deserialize<UsageSettings>(json)!;
            UsageSettings.Normalize(old);
            Expect(old.RefreshSeconds == want, $"설정 {json} -> 새로고침 {old.RefreshSeconds}초 (기대 {want})");
        }
        Expect(JsonSerializer.Deserialize<UsageSettings>("{}")!.TrayPercent, "% 아이콘 기본값이 꺼짐");
    }

    // 알림 영역 % 아이콘 (원본처럼 주간 파랑 / 세션 보라, 75% 노랑, 90% 빨강, 99% 부터 X)
    // 그림은 12-tray-badges.png: 작업 표시줄 어두운/밝은 바탕에 알림 영역 크기 16/20/24/32 로, 3배 확대(픽셀 그대로)
    private static void CheckTrayBadges(string dir)
    {
        Expect(TrayBadge.ColorFor(17, session: false) == TrayBadge.WeeklyColor && TrayBadge.ColorFor(17, session: true) == TrayBadge.SessionColor, "평소 색이 다름");
        Expect(TrayBadge.ColorFor(77, false) == TrayBadge.WarnColor && TrayBadge.ColorFor(92, true) == TrayBadge.DangerColor, "75/90% 색이 다름");
        Expect(TrayBadge.TextFor(68.5) == "69" && TrayBadge.TextFor(0.2) == "0" && TrayBadge.TextFor(140) == "100", "숫자 글자가 다름");
        Expect(TrayBadge.IsMaxed(99) && !TrayBadge.IsMaxed(98.9), "다 씀(X) 기준이 다름");

        var snap = UsageParser.ParseUsage("""{"five_hour":{"utilization":94,"resets_at":"2026-12-17T09:40:00+00:00"},"seven_day":{"utilization":82,"resets_at":"2026-12-17T17:00:00+00:00"}}""");
        Expect(snap.Weekly != null && snap.Session != null, "주간/세션 한도를 못 찾음");
        var tip = TrayHost.BadgeTooltip(snap.Weekly!, session: false);
        Expect(tip.StartsWith("이번 주 82%\n") && tip.Contains("초기화") && tip.EndsWith("남음"), "주간 아이콘 글자: " + tip);
        Expect(TrayHost.BadgeTooltip(snap.Session!, session: true).StartsWith("현재 세션 94%"), "세션 아이콘 글자");

        int[] sizes = { 16, 20, 24, 32 };
        (double Percent, bool Session)[] samples = { (82, false), (94, true), (17, false), (69, true), (77, false), (92, true), (100, false), (100, true) };
        foreach (var size in sizes)
            foreach (var (p, sess) in samples)
            {
                var bmp = TrayBadge.Render(p, sess, size);
                Expect(bmp.PixelWidth == size && bmp.PixelHeight == size, $"아이콘 크기 {bmp.PixelWidth} (기대 {size})");
                using var icon = TrayBadge.ToIcon(bmp);
                Expect(icon.Width == size && icon.Height == size, $"ICO 크기 {icon.Width} (기대 {size})");
            }

        // 그림: 한 줄 = [레나 얼굴][주간 82][세션 94]   [17][69][77][92][X][X]
        const int scale = 3, gap = 6;
        var rows = new List<(Color Bg, int Size)>();
        foreach (var bg in new[] { Color.FromRgb(0x20, 0x20, 0x20), Color.FromRgb(0xF3, 0xF3, 0xF3) })
            foreach (var size in sizes) rows.Add((bg, size));
        int width = sizes.Max(size => gap + (size + gap) * 3 + gap * 3 + (size + gap) * 6);
        int height = rows.Sum(r => r.Size + gap * 2);
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        using (var dc = group.Open())
        {
            int y = 0;
            foreach (var (bg, size) in rows)
            {
                int rowH = size + gap * 2;
                dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, y, width, rowH));
                int x = gap;
                void Put(BitmapSource img)
                {
                    dc.DrawImage(img, new Rect(x, y + gap, size, size));
                    x += size + gap;
                }
                Put(FaceIcon(size));
                Put(TrayBadge.Render(82, false, size));
                Put(TrayBadge.Render(94, true, size));
                x += gap * 3;
                foreach (var (p, sess) in samples.Skip(2)) Put(TrayBadge.Render(p, sess, size));
                y += rowH;
            }
        }
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawDrawing(group);
        }
        var final = new RenderTargetBitmap(width * scale, height * scale, 96, 96, PixelFormats.Pbgra32);
        final.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(final));
        using var fs = File.Create(Path.Combine(dir, "12-tray-badges.png"));
        encoder.Save(fs);
    }

    // 알림 영역 얼굴 아이콘과 같은 그림 (테마 icon.ico 에서 그 크기)
    private static BitmapSource FaceIcon(int size)
    {
        var info = Application.GetResourceStream(ThemeManager.IconUri(ThemeManager.Current))!;
        using var stream = info.Stream;
        var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - size)).First();
        if (frame.PixelWidth == size) return frame;
        var scaled = new TransformedBitmap(frame, new ScaleTransform((double)size / frame.PixelWidth, (double)size / frame.PixelHeight));
        scaled.Freeze();
        return scaled;
    }

    private static void CheckTooltip()
    {
        var snap = UsageParser.ParseUsage("""{"five_hour":{"utilization":17,"resets_at":null},"seven_day":{"utilization":69,"resets_at":null},"seven_day_opus":{"utilization":5,"resets_at":null}}""");
        var tip = TrayHost.TooltipFor(snap);
        Expect(tip == "KSH Usage\n세션 17% · 이번 주 69% · Opus 5%", "알림 영역 글자: " + tip);
    }

    public static void Fail(Exception ex)
    {
        try
        {
            if (App.SnapshotDir is { } dir)
            {
                File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString());
                File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
                if (Application.Current?.MainWindow is MainWindow w) SaveImage(w, dir, "zz-failed.png");
            }
        }
        catch { }
        Application.Current?.Shutdown(1);
    }

    private static Task Settle() => Task.Delay(350);

    private static void Save(MainWindow w, string dir, string name)
    {
        w.UpdateLayout();
        CheckLayout(w, Path.GetFileNameWithoutExtension(name));
        SaveImage(w, dir, name);
    }

    private static void CheckLayout(MainWindow w, string screen)
    {
        if (w.Content is not FrameworkElement root) return;
        root.UpdateLayout();
        var seen = new HashSet<string>();
        void Issue(string text) { if (seen.Add(text)) Layout.AppendLine($"[{screen}] {text}"); }

        Layout.AppendLine($"[{screen}] size window {w.ActualWidth:0}x{w.ActualHeight:0}");
        foreach (var el in Descendants(root))
        {
            if (!el.IsVisible || el.ActualWidth <= 0 || el.Opacity == 0) continue;
            if (el is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap)
            {
                double need = TextWidth(tb);
                double have = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
                if (need > have + 1) Issue($"text {(tb.TextTrimming == TextTrimming.None ? "cut" : "trimmed")}: \"{Short(tb.Text)}\" needs {need:0.0}px, has {have:0.0}px");
            }
            if (el is Image && el.Opacity < 0.5) continue;   // 뒤 옅은 그림은 카드 밖으로 잘려도 됨
            var r = el.TransformToAncestor(root).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            if (r.Left < -1 || r.Top < -1 || r.Right > root.ActualWidth + 1 || r.Bottom > root.ActualHeight + 1)
                Issue($"outside window: {el.GetType().Name} {el.Name} {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement fe)
            {
                if (fe.Visibility != Visibility.Visible) continue;
                yield return fe;
            }
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static double TextWidth(TextBlock tb)
    {
        double dip = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
        double Measure(string text, double size, FontWeight weight, FontFamily family, FontStyle style)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, tb.FlowDirection,
                new Typeface(family, style, weight, tb.FontStretch), size, Brushes.Black, null,
                TextOptions.GetTextFormattingMode(tb), dip);
            return ft.WidthIncludingTrailingWhitespace;
        }
        if (tb.Inlines.Count > 0 && tb.Inlines.All(i => i is Run))
            return tb.Inlines.Cast<Run>().Sum(r => Measure(r.Text, r.FontSize, r.FontWeight, r.FontFamily, r.FontStyle));
        return Measure(tb.Text, tb.FontSize, tb.FontWeight, tb.FontFamily, tb.FontStyle);
    }

    private static string Short(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 30 ? text[..30] + "…" : text;
    }

    // 2배 크기 PNG. 위젯은 투명 창이라 바탕화면 비슷한 색을 깔고 찍음 (그림자까지 보이게)
    private static void SaveImage(MainWindow w, string dir, string name)
    {
        if (w.Content is not FrameworkElement root) return;
        // root(그림자 자리 Margin 16)는 여백만큼 밀려서 그려짐 -> 여백까지 넣어야 오른쪽·아래가 안 잘림 (원래 root.ActualWidth 만 써서 32px 잘렸음)
        double width = root.ActualWidth + root.Margin.Left + root.Margin.Right, height = root.ActualHeight + root.Margin.Top + root.Margin.Bottom;
        if (width <= 0 || height <= 0) return;
        int pw = (int)Math.Ceiling(width * 2), ph = (int)Math.Ceiling(height * 2);
        var shot = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        shot.Render(root);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var desk = ThemeManager.IsDark ? Color.FromRgb(0x2A, 0x2B, 0x2E) : Color.FromRgb(0xE8, 0xE6, 0xE3);
            dc.DrawRectangle(new SolidColorBrush(desk), null, new Rect(0, 0, width, height));
            dc.DrawImage(shot, new Rect(0, 0, width, height));
        }
        var final = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        final.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(final));
        using var fs = File.Create(Path.Combine(dir, name));
        encoder.Save(fs);
    }
}
