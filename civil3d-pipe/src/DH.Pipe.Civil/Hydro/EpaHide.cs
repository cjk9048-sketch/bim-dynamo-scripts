using Autodesk.AutoCAD.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «EPANET 모드일 때는 처음에 모형 탭에 아무것도 없어야 — 작성기에서 도면에서 불러오기 하면 그때 원래 있었던 객체와 배경 · 원지반 등에서 고를 수 있게 ·
///   골라서 가져왔으면 다시 아무것도 없어야»] EPANET 모드 동안 도면의 원래 것(관망이 아닌 모든 레이어)을 끈다.
/// 레이어를 «끄기»만 한다(객체는 그대로) — 우리가 끈 레이어의 이름을 도면에 적어 두고, 모드를 끌 때 그것만 다시 켠다(사용자가 원래 꺼 둔 레이어는 그대로 꺼져 있다).
/// 도면에서 고를 때는 잠깐 다시 켰다가(Show) 고른 뒤 다시 끈다(Hide). 모드 안에서 일부러 넣은 것(Backdrop 위성지도)은 «둘 것» 목록에 적어 안 끈다.
/// </summary>
internal static class EpaHide
{
    private const string HiddenKey = "EPA_HIDDEN", KeepKey = "EPA_KEEP";
    private const char Sep = (char)31;

    private static HashSet<string> Names(Database db, string key) => new(PipeStore.GetText(db, key).Split(Sep, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
    private static void Put(Database db, string key, IEnumerable<string> names) => PipeStore.SetText(db, key, string.Join(Sep, names));

    /// <summary>EPANET 의 관망 레이어 · 작성기의 수요점 마커 · «둘 것» 목록은 안 끈다.</summary>
    private static bool Keep(string name, HashSet<string> keep) => name.StartsWith("DHP-EPA-", StringComparison.OrdinalIgnoreCase) || name.Equals("DH-수요점", StringComparison.OrdinalIgnoreCase) || keep.Contains(name);

    /// <summary>관망이 아닌 레이어를 모두 끈다(이미 꺼져 있던 것은 적지 않는다). 끈 수.</summary>
    internal static int Hide(Database db)
    {
        int n = 0;
        try
        {
            var hidden = Names(db, HiddenKey); var keep = Names(db, KeepKey);
            using var tr = db.TransactionManager.StartTransaction();
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt)
            {
                var lr = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (lr.IsOff || lr.IsDependent || Keep(lr.Name, keep)) continue;
                lr.UpgradeOpen(); lr.IsOff = true;
                hidden.Add(lr.Name); n++;
            }
            tr.Commit();
            Put(db, HiddenKey, hidden);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 도면 가리기 — " + ex.Message); }
        return n;
    }

    /// <summary>우리가 끈 레이어를 다시 켠다. forget = 적어 둔 목록도 지움(모드를 끌 때).</summary>
    internal static void Show(Database db, bool forget)
    {
        try
        {
            var hidden = Names(db, HiddenKey);
            if (hidden.Count > 0)
            {
                using var tr = db.TransactionManager.StartTransaction();
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (string name in hidden)
                {
                    if (!lt.Has(name)) continue;
                    var lr = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite);
                    lr.IsOff = false;
                }
                tr.Commit();
            }
            if (forget) { Put(db, HiddenKey, Array.Empty<string>()); Put(db, KeepKey, Array.Empty<string>()); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 도면 다시 보이기 — " + ex.Message); }
    }

    /// <summary>그 레이어는 EPANET 모드에서도 보이게(지금 켜고 «둘 것»에 적는다) — Backdrop 위성지도.</summary>
    internal static void KeepLayer(Database db, string name)
    {
        try
        {
            var keep = Names(db, KeepKey); keep.Add(name); Put(db, KeepKey, keep);
            var hidden = Names(db, HiddenKey);
            using var tr = db.TransactionManager.StartTransaction();
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name)) { var lr = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite); if (hidden.Contains(name)) lr.IsOff = false; }
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 레이어 두기 — " + ex.Message); }
    }
}
