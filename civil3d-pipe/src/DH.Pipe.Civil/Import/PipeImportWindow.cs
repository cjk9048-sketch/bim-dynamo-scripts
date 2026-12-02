using System.Data;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using DataTable = System.Data.DataTable;

namespace DH.Pipe.Civil;

/// <summary>Map 3D 의 객체 자료(Object Data) 읽기 — 기존 관망도 DWG 는 관경 · 재질을 여기에 들고 있는 일이 많다. 못 읽으면 빈 목록.</summary>
internal static class MapOd
{
    internal static Dictionary<string, string> Read(ObjectId id)
    {
        var res = new Dictionary<string, string>();
        try { ReadCore(id, res); } catch (System.Exception ex) { PipeLog.Line("[객체 자료] " + ex.Message); }
        return res;
    }

    private static void ReadCore(ObjectId id, Dictionary<string, string> res)
    {
        var tables = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject.ODTables;
        using var recs = tables.GetObjectRecords(0, id, Autodesk.Gis.Map.Constants.OpenMode.OpenForRead, false);
        foreach (Autodesk.Gis.Map.ObjectData.Record rec in recs)
        {
            var table = tables[rec.TableName];
            var defs = table.FieldDefinitions;
            for (int i = 0; i < rec.Count && i < defs.Count; i++)
            {
                string name = defs[i].Name;
                string key = res.ContainsKey(name) ? rec.TableName + "." + name : name;
                var v = rec[i];
                res[key] = v.Type switch
                {
                    Autodesk.Gis.Map.Constants.DataType.Integer => v.Int32Value.ToString(CultureInfo.InvariantCulture),
                    Autodesk.Gis.Map.Constants.DataType.Real => v.DoubleValue.ToString("0.######", CultureInfo.InvariantCulture),
                    _ => v.StrValue ?? "",
                };
            }
        }
    }
}

/// <summary>관들을 구경별 색으로 그리는 작은 그림(창에 맞춤). 구경 없는 관 = 두꺼운 빨강 · 고른 관 = 흰 테.</summary>
internal sealed class PipeNetView : FrameworkElement
{
    internal List<(List<Point2d> Pts, double Dia, bool Sel)> Items = new();

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(PipeUi.View, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Items.Count == 0 || ActualWidth < 20 || ActualHeight < 20) return;
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var it in Items) foreach (var p in it.Pts) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
        double w = Math.Max(x1 - x0, 1e-6), h = Math.Max(y1 - y0, 1e-6), pad = 14;
        double k = Math.Min((ActualWidth - 2 * pad) / w, (ActualHeight - 2 * pad) / h);
        double ox = pad + (ActualWidth - 2 * pad - w * k) / 2, oy = pad + (ActualHeight - 2 * pad - h * k) / 2;
        Point T(Point2d p) => new(ox + (p.X - x0) * k, ActualHeight - (oy + (p.Y - y0) * k));
        // 고른 것 · 구경 없는 것이 위에 오게 차례로
        foreach (int pass in new[] { 0, 1, 2 })
            foreach (var it in Items)
            {
                bool none = it.Dia < 1;
                int rank = it.Sel ? 2 : none ? 1 : 0;
                if (rank != pass || it.Pts.Count < 2) continue;
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(T(it.Pts[0]), false, false);
                    for (int i = 1; i < it.Pts.Count; i++) g.LineTo(T(it.Pts[i]), true, false);
                }
                geo.Freeze();
                if (it.Sel) dc.DrawGeometry(null, new Pen(Brushes.White, none ? 6.5 : 4.5) { LineJoin = PenLineJoin.Round }, geo);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(PipeAttr.RgbOf(it.Dia)), none ? 3.6 : 1.8) { LineJoin = PenLineJoin.Round }, geo);
            }
    }
}

