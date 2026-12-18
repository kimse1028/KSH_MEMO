using Avalonia.VisualTree;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KshUsage.Services;
using KshUsage.Views;
using static Ksh.Ui.SnapshotKit;

namespace KshUsage;

// 점검 모드 (KSHUsage --snapshot <폴더>): 가짜 claude.ai 로 화면을 하나씩 만들어 캡처하고 (WPF 판 Snapshot.cs 와 같은 순서·같은 점검)
// 로그인(세션 키) -> 사용량 -> 높은 사용량·알림 기록 -> 인터넷 끊김 -> 로그인 만료 -> 설정·테마·다크 -> Client 테마 편지 -> 로그아웃 흐름을 돌려 봄.
// 진짜 claude.ai 는 CI 에 계정이 없어서 못 봄 (응답 읽기는 KSHUsage.Tests 가 예시 응답으로 확인).
// --mac 이면 Mac 모양 (⌘R, "메뉴 막대")
public static class Snapshot
{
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

    public static async Task RunAsync(MainWindow w)
    {
        try
        {
            File.WriteAllText(Path.Combine(Dir, "version.txt"), AppInfo.OneLine);
            CheckThemes();
            CheckTooltip();
            CheckRefreshSettings();
            CheckSecrets();
            CheckTrayBadges();
            var s = UsageSettings.Current;
            await Settle();

            // ---------- 1) 처음: 로그인 화면 ----------
            Check(w.Showing == MainWindow.Screen.Login, "처음 켜면 로그인 화면이어야 함");
            Save(w, "01-login.png");

            Fake.LoginResult = false;
            await w.LoginForTest();
            Check(Fake.LoginCalls == 1 && w.Showing == MainWindow.Screen.Login && s.OrganizationId == null, "로그인 창을 닫았는데 화면이 바뀜");

            w.ShowKeyRowForTest();
            w.SetKeyForTest("abc");
            await w.ConnectWithKeyForTest();
            Check(w.LoginStatusForTest.Contains("세션 키"), "짧은 세션 키 안내가 없음: " + w.LoginStatusForTest);
            Check(Fake.Keys.Count == 0, "짧은 키를 그대로 씀");
            await Settle();
            Save(w, "01b-login-key.png");

            // ---------- 2) 세션 키로 연결 -> 사용량 ----------
            Fake.Body = Usage(17, 224, 69, 11 + 4 / 60.0, fable: 77);
            w.SetKeyForTest("sk-ant-sid01-" + new string('x', 40));
            await w.ConnectWithKeyForTest();
            await Settle();
            Check(Fake.Keys.Count == 1, "세션 키를 안 넘김");
            Check(w.Showing == MainWindow.Screen.Usage, "연결 뒤 사용량 화면이 아님 (" + w.LoginStatusForTest + ")");
            Check(s.OrganizationId == "me-1", $"기본 조직은 개인 Max 여야 함 (지금 {s.OrganizationId})");
            Check(s.Organizations.Count == 2, "API 전용 조직까지 저장함");
            Check(w.RowsForTest.Keys.SequenceEqual(new[] { "five_hour", "seven_day", "seven_day_fable" }), "줄 순서가 다름: " + string.Join(",", w.RowsForTest.Keys));
            Check(w.RowsForTest["five_hour"].PercentText == "17%" && w.RowsForTest["seven_day_fable"].PercentText == "77%", "퍼센트 글자가 다름");
            Check(w.RowsForTest["five_hour"].SubText.EndsWith("3시간 44분 남음"), "세션 남은 시간: " + w.RowsForTest["five_hour"].SubText);
            Check(w.RowsForTest["seven_day_fable"].Level == UsageLevel.Warn, "77% 는 노랑이어야 함");
            Check(KshVoice.Enabled && KshVoice.Character == "rena", $"말투 기본값이 다름 ({KshVoice.Character}, {KshVoice.Enabled})");
            Check(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / ") && w.SummaryForTest.Contains("초기화까지"), "요약: " + w.SummaryForTest);
            Check(w.UpdatedForTest == "방금 업데이트", "머리 오른쪽: " + w.UpdatedForTest);
            Check(w.FooterForTest == "", "잘 읽었는데 아래 줄이 보임: " + w.FooterForTest);
            Check(w.VersionForTest == AppInfo.Version, "머리 버전: " + w.VersionForTest);
            Check(!w.SpinningForTest, "다 읽었는데 새로고침 아이콘이 계속 돎");
            Check(UsageSettings.LoadLastUsage("me-1") is { } cached && cached.Snapshot.Limits.Count == 3, "마지막 사용량을 저장 안 함");
            Save(w, "02-usage.png");

            w.SetVoice(false);
            await Settle();
            Check(!KshVoice.Enabled && w.SummaryForTest.StartsWith("순조로움 / ") && w.SummaryForTest.EndsWith("초기화까지 여유 있게 쓸 수 있을 것 같음"), "말투 끔 요약: " + w.SummaryForTest);
            Check(!UsageSettings.Current.Voice, "말투 끔이 저장 안 됨");
            Save(w, "02c-voice-off.png");
            w.SetVoice(true);
            await Settle();
            Check(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / "), "말투를 다시 켰는데 글자가 그대로: " + w.SummaryForTest);

            // 높아도 이 속도면 괜찮으면 순조로움 (claude.ai 와 같은 판단)
            Fake.Body = Usage(2, 269, 82, 6 + 49 / 60.0, fable: 94);
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.SummaryForTest.StartsWith(KshVoice.Say("usage.ok.title") + " / "), "높아도 이 속도면 괜찮은데 요약: " + w.SummaryForTest);
            Check(w.RowsForTest["seven_day"].Level == UsageLevel.Warn && w.RowsForTest["seven_day_fable"].Level == UsageLevel.Danger, "막대 색은 그대로 노랑/빨강이어야 함");
            Save(w, "02b-usage-on-pace.png");

            // ---------- 3) 많이 쓴 날 ----------
            Fake.Body = Usage(92, 48, 81, 50, fable: 100, opus: 41, extra: (1230, 5000));
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.RowsForTest["five_hour"].Level == UsageLevel.Danger && w.RowsForTest["seven_day"].Level == UsageLevel.Warn, "단계 색이 다름");
            Check(w.RowsForTest.ContainsKey("extra_usage") && w.RowsForTest["extra_usage"].SubText.StartsWith("$12.30 / $50.00"), "추가 사용량 줄이 다름");
            Check(w.SummaryForTest.StartsWith(KshVoice.Say("usage.maxed.title", "Fable") + " / "), "요약: " + w.SummaryForTest);
            Check(s.Alerted.TryGetValue("five_hour", out var a) && a.EndsWith("|2"), "세션 90% 알림 기록이 없음");
            Check(s.Alerted.TryGetValue("seven_day", out var b) && b.EndsWith("|1"), "이번 주 75% 알림 기록이 없음");
            Save(w, "03-usage-high.png");

            var before = string.Join(";", s.Alerted.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
            await w.RefreshAsync(userAsked: true);
            Check(before == string.Join(";", s.Alerted.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)), "같은 값인데 알림 기록이 바뀜");

            // ---------- 4) 인터넷 끊김 ----------
            Fake.Failure = new UsageFetchException(FetchErrorKind.Network, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.Showing == MainWindow.Screen.Usage && w.RowsForTest.ContainsKey("five_hour"), "인터넷이 끊겼다고 값을 지움");
            Check(w.FooterForTest == KshVoice.Say("usage.err.network"), "아래 줄: " + w.FooterForTest);
            Save(w, "04-usage-offline.png");
            Fake.Failure = null;

            // Cloudflare 에 막힘: 아래 줄 [로그인 창]
            Fake.Failure = new UsageFetchException(FetchErrorKind.Blocked, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.FooterForTest == KshVoice.Say("usage.err.blocked"), "막힘 아래 줄: " + w.FooterForTest);
            Save(w, "04b-usage-blocked.png");
            Fake.Failure = null;
            await w.RefreshAsync(userAsked: true);

            // ---------- 5) 새 버전 알약 ----------
            w.ShowUpdate("9.9.9");
            await Settle();
            Check(w.UpdatePillShownForTest, "업데이트 알약이 안 보임");
            Check(w.VersionForTest == "", "알약이 있는데 버전 글자도 보임");
            Save(w, "05-update-pill.png");
            w.ShowUpdate(null);

            // ---------- 6) 설정 (조직 둘) ----------
            // 화면 아래쪽에 둔 창: 설정이 길어 잠깐 올라가도, 돌아오면 원래 자리
            var area = KshUi.WorkArea(w);
            double k = w.DesktopScaling > 0 ? w.DesktopScaling : 1;
            int homeLeft = w.Position.X, homeTop = w.Position.Y;
            int lowTop = area.Bottom - (int)(4 * k) - (int)(w.Bounds.Height * k) + (int)(16 * k) - (int)(10 * k);
            w.MoveForTest(homeLeft, lowTop);
            await Settle();

            w.ShowScreen(MainWindow.Screen.Settings);
            await Settle();
            w.KeepOnScreenForTest();
            Check(!w.SettingsForTest.OnThemePage && w.TitleForTest == "설정", "설정이 첫 화면부터 안 열림");
            Check(w.SettingsForTest.ThemeRowForTest == "레나 / 쓰르라미 울 적에", "설정 테마 줄: " + w.SettingsForTest.ThemeRowForTest);
            Check(w.SettingsForTest.ThemeSelectedForTest("rena"), "설정에서 기본 테마 레나가 선택돼 있지 않음");
            Check(w.SettingsForTest.VoiceDetailForTest == $"“{KshVoice.Sample("rena")}”", "설정 말투 줄: " + w.SettingsForTest.VoiceDetailForTest);
            int bottom = w.Position.Y + (int)(w.Bounds.Height * k) - (int)(16 * k);
            Check(bottom <= area.Bottom - (int)(3 * k), $"설정이 화면 아래로 넘침 (top {w.Position.Y}, 높이 {w.Bounds.Height:0}, 작업 영역 아래 {area.Bottom})");
            Note("position", $"usage top {lowTop} -> settings top {w.Position.Y} (height {w.Bounds.Height:0}, work area bottom {area.Bottom})");
            Save(w, "06-settings.png");

            w.SettingsForTest.ShowPage(themes: true);
            await Settle();
            Check(w.SettingsForTest.OnThemePage && w.TitleForTest == "테마", "테마 화면이 안 열림");
            Save(w, "06b-settings-themes.png");

            w.SetTheme("nina", false);
            await Settle();
            Check(s.Theme == "nina" && w.SettingsForTest.ThemeSelectedForTest("nina"), "테마를 골랐는데 저장/표시가 안 됨");
            Check(w.SettingsForTest.OnThemePage, "테마를 고르니 테마 화면이 닫힘");
            w.SetTheme("rena", false);

            w.GoBackForTest();
            await Settle();
            Check(w.Showing == MainWindow.Screen.Settings && !w.SettingsForTest.OnThemePage && w.TitleForTest == "설정", "테마 화면에서 뒤로 가면 설정이어야 함");
            Check(w.SettingsForTest.ThemeRowForTest.StartsWith("레나"), "테마 줄이 지금 테마를 안 따라감: " + w.SettingsForTest.ThemeRowForTest);
            w.GoBackForTest();
            await Settle();
            w.KeepOnScreenForTest();
            Check(w.Showing == MainWindow.Screen.Usage, "설정에서 뒤로 가면 사용량 화면이어야 함");
            Check(Math.Abs(w.Position.Y - lowTop) <= 1 && Math.Abs(w.HomeTopForTest - lowTop) <= 1, $"설정 갔다 왔더니 창 위치가 바뀜 ({lowTop} -> {w.Position.Y})");
            w.MoveForTest(homeLeft, homeTop);
            await Settle();

            w.ShowScreen(MainWindow.Screen.Settings);
            w.SettingsForTest.ShowPage(themes: true);
            w.ShowScreen(MainWindow.Screen.Usage);
            w.ShowScreen(MainWindow.Screen.Settings);
            Check(!w.SettingsForTest.OnThemePage, "설정을 다시 열었는데 테마 화면이 남아 있음");

            // 다크 모드 스위치를 직접 눌러 봄 (스위치 -> 저장)
            w.SettingsForTest.ToggleDarkForTest();
            await Settle();
            Check(s.DarkMode && ThemeManager.IsDark, "다크 모드 스위치가 안 먹음");
            Save(w, "07b-settings-dark.png");
            w.ShowScreen(MainWindow.Screen.Usage);
            await Settle();
            Save(w, "07-dark.png");

            // ---------- 8) 캐릭터 10명 ----------
            Fake.Body = Usage(17, 224, 69, 11 + 4 / 60.0, fable: 77);
            await w.RefreshAsync(userAsked: true);
            foreach (var theme in ThemePalette.All)
            {
                w.SetTheme(theme.Key, false);
                await Settle(8);
                Save(w, $"08-theme-{theme.Key}.png");
            }

            // ---------- 8b) 캐릭터 말투: 많이 쓴 날 + 아래 오류 줄 ----------
            Fake.Body = Usage(92, 48, 81, 50, fable: 100, opus: 41);
            await w.RefreshAsync(userAsked: true);
            Fake.Failure = new UsageFetchException(FetchErrorKind.RateLimited, "test");
            await w.RefreshAsync(userAsked: true);
            Fake.Failure = null;
            foreach (var theme in ThemePalette.All)
            {
                w.SetTheme(theme.Key, false);
                await Settle(8);
                Check(w.SummaryForTest.StartsWith(KshVoice.Line(theme.Key, "usage.maxed.title", "Fable")), $"{theme.Key} 말투 요약: " + w.SummaryForTest);
                Check(w.FooterForTest == KshVoice.Line(theme.Key, "usage.err.rate"), $"{theme.Key} 말투 아래 줄: " + w.FooterForTest);
                Save(w, $"08v-voice-{theme.Key}.png");
            }

            // ---------- 9) KSH Client 테마 편지 ----------
            ThemeRequest.Write(ThemeRequest.Usage, "satoko", true);
            Check(ThemeRequest.Take(ThemeRequest.Usage) is { } letter && letter.Theme == "satoko", "편지를 못 읽음");
            ThemeRequest.Write(ThemeRequest.Usage, "satoko", true);
            if (ThemeRequest.Take(ThemeRequest.Usage) is { } l2) w.ApplyThemeLetter(l2);
            var saved = JsonDocument.Parse(File.ReadAllText(UsageSettings.FilePath)).RootElement;
            Check(saved.GetProperty("Theme").GetString() == "satoko" && saved.GetProperty("DarkMode").GetBoolean(), "편지 테마가 settings.json 에 저장 안 됨 (Client 가 읽는 이름 Theme/DarkMode)");
            w.SetTheme("rena", false);

            // ---------- 10) 조직 바꾸기 ----------
            w.PickOrganization("team-1");
            await Settle();
            Check(s.OrganizationId == "team-1" && w.Showing == MainWindow.Screen.Usage, "조직을 못 바꿈");

            // ---------- 11) 세션이 아직 시작 안 함 + 모델 없음 ----------
            Fake.Body = Usage(0, null, 3, 160);
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.RowsForTest["five_hour"].SubText == KshVoice.Say("usage.row.notStarted"), "시작 안 한 세션 글자: " + w.RowsForTest["five_hour"].SubText);
            Check(!w.RowsForTest.ContainsKey("seven_day_fable"), "모델 줄이 남음");
            Save(w, "09-usage-fresh.png");

            // ---------- 12) 로그인 만료 -> 로그인 화면 ----------
            Fake.Failure = new UsageFetchException(FetchErrorKind.SignedOut, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Check(w.Showing == MainWindow.Screen.Login && w.LoginStatusForTest == KshVoice.Say("usage.login.expired"), "로그인 만료인데 로그인 화면이 아님: " + w.LoginStatusForTest);
            Save(w, "10-signed-out.png");
            Fake.Failure = null;

            Fake.LoginResult = true;
            Fake.Body = Usage(17, 224, 69, 11, fable: 77);
            await w.LoginForTest();
            await Settle();
            Check(w.Showing == MainWindow.Screen.Usage && s.OrganizationId == "team-1", "다시 로그인했는데 사용량 화면/조직이 다름");

            // ---------- 13) 로그아웃 ----------
            await w.SignOutAsync();
            await Settle();
            Check(Fake.SignedOut && s.OrganizationId == null && w.Showing == MainWindow.Screen.Login, "로그아웃이 안 됨");
            Check(UsageSettings.LoadLastUsage("team-1") == null, "로그아웃했는데 마지막 사용량이 남음");

            Done(AppInfo.OneLine, Platform.IsMac ? "mac" : "default");
        }
        catch (Exception ex)
        {
            try { if (App.Window is { } win) Save(win, "zz-failed.png"); } catch { }
            Fail(ex);
        }
    }

