using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KSHNote.Services;
using StickyTodo.Models;
using StickyTodo.Services;

namespace KSHNote.Views;

// 오른쪽에 펼쳐지는 날짜별 할 일 패널 (WPF 판 StickyTodo/Views/DayPanel.xaml.cs 를 옮김. 동작 규칙 같음)
// 카드 안 버튼·입력칸·끌기는 카드마다 연결하지 않고 목록(ListStack)에서 한 번에 받음 (어느 카드인지는 DataContext)
public partial class DayPanel : UserControl
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    public DateOnly Date { get; private set; }
    public ObservableCollection<TodoItem> Items { get; } = new();          // 이 날 만든 할 일

    // 이전 날부터 이어지는 할 일. 원래 날짜에 저장된 객체를 그대로 보여줌(복사 아님)
    public ObservableCollection<TodoItem> CarriedItems { get; } = new();

    private bool _hasDate;
    private bool _loading;
    private readonly TranslateTransform _listShift = new();

    // 삭제 되돌리기
    private (TodoItem Item, bool WasOwn, int OwnIndex, (DateOnly Date, int Index)? Origin)? _undo;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public event Action? CollapseRequested;
    public event Action<int>? DayNavigateRequested;   // -1 전날, +1 다음날

    public bool CanUndo => _undo != null;   // 되돌리기 알림이 떠 있는 동안 (Ctrl+Z / ⌘Z)

    public DayPanel()
    {
        InitializeComponent();
        CarriedList.ItemsSource = CarriedItems;
        OwnList.ItemsSource = Items;
        ListStack.RenderTransform = _listShift;
        ToolTip.SetTip(AddButton, $"할 일 추가 ({Platform.Shortcut("N")})");

        Items.CollectionChanged += Items_CollectionChanged;
        CarriedItems.CollectionChanged += (_, _) => UpdateSummary();
        KshVoice.Changed += UpdateSummary;   // 빈 날·다 끝냄 글자도 캐릭터 말투
        _undoTimer.Tick += (_, _) => HideUndo();

        // 카드 버튼 (상태 / 삭제 / 펼치기), 입력칸에서 빠져나올 때 저장
        ListStack.AddHandler(Button.ClickEvent, CardButton_Click);
        ListStack.AddHandler(LostFocusEvent, Card_LostFocus);
        // 끌어서 순서 바꾸기 (먼저 받음 = WPF Preview), 상태 줄·메모 누르기 (나중에 받음)
        ListStack.AddHandler(PointerPressedEvent, ListStack_PointerPressed, RoutingStrategies.Tunnel);
        ListStack.AddHandler(PointerMovedEvent, ListStack_PointerMoved, RoutingStrategies.Tunnel);
        ListStack.AddHandler(PointerReleasedEvent, ListStack_PointerReleased, RoutingStrategies.Tunnel);
        ListStack.AddHandler(PointerReleasedEvent, Card_PointerReleased);
        ListStack.PointerCaptureLost += (_, _) =>
        {
            if (IsDragging && !_dropping && _drag?.Simulated == false) EndDrag(apply: false);
        };
        AddHandler(KeyDownEvent, Panel_KeyDown, RoutingStrategies.Tunnel);

        NewItemBox.GotFocus += (_, _) => NewItemBox.PlaceholderText = "적고 Enter";
        NewItemBox.LostFocus += (_, _) => NewItemBox.PlaceholderText = "새 할 일";
        AddRow.PointerPressed += (_, e) => { FocusNewItem(); e.Handled = true; };
        Header.PointerPressed += (_, e) => MainWindow.Of(this)?.BeginDrag(e);
        ListScroll.ScrollChanged += (_, _) => UpdateFade();
        ListScroll.SizeChanged += (_, _) => UpdateFade();
        _autoScroll.Tick += AutoScroll_Tick;
    }

    // ---------- 날짜 불러오기 / 저장 ----------

    // direction: 이전 날짜면 -1, 다음 날짜면 +1 (내용이 그 방향에서 밀려 들어옴), 0이면 애니메이션 없음
    public void Load(DateOnly date, int direction = 0)
    {
        if (_drag != null) ResetDrag();
        Commit(); // 보고 있던 날짜 먼저 저장
        HideUndo();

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
        // 이어지는 일: 끌어서 정한 순서(CarryRank)가 있으면 그 순서, 없으면 날짜 순. 상태로 다시 정렬하지 않음
        carried = carried.OrderBy(i => i.CarryRank ?? int.MaxValue).ToList();

        foreach (var item in carried)
        {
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
        ListScroll.Offset = default;

        if (direction != 0) AnimateList(direction);
    }

    // 같은 날짜 다시 계산 (자정 지났을 때 등)
    public void Reload()
    {
        if (_hasDate) Load(Date);
    }

    private void AnimateList(int direction)
    {
        double from = direction > 0 ? 14 : -14;
        Tween.Run(this, ListStack, "day", 180, Tween.Linear, t =>
        {
            _listShift.X = Tween.Lerp(from, 0, Tween.EaseOut(t));
            ListStack.Opacity = Tween.Lerp(0.25, 1, t);
        });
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
        if (e.PropertyName is nameof(TodoItem.Status) or nameof(TodoItem.Title))
            UpdateSummary();
    }

    // 목록이 넘칠 때 위/아래 가장자리를 흐리게: 더 있다는 신호
    private void UpdateFade()
    {
        const double fade = 18;
        double h = ListScroll.Bounds.Height;
        double scrollable = Math.Max(0, ListScroll.Extent.Height - ListScroll.Viewport.Height);
        double offset = ListScroll.Offset.Y;
        bool more = scrollable > 0.5;
        bool top = more && offset > 0.5;
        bool bottom = more && offset < scrollable - 0.5;
        if ((!top && !bottom) || h <= fade * 2)
        {
            ListScroll.OpacityMask = null;
            return;
        }

        double f = fade / h;
        ListScroll.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(top ? Colors.Transparent : Colors.Black, 0),
                new GradientStop(Colors.Black, f),
                new GradientStop(Colors.Black, 1 - f),
                new GradientStop(bottom ? Colors.Transparent : Colors.Black, 1)
            }
        };
    }

    // 진행률 막대 + "5개 중 2개 완료 · 1개 진행 중 · 1개 홀드"
    private void UpdateSummary()
    {
        var all = CarriedItems.Concat(Items).ToList();
        int total = all.Count;
        int done = all.Count(i => i.Status == TodoStatus.Done);
        int doing = all.Count(i => i.Status == TodoStatus.InProgress);
        int held = all.Count(i => i.Status == TodoStatus.Hold);

        ProgressArea.IsVisible = total > 0;
        SummaryText.IsVisible = total > 0;
        EmptyState.IsVisible = total == 0;
        EmptyText.Text = KshVoice.Say(Date == DateOnly.FromDateTime(DateTime.Today) ? "note.empty.today" : "note.empty");
        Mascot.IsVisible = total > 0;

        if (total > 0)
        {
            var cols = ProgressArea.ColumnDefinitions;
            cols[0].Width = new GridLength(done, GridUnitType.Star);
            cols[1].Width = new GridLength(doing, GridUnitType.Star);
            cols[2].Width = new GridLength(held, GridUnitType.Star);
            cols[3].Width = new GridLength(total - done - doing - held, GridUnitType.Star);

            string text = done == total ? KshVoice.Say("note.allDone", total) : $"{total}개 중 {done}개 완료";
            if (doing > 0) text += $" · {doing}개 진행 중";
            if (held > 0) text += $" · {held}개 홀드";
            SummaryText.Text = text;
        }

        // 이어지는 일이 있을 때만 두 묶음 머리글 표시
        bool hasCarried = CarriedItems.Count > 0;
        CarriedHeader.Text = $"이어지는 일 · {CarriedItems.Count}";
        CarriedHeader.IsVisible = hasCarried;
        OwnHeader.IsVisible = hasCarried;
    }

    // ---------- 바로 입력 줄 ----------

    public void FocusNewItem()
    {
        NewItemBox.Focus();
        Dispatcher.UIThread.Post(() => AddRow.BringIntoView(), DispatcherPriority.Loaded);
    }

    // ---------- 검색에서 열었을 때 ----------
    // 그 카드가 보이게 스크롤하고, 테두리를 노랗게 잠깐 빛냈다가 사라지게 함
    public void Reveal(TodoItem item)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var list = Items.Contains(item) ? OwnList : CarriedItems.Contains(item) ? CarriedList : null;
            if (list?.ContainerFromItem(item) is not ContentPresenter presenter) return;
            presenter.BringIntoView(new Rect(0, -24, presenter.Bounds.Width, presenter.Bounds.Height + 48));
            if (presenter.Child is not Border card) return;

            var accent = ThemeManager.Brush("AccentBrush") is ISolidColorBrush sb ? sb.Color : Colors.Orange;
            card.BorderBrush = new SolidColorBrush(accent);
            Tween.Run(this, card, "reveal", 900, Tween.EaseIn,
                t => card.BorderBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * (1 - t)), accent.R, accent.G, accent.B)),
                () => card.BorderBrush = Brushes.Transparent, delayMs: 900);
        }, DispatcherPriority.Loaded);
    }

    public bool ContainsForTest(TodoItem item) => Items.Contains(item) || CarriedItems.Contains(item);

    private void Add_Click(object? sender, RoutedEventArgs e) => FocusNewItem();

    private void AddFromNewItemBox()
    {
        var title = (NewItemBox.Text ?? "").Trim();
        if (title.Length == 0) return;
        var item = new TodoItem { Title = title };
        item.PropertyChanged += Item_PropertyChanged;
        Items.Add(item);            // -> Commit 으로 저장
        NewItemBox.Text = "";       // 계속 이어서 입력
        Dispatcher.UIThread.Post(() => AddRow.BringIntoView(), DispatcherPriority.Loaded);
    }

    // ---------- 머리 버튼 ----------

    private void PrevDay_Click(object? sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(-1);
    private void NextDay_Click(object? sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(1);
    private void Collapse_Click(object? sender, RoutedEventArgs e) => CollapseRequested?.Invoke();

    // ---------- 카드 ----------

    private void CardButton_Click(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { DataContext: TodoItem item } button) return;
        if (button.Classes.Contains("status"))
        {
            item.MoveNext();   // 상태 변경 + 실행 기록 추가
            Commit();
            Bounce(button);
            // 상태가 바뀌어도 카드 자리는 그대로 (사용자: "멋대로 움직여서 불편"). 순서는 끌어서 정한 대로만
        }
        else if (button.Classes.Contains("expand"))
        {
            item.IsExpanded = !item.IsExpanded;
        }
        else if (button.Classes.Contains("delete"))
        {
            RemoveCard(item, showUndo: true);
        }
        else return;
        e.Handled = true;
    }

    // 상태 버튼 누른 느낌: 살짝 줄었다가 튕기듯 원래 크기로
    private void Bounce(Control target)
    {
        var scale = new ScaleTransform(0.82, 0.82);
        target.RenderTransform = scale;
        Tween.Run(this, target, "bounce", 260, Tween.BackOut, t =>
        {
            double s = Tween.Lerp(0.82, 1, t);
            scale.ScaleX = s;
            scale.ScaleY = s;
        });
    }

    // 상태 줄 클릭: 메모/기록 펼치기. 접힌 카드의 메모 글자를 누르면: 펼치고 같은 자리 입력칸에 커서 (글 끝)
    private void Card_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Handled || e.InitialPressMouseButton != MouseButton.Left) return;
        for (var v = e.Source as Visual; v != null && v != ListStack; v = v.GetVisualParent())
        {
            if (v is WrapPanel { DataContext: TodoItem item } line && line.Classes.Contains("statusline"))
            {
                item.IsExpanded = !item.IsExpanded;
                e.Handled = true;
                return;
            }
            if (v is TextBlock { DataContext: TodoItem memoItem } view && view.Classes.Contains("memoview"))
            {
                e.Handled = true;
                memoItem.IsExpanded = true;
                Dispatcher.UIThread.Post(() =>
                {
                    if (view.Parent is Panel area && area.Children.OfType<TextBox>().FirstOrDefault() is { } box)
                    {
                        box.Focus();
                        box.CaretIndex = box.Text?.Length ?? 0;
                    }
                }, DispatcherPriority.Loaded);
                return;
            }
        }
    }

    private void Card_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (_loading) return; // 날짜 바꾸는 중에 사라지는 입력칸은 무시
        if (e.Source is not TextBox { DataContext: TodoItem item } box) return;
        if (box.Classes.Contains("memo"))
        {
            Commit();
            return;
        }
        if (!box.Classes.Contains("title")) return;
        // 제목을 다 지우고 빠져나오면 삭제
        if (string.IsNullOrWhiteSpace(item.Title))
        {
            RemoveCard(item, showUndo: false);
            return;
        }
        item.Title = item.Title.Trim();
        Commit();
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
        UndoText.Text = KshVoice.Say("note.undo", title);
        UndoToast.IsVisible = true;
        Tween.Run(this, UndoToast, "undo", 150, Tween.Linear, t => UndoToast.Opacity = t);
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    private void HideUndo()
    {
        _undoTimer.Stop();
        _undo = null;
        UndoToast.IsVisible = false;
    }

    private void Undo_Click(object? sender, RoutedEventArgs e) => Undo();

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
        // 입력칸에서 커서를 치움 -> 방향키 단축키가 다시 창으로 (LostFocus 에서 저장)
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }

    // 패널 안 입력칸 공통 키 처리 (창의 키 처리 다음, 입력칸보다 먼저)
    private void Panel_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox box) return;

        // Alt(Mac: Option) + ↑/↓ : 할 일 순서 바꾸기 (이 날 할 일 안에서)
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down && box.DataContext is TodoItem moving)
        {
            MoveItem(moving, e.Key == Key.Up ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (box == NewItemBox)
        {
            if (e.Key == Key.Enter)
            {
                // 한글 조합 중 Enter 면 조합 글자가 먼저 들어온 뒤에 추가 (조합 끝 글자가 빠지지 않게)
                Dispatcher.UIThread.Post(AddFromNewItemBox, DispatcherPriority.Background);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                NewItemBox.Text = "";
                FocusWindow();
                e.Handled = true;
            }
            return;
        }

        if (box.Classes.Contains("title") && e.Key is Key.Enter or Key.Escape)
        {
            Dispatcher.UIThread.Post(FocusWindow, DispatcherPriority.Background);   // 입력 끝 -> LostFocus 에서 저장
            e.Handled = true;
        }
    }

    private void MoveItem(TodoItem item, int delta)
    {
        int from = Items.IndexOf(item);   // 이어진 일은 원래 날짜 순서를 따르므로 여기선 못 옮김
        int to = from + delta;
        if (from < 0 || to < 0 || to >= Items.Count) return;
        Items.Move(from, to);   // CollectionChanged -> Commit 으로 저장됨
    }

    // ---------- 끌어서 순서 바꾸기 ----------
    // 카드의 버튼이 아닌 곳 어디든 잡고 위아래로 끌기. 제목 글자 위도 됨 (누르고 움직이면 끌기, 그냥 누르면 그 자리에 커서)
    //  잡으면: 카드가 살짝 떠오름 (그림자 + 1.02배). 원래 자리는 빈칸으로 남음
    //  끄는 중: 카드가 마우스를 그대로 따라오고, 다른 카드들이 미끄러지듯 비켜남
    //  놓으면: 빈칸으로 착 들어가며 그림자가 사라짐. Esc 는 취소 (제자리로)
    //  목록 위/아래 끝 근처에 멈춰 있으면 계속 스크롤. "이어지는 일" / "이 날 할 일" 은 각자 묶음 안에서만

    private sealed class DragState
    {
        public TodoItem Item = null!;
        public ItemsControl List = null!;
        public ObservableCollection<TodoItem> Source = null!;
        public Point Start;                   // 누른 곳 (ListStack 좌표)
        public TextBox? PressedBox;           // 입력칸 위에서 눌렀으면: 그냥 클릭이면 여기에 커서
        public IPointer? Pointer;
        public bool Simulated;                // 점검 모드 (실제 마우스 아님)
        public bool Active;                   // 끌기 시작됨
        public int From, Target;
        public readonly List<Control> Containers = new();
        public readonly List<double> Tops = new();
        public readonly List<double> Heights = new();
        public readonly List<TranslateTransform?> Shifts = new();
        public readonly List<double> ShiftTo = new();
        public double GrabOffset;
        public double LastStackY;
        public double LastScrollY;            // 마지막 마우스 위치 (ListScroll 좌표, 자동 스크롤용)
        public Border? Ghost;
        public ScaleTransform? Lift;
        public DropShadowEffect? Shadow;
    }

    private DragState? _drag;
    private bool _dropping;
    private readonly DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private const double Quick = 190;
    private static readonly Cursor DragCursor = new(StandardCursorType.SizeNorthSouth);

    public bool IsDragging => _drag?.Active == true;

    private static T? FindUp<T>(Visual? v, Visual stop) where T : class
    {
        for (; v != null && v != stop; v = v.GetVisualParent())
            if (v is T found) return found;
        return null;
    }

    private void ListStack_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_dropping || IsDragging) { e.Handled = true; return; }
        _drag = null;
        if (!e.GetCurrentPoint(ListStack).Properties.IsLeftButtonPressed) return;

        var origin = e.Source as Visual;
        Border? card = null;
        for (var v = origin; v != null && v != ListStack; v = v.GetVisualParent())
            if (v is Border b && b.Classes.Contains("card")) { card = b; break; }
        if (card is not { DataContext: TodoItem item }) return;

        var source = Items.Contains(item) ? Items : CarriedItems.Contains(item) ? CarriedItems : null;
        if (source == null || source.Count < 2) return;   // 혼자면 옮길 곳이 없음
        if (FindUp<Button>(origin, card) != null) return;  // 버튼은 버튼대로

        TextBox? box = null;
        if (FindUp<TextBox>(origin, card) is { } input)
        {
            if (input.IsKeyboardFocusWithin) return;   // 고치는 중이면 글자 선택이 먼저
            box = input;
            e.Handled = true;   // 입력칸이 바로 커서/선택을 시작하지 않게. 그냥 클릭이면 놓을 때 커서를 넣어줌
        }

        _drag = new DragState
        {
            Item = item, Source = source, List = source == Items ? OwnList : CarriedList,
            Start = e.GetPosition(ListStack), PressedBox = box, Pointer = e.Pointer
        };
        if (box != null) e.Pointer.Capture(ListStack);   // 눌린 채 밖으로 나가도 끌기 시작/클릭 판단이 되게
    }

    private void ListStack_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_drag == null || _drag.Simulated) return;
        if (!e.GetCurrentPoint(ListStack).Properties.IsLeftButtonPressed)
        {
            if (_drag.Active) EndDrag(apply: true);
            else ClearPending();
            return;
        }

        var p = e.GetPosition(ListStack);
        _drag.LastScrollY = e.GetPosition(ListScroll).Y;
        if (!_drag.Active)
        {
            if (Math.Abs(p.Y - _drag.Start.Y) < 4 && Math.Abs(p.X - _drag.Start.X) < 6) return;
            if (!BeginDrag()) { ClearPending(); return; }
            e.Pointer.Capture(ListStack);
        }
        UpdateDrag(p.Y);
        e.Handled = true;
    }

    private void ListStack_PointerReleased(object? sender, PointerReleasedEventArgs e)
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
            var at = e.GetPosition(box);
            box.Focus();
            box.CaretIndex = CaretFromPoint(box, at);
            box.SelectionStart = box.SelectionEnd = box.CaretIndex;
            e.Handled = true;
        }
    }

    private static int CaretFromPoint(TextBox box, Point p)
    {
        int length = box.Text?.Length ?? 0;
        var presenter = box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
        if (presenter == null) return length;
        var local = box.TranslatePoint(p, presenter) ?? p;
        var hit = presenter.TextLayout.HitTestPoint(local);
        return Math.Clamp(hit.CharacterHit.FirstCharacterIndex + hit.CharacterHit.TrailingLength, 0, length);
    }

    private void ClearPending()
    {
        var pointer = _drag?.Pointer;
        _drag = null;
        if (pointer?.Captured == ListStack) pointer.Capture(null);
    }

    // 끌기 시작: 카드 자리 기록, 떠오른 카드(사진)를 DragLayer 에 띄우고 원래 카드는 빈칸으로
    private bool BeginDrag()
    {
        var d = _drag!;
        d.From = d.Source.IndexOf(d.Item);
        if (d.From < 0) return false;
        for (int i = 0; i < d.Source.Count; i++)
        {
            if (d.List.ContainerFromIndex(i) is not Control c) return false;
            d.Containers.Add(c);
            d.Tops.Add((c.TranslatePoint(default, ListStack) ?? default).Y);
            d.Heights.Add(c.Bounds.Height);
        }
        var container = d.Containers[d.From];
        if ((container as ContentPresenter)?.Child is not Border card) return false;

        d.Active = true;
        d.Target = d.From;
        d.GrabOffset = d.Start.Y - d.Tops[d.From];

        // 떠오른 카드: 카드 사진 + 그림자. 2배 해상도로 찍어서 글자가 흐려지지 않게
        double w = card.Bounds.Width, h = card.Bounds.Height;
        var shot = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2)), new Vector(192, 192));
        shot.Render(card);
        d.Lift = new ScaleTransform(1, 1);
        d.Shadow = new DropShadowEffect { BlurRadius = 24, OffsetX = 0, OffsetY = 7, Color = Colors.Black, Opacity = 0 };
        d.Ghost = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(10),
            Background = new ImageBrush(shot) { Stretch = Stretch.Fill },
            BorderBrush = ThemeManager.Brush("PressedBrush"), BorderThickness = new Thickness(1),
            RenderTransform = d.Lift, Effect = d.Shadow, IsHitTestVisible = false
        };
        RenderOptions.SetBitmapInterpolationMode(d.Ghost, BitmapInterpolationMode.HighQuality);
        var at = card.TranslatePoint(default, DragLayer) ?? default;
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

        var lift = d.Lift;
        var shadow = d.Shadow;
        Tween.Run(this, lift, "lift", Quick, Tween.EaseOut, k => { lift.ScaleX = lift.ScaleY = Tween.Lerp(1, 1.02, k); });
        Tween.Run(this, shadow, "shadow", Quick, Tween.Linear, k => shadow.Opacity = Tween.Lerp(0, 0.55, k));
        if (!d.Simulated)
        {
            ListStack.Cursor = DragCursor;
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
        double top = Math.Clamp(stackY - d.GrabOffset, minTop, maxTop);

        double layerOffset = (ListStack.TranslatePoint(default, DragLayer) ?? default).Y;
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
            double from = t.Y;
            Tween.Run(this, t, "shift", 170, Tween.EaseOut, k => t.Y = Tween.Lerp(from, to, k));
        }
    }

    // 목록 위/아래 끝 근처에 있으면 계속 스크롤 (가까울수록 빠르게)
    private void AutoScroll_Tick(object? sender, EventArgs e)
    {
        var d = _drag;
        if (d?.Active != true || _dropping) { _autoScroll.Stop(); return; }
        const double zone = 40;
        double y = d.LastScrollY;
        double height = ListScroll.Bounds.Height;
        double speed = y < zone ? -(zone - Math.Max(y, -zone)) / zone * 14
                     : y > height - zone ? (y - (height - zone)) / zone * 14
                     : 0;
        if (Math.Abs(speed) < 0.5) return;
        double before = ListScroll.Offset.Y;
        double max = Math.Max(0, ListScroll.Extent.Height - ListScroll.Viewport.Height);
        double after = Math.Clamp(before + speed, 0, max);
        if (Math.Abs(after - before) < 0.1) return;
        ListScroll.Offset = new Vector(ListScroll.Offset.X, after);
        ListScroll.UpdateLayout();
        UpdateDrag(d.LastStackY + (after - before));   // 마우스는 그대로, 목록만 밀림
    }

    public void CancelDrag() { if (IsDragging) EndDrag(apply: false); }

    // 놓기: 떠오른 카드가 빈칸 자리로 내려앉은 뒤(0.19초) 실제 순서를 바꿈. 취소면 원래 자리로
    private void EndDrag(bool apply)
    {
        var d = _drag;
        if (d?.Active != true || d.Ghost == null) { ClearPending(); return; }
        _dropping = true;   // 먼저 켜야 함: 아래 Capture(null) -> PointerCaptureLost 에서 다시 취소로 들어오지 않게
        _autoScroll.Stop();
        ListStack.Cursor = null;
        if (d.Pointer?.Captured == ListStack) d.Pointer.Capture(null);

        int to = apply ? d.Target : d.From;
        if (!apply)
            for (int i = 0; i < d.Shifts.Count; i++)
                if (d.Shifts[i] is { } t)
                {
                    double from = t.Y;
                    Tween.Run(this, t, "shift", Quick, Tween.EaseOut, k => t.Y = Tween.Lerp(from, 0, k));
                }

        double h = d.Heights[d.From];
        double finalTop = to > d.From ? d.Tops[to] + d.Heights[to] - h : d.Tops[to];
        double layerOffset = (ListStack.TranslatePoint(default, DragLayer) ?? default).Y;
        double startTop = Canvas.GetTop(d.Ghost);
        double endTop = finalTop + layerOffset;

        var ghost = d.Ghost;
        var lift = d.Lift!;
        var shadow = d.Shadow!;
        double liftFrom = lift.ScaleX, shadowFrom = shadow.Opacity;
        Tween.Run(this, lift, "lift", Quick, Tween.EaseOut, k => { lift.ScaleX = lift.ScaleY = Tween.Lerp(liftFrom, 1, k); });
        Tween.Run(this, shadow, "shadow", Quick, Tween.Linear, k => shadow.Opacity = Tween.Lerp(shadowFrom, 0, k));
        Tween.Run(this, ghost, "land", Quick, Tween.EaseOut, k => Canvas.SetTop(ghost, Tween.Lerp(startTop, endTop, k)),
                  () => FinishDrop(d, to));
    }

    private void FinishDrop(DragState d, int to)
    {
        if (_drag != d) return;   // 그사이 다른 날짜로 바뀌어 정리됨 (ResetDrag)
        // 화면 그대로 두고 실제 순서만 바꿈: 비켜난 위치/빈칸을 모두 풀고 같은 프레임에 Move -> 튀지 않음
        DragLayer.Children.Remove(d.Ghost!);
        for (int i = 0; i < d.Containers.Count; i++)
        {
            var c = d.Containers[i];
            if (d.Shifts[i] is { } t) Tween.Stop(t, "shift");
            c.RenderTransform = null;
            c.Opacity = 1;
        }
        _drag = null;
        _dropping = false;
        if (to != d.From) MoveWithin(d.Source, d.From, to);
    }

    // 애니메이션 없이 바로 정리 (끄는 중에 날짜가 바뀔 때)
    private void ResetDrag()
    {
        var d = _drag;
        _drag = null;   // 먼저 비워야 함: 아래 Capture(null) -> PointerCaptureLost 에서 취소로 들어오지 않게
        _dropping = false;
        _autoScroll.Stop();
        ListStack.Cursor = null;
        if (d == null) return;
        if (d.Pointer?.Captured == ListStack) d.Pointer.Capture(null);
        if (d.Ghost != null)
        {
            Tween.Stop(d.Ghost, "land");
            DragLayer.Children.Remove(d.Ghost);
        }
        for (int i = 0; i < d.Containers.Count; i++)
        {
            if (i < d.Shifts.Count && d.Shifts[i] is { } t) Tween.Stop(t, "shift");
            d.Containers[i].RenderTransform = null;
            d.Containers[i].Opacity = 1;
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
        if (to != from) Items.Move(from, to);
    }

    // 점검 모드: 실제 마우스 없이 item 카드 가운데를 잡고 dy 만큼 끈 상태로 만듦
    public bool StartDragForTest(TodoItem item, double dy)
    {
        var source = Items.Contains(item) ? Items : CarriedItems.Contains(item) ? CarriedItems : null;
        if (source == null) return false;
        var list = source == Items ? OwnList : CarriedList;
        if (list.ContainerFromItem(item) is not Control c) return false;
        var center = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), ListStack) ?? default;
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
        AddFromNewItemBox();
    }

    public TodoItem? LastOwnItem => Items.LastOrDefault();

    public void CycleForTest(TodoItem item)
    {
        item.MoveNext();
        Commit();
    }

    public IReadOnlyList<TodoItem> OwnItemsForTest => Items;
    public void DropForTest(TodoItem item, int dropIndex) => ApplyDrop(item, dropIndex);
    public void DeleteForTest(TodoItem item) => RemoveCard(item, showUndo: true);
    public string EmptyTextForTest => EmptyText.Text ?? "";
}
