using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HinamizawaGit.Core;
using HinamizawaGit.Services;
using Microsoft.Win32;

namespace HinamizawaGit.Views;

public partial class WelcomeView : UserControl
{
    public event Action<string>? OpenRequested;

    public WelcomeView()
    {
        InitializeComponent();
        Loaded += (_, _) => { Refresh(); KshVoice.Changed -= ShowSubtitle; KshVoice.Changed += ShowSubtitle; };
        Unloaded += (_, _) => KshVoice.Changed -= ShowSubtitle;
    }

    private bool _hasRecent;

    // v3.2 캐릭터 말투 (원래: Subtitle.Text = recent.Count > 0 ? "최근 저장소를 고르거나 새로 열기" : "저장소를 열어서 시작";)
    private void ShowSubtitle()
    {
        Subtitle.Text = KshVoice.Say(_hasRecent ? "source.welcome.recent" : "source.welcome.first");
        RecentEmpty.Text = KshVoice.Say("source.hint.recentEmpty");   // v3.3. 원래: XAML 의 "아직 연 저장소가 없음. 폴더를 창에 끌어다 놓아도 열림"
        ShowGitTexts();
    }

    public string SubtitleForTest => Subtitle.Text;

    public void Refresh()
    {
        // 원래: NoGitCard.Visibility = App.Git == null ? Visible : Collapsed; Actions.IsEnabled = App.Git != null;
        ShowGitState();

        RecentList.Children.Clear();
        var recent = AppSettings.Current.Recent.Where(r => Directory.Exists(r.Path)).Take(12).ToList();
        foreach (var r in recent) RecentList.Children.Add(BuildRecentRow(r));
        RecentEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _hasRecent = recent.Count > 0;
        ShowSubtitle();
    }

