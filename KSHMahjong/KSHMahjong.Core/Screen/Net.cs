using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace KshMahjong.Core.Screen;

// 작은 합성곱 신경망 하나 돌리기 (3x3 합성곱 몇 겹 + 마지막 표 하나). 학습은 따로 하고 여기선 계산만
//  - 외부 라이브러리 없이 C# 로만. 코어 하나로 패 한 장에 0.9 밀리초 (v3.13, 느린 서버에서 잼. 원래 1.9)
//  - 파일: "KMN1", 높이, 너비, 채널, 겹 수, [나가는 채널, 걸음] ..., 답 수, 그다음 무게 (16비트 실수)
public sealed class Net
{
    private sealed record Layer(int In, int Out, int Stride, float[] Weights, float[] Bias);

    private readonly Layer[] _layers;
    private readonly float[] _dense, _bias;
    private readonly int _most;                             // 제일 큰 겹의 값 개수
    [ThreadStatic] private static (float[]? X, float[] Y) _work;
    public int Height { get; }
    public int Width { get; }
    public int Channels { get; }
    public int Answers { get; }

    public static Net Load(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        return new Net(bytes);
    }

    public Net(byte[] file)
    {
        int at = 4;
        if (file.Length < 20 || file[0] != 'K' || file[1] != 'M' || file[2] != 'N' || file[3] != '1') throw new InvalidDataException("학습 파일이 아님");
        int Int() { int v = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at)); at += 4; return v; }
        float[] Floats(int n)
        {
            var v = new float[n];
            for (int i = 0; i < n; i++, at += 2) v[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(file.AsSpan(at));
            return v;
        }
        Height = Int(); Width = Int(); Channels = Int();
        var shape = new (int Out, int Stride)[Int()];
        for (int i = 0; i < shape.Length; i++) shape[i] = (Int(), Int());
        Answers = Int();
        _layers = new Layer[shape.Length];
        int ch = Channels, h = Height, w = Width;
        _most = h * w * ch;
        for (int i = 0; i < shape.Length; i++)
        {
            var (o, stride) = shape[i];
            _layers[i] = new Layer(ch, o, stride, Floats(9 * ch * o), Floats(o));
            ch = o;
            h = (h + stride - 1) / stride;
            w = (w + stride - 1) / stride;
            _most = Math.Max(_most, h * w * ch);
        }
        _dense = Floats(h * w * ch * Answers);
        _bias = Floats(Answers);
        if (at != file.Length) throw new InvalidDataException("학습 파일 길이가 안 맞음");
    }

    // 그림 (0~255) -> 답마다 확률
    public float[] Run(ReadOnlySpan<float> image)
    {
        // 겹마다 새로 잡으면 큰 배열(100KB)이라 치우는 데 더 걸림 -> 실마다 둘을 두고 번갈아 씀 (v3.13)
        if (_work.X == null || _work.X.Length < _most) _work = (new float[_most], new float[_most]);
        var (x, y) = _work;
        int h = Height, w = Width, size = h * w * Channels;
        for (int i = 0; i < size; i++) x[i] = (image[i] - 128) / 64;
        foreach (var layer in _layers)
        {
            Convolve(layer, x, y, ref h, ref w);
            (x, y, size) = (y, x, h * w * layer.Out);
        }

        var answer = new float[Answers];
        Sum(x, stackalloc int[1], 0, size, _dense, stackalloc int[1], _bias, answer);
        float top = answer.Max(), sum = 0;
        for (int i = 0; i < answer.Length; i++) sum += answer[i] = MathF.Exp(answer[i] - top);
        for (int i = 0; i < answer.Length; i++) answer[i] /= sum;
        return answer;
    }

    private static void Convolve(Layer l, float[] x, float[] y, ref int h, ref int w)
    {
        int nh = (h + l.Stride - 1) / l.Stride, nw = (w + l.Stride - 1) / l.Stride;
        Span<int> at = stackalloc int[9], part = stackalloc int[9];
        for (int r = 0; r < nh; r++)
            for (int c = 0; c < nw; c++)
            {
                int n = 0, sy = r * l.Stride, sx = c * l.Stride;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (sy + dy < 0 || sy + dy >= h || sx + dx < 0 || sx + dx >= w) continue;
                        (at[n], part[n++]) = (((sy + dy) * w + sx + dx) * l.In, (dy * 3 + dx + 4) * l.In * l.Out);
                    }
                // 옆 칸도 둘레가 다 있으면 둘씩
                int two = sx > 0 && c + 1 < nw && sx + l.Stride + 1 < w ? 2 : 1;
                var to = y.AsSpan((r * nw + c) * l.Out, l.Out * two);
                Sum(x, at[..n], l.Stride * l.In, l.In, l.Weights, part[..n], l.Bias, to);
                for (int i = 0; i < to.Length; i++) if (to[i] < 0) to[i] = 0;
                c += two - 1;
            }
        h = nh;
        w = nw;
    }

    // 답 = bias + (칸마다 x 의 at 부터 many 개) x (무게 표의 part 부터). to 가 두 칸 몫이면 next 만큼 옆에서 똑같이 한 번 더
    //  답 여럿을 레지스터에 든 채로 끝까지 더하고 한 번만 적음 (v3.13)
    //  원래(v3.12): 들어오는 값 하나마다 답을 메모리에서 읽어 더하고 도로 적었음 (AddScaled) -> 더하는 것보다 옮기는 데 더 걸렸음
    private static void Sum(float[] x, ReadOnlySpan<int> at, int next, int many, float[] weights, ReadOnlySpan<int> part, float[] bias, Span<float> to)
    {
        int wide = bias.Length, lane = Vector<float>.Count, o = 0;
        bool two = to.Length > wide;
        ref float from = ref MemoryMarshal.GetArrayDataReference(x), table = ref MemoryMarshal.GetArrayDataReference(weights);
        while (o + lane <= wide)
        {
            int left = (wide - o) / lane, lanes = left is 1 or 2 or 4 ? Math.Min(left, 2) : 3;
            Vector<float> a0 = new(bias, o), a1 = lanes > 1 ? new(bias, o + lane) : default, a2 = lanes > 2 ? new(bias, o + 2 * lane) : default;
            var (b0, b1, b2) = (a0, a1, a2);
            for (int k = 0; k < at.Length; k++)
            {
                ref float value = ref Unsafe.Add(ref from, at[k]);
                ref float row = ref Unsafe.Add(ref table, part[k] + o);
                if (two && lanes == 3)
                    for (int i = 0; i < many; i++, row = ref Unsafe.Add(ref row, wide))
                    {
                        Vector<float> v = new(Unsafe.Add(ref value, i)), u = new(Unsafe.Add(ref value, i + next));
                        Vector<float> w0 = Vector.LoadUnsafe(ref row), w1 = Vector.LoadUnsafe(ref row, (nuint)lane), w2 = Vector.LoadUnsafe(ref row, (nuint)(2 * lane));
                        a0 = Vector.MultiplyAddEstimate(v, w0, a0);
                        a1 = Vector.MultiplyAddEstimate(v, w1, a1);
                        a2 = Vector.MultiplyAddEstimate(v, w2, a2);
                        b0 = Vector.MultiplyAddEstimate(u, w0, b0);
                        b1 = Vector.MultiplyAddEstimate(u, w1, b1);
                        b2 = Vector.MultiplyAddEstimate(u, w2, b2);
                    }
                else if (two && lanes == 2)
                    for (int i = 0; i < many; i++, row = ref Unsafe.Add(ref row, wide))
                    {
                        Vector<float> v = new(Unsafe.Add(ref value, i)), u = new(Unsafe.Add(ref value, i + next));
                        Vector<float> w0 = Vector.LoadUnsafe(ref row), w1 = Vector.LoadUnsafe(ref row, (nuint)lane);
                        a0 = Vector.MultiplyAddEstimate(v, w0, a0);
                        a1 = Vector.MultiplyAddEstimate(v, w1, a1);
                        b0 = Vector.MultiplyAddEstimate(u, w0, b0);
                        b1 = Vector.MultiplyAddEstimate(u, w1, b1);
                    }
                else
                    for (int i = 0; i < many; i++, row = ref Unsafe.Add(ref row, wide))
                    {
                        Vector<float> v = new(Unsafe.Add(ref value, i));
                        a0 = Vector.MultiplyAddEstimate(v, Vector.LoadUnsafe(ref row), a0);
                        if (lanes > 1) a1 = Vector.MultiplyAddEstimate(v, Vector.LoadUnsafe(ref row, (nuint)lane), a1);
                        if (lanes > 2) a2 = Vector.MultiplyAddEstimate(v, Vector.LoadUnsafe(ref row, (nuint)(2 * lane)), a2);
                        if (two) b0 = Vector.MultiplyAddEstimate(new(Unsafe.Add(ref value, i + next)), Vector.LoadUnsafe(ref row), b0);
                    }
            }
            a0.CopyTo(to[o..]);
            if (lanes > 1) a1.CopyTo(to[(o + lane)..]);
            if (lanes > 2) a2.CopyTo(to[(o + 2 * lane)..]);
            if (two)
            {
                b0.CopyTo(to[(wide + o)..]);
                if (lanes > 1) b1.CopyTo(to[(wide + o + lane)..]);
                if (lanes > 2) b2.CopyTo(to[(wide + o + 2 * lane)..]);
            }
            o += lanes * lane;
        }
        for (; o < wide; o++)
            for (int cell = 0; cell < (two ? 2 : 1); cell++)
            {
                float a = bias[o];
                for (int k = 0; k < at.Length; k++)
                    for (int i = 0; i < many; i++) a += x[at[k] + cell * next + i] * weights[part[k] + i * wide + o];
                to[cell * wide + o] = a;
            }
    }
}
