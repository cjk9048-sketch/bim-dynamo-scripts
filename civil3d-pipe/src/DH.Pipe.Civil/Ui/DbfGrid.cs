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
    // ★[JACK 1214 «필터에서 연장 같은 경우 수식으로 >100 이런 식으로»] 열마다 수식 필터(글 그대로 — «>100» · «100~200» · «>10 <30»)
    private readonly Dictionary<string, string> _exprs = new();
    /// <summary>★[JACK 1214 «DBF 편집기가 자료가 많으면 느려져 — 최적화»] 필터 결과를 줄마다 적어 두는 숨은 열(«1» = 보임) — 표 맨 뒤 · 화면 · 열 이름 목록에는 없음.
    /// (전: 값 수천 개를 늘어놓은 식을 표가 줄마다 풀었다 — 체크 하나에 1초쯤)</summary>
    private const string FltCol = "\u0001flt";
    // 줄 → 보이는 차례(필터 · 정렬 · 줄 수가 바뀌면 다시 만든다). 전: 고른 칸마다 표 전체를 훑어 전체 선택(Ctrl+A)에서 멈췄다(8천 줄 × 20열 × 8천)
    private Dictionary<DataRow, int>? _viewIx; private int _viewIxCount = -1; private DataView? _viewIxOf;
    // ★[JACK 1207 «엑셀처럼 필터 · 찾기 · 열 추가 · 삭제는 마우스 오른쪽 단추 · 열 제목을 끌어 앞뒤로»] 찾기 줄 · 필터 창 · 이름 적는 창
    private readonly DockPanel _bar = new() { Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
    private readonly TextBox _find = Box(190, "찾을 글 — Enter = 다음 · Shift+Enter = 앞 · Esc = 지움 (Ctrl+F)");
    private readonly TextBlock _findCount = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Border _filterOff;
    private readonly System.Windows.Controls.Primitives.Popup _pop = new() { StaysOpen = false, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
    private readonly List<(int R, int C)> _hits = new();
    private int _hitAt = -1;
    private bool _hitsOld = true;
    private List<FItem> _fItems = new();
    private ListBox? _fList;
    private TextBox? _fSearch;
    private string _fName = "";

    private sealed class FItem
    {
        public string Key { get; set; } = "";
        public string Text { get; set; } = "";
        public bool On { get; set; }
    }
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
    /// <summary>열을 넣어 달라(오른쪽 단추 메뉴) — 이름 · 넣을 자리(고칠 수 있는 열들 가운데 몇 번째 앞 · 0 = 맨 앞). 받는 쪽이 자료에 더하고 다시 채운다. 안 받으면 메뉴에 안 나온다.</summary>
    internal event Action<string, int>? InsertAsked;
    /// <summary>열 제목을 끌어 차례를 바꿈 — 고칠 수 있는 열들의 새 차례(표는 이미 그 차례로 다시 채워짐).</summary>
    internal event Action<List<string>>? OrderChanged;
    /// <summary>고른 칸이 바뀜 — 지금 칸의 줄 열쇠(첫 고정 열의 값).</summary>
    internal event Action<string>? RowPicked;
    /// <summary>★[JACK 1204 «목록에서 덮어서 다중 선택했으면 뷰도 다중 선택된 채로»] 고른 칸들이 걸친 줄 모두(첫 칸 값 · 표의 차례대로).</summary>
    internal event Action<List<string>>? RowsPicked;
    internal event Action? FilterChanged;
    /// <summary>★[JACK 1214 «모든 DBF 속성편집기에서 필터나 다중 · 개별 선택 후 마우스 오른쪽 버튼에 도면에서 객체 선택하기»] 줄 열쇠(첫 열) 목록 — 듣는 쪽이 도면 객체를 찾아 고른다.</summary>
    internal event Action<List<string>>? SelectAsked;
    internal Func<DataRow, Brush?>? RowTint;
    /// <summary>
    /// ★[JACK 1210 «필터에 색상으로 필터 기능도 — 구경이 없거나 관재질이 없는 걸 필터 걸 수 있게»] 줄 색의 이름(색 · 뜻) — 주면 필터 창에 «색으로 필터»가 뜬다.
    /// 줄마다의 색 이름은 표 맨 뒤의 숨은 열(TintCol — 화면 · 열 이름 목록에는 없음)에 적어 두고 값이 바뀔 때마다 다시 잰다.
    /// </summary>
    internal List<(Brush Brush, string Name)> TintNames { get; } = new();
    private const string TintCol = "\u0001tint";
    private HashSet<string>? _tintFilter;
    private string TintKey(DataRow r)
    {
        Brush? b = null;
        try { b = RowTint?.Invoke(r); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (b == null) return "";
        foreach (var (br, name) in TintNames) if (ReferenceEquals(br, b)) return name;
        return "";
    }
    /// <summary>숨은 색 열을 지금 값으로(바뀐 줄만 적음).</summary>
    private void UpdateTints()
    {
        if (TintNames.Count == 0 || !Table.Columns.Contains(TintCol)) return;
        int ti = Table.Columns.IndexOf(TintCol);
        foreach (DataRow r in Table.Rows) { string k = TintKey(r); if ((r[ti] as string ?? "") != k) r[ti] = k; }
    }
    private void SetTintFilter(string? name)
    {
        _pop.IsOpen = false;
        UpdateTints();
        _tintFilter = name == null ? null : new HashSet<string> { name };
        ApplyFilter();
    }
    internal Action<string, bool>? Tell;
    internal bool HasFilter => _filters.Count > 0 || _exprs.Count > 0 || _tintFilter != null;
    /// <summary>보기만 하는 표(칸을 못 고침).</summary>
    internal bool ViewOnly { get => _grid.IsReadOnly; set => _grid.IsReadOnly = value; }

    internal DbfGrid()
    {
        _grid.AutoGenerateColumns = false; _grid.CanUserAddRows = false; _grid.CanUserDeleteRows = false; _grid.CanUserSortColumns = false; _grid.CanUserReorderColumns = true;
        _grid.SelectionUnit = DataGridSelectionUnit.Cell; _grid.SelectionMode = DataGridSelectionMode.Extended; _grid.ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column; _grid.GridLinesVisibility = DataGridGridLinesVisibility.All; _grid.VerticalGridLinesBrush = PipeUi.Line;
        _grid.Background = PipeUi.View; _grid.RowBackground = PipeUi.Field; _grid.AlternatingRowBackground = PipeUi.Card; _grid.Foreground = PipeUi.Ink; _grid.BorderBrush = PipeUi.Line;
        _grid.HorizontalGridLinesBrush = PipeUi.Line; _grid.RowHeight = 24; _grid.FontSize = 12; _grid.EnableRowVirtualization = true; _grid.EnableColumnVirtualization = true;
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(Control.BackgroundProperty, PipeUi.Card)); hs.Setters.Add(new Setter(Control.ForegroundProperty, PipeUi.Sub));
        hs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 4, 6, 4))); hs.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        hs.Setters.Add(new Setter(Control.BorderBrushProperty, PipeUi.Line)); hs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        hs.Setters.Add(new EventSetter(MouseRightButtonUpEvent, new MouseButtonEventHandler(HeaderMenu)));
        // 열 제목 = 이름 + 오른쪽의 ▾(엑셀의 필터 단추 — 걸려 있으면 색이 바뀜)
        hs.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        var hd = new FrameworkElementFactory(typeof(DockPanel));
        var hb = new FrameworkElementFactory(typeof(Border));
        hb.SetValue(DockPanel.DockProperty, Dock.Right); hb.SetValue(Border.BackgroundProperty, Brushes.Transparent); hb.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
        hb.SetValue(Border.PaddingProperty, new Thickness(3, 0, 3, 0)); hb.SetValue(FrameworkElement.CursorProperty, Cursors.Hand); hb.SetValue(FrameworkElement.ToolTipProperty, "필터 · 정렬"); hb.SetValue(FrameworkElement.TagProperty, "flt");
        hb.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(FilterDown));
        hb.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(FilterClick));
        hb.AddHandler(LoadedEvent, new RoutedEventHandler((s, _) => MarkOne(s as Border)));
        var ha = new FrameworkElementFactory(typeof(TextBlock));
        ha.SetValue(TextBlock.TextProperty, "▾"); ha.SetValue(TextBlock.FontSizeProperty, 11.0); ha.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        hb.AppendChild(ha);
        var ht = new FrameworkElementFactory(typeof(TextBlock));
        ht.SetBinding(TextBlock.TextProperty, new Binding()); ht.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        hd.AppendChild(hb); hd.AppendChild(ht);
        hs.Setters.Add(new Setter(ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = hd }));
        _grid.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0))); cs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4, 0, 4, 0)));
        var sel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Control.BackgroundProperty, PipeUi.Tint)); sel.Setters.Add(new Setter(Control.ForegroundProperty, PipeUi.Ink));
        cs.Triggers.Add(sel);
        cs.Setters.Add(new EventSetter(MouseRightButtonUpEvent, new MouseButtonEventHandler(CellMenu)));
        _grid.CellStyle = cs;
        _grid.ColumnReordered += (_, _) => Dispatcher.BeginInvoke(new Action(Reordered));
        _grid.LoadingRow += (_, e) => Paint(e.Row);
        // ★[JACK 1208 «필터 상태에서 다중 셀 선택하고 키보드로 값을 치면 선택된 것들만 일괄로»] 치기 시작할 때 고른 칸을 적어 둔다 —
        //   Enter 로 넣으면 선택이 아래 칸 하나로 바뀌고, 필터가 걸린 열의 값을 바꾸면 그 줄이 필터에서 빠져 «고른 칸 목록»이 도중에 달라진다(전: 일부만 바뀌거나 안 바뀜)
        _grid.BeginningEdit += (_, _) => { _editing = true; _editSel = _grid.SelectedCells.Count > 1 ? Snapshot() : null; };
        _grid.CellEditEnding += (_, e) =>
        {
            _editing = false;
            var picked = _editSel; _editSel = null;
            if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox tb) return;
            string text = tb.Text;
            // 칸의 값은 이 뒤에 표에 들어간다 → 지금이 고치기 전
            if (!(e.Row.Item is DataRowView erv && e.Column != null && (erv.Row[e.Column.DisplayIndex] as string ?? "") == text && _grid.SelectedCells.Count <= 1 && !(picked is { Count: > 1 }))) Remember();      // [검토 1208 ⑫] 여러 칸을 고르고 쳤으면 늘 기록
            // 여러 칸을 고른 채 쳤으면 고른 칸 모두에 같은 값(엑셀의 Ctrl+Enter)
            //   고른 칸 = 치기 시작할 때 적어 둔 것(필터로 보이는 줄 가운데 고른 칸만 — 숨은 줄은 고른 칸에 들어 있지 않다)
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (picked is { Count: > 1 }) { int n = Fill(picked, text); int left = Table.DefaultView.Count; Tell?.Invoke($"고른 {n:N0}칸에 «{text}»" + (_filters.Count > 0 ? $" · 필터에 남은 줄 {left:N0}" : ""), false); }
                else if (_grid.SelectedCells.Count > 1) FillSelected(text);
                Done();
            }));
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
                try { _grid.CommitEdit(DataGridEditingUnit.Cell, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                MoveCell(dr, dc);
                return;
            }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.F) { e.Handled = true; _find.Focus(); _find.SelectAll(); return; }
            if (e.Key == Key.F3) { e.Handled = true; FindStep((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); return; }
            if (e.Key == Key.Delete) { e.Handled = true; Remember(); FillSelected(""); Done(); }
            else if (ctrl && e.Key == Key.V) { e.Handled = true; Paste(); }
            else if (ctrl && e.Key == Key.Z) { e.Handled = true; Undo(); }
        };
        _grid.SelectedCellsChanged += (_, _) =>
        {
            PlaceHandle();
            if (_grid.CurrentCell.Item is DataRowView rv || (_grid.SelectedCells.Count > 0 && (rv = (_grid.SelectedCells[0].Item as DataRowView)!) != null))
                try { RowPicked?.Invoke(rv.Row[0] as string ?? ""); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (RowsPicked != null)
            {
                // [JACK 1214] 줄 모으기 = 집합 · 차례 = 줄 번호 사전(전: 칸마다 목록 훑기 + 정렬할 때마다 표 훑기)
                var seenRows = new HashSet<DataRow>(); var rows = new List<DataRowView>();
                foreach (var cell in _grid.SelectedCells) if (cell.Item is DataRowView r && seenRows.Add(r.Row)) rows.Add(r);
                var keyed = rows.Select(r => (R: r, I: ViewIndex(r))).OrderBy(q => q.I).Select(q => q.R).ToList();
                try { RowsPicked.Invoke(keyed.Select(r => r.Row[0] as string ?? "").ToList()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        };
        _grid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => PlaceHandle()));
        _grid.SizeChanged += (_, _) => PlaceHandle();
        _handle.MouseLeftButtonDown += (_, e) =>
        {
            if (SelBlock() == null) return;
            // ★[JACK 1210 «엑셀처럼 셀의 우측 하단 기즈모 더블클릭 시 아래 채움»] 두 번 누름 = 아래로 끝까지 채움(끌기는 그만둠)
            if (e.ClickCount == 2) { _dragging = false; _handle.ReleaseMouseCapture(); _dragBox.Visibility = Visibility.Collapsed; e.Handled = true; FillDown(); return; }
            _dragging = true; _dragTo = -1; _handle.CaptureMouse(); e.Handled = true;
        };
        _handle.MouseMove += (_, e) => { if (_dragging) DragMove(e.GetPosition(_grid)); };
        _handle.MouseLeftButtonUp += (_, e) => { if (!_dragging) return; _dragging = false; _handle.ReleaseMouseCapture(); _dragBox.Visibility = Visibility.Collapsed; e.Handled = true; DragFill(); };
        _overlay.Children.Add(_dragBox); _overlay.Children.Add(_handle);
        // 찾기 줄(위) — 찾기 칸 · 앞 · 다음 · 몇 번째 / 오른쪽 끝 = 필터 풀기(걸려 있을 때만)
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition());
        _bar.Children.Add(PipeUi.Lab("찾기")); _bar.Children.Add(_find);
        _bar.Children.Add(Chip("▲", "앞의 것(Shift+Enter)", () => FindStep(-1))); _bar.Children.Add(Chip("▼", "다음 것(Enter · F3)", () => FindStep(1)));
        _bar.Children.Add(_findCount);
        _filterOff = Chip("필터 풀기", "걸어 둔 필터를 모두 풂", ClearFilter);
        _filterOff.Visibility = Visibility.Collapsed; DockPanel.SetDock(_filterOff, Dock.Right);
        _bar.Children.Add(_filterOff);
        _find.TextChanged += (_, _) => { _hitsOld = true; _hitAt = -1; FindAll(); };
        _find.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; FindStep((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); }
            else if (e.Key == Key.Escape) { e.Handled = true; _find.Text = ""; _grid.Focus(); }
            else if (e.Key == Key.F3) { e.Handled = true; FindStep((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); }
        };
        var frame = PipeUi.Frame(_grid);
        SetRow(_bar, 0); SetRow(frame, 1); SetRow(_overlay, 1);
        Children.Add(_bar);
        Children.Add(frame);
        Children.Add(_overlay);
        Children.Add(_pop);
    }

    private static TextBox Box(double width, string tip) => new()
    {
        Width = width, Height = 24, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 4, 0), ToolTip = tip,
        Background = PipeUi.Field, Foreground = PipeUi.Ink, BorderBrush = PipeUi.Line, CaretBrush = PipeUi.Ink,
    };

    /// <summary>작은 글 단추(창의 큰 단추 꼴을 안 쓰는 것 — 찾기 줄 · 필터 창).</summary>
    private static Border Chip(string text, string tip, Action run, bool wide = false)
    {
        var b = new Border
        {
            Child = new TextBlock { Text = text, Foreground = PipeUi.Ink, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center },
            Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3),
            Margin = wide ? new Thickness(0, 0, 0, 4) : new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = tip, MinHeight = 24,
        };
        b.MouseEnter += (_, _) => b.Background = PipeUi.Tint;
        b.MouseLeave += (_, _) => b.Background = PipeUi.Card;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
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
        if (TintNames.Count > 0 && RowTint != null) { t.Columns.Add(TintCol, typeof(string)); int ti = t.Columns.Count - 1; foreach (DataRow dr in t.Rows) dr[ti] = TintKey(dr); }
        else _tintFilter = null;
        t.Columns.Add(FltCol, typeof(string));      // 필터 결과(숨은 열 — 맨 뒤)
        _viewIx = null;
        _undo.Clear();      // 다른 표(열 · 줄이 바뀜) — 앞의 기록은 맞지 않는다
        // 열은 «자리 번호»로 묶는다 — 열 이름에 «.» · «/» · 빈칸이 있어도 값이 보이고 고쳐지게
        _grid.Columns.Clear();
        for (int i = 0; i < heads.Count; i++)
        {
            bool ro = i < fixedCount;
            var col = new DataGridTextColumn
            {
                Header = heads[i], IsReadOnly = ro, MinWidth = 46, CanUserReorder = !ro, SortMemberPath = i.ToString(CultureInfo.InvariantCulture),      // (SortMemberPath = 표의 열 번호 — 끌어 옮긴 뒤 차례를 읽는 데 씀 · 정렬에는 안 씀)
                Binding = new Binding("[" + i.ToString(CultureInfo.InvariantCulture) + "]") { Mode = ro ? BindingMode.OneWay : BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            };
            if (ro) col.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(UIElement.OpacityProperty, 0.7) } };
            _grid.Columns.Add(col);
        }
        _grid.FrozenColumnCount = Math.Min(fixedCount, heads.Count);      // 못 고치는 앞 열은 옆으로 밀어도 남고 · 다른 열을 그 앞으로 못 끌어다 놓음
        _grid.ItemsSource = t.DefaultView;
        _hitsOld = true; _hitAt = -1;
        foreach (string gone in _filters.Keys.Where(k => !heads.Contains(k)).ToList()) _filters.Remove(gone);
        foreach (string gone in _exprs.Keys.Where(k => !heads.Contains(k)).ToList()) _exprs.Remove(gone);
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

    /// <summary>한 열에 «이 값들만 보기» 필터를 건다(값이 비면 그 열의 필터를 품).</summary>
    internal void SetFilter(string head, IReadOnlyCollection<string> keep, bool tell = false)
    {
        if (keep.Count == 0) _filters.Remove(head); else _filters[head] = new HashSet<string>(keep);
        ApplyFilter(tell);
    }
    internal void ClearFilter() { _filters.Clear(); _exprs.Clear(); _tintFilter = null; ApplyFilter(); }

    /// <summary>보이는 줄의 바탕색을 다시 칠한다(값이 바뀐 뒤).</summary>
    internal void Repaint()
    {
        foreach (var item in _grid.Items)
            if (_grid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row) Paint(row);
    }

    private void Paint(DataGridRow row)
    {
        Brush? b = null;
        try { if (row.Item is DataRowView rv) b = RowTint?.Invoke(rv.Row); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (b != null)
        {
            row.Background = b;
            // 밝은 바탕(노랑)에는 검은 글 · 짙은 바탕(빨강)에는 흰 글
            var c = (b as SolidColorBrush)?.Color ?? Colors.Black;
            row.Foreground = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150 ? Brushes.Black : Brushes.White;
        }
        else { row.ClearValue(Control.BackgroundProperty); row.ClearValue(Control.ForegroundProperty); }
    }

    private void Done() { _hitsOld = true; UpdateTints(); Repaint(); try { Changed?.Invoke(); } catch (Exception ex) { Tell?.Invoke("못 함 — " + ex.Message, true); } }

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
    private int ViewIndex(DataRowView rv)
    {
        var v = Table.DefaultView;
        if (_viewIx == null || !ReferenceEquals(_viewIxOf, v) || _viewIxCount != v.Count)
        {
            var map = new Dictionary<DataRow, int>(v.Count);
            for (int i = 0; i < v.Count; i++) map[v[i].Row] = i;
            _viewIx = map; _viewIxOf = v; _viewIxCount = v.Count;
        }
        return _viewIx.TryGetValue(rv.Row, out int ix) ? ix : -1;
    }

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

    /// <summary>
    /// ★[JACK 1210] 채우기 손잡이를 두 번 누름 — 엑셀처럼 아래로 채운다: 고른 칸(들)의 값을 차례로 되풀이해, 옆 열(왼쪽 · 없으면 오른쪽)에 값이 이어지는 줄까지
    /// (옆 열이 다 차 있으면 보이는 마지막 줄까지 · 필터로 숨은 줄은 안 건드림). 되돌리기(Ctrl+Z) 됨.
    /// </summary>
    private void FillDown()
    {
        var b = SelBlock();
        if (b == null) return;
        var (r0, r1, c0, c1) = b.Value;
        var view = Table.DefaultView;
        int last = view.Count - 1;
        if (r1 >= last) { Tell?.Invoke("아래로 채울 줄 없음", false); return; }
        // 옆 열 — 표의 열 번호는 화면 차례(DisplayIndex)와 다를 수 있어 화면 차례로 찾는다
        int side = c0 - 1 >= 0 ? c0 - 1 : c1 + 1 < _grid.Columns.Count ? c1 + 1 : -1;
        int end = last;
        if (side >= 0)
        {
            int sc = ColOf(side);
            if (sc >= 0) { end = r1; while (end < last && (view[end + 1].Row[sc] as string ?? "").Length > 0) end++; }
        }
        if (end <= r1) { Tell?.Invoke("아래로 채울 줄 없음(옆 열이 비어 있음)", false); return; }
        Remember();
        int n = r1 - r0 + 1, put = 0;
        var cols = new List<int>();
        for (int c = Math.Max(c0, _fixed); c <= c1; c++) { int tc = ColOf(c); if (tc >= 0) cols.Add(tc); }
        for (int r = r1 + 1; r <= end; r++)
        {
            int src = r0 + (r - r0) % n;
            foreach (int tc in cols) { view[r].Row[tc] = view[src].Row[tc]; put++; }
        }
        Done();
        Tell?.Invoke($"아래 채움 — {end - r1:N0}줄 · {put:N0}칸(되돌리기 = Ctrl+Z)", false);
        PlaceHandle();
    }

    /// <summary>화면 차례(DisplayIndex)의 열 → 표의 열 번호(없으면 −1).</summary>
    private int ColOf(int display)
    {
        foreach (var col in _grid.Columns)
            if (col.DisplayIndex == display) return int.TryParse(col.SortMemberPath, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int k) ? k : -1;
        return -1;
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

    /// <summary>수식 한 줄 → 판정 함수. 조건은 빈칸으로 나눠 모두 맞아야 함(그리고). «>100» · «>=100» · «<50» · «<=50» · «=3» · «<>0» · «100~200»(두 끝 포함) · 수만 적으면 «같음». 못 읽으면 null.</summary>
    internal static Func<double, bool>? ParseExpr(string text)
    {
        var tests = new List<Func<double, bool>>();
        // «> 100» · «100 ~ 200»처럼 띄어 써도 받는다
        text = (text ?? "").Replace("≥", ">=").Replace("≤", "<=").Replace("≠", "<>");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s*~\s*", "~");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"(>=|<=|<>|!=|==|>|<|=)\s+", "$1");
        foreach (string raw in text.Split(new[] { ' ', '\t', '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string tk = raw.Replace(",", "");
            if (string.Equals(tk, "and", StringComparison.OrdinalIgnoreCase)) continue;
            static bool Num(string v, out double d) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            int tilde = tk.IndexOf('~', 1);
            if (tilde > 0 && Num(tk[..tilde], out double lo) && Num(tk[(tilde + 1)..], out double hi)) { double a = Math.Min(lo, hi), b = Math.Max(lo, hi); tests.Add(v => v >= a && v <= b); continue; }
            string op = tk.StartsWith(">=") || tk.StartsWith("<=") || tk.StartsWith("<>") || tk.StartsWith("!=") || tk.StartsWith("==") ? tk[..2] : tk.Length > 0 && "><=".IndexOf(tk[0]) >= 0 ? tk[..1] : "";
            if (!Num(tk[op.Length..], out double x)) return null;
            switch (op)
            {
                case ">": tests.Add(v => v > x); break;
                case ">=": tests.Add(v => v >= x); break;
                case "<": tests.Add(v => v < x); break;
                case "<=": tests.Add(v => v <= x); break;
                case "<>": case "!=": tests.Add(v => Math.Abs(v - x) > 1e-9); break;
                default: tests.Add(v => Math.Abs(v - x) <= 1e-9); break;
            }
        }
        if (tests.Count == 0) return null;
        return v => { foreach (var t in tests) if (!t(v)) return false; return true; };
    }

    private void ApplyFilter(bool tell = true)
    {
        _viewIx = null;
        try
        {
            int fi = Table.Columns.IndexOf(FltCol);
            if (!HasFilter || fi < 0) Table.DefaultView.RowFilter = "";
            else
            {
                // 줄마다 한 번 판정해 숨은 열에 적고, 표는 그 열만 본다(값 집합 = 바로 찾기 · 수식 = 수로 견줌)
                var sets = _filters.Where(kv => Table.Columns.Contains(kv.Key)).Select(kv => (Ci: Heads.IndexOf(kv.Key), kv.Value)).Where(q => q.Ci >= 0).ToList();
                var exps = new List<(int Ci, Func<double, bool> Test)>();
                foreach (var (col, text) in _exprs.ToList())
                {
                    int ci = Heads.IndexOf(col); var test = ParseExpr(text);
                    if (ci < 0 || test == null) { _exprs.Remove(col); continue; }
                    exps.Add((ci, test));
                }
                int ti = _tintFilter != null ? Table.Columns.IndexOf(TintCol) : -1;
                if (ti >= 0) UpdateTints();
                Table.DefaultView.RowFilter = "";
                Table.BeginLoadData();
                try
                {
                    foreach (DataRow r in Table.Rows)
                    {
                        bool ok = true;
                        foreach (var (ci, vals) in sets) if (!vals.Contains((r[ci] as string ?? "").Trim())) { ok = false; break; }
                        if (ok) foreach (var (ci, test) in exps) { string v = (r[ci] as string ?? "").Trim(); if (!IsNum(v) || !test(NumOf(v))) { ok = false; break; } }
                        if (ok && ti >= 0 && !_tintFilter!.Contains(r[ti] as string ?? "")) ok = false;
                        string mark = ok ? "1" : "";
                        if ((r[fi] as string ?? "") != mark) r[fi] = mark;
                    }
                }
                finally { Table.EndLoadData(); }
                Table.DefaultView.RowFilter = ColRef(FltCol) + " = '1'";
            }
        }
        catch (Exception ex) { try { Table.DefaultView.RowFilter = ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } _filters.Clear(); _exprs.Clear(); _tintFilter = null; Tell?.Invoke("필터 불가 — 사유: " + ex.Message, true); }
        _hitsOld = true; _hitAt = -1;
        _filterOff.Visibility = HasFilter ? Visibility.Visible : Visibility.Collapsed;
        MarkHeaders();
        if (_find.Text.Trim().Length > 0) FindAll();
        try { FilterChanged?.Invoke(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (tell) Tell?.Invoke(!HasFilter ? "필터 없음" : $"필터 {_filters.Count + _exprs.Count + (_tintFilter != null ? 1 : 0)}개{(_tintFilter != null ? "(색: " + string.Join(" · ", _tintFilter.Select(v => v.Length > 0 ? v : "색 없음")) + ")" : "")} — {Table.DefaultView.Count:N0}줄", false);
        Dispatcher.BeginInvoke(new Action(PlaceHandle), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static IEnumerable<T> Kids<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) yield return t;
            foreach (var x in Kids<T>(c)) yield return x;
        }
    }

    private static T? Up<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }

    /// <summary>열 제목의 ▾ 하나 — 그 열에 필터가 걸려 있으면 강조색.</summary>
    private void MarkOne(Border? b)
    {
        if (b == null || b.Child is not TextBlock t) return;
        var hd = Up<System.Windows.Controls.Primitives.DataGridColumnHeader>(b);
        if (hd?.Column == null) { b.Visibility = Visibility.Collapsed; return; }      // 표 오른쪽의 빈 머리(열이 아님)
        string name = hd.Column.Header as string ?? "";
        bool on = name.Length > 0 && (_filters.ContainsKey(name) || _exprs.ContainsKey(name));
        t.Text = on ? "▼" : "▾";
        t.Foreground = on ? PipeUi.Accent : PipeUi.Sub;
    }

    private void MarkHeaders()
    {
        try { foreach (var b in Kids<Border>(_grid)) if (b.Tag as string == "flt") MarkOne(b); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private void OpenPop(UIElement target, UIElement content, bool atMouse = false)
    {
        _pop.IsOpen = false;
        _pop.Child = new Border { Child = content, Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Margin = new Thickness(0, 2, 8, 8) };
        _pop.PlacementTarget = target;
        _pop.Placement = atMouse ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        _pop.IsOpen = true;
    }

    // ───────────────────────────────────────────────────────── 필터 창(열 제목의 ▾ — 엑셀처럼: 정렬 · 값 찾기 · 값마다 켜고 끄기)
    private void FilterDown(object sender, MouseButtonEventArgs e) { e.Handled = true; }   // 열 끌기 · 정렬이 시작되지 않게

    /// <summary>★[JACK 1207 «마우스를 누른 채로 있어야만 창이 떠»] 누를 때 열면 떼는 순간 닫힌다(바깥을 누르면 닫히는 창이 그 «뗌»을 바깥 누름으로 봄) → 뗀 뒤에 연다.</summary>
    private void FilterClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var h = Up<System.Windows.Controls.Primitives.DataGridColumnHeader>(sender as DependencyObject);
        if (h?.Column?.Header is not string name) return;
        Dispatcher.BeginInvoke(new Action(() => OpenFilter(h, name)), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OpenFilter(UIElement target, string name)
    {
        try { _grid.CommitEdit(DataGridEditingUnit.Row, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var panel = BuildFilterPanel(name);
        if (panel == null) return;
        OpenPop(target, panel);
        Dispatcher.BeginInvoke(new Action(() => _fSearch?.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>필터 창의 속 — 그 열의 값 모두(개수와 함께). 창 그림 도구도 부른다.</summary>
    internal FrameworkElement? BuildFilterPanel(string name)
    {
        int ci = Heads.IndexOf(name);
        if (ci < 0 || ci >= Table.Columns.Count) return null;
        _fName = name;
        _filters.TryGetValue(name, out var on);
        _fItems = Table.Rows.Cast<DataRow>().Select(r => (r[ci] as string ?? "").Trim()).GroupBy(v => v)
            .OrderBy(g => g.Key.Length == 0 ? 0 : 1).ThenBy(g => IsNum(g.Key) ? 0 : 1).ThenBy(g => NetImport.Number(g.Key)).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new FItem { Key = g.Key, Text = (g.Key.Length == 0 ? "(빈 칸)" : g.Key) + $"   · {g.Count():N0}", On = on == null || on.Contains(g.Key) }).ToList();
        var sp = new StackPanel { Width = 230 };
        sp.Children.Add(new TextBlock { Text = name, Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) });
        sp.Children.Add(Chip("오름차순 정렬", "이 열의 값으로 줄을 차례대로", () => { _pop.IsOpen = false; SortBy(name, true); }, true));
        sp.Children.Add(Chip("내림차순 정렬", "이 열의 값으로 줄을 거꾸로", () => { _pop.IsOpen = false; SortBy(name, false); }, true));
        if (TintNames.Count > 0 && Table.Columns.Contains(TintCol))
        {
            // ★[JACK 1210] 색으로 필터 — 줄 색(구경 미입력 · 관재질 미입력 …)마다 한 줄 · 누르면 그 색의 줄만(열 필터와 함께 걸림)
            UpdateTints();
            int ti = Table.Columns.IndexOf(TintCol);
            var counts = Table.Rows.Cast<DataRow>().GroupBy(r => r[ti] as string ?? "").ToDictionary(g => g.Key, g => g.Count());
            sp.Children.Add(new Border { Height = 1, Background = PipeUi.Line, Margin = new Thickness(0, 4, 0, 8) });
            sp.Children.Add(new TextBlock { Text = "색으로 필터", Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
            void ColorRow(Brush? sw, string key, string label)
            {
                bool on = _tintFilter != null && _tintFilter.Contains(key);
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                var box = new Border { Width = 14, Height = 12, Background = sw ?? Brushes.Transparent, BorderBrush = on ? PipeUi.Accent : PipeUi.Line, BorderThickness = new Thickness(on ? 2 : 1), Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(box, Dock.Left); line.Children.Add(box);
                line.Children.Add(Chip($"{label}   · {counts.GetValueOrDefault(key):N0}", on ? "이 색 필터 풀기" : "이 색의 줄만 보기", () => SetTintFilter(on ? null : key), true));
                sp.Children.Add(line);
            }
            foreach (var (br, tname) in TintNames) ColorRow(br, tname, tname);
            ColorRow(null, "", "색 없음");
        }
        sp.Children.Add(new Border { Height = 1, Background = PipeUi.Line, Margin = new Thickness(0, 4, 0, 8) });
        // ★[JACK 1214 «필터에서 연장 같은 경우 수식으로 >100 이런 식으로»] 수식 칸 — Enter = 적용 · 비우고 Enter = 풀기
        {
            var ex = Box(230, "수식 — 예: >100 · <=50 · 100~200 · >10 <30 (Enter)");
            ex.Margin = new Thickness(0, 0, 0, 6);
            if (_exprs.TryGetValue(name, out string? cur)) ex.Text = cur;
            ex.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; _pop.IsOpen = false; _grid.Focus(); return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string text = ex.Text.Trim();
                if (text.Length == 0) { if (_exprs.Remove(name)) ApplyFilter(); return; }
                if (ParseExpr(text) == null) { Tell?.Invoke("수식 오류 → 예: >100 · <=50 · 100~200", true); return; }
                _exprs[name] = text;
                ApplyFilter();
                _pop.IsOpen = false;
            };
            sp.Children.Add(ex);
        }
        _fSearch = Box(230, "값 찾기 — 적은 글이 든 값만 아래에 보임");
        _fSearch.Margin = new Thickness(0, 0, 0, 6);
        sp.Children.Add(_fSearch);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 0, 0, 6) };
        row.Children.Add(Chip("모두선택", "이 열의 필터를 풂(모든 값이 보임)", () => { foreach (var it in _fItems) it.On = true; FilterFromItems(); }));
        row.Children.Add(Chip("필터만", "아래에 보이는 값만 남기고 나머지는 숨김", () => { var seen = new HashSet<FItem>(Shown()); foreach (var it in _fItems) it.On = seen.Contains(it); FilterFromItems(); }));
        row.Children.Add(Chip("선택해제", "모든 값을 끔 — 그 뒤 볼 값만 켜기", () => { foreach (var it in _fItems) it.On = false; FilterFromItems(); }));
        sp.Children.Add(row);
        _fList = new ListBox { MaxHeight = 280, MinHeight = 60, Background = PipeUi.Field, BorderBrush = PipeUi.Line, Foreground = PipeUi.Ink, FontSize = 12 };
        ScrollViewer.SetHorizontalScrollBarVisibility(_fList, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_fList, true);
        var cb = new FrameworkElementFactory(typeof(CheckBox));
        cb.SetBinding(ContentControl.ContentProperty, new Binding(nameof(FItem.Text)));
        cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(FItem.On)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        cb.SetValue(Control.ForegroundProperty, PipeUi.Ink); cb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1));
        cb.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => FilterFromItems(false)));
        _fList.ItemTemplate = new DataTemplate { VisualTree = cb };
        _fList.ItemsSource = Shown();
        _fSearch.TextChanged += (_, _) => { if (_fList != null) _fList.ItemsSource = Shown(); };
        _fSearch.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; _pop.IsOpen = false; _grid.Focus(); } };
        sp.Children.Add(_fList);
        return sp;
    }

    private List<FItem> Shown()
    {
        string q = (_fSearch?.Text ?? "").Trim();
        return q.Length == 0 ? _fItems : _fItems.Where(i => i.Text.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>필터 창의 켜고 끈 것을 필터로 — 모두 켜져 있으면 그 열의 필터 없음.</summary>
    private void FilterFromItems(bool relist = true)
    {
        if (_fName.Length == 0) return;
        if (_fItems.All(i => i.On)) _filters.Remove(_fName);
        else _filters[_fName] = new HashSet<string>(_fItems.Where(i => i.On).Select(i => i.Key));
        ApplyFilter();
        if (relist && _fList != null) { _fList.ItemsSource = null; _fList.ItemsSource = Shown(); }
    }

    // ───────────────────────────────────────────────────────── 정렬(줄의 차례를 바꿈 — 수는 수로 · 빈 칸은 맨 뒤)
    private static bool IsNum(string v) => double.TryParse(v.Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    private static double NumOf(string v) => double.TryParse(v.Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    internal void SortBy(string name, bool asc)
    {
        int ci = Heads.IndexOf(name);
        if (ci < 0 || ci >= Table.Columns.Count) return;
        try { _grid.CommitEdit(DataGridEditingUnit.Row, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var rows = Table.Rows.Cast<DataRow>().Select(r => r.ItemArray).ToList();
        string V(object?[] a) => (a[ci] as string ?? "").Trim();
        var text = StringComparer.CurrentCultureIgnoreCase;
        var filled = rows.Where(a => V(a).Length > 0);
        var sorted = (asc
            ? filled.OrderBy(a => IsNum(V(a)) ? 0 : 1).ThenBy(a => NumOf(V(a))).ThenBy(a => V(a), text)
            : filled.OrderBy(a => IsNum(V(a)) ? 1 : 0).ThenByDescending(a => NumOf(V(a))).ThenByDescending(a => V(a), text)).ToList();
        sorted.AddRange(rows.Where(a => V(a).Length == 0));
        _busy = true;
        try
        {
            Table.BeginLoadData();
            Table.Rows.Clear();
            foreach (var a in sorted) Table.Rows.Add(a);
            Table.EndLoadData();
        }
        finally { _busy = false; }
        _viewIx = null;
        _undo.Clear();      // 되돌리기 기록은 줄의 차례로 적혀 있다 — 차례가 바뀌면 맞지 않는다
        _hitsOld = true; _hitAt = -1;
        Dispatcher.BeginInvoke(new Action(() => { Repaint(); PlaceHandle(); }), System.Windows.Threading.DispatcherPriority.Loaded);
        Tell?.Invoke($"«{name}» {(asc ? "오름차순" : "내림차순")} 정렬", false);
    }

    // ───────────────────────────────────────────────────────── 열 제목을 끌어 차례 바꾸기
    /// <summary>끌어 옮긴 뒤 — 표를 그 차례로 다시 채워(화면의 차례 = 표의 차례) 받는 쪽에 알린다. 못 고치는 앞 열은 늘 앞.</summary>
    private void Reordered()
    {
        try
        {
            var shown = _grid.Columns.OrderBy(c => c.DisplayIndex).Select(c => int.Parse(c.SortMemberPath, CultureInfo.InvariantCulture)).ToList();
            if (shown.Count != Heads.Count) return;
            var order = Enumerable.Range(0, _fixed).Concat(shown.Where(i => i >= _fixed)).ToList();
            bool moved = !order.SequenceEqual(Enumerable.Range(0, order.Count));
            if (!moved && shown.SequenceEqual(order)) return;
            var heads = order.Select(i => Heads[i]).ToList();
            var rows = Table.Rows.Cast<DataRow>().Select(r => order.Select(i => r[i] as string ?? "").ToArray()).ToList();
            Load(heads, _fixed, rows);
            if (!moved) return;
            try { OrderChanged?.Invoke(heads.Skip(_fixed).ToList()); } catch (Exception ex) { Tell?.Invoke("못 함 — " + ex.Message, true); }
            Tell?.Invoke("열 차례 바꿈", false);
        }
        catch (Exception ex) { Tell?.Invoke("열을 못 옮김 — " + ex.Message, true); }
    }

    // ───────────────────────────────────────────────────────── 오른쪽 단추 메뉴(열 제목 · 칸) — 열 넣기 · 지우기 · 정렬 · 필터 · 복사 · 붙여 넣기
    /// <summary>열에 얽힌 항목들 — ci = 그 열의 자리.</summary>
    private void ColumnItems(ContextMenu m, UIElement target, int ci)
    {
        string name = ci >= 0 && ci < Heads.Count ? Heads[ci] : "";
        if (name.Length == 0) return;
        if (InsertAsked != null)
        {
            m.Items.Add(PipeMenu.Item("왼쪽에 열 삽입", "left", () => AskName(target, ci - _fixed), ci >= _fixed));
            m.Items.Add(PipeMenu.Item("오른쪽에 열 삽입", "right", () => AskName(target, ci + 1 - _fixed), ci + 1 >= _fixed));
        }
        if (DeleteAsked != null)
        {
            var names = SelectedHeads();
            if (!names.Contains(name)) names = new List<string> { name };
            m.Items.Add(PipeMenu.Item("열 삭제", "trash", () => DeleteAsked?.Invoke(names), ci >= _fixed, names.Count > 1 ? $"{names.Count}개" : "", warn: true));
        }
        PipeMenu.Split(m);
        m.Items.Add(PipeMenu.Item("오름차순 정렬", "asc", () => SortBy(name, true)));
        m.Items.Add(PipeMenu.Item("내림차순 정렬", "desc", () => SortBy(name, false)));
        PipeMenu.Split(m);
        m.Items.Add(PipeMenu.Item("필터 …", "filter", () => OpenFilter(target, name)));
        if (_filters.ContainsKey(name) || _exprs.ContainsKey(name)) m.Items.Add(PipeMenu.Item("이 열의 필터 풀기", "unfilter", () => { _filters.Remove(name); _exprs.Remove(name); ApplyFilter(); }));
        if (HasFilter) m.Items.Add(PipeMenu.Item("모든 필터 풀기", "unfilter", ClearFilter));
    }

    private void HeaderMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.DataGridColumnHeader h || h.Column == null) return;
        var m = PipeMenu.New();
        ColumnItems(m, h, h.Column.DisplayIndex);
        if (m.Items.Count == 0) return;
        m.PlacementTarget = h; m.IsOpen = true;
        e.Handled = true;
    }

    private void CellMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridCell cell || cell.Column == null || _editing) return;
        if (!cell.IsSelected)
        {
            var info = new DataGridCellInfo(cell);
            _grid.SelectedCells.Clear(); _grid.SelectedCells.Add(info); _grid.CurrentCell = info;
        }
        string value = cell.DataContext is DataRowView rv ? (rv.Row[cell.Column.DisplayIndex] as string ?? "").Trim() : "";
        string name = cell.Column.Header as string ?? "";
        var m = PipeMenu.New(name);
        m.Items.Add(PipeMenu.Item("복사", "copy", () => { try { ApplicationCommands.Copy.Execute(null, _grid); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }, hint: "Ctrl+C"));
        m.Items.Add(PipeMenu.Item("붙여 넣기", "paste", Paste, Clipboard.ContainsText(), "Ctrl+V"));
        m.Items.Add(PipeMenu.Item("지우기", "erase", () => { Remember(); FillSelected(""); Done(); }, hint: "Delete"));
        PipeMenu.Split(m);
        m.Items.Add(PipeMenu.Item($"이 값만 보기 — «{(value.Length == 0 ? "(빈 칸)" : value)}»", "only", () => { _filters[name] = new HashSet<string> { value }; ApplyFilter(); }, name.Length > 0));
        m.Items.Add(PipeMenu.Item("찾기 …", "find", () => { _find.Focus(); _find.SelectAll(); }, hint: "Ctrl+F"));
        if (SelectAsked != null)
        {
            // 고른 줄(칸을 고른 줄들) · 필터가 걸려 있으면 보이는 줄 전부도
            var pickedSet = new HashSet<DataRow>(); var keys = new List<string>();
            foreach (var c in _grid.SelectedCells) if (c.Item is DataRowView r && pickedSet.Add(r.Row)) keys.Add(r.Row[0] as string ?? "");
            PipeMenu.Split(m);
            m.Items.Add(PipeMenu.Item("도면에서 객체 선택 — 고른 줄", "pick", () => { try { SelectAsked?.Invoke(keys); } catch (Exception ex) { Tell?.Invoke("선택 불가 — 사유: " + ex.Message, true); } }, keys.Count > 0, $"{keys.Count:N0}"));
            if (HasFilter)
            {
                var shown = new List<string>();
                foreach (var it in _grid.Items) if (it is DataRowView r) shown.Add(r.Row[0] as string ?? "");
                m.Items.Add(PipeMenu.Item("도면에서 객체 선택 — 보이는 줄 전부", "pickall", () => { try { SelectAsked?.Invoke(shown); } catch (Exception ex) { Tell?.Invoke("선택 불가 — 사유: " + ex.Message, true); } }, shown.Count > 0, $"{shown.Count:N0}"));
            }
        }
        PipeMenu.Split(m);
        ColumnItems(m, cell, cell.Column.DisplayIndex);
        m.PlacementTarget = cell; m.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>넣을 열의 이름을 묻는 작은 창 — Enter = 넣기 · Esc = 그만.</summary>
    private void AskName(UIElement target, int at)
    {
        var sp = new StackPanel { Width = 200 };
        sp.Children.Add(new TextBlock { Text = "넣을 열의 이름", Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) });
        var tb = Box(200, "이름을 적고 Enter");
        sp.Children.Add(tb);
        void Go()
        {
            string name = tb.Text.Trim();
            if (name.Length == 0) return;
            _pop.IsOpen = false;
            try { InsertAsked?.Invoke(name, Math.Max(0, at)); } catch (Exception ex) { Tell?.Invoke("못 함 — " + ex.Message, true); }
        }
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Go(); }
            else if (e.Key == Key.Escape) { e.Handled = true; _pop.IsOpen = false; _grid.Focus(); }
        };
        var ok = Chip("넣기", "이 이름의 열을 넣음(Enter)", Go);
        ok.Margin = new Thickness(0, 8, 0, 0); ok.HorizontalAlignment = HorizontalAlignment.Right;
        sp.Children.Add(ok);
        OpenPop(target, sp);
        Dispatcher.BeginInvoke(new Action(() => tb.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }

    // ───────────────────────────────────────────────────────── 찾기(보이는 줄에서 · 대소문자 안 가림)
    private void FindAll()
    {
        _hits.Clear();
        string q = _find.Text.Trim();
        if (q.Length > 0)
        {
            var v = Table.DefaultView;
            int cols = Math.Min(Table.Columns.Count, _grid.Columns.Count);
            for (int r = 0; r < v.Count; r++)
            {
                var row = v[r].Row;
                for (int c = 0; c < cols; c++)
                    if ((row[c] as string ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)) _hits.Add((r, c));
            }
        }
        _hitsOld = false;
        if (_hitAt >= _hits.Count) _hitAt = -1;
        ShowCount();
    }

    private void ShowCount()
    {
        bool none = _find.Text.Trim().Length > 0 && _hits.Count == 0;
        _findCount.Text = _find.Text.Trim().Length == 0 ? "" : none ? "없음" : _hitAt >= 0 ? $"{_hitAt + 1:N0} / {_hits.Count:N0}" : $"{_hits.Count:N0}곳";
        _findCount.Foreground = none ? PipeUi.Warn : PipeUi.Sub;
    }

    /// <summary>다음(+1) · 앞(-1)의 찾은 칸으로 — 처음에는 지금 칸의 다음 것부터.</summary>
    private void FindStep(int d)
    {
        if (_find.Text.Trim().Length == 0) { _find.Focus(); return; }
        if (_hitsOld) { FindAll(); }
        if (_hits.Count == 0) { ShowCount(); return; }
        if (_hitAt < 0)
        {
            int cr = -1, cc = -1;
            if (_grid.CurrentCell.Item is DataRowView rv && _grid.CurrentCell.Column != null) { cr = ViewIndex(rv); cc = _grid.CurrentCell.Column.DisplayIndex; }
            int first = _hits.FindIndex(h => h.R > cr || (h.R == cr && h.C >= cc));
            _hitAt = d > 0 ? (first < 0 ? 0 : first) : (first <= 0 ? _hits.Count - 1 : first - 1);
        }
        else _hitAt = ((_hitAt + d) % _hits.Count + _hits.Count) % _hits.Count;
        var (r, c) = _hits[_hitAt];
        if (r < Table.DefaultView.Count && c < _grid.Columns.Count)
        {
            var item = Table.DefaultView[r];
            var info = new DataGridCellInfo(item, _grid.Columns[c]);
            _grid.SelectedCells.Clear();
            _grid.SelectedCells.Add(info);
            _grid.CurrentCell = info;
            _grid.ScrollIntoView(item, _grid.Columns[c]);
        }
        ShowCount();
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

    private List<(System.Data.DataRow Row, int Col)>? _editSel;

    /// <summary>지금 고른 칸(고칠 수 있는 칸만)을 줄 · 열 번호로 적는다 — 값을 바꾸는 동안 필터 · 선택이 바뀌어도 이 칸들만 바꾸려고.</summary>
    private List<(System.Data.DataRow Row, int Col)> Snapshot()
    {
        var list = new List<(System.Data.DataRow, int)>();
        foreach (var cell in _grid.SelectedCells)
        {
            if (cell.Item is not DataRowView rv || cell.Column == null || cell.Column.IsReadOnly) continue;
            list.Add((rv.Row, cell.Column.DisplayIndex));
        }
        return list;
    }

    private int Fill(List<(System.Data.DataRow Row, int Col)> cells, string text)
    {
        if (_busy) return 0;
        _busy = true;
        int n = 0;
        try
        {
            foreach (var (row, col) in cells)
            {
                if (row.RowState == System.Data.DataRowState.Detached || col < 0 || col >= Table.Columns.Count) continue;
                row[col] = text; n++;
            }
        }
        finally { _busy = false; }
        return n;
    }

    private void FillSelected(string text) => Fill(Snapshot(), text);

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
