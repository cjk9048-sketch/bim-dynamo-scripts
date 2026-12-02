using DH.Pipe.Core.Fitting;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

// PipePanel 의 한 부분: 곡관 목록
internal sealed partial class PipePanel : UserControl
{
    private UIElement ProfBendView(ProfBendRow row)
    {
        bool sel = !double.IsNaN(_selBendSta) && Math.Abs(_selBendSta - row.Sta) < 0.5 && _selBendVertical == row.Vertical;
        // ★[JACK 1202 «목록을 단순한 글 말고 긴 상자 안에 넣어 단추처럼 · 화살표는 기호 말고 그림으로»]
        //   한 줄 = 둥근 상자: 상태 점 · 측점(굵게) · 수평/수직 이름표 · 각 · 그린 화살표 · 제원(굵게)
        // ★[JACK 1202 «허용되고 안 되고는 앞의 색으로 · 점 말고 더 잘 보이게»] 앞 = 둥근 표(초록 ✓ / 빨강 !) + 상자 왼쪽의 색 띠
        var color = new SolidColorBrush(row.Ok ? Color.FromRgb(0x2E, 0x9E, 0x5B) : Color.FromRgb(0xD6, 0x45, 0x45));
        string[] halves = row.Text.Split('→');
        string leftText = halves[0].Trim(), spec = halves.Length > 1 ? halves[1].Trim() : "";
        string[] toks = leftText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string sta = toks.Length > 0 ? toks[0] : "", rest = string.Join(" ", toks.Skip(1));
        string kindName = row.Vertical ? "수직" : "수평";
        string angle = rest.Replace("수직곡관", "").Replace("수평곡관", "").Trim();
        var kindBrush = row.Vertical ? new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0x57)) : new SolidColorBrush(Color.FromRgb(0x00, 0x7C, 0x8C));
        var g = new Grid();
        foreach (var w in new[] { new GridLength(28), new GridLength(84), GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Put(UIElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); }
        {
            var badge = new Grid { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            badge.Children.Add(new System.Windows.Shapes.Ellipse { Fill = color });
            badge.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(row.Ok ? "M 5.2,10.4 L 8.6,13.6 L 14.8,6.8" : "M 10,5 L 10,11.2 M 10,14.6 L 10,14.7"), Stroke = Brushes.White, StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            });
            Put(badge, 0);
        }
        Put(new TextBlock { Text = sta, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 1);
        Put(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, kindBrush.Color.R, kindBrush.Color.G, kindBrush.Color.B)), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = kindName, Foreground = kindBrush, FontSize = 11, FontWeight = FontWeights.SemiBold },
        }, 2);
        Put(new TextBlock { Text = angle, Foreground = row.Ok ? DhBrand.Ink : color, FontWeight = row.Ok ? FontWeights.Normal : FontWeights.SemiBold, FontSize = 12, MinWidth = 38, VerticalAlignment = VerticalAlignment.Center }, 3);
        if (spec.Length > 0)
        {
            // 화살표 = 그린 것(둥근 끝의 선 + 화살촉)
            Put(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,5 L 20,5 M 14.5,0.8 L 20,5 L 14.5,9.2"), Stroke = DhBrand.Sub, StrokeThickness = 1.5, Width = 22, Height = 10, Margin = new Thickness(6, 0, 8, 0),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
            }, 4);
            Put(new TextBlock { Text = spec, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, 5);
        }
        var idle = new SolidColorBrush(Color.FromRgb(0xFB, 0xFC, 0xFC));
        var hover = new SolidColorBrush(Color.FromRgb(0xEE, 0xF6, 0xF7));
        var picked = new SolidColorBrush(Color.FromRgb(0xDD, 0xEF, 0xF2));
        var box = new Border
        {
            Child = g, Padding = new Thickness(8, 6, 10, 6), Cursor = System.Windows.Input.Cursors.Hand,
            Background = sel ? picked : idle,
            ToolTip = (row.Ok ? "허용각 안 — " : "허용각 밖 — ") + row.Note + (row.Vertical ? " · 누르면 종단도의 그 자리로" : " · 누르면 평면의 그 굽은 점으로") + "(주황 고리로 표시)",
        };
        box.MouseEnter += (_, _) => { if (!sel) box.Background = hover; };
        box.MouseLeave += (_, _) => { if (!sel) box.Background = idle; };
        // 바깥 틀: 둥근 테 + 왼쪽의 색 띠(초록 = 허용각 안 · 빨강 = 밖)
        var stripe = new Grid();
        stripe.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        stripe.ColumnDefinitions.Add(new ColumnDefinition());
        stripe.Children.Add(new Border { Background = color });
        Grid.SetColumn(box, 1); stripe.Children.Add(box);
        var frame = new Border
        {
            Child = stripe, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(7), ClipToBounds = true,
            BorderBrush = sel ? kindBrush : DhBrand.Line, BorderThickness = new Thickness(sel ? 1.5 : 1),
        };
        frame.SizeChanged += (_, _) => frame.Clip = new RectangleGeometry(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight), 7, 7);
        box.MouseLeftButtonUp += (_, _) =>
        {
            _selBendSta = row.Sta; _selBendVertical = row.Vertical;
            // 누른 그 자리에서 바로 다시 그린다(단추가 줄 아래에 바로 나온다) — 도면 이동은 그 뒤에
            _pBends.Children.Clear();
            foreach (var r in _bendRows) _pBends.Children.Add(ProfBendView(r));
            Send("DHPIPEBENDGO", D(("sta", row.Sta.ToString("0.###", CultureInfo.InvariantCulture)), ("v", row.Vertical ? "Y" : "N")));
        };
        if (!sel) return frame;
        // 고른 줄 아래: [각 맞춤](늘 눌림 — 허용각과 상관없이 부품 각에 딱 맞춘다) · [단관 포함 분리](수평곡관이고 허용각 밖일 때만 눌림)
        Button Act(string text, string tip, string mode, bool enabled)
        {
            var b = new Button
            {
                Content = text, Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 0), FontSize = 12, IsEnabled = enabled,
                ToolTip = tip, Opacity = enabled ? 1 : 0.45,
            };
            ToolTipService.SetShowOnDisabled(b, true);
            b.Click += (_, _) => Send("DHPIPEBENDFIX", SelBendArgs(mode));
            return b;
        }
        bool canSplit = !row.Vertical && !row.Ok;
        var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 4, 8) };
        // ★[JACK 1202 «각 맞춤은 허용각과 관계없이 부품에 딱 맞추는 기능 → 무조건 실행 가능하게»]
        acts.Children.Add(Act("각 맞춤", row.Vertical ? "이 수직곡관을 규격 각에 딱 맞춤 — PVI 높이를 조금 옮김" : "이 수평곡관을 규격 각에 딱 맞춤 — 굽은 점을 조금 옮김(시점 · 종점은 그대로)", "M", true));
        acts.Children.Add(Act("단관 포함 분리", canSplit ? "이 수평곡관을 곡관 + 단관 + 곡관으로 나눔" : row.Vertical ? "수직곡관은 해당 없음(수평곡관만 나눔)" : "이미 정상 — 나눌 필요 없음", "S", canSplit));
        var wrap = new StackPanel();
        wrap.Children.Add(frame);
        wrap.Children.Add(acts);
        return wrap;
    }

    private List<ProfBendRow> _bendRows = new();

    /// <summary>화면 밖 그리기 · 시험용 — 곡관 목록의 한 줄을 고른 모습으로.</summary>
    internal void PickBend(double sta, bool vertical)
    {
        _selBendSta = sta; _selBendVertical = vertical;
        _pBends.Children.Clear();
        foreach (var r in _bendRows) _pBends.Children.Add(ProfBendView(r));
    }

    private Dictionary<string, string> SelBendArgs(string mode) => double.IsNaN(_selBendSta)
        ? D(("mode", mode))
        : D(("sta", _selBendSta.ToString("0.###", CultureInfo.InvariantCulture)), ("v", _selBendVertical ? "Y" : "N"), ("mode", mode));

    private UIElement BendRowView(BendRow row)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 2, 0, 5) };
        sp.Children.Add(new TextBlock { Text = row.Text, Foreground = row.Warn ? Brushes.Firebrick : DhBrand.Ink, FontWeight = row.Warn ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 2) });
        if (!PipeStage.BendInPlan) return sp;
        var line = new WrapPanel();
        var pick = new ComboBox { Height = 24, MinWidth = 78, FontSize = 11, Margin = new Thickness(0, 0, 6, 2), ToolTip = "이 굽은 점의 곡관을 손으로 고르기 — 자동 = 프로그램이 고름 · 제작 = 제작 곡관(제작 검토 · 확정 수량 밖)" };
        var vals = new List<string> { "A" };
        pick.Items.Add("자동");
        foreach (double deg in row.Degs)
        {
            pick.Items.Add(deg switch { 90 => "90°", 45 => "45°", 22.5 => "22½°", 11.25 => "11¼°", 5.625 => "5⅝°", _ => deg.ToString("0.##", CultureInfo.InvariantCulture) + "°" });
            vals.Add(deg.ToString("0.###", CultureInfo.InvariantCulture));
        }
        pick.Items.Add("제작");
        vals.Add("F");
        int sel = 0;
        if (row.Choice == "fab") sel = vals.Count - 1;
        else if (row.Choice.Length > 0 && double.TryParse(row.Choice, NumberStyles.Float, CultureInfo.InvariantCulture, out double cd))
            for (int k = 1; k < vals.Count - 1; k++) if (Math.Abs(double.Parse(vals[k], CultureInfo.InvariantCulture) - cd) < 1e-6) sel = k;
        pick.SelectedIndex = sel;
        pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) Send("DHPIPEBEND", D(("key", row.Key), ("pick", vals[pick.SelectedIndex]))); };
        line.Children.Add(pick);
        if (row.Warn && (row.MoveXy != null || row.SplitXy != null || row.MoveWhy.Length > 0 || row.SplitWhy.Length > 0))
        {
            Button Fix(string text, string tip, double[]? xy, string op)
            {
                var b = new Button { Content = text, Height = 24, FontSize = 11, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 2), IsEnabled = xy != null, ToolTip = tip };
                ToolTipService.SetShowOnDisabled(b, true);
                b.MouseEnter += (_, _) => PipePreview.Show(xy);
                b.MouseLeave += (_, _) => PipePreview.Clear();
                b.Click += (_, _) => { PipePreview.Clear(); Send("DHPIPEVTX", D(("op", op), ("v", row.Vertex.ToString(CultureInfo.InvariantCulture)))); };
                return b;
            }
            line.Children.Add(Fix(row.MoveXy != null ? "옮기기 " + row.MoveText.Split(' ')[0] + " m" : "옮기기 ✕",
                row.MoveXy != null ? "굽은 점을 " + row.MoveText + " — 올리면 도면에 미리보기 · 누르면 적용" : "못 옮김 — " + row.MoveWhy, row.MoveXy, "F"));
            line.Children.Add(Fix(row.SplitXy != null ? "나누기 " + row.SplitText : "나누기 ✕",
                row.SplitXy != null ? row.SplitText + " 로 나눔(굽은 점 자리에 곡관 둘) — 올리면 도면에 미리보기 · 누르면 적용" : "못 나눔 — " + row.SplitWhy, row.SplitXy, "S"));
        }
        sp.Children.Add(line);
        return sp;
    }
}
