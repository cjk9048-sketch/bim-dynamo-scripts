using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1206 «펌프나 밸브를 캐드에서 넣을때 캐드에도 해당 객체가 보이게 블록으로 넣어줘» · «캐드에서 객체를 다지워도 관망해석엔 펌프랑 밸브가 남아있어» ·
///   «관위에 절점넣기가있으면 절점지우기(지워지면 앞뒤관이 연결되어야됨), 밸브, 펌프 지우기도 있어야해(지워지면 생겼던 노드자리는 버텍스로 바뀌고 앞뒤관이 합성되게)»]
/// 도킹 연동의 펌프 · 밸브 기호 블록 · 절점 지우기 · 펌프 · 밸브 지우기.
///  · 블록 «DH_EPA_PUMP» · «DH_EPA_VALVE»: 단위 크기 · 가운데 = 원점 · +X = 흐름 방향(N1 → N2) · 색 ByLayer · 꼴 = 캐드 EPANET 모드의 기호(펌프 = 동그란 몸 + 토출구 · 밸브 = 나비)
///  · 레이어 «DHP-수리검토-기호» · 넣는 자리 = 펌프 · 밸브 토막의 가운데 · 방향 = 그 자리의 방향 · 크기 = 글 크기 규칙 × 2(만들 때 한 번 — 뒤에는 안 바꿈)
///  · 잇기: 토막 Props[«SRC:blk»] = 블록 손잡이 · 블록 확장 자료(«DH_EPADOCK_SYM») = 토막 고유 번호(INP · 보고서 · 엑셀 · OD 에는 «SRC:» 칸이 안 감 — 정해진 칸만 씀)
///  · 맞추기(Sync): 연동 보내기마다(되돌리기 뒤 다시 보내기는 안 함) — 산 블록 = 자리 · 방향만 · 지운 블록 = 그 펌프 · 밸브 지우기(앞뒤 관 합침) ·
///    블록 없음 = 만듦 · 주인 없는 블록(복사본 · 선과 함께 사라진 펌프 · EPANET 에서 지운 펌프) = 지움
/// </summary>
internal static class PumpBlocks
{
    internal const string Layer = "DHP-수리검토-기호", PumpName = "DH_EPA_PUMP", ValveName = "DH_EPA_VALVE", App = "DH_EPADOCK_SYM", Key = "SRC:blk";

    /// <summary>OD 길이 칸 합치기(잇기 뒤 · 트랜잭션 밖) — 남는 선 · 합친 줄.</summary>
    internal sealed class OdJobs : List<(ObjectId Keep, List<(string Table, string[] Names, object[] Vals)> Recs)> { }

    private static double Dist(P2 a, P2 b) => RawPipe.DistPublic(a, b);

    private static double SegDist(P2 a, P2 b, P2 q)
    {
        double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
        double t = l2 < 1e-18 ? 0 : Math.Clamp(((q.X - a.X) * vx + (q.Y - a.Y) * vy) / l2, 0, 1);
        return Dist(new P2(a.X + vx * t, a.Y + vy * t), q);
    }

