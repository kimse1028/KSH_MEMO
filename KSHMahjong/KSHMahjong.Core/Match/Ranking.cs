namespace KshMahjong.Core;

// 이 국이 끝난 점수에서 마지막에 몇 위로 끝날지 어림
//  - 남은 국마다 네 사람 점수가 저마다 표준편차 PerRound 만큼 흔들린다고 봄 (컴퓨터끼리 둔 판에서 잰 값)
//  - 내 최종 점수를 여러 구간으로 나눠, 구간마다 세 상대가 나를 넘을 확률을 곱해서 순위 확률을 만듦
internal static class Ranking
{
    public const double PerRound = 4700;
    // 순위 가치 (천 점 단위). 작혼 고단은 4위에서 깎이는 게 제일 커서 4위를 특히 싫어함
    private static readonly double[] Worth = { 60, 25, -10, -75 };

    private static readonly double[] Nodes = { -2.2, -1.5, -0.9, -0.4, 0, 0.4, 0.9, 1.5, 2.2 };
    private static readonly double[] Weights = Normalize(Nodes);

    private static double[] Normalize(double[] nodes)
    {
        // 표준정규 밀도 x 구간 너비
        var w = new double[nodes.Length];
        for (int i = 0; i < w.Length; i++)
        {
            double lo = i == 0 ? nodes[0] - 0.7 : (nodes[i - 1] + nodes[i]) / 2, hi = i == w.Length - 1 ? nodes[^1] + 0.7 : (nodes[i] + nodes[i + 1]) / 2;
            w[i] = Phi(hi) - Phi(lo);
        }
        double sum = w.Sum();
        return w.Select(x => x / sum).ToArray();
    }

    // 정규분포 누적
    private static double Phi(double x)
    {
        double t = 1 / (1 + 0.2316419 * Math.Abs(x));
        double d = 0.3989422804 * Math.Exp(-x * x / 2) * t * (0.3193815 + t * (-0.3565638 + t * (1.781478 + t * (-1.821256 + t * 1.330274))));
        return x > 0 ? 1 - d : d;
    }

    // scores: 나 기준 0~3. order: 같은 점수일 때 앞서는 차례 (작을수록 앞). left: 남은 국 수 (0 = 이걸로 끝)
    // rank[i] = i+1 위 확률
    public static void Chances(ReadOnlySpan<double> scores, ReadOnlySpan<int> order, double left, Span<double> rank)
    {
        rank.Clear();
        if (left <= 0)
        {
            int r = 0;
            for (int q = 1; q < 4; q++) if (scores[q] > scores[0] || scores[q] == scores[0] && order[q] < order[0]) r++;
            rank[r] = 1;
            return;
        }
        double sd = PerRound * Math.Sqrt(left * 1.15);       // 연장(본장)까지 조금 더
        for (int i = 0; i < Nodes.Length; i++)
        {
            double mine = scores[0] + Nodes[i] * sd;
            double a = Phi((scores[1] - mine) / sd), b = Phi((scores[2] - mine) / sd), c = Phi((scores[3] - mine) / sd);
            rank[0] += Weights[i] * (1 - a) * (1 - b) * (1 - c);
            rank[1] += Weights[i] * (a * (1 - b) * (1 - c) + b * (1 - a) * (1 - c) + c * (1 - a) * (1 - b));
            rank[2] += Weights[i] * (a * b * (1 - c) + a * c * (1 - b) + b * c * (1 - a));
            rank[3] += Weights[i] * a * b * c;
        }
    }

    public static double Value(ReadOnlySpan<double> rank) => rank[0] * Worth[0] + rank[1] * Worth[1] + rank[2] * Worth[2] + rank[3] * Worth[3];
}
