namespace HinamizawaGit.Core;

public enum ChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Untracked,
    Conflicted,
}

// 충돌 종류 (git status 의 XY 두 글자)
public enum ConflictKind
{
    None,
    BothModified,   // UU
    BothAdded,      // AA
    BothDeleted,    // DD
    AddedByUs,      // AU
    AddedByThem,    // UA
    DeletedByUs,    // DU
    DeletedByThem,  // UD
}

public sealed record FileChange(string Path, ChangeKind Kind, bool Staged, string? OldPath = null,
    ConflictKind Conflict = ConflictKind.None, bool IsSubmodule = false)
{
    public string FileName => Path.Contains('/') ? Path[(Path.LastIndexOf('/') + 1)..] : Path;
    public string Folder => Path.Contains('/') ? Path[..Path.LastIndexOf('/')] : "";

    // 목록 왼쪽에 붙는 한 글자 (M A D R ? !)
    public string Letter => Kind switch
    {
        ChangeKind.Modified => "M",
        ChangeKind.Added => "A",
        ChangeKind.Deleted => "D",
        ChangeKind.Renamed => "R",
        ChangeKind.Copied => "C",
        ChangeKind.TypeChanged => "T",
        ChangeKind.Untracked => "?",
        ChangeKind.Conflicted => "!",
        _ => " ",
    };

    public string KindText => Kind switch
    {
        ChangeKind.Modified => "수정",
        ChangeKind.Added => "추가",
        ChangeKind.Deleted => "삭제",
        ChangeKind.Renamed => "이름 바뀜",
        ChangeKind.Copied => "복사",
        ChangeKind.TypeChanged => "종류 바뀜",
        ChangeKind.Untracked => "새 파일",
        ChangeKind.Conflicted => Conflict switch
        {
            ConflictKind.BothModified => "충돌 · 양쪽 수정",
            ConflictKind.BothAdded => "충돌 · 양쪽 추가",
            ConflictKind.BothDeleted => "충돌 · 양쪽 삭제",
            ConflictKind.AddedByUs => "충돌 · 내 쪽만 추가",
            ConflictKind.AddedByThem => "충돌 · 상대 쪽만 추가",
            ConflictKind.DeletedByUs => "충돌 · 내 쪽에서 삭제",
            ConflictKind.DeletedByThem => "충돌 · 상대 쪽에서 삭제",
            _ => "충돌",
        },
        _ => "",
    };
}

public enum RepoState
{
    Clean,
    Merging,
    Rebasing,
    CherryPicking,
    Reverting,
}

public sealed class RepoStatus
{
    public string? Branch { get; set; }           // null = 분리된 HEAD (detached)
    public string? HeadSha { get; set; }          // null = 아직 커밋 없음
    public string? Upstream { get; set; }
    public int Ahead { get; set; }
    public int Behind { get; set; }
    public bool HasUpstream => Upstream != null;
    public bool IsUnborn => HeadSha == null;
    public bool IsDetached => Branch == null && HeadSha != null;
    public RepoState State { get; set; }
    public string? RebaseBranch { get; set; }      // 리베이스 중인 브랜치 이름 (그동안 HEAD 는 분리됨)

    public List<FileChange> Staged { get; } = new();
    public List<FileChange> Unstaged { get; } = new();   // 새 파일(추적 안 함) 포함
    public List<FileChange> Conflicted { get; } = new();

    public int TotalChanges => Staged.Count + Unstaged.Count + Conflicted.Count;
    public bool IsClean => TotalChanges == 0;
}

public enum RefKind
{
    LocalBranch,
    RemoteBranch,
    Tag,
}

public sealed record GitRef(
    string FullName,      // refs/heads/main
    string Name,          // main, origin/main, v1.0.0
    RefKind Kind,
    string Target,        // 가리키는 커밋 (주석 태그는 태그가 가리키는 커밋)
    string? Upstream = null,
    int Ahead = 0,
    int Behind = 0,
    bool UpstreamGone = false,
    bool IsHead = false,
    DateTimeOffset? Date = null,
    string Subject = "")
{
    public string? Remote => Kind == RefKind.RemoteBranch && Name.Contains('/') ? Name[..Name.IndexOf('/')] : null;
    // origin/feature/x -> feature/x
    public string ShortName => Kind == RefKind.RemoteBranch && Name.Contains('/') ? Name[(Name.IndexOf('/') + 1)..] : Name;
}

public sealed class CommitInfo
{
    public required string Sha { get; init; }
    public required string[] Parents { get; init; }
    public required string Author { get; init; }
    public required string Email { get; init; }
    public required DateTimeOffset Time { get; init; }
    public required string Subject { get; init; }

    public string ShortSha => Sha.Length > 7 ? Sha[..7] : Sha;
    public bool IsMerge => Parents.Length > 1;

    // 커밋 안 한 변경을 히스토리 맨 위에 한 줄로 보여줄 때 쓰는 가짜 커밋
    public const string WorkingSha = "*working*";
    public bool IsWorking => Sha == WorkingSha;
}

public sealed class CommitDetail
{
    public required string Sha { get; init; }
    public required string[] Parents { get; init; }
    public required string Author { get; init; }
    public required string AuthorEmail { get; init; }
    public required DateTimeOffset AuthorTime { get; init; }
    public required string Committer { get; init; }
    public required string CommitterEmail { get; init; }
    public required DateTimeOffset CommitTime { get; init; }
    public required string Message { get; init; }
    public List<FileChange> Files { get; init; } = new();

    public string Subject => Message.Split('\n')[0].Trim();
    public string Body
    {
        get
        {
            int i = Message.IndexOf('\n');
            return i < 0 ? "" : Message[(i + 1)..].Trim('\n', '\r', ' ');
        }
    }
}

// 파일 하나에서 더한 줄/뺀 줄 (null = 바이너리라 못 셈)
public sealed record LineStat(int? Added, int? Deleted)
{
    public bool IsBinary => Added == null || Deleted == null;
}

public sealed record StashInfo(int Index, string Sha, string Message, DateTimeOffset Time, string? Branch)
{
    public string Name => $"stash@{{{Index}}}";
}

public sealed record RemoteInfo(string Name, string FetchUrl, string PushUrl);
