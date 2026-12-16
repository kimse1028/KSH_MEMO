namespace HinamizawaGit.Core;

// git status --porcelain=v2 --branch -z 출력 읽기
// https://git-scm.com/docs/git-status#_porcelain_format_version_2
public static class StatusParser
{
    public static RepoStatus Parse(byte[] output)
    {
        var status = new RepoStatus();
        var tokens = GitText.SplitNul(output);
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Length < 2) continue;
            switch (t[0])
            {
                case '#':
                    ParseHeader(status, t);
                    break;
                case '1':
                {
                    // 1 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <path>
                    var f = t.Split(' ', 9);
                    if (f.Length < 9) break;
                    AddEntry(status, f[1], f[8], null, f[2]);
                    break;
                }
                case '2':
                {
                    // 2 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <X><score> <path> NUL <origPath>
                    var f = t.Split(' ', 10);
                    if (f.Length < 10) break;
                    string? orig = i + 1 < tokens.Count ? tokens[++i] : null;
                    AddEntry(status, f[1], f[9], orig, f[2]);
                    break;
                }
                case 'u':
                {
                    // u <XY> <sub> <m1> <m2> <m3> <mW> <h1> <h2> <h3> <path>
                    var f = t.Split(' ', 11);
                    if (f.Length < 11) break;
                    status.Conflicted.Add(new FileChange(f[10], ChangeKind.Conflicted, false, null, ConflictOf(f[1])));
                    break;
                }
                case '?':
                    status.Unstaged.Add(new FileChange(t[2..], ChangeKind.Untracked, false));
                    break;
            }
        }
        return status;
    }

    private static void ParseHeader(RepoStatus status, string line)
    {
        // # branch.oid <commit> | (initial)
        // # branch.head <branch> | (detached)
        // # branch.upstream <upstream>
        // # branch.ab +<ahead> -<behind>
        var parts = line.Split(' ', 3);
        if (parts.Length < 3) return;
        string value = parts[2];
        switch (parts[1])
        {
            case "branch.oid":
                status.HeadSha = value == "(initial)" ? null : value;
                break;
            case "branch.head":
                status.Branch = value == "(detached)" ? null : value;
                break;
            case "branch.upstream":
                status.Upstream = value;
                break;
            case "branch.ab":
                var ab = value.Split(' ');
                if (ab.Length == 2)
                {
                    int.TryParse(ab[0].TrimStart('+'), out var ahead);
                    int.TryParse(ab[1].TrimStart('-'), out var behind);
                    status.Ahead = ahead;
                    status.Behind = behind;
                }
                break;
        }
    }

    private static void AddEntry(RepoStatus status, string xy, string path, string? orig, string sub)
    {
        if (xy.Length != 2) return;
        bool submodule = sub.StartsWith('S');
        char x = xy[0], y = xy[1];
        if (x != '.')
            status.Staged.Add(new FileChange(path, KindOf(x), true, x is 'R' or 'C' ? orig : null, IsSubmodule: submodule));
        if (y != '.')
            status.Unstaged.Add(new FileChange(path, KindOf(y), false, null, IsSubmodule: submodule));
    }

    private static ChangeKind KindOf(char c) => c switch
    {
        'M' => ChangeKind.Modified,
        'A' => ChangeKind.Added,
        'D' => ChangeKind.Deleted,
        'R' => ChangeKind.Renamed,
        'C' => ChangeKind.Copied,
        'T' => ChangeKind.TypeChanged,
        _ => ChangeKind.Modified,
    };

    private static ConflictKind ConflictOf(string xy) => xy switch
    {
        "UU" => ConflictKind.BothModified,
        "AA" => ConflictKind.BothAdded,
        "DD" => ConflictKind.BothDeleted,
        "AU" => ConflictKind.AddedByUs,
        "UA" => ConflictKind.AddedByThem,
        "DU" => ConflictKind.DeletedByUs,
        "UD" => ConflictKind.DeletedByThem,
        _ => ConflictKind.BothModified,
    };
}
