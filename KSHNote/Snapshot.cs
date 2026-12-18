using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using KSHNote.Services;
using KSHNote.Views;
using StickyTodo.Models;
using StickyTodo.Services;

namespace KSHNote;

// 점검(스냅샷) 모드 (WPF 판 StickyTodo/Snapshot.cs 와 같은 순서·같은 점검): 예시 데이터로 주요 화면을 PNG로 저장하고,
// 추가/상태 변경/삭제/되돌리기/끌기/검색/테마/말투/달 이동을 실제로 실행해 봄. 화면 없이(헤드리스) 그려서 CI 의 Linux·Mac 러너에서도 돎.
// 실패하면 error.txt를 남기고 종료 코드 1, 성공하면 ok.txt + 종료 코드 0
// WPF 판과 다른 점: 알림 영역 메뉴 캡처(12-tray-menu)는 없음 (Mac 메뉴 막대 메뉴는 운영체제가 그려서 캡처 불가)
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
        Add(-2, Item("Recipe 한번에 저장", -2, TodoStatus.InProgress, startOffset: -1));
        Add(-1, Item("PLC map browser에서 시간 제대로 나오는지 확인", -1, TodoStatus.InProgress, startOffset: -1),
                Item("Starter 업데이트", -1, TodoStatus.Waiting));
        Add(0, Item("SPC+ Solace Upload 정상동작", 0, TodoStatus.InProgress, startOffset: 0),
               Item("고객사 회신 메일", 0, TodoStatus.Waiting),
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
            if (w.Title != $"{AppInfo.Name} {AppInfo.Version}") throw new InvalidOperationException($"창 제목이 앱 이름과 다름: {w.Title}");
            var shownTitle = string.Concat(w.AppTitle.Inlines!.OfType<Run>().Select(r => r.Text));
            if (shownTitle != $"{AppInfo.Name}  v{AppInfo.Version}") throw new InvalidOperationException($"왼쪽 위 이름/버전 표시가 다름: {shownTitle}");
            if (w.MinimizeButton.IsVisible == Platform.IsMac) throw new InvalidOperationException("최소화 버튼: Mac 은 숨김, 나머지는 보여야 함");

            // 달력 주 수: 그 달에 필요한 주만
            if (CalendarView.WeeksIn(new DateOnly(2026, 12, 1)) != 5 || CalendarView.WeeksIn(new DateOnly(2027, 1, 1)) != 6
                || CalendarView.WeeksIn(new DateOnly(2026, 2, 1)) != 4)
                throw new InvalidOperationException("달력 주 수 계산 틀림");
            if (w.CalView.WeeksHost.Rows != CalendarView.WeeksIn(new DateOnly(today.Year, today.Month, 1)))
                throw new InvalidOperationException($"이번 달 주 수와 그린 줄 수가 다름: {w.CalView.WeeksHost.Rows}");

            w.ShowDay(today);
            await Settle();
            Save(w, dir, "02-today.png");
            if (!w.DayView.Mascot.IsVisible) throw new InvalidOperationException("할 일 있는 날인데 패널 오른쪽 아래 SD가 안 보임");
            if (Math.Abs(w.DayView.Bounds.Height - w.CalView.Bounds.Height) > 0.5)
                throw new InvalidOperationException($"할 일 패널 높이가 달력과 다름: {w.DayView.Bounds.Height:0} / {w.CalView.Bounds.Height:0}");

            w.DayView.SetExpanded(0, true);
            await Settle();
            Save(w, dir, "03-expanded.png");
            w.DayView.SetExpanded(0, false);

            w.ShowDay(today.AddDays(12));
            await Settle();
            Save(w, dir, "04-empty-day.png");
            // 캐릭터 말투 (기본 미온)
            if (w.DayView.EmptyTextForTest != KshVoice.Say("note.empty") || !KshVoice.Enabled || KshVoice.Character != "mion")
                throw new InvalidOperationException($"빈 날 글자가 미온 말투가 아님: {w.DayView.EmptyTextForTest} ({KshVoice.Character}, {KshVoice.Enabled})");
            if (w.DayView.Mascot.IsVisible) throw new InvalidOperationException("빈 날인데 오른쪽 아래 SD가 가운데 안내와 같이 보임");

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
            if (w.DayView.UndoText.Text != KshVoice.Say("note.undo", "점검용 할 일")) throw new InvalidOperationException("삭제 알림 말투: " + w.DayView.UndoText.Text);
            w.DayView.Undo();
            if (w.DayView.LastOwnItem != item) throw new InvalidOperationException("되돌리기 후 할 일이 복구 안 됨");

            // 홀드: 종료 다음 누르면 홀드(빨강), 한 번 더 누르면 대기. 홀드는 안 끝난 일이라 다음 날로 이어짐
            w.DayView.AddForTest("홀드 점검");
            var held = w.DayView.LastOwnItem ?? throw new InvalidOperationException("홀드 점검용 할 일이 목록에 없음");
            w.DayView.CycleForTest(held);   // 작업중
            w.DayView.CycleForTest(held);   // 종료
            w.DayView.CycleForTest(held);   // 홀드
            if (held.Status != TodoStatus.Hold || held.DoneAt != null || !held.StatusLine.StartsWith("홀드 · "))
                throw new InvalidOperationException($"홀드로 안 바뀜: {held.Status} / {held.StatusLine}");
            if (held.Log.Any(l => l.Status == TodoStatus.Done))
                throw new InvalidOperationException("종료를 거쳐 바로 홀드했는데 종료 기록이 남음");
            if (!TodoStore.GetDayView(today.AddDays(1), today.AddDays(1)).Carried.Contains(held))
                throw new InvalidOperationException("홀드한 일이 다음 날로 안 이어짐");
            await Settle();
            Save(w, dir, "05b-hold.png");
            var heldCopy = new TodoItem { Status = TodoStatus.Hold };
            heldCopy.MoveNext();
            if (heldCopy.Status != TodoStatus.Waiting) throw new InvalidOperationException("홀드 다음이 대기가 아님");

            // 상태가 바뀌어도 자리는 그대로 (기다려도, 다시 열어도). 순서는 끌어서만 바뀜
            var own = w.DayView.OwnItemsForTest;
            var orderBefore = own.ToList();
            var first = own[0];
            while (first.Status != TodoStatus.Done) w.DayView.CycleForTest(first);
            await Settle();
            await Settle();
            if (!own.SequenceEqual(orderBefore)) throw new InvalidOperationException("상태를 바꿨더니 카드 순서가 바뀜");
            w.ShowDay(today.AddDays(-1));
            w.ShowDay(today);
            await Settle();
            own = w.DayView.OwnItemsForTest;
            if (!own.SequenceEqual(orderBefore)) throw new InvalidOperationException("다시 열었더니 끝낸 일이 아래로 모임 (저장 순서와 다름)");
            w.DayView.CycleForTest(first);   // 종료 -> 홀드
            w.DayView.CycleForTest(first);   // 홀드 -> 대기
            var mover = own[own.Count - 1];
            w.DayView.DropForTest(mover, 0);
            if (own[0] != mover) throw new InvalidOperationException("끌어서 순서 바꾸기 실패");
            await Settle();
            Save(w, dir, "07-reordered.png");

            // 끌어서 순서 바꾸기: 화면에서와 같은 경로 (떠오른 카드 -> 다른 카드 비켜남 -> 놓기 애니메이션 -> 순서)
            var dragged = own[0];
            if (!w.DayView.StartDragForTest(dragged, 120)) throw new InvalidOperationException("끌기가 시작 안 됨");
            await Settle();
            int dragTarget = w.DayView.DragTargetForTest;
            if (dragTarget < 1) throw new InvalidOperationException($"아래로 끌었는데 놓일 자리가 그대로: {dragTarget}");
            Save(w, dir, "07b-dragging.png");
            w.DayView.EndDragForTest(apply: true);
            await Settle();
            if (w.DayView.IsDragging || own.ToList().IndexOf(dragged) != dragTarget)
                throw new InvalidOperationException($"놓은 뒤 순서 틀림: {own.ToList().IndexOf(dragged)} (기대 {dragTarget})");

            // 취소(Esc)는 제자리
            var stay = own[0];
            w.DayView.StartDragForTest(stay, 120);
            await Settle();
            w.DayView.EndDragForTest(apply: false);
            await Settle();
            if (own[0] != stay) throw new InvalidOperationException("끌기 취소했는데 순서가 바뀜");

            // 이어지는 일도 묶음 안에서 옮겨지고, 다시 열어도 그 순서
            var carriedNow = w.DayView.CarriedItemsForTest;
            if (carriedNow.Count >= 2)
            {
                var lastCarried = carriedNow[^1];
                if (!w.DayView.StartDragForTest(lastCarried, -600)) throw new InvalidOperationException("이어지는 일 끌기가 시작 안 됨");
                await Settle();
                w.DayView.EndDragForTest(apply: true);
                await Settle();
                if (carriedNow[0] != lastCarried) throw new InvalidOperationException("이어지는 일 맨 위로 안 옮겨짐");
                w.ShowDay(today.AddDays(-1));
                w.ShowDay(today);
                await Settle();
                if (w.DayView.CarriedItemsForTest[0] != lastCarried) throw new InvalidOperationException("이어지는 일 순서가 다시 열면 원래대로 돌아감");
            }

            // 검색: 규칙 점검 -> 전체 기록 -> 검색어 -> 결과 열기 -> 다시 열고 닫기
            CheckSearchRules();
            w.OpenSearch();
            await Settle();
            if (!w.IsSearching || w.SearchView.Hits.Count < 9) throw new InvalidOperationException($"검색 전체 기록 개수 이상: {w.SearchView.Hits.Count}");
            Save(w, dir, "08-search-all.png");

            w.SearchView.SetQueryForTest("검사");
            await Settle();
            if (w.SearchView.Hits.Count != 2) throw new InvalidOperationException($"\"검사\" 결과 2개여야 함: {w.SearchView.Hits.Count}");
            Save(w, dir, "09-search-query.png");

            var target = w.SearchView.Hits[0];
            w.SearchView.OpenSelectedForTest();
            await Settle();
            if (w.IsSearching || !w.IsPanelOpen || w.DayView.Date != target.Date || !w.DayView.ContainsForTest(target.Item))
                throw new InvalidOperationException("검색 결과를 눌러도 그 날짜 패널이 안 열림");
            Save(w, dir, "10-search-opened.png");

            var openedDate = w.DayView.Date;
            w.OpenSearch();
            await Settle();
            w.CloseSearch(restore: true);
            await Settle();
            if (w.IsSearching || !w.IsPanelOpen || w.DayView.Date != openedDate)
                throw new InvalidOperationException("검색을 닫았는데 원래 패널로 안 돌아옴");

            // 숨겼다 다시 열면 그대로 (패널, 날짜). (점검 모드는 알림 영역/메뉴 막대 아이콘은 안 만듦)
            bool panelBefore = w.IsPanelOpen;
            var dateBefore = w.DayView.Date;
            w.HideToTray();
            await Settle();
            if (w.IsVisible) throw new InvalidOperationException("숨기기 했는데 창이 보임");
            w.ShowWidget();
            await Settle();
            if (!w.IsVisible || w.IsPanelOpen != panelBefore || w.DayView.Date != dateBefore)
                throw new InvalidOperationException($"숨겼다 다시 열었는데 패널/날짜가 바뀜 (보임 {w.IsVisible}, 패널 {panelBefore}->{w.IsPanelOpen}, 날짜 {dateBefore:d}->{w.DayView.Date:d})");

            // 테마: 색 대비 -> 설정 열기 -> 캐릭터마다 바꿔 보기 (색, 그림, 아이콘) -> 다크 모드 -> 닫으면 원래 패널
            CheckThemes();
            bool panelBeforeSettings = w.IsPanelOpen;
            var dayBeforeSettings = w.DayView.Date;
            w.OpenSettings();
            await Settle();
            if (!w.IsSettingsOpen || w.IsPanelOpen || w.IsSearching) throw new InvalidOperationException("설정이 안 열리거나 할 일 패널과 같이 보임");
            Save(w, dir, "13-settings.png");
            foreach (var theme in ThemeManager.All)
            {
                w.SettingsView.ChooseForTest(theme.Key);
                await Settle();
                if (ThemeManager.Current != theme || TodoStore.Data.Theme != theme.Key || ThemeManager.IsDark)
                    throw new InvalidOperationException($"테마 {theme.Key} 로 안 바뀌거나 저장 안 됨");
                if (BgColor() != ThemeManager.ColorOf(theme, false, "Bg")) throw new InvalidOperationException($"테마 {theme.Key}: 바탕색이 안 바뀜");
                if (!Shows(w.MascotIcon, theme, "head-48.png") || !Shows(w.Backdrop, theme, "full-760.png"))
                    throw new InvalidOperationException($"테마 {theme.Key}: 상단 바 얼굴이나 달력 뒤 그림이 안 바뀜");
                if (!w.SettingsView.IsCheckShownForTest(theme.Key)) throw new InvalidOperationException($"테마 {theme.Key}: 고른 카드에 체크가 없음");
                if (w.Icon == null) throw new InvalidOperationException($"테마 {theme.Key}: 창 아이콘이 없음");
                if (KshVoice.Character != theme.Key || w.SettingsView.VoiceDetailForTest != $"“{KshVoice.Sample(theme.Key)}”")
                    throw new InvalidOperationException($"테마 {theme.Key}: 설정 말투 한 마디가 안 바뀜 ({w.SettingsView.VoiceDetailForTest})");
                Save(w, dir, $"14-theme-{theme.Key}.png");
            }
            // KSH Client 가 보낸 테마 편지 -> 켜져 있는 앱이 바로 바꾸고 저장, 편지는 지움 (Windows 에서 같이 쓸 때)
            ThemeRequest.Write(ThemeRequest.Note, "nina", false);
            for (int waited = 0; waited < 40 && (ThemeManager.Current.Key != "nina" || File.Exists(ThemeRequest.PathFor(ThemeRequest.Note))); waited++)
                await Task.Delay(100);
            await Settle();
            if (ThemeManager.Current.Key != "nina" || TodoStore.Data.Theme != "nina" || ThemeManager.IsDark
                || File.Exists(ThemeRequest.PathFor(ThemeRequest.Note)) || !w.SettingsView.IsCheckShownForTest("nina"))
                throw new InvalidOperationException("KSH Client 테마 편지(니나)를 받아도 안 바뀌거나 편지가 남음");
            Save(w, dir, "14b-theme-from-client.png");

            w.SettingsView.SetDarkForTest(true);
            await Settle();
            var last = ThemeManager.Current;
            if (!ThemeManager.IsDark || !TodoStore.Data.DarkMode || BgColor() != ThemeManager.ColorOf(last, true, "Bg")
                || !Shows(w.MascotIcon, last, "head-48.png"))
                throw new InvalidOperationException("다크 모드: 원래 어두운 색 + 고른 캐릭터 그림이 아님");
            Save(w, dir, $"15-dark-{last.Key}.png");
            w.CloseSettings(restore: true);
            await Settle();
            if (w.IsSettingsOpen || w.IsPanelOpen != panelBeforeSettings || (panelBeforeSettings && w.DayView.Date != dayBeforeSettings))
                throw new InvalidOperationException("설정을 닫았는데 원래 패널로 안 돌아옴");
            // 할 일 카드가 있는 화면을 밝은 테마 / 다크로 한 장씩
            w.ShowDay(today);
            w.SettingsView.SetDarkForTest(false);
            w.SettingsView.ChooseForTest("rena");
            await Settle();
            Save(w, dir, "16-today-rena.png");
            w.SettingsView.SetDarkForTest(true);
            await Settle();
            Save(w, dir, "17-today-dark.png");
            w.SettingsView.SetDarkForTest(false);
            w.SettingsView.ChooseForTest(ThemeManager.DefaultKey);
            await Settle();

            // 캐릭터 말투: 끄면 원래 글자 (저장), 다시 켜면 말투
            w.ShowDay(today.AddDays(12));
            w.SettingsView.SetVoiceForTest(false);
            await Settle();
            if (w.DayView.EmptyTextForTest != "할 일이 없음" || TodoStore.Data.Voice || w.SettingsView.VoiceDetailForTest.StartsWith("“"))
                throw new InvalidOperationException("말투를 꺼도 원래 글자가 아님: " + w.DayView.EmptyTextForTest);
            Save(w, dir, "19-voice-off.png");
            w.SettingsView.SetVoiceForTest(true);
            await Settle();
            if (w.DayView.EmptyTextForTest != KshVoice.Say("note.empty") || !TodoStore.Data.Voice)
                throw new InvalidOperationException("말투를 다시 켰는데 글자가 그대로: " + w.DayView.EmptyTextForTest);
            w.ShowDay(today);
            await Settle();

            // 달 이동, 패널 닫기. 6주짜리 달도 한 장 (높이는 그대로여야 함)
            double calHeight = w.CalView.Bounds.Height;
            var sixWeeks = new DateOnly(today.Year, today.Month, 1);
            while (CalendarView.WeeksIn(sixWeeks) != 6) sixWeeks = sixWeeks.AddMonths(1);
            w.CalView.ShowMonthOf(sixWeeks);
            await Settle();
            Save(w, dir, "11-six-weeks.png");
            if (Math.Abs(w.CalView.Bounds.Height - calHeight) > 0.5)
                throw new InvalidOperationException($"달에 따라 달력 높이가 바뀜: {calHeight:0} -> {w.CalView.Bounds.Height:0}");
            w.CalView.ShowMonthOf(today);
            w.CalView.MoveMonth(1);
            w.CalView.MoveMonth(-1);
            w.ClosePanel();
            await Settle();

            // 새 버전 알약. 확인 규칙도 같이: 3.0.10 > 3.0.9, +커밋 무시, 이상한 글자는 아님
            if (!KshUpdate.IsNewer("3.0.10", "3.0.9") || KshUpdate.IsNewer("3.0.0", "3.0.0+abc1234") || KshUpdate.IsNewer("x", "1.0.0") || !KshUpdate.IsNewer("v3.1.0", "3.0.5"))
                throw new InvalidOperationException("새 버전 비교 규칙이 다름");
            w.ShowUpdate("9.9.9");
            await Settle();
            if (!w.UpdateButton.IsVisible || (w.UpdateButton.Content as string) != "9.9.9 업데이트")
                throw new InvalidOperationException("새 버전 알약이 안 보임");
            Save(w, dir, "18-update-pill.png");
            w.SettingsView.SetDarkForTest(true);
            await Settle();
            Save(w, dir, "18b-update-pill-dark.png");
            w.SettingsView.SetDarkForTest(false);
            w.ShowUpdate(null);
            await Settle();
            if (w.UpdateButton.IsVisible) throw new InvalidOperationException("새 버전 알약이 안 숨음");

            // 크기 조절 (Ctrl/⌘ +, 0): 전체가 같은 비율로
            double baseWidth = w.Bounds.Width;
            w.ShowDay(today);
            await Settle();
            Save(w, dir, "20-open-100.png");
            double openWidth = w.Bounds.Width;
            if (openWidth <= baseWidth + 500) throw new InvalidOperationException($"패널을 열었는데 창이 안 넓어짐: {baseWidth:0} -> {openWidth:0}");

            File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
            File.WriteAllText(Path.Combine(dir, "version.txt"), AppInfo.OneLine + " | title " + w.Title + $" | {(Platform.IsMac ? "mac" : "pc")} look");
            File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok");
            Exit(0);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    // 검색 규칙: 띄어쓰기/대소문자/기호 무시, 여러 단어, 빼기, 초성, 치는 중, 한/영 자판, 날짜, 상태
    private static void CheckSearchRules()
    {
        var today = new DateOnly(2026, 12, 11);
        var data = new AppData();
        TodoItem Mk(string title, TodoStatus status, DateOnly origin, string memo = "", DateTime? done = null)
        {
            var item = new TodoItem { Title = title, Memo = memo, CreatedAt = origin.ToDateTime(new TimeOnly(9, 0)) };
            if (status != TodoStatus.Waiting)
            {
                item.StartedAt = origin.ToDateTime(new TimeOnly(10, 0));
                item.Log.Add(new TodoLog { Time = item.StartedAt.Value, Status = TodoStatus.InProgress });
            }
            if (done is { } d)
            {
                item.DoneAt = d;
                item.Log.Add(new TodoLog { Time = d, Status = TodoStatus.Done });
            }
            item.Status = status;
            var list = data.Days.TryGetValue(TodoStore.Key(origin), out var note) ? note.Items : (data.Days[TodoStore.Key(origin)] = new DayNote()).Items;
            list.Add(item);
            return item;
        }

        Mk("NTP 시간 설정", TodoStatus.InProgress, new DateOnly(2026, 12, 1), "12월 5일 밤 10시 53분 서버 공격 후 NTP 먹통 추정");
        Mk("FTP 이미지 저장", TodoStatus.InProgress, new DateOnly(2026, 12, 10), "DNS 설정 전체 공정 적용 완료\n10.32.169.120\n10.32.169.121");
        Mk("SPC+ Solace Upload 정상동작", TodoStatus.Done, new DateOnly(2026, 12, 10), done: new DateTime(2026, 12, 11, 16, 42, 0));
        Mk("Recipe 한번에 저장", TodoStatus.Waiting, new DateOnly(2026, 11, 2));
        var hold = Mk("장비 반입 일정", TodoStatus.Hold, new DateOnly(2026, 12, 3));
        hold.Log.Add(new TodoLog { Time = new DateTime(2026, 12, 4, 15, 0, 0), Status = TodoStatus.Hold });

        const string A = "NTP 시간 설정", B = "FTP 이미지 저장", C = "SPC+ Solace Upload 정상동작", D = "Recipe 한번에 저장", E = "장비 반입 일정";
        void Expect(string query, params string[] want)
        {
            var got = TodoSearch.Run(data, query, today, out _).Select(h => h.Item.Title).OrderBy(t => t, StringComparer.Ordinal).ToList();
            var sorted = want.OrderBy(t => t, StringComparer.Ordinal).ToList();
            if (!got.SequenceEqual(sorted))
                throw new InvalidOperationException($"검색 \"{query}\": 기대 [{string.Join(", ", sorted)}] 결과 [{string.Join(", ", got)}]");
        }

        Expect("", A, B, C, D, E);
        Expect("ntp", A);
        Expect("NTP시간", A);              // 띄어쓰기/대소문자
        Expect("시간 ntp", A);             // 여러 단어, 순서 상관없음
        Expect("ㅅㄱㅅㅈ", A);             // 초성 (시간 설정)
        Expect("시가", A);                 // 치는 중 (시간)
        Expect("tlrks", A);                // 한/영: 영문으로 친 "시간"
        Expect("ㅜ세", A);                 // 한/영: 한글로 친 "ntp"
        Expect("169.120", B);
        Expect("169120", B);               // 기호 무시
        Expect("120", B);                  // 숫자는 날짜(12/01)에 안 걸림
        Expect("spcsolace", C);            // 기호(+)/띄어쓰기 무시
        Expect("recipe", D);
        Expect("\"공정 적용\"", B);        // 따옴표 = 한 덩어리
        Expect("dns 적용", B);
        Expect("ntp -설정");               // 빼기
        Expect("저장 -ftp", D);
        Expect("종료", C);                 // 상태
        Expect("완료", B, C);              // 메모 글자 + 종료 상태
        Expect("작업중", A, B);
        Expect("홀드", E);                 // v2.7 홀드 상태
        Expect("보류", E);
        Expect("ghfem", E);                // 한/영: 영문으로 친 "홀드"
        Expect("메모", A, B);
        Expect("12/10", B, C);             // 날짜
        Expect("12/11", C);                // 끝낸 날
        Expect("11월", D);
        Expect("오늘", C);                 // 오늘 끝냄

        var ntp = TodoSearch.Run(data, "ntp", today, out _)[0];
        if (ntp.TitleMarks.Count == 0 || ntp.TitleMarks[0] != (0, 3)) throw new InvalidOperationException("검색: 제목 표시 위치 틀림");
        var ip = TodoSearch.Run(data, "169.120", today, out _)[0];
        if (ip.Snippet != "10.32.169.120" || ip.SnippetMarks.Count == 0) throw new InvalidOperationException($"검색: 메모 줄 틀림 ({ip.Snippet})");
    }

    private static Color BgColor()
        => Application.Current!.Resources["BgBrush"] is ISolidColorBrush b ? b.Color : default;

    // 그림 칸이 그 테마 그림을 보여주는지 (읽어 둔 그림과 같은 것인지)
    private static bool Shows(Image image, CharacterTheme theme, string file)
        => ReferenceEquals(image.Source, ThemePalette.Image(theme, file));

    // 테마 색: 캐릭터 10명 x (밝은 / 다크). 빠진 색 없는지 + 글자가 바탕에 묻히지 않는지 (WCAG 대비)
    private static void CheckThemes()
    {
        if (ThemeManager.All.Select(t => t.Key).Distinct().Count() != 10) throw new InvalidOperationException("캐릭터 테마가 10개가 아님");
        foreach (var series in ThemePalette.SeriesOrder)
            if (ThemeManager.All.Count(t => t.Series == series) != 5) throw new InvalidOperationException($"{series} 테마가 5개가 아님");
        if (ThemeManager.All.Any(t => !ThemePalette.SeriesOrder.Contains(t.Series))) throw new InvalidOperationException("묶음 이름이 없는 테마가 있음");
        foreach (var theme in ThemeManager.All)
        {
            foreach (var name in ThemePalette.ColorNames)
                if (!theme.Colors.ContainsKey(name)) throw new InvalidOperationException($"테마 {theme.Key}: {name} 색 없음");
            foreach (var res in new[] { "icon.ico", "head-48.png", "profile-144.png", "sd-384.png", "full-760.png" })
                if (!AssetLoader.Exists(ThemePalette.PackUri(theme, res)))
                    throw new InvalidOperationException($"테마 {theme.Key}: {res} 그림 없음");

            foreach (bool dark in new[] { false, true })
            {
                void Need(string fg, string bg, double min)
                {
                    double r = ThemeManager.Contrast(ThemeManager.ColorOf(theme, dark, fg), ThemeManager.ColorOf(theme, dark, bg));
                    if (r < min) throw new InvalidOperationException($"테마 {theme.Key}{(dark ? " 다크" : "")}: {fg} / {bg} 대비 {r:0.00} (최소 {min})");
                }
                Need("Text", "Bg", 7);
                Need("Text", "Surface", 7);
                Need("Secondary", "Bg", 4.5);
                Need("Muted", "Bg", 3.8);
                Need("Accent", "Bg", 3);
                Need("OnAccent", "Accent", 4.5);
                Need("ProgressText", "Surface", 4.5);
                Need("DoneText", "Surface", 4.5);
                Need("HoldText", "Surface", 4.5);
                Need("OnStatus", "Progress", 4.5);
                Need("OnStatus", "Done", 4);
                Need("OnStatus", "Hold", 3);
            }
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
        Exit(1);
    }

    private static void Exit(int code)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown(code);
        else Environment.Exit(code);
    }

    // ---------- 레이아웃 점검 ----------
    // 화면마다 글자가 잘리거나(칸보다 긴 글자) 창 밖으로 나간 요소가 있는지 기록. 주요 크기도 같이 남김 (CI 로그에 경고로)
    private static readonly StringBuilder Layout = new();

    private static void CheckLayout(MainWindow w, string screen)
    {
        if (w.Content is not Control root) return;
        var seen = new HashSet<string>();
        void Issue(string text) { if (seen.Add(text)) Layout.AppendLine($"[{screen}] {text}"); }

        var list = w.DayView.ListScroll;
        Layout.AppendLine($"[{screen}] size window {w.Bounds.Width:0}x{w.Bounds.Height:0}, calendar {w.CalView.Bounds.Width:0}x{w.CalView.Bounds.Height:0}, " +
                          $"panel {(w.DayView.IsVisible ? $"{w.DayView.Bounds.Width:0}x{w.DayView.Bounds.Height:0}, list {list.Viewport.Height:0}/{list.Extent.Height:0}" : "closed")}");

        foreach (var el in root.GetVisualDescendants().OfType<Control>())
        {
            if (!el.IsEffectivelyVisible || el.Bounds.Width <= 0 || el.Opacity == 0) continue;

            // 일부러 … 로 자르게 한 글자는 빼고, 말없이 잘리는 글자만 찾음
            if (el is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None)
            {
                double need = tb.TextLayout.WidthIncludingTrailingWhitespace;
                double have = tb.Bounds.Width - tb.Padding.Left - tb.Padding.Right;
                if (need > have + 1)
                    Issue($"text cut: \"{Short(tb.Text ?? string.Concat(tb.Inlines?.OfType<Run>().Select(r => r.Text) ?? []))}\" needs {need:0.0}px, has {have:0.0}px");
            }

            if (InsideScroll(el, root)) continue;
            var at = el.TranslatePoint(default, root);
            if (at is not { } p) continue;
            var r = new Rect(p, el.Bounds.Size);
            if (r.Left < -1 || r.Top < -1 || r.Right > root.Bounds.Width + 1 || r.Bottom > root.Bounds.Height + 1)
                Issue($"outside window: {el.GetType().Name} {el.Name} {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
    }

    private static bool InsideScroll(Visual el, Visual root)
    {
        for (var p = el.GetVisualParent(); p != null && p != root; p = p.GetVisualParent())
            if (p is ScrollContentPresenter) return true;
        return false;
    }

    private static string Short(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 30 ? text[..30] + "…" : text;
    }

    // 애니메이션(최대 220ms)과 레이아웃이 끝날 때까지 기다림. 화면 없이 돌 땐 화면 새로 그리기를 직접 돌려야 움직임이 진행됨
    private static async Task Settle()
    {
        for (int i = 0; i < 30; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(16);
        }
    }

    // 창을 2배 해상도 PNG로 저장 (바탕화면 느낌의 회색 위에)
    private static void Save(MainWindow w, string dir, string name)
    {
        CheckLayout(w, Path.GetFileNameWithoutExtension(name));
        var size = w.Bounds.Size;
        var pixels = new PixelSize((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2));
        using var shot = new RenderTargetBitmap(pixels, new Vector(192, 192));
        shot.Render(w);

        // 창 둘레(그림자 여백)는 투명이라 회색 바탕에 얹어서 저장. 그리기 대신 픽셀을 직접 섞음
        // (RenderTargetBitmap 끼리 DrawImage 하면 192dpi 에서 배율이 두 번 먹어 확대돼 보였음)
        using var final = new WriteableBitmap(pixels, new Vector(192, 192), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = final.Lock())
        {
            int stride = fb.RowBytes;
            // 형식 바꿔 가며 복사 (Mac 의 Skia 는 RGBA 순서라 그냥 복사하면 빨강·파랑이 뒤바뀌어 찍혔음)
            shot.CopyPixels(fb);
            var buf = new byte[stride * pixels.Height];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address, buf, 0, buf.Length);
            const byte bgB = 0x5C, bgG = 0x52, bgR = 0x4B;
            for (int i = 0; i + 3 < buf.Length; i += 4)
            {
                int inv = 255 - buf[i + 3];   // 미리 곱한 알파: 결과 = 앞 + 바탕 x (1 - 알파)
                buf[i] = (byte)(buf[i] + bgB * inv / 255);
                buf[i + 1] = (byte)(buf[i + 1] + bgG * inv / 255);
                buf[i + 2] = (byte)(buf[i + 2] + bgR * inv / 255);
                buf[i + 3] = 255;
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, fb.Address, buf.Length);
        }
        final.Save(Path.Combine(dir, name), PngBitmapEncoderOptions.Default);
    }
}
