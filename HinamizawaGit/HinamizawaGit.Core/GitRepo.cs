using System.Globalization;
using System.Text;

namespace HinamizawaGit.Core;

public enum ResetMode { Soft, Mixed, Hard }
public enum MergeMode { Default, NoFastForward, FastForwardOnly, Squash }
public enum ConflictSide { Ours, Theirs }

public sealed record PushOptions(string Remote, string LocalBranch, string? RemoteBranch, bool SetUpstream,
    bool ForceWithLease = false, bool Tags = false);

public sealed record PullOptions(string? Remote, string? Branch, bool Rebase, bool AutoStash);

// PR 병합 미리 보기 결과. Conflicts 가 비면 깨끗하게 합쳐짐
public sealed record MergeCheck(IReadOnlyList<string> Conflicts)
{
    public bool Clean => Conflicts.Count == 0;
}

// 자동 페치 결과. Changed = 원격 브랜치가 바뀜, NeedsLogin = 로그인/SSH 키 문제로 실패 (사용자가 한 번 직접 해야 함)
public sealed record BackgroundFetchResult(GitResult Result, bool Changed, bool NeedsLogin)
{
    public bool Ok => Result.Ok;
}

// 저장소 하나. 읽기(상태, 로그, diff)와 쓰기(스테이지, 커밋, 브랜치, 원격) 전부 여기서 git 을 부름
public sealed class GitRepo
{
    public GitRunner Git { get; }
    public string Root { get; }
    public string GitDir { get; }
    public string Name => Path.GetFileName(Root.TrimEnd('/', '\\'));

    // 추적 안 하는 파일 버리기에 쓰는 삭제 함수. 앱은 휴지통으로 보내는 함수로 바꿔 끼움
    public Func<string, Task> DeleteFile { get; set; } = path =>
    {
        File.Delete(path);
        return Task.CompletedTask;
    };

    // 쓰기 명령은 한 번에 하나씩 (index.lock 충돌 방지)
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private GitRepo(GitRunner git, string root, string gitDir)
    {
        Git = git;
        Root = root;
        GitDir = gitDir;
    }

