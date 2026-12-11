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
        ListStack.LostMouseCapture += (_, _) => { if (_dragging) EndDrag(apply: false); };
    }

    // ---------- 날짜 불러오기 / 저장 ----------

    // direction: 이전 날짜면 -1, 다음 날짜면 +1 (내용이 그 방향에서 밀려 들어옴), 0이면 애니메이션 없음
    public void Load(DateOnly date, int direction = 0)
    {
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

    // 진행률 막대 + "5개 중 2개 완료 · 1개 진행 중"
    private void UpdateSummary()
    {
        var all = CarriedItems.Concat(Items).ToList();
        int total = all.Count;
        int done = all.Count(i => i.Status == TodoStatus.Done);
        int doing = all.Count(i => i.Status == TodoStatus.InProgress);

        ProgressArea.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Visibility = ProgressArea.Visibility;
        EmptyState.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Mascot.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;   // v2.2: 패널 하루 숨김

        if (total > 0)
        {
            DoneCol.Width = new GridLength(done, GridUnitType.Star);
            DoingCol.Width = new GridLength(doing, GridUnitType.Star);
            RestCol.Width = new GridLength(total - done - doing, GridUnitType.Star);

            string text = done == total ? $"{total}개 모두 완료" : $"{total}개 중 {done}개 완료";
            if (doing > 0) text += $" · {doing}개 진행 중";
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

    // ---------- 끌어서 순서 바꾸기 (이 날 할 일만) ----------
    // 카드의 입력칸/버튼이 아닌 곳(왼쪽 손잡이, 상태 줄, 메모 글자, 여백)을 잡고 위아래로 끌면 놓일 자리에 노란 선이 보임.
    // 이어진 일은 원래 날짜의 순서를 따르므로 못 옮김. 키보드로는 입력 중 Alt+↑↓
    private TodoItem? _dragItem;
    private FrameworkElement? _dragCard;
    private Point _dragStart;
    private bool _dragging;
    private int _dropIndex = -1;

    private void Card_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragItem = null;
        if (sender is not FrameworkElement { DataContext: TodoItem item } card || !Items.Contains(item)) return;
        if (IsInteractive(e.OriginalSource as DependencyObject, card)) return;
        _dragItem = item;
        _dragCard = card;
        _dragStart = e.GetPosition(ListStack);
    }

    // 입력칸이나 버튼 위에서 누른 건 끌기가 아님 (글자 선택, 버튼 누르기)
    private static bool IsInteractive(DependencyObject? d, DependencyObject stop)
    {
        while (d != null && d != stop)
        {
            if (d is TextBoxBase or ButtonBase) return true;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void ListStack_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragItem == null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            if (_dragging) EndDrag(apply: false);
            _dragItem = null;
            return;
        }

        if (!_dragging)
        {
            var p = e.GetPosition(ListStack);
            if (Math.Abs(p.Y - _dragStart.Y) < 5 && Math.Abs(p.X - _dragStart.X) < 5) return;
            _dragging = true;
            ListStack.CaptureMouse();
            if (_dragCard != null) _dragCard.Opacity = 0.45;
            Cursor = Cursors.SizeNS;
        }

        UpdateDrop(e.GetPosition(DragLayer));

        // 목록 위/아래 끝에 가까우면 천천히 스크롤
        double y = e.GetPosition(ListScroll).Y;
        if (y < 28) ListScroll.ScrollToVerticalOffset(ListScroll.VerticalOffset - 8);
        else if (y > ListScroll.ActualHeight - 28) ListScroll.ScrollToVerticalOffset(ListScroll.VerticalOffset + 8);
        e.Handled = true;
    }

    private void ListStack_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            EndDrag(apply: true);
            e.Handled = true;   // 끈 뒤에 상태 줄/메모의 "눌러서 펼치기"가 같이 일어나지 않게
        }
        _dragItem = null;
    }

    // 마우스 위치로 놓일 자리 계산: 카드 가운데보다 위면 그 카드 앞
    private void UpdateDrop(Point p)
    {
        int index = Items.Count;
        Rect? anchor = null;
        bool before = false;
        for (int i = 0; i < Items.Count; i++)
        {
            if (OwnList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
            var r = c.TransformToVisual(DragLayer).TransformBounds(new Rect(c.RenderSize));
            anchor = r;
            if (p.Y < r.Top + (r.Height - 5) / 2) { index = i; before = true; break; }
        }

        _dropIndex = index;
        int from = _dragItem == null ? -1 : Items.IndexOf(_dragItem);
        if (anchor is not Rect a || index == from || index == from + 1)
        {
            DropLine.Visibility = Visibility.Collapsed;   // 제자리
            return;
        }
        // 카드 사이 간격(5px) 가운데에 선
        double lineY = before ? a.Top - 3.5 : a.Bottom - 3.5;
        Canvas.SetLeft(DropLine, a.Left + 8);
        Canvas.SetTop(DropLine, lineY);
        DropLine.Width = Math.Max(0, a.Width - 16);
        DropLine.Visibility = Visibility.Visible;
    }

    private void EndDrag(bool apply)
    {
        _dragging = false;
        if (ListStack.IsMouseCaptured) ListStack.ReleaseMouseCapture();
        _dragCard?.ClearValue(OpacityProperty);
        ClearValue(CursorProperty);
        DropLine.Visibility = Visibility.Collapsed;
        if (apply && _dragItem != null) ApplyDrop(_dragItem, _dropIndex);
        _dragCard = null;
        _dropIndex = -1;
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
