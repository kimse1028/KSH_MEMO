namespace KshMahjong.Services;

// 한 문제를 푼 결과. Chosen 이 null 이면 시간 안에 못 고른 것
public sealed record Answer(Problem Problem, Option? Chosen, double Seconds)
{
    public bool Right => Chosen != null && Chosen.Grade != Grade.Miss;
}

// 문제 묶음 하나 (10문제, 또는 오답 다시 풀기)
//  - 문제 만들기는 오래 걸릴 수 있어서(밀기·접기는 길면 2~3초) 뒤에서 미리 만들어 둠. 보고 있는 문제보다 3개까지만 앞서 감
//    (단계가 바뀌면 바로 다음 문제들부터 새 단계로 나오게)
//  - 앱을 켜 두면 종류마다 하나씩 미리 만들어 둠(Warm) -> 첫 문제가 바로 뜸
public sealed class Session : IDisposable
{
    public const int Length = 10;
    private const int Ahead = 3;

    private readonly record struct Slot(Mode Mode, ReviewItem? Review);

    private readonly List<Slot> _slots;
    private readonly TaskCompletionSource<Problem?>[] _ready;
    private readonly SemaphoreSlim _room = new(Ahead);
    private readonly CancellationTokenSource _stop = new();

    public Mode? Only { get; }                          // null = 섞어서
    public bool IsReview { get; }
    public int Count => _slots.Count;
    public int Index { get; private set; }
    public List<Answer> Answers { get; } = new();
    public Mode CurrentMode => _slots[Index].Mode;

    private Session(List<Slot> slots, Mode? only, bool review)
    {
        _slots = slots;
        Only = only;
        IsReview = review;
        _ready = slots.Select(_ => new TaskCompletionSource<Problem?>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        _ = Task.Run(FillAsync);
    }

    // 섞어서: 패 효율 4, 수비 3, 밀기·접기 3. 같은 종류가 잇달아 나오지 않게 놓음
    public static Session Start(Mode? only)
    {
        Mode[] mixed = { Mode.Attack, Mode.Defense, Mode.Judge, Mode.Attack, Mode.Defense, Mode.Attack, Mode.Judge, Mode.Defense, Mode.Attack, Mode.Judge };
        return new Session(Enumerable.Range(0, Length).Select(i => new Slot(only ?? mixed[i], null)).ToList(), only, false);
    }

    public static Session? StartReview(DateTimeOffset now)
    {
        var due = Records.Current.DueReviews(now).Take(Length).Select(r => new Slot(r.Mode, r)).ToList();
        return due.Count == 0 ? null : new Session(due, null, true);
    }

    public Task<Problem?> CurrentAsync() => _ready[Index].Task;
    public bool IsReady => _ready[Index].Task.IsCompleted;
    // 지금 것이 저장해 둔 오답인데 다시 채점하니 더는 문제가 안 됨 (채점 기준이 바뀐 새 버전). 만들다 오류가 난 것은 아님
    public ReviewItem? Stale => _ready[Index].Task is { IsCompletedSuccessfully: true, Result: null } ? _slots[Index].Review : null;

    // 다음 문제로. 끝났으면 false
    public bool Next()
    {
        if (Index + 1 >= Count) return false;
        Index++;
        _room.Release();
        return true;
    }

    private async Task FillAsync()
    {
        try
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                await _room.WaitAsync(_stop.Token);
                var slot = _slots[i];
                Problem? p;
                if (slot.Review is { } review)
                    p = review.View.ToView() is { } view ? await Factory.JudgeAsync(slot.Mode, view, _stop.Token) : null;
                else
                    p = await Factory.TakeAsync(slot.Mode, Records.Current.LevelOf(slot.Mode), _stop.Token);
                _ready[i].TrySetResult(p);
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var r in _ready) r.TrySetCanceled();
        }
        catch (Exception ex)
        {
            foreach (var r in _ready) r.TrySetException(ex);
        }
    }

    public void Dispose() => _stop.Cancel();

    // ---------- 문제 공장 (한 번에 하나씩만 만듦: 노트북 팬이 돌지 않게) ----------
    public static class Factory
    {
        private static readonly SemaphoreSlim One = new(1, 1);
        private static readonly Dictionary<(Mode, int), Problem> Warm = new();
        private static readonly Random Seeds = new();

        // 점검 모드는 늘 같은 문제가 나오게 바꿔 끼움
        public static Func<Mode, int> Seed { get; set; } = _ => { lock (Seeds) return Seeds.Next(); };

        public static async Task<Problem> TakeAsync(Mode mode, int level, CancellationToken cancel)
        {
            await One.WaitAsync(cancel);
            try
            {
                if (Warm.Remove((mode, level), out var ready)) return ready;
                return ProblemMaker.Make(mode, level, Seed(mode), cancel);
            }
            finally
            {
                One.Release();
            }
        }

        public static async Task<Problem?> JudgeAsync(Mode mode, HandView view, CancellationToken cancel)
        {
            await One.WaitAsync(cancel);
            try { return ProblemMaker.Judge(mode, view); }
            finally { One.Release(); }
        }

        // 켤 때, 한 묶음이 끝났을 때: 종류마다 하나씩
        public static Task WarmUpAsync() => Task.Run(async () =>
        {
            foreach (var mode in Enum.GetValues<Mode>())
            {
                int level = Records.Current.LevelOf(mode);
                await One.WaitAsync();
                try
                {
                    if (!Warm.ContainsKey((mode, level))) Warm[(mode, level)] = ProblemMaker.Make(mode, level, Seed(mode));
                }
                catch
                {
                    // 미리 만들기는 못 해도 됨 (필요할 때 다시 만듦)
                }
                finally
                {
                    One.Release();
                }
            }
        });
    }
}
