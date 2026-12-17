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
            Expect(w.SummaryForTest.StartsWith("여유 있음"), "요약: " + w.SummaryForTest);
            Expect(w.FooterForTest == "방금 업데이트", "아래 줄: " + w.FooterForTest);
            Expect(UsageSettings.LoadLastUsage("me-1") is { } cached && cached.Snapshot.Limits.Count == 3, "마지막 사용량을 저장 안 함");
            Save(w, dir, "02-usage.png");

            // ---------- 3) 많이 쓴 날: 노랑/빨강 + 모델 둘 + 추가 사용량 + 알림 기록 ----------
            Fake.Body = Usage(92, 48, 81, 50, fable: 100, opus: 41, extra: (1230, 5000));
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.RowsForTest["five_hour"].Level == UsageLevel.Danger && w.RowsForTest["seven_day"].Level == UsageLevel.Warn, "단계 색이 다름");
            Expect(w.RowsForTest.ContainsKey("extra_usage") && w.RowsForTest["extra_usage"].SubText.StartsWith("$12.30 / $50.00"), "추가 사용량 줄이 다름");
            Expect(w.SummaryForTest.StartsWith("세션 한도가 거의 다 참"), "요약: " + w.SummaryForTest);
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
            Expect(w.FooterForTest.StartsWith("인터넷 연결을 확인해 줘"), "아래 줄: " + w.FooterForTest);
            Save(w, dir, "04-usage-offline.png");
            Fake.Failure = null;

            // ---------- 5) 새 버전 알약 ----------
            w.ShowUpdate("9.9.9");
            await Settle();
            Expect(w.UpdatePillShownForTest, "업데이트 알약이 안 보임");
            Save(w, dir, "05-update-pill.png");
            w.ShowUpdate(null);

            // ---------- 6) 설정 (조직 둘) ----------
            w.ShowScreen(MainWindow.Screen.Settings);
            await Settle();
            Expect(w.SettingsForTest.ThemeSelectedForTest("rena"), "설정에서 기본 테마 레나가 선택돼 있지 않음");
            Save(w, dir, "06-settings.png");

            // 테마 고르기 -> 저장
            w.SetTheme("nina", false);
            await Settle();
            Expect(s.Theme == "nina" && w.SettingsForTest.ThemeSelectedForTest("nina"), "테마를 골랐는데 저장/표시가 안 됨");
            w.SetTheme("rena", false);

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
            Expect(w.RowsForTest["five_hour"].SubText == "아직 시작 안 함", "시작 안 한 세션 글자: " + w.RowsForTest["five_hour"].SubText);
            Expect(!w.RowsForTest.ContainsKey("seven_day_fable"), "모델 줄이 남음");
            Save(w, dir, "09-usage-fresh.png");

            // ---------- 12) 로그인 만료 -> 로그인 화면 ----------
            Fake.Failure = new UsageFetchException(FetchErrorKind.SignedOut, "test");
            await w.RefreshAsync(userAsked: true);
            await Settle();
            Expect(w.Showing == MainWindow.Screen.Login && w.LoginStatusForTest.Contains("만료"), "로그인 만료인데 로그인 화면이 아님");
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
