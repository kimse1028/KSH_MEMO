using Ksh.Ui;

namespace KshMahjong.Tests;

// 앱끼리 신호 (Shared/Avalonia/AppPipe): 두 번째로 켠 앱이 첫 앱을 불러내고 끝나는지, 업데이트 전에 꺼질 때까지 기다리는지
public class AppPipeTests
{
    [Fact]
    public void SendIsTrueOnlyWhenSomeoneAnswers()
    {
        var name = "KSHTest." + Guid.NewGuid().ToString("N")[..8];
        Assert.False(AppPipe.Send(name, "show", 200));

        var got = new List<string>();
        using var arrived = new AutoResetEvent(false);
        using (AppPipe.Listen(name, m => { lock (got) got.Add(m); arrived.Set(); }))
        {
            Assert.True(AppPipe.Send(name, "show", 5000));
            Assert.True(arrived.WaitOne(5000));
            Assert.True(AppPipe.Send(name, "open 한글 경로", 5000));
            Assert.True(arrived.WaitOne(5000));
        }
        Assert.Equal(new[] { "show", "open 한글 경로" }, got);
    }

    // 쉬지 않고 연달아 보내도 다 받음 (앞 연결이 닫히는 순간에 붙으면 끊기던 것)
    [Fact]
    public void BackToBackMessagesAllArrive()
    {
        var name = "KSHTest." + Guid.NewGuid().ToString("N")[..8];
        int got = 0;
        using (AppPipe.Listen(name, _ => Interlocked.Increment(ref got)))
            for (int i = 0; i < 300; i++) Assert.True(AppPipe.Send(name, "show", 5000), $"{i}번째를 못 받음");
        Assert.True(got >= 299, $"300개 중 {got}개");      // 마지막 것은 아직 처리 중일 수 있음
    }
}
