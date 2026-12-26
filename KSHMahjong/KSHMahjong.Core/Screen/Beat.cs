namespace KshMahjong.Core.Screen;

// 같은 일이 얼마나 이어지는지 셈: 처음 본 때가 1, 그 뒤로 1/3초마다 1 씩 (v3.13)
//  이제 화면이 바뀌면 1/3초를 안 기다리고 바로 보므로(Watcher.Follow), 본 횟수로 세면 "세 번 이어서 그러면" 이 0.2초 만에 참이 됨
//   -> 볼 때마다 지난번부터 얼마나 지났는지(step)를 받아서 그만큼만 더함. 1 = 1/3초 (느린 PC 라 더 걸렸어도 1)
//  원래(v3.12): 볼 때마다 ++. 늘 1/3초에 한 번씩만 봐서 횟수가 곧 시간이었음
internal struct Beat
{
    private double _was;
    public double Now { get; private set; }

    public void Go(double step) => (_was, Now) = (Now, Now > 0 ? Now + step : 1);
    public void Stop() => _was = Now = 0;

    // 방금 n 번째가 됨 (원래: x == n)
    public readonly bool At(double n) => _was < n && Now >= n;
    // 방금 n 의 배수를 지남 (원래: x % n == 0)
    public readonly bool Every(double n) => Math.Floor(Now / n) > Math.Floor(_was / n);
}
