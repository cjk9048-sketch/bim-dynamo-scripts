using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Model;

namespace DH.Pipe.Civil;

/// <summary>
/// 노선 자료를 도면 안에 둔다 — 도면 이름 사전 아래 «DH_PIPE» 사전 · 노선마다 Xrecord(JSON 을 250자씩 잘라).
/// 부지정지(«DH_GRADING»)와 같은 방식 · 다른 이름.
/// </summary>
internal static class PipeStore
{
    private const string DictName = "DH_PIPE";
    private const string CurrentKey = "CURRENT";
    private const string RoutePrefix = "R_";
    private const int Chunk = 250;

    private static DBDictionary? OpenDict(Database db, Transaction tr, bool create)
    {
        var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
        if (nod.Contains(DictName)) return (DBDictionary)tr.GetObject(nod.GetAt(DictName), create ? OpenMode.ForWrite : OpenMode.ForRead);
        if (!create) return null;
        nod.UpgradeOpen();
        var d = new DBDictionary();
        nod.SetAt(DictName, d);
        tr.AddNewlyCreatedDBObject(d, true);
        return d;
    }

    private static string ReadText(Transaction tr, DBDictionary d, string key)
    {
        if (!d.Contains(key)) return "";
        if (tr.GetObject(d.GetAt(key), OpenMode.ForRead) is not Xrecord x || x.Data == null) return "";
        var sb = new System.Text.StringBuilder();
        foreach (TypedValue tv in x.Data) if (tv.TypeCode == (int)DxfCode.Text && tv.Value is string s) sb.Append(s);
        return sb.ToString();
    }

    private static void WriteText(Transaction tr, DBDictionary d, string key, string text)
    {
        // ★[1204 잰 값 — DHPIPEBENCH] ResultBuffer.Add 는 붙일 때마다 목록 끝까지 걸어가 조각 수의 제곱으로 느려진다
        //   (관 19,800 = 글 688만 자 · 27,537조각: 하나씩 붙이기 2,011 ms · 배열로 한 번에 16 ms). 내용 · 조각 크기는 그대로.
        int n = (text.Length + Chunk - 1) / Chunk;
        var vals = new TypedValue[n];
        for (int k = 0; k < n; k++) vals[k] = new TypedValue((int)DxfCode.Text, text.Substring(k * Chunk, Math.Min(Chunk, text.Length - k * Chunk)));
        using var rb = n == 0 ? new ResultBuffer() : new ResultBuffer(vals);
        if (d.Contains(key))
        {
            var x = (Xrecord)tr.GetObject(d.GetAt(key), OpenMode.ForWrite);
            x.Data = rb;
        }
        else
        {
            var x = new Xrecord { Data = rb };
            d.SetAt(key, x);
            tr.AddNewlyCreatedDBObject(x, true);
        }
    }

    /// <summary>도면의 모든 노선(선형이 지워진 것은 뺀다).</summary>
    internal static List<RouteData> All(Database db) => All(db, false);
    private static readonly HashSet<string> Unreadable = new();

