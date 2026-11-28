using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Civil;

/// <summary>
/// 관로 지층 창의 자료(층 · 보링공)를 도면에 두고 읽는다 · 평면에 보링공 표식을 그린다.
/// 부지정지의 지층 창은 값을 창에만 들고 있다가 [확인] 때 지층면을 만들지만, 관로는 값을 도면에 저장해 두고 계산할 때마다 바로 쓴다
/// (도면을 닫았다 열어도 값이 남는다 · 지층면을 따로 만들지 않는다).
/// </summary>
internal static class PipeBore
{
    internal const string Key = "BORE";
    internal const string LayerName = "DHP-시추";
    /// <summary>
    /// 표식의 이름 글 레이어 — 표식(원 · 십자)과 따로 둔다. «평면 및 종단면도»의 직선화 평면은 조각마다 돌려 보므로
    /// 모형의 글(세계 좌표 기준으로 바로 선 글)은 기울거나 거꾸로 선다 → 평면 뷰포트에서는 이 레이어를 얼리고 종이에 이름을 바로 적는다.
    /// </summary>
    internal const string NameLayer = "DHP-시추-이름";
    /// <summary>표식 묶음 이름(도면에 하나 — 보링공은 노선의 것이 아니라 현장의 것이다).</summary>
    internal static readonly string Group = CivilUtil.GroupName("BORE", "0");

    internal static BoreData Load(Database db)
    {
        var d = PipeJson.Load<BoreData>(PipeStore.GetText(db, Key)) ?? new BoreData();
        d.Normalize();
        return d;
    }

    internal static void Save(Database db, BoreData d)
    {
        d.Normalize();
        PipeStore.SetText(db, Key, PipeJson.Save(d));
    }

    /// <summary>
    /// 그 자리의 원지반 표고를 읽는 함수(원지반 = 지금 노선의 것 → 도면에 하나뿐인 것).
    /// 원지반을 못 정하면 Ok = false · 함수는 늘 null · Name 에 까닭.
    /// </summary>
    internal static (Func<double, double, double?> At, string Name, bool Ok) Ground(Database db, RouteData? route)
    {
        try
        {
            var all = RouteBuilder.Surfaces(db);
            ObjectId id = ObjectId.Null;
            if (route != null) id = RouteBuilder.FindSurface(db, route, out _);
            if (id.IsNull && all.Count == 1) id = all[0].Id;
            if (id.IsNull) return ((_, _) => null, all.Count == 0 ? "원지반 없음 → 원지반 먼저" : "원지반 여럿 → [지표면 고르기]", false);
            string name = all.FirstOrDefault(s => s.Id == id).Name ?? "";
            var tin = RouteBuilder.ReadTin(db, id);
            return ((x, y) => tin.TryElevation(x, y, out double z) ? z : null, name, true);
        }
        catch (System.Exception ex)
        {
            return ((_, _) => null, "원지반 못 읽음 — " + ex.Message, false);
        }
    }

    /// <summary>
    /// 보링공에서 지층 모델을 만든다. 값이 없으면 null(알림 없음) · 값은 있는데 못 만들면 null + 알림.
    /// 알림은 창에 보일 짧은 글(부지정지 모델의 긴 글은 기록으로).
    /// </summary>
    internal static BoreStrata? Model(BoreData d, Func<double, double, double?> ground, List<string> notes)
    {
        if (!d.HasValues) return null;
        var m = BoreStrata.Build(d, ground, out string why);
        int withGl = d.Holes.Count(h => ground(h.X, h.Y) != null);
        if (m == null)
        {
            notes.Add("지층(보링공) 못 씀 — " + (withGl == 0 ? "보링공이 모두 원지반 밖" : why.Contains("지반고") ? "값을 넣은 보링공이 원지반 밖" : why));
            PipeLog.Line("[지층] 보링공 모델 못 만듦 — " + why);
            return null;
        }
        if (m.Holes < d.Holes.Count) notes.Add($"보링공 {d.Holes.Count - m.Holes}개 원지반 밖 → 뺌");
        if (m.FewHoles.Count > 0) notes.Add($"보링공 3개 미만 → {string.Join(" · ", m.FewHoles)} 선은 지형과 나란히");
        if (m.Pressed > 0) notes.Add(d.ByThickness ? $"음수 두께 {m.Pressed}칸 → 0 으로 봄" : $"지반 · 위층보다 높은 암선 값 {m.Pressed}칸 → 눌러 내림(값 확인)");
        return m;
    }

    /// <summary>평면 표식(원 + 십자 + 이름)을 다시 그린다. hScale = 평면 축척의 분모(표식 크기 = 종이 mm). 돌려줌 = 표식 수.</summary>
    internal static int DrawMarks(Database db, BoreData d, double hScale)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        if (d.Holes.Count == 0) { tr.Commit(); return 0; }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId lay = CivilUtil.EnsureLayer(db, tr, LayerName, 2), layName = CivilUtil.EnsureLayer(db, tr, NameLayer, 2);
        ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
        var ids = new ObjectIdCollection();
        void Put(Entity e) { e.LayerId = e is DBText ? layName : lay; ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true); }
        double k = Math.Clamp(d.MarkScale, 0.2, 5.0), r = 2.0 * Math.Max(1, hScale) / 1000.0 * k;
        foreach (var h in d.Holes)
        {
            if (!double.IsFinite(h.X) || !double.IsFinite(h.Y)) continue;
            var c = new Point3d(h.X, h.Y, 0);
            Put(new Circle(c, Vector3d.ZAxis, r));
            Put(new Line(new Point3d(h.X - r, h.Y, 0), new Point3d(h.X + r, h.Y, 0)));
            Put(new Line(new Point3d(h.X, h.Y - r, 0), new Point3d(h.X, h.Y + r, 0)));
            // 위 왼쪽 · 아래 오른쪽 사분면에 세모를 채워 «시추» 기호로
            Put(new Solid(c, new Point3d(h.X, h.Y + r, 0), new Point3d(h.X - r, h.Y, 0)));
            Put(new Solid(c, new Point3d(h.X, h.Y - r, 0), new Point3d(h.X + r, h.Y, 0)));
            Put(new DBText { Position = new Point3d(h.X + r * 1.25, h.Y + r * 0.6, 0), Height = r * 1.15, TextString = h.Name, TextStyleId = style });
        }
        CivilUtil.MakeGroup(db, tr, Group, ids, "DH 관로 보링공");
        tr.Commit();
        return d.Holes.Count;
    }
}
