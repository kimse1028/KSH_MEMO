using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 오른쪽에 펼쳐지는 날짜별 할 일 패널 (v2 NoteWindow를 창 대신 패널로 바꾼 것)
public partial class DayPanel : UserControl
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    public DateOnly Date { get; private set; }
    public ObservableCollection<TodoItem> Items { get; } = new();

    private bool _hasDate;
    private bool _loading;

    public event Action? CollapseRequested;
    public event Action<int>? DayNavigateRequested;   // -1 전날, +1 다음날

    public DayPanel()
    {
        InitializeComponent();
        Items.CollectionChanged += Items_CollectionChanged;
    }

    // ---------- 날짜 불러오기 / 저장 ----------

    public void Load(DateOnly date)
    {
        Commit(); // 보고 있던 날짜 먼저 저장

        _loading = true;
        foreach (var old in Items) old.PropertyChanged -= Item_PropertyChanged;
        Items.Clear();

        Date = date;
        _hasDate = true;
        DateText.Text = date.ToString("M월 d일 dddd", Ko);

        foreach (var item in TodoStore.GetItems(date).Where(i => !string.IsNullOrWhiteSpace(i.Title)))
        {
            item.PropertyChanged += Item_PropertyChanged;
            Items.Add(item);
        }
        _loading = false;
        UpdateSummary();
    }

    // 이 패널 내용을 저장소에 반영하고 파일 저장
    public void Commit()
    {
        if (!_hasDate || _loading) return;
        // 제목 빈 항목(입력하다 만 것)은 저장 안 함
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
        UpdateSummary();
        // 저장 시점: 상태 버튼 누를 때(Status_Click), 제목/메모 입력칸에서 빠져나올 때
        // v3: if (e.PropertyName == nameof(TodoItem.Status)) Commit();  -> 실행 기록이 쌓이기 전에 저장돼서 옮김
    }

    private void UpdateSummary()
    {
        int doing = Items.Count(i => i.Status == TodoStatus.InProgress);
        int left = Items.Count(i => i.Status != TodoStatus.Done);
        SummaryText.Text = Items.Count == 0 ? "할 일 없음" : $"남은 {left} · 작업중 {doing} · 전체 {Items.Count}";
        EmptyText.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- 머리 버튼 ----------

    private void Add_Click(object sender, RoutedEventArgs e) => AddNewItem();

    public void AddNewItem()
    {
        var item = new TodoItem { IsNew = true };
        item.PropertyChanged += Item_PropertyChanged;
        Items.Add(item);
    }

    private void PrevDay_Click(object sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(-1);
    private void NextDay_Click(object sender, RoutedEventArgs e) => DayNavigateRequested?.Invoke(1);
    private void Collapse_Click(object sender, RoutedEventArgs e) => CollapseRequested?.Invoke();

    // ---------- 항목 ----------

    private void Status_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
        {
            item.MoveNext();   // 상태 변경 + 실행 기록 추가
            Commit();
        }
    }

    // ▾ 버튼: 메모/실행 기록 펼치기
    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
            item.IsExpanded = !item.IsExpanded;
    }

    private void MemoBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_loading) Commit();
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

        // Alt + ↑/↓ : 할 일 순서 바꾸기 (달력 점 순서도 같이 바뀜)
        if (Keyboard.Modifiers == ModifierKeys.Alt && (key == Key.Up || key == Key.Down)
            && box.DataContext is TodoItem moving)
        {
            MoveItem(moving, key == Key.Up ? -1 : 1);
            e.Handled = true;
            return;
        }

        // 띄어쓰기 보정: 스페이스를 눌렀는데 입력칸에 공백이 안 들어갔으면 직접 넣어줌
        // (다른 곳에서 스페이스를 가로채도 입력은 되게 하는 안전장치. 정상 입력되면 아무것도 안 함)
        if (key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            int spacesBefore = box.Text.Count(c => c == ' ');
            Dispatcher.InvokeAsync(() =>
            {
                if (!box.IsKeyboardFocused) return;
                if (box.Text.Count(c => c == ' ') > spacesBefore) return; // 정상적으로 들어감
                int pos = box.SelectionStart;
                box.SelectedText = " ";
                box.CaretIndex = pos + 1;
            }, DispatcherPriority.Background);
        }
    }

    private void MoveItem(TodoItem item, int delta)
    {
        int from = Items.IndexOf(item);
        int to = from + delta;
        if (from < 0 || to < 0 || to >= Items.Count) return;
        Items.Move(from, to);   // CollectionChanged -> Commit 으로 저장됨
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoItem item })
        {
            item.PropertyChanged -= Item_PropertyChanged;
            Items.Remove(item);
        }
    }

    // 새로 만든 항목이면 바로 입력할 수 있게 포커스
    private void TitleBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: TodoItem { IsNew: true } item } box)
        {
            item.IsNew = false;
            box.Focus();
            box.BringIntoView();
        }
    }

    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            Keyboard.ClearFocus();   // 입력 끝 -> LostKeyboardFocus에서 저장
            e.Handled = true;
        }
    }

    private void TitleBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_loading) return; // 날짜 바꾸는 중에 사라지는 입력칸은 무시
        if (sender is TextBox { DataContext: TodoItem item })
        {
            // 아무것도 안 쓰고 빠져나오면 그 항목은 없앰
            if (string.IsNullOrWhiteSpace(item.Title))
            {
                item.PropertyChanged -= Item_PropertyChanged;
                Items.Remove(item);
                return;
            }
            item.Title = item.Title.Trim();
            Commit();
        }
    }
}
