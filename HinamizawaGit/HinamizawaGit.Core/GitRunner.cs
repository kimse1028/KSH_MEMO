using System.Diagnostics;
using System.Text;

namespace HinamizawaGit.Core;

// git 명령 한 번의 결과
public sealed class GitResult
{
    public required int ExitCode { get; init; }
    public required byte[] OutputBytes { get; init; }
    public required string Error { get; init; }
    public required string CommandLine { get; init; }
    public TimeSpan Elapsed { get; init; }

    private string? _output;
    public string Output => _output ??= GitText.Utf8.GetString(OutputBytes);

    public bool Ok => ExitCode == 0;

    // 화면에 보여줄 메시지: 오류가 있으면 오류, 없으면 출력 (git 은 진행 상황/안내를 stderr 로 내보냄)
    public string Message
    {
        get
        {
            var text = string.IsNullOrWhiteSpace(Error) ? Output : Error;
            return text.Trim();
        }
    }
}

public sealed class GitException : Exception
{
    public GitResult Result { get; }
    public GitException(GitResult result) : base(result.Message.Length > 0 ? result.Message : $"git 실패 (코드 {result.ExitCode})")
        => Result = result;
}

public sealed class GitRunOptions
{
    // 표준 입력으로 보낼 내용 (커밋 메시지, 패치)
    public byte[]? Input { get; init; }
    // 진행 상황 한 줄씩 (fetch/push/clone 의 --progress 출력. \r 로 덮어쓰는 줄도 한 줄씩 옴)
    public Action<string>? Progress { get; init; }
    // 성공으로 칠 종료 코드 (git diff --no-index 는 차이가 있으면 1)
    public int[]? OkExitCodes { get; init; }
    // 기록 창에 안 남길 명령 (상태 새로고침처럼 자주 도는 것)
    public bool Quiet { get; init; }
    // 넘기는 경로를 패턴이 아닌 글자 그대로 읽게 (GIT_LITERAL_PATHSPECS)
    public bool LiteralPaths { get; init; }
    // 로그인 창을 절대 띄우지 않음 (뒤에서 조용히 도는 조회. Git Credential Manager 도 창 없이 실패)
    public bool NonInteractive { get; init; }
}

// SSH 연결 방식. Auto = 보통은 OpenSSH(~/.ssh 키), 키가 거절되면 PuTTY(Pageant 키)로 한 번 더
public enum SshClient { Auto, OpenSsh, Putty }

// 실행한 명령 기록 (앱 아래 "기록" 패널)
public sealed record GitCommandLog(DateTime Time, string WorkDir, string CommandLine, int ExitCode, TimeSpan Elapsed, string Error);

// git.exe 를 직접 실행하는 곳. 사용자 PC 의 Git 설정(로그인 관리자, SSH 키, 훅, 전역 설정)을 그대로 씀
public sealed class GitRunner
{
    public string GitPath { get; }

    // 실행이 끝날 때마다 (화면 기록 패널용). 아무 스레드에서나 불림
    public event Action<GitCommandLog>? Executed;

    public GitRunner(string gitPath) => GitPath = gitPath;

    // ---------- SSH ----------
    public SshClient Ssh { get; set; } = SshClient.Auto;
    // PuTTY plink.exe 위치 (없으면 PuTTY 방식 못 씀)
    public string? PlinkPath { get; set; }
    // Pageant 가 떠 있나 (Auto 에서 PuTTY 로 다시 해볼지 정할 때). 테스트에서 바꿔 끼움
    public Func<bool> PageantRunning { get; set; } = GitLocator.IsPageantRunning;
    // Auto 에서 OpenSSH 가 거절되고 PuTTY 로 성공했을 때 (앱이 설정에 기억하고 알림). 아무 스레드에서나 불림
    public event Action? SwitchedToPutty;

    private bool UsePutty => Ssh == SshClient.Putty && PlinkPath != null;

    // OpenSSH 가 키 문제로 거절했나 (PuTTY 키를 쓰는 PC 에서 흔함: ~/.ssh 에 키가 없거나 known_hosts 에 서버가 없음)
    public static bool IsSshKeyFailure(string message)
        => message.Contains("Permission denied (publickey", StringComparison.Ordinal)
           || message.Contains("Host key verification failed", StringComparison.Ordinal)
           || message.Contains("no such identity", StringComparison.OrdinalIgnoreCase);

    // 로그인/키 문제로 실패했나 (자동 페치가 조용히 쉬고 사용자에게 한 번만 알릴 때). 네트워크 끊김은 여기 안 들어감
    // 다른 git 작업이 잠금 파일(index.lock, HEAD.lock, refs/... .lock)을 잡고 있어서 실패했나
    public static bool IsLockBusy(string message)
        => message.Contains(".lock': File exists", StringComparison.OrdinalIgnoreCase)
           || message.Contains("Another git process seems to be running", StringComparison.OrdinalIgnoreCase)
           || message.Contains("cannot lock ref", StringComparison.OrdinalIgnoreCase) && message.Contains("but expected", StringComparison.OrdinalIgnoreCase)
           || message.Contains("Unable to create '", StringComparison.Ordinal) && message.Contains(".lock'", StringComparison.Ordinal);

