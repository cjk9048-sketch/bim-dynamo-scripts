using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using MapApp = Autodesk.Gis.Map.HostMapApplicationServices;
using MapConst = Autodesk.Gis.Map.Constants;
using Od = Autodesk.Gis.Map.ObjectData;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «EPANET 모드를 한 번이라도 거치면 OD 속성에 EPANET 이라는 테이블명으로 그 객체의 EPANET 속성값을 추가 ·
///   기존 OD는 그대로 보관» · «OD에서 바꾸든 EPANET 용 객체 팝업에서 바꾸든 어디에서 바꾸든 연동»]
/// 객체 자료(OD) 표 «EPANET» — 모형의 절점 · 관 객체마다 한 줄. 다른 표(기존 OD)는 건드리지 않는다.
///  · 우리 → OD : 그릴 때 · 팝업에서 값을 고쳤을 때
///  · OD → 우리 : 고른 객체가 바뀔 때 · 해석 · 다시 읽기 · INP · 모드 끄기 직전에 «우리가 적어 둔 값»과 견줘 달라진 칸만 받아들인다
/// 칸은 모두 글자(빈칸 = «저절로 정함»을 나타낼 수 있게).
/// </summary>
internal static class EpaOd
{
    internal const string Table = "EPANET";
    // 칸 차례(바꾸면 옛 도면의 표와 어긋난다 — 뒤에만 덧붙일 것)
    private static readonly (string Name, string Desc)[] Fields =
    {
        ("Type", "종류(Junction · Reservoir · Pipe)"), ("ID", "이름"), ("Description", "설명"), ("Tag", "꼬리표"),
        ("Elevation", "표고(m) — 절점"), ("BaseDemand", "기본 수요 — 절점"), ("TotalHead", "수두(m) — 배수지"),
        ("Demand", "결과: 수요"), ("Head", "결과: 수두(m)"), ("Pressure", "결과: 압력(m)"),
        ("StartNode", "시작 절점 — 관"), ("EndNode", "끝 절점 — 관"), ("Length", "길이(m) — 관"), ("Diameter", "관경(mm) — 관"),
        ("Roughness", "조도 — 관"), ("LossCoeff", "부손실 계수 — 관"), ("Status", "처음 상태(Open · Closed · CV) — 관"),
        ("Flow", "결과: 유량"), ("Velocity", "결과: 유속(m/s)"), ("UnitHeadloss", "결과: 단위 손실(m/km)"),
        // ★[JACK 1203 «캐드에 반영은 관로만»] 관의 양 끝 절점 값 — 절점을 안 보내도 종단도의 동수경사선(수리종단도)을 관만으로 그릴 수 있게
        ("StartElev", "시작 절점의 표고(m)"), ("EndElev", "끝 절점의 표고(m)"), ("StartHead", "결과: 시작 절점의 수두(m)"), ("EndHead", "결과: 끝 절점의 수두(m)"),
        ("StartPressure", "결과: 시작 절점의 압력(m)"), ("EndPressure", "결과: 끝 절점의 압력(m)"),
    };
    private const int FDesc = 2, FTag = 3, FElev = 4, FDemand = 5, FHead = 6, FLen = 12, FDia = 13, FRough = 14, FLoss = 15, FStatus = 16;
    private static readonly int[] Editable = { FDesc, FTag, FElev, FDemand, FHead, FLen, FDia, FRough, FLoss, FStatus };
    private static bool _broken;
    private static readonly HashSet<IntPtr> _grownDb = new();
    /// <summary>지도 부품(객체 자료)을 못 쓰는 환경인가 — 화면 없는 Civil 에는 지도 프로젝트가 없다.</summary>
    internal static bool Unavailable => _broken;

