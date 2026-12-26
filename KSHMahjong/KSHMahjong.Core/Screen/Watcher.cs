using System.Diagnostics;

namespace KshMahjong.Core.Screen;

public enum WatchState
{
    Lost,           // 이 그림에 작혼 대국 화면이 없음
    Moving,         // 있는데 움직이는 중이거나 뭔가에 가려짐
    Reading,        // 읽는 중 (Spot 이 있으면 내가 고를 자리)
}

// Covered = 손패도 버림패도 거의 안 보임: 국이 끝난 결과 화면이거나 뭔가가 판을 다 덮음 (v3.10)
public sealed record Watched(WatchState State, GameView? View = null, Shot? Shot = null, Spot? Spot = null, bool Covered = false);

// 캡처한 그림이 들어올 때마다: 게임 화면 찾기 -> 읽기 -> 판 따라가기
//  - 두 번 이어서 똑같이 읽힌 장면만 믿음 (패가 날아가는 중에 찍힌 장면을 거름)
//  - 그림이 바뀌면 바로 읽고, 그대로면 1/3초에 한 번만 읽음 (Follow, v3.13)
//  - 잠깐 가려진 곳은 앞 장면의 기억으로 채움 (Steady, v3.10)
//  - 원래(v3.8 ~ v3.9.1): 국마다 이름표(Names.cs)로 상대 셋이 컴퓨터인지 확인된 다음에만 내줬음
//    이름표를 잘못 읽으면 판을 다 읽고도 훈수가 막혀서 통째로 뺌 (2026-12-23 사용자 "AI를 찾는거 빼줘")
public sealed class Watcher
{
    private readonly Reader _reader;
    private readonly Steady _steady = new();
    private string _before = "";
    private double _held;                                   // 그렇게 읽힌 지 얼마나 됐는지 (1 = 1/3초, v3.13)
    private Shot? _sure;                                    // 마지막으로 믿은 장면
    private Beat _bad;                                      // 얼마나 오래 못 읽는지 (원래 v3.12: int, 몇 번째 못 읽는지)
    private int _width, _height;
    private (Fit Fit, int Width, int Height)? _home;        // 마지막으로 잘 읽히던 자리
    private Beat _tries;
    private bool _again;                                    // 사람이 [다시 읽기] 를 누름: 아는 자리도 안 믿고 처음부터 찾음 (v3.13)
    private long _failed;                                   // 다 훑어도 없던 그림
    private Fit? _box, _away;                               // 잘 읽히던 때 공유 화면 네모가 있던 자리와, 다르게 보인 자리

    public Eyes Eyes { get; }
    public Follower Follower { get; } = new();
    public Fit? Fit { get; private set; }                   // 게임 화면 자리. null = 아직 못 찾음

    public Watcher(Eyes eyes)
    {
        Eyes = eyes;
        _reader = new Reader(eyes);
    }

    // 다른 창으로 바꿨을 때
    public void Reset()
    {
        Lose();
        _due = 0;
        _sure = null;
        _again = false;
        _home = null;
        _box = _away = null;
        _reader.Reset();
        _steady.Reset();
        Follower.Reset();
    }

    // 처음부터 다시 읽기 (v3.13, 화면의 [다시 읽기]): 게임 화면 자리도, 칸 맞춤도, 이 국에서 본 것도 다 잊고 지금 보이는 그림만으로.
    // 고쳐 준 패 모양(Eyes), 점수와 국 이름은 그대로
    public void Refresh()
    {
        Lose();
        _box = _away = null;
        _failed = 0;
        _tries.Stop();
        _again = true;
        _reader.Reset();
        _steady.Restart();
        Follower.Refresh();
        _sure = null;
        _due = 0;
    }

    // 게임 화면 자리를 놓침. 읽던 판(Steady, Follower)과 칸 맞춤(Reader)은 그대로 둠 -> 돌아오면 바로 이어짐
    // 원래(v3.9.2): 칸 맞춤까지 지웠음
    private void Lose()
    {
        Fit = null;
        _bad.Stop();
        _before = "";
        _grid = null;
    }

