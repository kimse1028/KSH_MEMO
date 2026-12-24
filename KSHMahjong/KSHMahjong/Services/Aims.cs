namespace KshMahjong.Services;

// 노릴 역을 계속 새로 셈: 상대 차례에도 판이 바뀔 때마다 지금 손을 끝까지 둬 봄. 내 차례엔 훈수가 추천대로 둬 본 값을 그대로 씀
//  - 셈이 판보다 느리면 하던 것을 마치고 제일 새 판으로 넘어감 (새 판이 올 때마다 그만두면 끝까지 아무것도 못 보여 줄 수 있음)
//  - 손이 그대로면 앞에 본 값과 섞어서 숫자가 덜 흔들림
public sealed class Aims
{
    public static int Runs { get; set; } = 1000;            // 한 번에 몇 번 둬 볼지. 점검 모드에선 적게

    private CancellationTokenSource _stop = new();
    private GameView? _next;                                // 셈하는 사이에 들어온 제일 새 판
    private bool _busy;
    private string _seen = "", _hand = "";                  // 마지막에 본 판, 지금 값이 어느 손 것인지

    public Outlook Now { get; private set; } = Outlook.None;
    public event Action? Changed;

    // 상대 차례의 판 (손패 13장)
    public void See(GameView view)
    {
        if (view.Hand.Count % 3 != 1) return;
        string key = $"{Hand(view, -1)}|{string.Join(',', view.Rivers.Select(r => r.Count))}|{string.Join(',', view.Melds.Select(m => m.Count))}|{string.Join(',', view.DoraIndicators)}|{string.Join(',', view.Riichi)}";
        if (key == _seen) return;
        _seen = key;
        _next = view;
        if (!_busy) _ = WorkAsync();
    }

    private async Task WorkAsync()
    {
        _busy = true;
        while (_next is { } view)
        {
            _next = null;
            var stop = _stop.Token;
            try
            {
                var o = await Task.Run(() => Coach.Look(view, 1, Runs, stop), stop);
                if (!stop.IsCancellationRequested) Put(o, Hand(view, -1));
            }
            catch (OperationCanceledException) { }
            catch (Exception) { }                           // 화면을 잘못 읽어 말이 안 되는 판. 다음 판에서 다시 셈
        }
        _busy = false;
    }

    // 내 차례의 훈수가 나옴
    public void Take(Game.Moment m)
    {
        var act = m.Advice!.Best.Act;
        Put(m.Advice.Best.Outlook, act.IsDiscard ? Hand(m.View, act.Tile) : act.Kind == ActKind.Pass ? Hand(m.View, -1) : "");
    }

    // 내 차례라 훈수가 셈하는 중: 뒤에서 돌던 것은 그만 (숫자는 그대로 둠)
    public void Pause()
    {
        _next = null;
        _seen = "";
        _stop.Cancel();
        _stop = new CancellationTokenSource();
    }

    public void Clear()
    {
        Pause();
        _hand = "";
        Now = Outlook.None;
        Changed?.Invoke();
    }

    private void Put(Outlook o, string hand)
    {
        Now = hand != "" && hand == _hand ? o.Blend(Now) : o;
        _hand = hand;
        Changed?.Invoke();
    }

    // 버리고 난 13장
    private static string Hand(GameView v, int discard)
    {
        var hand = v.Hand.ToList();
        if (discard >= 0) hand.Remove(discard);
        hand.Sort();
        return string.Join(' ', hand) + "/" + v.Melds[0].Count;
    }
}
