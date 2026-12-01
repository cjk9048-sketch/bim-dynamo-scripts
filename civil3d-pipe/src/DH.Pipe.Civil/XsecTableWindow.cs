using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «토적표도 별도 팝업창에서 우리가 표를 만들 수 있게 · 용어는 주되 바꿀 수 있고 · 열 추가 행 추가 · 항목은 합집합으로 많이»]
/// ★[JACK 1201 스샷 «골라도 글씨가 안 나타남 · 예시 표는 위에 · 1열 = 이름(쳐 넣을 수도) · 2열 = 값 · 항목은 오른쪽 단추로 두고 원하는 칸에 끌어다 놓기»]
/// 토적표 만들기 — 위 = 예시 표(지금 측점 값) · 가운데 = 칸 · 오른쪽 = 항목 단추.
/// 단추를 칸에 끌어 놓는다: 1열(이름)에 놓으면 그 항목의 이름 글(고칠 수 있다) · 그 밖의 열에 놓으면 그 항목의 값.
/// </summary>
internal sealed class XsecTableWindow : Window
{
    private const string Mark = "＝ ";
    private const string DragFormat = "DhPipeTableItem";
    private static readonly Brush ValueFill = new SolidColorBrush(Color.FromRgb(0xE6, 0xF2, 0xEC));
    private TableDef _t;
    private readonly List<TableItems.Item> _items;
    private readonly Dictionary<string, TableItems.Item> _byKey = new();
    private readonly SectionResult _sample;
    private readonly IReadOnlyList<string> _autoKeys;
    private readonly double _depthLimit, _scale;
    private readonly Grid _grid = new();
    private readonly DrawCanvas _canvas = new() { Height = 210 };
    private readonly TextBox _rowH = new() { Width = 44, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly List<TextBox> _wBoxes = new();
    private readonly List<List<TextBox>> _cells = new();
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
        foreach (var it in _items) _byKey[it.Key] = it;
        _t = start?.Clone() ?? TableDef.Auto(autoKeys, depthLimit);
        _t.Fix();

        DhBrand.Apply(this);
        Title = "토적표 만들기";
        Width = 980; Height = 780; MinWidth = 700; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };

