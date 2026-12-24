namespace KshMahjong.Core;

// 빠른 어림 표 (대국 시뮬레이션에서 한 판에 수십 번 부름)
internal static class Odds
{
    // ---------- 화료 확률 ----------
    private const int Steps = 100, MaxDraws = 20;

    // 버린 뒤 13장에서 이 국을 날 확률: 자기들끼리 둔 12만 국(536만 자리)에서 잰 것에 맞춘 식
    //  [울었는지 x 2 + 누가 리치했는지][샹텐], 항 = 1, ln(q + .02), q, ln(d + .3), d/10, ln(q + .02) ln(d + .3), (d/10)^2, q d/10
    //  q = 받는 장수 / 안 보이는 장수, d = 남은 뽑기
    //  원래(v3.9.2): 샹텐마다 보통 나아가는 확률(텐파이 0.125, 0.20, 0.32, 0.44, 0.54 ...)을 이어 곱한 표. 한 순마다 남이 날 확률 0.06, 리치 있으면 0.08
    private static readonly double[][] Fit =
    {
      new[] { -2.121, 0.425, 2.086, 2.047, -0.934, 0.203, 0.434, 2.794 }, // 멘젠 조용 0
      new[] { -1.404, 2.490, -1.659, 1.541, -0.161, -0.352, 0.222, -1.706 }, // 멘젠 조용 1
      new[] { -5.367, 1.749, -0.473, 1.914, 0.362, -0.232, 0.171, -0.844 }, // 멘젠 조용 2
      new[] { -8.129, 1.281, 0.254, 1.729, 1.557, -0.239, -0.079, -0.170 }, // 멘젠 조용 3
      new[] { -8.953, 1.099, 0.664, 1.486, 1.379, -0.272, 0.113, 0.052 }, // 멘젠 조용 4
      new[] { -7.363, 0.979, 1.125, 0.552, 0.812, -0.302, 0.495, -0.007 }, // 멘젠 조용 5
      new[] { -1.146, 0.612, -0.299, 1.586, 0.356, 0.250, -0.240, 0.320 }, // 멘젠 위협 0
      new[] { -2.806, 1.935, -3.105, 2.577, -0.436, 0.073, -0.050, -2.535 }, // 멘젠 위협 1
      new[] { -8.521, 2.196, -1.066, 3.364, 1.071, -0.240, -0.785, -1.376 }, // 멘젠 위협 2
      new[] { -12.575, 1.561, -0.124, 3.476, 1.606, -0.173, -0.616, -0.145 }, // 멘젠 위협 3
      new[] { -13.943, 0.247, -0.293, 2.637, 1.822, -0.041, -0.156, 0.988 }, // 멘젠 위협 4
      new[] { -13.483, 0.674, -0.175, 1.673, 1.757, 0.210, 1.275, -0.515 }, // 멘젠 위협 5
      new[] { -2.998, 0.082, 1.803, 2.786, -1.493, 0.384, 0.603, 1.955 }, // 울음 조용 0
      new[] { -2.779, 1.436, -2.093, 2.275, -1.169, -0.090, 0.480, -1.334 }, // 울음 조용 1
      new[] { -5.568, 1.004, -0.906, 2.000, 0.437, -0.051, 0.143, -0.481 }, // 울음 조용 2
      new[] { -9.458, 1.857, -0.180, 2.832, 1.584, -0.215, -0.158, -0.692 }, // 울음 조용 3
      new[] { -12.739, 3.192, -0.638, 4.145, 2.747, -0.203, -0.439, -2.112 }, // 울음 조용 4
      new[] { -12.739, 3.192, -0.638, 4.145, 2.747, -0.203, -0.439, -2.112 }, // 울음 조용 5
      new[] { -1.187, 0.826, 1.986, 1.772, -2.134, -0.033, 0.519, 1.311 }, // 울음 위협 0
      new[] { -4.055, 1.087, -2.582, 2.486, -0.763, 0.037, -0.050, -0.791 }, // 울음 위협 1
      new[] { -8.035, 1.237, -1.240, 3.345, -0.227, -0.098, -0.285, -1.103 }, // 울음 위협 2
      new[] { -8.502, 1.790, -0.761, 1.379, 2.959, -0.354, -0.474, 0.119 }, // 울음 위협 3
      new[] { -8.777, 0.607, 0.924, 0.226, 0.181, -0.948, -0.136, 1.904 }, // 울음 위협 4
      new[] { -8.777, 0.607, 0.924, 0.226, 0.181, -0.948, -0.136, 1.904 }, // 울음 위협 5
    };
    private static readonly float[][][] Chances = Enumerable.Range(0, 4).Select(g => Enumerable.Range(0, 6).Select(s => Chance(Fit[g * 6 + s], s)).ToArray()).ToArray();

