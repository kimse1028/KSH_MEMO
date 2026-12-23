using System.Text.Json;
using System.Text.Json.Serialization;

namespace KshMahjong.Core;

// 판을 저장하는 모양 (오답 다시 풀기). 패 번호 + 표시: 리치 선언 64, 쯔모기리 128
public sealed class SavedView
{
    public int[] Hand { get; set; } = Array.Empty<int>();
    public int[][] Rivers { get; set; } = Array.Empty<int[]>();
    public int[] Dora { get; set; } = Array.Empty<int>();
    public int Round { get; set; } = Tiles.East;
    public int Seat { get; set; } = Tiles.South;
    public int Turn { get; set; } = 1;

    public static SavedView From(HandView v) => new()
    {
        Hand = v.Hand.ToArray(),
        Rivers = v.Rivers.Select(r => r.Select(t => t.Tile | (t.Riichi ? 64 : 0) | (t.Drawn ? 128 : 0)).ToArray()).ToArray(),
        Dora = v.DoraIndicators.ToArray(),
        Round = v.RoundWind, Seat = v.SeatWind, Turn = v.Turn,
    };

    // 파일이 깨졌으면 null
    public HandView? ToView()
    {
        static bool Ok(int id) => id is >= 0 and < Tiles.Ids;
        if (Hand.Length != 14 || !Hand.All(Ok) || Rivers.Length != 4 || Dora.Length == 0 || !Dora.All(Ok)) return null;
        if (Rivers.Any(r => r == null || r.Any(x => !Ok(x & 63)))) return null;
        if (Round is < 27 or > 30 || Seat is < 27 or > 30) return null;
        return new HandView
        {
            Hand = Hand,
            Rivers = Rivers.Select(r => (IReadOnlyList<RiverTile>)r.Select(x => new RiverTile(x & 63, (x & 64) != 0, (x & 128) != 0)).ToArray()).ToArray(),
            DoraIndicators = Dora, RoundWind = Round, SeatWind = Seat, Turn = Math.Clamp(Turn, 1, 18),
        };
    }

    [JsonIgnore]
    public string Key => string.Join(",", Hand.Order()) + "|" + Turn + "|" + string.Join(";", Rivers.Select(r => r.Length));
}

// 틀린 문제. 다시 맞힐 때마다 다음 차례가 멀어지고(1일 -> 3일 -> 7일), 네 번 맞히면 졸업
public sealed class ReviewItem
{
    public Mode Mode { get; set; }
    public SavedView View { get; set; } = new();
    public DateTimeOffset Due { get; set; }
    public int Step { get; set; }
}

public sealed class SkillRecord
{
    public int Seen { get; set; }
    public int Right { get; set; }
    // 최근 20문제 (1 맞음, 0 틀림). 약점은 이걸로 봄
    public List<int> Recent { get; set; } = new();
    [JsonIgnore] public double Rate => Recent.Count == 0 ? 0 : Recent.Average();
}

public sealed class DayRecord
{
    public int Seen { get; set; }
    public int Right { get; set; }
    public double Seconds { get; set; }
}

public sealed class ModeRecord
{
    public int Level { get; set; } = 1;
    public List<int> AtLevel { get; set; } = new();     // 이 단계에서 최근 8문제
}

// 훈련 기록: 약점, 단계, 오답, 날마다 푼 수. progress.json 하나
public sealed class Progress
{
    private const int Window = 8, KeepRecent = 20, MaxReviews = 200;
    private static readonly TimeSpan[] Steps = { TimeSpan.FromMinutes(10), TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromDays(7) };

    public Dictionary<Skill, SkillRecord> Skills { get; set; } = new();
    public Dictionary<Mode, ModeRecord> Modes { get; set; } = new();
    public Dictionary<string, DayRecord> Days { get; set; } = new();
    public List<ReviewItem> Reviews { get; set; } = new();

