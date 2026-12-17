using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 검색 패널 (v2.4). 찾는 규칙은 Services/TodoSearch.cs
//  ↑ ↓     결과 고르기 (달력이 그 날짜로 따라감. 마우스를 올리면 표시만)
//  Enter   고른 결과의 날짜 패널 열기
//  Esc     검색어 지우기, 비어 있으면 검색 닫기
public partial class SearchPanel : UserControl
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly List<SearchHit> _hits = new();
    private readonly List<Border> _rows = new();
    private int _selected = -1;

    public event Action<SearchHit>? Opened;        // 결과를 열기로 함
    public event Action<SearchHit>? Previewed;     // 결과를 고름 (달력 따라가기)
    public event Action? CloseRequested;

    public SearchPanel()
    {
        InitializeComponent();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        ThemeManager.Changed += OnThemeChanged;
        KshVoice.Changed += ShowVoiceTexts;   // v3.3: 검색 칸 안내·결과 없음 도움말도 캐릭터 말투 (패널은 앱 내내 하나)
        ShowVoiceTexts();
    }

    // 원래 (XAML): "제목, 메모, 날짜, 상태로 찾기" / "더 짧게 치거나 초성으로 찾아보기"
    private void ShowVoiceTexts()
    {
        QueryHint.Text = KshVoice.Say("note.search.placeholder");
        NoResultHint.Text = KshVoice.Say("note.search.hint");
        NoResultText.Text = KshVoice.Say("note.search.none");
    }

    // v2.10: 테마를 바꾸면 결과 줄을 새 색으로 다시 만듦 (고른 줄은 그대로)
    private void OnThemeChanged()
    {
        UpdateHint();
        if (!IsVisible) return;
        int selected = _selected;
        BuildRows();
        _selected = -1;
        Select(selected, preview: false, scroll: false);
    }

    public string Query => QueryBox.Text;
    public IReadOnlyList<SearchHit> Hits => _hits;

    // 열 때: 지금 데이터로 다시 찾고, 검색칸에 커서 (지난 검색어는 남겨서 전체 선택 -> 바로 새로 치거나 이어서 보기)
    public void Activate()
    {
        Refresh();
        FocusQuery();
    }

    public void FocusQuery()
    {
        Dispatcher.InvokeAsync(() =>
        {
            QueryBox.Focus();
            Keyboard.Focus(QueryBox);
            QueryBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    public void SetQueryForTest(string query)
    {
        QueryBox.Text = query;
        _debounce.Stop();
        Refresh();
    }

    // ---------- 찾기 ----------

    private void Refresh()
    {
        var query = QueryBox.Text;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var hits = TodoSearch.Run(TodoStore.Data, query, today, out int total);
        bool empty = TodoSearch.IsEmptyQuery(query);

        _hits.Clear();
        _hits.AddRange(hits);
        BuildRows();

        TipsText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        NoResult.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoResultText.Text = KshVoice.Say("note.search.none");   // v3.2 캐릭터 말투
        InfoText.Text = (empty, total) switch
        {
            (true, 0) => KshVoice.Say("note.search.noRecord"),   // 원래: "아직 기록이 없음"
            (true, _) when total > hits.Count => $"전체 기록 {total}개 · 최근 {hits.Count}개",
            (true, _) => $"전체 기록 {total}개",
            (false, 0) => "결과 없음",
            (false, _) when total > hits.Count => $"결과 {total}개 · 최근 {hits.Count}개 (더 적으면 좁혀짐)",
            _ => $"결과 {total}개"
        };

        ResultScroll.ScrollToTop();
        // 치는 동안엔 첫 결과만 표시 (달력은 ↑↓ 로 고를 때만 따라감: 칠 때마다 달이 넘어가면 산만함)
        Select(hits.Count > 0 && !empty ? 0 : -1, preview: false);
    }

    // ---------- 결과 줄 ----------

    private void BuildRows()
    {
        ResultStack.Children.Clear();
        _rows.Clear();
        int thisYear = DateTime.Today.Year;
        (int Year, int Month)? group = null;

        for (int i = 0; i < _hits.Count; i++)
        {
            var hit = _hits[i];
            var month = (hit.Date.Year, hit.Date.Month);
            if (group != month)
            {
                group = month;
                ResultStack.Children.Add(new TextBlock
                {
                    Text = hit.Date.Year == thisYear ? $"{hit.Date.Month}월" : $"{hit.Date.Year}년 {hit.Date.Month}월",
                    FontSize = 11, FontWeight = FontWeights.Bold,
                    Foreground = Res("MutedBrush"),
                    Margin = new Thickness(4, ResultStack.Children.Count == 0 ? 2 : 12, 0, 6)
                });
            }
            var row = MakeRow(hit, i);
            _rows.Add(row);
            ResultStack.Children.Add(row);
        }
    }

    private Border MakeRow(SearchHit hit, int index)
    {
        var item = hit.Item;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 상태 점: 대기 회색, 작업중 노랑, 종료 초록, 홀드 빨강
        var dot = new Ellipse
        {
            Width = 7, Height = 7, Margin = new Thickness(0, 6, 11, 0), VerticalAlignment = VerticalAlignment.Top,
            Fill = Res(item.Status switch
            {
                TodoStatus.InProgress => "ProgressBrush",   // v2.10 (그 전 AccentBrush)
                TodoStatus.Done => "DoneBrush",
                TodoStatus.Hold => "HoldBrush",
                _ => "WaitingBrush"
            })
        };
        grid.Children.Add(dot);

        var text = new StackPanel();
        var title = new TextBlock
        {
            FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Res(item.Status == TodoStatus.Done ? "SecondaryBrush" : "TextBrush")
        };
        SetMarked(title, item.Title, hit.TitleMarks);
        text.Children.Add(title);

        var sub = new TextBlock
        {
            FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Res("MutedBrush")
        };
        if (hit.Snippet is { } snippet)
        {
            // 찾은 글자가 뒤쪽이면 앞을 잘라서 보이게
            int first = hit.SnippetMarks.Count > 0 ? hit.SnippetMarks.Min(m => m.Start) : 0;
            int cut = first > 36 ? first - 12 : 0;
            var marks = hit.SnippetMarks.Select(m => (m.Start - cut, m.Length)).Where(m => m.Item1 >= 0).ToList();
            if (cut > 0) sub.Inlines.Add(new Run("…"));
            AddMarkedRuns(sub, snippet[cut..], marks);
        }
        else
        {
            sub.Text = item.StatusLine;
        }
        text.Children.Add(sub);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        // 날짜: "12/10 수" (+ 이어진 기간이면 끝난 날)
        var date = new TextBlock
        {
            Text = DateLabel(hit),
            FontSize = 11, Foreground = Res("MutedBrush"),
            Margin = new Thickness(12, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top
        };
        Grid.SetColumn(date, 2);
        grid.Children.Add(date);

        var row = new Border
        {
            Child = grid, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 8),
            Margin = new Thickness(0, 0, 0, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = $"{hit.Date.ToString("yyyy년 M월 d일 dddd", Ko)} · {item.StatusLine}"
        };
        ToolTipService.SetInitialShowDelay(row, 700);
        row.MouseEnter += (_, _) => Select(index, preview: false, scroll: false);   // 마우스는 표시만 (달력 안 움직임)
        row.MouseLeftButtonUp += (_, _) => Open(index);
        return row;
    }

    private static string DateLabel(SearchHit hit)
    {
        var label = hit.Date.ToString("M/d ddd", Ko);
        if (hit.Item.Status == TodoStatus.Done && hit.Item.DoneAt is { } done)
        {
            var end = DateOnly.FromDateTime(done);
            if (end != hit.Date) label += $" ~ {end.ToString("M/d", Ko)}";
        }
        return label;
    }

    private void SetMarked(TextBlock tb, string text, List<(int Start, int Length)> marks)
        => AddMarkedRuns(tb, text, marks);

    // 찾은 부분만 노랗게 (겹치는 표시는 합침)
    private void AddMarkedRuns(TextBlock tb, string text, IEnumerable<(int Start, int Length)> marks)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var (s, l) in marks.Where(m => m.Length > 0).OrderBy(m => m.Start))
        {
            int e = Math.Min(text.Length, s + l);
            if (s >= text.Length) continue;
            if (merged.Count > 0 && s <= merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, e));
            else merged.Add((s, e));
        }

        int pos = 0;
        foreach (var (s, e) in merged)
        {
            if (s > pos) tb.Inlines.Add(new Run(text[pos..s]));
            tb.Inlines.Add(new Run(text[s..e]) { Foreground = Res("AccentBrush"), FontWeight = FontWeights.SemiBold });
            pos = e;
        }
        if (pos < text.Length) tb.Inlines.Add(new Run(text[pos..]));
    }

    // ---------- 고르기 / 열기 ----------

    private void Select(int index, bool preview, bool scroll = true)
    {
        if (_selected >= 0 && _selected < _rows.Count) _rows[_selected].Background = Brushes.Transparent;
        _selected = index;
        if (index < 0 || index >= _rows.Count) { _selected = -1; return; }

        var row = _rows[index];
        row.Background = Res("HoverBrush");
        if (scroll) row.BringIntoView(new Rect(0, -24, row.ActualWidth, row.ActualHeight + 48));
        if (preview) Previewed?.Invoke(_hits[index]);
    }

    private void Move(int delta)
    {
        if (_hits.Count == 0) return;
        int next = _selected < 0 ? (delta > 0 ? 0 : _hits.Count - 1) : Math.Clamp(_selected + delta, 0, _hits.Count - 1);
        Select(next, preview: true);
    }

    private void Open(int index)
    {
        if (index < 0 || index >= _hits.Count) return;
        Opened?.Invoke(_hits[index]);
    }

    public void OpenSelectedForTest() => Open(_selected < 0 ? 0 : _selected);

    // ---------- 입력 ----------

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateHint();
        _debounce.Stop();
        _debounce.Start();
    }

    private void QueryBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e) => UpdateHint();

    private void UpdateHint()
    {
        bool hasText = QueryBox.Text.Length > 0;
        QueryHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        ClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        bool focused = QueryBox.IsKeyboardFocused;
        BoxBorder.BorderBrush = Res(focused ? "AccentLineBrush" : "LineBrush");
        SearchIcon.Foreground = Res(focused ? "AccentBrush" : "MutedBrush");
    }

    private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(8); break;
            case Key.PageUp: Move(-8); break;
            case Key.Enter:
                // 치자마자 Enter: 기다리는 검색부터 끝내고 첫 결과
                if (_debounce.IsEnabled) { _debounce.Stop(); Refresh(); }
                Open(_selected < 0 ? 0 : _selected);
                break;
            case Key.Escape:
                if (QueryBox.Text.Length > 0) QueryBox.Clear();
                else CloseRequested?.Invoke();
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        QueryBox.Clear();
        FocusQuery();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void BoxBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        QueryBox.Focus();
        e.Handled = true;
    }

    private Brush Res(string key) => (Brush)FindResource(key);
}
