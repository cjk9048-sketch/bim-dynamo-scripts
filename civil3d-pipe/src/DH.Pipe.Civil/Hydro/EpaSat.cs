using System.IO;
using System.Net.Http;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1210 «CIVIL3D 에서 위성지도 켜기 끄기도 관망 범위로만 받아와서 해상도가 떨어지는데 이것도 실시간 연동되어야 해» ·
///   «부지정지 위성지도 기능과는 별개니까 얽혀서 만들지 말고 이거용으로 새로 짜서 넣어»]
/// 캐드 화면(모형)의 위성지도 — 화면을 따라 받는다: 확대 · 옮김이 멈추면 «지금 보이는 범위»에 맞는 단계의 조각을 받아 깐다(웹 지도처럼).
///   · 조각 = 도면의 그림 객체(레이어 «DHP-수리검토-위성지도» · 맨 아래로) — 되돌리기 기록에 안 남기고 바꾼다. 받은 조각은 PC 에 쌓아 두고 다시 쓴다.
///   · 끄면 모두 지운다. 부지정지의 위성지도 기능(DHMAP)은 쓰지 않는다.
/// </summary>
internal static class EpaSat
{
    internal const string Layer = "DHP-수리검토-위성지도";
    private const string Prefix = "DHSAT_";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static Document? _doc;
    private static int _epsg;
    private static bool _hooked, _busy;
    private static (double X, double Y, double W, double H) _seen, _done;
    private static DateTime _seenAt;
    private static List<Piece>? _ready;
    private static string _note = "";
    private static int _gen;                 // 켜고 끌 때마다 — 옛 받기 작업의 답을 버린다
    private static object? _frameWas;        // 켜기 전의 «그림 틀»(IMAGEFRAME) — 끌 때 되돌림
    private static bool _closeHooked;

    private sealed record Piece(string Name, string Path, double X0, double Y0, double X1, double Y1);

    internal static bool IsOn(Document doc) => _doc != null && ReferenceEquals(_doc, doc);

