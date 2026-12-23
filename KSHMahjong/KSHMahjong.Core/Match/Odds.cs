namespace KshMahjong.Core;

// 빠른 어림 표 (대국 시뮬레이션에서 한 판에 수십 번 부름)
internal static class Odds
{
    // ---------- 화료 확률: 샹텐, 한 번 뽑을 때 나아갈 확률, 남은 뽑기 ----------
    private const int Steps = 100, MaxDraws = 20, MaxShanten = 6;
    // 다음 단계에서 보통 나아가는 확률 (0 = 텐파이에서 나기: 쯔모 + 론)
    private static readonly double[] Typical = { 0.125, 0.20, 0.32, 0.44, 0.54, 0.62, 0.70 };
    private const double Calm = 0.06, Tense = 0.08;            // 한 순마다 남이 먼저 날 확률: 평소 / 누가 리치했을 때
    private static readonly float[][][] Tables = { Build(Calm), Build(Tense) };

    private static float[][] Build(double hazard)
    {
        var t = new float[MaxShanten + 1][];
        for (int s = 0; s <= MaxShanten; s++)
        {
            t[s] = new float[(Steps + 1) * (MaxDraws + 1)];
            for (int p = 0; p <= Steps; p++)
            {
                double go = p / (double)Steps;
                for (int left = 1; left <= MaxDraws; left++)
                {
                    double sum = 0, alive = 1;
                    for (int n = 1; n <= left; n++)
                    {
                        alive *= 1 - hazard;
                        double next = s == 0 ? 1 : t[s - 1][(int)Math.Round(Typical[s - 1] * Steps) * (MaxDraws + 1) + left - n];
                        sum += alive * go * next;
                        alive *= 1 - go;
                    }
                    t[s][p * (MaxDraws + 1) + left] = (float)sum;
                }
            }
        }
        return t;
    }

    public static double Win(int shanten, double advance, int draws, bool threat)
    {
        if (shanten > MaxShanten || draws <= 0) return 0;
        int p = Math.Clamp((int)(advance * Steps + 0.5), 0, Steps);
        return Tables[threat ? 1 : 0][shanten][p * (MaxDraws + 1) + Math.Min(draws, MaxDraws)];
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
