using System.IO.Pipes;

namespace KSHNote.Services;

// 한 번에 하나만 실행 (WPF 판 App.xaml.cs 와 같은 규칙: 나중에 켠 게 이김 -> 이전 것은 저장하고 꺼짐)
//  - Windows: WPF 판과 같은 이름의 Mutex/Event (StickyTodo.Instance / StickyTodo.Quit / StickyTodo.OpenSettings).
//    그래서 WPF 판과 이 판이 같이 떠 있는 일이 없고 KSH Client 의 "닫기" 신호도 그대로 먹음
//  - Mac·Linux: 이름 있는 Event 가 없어서 파이프(사용자별)로 "quit" / "settings" 한 줄을 주고받음
public sealed class SingleInstance : IDisposable
{
    private const string InstanceName = "StickyTodo.Instance";
    private const string QuitName = "StickyTodo.Quit";
    private const string OpenSettingsName = "StickyTodo.OpenSettings";
    private const string PipeName = "KSHNote.Instance";

    private Mutex? _mutex;
    private bool _ownsMutex;
    private volatile bool _disposed;

    // "--settings" 로 켰을 때: 떠 있는 앱에 설정 열라고만 하고 끝낼지 (true = 떠 있는 앱이 받음)
    public static bool SignalSettings()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(OpenSettingsName, out var handle)) return false;
                using (handle) handle.Set();
                return true;
            }
            catch
            {
                return false;
            }
        }
        return Send("settings", 300);
    }

    // 떠 있는 앱을 닫고(최대 5초 기다림) 이 앱이 이어받음. 그 뒤 신호가 오면 onQuit / onSettings (다른 스레드에서 부름)
    public void TakeOver(Action onQuit, Action onSettings)
    {
        try
        {
            if (OperatingSystem.IsWindows()) TakeOverWindows(onQuit, onSettings);
            else TakeOverPipe(onQuit, onSettings);
        }
        catch
        {
            // 신호를 못 만들면 그냥 실행 (예전처럼)
        }
    }

    private void TakeOverWindows(Action onQuit, Action onSettings)
    {
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
        _mutex = new Mutex(false, InstanceName);
        _ownsMutex = TryTake(0);
        if (!_ownsMutex)
        {
            quit.Set();
            _ownsMutex = TryTake(5000);
        }
        quit.Reset();

        new Thread(() => { quit.WaitOne(); if (!_disposed) onQuit(); }) { IsBackground = true, Name = "KSHNote quit listener" }.Start();

        var openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, OpenSettingsName);
        new Thread(() =>
        {
            while (!_disposed)
            {
                openSettings.WaitOne();
                if (!_disposed) onSettings();
            }
        }) { IsBackground = true, Name = "KSHNote settings listener" }.Start();
    }

    private bool TryTake(int timeoutMs)
    {
        try { return _mutex!.WaitOne(timeoutMs); }
        catch (AbandonedMutexException) { return true; }
    }

    private void TakeOverPipe(Action onQuit, Action onSettings)
    {
        if (Send("quit", 300))
        {
            // 이전 것이 저장하고 꺼질 때까지 (파이프가 사라질 때까지) 최대 5초
            var until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until && Send("ping", 150)) Thread.Sleep(100);
        }

        new Thread(() =>
        {
            while (!_disposed)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    using var reader = new StreamReader(server);
                    using var writer = new StreamWriter(server) { AutoFlush = true };
                    var message = reader.ReadLine();
                    writer.WriteLine("ok");
                    if (_disposed) return;
                    // quit 뒤에도 계속 대답함 (새로 켠 쪽은 대답이 끊길 때 = 이 앱이 저장하고 꺼졌을 때까지 기다림)
                    if (message == "quit") onQuit();
                    if (message == "settings") onSettings();
                }
                catch
                {
                    if (_disposed) return;
                    Thread.Sleep(500);
                }
            }
        }) { IsBackground = true, Name = "KSHNote instance pipe" }.Start();
    }

    private static bool Send(string message, int timeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            // leaveOpen: 안 그러면 reader 가 파이프를 먼저 닫아서 writer 가 닫힐 때 예외 -> "ok" 를 받고도 늘 false 였음
            // (떠 있던 앱이 저장하고 꺼질 때까지 안 기다렸음. 3.6 에서 고침, Shared/Avalonia/AppPipe.cs 와 같은 버그)
            // 원래: new StreamWriter(client) { AutoFlush = true } / new StreamReader(client)
            using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, leaveOpen: true);
            writer.WriteLine(message);
            return reader.ReadLine() == "ok";
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
        }
    }
}
