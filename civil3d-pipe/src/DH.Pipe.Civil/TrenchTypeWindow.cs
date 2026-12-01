using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «터파기 설정은 구간마다 다를 수 있다 → 별도 팝업 · 단면 미리보기 · 매개변수로 만들어 저장 · 구간 공법의 Open Cut 에서 구간마다 지정»]
/// 터파기 설정 — «기본»(노선 전체) + 이름 붙인 유형들. 값을 고치면 오른쪽 단면이 바로 바뀐다.
/// </summary>
internal sealed class TrenchTypeWindow : Window
{
    private readonly Standards _std;
    private readonly List<TrenchType> _list = new();        // [0] = 기본(노선 전체)
    private readonly ComboBox _pick = new() { MinWidth = 170, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private readonly TextBox _name = new() { Width = 170, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    private readonly Dictionary<string, TextBox> _box = new();
    private readonly CheckBox _vert = new() { Content = "포장 층은 수직으로 자름", Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBox _od = Small("0.3"), _cover = Small("1.2");
    private readonly ComboBox _surf = new() { MinWidth = 90, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private readonly DrawCanvas _canvas = new() { MinHeight = 300 };
    private readonly TextBlock _info = new() { Foreground = DhBrand.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _state = new() { Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private int _cur;
    private bool _loading;

    private static readonly (string Key, string Label, string Tip)[] Fields =
    {
        ("Clearance", "관 옆 여유(m)", "관 바깥에서 터파기 바닥 끝까지(한쪽)"), ("SlopeSoil", "토사 1:", "굴착 구배(토사)"), ("SlopeWr", "풍화암 1:", "굴착 구배(풍화암)"),
        ("SlopeRock", "연암 1:", "굴착 구배(연암 · 보통암)"), ("Bedding", "관 기초(m)", "관 아래 모래 두께"), ("ZoneTop", "관주위 위(m)", "관주위 되메우기 윗면 = 관 윗면 + 이 값"),
        ("PaveCutExtra", "절단 여유(m)", "포장 절단선을 터파기 윗폭 바깥으로 내는 거리(한쪽)"),
    };

    internal bool Ok { get; private set; }
    /// <summary>«기본»의 값(노선 기준값에 넣는다).</summary>
    internal TrenchType Base => _list[0];
    /// <summary>이름 붙인 유형들.</summary>
    internal List<TrenchType> Types => _list.Skip(1).ToList();

    internal static TrenchTypeWindow ShowIt(Standards std, IEnumerable<TrenchType> types, double od, double cover)
    {
        var w = new TrenchTypeWindow(std, types, od, cover);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    private static TextBox Small(string t) => new() { Text = t, Width = 52, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
    private static TextBlock Lab(string t) => new() { Text = t, Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 6) };
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static double Num(string s, double def)
        => double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : def;

    private TrenchTypeWindow(Standards std, IEnumerable<TrenchType> types, double od, double cover)
    {
        _std = std.Clone();
        _list.Add(TrenchType.From(_std, "기본"));
        foreach (var t in types) _list.Add(t.Clone());
        if (od > 0.01) _od.Text = F(od);
        if (cover > 0.01) _cover.Text = F(cover);

        DhBrand.Apply(this);
        Title = "터파기 설정";
        Width = 940; Height = 640; MinWidth = 720; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };
        var head = new TextBlock { Text = "터파기 설정", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = DhBrand.Brand, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var ok = Btn("확인", "저장 — 미리보기 · 평면 터파기 테두리 · 수량이 바뀜", () => { if (Store()) { Ok = true; Close(); } });
        ok.MinWidth = 80;
        var cancel = Btn("취소", "바꾸지 않고 닫기", Close);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(ok, Dock.Right);
        foot.Children.Add(cancel);
        foot.Children.Add(ok);
        foot.Children.Add(_state);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        // 왼쪽 = 유형 · 값
        var left = new StackPanel { Width = 330, Margin = new Thickness(0, 0, 12, 0) };
        var pickRow = new WrapPanel();
        pickRow.Children.Add(Lab("유형"));
        pickRow.Children.Add(_pick);
        left.Children.Add(pickRow);
        var btnRow = new WrapPanel();
        btnRow.Children.Add(Btn("새 유형", "지금 값으로 새 유형을 만듦", () => AddType()));
        btnRow.Children.Add(Btn("지우기", "이 유형을 지움 — 쓰던 구간은 기본으로", DelType));
        left.Children.Add(btnRow);
        var nameRow = new WrapPanel();
        nameRow.Children.Add(Lab("이름"));
        nameRow.Children.Add(_name);
        left.Children.Add(nameRow);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (key, label, tip) in Fields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip };
            tb.TextChanged += (_, _) => { if (!_loading) Preview(); };
            _box[key] = tb;
            cell.Children.Add(tb);
            grid.Children.Add(cell);
        }
        left.Children.Add(grid);
        _vert.Click += (_, _) => Preview();
        left.Children.Add(_vert);
        left.Children.Add(new Border { Height = 1, Background = DhBrand.Line, Margin = new Thickness(0, 2, 0, 8) });
        left.Children.Add(new TextBlock { Text = "미리보기 조건", Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var cond = new WrapPanel();
        cond.Children.Add(Lab("관 외경(m)")); cond.Children.Add(_od);
        cond.Children.Add(Lab("토피(m)")); cond.Children.Add(_cover);
        cond.Children.Add(Lab("지표")); cond.Children.Add(_surf);
        left.Children.Add(cond);
        foreach (string s in new[] { "아스콘 포장", "콘크리트 포장", "보도블록", "비포장" }) _surf.Items.Add(s);
        _surf.SelectedIndex = 0;
        _od.TextChanged += (_, _) => { if (!_loading) Preview(); };
        _cover.TextChanged += (_, _) => { if (!_loading) Preview(); };
        _surf.SelectionChanged += (_, _) => { if (!_loading) Preview(); };
        left.Children.Add(_info);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);

        root.Children.Add(new Border { BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _canvas });
        Content = root;

        _pick.SelectionChanged += (_, _) =>
        {
            if (_loading || _pick.SelectedIndex < 0) return;
            int to = _pick.SelectedIndex;
            if (!Store()) { _loading = true; _pick.SelectedIndex = _cur; _loading = false; return; }
            _cur = to;
            Load();
        };
        _name.LostFocus += (_, _) => { if (!_loading && Store()) FillPick(); };
        FillPick();
        Load();
    }

    private static Button Btn(string text, string tip, Action run)
    {
        var b = new Button { Content = text, Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip };
        b.Click += (_, _) => run();
        return b;
    }

    private void FillPick()
    {
        _loading = true;
        try
        {
            _pick.Items.Clear();
            for (int i = 0; i < _list.Count; i++) _pick.Items.Add(i == 0 ? "기본(노선 전체)" : _list[i].Name);
            _pick.SelectedIndex = Math.Clamp(_cur, 0, _list.Count - 1);
        }
        finally { _loading = false; }
    }

    /// <summary>고른 유형 → 칸.</summary>
    private void Load()
    {
        _loading = true;
        try
        {
            var t = _list[_cur];
            _name.Text = _cur == 0 ? "기본" : t.Name;
            _name.IsEnabled = _cur != 0;
            foreach (var (key, _, _) in Fields) _box[key].Text = F(Get(t, key));
            _vert.IsChecked = t.PaveVertical;
        }
        finally { _loading = false; }
        Preview();
    }

    private static double Get(TrenchType t, string key) => key switch
    {
        "Clearance" => t.Clearance, "SlopeSoil" => t.SlopeSoil, "SlopeWr" => t.SlopeWr, "SlopeRock" => t.SlopeRock,
        "Bedding" => t.Bedding, "ZoneTop" => t.ZoneTop, "PaveCutExtra" => t.PaveCutExtra, _ => 0,
    };

    /// <summary>칸 → 유형 하나(저장 전 값 · 미리보기용).</summary>
    private TrenchType Read()
    {
        var b = _list[_cur];
        return new TrenchType
        {
            Name = _cur == 0 ? "기본" : (_name.Text ?? "").Trim(),
            Clearance = Math.Clamp(Num(_box["Clearance"].Text, b.Clearance), 0, 5),
            SlopeSoil = Math.Clamp(Num(_box["SlopeSoil"].Text, b.SlopeSoil), 0, 5),
            SlopeWr = Math.Clamp(Num(_box["SlopeWr"].Text, b.SlopeWr), 0, 5),
            SlopeRock = Math.Clamp(Num(_box["SlopeRock"].Text, b.SlopeRock), 0, 5),
            Bedding = Math.Clamp(Num(_box["Bedding"].Text, b.Bedding), 0, 2),
            ZoneTop = Math.Clamp(Num(_box["ZoneTop"].Text, b.ZoneTop), 0, 2),
            PaveCutExtra = Math.Clamp(Num(_box["PaveCutExtra"].Text, b.PaveCutExtra), 0, 2),
            PaveVertical = _vert.IsChecked == true,
        };
    }

    /// <summary>칸 → 목록. 이름이 비었거나 겹치면 false.</summary>
    private bool Store()
    {
        var t = Read();
        if (_cur != 0)
        {
            if (t.Name.Length == 0) { _state.Text = "이름 없음 → 이름 넣기"; return false; }
            for (int i = 1; i < _list.Count; i++)
                if (i != _cur && string.Equals(_list[i].Name, t.Name, StringComparison.OrdinalIgnoreCase)) { _state.Text = $"이름 겹침 «{t.Name}» → 다른 이름"; return false; }
        }
        _list[_cur] = t;
        _state.Text = "";
        return true;
    }

    private void AddType()
    {
        if (!Store()) return;
        var t = _list[_cur].Clone();
        int n = _list.Count;
        do { t.Name = $"유형 {n++}"; } while (_list.Skip(1).Any(x => x.Name == t.Name));
        _list.Add(t);
        _cur = _list.Count - 1;
        FillPick();
        Load();
        _name.Focus();
        _name.SelectAll();
    }

    private void DelType()
    {
        if (_cur == 0) { _state.Text = "기본은 못 지움"; return; }
        _list.RemoveAt(_cur);
        _cur = Math.Min(_cur, _list.Count - 1);
        FillPick();
        Load();
    }

    private void Preview()
    {
        try
        {
            var t = Read();
            var std = _std.Clone();
            t.ApplyTo(std);
            std.XsecViewLeft = std.XsecViewRight = 0;
            double od = Math.Clamp(Num(_od.Text, 0.3), 0.05, 5), cover = Math.Clamp(Num(_cover.Text, 1.2), 0.1, 15);
            double half = Math.Max(8, (cover + od + 1) * Math.Max(t.SlopeSoil, 0.3) + od + t.Clearance + 4);
            var s = new SectionInput { Ground = Pl.Const(-half, half, 0), Method = new MethodSpan { Kind = MethodKind.Open }, Std = std, Label = t.Name };
            s.Pipes.Add(new SectionPipe { Od = od, Wall = 0, Invert = -(cover + od), Dx = 0, Dn = (int)Math.Round(od * 1000) });
            var kind = _surf.SelectedIndex switch { 0 => SurfaceKind.Asphalt, 1 => SurfaceKind.Concrete, 2 => SurfaceKind.Block, _ => SurfaceKind.Unpaved };
            if (kind != SurfaceKind.Unpaved) s.Zones.Add(new ZoneSpan { X0 = -half, X1 = half, Kind = kind });
            var r = SectionBuilder.Build(s);
            _canvas.Set(SectionDrawing.Cell(r, new List<string>(), std.DepthLimit, 100, table: false).Draw);
            _info.Text = r.Ok
                ? $"윗폭 {r.L(Q.TopWidth):0.00} · 바닥폭 {r.L(Q.BotWidth):0.00} · 깊이 {r.L(Q.Depth):0.00} m\n터파기 {r.ExcTotal:0.00} · 되메우기 {r.BackfillTotal:0.00} ㎡"
                  + (r.L(Q.CutAsp) + r.L(Q.CutCon) + r.L(Q.CutBlk) > 0.004 ? $" · 포장 복구 폭 {r.L(Q.CutAsp) + r.L(Q.CutCon) + r.L(Q.CutBlk):0.00} m" : "")
                : "단면 없음 — " + string.Join(" · ", r.Messages);
        }
        catch (System.Exception ex) { _canvas.Set(null); _info.Text = ""; PipeLog.Line("[터파기 설정] 미리보기 실패 — " + ex.Message); }
    }
}
