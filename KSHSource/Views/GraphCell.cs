using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 커밋 목록 한 줄 왼쪽의 그래프 조각 (선 + 점). Core/Graph.cs 가 계산한 GraphRow 를 그대로 그림
//  - 선: 칸 사이를 오갈 때는 부드러운 곡선 (위/아래 끝에서 수직으로 들어오고 나감)
//  - 점: 칸 색으로 채운 원 + 바탕색 테두리. HEAD 는 강조 고리, 병합 커밋은 작게, 커밋 안 한 변경은 빈 원
public sealed class GraphCell : Control
{
    public const double LaneWidth = 14;
    public const double LeftPad = 10;

    // 원래(WPF): DependencyProperty + FrameworkPropertyMetadataOptions.AffectsRender
    public static readonly StyledProperty<GraphRow?> RowProperty = AvaloniaProperty.Register<GraphCell, GraphRow?>(nameof(Row));
    public static readonly StyledProperty<bool> IsHeadProperty = AvaloniaProperty.Register<GraphCell, bool>(nameof(IsHead));
    public static readonly StyledProperty<bool> IsWorkingProperty = AvaloniaProperty.Register<GraphCell, bool>(nameof(IsWorking));
    public static readonly StyledProperty<bool> IsMergeProperty = AvaloniaProperty.Register<GraphCell, bool>(nameof(IsMerge));

    static GraphCell() => AffectsRender<GraphCell>(RowProperty, IsHeadProperty, IsWorkingProperty, IsMergeProperty);

    public GraphRow? Row { get => GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public bool IsHead { get => GetValue(IsHeadProperty); set => SetValue(IsHeadProperty, value); }
    public bool IsWorking { get => GetValue(IsWorkingProperty); set => SetValue(IsWorkingProperty, value); }
    public bool IsMerge { get => GetValue(IsMergeProperty); set => SetValue(IsMergeProperty, value); }

    public static double X(int column) => LeftPad + column * LaneWidth + LaneWidth / 2;

    private static readonly Dictionary<IBrush, IPen> Pens = new();
    private static IBrush[]? _pensFor;

    private static IPen PenFor(IBrush brush)
    {
        if (_pensFor != ThemeManager.LaneBrushes)
        {
            Pens.Clear();   // 테마가 바뀌면 붓이 새로 만들어짐
            _pensFor = ThemeManager.LaneBrushes;
        }
        if (!Pens.TryGetValue(brush, out var pen))
        {
            pen = new ImmutablePen((IImmutableBrush)brush, 1.6, lineCap: PenLineCap.Round);
            Pens[brush] = pen;
        }
        return pen;
    }

    public override void Render(DrawingContext dc)
    {
        var row = Row;
        if (row == null) return;
        double h = Bounds.Height, mid = h / 2;
        int maxCol = (int)Math.Floor((Bounds.Width - LeftPad) / LaneWidth) - 1;

        foreach (var e in row.Edges)
        {
            if (e.From > maxCol + 1 || e.To > maxCol + 1) continue;   // 너무 오른쪽 칸은 잘라냄
            var pen = PenFor(ThemeManager.Lane(e.Color));
            double x1 = X(e.From), x2 = X(e.To);
            switch (e.Part)
            {
                case EdgePart.Pass:
                    dc.DrawLine(pen, new Point(x1, 0), new Point(x1, h));
                    break;
                case EdgePart.Top:
                    Curve(dc, pen, new Point(x1, 0), new Point(x2, mid));
                    break;
                case EdgePart.Bottom:
                    Curve(dc, pen, new Point(x1, mid), new Point(x2, h));
                    break;
            }
        }

        var center = new Point(X(row.Column), mid);
        var color = ThemeManager.Lane(row.Color);
        var ring = new Pen(ThemeManager.NodeRingBrush, 2);
        if (IsWorking)
        {
            var dashed = new Pen(color, 1.6) { DashStyle = new DashStyle(new double[] { 1.6, 1.4 }, 0) };
            dc.DrawEllipse(ThemeManager.NodeRingBrush, dashed, center, 4.6, 4.6);
            return;
        }
        if (IsHead)
        {
            dc.DrawEllipse(ThemeManager.NodeRingBrush, new Pen(color, 2), center, 6.2, 6.2);
            dc.DrawEllipse(color, null, center, 3.4, 3.4);
            return;
        }
        double r = IsMerge ? 3.6 : 4.4;
        dc.DrawEllipse(color, ring, center, r, r);
    }

    // 위아래 끝에서 수직으로 붙는 S 곡선
    private static void Curve(DrawingContext dc, IPen pen, Point a, Point b)
    {
        if (Math.Abs(a.X - b.X) < 0.5)
        {
            dc.DrawLine(pen, a, b);
            return;
        }
        double dy = (b.Y - a.Y) * 0.65;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(a, false);
            ctx.CubicBezierTo(new Point(a.X, a.Y + dy), new Point(b.X, b.Y - dy), b);
            ctx.EndFigure(false);
        }
        dc.DrawGeometry(null, pen, geo);
    }
}