    public string? Fault { get; private set; }              // 읽다가 난 마지막 예외 (그림 저장할 때 같이 적음)

    // ================= 언제 읽을지 (v3.13) =================
    //  그림은 1초에 열 번 넘게 받고, 읽는 건 필요할 때만 함
    //   - 판이 바뀌었으면 바로. 그 판이 두 번 똑같이 읽힐 때까지는 이어서
    //   - 그대로면 1/3초에 한 번 (디스코드는 바뀐 직후에 흐릿했다가 서서히 또렷해지고, 오래 이어지는 일을 세는 것도 이걸로 함)
    //  원래(v3.12): 바뀌었든 아니든 1/3초에 한 번. 패가 놓이고 훈수가 뜨기까지 0.7초쯤이었는데 거의 다 기다리는 시간이었음
    public const double Rhythm = 0.33;                      // 한 박자 (초). Beat 와 step 의 1
    private const double Quick = 0.2;                       // 또렷하게 읽힌 판을 한 번 더 볼 때까지 (박자)
    public Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;     // 지금 몇 초인지. 테스트에서 바꿔 끼움
    private double _looked = double.MinValue, _due;         // 마지막으로 읽기 시작한 때와, 늦어도 언제 다시 읽을지
    private double _fine;                                   // 마지막으로 잘 읽힌 때
    private byte[]? _grid;                                  // 마지막으로 읽은 그림을 성기게 본 것
    private float[] _restless = Array.Empty<float>();       // 읽은 건 그대로인데 늘 바뀌는 자리와 그 크기 (남은 시간 숫자, 버림패 위 화살표)

    // 그림이 들어올 때마다 부름. 지금은 볼 게 없으면 null
    public Watched? Follow(Frame frame)
    {
        double now = Clock();
        if (Fit is not { } fit || frame.Width != _width || frame.Height != _height)
        {
            // 창 전체를 훑는 건 1~2초 걸리는 일이라 걸린 만큼 쉼. 잘 읽히던 자리에 게임이 다시 보이면 바로 (국 사이의 결과 화면)
            // 원래(v3.12): 다시 보여도 쉬던 만큼(1.3초 넘게) 기다렸음
            if (now < _due && !(_home is { } h && h.Width == frame.Width && h.Height == frame.Height && _reader.Shown(frame, h.Fit))) return null;
            var found = Look(frame);
            _looked = _fine = now;
            _due = found.State != WatchState.Lost ? 0 : Clock() + Math.Max(Clock() - now, Rhythm * 4);
            return found;
        }
        var grid = Coarse(frame, fit);
        bool slow = now - _fine > 1;                        // 오래 못 읽는 중 (결과 화면, 창이 가려짐): 통째로 움직여도 1/3초에 한 번만
        if (now < _due && (slow || !Stirred(grid))) return null;
        string was = _before;
        double step = Math.Min(1, (now - _looked) / Rhythm);
        _looked = now;
        var seen = Look(frame, step);
        if (seen.State == WatchState.Reading) _fine = now;
        _due = now + Rhythm * (seen.State == WatchState.Reading || slow ? 1 : Quick);
        Calm(grid, same: seen.State == WatchState.Reading && _before == was);
        return seen;
    }