/// <summary>
/// ★[JACK 1202 «폴리선으로 노선 만들기는 노선 가져오기로 — SHP 가져오기 → 속성 표 + 구경별 색 · 구경이 비면 두꺼운 빨강 · 값을 넣을 수 있게 /
///   기존관 고르기 → 누른 관의 레이어에 있는 모든 객체 + 속성 목록 · 없으면 구경을 일괄로 · 객체의 속성값도 업데이트 /
///   칸 이름이 달라 못 불러올 수 있으니 속성 목록에서 구경 · 재질 칸을 사용자가 골라 매핑»]
/// 노선 가져오기 창 — 명령(DHPIPEIMPORT) 안에서 뜬다. 왼쪽 = 속성 표(구경 · 재질은 고칠 수 있다) · 오른쪽 = 구경별 색 그림.
/// </summary>
internal sealed class PipeImportWindow : Window
{
    private sealed class Row
    {
        public int No;
        public ObjectId Id = ObjectId.Null;
        public List<Point2d> Pts = new();
        public Dictionary<string, string> Attr = new();
        public double Dia; public string Mat = ""; public double Len;
        public bool DiaEdited, MatEdited;
    }

    private readonly Document _doc;
    private readonly List<Row> _rows = new();
    private readonly List<string> _cols = new();
    private bool _fromShp, _sync;
    private string _source = "";
    private readonly DataGrid _grid = new();
    private DataTable _table = new();
    private readonly PipeNetView _view = new();
    private readonly ComboBox _diaCol = new() { MinWidth = 130, Height = 26, Margin = new Thickness(0, 0, 10, 6) }, _matCol = new() { MinWidth = 130, Height = 26, Margin = new Thickness(0, 0, 10, 6) };
    private readonly TextBox _dia = new() { Width = 60, Height = 26, TextAlignment = System.Windows.TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "넣을 구경(mm)" },
        _mat = new() { Width = 80, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "넣을 관재질(예 DCIP · SP · PE) — 비우면 구경만" };
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sum = PipeUi.Note("");
    private readonly WrapPanel _legend = new();
    private Button? _apply;

    /// <summary>[노선으로 만들기]로 닫았을 때 — 노선으로 만들 관 객체들.</summary>
    internal List<ObjectId> ToRoutes { get; } = new();

