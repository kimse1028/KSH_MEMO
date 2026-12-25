using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace KshMahjong.Core;

// 강한 마작 AI 의 판단 (v3.12): 자리 하나를 보고 할 수 있는 선택마다 값을 매김. 큰 쪽이 좋은 선택
//  - 공개된 마작 AI c3 (상위권 750명이 둔 138만 판으로 배움, MIT 라이선스) 의 신경망을 씀 -> THIRD-PARTY-NOTICES
//    c3 는 자기 나름의 입력을 쓰므로, 우리 숫자판(Sight)을 받아 c3 의 첫 층이 냈을 값을 내는 앞부분(Front)만 새로 가르쳐 이어 붙임
//  - 인터넷도 외부 라이브러리도 없이 C# 로만 셈. 한 번 보는 데 코어 하나로 0.02 ~ 0.03초
//  - 답 46칸: 0~36 버리는 패(id), 37 리치, 38·39·40 치 (가져온 패가 아래·가운데·위), 41 퐁, 42 깡, 43 나기, 44 구종구패, 45 넘기기
internal sealed class Mind
{
    public const int Slots = 46;
    private const int Riichi = 37, Chi = 38, Pon = 41, Kan = 42, Win = 43, NineKinds = 44, Pass = 45;
    private const int L = 34;                       // 패 34종이 한 줄. 합성곱은 양옆 한 칸씩 봄

    // 들어오는 채널 x 나가는 채널
    private readonly record struct Table(int In, int Out, float[] W, float[] Bias);
    // 정규화는 배우는 동안의 평균으로 멈춰 있어서 곱하기와 더하기뿐
    private readonly record struct Norm(float[] Scale, float[] Shift);
    // 남는 길(residual) 하나: 정규화 -> 굽히기(mish) -> 합성곱을 두 번, 그다음 채널마다 얼마나 살릴지(Squeeze, Gate) 곱해서 더함
    private sealed record Block(Norm N1, Table C1, Norm N2, Table C2, Table Squeeze, Table Gate);

    private readonly int _planes, _whole;
    private readonly Table _straight, _straightWhole, _first, _firstWhole, _spots, _spotsIn, _frontOut, _neck, _wide, _out;
    private readonly float[] _place;
    private readonly Block[] _front, _body;
    private readonly Norm _frontNorm, _bodyNorm;