    private static void CheckThemes()
    {
        Check(ThemePalette.All.Count == 10, "캐릭터 테마가 10개가 아님");
        foreach (var theme in ThemePalette.All)
            foreach (var res in new[] { "icon.ico", "head-48.png", "profile-144.png", "sd-384.png" })
                Check(AssetLoader.Exists(ThemePalette.PackUri(theme, res)), $"테마 {theme.Key}: {res} 그림 없음");
        Check(ThemeManager.Current.Key == "rena", "기본 테마가 레나가 아님");
        // 아이콘 글꼴이 실제로 실려 있는지 (없으면 버튼이 네모로 보임)
        Check(AssetLoader.Exists(new Uri("avares://KSHUsage/Assets/Fonts/KshIcons.ttf")), "아이콘 글꼴(KshIcons.ttf)이 없음");
        CheckIconFont();
    }

    private static void CheckRefreshSettings()
    {
        Check(UsageSettings.RefreshChoices.SequenceEqual(new[] { 30, 60, 300, 600 }), "새로고침 선택지가 다름");
        foreach (var (json, want) in new[] { ("""{"RefreshMinutes":1}""", 60), ("""{"RefreshMinutes":10}""", 600), ("{}", 300), ("""{"RefreshSeconds":30}""", 30), ("""{"RefreshSeconds":15}""", 300) })
        {
            var old = JsonSerializer.Deserialize<UsageSettings>(json)!;
            UsageSettings.Normalize(old);
            Check(old.RefreshSeconds == want, $"설정 {json} -> 새로고침 {old.RefreshSeconds}초 (기대 {want})");
        }
        Check(JsonSerializer.Deserialize<UsageSettings>("{}")!.TrayPercent, "% 아이콘 기본값이 꺼짐");
    }

