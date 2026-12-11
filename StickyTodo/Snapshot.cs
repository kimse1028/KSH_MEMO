using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo;

// 점검(스냅샷) 모드: 예시 데이터로 주요 화면을 PNG로 저장하고, 추가/상태 변경/삭제/되돌리기/달 이동을 실제로 실행해 봄.
// 실패하면 error.txt를 남기고 종료 코드 1, 성공하면 ok.txt + 종료 코드 0
public static class Snapshot
{
    private static DateTime Today => DateTime.Today;

    public static void SeedData()
    {
        var today = DateOnly.FromDateTime(Today);
        var data = new AppData { PanelOpen = false };

        TodoItem Item(string title, int originOffset, TodoStatus status, int? startOffset = null, int? doneOffset = null,
                      string memo = "")
        {
            var created = Today.AddDays(originOffset).AddHours(9);
            var item = new TodoItem { Title = title, CreatedAt = created, Memo = memo };
            if (startOffset is int s)
            {
                item.StartedAt = Today.AddDays(s).AddHours(10).AddMinutes(12);
                item.Log.Add(new TodoLog { Time = item.StartedAt.Value, Status = TodoStatus.InProgress });
            }
            if (doneOffset is int d)
            {
                item.DoneAt = Today.AddDays(d).AddHours(17).AddMinutes(40);
                item.Log.Add(new TodoLog { Time = item.DoneAt.Value, Status = TodoStatus.Done });
            }
            item.Status = status;
            return item;
        }

        void Add(int offset, params TodoItem[] items)
            => data.Days[TodoStore.Key(today.AddDays(offset))] = new DayNote { Items = items.ToList() };

        Add(-9, Item("레시피 구조 정리", -9, TodoStatus.InProgress, startOffset: -9,
                     memo: "검사 항목별로 파라미터 묶기\n이전 버전과 호환 확인"));
        Add(-3, Item("검사 로그 정리", -3, TodoStatus.Done, startOffset: -3, doneOffset: -1));
        Add(-1, Item("PLC map browser 시간 표시 확인", -1, TodoStatus.InProgress, startOffset: -1),
                Item("Starter 업데이트", -1, TodoStatus.Waiting));
        Add(0, Item("고객사 회신 메일", 0, TodoStatus.Waiting),
               Item("그랩 에러 재현", 0, TodoStatus.Done, startOffset: 0, doneOffset: 0));
        Add(3, Item("현장 방문 준비", 3, TodoStatus.Waiting));

        TodoStore.ReplaceData(data);
        TodoStore.Save();
    }

    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            var today = DateOnly.FromDateTime(Today);
            await Settle();
            Save(w, dir, "01-calendar.png");

            w.ShowDay(today);
            await Settle();
            Save(w, dir, "02-today.png");

            w.DayView.SetExpanded(0, true);
            await Settle();
            Save(w, dir, "03-expanded.png");
            w.DayView.SetExpanded(0, false);

            w.ShowDay(today.AddDays(12));
            await Settle();
            Save(w, dir, "04-empty-day.png");

            // 동작 점검: 추가 -> 시작 -> 종료 -> 삭제 -> 되돌리기
            w.ShowDay(today);
            await Settle();
            w.DayView.AddForTest("점검용 할 일");
            var item = w.DayView.LastOwnItem ?? throw new InvalidOperationException("추가한 할 일이 목록에 없음");
            w.DayView.CycleForTest(item);
            if (item.Status != TodoStatus.InProgress) throw new InvalidOperationException("시작 상태로 안 바뀜");
            w.DayView.CycleForTest(item);
            if (item.Status != TodoStatus.Done) throw new InvalidOperationException("종료 상태로 안 바뀜");
            await Settle();
            Save(w, dir, "05-after-actions.png");

            w.DayView.DeleteForTest(item);
            await Settle();
            Save(w, dir, "06-undo-toast.png");
            w.DayView.Undo();
            if (w.DayView.LastOwnItem != item) throw new InvalidOperationException("되돌리기 후 할 일이 복구 안 됨");

            // 달 이동, 패널 닫기
            w.CalView.MoveMonth(1);
            w.CalView.MoveMonth(-1);
            w.ClosePanel();
            await Settle();

            File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok");
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    public static void Fail(Exception ex)
    {
        try
        {
            if (App.SnapshotDir is { } dir)
                File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString());
        }
        catch { }
        Application.Current?.Shutdown(1);
    }

    // 애니메이션(최대 220ms)과 레이아웃이 끝날 때까지 기다림
    private static Task Settle() => Task.Delay(450);

    // 창을 2배 해상도 PNG로 저장 (바탕화면 느낌의 회색 위에)
    private static void Save(Window w, string dir, string name)
    {
        w.UpdateLayout();
        double width = w.ActualWidth, height = w.ActualHeight;
        int pw = (int)Math.Ceiling(width * 2), ph = (int)Math.Ceiling(height * 2);

        var shot = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        shot.Render(w);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4B, 0x52, 0x5C)), null, new Rect(0, 0, width, height));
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
