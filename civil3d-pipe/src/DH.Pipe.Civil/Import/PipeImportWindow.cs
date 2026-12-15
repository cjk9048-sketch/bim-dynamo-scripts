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
using DH.Pipe.Core.Model;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using DataTable = System.Data.DataTable;

namespace DH.Pipe.Civil;

/// <summary>Map 3D 의 객체 자료(Object Data) 읽기 — 기존 관망도 DWG 는 관경 · 재질을 여기에 들고 있는 일이 많다. 못 읽으면 빈 목록.</summary>
internal static class MapOd
{
    internal static Dictionary<string, string> Read(ObjectId id)
    {
        var res = new Dictionary<string, string>();
        // ★[1208 기록 실측 — 관 30,714개를 고르자 같은 줄 3만 개(기록 3 MB)] 못 읽은 것은 처음 3번과 1만 번마다만 적는다
        try { ReadCore(id, res); } catch (System.Exception ex) { int n = ++_fail; if (n <= 3 || n % 10000 == 0) PipeLog.Line($"[객체 자료] 못 읽음({n:N0}번째) — " + ex.Message); }
        return res;
    }
    private static int _fail;

    /// <summary>그 객체에 달린 첫 객체 자료 표의 이름(없으면 빈 글).</summary>
    internal static string TableOf(ObjectId id)
    {
        try
        {
            var tables = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject.ODTables;
            using var recs = tables.GetObjectRecords(0, id, Autodesk.Gis.Map.Constants.OpenMode.OpenForRead, false);
            foreach (Autodesk.Gis.Map.ObjectData.Record rec in recs) return rec.TableName ?? "";
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return "";
    }

    /// <summary>객체 자료의 표 · 칸 이름으로 쓸 수 있는 글로(빈칸 · 기호는 «_» · 31자).</summary>
    internal static string SafeName(string name)
    {
        var chars = (name ?? "").Trim().Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
        string t = new string(chars);
        if (t.Length == 0) t = "F";
        if (char.IsDigit(t[0])) t = "F" + t;
        return t.Length > 31 ? t[..31] : t;
    }

    /// <summary>
    /// ★[JACK 1203 «열을 추가해서 테이블명도 쳐서 넣으면 객체의 OD 에도 그대로 업데이트»] 표의 칸들을 그 이름의 객체 자료 표에 쓴다.
    /// 표가 없으면 만들고, 칸이 다르면 표의 칸을 이 칸들로 맞춘다(모두 글 칸). 돌려줌 = (쓴 객체 수 · 알림).
    /// </summary>
    internal static (int Done, string Note) Write(Database db, string tableName, IReadOnlyList<string> fields, IReadOnlyList<(ObjectId Id, string[] Vals)> rows)
    {
        try
        {
            var project = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject;
            var tables = project.ODTables;
            string name = SafeName(tableName);
            var names = new List<string>();
            foreach (string f in fields) { string n = SafeName(f); string pick = n; for (int k = 2; names.Contains(pick, StringComparer.OrdinalIgnoreCase); k++) pick = (n.Length > 28 ? n[..28] : n) + "_" + k; names.Add(pick); }
            Autodesk.Gis.Map.ObjectData.FieldDefinitions Defs()
            {
                var d = project.MapUtility.NewODFieldDefinitions();
                for (int i = 0; i < names.Count; i++) d.Add(names[i], fields[i], Autodesk.Gis.Map.Constants.DataType.Character, i);
                return d;
            }
            if (!tables.IsTableDefined(name)) tables.Add(name, Defs(), "DH 관로 — 노선 가져오기", true);
            else
            {
                bool same;
                using (var t0 = tables[name])
                {
                    var fd = t0.FieldDefinitions;
                    same = fd.Count == names.Count;
                    for (int i = 0; same && i < names.Count; i++) if (!string.Equals(fd[i].Name, names[i], StringComparison.OrdinalIgnoreCase)) same = false;
                }
                if (!same) tables.UpdateTable(name, Defs());
            }
            int done = 0;
            using var table = tables[name];
            // ★[JACK 1203 «속성 저장을 누르고 폴리선을 눌러도 OD 값이 없는데» · 기록: AddRecord(record, ObjectId) 에서 MapException]
            //   객체를 열지 않은 채 Id 로 붙이면 지도 부품이 거절했다 → 객체를 쓰기용으로 연 채 붙인다(EPANET 쪽에서 되는 방식)
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var (id, vals) in rows)
                {
                    if (id.IsNull || id.IsErased || tr.GetObject(id, OpenMode.ForWrite) is not Entity ent) continue;
                    using var recs = table.GetObjectTableRecords(0, ent, Autodesk.Gis.Map.Constants.OpenMode.OpenForWrite, false);
                    if (recs.Count == 0)
                    {
                        using var rec = Autodesk.Gis.Map.ObjectData.Record.Create();
                        table.InitRecord(rec);
                        for (int i = 0; i < vals.Length && i < rec.Count; i++) rec[i].Assign(vals[i] ?? "");
                        table.AddRecord(rec, ent);
                    }
                    else
                        foreach (Autodesk.Gis.Map.ObjectData.Record rec in recs)
                        {
                            for (int i = 0; i < vals.Length && i < rec.Count; i++) rec[i].Assign(vals[i] ?? "");
                            recs.UpdateRecord(rec);
                            break;
                        }
                    done++;
                }
                tr.Commit();
            }
            return (done, $"객체 자료(OD) «{name}» 칸 {names.Count}개");
        }
        catch (System.Exception ex) { PipeLog.Line("[객체 자료] 쓰기 — " + ex); return (0, "객체 자료(OD)는 못 씀 — " + ex.Message); }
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

