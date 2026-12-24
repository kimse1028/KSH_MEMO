using System.Text.Json;

namespace KshMahjong.Services;

// 두는 중인 대국 하나: 규칙(Round)을 한 걸음씩 밀고, 컴퓨터 셋의 선택은 여기서 바로 답함
//  - 이어서 두기: 국이 시작될 때 상태 + 그 국에서 내가 고른 것만 저장 (match.json). 다시 켜면 그 국을 처음부터 빠르게 따라 둠
//    컴퓨터 상대가 바뀐 새 버전에서 안 맞으면 그 국만 처음부터
public sealed class Game
{
    // 내가 고른 자리 하나 (국이 끝나면 아까운 선택을 다시 봄)
    public sealed class Moment
    {
        public required GameView View { get; init; }
        public required Ask Ask { get; init; }
        public required Coach Coach { get; init; }
        public required string Round { get; init; }
        public Act Act { get; set; }
        public Advice? Advice { get; set; }                 // 계산이 끝나기 전에 고르면 나중에 채워짐
        public bool Failed { get; set; }                    // 셈하다 막힘 (화면을 잘못 읽어서 있을 수 없는 판)
        public Choice? Mine => Advice?.Of(Act);
        public bool Good => Advice is { } a && Mine is { } m && a.IsGood(m);
        public bool Miss => Advice is { } a && Mine is { } m && a.IsMiss(m);
    }

    private sealed class Saved
    {
        public required Match.State State { get; set; }
        public List<int> Acts { get; set; } = new();
        public string[] Rivals { get; set; } = Array.Empty<string>();
        public int Good { get; set; }
        public int Total { get; set; }
    }

    private static string FilePath => Path.Combine(Settings.FolderPath, "match.json");

    private readonly Saved _saved;
    private readonly Bot _bot = new();
    private IEnumerator<Step> _steps;
    private Queue<int> _replay = new();

    public Match Match { get; }
    public Round Round => Match.Current;
    public Ask? Waiting { get; private set; }                // 내가 골라야 하는 것
    public IReadOnlyList<string> Rivals => _saved.Rivals;    // 하가, 대면, 상가의 캐릭터
    public List<Moment> Moments { get; } = new();            // 이번에 켠 뒤로 고른 자리 전부
    public int Good => _saved.Good;                          // 훈수와 같은 (거의 같은) 선택
    public int Total => _saved.Total;
    public string RoundName => Match.RoundName(Round.RoundIndex) + (Round.Honba > 0 ? $" {Round.Honba}본장" : "");

    private Game(Saved saved)
    {
        _saved = saved;
        Match = new Match(saved.State);
        _steps = Round.Play().GetEnumerator();
        _replay = new Queue<int>(saved.Acts);
    }

    public static Game Start(int seed, bool south, IEnumerable<string> rivals)
    {
        var game = new Game(new Saved { State = new Match(seed, south).Save(), Rivals = rivals.ToArray() });
        game.Write();
        return game;
    }

    public static bool HasSaved => File.Exists(FilePath);

    public static Game? Load()
    {
        try
        {
            if (!HasSaved) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath));
            if (saved?.State is not { Scores.Length: 4 } || saved.Rivals.Length != 3) throw new InvalidDataException();
            var game = new Game(saved);
            game.CatchUp();
            return game;
        }
        catch
        {
            try { File.Move(FilePath, FilePath + ".broken", overwrite: true); } catch { }     // 지우지 않고 옆에 남김
            return null;
        }
    }

    // 저장된 선택을 따라 내가 골라야 하는 자리까지
    private void CatchUp()
    {
        try
        {
            while (_replay.Count > 0 && Round.Result == null) Advance();
            _replay.Clear();
        }
        catch (InvalidOperationException)
        {
            // 저장된 선택이 지금 규칙·상대와 안 맞음 -> 이 국을 처음부터
            _saved.Acts.Clear();
            _replay.Clear();
            Match.Redeal();
            _steps = Round.Play().GetEnumerator();
            Waiting = null;
        }
    }

    // 다음에 일어난 일. 내가 골라야 하면 그 Ask 를 돌려주고 Answer 를 기다림. 국이 끝났으면 null
    public Step? Advance()
    {
        while (_steps.MoveNext())
        {
            if (_steps.Current is not Ask ask) return _steps.Current;
            if (ask.Seat != 0) ask.Answer = _bot.Choose(Round.View(ask.Seat), ask);
            else if (_replay.TryDequeue(out int code)) ask.Answer = Act.From(code);
            else return Waiting = ask;
        }
        return null;
    }

    public void Answer(Act act)
    {
        if (Waiting is not { } ask) return;
        ask.Answer = act;
        Waiting = null;
        _saved.Acts.Add(act.Code);
        Write();
    }

    public void Count(Moment m)
    {
        _saved.Total++;
        if (m.Good) _saved.Good++;
        Write();
    }

    // 다음 국. 대국이 끝났으면 false (저장 파일도 지움)
    public bool NextRound()
    {
        if (!Match.Next())
        {
            Discard();
            return false;
        }
        _saved.State = Match.Save();
        _saved.Acts.Clear();
        _steps = Round.Play().GetEnumerator();
        Write();
        return true;
    }

    private bool _over;

    private void Discard()
    {
        _over = true;
        try { File.Delete(FilePath); } catch { }
    }

    private void Write()
    {
        if (!_over) Settings.WriteFile(FilePath, JsonSerializer.Serialize(_saved));
    }
}

// 끝난 대국 기록 (matches.json): 첫 화면 한 줄과 대국 끝 화면에 씀
public sealed record MatchRecord(DateTimeOffset At, bool South, int Rank, int Score, int Good, int Total);

public static class MatchLog
{
    private const int Keep = 300;
    private static string FilePath => Path.Combine(Settings.FolderPath, "matches.json");
    public static List<MatchRecord> All { get; private set; } = new();

    public static void Load()
    {
        All = new();
        try
        {
            if (File.Exists(FilePath)) All = JsonSerializer.Deserialize<List<MatchRecord>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch
        {
            try { File.Move(FilePath, FilePath + ".broken", overwrite: true); } catch { }
        }
    }

    public static void Add(MatchRecord r)
    {
        All.Add(r);
        if (All.Count > Keep) All.RemoveRange(0, All.Count - Keep);
        Settings.WriteFile(FilePath, JsonSerializer.Serialize(All));
    }

    // 최근 열 판
    public static string? Line()
    {
        var last = All.TakeLast(10).ToList();
        if (last.Count == 0) return null;
        int total = last.Sum(r => r.Total);
        return $"최근 대국 {last.Count}판 평균 {last.Average(r => r.Rank):0.0}위" + (total >= 20 ? $", 추천대로 둔 것 {last.Sum(r => r.Good) * 100.0 / total:0}%" : "");
    }
}
