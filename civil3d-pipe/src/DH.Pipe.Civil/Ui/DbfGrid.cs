using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «아까 엑셀 형태로 DBF 편집기 구현한 거 여기에 반영»] 엑셀처럼 고치는 속성 표 — 관망해석 작성기의 «DBF 속성편집기»가 쓴다
/// (노선 가져오기 창의 표와 같은 꼴: 칸 단위 고르기 · 여러 칸에 한 번에 · 붙여 넣기 · 방향키 · 채우기 손잡이 · 열 제목 오른쪽 단추 = 필터).
/// 앞쪽의 «고정 열»은 못 고친다(첫 고정 열 = 줄의 열쇠). 값이 바뀌면 <see cref="Changed"/> · 줄 바탕색은 <see cref="RowTint"/>.
/// </summary>
internal sealed class DbfGrid : Grid
{
    private readonly DataGrid _grid = new();
    private readonly Canvas _overlay = new() { Background = null, ClipToBounds = true };
    private readonly Border _handle = new() { Width = 8, Height = 8, Background = PipeUi.Ink, BorderBrush = PipeUi.View, BorderThickness = new Thickness(1), Cursor = Cursors.Cross, Visibility = Visibility.Collapsed, ToolTip = "끌어서 채우기" };
    private readonly System.Windows.Shapes.Rectangle _dragBox = new() { Stroke = PipeUi.Ink, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 }, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Dictionary<string, HashSet<string>> _filters = new();
    private bool _editing, _dragging, _busy;
    private int _dragTo = -1, _fixed;
    /// <summary>★[JACK 1204 «컨트롤 Z 로 되돌리기가 안 먹어»] 고치기 전의 값(표 전체 · 최근 30번). 표를 새로 채우면(Load) 비운다.</summary>
    private readonly List<string[][]> _undo = new();
    private const int UndoMax = 30;

    internal DataTable Table { get; private set; } = new();
    /// <summary>열 이름(고정 열 포함 · 표의 차례).</summary>
    internal List<string> Heads { get; } = new();
    internal int FixedCount => _fixed;
    /// <summary>칸의 값이 바뀜(고침 · 붙여 넣기 · 채우기 · 지우기).</summary>
    internal event Action? Changed;
    /// <summary>열을 지워 달라(열 제목 메뉴) — 받는 쪽이 자료에서 빼고 다시 채운다.</summary>
    internal event Action<List<string>>? DeleteAsked;
    /// <summary>고른 칸이 바뀜 — 지금 칸의 줄 열쇠(첫 고정 열의 값).</summary>
    internal event Action<string>? RowPicked;
    /// <summary>★[JACK 1204 «목록에서 덮어서 다중 선택했으면 뷰도 다중 선택된 채로»] 고른 칸들이 걸친 줄 모두(첫 칸 값 · 표의 차례대로).</summary>
    internal event Action<List<string>>? RowsPicked;
    internal event Action? FilterChanged;
    internal Func<DataRow, Brush?>? RowTint;
    internal Action<string, bool>? Tell;
    internal bool HasFilter => _filters.Count > 0;