        var head = new TextBlock { Text = "토적표 만들기", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = DhBrand.Brand, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // 예시 표 = 위
        var prev = new Border { BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _canvas, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(prev, Dock.Top);
        root.Children.Add(prev);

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
        bar.Children.Add(Btn("비우기", "표를 빈 두 열 한 줄로", () => Edit(() =>
        {
            _t = new TableDef();
            _t.Rows.Add(new List<TableCellDef> { new(), new() });
        })));
        bar.Children.Add(new Border { Width = 12 });
        bar.Children.Add(new TextBlock { Text = "줄 높이(mm)", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        _rowH.TextChanged += (_, _) => { if (!_building) Preview(); };
        bar.Children.Add(_rowH);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        // 양식 — 참고 과업의 횡단면도 · 터파기 표준도에 되풀이되는 표 꼴
        var forms = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        forms.Children.Add(new TextBlock { Text = "양식", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) });
        for (int i = 0; i < TableDef.Presets.Length; i++)
        {
            int pi = i;
            forms.Children.Add(Btn(TableDef.Presets[i].Name, TableDef.Presets[i].Tip + " — 이름 · 값 · 단위 세 열로 다시 채움", () => Edit(() => _t = TableDef.Preset(pi, _depthLimit))));
        }
        DockPanel.SetDock(forms, Dock.Top);
        root.Children.Add(forms);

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

        // 항목 단추 = 오른쪽
        var pal = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
        pal.Children.Add(new TextBlock { Text = "항목 — 칸에 끌어 놓기", FontWeight = FontWeights.SemiBold, Foreground = DhBrand.Ink, FontSize = 12, Margin = new Thickness(0, 0, 0, 2) });
        pal.Children.Add(new TextBlock { Text = "1열에 놓으면 이름 · 다른 열에 놓으면 값\n누르면 고른 칸에 들어감", Foreground = DhBrand.Sub, FontSize = 11, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var grp in _items.GroupBy(i => i.Group))
        {
            pal.Children.Add(new TextBlock { Text = grp.Key, Foreground = DhBrand.Brand, FontWeight = FontWeights.SemiBold, FontSize = 11, Margin = new Thickness(0, 6, 0, 3) });
            var wrap = new WrapPanel();
            foreach (var it in grp) wrap.Children.Add(ItemButton(it));
            pal.Children.Add(wrap);
        }
        var palBox = new Border
        {
            Width = 300, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 6, 4, 6), Margin = new Thickness(8, 0, 0, 0),
            Child = new ScrollViewer { Content = pal, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        DockPanel.SetDock(palBox, Dock.Right);
        root.Children.Add(palBox);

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

    /// <summary>항목 단추 — 끌어서 칸에 놓거나, 누르면 고른 칸에 넣는다.</summary>
    private Button ItemButton(TableItems.Item it)
    {
        var b = new Button
        {
            Content = it.Name, FontSize = 11, Height = 24, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand,
            ToolTip = $"{it.Name}" + (it.Unit.Length > 0 ? $" ({it.Unit})" : "") + " — 칸에 끌어 놓기",
        };
        Point? down = null;
        b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
        b.PreviewMouseLeftButtonUp += (_, _) => down = null;
        b.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point p0 || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - p0.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - p0.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            try { DragDrop.DoDragDrop(b, new DataObject(DragFormat, it.Key), DragDropEffects.Copy); }
            catch (System.Exception ex) { PipeLog.Line("[토적표] 끌기 실패 — " + ex.Message); }
        };
        b.Click += (_, _) =>
        {
            if (_t.Rows.Count == 0) return;
            Place(_curR, _curC, it.Key);
            // 다음 줄의 같은 열로 — 잇달아 누르기 좋게
            if (_curR + 1 < _cells.Count) { _curR++; Focus(_curR, _curC); }
        };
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
        change();
        _t.Fix();
        _curR = Math.Clamp(_curR + dr, 0, Math.Max(0, _t.Rows.Count - 1));
        _curC = Math.Clamp(_curC + dc, 0, Math.Max(0, _t.Cols - 1));
        Build();
        Focus(_curR, _curC);
    }

    private void Focus(int r, int c)
    {
        if (r >= 0 && r < _cells.Count && c >= 0 && c < _cells[r].Count) _cells[r][c].Focus();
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
                var tb = _cells[r][c];
                var cell = _t.Rows[r][c];
                if (tb.Tag is string key) { cell.Key = key; cell.Text = ""; }
                else { cell.Key = ""; cell.Text = (tb.Text ?? "").Trim(); }
            }
    }

    /// <summary>칸을 값 칸으로(항목 이름을 보여 주고 손으로 못 고침) 또는 글 칸으로.</summary>
    private void Show(TextBox tb, string key, string text)
    {
        bool was = _building;
        _building = true;
        try
        {
            if (key.Length > 0)
            {
                tb.Tag = key;
                tb.Text = Mark + (_byKey.TryGetValue(key, out var it) ? it.Name : key);
                tb.IsReadOnly = true;
                tb.Foreground = DhBrand.Brand;
                tb.FontWeight = FontWeights.SemiBold;
                tb.Background = ValueFill;
                tb.ToolTip = "값 칸 — Delete 로 비움 · 다른 항목을 끌어 놓으면 바뀜";
            }
            else
            {
                tb.Tag = null;
                tb.Text = text;
                tb.IsReadOnly = false;
                tb.Foreground = DhBrand.Ink;
                tb.FontWeight = FontWeights.Normal;
                tb.Background = Brushes.White;
                tb.ToolTip = "글 칸 — 직접 적거나 항목을 끌어 놓기";
            }
        }
        finally { _building = was; }
    }

    /// <summary>항목을 칸에 놓는다 — 1열 = 이름 글 · 그 밖 = 값(왼쪽 글 칸이 비어 있으면 이름도 채운다).</summary>
    private void Place(int r, int c, string key)
    {
        if (r < 0 || r >= _cells.Count || c < 0 || c >= _cells[r].Count || !_byKey.TryGetValue(key, out var it)) return;
        if (c == 0) Show(_cells[r][c], "", it.Name);
        else
        {
            Show(_cells[r][c], key, "");
            var left = _cells[r][c - 1];
            if (left.Tag == null && string.IsNullOrWhiteSpace(left.Text)) Show(left, "", it.Name);
        }
        _curR = r; _curC = c;
        _state.Text = $"{r + 1}줄 {c + 1}열 ← {it.Name}" + (c == 0 ? "(이름)" : "(값)");
        Preview();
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
            for (int c = 0; c < _t.Cols; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c == 0 ? 210 : 170) });
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < _t.Cols; c++)
            {
                var cap = new TextBlock { Text = c == 0 ? "이름" : c == 1 ? "값" : $"{c + 1}열", Foreground = DhBrand.Sub, FontSize = 11, Margin = new Thickness(2, 0, 0, 2) };
                Grid.SetColumn(cap, c + 1);
                _grid.Children.Add(cap);
            }
            var corner = new TextBlock { Text = "폭(mm)", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
            Grid.SetRow(corner, 1);
            _grid.Children.Add(corner);
            for (int c = 0; c < _t.Cols; c++)
            {
                var wb = new TextBox { Height = 24, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 6),
                    Text = _t.ColW[c].ToString("0.##", CultureInfo.InvariantCulture), ToolTip = "이 열의 폭(종이 mm)" };
                wb.TextChanged += (_, _) => { if (!_building) Preview(); };
                Grid.SetRow(wb, 1);
                Grid.SetColumn(wb, c + 1);
                _grid.Children.Add(wb);
                _wBoxes.Add(wb);
            }
            for (int r = 0; r < _t.Rows.Count; r++)
            {
                _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var no = new TextBlock { Text = (r + 1).ToString(CultureInfo.InvariantCulture), Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 4) };
                Grid.SetRow(no, r + 2);
                _grid.Children.Add(no);
                var line = new List<TextBox>();
                for (int c = 0; c < _t.Cols; c++)
                {
                    var cell = _t.Rows[r][c];
                    var tb = new TextBox { Height = 26, Margin = new Thickness(0, 0, 4, 4), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 4, 0), AllowDrop = true };
                    Show(tb, cell.Key, cell.Text);
                    int rr = r, cc = c;
                    tb.GotKeyboardFocus += (_, _) => { _curR = rr; _curC = cc; _state.Text = $"고른 칸: {rr + 1}줄 {cc + 1}열"; };
                    tb.TextChanged += (_, _) => { if (!_building) Preview(); };
                    tb.PreviewKeyDown += (_, e) =>
                    {
                        if (tb.Tag is string && (e.Key == Key.Delete || e.Key == Key.Back)) { Show(tb, "", ""); Preview(); e.Handled = true; }
                    };
                    DragEventHandler over = (_, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                    tb.PreviewDragEnter += over;
                    tb.PreviewDragOver += over;
                    tb.PreviewDrop += (_, e) =>
                    {
                        if (e.Data.GetData(DragFormat) is string key) { Place(rr, cc, key); tb.Focus(); }
                        e.Handled = true;
                    };
                    Grid.SetRow(tb, r + 2);
                    Grid.SetColumn(tb, c + 1);
                    _grid.Children.Add(tb);
                    line.Add(tb);
                }
                _cells.Add(line);
            }
        }
        finally { _building = false; }
        _state.Text = _t.Rows.Count == 0 ? "줄 없음 → [행 추가]" : $"고른 칸: {_curR + 1}줄 {_curC + 1}열";
        Preview();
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
