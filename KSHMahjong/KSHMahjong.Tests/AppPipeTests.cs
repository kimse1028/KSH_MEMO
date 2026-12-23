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
}
