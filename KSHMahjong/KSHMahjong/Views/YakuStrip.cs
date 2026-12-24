using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshMahjong.Views;

// 노릴 역: 이대로 가면 어떤 역으로 나게 되는지 넷까지. 이름 · 났을 때 붙어 있을 확률 · 그만큼 찬 가는 줄
//  - 추천 바로 밑 한자리에 계속 있음 (원래 v3.10: 맨 위). 패가 바뀌면 숫자와 줄만 바뀌고, 자리는 뚜렷이 앞설 때만 바뀜
//  - 진한 것 = 지금 노릴 역 (Outlook.Aims)
//  - 원래(v3.10): 이름 14.5, 확률 12.5, 줄 3
//  - 이름이 길어도("삼색동순 100%") 확률과 안 붙게, 칸이 모자랄 때만 이름을 조금 줄임
public sealed class YakuStrip : Grid
{
    public const int Slots = 4;
    private const double Least = 0.04, Swap = 0.06;         // 이보다 드물면 안 보여 줌 / 이만큼 앞서야 자리를 바꿈

    private sealed class Slot
    {
        public required Panel Panel;
        public required TextBlock Name, Rate;
        public required Border Track, Bar;
        public double Value;
    }

    private readonly Slot[] _slots = new Slot[Slots];
    private readonly TextBlock _none = Ui.Text("", Ui.Body, "SecondaryBrush");
    private List<string> _order = new();

    public Outlook Shown { get; private set; } = Outlook.None;

    public YakuStrip()
    {
        ColumnDefinitions = new ColumnDefinitions("56,*,*,*,*");
        ColumnSpacing = 14;
        Height = 40;
        var title = Ui.Text("노릴 역", Ui.Sub, "SecondaryBrush", FontWeight.SemiBold, new Thickness(0, 3, 0, 0));
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.VerticalAlignment = VerticalAlignment.Top;
        ToolTip.SetTip(title, "이대로 가서 났을 때 그 역이 붙어 있을 확률. 여러 역이 같이 붙기도 함");
        Children.Add(title);
        for (int i = 0; i < Slots; i++)
        {
            var name = Ui.Text("", 18);
            var fit = new Viewbox { Child = name, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            var rate = Ui.Text("", Ui.Sub, "SecondaryBrush", margin: new Thickness(7, 0, 0, 1));
            rate.VerticalAlignment = VerticalAlignment.Bottom;
            var bar = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Transitions = new Transitions { new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(220) } };
            var track = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Bottom, Child = bar };
            track.Res(Border.BackgroundProperty, "HoverBrush");
            SetColumnSpan(track, 2);
            var cell = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,*"), IsVisible = false, Children = { fit, rate.At(0, 1), track.At(1) } };
            var slot = new Slot { Name = name, Rate = rate, Track = track, Bar = bar, Panel = cell };
            track.SizeChanged += (_, _) => bar.Width = slot.Value * track.Bounds.Width;
            _slots[i] = slot;
            Children.Add(slot.Panel.At(0, i + 1));
        }
        _none.VerticalAlignment = VerticalAlignment.Top;
        _none.IsVisible = false;
        SetColumnSpan(_none, Slots);
        Children.Add(_none.At(0, 1));
    }

    // 새 국: 자리 순서부터 다시
    public void Clear()
    {
        _order.Clear();
        Shown = Outlook.None;
        foreach (var s in _slots) s.Panel.IsVisible = false;
        _none.IsVisible = false;
    }

    public void Show(Outlook now)
    {
        if (now == Outlook.None) { Clear(); return; }       // 아직 안 셈
        Shown = now;
        var pick = Arrange(now);
        var aims = now.Aims;
        _none.IsVisible = pick.Count == 0;
        _none.Text = "날 확률이 거의 없음. 지금은 안 쏘이는 게 먼저";
        for (int i = 0; i < Slots; i++)
        {
            var s = _slots[i];
            s.Panel.IsVisible = i < pick.Count;
            s.Value = i < pick.Count ? pick[i].Rate : 0;
            s.Bar.Width = s.Value * s.Track.Bounds.Width;
            if (i >= pick.Count) continue;
            bool aim = aims.Contains(pick[i].Name);
            s.Name.Text = pick[i].Name;
            s.Name.Res(TextBlock.ForegroundProperty, aim ? "TextBrush" : "SecondaryBrush");
            s.Name.FontWeight = aim ? FontWeight.Bold : FontWeight.Normal;
            s.Rate.Text = now.Fixed.Contains(pick[i].Name) ? "확정" : $"{pick[i].Rate * 100:0}%";
            s.Rate.Res(TextBlock.ForegroundProperty, aim ? "TextBrush" : "SecondaryBrush");
            s.Rate.FontWeight = aim ? FontWeight.SemiBold : FontWeight.Normal;
            s.Bar.Res(Border.BackgroundProperty, aim ? "AccentBrush" : "WaitingBrush");
        }
    }

    // 많은 순이되, 앞에 있던 순서를 되도록 지킴
    private List<YakuOdds> Arrange(Outlook now)
    {
        if (!now.Clear) { _order.Clear(); return new(); }
        var fresh = now.Yaku.Where(y => y.Rate >= Least).ToList();
        var line = _order.Where(n => fresh.Any(y => y.Name == n)).Select(n => fresh.First(y => y.Name == n)).ToList();
        foreach (var y in fresh.Where(y => line.All(x => x.Name != y.Name)))
        {
            int at = line.FindIndex(x => x.Rate < y.Rate);
            line.Insert(at < 0 ? line.Count : at, y);
        }
        for (bool again = true; again;)
        {
            again = false;
            for (int i = 0; i + 1 < line.Count; i++)
                if (line[i + 1].Rate > line[i].Rate + Swap) { (line[i], line[i + 1]) = (line[i + 1], line[i]); again = true; }
        }
        line = line.Take(Slots).ToList();
        _order = line.Select(y => y.Name).ToList();
        return line;
    }
}
