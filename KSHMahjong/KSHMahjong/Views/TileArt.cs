using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;

namespace KshMahjong.Views;

// 마작패 그리기: 상아색 판(둥근 네모 + 아래로 보이는 옆면)은 직접 그리고, 무늬만 그림 파일 (Assets/Tiles, CC0)
public static class TileArt
{
    public const double Ratio = 4 / 3.0;                     // 높이 / 너비
    private static readonly Bitmap?[] Glyphs = new Bitmap?[Tiles.Ids];

    private static readonly IBrush LightFace = Solid("#FFFEFA"), DarkFace = Solid("#EAE3D4");
    private static readonly IBrush LightDora = Solid("#FFF1C9"), DarkDora = Solid("#F3DDA0");
    private static readonly IImmutableBrush WhiteFrame = new ImmutableSolidColorBrush(Color.Parse("#2B45A5"));
    private static readonly IBrush Unknown = Solid("#9A9284");
    private static readonly IBrush Shade = new ImmutableSolidColorBrush(Color.FromArgb(0x1E, 0x2A, 0x20, 0x10));
    private static readonly IPen Edge = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0x26, 0, 0, 0)), 0.8);

    private static IBrush Solid(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));

    public static Bitmap Glyph(int id)
    {
        if (Glyphs[id] is { } ready) return ready;
        using var stream = AssetLoader.Open(new Uri($"avares://{typeof(TileArt).Assembly.GetName().Name}/Assets/Tiles/{id}.png"));
        return Glyphs[id] = new Bitmap(stream);
    }

    // at: 옆면까지 넣은 패 전체 자리. shaded = 쯔모기리(뽑자마자 버린 패)처럼 살짝 어둡게
    // id -1 = 놓여 있는데 못 읽은 패 (작혼 화면 읽기): 빈 앞면에 물음표
    public static void Draw(DrawingContext dc, Rect at, int id, bool dora = false, bool shaded = false)
    {
        bool dark = Services.ThemeManager.IsDark;
        double r = at.Width * 0.13, depth = Math.Max(1.6, at.Height * 0.052);
        // 옆면 = 테마 색 (작혼에서 패 뒷면 색을 고르는 것처럼)
        dc.DrawRectangle(KshUi.Brush("AccentLineBrush"), null, new RoundedRect(at, r));
        var face = at.WithHeight(at.Height - depth);
        dc.DrawRectangle(dora ? dark ? DarkDora : LightDora : dark ? DarkFace : LightFace, Edge, new RoundedRect(face, r));
        double w = face.Width * 0.76, h = w * Ratio;
        if (h > face.Height * 0.84) { h = face.Height * 0.84; w = h / Ratio; }
        var inner = new Rect(face.X + (face.Width - w) / 2, face.Y + (face.Height - h) / 2, w, h);
        // 백: 무늬가 없는 패라 아무것도 안 그려진 것처럼 보였음 -> 파란 테두리 (예전: 그림 파일 그대로 = 빈 패)
        if (id == Tiles.White) dc.DrawRectangle(null, new ImmutablePen(WhiteFrame, Math.Max(1, at.Width * 0.055)), new RoundedRect(inner.Deflate(new Thickness(w * 0.06, h * 0.05)), r * 0.7));
        else if (id < 0)
        {
            var text = new FormattedText("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), face.Width * 0.6, Unknown);
            dc.DrawText(text, new Point(face.X + (face.Width - text.Width) / 2, face.Y + (face.Height - text.Height) / 2));
        }
        else dc.DrawImage(Glyph(id), inner);
        if (shaded) dc.DrawRectangle(Shade, null, new RoundedRect(at, r));
    }

    // 엎어 놓은 패 (안깡 양 끝)
    public static void DrawBack(DrawingContext dc, Rect at)
    {
        double r = at.Width * 0.13, depth = Math.Max(1.6, at.Height * 0.052);
        dc.DrawRectangle(Services.ThemeManager.IsDark ? DarkFace : LightFace, null, new RoundedRect(at, r));
        dc.DrawRectangle(KshUi.Brush("AccentLineBrush"), Edge, new RoundedRect(at.WithHeight(at.Height - depth), r));
    }

    // 눕힌 패: 왼쪽으로 90도. at = 눕힌 뒤 자리 (너비가 더 김)
    public static void DrawTurned(DrawingContext dc, Rect at, int id, bool dora = false, bool shaded = false)
    {
        using (dc.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(at.X, at.Bottom)))
            Draw(dc, new Rect(0, 0, at.Height, at.Width), id, dora, shaded);
    }
}