    public static bool IsAuthFailure(string message)
        => IsSshKeyFailure(message)
           || message.Contains("Authentication failed", StringComparison.OrdinalIgnoreCase)
           || message.Contains("could not read Username", StringComparison.OrdinalIgnoreCase)
           || message.Contains("could not read Password", StringComparison.OrdinalIgnoreCase)
           || message.Contains("terminal prompts disabled", StringComparison.OrdinalIgnoreCase)
           || message.Contains("Invalid username or password", StringComparison.OrdinalIgnoreCase)
           || message.Contains("HTTP Basic: Access denied", StringComparison.OrdinalIgnoreCase)
           || message.Contains("returned error: 401", StringComparison.Ordinal)
           || message.Contains("returned error: 403", StringComparison.Ordinal)
           || message.Contains("Enter passphrase", StringComparison.OrdinalIgnoreCase)
           || message.Contains("incorrect passphrase", StringComparison.OrdinalIgnoreCase)
           || message.Contains("No supported authentication methods", StringComparison.OrdinalIgnoreCase)
           || message.Contains("Server refused our key", StringComparison.OrdinalIgnoreCase)          // plink
           || message.Contains("Cannot confirm a host key", StringComparison.OrdinalIgnoreCase);      // plink -batch, 처음 보는 서버

    // plink 를 git 의 SSH 로: 경로는 / 로 (git 이 sh 로 실행해서 \ 가 섞이면 깨질 수 있음), -batch = 묻지 말고 실패
    public static string PlinkCommand(string plinkPath) => "\"" + plinkPath.Replace('\\', '/') + "\" -batch";

    // 모든 명령 앞에 붙이는 설정 (사용자 설정 파일은 안 건드리고 이번 실행에만)
    //  - core.quotepath=false: 한글 파일 이름을 \352\260\200 처럼 바꾸지 않고 그대로
    //  - color.ui=false: 색 코드 없이
    //  - i18n.logOutputEncoding=UTF-8: 커밋 메시지는 항상 UTF-8 로 받음
    //  - core.fsmonitor=false 는 안 넣음 (사용자가 켜 둔 거면 빠름)
    private static readonly string[] Prefix =
    {
        "-c", "core.quotepath=false",
        "-c", "color.ui=false",
        "-c", "i18n.logOutputEncoding=UTF-8",
        "--no-pager",
    };

    public Task<GitResult> RunAsync(string workDir, params string[] args) => RunAsync(workDir, args, null, default);

    public async Task<GitResult> RunAsync(string workDir, IReadOnlyList<string> args, GitRunOptions? options,
        CancellationToken ct = default)
    {
        options ??= new GitRunOptions();
        var first = await RunOnceAsync(workDir, args, options, UsePutty, ct).ConfigureAwait(false);
        // 자동: OpenSSH 키가 거절되면 PuTTY(Pageant) 키로 한 번 더. 인증 단계에서 끊겨서 원격에는 아무 일도 안 일어난 상태라 다시 해도 안전
        if (!first.Ok && Ssh == SshClient.Auto && PlinkPath != null && IsSshKeyFailure(first.Error) && PageantRunning())
        {
            var second = await RunOnceAsync(workDir, args, options, true, ct).ConfigureAwait(false);
            if (second.Ok)
            {
                Ssh = SshClient.Putty;
                SwitchedToPutty?.Invoke();
            }
            return second.Ok ? second : first;
        }
        return first;
    }