    /// <param name="withErased">선형이 지워진 노선의 자료도 넣는다(남은 평면 표시를 정리할 때).</param>
    internal static List<RouteData> All(Database db, bool withErased)
    {
        var res = new List<RouteData>();
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, false);
        if (d != null)
        {
            foreach (DBDictionaryEntry e in d)
            {
                if (!e.Key.StartsWith(RoutePrefix, StringComparison.Ordinal)) continue;
                string text = ReadText(tr, d, e.Key);
                var r = PipeJson.Load<RouteData>(text, out string? why);
                // ★[중간 점검 1209] 못 읽는 노선(판이 바뀜 · 깨짐)은 말없이 목록에서 빠졌다 → 기록에 남긴다(자료는 도면에 그대로 — 지우지 않음)
                if (r == null) { if (text.Length > 0 && Unreadable.Add(db.Filename + "|" + e.Key)) PipeLog.Line($"[노선] 자료를 못 읽음 — {e.Key}({text.Length:N0}자 · {why}) · 목록에서 뺌(도면의 자료는 그대로)"); continue; }
                if (!withErased && CivilUtil.FromHandle(db, r.AlignHandle).IsNull) continue;
                res.Add(r);
            }
        }
        tr.Commit();
        return res;
    }

    internal static RouteData? Load(Database db, string alignHandle)
    {
        if (string.IsNullOrEmpty(alignHandle)) return null;
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, false);
        RouteData? r = d == null ? null : PipeJson.Load<RouteData>(ReadText(tr, d, RoutePrefix + alignHandle));
        tr.Commit();
        return r;
    }

    /// <summary>저장(문서 잠금은 부르는 쪽이).</summary>
    /// <summary>노선 값만 저장한다(«지금 노선»은 안 바꾼다 — 평면 표시가 라벨 자리를 적어 둘 때).</summary>
    internal static void SaveKeep(Transaction tr, Database db, RouteData r)
    {
        if (string.IsNullOrEmpty(r.AlignHandle)) return;
        var d = OpenDict(db, tr, true)!;
        WriteText(tr, d, RoutePrefix + r.AlignHandle, PipeJson.Save(r));
    }

    internal static void Save(Database db, RouteData r)
    {
        if (string.IsNullOrEmpty(r.AlignHandle)) throw new InvalidOperationException("노선 손잡이 없음");
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, true)!;
        WriteText(tr, d, RoutePrefix + r.AlignHandle, PipeJson.Save(r));
        WriteText(tr, d, CurrentKey, r.AlignHandle);
        tr.Commit();
    }

    internal static void Delete(Database db, string alignHandle)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, true)!;
        string key = RoutePrefix + alignHandle;
        if (d.Contains(key)) tr.GetObject(d.GetAt(key), OpenMode.ForWrite).Erase();
        tr.Commit();
    }

    /// <summary>도면 안에 두는 글 값(노선과 무관한 것 — 예: 마지막에 고른 원지반). 레지스트리에 두면 다른 도면과 섞인다.</summary>
    internal static string GetText(Database db, string key)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, false);
        string v = d == null ? "" : ReadText(tr, d, "T_" + key);
        tr.Commit();
        return v;
    }

    internal static void SetText(Database db, string key, string value)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, true)!;
        WriteText(tr, d, "T_" + key, value);
        tr.Commit();
        TextVer++;
    }

    /// <summary>
    /// ★[검토 1206 2차 N2] 글 값의 판 번호 — 적을 때마다(어느 도면 · 어느 칸이든) 하나씩 오른다. 글을 다시 읽어 견주지 않고 «그 뒤 적은 것이 있나»만 볼 때
    /// (연동의 닿음 찾기가 저장된 관 자료 격자를 다시 만들지). 되돌리기(U)로 돌아간 글은 안 올리므로 그쪽은 부르는 쪽이 따로 본다.
    /// </summary>
    internal static long TextVer { get; private set; }

    internal static void SetCurrent(Database db, string alignHandle)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var d = OpenDict(db, tr, true)!;
        WriteText(tr, d, CurrentKey, alignHandle);
        tr.Commit();
    }

    /// <summary>지금 노선: 마지막으로 다룬 것 → 없으면 하나뿐인 것 → 없으면 null.</summary>
    internal static RouteData? Current(Database db)
    {
        var all = All(db);
        if (all.Count == 0) return null;
        string cur = "";
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var d = OpenDict(db, tr, false);
            if (d != null) cur = ReadText(tr, d, CurrentKey);
            tr.Commit();
        }
        // ★[중간 점검 1209] 설명대로 «하나뿐인 것»만 — 전에는 지금 노선이 지워졌으면 아무 노선(사전의 마지막)으로 바꿔 [도면화 지우기] 같은 명령이 다른 노선에 돌았다
        return all.FirstOrDefault(r => r.AlignHandle == cur) ?? (all.Count == 1 ? all[0] : null);
    }
}
