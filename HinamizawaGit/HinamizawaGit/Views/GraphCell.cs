using System.Windows;
using System.Windows.Media;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 커밋 목록 한 줄 왼쪽의 그래프 조각 (선 + 점). Core/Graph.cs 가 계산한 GraphRow 를 그대로 그림
//  - 선: 칸 사이를 오갈 때는 부드러운 곡선 (위/아래 끝에서 수직으로 들어오고 나감)
//  - 점: 칸 색으로 채운 원 + 바탕색 테두리. HEAD 는 강조 고리, 병합 커밋은 작게, 커밋 안 한 변경은 빈 원
public sealed class GraphCell : FrameworkElement
{
    public const double LaneWidth = 14;
    public const double LeftPad = 10;

    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(GraphRow), typeof(GraphCell), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsHeadProperty = DependencyProperty.Register(
        nameof(IsHead), typeof(bool), typeof(GraphCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsWorkingProperty = DependencyProperty.Register(
        nameof(IsWorking), typeof(bool), typeof(GraphCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMergeProperty = DependencyProperty.Register(
        nameof(IsMerge), typeof(bool), typeof(GraphCell), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public GraphRow? Row { get => (GraphRow?)GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public bool IsHead { get => (bool)GetValue(IsHeadProperty); set => SetValue(IsHeadProperty, value); }
    public bool IsWorking { get => (bool)GetValue(IsWorkingProperty); set => SetValue(IsWorkingProperty, value); }
    public bool IsMerge { get => (bool)GetValue(IsMergeProperty); set => SetValue(IsMergeProperty, value); }

    public static double X(int column) => LeftPad + column * LaneWidth + LaneWidth / 2;

    private static readonly Dictionary<Brush, Pen> Pens = new();
    private static Brush[]? _pensFor;

    private static Pen PenFor(Brush brush)
    {
        if (_pensFor != ThemeManager.LaneBrushes)
        {
            Pens.Clear();   // 테마가 바뀌면 붓이 새로 만들어짐
            _pensFor = ThemeManager.LaneBrushes;
        }
        if (!Pens.TryGetValue(brush, out var pen))
        {
            pen = new Pen(brush, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            Pens[brush] = pen;
        }
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var row = Row;
        if (row == null) return;
        double h = ActualHeight, mid = h / 2;
        int maxCol = (int)Math.Floor((ActualWidth - LeftPad) / LaneWidth) - 1;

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
    private static void Curve(DrawingContext dc, Pen pen, Point a, Point b)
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
            ctx.BeginFigure(a, false, false);
            ctx.BezierTo(new Point(a.X, a.Y + dy), new Point(b.X, b.Y - dy), b, true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
