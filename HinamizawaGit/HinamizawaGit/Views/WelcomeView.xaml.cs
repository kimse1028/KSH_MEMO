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
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        NoGitCard.Visibility = App.Git == null ? Visibility.Visible : Visibility.Collapsed;
        Actions.IsEnabled = App.Git != null;

        RecentList.Children.Clear();
        var recent = AppSettings.Current.Recent.Where(r => Directory.Exists(r.Path)).Take(12).ToList();
        foreach (var r in recent) RecentList.Children.Add(BuildRecentRow(r));
        RecentEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Subtitle.Text = recent.Count > 0 ? "최근 저장소를 고르거나 새로 열기" : "저장소를 열어서 시작";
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
        var sheet = new Sheet("Clone") { Message = "Remote 저장소를 PC 로 받아옴", PrimaryText = "Clone", Width = 520 };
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
            if (u.Length == 0) return "주소를 넣어야 함";
            var name = RepoNameFromUrl(u);
            var dir = Path.Combine(parent.Text.Trim(), name);
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) return "그 폴더가 이미 있고 비어 있지 않음: " + dir;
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
            MainWindow.Current.ShowGitError("새 저장소를 만들지 못함", r);
            return;
        }
        MainWindow.Current.ShowToast("새 저장소 만듦", dir, ToastKind.Success);
        OpenRequested?.Invoke(dir);
    }

    // ---------- git 없을 때 ----------

    private void GetGit_Click(object sender, RoutedEventArgs e) => Ui.OpenUrl("https://git-scm.com/download/win");

    private void PickGit_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "git.exe 고르기", Filter = "git.exe|git.exe|실행 파일|*.exe" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        App.UseGit(dialog.FileName);
        Refresh();
        MainWindow.Current.ShowToast("git 위치 저장함", dialog.FileName, ToastKind.Success);
    }
}