    // 게임 화면을 패 반 장만 한 네모로 나눠 밝기만 봄. 한 번에 0.3밀리초쯤
    private static byte[] Coarse(Frame f, Fit fit)
    {
        const double size = 0.025;
        const int dots = 5;
        double wide = 16.0 / 9, high = 1 + fit.Tall / 3;
        int w = (int)(wide / size), h = (int)(high / size);
        var grid = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int k = 0; k < dots * dots; k++)
                {
                    int px = (int)(fit.X + ((x + (k % dots + 0.5) / dots) * size - wide / 2) * fit.Scale), py = (int)(fit.Y + ((y + (k / dots + 0.5) / dots) * size - high / 2) * fit.Scale);
                    int p = (Math.Clamp(py, 0, f.Height - 1) * f.Width + Math.Clamp(px, 0, f.Width - 1)) * 4;
                    sum += f.Data[p] + 2 * f.Data[p + 1] + f.Data[p + 2];
                }
                grid[y * w + x] = (byte)(sum / (4 * dots * dots));
            }
        return grid;
    }

    // 패 하나가 놓이거나 없어지면 네모 하나는 60 넘게 바뀜. 가만있는 영상은 3 안쪽
    private bool Stirred(byte[] grid)
    {
        if (_grid is not { } old || old.Length != grid.Length) return true;
        for (int i = 0; i < grid.Length; i++) if (Math.Abs(grid[i] - old[i]) > 8 + _restless[i]) return true;
        return false;
    }

    // same = 읽은 판이 그대로임. 그런데도 바뀐 자리는 앞으로 그만큼 바뀌어도 넘어감 (서서히 잊음)
    private void Calm(byte[] grid, bool same)
    {
        var old = _grid;
        if (_restless.Length != grid.Length) (_restless, old) = (new float[grid.Length], null);
        for (int i = 0; i < grid.Length; i++) _restless[i] = Math.Max(_restless[i] * 0.97f, same && old != null ? Math.Min(30, Math.Abs(grid[i] - old[i])) : 0);
        _grid = grid;
    }

    // 한 장 보기. 안에서 예외가 나도 다음 장면부터는 다시 읽힘 (v3.10)
    // 원래: 예외가 그대로 나가서 "못 찾음" 으로 보였고, 까닭이 기억(Follower) 쪽이면 새 패가 놓일 때까지 볼 때마다 또 났음
    // step = 지난번에 보고 나서 지난 시간 (1 = 1/3초, v3.13)
    public Watched Look(Frame frame, double step = 1)
    {
        try
        {
            return Read(frame, step);
        }
        catch (Exception e)
        {
            Fault = $"{DateTime.Now:HH:mm:ss} {e}";
            _before = "";
            _sure = null;
            _reader.Reset();
            _steady.Restart();
            Follower.Restart();
            return new(WatchState.Moving, Shot: new Shot { Problem = "다시 읽는 중" });
        }
    }

    private Watched Read(Frame frame, double step)
    {
        if (frame.Width != _width || frame.Height != _height) Lose();
        (_width, _height) = (frame.Width, frame.Height);
        if (Fit == null && !Search(frame, step)) return new(WatchState.Lost, Covered: true);
        var fit = Fit!.Value;
        var raw = _reader.Read(frame, fit, step);
        var shot = _steady.Merge(raw, step);
        foreach (int seat in _steady.Lost) _reader.Seek(seat);
        if (!shot.Ok)
        {
            // 국이 끝난 화면, 효과, 창이 움직임. 오래 가면 자리부터 다시 찾음
            _before = "";
            _bad.Go(step);
            bool gone = raw.HandSeen < 2, covered = raw.HandSeen == 0 && raw.Rivers.Sum(r => r.Count(t => t.Tile >= 0)) * 3 <= _steady.Known;
            if (_bad.Now >= 2 && gone && Moved(frame))
            {
                // 디스코드 안에서 공유 화면 자리가 바뀜 (채팅 칸을 열거나 크게 보기를 누름) -> 기다리지 않고 바로 다시 찾음
                Lose();
                _home = null;
            }
            // 원래: 12번 넘게 못 읽고 Reader.Trust 가 1 이 안 될 때만
            else if (_bad.Now >= 12 && gone) Lose();
            // 손패는 보이는데 오래 안 읽힘: 자리가 조금 틀어진 것일 수 있음
            // 아직 한 번도 못 읽은 자리면 처음 찾을 때 뭔가에 가려 잘못 맞춘 것일 수 있어서 일찍부터 (v3.10)
            else if ((_bad.At(25) || _bad.At(100) || _bad.Every(400) || (_bad.At(6) || _bad.At(12) || _bad.At(50)) && _home?.Fit != fit) && Finder.Find(frame, Eyes) is { } again) Settle(again);
            return new(WatchState.Moving, Shot: shot, Covered: covered);
        }
        _bad.Stop();
        if (_home is not { } home || home.Fit != fit) _box = Finder.Boxes(frame).Cast<Fit?>().FirstOrDefault();
        _home = (fit, frame.Width, frame.Height);
        string key = shot.Key;
        if (key != _before)
        {
            (_before, _held) = (key, 0);
            return new(WatchState.Moving, Shot: shot);
        }
        // 새로 놓인 패가 다 또렷하면 바로 믿고, 아니면 1/3초 동안 그대로여야 (v3.13. 원래: 늘 1/3초 뒤에 한 번 더 봤음)
        _held += step;
        if (_held < (Plain(shot) ? Quick : 1)) return new(WatchState.Moving, Shot: shot);

        _sure = shot;
        _steady.Confirm(shot);
        var spot = Follower.Feed(shot);
        if (spot == null && Guess(frame, fit, shot)) spot = Follower.Feed(shot);
        if (Follower.View is not { } view)
        {
            // 누가 오야인지 한 번도 못 읽었으면 바람도 차례도 몰라서 판을 못 만듦
            shot.Problem = "오야를 못 읽음";
            return new(WatchState.Moving, Shot: shot);
        }
        return new(WatchState.Reading, view, shot, spot);
    }

    // 부를 수 있는 패인데 다른 패로 읽은 것 같으면 고침 (v3.13, "치퐁깡 기회에서 ... 뭘 해야할지 안뜨더라")
    //  부를 사람이 없으면 작혼은 바로 다음 사람에게 패를 주고 불도 넘어감. 버린 사람에게 불이 켜진 채 1초 넘게 멈춰 있으면 내 대답(치·퐁·깡·론·패스)을 기다리는 것
    //  -> 그런데 부를 게 없는 판으로 읽혔으면, 그 패가 조금이라도 그래 보이는 패들 가운데 부를 수 있는 것 중 제일 그럴듯한 것
    private const double Waits = 3;                         // 얼마나 멈춰 있어야 하는지 (박자)
    private const double Hint = 0.03;                       // 지금 답에 비해 이만큼은 그럴듯해야. 잘 읽힌 패(0.97 넘음)는 이런 후보가 없어서 안 바뀜
    private bool Guess(Frame frame, Fit fit, Shot shot)
    {
        int from = Follower.Last;
        if (_held < Waits || from <= 0 || shot.Turn != from || shot.Rivers[from] is not { Count: > 0 } river || river[^1].Sure >= 1) return false;
        var cell = river[^1];
        var odds = Eyes.Odds(frame, fit, cell.At);
        if (!Eyes.Top(odds).Face || odds[Eyes.None] > 0.1) return false;        // 뭔가에 가려져 있거나 없는 패일 수 있음 (진짜 패는 흐려도 "없음" 이 0.1 을 거의 안 넘음)
        double floor = Hint * (cell.Tile >= 0 ? Math.Max(odds[cell.Tile], 0.2) : 0.2);
        int tile = Enumerable.Range(0, Tiles.Ids).Where(t => t != cell.Tile && odds[t] >= floor).OrderByDescending(t => odds[t]).FirstOrDefault(t => Follower.Callable(shot, t), -1);
        if (tile < 0) return false;
        _steady.Suppose(from, tile);
        river[^1] = cell with { Tile = tile, Sure = odds[tile] };
        _before = shot.Key;
        return true;
    }

    // 마지막으로 믿은 장면에서 달라진 곳이 다 또렷한지
    private bool Plain(Shot shot)
    {
        const double clear = 0.9;
        if (_sure is not { } was || was.Round != shot.Round) return false;
        static int Count(Shot s) => s.Hand.Count + (s.Drawn != null ? 1 : 0) + s.Rivers.Sum(r => r.Count) + s.Melds.SelectMany(m => m).Sum(m => m.Meld.Tiles.Count);
        // 손에서 나간 패는 버림패나 운 패에 보여야 함. 모자라면 아직 날아가는 중이거나 뭔가에 가린 것
        if (Count(shot) < Count(was)) return false;
        // 내가 뽑았으면 그 앞에 상가가 버렸어야 함. 안 보이면 그 패도 날아가는 중
        if (shot.Drawn != null && was.Drawn == null && shot.Melds[0].Count == was.Melds[0].Count && shot.Rivers[3].Count <= was.Rivers[3].Count && Follower.Last != 3) return false;
        static bool Row(List<Seen> now, List<Seen> old) => Enumerable.Range(0, now.Count).All(i => now[i].Sure >= clear || i < old.Count && old[i].Tile == now[i].Tile && old[i].Side == now[i].Side);
        var hand = was.Hand.Append(was.Drawn ?? new(-1, 0, default)).Select(t => t.Tile).ToList();
        return shot.Hand.Append(shot.Drawn ?? new(-1, 1, default)).All(t => hand.Remove(t.Tile) || t.Sure >= clear)
            && Enumerable.Range(0, 4).All(s => Row(shot.Rivers[s], was.Rivers[s]) && shot.Melds[s].Where((m, i) => i >= was.Melds[s].Count || was.Melds[s][i].Meld.Type != m.Meld.Type).SelectMany(m => m.Tiles).All(t => t.Sure >= clear))
            && Row(shot.Dora, was.Dora);
    }

    // 공유 화면 네모가 잘 읽히던 때와 다른 자리에 두 번 이어서 있는지
    private bool Moved(Frame frame)
    {
        static bool Near(Fit a, Fit b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Scale - b.Scale) < 6;
        if (_box is not { } was) return false;
        var now = Finder.Boxes(frame).Cast<Fit?>().FirstOrDefault();
        bool again = now is { } n && !Near(n, was) && _away is { } a && Near(a, n);
        _away = now is { } b && !Near(b, was) ? b : null;
        return again;
    }

    // 새로 찾은 자리. 칸 맞춤은 그 자리에서 처음부터
    private void Settle(Finder.Found found)
    {
        Fit = found.Fit;
        _reader.Reset();
        _reader.Table = found.Table;
    }

    private bool Search(Frame frame, double step)
    {
        // 국 사이에 결과 화면이 덮였다가 돌아온 것이면 그 자리 그대로임
        bool again = _again;
        _again = false;
        if (!again && _home is { } h && h.Width == frame.Width && h.Height == frame.Height)
        {
            if (_reader.Shown(frame, h.Fit))
            {
                Fit = h.Fit;
                _tries.Stop();
                return true;
            }
            // 처음부터 훑는 건 몇 초 걸리는 일이라, 잘 읽히던 창에서는 가끔만. 못 찾았던 그림이 그대로면 안 함
            // 원래(v3.9.2): 열두 번에 한 번 (15초 넘게 걸림)
            _tries.Go(step);
            if (!(_tries.At(3) || _tries.At(8) || _tries.Every(15) || Moved(frame))) return false;
        }
        long print = Print(frame);
        if (print == _failed) return false;
        if (Finder.Find(frame, Eyes) is not { } found)
        {
            _failed = print;
            return false;
        }
        _failed = 0;
        _tries.Stop();
        Settle(found);
        return true;
    }

    private static long Print(Frame f)
    {
        long h = f.Width * 31L + f.Height;
        for (int i = 0; i < f.Data.Length; i += 1031) h = h * 1000003 + f.Data[i];
        return h;
    }

    // 잘못 읽은 칸 고치기. tile = -1 이면 "패가 아님". 다음 Look 부터 그렇게 읽음
    public Eyes.Taught? Correct(Frame frame, Quad at, int tile)
    {
        if (Fit is not { } fit) return null;
        var lesson = Eyes.Lesson(frame, fit, at, tile);
        Eyes.Teach(lesson);
        // 앞 장면의 기억에도 잘못 읽은 답이 들어 있음 (v3.10)
        if (tile >= 0) _steady.Fix(at, tile);
        else
        {
            // 패가 아닌 것이 끼어 있었음 -> 이 국을 보이는 대로 다시
            _steady.Restart();
            Follower.Restart();
        }
        _before = "";
        return lesson;
    }
}