    /// <summary>블록의 크기 — 결과 글 · 범례와 같은 글 크기 규칙(관망 대각선 / 300 · 0.3 ~ 6 m) × 2.</summary>
    internal static double ScaleOf(HydroProject p)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var q in p.Pipes) foreach (var w in q.Pts) { x0 = Math.Min(x0, w.X); y0 = Math.Min(y0, w.Y); x1 = Math.Max(x1, w.X); y1 = Math.Max(y1, w.Y); }
        foreach (var s in p.Sources) { x0 = Math.Min(x0, s.At.X); y0 = Math.Min(y0, s.At.Y); x1 = Math.Max(x1, s.At.X); y1 = Math.Max(y1, s.At.Y); }
        double diag = x1 > x0 || y1 > y0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        return Math.Clamp(diag / 300, 0.3, 6) * 2;
    }

    /// <summary>블록 정의(없으면 만듦) — 펌프 = 동그란 몸(지름 1.9r) + 흐름 쪽 토출구 · 밸브 = 두 세모가 꼭짓점을 맞댄 나비(길이 5.2r) · r = 0.2(밸브 길이 ≈ 1).</summary>
    private static ObjectId Def(Database db, Transaction tr, string kind)
    {
        string name = kind == "Pump" ? PumpName : ValveName;
        var lay = CivilUtil.EnsureLayer(db, tr, Layer, 7);
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(name)) return bt[name];
        bt.UpgradeOpen();
        var btr = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
        var id = bt.Add(btr);
        tr.AddNewlyCreatedDBObject(btr, true);
        const double r = 0.2;
        // ★[검토 1206 H1] 정의 속 객체 = 기호 레이어(전: «0») — 분해(EXPLODE)한 조각이 남의 레이어에 남아 새 관 후보가 되지 않게
        void Add(AcPolyline e) { e.LayerId = lay; e.ColorIndex = 256; btr.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
        if (kind == "Pump")
        {
            var body = new AcPolyline();
            body.AddVertexAt(0, new Point2d(-0.95 * r, 0), 1, 1.9 * r, 1.9 * r);
            body.AddVertexAt(1, new Point2d(0.95 * r, 0), 1, 1.9 * r, 1.9 * r);
            body.Closed = true;
            Add(body);
            var noz = new AcPolyline();
            noz.AddVertexAt(0, new Point2d(0, 1.15 * r), 0, 1.5 * r, 1.5 * r);
            noz.AddVertexAt(1, new Point2d(3.1 * r, 1.15 * r), 0, 0, 0);
            Add(noz);
        }
        else
        {
            var v = new AcPolyline();
            v.AddVertexAt(0, new Point2d(-2.6 * r, 0), 0, 3.2 * r, 0);
            v.AddVertexAt(1, new Point2d(0, 0), 0, 0, 3.2 * r);
            v.AddVertexAt(2, new Point2d(2.6 * r, 0), 0, 0, 0);
            Add(v);
        }
        return id;
    }

    /// <summary>★[검토 1206 H1] 옛 블록 정의(속 객체 레이어 «0»)를 기호 레이어로 — 맞추기 때. 돌려줌 = 고친 객체 수.</summary>
    private static int FixDef(Database db, Transaction tr, ObjectId defId)
    {
        var lay = CivilUtil.EnsureLayer(db, tr, Layer, 7);
        int n = 0;
        foreach (ObjectId id in (BlockTableRecord)tr.GetObject(defId, OpenMode.ForRead))
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || e.LayerId == lay) continue;
            ((Entity)tr.GetObject(id, OpenMode.ForWrite, false, true)).LayerId = lay;
            n++;
        }
        return n;
    }

    private static void EnsureApp(Database db, Transaction tr)
    {
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (rat.Has(App)) return;
        rat.UpgradeOpen();
        var rec = new RegAppTableRecord { Name = App };
        rat.Add(rec);
        tr.AddNewlyCreatedDBObject(rec, true);
    }

    /// <summary>토막 q(펌프 · 밸브)의 기호 블록을 만든다 — 열린 트랜잭션 안 · 토막에 블록 손잡이(SRC:blk)를 적는다. 돌려줌 = 블록 손잡이.</summary>
    internal static string Make(Database db, Transaction tr, HydroProject p, RawPipe q, double scale)
    {
        if (q.Uid.Length == 0) p.ToRaw();      // 고유 번호(블록 확장 자료)
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var def = Def(db, tr, q.Kind);
        var lay = CivilUtil.EnsureLayer(db, tr, Layer, 7);
        EnsureApp(db, tr);
        var (at, ang) = EpaMode.MidOf(q.Pts);
        var br = new BlockReference(new Point3d(at.X, at.Y, 0), def) { Rotation = ang, ScaleFactors = Upright(new Scale3d(scale), ang, q.Kind), LayerId = lay, ColorIndex = 256 };
        EpaDockLink.ShapeTouched = true;
        ms.AppendEntity(br);
        tr.AddNewlyCreatedDBObject(br, true);
        using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, App), new TypedValue((int)DxfCode.ExtendedDataAsciiString, q.Uid))) br.XData = rb;
        string h = br.Handle.ToString();
        q.Props = new Dictionary<string, string>(q.Props) { [Key] = h };
        return h;
    }

    /// <summary>
    /// ★[JACK 1207 «펌프 이미지가 뒤집어졌어»] 펌프 기호는 늘 바로 서게 — 관이 왼쪽으로 가면(방향의 x 성분이 음수) 180° 돌아 토출구가 아래로 가므로
    /// 세로(Y) 배율의 부호를 뒤집어 토출구를 위에 둔다(흐름 쪽을 가리키는 것은 그대로 · EPANET 화면의 펌프 그림과 같은 규칙). 밸브는 위아래가 같아 그대로. 크기(절댓값)는 안 건드림.
    /// </summary>
    internal static Scale3d Upright(Scale3d s, double ang, string kind)
    {
        double y = Math.Abs(s.Y) * (kind == "Pump" && Math.Cos(ang) < -1e-9 ? -1 : 1);
        return new Scale3d(s.X, y, s.Z);
    }

    /// <summary>
    /// ★[JACK 1207 «연동모드 끄면 캐드에서는 관망해석과 관련된 객체는 다 없애는 기능»] 모형 공간의 펌프 · 밸브 기호 블록을 모두 걷는다(잠긴 레이어의 것은 둠) —
    /// 펌프 · 밸브 자체(관 자료)는 그대로. 관 자료의 블록 손잡이(SRC:blk)를 비워, 다시 연동할 때 «사람이 기호를 지움 = 펌프 지움»으로 읽지 않고 기호를 새로 그리게 한다.
    /// 관 자료를 바꿨으면 같은 트랜잭션에서 저장. 돌려줌 = 걷은 기호 수.
    /// </summary>
    internal static int Hide(Database db, HydroProject p)
    {
        // ★[중간 점검 1209 독립 검토 L-1 · L-2] 못 읽은 관망 자료(LoadFail — 빈 자료)를 받으면 관 자료에 손잡이가 하나도 없어 «고칠 것 없음»(저장 안 함)으로 블록만 모두 지우고 커밋했다
        //   (DHEPADOCKCLEAN) → 지우기 전에 거절(부르는 명령의 Run 이 그 글로 알림 · 블록 · 관 자료 모두 그대로)
        if (p.LoadFail.Length > 0) throw new InvalidOperationException(p.LoadFail + " → 펌프 · 밸브 기호를 안 걷음");
        int n = 0;
        bool wasCutting = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || (br.Name != PumpName && br.Name != ValveName) || Locked(tr, br)) continue;
                gone.Add(br.Handle.ToString());
                br.UpgradeOpen();
                br.Erase();
                n++;
            }
            bool touched = false;
            foreach (var q in p.Pipes)
            {
                if (q.Kind.Length == 0 || !q.Props.TryGetValue(Key, out string? h) || !gone.Contains(h)) continue;
                var props = new Dictionary<string, string>(q.Props);
                props.Remove(Key);
                q.Props = props;
                touched = true;
            }
            // ★[중간 점검 1209] 블록을 지운 뒤 저장 실패를 삼키고 Commit 해 관 자료에 블록 손잡이가 남았다 → 다음 연동 Sync 가 «사람이 기호를 지움»으로 보고 펌프 · 밸브를 지우고 관을 합침(자료 잃음).
            //   저장이 실패하면 예외로 트랜잭션째 버린다(블록도 그대로 · 부르는 DHEPADOCKCLEAN 의 Run 이 «원인:»으로 알림).
            if (touched) HydroOps.Save(db, p, rethrow: true);
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = wasCutting; }
        return n;
    }

    /// <summary>블록 손잡이 → 그 블록(지워졌거나 없으면 null).</summary>
    private static BlockReference? BlockOf(Database db, Transaction tr, string h, OpenMode mode = OpenMode.ForRead)
    {
        if (h.Length == 0) return null;
        var id = CivilUtil.FromHandle(db, h);
        if (id.IsNull || id.IsErased) return null;
        return tr.GetObject(id, mode, false) as BlockReference;
    }

    /// <summary>
    /// 블록 손잡이가 이 도면에서 «지워진 우리 기호»인가 — 그때만 사람이 지운 것으로 본다. 손잡이가 아예 없으면(관 자료를 다른 도면에 옮김 · 지운 뒤 저장하고 다시 엶) 아님 → 다시 그림
    /// (모르는 일로 펌프 · 밸브를 지우지 않게). ★[검토 1206 L3] 지워진 객체가 DH_EPA_* 블록이고 확장 자료 고유 번호가 이 토막(uid)일 때만(손잡이가 남의 객체를 가리키면 아님).
    /// locked = 그 기호의 레이어가 잠김.
    /// </summary>
    private static bool Erased(Database db, Transaction tr, string h, string uid, out bool locked)
    {
        locked = false;
        try
        {
            if (!db.TryGetObjectId(new Handle(Convert.ToInt64(h, 16)), out ObjectId id) || !id.IsErased) return false;
            if (tr.GetObject(id, OpenMode.ForRead, true) is not BlockReference br) return false;
            var def = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead, true);
            if (!string.Equals(def.Name, PumpName, StringComparison.OrdinalIgnoreCase) && !string.Equals(def.Name, ValveName, StringComparison.OrdinalIgnoreCase)) return false;
            using var xd = br.GetXDataForApplication(App);
            if (xd == null || uid.Length == 0 || !xd.AsArray().Any(tv => tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value as string == uid)) return false;
            locked = Locked(tr, br);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// ★[검토 1206 M1] 기호를 지워서 펌프 · 밸브를 지운 블록(도면 · 손잡이) — 뒤에 관 자료가 그 손잡이를 다시 가리키면(되돌리기로 펌프가 되살아남) 또 지우지 않고 기호를 새로 그림.
    /// </summary>
    private static readonly HashSet<string> _droppedBlk = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>★[검토 1206 2차 e] 마지막 맞추기에서 상태 띠에 낼 알림(앞뒤 관의 상태가 달라 안 합친 펌프 · 밸브 — 없으면 "").</summary>
    internal static string LastStatusNote { get; private set; } = "";
    private static string BKey(Database db, string h) => db.UnmanagedObject.ToInt64().ToString(CultureInfo.InvariantCulture) + ":" + h;

    private static bool Locked(Transaction tr, Entity e) => tr.GetObject(e.LayerId, OpenMode.ForRead) is LayerTableRecord { IsLocked: true };

    /// <summary>
    /// 맞추기 — 연동 보내기 안(Prepare · 분기 자리 자르기 뒤). 산 블록 = 자리 · 방향(크기는 그대로 · 잠긴 레이어면 그대로) · 지운 블록 = 그 펌프 · 밸브 지우기(앞뒤 관 합침 · 캐드 선도) ·
    /// 블록 없음 = 만듦 · 주인 없는 블록(모형 공간) = 지움. 관 자료를 바꿨으면 같은 트랜잭션 안에서 저장(실패하면 도면 고침도 함께 버리고 예외 — 부르는 쪽이 관 자료를 다시 읽음).
    /// 돌려줌 = 알림(바뀐 것 없으면 "").
    /// </summary>
    internal static string Sync(Database db, HydroProject p)
    {
        // ★[중간 점검 1209 독립 검토 L-1] 못 읽은 관망 자료(LoadFail — 빈 자료)면 산 기호 목록(live)이 비어 아래 «주인 없는 블록» 고리가 펌프 · 밸브 기호를 모두 지웠다 → 지우기 전에 거절
        if (p.LoadFail.Length > 0) throw new InvalidOperationException(p.LoadFail + " → 펌프 · 밸브 기호를 안 맞춤");
        LastStatusNote = "";
        var specials = p.Pipes.Where(q => q.Kind.Length > 0 && q.Pts.Count >= 2 && !p.Held(q)).ToList();
        int made = 0, moved = 0, erased = 0, dropped = 0, merged = 0, revived = 0, fixedDef = 0;
        var notes = new List<string>();
        var od = new OdJobs();
        EpaDockLink.Cutting = true;      // 우리가 고치는 것 — 지켜보기가 다시 보내기를 부르지 않게
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            if (specials.Count == 0 && !bt.Has(PumpName) && !bt.Has(ValveName)) return "";
            if (specials.Any(q => q.Uid.Length == 0)) p.ToRaw();
            foreach (string name in new[] { PumpName, ValveName }) if (bt.Has(name)) fixedDef += FixDef(db, tr, bt[name]);      // ★[검토 1206 H1] 옛 정의(속 객체 레이어 «0»)
            var msId = SymbolUtilityServices.GetBlockModelSpaceId(db);
            double scale = -1;
            var gone = new List<(RawPipe Q, string H)>();
            foreach (var q in specials)
            {
                string want = q.Kind == "Pump" ? PumpName : ValveName;
                string h = q.Props.TryGetValue(Key, out string? hv) ? hv : "";
                BlockReference? br = null;
                if (h.Length > 0)
                {
                    if (Erased(db, tr, h, q.Uid, out bool lockedGone))
                    {
                        // ★[검토 1206 M1] 이 기호로 이미 지운 펌프 · 밸브가 관 자료에 다시 있음 = 되돌리기(U)로 되살림 → 또 지우지 않고 기호를 새로(아래 Make)
                        if (_droppedBlk.Remove(BKey(db, h))) revived++;
                        // ★[검토 1206 L7] 지운 기호의 레이어가 잠김 — 펌프 · 밸브를 안 지우고 알림
                        else if (lockedGone) { notes.Add($"{(q.Kind == "Pump" ? "펌프" : "밸브")} {NameOf(p, q)} 안 지움 — 기호 레이어가 잠김(잠금을 푼 뒤 다시 보내면 지움)"); continue; }
                        else { gone.Add((q, h)); continue; }      // 사람이 블록을 지움 → 그 펌프 · 밸브를 지움
                    }
                    else
                    {
                        br = BlockOf(db, tr, h);
                        if (br != null) _droppedBlk.Remove(BKey(db, h));
                        if (br != null && (br.OwnerId != msId || !string.Equals(br.Name, want, StringComparison.OrdinalIgnoreCase)))
                        {
                            // 다른 블록 · 다른 공간으로 간 것 — 새로 만들고 그것은 주인 없는 블록으로 남겨 아래에서 지움(모형 공간이면)
                            br = null;
                        }
                    }
                }
                if (br == null)
                {
                    if (scale < 0) scale = ScaleOf(p);
                    Make(db, tr, p, q, scale);
                    made++;
                    continue;
                }
                var (at, ang) = EpaMode.MidOf(q.Pts);
                bool posOff = Math.Abs(br.Position.X - at.X) > 1e-6 || Math.Abs(br.Position.Y - at.Y) > 1e-6 || Math.Abs(br.Position.Z) > 1e-6;
                double dA = Math.IEEERemainder(br.Rotation - ang, 2 * Math.PI);
                var up = Upright(br.ScaleFactors, ang, q.Kind);
                bool flipOff = Math.Sign(up.Y) != Math.Sign(br.ScaleFactors.Y);      // ★[JACK 1207] 옛 판이 뒤집어 그린 펌프도 다음 보내기에서 바로 섬
                if ((posOff || Math.Abs(dA) > 1e-9 || flipOff) && !Locked(tr, br))
                {
                    br.UpgradeOpen();
                    br.Position = new Point3d(at.X, at.Y, 0);
                    br.Rotation = ang;
                    if (flipOff) { br.ScaleFactors = up; EpaDockLink.ShapeTouched = true; }
                    moved++;
                }
            }
            // 지운 블록의 펌프 · 밸브 — 앞뒤 관을 합친다(못 합치면 그것만 뺌 · 알림)
            foreach (var (q, gh) in gone)
            {
                if (!p.Pipes.Contains(q)) continue;
                var (done, ok, note) = DropCore(db, tr, p, q, notes, od, here: true, apartOnStatus: true);
                if (!done) { notes.Add(note); continue; }
                if (_droppedBlk.Count > 1000) _droppedBlk.Clear();
                _droppedBlk.Add(BKey(db, gh));
                dropped++;
                if (ok) merged++;
                PipeLog.Line("[EPANET 도킹] 기호를 지운 " + note);
            }
            // 주인 없는 블록(모형 공간) — 지움
            var live = new HashSet<string>(p.Pipes.Where(q => q.Kind.Length > 0 && q.Props.ContainsKey(Key)).Select(q => q.Props[Key]), StringComparer.OrdinalIgnoreCase);
            foreach (string name in new[] { PumpName, ValveName })
            {
                if (!bt.Has(name)) continue;
                var def = (BlockTableRecord)tr.GetObject(bt[name], OpenMode.ForRead);
                foreach (ObjectId rid in def.GetBlockReferenceIds(true, false))
                {
                    if (rid.IsErased || tr.GetObject(rid, OpenMode.ForRead) is not BlockReference rb || rb.OwnerId != msId) continue;
                    if (live.Contains(rb.Handle.ToString()) || Locked(tr, rb)) continue;
                    rb.UpgradeOpen();
                    rb.Erase();
                    erased++;
                }
            }
            if (dropped > 0) EpaDockLink.KeepNames(db, p);      // ★[검토 1206 L2] 합친 관 · 남은 관이 EPANET 이름을 지키게(명령의 지우기와 같게)
            if (made + dropped > 0) HydroOps.Save(db, p, rethrow: true);      // 손잡이 · 지운 펌프 — 블록과 같은 트랜잭션(저장이 실패하면 함께 버림)
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = false; }
        RunOd(db, od);
        var parts = new List<string>();
        if (made > 0) parts.Add($"펌프 · 밸브 기호 {made}개 그림");
        if (revived > 0) parts.Add($"되돌리기로 되살아난 펌프 · 밸브 {revived}개 — 기호를 새로 그림");
        if (dropped > 0) parts.Add($"기호를 지운 펌프 · 밸브 {dropped}개 지움" + (merged > 0 ? $"(앞뒤 관 합침 {merged})" : ""));
        if (erased > 0) parts.Add($"주인 없는 기호 {erased}개 지움");
        parts.AddRange(notes);
        string all = string.Join(" · ", parts);
        if (all.Length > 0 || moved > 0 || fixedDef > 0) PipeLog.Line($"[EPANET 도킹] 펌프 · 밸브 기호 맞춤 — 만듦 {made} · 옮김 {moved} · 지운 펌프 · 밸브 {dropped}(합침 {merged}) · 되살림 {revived} · 주인 없는 기호 지움 {erased} · 블록 정의 속 객체 레이어 고침 {fixedDef}" + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : ""));
        // ★[검토 1206 M2 · 2차 e] 기호 지우기(자동 길)에서 앞뒤 관의 상태가 달라 안 합침(펌프 · 밸브만 뺌) — 상태 띠에 알림(연동 보내기의 상태 띠가 덮지 않게 LastStatusNote 로도)
        var st = notes.Where(n => n.Contains("상태가 달라", StringComparison.Ordinal)).ToList();
        LastStatusNote = st.Count > 0 ? "기호를 지운 펌프 · 밸브 — " + string.Join(" · ", st) : "";
        if (st.Count > 0 && !PipeLog.Headless) EpaDock.Status(LastStatusNote);
        return all;
    }

    /// <summary>OD 길이 칸 합치기 — 잇기 트랜잭션 뒤(관 위 넣기 · 자르기와 같게 · 화면 없는 시험 · 지도 부품 없음이면 안 함).</summary>
    internal static void RunOd(Database db, OdJobs od)
    {
        if (od.Count == 0) return;
        int bad = 0;
        EpaDockLink.Cutting = true;
        try { foreach (var (id, recs) in od) if (MapOd.SetLens(db, id, recs) < 0) bad++; }
        finally { EpaDockLink.Cutting = false; }
        if (bad > 0) PipeLog.Line($"[EPANET 도킹] 이은 선 {bad}개의 OD 길이 칸을 못 더함(그 선의 OD 를 고칠 것)");
    }

    // ───────────────────────────────────────────────────────── 지우기(펌프 · 밸브 · 절점)

    /// <summary>
    /// 절점 e 쪽의 이웃 관 — «보통 절점»(관 하나만 · 그것이 관(Kind "") · 배수지 · 탱크 · 수요 · 신설 노선 · 관 가운데 닿음 없음)이면 그 관 · 아니면 null(why = 까닭).
    /// </summary>
    private static RawPipe? Side(HydroProject p, RawPipe m, P2 e, bool here, out string why)
    {
        double tol = Math.Max(p.Options.Tol, 1e-6);
        why = "";
        var touch = p.Pipes.Where(q => !ReferenceEquals(q, m) && q.Pts.Count >= 2 && (Dist(q.Pts[0], e) <= tol || Dist(q.Pts[^1], e) <= tol)).ToList();
        if (p.Sources.Any(s => Dist(s.At, e) <= tol)) { why = "배수지 · 탱크 자리"; return null; }
        if (touch.Count == 0) { why = "끝 절점(이어진 관 없음)"; return null; }
        if (touch.Count > 1) { why = $"분기(관 {touch.Count + 1}개)"; return null; }
        var q = touch[0];
        if (q.Kind.Length > 0) { why = "다른 펌프 · 밸브와 붙음"; return null; }
        if (Dist(q.Pts[0], e) <= tol && Dist(q.Pts[^1], e) <= tol) { why = "고리 관의 이음 자리"; return null; }
        foreach (var o in p.Pipes)
        {
            if (ReferenceEquals(o, m) || ReferenceEquals(o, q) || o.Pts.Count < 2) continue;
            for (int k = 0; k + 1 < o.Pts.Count; k++)
                if (SegDist(o.Pts[k], o.Pts[k + 1], e) <= tol) { why = "분기(다른 관 가운데에 닿음)"; return null; }
        }
        if (here && EpaDockLink.Cur is { } cur)
        {
            foreach (var l in cur.Links)
                if (l.Src == HydroProject.RouteSource && l.Pts.Count >= 2 && (Dist(new P2(l.Pts[0][0], l.Pts[0][1]), e) <= tol || Dist(new P2(l.Pts[^1][0], l.Pts[^1][1]), e) <= tol)) { why = "신설 노선과 닿음"; return null; }
            double dm = DemandAt(p, e, tol);
            if (Math.Abs(dm) > 1e-12) { why = $"수요가 있는 절점({dm:0.###})"; return null; }
        }
        return q;
    }

    /// <summary>보낸 관망에서 그 자리 절점의 수요(넣은 값이 있으면 그것) — 없으면 0.</summary>
    private static double DemandAt(HydroProject p, P2 e, double tol)
    {
        var cur = EpaDockLink.Cur;
        var n = cur?.Nodes.FirstOrDefault(x => Dist(new P2(x.X, x.Y), e) <= tol);
        if (n == null) return 0;
        if (p.Edits.Nodes.TryGetValue(n.Id, out var ne) && ne.Demand is double d) return d;
        return EpaDockLink.Sent is { } s && s.Junctions.TryGetValue(n.Id, out var j) ? j.Demand : 0;
    }

    private static string NameOf(HydroProject p, RawPipe q) => q.Uid.Length > 0 ? p.Names.Of("P" + q.Uid) : "?";

    /// <summary>토막을 관 자료에서 뺀다 — 넣은 값 · 이름 짝도.</summary>
    private static void Remove(HydroProject p, RawPipe q)
    {
        p.Pipes.Remove(q);
        if (q.Uid.Length == 0) return;
        p.Edits.Pipes.Remove(NameOf(p, q));
        p.Names.Forget("P" + q.Uid);
    }

    /// <summary>★[검토 1206 M2] 관의 상태(넣은 값 · 없으면 Open).</summary>
    private static string StatusOf(HydroEdits.PipeEdit? e) => e == null || e.Status.Length == 0 ? "Open" : e.Status;
    private static string StatusOf(HydroProject p, RawPipe q) => StatusOf(q.Uid.Length > 0 && p.Edits.Pipes.TryGetValue(NameOf(p, q), out var e) ? e : null);

    /// <summary>
    /// ★[검토 1206 M3 · L7] 지운 뒤 정리 — 없어진 절점(그 자리에 관 끝 · 공급 점이 안 남음 — 보낸 관망의 그 자리 절점 이름 · 그 자리에 넣은 값)의 넣은 값을 지우고,
    /// 없어진 선(goneLinks) · 절점을 가리키는 제어 줄 · 규칙(RULE 묶음 통째)을 뺀다(EPANET 툴킷의 지우기처럼 — 남기면 EPANET 입력 오류) ·
    /// 합쳐 없어진 관 이름(merged.From)은 남는 관 이름(merged.To)으로 바꿔 씀.
    /// </summary>
    private static void Tidy(HydroProject p, IEnumerable<P2> spots, IEnumerable<string> goneLinks, (string From, string To)? merged, List<string> notes)
    {
        double tol = Math.Max(p.Options.Tol, 1e-6);
        // ★[검토 1206 2차 N3] 지우기는 엄격하게 — 자리 = 오차범위(tol) 안만(전: 넣은 값의 자리는 0.5 m 안까지 → 합친 자리 0.3 m 곁의 산 절점 값 · 제어가 지워졌다) ·
        //   합친 뒤 관 끝 · 공급 점이 아직 있는 자리의 절점(이름)은 빼지 않음(보낸 관망의 자리 · 넣은 값의 자리 모두)
        bool Alive(P2 w) => p.Sources.Any(s => Dist(s.At, w) <= tol) || p.Pipes.Any(q => q.Pts.Count >= 2 && (Dist(q.Pts[0], w) <= tol || Dist(q.Pts[^1], w) <= tol));
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in spots.Distinct())
        {
            if (Alive(e)) continue;
            if (EpaDockLink.Cur is { } cur) foreach (var n in cur.Nodes) if (Dist(new P2(n.X, n.Y), e) <= tol) nodes.Add(n.Id);
            foreach (var (k, ne) in p.Edits.Nodes)
                if (ne.At.Length > 0 && HydroEdits.ParseAt(ne.At) is { Count: 1 } w && Dist(new P2(w[0].X, w[0].Y), e) <= tol) nodes.Add(k);
        }
        if (nodes.Count > 0)
        {
            // 이름이 아직 산 자리를 가리키면(보낸 관망의 그 이름 절점 · 그 이름에 넣은 값의 자리에 관 끝 · 공급 점) 뺌
            if (EpaDockLink.Cur is { } cur2) foreach (var n in cur2.Nodes) if (nodes.Contains(n.Id) && Alive(new P2(n.X, n.Y))) nodes.Remove(n.Id);
            foreach (var (k, ne) in p.Edits.Nodes)
                if (nodes.Contains(k) && ne.At.Length > 0 && HydroEdits.ParseAt(ne.At) is { Count: 1 } w2 && Alive(new P2(w2[0].X, w2[0].Y))) nodes.Remove(k);
        }
        var gone = nodes.Where(id => p.Edits.Nodes.Remove(id)).ToList();
        if (gone.Count > 0) notes.Add($"없어진 절점 {string.Join(" · ", gone)} 의 넣은 값 지움");
        var links = new HashSet<string>(goneLinks.Where(x => x.Length > 0 && x != "?"), StringComparer.Ordinal);      // ★[검토 1206 2차 c] 이름은 대소문자를 가림(툴킷처럼)
        var hit = HydroControlRefs.Refs(p.Controls + "\n" + p.Rules).Where(t => (t.Node ? nodes : links).Contains(t.Id)).Select(t => t.Id).Distinct(StringComparer.Ordinal).ToList();
        var (c, r, nl, nr) = HydroControlRefs.Drop(p.Controls, p.Rules, nodes, links);
        p.Controls = c; p.Rules = r;
        if (nl + nr > 0) notes.Add($"제어 {nl}줄 · 규칙 {nr}개 뺌(지운 {string.Join(" · ", hit)} 을 가리킴 — EPANET 의 지우기처럼)");
        if (merged is { } mg && mg.From.Length > 0 && mg.From != "?" && !string.Equals(mg.From, mg.To, StringComparison.Ordinal))
        {
            var none = new Dictionary<string, string>();
            var map = new Dictionary<string, string>(StringComparer.Ordinal) { [mg.From] = mg.To };
            string c2 = EpaDockInp.RenameInText(p.Controls, none, map), r2 = EpaDockInp.RenameInText(p.Rules, none, map);
            if (c2 != p.Controls || r2 != p.Rules) notes.Add($"제어 · 규칙의 관 {mg.From} → {mg.To}(합침)");
            p.Controls = c2; p.Rules = r2;
        }
    }

    /// <summary>
    /// 펌프 · 밸브 토막 m 을 지운다(열린 트랜잭션 안 · 저장은 부르는 쪽). 그 블록도 지움.
    ///  · 양 끝이 보통 절점(이웃 관 하나)이면 앞 관 + 펌프 자리 + 뒤 관 = 관 하나(이름 · 값 = 앞 관 · 두 절점 자리 = 꺾인 점 · 수리 길이 = 두 관의 합) · 캐드 선도 하나로(다른 선이면)
    ///  · 아니면(분기 · 배수지 · 탱크 · 끝 · 수요 · 캐드 선을 못 이음) 펌프 · 밸브만 뺀다(EPANET 의 지우기처럼) — 설계 평면선 위의 것이면 같은 선의 이웃 관이 그 자리를 덮음
    ///    (그 끝이 보통 절점일 때 · 아니면 그 자리 = 짧은 관 — 도면 선과 관 자료가 어긋나지 않게)
    /// 제어 · 규칙에서 그 이름을 뺌 · 없어진 절점의 넣은 값도(Tidy).
    /// 돌려줌 = (지움 · 합침 · 알림) — ★[검토 1206 L7] 기호가 잠긴 레이어에 살아 있으면 안 지움(Done = false · 아무것도 안 바꿈 — 펌프만 지우면 기호가 주인 없이 남음).
    /// </summary>
    /// <param name="apartOnStatus">★[검토 1206 2차 e] 앞뒤 관의 상태가 다르면 합치지 않고 펌프 · 밸브만 뺀다(기호 ERASE 의 자동 길 — 물을 수 없음 · EPANET 의 지우기처럼).</param>
    internal static (bool Done, bool Merged, string Note) DropCore(Database db, Transaction tr, HydroProject p, RawPipe m, List<string> notes, OdJobs od, bool here, bool apartOnStatus = false)
    {
        double tol = Math.Max(p.Options.Tol, 1e-6);
        string what = m.Kind == "Pump" ? "펌프" : "밸브", name = NameOf(p, m);
        P2 ea = m.Pts[0], eb = m.Pts[^1];
        var h = Side(p, m, ea, here, out string wa);
        var f = Side(p, m, eb, here, out string wb);
        // 블록 지움(있으면)
        if (m.Props.TryGetValue(Key, out string? bh) && BlockOf(db, tr, bh) is { } br)
        {
            if (Locked(tr, br)) return (false, false, $"{what} {name} 안 지움 — 기호가 잠긴 레이어(«{br.Layer}»)에 있음(잠금을 푼 뒤)");
            br.UpgradeOpen(); br.Erase();
        }
        string why = h == null ? "앞 끝 — " + wa : f == null ? "뒤 끝 — " + wb : ReferenceEquals(h, f) ? "앞뒤가 같은 관(고리)" : "";
        if (why.Length == 0 && apartOnStatus && StatusOf(p, h!) is var sh && StatusOf(p, f!) is var sf && !string.Equals(sh, sf, StringComparison.OrdinalIgnoreCase))
            why = $"앞뒤 관의 상태가 달라 안 합침 — 관 {NameOf(p, h!)} {sh} · 관 {NameOf(p, f!)} {sf}";
        if (why.Length == 0)
        {
            string hn = NameOf(p, h!), fn = NameOf(p, f!);
            double lh = LenOf(p, h!), lf = LenOf(p, f!);
            why = Merge(db, tr, p, h!, m, f!, ea, eb, notes, od);
            if (why.Length == 0)
            {
                string n = $"{what} {name} 지움 — 관 {hn} + {fn} → 관 {hn} 하나(두 절점 자리 = 꺾인 점 · 수리 길이 {lh:0.###} + {lf:0.###} = {lh + lf:0.###} m)";
                return (true, true, n);
            }
        }
        // 펌프 · 밸브만 — 설계 평면선 위의 것이면 그 자리를 같은 선의 관이 덮게(아니면 짧은 관으로)
        string tail = "";
        if (m.Source.StartsWith("DWG:", StringComparison.Ordinal))
        {
            RawPipe? cover = null;
            bool atA = false;
            if (h != null && h.Source == m.Source) { cover = h; atA = true; }
            else if (f != null && f.Source == m.Source) { cover = f; atA = false; }
            if (cover != null)
            {
                var span = Dist(m.Pts[0], ea) <= tol ? m.Pts.ToList() : m.Pts.AsEnumerable().Reverse().ToList();      // ea → eb
                var was = cover.Pts;
                if (atA)
                {
                    // 앞 관이 ea 에서 끝나면 뒤에 · ea 에서 시작하면 앞에(뒤집어) 붙임
                    if (Dist(cover.Pts[^1], ea) <= tol) cover.Pts = cover.Pts.Concat(span.Skip(1)).ToList();
                    else { span.Reverse(); cover.Pts = span.Take(span.Count - 1).Concat(cover.Pts).ToList(); }
                }
                else
                {
                    if (Dist(cover.Pts[0], eb) <= tol) cover.Pts = span.Take(span.Count - 1).Concat(cover.Pts).ToList();
                    else { span.Reverse(); cover.Pts = cover.Pts.Concat(span.Skip(1)).ToList(); }
                }
                if (cover.Len is double cl && Math.Abs(cl - cover.Length) <= 1e-6) cover.Len = null;
                ReAt(p, cover);
                tail = $" · 그 자리 = 관 {NameOf(p, cover)}(같은 설계 평면선)";
                Remove(p, m);
            }
            else
            {
                // 짧은 관으로(양 끝 절점 그대로 — 도면 선이 그 자리를 지나므로)
                p.Edits.Pipes.Remove(name);
                p.Names.Forget("P" + m.Uid);
                var sig = p.Pipes.FirstOrDefault(q => q.Source == m.Source && q.Kind.Length == 0 && q.Props.ContainsKey(HydroOps.SigKey))?.Props[HydroOps.SigKey];
                var nb = h ?? f;
                m.Kind = "";
                m.Props = sig != null ? new Dictionary<string, string> { [HydroOps.SigKey] = sig } : new Dictionary<string, string>();
                if (nb != null) { m.DiaMm = nb.DiaMm; m.Rough = nb.Rough; }
                m.Len = null;
                tail = " · 그 자리 = 짧은 관(같은 설계 평면선 — 양 끝 절점 그대로)";
            }
        }
        else Remove(p, m);
        Tidy(p, new[] { ea, eb }, new[] { name }, null, notes);      // ★[검토 1206 M3 · L7] 그 이름의 제어 · 규칙 · 없어진 절점(덮은 자리)의 넣은 값
        string note = $"{what} {name} 지움 — 앞뒤 관은 그대로({why} · EPANET 의 지우기처럼){tail}";
        notes.Add($"{what} {name} 은 앞뒤 관을 못 합침({why})");
        return (true, false, note);
    }

    /// <summary>넣은 값의 자리 지문(At)을 관의 새 양 끝으로.</summary>
    private static void ReAt(HydroProject p, RawPipe q)
    {
        if (q.Uid.Length == 0 || q.Pts.Count < 2) return;
        if (p.Edits.Pipes.TryGetValue(NameOf(p, q), out var e) && e.At.Length > 0) e.At = HydroEdits.AtText((q.Pts[0].X, q.Pts[0].Y), (q.Pts[^1].X, q.Pts[^1].Y));
    }

    /// <summary>관의 수리 길이 — 넣은 길이가 있으면 그것.</summary>
    private static double LenOf(HydroProject p, RawPipe q)
        => q.Uid.Length > 0 && p.Edits.Pipes.TryGetValue(NameOf(p, q), out var e) && e.Length is double l && l > 0 ? l : q.HydLength;

    /// <summary>
    /// 관 a · (사이 토막 span) · 관 b 를 하나로 — 이름 · 값 = a · ja = a 쪽 이음 자리 · jb = b 쪽(절점이면 같음). 열린 트랜잭션 안.
    /// 캐드: 두 관이 다른 설계 평면선이면 선도 하나로(JoinCad — 남는 선 = a 의 선 · 레이어 · OD · 길이 칸 = 합) · 같은 선이면 관 자료만 · 한쪽만 도면 선이면 못 함.
    /// 못 하면 까닭(관 자료 · 도면 그대로 — 도면 고침은 하위 트랜잭션이라 버림).
    /// </summary>
    private static string Merge(Database db, Transaction tr, HydroProject p, RawPipe a, RawPipe? span, RawPipe b, P2 ja, P2 jb, List<string> notes, OdJobs od)
    {
        double tol = Math.Max(p.Options.Tol, 1e-6);
        bool dwgA = a.Source.StartsWith("DWG:", StringComparison.Ordinal), dwgB = b.Source.StartsWith("DWG:", StringComparison.Ordinal);
        if (dwgA != dwgB) return "한쪽만 도면 선(설계 평면선)";
        if (a.Source == HydroProject.RouteSource || b.Source == HydroProject.RouteSource) return "신설 노선의 관";
        bool aEnd = Dist(a.Pts[^1], ja) <= tol;
        if (!aEnd && Dist(a.Pts[0], ja) > tol) return "앞 관의 끝이 그 자리에 없음";
        bool bStart = Dist(b.Pts[0], jb) <= tol;
        if (!bStart && Dist(b.Pts[^1], jb) > tol) return "뒤 관의 끝이 그 자리에 없음";
        // ★[검토 1206 L1] 두 관의 먼 끝이 같은 절점(두 관 고리 · 같은 두 절점 사이의 «관-펌프-관») — 합치면 양 끝이 같은 관(EPANET 입력 오류)
        P2 farA = aEnd ? a.Pts[0] : a.Pts[^1], farB = bStart ? b.Pts[^1] : b.Pts[0];
        if (Dist(farA, farB) <= tol) return "두 관의 먼 끝이 같은 절점(고리 — 합치면 양 끝이 같은 관)";
        // 관 위 넣기의 펌프 · 밸브 = 앞 선 끝의 토막(선은 그 뒤 끝에서 만남) · EPANET 에서 그린 것 = 선 밖(두 선 사이를 곧은 토막으로)
        bool spanOnA = span != null && dwgA && span.Source == a.Source, spanOnB = span != null && dwgB && span.Source == b.Source;
        if (span != null && !spanOnA && !spanOnB && span.Source.StartsWith("DWG:", StringComparison.Ordinal)) return "펌프 · 밸브가 다른 설계 평면선 위";
        P2 ca = spanOnA ? jb : ja, cb = spanOnB ? ja : jb;
        string keepSrc = a.Source;
        string? goneSrc = null;
        ObjectId keepId = ObjectId.Null;
        if (dwgA && a.Source != b.Source)
        {
            // 다른 선 — 캐드 선을 하나로(하위 트랜잭션: 못 하면 그것만 버림)
            using var sub = db.TransactionManager.StartTransaction();
            string why = JoinCad(db, sub, a.Source[4..], b.Source[4..], ca, cb, span != null && !spanOnA && !spanOnB, tol, od, out keepId, out ObjectId _);
            if (why.Length > 0) return why;
            sub.Commit();
            keepSrc = "DWG:" + keepId.Handle;
            goneSrc = keepSrc == a.Source ? b.Source : a.Source;
        }
        else if (dwgA && span != null && !spanOnA && !spanOnB) return "같은 선의 두 관 사이 — 펌프 · 밸브가 선 밖";
        // 관 자료 — 이름 · 값 = a · 길이 = 두 관의 수리 길이 합 · 꺾인 점 = 이음 자리
        double la = LenOf(p, a), lb = LenOf(p, b), total = la + lb;
        var ea = p.Edits.Pipes.TryGetValue(NameOf(p, a), out var e0) ? e0 : null;
        var eb = b.Uid.Length > 0 && p.Edits.Pipes.TryGetValue(NameOf(p, b), out var e1) ? e1 : null;
        double diaA = ea?.DiaMm ?? a.DiaMm, diaB = eb?.DiaMm ?? b.DiaMm, rA = ea?.Rough ?? a.Rough, rB = eb?.Rough ?? b.Rough;
        if (Math.Abs(diaA - diaB) > 1e-6 || Math.Abs(rA - rB) > 1e-6)
            notes.Add($"관경 · 조도가 달라 앞 관 값으로(관 {NameOf(p, a)} D{diaA:0.#} · C{rA:0.#} ← 관 {NameOf(p, b)} D{diaB:0.#} · C{rB:0.#})");
        // ★[검토 1206 M2] 상태가 다르면 앞 관 것(명령은 먼저 물음 · 자동 길은 알림) · 부손실은 더함(아래) · 설명 · 꼬리표가 다르면 알림
        string an = NameOf(p, a), bn = NameOf(p, b), sn = span != null ? NameOf(p, span) : "";
        string stA = StatusOf(ea), stB = StatusOf(eb);
        if (!string.Equals(stA, stB, StringComparison.OrdinalIgnoreCase)) notes.Add($"상태가 달라 앞 관 값으로(관 {an} {stA} ← 관 {bn} {stB})");
        double lossA = ea?.Loss ?? 0, lossB = eb?.Loss ?? 0;
        string dscB = eb?.Description ?? "", tagB = eb?.Tag ?? "";
        var lost = new List<string>();
        if (dscB.Length > 0 && dscB != (ea?.Description ?? "")) lost.Add($"설명 «{dscB}»");
        if (tagB.Length > 0 && tagB != (ea?.Tag ?? "")) lost.Add($"꼬리표 «{tagB}»");
        if (lost.Count > 0) notes.Add($"설명 · 꼬리표가 달라 앞 관 것으로(관 {bn} 의 {string.Join(" · ", lost)} 은 빠짐)");
        var A = aEnd ? a.Pts.ToList() : a.Pts.AsEnumerable().Reverse().ToList();
        var chain = new List<P2>(A);
        if (span != null)
        {
            var S = Dist(span.Pts[0], ja) <= tol ? span.Pts : span.Pts.AsEnumerable().Reverse().ToList();
            chain.AddRange(S.Skip(1));
        }
        var B = bStart ? b.Pts : b.Pts.AsEnumerable().Reverse().ToList();
        chain.AddRange(B.Skip(1));
        if (!aEnd) chain.Reverse();
        double? zFar = bStart ? b.ZTo : b.ZFrom;
        a.Pts = chain;
        if (aEnd) a.ZTo = zFar; else a.ZFrom = zFar;
        a.Len = Math.Abs(total - a.Length) <= 1e-6 ? null : total;
        if (ea != null)
        {
            if (ea.Length != null) ea.Length = total;
            if (ea.At.Length > 0) ea.At = HydroEdits.AtText((a.Pts[0].X, a.Pts[0].Y), (a.Pts[^1].X, a.Pts[^1].Y));
        }
        if (Math.Abs(lossB) > 1e-12)
        {
            if (ea == null) p.Edits.Pipes[an] = ea = new HydroEdits.PipeEdit { At = HydroEdits.AtText((a.Pts[0].X, a.Pts[0].Y), (a.Pts[^1].X, a.Pts[^1].Y)), Src = a.Source };
            ea.Loss = lossA + lossB;
            notes.Add($"부손실 더함(관 {an} {lossA:0.###} + 관 {bn} {lossB:0.###} = {lossA + lossB:0.###})");
        }
        a.Props = new Dictionary<string, string>(a.Props);
        a.Props.Remove(HydroOps.ChordKey);
        foreach (var (k, v) in b.Props)
            if (k.StartsWith("DBF:", StringComparison.Ordinal) && DH.Pipe.Core.Model.PipeWords.IsLen(k[4..]) && a.Props.TryGetValue(k, out string? av)
                && DH.Pipe.Core.Model.PipeWords.TryAddLen(av, v, out string sum))
                a.Props[k] = sum;
        Remove(p, b);
        if (span != null) Remove(p, span);
        // ★[검토 1206 M3 · L7] 없어진 절점(이음 자리)의 넣은 값 · 지운 토막(펌프 · 밸브)을 가리키는 제어 · 규칙 · 합쳐 없어진 관 이름 → 남는 관 이름
        Tidy(p, new[] { ja, jb }, sn.Length > 0 ? new[] { sn } : Array.Empty<string>(), (bn, an), notes);
        // 이은 선: 지운 선의 토막 · 넣은 값의 원본 → 남는 선 · 같은 선의 관 토막 모양 지문 = 남는 선의 지문
        if (goneSrc != null)
        {
            foreach (var q in p.Pipes) if (q.Source == goneSrc) q.Source = keepSrc;
            foreach (var e in p.Edits.Pipes.Values) if (e.Src == goneSrc) e.Src = keepSrc;
        }
        if (keepSrc.StartsWith("DWG:", StringComparison.Ordinal))
        {
            var kid = keepId.IsNull ? CivilUtil.FromHandle(db, keepSrc[4..]) : keepId;
            if (!kid.IsNull && !kid.IsErased && tr.GetObject(kid, OpenMode.ForRead) is Entity ke)
            {
                string sig = HydroOps.EntitySig(tr, ke);
                foreach (var q in p.Pipes) if (q.Source == keepSrc && q.Kind.Length == 0) q.Props[HydroOps.SigKey] = sig;
            }
        }
        return "";
    }

    /// <summary>폴리선 · 선의 꼭짓점(세계 좌표) — 볼록 = 세계 +Z 기준 · 굵기는 그 꼭짓점에서 나가는 토막의 것.</summary>
    private readonly record struct V(P2 Pt, double B, double Sw, double Ew);

    private static List<V>? Verts(Curve c)
    {
        if (c is Line ln) return new() { new(new P2(ln.StartPoint.X, ln.StartPoint.Y), 0, 0, 0), new(new P2(ln.EndPoint.X, ln.EndPoint.Y), 0, 0, 0) };
        if (c is not AcPolyline pl || pl.Closed) return null;
        double sgn = pl.Normal.Z < 0 ? -1 : 1;
        var res = new List<V>(pl.NumberOfVertices);
        for (int i = 0; i < pl.NumberOfVertices; i++)
        {
            var w = pl.GetPoint3dAt(i);
            res.Add(new(new P2(w.X, w.Y), sgn * pl.GetBulgeAt(i), pl.GetStartWidthAt(i), pl.GetEndWidthAt(i)));
        }
        return res;
    }

    private static List<V> Rev(List<V> v)
    {
        int n = v.Count;
        var r = new List<V>(n);
        for (int k = 0; k < n; k++)
        {
            var pt = v[n - 1 - k].Pt;
            if (k < n - 1) { var s = v[n - 2 - k]; r.Add(new(pt, -s.B, s.Ew, s.Sw)); }
            else r.Add(new(pt, 0, 0, 0));
        }
        return r;
    }

    /// <summary>
    /// 설계 평면선 둘(손잡이 ha · hb)을 하나로 — ha 의 선이 ja 에서 · hb 의 선이 jb 에서 만남(gap = ja · jb 사이를 곧은 토막으로 — EPANET 에서 그린 펌프 · 밸브 자리).
    /// 남는 선 = ha 의 선(폴리선이면 · 방향 그대로) · ha 가 선(LINE)이면 hb 의 폴리선 · 둘 다 선(LINE)이면 한 줄 위일 때만(끝을 늘림).
    /// 남는 선의 관 속성(DH_PIPE_ATTR) 길이 = 합 · OD 길이 칸 = 합(od — 트랜잭션 뒤) · 다른 선은 지움. 못 하면 까닭(아무것도 안 바뀜 — 부르는 쪽 하위 트랜잭션).
    /// 못 이음: 2D · 3D 폴리선 · 닫힌 선 · 잠긴 레이어 · 서 있는 폴리선 · 선 끝이 그 자리에 없음 · 꺾인 선(LINE) 둘.
    /// </summary>
    private static string JoinCad(Database db, Transaction tr, string ha, string hb, P2 ja, P2 jb, bool gap, double tol, OdJobs od, out ObjectId keep, out ObjectId gone)
    {
        keep = ObjectId.Null; gone = ObjectId.Null;
        Curve? Open(string h) { var id = CivilUtil.FromHandle(db, h); return id.IsNull || id.IsErased ? null : tr.GetObject(id, OpenMode.ForRead) as Curve; }
        var ca = Open(ha);
        var cb = Open(hb);
        if (ca == null || cb == null) return "설계 평면선이 도면에 없음";
        foreach (var c in new[] { ca, cb })
        {
            if (c is not Line && c is not AcPolyline) return "2D · 3D 폴리선 · 그 밖의 곡선(선 · 폴리선만 이음)";
            if (c.Closed) return "닫힌 선(고리 관)";
            if (Locked(tr, c)) return "잠긴 레이어";
            if (c is AcPolyline pl && CivilUtil.ToOcs(pl, new P2(0, 0)) == null) return "서 있는 폴리선";
        }
        var va = Verts(ca)!;
        var vb = Verts(cb)!;
        int aAt = Dist(va[^1].Pt, ja) <= tol ? 1 : Dist(va[0].Pt, ja) <= tol ? 0 : -1;
        int bAt = Dist(vb[0].Pt, jb) <= tol ? 0 : Dist(vb[^1].Pt, jb) <= tol ? 1 : -1;
        if (aAt < 0 || bAt < 0) return "선 끝이 그 자리에 없음(관망만 나뉜 선 가운데 자리)";
        // a 를 ja 에서 끝나게 · b 를 jb 에서 시작하게 잇고 → a 의 처음 방향으로
        var A = aAt == 1 ? va : Rev(va);
        var B = bAt == 0 ? vb : Rev(vb);
        var joined = new List<V>(A.Count + B.Count);
        if (gap) { joined.AddRange(A.Take(A.Count - 1)); joined.Add(A[^1] with { B = 0, Sw = 0, Ew = 0 }); joined.AddRange(B); }
        else { joined.AddRange(A.Take(A.Count - 1)); joined.Add(A[^1] with { B = B[0].B, Sw = B[0].Sw, Ew = B[0].Ew }); joined.AddRange(B.Skip(1)); }
        if (aAt == 0) joined = Rev(joined);
        Curve keepC, goneC;
        if (ca is AcPolyline) { keepC = ca; goneC = cb; }
        else if (cb is AcPolyline)
        {
            keepC = cb; goneC = ca;
            // 남는 선(b)의 처음 방향으로
            bool bFwdInJoined = (bAt == 0) == (aAt == 1);
            if (!bFwdInJoined) joined = Rev(joined);
        }
        else
        {
            // 선(LINE) 둘 — 한 줄 위일 때만 앞 선의 끝을 늘림
            P2 s = joined[0].Pt, t = joined[^1].Pt;
            double l = Dist(s, t);
            if (l < 1e-9 || joined.Any(v => SegDist(s, t, v.Pt) > tol)) return "선(LINE) 둘이 꺾여 이어짐 — 폴리선으로 바꾼 뒤(PEDIT)";
            keepC = ca; goneC = cb;
        }
        // OD(지도 부품이 있을 때) — 지우기 전에 읽어 둔다
        List<(string Table, string[] Names, object[] Vals)>? odK = null, odG = null;
        if (!PipeLog.Headless && !EpaOd.Unavailable) { odK = MapOd.Snapshot(keepC.ObjectId, EpaOd.Table); odG = MapOd.Snapshot(goneC.ObjectId, EpaOd.Table); }
        var attrK = PipeAttr.Read(keepC);
        var attrG = PipeAttr.Read(goneC);
        keepC.UpgradeOpen();
        if (keepC is Line kl) { kl.StartPoint = new Point3d(joined[0].Pt.X, joined[0].Pt.Y, kl.StartPoint.Z); kl.EndPoint = new Point3d(joined[^1].Pt.X, joined[^1].Pt.Y, kl.EndPoint.Z); }
        else
        {
            var pl = (AcPolyline)keepC;
            double sgn = pl.Normal.Z < 0 ? -1 : 1;
            int had = pl.NumberOfVertices;
            for (int i = 0; i < joined.Count; i++)
            {
                var o = CivilUtil.ToOcs(pl, joined[i].Pt)!.Value;
                double bu = sgn * joined[i].B;
                if (i < had) { pl.SetPointAt(i, o); pl.SetBulgeAt(i, bu); pl.SetStartWidthAt(i, joined[i].Sw); pl.SetEndWidthAt(i, joined[i].Ew); }
                else pl.AddVertexAt(i, o, bu, joined[i].Sw, joined[i].Ew);
            }
            while (pl.NumberOfVertices > joined.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
        }
        if (attrK != null && attrG != null && attrK.Len > 0 && attrG.Len > 0) PipeAttr.Write(db, tr, keepC, attrK.Dn, attrK.Mat, attrK.Len + attrG.Len);
        goneC.UpgradeOpen();
        goneC.Erase();
        if (odK is { Count: > 0 } && odG is { Count: > 0 }) od.Add((keepC.ObjectId, SumLens(odK, odG)));
        keep = keepC.ObjectId; gone = goneC.ObjectId;
        return "";
    }

    /// <summary>OD 줄 둘(같은 표의 n 번째 줄끼리)의 길이 칸을 더한다 — 자를 때(SplitLens)의 거꾸로. 못 더하는 칸은 남는 선 값 그대로.</summary>
    private static List<(string Table, string[] Names, object[] Vals)> SumLens(List<(string Table, string[] Names, object[] Vals)> keep, List<(string Table, string[] Names, object[] Vals)> gone)
    {
        var res = new List<(string, string[], object[])>(keep.Count);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (t, names, vals) in keep)
        {
            int nth = used.TryGetValue(t, out int u) ? u : 0;
            used[t] = nth + 1;
            var other = gone.Where(g => string.Equals(g.Table, t, StringComparison.OrdinalIgnoreCase)).Skip(nth).Select(g => g.Vals).FirstOrDefault();
            var nv = (object[])vals.Clone();
            if (other != null)
                for (int i = 0; i < nv.Length && i < other.Length && i < names.Length; i++)
                {
                    if (!DH.Pipe.Core.Model.PipeWords.IsLen(names[i])) continue;
                    nv[i] = (nv[i], other[i]) switch
                    {
                        (int x, int y) => x + y,
                        (double x, double y) => x + y,
                        (string x, string y) when DH.Pipe.Core.Model.PipeWords.TryAddLen(x, y, out string s) => s,
                        _ => nv[i],
                    };
                }
            res.Add((t, names, nv));
        }
        return res;
    }

    // ───────────────────────────────────────────────────────── 명령(DHEPADOCKDROP)이 부름

    /// <summary>
    /// [펌프 · 밸브 지우기] — 찍은 자리에서 가장 가까운 펌프 · 밸브(그 블록을 찍어도 · 관망의 그 토막 곁을 찍어도). 한 트랜잭션(블록 · 캐드 선 · 관 자료 저장 = U 한 번).
    /// 돌려줌 = 알림 · ok = 지움 · ask = 물을 것(«status» — 합칠 두 관의 상태가 다름: 부르는 쪽이 묻고 allowStatus 로 다시 부름 · 아무것도 안 바꿈).
    /// </summary>
    internal static string DropSpecial(Document doc, P2 at, double reach, bool allowStatus, out bool ok, out string ask)
    {
        ok = false; ask = "";
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        p.ToRaw();
        RawPipe? m = null;
        double best = double.MaxValue;
        string? lockedOn = null;
        using (var tr0 = db.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (var q in p.Pipes)
            {
                if (q.Kind.Length == 0 || q.Pts.Count < 2) continue;
                var (mid, _) = EpaMode.MidOf(q.Pts);
                double d = Dist(mid, at), r = reach;
                if (q.Props.TryGetValue(Key, out string? bh) && BlockOf(db, tr0, bh) is { } br) r = Math.Max(r, Math.Abs(br.ScaleFactors.X) * 0.7);      // 블록을 찍음(크기 안)
                for (int k = 0; k + 1 < q.Pts.Count; k++) d = Math.Min(d, SegDist(q.Pts[k], q.Pts[k + 1], at));
                if (d <= r && d < best) { best = d; m = q; }
            }
            if (m != null && m.Props.TryGetValue(Key, out string? mh) && BlockOf(db, tr0, mh) is { } mb && Locked(tr0, mb)) lockedOn = mb.Layer;
        }
        if (m == null) return "펌프 · 밸브 지우기 못 함 — 펌프 · 밸브(기호)를 찍을 것";
        string what = m.Kind == "Pump" ? "펌프" : "밸브", mn = NameOf(p, m);
        // ★[검토 1206 L7] 기호가 잠긴 레이어 — 거절(펌프만 지우면 기호가 주인 없이 남음)
        if (lockedOn != null)
        {
            PipeLog.Line($"[EPANET 도킹] {what} {mn} 지우기 못 함 — 기호가 잠긴 레이어 «{lockedOn}»");
            return $"{what} {mn} 지우기 못 함 — 기호가 잠긴 레이어(«{lockedOn}»)에 있음(레이어 잠금을 푼 뒤 · 아무것도 안 바꿈)";
        }
        // ★[검토 1206 M2] 합칠 두 관의 상태(Open · Closed · CV)가 다르면 먼저 물음(합치면 앞 관 상태로)
        var h0 = Side(p, m, m.Pts[0], true, out _);
        var f0 = Side(p, m, m.Pts[^1], true, out _);
        if (!allowStatus && h0 != null && f0 != null && !ReferenceEquals(h0, f0) && !string.Equals(StatusOf(p, h0), StatusOf(p, f0), StringComparison.OrdinalIgnoreCase))
        {
            ask = "status";
            return $"{what} {mn} — 앞뒤 관의 상태가 다름(관 {NameOf(p, h0)} {StatusOf(p, h0)} · 관 {NameOf(p, f0)} {StatusOf(p, f0)}) · 합치면 앞 관 상태({StatusOf(p, h0)})로";
        }
        var notes = new List<string>();
        var od = new OdJobs();
        string note;
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            bool done;
            (done, _, note) = DropCore(db, tr, p, m, notes, od, here: true);
            if (!done) return note;      // 아무것도 안 바꿈(트랜잭션 버림)
            EpaDockLink.KeepNames(db, p);
            HydroOps.Save(db, p, rethrow: true);
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = false; }
        RunOd(db, od);
        ok = true;
        string extra = string.Join(" · ", notes.Where(n => !n.Contains("못 합침", StringComparison.Ordinal)));
        PipeLog.Line("[EPANET 도킹] " + note + (extra.Length > 0 ? " · " + extra : ""));
        return note + (extra.Length > 0 ? " · " + extra : "");
    }

    /// <summary>
    /// [관 위 절점 지우기] — 찍은 자리의 절점(보통 절점 · 관 둘 사이)을 지우고 두 관을 하나로(이름 · 값 = 앞 관 · 절점 자리 = 꺾인 점 · 수리 길이 = 합 · 캐드 선도 하나로).
    /// 못 지움(아무것도 안 바꿈): 배수지 · 탱크 · 공급 점 · 끝 절점 · 분기(관 셋 이상) · 펌프 · 밸브가 붙음 · 신설 노선 · 고리 관의 이음 자리 · 캐드 선을 못 이음.
    /// 수요가 있으면 allowDemand 일 때만(지우면 그 절점의 넣은 값 · 수요도 빠짐) — 아니면 ask = «demand»(부르는 쪽이 묻고 다시 부름).
    /// ★[검토 1206 M2] 두 관의 상태(Open · Closed · CV)가 다르면 allowStatus 일 때만(합치면 앞 관 상태) — 아니면 ask = «status».
    /// </summary>
    internal static string DropJunction(Document doc, P2 at, double reach, bool allowDemand, bool allowStatus, out bool ok, out string ask)
    {
        ok = false; ask = "";
        string Fail(string why) { PipeLog.Line("[EPANET 도킹] 절점 지우기 못 함 — " + why); return "절점 지우기 못 함 — " + why; }
        var cur = EpaDockLink.Cur;
        if (cur == null || !ReferenceEquals(EpaDockLink.Doc, doc)) return Fail("보낸 관망 없음");
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        p.ToRaw();
        double tol = Math.Max(p.Options.Tol, 1e-6);
        var node = cur.Nodes.Select(n => (n, d: Dist(new P2(n.X, n.Y), at))).Where(t => t.d <= Math.Max(reach, tol)).OrderBy(t => t.d).Select(t => t.n).FirstOrDefault();
        if (node == null) return Fail("절점을 찍을 것");
        var J = new P2(node.X, node.Y);
        if (node.Kind != "Junction" || p.Sources.Any(s => Dist(s.At, J) <= tol)) return Fail($"{node.Kind} {node.Id} — 배수지 · 탱크 · 공급 점은 여기서 안 지움");
        var links = cur.Links.Where(l => l.Pts.Count >= 2 && (Dist(new P2(l.Pts[0][0], l.Pts[0][1]), J) <= tol || Dist(new P2(l.Pts[^1][0], l.Pts[^1][1]), J) <= tol)).ToList();
        if (links.Count != 2) return Fail($"절점 {node.Id} 에 관 {links.Count}개 — 두 관 사이의 절점만 지움({(links.Count < 2 ? "끝 절점" : "분기")})");
        if (links.Any(l => l.Kind != "Pipe")) return Fail($"절점 {node.Id} 에 펌프 · 밸브가 붙음 — [펌프 · 밸브 지우기]부터");
        if (links.Any(l => l.Src == HydroProject.RouteSource)) return Fail($"절점 {node.Id} = 신설 노선의 절점 — 노선에서 고칠 것");
        var two = p.Pipes.Where(q => q.Pts.Count >= 2 && (Dist(q.Pts[0], J) <= tol || Dist(q.Pts[^1], J) <= tol)).ToList();
        if (two.Any(q => Dist(q.Pts[0], J) <= tol && Dist(q.Pts[^1], J) <= tol)) return Fail($"절점 {node.Id} = 고리 관(닫힌 선)의 이음 자리");
        if (two.Count != 2 || two.Any(q => q.Kind.Length > 0)) return Fail($"절점 {node.Id} — 관 자료에서 그 자리의 관이 둘이 아님({two.Count})");
        foreach (var o in p.Pipes)
        {
            if (two.Contains(o) || o.Pts.Count < 2) continue;
            for (int k = 0; k + 1 < o.Pts.Count; k++)
                if (SegDist(o.Pts[k], o.Pts[k + 1], J) <= tol) return Fail($"절점 {node.Id} — 다른 관 가운데에 닿은 자리(분기)");
        }
        double dm = DemandAt(p, J, tol);
        if (Math.Abs(dm) > 1e-12 && !allowDemand) { ask = "demand"; return $"절점 {node.Id} 에 수요 {dm:0.###} — 지우면 그 절점에 넣은 수요는 빠짐(계량기 수요는 가까운 절점으로 감)"; }
        var a = Dist(two[0].Pts[^1], J) <= tol ? two[0] : Dist(two[1].Pts[^1], J) <= tol ? two[1] : two[0];
        var b = ReferenceEquals(a, two[0]) ? two[1] : two[0];
        string an = NameOf(p, a), bn = NameOf(p, b);
        string sa = StatusOf(p, a), sb = StatusOf(p, b);
        if (!allowStatus && !string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase)) { ask = "status"; return $"절점 {node.Id} — 두 관의 상태가 다름(관 {an} {sa} · 관 {bn} {sb}) · 합치면 앞 관 상태({sa})로"; }
        double la = LenOf(p, a), lb = LenOf(p, b);
        var notes = new List<string>();
        var od = new OdJobs();
        bool cad = a.Source != b.Source && a.Source.StartsWith("DWG:", StringComparison.Ordinal);
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            string why = Merge(db, tr, p, a, null, b, J, J, notes, od);
            if (why.Length > 0) return Fail($"절점 {node.Id} — {why}(아무것도 안 바꿈)");
            p.Edits.Nodes.Remove(node.Id);      // 그 절점의 넣은 값(수요 · 표고 …)도
            EpaDockLink.KeepNames(db, p);
            HydroOps.Save(db, p, rethrow: true);
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = false; }
        RunOd(db, od);
        ok = true;
        string note = $"절점 {node.Id} 지움 — 관 {an} + {bn} → 관 {an} 하나(절점 자리 = 꺾인 점 · 수리 길이 {la:0.###} + {lb:0.###} = {la + lb:0.###} m)"
            + (cad ? " · 캐드 선도 하나로" : "") + (Math.Abs(dm) > 1e-12 ? $" · 수요 {dm:0.###} — 넣은 값은 뺌(계량기 수요는 가까운 절점으로)" : "") + (notes.Count > 0 ? " · ⚠ " + string.Join(" · ", notes) : "");
        PipeLog.Line("[EPANET 도킹] " + note);
        return note;
    }
}