// 패 한 장 (설명, 정답 비교, 카드 그림)
public sealed class TileView : Control
{
    private readonly int _id;
    private readonly bool _dora;

    public TileView(int id, double width, bool dora = false)
    {
        _id = id;
        _dora = dora;
        Width = width;
        Height = Math.Round(width * TileArt.Ratio);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        ToolTip.SetTip(this, Tiles.Name(id));
        AttachedToVisualTree += (_, _) => Services.ThemeManager.Changed += InvalidateVisual;
        DetachedFromVisualTree += (_, _) => Services.ThemeManager.Changed -= InvalidateVisual;
    }

    public override void Render(DrawingContext dc) => TileArt.Draw(dc, new Rect(Bounds.Size), _id, _dora);
}

// 버림패 (한 줄에 6장, 세 줄. 리치 선언패는 눕힘). 자기 쪽에서 본 모양으로 그리고, 돌리는 건 TableView 가 함
public sealed class RiverView : Control
{
    private const double Gap = 1;
    private readonly double _w, _h;
    private IReadOnlyList<RiverTile> _tiles = Array.Empty<RiverTile>();
    private HashSet<int> _marked = new();
    private Func<int, bool> _dora = _ => false;
    private bool _last;                       // 마지막 패가 지금 막 버린 패인지 (대국)

    public RiverView(double tileWidth)
    {
        _w = tileWidth;
        _h = Math.Round(tileWidth * TileArt.Ratio);
        Width = 6 * _w + 5 * Gap + (_h - _w);     // 눕힌 패 한 장 자리까지
        Height = 3 * _h + 2 * Gap;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        AttachedToVisualTree += (_, _) => Services.ThemeManager.Changed += InvalidateVisual;
        DetachedFromVisualTree += (_, _) => Services.ThemeManager.Changed -= InvalidateVisual;
    }

    // 누가 울어 간 패는 뺌. 그게 리치 선언패였으면 그다음 패를 눕힘 (진짜 마작 규칙)
    public void Set(IReadOnlyList<RiverTile> tiles, Func<int, bool> dora, bool last = false)
    {
        var shown = new List<RiverTile>(tiles.Count);
        bool turn = false;
        foreach (var t in tiles)
        {
            if (t.Called) { turn |= t.Riichi; continue; }
            shown.Add(turn ? t with { Riichi = true } : t);
            turn = false;
        }
        _tiles = shown;
        _last = last && tiles.Count > 0 && !tiles[^1].Called;
        _dora = dora;
        _marked = new();
        InvalidateVisual();
    }

    // 정답의 근거가 된 패에 테두리
    public void Mark(IEnumerable<int> kinds)
    {
        _marked = kinds.ToHashSet();
        InvalidateVisual();
    }

    // 놓인 순서대로 패 자리
    private IEnumerable<(int Index, Rect At)> Places()
    {
        double x = 0;
        for (int i = 0; i < _tiles.Count; i++)
        {
            int row = Math.Min(i / 6, 2);
            if (i % 6 == 0 && i / 6 <= 2) x = 0;
            double top = row * (_h + Gap);
            // 눕힌 패: 왼쪽으로 90도 돌려서 줄 바닥에 맞춤
            var at = _tiles[i].Riichi ? new Rect(x, top + _h - _w, _h, _w) : new Rect(x, top, _w, _h);
            yield return (i, at);
            x += at.Width + Gap;
        }
    }

    // 누른 자리의 패 (울려 나간 패는 빼고 몇 번째인지). 없으면 -1
    public int IndexAt(Point p) => Places().Where(t => t.At.Contains(p)).Select(t => t.Index).DefaultIfEmpty(-1).First();
    public Rect PlaceForTest(int index) => Places().First(t => t.Index == index).At;

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));         // 빈 곳도 누름을 받게
        foreach (var (i, at) in Places())
        {
            var t = _tiles[i];
            if (t.Riichi) TileArt.DrawTurned(dc, at, t.Tile, _dora(t.Tile), t.Drawn);
            else TileArt.Draw(dc, at, t.Tile, _dora(t.Tile), t.Drawn);
            if (_marked.Contains(Tiles.Kind(t.Tile)) || _last && i == _tiles.Count - 1)
                dc.DrawRectangle(null, new Pen(KshUi.Brush("AccentBrush"), 2.4), new RoundedRect(at.Inflate(-0.4), _w * 0.13));
        }
    }
}
