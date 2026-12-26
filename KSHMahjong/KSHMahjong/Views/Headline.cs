using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 맨 위 제일 큰 자리 (v3.11): 지금 무엇을 하면 되는지만. 떨어져서 힐끗 봐도 읽히게
//  - 내 차례: 버릴 패 그림 + 이름 + 고수가 고를 확률. 화료·쏘임은 셈이 끝나는 대로 그 옆에 (v3.12)
//  - 상대 차례: 내 손이 텐파이까지 몇 장인지, 어떤 패를 기다리는지. 왼쪽 큰 그림이 없음 = 지금 할 일이 없음
//  - 높이가 늘 같아서 아래 있는 것들이 안 움직임
//  원래(v3.10): 추천이 비교 표의 한 줄(글자 20, 숫자 16)이었고, 상대 차례에도 지난 추천이 그대로 남아 지금 할 일처럼 보였음
public sealed class Headline : Grid
{
    public const double Tall = 120;
    private const double Tile = 88;

    private readonly Panel _picture = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 22, 0) };
    private readonly StackPanel _text = new() { VerticalAlignment = VerticalAlignment.Top };
    private string _shown = "";
    private StackPanel? _stats;                             // 추천 밑 숫자 줄. 자식이 하나 = 아직 고수 확률만

    public Headline()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        Height = Tall;
        Children.Add(_picture);
        Children.Add(_text.At(0, 1));
    }

    // 추천. where = 위에 작게 적는 자리 ("내 차례 · 4순")
    public void Advise(Game.Moment m, string where, string brush = "AccentBrush")
    {
        var best = m.Advice!.Best;
        bool fresh = Fresh($"advise {where} {best.Act} {best.Pick:F4}");
        if (fresh)
        {
            Picture(PictureOf(best.Act, m));
            _stats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
            // 고를 게 하나뿐이면(리치한 뒤) 확률이 뜻이 없음
            if (m.Advice.Choices.Count > 1) _stats.Children.Add(Stat("고수", Expert(best), ExpertTip));
            // 리치할 수 있는 자리면 하는지 마는지부터 (v3.13). 하는 것과 마는 것이 색으로도 갈려서 앞 글자를 다 안 읽어도 됨
            Lines(where, brush, CoachExplain.Name(best.Act, m.Ask), Ui.Hero, _stats, lead: CoachExplain.Lead(best.Act, m.Ask), leadBrush: best.Act.Kind == ActKind.Riichi ? "AccentBrush" : "SecondaryBrush");
        }
        // 나머지 숫자는 1초쯤 뒤에 옆에 붙음. 추천은 이미 떠 있으므로 다시 안 그림 (원래 v3.11: 다 셀 때까지 추천도 안 나왔음)
        if (best.Runs == 0 || _stats!.Children.Count > 1) return;
        var more = Stats(best);
        if (!fresh) Tween.Run(this, more, "show", 140, Tween.EaseOut, t => more.Opacity = t);
        _stats.Children.Add(more);
    }

    public const string ExpertTip = "고수라면 이 자리에서 이걸 고를 확률. 마작 상위권 750명이 둔 138만 판으로 배운 AI 가 어림함";

    // 1% 도 안 되면 "<1%". 다른 것도 할 수 있는 자리라 100% 라고는 안 함
    public static string Expert(Choice c) => c.Pick < 0.005 ? "<1%" : $"{Math.Min(99, Math.Round(c.Pick * 100)):0}%";

    // 아직 안 정해짐: 셈하는 중이거나 먼저 혼자 고르는 중. 물음이 답과 같은 자리·같은 크기라서 바뀔 때 눈이 안 튐
    public void Question(string where, string question, string note)
    {
        if (!Fresh($"ask {where} {question} {note}")) return;
        Picture(Slot(null));
        Lines(where, "AccentBrush", question, Ui.Hero, Ui.Text(note, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)), "SecondaryBrush");
    }

    // 상대 차례: 내 손이 어디까지 왔는지
    public void Rest(GameView v)
    {
        if (v.Hand.Count % 3 != 1) return;                  // 내 차례 바로 뒤 한 순간. 다음 판에서 그림
        var (shanten, kinds, tiles) = CoachExplain.Standing(v);
        if (!Fresh($"rest {shanten} {tiles} {string.Join(',', kinds)}")) return;
        Picture(null);
        string title = shanten < 0 ? "이대로는 역이 없음" : shanten > 0 ? $"텐파이까지 {shanten}장" : v.Riichi[0] ? "리치 중" : "텐파이";
        Control under;
        if (shanten < 0) under = Ui.Text("남은 패로 만들 수 있는 역이 없음. 쏘이지 않는 게 먼저", Ui.Body, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0));
        else
        {
            string count = shanten > 0 ? $"받는 패 {tiles}장" : tiles > 0 ? $"대기 {tiles}장" : "기다리는 패가 이미 다 나옴";
            var row = Ui.Row(3, Ui.Text(count, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 0, 9, 0)));
            // 많으면 하나하나 안 읽히므로 몇 장인지만
            if (kinds.Count <= Room) foreach (int k in kinds) row.Children.Add(new TileView(k, 27) { VerticalAlignment = VerticalAlignment.Center });
            row.Height = 38;
            row.Margin = new Thickness(0, 6, 0, 0);
            under = row;
        }
        Lines("상대 차례", "SecondaryBrush", title, Ui.Title, under);
    }

    // 할 일이 아니라 결과를 말할 때: 국 정리, 고른 뒤 한마디
    public void Say(string where, string title, string note = "", string brush = "SecondaryBrush")
    {
        if (!Fresh($"say {where} {title} {note}")) return;
        Picture(null);
        Lines(where, brush, title, Ui.Large, Ui.Text(note, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
    }

    private const int Room = 11;

    public void Clear()
    {
        _shown = "";
        _picture.Children.Clear();
        _text.Children.Clear();
    }

    // 같은 것을 다시 그리지 않음 (판은 1초에 세 번 읽힘). 바뀌면 살짝 밝아지며 나옴
    private bool Fresh(string what)
    {
        if (what == _shown) return false;
        _shown = what;
        Tween.Run(this, this, "show", 140, Tween.EaseOut, t => Opacity = 0.2 + 0.8 * t);
        return true;
    }

    private void Picture(Control? picture)
    {
        _picture.Children.Clear();
        _picture.IsVisible = picture != null;
        if (picture != null) _picture.Children.Add(picture);
    }

    // lead: title 의 앞부분 가운데 다른 색으로 적을 것
    private void Lines(string where, string whereBrush, string title, double size, Control under, string titleBrush = "TextBrush", string lead = "", string leadBrush = "TextBrush")
    {
        _text.Children.Clear();
        _text.Children.Add(Ui.Text(where, Ui.Sub, whereBrush, FontWeight.SemiBold));
        var weight = size >= Ui.Large ? FontWeight.Bold : FontWeight.SemiBold;
        var name = lead == "" ? Ui.Text(title, size, titleBrush, weight) : Ui.Runs((lead, size, leadBrush, weight), (title[lead.Length..], size, titleBrush, weight));
        // 긴 이름("리치하지 말고 적5만 버리기")이 좁은 칸에서 잘리지 않게 그때만 줄임
        _text.Children.Add(new Viewbox { Child = name, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-1, size == Ui.Hero ? 0 : 3, 0, 0) });
        _text.Children.Add(under);
    }

    private static TextBlock Stat(string label, string value, string tip)
    {
        var t = Ui.Runs((label + "  ", Ui.Sub, "SecondaryBrush", FontWeight.Normal), (value, Ui.Title, "TextBrush", FontWeight.SemiBold));
        ToolTip.SetTip(t, tip);
        return t;
    }

    // 화료 19%   쏘임 14%.  원래(v3.11): 났을 때 점수까지 셋. 고수 확률이 앞에 들어와서, 그건 바로 아래 비교 표에만 둠
    private static Control Stats(Choice c)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        row.Children.Add(Stat("화료", HandRow.Percent(c.WinRate), "이 국에서 내가 날 확률"));
        row.Children.Add(Stat("쏘임", HandRow.Percent(c.DealInRate), "이 국이 끝날 때까지 내가 쏘일 확률"));
        return row;
    }

    // 추천을 그림으로: 버릴 패 / 리치봉 + 버릴 패 / 울어서 생길 몸통 / 날 패 / 넘기기 = 화살표
    private static Control PictureOf(Act a, Game.Moment m)
    {
        var v = m.View;
        bool Dora(int id) => v.DoraCount(id) > 0;
        switch (a.Kind)
        {
            case ActKind.Pass or ActKind.NineKinds:
                return Slot(KshUi.Icon("\uE72A", 34, "SecondaryBrush"));
            case ActKind.Chi or ActKind.Pon:
                return Center(new MeldView(new Meld(a.Kind == ActKind.Chi ? MeldKind.Chi : MeldKind.Pon, new[] { a.A, a.B, m.Ask.Tile }, m.Ask.Tile, m.Ask.From), 54, Dora));
            case ActKind.OpenKan or ActKind.ClosedKan or ActKind.AddedKan:
                var four = Enumerable.Repeat(Tiles.Kind(a.Tile), 4).ToArray();
                return Center(new MeldView(a.Kind == ActKind.OpenKan ? new Meld(MeldKind.OpenKan, four, four[0], m.Ask.From) : new Meld(MeldKind.ClosedKan, four, -1, 0), 44, Dora));
            case ActKind.Riichi:
                return new StackPanel { Spacing = 7, Children = { Stick(), new TileView(a.Tile, 78, Dora(a.Tile)) } };
            default:
                int tile = a.Tile >= 0 ? a.Tile : a.Kind == ActKind.Ron ? m.Ask.Tile : v.Hand[^1];
                return new TileView(tile, Tile, Dora(tile));
        }
        static Control Center(Control c) => new Border { Height = Math.Round(Tile * TileArt.Ratio), Child = c, Padding = new Thickness(0, 0, 0, 4) };
    }

    // 패가 놓일 빈자리
    private static Control Slot(Control? inside)
    {
        var slot = new Border { Width = Tile, Height = Math.Round(Tile * TileArt.Ratio), CornerRadius = new CornerRadius(Tile * 0.13), Child = inside };
        slot.Res(Border.BackgroundProperty, "HoverBrush");
        if (inside != null) inside.HorizontalAlignment = HorizontalAlignment.Center;
        return slot;
    }

    private static Control Stick() => new Border
    {
        Width = 78, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Brushes.White,
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)), BorderThickness = new Thickness(0.8),
        Child = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.Parse("#D9483B")) },
    };

    // ---------- 점검 모드 ----------
    public bool ActsForTest => _picture.IsVisible;          // 큰 그림이 있음 = 지금 할 일이 있다는 뜻
}