    public static async Task<GitRepo?> OpenAsync(GitRunner git, string path)
    {
        if (!Directory.Exists(path)) return null;
        var r = await git.RunAsync(path, new[] { "rev-parse", "--show-toplevel", "--absolute-git-dir" }, new GitRunOptions { Quiet = true });
        if (!r.Ok) return null;
        var lines = r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2) return null;
        return new GitRepo(git, Normalize(lines[0]), Normalize(lines[1]));
    }

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    // ===================== 실행 도우미 =====================

    private Task<GitResult> Read(params string[] args)
        => Git.RunAsync(Root, args, new GitRunOptions { Quiet = true });

    // 파일 경로를 넘기는 읽기 (diff -- 경로)
    private Task<GitResult> ReadPaths(params string[] args)
        => Git.RunAsync(Root, args, new GitRunOptions { Quiet = true, LiteralPaths = true });

    private Task<GitResult> Read(GitRunOptions options, params string[] args)
        => Git.RunAsync(Root, args, options);

    // 다른 도구(IntelliJ, SourceTree, 터미널)가 잠깐 잠금 파일을 잡고 있어서 실패하면 조금 기다렸다 다시 함.
    // git 은 잠금을 못 잡으면 아무것도 안 바꾸고 멈추므로 다시 해도 안전. 합쳐 2초쯤 기다림
    internal static readonly int[] LockRetryDelaysMs = { 250, 600, 1200 };

    private async Task<GitResult> Write(GitRunOptions? options, params string[] args)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // 원래: 한 번만 실행 -> 잠금 충돌이면 바로 오류
            var r = await Git.RunAsync(Root, args, options).ConfigureAwait(false);
            foreach (var delay in LockRetryDelaysMs)
            {
                if (r.Ok || !GitRunner.IsLockBusy(r.Message)) break;
                await Task.Delay(delay).ConfigureAwait(false);
                r = await Git.RunAsync(Root, args, options).ConfigureAwait(false);
            }
            return r;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private Task<GitResult> Write(params string[] args) => Write(null, args);

    // 파일 여러 개: 명령줄 길이 제한(Windows 32K)을 피하려고 표준 입력으로 경로를 넘김
    private Task<GitResult> WritePaths(IEnumerable<string> paths, params string[] args)
    {
        var input = Encoding.UTF8.GetBytes(string.Join('\0', paths) + "\0");
        return Write(new GitRunOptions { Input = input, LiteralPaths = true }, args.Concat(new[] { "--pathspec-from-file=-", "--pathspec-file-nul" }).ToArray());
    }

    private static GitResult Ensure(GitResult r) => r.Ok ? r : throw new GitException(r);

    // ===================== 상태 =====================

    public async Task<RepoStatus> GetStatusAsync()
    {
        var r = Ensure(await Read("status", "--porcelain=v2", "--branch", "-z", "--untracked-files=all"));
        var status = StatusParser.Parse(r.OutputBytes);
        ReadState(status);
        return status;
    }

    private void ReadState(RepoStatus status)
    {
        string P(string name) => Path.Combine(GitDir, name);
        if (Directory.Exists(P("rebase-merge")) || (Directory.Exists(P("rebase-apply")) && !File.Exists(P("rebase-apply/applying"))))
        {
            status.State = RepoState.Rebasing;
            foreach (var dir in new[] { "rebase-merge", "rebase-apply" })
            {
                var head = P(Path.Combine(dir, "head-name"));
                if (File.Exists(head))
                {
                    var name = File.ReadAllText(head).Trim();
                    status.RebaseBranch = name.StartsWith("refs/heads/") ? name[11..] : name;
                    break;
                }
            }
        }
        else if (File.Exists(P("MERGE_HEAD"))) status.State = RepoState.Merging;
        else if (File.Exists(P("CHERRY_PICK_HEAD"))) status.State = RepoState.CherryPicking;
        else if (File.Exists(P("REVERT_HEAD"))) status.State = RepoState.Reverting;
        else status.State = RepoState.Clean;
    }

    // 병합 중이면 git 이 만들어 둔 병합 메시지 (주석 줄 뺌). 커밋 창에 미리 채움
    public string? ReadMergeMessage()
    {
        var path = Path.Combine(GitDir, "MERGE_MSG");
        if (!File.Exists(path)) return null;
        var lines = File.ReadAllLines(path).Where(l => !l.StartsWith('#'));
        return string.Join('\n', lines).Trim();
    }

    // ===================== 브랜치, 태그 =====================

    public async Task<List<GitRef>> GetRefsAsync()
    {
        const string format = "%(refname)%00%(objectname)%00%(*objectname)%00%(upstream:short)%00%(upstream:track,nobracket)%00%(HEAD)%00%(symref)%00%(creatordate:unix)%00%(contents:subject)";
        var r = Ensure(await Read("for-each-ref", "--format=" + format, "refs/heads", "refs/remotes", "refs/tags"));
        var list = new List<GitRef>();
        foreach (var line in r.Output.Split('\n'))
        {
            var f = line.Split('\0');
            if (f.Length < 9) continue;
            if (f[6].Length > 0) continue;   // origin/HEAD 같은 별명은 뺌
            string full = f[0];
            RefKind kind;
            string name;
            if (full.StartsWith("refs/heads/")) { kind = RefKind.LocalBranch; name = full[11..]; }
            else if (full.StartsWith("refs/remotes/")) { kind = RefKind.RemoteBranch; name = full[13..]; }
            else if (full.StartsWith("refs/tags/")) { kind = RefKind.Tag; name = full[10..]; }
            else continue;

            string target = f[2].Length > 0 ? f[2] : f[1];
            int ahead = 0, behind = 0;
            bool gone = false;
            foreach (var part in f[4].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == "gone") gone = true;
                else if (part.StartsWith("ahead ")) int.TryParse(part[6..], out ahead);
                else if (part.StartsWith("behind ")) int.TryParse(part[7..], out behind);
            }
            DateTimeOffset? date = long.TryParse(f[7], out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix) : null;
            list.Add(new GitRef(full, name, kind, target, f[3].Length > 0 ? f[3] : null, ahead, behind, gone,
                f[5] == "*", date, f[8]));
        }
        return list;
    }

    public async Task<List<RemoteInfo>> GetRemotesAsync()
    {
        var r = await Read("remote", "-v");
        var map = new Dictionary<string, (string Fetch, string Push)>();
        var order = new List<string>();
        foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // origin	https://github.com/x/y.git (fetch)
            var tab = line.IndexOf('\t');
            if (tab < 0) continue;
            var name = line[..tab];
            var rest = line[(tab + 1)..];
            var sp = rest.LastIndexOf(' ');
            if (sp < 0) continue;
            var url = rest[..sp];
            if (!map.TryGetValue(name, out var v)) { v = ("", ""); order.Add(name); }
            if (rest.EndsWith("(fetch)")) v.Fetch = url; else v.Push = url;
            map[name] = v;
        }
        return order.Select(n => new RemoteInfo(n, map[n].Fetch, map[n].Push.Length > 0 ? map[n].Push : map[n].Fetch)).ToList();
    }

    public async Task<List<StashInfo>> GetStashesAsync()
    {
        var r = await Read("stash", "list", "--format=%gd%x1f%H%x1f%ct%x1f%gs");
        var list = new List<StashInfo>();
        foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split('\x1f');
            if (f.Length < 4) continue;
            // stash@{3}
            int open = f[0].IndexOf('{'), close = f[0].IndexOf('}');
            if (open < 0 || close < open || !int.TryParse(f[0][(open + 1)..close], out var index)) continue;
            var time = long.TryParse(f[2], out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix) : DateTimeOffset.MinValue;
            // "WIP on main: 1a2b3c4 메시지" / "On main: 메시지"
            string subject = f[3], message = subject;
            string? branch = null;
            foreach (var prefix in new[] { "WIP on ", "On " })
            {
                if (!subject.StartsWith(prefix)) continue;
                int colon = subject.IndexOf(": ", prefix.Length, StringComparison.Ordinal);
                if (colon < 0) break;
                branch = subject[prefix.Length..colon];
                message = subject[(colon + 2)..];
                if (prefix == "WIP on ")
                {
                    // 해시 앞부분은 떼고 메시지만
                    int sp = message.IndexOf(' ');
                    message = sp > 0 ? "WIP · " + message[(sp + 1)..] : "WIP";
                }
                break;
            }
            list.Add(new StashInfo(index, f[1], message, time, branch));
        }
        return list;
    }

    // ===================== 히스토리 =====================

    private const string LogFormat = "--format=%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%s%x1e";

    public async Task<List<CommitInfo>> GetLogAsync(int max, bool allBranches = true, string? path = null)
    {
        var args = new List<string> { "log", "--topo-order", "-n", max.ToString(CultureInfo.InvariantCulture), LogFormat };
        if (allBranches) args.AddRange(new[] { "--branches", "--remotes", "--tags", "HEAD" });
        if (path != null) args.AddRange(new[] { "--follow", "--", path });
        var r = await Read(args.ToArray());
        if (!r.Ok && allBranches && r.Error.Contains("HEAD", StringComparison.Ordinal))
        {
            // 아직 커밋이 없는 브랜치 (HEAD 를 못 읽음): HEAD 빼고 다시
            args.Remove("HEAD");
            r = await Read(args.ToArray());
        }
        if (!r.Ok)
        {
            if (r.Error.Contains("does not have any commits", StringComparison.Ordinal)) return new List<CommitInfo>();
            throw new GitException(r);
        }
        return ParseLog(r.Output);
    }

    public static List<CommitInfo> ParseLog(string output)
    {
        var list = new List<CommitInfo>();
        foreach (var record in output.Split('\x1e'))
        {
            var rec = record.TrimStart('\n', '\r');
            if (rec.Length == 0) continue;
            var f = rec.Split('\x1f');
            if (f.Length < 6) continue;
            list.Add(new CommitInfo
            {
                Sha = f[0],
                Parents = f[1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Author = f[2],
                Email = f[3],
                Time = long.TryParse(f[4], out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix) : DateTimeOffset.MinValue,
                Subject = f[5],
            });
        }
        return list;
    }

    public async Task<CommitDetail> GetCommitDetailAsync(string sha)
    {
        var r = Ensure(await Read("show", "-s", "--format=%H%x1f%P%x1f%an%x1f%ae%x1f%at%x1f%cn%x1f%ce%x1f%ct%x1f%B", sha));
        var f = r.Output.Split('\x1f', 9);
        if (f.Length < 9) throw new InvalidOperationException("Commit 정보를 읽을 수 없음: " + sha);
        static DateTimeOffset T(string s) => long.TryParse(s, out var u) ? DateTimeOffset.FromUnixTimeSeconds(u) : DateTimeOffset.MinValue;
        var parents = f[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var detail = new CommitDetail
        {
            Sha = f[0],
            Parents = parents,
            Author = f[2],
            AuthorEmail = f[3],
            AuthorTime = T(f[4]),
            Committer = f[5],
            CommitterEmail = f[6],
            CommitTime = T(f[7]),
            Message = f[8].TrimEnd('\n', '\r'),
        };
        detail.Files.AddRange(await GetCommitFilesAsync(sha, parents.FirstOrDefault()));
        return detail;
    }

    // 커밋에서 바뀐 파일 (병합 커밋은 첫 번째 부모와 비교)
    public async Task<List<FileChange>> GetCommitFilesAsync(string sha, string? parent)
    {
        var r = parent == null
            ? await Read("diff-tree", "--root", "-r", "-M", "--name-status", "-z", "--no-commit-id", sha)
            : await Read("diff", "--name-status", "-z", "-M", "--no-ext-diff", parent, sha);
        Ensure(r);
        return ParseNameStatus(r.OutputBytes);
    }

    public static List<FileChange> ParseNameStatus(byte[] output)
    {
        var tokens = GitText.SplitNul(output);
        var list = new List<FileChange>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var code = tokens[i];
            if (code.Length == 0) continue;
            char c = code[0];
            if (c is 'R' or 'C')
            {
                if (i + 2 >= tokens.Count) break;
                var old = tokens[++i];
                var path = tokens[++i];
                list.Add(new FileChange(path, c == 'R' ? ChangeKind.Renamed : ChangeKind.Copied, true, old));
            }
            else
            {
                if (i + 1 >= tokens.Count) break;
                var path = tokens[++i];
                var kind = c switch
                {
                    'A' => ChangeKind.Added,
                    'D' => ChangeKind.Deleted,
                    'T' => ChangeKind.TypeChanged,
                    'U' => ChangeKind.Conflicted,
                    _ => ChangeKind.Modified,
                };
                list.Add(new FileChange(path, kind, true));
            }
        }
        return list;
    }

    // ===================== diff =====================

    private static readonly string[] DiffFlags = { "--no-color", "--no-ext-diff", "-M" };

    // 작업 중인 파일 diff (스테이지됨/안 됨/새 파일/충돌)
    public async Task<FileDiff?> GetWorkingDiffAsync(FileChange file)
    {
        if (file.Kind == ChangeKind.Untracked) return await ReadUntrackedAsync(file.Path);
        if (file.Kind == ChangeKind.Conflicted) return await ReadPlainAsync(file.Path);

        var args = new List<string> { "diff" };
        args.AddRange(DiffFlags);
        if (file.Staged) args.Add("--cached");
        args.Add("--");
        if (file.OldPath != null) args.Add(file.OldPath);
        args.Add(file.Path);
        var r = Ensure(await ReadPaths(args.ToArray()));
        return DiffParser.Parse(r.OutputBytes).FirstOrDefault() ?? Empty(file);
    }

    public async Task<FileDiff?> GetCommitFileDiffAsync(string sha, string? parent, FileChange file)
    {
        var args = new List<string>();
        if (parent == null) args.AddRange(new[] { "diff-tree", "--root", "-p", "--no-commit-id", "--no-color", "-M", sha });
        else { args.Add("diff"); args.AddRange(DiffFlags); args.Add(parent); args.Add(sha); }
        args.Add("--");
        if (file.OldPath != null) args.Add(file.OldPath);
        args.Add(file.Path);
        var r = Ensure(await ReadPaths(args.ToArray()));
        return DiffParser.Parse(r.OutputBytes).FirstOrDefault() ?? Empty(file);
    }

    private static FileDiff Empty(FileChange file) => new() { Path = file.Path, OldPath = file.OldPath };

    private const int MaxReadBytes = 4 * 1024 * 1024;

    private async Task<FileDiff> ReadUntrackedAsync(string path)
    {
        var full = Path.Combine(Root, path);
        if (Directory.Exists(full)) return new FileDiff { Path = path, IsNewFile = true, IsUntracked = true };
        var bytes = await ReadHeadAsync(full);
        var diff = DiffParser.ForUntrackedFile(path, bytes);
        if (new FileInfo(full).Length > MaxReadBytes) diff.Truncated = true;
        return diff;
    }

    // 충돌 파일: 작업 폴더 파일 내용 그대로 (<<<<<<< ======= >>>>>>> 표시 포함)
    private async Task<FileDiff> ReadPlainAsync(string path)
    {
        var full = Path.Combine(Root, path);
        var file = new FileDiff { Path = path };
        if (!File.Exists(full)) return file;
        var bytes = await ReadHeadAsync(full);
        var asNew = DiffParser.ForUntrackedFile(path, bytes);
        file.IsBinary = asNew.IsBinary;
        file.EncodingName = asNew.EncodingName;
        file.Truncated = asNew.Truncated;
        if (asNew.Hunks.Count > 0)
        {
            var hunk = new DiffHunk { OldStart = 1, NewStart = 1 };
            foreach (var l in asNew.Hunks[0].Lines)
                hunk.Lines.Add(new DiffLine { Kind = l.Kind == DiffLineKind.NoNewline ? l.Kind : DiffLineKind.Context, Text = l.Text, Raw = l.Raw, OldNo = l.NewNo, NewNo = l.NewNo });
            file.Hunks.Add(hunk);
        }
        return file;
    }

    private static async Task<byte[]> ReadHeadAsync(string full)
    {
        await using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = (int)Math.Min(fs.Length, MaxReadBytes);
        var buffer = new byte[len];
        int read = 0;
        while (read < len)
        {
            int n = await fs.ReadAsync(buffer.AsMemory(read, len - read));
            if (n == 0) break;
            read += n;
        }
        return read == len ? buffer : buffer[..read];
    }

    // ===================== 스테이지 =====================

    public Task<GitResult> StageAsync(IEnumerable<string> paths) => WritePaths(paths, "add", "-A");

    public Task<GitResult> StageAllAsync() => Write("add", "-A");

    public async Task<GitResult> UnstageAsync(IEnumerable<FileChange> files, bool unborn)
    {
        var paths = files.SelectMany(f => f.OldPath != null ? new[] { f.OldPath, f.Path } : new[] { f.Path }).Distinct().ToList();
        if (unborn) return await WritePaths(paths, "rm", "--cached", "-r", "-q", "--ignore-unmatch");
        return await WritePaths(paths, "reset", "-q", "HEAD");
    }

    public async Task<GitResult> UnstageAllAsync(bool unborn)
        => unborn ? await Write("rm", "--cached", "-r", "-q", "--ignore-unmatch", ".") : await Write("reset", "-q", "HEAD");

    // 작업 폴더 변경 버리기 (스테이지된 내용은 그대로). 새 파일은 지움(앱은 휴지통으로)
    public async Task<GitResult?> DiscardAsync(IEnumerable<FileChange> files)
    {
        var list = files.ToList();
        foreach (var f in list.Where(f => f.Kind == ChangeKind.Untracked))
        {
            var full = Path.Combine(Root, f.Path);
            if (File.Exists(full)) await DeleteFile(full);
        }
        var tracked = list.Where(f => f.Kind != ChangeKind.Untracked).Select(f => f.Path).Distinct().ToList();
        if (tracked.Count == 0) return null;
        return Ensure(await WritePaths(tracked, "checkout"));
    }

    // 덩어리/줄 단위: 패치를 index(스테이지) 또는 작업 폴더에 넣음
    public async Task<GitResult> ApplyPatchAsync(byte[] patch, bool cached, bool reverse)
    {
        var args = new List<string> { "apply", "--recount", "--whitespace=nowarn" };
        if (cached) args.Add("--cached");
        if (reverse) args.Add("-R");
        args.Add("-");
        return Ensure(await Write(new GitRunOptions { Input = patch }, args.ToArray()));
    }

    // ===================== 커밋 =====================

    public async Task<GitResult> CommitAsync(string message, bool amend, bool noVerify = false)
    {
        var args = new List<string> { "commit", "-F", "-" };
        if (amend) args.Add("--amend");
        if (noVerify) args.Add("--no-verify");
        return await Write(new GitRunOptions { Input = GitText.Utf8.GetBytes(message) }, args.ToArray());
    }

    public async Task<string> GetLastCommitMessageAsync()
    {
        var r = await Read("log", "-1", "--format=%B");
        return r.Ok ? r.Output.TrimEnd('\n', '\r') : "";
    }

    public async Task<(string? Name, string? Email)> GetIdentityAsync()
    {
        var n = await Read("config", "user.name");
        var e = await Read("config", "user.email");
        return (n.Ok ? n.Output.Trim() : null, e.Ok ? e.Output.Trim() : null);
    }

    public async Task SetIdentityAsync(string name, string email, bool global)
    {
        var scope = global ? "--global" : "--local";
        Ensure(await Write("config", scope, "user.name", name));
        Ensure(await Write("config", scope, "user.email", email));
    }

    // ===================== 브랜치 작업 =====================

    public async Task<bool> IsValidBranchNameAsync(string name)
        => !string.IsNullOrWhiteSpace(name) && (await Read("check-ref-format", "--branch", name)).Ok;

    public Task<GitResult> CheckoutAsync(string branch) => Write("checkout", branch);

    public Task<GitResult> CheckoutDetachedAsync(string sha) => Write("checkout", "--detach", sha);

    // 원격 브랜치를 내 브랜치로 만들어 체크아웃 (origin/feature -> feature)
    public Task<GitResult> CheckoutTrackingAsync(string remoteBranch, string localName)
        => Write("checkout", "-b", localName, "--track", remoteBranch);

    public Task<GitResult> CreateBranchAsync(string name, string? startPoint, bool checkout)
    {
        var args = new List<string>();
        if (checkout) args.AddRange(new[] { "checkout", "-b", name });
        else args.AddRange(new[] { "branch", name });
        if (startPoint != null) args.Add(startPoint);
        return Write(args.ToArray());
    }

    public Task<GitResult> DeleteBranchAsync(string name, bool force) => Write("branch", force ? "-D" : "-d", name);

    public Task<GitResult> RenameBranchAsync(string oldName, string newName) => Write("branch", "-m", oldName, newName);

    public Task<GitResult> SetUpstreamAsync(string local, string remoteBranch)
        => Write("branch", "--set-upstream-to=" + remoteBranch, local);

    public Task<GitResult> MergeAsync(string reference, MergeMode mode)
    {
        var args = new List<string> { "merge", "--no-edit" };
        if (mode == MergeMode.NoFastForward) args.Add("--no-ff");
        else if (mode == MergeMode.FastForwardOnly) args.Add("--ff-only");
        else if (mode == MergeMode.Squash) args.Add("--squash");
        args.Add(reference);
        return Write(args.ToArray());
    }

    public Task<GitResult> RebaseAsync(string onto) => Write("rebase", onto);

    public Task<GitResult> CherryPickAsync(string sha, bool isMerge)
        => isMerge ? Write("cherry-pick", "-m", "1", sha) : Write("cherry-pick", sha);

    public Task<GitResult> RevertAsync(string sha, bool isMerge)
        => isMerge ? Write("revert", "--no-edit", "-m", "1", sha) : Write("revert", "--no-edit", sha);

    public Task<GitResult> ResetAsync(string sha, ResetMode mode)
        => Write("reset", mode switch { ResetMode.Soft => "--soft", ResetMode.Hard => "--hard", _ => "--mixed" }, sha);

    // 병합/리베이스/체리픽 이어가기, 그만두기
    public Task<GitResult> ContinueAsync(RepoState state) => state switch
    {
        RepoState.Merging => Write("commit", "--no-edit"),
        RepoState.Rebasing => Write("rebase", "--continue"),
        RepoState.CherryPicking => Write("cherry-pick", "--continue"),
        RepoState.Reverting => Write("revert", "--continue"),
        _ => throw new InvalidOperationException("진행 중인 작업이 없음"),
    };

    public Task<GitResult> AbortAsync(RepoState state) => state switch
    {
        RepoState.Merging => Write("merge", "--abort"),
        RepoState.Rebasing => Write("rebase", "--abort"),
        RepoState.CherryPicking => Write("cherry-pick", "--abort"),
        RepoState.Reverting => Write("revert", "--abort"),
        _ => throw new InvalidOperationException("진행 중인 작업이 없음"),
    };

    public Task<GitResult> SkipRebaseCommitAsync() => Write("rebase", "--skip");

    // 충돌: 한쪽 내용으로 정하고 해결됨 표시
    public async Task<GitResult> ResolveWithAsync(FileChange file, ConflictSide side)
    {
        bool deletedOnChosenSide = side == ConflictSide.Ours
            ? file.Conflict is ConflictKind.DeletedByUs or ConflictKind.BothDeleted or ConflictKind.AddedByThem
            : file.Conflict is ConflictKind.DeletedByThem or ConflictKind.BothDeleted or ConflictKind.AddedByUs;
        if (deletedOnChosenSide) return Ensure(await Write("rm", "-q", "--", file.Path));
        Ensure(await Write("checkout", side == ConflictSide.Ours ? "--ours" : "--theirs", "--", file.Path));
        return Ensure(await Write("add", "--", file.Path));
    }

    public async Task<GitResult> MarkResolvedAsync(FileChange file)
    {
        bool exists = File.Exists(Path.Combine(Root, file.Path));
        return Ensure(exists ? await Write("add", "--", file.Path) : await Write("rm", "-q", "--", file.Path));
    }

    // ===================== 충돌 풀기 (3단 화면) =====================

    // 충돌 파일의 기준(1) / 내 쪽(2) / 받는 쪽(3) 내용. 없는 쪽은 null (그쪽에서 지웠거나 새로 만든 파일)
    public async Task<ConflictFile> LoadConflictAsync(FileChange file)
    {
        var r = Ensure(await ReadPaths("ls-files", "-u", "-z", "--", file.Path).ConfigureAwait(false));
        var blobs = new Dictionary<int, string>();
        foreach (var entry in r.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // 100644 <sha> 2\tpath
            int tab = entry.IndexOf('\t');
            if (tab < 0) continue;
            var f = entry[..tab].Split(' ');
            if (f.Length < 3 || !int.TryParse(f[2], out var stage)) continue;
            if (f[0] == "160000") continue;   // 서브모듈은 글자 파일이 아님
            blobs[stage] = f[1];
        }
        async Task<byte[]?> Blob(int stage)
        {
            if (!blobs.TryGetValue(stage, out var sha)) return null;
            var b = await Read("cat-file", "blob", sha).ConfigureAwait(false);
            return b.Ok ? b.OutputBytes : null;
        }
        var z = await Blob(1).ConfigureAwait(false);
        var a = await Blob(2).ConfigureAwait(false);
        var t = await Blob(3).ConfigureAwait(false);

        // 작업 폴더 파일의 줄바꿈을 따름 (Windows autocrlf 면 저장소는 \n, 작업 폴더는 \r\n)
        var full = Path.Combine(Root, file.Path);
        string? eol = null;
        if (File.Exists(full))
        {
            var head = await ReadHeadAsync(full).ConfigureAwait(false);
            if (!TextContent.LooksBinary(head) && head.Length > 0) eol = TextContent.Decode(head).Eol;
        }
        return await Task.Run(() =>
        {
            var cf = ConflictFile.Build(file.Path, file.Conflict, z, a, t, eol ?? "\n");
            if (eol == null && cf.Ours != null) return ConflictFile.Build(file.Path, file.Conflict, z, a, t, cf.Ours.Eol);
            return cf;
        }).ConfigureAwait(false);
    }

    // 3단 화면에서 고른 결과를 파일에 쓰고 (resolved 면) 해결됨 표시
    public async Task<GitResult?> SaveMergedAsync(string path, byte[] content, bool resolved)
    {
        var full = Path.Combine(Root, path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(full, content).ConfigureAwait(false);
        return resolved ? Ensure(await Write("add", "--", path).ConfigureAwait(false)) : null;
    }

    // 작업 폴더 파일에 남은 <<<<<<< >>>>>>> 표시 줄 수 (해결됨 표시 전에 확인)
    public async Task<int> CountConflictMarkersAsync(string path)
    {
        var full = Path.Combine(Root, path);
        if (!File.Exists(full)) return 0;
        var bytes = await ReadHeadAsync(full).ConfigureAwait(false);
        if (TextContent.LooksBinary(bytes)) return 0;
        return TextContent.CountMarkers(TextContent.Decode(bytes).Lines) / 2;
    }

    // 충돌 양쪽 이름. ours/theirs 뜻이 작업마다 다름:
    //  병합/체리픽/되돌리기: ours = 지금 브랜치, theirs = 가져오는 쪽
    //  리베이스: ours = 옮겨 가는 곳(이미 반영된 쪽), theirs = 옮기는 내 커밋
    //  스태시 꺼내기: ours = 지금 작업 폴더, theirs = 스태시
    public async Task<ConflictSides> GetConflictSidesAsync(RepoStatus status)
    {
        async Task<(string Short, string Subject)?> Commit(string rev)
        {
            var r = await Read("log", "-1", "--format=%h%x00%s", rev).ConfigureAwait(false);
            if (!r.Ok) return null;
            var f = r.Output.Trim().Split('\0');
            return f.Length >= 2 ? (f[0], f[1]) : null;
        }
        async Task<string?> NameOf(string sha)
        {
            var r = await Read("for-each-ref", "--points-at", sha, "--format=%(refname:short)", "refs/heads", "refs/remotes").ConfigureAwait(false);
            return r.Ok ? r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(n => !n.EndsWith("/HEAD")).OrderBy(n => n.Contains('/') ? 1 : 0).FirstOrDefault() : null;
        }
        string here = status.Branch ?? status.RebaseBranch ?? "HEAD";
        switch (status.State)
        {
            case RepoState.Merging:
            {
                var theirs = MergeSourceName(ReadMergeMessage());
                if (theirs == null && await Commit("MERGE_HEAD").ConfigureAwait(false) is { } mc) theirs = mc.Short;
                return new ConflictSides(here, "지금 Branch", theirs ?? "Merge해 오는 쪽", "Merge해 오는 Branch");
            }
            case RepoState.Rebasing:
            {
                string onto = "기준";
                foreach (var dir in new[] { "rebase-merge", "rebase-apply" })
                {
                    var f = Path.Combine(GitDir, dir, "onto");
                    if (!File.Exists(f)) continue;
                    var sha = (await File.ReadAllTextAsync(f).ConfigureAwait(false)).Trim();
                    onto = await NameOf(sha).ConfigureAwait(false) ?? (sha.Length > 7 ? sha[..7] : sha);
                    break;
                }
                var c = await Commit("REBASE_HEAD").ConfigureAwait(false);
                return new ConflictSides(onto, "옮겨 가는 곳 (이미 반영된 쪽)", c is { } rc ? $"내 Commit {rc.Short}" : "내 Commit", c?.Subject ?? "옮기는 중인 Commit");
            }
            case RepoState.CherryPicking:
            {
                var c = await Commit("CHERRY_PICK_HEAD").ConfigureAwait(false);
                return new ConflictSides(here, "지금 Branch", c is { } cc ? $"Commit {cc.Short}" : "가져오는 Commit", c?.Subject ?? "Cherry-pick하는 Commit");
            }
            case RepoState.Reverting:
            {
                var c = await Commit("REVERT_HEAD").ConfigureAwait(false);
                return new ConflictSides(here, "지금 Branch", c is { } vc ? $"{vc.Short} 되돌림" : "되돌리는 내용", c?.Subject ?? "되돌리는 Commit");
            }
            default:
                return new ConflictSides(here, "지금 작업 폴더", "Stash", "꺼내는 변경");
        }
    }

    // "Merge branch 'side' into main" / "Merge remote-tracking branch 'origin/main' into feature/x" -> side, origin/main
    public static string? MergeSourceName(string? message)
    {
        if (string.IsNullOrEmpty(message)) return null;
        var first = message.Split('\n')[0];
        if (!first.StartsWith("Merge ")) return null;
        int q1 = first.IndexOf('\'');
        int q2 = q1 >= 0 ? first.IndexOf('\'', q1 + 1) : -1;
        return q1 >= 0 && q2 > q1 + 1 ? first[(q1 + 1)..q2] : null;
    }

    // ===================== 태그 =====================

    public Task<GitResult> CreateTagAsync(string name, string sha, string? message)
        => string.IsNullOrWhiteSpace(message) ? Write("tag", name, sha) : Write("tag", "-a", name, "-m", message, sha);

    public Task<GitResult> DeleteTagAsync(string name) => Write("tag", "-d", name);

    public Task<GitResult> PushTagAsync(string remote, string name, Action<string>? progress = null)
        => Write(new GitRunOptions { Progress = progress }, "push", "--progress", remote, "refs/tags/" + name);

    public Task<GitResult> DeleteRemoteTagAsync(string remote, string name, Action<string>? progress = null)
        => Write(new GitRunOptions { Progress = progress }, "push", "--progress", remote, "--delete", "refs/tags/" + name);

    // ===================== 스태시 =====================

    public Task<GitResult> StashPushAsync(string? message, bool includeUntracked, bool keepIndex = false)
    {
        var args = new List<string> { "stash", "push" };
        if (includeUntracked) args.Add("--include-untracked");
        if (keepIndex) args.Add("--keep-index");
        if (!string.IsNullOrWhiteSpace(message)) { args.Add("-m"); args.Add(message); }
        return Write(args.ToArray());
    }

    // restoreIndex: 스테이지 상태까지 되살림. 충돌로 안 되면 false 로 다시 (파일 내용만)
    public Task<GitResult> StashApplyAsync(int index, bool pop, bool restoreIndex = true)
        => restoreIndex
            ? Write("stash", pop ? "pop" : "apply", "--index", $"stash@{{{index}}}")
            : Write("stash", pop ? "pop" : "apply", $"stash@{{{index}}}");

    public Task<GitResult> StashDropAsync(int index) => Write("stash", "drop", $"stash@{{{index}}}");

    // 스태시에 든 파일 (추적하던 파일 + 같이 넣은 새 파일)
    public async Task<List<FileChange>> GetStashFilesAsync(StashInfo stash)
    {
        var files = await GetCommitFilesAsync(stash.Sha, stash.Sha + "^1");
        var untracked = await Read("ls-tree", "-r", "-z", "--name-only", stash.Sha + "^3");
        if (untracked.Ok)
            files.AddRange(GitText.SplitNul(untracked.OutputBytes).Where(p => p.Length > 0).Select(p => new FileChange(p, ChangeKind.Untracked, true)));
        return files;
    }

    public async Task<FileDiff?> GetStashFileDiffAsync(StashInfo stash, FileChange file)
    {
        if (file.Kind != ChangeKind.Untracked) return await GetCommitFileDiffAsync(stash.Sha, stash.Sha + "^1", file);
        var r = await Read("show", stash.Sha + "^3:" + file.Path);
        return r.Ok ? DiffParser.ForUntrackedFile(file.Path, r.OutputBytes) : Empty(file);
    }

    // ===================== 원격 =====================

    public Task<GitResult> FetchAsync(string? remote, Action<string>? progress)
    {
        var args = new List<string> { "fetch", "--prune", "--progress" };
        args.Add(remote ?? "--all");
        return Write(new GitRunOptions { Progress = progress }, args.ToArray());
    }

    // 자동 페치: 뒤에서 조용히 모든 원격을 페치.
    //  - 로그인 창/키 암호 창을 절대 안 띄움 (NonInteractive). 로그인이 필요하면 바로 실패 -> NeedsLogin
    //  - 쓰기 잠금을 안 잡음: 페치는 refs/remotes 와 FETCH_HEAD 만 바꿔서 그사이 커밋/체크아웃을 막을 이유가 없음
    //  - 성공은 기록 창에 안 남김 (10분마다 쌓이면 시끄러움). 실패는 남음
    //  - Changed: 원격 브랜치가 하나라도 바뀌었나 (git 이 "a..b  main -> origin/main" 줄을 찍었나)
    public async Task<BackgroundFetchResult> FetchInBackgroundAsync(CancellationToken ct = default)
    {
        var options = new GitRunOptions { Quiet = true, NonInteractive = true };
        var r = await Git.RunAsync(Root, new[] { "fetch", "--all", "--prune" }, options, ct).ConfigureAwait(false);
        if (!r.Ok && GitRunner.IsLockBusy(r.Message) && !ct.IsCancellationRequested)
        {
            // 그사이 내가(또는 다른 도구가) 페치/풀 하던 중이면 원격 브랜치 잠금이 겹침 -> 조금 뒤 한 번 더
            await Task.Delay(1500, ct).ConfigureAwait(false);
            r = await Git.RunAsync(Root, new[] { "fetch", "--all", "--prune" }, options, ct).ConfigureAwait(false);
        }
        bool changed = r.Error.Contains(" -> ", StringComparison.Ordinal);
        return new BackgroundFetchResult(r, changed, !r.Ok && GitRunner.IsAuthFailure(r.Error));
    }

    // 마지막으로 페치한 때 (.git/FETCH_HEAD 를 쓴 시각). 이 앱 말고 SourceTree·터미널·IDE 에서 한 페치도 셈. 한 번도 안 했으면 null
    public DateTime? LastFetchTimeUtc
    {
        get
        {
            try
            {
                var head = Path.Combine(GitDir, "FETCH_HEAD");
                return File.Exists(head) ? File.GetLastWriteTimeUtc(head) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public Task<GitResult> PullAsync(PullOptions options, Action<string>? progress)
    {
        var args = new List<string> { "pull", "--progress", options.Rebase ? "--rebase" : "--no-rebase" };
        if (options.AutoStash) args.Add("--autostash");
        if (options.Remote != null)
        {
            args.Add(options.Remote);
            if (options.Branch != null) args.Add(options.Branch);
        }
        return Write(new GitRunOptions { Progress = progress }, args.ToArray());
    }

    public Task<GitResult> PushAsync(PushOptions options, Action<string>? progress)
    {
        var args = new List<string> { "push", "--progress" };
        if (options.SetUpstream) args.Add("--set-upstream");
        if (options.ForceWithLease) args.Add("--force-with-lease");
        if (options.Tags) args.Add("--tags");
        args.Add(options.Remote);
        var dst = options.RemoteBranch ?? options.LocalBranch;
        args.Add(dst == options.LocalBranch ? options.LocalBranch : $"{options.LocalBranch}:refs/heads/{dst}");
        return Write(new GitRunOptions { Progress = progress }, args.ToArray());
    }

    public Task<GitResult> DeleteRemoteBranchAsync(string remote, string branch, Action<string>? progress)
        => Write(new GitRunOptions { Progress = progress }, "push", "--progress", remote, "--delete", branch);

    // 올라갈 커밋 (푸시 미리보기). 추적 브랜치가 있으면 그것과 비교, 없으면 어느 원격에도 없는 커밋
    public async Task<List<CommitInfo>> GetOutgoingAsync(string branch, string? upstream, int max = 100)
    {
        var args = new List<string> { "log", "--topo-order", "-n", max.ToString(CultureInfo.InvariantCulture), LogFormat };
        if (upstream != null) args.Add($"{upstream}..refs/heads/{branch}");
        else args.AddRange(new[] { "refs/heads/" + branch, "--not", "--remotes" });
        var r = await Read(args.ToArray());
        return r.Ok ? ParseLog(r.Output) : new List<CommitInfo>();
    }

    // 받을 커밋 (풀 미리보기): 페치해 둔 추적 브랜치에만 있는 커밋
    public async Task<List<CommitInfo>> GetIncomingAsync(string branch, string upstream, int max = 100)
    {
        var r = await Read("log", "--topo-order", "-n", max.ToString(CultureInfo.InvariantCulture), LogFormat, $"refs/heads/{branch}..{upstream}");
        return r.Ok ? ParseLog(r.Output) : new List<CommitInfo>();
    }

    // 받으면 바뀌는 파일: 갈라진 곳부터 추적 브랜치까지 (내 커밋은 뺌)
    public async Task<List<string>> GetIncomingFilesAsync(string branch, string upstream)
    {
        var r = await Read("diff", "--name-only", "-z", "--no-renames", $"refs/heads/{branch}...{upstream}");
        return r.Ok ? r.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList() : new List<string>();
    }

    // 받으면 바뀌는 파일과 종류 (v0.7 Pull 창의 '파일' 탭): 갈라진 곳부터 추적 브랜치까지 (내 Commit 은 뺌)
    public Task<List<FileChange>> GetIncomingChangesAsync(string branch, string upstream) => GetRangeChangesAsync($"refs/heads/{branch}", upstream);
    public Task<Dictionary<string, LineStat>> GetIncomingLineStatsAsync(string branch, string upstream) => GetRangeLineStatsAsync($"refs/heads/{branch}", upstream);

    // 올리면 바뀌는 파일 (v0.7 Push 창): 추적 브랜치와 갈라진 곳부터 내 브랜치까지
    public Task<List<FileChange>> GetOutgoingChangesAsync(string branch, string upstream) => GetRangeChangesAsync(upstream, $"refs/heads/{branch}");
    public Task<Dictionary<string, LineStat>> GetOutgoingLineStatsAsync(string branch, string upstream) => GetRangeLineStatsAsync(upstream, $"refs/heads/{branch}");

    // from...to: 둘이 갈라진 곳부터 to 까지 바뀐 파일
    private async Task<List<FileChange>> GetRangeChangesAsync(string from, string to)
    {
        var r = await Read("diff", "--name-status", "-z", "-M", "--no-ext-diff", $"{from}...{to}");
        return r.Ok ? ParseNameStatus(r.OutputBytes) : new List<FileChange>();
    }

    // from...to 의 줄 수 (파일 경로 -> 더한 줄/뺀 줄)
    private async Task<Dictionary<string, LineStat>> GetRangeLineStatsAsync(string from, string to)
    {
        var r = await Read("diff", "--numstat", "-z", "-M", "--no-ext-diff", $"{from}...{to}");
        return r.Ok ? ParseNumStat(r.OutputBytes) : new Dictionary<string, LineStat>();
    }

    // 커밋 하나에서 바뀐 줄 수 (병합 커밋은 첫 번째 부모와 비교, 첫 커밋은 빈 곳과 비교)
    public async Task<Dictionary<string, LineStat>> GetCommitLineStatsAsync(string sha, string? parent)
    {
        var r = parent == null
            ? await Read("diff-tree", "--root", "-r", "-M", "--numstat", "-z", "--no-commit-id", sha)
            : await Read("diff", "--numstat", "-z", "-M", "--no-ext-diff", parent, sha);
        return r.Ok ? ParseNumStat(r.OutputBytes) : new Dictionary<string, LineStat>();
    }

    // git diff --numstat -z: "더함\t뺌\t경로\0", 이름 바뀜은 "더함\t뺌\t\0옛 경로\0새 경로\0". 바이너리는 "-\t-"
    public static Dictionary<string, LineStat> ParseNumStat(byte[] output)
    {
        var tokens = GitText.SplitNul(output);
        var map = new Dictionary<string, LineStat>(StringComparer.Ordinal);
        for (int i = 0; i < tokens.Count; i++)
        {
            var parts = tokens[i].Split('\t', 3);
            if (parts.Length < 3) continue;
            string path = parts[2];
            if (path.Length == 0)
            {
                if (i + 2 >= tokens.Count) break;
                i++;
                path = tokens[++i];
            }
            map[path] = new LineStat(Count(parts[0]), Count(parts[1]));
        }
        return map;

        static int? Count(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    // 미리 본 커밋만 받기 (이미 페치했으니 다시 안 받음): 병합(앞서지 않았으면 빨리 감기) 또는 리베이스.
    // 원래: 풀은 항상 git pull (페치 + 합치기). 미리보기 뒤에는 보여 준 것과 받는 것이 같도록 페치해 둔 브랜치로 합침
    public Task<GitResult> IntegrateFetchedAsync(string upstream, bool rebase, Action<string>? progress)
    {
        var args = rebase
            ? new[] { "rebase", "--autostash", upstream }
            : new[] { "merge", "--no-edit", "--autostash", "--progress", upstream };
        return Write(new GitRunOptions { Progress = progress }, args);
    }

    // from 에 없고 to 에만 있는 커밋 (PR 에 들어갈 커밋: target..source)
    public async Task<List<CommitInfo>> GetCommitsBetweenAsync(string from, string to, int max = 100)
    {
        var r = await Read("log", "--topo-order", "--no-merges", "-n", max.ToString(CultureInfo.InvariantCulture), LogFormat, $"{from}..{to}");
        return r.Ok ? ParseLog(r.Output) : new List<CommitInfo>();
    }

    // PR 병합 미리 보기: 대상에 합치면 충돌 나는 파일 (작업 폴더·인덱스는 안 건드림, git 2.38+ merge-tree).
    // git 이 오래돼서 못 하거나 브랜치가 없으면 null
    public async Task<MergeCheck?> CheckMergeAsync(string target, string source)
    {
        var r = await Read(new GitRunOptions { Quiet = true, OkExitCodes = new[] { 1 } },
            "merge-tree", "--write-tree", "--name-only", "--no-messages", target, source).ConfigureAwait(false);
        if (!r.Ok) return null;
        var lines = r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return null;
        return new MergeCheck(lines.Skip(1).Distinct().ToList());
    }

    // 두 브랜치가 갈라진 커밋 (PR 의 파일 변경 = 이것부터 보내는 브랜치 끝까지)
    public async Task<string?> GetMergeBaseAsync(string a, string b)
    {
        var r = await Read("merge-base", a, b).ConfigureAwait(false);
        return r.Ok && r.Output.Trim() is { Length: > 0 } sha ? sha : null;
    }

    // 이름(브랜치, origin/x)을 커밋 해시로. 없으면 null
    public async Task<string?> ResolveCommitAsync(string rev)
    {
        var r = await Read("rev-parse", "--verify", "--quiet", rev + "^{commit}").ConfigureAwait(false);
        return r.Ok && r.Output.Trim() is { Length: > 0 } sha ? sha : null;
    }

    // 커밋 본문 (제목 줄 빼고)
    public async Task<string> GetCommitBodyAsync(string sha)
    {
        var r = await Read("log", "-1", "--format=%b", sha);
        return r.Ok ? r.Output.Trim() : "";
    }

    // 원격의 기본 브랜치 (origin/HEAD 가 가리키는 것). 클론할 때 정해짐
    public async Task<string?> GetRemoteDefaultBranchAsync(string remote)
    {
        var r = await Read("symbolic-ref", "--quiet", $"refs/remotes/{remote}/HEAD");
        var full = r.Output.Trim();
        var prefix = $"refs/remotes/{remote}/";
        return r.Ok && full.StartsWith(prefix) ? full[prefix.Length..] : null;
    }

    // git 이 기억하는 로그인 (Git Credential Manager, SourceTree 가 저장한 것). interactive=false 면 창을 안 띄움
    public async Task<HostCredential?> GetCredentialAsync(RemoteHost host, bool interactive)
    {
        var input = new StringBuilder();
        input.Append("protocol=").Append(host.Scheme).Append('\n');
        input.Append("host=").Append(host.Host).Append('\n');
        if (host.Kind != HostKind.GitHub) input.Append("path=").Append(host.ContextPath.TrimStart('/')).Append(host.ContextPath.Length > 0 ? "/" : "")
            .Append(host.Kind == HostKind.BitbucketServer ? $"scm/{host.Owner.ToLowerInvariant()}/{host.Repo}.git" : $"{host.Owner}/{host.Repo}.git").Append('\n');
        if (!string.IsNullOrEmpty(host.UserName)) input.Append("username=").Append(host.UserName).Append('\n');
        input.Append('\n');
        var r = await Git.RunAsync(Root, new[] { "credential", "fill" },
            new GitRunOptions { Input = GitText.Utf8.GetBytes(input.ToString()), Quiet = true, NonInteractive = !interactive }).ConfigureAwait(false);
        if (!r.Ok) return null;
        string user = "", password = "";
        foreach (var line in r.Output.Split('\n'))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq];
            var value = line[(eq + 1)..].TrimEnd('\r');
            if (key == "username") user = value;
            else if (key == "password") password = value;
        }
        return password.Length > 0 ? new HostCredential(user, password) : null;
    }

    public Task<GitResult> AddRemoteAsync(string name, string url) => Write("remote", "add", name, url);

    public Task<GitResult> RemoveRemoteAsync(string name) => Write("remote", "remove", name);

    // ===================== 새 저장소 =====================

    public static Task<GitResult> CloneAsync(GitRunner git, string url, string targetDir, Action<string>? progress, CancellationToken ct = default)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(targetDir)) ?? targetDir;
        Directory.CreateDirectory(parent);
        return git.RunAsync(parent, new[] { "clone", "--progress", url, targetDir }, new GitRunOptions { Progress = progress }, ct);
    }

    public static async Task<GitResult> InitAsync(GitRunner git, string dir)
    {
        Directory.CreateDirectory(dir);
        var configured = await git.RunAsync(dir, new[] { "config", "--global", "init.defaultBranch" }, new GitRunOptions { Quiet = true });
        return configured.Ok && configured.Output.Trim().Length > 0
            ? await git.RunAsync(dir, "init")
            : await git.RunAsync(dir, "init", "--initial-branch=main");
    }

    // 원격 주소 -> 브라우저 주소 (git@github.com:a/b.git -> https://github.com/a/b)
    public static string? WebUrl(string remoteUrl)
    {
        var url = remoteUrl.Trim();
        if (url.EndsWith(".git")) url = url[..^4];
        if (url.StartsWith("git@"))
        {
            var colon = url.IndexOf(':');
            if (colon < 0) return null;
            return "https://" + url[4..colon] + "/" + url[(colon + 1)..];
        }
        if (url.StartsWith("ssh://"))
        {
            var u = url[6..];
            var at = u.IndexOf('@');
            if (at >= 0) u = u[(at + 1)..];
            var slash = u.IndexOf('/');
            if (slash < 0) return null;
            var host = u[..slash];
            var colon = host.IndexOf(':');
            if (colon >= 0) host = host[..colon];
            return "https://" + host + u[slash..];
        }
        if (url.StartsWith("https://") || url.StartsWith("http://"))
        {
            // https://user@github.com/a/b -> 로그인 이름 떼기
            var scheme = url.IndexOf("://", StringComparison.Ordinal) + 3;
            var at = url.IndexOf('@', scheme);
            var slash = url.IndexOf('/', scheme);
            if (at >= 0 && (slash < 0 || at < slash)) url = url[..scheme] + url[(at + 1)..];
            return url;
        }
        return null;
    }
}