    internal static PipeImportWindow ShowIt(Document doc)
    {
        var w = new PipeImportWindow(doc);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    private PipeImportWindow(Document doc)
    {
        _doc = doc;
        Title = "노선 가져오기";
        Width = 1280; Height = 800; MinWidth = 900; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Button B(string text, string tip, Action run, bool primary = false) { var b = PipeUi.Btn(text, tip, () => Safe(run), primary); b.Height = 28; b.Padding = new Thickness(12, 0, 12, 0); return b; }
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(B("SHP 가져오기", "관로 선 SHP 를 불러옴 — 속성 표와 구경별 색 그림이 뜸", LoadShp, true));
        top.Children.Add(B("기존관 고르기", "모형에서 관 객체 하나를 누르면 그 레이어의 모든 선 · 폴리선이 잡힘", PickLayer, true));
        var l1 = PipeUi.Lab("구경 칸"); l1.Margin = new Thickness(14, 0, 5, 6); top.Children.Add(l1); top.Children.Add(_diaCol);
        top.Children.Add(PipeUi.Lab("재질 칸")); top.Children.Add(_matCol);
        _diaCol.ToolTip = "속성 가운데 구경이 든 칸 — 고르면 그 칸의 값으로 구경을 채움(손으로 고친 줄은 그대로)";
        _matCol.ToolTip = "속성 가운데 관재질이 든 칸";
        _diaCol.SelectionChanged += (_, _) => { if (!_sync) { Map(); Fill(); } };
        _matCol.SelectionChanged += (_, _) => { if (!_sync) { Map(); Fill(); } };

        var bulk = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        bulk.Children.Add(PipeUi.Lab("구경")); bulk.Children.Add(_dia);
        bulk.Children.Add(PipeUi.Lab("재질")); bulk.Children.Add(_mat);
        bulk.Children.Add(B("고른 줄에 넣기", "표에서 고른 줄(여러 줄 가능)에 위의 구경 · 재질을 넣음", () => Bulk(false)));
        bulk.Children.Add(B("빈 곳 모두에 넣기", "구경이 빈 줄 전부에 위의 구경을(재질이 빈 줄에는 재질을) 넣음", () => Bulk(true)));

        _grid.AutoGenerateColumns = true; _grid.CanUserAddRows = false; _grid.CanUserDeleteRows = false; _grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column; _grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        _grid.Background = PipeUi.View; _grid.RowBackground = PipeUi.Field; _grid.AlternatingRowBackground = PipeUi.Card; _grid.Foreground = PipeUi.Ink; _grid.BorderBrush = PipeUi.Line;
        _grid.HorizontalGridLinesBrush = PipeUi.Line; _grid.RowHeight = 24; _grid.FontSize = 12; _grid.EnableRowVirtualization = true; _grid.EnableColumnVirtualization = true;
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(BackgroundProperty, PipeUi.Card)); hs.Setters.Add(new Setter(ForegroundProperty, PipeUi.Sub));
        hs.Setters.Add(new Setter(PaddingProperty, new Thickness(6, 4, 6, 4))); hs.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        hs.Setters.Add(new Setter(BorderBrushProperty, PipeUi.Line)); hs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        _grid.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0))); cs.Setters.Add(new Setter(PaddingProperty, new Thickness(4, 0, 4, 0)));
        var selTrig = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selTrig.Setters.Add(new Setter(BackgroundProperty, PipeUi.Tint)); selTrig.Setters.Add(new Setter(ForegroundProperty, PipeUi.Ink));
        cs.Triggers.Add(selTrig);
        _grid.CellStyle = cs;
        _grid.AutoGeneratingColumn += (_, e) =>
        {
            string n = e.PropertyName;
            e.Column.IsReadOnly = !(n is "구경" or "관재질");
            if (n is "구경" or "관재질") e.Column.Header = n + " ✎";
        };
        _grid.SelectionChanged += (_, _) => Redraw();
        _grid.CellEditEnding += (_, e) =>
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not DataRowView rv || e.EditingElement is not TextBox tb) return;
            int no = Convert.ToInt32(rv["번호"], CultureInfo.InvariantCulture);
            var row = _rows.FirstOrDefault(r => r.No == no);
            if (row == null) return;
            string col = (e.Column.Header?.ToString() ?? "").Replace(" ✎", "");
            if (col == "구경") { row.Dia = NetImport.Number(tb.Text); row.DiaEdited = true; }
            else if (col == "관재질") { row.Mat = tb.Text.Trim(); row.MatEdited = true; }
            Dispatcher.BeginInvoke(new Action(() => { Summary(); Redraw(); }));
        };

        var left = new DockPanel();
        DockPanel.SetDock(bulk, Dock.Top); left.Children.Add(bulk);
        DockPanel.SetDock(_sum, Dock.Bottom); left.Children.Add(_sum);
        left.Children.Add(PipeUi.Frame(_grid));

        var rightBody = new DockPanel();
        DockPanel.SetDock(_legend, Dock.Bottom);
        rightBody.Children.Add(_legend);
        rightBody.Children.Add(PipeUi.Frame(_view));
        var right = PipeUi.CardFill("구경별 색 — 빨강 굵은 선 = 구경 없음", rightBody);

        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star), MinWidth = 380 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
        mid.Children.Add(left);
        var split = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(split, 1); mid.Children.Add(split);
        Grid.SetColumn(right, 2); mid.Children.Add(right);
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 8) };
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(mid);

        _apply = PipeUi.Btn("속성 저장", "구경 · 관재질 · 연장을 도면의 객체에 속성으로 넣음(SHP 는 도면에 선으로 그려 넣음)", () => Safe(() => Apply(false)), primary: true);
        var routes = PipeUi.Btn("노선으로 만들기", "속성을 저장하고, 고른 줄(없으면 전부)의 관을 실시설계 노선으로 — 맞닿은 선은 한 노선으로 이음", () => Safe(() => Apply(true)));
        var close = PipeUi.Btn("닫기", "창 닫기", Close);
        PipeUi.Shell(this, "노선 가져오기", "SHP 또는 도면의 기존 관 → 구경 · 재질 맞추기 → 속성 저장", root, _state, routes, _apply, close);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch { }
        Say("[SHP 가져오기] 또는 [기존관 고르기]");
    }

    private void Say(string msg, bool warn = false) { _state.Text = msg; _state.Foreground = warn ? PipeUi.Warn : PipeUi.Sub; PipeLog.Line("[노선 가져오기] " + msg); }
    private void Safe(Action run) { try { run(); } catch (System.Exception ex) { Say("못 함 — " + ex.Message, true); } }

    // ───────────────────────────────────────────────────────── 불러오기
    private void LoadShp()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "관로 SHP(선)", Filter = "SHP (*.shp)|*.shp" };
        if (d.ShowDialog() != true) return;
        var shp = ShapeFile.Read(d.FileName, 2000000);
        if (!shp.IsLine) { Say("선 SHP 아님 → 관로 선 SHP", true); return; }
        _rows.Clear(); _cols.Clear(); _cols.AddRange(shp.Fields);
        _fromShp = true; _source = Path.GetFileName(d.FileName);
        int no = 0;
        foreach (var rec in shp.Records)
            foreach (var part in rec.Parts)
            {
                var pts = new List<Point2d>();
                foreach (var q in part) { var p = new Point2d(q.X, q.Y); if (pts.Count == 0 || pts[^1].GetDistanceTo(p) > 1e-9) pts.Add(p); }
                if (pts.Count < 2) continue;
                var row = new Row { No = ++no, Pts = pts, Len = Length(pts) };
                for (int i = 0; i < shp.Fields.Count && i < rec.Attr.Length; i++) row.Attr[shp.Fields[i]] = rec.Attr[i].Trim();
                _rows.Add(row);
            }
        Loaded2($"{_source} — 관 {_rows.Count:N0}개 · 속성 칸 {_cols.Count}개");
    }

    private void PickLayer()
    {
        var db = _doc.Database;
        string layer;
        var ids = new List<ObjectId>();
        using (_doc.Editor.StartUserInteraction(this))
        {
            var peo = new PromptEntityOptions("\n기존 관 객체 하나 누르기(그 레이어의 모든 선 · 폴리선이 잡힘): ");
            var per = _doc.Editor.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return;
            using var tr = db.TransactionManager.StartTransaction();
            layer = ((Entity)tr.GetObject(per.ObjectId, OpenMode.ForRead)).Layer;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || e.Layer != layer) continue;
                if (e is Polyline or Line or Polyline2d or Polyline3d) ids.Add(id);
            }
            tr.Commit();
        }
        _rows.Clear(); _cols.Clear();
        _fromShp = false; _source = "레이어 «" + layer + "»";
        var cols = new List<string>();
        int no = 0, haveAttr = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in ids)
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
                var pts = new List<Point2d>();
                switch (e)
                {
                    case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint2dAt(i)); break;
                    case Line ln: pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); break;
                    case Polyline3d p3: foreach (ObjectId vid in p3) if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                    case Polyline2d p2: foreach (ObjectId vid in p2) if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                }
                if (pts.Count < 2) continue;
                var row = new Row { No = ++no, Id = id, Pts = pts, Len = Length(pts) };
                row.Attr["레이어"] = e.Layer;
                foreach (var kv in MapOd.Read(id)) row.Attr[kv.Key] = kv.Value;
                // 전에 저장한 우리 속성이 있으면 그 값부터
                var mine = PipeAttr.Read(e);
                if (mine != null) { row.Dia = mine.Dn; row.Mat = mine.Mat; row.DiaEdited = mine.Dn >= 1; row.MatEdited = mine.Mat.Length > 0; if (mine.Dn >= 1) haveAttr++; }
                foreach (string k in row.Attr.Keys) if (!cols.Contains(k)) cols.Add(k);
                _rows.Add(row);
            }
            tr.Commit();
        }
        _cols.AddRange(cols);
        Loaded2($"{_source} — 관 {_rows.Count:N0}개 · 속성 칸 {_cols.Count}개" + (haveAttr > 0 ? $" · 전에 저장한 속성 {haveAttr:N0}개" : ""));
    }

    private static double Length(List<Point2d> pts) { double l = 0; for (int i = 0; i + 1 < pts.Count; i++) l += pts[i].GetDistanceTo(pts[i + 1]); return l; }

    private void Loaded2(string msg)
    {
        _sync = true;
        foreach (var (box, guess) in new[] { (_diaCol, new[] { "구경", "관경", "DIA", "PIPE_D", "SIZE", "D_" }), (_matCol, new[] { "재질", "관종", "MAT", "MOP", "PIPE_T", "KIND" }) })
        {
            box.Items.Clear();
            box.Items.Add("(없음)");
            foreach (string c in _cols) box.Items.Add(c);
            int pick = 0;
            foreach (string g in guess) { for (int i = 1; i < box.Items.Count && pick == 0; i++) if (((string)box.Items[i]).Contains(g, StringComparison.OrdinalIgnoreCase)) pick = i; }
            box.SelectedIndex = pick;
        }
        _sync = false;
        if (_apply != null) _apply.Content = _fromShp ? "도면에 넣기" : "속성 저장";
        Map();
        Fill();
        Say(msg);
    }

    /// <summary>고른 칸의 값으로 구경 · 재질을 채운다(손으로 고친 줄은 그대로).</summary>
    private void Map()
    {
        string dc = _diaCol.SelectedIndex > 0 ? (string)_diaCol.SelectedItem : "", mc = _matCol.SelectedIndex > 0 ? (string)_matCol.SelectedItem : "";
        foreach (var r in _rows)
        {
            if (!r.DiaEdited) r.Dia = dc.Length > 0 && r.Attr.TryGetValue(dc, out string? dv) ? NetImport.Number(dv) : 0;
            if (!r.MatEdited) r.Mat = mc.Length > 0 && r.Attr.TryGetValue(mc, out string? mv) ? mv.Trim() : "";
        }
    }

    // ───────────────────────────────────────────────────────── 표 · 그림
    private void Fill()
    {
        var t = new DataTable();
        t.Columns.Add("번호", typeof(int)); t.Columns.Add("구경", typeof(string)); t.Columns.Add("관재질", typeof(string)); t.Columns.Add("연장", typeof(string));
        foreach (string c in _cols) { string n = c; while (t.Columns.Contains(n)) n += "_"; t.Columns.Add(n, typeof(string)); }
        foreach (var r in _rows.Take(20000))
        {
            var dr = t.NewRow();
            dr[0] = r.No; dr[1] = r.Dia >= 1 ? r.Dia.ToString("0.###", CultureInfo.InvariantCulture) : ""; dr[2] = r.Mat; dr[3] = r.Len.ToString("0.00", CultureInfo.InvariantCulture);
            for (int i = 0; i < _cols.Count; i++) dr[4 + i] = r.Attr.TryGetValue(_cols[i], out string? v) ? v : "";
            t.Rows.Add(dr);
        }
        _table = t;
        _grid.ItemsSource = t.DefaultView;
        Summary();
        Redraw();
    }

    private HashSet<int> Selected()
    {
        var res = new HashSet<int>();
        foreach (var it in _grid.SelectedItems) if (it is DataRowView rv) res.Add(Convert.ToInt32(rv["번호"], CultureInfo.InvariantCulture));
        return res;
    }

    private void Redraw()
    {
        var sel = Selected();
        _view.Items = _rows.Select(r => (r.Pts, r.Dia, sel.Contains(r.No))).ToList();
        _view.InvalidateVisual();
    }

    private void Summary()
    {
        int none = _rows.Count(r => r.Dia < 1);
        _sum.Text = _rows.Count == 0 ? "" : $"관 {_rows.Count:N0}개 · 연장 합 {_rows.Sum(r => r.Len):N0} m" + (none > 0 ? $" · 구경 없음 {none:N0}개(빨강) → 칸을 맞추거나 구경을 넣기" : " · 구경 모두 있음")
            + (_rows.Count > 20000 ? " · 표에는 처음 20,000줄만" : "");
        _sum.Foreground = none > 0 ? PipeUi.Warn : PipeUi.Sub;
        _legend.Children.Clear();
        foreach (var g in _rows.GroupBy(r => r.Dia < 1 ? 0 : Math.Round(r.Dia)).OrderBy(g => g.Key))
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 12, 0) };
            chip.Children.Add(new Border { Width = 14, Height = g.Key < 1 ? 6 : 4, Background = new SolidColorBrush(PipeAttr.RgbOf(g.Key)), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            chip.Children.Add(new TextBlock { Text = (g.Key < 1 ? "구경 없음" : "D" + g.Key.ToString("0", CultureInfo.InvariantCulture)) + $" · {g.Count():N0}", Foreground = g.Key < 1 ? PipeUi.Warn : PipeUi.Ink, FontSize = 11.5 });
            _legend.Children.Add(chip);
        }
    }

    private void Bulk(bool emptyOnly)
    {
        double dia = NetImport.Number(_dia.Text);
        string mat = _mat.Text.Trim();
        if (dia < 1 && mat.Length == 0) { Say("넣을 구경 또는 재질을 적기", true); return; }
        var sel = Selected();
        if (!emptyOnly && sel.Count == 0) { Say("표에서 줄을 먼저 고르기(Shift · Ctrl 로 여러 줄)", true); return; }
        int n = 0;
        foreach (var r in _rows)
        {
            if (!emptyOnly && !sel.Contains(r.No)) continue;
            bool hit = false;
            if (dia >= 1 && (!emptyOnly || r.Dia < 1)) { r.Dia = dia; r.DiaEdited = true; hit = true; }
            if (mat.Length > 0 && (!emptyOnly || r.Mat.Length == 0)) { r.Mat = mat; r.MatEdited = true; hit = true; }
            if (hit) n++;
        }
        Fill();
        Say($"{n:N0}줄에 넣음" + (dia >= 1 ? $" · 구경 D{dia:0}" : "") + (mat.Length > 0 ? $" · 재질 {mat}" : ""));
    }

    // ───────────────────────────────────────────────────────── 저장
    /// <summary>속성을 도면에 넣는다(SHP = 선을 그려 넣고 · 기존 관 = 그 객체에). toRoutes = 넣은 뒤 노선으로 만들 것을 정하고 닫는다.</summary>
    private void Apply(bool toRoutes)
    {
        if (_rows.Count == 0) { Say("먼저 [SHP 가져오기] 또는 [기존관 고르기]", true); return; }
        try { _grid.CommitEdit(DataGridEditingUnit.Row, true); } catch { }
        var db = _doc.Database;
        int n = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var layers = new Dictionary<int, ObjectId>();
            foreach (var r in _rows)
            {
                Entity? e;
                if (_fromShp && r.Id.IsNull)
                {
                    int key = r.Dia < 1 ? 0 : (int)Math.Round(r.Dia);
                    if (!layers.TryGetValue(key, out ObjectId lay)) layers[key] = lay = CivilUtil.EnsureLayer(db, tr, key == 0 ? "DHP-기존관-구경없음" : "DHP-기존관-D" + key, PipeAttr.ColorOf(key));
                    var pl = new Polyline();
                    for (int i = 0; i < r.Pts.Count; i++) pl.AddVertexAt(i, r.Pts[i], 0, 0, 0);
                    pl.LayerId = lay; pl.ColorIndex = 256;
                    if (key == 0) pl.LineWeight = LineWeight.LineWeight070;
                    r.Id = ms.AppendEntity(pl);
                    tr.AddNewlyCreatedDBObject(pl, true);
                    e = pl;
                }
                else e = r.Id.IsNull || r.Id.IsErased ? null : tr.GetObject(r.Id, OpenMode.ForWrite) as Entity;
                if (e == null) continue;
                PipeAttr.Write(db, tr, e, r.Dia, r.Mat, r.Len);
                n++;
            }
            tr.Commit();
        }
        try { _doc.Editor.UpdateScreen(); } catch { }
        int none = _rows.Count(r => r.Dia < 1);
        Say($"{n:N0}개 객체에 속성(구경 · 관재질 · 연장) 넣음" + (none > 0 ? $" · 구경 없음 {none:N0}개" : ""), none > 0);
        if (!toRoutes) return;
        var sel = Selected();
        foreach (var r in _rows) if ((sel.Count == 0 || sel.Contains(r.No)) && !r.Id.IsNull) ToRoutes.Add(r.Id);
        if (ToRoutes.Count > 60 && MessageBox.Show(this, $"관 {ToRoutes.Count:N0}개를 노선으로 만듭니다(맞닿은 선은 이어서). 많으면 오래 걸립니다. 계속할까요?", "노선으로 만들기", MessageBoxButton.OKCancel) != MessageBoxResult.OK) { ToRoutes.Clear(); return; }
        Close();
    }
}
