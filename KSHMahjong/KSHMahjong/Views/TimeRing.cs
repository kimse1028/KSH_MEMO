using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace KshMahjong.Views;

// 남은 시간 고리 (12시 방향부터 줄어듦). 3초 아래면 빨강
public sealed class TimeRing : Control
{
    private double _part = 1;
    private bool _hurry;

    public TimeRing(double size) => Width = Height = size;

    public void Set(double part, bool hurry)
    {
        _part = Math.Clamp(part, 0, 1);
        _hurry = hurry;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        const double thick = 5;
        double r = (Bounds.Width - thick) / 2;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        dc.DrawEllipse(null, new Pen(KshUi.Brush("PressedBrush"), thick), c, r, r);
        if (_part <= 0.002) return;
        var pen = new Pen(KshUi.Brush(_hurry ? "HoldBrush" : "AccentBrush"), thick, lineCap: PenLineCap.Round);
        if (_part >= 0.998) { dc.DrawEllipse(null, pen, c, r, r); return; }
        double a = _part * Math.PI * 2;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), isFilled: false);
            g.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise);
            g.EndFigure(isClosed: false);
        }
        dc.DrawGeometry(null, pen, arc);
    }
}
