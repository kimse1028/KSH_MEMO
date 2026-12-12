using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 오른쪽에 펼쳐지는 날짜별 할 일 패널
public partial class DayPanel : UserControl
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    public DateOnly Date { get; private set; }
    public ObservableCollection<TodoItem> Items { get; } = new();          // 이 날 만든 할 일

    // 이전 날부터 이어지는 할 일. 원래 날짜에 저장된 객체를 그대로 보여줌(복사 아님)
    public ObservableCollection<TodoItem> CarriedItems { get; } = new();

    private bool _hasDate;
    private bool _loading;

    // 삭제 되돌리기
    private (TodoItem Item, bool WasOwn, int OwnIndex, (DateOnly Date, int Index)? Origin)? _undo;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public event Action? CollapseRequested;
    public event Action<int>? DayNavigateRequested;   // -1 전날, +1 다음날

    public bool CanUndo => _undo != null;   // 되돌리기 알림이 떠 있는 동안 (Ctrl+Z)

    public DayPanel()
    {
        InitializeComponent();
        Items.CollectionChanged += Items_CollectionChanged;
        CarriedItems.CollectionChanged += (_, _) => UpdateSummary();
        _undoTimer.Tick += (_, _) => HideUndo();
        _placeTimer.Tick += (_, _) => FlushPlacement();

        ListStack.PreviewMouseMove += ListStack_PreviewMouseMove;
        ListStack.PreviewMouseLeftButtonUp += ListStack_PreviewMouseLeftButtonUp;
        ListStack.LostMouseCapture += (_, _) => { if (IsDragging && !_dropping && _drag?.Simulated == false) EndDrag(apply: false); };
        _autoScroll.Tick += AutoScroll_Tick;
    }

    // ---------- 날짜 불러오기 / 저장 ----------

    // direction: 이전 날짜면 -1, 다음 날짜면 +1 (내용이 그 방향에서 밀려 들어옴), 0이면 애니메이션 없음
    public void Load(DateOnly date, int direction = 0)
    {
        if (_drag != null) ResetDrag();
        Commit(); // 보고 있던 날짜 먼저 저장
        HideUndo();
        _placeTimer.Stop();
        _pendingPlace.Clear();

        _loading = true;
        foreach (var old in Items.Concat(CarriedItems))
        {
            old.PropertyChanged -= Item_PropertyChanged;
            old.IsExpanded = false;
        }
        Items.Clear();
        CarriedItems.Clear();
        NewItemBox.Text = "";

        Date = date;
        _hasDate = true;
        UpdateHeader();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var (carried, own) = TodoStore.GetDayView(date, today);
        // 이어지는 일: 끌어서 정한 순서(CarryRank)가 있으면 그 순서, 없으면 날짜 순 (v2.6)
        carried = carried.OrderBy(i => i.CarryRank ?? int.MaxValue).ToList();
        // 끝낸 일은 각 묶음 맨 아래 (남은 일이 위에 모이게). 순서는 그대로 유지한 채 나누기만 함
        carried = DoneLast(carried);
        own = DoneLast(own);

        foreach (var item in carried)
        {
            // 상태 줄 끝 " · 2일째", 마우스 올리면 "12/10부터 이어지는 일"
            var origin = TodoStore.FindOrigin(item) ?? date;
            int nth = date.DayNumber - origin.DayNumber + 1;
            item.CarryTip = $"{origin.ToString("M/d", CultureInfo.InvariantCulture)}부터 이어지는 일";
            item.CarryText = $"{nth}일째";
            item.PropertyChanged += Item_PropertyChanged;
            CarriedItems.Add(item);
        }
        foreach (var item in own)
        {
            item.CarryText = null;
            item.PropertyChanged += Item_PropertyChanged;
            Items.Add(item);
        }
        _loading = false;
        UpdateSummary();
        ListScroll.ScrollToTop();

        if (direction != 0) AnimateList(direction);
    }

    private static List<TodoItem> DoneLast(List<TodoItem> list)
        => list.Where(i => i.Status != TodoStatus.Done).Concat(list.Where(i => i.Status == TodoStatus.Done)).ToList();

    // 같은 날짜 다시 계산 (자정 지났을 때 등)
    public void Reload()
    {
        if (_hasDate) Load(Date);
    }

    private void AnimateList(int direction)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(180);
        ListShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(direction > 0 ? 14 : -14, 0, duration) { EasingFunction = ease });
        ListStack.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, duration));
    }

    // 머리: "12월 11일" / "금요일 · 오늘"
    private void UpdateHeader()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateText.Text = Date.Year == today.Year ? Date.ToString("M월 d일", Ko) : Date.ToString("yyyy년 M월 d일", Ko);

        int diff = Date.DayNumber - today.DayNumber;
        string relative = diff switch
        {
            0 => "오늘",
            -1 => "어제",
            1 => "내일",
            < 0 => $"{-diff}일 전",
            _ => $"{diff}일 후"
        };
        SubText.Text = $"{Date.ToString("dddd", Ko)} · {relative}";
        OwnHeader.Text = diff == 0 ? "오늘 할 일" : "이 날 할 일";
    }

    // 이 패널 내용을 저장소에 반영하고 파일 저장
    public void Commit()
    {
        if (!_hasDate || _loading) return;
        // 제목 빈 항목은 저장 안 함
        TodoStore.SetItems(Date, Items.Where(i => !string.IsNullOrWhiteSpace(i.Title)).ToList());
        TodoStore.Save();
    }

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateSummary();
        Commit();
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 저장 시점: 상태 버튼 누를 때(Status_Click), 제목/메모 입력칸에서 빠져나올 때
        if (e.PropertyName is nameof(TodoItem.Status) or nameof(TodoItem.Title))
            UpdateSummary();
    }

    // 목록이 넘칠 때 위/아래 가장자리를 흐리게: 더 있다는 신호 (스크롤 막대만으로는 잘 안 보임)
    private void ListScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        const double fade = 18;
        double h = ListScroll.ActualHeight;
        bool more = ListScroll.ScrollableHeight > 0.5;
        bool top = more && ListScroll.VerticalOffset > 0.5;
        bool bottom = more && ListScroll.VerticalOffset < ListScroll.ScrollableHeight - 0.5;
        if ((!top && !bottom) || h <= fade * 2)
        {
            ListScroll.OpacityMask = null;
            return;
        }

        double f = fade / h;
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(top ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, f));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
        mask.GradientStops.Add(new GradientStop(bottom ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        ListScroll.OpacityMask = mask;
    }

    // 진행률 막대 + "5개 중 2개 완료 · 1개 진행 중 · 1개 홀드"
    private void UpdateSummary()
    {
        var all = CarriedItems.Concat(Items).ToList();
        int total = all.Count;
        int done = all.Count(i => i.Status == TodoStatus.Done);
        int doing = all.Count(i => i.Status == TodoStatus.InProgress);
        int held = all.Count(i => i.Status == TodoStatus.Hold);

        ProgressArea.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Visibility = ProgressArea.Visibility;
        EmptyState.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        Mascot.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;   // v2.8.1: 다시 보임 (v2.2~2.8: 주석 처리로 숨김)

        if (total > 0)
        {
            DoneCol.Width = new GridLength(done, GridUnitType.Star);
            DoingCol.Width = new GridLength(doing, GridUnitType.Star);
            HoldCol.Width = new GridLength(held, GridUnitType.Star);
            RestCol.Width = new GridLength(total - done - doing - held, GridUnitType.Star);

            string text = done == total ? $"{total}개 모두 완료" : $"{total}개 중 {done}개 완료";
            if (doing > 0) text += $" · {doing}개 진행 중";
            if (held > 0) text += $" · {held}개 홀드";
            SummaryText.Text = text;
        }

        // 이어지는 일이 있을 때만 두 묶음 머리글 표시
        bool hasCarried = CarriedItems.Count > 0;
        CarriedHeader.Text = $"이어지는 일 · {CarriedItems.Count}";
        CarriedHeader.Visibility = hasCarried ? Visibility.Visible : Visibility.Collapsed;
        OwnHeader.Visibility = hasCarried ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- 바로 입력 줄 ----------

    public void FocusNewItem()
    {
        NewItemBox.Focus();
        Keyboard.Focus(NewItemBox);
        AddRow.BringIntoView();
    }

    // 예전 이름 유지 (Ctrl+N)
    public void AddNewItem() => FocusNewItem();

    // ---------- 검색에서 열었을 때 (v2.4) ----------
    // 그 카드가 보이게 스크롤하고, 테두리를 노랗게 잠깐 빛냈다가 사라지게 함
    public void Reveal(TodoItem item)
    {
        Dispatcher.InvokeAsync(() =>
        {
            var list = Items.Contains(item) ? OwnList : CarriedItems.Contains(item) ? CarriedList : null;
            if (list?.ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter presenter) return;
            presenter.BringIntoView(new Rect(0, -24, presenter.ActualWidth, presenter.ActualHeight + 48));
            if (presenter.ContentTemplate?.FindName("Card", presenter) is not Border card) return;

            var accent = ((SolidColorBrush)FindResource("AccentBrush")).Color;
            var brush = new SolidColorBrush(accent);
            card.BorderBrush = brush;
            var fade = new ColorAnimation(Color.FromArgb(0, accent.R, accent.G, accent.B), TimeSpan.FromMilliseconds(900))
            {
                BeginTime = TimeSpan.FromMilliseconds(900),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fade.Completed += (_, _) => card.ClearValue(Border.BorderBrushProperty);   // 원래 테두리(템플릿 값)로
            brush.BeginAnimation(SolidColorBrush.ColorProperty, fade);
        }, DispatcherPriority.Loaded);
    }

    public bool ContainsForTest(TodoItem item) => Items.Contains(item) || CarriedItems.Contains(item);

    private void Add_Click(object sender, RoutedEventArgs e) => FocusNewItem();

    private void AddRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        FocusNewItem();
        e.Handled = true;
    }

    private void NewItemBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var title = NewItemBox.Text.Trim();
            if (title.Length > 0)
            {
                var item = new TodoItem { Title = title };
                item.PropertyChanged += Item_PropertyChanged;
                Items.Add(item);            // -> Commit 으로 저장
                NewItemBox.Text = "";       // 계속 이어서 입력
                AddRow.BringIntoView();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            NewItemBox.Text = "";
            FocusWindow();
            e.Handled = true;
        }
    }

    private void NewItemBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateNewItemHint();

    private void NewItemBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 입력 중이면 테두리 강조 + 아이콘 노랑
        bool focused = NewItemBox.IsKeyboardFocused;
        AddRow.BorderBrush = (Brush)FindResource(focused ? "AccentLineBrush" : "LineBrush");
        AddIcon.Foreground = (Brush)FindResource(focused ? "AccentBrush" : "MutedBrush");
        UpdateNewItemHint();
    }

    private void UpdateNewItemHint()
    {
        NewItemHint.Visibility = NewItemBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        NewItemHint.Text = NewItemBox.IsKeyboardFocused ? "적고 Enter" : "새 할 일";
    }

    // ---------- 머리 버튼 ----------

    // 머리(날짜 줄) 빈 곳을 잡고 끌면 창 이동
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow w) w.BeginDrag(e);
    }

    private void PrevDay_Click(object sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(-1);
    private void NextDay_Click(object sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(1);
    private void Collapse_Click(object sender, RoutedEventArgs e) => CollapseRequested?.Invoke();

    // ---------- 카드 ----------

    private void Status_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TodoItem item } button)
        {
            item.MoveNext();   // 상태 변경 + 실행 기록 추가
            Commit();
            Bounce(button);
            SchedulePlacement(item);
        }
    }

    // ---------- 끝낸 일은 묶음 맨 아래로 ----------
    // 누르자마자 옮기면 체크된 걸 못 보고 카드가 사라진 듯 보여서, 0.6초 뒤에 옮김 (미리 알림 앱처럼)
    // 대기로 되돌리면 끝낸 일들 바로 위로 올라옴
    private readonly DispatcherTimer _placeTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly HashSet<TodoItem> _pendingPlace = new();

    private void SchedulePlacement(TodoItem item)
    {
        _pendingPlace.Add(item);
        _placeTimer.Stop();
        _placeTimer.Start();
    }

    private void FlushPlacement()
    {
        _placeTimer.Stop();
        foreach (var item in _pendingPlace.ToList()) PlaceByStatus(item);
        _pendingPlace.Clear();
    }

    private void PlaceByStatus(TodoItem item)
    {
        var list = Items.Contains(item) ? Items : CarriedItems.Contains(item) ? CarriedItems : null;
        if (list == null) return;
        int from = list.IndexOf(item);
        int to;
        if (item.Status == TodoStatus.Done)
        {
            // 아래에 아직 안 끝난 일이 있을 때만 맨 아래로
            if (!list.Skip(from + 1).Any(i => i.Status != TodoStatus.Done)) return;
            to = list.Count - 1;
        }
        else
        {
            // 위에 끝낸 일이 있으면 그 끝낸 일들 바로 위로
            int firstDone = -1;
            for (int i = 0; i < from; i++)
                if (list[i].Status == TodoStatus.Done) { firstDone = i; break; }
            if (firstDone < 0) return;
            to = firstDone;
        }
        list.Move(from, to);   // 이 날 할 일은 CollectionChanged -> 저장, 이어진 일은 보여주는 순서만
    }

    // 상태 버튼 누른 느낌: 살짝 줄었다가 튕기듯 원래 크기로
    private static void Bounce(UIElement target)
    {
        var scale = new ScaleTransform(0.82, 0.82);
        target.RenderTransform = scale;
        var anim = new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    // 펼치기 버튼 또는 상태 줄 클릭: 메모/기록 펼치기
    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
            item.IsExpanded = !item.IsExpanded;
    }

    private void StatusLine_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
        {
            item.IsExpanded = !item.IsExpanded;
            e.Handled = true;
        }
    }

    // 접힌 카드의 메모 글자를 누르면: 펼치고 같은 자리 입력칸에 커서 (글 끝)
    private void MemoView_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TodoItem item } view) return;
        e.Handled = true;
        item.IsExpanded = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (view.Parent is Panel area && area.Children.OfType<TextBox>().FirstOrDefault() is { } box)
            {
                box.Focus();
                box.CaretIndex = box.Text.Length;
            }
        }), DispatcherPriority.Loaded);
    }

    private void MemoBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_loading) Commit();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
            RemoveCard(item, showUndo: true);
    }

    // 카드 삭제. 이어진 일이면 원래 날짜에서 지움 (모든 날에서 사라짐)
    private void RemoveCard(TodoItem item, bool showUndo)
    {
        item.PropertyChanged -= Item_PropertyChanged;
        item.IsExpanded = false;

        int ownIndex = Items.IndexOf(item);
        if (ownIndex >= 0)
        {
            Items.RemoveAt(ownIndex);   // -> CollectionChanged -> Commit
            if (showUndo) ShowUndo(item, wasOwn: true, ownIndex, null);
            return;
        }
        if (CarriedItems.Remove(item))
        {
            var origin = TodoStore.RemoveItem(item);
            TodoStore.Save();
            if (showUndo) ShowUndo(item, wasOwn: false, -1, origin);
        }
    }

    private void ShowUndo(TodoItem item, bool wasOwn, int ownIndex, (DateOnly Date, int Index)? origin)
    {
        _undo = (item, wasOwn, ownIndex, origin);
        var title = item.Title.Length > 14 ? item.Title[..14] + "…" : item.Title;
        UndoText.Text = $"'{title}' 삭제함";
        UndoToast.Visibility = Visibility.Visible;
        UndoToast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    private void HideUndo()
    {
        _undoTimer.Stop();
        _undo = null;
        UndoToast.Visibility = Visibility.Collapsed;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    public void Undo()
    {
        if (_undo is not { } u) return;
        HideUndo();

        if (u.WasOwn)
        {
            u.Item.PropertyChanged += Item_PropertyChanged;
            Items.Insert(Math.Clamp(u.OwnIndex, 0, Items.Count), u.Item);   // -> Commit
        }
        else if (u.Origin is { } o)
        {
            TodoStore.InsertItem(o.Date, o.Index, u.Item);
            TodoStore.Save();
            Reload();
        }
    }

    // ---------- 키보드 ----------

    private void FocusWindow()
    {
        Keyboard.ClearFocus();
        Window.GetWindow(this)?.Focus();   // 방향키 단축키가 다시 먹도록 창으로 포커스
    }

    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            FocusWindow();   // 입력 끝 -> LostKeyboardFocus에서 저장
            e.Handled = true;
        }
    }

    private void TitleBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_loading) return; // 날짜 바꾸는 중에 사라지는 입력칸은 무시
        if (sender is TextBox { DataContext: TodoItem item })
        {
            // 제목을 다 지우고 빠져나오면 삭제 (되돌리기 가능)
            if (string.IsNullOrWhiteSpace(item.Title))
            {
                RemoveCard(item, showUndo: false);
                return;
            }
            item.Title = item.Title.Trim();
            Commit();
        }
    }

    // 패널 안 입력칸 공통 키 처리
    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox box) return;

        // 한글 입력 중이면 실제 키는 ImeProcessedKey, Alt 조합이면 SystemKey에 들어 있음
        var key = e.Key switch
        {
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.System => e.SystemKey,
            _ => e.Key
        };

        // Alt + ↑/↓ : 할 일 순서 바꾸기 (이 날 할 일 안에서)
        if (Keyboard.Modifiers == ModifierKeys.Alt && (key == Key.Up || key == Key.Down)
            && box.DataContext is TodoItem moving)
        {
            MoveItem(moving, key == Key.Up ? -1 : 1);
            e.Handled = true;
            return;
        }

        // 띄어쓰기 보정: 스페이스를 눌렀는데 공백이 안 들어갔으면 직접 넣어줌 (정상 입력되면 아무것도 안 함)
        if (key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            int spacesBefore = box.Text.Count(c => c == ' ');
            Dispatcher.InvokeAsync(() =>
            {
                if (!box.IsKeyboardFocused) return;
                if (box.Text.Count(c => c == ' ') > spacesBefore) return;
                int pos = box.SelectionStart;
                box.SelectedText = " ";
                box.CaretIndex = pos + 1;
            }, DispatcherPriority.Background);
        }
    }

    private void MoveItem(TodoItem item, int delta)
    {
        int from = Items.IndexOf(item);   // 이어진 일은 원래 날짜 순서를 따르므로 여기선 못 옮김
        int to = from + delta;
        if (from < 0 || to < 0 || to >= Items.Count) return;
        Items.Move(from, to);   // CollectionChanged -> Commit 으로 저장됨
    }

    // ---------- 끌어서 순서 바꾸기 (v2.6) ----------
    // 카드의 버튼이 아닌 곳 어디든 잡고 위아래로 끌기. 제목 글자 위도 됨 (누르고 움직이면 끌기, 그냥 누르면 그 자리에 커서)
    //  잡으면: 카드가 살짝 떠오름 (그림자 + 1.02배). 원래 자리는 빈칸으로 남음
    //  끄는 중: 카드가 마우스를 그대로 따라오고, 다른 카드들이 미끄러지듯 비켜나며 빈칸이 놓일 자리로 옮겨 감
    //  놓으면: 빈칸으로 착 들어가며 그림자가 사라짐. Esc 는 취소 (제자리로)
    //  목록 위/아래 끝 근처에 멈춰 있으면 계속 스크롤
    //  "이어지는 일" / "이 날 할 일" 은 각자 묶음 안에서만. 이어지는 일 순서는 CarryRank 로 저장
    // v2.0~2.5: 카드 반투명 + 놓일 자리 노란 선. 제목(입력칸)이 카드 대부분을 차지해서 실제로 잡히는 곳이 좁았고,
    //           이어지는 일은 못 옮겼고, 끝에서 멈추면 스크롤이 안 됐음 -> "잘 안 됨"

    private sealed class DragState
    {
        public TodoItem Item = null!;
        public ItemsControl List = null!;
        public ObservableCollection<TodoItem> Source = null!;
        public Point Start;                   // 누른 곳 (ListStack 좌표)
        public TextBox? PressedBox;           // 입력칸 위에서 눌렀으면: 그냥 클릭이면 여기에 커서
        public bool Simulated;                // 점검 모드 (실제 마우스 아님)
        public bool Active;                   // 끌기 시작됨
        public int From, Target;
        public readonly List<FrameworkElement> Containers = new();
        public readonly List<double> Tops = new();       // 각 카드 원래 위치 (ListStack 좌표, 카드 아래 간격 포함)
        public readonly List<double> Heights = new();
        public readonly List<TranslateTransform?> Shifts = new();
        public readonly List<double> ShiftTo = new();
        public double GrabOffset;             // 카드 위쪽에서 누른 곳까지
        public double LastStackY;             // 마지막 마우스 위치 (ListStack 좌표)
        public Border? Ghost;                 // 떠오른 카드 (DragLayer 위)
        public ScaleTransform? Lift;
        public DropShadowEffect? Shadow;
    }

    private DragState? _drag;
    private bool _dropping;   // 놓는 애니메이션 중 (그동안은 새로 잡지 않음)
    private readonly DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private static readonly Duration Quick = TimeSpan.FromMilliseconds(190);
    private static readonly IEasingFunction Ease = MakeEase();

    private static IEasingFunction MakeEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    public bool IsDragging => _drag?.Active == true;

    private void Card_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_dropping || IsDragging) { e.Handled = true; return; }
        _drag = null;
        if (sender is not FrameworkElement { DataContext: TodoItem item } card) return;
        var source = Items.Contains(item) ? Items : CarriedItems.Contains(item) ? CarriedItems : null;
        if (source == null || source.Count < 2) return;   // 혼자면 옮길 곳이 없음

        var origin = e.OriginalSource as DependencyObject;
        if (FindUp<ButtonBase>(origin, card) != null) return;   // 버튼은 버튼대로

        TextBox? box = null;
        if (FindUp<TextBoxBase>(origin, card) is { } input)
        {
            if (input.IsKeyboardFocusWithin || input is not TextBox tb) return;   // 고치는 중이면 글자 선택이 먼저
            box = tb;
            e.Handled = true;   // 입력칸이 바로 커서/선택을 시작하지 않게. 그냥 클릭이면 놓을 때 커서를 넣어줌
        }

        _drag = new DragState
        {
            Item = item, Source = source, List = source == Items ? OwnList : CarriedList,
            Start = e.GetPosition(ListStack), PressedBox = box
        };
        if (box != null) ListStack.CaptureMouse();   // 눌린 채 밖으로 나가도 끌기 시작/클릭 판단이 되게
    }

    private static T? FindUp<T>(DependencyObject? d, DependencyObject stop) where T : class
    {
        while (d != null && d != stop)
        {
            if (d is T found) return found;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private void ListStack_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_drag == null || _drag.Simulated) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            if (_drag.Active) EndDrag(apply: true);
            else ClearPending();
            return;
        }

        var p = e.GetPosition(ListStack);
        if (!_drag.Active)
        {
            if (Math.Abs(p.Y - _drag.Start.Y) < 4 && Math.Abs(p.X - _drag.Start.X) < 6) return;
            if (!BeginDrag()) { ClearPending(); return; }
        }
        UpdateDrag(p.Y);
        e.Handled = true;
    }

    private void ListStack_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == null || _drag.Simulated) return;
        if (_drag.Active)
        {
            EndDrag(apply: true);
            e.Handled = true;   // 끈 뒤에 상태 줄/메모의 "눌러서 펼치기"가 같이 일어나지 않게
            return;
        }

        // 입력칸 위에서 그냥 클릭: 그 자리에 커서
        var box = _drag.PressedBox;
        ClearPending();
        if (box != null)
        {
            box.Focus();
            box.CaretIndex = CaretFromPoint(box, e.GetPosition(box));
            e.Handled = true;
        }
    }

    private static int CaretFromPoint(TextBox box, Point p)
    {
        int i = box.GetCharacterIndexFromPoint(p, snapToText: true);
        if (i < 0) return box.Text.Length;
        var r = box.GetRectFromCharacterIndex(i);
        var next = box.GetRectFromCharacterIndex(Math.Min(i + 1, box.Text.Length));
        bool sameLine = Math.Abs(next.Top - r.Top) < 1 && next.Left > r.Left;
        double mid = sameLine ? (r.Left + next.Left) / 2 : r.Left + 4;
        return p.X > mid ? Math.Min(i + 1, box.Text.Length) : i;
    }

    private void ClearPending()
    {
        if (ListStack.IsMouseCaptured) ListStack.ReleaseMouseCapture();
        _drag = null;
    }

    // 끌기 시작: 카드 자리 기록, 떠오른 카드(사진)를 DragLayer 에 띄우고 원래 카드는 빈칸으로
    private bool BeginDrag()
    {
        var d = _drag!;
        d.From = d.Source.IndexOf(d.Item);
        if (d.From < 0) return false;
        for (int i = 0; i < d.Source.Count; i++)
        {
            if (d.List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) return false;
            d.Containers.Add(c);
            d.Tops.Add(c.TranslatePoint(new Point(0, 0), ListStack).Y);
            d.Heights.Add(c.ActualHeight);
        }
        var container = d.Containers[d.From];
        if ((container as ContentPresenter)?.ContentTemplate?.FindName("Card", container) is not Border card) return false;

        d.Active = true;
        d.Target = d.From;
        d.GrabOffset = d.Start.Y - d.Tops[d.From];
        if (!d.Simulated && !ListStack.IsMouseCaptured) ListStack.CaptureMouse();
        card.UpdateLayout();   // 마우스를 잡아서(capture) 꺼진 hover 표시(휴지통 등)를 반영한 뒤 사진

        // 떠오른 카드: 카드 사진 + 그림자. 2배 해상도로 찍어서 글자가 흐려지지 않게
        double w = card.ActualWidth, h = card.ActualHeight;
        var shot = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2), 192, 192, PixelFormats.Pbgra32);
        shot.Render(card);
        shot.Freeze();
        d.Lift = new ScaleTransform(1, 1);
        d.Shadow = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 7, Direction = 270, Color = Colors.Black, Opacity = 0 };
        d.Ghost = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(10),
            Background = new ImageBrush(shot) { Stretch = Stretch.Fill },
            BorderBrush = (Brush)FindResource("PressedBrush"), BorderThickness = new Thickness(1),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = d.Lift, Effect = d.Shadow,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(d.Ghost, BitmapScalingMode.HighQuality);
        var at = card.TranslatePoint(new Point(0, 0), DragLayer);
        Canvas.SetLeft(d.Ghost, at.X);
        Canvas.SetTop(d.Ghost, at.Y);
        DragLayer.Children.Add(d.Ghost);

        // 원래 카드는 빈칸 (자리는 그대로 차지), 나머지 카드는 비켜날 준비
        container.Opacity = 0;
        for (int i = 0; i < d.Containers.Count; i++)
        {
            TranslateTransform? t = null;
            if (i != d.From)
            {
                t = new TranslateTransform();
                d.Containers[i].RenderTransform = t;
            }
            d.Shifts.Add(t);
            d.ShiftTo.Add(0);
        }

        d.Lift.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.02, Quick) { EasingFunction = Ease });
        d.Lift.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.02, Quick) { EasingFunction = Ease });
        d.Shadow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.55, Quick));
        if (!d.Simulated)
        {
            Mouse.OverrideCursor = Cursors.SizeNS;
            _autoScroll.Start();
        }
        return true;
    }

    // stackY: 마우스 위치 (ListStack 좌표). 떠오른 카드는 마우스를 그대로 따라가고(묶음 위/아래 끝을 조금만 넘게),
    // 카드 가운데가 다른 카드 가운데를 넘으면 그 카드가 반대쪽으로 비켜남
    private void UpdateDrag(double stackY)
    {
        var d = _drag;
        if (d?.Active != true || d.Ghost == null) return;
        d.LastStackY = stackY;

        double h = d.Heights[d.From];
        double minTop = d.Tops[0] - 6;
        double maxTop = d.Tops[^1] + d.Heights[^1] - h + 6;
        double top = Math.Clamp(stackY - d.GrabOffset, minTop, maxTop);   // ListStack 좌표

        double layerOffset = ListStack.TranslatePoint(new Point(0, 0), DragLayer).Y;
        Canvas.SetTop(d.Ghost, top + layerOffset);

        double center = top + h / 2;
        int target = d.From;
        for (int i = d.From + 1; i < d.Tops.Count; i++)
            if (center > d.Tops[i] + d.Heights[i] / 2) target = i;
        for (int i = d.From - 1; i >= 0; i--)
            if (center < d.Tops[i] + d.Heights[i] / 2) target = i;

        if (target == d.Target) return;
        d.Target = target;
        for (int i = 0; i < d.Shifts.Count; i++)
        {
            if (d.Shifts[i] is not { } t) continue;
            double to = target > d.From && i > d.From && i <= target ? -h
                      : target < d.From && i >= target && i < d.From ? h
                      : 0;
            if (Math.Abs(d.ShiftTo[i] - to) < 0.1) continue;
            d.ShiftTo[i] = to;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(170)) { EasingFunction = Ease });
        }
    }

    // 목록 위/아래 끝 근처에 있으면 계속 스크롤 (가까울수록 빠르게)
    private void AutoScroll_Tick(object? sender, EventArgs e)
    {
        if (_drag?.Active != true || _dropping) { _autoScroll.Stop(); return; }
        const double zone = 40;
        double y = Mouse.GetPosition(ListScroll).Y;
        double speed = y < zone ? -(zone - Math.Max(y, -zone)) / zone * 14
                     : y > ListScroll.ActualHeight - zone ? (y - (ListScroll.ActualHeight - zone)) / zone * 14
                     : 0;
        if (Math.Abs(speed) < 0.5) return;
        double before = ListScroll.VerticalOffset;
        ListScroll.ScrollToVerticalOffset(Math.Clamp(before + speed, 0, ListScroll.ScrollableHeight));
        ListScroll.UpdateLayout();
        if (Math.Abs(ListScroll.VerticalOffset - before) > 0.1) UpdateDrag(Mouse.GetPosition(ListStack).Y);
    }

    public void CancelDrag() { if (IsDragging) EndDrag(apply: false); }

    // 놓기: 떠오른 카드가 빈칸 자리로 내려앉은 뒤(0.19초) 실제 순서를 바꿈. 취소면 원래 자리로
    private void EndDrag(bool apply)
    {
        var d = _drag;
        if (d?.Active != true || d.Ghost == null) { ClearPending(); return; }
        _dropping = true;   // 먼저 켜야 함: 아래 ReleaseMouseCapture -> LostMouseCapture 에서 다시 취소로 들어오지 않게
        _autoScroll.Stop();
        Mouse.OverrideCursor = null;
        if (ListStack.IsMouseCaptured) ListStack.ReleaseMouseCapture();

        int to = apply ? d.Target : d.From;
        if (!apply)
            for (int i = 0; i < d.Shifts.Count; i++)
                d.Shifts[i]?.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Quick) { EasingFunction = Ease });

        double h = d.Heights[d.From];
        double finalTop = to > d.From ? d.Tops[to] + d.Heights[to] - h : d.Tops[to];
        double layerOffset = ListStack.TranslatePoint(new Point(0, 0), DragLayer).Y;

        var land = new DoubleAnimation(finalTop + layerOffset, Quick) { EasingFunction = Ease };
        land.Completed += (_, _) => FinishDrop(d, to);
        d.Ghost.BeginAnimation(Canvas.TopProperty, land);
        d.Lift!.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, Quick) { EasingFunction = Ease });
        d.Lift.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, Quick) { EasingFunction = Ease });
        d.Shadow!.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, Quick));
    }

    private void FinishDrop(DragState d, int to)
    {
        if (_drag != d) return;   // 그사이 다른 날짜로 바뀌어 정리됨 (ResetDrag)
        // 화면 그대로 두고 실제 순서만 바꿈: 비켜난 위치/빈칸을 모두 풀고 같은 프레임에 Move -> 튀지 않음
        DragLayer.Children.Remove(d.Ghost);
        for (int i = 0; i < d.Containers.Count; i++)
        {
            var c = d.Containers[i];
            d.Shifts[i]?.BeginAnimation(TranslateTransform.YProperty, null);
            c.ClearValue(RenderTransformProperty);
            c.ClearValue(OpacityProperty);
        }
        _drag = null;
        _dropping = false;
        if (to != d.From) MoveWithin(d.Source, d.From, to);
    }

    // 애니메이션 없이 바로 정리 (끄는 중에 날짜가 바뀔 때)
    private void ResetDrag()
    {
        var d = _drag;
        _drag = null;   // 먼저 비워야 함: 아래 ReleaseMouseCapture -> LostMouseCapture 에서 취소로 들어오지 않게
        _dropping = false;
        _autoScroll.Stop();
        if (d?.Active == true && !d.Simulated) Mouse.OverrideCursor = null;
        if (ListStack.IsMouseCaptured) ListStack.ReleaseMouseCapture();
        if (d == null) return;
        if (d.Ghost != null)
        {
            d.Ghost.BeginAnimation(Canvas.TopProperty, null);
            DragLayer.Children.Remove(d.Ghost);
        }
        foreach (var c in d.Containers)
        {
            c.ClearValue(RenderTransformProperty);
            c.ClearValue(OpacityProperty);
        }
    }

    private void MoveWithin(ObservableCollection<TodoItem> source, int from, int to)
    {
        source.Move(from, to);   // 이 날 할 일: CollectionChanged -> Commit 으로 저장
        if (source == CarriedItems)
        {
            // 이어지는 일은 각자 원래 날짜에 저장돼 있으니 순서를 따로 기억 (다른 날에서도 같은 순서)
            for (int i = 0; i < CarriedItems.Count; i++) CarriedItems[i].CarryRank = i;
            TodoStore.Save();
        }
    }

    // dropIndex: 옮기기 전 목록 기준 "이 번호 카드 앞" (Count면 맨 끝)
    private void ApplyDrop(TodoItem item, int dropIndex)
    {
        int from = Items.IndexOf(item);
        if (from < 0 || dropIndex < 0) return;
        int to = dropIndex > from ? dropIndex - 1 : dropIndex;
        to = Math.Clamp(to, 0, Items.Count - 1);
        if (to != from) Items.Move(from, to);   // CollectionChanged -> 저장
    }

    // 점검 모드: 실제 마우스 없이 item 카드 가운데를 잡고 dy 만큼 끈 상태로 만듦
    public bool StartDragForTest(TodoItem item, double dy)
    {
        var source = Items.Contains(item) ? Items : CarriedItems.Contains(item) ? CarriedItems : null;
        if (source == null) return false;
        var list = source == Items ? OwnList : CarriedList;
        if (list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement c) return false;
        var center = c.TranslatePoint(new Point(c.ActualWidth / 2, c.ActualHeight / 2), ListStack);
        _drag = new DragState { Item = item, Source = source, List = list, Start = center, Simulated = true };
        if (!BeginDrag()) { _drag = null; return false; }
        UpdateDrag(center.Y + dy);
        return true;
    }

    public void EndDragForTest(bool apply) => EndDrag(apply);
    public int DragTargetForTest => _drag?.Target ?? -1;
    public IReadOnlyList<TodoItem> CarriedItemsForTest => CarriedItems;

    // ---------- 점검(스냅샷) 모드용 ----------

    public void SetExpanded(int index, bool expanded)
    {
        var all = CarriedItems.Concat(Items).ToList();
        if (index >= 0 && index < all.Count) all[index].IsExpanded = expanded;
    }

    public void AddForTest(string title)
    {
        NewItemBox.Text = title;
        var item = new TodoItem { Title = title };
        item.PropertyChanged += Item_PropertyChanged;
        Items.Add(item);
        NewItemBox.Text = "";
    }

    public TodoItem? LastOwnItem => Items.LastOrDefault();

    public void CycleForTest(TodoItem item)
    {
        item.MoveNext();
        Commit();
        SchedulePlacement(item);
    }

    public IReadOnlyList<TodoItem> OwnItemsForTest => Items;
    public void FlushPlacementForTest() => FlushPlacement();
    public void DropForTest(TodoItem item, int dropIndex) => ApplyDrop(item, dropIndex);

    public void DeleteForTest(TodoItem item) => RemoveCard(item, showUndo: true);
}
