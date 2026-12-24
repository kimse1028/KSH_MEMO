using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace KshMahjong.Core.Screen;

// 캡처한 그림 한 장 (한 점에 4바이트: 파랑 초록 빨강 빈칸, Windows 가 주는 순서 그대로)
public sealed class Frame
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public Frame(int width, int height, byte[]? data = null)
    {
        Width = width;
        Height = height;
        Data = data ?? new byte[width * height * 4];
        if (Data.Length < width * height * 4) throw new ArgumentException("그림 크기와 바이트 수가 안 맞음");
    }

    // 그림 파일로 (8비트 RGB PNG). note = 그림 안에 같이 넣을 글 (v3.9.3: 그때 어떻게 읽고 있었는지. 그림으로는 안 보임)
    public byte[] Png(string? note = null)
    {
        var file = new MemoryStream();
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, Width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), Height);
        (head[8], head[9]) = (8, 2);
        Part("IHDR", head);
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + Width * 3];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int p = (y * Width + x) * 4;
                    (row[1 + x * 3], row[2 + x * 3], row[3 + x * 3]) = (Data[p + 2], Data[p + 1], Data[p]);
                }
                z.Write(row);
            }
        }
        // iTXt: 이름, 압축 안 함, 말·옮긴 이름은 비움, 글 (UTF-8)
        if (note != null) Part("iTXt", Encoding.ASCII.GetBytes("KSH Mahjong\0\0\0\0\0").Concat(Encoding.UTF8.GetBytes(note)).ToArray());
        Part("IDAT", packed.ToArray());
        Part("IEND", Array.Empty<byte>());
        return file.ToArray();

        void Part(string name, byte[] body)
        {
            var number = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, body.Length);
            file.Write(number);
            var all = Encoding.ASCII.GetBytes(name).Concat(body).ToArray();
            file.Write(all);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in all)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            file.Write(number);
        }
    }

    // 통째로 작게 (미리보기용). 1초에 여러 번 하니까 칸마다 평균만 냄
    public Frame Shrink(int width)
    {
        if (width >= Width) return this;
        int height = Math.Max(1, (int)((long)Height * width / Width));
        var small = new Frame(width, height);
        for (int y = 0, at = 0; y < height; y++)
        {
            int y0 = (int)((long)y * Height / height), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * Height / height));
            for (int x = 0; x < width; x++, at += 4)
            {
                int x0 = (int)((long)x * Width / width), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * Width / width));
                int blue = 0, green = 0, red = 0, n = (y1 - y0) * (x1 - x0);
                for (int j = y0; j < y1; j++)
                    for (int p = (j * Width + x0) * 4, end = (j * Width + x1) * 4; p < end; p += 4)
                    {
                        blue += Data[p]; green += Data[p + 1]; red += Data[p + 2];
                    }
                (small.Data[at], small.Data[at + 1], small.Data[at + 2], small.Data[at + 3]) = ((byte)(blue / n), (byte)(green / n), (byte)(red / n), 255);
            }
        }
        return small;
    }

    // 네모 칸을 똑바로 펴서 w x h 로 잘라냄 (한 점에 파랑 초록 빨강 셋, 0~255).
    // 칸이 결과보다 훨씬 크면 촘촘히 뽑아서 평균 (그냥 건너뛰면 가는 선이 사라짐)
    public void Cut(Quad quad, Fit fit, int w, int h, Span<float> into)
    {
        Pt a = fit.At(quad.A), b = fit.At(quad.B), c = fit.At(quad.C), d = fit.At(quad.D);
        // 단위 네모 -> 화면 네모 (원근)
        double dx1 = b.X - c.X, dx2 = d.X - c.X, sx = a.X - b.X + c.X - d.X;
        double dy1 = b.Y - c.Y, dy2 = d.Y - c.Y, sy = a.Y - b.Y + c.Y - d.Y;
        double det = dx1 * dy2 - dx2 * dy1;
        double g = det == 0 ? 0 : (sx * dy2 - dx2 * sy) / det, k = det == 0 ? 0 : (dx1 * sy - sx * dy1) / det;
        double m00 = b.X - a.X + g * b.X, m01 = d.X - a.X + k * d.X, m10 = b.Y - a.Y + g * b.Y, m11 = d.Y - a.Y + k * d.Y;

        static double Far(Pt p, Pt q) => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));
        int n = Math.Clamp((int)Math.Ceiling(Math.Max(Far(a, b) / w, Far(a, d) / h)), 1, 6);
        float share = 1f / (n * n);
        int at = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++, at += 3)
            {
                float blue = 0, green = 0, red = 0;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        double s = (x + (i + 0.5) / n) / w, t = (y + (j + 0.5) / n) / h, z = g * s + k * t + 1;
                        Sample((m00 * s + m01 * t + a.X) / z - 0.5, (m10 * s + m11 * t + a.Y) / z - 0.5, ref blue, ref green, ref red);
                    }
                into[at] = blue * share;
                into[at + 1] = green * share;
                into[at + 2] = red * share;
            }
    }

    private void Sample(double x, double y, ref float blue, ref float green, ref float red)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        float fx = (float)(x - x0), fy = (float)(y - y0);
        int p = (y0 * Width + x0) * 4, q = (y0 * Width + x1) * 4, r = (y1 * Width + x0) * 4, s = (y1 * Width + x1) * 4;
        float wp = (1 - fx) * (1 - fy), wq = fx * (1 - fy), wr = (1 - fx) * fy, ws = fx * fy;
        var v = Data;
        blue += v[p] * wp + v[q] * wq + v[r] * wr + v[s] * ws;
        green += v[p + 1] * wp + v[q + 1] * wq + v[r + 1] * wr + v[s + 1] * ws;
        red += v[p + 2] * wp + v[q + 2] * wq + v[r + 2] * wr + v[s + 2] * ws;
    }
}
