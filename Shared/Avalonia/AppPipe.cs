using System.IO.Pipes;

namespace Ksh.Ui;

// 앱끼리 한 줄 신호 주고받기 (Avalonia 판 공용, 3.5). Mac·Linux 엔 Windows 의 이름 있는 Event/Mutex 가 없어서 파이프로 함
//  - 파이프 이름: 앱마다 하나 ("KSHUsage.Instance", "KSHSource.Instance", "KSHClient.Instance", Note 는 "KSHNote.Instance")
//  - 보내는 말: "quit"(저장하고 꺼짐, KSH Client 가 업데이트·제거 전에), "show"(앞으로), "settings", "open <경로>" ...
//  - 받는 쪽은 "ok" 로 대답. 대답이 오면 그 앱이 떠 있는 것
//  - 사용자별(PipeOptions.CurrentUserOnly): 다른 사용자 앱과 섞이지 않음
public static class AppPipe
{
    // 떠 있는 앱에 한 줄 보냄. 받았으면 true
    public static bool Send(string pipe, string message, int timeoutMs = 400)
    {
        // Mac·Linux: 받는 쪽이 앞 신호를 마치고 파이프를 새로 여는 사이에 붙으면 바로 끊김 -> 시간이 남았으면 다시 보냄 (3.8 에서 고침)
        // 원래: 한 번만 보내고 끊기면 false (연달아 보내면 80번에 한 번쯤 못 받은 것으로 나왔음)
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            int left = timeoutMs - (int)clock.ElapsedMilliseconds;
            if (left <= 0) return false;
            try
            {
                using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                client.Connect(left);
                // leaveOpen: 닫는 순서가 reader -> writer 라, 안 그러면 reader 가 파이프를 먼저 닫고 writer 가 닫힐 때 예외가 남
                // -> "ok" 를 받고도 늘 false 였음 (3.5: 두 번째 창이 또 뜨고 Quit 이 안 기다림. 3.6 에서 고침)
                // 원래: new StreamWriter(client) { AutoFlush = true } / new StreamReader(client)
                using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(client, leaveOpen: true);
                writer.WriteLine(message);
                if (reader.ReadLine() is { } answer) return answer == "ok";
            }
            catch (IOException)
            {
                // 끊김: 아래에서 잠깐 쉬고 다시
            }
            catch
            {
                return false;
            }
            Thread.Sleep(20);
        }
    }

    // 떠 있는지만 (대답하는지)
    public static bool IsRunning(string pipe) => Send(pipe, "ping", 250);

    // "quit" 을 보내고 꺼질 때까지(대답이 끊길 때까지) 기다림. 안 떠 있었으면 바로 true
    public static bool Quit(string pipe, int waitMs = 5000)
    {
        if (!Send(pipe, "quit", 400)) return true;
        var until = DateTime.UtcNow.AddMilliseconds(waitMs);
        while (DateTime.UtcNow < until)
        {
            if (!IsRunning(pipe)) return true;
            Thread.Sleep(120);
        }
        return !IsRunning(pipe);
    }

    // 신호 받기 시작 (다른 스레드에서 onMessage 를 부름: UI 는 Dispatcher 로 넘길 것). Dispose 하면 멈춤
    public static IDisposable Listen(string pipe, Action<string> onMessage) => new Listener(pipe, onMessage);

    private sealed class Listener : IDisposable
    {
        private volatile bool _disposed;

        public Listener(string pipe, Action<string> onMessage)
        {
            new Thread(() =>
            {
                while (!_disposed)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1,
                            PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                        server.WaitForConnection();
                        using var reader = new StreamReader(server);
                        using var writer = new StreamWriter(server) { AutoFlush = true };
                        var message = reader.ReadLine() ?? "";
                        writer.WriteLine("ok");
                        if (_disposed) return;
                        if (message != "ping") onMessage(message);
                    }
                    catch
                    {
                        if (_disposed) return;
                        Thread.Sleep(100);              // 원래 500: 끊긴 뒤 반 초 동안 다음 신호(기본 0.4초 기다림)를 못 받았음
                    }
                }
            }) { IsBackground = true, Name = "KSH pipe " + pipe }.Start();
        }

        public void Dispose() => _disposed = true;
    }
}
