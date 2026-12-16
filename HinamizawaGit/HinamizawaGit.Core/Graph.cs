namespace HinamizawaGit.Core;

// 한 줄(커밋 하나) 안에 그릴 선 조각
//  Top:    줄 위쪽 끝(From 칸) -> 가운데 점(To 칸)       = 이 커밋으로 들어오는 선
//  Bottom: 가운데 점(From 칸) -> 줄 아래쪽 끝(To 칸)     = 부모 커밋으로 나가는 선
//  Pass:   위쪽 끝 -> 아래쪽 끝 (같은 칸)               = 이 줄을 그냥 지나가는 다른 브랜치 선
public enum EdgePart : byte
{
    Top,
    Bottom,
    Pass,
}

public readonly record struct GraphEdge(int From, int To, EdgePart Part, int Color);

public sealed class GraphRow
{
    public int Column { get; init; }        // 점이 찍히는 칸
    public int Color { get; init; }         // 점 색 번호 (색 목록에서 나머지로 고름)
    public bool HasIncoming { get; init; }  // 위에서 들어오는 선이 있는지 (브랜치 끝 커밋은 없음)
    public required GraphEdge[] Edges { get; init; }
    public int Width { get; init; }         // 이 줄에서 쓰는 칸 수
}

// 커밋 그래프 칸 나누기. git log --topo-order 순서(자식이 부모보다 먼저)로 받은 커밋에 칸과 선을 붙임
//  - 칸(lane)은 "다음에 올 것으로 기다리는 커밋" 목록. 커밋이 오면 자기를 기다리던 칸에 점을 찍고,
//    그 칸은 첫 번째 부모를 기다림. 병합 커밋의 다른 부모는 빈 칸(없으면 오른쪽 끝)을 새로 씀
//  - 같은 커밋을 기다리는 칸이 여러 개면(브랜치가 갈라진 곳) 그 커밋에서 하나로 모임
//  - 칸은 옆으로 옮기지 않음 -> 한 브랜치 선은 끝까지 같은 칸 같은 색
public static class GraphBuilder
{
    private sealed class Lane
    {
        public required string Sha;
        public required int Color;
    }

    public static List<GraphRow> Build(IReadOnlyList<CommitInfo> commits)
    {
        var rows = new List<GraphRow>(commits.Count);
        var lanes = new List<Lane?>();
        int nextColor = 0;
        var edges = new List<GraphEdge>();

        foreach (var commit in commits)
        {
            edges.Clear();
            int col = lanes.FindIndex(l => l?.Sha == commit.Sha);
            bool incoming = col >= 0;
            if (!incoming)
            {
                col = FirstFree(lanes, -1);
                Set(lanes, col, new Lane { Sha = commit.Sha, Color = nextColor++ });
            }
            int color = lanes[col]!.Color;

            // 위쪽 절반: 이 커밋으로 모이는 선 + 지나가는 선
            for (int j = 0; j < lanes.Count; j++)
            {
                var lane = lanes[j];
                if (lane == null) continue;
                if (lane.Sha == commit.Sha)
                {
                    if (j == col)
                    {
                        if (incoming) edges.Add(new GraphEdge(j, col, EdgePart.Top, lane.Color));
                    }
                    else
                    {
                        edges.Add(new GraphEdge(j, col, EdgePart.Top, lane.Color));
                        lanes[j] = null;   // 갈라졌던 브랜치가 여기서 합쳐짐
                    }
                }
                else
                {
                    edges.Add(new GraphEdge(j, j, EdgePart.Pass, lane.Color));
                }
            }

            // 아래쪽 절반: 부모로 나가는 선
            if (commit.Parents.Length == 0)
            {
                lanes[col] = null;   // 첫 커밋 (뿌리)
            }
            else
            {
                lanes[col] = new Lane { Sha = commit.Parents[0], Color = color };
                edges.Add(new GraphEdge(col, col, EdgePart.Bottom, color));
                for (int p = 1; p < commit.Parents.Length; p++)
                {
                    string parent = commit.Parents[p];
                    int k = lanes.FindIndex(l => l?.Sha == parent);
                    if (k < 0)
                    {
                        k = FirstFree(lanes, col);
                        Set(lanes, k, new Lane { Sha = parent, Color = nextColor++ });
                    }
                    edges.Add(new GraphEdge(col, k, EdgePart.Bottom, lanes[k]!.Color));
                }
            }

            while (lanes.Count > 0 && lanes[^1] == null) lanes.RemoveAt(lanes.Count - 1);

            int width = col + 1;
            foreach (var e in edges) width = Math.Max(width, Math.Max(e.From, e.To) + 1);
            rows.Add(new GraphRow
            {
                Column = col,
                Color = color,
                HasIncoming = incoming,
                Edges = edges.ToArray(),
                Width = width,
            });
        }
        return rows;
    }

    private static int FirstFree(List<Lane?> lanes, int except)
    {
        for (int i = 0; i < lanes.Count; i++)
            if (lanes[i] == null && i != except) return i;
        return lanes.Count;
    }

    private static void Set(List<Lane?> lanes, int index, Lane lane)
    {
        while (lanes.Count <= index) lanes.Add(null);
        lanes[index] = lane;
    }
}