    private static string F(double v, string fmt = "0.####") => v.ToString(fmt, CultureInfo.InvariantCulture);
    private static double? Num(string t) => t.Trim().Length == 0 ? null : double.TryParse(t.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    // ★[중간 점검 1209] 이름으로 절점 · 관 찾기가 선형(HydroNet.Node · Pipes.FirstOrDefault)이라 객체마다 Values 를 부르는 길(Write · Pull · 도킹 연동의 OD 적기)이
    //   관 3만이면 O(n²)로 멈췄다 → 관망마다 색인을 한 번 만들어 다시 쓴다. 관망이 바뀌면(다른 관망 · 절점 수 · 관 수가 다름) 다시 만든다.
    //   같은 이름이 둘 이상이면 첫 것(TryAdd — 전의 FirstOrDefault 와 같다) · 찾은 것의 이름이 다르면(제자리 이름 바꿈) 다시 만들어 한 번 더 찾는다.
    private static HydroNet? _ixNet;
    private static int _ixNodes = -1, _ixPipes = -1;
    private static readonly Dictionary<string, HydroNode> _nodeIx = new();
    private static readonly Dictionary<string, HydroPipe> _pipeIx = new();

    private static void Index(HydroNet net, bool force)
    {
        if (!force && ReferenceEquals(net, _ixNet) && net.Nodes.Count == _ixNodes && net.Pipes.Count == _ixPipes) return;
        _nodeIx.Clear(); _pipeIx.Clear();
        foreach (var n in net.Nodes) _nodeIx.TryAdd(n.Id, n);
        foreach (var p in net.Pipes) _pipeIx.TryAdd(p.Id, p);
        _ixNet = net; _ixNodes = net.Nodes.Count; _ixPipes = net.Pipes.Count;
    }

    /// <summary>
    /// ★[중간 점검 1209 독립 검토 L-10] 색인을 놓는다 — 정적 _ixNet · 색인이 모드를 끈 뒤 · 닫힌 도면의 관망(절점 · 관 전부)을 붙잡고 있었다.
    /// 모드 끔 · 관망 다시 만들기(Rebuild) · 도면 닫기 때 부른다(다음 찾기가 다시 만듦).
    /// </summary>
    internal static void Forget()
    {
        _ixNet = null; _ixNodes = -1; _ixPipes = -1;
        _nodeIx.Clear(); _nodeIx.TrimExcess(); _pipeIx.Clear(); _pipeIx.TrimExcess();
    }

    // ★[중간 점검 1209 독립 검토 L-10] 전에는 못 찾으면 곧바로 null — 같은 관망 · 같은 절점 · 관 수에서 제자리로 이름을 바꾸면 새 이름이 색인에 없어 영영 못 찾았다
    //   (옛 이름으로 찾을 때만 다시 만듦) → 못 찾거나 이름이 다르면 한 번 다시 만들어 다시 찾는다(못 찾는 일은 드묾 — 관에 안 붙은 절점은 Values 가 먼저 거름)
    private static HydroNode? NodeOf(HydroNet net, string id)
    {
        Index(net, false);
        if (_nodeIx.TryGetValue(id, out var n) && n.Id == id) return n;
        Index(net, true);
        return _nodeIx.TryGetValue(id, out n) ? n : null;
    }

    private static HydroPipe? PipeOf(HydroNet net, string id)
    {
        Index(net, false);
        if (_pipeIx.TryGetValue(id, out var p) && p.Id == id) return p;
        Index(net, true);
        return _pipeIx.TryGetValue(id, out p) ? p : null;
    }

    /// <summary>이 객체의 칸 값(칸 차례대로). 없는 객체면 null.</summary>
    internal static string[]? Values(EpaMode.State s, string tag)
    {
        if (s.Built == null || tag.Length < 3) return null;
        var v = new string[Fields.Length];
        for (int i = 0; i < v.Length; i++) v[i] = "";
        string id = tag[2..];
        double qf = HydroOptions.PerLps(s.P.Hydro.FlowUnits);
        bool ok = s.Res != null && s.Res.Ok;
        if (tag.StartsWith("N:", StringComparison.Ordinal))
        {
            // ★[중간 점검 1209] 색인(선형 찾기였음) · ★[독립 검토 L-10] 관에 안 붙은 절점(LooseIds — 관망에 없음 · Rebuild 가 이름이 안 겹치게 줌)은 찾지 않는다
            //   (못 찾으면 색인을 다시 만들므로 그런 절점마다 관망 전체를 다시 훑지 않게)
            var n = s.LooseIds.ContainsKey(id) ? null : NodeOf(s.Built.Net, id);
            if (n == null && !s.LooseIds.ContainsKey(id)) return null;
            s.LooseRes.TryGetValue(id, out var free);
            bool res = n?.Kind == HydroNodeKind.Reservoir || free != null;
            var ed = s.P.Edits.Node(id);
            v[0] = res ? (n?.Tank == true || free?.Tank == true ? "Tank" : "Reservoir") : "Junction"; v[1] = id; v[FDesc] = ed?.Description ?? ""; v[FTag] = ed?.Tag ?? "";
            HydroResult.NodeOut? o = null;
            if (ok) s.Res!.Nodes.TryGetValue(id, out o);
            if (res) v[FHead] = F(n?.Head ?? free?.Head ?? 0);
            else { v[FElev] = F(n?.Elev ?? ed?.Elev ?? 0); v[FDemand] = F((n?.Demand ?? ed?.Demand ?? 0) * qf); }
            if (o != null) { v[7] = F(o.Demand, "0.00"); v[8] = F(o.Head, "0.00"); v[9] = F(o.Pressure, "0.00"); }
            return v;
        }
        if (!tag.StartsWith("L:", StringComparison.Ordinal)) return null;
        var p = PipeOf(s.Built.Net, id);      // ★[중간 점검 1209] 색인(선형 찾기였음)
        if (p == null) return null;
        var pe = s.P.Edits.Pipe(id);
        v[0] = p.Kind.Length > 0 ? p.Kind : "Pipe"; v[1] = id; v[FDesc] = pe?.Description ?? (p.Existing ? "" : p.Label); v[FTag] = pe?.Tag ?? "";
        v[10] = p.From; v[11] = p.To; v[FLen] = p.Kind.Length > 0 ? "" : F(p.Length, "0.##"); v[FDia] = F(p.DiaMm, "0.##"); v[FRough] = F(p.Rough); v[FLoss] = F(p.Loss); v[FStatus] = p.Status;
        // 양 끝 절점의 표고(배수지 · 탱크는 수두) · 결과(수두 · 압력)
        var na = NodeOf(s.Built.Net, p.From); var nb = NodeOf(s.Built.Net, p.To);
        if (na != null) v[20] = F(na.Kind == HydroNodeKind.Reservoir ? na.Head : na.Elev, "0.###");
        if (nb != null) v[21] = F(nb.Kind == HydroNodeKind.Reservoir ? nb.Head : nb.Elev, "0.###");
        if (ok && s.Res!.Nodes.TryGetValue(p.From, out var oa)) { v[22] = F(oa.Head, "0.00"); v[24] = F(oa.Pressure, "0.00"); }
        if (ok && s.Res!.Nodes.TryGetValue(p.To, out var ob)) { v[23] = F(ob.Head, "0.00"); v[25] = F(ob.Pressure, "0.00"); }
        if (ok && s.Res!.Pipes.TryGetValue(id, out var po))
        {
            v[17] = F(po.Flow, "0.00"); v[18] = F(Math.Abs(po.Velocity), "0.00"); v[19] = F(p.Length > 0 ? Math.Abs(po.Headloss) / p.Length * 1000 : 0, "0.00");
        }
        return v;
    }

    /// <summary>표 «EPANET»(없으면 만든다). 지도 부품을 못 쓰면 null(한 번만 기록).</summary>
    private static Od.Table? Open(Database db)
    {
        if (_broken) return null;
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || doc.Database != db) return null;      // 지도 부품은 지금 도면만 다룬다
            var project = MapApp.Application.ActiveProject;
            var tables = project.ODTables;
            if (!tables.IsTableDefined(Table))
            {
                var defs = project.MapUtility.NewODFieldDefinitions();
                for (int i = 0; i < Fields.Length; i++) defs.Add(Fields[i].Name, Fields[i].Desc, MapConst.DataType.Character, i);
                tables.Add(Table, defs, "EPANET 속성(DH 관로 — EPANET 모드)", true);
            }
            var table = tables[Table];
            if (table.FieldDefinitions.Count < Fields.Length && _grownDb.Add(db.UnmanagedObject))
            {
                try
                {
                    var defs = project.MapUtility.NewODFieldDefinitions();
                    for (int i = 0; i < Fields.Length; i++) defs.Add(Fields[i].Name, Fields[i].Desc, MapConst.DataType.Character, i);
                    table.Dispose();
                    tables.UpdateTable(Table, defs);
                    table = tables[Table];
                }
                catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 표의 칸 늘리기 — " + ex.Message + " (앞의 칸만 씀)"); table = tables[Table]; }
            }
            return table;
        }
        catch (System.Exception ex) { _broken = true; PipeLog.Line("[EPANET] 객체 자료(OD) 표를 못 씀 — " + ex.Message); return null; }
    }

    private static void Put(Od.Table table, DBObject ent, string[] vals)
    {
        using var recs = table.GetObjectTableRecords(0, ent, MapConst.OpenMode.OpenForWrite, false);
        if (recs.Count == 0)
        {
            using var rec = Od.Record.Create();
            table.InitRecord(rec);
            for (int i = 0; i < vals.Length && i < rec.Count; i++) rec[i].Assign(vals[i]);
            table.AddRecord(rec, ent);
            return;
        }
        foreach (Od.Record rec in recs)
        {
            for (int i = 0; i < vals.Length && i < rec.Count; i++) rec[i].Assign(vals[i]);
            recs.UpdateRecord(rec);
            break;
        }
    }

    /// <summary>객체 하나에 칸 값을 적는다(«CAD에 반영»). 됐으면 true.</summary>
    internal static bool WriteTo(Database db, DBObject ent, string[] vals)
    {
        using var table = Open(db);
        if (table == null) return false;
        try { Put(table, ent, vals); return true; }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 쓰기 — " + ex.Message); return false; }
    }

    /// <summary>모형 객체들(이름표 → 객체)에 지금 값을 적는다. tags 가 null 이면 전부. 반환 = 적은 수.</summary>
    internal static int Write(Database db, Transaction tr, EpaMode.State s, IEnumerable<string>? tags = null)
    {
        using var table = Open(db);
        if (table == null) return 0;
        int n = 0;
        try
        {
            foreach (string tag in tags ?? s.Ent.Keys.ToList())
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                var vals = Values(s, tag);
                if (vals == null) continue;
                var ent = tr.GetObject(id, OpenMode.ForWrite, false, true);
                Put(table, ent, vals);
                s.OdWritten[tag] = vals;
                n++;
            }
            // 도면에서 고른 선으로 만든 관: 원래 객체에도 한 줄(기존 OD 는 그대로)
            if (tags == null)
                for (int k = 0; k < s.Built!.Net.Pipes.Count; k++)
                {
                    int ri = s.Built.PipeOf[k];
                    if (ri < 0 || ri >= s.Raw.Pipes.Count) continue;
                    string src = s.Raw.Pipes[ri].Source ?? "";
                    if (!src.StartsWith("DWG:", StringComparison.Ordinal)) continue;
                    var oid = CivilUtil.FromHandle(db, src[4..]);
                    if (oid.IsNull || oid.IsErased) continue;
                    var vals = Values(s, "L:" + s.Built.Net.Pipes[k].Id);
                    if (vals == null) continue;
                    try { Put(table, tr.GetObject(oid, OpenMode.ForWrite, false, true), vals); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 쓰기 — " + ex.Message); }
        return n;
    }

    /// <summary>해석 결과 칸(수요 · 수두 · 압력 · 유량 · 유속 · 단위 손실 · 양 끝 수두 · 압력).</summary>
    private static readonly int[] ResultCols = { 7, 8, 9, 17, 18, 19, 22, 23, 24, 25 };

    /// <summary>
    /// ★[중간 점검 1209] 색만 고치는 길(EpaMode.Recolor)에서는 OD 의 결과 칸이 옛 값으로 남아 특성 창에 옛 값이 보였다
    /// → OD 를 적어 둔 객체(OdWritten)의 결과 칸만 다시 쓴다. 넣은 값 칸은 그대로(아직 안 받은 사람의 OD 고침을 덮지 않게). 반환 = 고친 객체 수.
    /// </summary>
    internal static int WriteResults(Database db, Transaction tr, EpaMode.State s)
    {
        if (s.Built == null || s.OdWritten.Count == 0) return 0;
        using var table = Open(db);
        if (table == null) return 0;
        int n = 0;
        try
        {
            foreach (var (tag, was) in s.OdWritten.ToList())
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                var vals = Values(s, tag);
                if (vals == null || ResultCols.All(f => vals[f] == was[f])) continue;      // 결과가 그대로면 안 연다
                var ent = tr.GetObject(id, OpenMode.ForWrite, false, true);
                using var recs = table.GetObjectTableRecords(0, ent, MapConst.OpenMode.OpenForWrite, false);
                foreach (Od.Record rec in recs)
                {
                    foreach (int f in ResultCols) if (f < rec.Count) rec[f].Assign(vals[f]);
                    recs.UpdateRecord(rec);
                    break;
                }
                foreach (int f in ResultCols) was[f] = vals[f];
                n++;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 결과 칸 쓰기 — " + ex.Message); }
        return n;
    }

    /// <summary>OD 에서 고친 값을 받아들인다(우리가 적어 둔 값과 다른 칸만). tags 가 null 이면 전부. 반환 = 받아들인 칸 수.</summary>
    internal static int Pull(Database db, EpaMode.State s, IEnumerable<string>? tags = null)
    {
        if (s.Built == null || s.OdWritten.Count == 0) return 0;
        using var table = Open(db);
        if (table == null) return 0;
        int changed = 0;
        try
        {
            foreach (string tag in (tags ?? s.OdWritten.Keys).ToList())
            {
                if (!s.OdWritten.TryGetValue(tag, out var was) || !s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                using var recs = table.GetObjectTableRecords(0, id, MapConst.OpenMode.OpenForRead, false);
                foreach (Od.Record rec in recs)
                {
                    foreach (int f in Editable)
                    {
                        if (f >= rec.Count) continue;
                        string now = (rec[f].StrValue ?? "").Trim();
                        if (now == was[f]) continue;
                        if (Apply(s, tag, f, now)) { was[f] = now; changed++; }
                    }
                    break;
                }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 읽기 — " + ex.Message); }
        if (changed > 0) { EpaMode.Touch(true); PipeLog.Line($"[EPANET] 객체 자료(OD)에서 고친 값 {changed}칸 받아들임"); }
        return changed;
    }

    // ───────────────────────── 도킹 EPANET 연동이 쓰는 부분(EpaDockLink)
    // ★[JACK 1205 «연동중일때는 모형탭의 객체에 OD값에 EPANET 관로에 해당하는 내용의 속성을 만들어줘 거기에 쳐넣어도 EPANET에 반영되게»]
    //   표 · 칸은 EPANET 모드와 같은 «EPANET» 을 쓴다(한 도면에서 두 길이 같은 표를 본다).
    internal const int ColId = 1, ColFrom = 10, ColTo = 11, ColLen = FLen, ColDia = FDia, ColRough = FRough, ColLoss = FLoss, ColStatus = FStatus,
                       ColFlow = 17, ColVel = 18, ColUnitLoss = 19, ColStartElev = 20, ColEndElev = 21, ColStartHead = 22, ColEndHead = 23, ColStartP = 24, ColEndP = 25;
    /// <summary>관에서 사람이 고칠 수 있는 칸(설명 · 꼬리표 · 길이 · 관경 · 조도 · 부손실 · 상태).</summary>
    internal static readonly int[] PipeEditable = { FDesc, FTag, FLen, FDia, FRough, FLoss, FStatus };
    internal static string Fmt(double v, string fmt = "0.####") => F(v, fmt);
    internal static string FieldName(int f) => f >= 0 && f < Fields.Length ? Fields[f].Name : "?";

    /// <summary>객체들에 줄을 적는다(표는 한 번만 연다 · 명령 안 · 문서 잠금). 돌려줌 = 적은 객체.</summary>
    internal static HashSet<ObjectId> WriteRows(Database db, Transaction tr, IEnumerable<(ObjectId Id, string[] Vals)> rows)
    {
        var done = new HashSet<ObjectId>();
        using var table = Open(db);
        if (table == null) return done;
        foreach (var (id, vals) in rows)
        {
            try { Put(table, tr.GetObject(id, OpenMode.ForWrite, false, true), vals); done.Add(id); }
            catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 쓰기 — " + ex.Message); }
        }
        return done;
    }

    /// <summary>객체들의 «EPANET» 줄을 읽는다(줄이 없는 객체는 빠짐).</summary>
    internal static Dictionary<ObjectId, string[]> ReadRows(Database db, IEnumerable<ObjectId> ids)
    {
        var res = new Dictionary<ObjectId, string[]>();
        if (_broken) return res;
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || doc.Database != db) return res;
            var tables = MapApp.Application.ActiveProject.ODTables;
            if (!tables.IsTableDefined(Table)) return res;      // 읽기만 — 표가 없으면 만들지 않는다
            using var table = tables[Table];
            foreach (var id in ids)
            {
                if (id.IsNull || id.IsErased) continue;
                try
                {
                    using var recs = table.GetObjectTableRecords(0, id, MapConst.OpenMode.OpenForRead, false);
                    foreach (Od.Record rec in recs)
                    {
                        var v = new string[Fields.Length];
                        for (int i = 0; i < v.Length; i++) v[i] = i < rec.Count ? (rec[i].StrValue ?? "").Trim() : "";
                        res[id] = v;
                        break;
                    }
                }
                catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 읽기 — " + ex.Message); }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체 자료(OD) 표 읽기 — " + ex.Message); }
        return res;
    }

    /// <summary>관 하나의 칸을 넣은 값으로(EPANET 모드 팝업 · OD 와 같은 규칙) — 관 자료(Edits)와 만든 관망을 함께 고친다.</summary>
    internal static bool ApplyPipe(EpaMode.State s, string pipeId, int field, string text) => Apply(s, "L:" + pipeId, field, text);
    /// <summary>[JACK 1210 «절점 기호의 OD 는 EPANET 반영까지»] 절점의 고친 칸(설명 · 꼬리표 · 표고 · 기본 수요 · 수두)을 관망 자료에.</summary>
    internal static bool ApplyNode(EpaMode.State s, string nodeId, int field, string text) => Apply(s, "N:" + nodeId, field, text);
    /// <summary>절점에서 사람이 고칠 수 있는 칸.</summary>
    internal static readonly int[] NodeEditable = { FDesc, FTag, FElev, FDemand, FHead };

    /// <summary>OD 의 한 칸을 넣은 값으로(팝업에서 고친 것과 같은 규칙).</summary>
    private static bool Apply(EpaMode.State s, string tag, int field, string text)
    {
        string id = tag[2..];
        double qf = HydroOptions.PerLps(s.P.Hydro.FlowUnits);
        double? num = Num(text);
        if (tag.StartsWith("N:", StringComparison.Ordinal))
        {
            var n = NodeOf(s.Built!.Net, id);      // ★[중간 점검 1209] 색인(선형 찾기였음 — Pull 이 칸마다 부름)
            if (n == null && !s.LooseIds.ContainsKey(id)) return false;      // [독립 검토 1210] 관망에 없는 이름 — 주인 없는 값을 남기지 않는다
            s.LooseRes.TryGetValue(id, out var free);
            HydroEdits.NodeEdit Ed() { if (!s.P.Edits.Nodes.TryGetValue(id, out var e)) s.P.Edits.Nodes[id] = e = new(); return e; }
            switch (field)
            {
                case FDesc: Ed().Description = text; return true;
                case FTag: Ed().Tag = text; return true;
                case FElev: Ed().Elev = num; if (n != null && num is double z) n.Elev = z; return true;
                case FDemand: Ed().Demand = num / qf; if (n != null && num is double d) n.Demand = d / qf; return true;
                case FHead:
                    if (num is not double h || (free == null && n?.Kind != HydroNodeKind.Reservoir)) return false;      // ★[검토 1203] 배수지 · 탱크일 때만
                    var at = n != null ? new P2(n.X, n.Y) : s.LooseIds.TryGetValue(id, out var lq) ? lq : (P2?)null;
                    var src = free ?? (at is P2 a ? s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, a)).FirstOrDefault() : null);
                    if (src == null) return false;
                    src.Head = h; if (n != null) n.Head = h;
                    return true;
            }
            return false;
        }
        var p = PipeOf(s.Built!.Net, id);      // ★[중간 점검 1209] 색인(선형 찾기였음)
        if (p == null) return false;
        HydroEdits.PipeEdit Pe() { if (!s.P.Edits.Pipes.TryGetValue(id, out var e)) s.P.Edits.Pipes[id] = e = new(); return e; }
        switch (field)
        {
            case FDesc: Pe().Description = text; return true;
            case FTag: Pe().Tag = text; return true;
            case FLen: Pe().Length = num; if (num is double l && l > 0) p.Length = l; return true;
            case FDia: if (!p.Existing) return false; Pe().DiaMm = num; if (num is double dm && dm > 0) p.DiaMm = dm; return true;
            case FRough: Pe().Rough = num; if (num is double r && r > 0) p.Rough = r; return true;
            case FLoss: Pe().Loss = num; p.Loss = num ?? 0; return true;
            case FStatus:
                string st = text.Equals("closed", StringComparison.OrdinalIgnoreCase) ? "Closed" : text.Equals("cv", StringComparison.OrdinalIgnoreCase) ? "CV" : text.Equals("open", StringComparison.OrdinalIgnoreCase) ? "Open" : "";
                if (st.Length == 0) return false;
                Pe().Status = st; p.Status = st; return true;
        }
        return false;
    }
}