    internal DbfGrid()
    {
        _grid.AutoGenerateColumns = false; _grid.CanUserAddRows = false; _grid.CanUserDeleteRows = false; _grid.CanUserSortColumns = false; _grid.CanUserReorderColumns = false;
        _grid.SelectionUnit = DataGridSelectionUnit.Cell; _grid.SelectionMode = DataGridSelectionMode.Extended; _grid.ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column; _grid.GridLinesVisibility = DataGridGridLinesVisibility.All; _grid.VerticalGridLinesBrush = PipeUi.Line;
        _grid.Background = PipeUi.View; _grid.RowBackground = PipeUi.Field; _grid.AlternatingRowBackground = PipeUi.Card; _grid.Foreground = PipeUi.Ink; _grid.BorderBrush = PipeUi.Line;
        _grid.HorizontalGridLinesBrush = PipeUi.Line; _grid.RowHeight = 24; _grid.FontSize = 12; _grid.EnableRowVirtualization = true; _grid.EnableColumnVirtualization = true;
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(Control.BackgroundProperty, PipeUi.Card)); hs.Setters.Add(new Setter(Control.ForegroundProperty, PipeUi.Sub));
        hs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 4, 6, 4))); hs.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        hs.Setters.Add(new Setter(Control.BorderBrushProperty, PipeUi.Line)); hs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        hs.Setters.Add(new EventSetter(MouseRightButtonUpEvent, new MouseButtonEventHandler(HeaderMenu)));
        _grid.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0))); cs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4, 0, 4, 0)));
        var sel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Control.BackgroundProperty, PipeUi.Tint)); sel.Setters.Add(new Setter(Control.ForegroundProperty, PipeUi.Ink));
        cs.Triggers.Add(sel);
        _grid.CellStyle = cs;
        _grid.LoadingRow += (_, e) => Paint(e.Row);
        _grid.BeginningEdit += (_, _) => _editing = true;
        _grid.CellEditEnding += (_, e) =>
        {
            _editing = false;
            if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox tb) return;
            string text = tb.Text;
            // 칸의 값은 이 뒤에 표에 들어간다 → 지금이 고치기 전
            if (!(e.Row.Item is DataRowView erv && e.Column != null && (erv.Row[e.Column.DisplayIndex] as string ?? "") == text && _grid.SelectedCells.Count <= 1)) Remember();
            // 여러 칸을 고른 채 쳤으면 고른 칸 모두에 같은 값(엑셀의 Ctrl+Enter)
            Dispatcher.BeginInvoke(new Action(() => { if (_grid.SelectedCells.Count > 1) FillSelected(text); Done(); }));
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            if (_editing)
            {
                // 치는 중: 위 · 아래 = 넣고 그쪽 칸 / 왼쪽 · 오른쪽 = 글의 끝에 닿았을 때 넣고 옆 칸
                var tbx = Keyboard.FocusedElement as TextBox;
                int dr = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
                int dc = e.Key == Key.Left && (tbx == null || (tbx.CaretIndex == 0 && tbx.SelectionLength == 0)) ? -1
                       : e.Key == Key.Right && (tbx == null || (tbx.CaretIndex >= tbx.Text.Length && tbx.SelectionLength == 0)) ? 1 : 0;
                if (dr == 0 && dc == 0) return;
                e.Handled = true;
                try { _grid.CommitEdit(DataGridEditingUnit.Cell, true); } catch { }
                MoveCell(dr, dc);
                return;
            }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (e.Key == Key.Delete) { e.Handled = true; Remember(); FillSelected(""); Done(); }
            else if (ctrl && e.Key == Key.V) { e.Handled = true; Paste(); }
            else if (ctrl && e.Key == Key.Z) { e.Handled = true; Undo(); }
        };
        _grid.SelectedCellsChanged += (_, _) =>
        {
            PlaceHandle();
            if (_grid.CurrentCell.Item is DataRowView rv || (_grid.SelectedCells.Count > 0 && (rv = (_grid.SelectedCells[0].Item as DataRowView)!) != null))
                try { RowPicked?.Invoke(rv.Row[0] as string ?? ""); } catch { }
            if (RowsPicked != null)
            {
                var rows = new List<DataRowView>();
                foreach (var cell in _grid.SelectedCells) if (cell.Item is DataRowView r && !rows.Contains(r)) rows.Add(r);
                rows.Sort((a, b) => _grid.Items.IndexOf(a).CompareTo(_grid.Items.IndexOf(b)));
                try { RowsPicked.Invoke(rows.Select(r => r.Row[0] as string ?? "").ToList()); } catch { }
            }
        };
        _grid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => PlaceHandle()));
        _grid.SizeChanged += (_, _) => PlaceHandle();
        _handle.MouseLeftButtonDown += (_, e) => { if (SelBlock() == null) return; _dragging = true; _dragTo = -1; _handle.CaptureMouse(); e.Handled = true; };
        _handle.MouseMove += (_, e) => { if (_dragging) DragMove(e.GetPosition(_grid)); };
        _handle.MouseLeftButtonUp += (_, e) => { if (!_dragging) return; _dragging = false; _handle.ReleaseMouseCapture(); _dragBox.Visibility = Visibility.Collapsed; e.Handled = true; DragFill(); };
        _overlay.Children.Add(_dragBox); _overlay.Children.Add(_handle);
        Children.Add(PipeUi.Frame(_grid));
        Children.Add(_overlay);
    }

    /// <summary>표를 채운다 — heads 의 앞 fixedCount 개는 못 고치는 열. 열 이름이 같으면 필터는 지킨다.</summary>
    internal void Load(IReadOnlyList<string> heads, int fixedCount, IEnumerable<string[]> rows)
    {
        _fixed = fixedCount;
        Heads.Clear(); Heads.AddRange(heads);
        var t = new DataTable();
        foreach (string h in heads) { string n = h; while (t.Columns.Contains(n)) n += "_"; t.Columns.Add(n, typeof(string)); }
        foreach (var r in rows) { var dr = t.NewRow(); for (int i = 0; i < heads.Count && i < r.Length; i++) dr[i] = r[i]; t.Rows.Add(dr); }
        Table = t;
        _undo.Clear();      // 다른 표(열 · 줄이 바뀜) — 앞의 기록은 맞지 않는다
        // 열은 «자리 번호»로 묶는다 — 열 이름에 «.» · «/» · 빈칸이 있어도 값이 보이고 고쳐지게
        _grid.Columns.Clear();
        for (int i = 0; i < heads.Count; i++)
        {
            bool ro = i < fixedCount;
            var col = new DataGridTextColumn
            {
                Header = heads[i], IsReadOnly = ro, MinWidth = 46,
                Binding = new Binding("[" + i.ToString(CultureInfo.InvariantCulture) + "]") { Mode = ro ? BindingMode.OneWay : BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            };
            if (ro) col.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(UIElement.OpacityProperty, 0.7) } };
            _grid.Columns.Add(col);
        }
        _grid.ItemsSource = t.DefaultView;
        foreach (string gone in _filters.Keys.Where(k => !heads.Contains(k)).ToList()) _filters.Remove(gone);
        ApplyFilter(false);
    }

    /// <summary>지금 고른 칸들이 있는 열(고칠 수 있는 열만).</summary>
    internal List<string> SelectedHeads()
    {
        var names = new List<string>();
        foreach (var cell in _grid.SelectedCells)
            if (cell.Column?.Header is string n && cell.Column.DisplayIndex >= _fixed && !names.Contains(n)) names.Add(n);
        return names;
    }

    internal void ClearFilter() { _filters.Clear(); ApplyFilter(); }

    /// <summary>보이는 줄의 바탕색을 다시 칠한다(값이 바뀐 뒤).</summary>
    internal void Repaint()
    {
        foreach (var item in _grid.Items)
            if (_grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row) Paint(row);
    }

    private void Paint(DataGridRow row)
    {
        Brush? b = null;
        try { if (row.Item is DataRowView rv) b = RowTint?.Invoke(rv.Row); } catch { }
        if (b != null)
        {
            row.Background = b;
            // 밝은 바탕(노랑)에는 검은 글 · 짙은 바탕(빨강)에는 흰 글
            var c = (b as SolidColorBrush)?.Color ?? Colors.Black;
            row.Foreground = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150 ? Brushes.Black : Brushes.White;
        }
        else { row.ClearValue(Control.BackgroundProperty); row.ClearValue(Control.ForegroundProperty); }
    }

    private void Done() { Repaint(); try { Changed?.Invoke(); } catch (Exception ex) { Tell?.Invoke("못 함 — " + ex.Message, true); } }

    // ───────────────────────────────────────────────────────── 되돌리기(Ctrl+Z)
    /// <summary>고치기 직전의 값을 적어 둔다(채우기 · 붙여 넣기 · 지우기 · 칸 고치기 앞에서).</summary>
    private void Remember()
    {
        var snap = new string[Table.Rows.Count][];
        for (int i = 0; i < snap.Length; i++)
        {
            var dr = Table.Rows[i];
            var row = new string[Table.Columns.Count];
            for (int c = 0; c < row.Length; c++) row[c] = dr[c] as string ?? "";
            snap[i] = row;
        }
        _undo.Add(snap);
        if (_undo.Count > UndoMax) _undo.RemoveAt(0);
    }

    /// <summary>마지막으로 고치기 전으로 되돌린다.</summary>
    private void Undo()
    {
        if (_undo.Count == 0) { Tell?.Invoke("되돌릴 것 없음", false); return; }
        var snap = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        if (snap.Length != Table.Rows.Count || (snap.Length > 0 && snap[0].Length != Table.Columns.Count)) { _undo.Clear(); Tell?.Invoke("표가 바뀌어 되돌릴 수 없음", true); return; }
        int n = 0;
        _busy = true;
        try
        {
            for (int i = 0; i < snap.Length; i++)
            {
                var dr = Table.Rows[i];
                for (int c = _fixed; c < snap[i].Length; c++)
                    if ((dr[c] as string ?? "") != snap[i][c]) { dr[c] = snap[i][c]; n++; }
            }
        }
        finally { _busy = false; }
        Done();
        Tell?.Invoke(n > 0 ? $"되돌림 — {n:N0}칸" : "되돌림", false);
    }

    // ───────────────────────────────────────────────────────── 보이는 줄의 차례(필터가 걸려 있으면 표의 차례와 다르다)
    private int ViewIndex(DataRowView rv) { var v = Table.DefaultView; for (int i = 0; i < v.Count; i++) if (ReferenceEquals(v[i].Row, rv.Row)) return i; return -1; }

    private (int R0, int R1, int C0, int C1)? SelBlock()
    {
        int r0 = int.MaxValue, r1 = -1, c0 = int.MaxValue, c1 = -1;
        foreach (var cell in _grid.SelectedCells)
        {
            if (cell.Item is not DataRowView rv || cell.Column == null) continue;
            int r = ViewIndex(rv), c = cell.Column.DisplayIndex;
            if (r < 0) continue;
            r0 = Math.Min(r0, r); r1 = Math.Max(r1, r); c0 = Math.Min(c0, c); c1 = Math.Max(c1, c);
        }
        return r1 < 0 ? null : (r0, r1, c0, c1);
    }

    private Rect? CellRect(int viewRow, int col)
    {
        try
        {
            if (viewRow < 0 || viewRow >= Table.DefaultView.Count || col < 0 || col >= _grid.Columns.Count) return null;
            if (_grid.ItemContainerGenerator.ContainerFromItem(Table.DefaultView[viewRow]) is not DataGridRow row) return null;
            if (_grid.Columns[col].GetCellContent(row)?.Parent is not FrameworkElement cell) return null;
            var p = cell.TransformToVisual(_overlay).Transform(new Point(0, 0));
            return new Rect(p.X, p.Y, cell.ActualWidth, cell.ActualHeight);
        }
        catch { return null; }
    }

    private void PlaceHandle()
    {
        if (_dragging) return;
        var b = SelBlock();
        var rc = b == null ? null : CellRect(b.Value.R1, b.Value.C1);
        bool editable = b != null && b.Value.C1 >= _fixed;
        if (rc == null || !editable) { _handle.Visibility = Visibility.Collapsed; return; }
        Canvas.SetLeft(_handle, rc.Value.Right - 5); Canvas.SetTop(_handle, rc.Value.Bottom - 5);
        _handle.Visibility = Visibility.Visible;
    }

    private void DragMove(Point at)
    {
        var b = SelBlock();
        if (b == null) return;
        int row = -1;
        if (VisualTreeHelper.HitTest(_grid, at)?.VisualHit is DependencyObject hit)
        {
            DependencyObject? d = hit;
            while (d != null && d is not DataGridRow) d = VisualTreeHelper.GetParent(d);
            if (d is DataGridRow dr && dr.Item is DataRowView rv) row = ViewIndex(rv);
        }
        if (row < 0) return;
        _dragTo = row;
        int top = Math.Min(row, b.Value.R0), bottom = Math.Max(row, b.Value.R1);
        var a = CellRect(top, b.Value.C0); var z = CellRect(bottom, b.Value.C1);
        if (a == null || z == null) { _dragBox.Visibility = Visibility.Collapsed; return; }
        Canvas.SetLeft(_dragBox, a.Value.Left); Canvas.SetTop(_dragBox, a.Value.Top);
        _dragBox.Width = Math.Max(0, z.Value.Right - a.Value.Left); _dragBox.Height = Math.Max(0, z.Value.Bottom - a.Value.Top);
        _dragBox.Visibility = Visibility.Visible;
    }

    /// <summary>끌어다 놓은 줄까지 채운다 — 고른 줄들의 값을 차례로 되풀이(위로 끌면 위쪽으로).</summary>
    private void DragFill()
    {
        var b = SelBlock();
        if (b == null || _dragTo < 0) { PlaceHandle(); return; }
        var (r0, r1, c0, c1) = b.Value;
        int n = r1 - r0 + 1, put = 0;
        var view = Table.DefaultView;
        IEnumerable<int> targets = _dragTo > r1 ? Enumerable.Range(r1 + 1, _dragTo - r1) : _dragTo < r0 ? Enumerable.Range(_dragTo, r0 - _dragTo) : Enumerable.Empty<int>();
        if (_dragTo > r1 || _dragTo < r0) Remember();
        foreach (int r in targets)
        {
            int src = _dragTo > r1 ? r0 + (r - r0) % n : r1 - (r1 - r) % n;
            for (int c = Math.Max(c0, _fixed); c <= c1; c++) { view[r].Row[c] = view[src].Row[c]; put++; }
        }
        if (put > 0)
        {
            int top = Math.Min(_dragTo, r0), bottom = Math.Max(_dragTo, r1);
            _grid.SelectedCells.Clear();
            for (int r = top; r <= bottom; r++) for (int c = c0; c <= c1; c++) _grid.SelectedCells.Add(new DataGridCellInfo(view[r], _grid.Columns[c]));
            Done();
            Tell?.Invoke($"{put:N0}칸 채움", false);
        }
        _dragTo = -1;
        PlaceHandle();
    }

    // ───────────────────────────────────────────────────────── 필터
    private static string ColRef(string name) => "[" + name.Replace("\\", "\\\\").Replace("]", "\\]") + "]";

    private void ApplyFilter(bool tell = true)
    {
        var parts = new List<string>();
        foreach (var (col, vals) in _filters)
        {
            if (!Table.Columns.Contains(col) || vals.Count == 0) continue;
            var ors = new List<string>();
            var named = vals.Where(v => v.Length > 0).Select(v => "'" + v.Replace("'", "''") + "'").ToList();
            if (named.Count > 0) ors.Add($"{ColRef(col)} IN ({string.Join(",", named)})");
            if (vals.Contains("")) ors.Add($"({ColRef(col)} IS NULL OR {ColRef(col)} = '')");
            parts.Add("(" + string.Join(" OR ", ors) + ")");
        }
        try { Table.DefaultView.RowFilter = string.Join(" AND ", parts); }
        catch (Exception ex) { Table.DefaultView.RowFilter = ""; _filters.Clear(); Tell?.Invoke("필터를 못 검 — " + ex.Message, true); }
        try { FilterChanged?.Invoke(); } catch { }
        if (tell) Tell?.Invoke(_filters.Count == 0 ? "필터 없음" : $"필터 {_filters.Count}개 — {Table.DefaultView.Count:N0}줄", false);
        Dispatcher.BeginInvoke(new Action(PlaceHandle), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void HeaderMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.DataGridColumnHeader h || h.Column == null) return;
        string name = h.Column.Header as string ?? "";
        if (!Table.Columns.Contains(name)) return;
        var m = new ContextMenu();
        int ci = Table.Columns.IndexOf(name);
        var values = Table.Rows.Cast<DataRow>().Select(r => (r[ci] as string ?? "").Trim()).GroupBy(v => v).OrderBy(g => g.Key.Length == 0 ? 0 : 1).ThenBy(g => NetImport.Number(g.Key)).ThenBy(g => g.Key).ToList();
        m.Items.Add(new MenuItem { Header = $"필터 — «{name}»의 값", IsEnabled = false });
        _filters.TryGetValue(name, out var on);
        foreach (var g in values.Take(40))
        {
            string v = g.Key;
            var it = new MenuItem { Header = (v.Length == 0 ? "(빈 칸)" : v) + $"  · {g.Count():N0}", IsCheckable = true, IsChecked = on != null && on.Contains(v), StaysOpenOnClick = true };
            it.Click += (_, _) =>
            {
                if (!_filters.TryGetValue(name, out var set)) _filters[name] = set = new HashSet<string>();
                if (it.IsChecked) set.Add(v); else set.Remove(v);
                if (set.Count == 0) _filters.Remove(name);
                ApplyFilter();
            };
            m.Items.Add(it);
        }
        if (values.Count > 40) m.Items.Add(new MenuItem { Header = $"… 값이 {values.Count - 40:N0}가지 더 있음", IsEnabled = false });
        if (on != null)
        {
            var off = new MenuItem { Header = "이 열의 필터 풀기" };
            off.Click += (_, _) => { _filters.Remove(name); ApplyFilter(); };
            m.Items.Add(off);
        }
        if (h.Column.DisplayIndex >= _fixed)
        {
            m.Items.Add(new Separator());
            var del = new MenuItem { Header = "열 삭제" };
            del.Click += (_, _) => DeleteAsked?.Invoke(new List<string> { name });
            m.Items.Add(del);
        }
        m.PlacementTarget = h; m.IsOpen = true;
        e.Handled = true;
    }

    // ───────────────────────────────────────────────────────── 칸 옮기기 · 채우기 · 붙여 넣기
    private void MoveCell(int dr, int dc)
    {
        var cur = _grid.CurrentCell;
        if (cur.Item is not DataRowView rv || cur.Column == null || Table.DefaultView.Count == 0) return;
        int r = Math.Clamp(ViewIndex(rv) + dr, 0, Table.DefaultView.Count - 1), c = Math.Clamp(cur.Column.DisplayIndex + dc, 0, _grid.Columns.Count - 1);
        var item = Table.DefaultView[r];
        var info = new DataGridCellInfo(item, _grid.Columns[c]);
        _grid.SelectedCells.Clear();
        _grid.SelectedCells.Add(info);
        _grid.CurrentCell = info;
        _grid.ScrollIntoView(item, _grid.Columns[c]);
        _grid.Focus();
    }

    private void FillSelected(string text)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            foreach (var cell in _grid.SelectedCells)
            {
                if (cell.Item is not DataRowView rv || cell.Column == null || cell.Column.IsReadOnly) continue;
                rv.Row[cell.Column.DisplayIndex] = text;
            }
        }
        finally { _busy = false; }
    }

    /// <summary>붙여 넣기 — 값 하나면 고른 칸 모두에, 여러 칸(엑셀에서 복사한 것)이면 고른 칸의 왼쪽 위부터 그 꼴대로.</summary>
    private void Paste()
    {
        string clip = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        if (clip.Length == 0 || _grid.SelectedCells.Count == 0) return;
        Remember();
        var lines = clip.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToList();
        if (lines.Count == 1 && lines[0].Length == 1) FillSelected(lines[0][0]);
        else
        {
            var b = SelBlock();
            if (b == null) return;
            int put = 0;
            for (int i = 0; i < lines.Count && b.Value.R0 + i < Table.DefaultView.Count; i++)
                for (int j = 0; j < lines[i].Length && b.Value.C0 + j < _grid.Columns.Count; j++)
                {
                    if (_grid.Columns[b.Value.C0 + j].IsReadOnly) continue;
                    Table.DefaultView[b.Value.R0 + i].Row[b.Value.C0 + j] = lines[i][j]; put++;
                }
            Tell?.Invoke($"{put:N0}칸에 붙여 넣음", false);
        }
        Done();
    }
}
