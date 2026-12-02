using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Model;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «작업이 끝나면 자동으로 각각 관에 속성값으로 구경 · 관재질 · 연장값이 들어가게»]
/// 관 객체(선형 · 폴리선 · 선)에 붙이는 속성 — 확장 자료(XData · 앱 이름 DH_PIPE_ATTR)로 둔다: «DN=150» · «MAT=DCIP» · «LEN=123.45».
/// 도면을 복사하거나 다른 PC 로 옮겨도 객체를 따라간다.
/// </summary>
internal static class PipeAttr
{
    internal const string App = "DH_PIPE_ATTR";

    internal sealed record Value(double Dn, string Mat, double Len);

    /// <summary>구경마다의 색(ACI) — 빨강(1)은 «구경 없음»에만 쓴다.</summary>
    internal static readonly int[] DnList = { 50, 80, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200 };
    private static readonly short[] Aci = { 9, 8, 4, 3, 2, 30, 6, 5, 140, 40, 150, 200, 90, 210, 50, 170, 110, 20 };
    private static readonly (byte R, byte G, byte B)[] Rgb =
    {
        (192, 192, 192), (128, 128, 128), (0, 255, 255), (0, 255, 0), (255, 255, 0), (255, 127, 0), (255, 0, 255), (60, 110, 255), (0, 191, 255),
        (255, 191, 0), (0, 127, 255), (127, 0, 255), (0, 255, 63), (255, 0, 191), (255, 255, 127), (0, 63, 255), (63, 255, 191), (255, 63, 0),
    };

    internal static short ColorOf(double dn)
    {
        if (dn < 1) return 1;
        int best = 0;
        for (int i = 1; i < DnList.Length; i++) if (Math.Abs(DnList[i] - dn) < Math.Abs(DnList[best] - dn)) best = i;
        return Aci[best];
    }

    internal static System.Windows.Media.Color RgbOf(double dn)
    {
        if (dn < 1) return System.Windows.Media.Color.FromRgb(255, 60, 50);
        int best = 0;
        for (int i = 1; i < DnList.Length; i++) if (Math.Abs(DnList[i] - dn) < Math.Abs(DnList[best] - dn)) best = i;
        return System.Windows.Media.Color.FromRgb(Rgb[best].R, Rgb[best].G, Rgb[best].B);
    }

    internal static string MatName(string code) => code switch { "SP" => "강관", "DCIP" => "주철관", _ => code };

    private static void EnsureApp(Database db, Transaction tr)
    {
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (rat.Has(App)) return;
        rat.UpgradeOpen();
        var rec = new RegAppTableRecord { Name = App };
        rat.Add(rec);
        tr.AddNewlyCreatedDBObject(rec, true);
    }

    internal static Value? Read(Entity e)
    {
        try
        {
            using var rb = e.GetXDataForApplication(App);
            if (rb == null) return null;
            double dn = 0, len = 0; string mat = "";
            foreach (TypedValue tv in rb)
            {
                if (tv.TypeCode != (int)DxfCode.ExtendedDataAsciiString || tv.Value is not string s) continue;
                int eq = s.IndexOf('=');
                if (eq < 1) continue;
                string k = s[..eq], v = s[(eq + 1)..];
                if (k == "DN") double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out dn);
                else if (k == "MAT") mat = v;
                else if (k == "LEN") double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out len);
            }
            return new Value(dn, mat, len);
        }
        catch { return null; }
    }

    internal static Value? Read(Database db, ObjectId id)
    {
        if (id.IsNull || id.IsErased) return null;
        using var tr = db.TransactionManager.StartTransaction();
        var v = tr.GetObject(id, OpenMode.ForRead) is Entity e ? Read(e) : null;
        tr.Commit();
        return v;
    }

    /// <summary>객체에 속성을 쓴다(트랜잭션 안에서 · 객체는 쓰기로 열려 있어야 한다).</summary>
    internal static void Write(Database db, Transaction tr, Entity e, double dn, string mat, double len)
    {
        EnsureApp(db, tr);
        e.XData = new ResultBuffer(
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, App),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, "DN=" + dn.ToString("0.###", CultureInfo.InvariantCulture)),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, "MAT=" + mat),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, "LEN=" + len.ToString("0.###", CultureInfo.InvariantCulture)));
    }

    /// <summary>노선(선형)에 그 노선의 관 속성을 쓴다 — 관이 구간마다 다르면 가장 긴 구간의 관.</summary>
    internal static void Sync(Database db, RouteData route)
    {
        try
        {
            ObjectId aid = CivilUtil.FromHandle(db, route.AlignHandle);
            if (aid.IsNull || route.Runs.Count == 0) return;
            var run = route.Runs.OrderByDescending(r => r.StaTo - r.StaFrom).First();
            double len = route.Runs.Max(r => r.StaTo) - route.Runs.Min(r => r.StaFrom);
            using var tr = db.TransactionManager.StartTransaction();
            if (tr.GetObject(aid, OpenMode.ForWrite) is Entity e)
            {
                if (e is Autodesk.Civil.DatabaseServices.Alignment al) len = al.Length;
                Write(db, tr, e, run.Pipe.Dn, run.Pipe.Material, len);
            }
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[속성] 노선 «" + route.Name + "» — " + ex.Message); }
    }
}
