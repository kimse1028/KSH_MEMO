using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// v0.7 Pull/Push 창 가운데: [Commit n | 파일 m] 탭 + Commit 타임라인.
// 줄을 누르면 그 아래로 메시지 전문, 작성자, 바뀐 파일이 미끄러지듯 펼쳐짐 (한 번에 하나만. 다른 줄을 누르면 먼저 것은 접힘)
// 원래(v0.6): 해시·제목·작성자 한 줄씩만 보이는 작은 목록 (RepoView.CommitList)
public sealed class CommitTimeline : Grid
{
    private const double Rail = 34;       // 왼쪽 세로 줄 칸
    private const double DotY = 22;       // 점 가운데 높이 = 첫 줄 글자 가운데 (위 여백 12 + 줄 높이 20 의 반)
    private const double LineH = 20;      // 머리 줄 글자 한 줄 높이 (글꼴마다 줄 간격이 달라도 줄 높이가 같게 고정)
    private const int DetailFileLimit = 80;
    private const int FileTabLimit = 400;

    private readonly GitRepo _repo;
    private readonly HashSet<string> _working;
    private readonly List<Item> _items = new();
    private readonly StackPanel _stack = new();
    private readonly ScrollViewer _commitScroll;
    private readonly ScrollViewer? _fileScroll;
    private readonly RadioButton? _commitTab, _fileTab;
    private readonly Dictionary<string, Task<DetailData?>> _loads = new();
    private Item? _open;
    private bool _autoOpen;

    // working: Commit 안 한 변경이 있는 파일 (겹치면 '작업 중' 표시). files 가 있으면 [파일] 탭을 만듦. caption 은 탭이 없을 때 위에 쓰는 글
    public CommitTimeline(GitRepo repo, IReadOnlyList<CommitInfo> commits, int total, IEnumerable<string> working,
        IReadOnlyList<FileChange>? files = null, IReadOnlyDictionary<string, LineStat>? lines = null, string? caption = null)
    {
        _repo = repo;
        _working = new HashSet<string>(working, StringComparer.OrdinalIgnoreCase);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // ---------- 위: 탭 + 오른쪽 줄 수 합계 ----------
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10), MinHeight = 30 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        if (files != null)
        {
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            // 두 탭은 같은 묶음 (원래: 탭마다 묶음 이름이 달라서 둘 다 눌린 채로 남았음)
            var group = "timeline-" + Guid.NewGuid().ToString("N")[..8];
            _commitTab = Tab("Commit", total > commits.Count ? $"{commits.Count}+" : $"{total:N0}", true, group);
            _fileTab = Tab("파일", $"{files.Count:N0}", false, group);
            seg.Children.Add(_commitTab);
            seg.Children.Add(_fileTab);
            var segBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = seg, VerticalAlignment = VerticalAlignment.Center };
            segBox.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
            top.Children.Add(segBox);
            _commitTab.Checked += (_, _) => ShowTab(files: false);
            _fileTab.Checked += (_, _) => ShowTab(files: true);