    public ModeRecord Of(Mode mode) => Modes.TryGetValue(mode, out var m) ? m : Modes[mode] = new ModeRecord();
    public int LevelOf(Mode mode) => Math.Clamp(Of(mode).Level, 1, ProblemMaker.Levels);

    // 한 문제 기록. 단계가 바뀌었으면 +1 / -1
    public int Add(Problem p, bool right, double seconds, DateTimeOffset now, bool review = false)
    {
        var skill = Skills.TryGetValue(p.Skill, out var s) ? s : Skills[p.Skill] = new SkillRecord();
        skill.Seen++;
        if (right) skill.Right++;
        skill.Recent.Add(right ? 1 : 0);
        if (skill.Recent.Count > KeepRecent) skill.Recent.RemoveAt(0);

        string key = now.ToString("yyyy-MM-dd");
        var day = Days.TryGetValue(key, out var d) ? d : Days[key] = new DayRecord();
        day.Seen++;
        if (right) day.Right++;
        day.Seconds += seconds;

        Schedule(p, right, now);
        return review ? 0 : Adjust(p, right);
    }

    // 최근 8문제 중 7개 맞히면 다음 단계, 3개 아래면 한 단계 내림. 다른 단계 문제가 나왔을 땐 안 셈
    private int Adjust(Problem p, bool right)
    {
        var m = Of(p.Mode);
        m.Level = LevelOf(p.Mode);
        if (p.Level != m.Level) return 0;
        m.AtLevel.Add(right ? 1 : 0);
        if (m.AtLevel.Count > Window) m.AtLevel.RemoveAt(0);
        if (m.AtLevel.Count < Window) return 0;
        int sum = m.AtLevel.Sum();
        int move = sum >= Window - 1 && m.Level < ProblemMaker.Levels ? 1 : sum < 3 && m.Level > 1 ? -1 : 0;
        if (move != 0) { m.Level += move; m.AtLevel.Clear(); }
        return move;
    }

    private void Schedule(Problem p, bool right, DateTimeOffset now)
    {
        var saved = SavedView.From(p.View);
        var item = Reviews.FirstOrDefault(r => r.Mode == p.Mode && r.View.Key == saved.Key);
        if (!right)
        {
            if (item == null) Reviews.Add(item = new ReviewItem { Mode = p.Mode, View = saved });
            item.Step = 0;
            item.Due = now + Steps[0];
            if (Reviews.Count > MaxReviews) Reviews.RemoveAt(0);
        }
        else if (item != null)
        {
            if (++item.Step >= Steps.Length) Reviews.Remove(item);
            else item.Due = now + Steps[item.Step];
        }
    }

    public List<ReviewItem> DueReviews(DateTimeOffset now) => Reviews.Where(r => r.Due <= now).OrderBy(r => r.Due).ToList();

    // 제일 약한 것: 최근 5문제 넘게 푼 것 중 정답률이 제일 낮은 것 (85% 넘으면 약점 아님)
    public Skill? Weakest()
    {
        var list = Skills.Where(s => s.Value.Recent.Count >= 5 && s.Value.Rate < 0.85).OrderBy(s => s.Value.Rate).ToList();
        return list.Count == 0 ? null : list[0].Key;
    }

    // 며칠째 이어서 풀었는지 (오늘 아직 안 풀었으면 어제까지)
    public int Streak(DateTimeOffset now)
    {
        var day = now.Date;
        if (!Days.ContainsKey(day.ToString("yyyy-MM-dd"))) day = day.AddDays(-1);
        int n = 0;
        while (Days.ContainsKey(day.ToString("yyyy-MM-dd"))) { n++; day = day.AddDays(-1); }
        return n;
    }

    // ---------- 파일 ----------
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    // 못 읽으면 null (부르는 쪽이 깨진 파일을 따로 남겨 둠)
    public static Progress? FromJson(string text)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Progress>(text, Json);
            if (p == null) return null;
            p.Skills ??= new(); p.Modes ??= new(); p.Days ??= new(); p.Reviews ??= new();
            p.Reviews.RemoveAll(r => r?.View?.ToView() == null);
            return p;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