    /// <summary>
    /// ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지»] 객체의 객체 자료(OD) 줄을 표마다 그대로 읽어 둔다(skipTable 표는 빼고) —
    /// 설계 평면선을 잘라 생긴 새 선에 옮겨 적으려고(EpaDockLink). 정수 · 실수 · 글 칸은 그 꼴 그대로 · 그 밖의 칸은 글로. 못 읽으면(지도 부품 없음) 빈 목록.
    /// ★[검토 1205 보통 1] 칸 이름도 함께(길이 칸을 자른 자리 비율로 나누려고 — SplitLens).
    /// </summary>
    internal static List<(string Table, string[] Names, object[] Vals)> Snapshot(ObjectId id, string skipTable = "")
    {
        var res = new List<(string, string[], object[])>();
        try
        {
            var tables = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject.ODTables;
            using var recs = tables.GetObjectRecords(0, id, Autodesk.Gis.Map.Constants.OpenMode.OpenForRead, false);
            foreach (Autodesk.Gis.Map.ObjectData.Record rec in recs)
            {
                if (string.Equals(rec.TableName, skipTable, StringComparison.OrdinalIgnoreCase)) continue;
                var names = new string[rec.Count];
                using (var table = tables[rec.TableName])
                {
                    var defs = table.FieldDefinitions;
                    for (int i = 0; i < rec.Count; i++) names[i] = i < defs.Count ? defs[i].Name : "";
                }
                var vals = new object[rec.Count];
                for (int i = 0; i < rec.Count; i++)
                {
                    var v = rec[i];
                    vals[i] = v.Type switch
                    {
                        Autodesk.Gis.Map.Constants.DataType.Integer => v.Int32Value,
                        Autodesk.Gis.Map.Constants.DataType.Real => v.DoubleValue,
                        _ => v.StrValue ?? "",
                    };
                }
                res.Add((rec.TableName, names, vals));
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[객체 자료] 읽어 두기 — " + ex.Message); }
        return res;
    }

    /// <summary>
    /// ★[검토 1205 보통 1] 읽어 둔 OD 줄을 둘로 자른 선의 앞 · 뒤 몫으로 — 길이 칸만 frac(앞 조각 / 선 전체) 비율로(PipeWords.SplitLens — 합 = 원래 값 ·
    /// 관 자료의 «DBF:» 길이 칸과 같은 함수) · 나머지 칸은 그대로(전: 새 선마다 통째로 복사 → 합이 두 배 · 세 배).
    /// </summary>
    /// <param name="unsplit">숫자로 못 읽어 못 나눈 길이 칸 수(두 몫 모두 그 값 그대로 — ★[검토 1205 L-a] 부르는 쪽이 알림)</param>
    internal static (List<(string Table, string[] Names, object[] Vals)> Front, List<(string Table, string[] Names, object[] Vals)> Rear) SplitLens(
        List<(string Table, string[] Names, object[] Vals)> recs, double frac, out int unsplit)
    {
        unsplit = 0;
        var front = new List<(string, string[], object[])>(recs.Count);
        var rear = new List<(string, string[], object[])>(recs.Count);
        foreach (var (t, names, vals) in recs)
        {
            var (f, r) = DH.Pipe.Core.Model.PipeWords.SplitLens(names, vals, frac, out int bad);
            unsplit += bad;
            front.Add((t, names, f)); rear.Add((t, names, r));
        }
        return (front, rear);
    }

    /// <summary>
    /// ★[검토 1205 보통 1] 객체에 붙어 있는 OD 줄의 길이 칸만 recs(Snapshot 과 같은 차례 — 표마다 n 번째 줄)의 값으로 고친다(자른 뒤 원래 선 = 앞 조각 몫).
    /// 명령 안 · 객체를 쓰기로 열어(Write 와 같은 방식). 돌려줌 = 고친 줄 수 · 실패면 −1(★[검토 1205 L-a] 부르는 쪽이 알림 띠에도).
    /// </summary>
    internal static int SetLens(Database db, ObjectId id, List<(string Table, string[] Names, object[] Vals)> recs)
    {
        if (recs.Count == 0 || id.IsNull || id.IsErased) return 0;
        int n = 0;
        try
        {
            var tables = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject.ODTables;
            using var tr = db.TransactionManager.StartTransaction();
            if (tr.GetObject(id, OpenMode.ForWrite) is not Entity ent) return 0;
            foreach (var grp in recs.GroupBy(r => r.Table, StringComparer.OrdinalIgnoreCase))
            {
                if (!tables.IsTableDefined(grp.Key)) continue;
                var mine = grp.ToList();
                using var table = tables[grp.Key];
                using var rs = table.GetObjectTableRecords(0, ent, Autodesk.Gis.Map.Constants.OpenMode.OpenForWrite, false);
                int k = 0;
                foreach (Autodesk.Gis.Map.ObjectData.Record rec in rs)
                {
                    if (k >= mine.Count) break;
                    var (_, names, vals) = mine[k++];
                    bool any = false;
                    for (int i = 0; i < vals.Length && i < rec.Count && i < names.Length; i++)
                    {
                        if (!DH.Pipe.Core.Model.PipeWords.IsLen(names[i])) continue;
                        switch (vals[i])
                        {
                            case int iv: rec[i].Assign(iv); break;
                            case double dv: rec[i].Assign(dv); break;
                            default: rec[i].Assign(vals[i] as string ?? ""); break;
                        }
                        any = true;
                    }
                    if (any) { rs.UpdateRecord(rec); n++; }
                }
            }
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[객체 자료] 길이 칸 고치기 — " + ex.Message); return -1; }
        return n;
    }

    /// <summary>읽어 둔 OD 줄(Snapshot)을 다른 객체에 새 줄로 붙인다(명령 안 · 객체를 쓰기로 열어 — Write 와 같은 방식). 돌려줌 = 붙인 줄 수 · 실패면 −1(★[검토 1205 L-a]).</summary>
    internal static int Paste(Database db, ObjectId id, List<(string Table, string[] Names, object[] Vals)> recs)
    {
        if (recs.Count == 0 || id.IsNull || id.IsErased) return 0;
        int n = 0;
        try
        {
            var tables = Autodesk.Gis.Map.HostMapApplicationServices.Application.ActiveProject.ODTables;
            using var tr = db.TransactionManager.StartTransaction();
            if (tr.GetObject(id, OpenMode.ForWrite) is not Entity ent) return 0;
            foreach (var (name, _, vals) in recs)
            {
                if (!tables.IsTableDefined(name)) continue;
                using var table = tables[name];
                using var rec = Autodesk.Gis.Map.ObjectData.Record.Create();
                table.InitRecord(rec);
                for (int i = 0; i < vals.Length && i < rec.Count; i++)
                {
                    switch (vals[i])
                    {
                        case int iv: rec[i].Assign(iv); break;
                        case double dv: rec[i].Assign(dv); break;
                        default: rec[i].Assign(vals[i] as string ?? ""); break;
                    }
                }
                table.AddRecord(rec, ent);
                n++;
            }
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[객체 자료] 옮겨 붙이기 — " + ex.Message); return -1; }
        return n;
    }
}

/// <summary>관들을 구경별 색으로 그리는 작은 그림(창에 맞춤). 구경 없는 관 = 두꺼운 빨강 · 고른 관 = 흰 테.</summary>
internal sealed class PipeNetView : FrameworkElement
{
    internal List<(List<Point2d> Pts, double Dia, bool Sel)> Items = new();
    /// <summary>바탕에 까는 위성지도(도면에 깔린 것).</summary>
    internal List<SatBase.Tile> BaseMap = new();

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
        if (BaseMap.Count > 0)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            dc.PushOpacity(0.78);
            foreach (var t in BaseMap) { var a = T(new Point2d(t.X0, t.Y1)); var z = T(new Point2d(t.X1, t.Y0)); if (z.X > a.X && z.Y > a.Y) dc.DrawImage(t.Image, new Rect(a, z)); }
            dc.Pop(); dc.Pop();
        }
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
    // ★[JACK 1203 «모양만 엑셀처럼 보이지 기능이 그렇지 않아 — 셀 단위로 눌러 작성 · 편집 · 여러 셀 드래그로 한 번에 · 열 추가 · 테이블명을 쳐 넣으면 객체의 OD 에도» · «한마디로 DBF 편집기»]
    //   표가 곧 편집기다: 칸을 눌러 바로 치고(여러 칸을 끌어 고른 채 치면 모두에) · Delete = 지움 · Ctrl+C / Ctrl+V · 열 더하기 / 이름 바꾸기 / 지우기(열 제목의 오른쪽 단추).
    //   줄(객체)은 못 더하고 못 지운다. 위의 «고른 줄에 넣기 · 빈 곳 모두에 넣기»는 없앴다.
    private readonly TextBox _odName = new() { Width = 110, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6), Text = "DH_PIPE", ToolTip = "저장할 때 표의 칸들이 이 이름의 객체 자료(OD) 표로 객체에 들어감" };
    // ★[JACK 1203 «열 추가 시 쳐 넣는 것보단 어차피 필요한 건 관재질 · 구경 — 드롭박스에서 고르게»] 더할 열은 고른다(다른 이름은 쳐도 됨)
    private readonly ComboBox _newCol = new() { Width = 100, Height = 26, IsEditable = true, Margin = new Thickness(0, 0, 6, 6), ToolTip = "더할 열 — 구경 · 관재질(다른 이름은 직접 치기)" };
    private bool _editing, _fillBusy;
    // ★[JACK 1203 «엑셀처럼 한 칸 쓰고 셀 귀퉁이의 + 표시를 드래그해서 채워 넣기 · 테이블에 필터 기능도»]
    //   채우기 손잡이: 고른 칸들의 오른쪽 아래 귀퉁이의 작은 네모 — 위 · 아래로 끌면 그 줄들에 같은 값(여러 줄을 골랐으면 그 차례를 되풀이)
    //   필터: 열 제목의 오른쪽 단추 → 그 열의 값들 가운데 보일 것을 고름(여러 열을 함께 걸 수 있음) · 위의 [필터 지우기]
    private readonly Canvas _overlay = new() { IsHitTestVisible = true, Background = null, ClipToBounds = true };
    private readonly Border _handle = new() { Width = 8, Height = 8, Background = PipeUi.Ink, BorderBrush = PipeUi.View, BorderThickness = new Thickness(1), Cursor = System.Windows.Input.Cursors.Cross, Visibility = System.Windows.Visibility.Collapsed, ToolTip = "끌어서 채우기" };
    private readonly System.Windows.Shapes.Rectangle _dragBox = new() { Stroke = PipeUi.Ink, StrokeThickness = 1, StrokeDashArray = new System.Windows.Media.DoubleCollection { 3, 2 }, Visibility = System.Windows.Visibility.Collapsed, IsHitTestVisible = false };
    private bool _dragging; private int _dragTo = -1;
    private readonly Dictionary<string, HashSet<string>> _filters = new();      // 열 이름 → 보일 값들
    private Button? _clearFilter;
    /// <summary>못 고치는 열(객체에서 나오는 값).</summary>
    private static bool Fixed(string col) => col is "번호" or "연장" or "레이어";
    /// <summary>이름을 못 바꾸고 못 지우는 열.</summary>
    private static bool Core(string col) => col is "번호" or "연장" or "레이어";
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sum = PipeUi.Note("");
    private readonly WrapPanel _legend = new();
    private Button? _apply;

    /// <summary>[노선으로 만들기]로 닫았을 때 — 노선으로 만들 관 객체들.</summary>
    internal List<ObjectId> ToRoutes { get; } = new();

    internal static PipeImportWindow ShowIt(Document doc, List<ObjectId>? preload = null, string preloadName = "")
    {
        var w = new PipeImportWindow(doc);
        // [JACK 1214] 평면도 창의 [노선 가져오기] 아래 단추(객체 선택 · 선택객체 레이어 · 선택객체 연결관)로 미리 고른 것 — 창이 뜨면 바로 표에
        if (preload is { Count: > 0 })
            w.ContentRendered += (_, _) => { try { w.LoadIds(preload, preloadName); } catch (System.Exception ex) { w.Say("불러오기 실패 — 사유: " + ex.Message, true); } };
        AcadApp.ShowModalWindow(w);
        return w;
    }

    private static bool IsPipeLine(Entity e) => e is Polyline or Line or Polyline2d or Polyline3d;
    private static List<Point2d> PtsOf(Transaction tr, Entity e)
    {
        var pts = new List<Point2d>();
        switch (e)
        {
            case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint2dAt(i)); break;
            case Line ln: pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); break;
            case Polyline3d p3: foreach (ObjectId vid in p3) if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
            case Polyline2d p2: foreach (ObjectId vid in p2) if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v2) pts.Add(new Point2d(v2.Position.X, v2.Position.Y)); break;
        }
        return pts;
    }

    /// <summary>
    /// ★[JACK 1214 «노선 가져오기를 누르면 버튼이 아래로 확장 — 객체 선택 · 선택객체 레이어 · 선택객체 연결관 · 각각에 알맞는 실행 ·
    ///   객체 선택은 하나씩 누르거나 다중 선택 · 엔터나 스페이스바로 선택 완료»] 창을 띄우기 전에 도면에서 고른다.
    ///   pick = 고른 것만 · layer = 누른 객체의 레이어 전체 · linked = 누른 객체에 이어진(끝이 닿은) 선 전부. 돌려줌 = (객체들 · 표 제목) · 취소면 null.
    /// </summary>
    internal static (List<ObjectId> Ids, string Name)? PickForImport(Document doc, string mode)
    {
        var db = doc.Database; var ed = doc.Editor;
        var ids = new List<ObjectId>();
        if (mode == "pick")
        {
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,POLYLINE") });
            var pso = new PromptSelectionOptions { MessageForAdding = "\n가져올 관 객체 고르기(하나씩 · 여러 개 · Enter 또는 Space = 선택 완료): ", MessageForRemoval = "\n뺄 객체 고르기: " };
            var psr = ed.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK || psr.Value == null) return null;
            ids.AddRange(psr.Value.GetObjectIds());
            return ids.Count == 0 ? null : (ids, $"고른 객체 {ids.Count:N0}개");
        }
        var peo = new PromptEntityOptions(mode == "linked" ? "\n관 객체 하나 누르기(그 객체에 이어진 선 · 폴리선이 모두 잡힘): " : "\n관 객체 하나 누르기(그 레이어의 모든 선 · 폴리선이 잡힘): ");
        peo.SetRejectMessage("\n선 · 폴리선만 가능");
        peo.AddAllowedClass(typeof(Polyline), false); peo.AddAllowedClass(typeof(Line), false); peo.AddAllowedClass(typeof(Polyline2d), false); peo.AddAllowedClass(typeof(Polyline3d), false);
        var per = ed.GetEntity(peo);
        if (per.Status != PromptStatus.OK) return null;
        using var tr = db.TransactionManager.StartTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        string layer = ((Entity)tr.GetObject(per.ObjectId, OpenMode.ForRead)).Layer;
        if (mode != "linked")
        {
            foreach (ObjectId id in ms)
                if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer == layer && IsPipeLine(e)) ids.Add(id);
            tr.Commit();
            return (ids, "레이어 «" + layer + "»");
        }
        // 이어진 관: 끝이 다른 선의 끝 · 가운데에 닿은(Touch 안) 것을 따라 퍼져 나간다 — 가운데끼리 엇갈린 선(상월 · 하월)은 이어진 것이 아님
        const double Touch = 0.05, CellSize = 10;
        var all = new List<(ObjectId Id, List<Point2d> Pts)>();
        foreach (ObjectId id in ms)
        {
            if (id.ObjectClass.DxfName is not ("LINE" or "LWPOLYLINE" or "POLYLINE")) continue;
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || !IsPipeLine(e)) continue;
            var pts = PtsOf(tr, e);
            if (pts.Count >= 2) all.Add((id, pts));
        }
        tr.Commit();
        static (long, long) Key(Point2d p) => ((long)Math.Floor(p.X / CellSize), (long)Math.Floor(p.Y / CellSize));
        var segCells = new Dictionary<(long, long), List<int>>();      // 칸 → 그 칸을 지나는 선(번호)
        var endCells = new Dictionary<(long, long), List<int>>();      // 칸 → 그 칸에 끝이 있는 선
        void Put(Dictionary<(long, long), List<int>> d, (long, long) k, int i) { if (!d.TryGetValue(k, out var l)) d[k] = l = new(); if (l.Count == 0 || l[^1] != i) l.Add(i); }
        for (int i = 0; i < all.Count; i++)
        {
            var pts = all[i].Pts;
            Put(endCells, Key(pts[0]), i); Put(endCells, Key(pts[^1]), i);
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                double len = pts[k].GetDistanceTo(pts[k + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(len / (CellSize * 0.5)));
                for (int q = 0; q <= n; q++) Put(segCells, Key(new Point2d(pts[k].X + (pts[k + 1].X - pts[k].X) * q / n, pts[k].Y + (pts[k + 1].Y - pts[k].Y) * q / n)), i);
            }
        }
        static double DistTo(List<Point2d> line, Point2d p)
        {
            double best = double.MaxValue;
            for (int k = 0; k + 1 < line.Count; k++)
            {
                double vx = line[k + 1].X - line[k].X, vy = line[k + 1].Y - line[k].Y, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((p.X - line[k].X) * vx + (p.Y - line[k].Y) * vy) / l2, 0, 1);
                double dx = p.X - (line[k].X + vx * t), dy = p.Y - (line[k].Y + vy * t);
                best = Math.Min(best, dx * dx + dy * dy);
            }
            return Math.Sqrt(best);
        }
        IEnumerable<int> Near(Dictionary<(long, long), List<int>> d, Point2d p)
        {
            var (cx, cy) = Key(p);
            for (long ax = -1; ax <= 1; ax++) for (long ay = -1; ay <= 1; ay++) if (d.TryGetValue((cx + ax, cy + ay), out var l)) foreach (int i in l) yield return i;
        }
        int start = all.FindIndex(a => a.Id == per.ObjectId);
        if (start < 0) return null;
        var seen = new HashSet<int> { start };
        var todo = new Queue<int>(); todo.Enqueue(start);
        while (todo.Count > 0)
        {
            int cur = todo.Dequeue();
            var cp = all[cur].Pts;
            // ① 내 끝이 닿은 선
            foreach (var e in new[] { cp[0], cp[^1] })
                foreach (int j in Near(segCells, e))
                    if (!seen.Contains(j) && DistTo(all[j].Pts, e) <= Touch) { seen.Add(j); todo.Enqueue(j); }
            // ② 끝이 내 위에 닿은 선
            var cand = new HashSet<int>();
            for (int k = 0; k + 1 < cp.Count; k++)
            {
                double len = cp[k].GetDistanceTo(cp[k + 1]);
                int n = Math.Max(1, (int)Math.Ceiling(len / (CellSize * 0.5)));
                for (int q = 0; q <= n; q++) foreach (int j in Near(endCells, new Point2d(cp[k].X + (cp[k + 1].X - cp[k].X) * q / n, cp[k].Y + (cp[k + 1].Y - cp[k].Y) * q / n))) if (!seen.Contains(j)) cand.Add(j);
            }
            foreach (int j in cand)
            {
                var jp = all[j].Pts;
                if (DistTo(cp, jp[0]) <= Touch || DistTo(cp, jp[^1]) <= Touch) { seen.Add(j); todo.Enqueue(j); }
            }
        }
        ids.AddRange(seen.Select(i => all[i].Id));
        return (ids, $"이어진 관 {ids.Count:N0}개(«{layer}» 의 객체에서)");
    }

    private PipeImportWindow(Document doc)
    {
        _doc = doc;
        _view.BaseMap = SatBase.Load(doc.Database);
        Title = "노선 가져오기";
        Width = 1280; Height = 800; MinWidth = 900; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Button B(string text, string tip, Action run, bool primary = false) { var b = PipeUi.Btn(text, tip, () => Safe(run), primary); b.Height = 28; b.Padding = new Thickness(12, 0, 12, 0); return b; }
        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(B("SHP 가져오기", "관로 선 SHP 를 불러옴 — 속성 표와 구경별 색 그림이 뜸", LoadShp, true));
        top.Children.Add(B("기존관 고르기", "모형에서 관 객체 하나를 누르면 그 레이어의 모든 선 · 폴리선이 잡힘", PickLayer, true));
        top.Children.Add(B("해석한 관 가져오기", "관망해석(EPANET)에서 «평면도로 관로 보내기»로 보낸 관을 바로 불러옴 — 구경 · 해석 결과가 객체 자료(OD)에 들어 있음", LoadSent, true));
        var l1 = PipeUi.Lab("구경 칸"); l1.Margin = new Thickness(14, 0, 5, 6); top.Children.Add(l1); top.Children.Add(_diaCol);
        top.Children.Add(PipeUi.Lab("재질 칸")); top.Children.Add(_matCol);
        _diaCol.ToolTip = "구경으로 쓸 열 — 구경 · 관경 · 관구경 이름의 열은 저절로 잡힘";
        _matCol.ToolTip = "관재질로 쓸 열 — 관재질 · 관종 이름의 열은 저절로 잡힘";
        _diaCol.SelectionChanged += (_, _) => { if (!_sync) { Map(); Fill(); } };
        _matCol.SelectionChanged += (_, _) => { if (!_sync) { Map(); Fill(); } };

        var bulk = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        bulk.Children.Add(PipeUi.Lab("OD 표 이름")); bulk.Children.Add(_odName);
        bulk.Children.Add(PipeUi.Lab("열")); bulk.Children.Add(_newCol);
        _newCol.Items.Add("구경"); _newCol.Items.Add("관재질"); _newCol.SelectedIndex = 0;
        bulk.Children.Add(B("열 추가", "고른 이름의 열을 표 끝에 더함(구경 = 관경 = 관구경 · 관재질 = 관종 — 어느 이름이든 같은 것으로 알아봄)", AddColumn));
        bulk.Children.Add(B("열 삭제", "지금 칸이 있는 열(여러 열을 골랐으면 그 열들)을 지움 — 번호 · 연장 · 레이어는 못 지움", DeleteColumns));
        _clearFilter = B("필터 지우기", "걸어 둔 필터를 모두 풂 — 필터는 열 제목을 오른쪽 단추로 눌러 건다", () => { _filters.Clear(); ApplyFilter(); });
        _clearFilter.Visibility = System.Windows.Visibility.Collapsed;
        bulk.Children.Add(_clearFilter);
        _newCol.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Safe(AddColumn); } };

        _grid.AutoGenerateColumns = false; _grid.CanUserAddRows = false; _grid.CanUserDeleteRows = false; _grid.CanUserSortColumns = false; _grid.CanUserReorderColumns = false;
        _grid.SelectionUnit = DataGridSelectionUnit.Cell; _grid.SelectionMode = DataGridSelectionMode.Extended; _grid.ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column; _grid.GridLinesVisibility = DataGridGridLinesVisibility.All; _grid.VerticalGridLinesBrush = PipeUi.Line;
        _grid.Background = PipeUi.View; _grid.RowBackground = PipeUi.Field; _grid.AlternatingRowBackground = PipeUi.Card; _grid.Foreground = PipeUi.Ink; _grid.BorderBrush = PipeUi.Line;
        _grid.HorizontalGridLinesBrush = PipeUi.Line; _grid.RowHeight = 24; _grid.FontSize = 12; _grid.EnableRowVirtualization = true; _grid.EnableColumnVirtualization = true;
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(BackgroundProperty, PipeUi.Card)); hs.Setters.Add(new Setter(ForegroundProperty, PipeUi.Sub));
        hs.Setters.Add(new Setter(PaddingProperty, new Thickness(6, 4, 6, 4))); hs.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        hs.Setters.Add(new Setter(BorderBrushProperty, PipeUi.Line)); hs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        hs.Setters.Add(new EventSetter(MouseRightButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler(HeaderMenu)));
        _grid.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0))); cs.Setters.Add(new Setter(PaddingProperty, new Thickness(4, 0, 4, 0)));
        var selTrig = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selTrig.Setters.Add(new Setter(BackgroundProperty, PipeUi.Tint)); selTrig.Setters.Add(new Setter(ForegroundProperty, PipeUi.Ink));
        cs.Triggers.Add(selTrig);
        _grid.CellStyle = cs;
        _grid.SelectedCellsChanged += (_, _) => Redraw();
        _grid.BeginningEdit += (_, _) => _editing = true;
        _grid.CellEditEnding += (_, e) =>
        {
            _editing = false;
            if (e.EditAction != DataGridEditAction.Commit || e.EditingElement is not TextBox tb) return;
            string text = tb.Text;
            int col = e.Column.DisplayIndex;
            // 여러 칸을 고른 채 쳤으면 고른 칸 모두에 같은 값(엑셀의 Ctrl+Enter)
            Dispatcher.BeginInvoke(new Action(() => { if (_grid.SelectedCells.Count > 1) FillSelected(text); FromTable(); Summary(); Redraw(); }));
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            // ★[JACK 1203 «셀이 방향키나 탭으로도 이동이 되어야»] 고르는 중의 방향키 · Tab · Enter 는 표가 스스로 옮긴다.
            //   치는 중에는: 위 · 아래 = 넣고 그 쪽 칸으로 / 왼쪽 · 오른쪽 = 글의 끝에 닿았을 때 넣고 옆 칸으로(엑셀처럼) · Tab / Enter 는 표가 넣고 옮긴다
            if (_editing)
            {
                var tbx = System.Windows.Input.Keyboard.FocusedElement as TextBox;
                int dr = e.Key == System.Windows.Input.Key.Up ? -1 : e.Key == System.Windows.Input.Key.Down ? 1 : 0;
                int dc = e.Key == System.Windows.Input.Key.Left && (tbx == null || (tbx.CaretIndex == 0 && tbx.SelectionLength == 0)) ? -1
                       : e.Key == System.Windows.Input.Key.Right && (tbx == null || (tbx.CaretIndex >= tbx.Text.Length && tbx.SelectionLength == 0)) ? 1 : 0;
                if (dr == 0 && dc == 0) return;
                e.Handled = true;
                try { _grid.CommitEdit(DataGridEditingUnit.Cell, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                MoveCell(dr, dc);
                return;
            }
            bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            if (e.Key == System.Windows.Input.Key.Delete) { e.Handled = true; Safe(() => { FillSelected(""); FromTable(); Summary(); Redraw(); }); }
            else if (ctrl && e.Key == System.Windows.Input.Key.V) { e.Handled = true; Safe(Paste); }
        };

        var left = new DockPanel();
        DockPanel.SetDock(bulk, Dock.Top); left.Children.Add(bulk);
        DockPanel.SetDock(_sum, Dock.Bottom); left.Children.Add(_sum);
        _overlay.Children.Add(_dragBox); _overlay.Children.Add(_handle);
        var gridHost = new Grid();
        gridHost.Children.Add(PipeUi.Frame(_grid));
        gridHost.Children.Add(_overlay);
        left.Children.Add(gridHost);
        _grid.SelectedCellsChanged += (_, _) => PlaceHandle();
        _grid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => PlaceHandle()));
        _grid.SizeChanged += (_, _) => PlaceHandle();
        _handle.MouseLeftButtonDown += (_, e) => { if (SelBlock() == null) return; _dragging = true; _dragTo = -1; _handle.CaptureMouse(); e.Handled = true; };
        _handle.MouseMove += (_, e) => { if (_dragging) DragMove(e.GetPosition(_grid)); };
        _handle.MouseLeftButtonUp += (_, e) => { if (!_dragging) return; _dragging = false; _handle.ReleaseMouseCapture(); _dragBox.Visibility = System.Windows.Visibility.Collapsed; e.Handled = true; Safe(DragFill); };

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

        _apply = PipeUi.Btn("속성 저장", "표의 값을 도면의 객체에 넣음 — 구경 · 관재질 · 연장 + 모든 열을 위에 적은 이름의 객체 자료(OD) 표로(SHP 는 도면에 선으로 그려 넣음)", () => Safe(() => Apply(false)), primary: true);
        var routes = PipeUi.Btn("노선으로 만들기", "속성을 저장하고 관 전부를 실시설계 노선으로(줄을 둘 이상 골랐으면 그 줄들만) — 맞닿은 선은 한 노선으로 이음", () => Safe(() => Apply(true)));
        var close = PipeUi.Btn("닫기", "창 닫기", Close);
        PipeUi.Shell(this, "노선 가져오기", "SHP 또는 도면의 기존 관 → 표에서 바로 고치기 → 저장(객체 자료 OD)", root, _state, routes, _apply, close);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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

    private void PickLayer() => LoadLayer(null);

    private const string SentLayer = "EPANET-Pipes";

    /// <summary>
    /// ★[JACK 1203 «관망해석에서 노선을 정하고 평면으로 보내 설계»] 관망해석(EPANET)에서 «평면도로 보낸 관»을 바로 불러온다 — 누를 것 없이 그 레이어(EPANET-Pipes) 전부.
    /// </summary>
    private void LoadSent()
    {
        bool has;
        using (var tr0 = _doc.Database.TransactionManager.StartTransaction())
        {
            has = ((LayerTable)tr0.GetObject(_doc.Database.LayerTableId, OpenMode.ForRead)).Has(SentLayer);
            tr0.Commit();
        }
        if (!has) { Say("관망해석에서 보낸 관 없음 → 관망해석(EPANET)에서 관을 고르고 «평면도로 관로 보내기»", true); return; }
        LoadLayer(SentLayer);
    }

    private void LoadLayer(string? fixedLayer)
    {
        var db = _doc.Database;
        string layer = fixedLayer ?? "";
        var ids = new List<ObjectId>();
        if (fixedLayer == null)
            using (_doc.Editor.StartUserInteraction(this))
            {
                var peo = new PromptEntityOptions("\n기존 관 객체 하나 누르기(그 레이어의 모든 선 · 폴리선이 잡힘): ");
                var per = _doc.Editor.GetEntity(peo);
                if (per.Status != PromptStatus.OK) return;
                using var trL = db.TransactionManager.StartTransaction();
                layer = ((Entity)trL.GetObject(per.ObjectId, OpenMode.ForRead)).Layer;
                trL.Commit();
            }
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || e.Layer != layer) continue;
                if (e is Polyline or Line or Polyline2d or Polyline3d) ids.Add(id);
            }
            tr.Commit();
        }
        LoadIds(ids, "레이어 «" + layer + "»");
    }

    /// <summary>고른 객체(선 · 폴리선)를 표에 올린다 — 레이어 통째 · 하나씩 고른 것 · 이어진 관 모두 같은 길.</summary>
    private void LoadIds(List<ObjectId> ids, string source)
    {
        var db = _doc.Database;
        _rows.Clear(); _cols.Clear();
        _fromShp = false; _source = source;
        var cols = new List<string>();
        int no = 0, haveAttr = 0;
        string odTable = "";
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
                if (odTable.Length == 0) odTable = MapOd.TableOf(id);
                // 전에 저장한 우리 속성이 있으면 그 값부터
                var mine = PipeAttr.Read(e);
                if (mine != null)
                {
                    // 구경 · 관재질 열이 없는 객체면 전에 저장한 값을 그 이름의 열로 보인다(있으면 열의 값이 먼저)
                    if (mine.Dn >= 1 && PipeWords.FindDia(row.Attr.Keys).Length == 0) { row.Attr["구경"] = mine.Dn.ToString("0.###", CultureInfo.InvariantCulture); haveAttr++; }
                    if (mine.Mat.Length > 0 && PipeWords.FindMat(row.Attr.Keys).Length == 0) row.Attr["관재질"] = mine.Mat;
                }
                foreach (string k in row.Attr.Keys) if (!cols.Contains(k)) cols.Add(k);
                _rows.Add(row);
            }
            tr.Commit();
        }
        _cols.AddRange(cols);
        if (odTable.Length > 0) _odName.Text = odTable;
        Loaded2($"{_source} — 관 {_rows.Count:N0}개 · 속성 칸 {_cols.Count}개" + (haveAttr > 0 ? $" · 전에 저장한 속성 {haveAttr:N0}개" : ""));
    }

    private static double Length(List<Point2d> pts) { double l = 0; for (int i = 0; i + 1 < pts.Count; i++) l += pts[i].GetDistanceTo(pts[i + 1]); return l; }

    private void Loaded2(string msg)
    {
        _sync = true;
        foreach (var (box, pick) in new[] { (_diaCol, PipeWords.FindDia(_cols)), (_matCol, PipeWords.FindMat(_cols)) })
        {
            box.Items.Clear();
            box.Items.Add("(없음)");
            foreach (string c in _cols) box.Items.Add(c);
            box.SelectedIndex = Math.Max(0, box.Items.IndexOf(pick));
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
            r.Dia = dc.Length > 0 && r.Attr.TryGetValue(dc, out string? dv) ? NetImport.Number(dv) : 0;
            r.Mat = mc.Length > 0 && r.Attr.TryGetValue(mc, out string? mv) ? mv.Trim() : "";
        }
    }

    // ───────────────────────────────────────────────────────── 표 · 그림
    private void Fill()
    {
        var t = new DataTable();
        t.Columns.Add("번호", typeof(string)); t.Columns.Add("연장", typeof(string));
        foreach (string c in _cols) { string n = c; while (t.Columns.Contains(n)) n += "_"; t.Columns.Add(n, typeof(string)); }
        foreach (var r in _rows.Take(20000))
        {
            var dr = t.NewRow();
            dr[0] = r.No.ToString(CultureInfo.InvariantCulture); dr[1] = r.Len.ToString("0.00", CultureInfo.InvariantCulture);
            for (int i = 0; i < _cols.Count; i++) dr[2 + i] = r.Attr.TryGetValue(_cols[i], out string? v) ? v : "";
            t.Rows.Add(dr);
        }
        _table = t;
        // 열은 «자리 번호»로 묶는다 — 열 이름에 «.» · «/» · 빈칸이 있어도 값이 보이고 고쳐지게
        _grid.Columns.Clear();
        string[] heads = new[] { "번호", "연장" }.Concat(_cols).ToArray();
        for (int i = 0; i < heads.Length; i++)
        {
            bool ro = Fixed(heads[i]);
            var col = new DataGridTextColumn
            {
                Header = heads[i], IsReadOnly = ro, MinWidth = 46,
                Binding = new Binding("[" + i.ToString(CultureInfo.InvariantCulture) + "]") { Mode = ro ? BindingMode.OneWay : BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            };
            if (ro) col.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.ForegroundProperty, PipeUi.Sub) } };
            _grid.Columns.Add(col);
        }
        _grid.ItemsSource = t.DefaultView;
        foreach (string gone in _filters.Keys.Where(k => !heads.Contains(k)).ToList()) _filters.Remove(gone);
        ApplyFilter(false);
        Summary();
        Redraw();
    }

    // ───────────────────────────────────────────────────────── 보이는 줄의 차례(필터가 걸려 있으면 표의 차례와 다르다)
    private int ViewIndex(DataRowView rv) { var v = _table.DefaultView; for (int i = 0; i < v.Count; i++) if (ReferenceEquals(v[i].Row, rv.Row)) return i; return -1; }

    /// <summary>고른 칸들이 이루는 네모(보이는 줄 차례 · 열 차례) — 없으면 null.</summary>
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

    /// <summary>그 칸의 자리(표 안의 좌표) — 화면에 안 보이면 null.</summary>
    private Rect? CellRect(int viewRow, int col)
    {
        try
        {
            if (viewRow < 0 || viewRow >= _table.DefaultView.Count || col < 0 || col >= _grid.Columns.Count) return null;
            if (_grid.ItemContainerGenerator.ContainerFromItem(_table.DefaultView[viewRow]) is not DataGridRow row) return null;
            if (_grid.Columns[col].GetCellContent(row)?.Parent is not FrameworkElement cell) return null;
            var p = cell.TransformToVisual(_overlay).Transform(new Point(0, 0));      // 손잡이를 얹은 판(표와 같은 자리) 기준
            return new Rect(p.X, p.Y, cell.ActualWidth, cell.ActualHeight);
        }
        catch { return null; }
    }

    /// <summary>채우기 손잡이를 고른 칸들의 오른쪽 아래 귀퉁이에 둔다.</summary>
    private void PlaceHandle()
    {
        if (_dragging) return;
        var b = SelBlock();
        var rc = b == null ? null : CellRect(b.Value.R1, b.Value.C1);
        bool editable = b != null && Enumerable.Range(b.Value.C0, b.Value.C1 - b.Value.C0 + 1).Any(c => !_grid.Columns[c].IsReadOnly);
        if (rc == null || !editable) { _handle.Visibility = System.Windows.Visibility.Collapsed; return; }
        Canvas.SetLeft(_handle, rc.Value.Right - 5); Canvas.SetTop(_handle, rc.Value.Bottom - 5);
        _handle.Visibility = System.Windows.Visibility.Visible;
    }

    private void DragMove(Point at)
    {
        var b = SelBlock();
        if (b == null) return;
        // 마우스 아래의 줄
        int row = -1;
        if (System.Windows.Media.VisualTreeHelper.HitTest(_grid, at)?.VisualHit is DependencyObject hit)
        {
            DependencyObject? d = hit;
            while (d != null && d is not DataGridRow) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            if (d is DataGridRow dr && dr.Item is DataRowView rv) row = ViewIndex(rv);
        }
        if (row < 0) return;
        _dragTo = row;
        int top = Math.Min(row, b.Value.R0), bottom = Math.Max(row, b.Value.R1);
        var a = CellRect(top, b.Value.C0); var z = CellRect(bottom, b.Value.C1);
        if (a == null || z == null) { _dragBox.Visibility = System.Windows.Visibility.Collapsed; return; }
        Canvas.SetLeft(_dragBox, a.Value.Left); Canvas.SetTop(_dragBox, a.Value.Top);
        _dragBox.Width = Math.Max(0, z.Value.Right - a.Value.Left); _dragBox.Height = Math.Max(0, z.Value.Bottom - a.Value.Top);
        _dragBox.Visibility = System.Windows.Visibility.Visible;
    }

    /// <summary>끌어다 놓은 줄까지 채운다 — 고른 줄들의 값을 차례로 되풀이(위로 끌면 위쪽으로).</summary>
    private void DragFill()
    {
        var b = SelBlock();
        if (b == null || _dragTo < 0) { PlaceHandle(); return; }
        var (r0, r1, c0, c1) = b.Value;
        int n = r1 - r0 + 1, put = 0;
        var view = _table.DefaultView;
        IEnumerable<int> targets = _dragTo > r1 ? Enumerable.Range(r1 + 1, _dragTo - r1) : _dragTo < r0 ? Enumerable.Range(_dragTo, r0 - _dragTo) : Enumerable.Empty<int>();
        foreach (int r in targets)
        {
            int src = _dragTo > r1 ? r0 + (r - r0) % n : r1 - (r1 - r) % n;
            for (int c = c0; c <= c1; c++)
            {
                if (_grid.Columns[c].IsReadOnly) continue;
                view[r].Row[c] = view[src].Row[c]; put++;
            }
        }
        if (put > 0)
        {
            // 채운 범위까지 골라 둔다(엑셀처럼)
            int top = Math.Min(_dragTo, r0), bottom = Math.Max(_dragTo, r1);
            _grid.SelectedCells.Clear();
            for (int r = top; r <= bottom; r++) for (int c = c0; c <= c1; c++) _grid.SelectedCells.Add(new DataGridCellInfo(view[r], _grid.Columns[c]));
            FromTable(); Summary(); Redraw();
            Say($"{put:N0}칸 채움");
        }
        _dragTo = -1;
        PlaceHandle();
    }

    // ───────────────────────────────────────────────────────── 필터
    private static string ColRef(string name) => "[" + name.Replace("\\", "\\\\").Replace("]", "\\]") + "]";

    /// <summary>걸어 둔 필터를 표에 건다(여러 열 = 모두 맞는 줄만).</summary>
    private void ApplyFilter(bool tell = true)
    {
        var parts = new List<string>();
        foreach (var (col, vals) in _filters)
        {
            if (!_table.Columns.Contains(col) || vals.Count == 0) continue;
            var ors = new List<string>();
            var named = vals.Where(v => v.Length > 0).Select(v => "'" + v.Replace("'", "''") + "'").ToList();
            if (named.Count > 0) ors.Add($"{ColRef(col)} IN ({string.Join(",", named)})");
            if (vals.Contains("")) ors.Add($"({ColRef(col)} IS NULL OR {ColRef(col)} = '')");
            parts.Add("(" + string.Join(" OR ", ors) + ")");
        }
        try { _table.DefaultView.RowFilter = string.Join(" AND ", parts); }
        catch (System.Exception ex) { _table.DefaultView.RowFilter = ""; _filters.Clear(); Say("필터를 못 검 — " + ex.Message, true); }
        if (_clearFilter != null) _clearFilter.Visibility = _filters.Count > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (tell) Say(_filters.Count == 0 ? "필터 없음 — 모든 줄" : $"필터: {string.Join(" · ", _filters.Select(f => f.Key + " = " + string.Join("/", f.Value.Select(v => v.Length == 0 ? "(빈 칸)" : v).Take(4)) + (f.Value.Count > 4 ? "…" : "")))} — {_table.DefaultView.Count:N0}줄 보임");
        Dispatcher.BeginInvoke(new Action(PlaceHandle), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>열 제목의 메뉴에 그 열의 필터 항목을 넣는다 — 값마다 켜고 끄기.</summary>
    private void FilterItems(ContextMenu m, string name)
    {
        if (!_table.Columns.Contains(name)) return;
        int ci = _table.Columns.IndexOf(name);
        var values = _table.Rows.Cast<DataRow>().Select(r => (r[ci] as string ?? "").Trim()).GroupBy(v => v).OrderBy(g => g.Key.Length == 0 ? 0 : 1).ThenBy(g => NetImport.Number(g.Key)).ThenBy(g => g.Key).ToList();
        m.Items.Add(PipeMenu.Head($"필터 — «{name}»의 값"));
        _filters.TryGetValue(name, out var on);
        foreach (var g in values.Take(40))
        {
            string v = g.Key;
            var it = new MenuItem { Header = v.Length == 0 ? "(빈 칸)" : v, InputGestureText = $"{g.Count():N0}", IsCheckable = true, IsChecked = on != null && on.Contains(v), StaysOpenOnClick = true };
            it.Click += (_, _) =>
            {
                if (!_filters.TryGetValue(name, out var set)) _filters[name] = set = new HashSet<string>();
                if (it.IsChecked) set.Add(v); else set.Remove(v);
                if (set.Count == 0) _filters.Remove(name);
                ApplyFilter();
            };
            m.Items.Add(it);
        }
        if (values.Count > 40) m.Items.Add(PipeMenu.Head($"… 값이 {values.Count - 40:N0}가지 더 있음"));
        if (on != null)
        {
            m.Items.Add(PipeMenu.Item("이 열의 필터 풀기", "unfilter", () => { _filters.Remove(name); ApplyFilter(); }));
        }
    }

    /// <summary>표의 값을 자료로 옮긴다(칸을 고친 뒤 · 붙여 넣은 뒤) — 구경 · 관재질은 손으로 고친 것으로 적고, 나머지 열은 속성으로.</summary>
    private void FromTable()
    {
        var byNo = _rows.ToDictionary(r => r.No);
        foreach (DataRow dr in _table.Rows)
        {
            if (!int.TryParse(dr[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no) || !byNo.TryGetValue(no, out var r)) continue;
            for (int i = 0; i < _cols.Count; i++) if (!Fixed(_cols[i])) r.Attr[_cols[i]] = dr[2 + i] as string ?? "";
        }
        Map();      // 구경 · 관재질은 그 열의 값에서
    }

    /// <summary>지금 칸에서 줄 · 열을 그만큼 옮긴 칸을 고른다(표 밖으로는 안 나간다).</summary>
    private void MoveCell(int dr, int dc)
    {
        var cur = _grid.CurrentCell;
        if (cur.Item is not DataRowView rv || cur.Column == null) return;
        int r = Math.Clamp(ViewIndex(rv) + dr, 0, _table.DefaultView.Count - 1), c = Math.Clamp(cur.Column.DisplayIndex + dc, 0, _grid.Columns.Count - 1);
        var item = _table.DefaultView[r];
        var info = new DataGridCellInfo(item, _grid.Columns[c]);
        _grid.SelectedCells.Clear();
        _grid.SelectedCells.Add(info);
        _grid.CurrentCell = info;
        _grid.ScrollIntoView(item, _grid.Columns[c]);
        _grid.Focus();
    }

    /// <summary>고른 칸(고칠 수 있는 것) 모두에 같은 값을 넣는다.</summary>
    private void FillSelected(string text)
    {
        if (_fillBusy) return;
        _fillBusy = true;
        try
        {
            foreach (var cell in _grid.SelectedCells)
            {
                if (cell.Item is not DataRowView rv || cell.Column == null || cell.Column.IsReadOnly) continue;
                rv.Row[cell.Column.DisplayIndex] = text;
            }
        }
        finally { _fillBusy = false; }
    }

    /// <summary>붙여 넣기 — 값 하나면 고른 칸 모두에, 여러 칸(엑셀에서 복사한 것)이면 고른 칸의 왼쪽 위부터 그 꼴대로.</summary>
    private void Paste()
    {
        string clip = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        if (clip.Length == 0 || _grid.SelectedCells.Count == 0) return;
        var lines = clip.Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n').Split('\n').Select(l => l.Split('\t')).ToList();
        if (lines.Count == 1 && lines[0].Length == 1) FillSelected(lines[0][0]);
        else
        {
            int r0 = int.MaxValue, c0 = int.MaxValue;
            foreach (var cell in _grid.SelectedCells)
            {
                if (cell.Item is not DataRowView rv || cell.Column == null) continue;
                int vi = ViewIndex(rv);
                if (vi < 0) continue;
                r0 = Math.Min(r0, vi); c0 = Math.Min(c0, cell.Column.DisplayIndex);
            }
            if (r0 == int.MaxValue) return;
            int put = 0;
            for (int i = 0; i < lines.Count && r0 + i < _table.DefaultView.Count; i++)
                for (int j = 0; j < lines[i].Length && c0 + j < _grid.Columns.Count; j++)
                {
                    if (_grid.Columns[c0 + j].IsReadOnly) continue;
                    _table.DefaultView[r0 + i].Row[c0 + j] = lines[i][j]; put++;
                }
            Say($"{put:N0}칸에 붙여 넣음");
        }
        FromTable(); Summary(); Redraw();
    }

    // ───────────────────────────────────────────────────────── 열 더하기 · 이름 바꾸기 · 지우기
    private void AddColumn()
    {
        string name = (_newCol.Text ?? "").Trim();
        if (name.Length == 0) { Say("더할 열을 고르기", true); return; }
        // 구경 = 관경 = 관구경 · 관재질 = 관종 — 같은 뜻의 열이 이미 있으면 또 만들지 않는다
        string same = PipeWords.IsDia(name) ? _cols.FirstOrDefault(PipeWords.IsDia) ?? "" : PipeWords.IsMat(name) ? _cols.FirstOrDefault(PipeWords.IsMat) ?? "" : "";
        if (same.Length > 0) { Say($"«{same}» 열이 이미 있음({name} 과 같은 뜻)", true); return; }
        if (Core(name) || _cols.Contains(name, StringComparer.OrdinalIgnoreCase)) { Say($"«{name}» 열이 이미 있음", true); return; }
        FromTable();
        _cols.Add(name);
        foreach (var r in _rows) r.Attr[name] = "";
        RefreshCombos();
        Map();
        Fill();
        Say($"열 «{name}» 추가 — 칸을 눌러 값을 넣기");
    }

    /// <summary>지금 칸이 있는 열(여러 열을 골랐으면 그 열들)을 지운다.</summary>
    private void DeleteColumns()
    {
        var names = new List<string>();
        foreach (var cell in _grid.SelectedCells)
            if (cell.Column?.Header is string n && !Core(n) && !names.Contains(n)) names.Add(n);
        if (names.Count == 0) { Say("지울 열의 칸을 먼저 고르기(번호 · 연장 · 레이어는 못 지움)", true); return; }
        if (MessageBox.Show(this, $"열 {string.Join(" · ", names.Select(n => "«" + n + "»"))} — 지울까요?\n저장하면 객체 자료(OD)에서도 빠집니다.", "열 삭제", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        FromTable();
        foreach (string n in names) { _cols.Remove(n); foreach (var r in _rows) r.Attr.Remove(n); _filters.Remove(n); }
        RefreshCombos(); Map(); Fill();
        Say($"열 {string.Join(" · ", names)} 삭제");
    }

    private void HeaderMenu(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.DataGridColumnHeader h || h.Column == null) return;
        string name = h.Column.Header as string ?? "";
        var m = PipeMenu.New();
        FilterItems(m, name);
        if (Core(name)) { m.PlacementTarget = h; m.IsOpen = true; e.Handled = true; return; }
        PipeMenu.Split(m);
        var ren = PipeMenu.Item("이름 바꾸기 …", "rename", () => Safe(() =>
        {
            string? neo = Ask("열 이름 바꾸기", name);
            if (neo == null || neo == name) return;
            if (neo.Length == 0 || Core(neo) || _cols.Contains(neo, StringComparer.OrdinalIgnoreCase)) { Say($"«{neo}» — 쓸 수 없는 이름(비었거나 이미 있음)", true); return; }
            FromTable();
            int k = _cols.IndexOf(name);
            if (k < 0) return;
            _cols[k] = neo;
            foreach (var r in _rows) { r.Attr.TryGetValue(name, out string? v); r.Attr.Remove(name); r.Attr[neo] = v ?? ""; }
            RefreshCombos(); Fill();
            Say($"열 «{name}» → «{neo}»");
        }));
        var del = PipeMenu.Item("열 지우기", "trash", () => Safe(() =>
        {
            FromTable();
            _cols.Remove(name);
            foreach (var r in _rows) r.Attr.Remove(name);
            RefreshCombos(); Map(); Fill();
            Say($"열 «{name}» 지움 — 저장하면 객체 자료(OD)에서도 빠짐");
        }), warn: true);
        m.Items.Add(ren); m.Items.Add(del);
        m.PlacementTarget = h; m.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>글 한 줄을 묻는 작은 창. 취소 = null.</summary>
    private string? Ask(string title, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 220, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        var w = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = PipeUi.Card };
        var ok = PipeUi.Btn("확인", "", () => w.DialogResult = true, primary: true); ok.IsDefault = true;
        var cancel = PipeUi.Btn("취소", "", () => w.DialogResult = false); cancel.IsCancel = true;
        w.Content = new StackPanel { Margin = new Thickness(16), Children = { box, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } } };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>구경 칸 · 재질 칸의 고르는 목록을 지금 열들로(고른 것은 지킨다).</summary>
    private void RefreshCombos()
    {
        _sync = true;
        foreach (var box in new[] { _diaCol, _matCol })
        {
            string keep = box.SelectedIndex > 0 ? (string)box.SelectedItem : "";
            box.Items.Clear();
            box.Items.Add("(없음)");
            foreach (string c in _cols) box.Items.Add(c);
            if (keep.Length == 0 || !_cols.Contains(keep)) keep = ReferenceEquals(box, _diaCol) ? PipeWords.FindDia(_cols) : PipeWords.FindMat(_cols);
            box.SelectedIndex = Math.Max(0, box.Items.IndexOf(keep));
        }
        _sync = false;
    }

    private HashSet<int> Selected()
    {
        var res = new HashSet<int>();
        foreach (var cell in _grid.SelectedCells)
            if (cell.Item is DataRowView rv && int.TryParse(rv.Row[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no)) res.Add(no);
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

    // ───────────────────────────────────────────────────────── 저장
    /// <summary>속성을 도면에 넣는다(SHP = 선을 그려 넣고 · 기존 관 = 그 객체에). toRoutes = 넣은 뒤 노선으로 만들 것을 정하고 닫는다.</summary>
    private void Apply(bool toRoutes)
    {
        if (_rows.Count == 0) { Say("먼저 [SHP 가져오기] 또는 [기존관 고르기]", true); return; }
        try { _grid.CommitEdit(DataGridEditingUnit.Row, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        FromTable();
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
        // 표의 열 전부를 그 이름의 객체 자료(OD) 표로 — 구경 · 관재질 · 연장 + 더한 열(레이어는 객체의 것이라 뺌)
        string odNote = "";
        if (_odName.Text.Trim().Length > 0)
        {
            var extra = _cols.Where(c => !Fixed(c)).ToList();
            var fields = new List<string>(extra) { "연장" };
            var odRows = _rows.Where(r => !r.Id.IsNull).Select(r => (r.Id, extra.Select(c => r.Attr.TryGetValue(c, out string? v) ? v : "").Append(r.Len.ToString("0.00", CultureInfo.InvariantCulture)).ToArray())).ToList();
            var (odDone, note) = MapOd.Write(db, _odName.Text, fields, odRows);
            odNote = " · " + note + (odDone > 0 ? $" {odDone:N0}개" : "");
        }
        try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        int none = _rows.Count(r => r.Dia < 1);
        Say($"{n:N0}개 객체에 속성(구경 · 관재질 · 연장) 넣음" + odNote + (none > 0 ? $" · 구경 없음 {none:N0}개" : ""), none > 0);
        if (!toRoutes) return;
        // ★[JACK 1203 «구경만 쳐 넣고 노선 만들기를 눌렀는데 한 객체만 노선이 되더라»] 칸을 고치느라 줄 하나가 골라져 있어 그 줄만 만들어졌다
        //   → 줄을 둘 이상 골랐을 때만 그 줄들 · 아니면 전부(표는 늘 칸 하나가 골라져 있다)
        var sel = Selected();
        if (sel.Count < 2) sel.Clear();
        // 필터가 걸려 있으면 «전부» = 보이는 줄
        if (sel.Count == 0 && _filters.Count > 0)
            foreach (DataRowView rv in _table.DefaultView) if (int.TryParse(rv.Row[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no)) sel.Add(no);
        foreach (var r in _rows) if ((sel.Count == 0 || sel.Contains(r.No)) && !r.Id.IsNull) ToRoutes.Add(r.Id);
        if (ToRoutes.Count > 60 && MessageBox.Show(this, $"관 {ToRoutes.Count:N0}개를 노선으로 만듭니다(맞닿은 선은 이어서). 많으면 오래 걸립니다. 계속할까요?", "노선으로 만들기", MessageBoxButton.OKCancel) != MessageBoxResult.OK) { ToRoutes.Clear(); return; }
        Close();
    }
}
