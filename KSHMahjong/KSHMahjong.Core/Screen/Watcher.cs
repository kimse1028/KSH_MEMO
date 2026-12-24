namespace KshMahjong.Core.Screen;

public enum WatchState
{
    Lost,           // 이 그림에 작혼 대국 화면이 없음
    Moving,         // 있는데 움직이는 중이거나 뭔가에 가려짐
    Reading,        // 읽는 중 (Spot 이 있으면 내가 고를 자리)
}

// Covered = 손패도 버림패도 거의 안 보임: 국이 끝난 결과 화면이거나 뭔가가 판을 다 덮음 (v3.9.3)
public sealed record Watched(WatchState State, GameView? View = null, Shot? Shot = null, Spot? Spot = null, bool Covered = false);

// 캡처한 그림이 들어올 때마다: 게임 화면 찾기 -> 읽기 -> 판 따라가기
//  - 두 번 이어서 똑같이 읽힌 장면만 믿음 (패가 날아가는 중에 찍힌 장면을 거름)
//  - 잠깐 가려진 곳은 앞 장면의 기억으로 채움 (Steady, v3.9.3)
//  - 원래(v3.8 ~ v3.9.1): 국마다 이름표(Names.cs)로 상대 셋이 컴퓨터인지 확인된 다음에만 내줬음
//    이름표를 잘못 읽으면 판을 다 읽고도 훈수가 막혀서 통째로 뺌 (2026-12-23 사용자 "AI를 찾는거 빼줘")
public sealed class Watcher
{
    private readonly Reader _reader;
    private readonly Steady _steady = new();
    private string _before = "";
    private int _bad;
    private int _width, _height;
    private (Fit Fit, int Width, int Height)? _home;        // 마지막으로 잘 읽히던 자리
    private int _tries;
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
        _home = null;
        _box = _away = null;
        _reader.Reset();
        _steady.Reset();
        Follower.Reset();
    }

    // 게임 화면 자리를 놓침. 읽던 판(Steady, Follower)과 칸 맞춤(Reader)은 그대로 둠 -> 돌아오면 바로 이어짐
    // 원래(v3.9.2): 칸 맞춤까지 지웠음
    private void Lose()
    {
        Fit = null;
        _bad = 0;
        _before = "";
    }

    public string? Fault { get; private set; }              // 읽다가 난 마지막 예외 (그림 저장할 때 같이 적음)

    // 한 장 보기. 안에서 예외가 나도 다음 장면부터는 다시 읽힘 (v3.9.3)
    // 원래: 예외가 그대로 나가서 "못 찾음" 으로 보였고, 까닭이 기억(Follower) 쪽이면 새 패가 놓일 때까지 볼 때마다 또 났음
    public Watched Look(Frame frame)
    {
        try
        {
            return Read(frame);
        }
        catch (Exception e)
        {
            Fault = $"{DateTime.Now:HH:mm:ss} {e}";
            _before = "";
            _reader.Reset();
            _steady.Restart();
            Follower.Restart();
            return new(WatchState.Moving, Shot: new Shot { Problem = "다시 읽는 중" });
        }
    }

    private Watched Read(Frame frame)
    {
        if (frame.Width != _width || frame.Height != _height) Lose();
        (_width, _height) = (frame.Width, frame.Height);
        if (Fit == null && !Search(frame)) return new(WatchState.Lost, Covered: true);
        var fit = Fit!.Value;
        var raw = _reader.Read(frame, fit);
        var shot = _steady.Merge(raw);
        foreach (int seat in _steady.Lost) _reader.Seek(seat);
        if (!shot.Ok)
        {
            // 국이 끝난 화면, 효과, 창이 움직임. 오래 가면 자리부터 다시 찾음
            _before = "";
            _bad++;
            bool gone = raw.HandSeen < 2, covered = raw.HandSeen == 0 && raw.Rivers.Sum(r => r.Count(t => t.Tile >= 0)) * 3 <= _steady.Known;
            if (_bad >= 2 && gone && Moved(frame))
            {
                // 디스코드 안에서 공유 화면 자리가 바뀜 (채팅 칸을 열거나 크게 보기를 누름) -> 기다리지 않고 바로 다시 찾음
                Lose();
                _home = null;
            }
            // 원래: 12번 넘게 못 읽고 Reader.Trust 가 1 이 안 될 때만
            else if (_bad >= 12 && gone) Lose();
            // 손패는 보이는데 오래 안 읽힘: 자리가 조금 틀어진 것일 수 있음
            // 아직 한 번도 못 읽은 자리면 처음 찾을 때 뭔가에 가려 잘못 맞춘 것일 수 있어서 일찍부터 (v3.9.3)
            else if ((_bad is 25 or 100 || _bad % 400 == 0 || _bad is 6 or 12 or 50 && _home?.Fit != fit) && Finder.Find(frame, Eyes) is { } again) Settle(again);
            return new(WatchState.Moving, Shot: shot, Covered: covered);
        }
        _bad = 0;
        if (_home is not { } home || home.Fit != fit) _box = Finder.Boxes(frame).Cast<Fit?>().FirstOrDefault();
        _home = (fit, frame.Width, frame.Height);
        string key = shot.Key;
        bool still = key == _before;
        _before = key;
        if (!still) return new(WatchState.Moving, Shot: shot);

        _steady.Confirm(shot);
        var spot = Follower.Feed(shot);
        if (Follower.View is not { } view)
        {
            // 누가 오야인지 한 번도 못 읽었으면 바람도 차례도 몰라서 판을 못 만듦
            shot.Problem = "오야를 못 읽음";
            return new(WatchState.Moving, Shot: shot);
        }
        return new(WatchState.Reading, view, shot, spot);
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

    private bool Search(Frame frame)
    {
        // 국 사이에 결과 화면이 덮였다가 돌아온 것이면 그 자리 그대로임
        if (_home is { } h && h.Width == frame.Width && h.Height == frame.Height)
        {
            if (_reader.Shown(frame, h.Fit))
            {
                Fit = h.Fit;
                _tries = 0;
                return true;
            }
            // 처음부터 훑는 건 몇 초 걸리는 일이라, 잘 읽히던 창에서는 가끔만. 못 찾았던 그림이 그대로면 안 함
            // 원래(v3.9.2): 열두 번에 한 번 (15초 넘게 걸림)
            if (!(++_tries is 3 or 8 || _tries % 15 == 0 || Moved(frame))) return false;
        }
        long print = Print(frame);
        if (print == _failed) return false;
        if (Finder.Find(frame, Eyes) is not { } found)
        {
            _failed = print;
            return false;
        }
        _failed = 0;
        _tries = 0;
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
        // 앞 장면의 기억에도 잘못 읽은 답이 들어 있음 (v3.9.3)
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
