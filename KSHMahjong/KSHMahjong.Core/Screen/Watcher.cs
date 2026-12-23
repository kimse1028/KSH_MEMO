namespace KshMahjong.Core.Screen;

public enum WatchState
{
    Lost,           // 이 그림에 작혼 대국 화면이 없음
    Moving,         // 있는데 움직이는 중이거나 뭔가에 가려짐
    Checking,       // 상대가 컴퓨터인지 아직 모름
    People,         // 상대에 사람이 있음 -> 훈수 없음
    AskName,        // 세 이름이 같은데 컴퓨터 이름꼴이 아님 -> 사람이 한 번 확인
    Reading,        // 읽는 중 (Spot 이 있으면 내가 고를 자리)
}

public sealed record Watched(WatchState State, GameView? View = null, Shot? Shot = null, Spot? Spot = null, Names.Result? Names = null);

// 캡처한 그림이 들어올 때마다: 게임 화면 찾기 -> 읽기 -> 상대가 컴퓨터인지 확인 -> 판 따라가기
//  - 두 번 이어서 똑같이 읽힌 장면만 믿음 (패가 날아가는 중에 찍힌 장면을 거름)
//  - 상대 셋이 컴퓨터로 확인된 국에서만 판과 훈수를 내줌. 새 국이 시작되면 다시 확인함
public sealed class Watcher
{
    private readonly Reader _reader;
    private string _before = "";
    private int _bad, _people, _same, _verified = -1;       // _verified: 확인된 국 (Follower.Rounds)
    private int _width, _height;
    private (Fit Fit, int Width, int Height)? _home;        // 마지막으로 잘 읽히던 자리
    private int _tries;
    private long _failed;                                   // 다 훑어도 없던 그림
    private Names.Result? _names;

    public Eyes Eyes { get; }
    public Follower Follower { get; } = new();
    public Fit? Fit { get; private set; }                   // 게임 화면 자리. null = 아직 못 찾음
    public List<Names.Tag> Known { get; } = new();          // 사람이 "컴퓨터 맞음" 이라고 한 이름표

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
        Follower.Reset();
        _verified = -1;
        _names = null;
    }

    private void Lose()
    {
        _reader.Reset();
        Fit = null;
        _bad = 0;
        _before = "";
    }

    public Watched Look(Frame frame)
    {
        if (frame.Width != _width || frame.Height != _height) Lose();
        (_width, _height) = (frame.Width, frame.Height);
        if (Fit == null && !Search(frame)) return new(WatchState.Lost);
        var fit = Fit!.Value;
        var shot = _reader.Read(frame, fit);
        if (!shot.Ok)
        {
            // 국이 끝난 화면, 효과, 창이 움직임. 오래 가면 자리부터 다시 찾음
            _before = "";
            if (++_bad >= 12 && Reader.Trust(frame, fit, Eyes) < 1) Lose();
            return new(WatchState.Moving, Shot: shot);
        }
        _bad = 0;
        _home = (fit, frame.Width, frame.Height);
        string key = shot.Key;
        bool still = key == _before;
        _before = key;
        if (!still) return new(WatchState.Moving, Shot: shot);

        var spot = Follower.Feed(shot);
        if (_verified != Follower.Rounds)
        {
            var state = Verify(frame, fit);
            if (state != WatchState.Reading) return new(state, Names: _names);
            _verified = Follower.Rounds;
        }
        return new(WatchState.Reading, Follower.View, shot, spot, _names);
    }

    private bool Search(Frame frame)
    {
        // 국 사이에 결과 화면이 덮였다가 돌아온 것이면 그 자리 그대로임
        if (_home is { } h && h.Width == frame.Width && h.Height == frame.Height && Reader.Trust(frame, h.Fit, Eyes) >= Finder.Enough)
        {
            Fit = h.Fit;
            return true;
        }
        // 처음부터 훑는 건 몇 초 걸리는 일이라, 잘 읽히던 창에서는 가끔만. 못 찾았던 그림이 그대로면 안 함
        if (_home is { } same && same.Width == frame.Width && same.Height == frame.Height && ++_tries % 12 != 0) return false;
        long print = Print(frame);
        if (print == _failed) return false;
        if (Finder.Find(frame, Eyes) is not { } found)
        {
            _failed = print;
            return false;
        }
        _failed = 0;
        _tries = 0;
        Fit = found.Fit;
        return true;
    }

    private static long Print(Frame f)
    {
        long h = f.Width * 31L + f.Height;
        for (int i = 0; i < f.Data.Length; i += 1031) h = h * 1000003 + f.Data[i];
        return h;
    }

    private WatchState Verify(Frame frame, Fit fit)
    {
        _names = Names.Check(frame, fit, Known);
        switch (_names.Verdict)
        {
            case Names.Verdict.Computers:
                _people = _same = 0;
                return WatchState.Reading;
            case Names.Verdict.Same:
                _people = 0;
                return ++_same >= 3 ? WatchState.AskName : WatchState.Checking;
            case Names.Verdict.People:
                _same = 0;
                return ++_people >= 4 ? WatchState.People : WatchState.Checking;
            default:
                return WatchState.Checking;
        }
    }

    // 사람이 "이 이름은 컴퓨터가 맞음" 이라고 함
    public void Trust(Names.Tag tag)
    {
        Known.Add(tag);
        _same = 0;
    }

    // 잘못 읽은 칸 고치기. tile = -1 이면 "패가 아님". 다음 Look 부터 그렇게 읽음
    public Eyes.Taught? Correct(Frame frame, Quad at, int tile)
    {
        if (Fit is not { } fit) return null;
        var lesson = Eyes.Lesson(frame, fit, at, tile);
        Eyes.Teach(lesson);
        return lesson;
    }
}