            if (lines != null && lines.Count > 0)
            {
                var sum = LineSum(lines.Values, 12);
                sum.HorizontalAlignment = HorizontalAlignment.Right;
                sum.VerticalAlignment = VerticalAlignment.Center;
                sum.ToolTip = "바뀌는 줄 수 합계 (더함 / 뺌)";
                Grid.SetColumn(sum, 1);
                top.Children.Add(sum);
            }
        }
        else if (caption != null)
        {
            var cap = new TextBlock { Text = caption, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            cap.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            top.Children.Add(cap);
        }
        Children.Add(top);

        // ---------- 가운데: 옅은 판 위 타임라인 ----------
        var body = new Grid();
        var panel = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Child = body };
        panel.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        Grid.SetRow(panel, 1);
        Children.Add(panel);

        for (int i = 0; i < commits.Count; i++) _items.Add(BuildItem(commits[i], i == 0, i == commits.Count - 1 && total <= commits.Count));
        foreach (var it in _items) _stack.Children.Add(it.Card);
        if (total > commits.Count)
        {
            // 원래: $"그 밖에 {n:N0}개 더 · 받은 뒤 History에서 볼 수 있음"
            var more = new TextBlock { Text = KshVoice.Say("source.hint.timelineMore", (total - commits.Count).ToString("N0")), FontSize = 11.5, Margin = new Thickness(Rail, 8, 0, 6) };
            more.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _stack.Children.Add(more);
        }
        _commitScroll = new ScrollViewer { Content = _stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        body.Children.Add(_commitScroll);

        if (files != null)
        {
            var list = new StackPanel { Margin = new Thickness(6, 4, 6, 4) };
            // 작업 중인 파일과 겹치는 것을 맨 위로 (충돌 날 수 있는 곳부터 보이게)
            var ordered = files.OrderByDescending(f => _working.Contains(f.Path)).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in ordered.Take(FileTabLimit))
                list.Children.Add(FileRow(f, lines != null && lines.TryGetValue(f.Path, out var st) ? st : null));
            if (ordered.Count > FileTabLimit) list.Children.Add(MoreText($"그 밖에 {ordered.Count - FileTabLimit:N0}개 더"));
            if (ordered.Count == 0) list.Children.Add(MoreText(KshVoice.Say("source.hint.mergeOnly")));
            _fileScroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Visibility = Visibility.Collapsed };
            body.Children.Add(_fileScroll);
        }

        Loaded += OnLoaded;
    }

    // Commit 이 하나뿐이면 열자마자 펼침 (넓은 창이 비어 보이지 않게)
    public bool AutoOpenSingle { get => _autoOpen; init => _autoOpen = value; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_autoOpen && _items.Count == 1)
        {
            await Task.Delay(160);   // 창이 뜨는 애니메이션 뒤에
            if (_open == null) await ToggleAsync(_items[0]);
        }
        // 위에서부터 미리 읽어 둠: 눌렀을 때 바로 펼쳐지게 (git 은 한 번에 하나씩)
        foreach (var it in _items.Take(24))
        {
            if (!IsLoaded) break;
            await Load(it.Commit);
        }
    }

    // ===================== 한 줄 =====================

    private sealed class Item
    {
        public required CommitInfo Commit;
        public required Border Card;
        public required Grid Columns;
        public required TextBlock Subject;
        public required Path Chevron;
        public required Ellipse Dot;
        public required Border Clip;
        public required StackPanel Detail;
        public bool Open;
        public bool Filled;
    }

    private Item BuildItem(CommitInfo c, bool first, bool last)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Rail) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 왼쪽 세로 줄: 점 위/아래 두 토막 (첫 줄은 위 토막 없음, 마지막 줄은 아래 토막 없음)
        var rail = new Grid { IsHitTestVisible = false };
        rail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(DotY) });
        rail.RowDefinitions.Add(new RowDefinition());
        var up = new Rectangle { Width = 1.5, HorizontalAlignment = HorizontalAlignment.Center, Visibility = first ? Visibility.Hidden : Visibility.Visible };
        var down = new Rectangle { Width = 1.5, HorizontalAlignment = HorizontalAlignment.Center, Visibility = last ? Visibility.Hidden : Visibility.Visible };
        up.SetResourceReference(Shape.FillProperty, "LineBrush");
        down.SetResourceReference(Shape.FillProperty, "LineBrush");
        Grid.SetRow(down, 1);
        rail.Children.Add(up);
        rail.Children.Add(down);
        double size = c.IsMerge ? 7 : 9;
        var dot = new Ellipse { Width = size, Height = size, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, DotY - size / 2, 0, 0) };
        Grid.SetRowSpan(dot, 2);
        rail.Children.Add(dot);
        // 세로 줄은 표 칸에 넣지 않고 겹쳐 둠: Auto 두 줄에 걸쳐 두면 WPF 가 줄 높이를 제목보다 먼저 반씩 나눠서
        // 접힌 줄 아래에 14 정도 빈칸이 생겼음 (원래: Grid.SetRowSpan(rail, 2); grid.Children.Add(rail);)
        rail.Width = Rail;
        rail.HorizontalAlignment = HorizontalAlignment.Left;

        // 머리 줄: 제목 ........ 작성자 · 언제   해시  >
        var head = new Grid { Background = Brushes.Transparent, MinHeight = DotY * 2, Cursor = Cursors.Hand };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var subject = Line(new TextBlock { Text = c.Subject, FontSize = 13, Margin = new Thickness(0, DotY - LineH / 2, 0, DotY - LineH / 2), TextTrimming = TextTrimming.CharacterEllipsis });
        subject.SetResourceReference(TextBlock.ForegroundProperty, c.IsMerge ? "MutedBrush" : "TextBrush");
        var meta = Line(new TextBlock { Text = $"{c.Author} · {Ui.When(c.Time)}", FontSize = 11.5, Margin = new Thickness(16, DotY - LineH / 2, 0, 0) });
        meta.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var sha = Line(new TextBlock { Text = c.ShortSha, FontSize = 11.5, Margin = new Thickness(14, DotY - LineH / 2, 0, 0) });
        sha.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        sha.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        // 꺾쇠는 12x12 칸 가운데에 직접 그림: 글꼴 아이콘은 글자 칸 가운데가 아니라서 돌리면 위로 떴음
        // (원래: TextBlock "\uE76C" IconFont 10, Margin 12,DotY-LineH/2-1.5,12,0)
        var chevron = new Path
        {
            Data = Geometry.Parse("M 4.5,2.5 L 8,6 L 4.5,9.5"), Width = 12, Height = 12, Stretch = Stretch.None, StrokeThickness = 1.3,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, DotY - 6, 12, 0),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(0),
        };
        chevron.SetResourceReference(Shape.StrokeProperty, "MutedBrush");
        Grid.SetColumn(meta, 1);
        Grid.SetColumn(sha, 2);
        Grid.SetColumn(chevron, 3);
        head.Children.Add(subject);
        head.Children.Add(meta);
        head.Children.Add(sha);
        head.Children.Add(chevron);
        head.ToolTip = $"{c.Subject}\n{c.Author} · {Ui.FullTime(c.Time)}\n{c.Sha}";
        ToolTipService.SetInitialShowDelay(head, 900);
        Grid.SetColumn(head, 1);
        grid.Children.Add(head);

        // 펼쳐지는 곳: 높이를 0 -> 내용 높이로 움직임
        var detail = new StackPanel { Margin = new Thickness(0, 0, 16, 16), VerticalAlignment = VerticalAlignment.Top, RenderTransform = new TranslateTransform() };
        var clip = new Border { Child = detail, ClipToBounds = true, Height = 0, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(clip, 1);
        Grid.SetRow(clip, 1);
        grid.Children.Add(clip);

        // 테두리 없음: 위아래 줄의 세로 선이 끊기지 않게 (펼치면 바탕색 + 옅은 그림자로만 띄움)
        var layers = new Grid();
        layers.Children.Add(rail);
        layers.Children.Add(grid);
        var card = new Border { CornerRadius = new CornerRadius(10), Child = layers, Background = Brushes.Transparent };
        var item = new Item { Commit = c, Card = card, Columns = grid, Subject = subject, Chevron = chevron, Dot = dot, Clip = clip, Detail = detail };
        PaintDot(item, hover: false);

        head.MouseEnter += (_, _) =>
        {
            if (!item.Open) card.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
            PaintDot(item, hover: true);
        };
        head.MouseLeave += (_, _) =>
        {
            if (!item.Open) card.Background = Brushes.Transparent;
            PaintDot(item, hover: false);
        };
        head.MouseLeftButtonUp += async (_, e) =>
        {
            e.Handled = true;
            await ToggleAsync(item);
        };
        return item;
    }

    // 머리 줄 글자: 한 줄 높이를 LineH 로 고정하고 위에 붙임 (점과 첫 줄 가운데가 맞게)
    private static TextBlock Line(TextBlock t)
    {
        t.LineHeight = LineH;
        t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        t.VerticalAlignment = VerticalAlignment.Top;
        return t;
    }

    private static void PaintDot(Item it, bool hover)
    {
        if (it.Open)
        {
            it.Dot.SetResourceReference(Shape.FillProperty, "AccentBrush");
            it.Dot.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            return;
        }
        // 접힌 줄: 판 색으로 속을 비운 고리 (마우스를 올리면 강조색)
        it.Dot.SetResourceReference(Shape.FillProperty, it.Commit.IsMerge ? "LineBrush" : "BgBrush");
        it.Dot.SetResourceReference(Shape.StrokeProperty, hover ? "AccentBrush" : it.Commit.IsMerge ? "LineBrush" : "WaitingBrush");
    }

    // ===================== 펼치기 / 접기 =====================

    private async Task ToggleAsync(Item it, bool animate = true)
    {
        if (it.Open)
        {
            Collapse(it, animate);
            _open = null;
            return;
        }
        if (_open != null) Collapse(_open, animate);
        _open = it;

        var load = Load(it.Commit);
        if (!load.IsCompleted)
        {
            it.Chevron.Opacity = 0.35;
            await Task.WhenAny(load, Task.Delay(animate ? 280 : 5000));
            it.Chevron.Opacity = 1;
        }
        if (_open != it) return;   // 기다리는 사이 다른 줄을 누름
        Fill(it, load.IsCompleted ? load.Result : null, loading: !load.IsCompleted);
        if (!load.IsCompleted)
            _ = load.ContinueWith(t => Dispatcher.InvokeAsync(() => Fill(it, t.Result, loading: false)), TaskScheduler.Default);
        Expand(it, animate);
    }

    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

    private void Expand(Item it, bool animate)
    {
        it.Open = true;
        it.Card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        it.Card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.09, Color = Colors.Black };
        it.Subject.TextTrimming = TextTrimming.None;
        it.Subject.TextWrapping = TextWrapping.Wrap;
        it.Subject.FontWeight = FontWeights.SemiBold;
        PaintDot(it, hover: false);
        it.Clip.Visibility = Visibility.Visible;
        var rotate = (RotateTransform)it.Chevron.RenderTransform;
        var move = (TranslateTransform)it.Detail.RenderTransform;

        if (!animate)
        {
            it.Clip.BeginAnimation(HeightProperty, null);
            it.Clip.Height = double.NaN;
            it.Detail.BeginAnimation(OpacityProperty, null);
            it.Detail.Opacity = 1;
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = 90;
            return;
        }

        double width = Math.Max(120, it.Columns.ColumnDefinitions[1].ActualWidth);
        it.Detail.Measure(new Size(width, double.PositiveInfinity));
        double target = it.Detail.DesiredSize.Height;
        var ms = TimeSpan.FromMilliseconds(Math.Clamp(200 + target * 0.25, 240, 380));   // 길수록 살짝 오래
        var grow = new DoubleAnimation(it.Clip.ActualHeight, target, ms) { EasingFunction = EaseOut };
        grow.Completed += (_, _) =>
        {
            if (!it.Open) return;
            it.Clip.BeginAnimation(HeightProperty, null);
            it.Clip.Height = double.NaN;   // 뒤늦게 읽힌 내용만큼 자연스럽게 늘어나게
        };
        it.Clip.BeginAnimation(HeightProperty, grow);
        it.Detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(40), EasingFunction = EaseOut });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, ms) { EasingFunction = EaseOut });
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(90, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut });
        ScrollIntoView(it, target, ms);
    }

    private void Collapse(Item it, bool animate)
    {
        it.Open = false;
        it.Card.Background = Brushes.Transparent;
        it.Card.Effect = null;
        it.Subject.TextWrapping = TextWrapping.NoWrap;
        it.Subject.TextTrimming = TextTrimming.CharacterEllipsis;
        it.Subject.FontWeight = FontWeights.Normal;
        PaintDot(it, hover: false);
        var rotate = (RotateTransform)it.Chevron.RenderTransform;
        if (!animate)
        {
            it.Clip.BeginAnimation(HeightProperty, null);
            it.Clip.Height = 0;
            it.Clip.Visibility = Visibility.Collapsed;
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = 0;
            return;
        }
        var shrink = new DoubleAnimation(it.Clip.ActualHeight, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = EaseInOut };
        shrink.Completed += (_, _) =>
        {
            if (it.Open) return;
            it.Clip.BeginAnimation(HeightProperty, null);
            it.Clip.Height = 0;
            it.Clip.Visibility = Visibility.Collapsed;
        };
        it.Clip.BeginAnimation(HeightProperty, shrink);
        it.Detail.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)));
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
    }

    // 펼친 줄이 판 아래로 넘치면 부드럽게 내려서 보여줌 (위가 가려지지는 않게)
    private void ScrollIntoView(Item it, double detailHeight, TimeSpan duration)
    {
        if (_commitScroll.ViewportHeight <= 0) return;
        double top;
        try { top = it.Card.TransformToAncestor(_stack).Transform(new Point(0, 0)).Y; }
        catch (InvalidOperationException) { return; }
        double bottom = top + it.Columns.RowDefinitions[0].ActualHeight + detailHeight;
        double view = _commitScroll.ViewportHeight, from = _commitScroll.VerticalOffset;
        double to = from;
        if (bottom > from + view) to = Math.Min(top - 6, bottom - view + 8);
        if (top < to) to = top - 6;
        to = Math.Max(0, to);
        if (Math.Abs(to - from) < 1) return;
        var anim = new DoubleAnimation(from, to, duration) { EasingFunction = EaseOut };
        BeginAnimation(ScrollOffsetProperty, anim);
    }

    private static readonly DependencyProperty ScrollOffsetProperty = DependencyProperty.Register(
        "ScrollOffset", typeof(double), typeof(CommitTimeline),
        new PropertyMetadata(0.0, (d, e) => ((CommitTimeline)d)._commitScroll.ScrollToVerticalOffset((double)e.NewValue)));

    // ===================== 자세한 내용 =====================

    private sealed record DetailData(CommitDetail Detail, Dictionary<string, LineStat> Lines);

    private Task<DetailData?> Load(CommitInfo c)
    {
        if (!_loads.TryGetValue(c.Sha, out var task)) _loads[c.Sha] = task = LoadCore(c);
        return task;
    }

    private async Task<DetailData?> LoadCore(CommitInfo c)
    {
        try
        {
            var d = await _repo.GetCommitDetailAsync(c.Sha);
            var lines = await _repo.GetCommitLineStatsAsync(c.Sha, d.Parents.FirstOrDefault());
            return new DetailData(d, lines);
        }
        catch
        {
            return null;
        }
    }

    private void Fill(Item it, DetailData? data, bool loading)
    {
        if (it.Filled) return;
        var box = it.Detail;
        box.Children.Clear();
        if (data == null)
        {
            // 원래: "불러오는 중…" / "내용을 읽지 못함"
            box.Children.Add(MoreText(loading ? KshVoice.Say("source.hint.prLoading") : KshVoice.Say("source.err.read", "내용을"), margin: new Thickness(0, 0, 0, 2)));
            return;
        }
        it.Filled = true;
        var d = data.Detail;

        // 메시지 본문 (제목은 머리 줄이 펼쳐지며 다 보임). 고를 수 있게 읽기 전용 글 상자
        if (d.Body.Length > 0)
        {
            var body = new TextBox
            {
                Text = d.Body, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Padding = new Thickness(0), Margin = new Thickness(-2, -2, 0, 14), FontSize = 12.5, Cursor = Cursors.IBeam, FocusVisualStyle = null,
            };
            body.SetResourceReference(Control.ForegroundProperty, "SecondaryBrush");
            body.SetResourceReference(TextBoxBase.SelectionBrushProperty, "AccentBrush");
            TextBlock.SetLineHeight(body, 19);
            box.Children.Add(body);
        }

        // 누가 / 언제 / 해시
        var who = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        who.ColumnDefinitions.Add(new ColumnDefinition());
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var initial = new TextBlock { Text = Initial(d.Author), FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        initial.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var avatar = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Child = initial, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        avatar.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        who.Children.Add(avatar);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = d.Author, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var mail = new TextBlock { Text = d.Committer != d.Author ? $"{d.AuthorEmail} · Commit한 사람 {d.Committer}" : d.AuthorEmail, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        mail.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        names.Children.Add(name);
        names.Children.Add(mail);
        Grid.SetColumn(names, 1);
        who.Children.Add(names);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var when = new TextBlock { Text = Ui.FullTime(d.AuthorTime), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right };
        when.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        right.Children.Add(when);
        right.Children.Add(ShaLine(d.Sha));
        Grid.SetColumn(right, 2);
        who.Children.Add(right);
        box.Children.Add(who);

        // 바뀐 파일
        var line = new Border { Height = 1, Margin = new Thickness(0, 12, 0, 10) };
        line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
        box.Children.Add(line);

        var files = d.Files;
        var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        var title = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
        title.Inlines.Add(new System.Windows.Documents.Run(d.Parents.Length > 1 ? "바뀐 파일 (첫 번째 부모와 비교) " : "바뀐 파일 "));
        var count = new System.Windows.Documents.Run($"{files.Count:N0}") { FontWeight = FontWeights.Normal };
        count.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "MutedBrush");
        title.Inlines.Add(count);
        title.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        header.Children.Add(title);
        if (data.Lines.Count > 0)
        {
            var sum = LineSum(data.Lines.Values, 11.5);
            sum.HorizontalAlignment = HorizontalAlignment.Right;
            header.Children.Add(sum);
        }
        box.Children.Add(header);
        foreach (var f in files.Take(DetailFileLimit))
            box.Children.Add(FileRow(f, data.Lines.TryGetValue(f.Path, out var st) ? st : null, inset: 0));
        if (files.Count > DetailFileLimit) box.Children.Add(MoreText($"그 밖에 {files.Count - DetailFileLimit:N0}개 더"));
        if (files.Count == 0) box.Children.Add(MoreText(KshVoice.Say("source.hint.noFiles")));   // v3.3.1. 원래: "바뀐 파일 없음" (위 Merge 줄 원래: "바뀌는 파일 없음 (Merge Commit 만 있음)")
    }

    private static string Initial(string author)
    {
        var t = author.Trim();
        return t.Length == 0 ? "?" : char.ToUpperInvariant(t[0]).ToString();
    }

    // 해시 앞 10자리 + 복사 (누르면 전체 해시가 복사됨)
    private static FrameworkElement ShaLine(string sha)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
        var text = new TextBlock { Text = sha[..Math.Min(10, sha.Length)], FontSize = 11, VerticalAlignment = VerticalAlignment.Center, ToolTip = sha };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        text.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        var copy = new Button { Content = "\uE8C8", FontSize = 10, Width = 20, Height = 18, Margin = new Thickness(4, 0, -4, 0), ToolTip = "해시 복사" };
        copy.SetResourceReference(FrameworkElement.StyleProperty, "IconButton");
        copy.Click += async (_, e) =>
        {
            e.Handled = true;
            try { Clipboard.SetText(sha); } catch { return; }
            copy.Content = "\uE73E";
            copy.ToolTip = "복사함";
            await Task.Delay(1400);
            copy.Content = "\uE8C8";
            copy.ToolTip = "해시 복사";
        };
        row.Children.Add(text);
        row.Children.Add(copy);
        return row;
    }

    // ===================== 파일 줄 (펼친 Commit · 파일 탭 공통) =====================

    private FrameworkElement FileRow(FileChange f, LineStat? stat, double inset = 4)
    {
        var row = new Grid { Height = 26, Margin = new Thickness(inset, 0, inset, 0), Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var letter = new TextBlock { Text = f.Letter, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        letter.SetResourceReference(TextBlock.ForegroundProperty, f.Letter switch
        {
            "M" => "ProgressTextBrush",
            "A" => "DoneTextBrush",
            "D" => "HoldTextBrush",
            "R" or "C" => "SatBrush",
            _ => "MutedBrush",
        });
        var badge = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Child = letter, VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        row.Children.Add(badge);

        var name = new TextBlock { FontSize = 12.5, Margin = new Thickness(9, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var fileRun = new System.Windows.Documents.Run(f.FileName);
        fileRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
        name.Inlines.Add(fileRun);
        if (f.Folder.Length > 0)
        {
            var folder = new System.Windows.Documents.Run("  " + f.Folder) { FontSize = 11 };
            folder.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "WaitingBrush");
            name.Inlines.Add(folder);
        }
        Grid.SetColumn(name, 1);
        row.Children.Add(name);

        if (_working.Contains(f.Path))
        {
            var t = new TextBlock { Text = "작업 중", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "ProgressTextBrush");
            var pill = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 10, 0), Child = t, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Commit 안 한 변경이 있는 파일. 같은 곳을 고쳤으면 충돌이 날 수 있음" };
            pill.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
            Grid.SetColumn(pill, 2);
            row.Children.Add(pill);
        }

        if (stat != null)
        {
            FrameworkElement numbers;
            if (stat.IsBinary)
            {
                var bin = new TextBlock { Text = "바이너리", FontSize = 11 };
                bin.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
                numbers = bin;
            }
            else numbers = LineSum(new[] { stat }, 11);
            numbers.VerticalAlignment = VerticalAlignment.Center;
            numbers.MinWidth = 72;
            if (numbers is TextBlock tb) tb.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(numbers, 3);
            row.Children.Add(numbers);
        }

        row.ToolTip = f.OldPath != null ? $"{f.OldPath} → {f.Path}\n{f.KindText}" : $"{f.Path}\n{f.KindText}";
        ToolTipService.SetInitialShowDelay(row, 700);
        return row;
    }

    // "+12  −3" (더한 줄 초록, 뺀 줄 빨강, 고정폭)
    private static TextBlock LineSum(IEnumerable<LineStat> stats, double size)
    {
        int add = 0, del = 0;
        foreach (var s in stats)
        {
            add += s.Added ?? 0;
            del += s.Deleted ?? 0;
        }
        var t = new TextBlock { FontSize = size };
        t.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        var plus = new System.Windows.Documents.Run($"+{add:N0}");
        plus.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "DoneTextBrush");
        var minus = new System.Windows.Documents.Run($"  −{del:N0}");
        minus.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "HoldTextBrush");
        t.Inlines.Add(plus);
        t.Inlines.Add(minus);
        return t;
    }

    private static TextBlock MoreText(string text, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, FontSize = 11.5, Margin = margin ?? new Thickness(4, 6, 0, 2) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return t;
    }

    // ===================== 탭 =====================

    private static RadioButton Tab(string label, string count, bool on, string group)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(new TextBlock { Text = label });
        var n = new TextBlock { Text = count, Margin = new Thickness(6, 0, 0, 0) };
        n.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        stack.Children.Add(n);
        var r = new RadioButton { Content = stack, IsChecked = on, GroupName = group };
        r.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
        return r;
    }

    private void ShowTab(bool files)
    {
        if (_fileScroll == null) return;
        var show = files ? (FrameworkElement)_fileScroll : _commitScroll;
        var hide = files ? (FrameworkElement)_commitScroll : _fileScroll;
        hide.Visibility = Visibility.Collapsed;
        show.Visibility = Visibility.Visible;
        show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }

    // ===================== 점검 모드 =====================

    public int ItemCountForTest => _items.Count;

    // 줄 높이 점검: "카드 / 머리 / 펼침칸(보임) / 세로 줄 칸"
    public string RowSizeForTest(int index)
    {
        var it = _items[index];
        var rail = (it.Card.Child as Grid)?.Children.OfType<Grid>().FirstOrDefault(g => g != it.Columns);
        var head = it.Columns.Children.OfType<Grid>().FirstOrDefault(g => Grid.GetColumn(g) == 1);
        return $"card {it.Card.ActualHeight:0.#}, head {head?.ActualHeight:0.#}, subject {it.Subject.ActualHeight:0.#}, clip {it.Clip.ActualHeight:0.#} {it.Clip.Visibility}, rail {rail?.ActualHeight:0.#}/{rail?.DesiredSize.Height:0.#}, rows {it.Columns.RowDefinitions[0].ActualHeight:0.#}+{it.Columns.RowDefinitions[1].ActualHeight:0.#}";
    }
    public double RowHeightForTest(int index) => _items[index].Card.ActualHeight;
    public int OpenIndexForTest => _open == null ? -1 : _items.IndexOf(_open);
    public string SubjectForTest(int index) => _items[index].Commit.Subject;
    public int OpenDetailRowCountForTest => _open?.Detail.Children.Count ?? 0;
    public string OpenDetailTextForTest
    {
        get
        {
            if (_open == null) return "";
            var sb = new System.Text.StringBuilder();
            void Walk(object? o)
            {
                switch (o)
                {
                    case TextBox tb: sb.AppendLine(tb.Text); break;
                    case TextBlock t: sb.AppendLine(t.Inlines.Count > 0 ? string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)) : t.Text); break;
                    case Panel p: foreach (var c in p.Children) Walk(c); break;
                    case Decorator d: Walk(d.Child); break;
                }
            }
            Walk(_open.Detail);
            return sb.ToString();
        }
    }

    public async Task OpenForTestAsync(int index)
    {
        var it = _items[index];
        if (it.Open) return;
        await Load(it.Commit);
        await ToggleAsync(it, animate: false);
    }

    public void ShowFilesForTest()
    {
        if (_fileTab != null) _fileTab.IsChecked = true;
    }

    public bool IsFilesShownForTest => _fileScroll?.Visibility == Visibility.Visible;

    public void ShowCommitsForTest()
    {
        if (_commitTab != null) _commitTab.IsChecked = true;
    }
}