    // 쿠키 보관 (점검 모드는 임시 폴더 파일. Mac 은 키체인, 같은 코드)
    private static void CheckSecrets()
    {
        Check(!ClaudeWeb.HasSession, "처음인데 세션이 있음");
        ClaudeWeb.Store(new[]
        {
            new System.Net.Cookie("sessionKey", "sk-ant-sid01-test\"quote", "/", ".claude.ai"),
            new System.Net.Cookie("cf_clearance", "abc", "/", ".claude.ai"),
            new System.Net.Cookie("other", "x", "/", ".example.com"),
        }, "Mozilla/5.0 test");
        Check(ClaudeWeb.HasSession, "쿠키를 저장했는데 세션이 없음");
        Check(SecretStore.Read(ClaudeWeb.SecretTarget) is { } secret && secret.Secret.Contains("cf_clearance") && !secret.Secret.Contains("example.com"),
            "claude.ai 쿠키만 저장해야 함");
        ClaudeWeb.UseSessionKeyAsync("sk-ant-sid01-manual").Wait();
        Check(SecretStore.Read(ClaudeWeb.SecretTarget)!.Value.Secret.Contains("sk-ant-sid01-manual"), "세션 키 직접 넣기가 저장 안 됨");
        ClaudeWeb.SignOutAsync().Wait();
        Check(!ClaudeWeb.HasSession && SecretStore.Read(ClaudeWeb.SecretTarget) == null, "로그아웃했는데 쿠키가 남음");
        var (body, status) = ClaudeWeb.GetTextAsync(UsageParser.OrganizationsUrl).Result;
        Check(body == "" && status == 401, "세션 없이 읽으면 로그인 필요(401)여야 함");
    }