    // 최근 저장소 한 줄: 이름 / 경로 ......... 언제 [x]
    private Border BuildRecentRow(RecentRepo r)
    {
        var name = new TextBlock { Text = r.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var path = new TextBlock { Text = r.Path, FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        path.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(name);
        left.Children.Add(path);

        var when = new TextBlock { Text = Ui.When(r.LastOpened), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0) };
        when.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        var remove = new Button { Content = "", FontSize = 9, Width = 24, Height = 24, Opacity = 0, ToolTip = "목록에서 빼기 (폴더는 그대로)" };
        remove.SetResourceReference(StyleProperty, "IconButton");
        remove.Click += (_, _) =>
        {
            AppSettings.Current.Recent.Remove(r);
            AppSettings.Save();
            Refresh();
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(left);
        Grid.SetColumn(when, 1);
        grid.Children.Add(when);
        Grid.SetColumn(remove, 2);
        grid.Children.Add(remove);

        var row = new Border { Child = grid, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 8, 9), Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
        row.MouseEnter += (_, _) => { row.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); remove.Opacity = 1; };
        row.MouseLeave += (_, _) => { row.Background = null; remove.Opacity = 0; };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside<Button>(d)) return;
            OpenRequested?.Invoke(r.Path);
        };
        return row;
    }

    private static bool IsInside<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T) return true;
            d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    // ---------- 열기 ----------

    private void Open_Click(object sender, RoutedEventArgs e) => BrowseAndOpen();

    public void BrowseAndOpen()
    {
        if (App.Git == null) return;
        var dialog = new OpenFolderDialog { Title = "열 저장소 폴더 고르기" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) OpenRequested?.Invoke(dialog.FolderName);
    }

    // ---------- 클론 ----------

    private void Clone_Click(object sender, RoutedEventArgs e) => _ = CloneAsync();

    public async Task CloneAsync()
    {
        if (App.Git == null) return;
        var sheet = new Sheet("Clone") { Message = KshVoice.Say("source.msg.clone"), PrimaryText = "Clone", Width = 520 };
        string? clip = null;
        try
        {
            var c = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
            if (c.EndsWith(".git") || c.StartsWith("git@") || c.StartsWith("https://github.com/") || c.StartsWith("https://gitlab.com/")) clip = c;
        }
        catch
        {
        }
        var url = sheet.Field("주소", clip ?? "", "https://github.com/이름/저장소.git");
        var defaultParent = AppSettings.Current.CloneFolder
                            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "source", "repos");
        var parent = sheet.Field("넣을 폴더", defaultParent);
        var browse = new Button { Content = "폴더 고르기", HorizontalAlignment = HorizontalAlignment.Left };
        browse.SetResourceReference(StyleProperty, "TextButton");
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Clone할 상위 폴더", InitialDirectory = Directory.Exists(parent.Text) ? parent.Text : null };
            if (d.ShowDialog(Window.GetWindow(this)) == true) parent.Text = d.FolderName;
        };
        sheet.Add(browse, 6);
        var target = sheet.Note("");
        void UpdateTarget() => target.Text = "→ " + Path.Combine(parent.Text.Trim(), RepoNameFromUrl(url.Text));
        url.TextChanged += (_, _) => UpdateTarget();
        parent.TextChanged += (_, _) => UpdateTarget();
        UpdateTarget();

        string? cloned = null;
        sheet.OnConfirm = async () =>
        {
            var u = url.Text.Trim();
            if (u.Length == 0) return KshVoice.Say("source.err.needUrl");   // 원래: "주소를 넣어야 함"
            var name = RepoNameFromUrl(u);
            var dir = Path.Combine(parent.Text.Trim(), name);
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) return KshVoice.Say("source.err.folderUsed", dir);   // 원래: "그 폴더가 이미 있고 비어 있지 않음: " + dir
            var r = await GitRepo.CloneAsync(App.Git, u, dir, line => Dispatcher.BeginInvoke(() =>
            {
                var (stage, pct) = Ui.ParseProgress(line);
                sheet.Progress(pct is int p ? $"{stage} {p}%" : stage);
            }));
            if (!r.Ok) return Ui.Explain(r.Message);
            AppSettings.Current.CloneFolder = parent.Text.Trim();
            AppSettings.Save();
            cloned = dir;
            return null;
        };
        if (await MainWindow.Current.ShowSheetAsync(sheet) && cloned != null) OpenRequested?.Invoke(cloned);
    }

    public static string RepoNameFromUrl(string url)
    {
        var u = url.Trim().TrimEnd('/', '\\');
        if (u.EndsWith(".git")) u = u[..^4];
        int cut = Math.Max(u.LastIndexOf('/'), Math.Max(u.LastIndexOf(':'), u.LastIndexOf('\\')));
        var name = cut >= 0 ? u[(cut + 1)..] : u;
        return name.Length > 0 ? name : "repo";
    }

    // ---------- 새 저장소 ----------

    private void New_Click(object sender, RoutedEventArgs e) => _ = NewAsync();

    public async Task NewAsync()
    {
        if (App.Git == null) return;
        var dialog = new OpenFolderDialog { Title = "새 저장소를 만들 폴더 (빈 폴더나 기존 프로젝트 폴더)" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var dir = dialog.FolderName;
        var existing = await GitRepo.OpenAsync(App.Git, dir);
        if (existing != null && string.Equals(existing.Root, Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase))
        {
            OpenRequested?.Invoke(dir);   // 이미 저장소면 그냥 엶
            return;
        }
        var r = await GitRepo.InitAsync(App.Git, dir);
        if (!r.Ok)
        {
            MainWindow.Current.ShowGitError("새 저장소를 만들지 못함", r, say: KshVoice.SayOrNull("source.couldnt", "새 저장소를 만들지"));
            return;
        }
        MainWindow.Current.ShowToast("새 저장소 만듦", dir, ToastKind.Success, say: KshVoice.SayOrNull("source.repo.made"));
        OpenRequested?.Invoke(dir);
    }

    // ---------- git 없을 때 / 오래됐을 때 ----------
    // 없음: 안내 + 받기/고르기 + "설치가 끝나면 알아서 찾음"(점이 천천히 깜빡임), 저장소 동작은 흐리게 막음
    // 오래됨/실행 안 됨: 같은 카드에 이유만 바꿔서, 동작은 그대로 씀

    private void ShowGitState()
    {
        bool missing = App.Git == null;
        bool problem = App.GitState is GitHealth.Old or GitHealth.Broken;
        NoGitCard.Visibility = missing || problem ? Visibility.Visible : Visibility.Collapsed;
        Actions.IsEnabled = !missing;
        Actions.Opacity = missing ? 0.45 : 1;   // 막힌 카드가 눌릴 것처럼 보이지 않게
        NoGitWatch.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;

        ShowGitTexts();

        if (missing)
            WatchDot.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(1.1))
            {
                AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut },
            });
        else WatchDot.BeginAnimation(OpacityProperty, null);
    }

    // v3.3 캐릭터 말투: 안내 카드 글 (말투가 바뀌면 ShowSubtitle 이 다시 부름). 원래 글자 = 말투 끔:
    //   없음  "Git 이 필요함" / "KSH Source 는 PC 에 깔린 git 을 그대로 써서 ... 기본값 그대로 두면 됨." / "설치가 끝나면 알아서 찾음 · 다시 켤 필요 없음"
    //   오래됨 $"git 이 오래됨 · {App.GitVersion}" / $"Pull 같은 몇몇 기능에 git {GitLocator.MinimumVersion} 이상이 필요함. ... (로그인, 설정은 그대로 남음).\n{App.Git!.GitPath}"
    //   깨짐  "git 을 실행하지 못함" / $"Git for Windows 를 다시 설치하거나 다른 git.exe 를 골라야 함.\n{App.Git!.GitPath}"
    private void ShowGitTexts()
    {
        if (App.Git == null)
        {
            NoGitTitle.Text = KshVoice.Say("source.hint.gitNeed");
            NoGitText.Text = KshVoice.Say("source.git.needText");
            NoGitWatchText.Text = KshVoice.Say("source.git.watch");
        }
        else if (App.GitState == GitHealth.Old)
        {
            NoGitTitle.Text = KshVoice.Say("source.git.old", App.GitVersion);
            NoGitText.Text = KshVoice.Say("source.git.oldText", GitLocator.MinimumVersion) + "\n" + App.Git.GitPath;
        }
        else if (App.GitState == GitHealth.Broken)
        {
            NoGitTitle.Text = KshVoice.Say("source.git.broken");
            NoGitText.Text = KshVoice.Say("source.git.brokenText") + "\n" + App.Git.GitPath;
        }
    }

    private void GetGit_Click(object sender, RoutedEventArgs e) => Ui.OpenUrl(App.GitDownloadUrl);   // 원래: https://git-scm.com/download/win

    private void PickGit_Click(object sender, RoutedEventArgs e)
    {
        if (!App.PickGitExe(Window.GetWindow(this))) return;
        Refresh();
        MainWindow.Current.ShowToast("git 위치 저장함", App.Git?.GitPath, ToastKind.Success, say: KshVoice.SayOrNull("source.git.saved"));
    }

    public bool IsNoGitCardShownForTest => NoGitCard.Visibility == Visibility.Visible;
    public bool ActionsEnabledForTest => Actions.IsEnabled;
    public string NoGitTitleForTest => NoGitTitle.Text;
}