    /// <summary>켠다 — 돌려줌 = 알림(빈 글 = 됨).</summary>
    internal static string On(Document doc)
    {
        if (HydroOps.MapKey().Length == 0) return "지도 열쇠 없음";
        int epsg = HydroOps.DrawingEpsg(doc.Database);
        if (epsg == 0) { try { epsg = HydroOps.EpsgFor(doc.Database, HydroOps.Load(doc.Database, saveSynced: false), out _); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        if (epsg == 0) return "좌표계 없음 → 좌표계부터";
        _doc = doc; _epsg = epsg; _done = default; _seen = default; _ready = null; _busy = false; _gen++;
        if (!_hooked) { AcApp.Idle += OnIdle; _hooked = true; }
        // [독립 검토 1210 높음] 도면이 닫히면 그 문서를 놓는다(닫힌 문서를 잠그면 캐드가 죽는다)
        if (!_closeHooked)
        {
            _closeHooked = true;
            AcApp.DocumentManager.DocumentToBeDestroyed += (_, e) =>
            {
                if (!ReferenceEquals(e.Document, _doc)) return;
                _doc = null; _ready = null; _gen++; _frameWas = null;
                if (_hooked) { AcApp.Idle -= OnIdle; _hooked = false; }
            };
        }
        PipeLog.Line($"[위성지도] 화면 따라 받기 켬 · EPSG {epsg}");
        return "";
    }

    /// <summary>끈다 — 깔린 조각을 지운다.</summary>
    internal static void Off(Document? doc = null)
    {
        var d = doc ?? _doc;
        if (doc == null || ReferenceEquals(doc, _doc)) { _doc = null; _ready = null; _gen++; }
        if (_hooked && _doc == null) { AcApp.Idle -= OnIdle; _hooked = false; }
        if (d == null) return;
        try { using (d.LockDocument()) Put(d, new List<Piece>()); d.Editor.UpdateScreen(); }
        catch (System.Exception ex) { PipeLog.Line("[위성지도] 지우기 — " + ex.Message); }
        try { if (_frameWas != null) { AcApp.SetSystemVariable("IMAGEFRAME", _frameWas); _frameWas = null; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static void OnIdle(object? s, EventArgs e)
    {
        var doc = _doc;
        if (doc == null) return;
        try
        {
            if (!ReferenceEquals(AcApp.DocumentManager.MdiActiveDocument, doc) || !doc.Editor.IsQuiescent) return;
            // ① 받은 것이 있으면 깐다
            if (_ready is { } got)
            {
                _ready = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (doc.LockDocument()) Put(doc, got);
                doc.Editor.UpdateScreen();
                if (sw.ElapsedMilliseconds > 300) PipeLog.Line($"[위성지도] 깔기 {sw.ElapsedMilliseconds} ms · {got.Count}장 · {_note}");
                return;
            }
            if (_busy) return;
            // ② 화면이 멈췄는가
            if (Convert.ToInt32(AcApp.GetSystemVariable("TILEMODE")) != 1) return;
            using var v = doc.Editor.GetCurrentView();
            var c = v.Target + new Vector3d(v.CenterPoint.X, v.CenterPoint.Y, 0);
            var now = (c.X, c.Y, v.Width, v.Height);
            if (now != _seen) { _seen = now; _seenAt = DateTime.UtcNow; return; }
            if ((DateTime.UtcNow - _seenAt).TotalMilliseconds < 350 || now == _done) return;
            // 깐 범위 안이고 확대 배율이 비슷하면(1.6배 안) 그대로
            if (_done.W > 0 && Math.Abs(now.X - _done.X) < _done.W * 0.12 && Math.Abs(now.Y - _done.Y) < _done.H * 0.12 && now.Width < _done.W * 1.3 && now.Width > _done.W / 1.6) return;
            _done = now; _busy = true;
            double x0 = c.X - v.Width * 0.62, x1 = c.X + v.Width * 0.62, y0 = c.Y - v.Height * 0.62, y1 = c.Y + v.Height * 0.62;
            int epsg = _epsg, gen = _gen; string key = HydroOps.MapKey();
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var (list, note) = Fetch(x0, y0, x1, y1, epsg, key);
                    if (gen != _gen) return;      // 그사이 끄거나 다시 켬
                    _note = note;
                    if (list != null) _ready = list; else PipeLog.Line("[위성지도] " + note);
                }
                catch (System.Exception ex) { PipeLog.Line("[위성지도] 받기 — " + ex.Message); }
                finally { if (gen == _gen) _busy = false; }
            });
        }
        catch (System.Exception ex) { PipeLog.Line("[위성지도] " + ex.Message); }
    }

    /// <summary>그 범위의 조각을 받아(쌓아 둔 것은 다시 씀) 파일로 — 60장까지(넓으면 낮은 단계). 다른 스레드.</summary>
    private static (List<Piece>? List, string Note) Fetch(double x0, double y0, double x1, double y1, int epsg, string key)
    {
        var (ll, note) = GlServer.Transform(new[] { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) }, epsg, 4326);
        if (ll == null) return (null, note);
        double lon0 = ll.Min(q => q.X), lon1 = ll.Max(q => q.X), lat0 = ll.Min(q => q.Y), lat1 = ll.Max(q => q.Y);
        if (lon0 < 120 || lon1 > 135 || lat0 < 30 || lat1 > 42) return (null, "우리나라 밖 — 좌표계 확인");
        static int Tx(double lon, int z) => (int)Math.Floor((lon + 180) / 360 * (1 << z));
        static int Ty(double lat, int z) => (int)Math.Floor((1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2 * (1 << z));
        static double Lon(int x, int z) => x / (double)(1 << z) * 360 - 180;
        static double Lat(int y, int z) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / (double)(1 << z)))) * 180 / Math.PI;
        int zoom = 19, tx0 = 0, tx1 = 0, ty0 = 0, ty1 = 0;
        for (; zoom >= 7; zoom--)
        {
            tx0 = Tx(lon0, zoom); tx1 = Tx(lon1, zoom); ty0 = Ty(lat1, zoom); ty1 = Ty(lat0, zoom);
            if ((tx1 - tx0 + 1) * (ty1 - ty0 + 1) <= 60) break;
        }
        if (zoom < 7) return (new List<Piece>(), "범위가 너무 넓음");
        var list = new List<(int X, int Y)>();
        for (int x = tx0; x <= tx1; x++) for (int y = ty0; y <= ty1; y++) list.Add((x, y));
        var corners = new List<P2>();
        foreach (var (x, y) in list)
        {
            corners.Add(new P2(Lon(x, zoom), Lat(y, zoom))); corners.Add(new P2(Lon(x + 1, zoom), Lat(y, zoom)));
            corners.Add(new P2(Lon(x + 1, zoom), Lat(y + 1, zoom))); corners.Add(new P2(Lon(x, zoom), Lat(y + 1, zoom)));
        }
        var (xy, note2) = GlServer.Transform(corners, 4326, epsg);
        if (xy == null) return (null, note2);
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "위성지도");
        Directory.CreateDirectory(dir);
        var ok = new bool[list.Count];
        int z0 = zoom;
        System.Threading.Tasks.Parallel.For(0, list.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            string path = Path.Combine(dir, $"{z0}_{list[k].X}_{list[k].Y}.jpg");
            if (File.Exists(path) && new FileInfo(path).Length > 500) { ok[k] = true; return; }
            for (int tryNo = 0; tryNo < 3 && !ok[k]; tryNo++)
            {
                try
                {
                    if (tryNo > 0) System.Threading.Thread.Sleep(200 * tryNo);
                    string url = $"https://api.vworld.kr/req/wmts/1.0.0/{Uri.EscapeDataString(key)}/Satellite/{z0}/{list[k].Y}/{list[k].X}.jpeg";
                    byte[] bytes = Http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                    if (bytes.Length < 500 || bytes[0] != 0xFF || bytes[1] != 0xD8) continue;      // 그림이 아님(오류 글)
                    string tmp = path + "." + Environment.CurrentManagedThreadId + ".tmp";
                    File.WriteAllBytes(tmp, bytes);
                    try { File.Move(tmp, path, true); } catch { try { File.Delete(tmp); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
                    ok[k] = File.Exists(path);
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        });
        var res = new List<Piece>();
        for (int k = 0; k < list.Count; k++)
        {
            if (!ok[k]) continue;
            var c = xy.Skip(k * 4).Take(4).ToList();
            res.Add(new Piece($"{Prefix}{z0}_{list[k].X}_{list[k].Y}", Path.Combine(dir, $"{z0}_{list[k].X}_{list[k].Y}.jpg"), c.Min(q => q.X), c.Min(q => q.Y), c.Max(q => q.X), c.Max(q => q.Y)));
        }
        if (res.Count == 0) return (null, $"단계 {zoom} — 한 장도 못 받음(깔린 것은 그대로 둠)");      // [독립 검토 1210] 못 받았다고 깔린 지도를 지우지 않는다
        return (res, $"단계 {zoom} · {res.Count}/{list.Count}장");
    }

    /// <summary>도면의 조각을 이 목록으로 맞춘다(있는 것은 두고 · 없는 것은 만들고 · 남는 것은 지움) — 되돌리기 기록 없이 · 맨 아래로.</summary>
    private static void Put(Document doc, List<Piece> want)
    {
        var db = doc.Database;
        bool was = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try { db.DisableUndoRecording(true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            ObjectId lay;
            if (lt.Has(Layer)) lay = lt[Layer];
            else
            {
                if (want.Count == 0) { tr.Commit(); return; }
                lt.UpgradeOpen();
                var lr = new LayerTableRecord { Name = Layer, IsPlottable = false };
                lay = lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true);
            }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            ObjectId dictId = RasterImageDef.GetImageDictionary(db);
            if (dictId.IsNull) { if (want.Count == 0) { tr.Commit(); return; } dictId = RasterImageDef.CreateImageDictionary(db); }
            var dict = (DBDictionary)tr.GetObject(dictId, OpenMode.ForRead);
            var need = want.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
            var defName = new Dictionary<ObjectId, string>();
            foreach (DBDictionaryEntry en in dict) if (en.Key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) defName[en.Value] = en.Key;
            // 있는 그림
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var imgClass = Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(RasterImage));
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass != imgClass || tr.GetObject(id, OpenMode.ForRead) is not RasterImage im || im.LayerId != lay) continue;
                if (defName.TryGetValue(im.ImageDefId, out var nm) && need.ContainsKey(nm) && have.Add(nm)) continue;
                if (tr.GetObject(id, OpenMode.ForWrite, false, true) is RasterImage dead) dead.Erase();      // 잠긴 레이어여도
            }
            // 안 쓰는 정의
            if (defName.Values.Any(n => !need.ContainsKey(n)))
            {
                dict.UpgradeOpen();
                foreach (var (id, nm) in defName)
                    if (!need.ContainsKey(nm)) { dict.Remove(nm); var o = tr.GetObject(id, OpenMode.ForWrite); o.Erase(); }
            }
            // 새 그림
            var made = new ObjectIdCollection();
            if (want.Any(p => !have.Contains(p.Name)))
            {
                if (!dict.IsWriteEnabled) dict.UpgradeOpen();
                ms.UpgradeOpen();
                RasterImage.EnableReactors(true);
                foreach (var p in want)
                {
                    if (have.Contains(p.Name)) continue;
                    try
                    {
                        ObjectId defId;
                        RasterImageDef def;
                        if (dict.Contains(p.Name)) { defId = dict.GetAt(p.Name); def = (RasterImageDef)tr.GetObject(defId, OpenMode.ForWrite); }
                        else
                        {
                            def = new RasterImageDef { SourceFileName = p.Path };
                            def.Load();
                            defId = dict.SetAt(p.Name, def);
                            tr.AddNewlyCreatedDBObject(def, true);
                        }
                        var im = new RasterImage { ImageDefId = defId, LayerId = lay, ShowImage = true };
                        im.Orientation = new CoordinateSystem3d(new Point3d(p.X0, p.Y0, 0), new Vector3d(p.X1 - p.X0, 0, 0), new Vector3d(0, p.Y1 - p.Y0, 0));
                        made.Add(ms.AppendEntity(im));
                        tr.AddNewlyCreatedDBObject(im, true);
                        im.AssociateRasterDef(def);
                    }
                    catch (System.Exception ex) { PipeLog.Line($"[위성지도] 조각 {p.Name} — {ex.Message}"); }
                }
            }
            if (made.Count > 0)
            {
                var dot = (DrawOrderTable)tr.GetObject(ms.DrawOrderTableId, OpenMode.ForWrite);
                dot.MoveToBottom(made);
            }
            tr.Commit();
        }
        finally
        {
            try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            EpaDockLink.Cutting = was;
        }
        try
        {
            if (want.Count > 0 && Convert.ToInt32(AcApp.GetSystemVariable("IMAGEFRAME")) != 0)
            {
                _frameWas ??= AcApp.GetSystemVariable("IMAGEFRAME");      // 끌 때 되돌린다
                AcApp.SetSystemVariable("IMAGEFRAME", 0);
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }
}