    // 메뉴 막대 % 아이콘 (원본처럼 주간 파랑 / 세션 보라, 75% 노랑, 90% 빨강, 99% 부터 X)
    private static void CheckTrayBadges()
    {
        Check(TrayBadge.ColorFor(17, session: false) == TrayBadge.WeeklyColor && TrayBadge.ColorFor(17, session: true) == TrayBadge.SessionColor, "평소 색이 다름");
        Check(TrayBadge.ColorFor(77, false) == TrayBadge.WarnColor && TrayBadge.ColorFor(92, true) == TrayBadge.DangerColor, "75/90% 색이 다름");
        Check(TrayBadge.TextFor(68.5) == "69" && TrayBadge.TextFor(0.2) == "0" && TrayBadge.TextFor(140) == "100", "숫자 글자가 다름");
        Check(TrayBadge.IsMaxed(99) && !TrayBadge.IsMaxed(98.9), "다 씀(X) 기준이 다름");

        var snap = UsageParser.ParseUsage("""{"five_hour":{"utilization":94,"resets_at":"2026-12-17T09:40:00+00:00"},"seven_day":{"utilization":82,"resets_at":"2026-12-17T17:00:00+00:00"}}""");
        Check(snap.Weekly != null && snap.Session != null, "주간/세션 한도를 못 찾음");
        var tip = TrayHost.BadgeTooltip(snap.Weekly!, session: false);
        Check(tip.StartsWith("이번 주 82%\n") && tip.Contains("초기화") && tip.EndsWith("남음"), "주간 아이콘 글자: " + tip);

        // 그림: [얼굴][주간 82][세션 94]  [17][69][77][92][X][X] 를 메뉴 막대 색(밝게/어둡게) 위에, 3배 확대
        int size = TrayBadge.IconSize;
        (double Percent, bool Session)[] samples = { (82, false), (94, true), (17, false), (69, true), (77, false), (92, true), (100, false), (100, true) };
        var images = new List<Bitmap>();
        using (var face = AssetLoader.Open(ThemePalette.PackUri(ThemeManager.Current, "head-48.png"))) images.Add(new Bitmap(face));
        foreach (var (p, sess) in samples)
        {
            var bmp = TrayBadge.Render(p, sess, size);
            Check(bmp.PixelSize.Width == size, "아이콘 크기가 다름");
            using var _ = TrayBadge.ToIcon(bmp) is { } icon ? (IDisposable?)null : null;
            images.Add(bmp);
        }
        const int gap = 10;
        int width = gap + images.Count * (size + gap), height = (size + gap * 2) * 2;
        using var sheet = new RenderTargetBitmap(new PixelSize(width * 2, height * 2), new Vector(192, 192));
        using (var dc = sheet.CreateDrawingContext(true))
        {
            int y = 0;
            foreach (var bg in new[] { Color.FromRgb(0xEC, 0xEC, 0xEC), Color.FromRgb(0x24, 0x24, 0x26) })
            {
                dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, y, width, size + gap * 2));
                int x = gap;
                foreach (var img in images)
                {
                    dc.DrawImage(img, new Rect(x, y + gap, size, size));
                    x += size + gap;
                }
                y += size + gap * 2;
            }
        }
        sheet.Save(Path.Combine(Dir, "12-tray-badges.png"));
    }

    private static void CheckTooltip()
    {
        var snap = UsageParser.ParseUsage("""{"five_hour":{"utilization":17,"resets_at":null},"seven_day":{"utilization":69,"resets_at":null},"seven_day_opus":{"utilization":5,"resets_at":null}}""");
        var tip = TrayHost.TooltipFor(snap);
        Check(tip == "KSH Usage\n세션 17% · 이번 주 69% · Opus 5%", "메뉴 막대 글자: " + tip);
    }
}
