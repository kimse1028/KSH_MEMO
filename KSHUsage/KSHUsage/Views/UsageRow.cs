using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace KshUsage.Views;

// 한도 한 줄 (claude.ai 사용량 화면과 같은 구성을 위젯 크기로):
//   현재 세션                                17%
//   ━━━━━━░░░░░░░│░░░░░░░░░░░░░░░░░░░░░░░░░░░    <- 채운 막대 = 쓴 양, 세로 눈금 = 창이 지난 만큼
//   오후 6:40 초기화 · 3시간 44분 남음
// 막대 색: 보통 = 캐릭터 강조색, 75% 부터 노랑, 90% 부터 빨강 (KSH 상태 색과 같은 뜻)
public sealed class UsageRow : Grid
{
    private readonly TextBlock _label = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _percent = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _sub = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ColumnDefinition _used = new();
    private readonly ColumnDefinition _left = new();
    private readonly ColumnDefinition _passed = new();
    private readonly ColumnDefinition _toGo = new();
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(3) };
    private readonly Rectangle _tick = new() { Width = 2, Height = 12, RadiusX = 1, RadiusY = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-1, 0, 0, 0), Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center };

    public UsageLimit? Limit { get; private set; }
    public UsageLevel Level { get; private set; }
    public string PercentText => _percent.Text;
    public string SubText => _sub.Text;

    public UsageRow()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Background = Brushes.Transparent;   // 줄 어디에 올려도 풍선 도움말
        ToolTipService.SetInitialShowDelay(this, 350);

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        top.Children.Add(_label);
        Grid.SetColumn(_percent, 1);
        top.Children.Add(_percent);
        Children.Add(top);

        // 막대 (높이 6) + 눈금 (높이 12, 막대 위아래로 조금 나옴)
        var bar = new Grid { Height = 12, Margin = new Thickness(0, 5, 0, 4) };
        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        track.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        bar.Children.Add(track);
        var fillGrid = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        fillGrid.ColumnDefinitions.Add(_used);
        fillGrid.ColumnDefinitions.Add(_left);
        fillGrid.Children.Add(_fill);
        bar.Children.Add(fillGrid);
        var tickGrid = new Grid();
        tickGrid.ColumnDefinitions.Add(_passed);
        tickGrid.ColumnDefinitions.Add(_toGo);
        Grid.SetColumn(_tick, 1);
        _tick.SetResourceReference(Shape.FillProperty, "TextBrush");
        tickGrid.Children.Add(_tick);
        bar.Children.Add(tickGrid);
        Grid.SetRow(bar, 1);
        Children.Add(bar);

        _sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetRow(_sub, 2);
        Children.Add(_sub);
    }

    public void Show(UsageLimit limit, DateTimeOffset now)
    {
        Limit = limit;
        _label.Text = limit.Label;
        _percent.Text = KoreanFormat.Percent(limit.Percent);
        SetBar(limit.Percent);

        var elapsed = UsageMath.Elapsed(limit, now);
        _tick.Visibility = elapsed is null ? Visibility.Collapsed : Visibility.Visible;
        _passed.Width = new GridLength(elapsed ?? 0, GridUnitType.Star);
        _toGo.Width = new GridLength(1 - (elapsed ?? 0), GridUnitType.Star);

        if (limit.ResetsAt is { } reset)
            _sub.Text = $"{KoreanFormat.When(reset, now)} 초기화 · {KoreanFormat.Span(reset - now)} 남음";
        else
            _sub.Text = limit.Kind == LimitKind.Session ? KshVoice.Say("usage.row.notStarted") : KshVoice.Say("usage.row.noReset");   // 원래: "아직 시작 안 함" : "초기화 시각 모름"

        // 풍선 도움말: 얼마나 지났는지 + 지금 속도면 초기화 때 몇 %
        var lines = new List<string>();
        if (limit.Kind == LimitKind.Model) lines.Add($"{limit.Label} 주간 한도");
        if (elapsed is double e)
            lines.Add($"{(limit.Kind == LimitKind.Session ? "5시간" : "7일")} 중 {KoreanFormat.Span(limit.Window * e)} 지남 (눈금)");
        if (UsageMath.Projected(limit, now) is double p)
            lines.Add($"지금 속도면 초기화 때 약 {Math.Round(Math.Min(p, 999)):0}%");
        ToolTip = lines.Count > 0 ? string.Join("\n", lines) : null;
    }

    // 추가 사용량 (월 한도): 막대 = 쓴 금액 / 한도, 오른쪽 = 쓴 금액
    public void ShowExtra(ExtraUsage extra)
    {
        Limit = null;
        _label.Text = "추가 사용량";
        double percent = extra.Percent ?? 0;
        SetBar(percent);
        _tick.Visibility = Visibility.Collapsed;
        _percent.Text = KoreanFormat.Percent(percent);
        _sub.Text = extra.UsedMinor is long used && extra.LimitMinor is long limit
            ? $"{KoreanFormat.Money(used, extra.Currency)} / {KoreanFormat.Money(limit, extra.Currency)} · 이번 달"
            : KshVoice.Say("usage.row.extra");   // 원래: "이번 달 한도 안에서 더 씀"
        ToolTip = "주간 한도를 넘으면 정해 둔 월 금액 안에서 더 쓰는 것";
    }

    private void SetBar(double percent)
    {
        double p = Math.Clamp(percent, 0, 100);
        // 0% 여도 끝이 둥근 점 하나는 안 보이게, 아주 조금이라도 쓰면 최소 폭 (보이게)
        _used.Width = new GridLength(p <= 0 ? 0 : Math.Max(p, 1.5), GridUnitType.Star);
        _left.Width = new GridLength(100 - Math.Min(100, p <= 0 ? 0 : Math.Max(p, 1.5)), GridUnitType.Star);
        Level = UsageMath.Level(percent);
        var (fill, text) = Level switch
        {
            UsageLevel.Danger => ("HoldBrush", "HoldTextBrush"),
            UsageLevel.Warn => ("ProgressBrush", "ProgressTextBrush"),
            _ => ("UsageBarBrush", "TextBrush"),   // 원래 AccentBrush (다크에서 주의 노랑과 같은 색이라 바꿈)
        };
        _fill.SetResourceReference(Border.BackgroundProperty, fill);
        _percent.SetResourceReference(TextBlock.ForegroundProperty, text);
    }
}
