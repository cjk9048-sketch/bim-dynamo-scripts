using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «토적표도 별도 팝업창에서 우리가 표를 만들 수 있게 · 용어는 주되 바꿀 수 있고 · 값은 드롭박스 · 열 추가 행 추가 · 항목은 합집합으로 많이»]
/// 토적표 만들기 — 칸마다 글을 적거나(용어) 드롭박스에서 항목을 고른다(값). 아래 미리보기는 지금 보는 측점의 값으로 그린다.
/// </summary>
internal sealed class XsecTableWindow : Window
{
    private const string Mark = "＝ ";
    private TableDef _t;
    private readonly List<TableItems.Item> _items;
    private readonly Dictionary<string, string> _keyOf = new();      // 드롭박스 글 → 열쇠
    private readonly Dictionary<string, string> _showOf = new();     // 열쇠 → 드롭박스 글
    private readonly SectionResult _sample;
    private readonly IReadOnlyList<string> _autoKeys;
    private readonly double _depthLimit, _scale;
    private readonly Grid _grid = new();
    private readonly DrawCanvas _canvas = new() { Height = 230 };
    private readonly TextBox _rowH = new() { Width = 44, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly List<TextBox> _wBoxes = new();
    private readonly List<List<ComboBox>> _cells = new();
    private int _curR, _curC;
    private bool _building;

    /// <summary>[확인]으로 닫았는지.</summary>
    internal bool Ok { get; private set; }
    /// <summary>잡은 표(«저절로»를 골랐으면 null).</summary>
    internal TableDef? Result { get; private set; }

    internal static XsecTableWindow ShowIt(TableDef? start, SectionResult? sample, IReadOnlyList<string> autoKeys, double depthLimit, double scale)
    {
        var w = new XsecTableWindow(start, sample, autoKeys, depthLimit, scale);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    private XsecTableWindow(TableDef? start, SectionResult? sample, IReadOnlyList<string> autoKeys, double depthLimit, double scale)
    {
        _sample = sample ?? new SectionResult();
        _autoKeys = autoKeys;
        _depthLimit = depthLimit;
        _scale = scale > 0 ? scale : 100;
        _items = TableItems.All(depthLimit);
        foreach (var it in _items)
        {
            string show = $"{Mark}[{it.Group}] {it.Name}" + (it.Unit.Length > 0 ? $" ({it.Unit})" : "");
            _keyOf[show] = it.Key;
            _showOf[it.Key] = show;
        }
        _t = start?.Clone() ?? TableDef.Auto(autoKeys, depthLimit);
        _t.Fix();

        DhBrand.Apply(this);
        Title = "토적표 만들기";
        Width = 860; Height = 720; MinWidth = 560; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };

        var head = new TextBlock { Text = "토적표 만들기", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = DhBrand.Brand, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(Btn("행 추가", "고른 칸 아래에 한 줄", () => Edit(() => _t.Rows.Insert(Math.Min(_curR + 1, _t.Rows.Count), Enumerable.Range(0, _t.Cols).Select(_ => new TableCellDef()).ToList()), 1, 0)));
        bar.Children.Add(Btn("행 지우기", "고른 칸의 줄", () => Edit(() => { if (_t.Rows.Count > 0) _t.Rows.RemoveAt(Math.Clamp(_curR, 0, _t.Rows.Count - 1)); })));
        bar.Children.Add(Btn("▲", "고른 줄을 위로", () => Edit(() => MoveRow(-1), -1, 0)));
        bar.Children.Add(Btn("▼", "고른 줄을 아래로", () => Edit(() => MoveRow(+1), 1, 0)));
        bar.Children.Add(new Border { Width = 12 });
        bar.Children.Add(Btn("열 추가", "고른 칸 오른쪽에 한 열", () => Edit(() =>
        {
            int at = Math.Min(_curC + 1, _t.Cols);
            _t.ColW.Insert(at, 17);
            foreach (var r in _t.Rows) r.Insert(Math.Min(at, r.Count), new TableCellDef());
        }, 0, 1)));
        bar.Children.Add(Btn("열 지우기", "고른 칸의 열", () => Edit(() =>
        {
            if (_t.Cols <= 1) return;
            int at = Math.Clamp(_curC, 0, _t.Cols - 1);
            _t.ColW.RemoveAt(at);
            foreach (var r in _t.Rows) if (at < r.Count) r.RemoveAt(at);
        })));
        bar.Children.Add(new Border { Width = 12 });
        bar.Children.Add(Btn("값 있는 항목으로", "이 노선에 값이 있는 항목으로 표를 다시 채움(이름 · 값 두 열)", () => Edit(() => _t = TableDef.Auto(_autoKeys, _depthLimit))));
        bar.Children.Add(Btn("전체 항목으로", "넣을 수 있는 항목을 전부 채움 — 필요 없는 줄을 지워서 쓰기", () => Edit(() =>
        {
            _t = new TableDef { ColW = new List<double> { 46, 17, 10 } };
            foreach (var it in _items)
                _t.Rows.Add(new List<TableCellDef> { new() { Text = it.Name }, new() { Key = it.Key }, new() { Text = it.Unit } });
        })));
        bar.Children.Add(new Border { Width = 12 });
        bar.Children.Add(new TextBlock { Text = "줄 높이(mm)", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        _rowH.TextChanged += (_, _) => { if (!_building) Preview(); };
        bar.Children.Add(_rowH);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var ok = Btn("확인", "이 모양으로 저장", () => { Sync(); _t.Fix(); Result = _t.Rows.Count > 0 ? _t : null; Ok = true; Close(); });
        ok.MinWidth = 80;
        var auto = Btn("저절로", "표 모양을 잡지 않음 — 값이 있는 항목만 저절로 나옴(처음 상태)", () => { Result = null; Ok = true; Close(); });
        var cancel = Btn("취소", "바꾸지 않고 닫기", Close);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(ok, Dock.Right);
        DockPanel.SetDock(auto, Dock.Right);
        foot.Children.Add(cancel);
        foot.Children.Add(ok);
        foot.Children.Add(auto);
        foot.Children.Add(_state);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        var prev = new Border { BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _canvas, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(prev, Dock.Bottom);
        root.Children.Add(prev);

        root.Children.Add(new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Build();
    }

    private static Button Btn(string text, string tip, Action run)
    {
        var b = new Button { Content = text, Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip };
        b.Click += (_, _) => run();
        return b;
    }

    private void MoveRow(int dir)
    {
        int a = _curR, b = _curR + dir;
        if (a < 0 || a >= _t.Rows.Count || b < 0 || b >= _t.Rows.Count) return;
        (_t.Rows[a], _t.Rows[b]) = (_t.Rows[b], _t.Rows[a]);
    }

    /// <summary>화면의 값을 표로 옮기고 → 바꾸고 → 다시 그린다. (dr, dc) = 고른 칸을 옮길 만큼.</summary>
    private void Edit(Action change, int dr = 0, int dc = 0)
    {
        Sync();
        int rows = _t.Rows.Count;
        change();
        _t.Fix();
        if (dr != 0 && (_t.Rows.Count != rows || dr != 0)) _curR += dr;
        _curC += dc;
        _curR = Math.Clamp(_curR, 0, Math.Max(0, _t.Rows.Count - 1));
        _curC = Math.Clamp(_curC, 0, Math.Max(0, _t.Cols - 1));
        Build();
    }

    private static double Num(string s, double def)
        => double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;

    /// <summary>화면의 칸 → 표.</summary>
    private void Sync()
    {
        for (int c = 0; c < _wBoxes.Count && c < _t.ColW.Count; c++) _t.ColW[c] = Num(_wBoxes[c].Text, _t.ColW[c]);
        _t.RowH = Num(_rowH.Text, _t.RowH);
        for (int r = 0; r < _cells.Count && r < _t.Rows.Count; r++)
            for (int c = 0; c < _cells[r].Count && c < _t.Rows[r].Count; c++)
            {
                string s = (_cells[r][c].Text ?? "").Trim();
                var cell = _t.Rows[r][c];
                if (_keyOf.TryGetValue(s, out string? key)) { cell.Key = key; cell.Text = ""; }
                else { cell.Key = ""; cell.Text = s; }
            }
    }

    private void Build()
    {
        _building = true;
        try
        {
            _grid.Children.Clear();
            _grid.RowDefinitions.Clear();
            _grid.ColumnDefinitions.Clear();
            _wBoxes.Clear();
            _cells.Clear();
            _rowH.Text = _t.RowH.ToString("0.##", CultureInfo.InvariantCulture);
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int c = 0; c < _t.Cols; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 0 ? 230 : 200) });
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var corner = new TextBlock { Text = "폭(mm)", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
            _grid.Children.Add(corner);
            for (int c = 0; c < _t.Cols; c++)
            {
                var wb = new TextBox { Height = 24, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 4),
                    Text = _t.ColW[c].ToString("0.##", CultureInfo.InvariantCulture), ToolTip = "이 열의 폭(종이 mm)" };
                wb.TextChanged += (_, _) => { if (!_building) Preview(); };
                Grid.SetColumn(wb, c + 1);
                _grid.Children.Add(wb);
                _wBoxes.Add(wb);
            }
            for (int r = 0; r < _t.Rows.Count; r++)
            {
                _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var no = new TextBlock { Text = (r + 1).ToString(CultureInfo.InvariantCulture), Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 4) };
                Grid.SetRow(no, r + 1);
                _grid.Children.Add(no);
                var line = new List<ComboBox>();
                for (int c = 0; c < _t.Cols; c++)
                {
                    var cell = _t.Rows[r][c];
                    var cb = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, Height = 26, Margin = new Thickness(0, 0, 4, 4), MaxDropDownHeight = 420,
                        ToolTip = "글을 적으면 용어 · 목록에서 고르면 그 항목의 값" };
                    foreach (var it in _items) cb.Items.Add(_showOf[it.Key]);
                    cb.Text = cell.Key.Length > 0 ? (_showOf.TryGetValue(cell.Key, out string? sh) ? sh : cell.Key) : cell.Text;
                    int rr = r, cc = c;
                    cb.GotKeyboardFocus += (_, _) => { _curR = rr; _curC = cc; _state.Text = $"고른 칸: {rr + 1}줄 {cc + 1}열"; };
                    cb.SelectionChanged += (_, _) =>
                    {
                        if (_building || cb.SelectedItem is not string s || !_keyOf.TryGetValue(s, out string? key)) return;
                        // 값을 고르면 왼쪽 빈 칸에 그 항목의 이름을 넣어 준다(용어는 고칠 수 있다)
                        if (cc > 0 && string.IsNullOrWhiteSpace(_cells[rr][cc - 1].Text)) _cells[rr][cc - 1].Text = _items.First(i => i.Key == key).Name;
                        Dispatcher.BeginInvoke(new Action(Preview));
                    };
                    cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (!_building) { Tint(cb); Preview(); } }));
                    Tint(cb);
                    Grid.SetRow(cb, r + 1);
                    Grid.SetColumn(cb, c + 1);
                    _grid.Children.Add(cb);
                    line.Add(cb);
                }
                _cells.Add(line);
            }
        }
        finally { _building = false; }
        _state.Text = _t.Rows.Count == 0 ? "줄 없음 → [행 추가]" : $"고른 칸: {_curR + 1}줄 {_curC + 1}열";
        Preview();
    }

    /// <summary>값 칸은 회사 색 · 글 칸은 보통 색.</summary>
    private void Tint(ComboBox cb)
    {
        bool isValue = _keyOf.ContainsKey((cb.Text ?? "").Trim());
        cb.Foreground = isValue ? DhBrand.Brand : DhBrand.Ink;
        cb.FontWeight = isValue ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void Preview()
    {
        try
        {
            Sync();
            var t = _t.Clone();
            t.Fix();
            var d = new DrawList();
            SectionDrawing.Table(d, t, _sample, 0, 0, _scale / 1000.0);
            _canvas.Set(d);
        }
        catch (System.Exception ex) { _canvas.Set(null); PipeLog.Line("[토적표] 미리보기 실패 — " + ex.Message); }
    }
}