    private async Task<GitResult> RunOnceAsync(string workDir, IReadOnlyList<string> args, GitRunOptions options, bool putty,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(GitPath)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = GitText.Utf8,
        };
        foreach (var a in Prefix) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);

        // 터미널이 없으니 비밀번호를 터미널로 묻지 말고 바로 실패 (Git Credential Manager 창은 그대로 뜸)
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        // v3.5 Mac: Finder 에서 켠 앱의 PATH 는 짧아서 훅·자격 증명 도우미가 Homebrew 프로그램을 못 찾음
        if (OperatingSystem.IsMacOS()) psi.Environment["PATH"] = GitLocator.ExtendedPath(psi.Environment.TryGetValue("PATH", out var path) ? path : null);
        // 상태 새로고침이 index.lock 을 잡지 않게 (다른 도구와 동시에 써도 안 부딪힘)
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        // merge --continue 처럼 편집기를 여는 명령이 멈추지 않게 (기본 메시지 그대로)
        psi.Environment["GIT_EDITOR"] = "true";
        psi.Environment["GIT_SEQUENCE_EDITOR"] = "true";
        // 경로는 글자 그대로 (파일 이름에 * ? [ : 가 있어도 패턴으로 안 읽음). 경로를 넘기는 명령에만:
        // 전체에 켜면 stash push -u 가 새 파일을 못 치우는 등 git 내부 동작이 깨짐
        if (options.LiteralPaths) psi.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        // 메시지는 영어로 (오류 문구를 보고 판단하는 곳이 있어서)
        psi.Environment["LANGUAGE"] = "en";
        psi.Environment["LC_MESSAGES"] = "C";
        if (options.NonInteractive)
        {
            psi.Environment["GCM_INTERACTIVE"] = "never";
            psi.Environment.Remove("GIT_ASKPASS");
            psi.Environment.Remove("SSH_ASKPASS");
            // OpenSSH 8.4+: 키 암호/호스트 확인 창(askpass)을 띄우지 말고 바로 실패 (자동 페치가 창을 띄우면 안 됨)
            psi.Environment["SSH_ASKPASS_REQUIRE"] = "never";
        }
        if (putty && PlinkPath != null)
        {
            // SourceTree 가 PuTTY 를 쓸 때와 같은 방식. 사용자 설정(core.sshCommand)보다 앞섬
            psi.Environment["GIT_SSH_COMMAND"] = PlinkCommand(PlinkPath);
            psi.Environment["GIT_SSH_VARIANT"] = "plink";
        }

        string commandLine = "git " + string.Join(' ', args.Select(Quote));
        var sw = Stopwatch.StartNew();
        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"git 을 실행할 수 없음 ({GitPath}): {ex.Message}", ex);
        }

        using var reg = ct.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
        });

        var stdoutTask = ReadAllBytesAsync(process.StandardOutput.BaseStream);
        var stderrTask = ReadErrorAsync(process.StandardError, options.Progress);

        try
        {
            if (options.Input is { } input) await process.StandardInput.BaseStream.WriteAsync(input, CancellationToken.None);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // git 이 입력을 다 읽기 전에 끝남 (오류). 결과는 아래에서 그대로 받음
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        sw.Stop();
        ct.ThrowIfCancellationRequested();

        int code = process.ExitCode;
        var result = new GitResult
        {
            ExitCode = options.OkExitCodes is { } ok && ok.Contains(code) ? 0 : code,
            OutputBytes = stdout,
            Error = stderr,
            CommandLine = commandLine,
            Elapsed = sw.Elapsed,
        };
        if (!options.Quiet || code != 0)
            Executed?.Invoke(new GitCommandLog(DateTime.Now, workDir, commandLine, code, sw.Elapsed, stderr.Trim()));
        return result;
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms).ConfigureAwait(false);
        return ms.ToArray();
    }

    // stderr 를 읽으면서 진행 상황 줄을 넘겨줌. 최종 오류 문구에는 \r 로 덮어쓴 줄의 마지막 모습만 남김
    private static async Task<string> ReadErrorAsync(StreamReader reader, Action<string>? progress)
    {
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[1024];
        int n;
        while ((n = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
        {
            for (int i = 0; i < n; i++)
            {
                char c = buffer[i];
                if (c == '\r' || c == '\n')
                {
                    if (line.Length > 0)
                    {
                        var text = line.ToString();
                        progress?.Invoke(text);
                        if (c == '\n') all.Append(text).Append('\n');   // \r 로 끝난 줄은 곧 덮어써지는 진행률이라 안 남김
                        line.Clear();
                    }
                }
                else line.Append(c);
            }
        }
        if (line.Length > 0)
        {
            progress?.Invoke(line.ToString());
            all.Append(line);
        }
        return all.ToString();
    }

    public static string Quote(string arg)
        => arg.Length == 0 ? "\"\"" : arg.IndexOfAny(new[] { ' ', '"', '\t' }) >= 0 ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;
}

public static class GitText
{
    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    private static Encoding? _korean;

    // 한국 Windows 에서 흔한 CP949(EUC-KR) 파일도 diff 에서 글자가 깨지지 않게
    public static Encoding Korean
    {
        get
        {
            if (_korean != null) return _korean;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _korean = Encoding.GetEncoding(949);
            }
            catch
            {
                _korean = Encoding.Latin1;
            }
            return _korean;
        }
    }

    public static bool IsValidUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    // NUL 단위로 나눔 (git ... -z 출력)
    public static List<string> SplitNul(byte[] bytes)
    {
        var list = new List<string>();
        int start = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == 0)
            {
                list.Add(Utf8.GetString(bytes, start, i - start));
                start = i + 1;
            }
        }
        if (start < bytes.Length) list.Add(Utf8.GetString(bytes, start, bytes.Length - start));
        return list;
    }
}
