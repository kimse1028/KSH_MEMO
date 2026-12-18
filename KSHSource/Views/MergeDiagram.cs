using Avalonia;
using Avalonia.Media;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 병합 방식 카드 오른쪽의 작은 그림: 병합하면 받는 브랜치 기록이 어떤 모양이 되는지
//  회색 = 받는 브랜치(develop 등)에 원래 있던 커밋, 강조색 = PR 커밋, 큰 점 + 테두리 = 새로 생기는 병합/스쿼시 커밋
//  흐린 점 = 기록에서 사라지는(다시 만들어지거나 합쳐지는) 원래 커밋
public sealed class MergeDiagram : Control
{
    public MergeKind Kind { get; }

    private const double Top = 13, Bottom = 31, R = 3.4, BigR = 4.6;

    public MergeDiagram(MergeKind kind)
    {
        Kind = kind;
        Width = 112;
        Height = 42;
        IsHitTestVisible = false;
        // 테마를 바꾸면 다시 그림 (시트가 닫히면 끊음)
        AttachedToVisualTree += (_, _) => ThemeManager.Changed += InvalidateVisual;
        DetachedFromVisualTree += (_, _) => ThemeManager.Changed -= InvalidateVisual;
    }

    public override void Render(DrawingContext dc)
    {
        IBrush Find(string key) => this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b ? b : Brushes.Gray;
        var main = Find("MutedBrush");
        var accent = Find("AccentBrush");
        var mainPen = new Pen(main, 1.6, lineCap: PenLineCap.Round);
        var accentPen = new Pen(accent, 1.6, lineCap: PenLineCap.Round);
        // 원래: accent.Clone() + Opacity 0.32
        IBrush ghost = accent is ISolidColorBrush sc ? new SolidColorBrush(sc.Color, 0.32) : accent;
        var ghostPen = new Pen(ghost, 1.4) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) };

        void Line(IPen pen, double x1, double y1, double x2, double y2) => dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        // 한 줄에서 다른 줄로 부드럽게 넘어가는 선
        void Bend(IPen pen, double x1, double y1, double x2, double y2)
        {
            var mid = (x1 + x2) / 2;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(x1, y1), false);
                c.CubicBezierTo(new Point(mid, y1), new Point(mid, y2), new Point(x2, y2));
                c.EndFigure(false);
            }
            dc.DrawGeometry(null, pen, g);
        }
        void Dot(IBrush b, double x, double y, double r = R) => dc.DrawEllipse(b, null, new Point(x, y), r, r);
        // 새로 생기는 커밋 (병합 커밋, 스쿼시 커밋): 큰 점 + 바깥 테두리
        void NewCommit(double x, double y)
        {
            dc.DrawEllipse(accent, null, new Point(x, y), BigR, BigR);
            dc.DrawEllipse(null, new Pen(accent, 1.1), new Point(x, y), BigR + 2.4, BigR + 2.4);
        }

        switch (Kind)
        {
            case MergeKind.FastForwardOnly:
            case MergeKind.FastForwardOrMerge:
                // 한 줄: 받는 브랜치 끝이 PR 커밋 끝으로 옮겨가기만 함
                Line(mainPen, 8, Top, 30, Top);
                Line(accentPen, 30, Top, 102, Top);
                Dot(main, 8, Top);
                Dot(main, 30, Top);
                Dot(accent, 54, Top);
                Dot(accent, 78, Top);
                Dot(accent, 102, Top);
                break;

            case MergeKind.Rebase:
                // 받는 브랜치 끝 뒤로 다시 붙임 (원래 커밋은 흐리게)
                Bend(ghostPen, 30, Top, 50, Bottom);
                Line(ghostPen, 50, Bottom, 70, Bottom);
                Dot(ghost, 50, Bottom);
                Dot(ghost, 70, Bottom);
                Line(mainPen, 8, Top, 54, Top);
                Line(accentPen, 54, Top, 102, Top);
                Dot(main, 8, Top);
                Dot(main, 30, Top);
                Dot(main, 54, Top);
                Dot(accent, 78, Top);
                Dot(accent, 102, Top);
                break;

            case MergeKind.RebaseMerge:
                // 받는 브랜치 끝에서 새로 갈라져 나와 병합 커밋으로 합쳐짐
                Line(mainPen, 8, Top, 102, Top);
                Bend(accentPen, 54, Top, 70, Bottom);
                Line(accentPen, 70, Bottom, 84, Bottom);
                Bend(accentPen, 84, Bottom, 102, Top);
                Dot(main, 8, Top);
                Dot(main, 30, Top);
                Dot(main, 54, Top);
                Dot(accent, 70, Bottom);
                Dot(accent, 84, Bottom);
                NewCommit(102, Top);
                break;

            case MergeKind.Squash:
            case MergeKind.SquashFastForwardOnly:
                // PR 커밋 여러 개가 새 커밋 하나로 합쳐짐 (원래 커밋은 흐리게)
                Bend(ghostPen, 30, Top, 46, Bottom);
                Line(ghostPen, 46, Bottom, 72, Bottom);
                Bend(ghostPen, 72, Bottom, 96, Top);
                Dot(ghost, 46, Bottom, 2.8);
                Dot(ghost, 59, Bottom, 2.8);
                Dot(ghost, 72, Bottom, 2.8);
                Line(mainPen, 8, Top, 54, Top);
                Line(accentPen, 54, Top, 96, Top);
                Dot(main, 8, Top);
                Dot(main, 30, Top);
                Dot(main, 54, Top);
                NewCommit(96, Top);
                break;

            default:
                // 병합 커밋: 갈라졌던 커밋이 그대로 남고 병합 커밋으로 합쳐짐
                Line(mainPen, 8, Top, 102, Top);
                Bend(accentPen, 30, Top, 50, Bottom);
                Line(accentPen, 50, Bottom, 74, Bottom);
                Bend(accentPen, 74, Bottom, 102, Top);
                Dot(main, 8, Top);
                Dot(main, 30, Top);
                Dot(main, 62, Top);
                Dot(accent, 50, Bottom);
                Dot(accent, 74, Bottom);
                NewCommit(102, Top);
                break;
        }
    }
}
