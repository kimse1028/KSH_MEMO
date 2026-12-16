namespace HinamizawaGit.Core;

// 저장소가 아닌 폴더를 열었을 때 그 안의 저장소 찾기 (C:\Project\CAS 처럼 저장소 여러 개를 모아 둔 폴더)
// .git 폴더(또는 워크트리/서브모듈의 .git 파일)가 있는 폴더를 저장소로 봄. 찾은 저장소 안으로는 안 들어감
public static class RepoScanner
{
    // 빌드 결과물, 패키지, 숨김 폴더는 건너뜀 (깊고 커서 오래 걸림)
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "packages", "dist", "build", "out", "target", "Debug", "Release", "x64", "x86",
        "$RECYCLE.BIN", "System Volume Information", "Windows", "Program Files", "Program Files (x86)", "AppData",
    };

    public static List<string> Find(string folder, int maxDepth = 3, int maxRepos = 200, int maxFolders = 5000,
        CancellationToken ct = default)
    {
        var found = new List<string>();
        if (!Directory.Exists(folder)) return found;
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((folder, 0));
        int visited = 0;
        while (queue.Count > 0 && found.Count < maxRepos && visited < maxFolders)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();
            visited++;
            string[] children;
            try
            {
                children = Directory.GetDirectories(dir);
            }
            catch
            {
                continue;   // 권한 없는 폴더
            }
            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (name.Length == 0 || name.StartsWith('.') || Skip.Contains(name)) continue;
                try
                {
                    var attributes = File.GetAttributes(child);
                    if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue;   // 바로가기 폴더/시스템 폴더
                }
                catch
                {
                    continue;
                }
                if (IsRepo(child))
                {
                    found.Add(child);
                    if (found.Count >= maxRepos) break;
                }
                else if (depth + 1 < maxDepth) queue.Enqueue((child, depth + 1));
            }
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    public static bool IsRepo(string dir)
    {
        var git = Path.Combine(dir, ".git");
        if (Directory.Exists(git)) return File.Exists(Path.Combine(git, "HEAD"));
        if (File.Exists(git))
        {
            try
            {
                using var reader = new StreamReader(git);
                return (reader.ReadLine() ?? "").StartsWith("gitdir:", StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }
}
