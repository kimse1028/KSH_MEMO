using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 훈수 자리 (v3.11). 작혼 같이 보기와 앱 안 대국이 같이 씀. 위에서부터 급한 순서:
//   지금 할 일(Head) -> 노릴 역(Strip) -> 선택 비교와 이유(Body) -> 아래 한 줄이나 단추(Foot)
//  - 자리는 늘 그대로고 내용만 바뀜 (눈이 찾아다니지 않게)
//  - 국 결과나 패 고치기처럼 통째로 다른 것을 볼 땐 Cover 로 덮음
//  원래(v3.10): 노릴 역이 맨 위, 추천은 그 밑 표의 한 줄. 두 화면이 같은 코드를 따로 갖고 있었음
public sealed class CoachSide : Grid
{
    private readonly Panel _body = new(), _foot = new() { VerticalAlignment = VerticalAlignment.Bottom }, _cover = new() { IsVisible = false };
    private (Game.Moment Moment, bool Mine, bool Link, bool Ready)? _compared;

    public Headline Head { get; } = new();
    public YakuStrip Strip { get; } = new() { Margin = new Thickness(0, 20, 0, 18) };

    public event Action<IReadOnlyList<int>>? Marked;        // 이유에 나온 패 (판에 테두리)

    public CoachSide()
    {
        RowDefinitions = new RowDefinitions("Auto,Auto,*");
        Children.Add(Head);
        Children.Add(Strip.At(1));
        Children.Add(_body.At(2));
        SetRowSpan(_cover, 3);
        Children.Add(_cover);
        Children.Add(_foot.At(2));
    }

    // 이유나 국 결과를 놓일 자리에 맞춤 (아래 한 줄이 있으면 그만큼 뺌)
    private void Fit(Panel where)
    {
        if (where.Children.FirstOrDefault() is not IFits inside) return;
        UpdateLayout();
        double foot = _foot.Children.Count > 0 ? _foot.Bounds.Height + 14 : 0;
        inside.Ready(new(where.Bounds.Width, where.Bounds.Height - foot));
    }

    // 선택 비교와 이유. 같은 자리면 다시 안 만듦 -> 눌러 둔 줄이 그대로
    //  picked: 이미 고른 뒤인지. look: 표 머리의 한마디를 누르면 할 일 (그때 판으로 돌아가기)
    public void Compare(Game.Moment m, bool picked, Action? look = null)
    {
        if (_compared == (m, picked, look != null, m.Ready)) return;
        _compared = (m, picked, look != null, m.Ready);
        var panel = new CoachPanel(m, picked ? Verdict(m, look) : Ui.Text("선택 비교", Ui.Sub, "SecondaryBrush", FontWeight.SemiBold), picked ? m.Act : null);
        panel.Marked += kinds => Marked?.Invoke(kinds);
        _body.Children.Clear();
        _body.Children.Add(panel);
        Fit(_body);
    }

    // 비교 표 말고 다른 것 (국 정리). null = 비움
    public void Show(Control? body)
    {
        _compared = null;
        _body.Children.Clear();
        if (body != null) _body.Children.Add(body);
    }

    // 맨 아래 한 줄이나 단추. 생기거나 없어지면 이유가 놓일 자리도 달라짐
    public void Below(Control? foot)
    {
        if (foot == null && _foot.Children.Count == 0) return;
        _foot.Children.Clear();
        if (foot != null) _foot.Children.Add(foot);
        Fit(Covered ? _cover : _body);
    }

    // 위 셋을 통째로 덮음. null = 도로 걷음
    public void Cover(Control? over)
    {
        _cover.Children.Clear();
        if (over != null) _cover.Children.Add(over);
        _cover.IsVisible = over != null;
        Head.IsVisible = Strip.IsVisible = _body.IsVisible = over == null;
        Fit(_cover);
    }

    public bool Covered => _cover.IsVisible;

    // 새 국: 앞 국 것을 다 비움
    public void Clear()
    {
        Cover(null);
        Head.Clear();
        Strip.Clear();
        Show(null);
        Below(null);
    }

    // 고른 것과 추천을 견준 한마디: "7만 버림 · 추천대로", "8통 버림 · 6삭이 나음"
    public static string Said(Game.Moment m) => CoachExplain.Did(m.Act) + " · " + (m.Mine == m.Advice!.Best ? "추천대로" : m.Good ? "거의 같음"
        : $"{Tiles.Particle(CoachExplain.Short(m.Advice.Best.Act), "이", "가")} 나음");       // 원래(v3.11): 뚜렷한 실수가 아니면 "조금 나음" -> 고수 89% 와 10% 도 그렇게 나와서 뺌. 얼마나인지는 표에

    // 그 한마디를 비교 표 머리에. look 이 있으면 눌러서 그 자리로 돌아감
    private static Control Verdict(Game.Moment m, Action? look)
    {
        var line = Ui.Row(8, KshUi.Icon(m.Good ? "\uE73E" : m.Miss ? "\uE711" : "\uE72A", 14, m.Good ? "DoneTextBrush" : m.Miss ? "HoldTextBrush" : "SecondaryBrush"),
            Ui.Text(Said(m), Ui.Sub, "TextBrush", FontWeight.SemiBold));
        // 긴 이름이 겹치면("적5만 리치 · 3만 리치가 나음") 자르지 않고 조금 줄임
        var fit = new Viewbox { Child = line, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        if (look == null) return fit;
        var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3), Margin = new Thickness(-8, -3), HorizontalAlignment = HorizontalAlignment.Left, Child = fit };
        ToolTip.SetTip(row, "누르면 그때 판으로 돌아가서 봄");
        return row.Clickable(look);
    }

    // ---------- 점검 모드 ----------
    public Panel BodyForTest => _body;
    public Panel FootForTest => _foot;
    public Panel CoverForTest => _cover;
    public CoachPanel? PanelForTest => _body.Children.FirstOrDefault() as CoachPanel;
}
