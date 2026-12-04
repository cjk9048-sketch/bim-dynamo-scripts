using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «모든 뷰 창엔 위성지도를 베이스로 깔아 줘»] 창 안의 뷰(관망해석 작성기 · 노선 가져오기)에 까는 위성지도.
/// 도면에 깔려 있는 위성지도(레이어 DH-배경지도의 그림 — [위성지도 켜기])의 파일을 읽어 그 자리(도면 좌표)에 그린다.
/// 도면에 위성지도가 없으면 빈 목록(뷰는 예전처럼 어두운 바탕).
/// </summary>
internal static class SatBase
{
    internal sealed record Tile(ImageSource Image, double X0, double Y0, double X1, double Y1);
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static List<Tile> Load(Database db)
    {
        var res = new List<Tile>();
        try
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var seen = new HashSet<ObjectId>();
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass.DxfName != "IMAGE") continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not RasterImage ri || !string.Equals(ri.Layer, BasemapClip.Layer, StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(ri.ImageDefId)) continue;      // 오려 내려고 겹쳐 둔 같은 그림은 한 번만
                var def = (RasterImageDef)tr.GetObject(ri.ImageDefId, OpenMode.ForRead);
                string path = def.ActiveFileName;
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) path = def.SourceFileName;
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) continue;
                if (!Cache.TryGetValue(path, out var img))
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(path);
                        bmp.DecodePixelWidth = 2400;          // 뷰에 깔 만큼만(메모리)
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        Cache[path] = img = bmp;
                    }
                    catch (System.Exception ex) { PipeLog.Line("[뷰 위성지도] 그림 못 읽음 — " + ex.Message); continue; }
                }
                var o = ri.Orientation;
                res.Add(new Tile(img, o.Origin.X, o.Origin.Y, o.Origin.X + o.Xaxis.X, o.Origin.Y + o.Yaxis.Y));
            }
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[뷰 위성지도] " + ex.Message); }
        return res;
    }
}