    private static readonly Lazy<Mind> _shared = new(() =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("mind.bin") ?? throw new FileNotFoundException("mind.bin");
        var bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        return new Mind(bytes);
    });
    public static Mind Shared => _shared.Value;

    // 파일: "KMD1", 크기들, 그다음 표마다 (나가는 채널마다 눈금 하나 + 8비트 정수). 읽으면서 실수로 폄
    public Mind(byte[] file)
    {
        int at = 4;
        if (file.Length < 64 || !file.AsSpan(0, 4).SequenceEqual("KMD1"u8)) throw new InvalidDataException("학습 파일이 아님");
        int Int() { int v = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at)); at += 4; return v; }
        float[] Floats(int n)
        {
            var v = new float[n];
            for (int i = 0; i < n; i++, at += 4) v[i] = BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(at));
            return v;
        }
        Table Read(int input, int output, bool bias)
        {
            var scale = Floats(output);
            var w = new float[input * output];
            for (int i = 0; i < w.Length; i++) w[i] = (sbyte)file[at + i] * scale[i % output];
            at += w.Length;
            return new Table(input, output, w, bias ? Floats(output) : Array.Empty<float>());
        }
        Norm ReadNorm(int c) => new(Floats(c), Floats(c));
        Block ReadBlock(int c) => new(ReadNorm(c), Read(3 * c, c, false), ReadNorm(c), Read(3 * c, c, false), Read(c, c / 16, true), Read(c / 16, c, true));

        _planes = Int(); _whole = Int();
        int front = Int(), fronts = Int(), body = Int(), bodies = Int(), neck = Int(), wide = Int();
        if (_planes != Sight.PlaneCount || _whole != Sight.WholeCount) throw new InvalidDataException("숫자판과 학습 파일이 서로 다른 버전");
        _straight = Read(3 * _planes, body, false);
        _straightWhole = Read(_whole, body, false);
        _place = Floats(L * body);
        _first = Read(3 * _planes, front, false);
        _firstWhole = Read(_whole, front, true);
        _spots = Read(_whole, L * 8, true);
        _spotsIn = Read(8, front, false);
        _front = Enumerable.Range(0, fronts).Select(_ => ReadBlock(front)).ToArray();
        _frontNorm = ReadNorm(front);
        _frontOut = Read(3 * front, body, true);
        _body = Enumerable.Range(0, bodies).Select(_ => ReadBlock(body)).ToArray();
        _bodyNorm = ReadNorm(body);
        _neck = Read(3 * body, neck, true);
        _wide = Read(L * neck, wide, true);
        _out = Read(wide, Slots + 1, true);
        if (at != file.Length) throw new InvalidDataException("학습 파일 길이가 안 맞음");
    }

    // ================= 쓰는 쪽 =================

    // 선택마다 "고수라면 이걸 고를 확률" (ask.Acts 와 같은 순서, 다 더하면 1)
    //  looks 6: 만·통·삭을 서로 바꿔 놓은 여섯 가지로 보고 평균을 냄. 색이 바뀌어도 답은 같아야 하니, 한쪽으로 치우친 실수가 서로 지워짐
    public double[] Chances(GameView view, Ask ask, int looks = 6)
    {
        var acts = ask.Acts;
        var chance = new double[acts.Count];
        if (acts.Count == 1) { chance[0] = 1; return chance; }
        var sight = new Sight();
        sight.Look(view, ask);
        var slots = acts.Select(a => Slot(a, ask.Tile)).ToArray();
        var first = Share(Look(sight, looks), slots.Distinct());
        foreach (var same in Enumerable.Range(0, acts.Count).GroupBy(i => slots[i]))
        {
            // 한 칸에 선택이 여럿일 때: 무엇을 버리며 리치할지, 적5 를 내놓을지, 어느 패를 깡할지
            var each = same.ToArray();
            if (each.Length == 1) chance[each[0]] = first[same.Key];
            else if (same.Key == Riichi)
            {
                sight.Look(view, ask, riichi: true);
                var tile = Share(Look(sight, looks), each.Select(i => acts[i].Tile));
                foreach (int i in each) chance[i] = first[Riichi] * tile[acts[i].Tile];
            }
            else chance[each.MaxBy(i => Prefer(view, acts[i]))] = first[same.Key];
        }
        return chance;
    }

    // 줄 세울 값: 리치는 무엇을 버리며 걸지에 따라 확률이 나뉘므로, 제일 나은 패에 "리치를 걸 확률" 을 다 줌
    //  (그대로 견주면 리치가 50% 여도 두 패로 25% 씩 갈려서 40% 인 다마텐에 밀림)
    public static double[] Weigh(IReadOnlyList<Act> acts, double[] chance)
    {
        var riichi = Enumerable.Range(0, acts.Count).Where(i => acts[i].Kind == ActKind.Riichi).ToArray();
        if (riichi.Length < 2) return chance;
        var pick = (double[])chance.Clone();
        double top = riichi.Max(i => chance[i]), all = riichi.Sum(i => chance[i]);
        if (top > 0) foreach (int i in riichi) pick[i] = chance[i] / top * all;
        return pick;
    }

    // 상대로 둘 때 (앱 안 대국의 "고수"): 제일 나은 것 하나. 한 번만 봐서 빠르게
    public Act Choose(GameView view, Ask ask, int looks = 1)
    {
        var pick = Weigh(ask.Acts, Chances(view, ask, looks));
        return ask.Acts[Array.IndexOf(pick, pick.Max())];
    }

    // 울 때는 적5 를 내놓고(도라 수는 같고, 손에 남은 5 가 버리기 쉬움), 깡은 하고 나서 텐파이에 가까운 쪽
    private static int Prefer(GameView view, Act a)
    {
        if (!a.IsKan) return (Tiles.IsRed(a.A) ? 1 : 0) + (Tiles.IsRed(a.B) ? 1 : 0);
        var c = Tiles.Counts(view.Hand);
        int k = Tiles.Kind(a.Tile), melds = view.Melds[0].Count + (a.Kind == ActKind.AddedKan ? 0 : 1);
        c[k] = 0;
        return -Shanten.Normal(c, 4 - melds);
    }

    // 큰 값일수록 자주: 고른 칸끼리 합이 1 이 되게. c3 는 상위권이 고른 쪽의 값이 높아지게 배웠고, 그 비율이 이 식임
    private static Dictionary<int, double> Share(float[] values, IEnumerable<int> slots)
    {
        var list = slots.ToArray();
        double top = list.Max(s => values[s]), sum = list.Sum(s => Math.Exp(values[s] - top));
        return list.ToDictionary(s => s, s => Math.Exp(values[s] - top) / sum);
    }

    // 답 46칸 가운데 어디인지
    internal static int Slot(Act a, int tile) => a.Kind switch
    {
        ActKind.Discard => a.Tile,
        ActKind.Riichi => Riichi,
        ActKind.Chi => Chi + (Tiles.Kind(tile) < Math.Min(Tiles.Kind(a.A), Tiles.Kind(a.B)) ? 0 : Tiles.Kind(tile) > Math.Max(Tiles.Kind(a.A), Tiles.Kind(a.B)) ? 2 : 1),
        ActKind.Pon => Pon,
        ActKind.OpenKan or ActKind.AddedKan or ActKind.ClosedKan => Kan,
        ActKind.Tsumo or ActKind.Ron => Win,
        ActKind.NineKinds => NineKinds,
        _ => Pass,
    };

    private static readonly int[][] Suits = { new[] { 0, 1, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 0, 2, 1 }, new[] { 2, 1, 0 }, new[] { 1, 0, 2 } };

    private float[] Look(Sight sight, int looks)
    {
        var each = new float[looks][];
        Parallel.For(0, looks, n => each[n] = Run(sight.Planes, sight.Whole, Suits[n]));
        var sum = new float[Slots];
        foreach (var one in each) for (int i = 0; i < Slots; i++) sum[i] += one[i] / looks;
        return sum;
    }

    // ================= 셈 =================

    // 46칸의 값 (못 하는 선택의 칸은 뜻이 없음). suits: 만·통·삭 자리에 어느 색을 놓고 볼지
    public float[] Run(float[] planes, float[] whole, int[]? suits = null)
    {
        int From(int k) => suits == null || k >= 27 && k < L ? k : k >= L ? L + suits[k - L] : suits[k / 9] * 9 + k % 9;
        // 면마다 34칸 -> 칸마다 면들
        var x = new float[L * _planes];
        for (int i = 0; i < L; i++) for (int p = 0, k = From(i); p < _planes; p++) x[i * _planes + p] = planes[p * L + k];

        // ----- 앞부분: 곧은 식 하나 + 모자란 만큼을 채우는 작은 신경망 -----
        int c = _first.Out, b = _straight.Out;
        var sum = (float[])_place.Clone();
        Convolve(_straight, x, sum);
        AddEach(sum, Dense(_straightWhole, whole), b);

        var y = new float[L * c];
        Convolve(_first, x, y);
        AddEach(y, Dense(_firstWhole, whole), c);
        var spots = Dense(_spots, whole);
        Mish(spots);
        for (int i = 0; i < L; i++) Multiply(_spotsIn.W, 0, spots.AsSpan(i * 8, 8), y.AsSpan(i * c, c));
        foreach (var k in _front) Pass_(k, y, c);
        Bend(_frontNorm, y, y, c);
        Convolve(_frontOut, y, sum);

        // ----- c3 의 몸통 -----
        foreach (var k in _body) Pass_(k, sum, b);
        Bend(_bodyNorm, sum, sum, b);
        var neck = new float[L * _neck.Out];
        Convolve(_neck, sum, neck);
        Mish(neck);
        var flat = new float[neck.Length];
        for (int i = 0; i < L; i++) for (int n = 0; n < _neck.Out; n++) flat[n * L + i] = neck[i * _neck.Out + n];
        var wide = Dense(_wide, flat);
        Mish(wide);
        var all = Dense(_out, wide);                // 맨 앞 칸은 판 전체의 값. 선택끼리의 차이에는 안 들어가서 뺌
        var answer = new float[Slots];
        for (int i = 0; i < Slots; i++) answer[i < L + 3 ? From(i) : i] = all[i + 1];
        return answer;
    }

    private static void Pass_(Block k, float[] x, int c)
    {
        var y = new float[L * c];
        var z = new float[L * c];
        Bend(k.N1, x, y, c);
        Convolve(k.C1, y, z);
        Bend(k.N2, z, z, c);
        Array.Clear(y);
        Convolve(k.C2, z, y);
        // 채널마다 34칸의 평균과 최대로 문을 얼마나 열지
        var mean = new float[c];
        var top = new float[c];
        y.AsSpan(0, c).CopyTo(top);
        for (int i = 0; i < L; i++)
            for (int n = 0; n < c; n++)
            {
                float v = y[i * c + n];
                mean[n] += v / L;
                if (v > top[n]) top[n] = v;
            }
        float[] a = Gate(k, mean), d = Gate(k, top);
        for (int n = 0; n < c; n++) a[n] = 1 / (1 + MathF.Exp(-a[n] - d[n]));
        ref float from = ref y[0], to = ref x[0], gate = ref a[0];
        for (int i = 0; i < L; i++)
            for (int n = 0; n < c; n += Vector<float>.Count)
            {
                nuint t = (nuint)(i * c + n);
                Vector.MultiplyAddEstimate(Vector.LoadUnsafe(ref from, t), Vector.LoadUnsafe(ref gate, (nuint)n), Vector.LoadUnsafe(ref to, t)).StoreUnsafe(ref to, t);
            }

        static float[] Gate(Block k, float[] v)
        {
            var s = Dense(k.Squeeze, v);
            Mish(s);
            return Dense(k.Gate, s);
        }
    }

    // y += x 의 왼쪽·나·오른쪽 칸에 표를 곱한 것. 입력 넷씩 묶어 34칸을 다 돌고 다음 넷으로 (표를 메모리에서 한 번씩만 읽게)
    private static void Convolve(in Table t, float[] x, float[] y)
    {
        int c = t.In / 3, d = t.Out;
        for (int side = 0; side < 3; side++)
            for (int i = 0; i < c; i += 4)
                for (int p = side == 0 ? 1 : 0; p < (side == 2 ? L - 1 : L); p++)
                    Multiply(t.W, (side * c + i) * d, x.AsSpan((p + side - 1) * c + i, Math.Min(4, c - i)), y.AsSpan(p * d, d));
        if (t.Bias.Length > 0) AddEach(y, t.Bias, d);
    }

    private static float[] Dense(in Table t, float[] x)
    {
        var y = t.Bias.Length > 0 ? (float[])t.Bias.Clone() : new float[t.Out];
        Multiply(t.W, 0, x, y);
        return y;
    }

    // y += x 곱하기 표 (w 의 from 부터 x 길이만큼의 줄)
    private static void Multiply(float[] w, int from, ReadOnlySpan<float> x, Span<float> y)
    {
        int d = y.Length, i = 0, step = Vector<float>.Count;
        ref float to = ref MemoryMarshal.GetReference(y);
        for (; i + 4 <= x.Length; i += 4)
        {
            Vector<float> a = new(x[i]), b = new(x[i + 1]), c = new(x[i + 2]), e = new(x[i + 3]);
            ref float r0 = ref w[from + i * d], r1 = ref Unsafe.Add(ref r0, d), r2 = ref Unsafe.Add(ref r1, d), r3 = ref Unsafe.Add(ref r2, d);
            int j = 0;
            for (; j <= d - step; j += step)
            {
                nuint n = (nuint)j;
                var v = Vector.MultiplyAddEstimate(a, Vector.LoadUnsafe(ref r0, n), Vector.LoadUnsafe(ref to, n));
                v = Vector.MultiplyAddEstimate(b, Vector.LoadUnsafe(ref r1, n), v);
                v = Vector.MultiplyAddEstimate(c, Vector.LoadUnsafe(ref r2, n), v);
                Vector.MultiplyAddEstimate(e, Vector.LoadUnsafe(ref r3, n), v).StoreUnsafe(ref to, n);
            }
            for (; j < d; j++) y[j] += x[i] * Unsafe.Add(ref r0, j) + x[i + 1] * Unsafe.Add(ref r1, j) + x[i + 2] * Unsafe.Add(ref r2, j) + x[i + 3] * Unsafe.Add(ref r3, j);
        }
        for (; i < x.Length; i++)
        {
            float v = x[i];
            if (v == 0) continue;
            var row = w.AsSpan(from + i * d, d);
            for (int j = 0; j < d; j++) y[j] += v * row[j];
        }
    }

    // 34칸마다 같은 것을 더함
    private static void AddEach(float[] y, float[] v, int d)
    {
        for (int i = 0; i < L; i++) for (int j = 0; j < d; j++) y[i * d + j] += v[j];
    }

    private static void Bend(in Norm n, float[] x, float[] y, int c)
    {
        ref float from = ref x[0], to = ref y[0], k = ref n.Scale[0], b = ref n.Shift[0];
        for (int i = 0; i < L; i++)
            for (int j = 0; j < c; j += Vector<float>.Count)       // 채널 수는 16의 배수
            {
                nuint t = (nuint)(i * c + j), m = (nuint)j;
                Mish(Vector.MultiplyAddEstimate(Vector.LoadUnsafe(ref from, t), Vector.LoadUnsafe(ref k, m), Vector.LoadUnsafe(ref b, m))).StoreUnsafe(ref to, t);
            }
    }

    private static void Mish(float[] x)
    {
        int i = 0;
        for (; i <= x.Length - Vector<float>.Count; i += Vector<float>.Count) Mish(new Vector<float>(x, i)).CopyTo(x, i);
        for (; i < x.Length; i++) { float e = MathF.Exp(Math.Min(x[i], 30)), q = e * (2 + e); x[i] *= q / (q + 2); }
    }

    // mish(x) = x tanh(ln(1 + e^x)). q = (1 + e^x)^2 - 1 이면 tanh 자리가 q / (q + 2)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Mish(Vector<float> x)
    {
        var e = Vector.Exp(Vector.Min(x, new Vector<float>(30f)));
        var q = e * (new Vector<float>(2f) + e);
        return x * q / (q + new Vector<float>(2f));
    }
}