    private static float[] Chance(double[] b, int shanten)
    {
        var t = new float[(Steps + 1) * (MaxDraws + 1)];
        for (int p = 0; p <= Steps; p++)
            for (int d = 1; d <= MaxDraws; d++)
            {
                double q = p / (double)Steps, lq = Math.Log(q + 0.02), ld = Math.Log(d + 0.3), n = d / 10.0;
                double z = b[0] + b[1] * lq + b[2] * q + b[3] * ld + b[4] * n + b[5] * lq * ld + b[6] * n * n + b[7] * q * n;
                t[p * (MaxDraws + 1) + d] = p == 0 && shanten == 0 || d <= shanten ? 0 : (float)(1 / (1 + Math.Exp(-z)));
            }
        return t;
    }

    public static double Win(int shanten, double reach, int draws, bool threat, bool open)
    {
        if (shanten > 5 || draws <= 0) return 0;
        var t = Chances[(open ? 2 : 0) + (threat ? 1 : 0)][shanten];
        double x = Math.Clamp(reach, 0, 0.99) * Steps;
        int p = (int)x, d = Math.Min(draws, MaxDraws);
        float a = t[p * (MaxDraws + 1) + d], b = t[(p + 1) * (MaxDraws + 1) + d];
        return a + (b - a) * (x - p);
    }

    // ---------- 판수 -> 점수 (론 30~40부, 소수점 판수는 사이를 이음) ----------
    private static readonly double[] ByHan = { 700, 1300, 2500, 4900, 7700, 8400, 12000, 13000, 16000, 17000, 19000, 24000, 25000, 32000 };

    public static double Points(double han, bool dealer)
    {
        han = Math.Clamp(han, 0, 12.99);
        int h = (int)han;
        double v = ByHan[h] + (ByHan[h + 1] - ByHan[h]) * (han - h);
        return dealer ? v * 1.5 : v;
    }

    // ---------- 방총 확률 (DangerMap 과 같은 계산, 메모리를 안 쓰는 판) ----------
    private static readonly double[] RyanmenLine = { 1.25, 1.15, 1.05, 1.05, 1.15, 1.25 };

    public static void Danger(ReadOnlySpan<int> unseen, ulong safe, Span<double> rates)
    {
        rates.Clear();
        double total = 0, shanpon = 0;
        for (int s = 0; s < 27; s += 9)
        {
            for (int i = 0; i <= 7; i++)
            {
                double n = unseen[s + i] * unseen[s + i + 1];
                if (n == 0) continue;
                if (i is 0 or 7)
                {
                    int w = i == 0 ? s + 2 : s + 6;
                    if ((safe >> w & 1) != 0) continue;
                    n *= DangerMap.PenchanWeight;
                    rates[w] += n;
                }
                else
                {
                    if ((safe >> (s + i - 1) & 1) != 0 || (safe >> (s + i + 2) & 1) != 0) continue;
                    n *= DangerMap.RyanmenWeight * RyanmenLine[i - 1];
                    rates[s + i - 1] += n;
                    rates[s + i + 2] += n;
                }
                total += n;
            }
            for (int i = 0; i <= 6; i++)
            {
                double n = unseen[s + i] * unseen[s + i + 2] * DangerMap.KanchanWeight;
                if (n == 0 || (safe >> (s + i + 1) & 1) != 0) continue;
                rates[s + i + 1] += n;
                total += n;
            }
        }
        for (int k = 0; k < 34; k++)
        {
            int n = unseen[k];
            if (n == 0 || (safe >> k & 1) != 0) continue;
            double pair = n * (n - 1) / 2.0 * DangerMap.ShanponWeight, single = n * (k >= 27 ? DangerMap.HonorTankiWeight : DangerMap.TankiWeight);
            rates[k] += pair + single;
            total += pair + single;
            shanpon += pair;
        }
        double whole = Math.Max(1, total - shanpon / 2);
        for (int k = 0; k < 34; k++) rates[k] /= whole;
    }
}
