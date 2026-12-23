using System.Buffers.Binary;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace KshMahjong.Core.Screen;

// 작은 합성곱 신경망 하나 돌리기 (3x3 합성곱 몇 겹 + 마지막 표 하나). 학습은 따로 하고 여기선 계산만
//  - 외부 라이브러리 없이 C# 로만. 패 한 장에 1~3 밀리초
//  - 파일: "KMN1", 높이, 너비, 채널, 겹 수, [나가는 채널, 걸음] ..., 답 수, 그다음 무게 (16비트 실수)
public sealed class Net
{
    private sealed record Layer(int In, int Out, int Stride, float[] Weights, float[] Bias);

    private readonly Layer[] _layers;
    private readonly float[] _dense, _bias;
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
        for (int i = 0; i < shape.Length; i++)
        {
            var (o, stride) = shape[i];
            _layers[i] = new Layer(ch, o, stride, Floats(9 * ch * o), Floats(o));
            ch = o;
            h = (h + stride - 1) / stride;
            w = (w + stride - 1) / stride;
        }
        _dense = Floats(h * w * ch * Answers);
        _bias = Floats(Answers);
        if (at != file.Length) throw new InvalidDataException("학습 파일 길이가 안 맞음");
    }

    // 그림 (0~255) -> 답마다 확률
    public float[] Run(ReadOnlySpan<float> image)
    {
        var x = new float[Height * Width * Channels];
        for (int i = 0; i < x.Length; i++) x[i] = (image[i] - 128) / 64;
        int h = Height, w = Width;
        foreach (var layer in _layers) x = Convolve(layer, x, ref h, ref w);

        var answer = (float[])_bias.Clone();
        for (int i = 0; i < x.Length; i++)
            if (x[i] != 0) AddScaled(_dense.AsSpan(i * Answers, Answers), x[i], answer);
        float top = answer.Max(), sum = 0;
        for (int i = 0; i < answer.Length; i++) sum += answer[i] = MathF.Exp(answer[i] - top);
        for (int i = 0; i < answer.Length; i++) answer[i] /= sum;
        return answer;
    }

    private static float[] Convolve(Layer l, float[] x, ref int h, ref int w)
    {
        int nh = (h + l.Stride - 1) / l.Stride, nw = (w + l.Stride - 1) / l.Stride;
        var y = new float[nh * nw * l.Out];
        for (int r = 0; r < nh; r++)
            for (int c = 0; c < nw; c++)
            {
                var to = y.AsSpan((r * nw + c) * l.Out, l.Out);
                l.Bias.CopyTo(to);
                for (int dy = 0; dy < 3; dy++)
                {
                    int sy = r * l.Stride + dy - 1;
                    if (sy < 0 || sy >= h) continue;
                    for (int dx = 0; dx < 3; dx++)
                    {
                        int sx = c * l.Stride + dx - 1;
                        if (sx < 0 || sx >= w) continue;
                        var from = x.AsSpan((sy * w + sx) * l.In, l.In);
                        int k = (dy * 3 + dx) * l.In * l.Out;
                        for (int i = 0; i < l.In; i++)
                            if (from[i] != 0) AddScaled(l.Weights.AsSpan(k + i * l.Out, l.Out), from[i], to);      // 꺼진 칸(0)이 절반쯤이라 건너뜀
                    }
                }
                for (int i = 0; i < to.Length; i++) if (to[i] < 0) to[i] = 0;
            }
        h = nh;
        w = nw;
        return y;
    }

    private static void AddScaled(ReadOnlySpan<float> from, float by, Span<float> to)
    {
        var a = MemoryMarshal.Cast<float, Vector<float>>(from);
        var b = MemoryMarshal.Cast<float, Vector<float>>(to);
        var s = new Vector<float>(by);
        for (int i = 0; i < b.Length; i++) b[i] += a[i] * s;
        for (int i = b.Length * Vector<float>.Count; i < to.Length; i++) to[i] += from[i] * by;
    }
}
