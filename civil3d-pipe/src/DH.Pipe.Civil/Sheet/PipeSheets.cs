using System.Globalization;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using static DH.Grading.Core.SheetBookRules;

namespace DH.Pipe.Civil;

/// <summary>도면화 창에서 받는 값 — 도면 안에 둔다(도면마다 공사명 · 번호가 다르다).</summary>
internal sealed class SheetInput
{
    /// <summary>공사명(표제란).</summary>
    public string Project { get; set; } = "";
    /// <summary>도면명 앞말(예 «○○ 송수관로») — 뒤에 «평면 및 종단면도» · «횡단면도»가 붙는다. 비면 노선 이름.</summary>
    public string Prefix { get; set; } = "";
    /// <summary>도면번호 앞말(예 «C-»).</summary>
    public string NoPrefix { get; set; } = "C-";
    public int NoStart { get; set; } = 1;
    /// <summary>날짜 — 비면 오늘.</summary>
    public string Date { get; set; } = "";
    /// <summary>평면 및 종단면도(한 장에 위 평면 · 아래 종단).</summary>
    public bool PlanProf { get; set; } = true;
    public bool Xsec { get; set; } = true;
    /// <summary>종평면도의 평면에 위성사진 · 배경 영상을 보인다(배치탭 «평면 꾸미기» 창).</summary>
    public bool ShowImage { get; set; } = true;
    /// <summary>종평면도의 평면에 측점 · 평면 라벨을 보인다.</summary>
    public bool ShowMarks { get; set; } = true;

    internal const string Key = "SHEET";
    internal static SheetInput Load(Database db) => PipeJson.Load<SheetInput>(PipeStore.GetText(db, Key)) ?? new SheetInput();
    internal void Save(Database db) => PipeStore.SetText(db, Key, PipeJson.Save(this));
}

/// <summary>
/// 도면화 — 배치탭에 납품 도면 꼴로(부지정지 도면화와 같은 방식): 종류(평면 및 종단면도 · 횡단면도)마다 탭 하나 · 장은 왼쪽 → 오른쪽으로 맞붙임 ·
/// 장마다 도곽 블록 + 뷰포트 + 표제란 글 + 위 제목 · 장마다 페이지 설정 둘(A1 1:1 · A3 맞춤).
/// «평면 및 종단면도»(JACK 1128): 한 장에 위 = 평면 · 아래 = 종단. 아래는 모형 공간에 그려 둔 종단 장(측점 구간마다 한 장)을 그대로 보고,
/// 위는 그 장의 측점 구간을 매치라인으로 끊어 조각마다 곧게 돌린 «직선화 평면»이다 — 조각의 폭을 아래 종단의 그 측점 구간에 맞춰
/// (굽은 만큼 조금 키워) 평면의 측점이 종단의 측점 바로 위에 온다. 매치라인에는 측점(과 이어지는 도면번호)을 적는다(<see cref="PlanStrip"/>).
/// 횡단은 모형 공간에 그려 둔 장을 그대로 본다(모형 장의 그림 자리 = 뷰포트가 보는 자리 — <see cref="SheetGeom"/>).
/// 도곽은 부지정지와 같은 보관함(이 PC 에 저장한 도곽 → 기본 K-water → 코드로 그리는 단순 도곽)을 쓴다.
/// </summary>
internal static class PipeSheets
{
    /// <summary>탭의 종류. 옛 평면도 · 종단면도(v0.2.0 — 따로 된 탭)는 알아보기만 한다: «평면 및 종단면도»를 만들면 갈음해 지운다.</summary>
    internal enum Kind { PlanProf, Xsec, OldPlan, OldProf }

    /// <summary>우리 탭 · 페이지 설정의 표식(부지정지의 «DH_SHEETBOOK» 과 다른 이름 — 서로의 탭을 지우지 않게).</summary>
    internal const string TabTag = "DH_PIPESHEET";
    internal const string LayFrame = "도면화-도곽", LayTitle = "도면화-표제", LayVp = "도면화-뷰포트";
    internal const string MediaA1 = "ISO_full_bleed_A1_(841.00_x_594.00_MM)", MediaA3 = "ISO_full_bleed_A3_(420.00_x_297.00_MM)";
    internal const string Device = "DWG To PDF.pc3";
    internal const string NorthBlock = "DH_방위표";

    internal static string Code(Kind k) => k switch { Kind.PlanProf => "PP", Kind.OldPlan => "PLAN", Kind.OldProf => "PROF", _ => "XSEC" };
    internal static Kind? FromCode(string? c) => c switch { "PP" => Kind.PlanProf, "PLAN" => Kind.OldPlan, "PROF" => Kind.OldProf, "XSEC" => Kind.Xsec, _ => null };
    internal static string KindName(Kind k) => k switch { Kind.PlanProf => "평면 및 종단면도", Kind.OldPlan => "평면도", Kind.OldProf => "종단면도", _ => "횡단면도" };

    internal sealed class Result
    {
        public bool Ok;
        public string Line = "";
        public int Tabs, Sheets;
        /// <summary>직선화 평면: 조각(뷰포트) 수 · 매치라인 수 · 폭 맞춤으로 가장 크게 키운 비율 · 조각 안에 남은 가장 큰 측점 어긋남(종이 mm).</summary>
        public int PlanPieces, MatchLines, BoreNames;
        /// <summary>비스듬히 잘라 다각형이 된 평면 조각(뷰포트) 수.</summary>
        public int Mitres;
        public double MaxStretch, MaxErrMm;
        /// <summary>시험이 되짚어 보는 값: 뷰포트를 만든 조각들(장 번호와 함께) · 종단 장 묶음 · 종단 첫 장의 왼쪽 아래.</summary>
        public List<(int Sheet, StripPiece Piece)> Pieces = new();
        public SheetSet? Set;
        public double AnchorX, AnchorY;
        public List<string> Warns = new();
        public StringBuilder Log = new();
        public List<string> TabNames = new();
    }

    /// <summary>모형 공간의 장 하나(왼쪽 아래 · 축척 분모).</summary>
    internal readonly record struct ModelSheet(double X0, double Y0, double Scale);

    private sealed class Tab
    {
        public ObjectId Id; public string Name = ""; public Kind Kind; public string Route = ""; public bool Temp; public int Order;
    }

    // ================================================================ 표식(확장 사전의 Xrecord)
    private static string[] ReadXr(Transaction tr, DBObject o, string key)
    {
        try
        {
            if (o.ExtensionDictionary.IsNull) return Array.Empty<string>();
            var xd = (DBDictionary)tr.GetObject(o.ExtensionDictionary, OpenMode.ForRead);
            if (!xd.Contains(key)) return Array.Empty<string>();
            var xr = (Xrecord)tr.GetObject(xd.GetAt(key), OpenMode.ForRead);
            return xr.Data?.AsArray().Select(v => v.Value?.ToString() ?? "").ToArray() ?? Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    private static void WriteXr(Transaction tr, DBObject o, string key, params string[] vals)
    {
        if (o.ExtensionDictionary.IsNull) o.CreateExtensionDictionary();
        var xd = (DBDictionary)tr.GetObject(o.ExtensionDictionary, OpenMode.ForWrite);
        var data = new ResultBuffer(vals.Select(v => new TypedValue((int)DxfCode.Text, v ?? "")).ToArray());
        if (xd.Contains(key)) ((Xrecord)tr.GetObject(xd.GetAt(key), OpenMode.ForWrite)).Data = data;
        else { var xr = new Xrecord { Data = data }; xd.SetAt(key, xr); tr.AddNewlyCreatedDBObject(xr, true); }
    }

    /// <summary>우리 탭들(배치의 표식으로 알아본다 — 이름이 아니라). 표식 = 종류 · 노선 손잡이 · 판 · 임시(1/0) · 만든 때.</summary>
    /// <summary>그 이름의 배치탭이 우리 «평면 및 종단면도» 탭이면 그 노선의 선형 손잡이 · 아니면 빈 글.</summary>
    internal static string PlanProfRouteOf(Database db, string tabName)
        => OurTabs(db).FirstOrDefault(t => t.Kind == Kind.PlanProf && !t.Temp && string.Equals(t.Name, tabName, StringComparison.OrdinalIgnoreCase))?.Route ?? "";

    /// <summary>
    /// ★[JACK 1130 «위성사진을 배치탭의 종평면도에서 보이게 할지 말지»] 그 노선의 종평면도 탭들에서 평면 뷰포트(돌려 놓은 뷰포트)의 레이어를 얼리고 녹인다 —
    /// 위성사진 · 배경 영상(모형의 영상 객체가 놓인 레이어) · 측점 · 평면 라벨(그 노선의 평면 표시 레이어). 탭을 다시 만들지 않는다.
    /// 돌려줌 = 손댄 평면 뷰포트 수.
    /// </summary>
    internal static int ApplyDeco(Database db, RouteData route, SheetInput inp, System.Text.StringBuilder? log = null)
    {
        int n = 0;
        using var tr = db.TransactionManager.StartTransaction();
        var img = new HashSet<ObjectId>();
        foreach (ObjectId id in (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead))
        {
            string dxf = id.ObjectClass.DxfName ?? "";
            if (dxf == "IMAGE" || dxf.Contains("RASTER", StringComparison.OrdinalIgnoreCase) || dxf == "GEOMAPIMAGE")
                try { img.Add(((Entity)tr.GetObject(id, OpenMode.ForRead)).LayerId); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        var marks = new HashSet<ObjectId>();
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        string markName = PipeLayers.MarkOf(route);
        if (lt.Has(markName)) marks.Add(lt[markName]);
        img.Remove(db.Clayer); marks.Remove(db.Clayer);
        foreach (var t in OurTabs(db).Where(t => t.Kind == Kind.PlanProf && !t.Temp && t.Route == route.AlignHandle))
        {
            var lo = (Layout)tr.GetObject(t.Id, OpenMode.ForRead);
            foreach (ObjectId id in (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead))
            {
                if (id.ObjectClass.DxfName != "VIEWPORT") continue;
                var vp = (Viewport)tr.GetObject(id, OpenMode.ForRead);
                if (vp.Number == 1 || (Math.Abs(vp.ViewTarget.X) + Math.Abs(vp.ViewTarget.Y) < 1e-9 && Math.Abs(vp.TwistAngle) < 1e-12)) continue;      // 종이 뷰포트 · 종단(모형 장) 뷰포트
                vp.UpgradeOpen();
                void Set(HashSet<ObjectId> ids, bool show)
                {
                    if (ids.Count == 0) return;
                    var c = new ObjectIdCollection(ids.ToArray());
                    try { vp.ThawLayersInViewport(c.GetEnumerator()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (!show) try { vp.FreezeLayersInViewport(c.GetEnumerator()); } catch (System.Exception ex) { log?.AppendLine("  레이어 얼리기 — " + ex.Message); }
                }
                Set(img, inp.ShowImage);
                Set(marks, inp.ShowMarks);
                n++;
            }
        }
        tr.Commit();
        log?.AppendLine($"  평면 꾸미기: 평면 뷰포트 {n} · 영상 레이어 {img.Count}({(inp.ShowImage ? "보임" : "숨김")}) · 평면 표시 {(inp.ShowMarks ? "보임" : "숨김")}");
        return n;
    }

    private static List<Tab> OurTabs(Database db)
    {
        var l = new List<Tab>();
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var d = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            foreach (DBDictionaryEntry de in d)
            {
                var lo = (Layout)tr.GetObject(de.Value, OpenMode.ForRead);
                if (lo.ModelType) continue;
                var t = ReadXr(tr, lo, TabTag);
                if (t.Length < 4 || FromCode(t[0]) is not Kind k) continue;
                // 사용자가 탭을 복제하면 표식도 따라간다 → 표식에 적어 둔 배치 손잡이가 제 것과 다르면 우리 탭이 아니다(지우지 않는다 — 검토 보통)
                if (t.Length >= 6 && t[5].Length > 0 && t[5] != lo.Handle.ToString()) continue;
                l.Add(new Tab { Id = de.Value, Name = lo.LayoutName, Kind = k, Route = t[1], Temp = t[3] == "1", Order = lo.TabOrder });
            }
            tr.Commit();
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return l;
    }

    /// <summary>도킹 창에 보일 한 줄: 이 노선의 도면화 탭 · 장 수.</summary>
    internal static string Status(Database db, string routeHandle)
    {
        var tabs = OurTabs(db).Where(t => !t.Temp && t.Route == routeHandle).OrderBy(t => (int)t.Kind).ToList();
        return tabs.Count == 0 ? "아직 없음" : "탭 " + string.Join(" · ", tabs.Select(t => "«" + t.Name + "»"));
    }

    private static bool DeleteLayout(string name, StringBuilder log)
    {
        var lm = LayoutManager.Current;
        try
        {
            if (string.Equals(lm.CurrentLayout, name, StringComparison.OrdinalIgnoreCase)) lm.CurrentLayout = "Model";
            lm.DeleteLayout(name);
            return true;
        }
        catch (System.Exception ex) { log.AppendLine($"  배치 «{name}» 못 지움 — {ex.Message}"); return false; }
    }

    private static int EraseSetups(Database db, string routeHandle, Func<Kind, bool> which, StringBuilder log)
    {
        int n = 0;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var d = (DBDictionary)tr.GetObject(db.PlotSettingsDictionaryId, OpenMode.ForWrite);
            var kill = new List<ObjectId>();
            foreach (DBDictionaryEntry de in d)
            {
                try
                {
                    var t = ReadXr(tr, tr.GetObject(de.Value, OpenMode.ForRead), TabTag);
                    if (t.Length >= 2 && t[1] == routeHandle && FromCode(t[0]) is Kind k && which(k)) kill.Add(de.Value);
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            foreach (var id in kill)
            {
                try { d.Remove(id); tr.GetObject(id, OpenMode.ForWrite).Erase(); n++; }
                catch (System.Exception ex) { log.AppendLine("  페이지 설정 못 지움 — " + ex.Message); }
            }
            tr.Commit();
        }
        catch (System.Exception ex) { log.AppendLine("  페이지 설정 지우기 실패 — " + ex.Message); }
        return n;
    }

    /// <summary>사람이 우리 탭에 직접 그린 것 — «도면화-» 레이어 밖의 객체(배치의 전체 뷰포트 하나는 뺌).</summary>
    private static int HumanCount(Database db, Tab t)
    {
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var lo = (Layout)tr.GetObject(t.Id, OpenMode.ForRead);
            int ents = 0, vps = 0;
            foreach (ObjectId id in (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead))
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity e) continue;
                if (e.Layer.StartsWith("도면화-", StringComparison.Ordinal)) continue;
                if (e is Viewport) vps++; else ents++;
            }
            tr.Commit();
            // 배치마다 있는 전체 뷰포트 하나는 뺀다(지금 배치가 아니면 뷰포트 번호가 −1 이라 번호로는 못 가린다 — 검토 보통)
            return ents + Math.Max(0, vps - 1);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 지울 탭에 사람이 직접 그린 것이 있으면 묻는다(다시 만들거나 지우면 사라진다). 화면 없는 Civil 은 묻지 않고 계속.
    /// 돌려줌 = 계속해도 되는가.
    /// </summary>
    internal static bool ConfirmLoss(Document doc, IEnumerable<string> tabNames)
    {
        var db = doc.Database;
        var names = new HashSet<string>(tabNames, StringComparer.OrdinalIgnoreCase);
        var hit = OurTabs(db).Where(t => names.Contains(t.Name)).Select(t => (t.Name, N: HumanCount(db, t))).Where(x => x.N > 0).ToList();
        if (hit.Count == 0 || PipeLog.Headless) return true;
        try
        {
            string what = string.Join(" · ", hit.Select(h => $"«{h.Name}» {h.N}개"));
            var pko = new Autodesk.AutoCAD.EditorInput.PromptKeywordOptions($"\n탭에 직접 그린 것 있음({what}) — 다시 만들면 사라짐. 계속") { AllowNone = true };
            pko.Keywords.Add("Y", "Y", "예(Y)");
            pko.Keywords.Add("N", "N", "아니오(N)");
            pko.Keywords.Default = "N";
            var r = doc.Editor.GetKeywords(pko);
            return r.Status == Autodesk.AutoCAD.EditorInput.PromptStatus.OK && r.StringResult == "Y";
        }
        catch { return false; }
    }

    /// <summary>이 노선의 도면화 탭 이름들.</summary>
    internal static List<string> TabNames(Database db, string routeHandle)
        => OurTabs(db).Where(t => !t.Temp && t.Route == routeHandle).Select(t => t.Name).ToList();

    /// <summary>이 노선의 도면화 탭 · 페이지 설정을 지운다. 돌려줌 = 지운 탭 수.</summary>
    internal static int Erase(Database db, RouteData route, StringBuilder log)
    {
        int n = 0;
        foreach (var t in OurTabs(db).Where(t => t.Route == route.AlignHandle)) if (DeleteLayout(t.Name, log)) n++;
        int ns = EraseSetups(db, route.AlignHandle, _ => true, log);
        try { FrameLibrary.PurgeUnused(db, log); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line($"[도면화] «{route.Name}» 탭 {n} · 페이지 설정 {ns} 지움");
        return n;
    }

    // ================================================================ 모형 공간의 장 찾기
    /// <summary>
    /// 그 노선의 묶음(횡단도 · 종단도면)에서 «도곽» 레이어의 바깥 네모(가로 : 세로 = 841 : 594)를 찾는다 — 왼쪽부터 차례.
    /// 그림을 통째로 옮겨도(MOVE) 네모가 함께 가므로 자리를 다시 안 물어도 된다.
    /// </summary>
    internal static List<ModelSheet> ModelSheets(Database db, string groupName, string frameLayer)
    {
        var res = new List<ModelSheet>();
        using var tr = db.TransactionManager.StartTransaction();
        var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
        if (gd.Contains(groupName))
        {
            var grp = (Group)tr.GetObject(gd.GetAt(groupName), OpenMode.ForRead);
            foreach (ObjectId id in grp.GetAllEntityIds())
            {
                if (id.IsErased || id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not Polyline pl || !pl.Closed || pl.NumberOfVertices != 4) continue;
                if (!string.Equals(pl.Layer, frameLayer, StringComparison.OrdinalIgnoreCase)) continue;
                Extents3d e;
                try { e = pl.GeometricExtents; } catch { continue; }
                double w = e.MaxPoint.X - e.MinPoint.X, h = e.MaxPoint.Y - e.MinPoint.Y;
                if (w < 1e-6 || h < 1e-6 || Math.Abs(w / h - SheetGeom.PaperW / SheetGeom.PaperH) > 0.002) continue;   // 안쪽 테두리(796 : 554)는 뺌
                res.Add(new ModelSheet(e.MinPoint.X, e.MinPoint.Y, w * 1000.0 / SheetGeom.PaperW));
            }
        }
        tr.Commit();
        return res.OrderBy(s => s.X0).ThenByDescending(s => s.Y0).ToList();
    }

    // ================================================================ 주석 축척 · 레이어 · 방위표
    /// <summary>«1:N» 주석 축척(종이 1000 : 모형 N — 모형 m · 종이 mm). 평면의 Civil 라벨(측점 글)이 종이 크기로 나오게.</summary>
    private static AnnotationScale? EnsureAnno(Database db, double n, StringBuilder log, List<string> warns)
    {
        try
        {
            string nm = $"1:{n.ToString("0.###", CultureInfo.InvariantCulture)}";
            var occ = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            bool Good(AnnotationScale a) => Math.Abs(a.PaperUnits - 1000.0) <= 1e-6 && Math.Abs(a.DrawingUnits - n) <= 1e-6;
            var ctx = occ.GetContext(nm) as AnnotationScale;
            if (ctx != null && Good(ctx)) return ctx;
            foreach (ObjectContext o in occ) if (o is AnnotationScale a && Good(a)) return a;
            if (ctx != null)
            {
                // 다른 단위로 든 같은 이름 — 사람이 만든 축척일 수 있으니 지우지 않고 새 이름으로
                string baseNm = nm;
                nm = baseNm + "_DH";
                for (int k = 2; occ.HasContext(nm); k++)
                {
                    if (k > 99) { warns.Add($"주석 축척 1:{n:0} 이름 못 정함"); return null; }
                    nm = $"{baseNm}_DH{k}";
                }
            }
            occ.AddContext(new AnnotationScale { Name = nm, PaperUnits = 1000.0, DrawingUnits = n });
            log.AppendLine($"  주석 축척 «{nm}» 만듦");
            return occ.GetContext(nm) as AnnotationScale;
        }
        catch (System.Exception ex) { warns.Add($"주석 축척 1:{n:0} 실패 — {ex.Message}"); return null; }
    }

    private static ObjectId EnsureLayer(Database db, Transaction tr, string name, bool plot = true)
    {
        var id = CivilUtil.EnsureLayer(db, tr, name, 7);
        if (!plot) try { var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForWrite); if (l.IsPlottable) l.IsPlottable = false; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return id;
    }

    /// <summary>«DH_방위표» — 원 12 mm · 반쪽 채운 화살 · «N»(북 = 도면 +Y). 부지정지와 같은 블록(이름도 같다 — 있으면 그대로 쓴다).</summary>
    private static ObjectId EnsureNorth(Database db, Transaction tr, ObjectId textStyle)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(NorthBlock)) return bt[NorthBlock];
        bt.UpgradeOpen();
        var b = new BlockTableRecord { Name = NorthBlock, Units = UnitsValue.Undefined };
        var id = bt.Add(b); tr.AddNewlyCreatedDBObject(b, true);
        void Add(Entity e) { e.Layer = "0"; e.ColorIndex = 0; b.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
        Add(new Circle(Point3d.Origin, Vector3d.ZAxis, 6));
        Add(new Solid(new Point3d(0, 9, 0), new Point3d(-2.6, -6, 0), new Point3d(0, -3, 0)));
        var pl = new Polyline();
        pl.AddVertexAt(0, new Point2d(0, 9), 0, 0, 0); pl.AddVertexAt(1, new Point2d(2.6, -6), 0, 0, 0); pl.AddVertexAt(2, new Point2d(0, -3), 0, 0, 0);
        pl.Closed = true; Add(pl);
        var t = new DBText { TextString = "N", Height = 3.5, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid };
        t.Position = t.AlignmentPoint = new Point3d(0, 12.5, 0);
        if (!textStyle.IsNull) t.TextStyleId = textStyle;
        Add(t);
        return id;
    }

    // ================================================================ 배치 출력 설정
    /// <summary>배치 자체 출력 설정 — DWG To PDF · full bleed A1 · mm · 배치 · 1:1 · 모노 출력. 돌려줌 = 종이 원점(여백만큼 밀림 · full bleed 면 0).</summary>
    private static (double Ox, double Oy) SetupLayout(Layout lo, string? ctb, StringBuilder log, List<string> warns)
    {
        double ox = 0, oy = 0;
        string step = "시작";
        try
        {
            var psv = PlotSettingsValidator.Current;
            using var pset = new PlotSettings(lo.ModelType);
            step = "옛 설정 복사"; pset.CopyFrom(lo);
            step = "출력장치"; psv.SetPlotConfigurationName(pset, Device, null);
            step = "용지 목록"; psv.RefreshLists(pset);
            var medias = psv.GetCanonicalMediaNameList(pset).Cast<string>().ToList();
            string? media = medias.Contains(MediaA1) ? MediaA1 : medias.FirstOrDefault(m => m.Contains("A1") && m.Contains("841.00_x_594.00"));
            if (media == null) { warns.Add("A1 용지 없음 — 배치 용지 그대로"); return (0, 0); }
            if (media != MediaA1) warns.Add($"full bleed A1 없음 → «{media}»");
            // 용지 · 단위를 먼저 걸고 여백을 읽는다(부지정지 0811 ~ 0827 실측)
            step = "용지"; psv.SetCanonicalMediaName(pset, media);
            step = "단위"; psv.SetPlotPaperUnits(pset, PlotPaperUnit.Millimeters);
            step = "회전"; psv.SetPlotRotation(pset, pset.PlotPaperSize.Y > pset.PlotPaperSize.X ? PlotRotation.Degrees090 : PlotRotation.Degrees000);
            step = "종류=배치"; psv.SetPlotType(pset, Autodesk.AutoCAD.DatabaseServices.PlotType.Layout);
            step = "축척 1:1"; psv.SetUseStandardScale(pset, true); psv.SetStdScaleType(pset, StdScaleType.StdScale1To1);
            if (ctb != null) { step = "CTB"; try { psv.SetCurrentStyleSheet(pset, ctb); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            step = "투명도 출력"; try { pset.PlotTransparency = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            step = "배치에 반영"; lo.CopyFrom(pset);
            var mg = lo.PlotPaperMargins;
            ox = 0.0 - mg.MinPoint.X + 0.0; oy = 0.0 - mg.MinPoint.Y + 0.0;
            log.AppendLine($"  배치 용지 {media} · {lo.PlotPaperSize.X:0.#}×{lo.PlotPaperSize.Y:0.#} · 원점({ox:0.##},{oy:0.##})");
        }
        catch (System.Exception ex) { warns.Add($"배치 출력 설정 실패({step}) — {ex.Message}"); }
        return (ox, oy);
    }

    /// <summary>장마다 페이지 설정 둘(A1 1:1 · A3 맞춤) — 창 = 그 장.</summary>
    private static int PageSetups(Database db, string routeHandle, string label, Kind kind, int n, double ox, double oy, string? ctb, List<string> warns)
    {
        int made = 0;
        var psv = PlotSettingsValidator.Current;
        for (int i = 0; i < n; i++)
        {
            double X0 = ox + i * PaperW, Y0 = oy;
            foreach (var paper in new[] { "A1", "A3" })
            {
                string step = "시작";
                try
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    var dict = (DBDictionary)tr.GetObject(db.PlotSettingsDictionaryId, OpenMode.ForWrite);
                    string want = n > 1 ? $"DH {label} {KindName(kind)} {i + 1}-{n} {paper}" : $"DH {label} {KindName(kind)} {paper}";
                    string name = UniqueName(want, dict.Contains);
                    step = "사전에 등록";
                    var pset = new PlotSettings(false) { PlotSettingsName = name };
                    pset.AddToPlotSettingsDictionary(db);
                    tr.AddNewlyCreatedDBObject(pset, true);
                    step = "출력장치"; psv.SetPlotConfigurationName(pset, Device, null);
                    step = "용지 목록"; psv.RefreshLists(pset);
                    string media = paper == "A1" ? MediaA1 : MediaA3;
                    var medias = psv.GetCanonicalMediaNameList(pset).Cast<string>().ToList();
                    if (!medias.Contains(media)) media = medias.FirstOrDefault(m => m.Contains(paper) && m.IndexOf("_x_", StringComparison.Ordinal) > 0) ?? throw new InvalidOperationException(paper + " 용지 없음");
                    step = "용지"; psv.SetCanonicalMediaName(pset, media);
                    step = "단위"; psv.SetPlotPaperUnits(pset, PlotPaperUnit.Millimeters);
                    // 회전 → 창 → 종류 → 축척 → 가운데(돌리기를 가운데 정렬보다 앞에 — 부지정지 실측 차례)
                    step = "회전"; psv.SetPlotRotation(pset, pset.PlotPaperSize.Y > pset.PlotPaperSize.X ? PlotRotation.Degrees090 : PlotRotation.Degrees000);
                    step = "창"; psv.SetPlotWindowArea(pset, new Extents2d(X0, Y0, X0 + PaperW, Y0 + PaperH));
                    step = "종류=창"; psv.SetPlotType(pset, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                    step = "축척"; psv.SetUseStandardScale(pset, true); psv.SetStdScaleType(pset, paper == "A1" ? StdScaleType.StdScale1To1 : StdScaleType.ScaleToFit);
                    step = "가운데"; psv.SetPlotCentered(pset, true);
                    step = "투명도 출력"; try { pset.PlotTransparency = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (ctb != null) { step = "CTB"; try { psv.SetCurrentStyleSheet(pset, ctb); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
                    WriteXr(tr, pset, TabTag, Code(kind), routeHandle, (i + 1).ToString(CultureInfo.InvariantCulture), paper);
                    tr.Commit();
                    made++;
                }
                catch (System.Exception ex) { warns.Add($"페이지 설정 {KindName(kind)} {i + 1} {paper} 빠짐({step}) — {ex.Message}"); }
            }
        }
        return made;
    }

    // ================================================================ 종이 위 글
    /// <summary>위 제목 — 회색 네모 기호 + 제목 8 mm + 굵은 밑줄 + 오른쪽 아래 «S = 1:N» 4 mm(부지정지 도면화와 같은 꼴).</summary>
    private static void TopTitle(Database db, Transaction tr, BlockTableRecord ps, ObjectId layer, ObjectId textStyle, double x0, double x1, double yb, double yt, string title, string scale)
    {
        double cx = (x0 + x1) / 2, cy = (yb + yt) / 2;
        void Add(Entity e) { e.LayerId = layer; ps.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
        var t = new DBText { TextString = title, Height = 8.0, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextBase };
        t.Position = t.AlignmentPoint = new Point3d(cx + 5, cy, 0);
        if (!textStyle.IsNull) t.TextStyleId = textStyle;
        Add(t);
        double tw = title.Length * 8.0;
        try
        {
            t.AdjustAlignment(db);
            var x = t.GeometricExtents; tw = x.MaxPoint.X - x.MinPoint.X;
            double room = (x1 - x0) - 60;
            if (tw > room && room > 20) { t.WidthFactor = room / tw; t.AdjustAlignment(db); tw = room; }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        double left = cx + 5 - tw / 2, right = cx + 5 + tw / 2, uy = cy - 2.5;
        var ul = new Polyline(2); ul.AddVertexAt(0, new Point2d(left - 17, uy), 0, 0, 0); ul.AddVertexAt(1, new Point2d(right + 6, uy), 0, 0, 0); ul.ConstantWidth = 0.7;
        Add(ul);
        var sq = new Polyline(4);
        double sx = left - 15, sy = uy + 1.5;
        sq.AddVertexAt(0, new Point2d(sx, sy), 0, 0, 0); sq.AddVertexAt(1, new Point2d(sx + 6, sy), 0, 0, 0); sq.AddVertexAt(2, new Point2d(sx + 6, sy + 6), 0, 0, 0); sq.AddVertexAt(3, new Point2d(sx, sy + 6), 0, 0, 0); sq.Closed = true;
        Add(sq);
        try
        {
            var hb = new Polyline(4);
            double gx = sx + 3, gy = sy + 2.5;
            hb.AddVertexAt(0, new Point2d(gx, gy), 0, 0, 0); hb.AddVertexAt(1, new Point2d(gx + 6, gy), 0, 0, 0); hb.AddVertexAt(2, new Point2d(gx + 6, gy + 6), 0, 0, 0); hb.AddVertexAt(3, new Point2d(gx, gy + 6), 0, 0, 0); hb.Closed = true;
            Add(hb);
            var h = new Hatch { LayerId = layer };
            ps.AppendEntity(h); tr.AddNewlyCreatedDBObject(h, true);
            h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            h.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, 8);
            h.Transparency = new Autodesk.AutoCAD.Colors.Transparency((byte)(255 * 0.45));
            h.AppendLoop(HatchLoopTypes.Outermost, new ObjectIdCollection { hb.ObjectId });
            h.EvaluateHatch(true);
            hb.Erase();
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        string st = scale.StartsWith("1:", StringComparison.Ordinal) ? "S = " + scale : scale;
        var s = new DBText { TextString = st, Height = 4.0, HorizontalMode = TextHorizontalMode.TextRight, VerticalMode = TextVerticalMode.TextTop };
        s.Position = s.AlignmentPoint = new Point3d(right + 6, uy - 2.0, 0);
        if (!textStyle.IsNull) s.TextStyleId = textStyle;
        Add(s);
        try { s.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>표제란 글 — 칸 가운데 · 폭이 넘치면 줄임 · 속성 도곽이면 속성 참조.</summary>
    private static void TitleTexts(Database db, Transaction tr, BlockTableRecord ps, FrameDef def, ObjectId frameBlock, BlockReference br, ObjectId layer, ObjectId textStyle,
        double X0, double Y0, Dictionary<string, string> vals)
    {
        if (def.Attrs.Count > 0)
        {
            var btr = (BlockTableRecord)tr.GetObject(frameBlock, OpenMode.ForRead);
            if (btr.HasAttributeDefinitions)
                foreach (ObjectId id in btr)
                    if (tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition ad && !ad.Constant)
                    {
                        var ar = new AttributeReference();
                        ar.SetAttributeFromBlock(ad, br.BlockTransform);
                        if (def.Attrs.TryGetValue(ad.Tag, out string? cell) && vals.TryGetValue(cell, out string? v) && v.Length > 0) ar.TextString = v;
                        br.AttributeCollection.AppendAttribute(ar); tr.AddNewlyCreatedDBObject(ar, true);
                    }
        }
        foreach (var name in CellNames)
        {
            if (!def.Found.Contains(name) || def.Attrs.ContainsValue(name) || !def.Cells.TryGetValue(name, out var cell)) continue;
            if (!vals.TryGetValue(name, out var v) || v.Length == 0) continue;
            var r = cell.Rect;
            double cx = X0 + (r[0] + r[2]) / 2, cy = Y0 + (r[1] + r[3]) / 2;
            var tx = new DBText { TextString = v, Height = cell.H, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid, LayerId = layer };
            tx.Position = tx.AlignmentPoint = new Point3d(cx, cy, 0);
            if (!textStyle.IsNull) tx.TextStyleId = textStyle;
            ps.AppendEntity(tx); tr.AddNewlyCreatedDBObject(tx, true);
            try
            {
                tx.AdjustAlignment(db);
                var x = tx.GeometricExtents;
                double tw = x.MaxPoint.X - x.MinPoint.X;
                var (hh, wf) = FitText(tw, cell.H, r[2] - r[0], r[3] - r[1]);
                if (Math.Abs(hh - cell.H) > 1e-9 || Math.Abs(wf - 1) > 1e-9) { tx.Height = hh; tx.WidthFactor = wf; tx.AdjustAlignment(db); }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    private static string SafeName(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append("<>/\\\":;?*|,=`".IndexOf(c) >= 0 ? '_' : c);
        string t = sb.ToString().Trim();
        return t.Length == 0 ? "관로" : t;
    }

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    // ================================================================ 작성하기
    private sealed class Job
    {
        public Kind Kind;
        /// <summary>모형 공간의 장(종단 · 횡단).</summary>
        public List<ModelSheet> Sheets = new();
        public double Scale;
        /// <summary>평면 및 종단: 종단 장 묶음(측점 구간 · 측점의 가로 자리 · 평면 띠).</summary>
        public SheetSet? Set;
        /// <summary>평면 및 종단: 장마다 직선화 평면의 조각들(매치라인과 매치라인 사이).</summary>
        public List<List<StripPiece>> Pieces = new();
        public int Count => Sheets.Count;
    }

    /// <summary>노선의 선형에 Civil 측점 라벨이 붙어 있는가(v0.2.0 까지 만든 노선 — 지금은 라벨 없는 묶음으로 만든다).</summary>
    private static bool HasCivilLabels(Database db, RouteData route)
    {
        try
        {
            var id = CivilUtil.FromHandle(db, route.AlignHandle);
            if (id.IsNull) return false;
            using var tr = db.TransactionManager.StartTransaction();
            var al = (Autodesk.Civil.DatabaseServices.Alignment)tr.GetObject(id, OpenMode.ForRead);
            int n = al.GetAlignmentLabelGroupIds().Count;
            tr.Commit();
            return n > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// 종단 장을 놓을 자리(첫 장 왼쪽 아래): 이미 그려 둔 종단도면이 있으면 그 자리 · 없으면 모형에 그려진 것 전체의 오른쪽 바깥(겹치지 않게).
    /// </summary>
    internal static Point3d ProfileAnchor(Database db, string routeHandle, double hScale)
    {
        var ms = ModelSheets(db, CivilUtil.GroupName("PROF", routeHandle), Lay.Name("종단", Lay.Frame));
        if (ms.Count > 0) return new Point3d(ms[0].X0, ms[0].Y0, 0);
        double f = Math.Max(1, hScale) / 1000.0, maxX = double.MinValue, minY = double.MaxValue;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead))
            {
                try
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not Entity e) continue;
                    var x = e.GeometricExtents;
                    if (Math.Abs(x.MaxPoint.X) > 1e11 || Math.Abs(x.MinPoint.Y) > 1e11) continue;      // 끝없는 선 따위
                    if (x.MaxPoint.X > maxX) maxX = x.MaxPoint.X;
                    if (x.MinPoint.Y < minY) minY = x.MinPoint.Y;
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            tr.Commit();
        }
        if (maxX == double.MinValue) return Point3d.Origin;
        return new Point3d(Math.Ceiling((maxX + 100 * f) / 10) * 10, Math.Floor(minY / 10) * 10, 0);
    }

    /// <summary>
    /// 도면화 [작성하기]. 명령 안(문서가 지금 문서 · 잠금)에서 부른다.
    /// 차례: 묻기 → (평면 및 종단) 종단 장을 다시 그리고 평면을 끊음 · (횡단) 모형 장 찾기 → 도곽 들이기 → 종류마다 임시 탭에 짓기 →
    /// 뷰포트 켜기 → 옛 탭과 바꿔치기 → 페이지 설정 · 탭 차례. 짓다가 실패하면 임시 탭만 지우고 옛 탭은 그대로 둔다.
    /// </summary>
    internal static Result Make(Document doc, RouteData route, SheetInput inp)
    {
        var db = doc.Database;
        var R = new Result();
        var log = R.Log;
        var lm = LayoutManager.Current;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string h = route.AlignHandle;
        log.AppendLine($"■ 도면화 «{route.Name}» {PipeSettings.Version} · {DateTime.Now:HH:mm:ss}");

        // ⓪ 지난 실패의 임시 탭 쓸기
        foreach (var t in OurTabs(db).Where(t => t.Temp)) if (DeleteLayout(t.Name, log)) log.AppendLine($"  지난 임시 탭 «{t.Name}» 쓸어 냄");

        // ① 바꿀 탭에 사람이 직접 그린 것이 있으면 먼저 묻는다(모형을 건드리기 전에)
        bool Wants(Kind k) => k == Kind.Xsec ? inp.Xsec : inp.PlanProf;                  // 옛 평면도 · 종단면도 탭은 «평면 및 종단면도»가 갈음한다
        if (!ConfirmLoss(doc, OurTabs(db).Where(t => !t.Temp && t.Route == h && Wants(t.Kind)).Select(t => t.Name))) { R.Line = "취소 — 탭에 직접 그린 것이 있음(그대로 둠)"; return R; }

        // ② 무엇을 만들 수 있나
        var std = route.Std;
        var jobs = new List<Job>();
        double hs = Math.Max(1, std.ProfileHScale), vs = Math.Max(1, std.ProfileVScale);
        double routeS0 = 0, routeS1 = 0;
        if (inp.PlanProf)
        {
            // 평면과 종단의 측점 자리를 맞추려면 둘이 같은 계산에서 나와야 한다 → 모형의 종단 장을 지금 노선 · 종단으로 다시 그리고(있던 자리에),
            // 그 장 나눔(측점 구간 · 측점의 가로 자리 · 평면 띠)으로 평면을 끊는다. 평면의 측점 눈금 · 이름표도 지금 것으로 다시 그린다.
            try
            {
                // ★[JACK 1130 «그걸 기반으로 종단면도도 작성되게»] 종단은 주황 가이드 종단도(Civil 종단뷰 + 띠 표 · 라벨)를 그대로 본다
                var (msg, set, plan, at) = Ops.ProfileSheetSetFromViews(doc, route, () => ProfileAnchor(db, h, hs));
                log.AppendLine($"  종단도({at.X:0.#}, {at.Y:0.#}) — {msg}");
                foreach (string note in set.Notes) R.Warns.Add(note);
                try { Ops.DrawMarks(doc, route); } catch (System.Exception ex) { log.AppendLine("  평면 표시 실패 — " + ex.Message); }
                if (HasCivilLabels(db, route)) R.Warns.Add("선형에 Civil 측점 라벨 있음 — 평면의 측점 글과 겹침 → 선형 라벨 지우기");
                if (set.Sheets == 0) R.Warns.Add("평면 및 종단면도 — 종단 범위 없음");
                else
                {
                    var job = new Job { Kind = Kind.PlanProf, Scale = hs, Set = set };
                    R.Set = set; R.AnchorX = at.X; R.AnchorY = at.Y;
                    double band = set.PlanT - set.PlanB;
                    for (int k = 0; k < set.Sheets; k++)
                    {
                        job.Sheets.Add(new ModelSheet(at.X + set.Origins[k].X, at.Y + set.Origins[k].Y, hs));
                        job.Pieces.Add(band >= 20 ? PlanStrip.Cut(plan, set.Ranges[k].A, set.Ranges[k].B, hs, band, Ops.PlanRule()) : new List<StripPiece>());
                    }
                    routeS0 = set.Ranges[0].A; routeS1 = set.Ranges[^1].B;
                    jobs.Add(job);
                }
            }
            catch (InvalidOperationException ex) { R.Warns.Add("평면 및 종단면도 — " + ex.Message); }
        }
        if (inp.Xsec)
        {
            var ms = ModelSheets(db, CivilUtil.GroupName("XSEC", h), Lay.Name("횡단", Lay.Frame));
            if (ms.Count == 0) R.Warns.Add("횡단면도 — 모형에 없음 → [횡단도] 먼저");
            else jobs.Add(new Job { Kind = Kind.Xsec, Sheets = ms, Scale = ms[0].Scale });
        }
        if (jobs.Count == 0) { R.Line = "만들 것 없음 — " + (R.Warns.Count > 0 ? string.Join(" · ", R.Warns) : "종류를 고를 것"); return R; }

        // ③ 지금 배치가 바꿀 탭이면 모형으로
        bool hasPP = jobs.Any(j => j.Kind == Kind.PlanProf);
        bool Replaces(Kind k) => jobs.Any(j => j.Kind == k) || (hasPP && (k == Kind.OldPlan || k == Kind.OldProf));
        var old = OurTabs(db).Where(t => !t.Temp && t.Route == h && Replaces(t.Kind)).ToList();
        try { if (old.Any(t => string.Equals(t.Name, lm.CurrentLayout, StringComparison.OrdinalIgnoreCase))) lm.CurrentLayout = "Model"; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }

        // ④ 도곽 · 출력 스타일 · 주석 축척
        var frame = FrameLibrary.Resolve();
        if (frame.Warn.Length > 0) R.Warns.Add(frame.Warn);
        var def = frame.Def;
        // 모형의 장은 그림 자리 796 × 524 mm 에 맞춰 그렸다 → 도곽의 그림 자리가 그보다 작으면 장의 가장자리가 잘린다(검토 보통)
        if (def.DrawAreaSmall)
            R.Warns.Add($"도곽의 그림 자리가 작음({def.DrawArea[2] - def.DrawArea[0]:0}×{def.DrawArea[3] - def.DrawArea[1]:0} mm < 796×524) — 장의 가장자리가 잘릴 수 있음");
        string? ctb = null;
        try
        {
            var sheets = PlotSettingsValidator.Current.GetPlotStyleSheetList().Cast<string>().ToList();
            string want = db.PlotStyleMode ? "monochrome.ctb" : "monochrome.stb";
            ctb = sheets.Any(s => s.Equals(want, StringComparison.OrdinalIgnoreCase)) ? want : null;
            if (ctb == null) R.Warns.Add($"{want} 없음 — 출력 스타일 비움");
        }
        catch { R.Warns.Add("출력 스타일 목록을 못 읽음 — 비움"); }
        AnnotationScale? planAnno = hasPP ? EnsureAnno(db, hs, log, R.Warns) : null;
        BoreData bores;
        try { bores = PipeBore.Load(db); } catch { bores = new BoreData(); }

        string label = SafeName(route.Name);
        string titleBase = inp.Prefix.Trim().Length > 0 ? inp.Prefix.Trim() : route.Name;
        var vals0 = new HashSet<string> { "도면명", "도면번호", "축척", "날짜" };
        if (inp.Project.Trim().Length > 0) vals0.Add("공사명");
        var clear = def.Cells.Where(kv => kv.Value.Clear == "always" || vals0.Contains(kv.Key)).Select(kv => kv.Key).ToList();
        var temps = new List<(Job Job, string Name)>();
        bool frameNew = false;
        string building = "준비";
        var now = DateTime.Now;
        int noCounter = 0;
        try
        {
            ObjectId frameBlock = FrameLibrary.Import(db, frame, clear, log, out frameNew);
            if (frameBlock.IsNull) throw new InvalidOperationException("도곽 블록을 못 들임");
            ObjectId wire2d = ObjectId.Null, textStyle = ObjectId.Null;
            var freezeInPlan = new List<ObjectId>();
            var freezeInProf = new List<ObjectId>();
            var freezeInXsec = new List<ObjectId>();
            // 종단 · 횡단 장 자리(모형 공간의 네모들)
            List<(double X0, double Y0, double X1, double Y1)> Rects(Kind k) => jobs.Where(j => j.Kind == k).SelectMany(j => j.Sheets)
                .Select(s => (s.X0, s.Y0, s.X0 + SheetGeom.PaperW * s.Scale / 1000.0, s.Y0 + SheetGeom.PaperH * s.Scale / 1000.0)).ToList();
            var profRects = Rects(Kind.PlanProf); var xsecRects = Rects(Kind.Xsec);
            // 종단 장을 다시 그리면서 장 수가 늘면 옆의 횡단 장 위로 뻗을 수 있다 — 도면(배치탭)에는 서로 안 비치지만 모형에서 겹쳐 보인다
            if (profRects.Any(p => xsecRects.Any(x => p.X1 > x.X0 && p.X0 < x.X1 && p.Y1 > x.Y0 && p.Y0 < x.Y1)))
                R.Warns.Add("모형에서 종단 장과 횡단 장이 겹침(도면에는 따로 나옴) → 한쪽을 옮긴 뒤 다시");
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var vsd = (DBDictionary)tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead);
                if (vsd.Contains("2dWireframe")) wire2d = vsd.GetAt("2dWireframe");
                var tst = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead);
                textStyle = def.TextStyle.Length > 0 && tst.Has(def.TextStyle) ? tst[def.TextStyle] : CivilUtil.EnsureTextStyle(db, tr);
                // 뷰포트마다 얼릴 레이어.
                // 평면: 모형 공간의 횡단도 · 종단도면 장 · Civil 종단뷰 · 3D 모형(평면 옆에 그려 둔 것이 함께 보이지 않게)
                // 종단 · 횡단: 제 그림 레이어만 남기고 전부(그 자리에 있는 다른 객체 — Civil 종단뷰 · 지형 — 가 장에 비치지 않게)
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId lid in lt)
                {
                    var l = (LayerTableRecord)tr.GetObject(lid, OpenMode.ForRead);
                    bool xsecLay = l.Name.StartsWith("DHP-횡단-", StringComparison.Ordinal), profLay = l.Name.StartsWith("DHP-종단-", StringComparison.Ordinal);
                    bool view3d = l.Name == PipeLayers.View || l.Name.StartsWith(PipeLayers.Mesh, StringComparison.Ordinal);
                    // 옆 노선의 평면 표시(측점 이름 …)는 이 노선의 평면에서 숨긴다 — 선형 · 관은 그대로 보인다
                    bool otherMark = l.Name.StartsWith(PipeLayers.Mark + "-", StringComparison.Ordinal) && !string.Equals(l.Name, PipeLayers.MarkOf(route), StringComparison.OrdinalIgnoreCase);
                    // 보링공 이름 글: 조각마다 돌려 보는 평면에서는 기울거나 거꾸로 선다 → 얼리고 종이에 바로 적는다(표식은 그대로 보인다)
                    bool boreName = string.Equals(l.Name, PipeBore.NameLayer, StringComparison.OrdinalIgnoreCase);
                    bool boundLay = string.Equals(l.Name, ProfileMarks.BoundLayer, StringComparison.OrdinalIgnoreCase);
                    // 터파기 테두리는 설계 중에 보는 선 — 납품 도면(종평면도)의 평면에는 안 넣는다
                    bool trenchLay = string.Equals(l.Name, TrenchPlan.Layer, StringComparison.OrdinalIgnoreCase);
                    if (xsecLay || profLay || view3d || otherMark || boreName || boundLay || trenchLay) freezeInPlan.Add(lid);
                    // 종단 · 횡단: 서로의 그림 · Civil 종단뷰 · 3D 는 늘 얼림
                    //   종단 뷰포트: 주황 가이드는 안 찍는다 · Civil 종단(지반 · PVI 선)은 숨기고 우리가 그린 지반선 · 관 두 줄을 본다
                    bool guideLay = string.Equals(l.Name, ProfileMarks.GuideLayer, StringComparison.OrdinalIgnoreCase) || l.Name == PipeLayers.Profile;
                    if (xsecLay || view3d || guideLay) freezeInProf.Add(lid);
                    if (profLay || view3d) freezeInXsec.Add(lid);
                }
                // 그 밖에는 «그 장 자리에 걸친 객체의 레이어»만 얼린다 — 레이어 수천 개를 장마다 다 얼리면 도면이 무거워진다(검토 낮음)
                if (profRects.Count + xsecRects.Count > 0)
                {
                    var inProf = new HashSet<ObjectId>(freezeInProf); var inXsec = new HashSet<ObjectId>(freezeInXsec);
                    static bool Hit(Extents3d e, List<(double X0, double Y0, double X1, double Y1)> rs)
                    {
                        foreach (var r in rs)
                            if (e.MaxPoint.X >= r.X0 && e.MinPoint.X <= r.X1 && e.MaxPoint.Y >= r.Y0 && e.MinPoint.Y <= r.Y1) return true;
                        return false;
                    }
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        try
                        {
                            if (tr.GetObject(id, OpenMode.ForRead) is not Entity e) continue;
                            bool needP = profRects.Count > 0 && !inProf.Contains(e.LayerId), needX = xsecRects.Count > 0 && !inXsec.Contains(e.LayerId);
                            if (!needP && !needX) continue;
                            string ln = e.Layer;
                            bool ownP = ln.StartsWith("DHP-종단-", StringComparison.Ordinal), ownX = ln.StartsWith("DHP-횡단-", StringComparison.Ordinal);
                            Extents3d ext;
                            bool known = true;
                            try { ext = e.GeometricExtents; } catch { ext = default; known = false; }
                            // 범위를 못 재는 객체(무한선 · 프록시)는 장 자리를 지나갈 수 있다 → 그 레이어도 얼린다(재검토 낮음)
                            if (needP && !ownP && (!known || Hit(ext, profRects)) && inProf.Add(e.LayerId)) freezeInProf.Add(e.LayerId);
                            if (needX && !ownX && (!known || Hit(ext, xsecRects)) && inXsec.Add(e.LayerId)) freezeInXsec.Add(e.LayerId);
                        }
                        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }
                }
                tr.Commit();
            }

            // ⑤ 종류마다 임시 탭에 짓기
            foreach (var job in jobs.OrderBy(j => (int)j.Kind))
            {
                building = KindName(job.Kind);
                string temp = $"~DH관로 {Code(job.Kind)} {Guid.NewGuid().ToString("N").Substring(0, 8)}";
                ObjectId loId = lm.CreateLayout(temp);
                temps.Add((job, temp));
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var lo = (Layout)tr.GetObject(loId, OpenMode.ForWrite);
                    WriteXr(tr, lo, TabTag, Code(job.Kind), h, PipeSettings.Version, "1", now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), lo.Handle.ToString());
                    tr.Commit();
                }
                int n = job.Count, nVp = 0;
                log.AppendLine($"■ {KindName(job.Kind)} — 장 {n} · 임시 탭 «{temp}»");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var lo = (Layout)tr.GetObject(loId, OpenMode.ForWrite);
                    try { lo.Initialize(); } catch (System.Exception ex) { log.AppendLine("  Initialize — " + ex.Message); }
                    var (ox, oy) = SetupLayout(lo, ctb, log, R.Warns);
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                    // 새 배치의 종이 공간 보기가 모형의 3D 보기 방향을 물려받아 종이가 비스듬히 보이는 일이 있다(부지정지 실측) → 위에서 본 보기 · 종이 한가운데
                    foreach (ObjectId id in ps)
                        if (tr.GetObject(id, OpenMode.ForRead) is Viewport ov)
                        {
                            ov.UpgradeOpen();
                            ov.ViewDirection = Vector3d.ZAxis; ov.ViewTarget = Point3d.Origin; ov.TwistAngle = 0;
                            ov.ViewCenter = new Point2d(ox + PaperW / 2, oy + PaperH / 2);
                            ov.ViewHeight = PaperH * 1.1;
                        }
                    var layFrame = EnsureLayer(db, tr, LayFrame); var layTitle = EnsureLayer(db, tr, LayTitle); var layVp = EnsureLayer(db, tr, LayVp, plot: false);
                    ObjectId north = job.Kind == Kind.PlanProf ? EnsureNorth(db, tr, textStyle) : ObjectId.Null;
                    var da = def.DrawArea;
                    double vw = Math.Min(da[2] - da[0], SheetGeom.ContentW), vh = Math.Min(da[3] - da[1], SheetGeom.DrawT - SheetGeom.DrawB) - SheetGeom.TitleBand;
                    // 모형 장의 그림 자리 가운데(장 왼쪽 아래에서 잰 mm) — 종이에서는 도곽의 그림 자리 가운데에 맞춘다
                    double mcx = SheetGeom.DrawL + SheetGeom.ContentW / 2, mcy = SheetGeom.DrawB + SheetGeom.ContentH / 2;
                    int noBase = noCounter;
                    bool freezeWarned = false;

                    void Put(Entity e, ObjectId lay) { e.LayerId = lay; ps.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
                    Viewport NewVp(double cx, double cy, double w, double hgt)
                    {
                        var vp = new Viewport();
                        ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
                        vp.LayerId = layVp;
                        vp.CenterPoint = new Point3d(cx, cy, 0);
                        vp.Width = w; vp.Height = hgt;
                        vp.ViewDirection = Vector3d.ZAxis;
                        nVp++;
                        return vp;
                    }
                    void FinishVp(Viewport vp, double cs, List<ObjectId> freeze)
                    {
                        if (!wire2d.IsNull) try { vp.VisualStyleId = wire2d; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                        vp.CustomScale = cs;
                        vp.Locked = true;
                        if (freeze.Count > 0)
                        {
                            try { vp.FreezeLayersInViewport(freeze.GetEnumerator()); }
                            catch (System.Exception exF)
                            {
                                // 한꺼번에 못 얼리면(지금 레이어 등) 하나씩 — 못 얼린 것만 남는다
                                int bad = 0;
                                foreach (var lid in freeze) try { vp.FreezeLayersInViewport(new List<ObjectId> { lid }.GetEnumerator()); } catch { bad++; }
                                if (bad > 0 && !freezeWarned) { freezeWarned = true; R.Warns.Add($"{KindName(job.Kind)}: 뷰포트에서 못 숨긴 레이어 {bad}개 — {exF.Message}"); }
                            }
                        }
                        if (Math.Abs(vp.CustomScale - cs) > 1e-9 * Math.Max(1, cs)) throw new InvalidOperationException($"뷰포트 축척 되읽기 {vp.CustomScale} ≠ {cs}");
                    }
                    void Txt(double x, double y, double hgt, string text, double rot = 0, bool right = false)
                    {
                        var t = new DBText { TextString = text, Height = hgt, Rotation = rot };
                        if (!textStyle.IsNull) t.TextStyleId = textStyle;
                        if (right) { t.HorizontalMode = TextHorizontalMode.TextRight; t.AlignmentPoint = new Point3d(x, y, 0); }
                        else t.Position = new Point3d(x, y, 0);
                        Put(t, layTitle);
                        if (right) try { t.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }

                    for (int i = 0; i < n; i++)
                    {
                        double X0 = ox + i * PaperW, Y0 = oy;
                        // 도곽
                        double k = def.K, fox = def.Origin.Length >= 2 ? def.Origin[0] : 0, foy = def.Origin.Length >= 2 ? def.Origin[1] : 0;
                        var br = new BlockReference(new Point3d(X0 - fox * k, Y0 - foy * k, 0), frameBlock) { ScaleFactors = new Scale3d(k), LayerId = layFrame };
                        ps.AppendEntity(br); tr.AddNewlyCreatedDBObject(br, true);
                        // 종이의 그림 자리(제목 띠 아래) 가운데 · 보이는 한계
                        double pcx = X0 + (da[0] + da[2]) / 2, pcy = Y0 + (da[1] + da[3] - SheetGeom.TitleBand) / 2;
                        double cl = pcx - vw / 2, cr = pcx + vw / 2, cb = pcy - vh / 2, ct = pcy + vh / 2;
                        var s = job.Sheets[i];
                        double f = s.Scale / 1000.0;
                        // 모형 장의 가로 띠 [my0, my1](장 왼쪽 아래에서 잰 mm)를 보는 뷰포트 — 가로는 그림 자리 전체
                        void SheetVp(double my0, double my1, List<ObjectId> freeze)
                        {
                            double py0 = Math.Max(pcy + my0 - mcy, cb), py1 = Math.Min(pcy + my1 - mcy, ct);
                            if (py1 - py0 < 1) return;
                            var vp = NewVp(pcx, (py0 + py1) / 2, vw, py1 - py0);
                            vp.ViewTarget = Point3d.Origin; vp.TwistAngle = 0;
                            vp.ViewCenter = new Point2d(s.X0 + mcx * f, s.Y0 + (mcy + (py0 + py1) / 2 - pcy) * f);
                            FinishVp(vp, 1000.0 / s.Scale, freeze);
                        }

                        string scaleText, topScale, rangeText = "";
                        if (job.Kind == Kind.PlanProf)
                        {
                            var set = job.Set!;
                            var (ra, rb) = set.Ranges[i];
                            string profScale = Math.Abs(hs - vs) > 1e-6 ? $"H=1:{N(hs)}, V=1:{N(vs)}" : $"1:{N(hs)}";
                            scaleText = profScale;
                            topScale = $"평면 1:{N(hs)} · 종단 {profScale}";
                            string Sta(double sv) => "No." + StationPlan.Name(sv, std.StationInterval);
                            rangeText = $"{Sta(ra)} ~ {Sta(rb)}";
                            // 아래 = 종단(모형 장의 종단 그림만 본다 — 그 위 «평면 자리»는 안 본다)
                            //   모형 장에는 종단 · 키맵 · 범례 · 노트가 다 그려져 있다(평면 자리만 비어 있다) → 그림 자리 전체를 한 뷰포트로 보고, 평면 조각을 그 위에 얹는다
                            SheetVp(SheetGeom.DrawB, SheetGeom.ContentT, freezeInProf);
                            // 위 = 평면: 조각마다 뷰포트 하나(노선의 큰 방향이 가로가 되게 돌림 · 축척 그대로)
                            double qy0 = pcy + set.PlanB - mcy, qy1 = pcy + set.PlanT - mcy;
                            double py0 = Math.Max(qy0, cb), py1 = Math.Min(qy1, ct);
                            var pieces = job.Pieces[i];
                            if (py1 - py0 < 20 || pieces.Count == 0)
                            {
                                string whyNo = qy1 - qy0 < 20 ? $"종단이 높아 평면 자리 없음 → 세로 축척 1:{N(vs)} 을 키울 것"
                                    : pieces.Count == 0 ? $"평면 {i + 1}장: 노선 구간 없음" : "도곽의 그림 자리가 낮아 평면 자리 없음";
                                if (!R.Warns.Contains(whyNo)) R.Warns.Add(whyNo);
                            }
                            else
                            {
                                // ★★[JACK 1130 2D 샘플 스샷 «아예 잘못 이해하고 있는 것 같아»] 샘플의 평면:
                                //   · 한 장에 큰 조각 두세 개 — 조각 안에서 노선은 굽은 그대로(꺾일 때마다 잘라 곧게 펴지 않는다 · 종단 측점과 위아래로 맞추지도 않는다)
                                //   · 조각은 노선의 큰 방향이 가로가 되게 돌려 놓고, 축척은 그대로(늘이지 않는다)
                                //   · 조각의 양 끝 = 매치라인 = 비스듬한 «직선»(앞뒤 조각이 돌아간 각의 절반만큼 기운다 — 같은 땅 위의 한 선이 두 조각에서 서로 반대로 기울어 보인다)
                                //   · 조각과 조각은 띄워 놓는다(매치라인 글이 그 사이에)
                                double plx0 = Math.Max(pcx + (SheetGeom.DrawL + SheetGeom.Pad) - mcx, cl), plx1 = Math.Min(pcx + (SheetGeom.DrawR - SheetGeom.KeyColMm) - mcx, cr);
                                double yMidP = (py0 + py1) / 2, hh = (py1 - py0) / 2, pcs = 1000.0 / hs;
                                void North(double xLeft, double rot)
                                    => Put(new BlockReference(new Point3d(xLeft + 11, py1 - 13, 0), north) { Rotation = rot, ScaleFactors = new Scale3d(0.7) }, layTitle);
                                var good = pieces.Where(p => p.ChordM >= 1e-3 && p.Stretch <= 1.5).ToList();
                                int badPieces = pieces.Count - good.Count;
                                // 앞뒤 장의 이웃 조각(장의 양 끝 매치라인이 기우는 각)
                                StripPiece? before = i > 0 ? job.Pieces[i - 1].LastOrDefault(p => p.ChordM >= 1e-3) : null;
                                StripPiece? after = i + 1 < job.Pieces.Count ? job.Pieces[i + 1].FirstOrDefault(p => p.ChordM >= 1e-3) : null;
                                double Lean(StripPiece? a, StripPiece? c) => a == null || c == null ? 0 : Math.Tan(Math.Clamp(Math.IEEERemainder(a.RotRad - c.RotRad, 2 * Math.PI), -2.6, 2.6) / 2) * hh;
                                int np = good.Count;
                                var wMm = good.Select(p => p.ChordM * pcs).ToArray();
                                var dIn = new double[np]; var dOut = new double[np];
                                for (int q = 0; q < np; q++)
                                {
                                    double lim = 0.45 * wMm[q];
                                    dIn[q] = Math.Clamp(Lean(q > 0 ? good[q - 1] : before, good[q]), -lim, lim);
                                    dOut[q] = Math.Clamp(Lean(good[q], q + 1 < np ? good[q + 1] : after), -lim, lim);
                                }
                                // 가로 자리: 조각 사이 9 mm(매치라인 글 두 줄) — 모자라면 틈을 3 mm 까지 줄이고, 그래도 넘치면 기운 정도를 줄인다
                                double Total(double gapMm, double lean)
                                {
                                    double t = 0;
                                    for (int q = 0; q < np; q++) t += wMm[q] + (Math.Abs(dIn[q]) + Math.Abs(dOut[q])) * lean + (q > 0 ? gapMm : 0);
                                    return t;
                                }
                                double gapUse = 14, leanUse = 1, room = plx1 - plx0;
                                if (np > 0 && Total(gapUse, 1) > room) gapUse = Math.Max(3, gapUse - (Total(gapUse, 1) - room) / Math.Max(1, np - 1));
                                if (np > 0 && Total(gapUse, 1) > room)
                                {
                                    double flat = Total(gapUse, 0), lean1 = Total(gapUse, 1) - flat;
                                    leanUse = lean1 > 1e-9 ? Math.Clamp((room - flat) / lean1, 0, 1) : 0;
                                    if (flat > room + 0.5) R.Warns.Add($"평면 {i + 1}장: 평면이 자리보다 {flat - room:0} mm 김 — 오른쪽이 잘림");
                                }
                                for (int q = 0; q < np; q++) { dIn[q] *= leanUse; dOut[q] *= leanUse; }
                                // ★[JACK 1130 «종단 위치와 동일하게 정렬»] 평면의 왼쪽 끝 = 아래 종단이 시작하는 자리(자리가 모자라면 그만큼 왼쪽으로)
                                double profX0 = pcx + set.StaPaperX(i, ra) - mcx;
                                double cursor = Math.Max(plx0, Math.Min(profX0, plx1 - Total(gapUse, 1)));
                                int norths = 0; double worstOff = 0;
                                double lastTextX = double.NegativeInfinity;
                                void MatchEdge(double xBot, double xTop, bool leftSide, double sv, string? sheetNo)
                                {
                                    var pl = new Polyline(2);
                                    pl.AddVertexAt(0, new Point2d(xBot, py0), 0, 0, 0); pl.AddVertexAt(1, new Point2d(xTop, py1), 0, 0, 0);
                                    pl.ConstantWidth = 0.8;
                                    Put(pl, layTitle);
                                    // ★[JACK 1130 스샷 «매치라인 글씨를 샘플처럼 키우고 영어로»] «MATCH LINE NO.34+11.35» · 글 높이 4 · 조각 바깥쪽에 선을 따라 · 거꾸로 서지 않게
                                    const double th = 4.0;
                                    double ang = Math.Atan2(py1 - py0, xTop - xBot), ux = Math.Cos(ang), uy = Math.Sin(ang);
                                    double ox = leftSide ? -1 : 1;                                   // 바깥쪽(가로)
                                    double nx = -uy, ny = ux;                                         // 선의 왼쪽
                                    if (nx * ox < 0) { nx = -nx; ny = -ny; }                          // 바깥을 보는 수직 방향
                                    bool flip = ang > Math.PI / 2 + 1e-9;                             // 그대로 쓰면 거꾸로 선다 → 반대로(위에서 아래로) 쓴다
                                    double rot = flip ? ang - Math.PI : ang;
                                    double upx = -Math.Sin(rot), upy = Math.Cos(rot);                 // 글의 위쪽
                                    double off = upx * nx + upy * ny > 0 ? 1.6 : 1.6 + th;            // 글이 바깥으로 자라면 선에서 조금만 · 안으로 자라면 글 높이만큼 더
                                    double tx = xTop - ux * 4 + nx * off, ty = py1 - uy * 4 + ny * off;
                                    string label = (py1 - py0 < 62 ? Sta(sv).Replace("No.", "NO.") : "MATCH LINE " + Sta(sv).Replace("No.", "NO.")) + (sheetNo != null ? $" ({sheetNo})" : "");
                                    Txt(tx, ty, th, label, rot, right: !flip);
                                    lastTextX = tx;
                                    R.MatchLines++;
                                }
                                for (int q = 0; q < np; q++)
                                {
                                    var pc = good[q];
                                    double x0 = cursor + Math.Abs(dIn[q]), x1 = x0 + wMm[q];
                                    cursor = x1 + Math.Abs(dOut[q]) + gapUse;
                                    double vx0 = Math.Max(x0 - Math.Abs(dIn[q]), cl), vx1 = Math.Min(x1 + Math.Abs(dOut[q]), cr);
                                    if (vx1 - vx0 < 2) continue;
                                    var vp = NewVp((vx0 + vx1) / 2, yMidP, vx1 - vx0, py1 - py0);
                                    // 보는 곳 = 조각의 현 가운데 · 돌림 = TwistAngle(종이에서 반시계 +) · 뷰포트 가운데가 현 가운데에서 벗어난 만큼 보는 가운데를 옮김
                                    vp.ViewTarget = new Point3d(pc.Cx, pc.Cy, 0); vp.TwistAngle = pc.RotRad;
                                    // 세로: 굽은 노선이 현에서 벗어난 범위의 가운데를 띠의 가운데에 둔다(노선이 한쪽으로 치우치지 않게)
                                    double offMid = (pc.OffMinM + pc.OffMaxM) / 2;
                                    vp.ViewCenter = new Point2d(((vx0 + vx1) - (x0 + x1)) / 2 / pcs, offMid);
                                    if (planAnno != null) vp.AnnotationScale = planAnno;
                                    FinishVp(vp, pcs, freezeInPlan);
                                    // 테두리 = 위 · 아래는 수평, 양 끝은 비스듬한 직선(매치라인). 뷰포트를 그 꼴로 자른다
                                    var clip = new Polyline(4);
                                    clip.AddVertexAt(0, new Point2d(x0 - dIn[q], py0), 0, 0, 0); clip.AddVertexAt(1, new Point2d(x0 + dIn[q], py1), 0, 0, 0);
                                    clip.AddVertexAt(2, new Point2d(x1 - dOut[q], py1), 0, 0, 0); clip.AddVertexAt(3, new Point2d(x1 + dOut[q], py0), 0, 0, 0);
                                    clip.Closed = true;
                                    Put(clip, layTitle);
                                    if (Math.Abs(dIn[q]) + Math.Abs(dOut[q]) > 0.05)
                                    {
                                        try { vp.NonRectClipEntityId = clip.ObjectId; vp.NonRectClipOn = true; R.Mitres++; }
                                        catch (System.Exception ex) { log.AppendLine("    조각 " + (q + 1) + " 비스듬히 자르기 못 함 — " + ex.Message); }
                                    }
                                    // 매치라인: 앞 조각 · 뒤 조각이 있는 끝에만(노선의 시점 · 종점에는 없다)
                                    bool hasPrev = q > 0 || before != null, hasNext = q + 1 < np || after != null;
                                    if (hasPrev) MatchEdge(x0 - dIn[q], x0 + dIn[q], true, pc.StaFrom, q == 0 ? DrawingNo(inp.NoPrefix, inp.NoStart, noBase + i - 1) : null);
                                    if (hasNext) MatchEdge(x1 + dOut[q], x1 - dOut[q], false, pc.StaTo, q == np - 1 ? DrawingNo(inp.NoPrefix, inp.NoStart, noBase + i + 1) : null);
                                    // 이 조각에 보이는 보링공의 이름을 종이에 바로 적는다(모형 점 → 종이: 보는 곳에서 잰 거리를 돌린 각만큼 돌리고 축척을 곱한다)
                                    double vcx = vp.ViewCenter.X, cosT = Math.Cos(pc.RotRad), sinT = Math.Sin(pc.RotRad);
                                    foreach (var bh in bores.Holes)
                                    {
                                        double dx0 = bh.X - pc.Cx, dy0 = bh.Y - pc.Cy;
                                        double bx = (vx0 + vx1) / 2 + (dx0 * cosT - dy0 * sinT - vcx) * pcs, by = yMidP + (dx0 * sinT + dy0 * cosT - offMid) * pcs;
                                        if (bx < x0 || bx >= x1 || by < py0 + 1 || by > py1 - 4) continue;
                                        double br0 = 2.0 * Math.Clamp(bores.MarkScale, 0.2, 5.0);                  // 표식 반지름(종이 mm)
                                        Txt(bx + br0 * 1.25, by + br0 * 0.6, 2.3, bh.Name);
                                        R.BoreNames++;
                                    }
                                    R.PlanPieces++;
                                    R.Pieces.Add((i, pc));
                                    worstOff = Math.Max(worstOff, (pc.OffMaxM - pc.OffMinM) / 2 * pcs);
                                    if (x1 - x0 >= 34 && py1 - py0 >= 45) { North(x0 + Math.Abs(dIn[q]), pc.RotRad); norths++; }
                                }
                                if (norths == 0 && np > 0 && py1 - py0 >= 30) North(plx0, good[0].RotRad);
                                if (badPieces > 0) R.Warns.Add($"평면 {i + 1}장: 되돌아오는 노선 — 조각 {badPieces}개 못 그림");
                                if (worstOff > hh - 3) R.Warns.Add($"평면 {i + 1}장: 굽은 노선이 평면 자리를 벗어남 → 평면 높이를 키울 것");
                            }
                        }
                        else
                        {
                            SheetVp(SheetGeom.DrawB, SheetGeom.ContentT, freezeInXsec);
                            scaleText = topScale = $"1:{N(s.Scale)}";
                        }

                        // 표제란 · 위 제목
                        var vals = new Dictionary<string, string>
                        {
                            ["도면명"] = DrawingTitle(titleBase, KindName(job.Kind), i + 1, n),
                            ["도면번호"] = DrawingNo(inp.NoPrefix, inp.NoStart, noCounter++),
                            ["축척"] = scaleText,
                            ["날짜"] = DateText(inp.Date, now),
                            ["공사명"] = inp.Project.Trim(),
                        };
                        TitleTexts(db, tr, ps, def, frameBlock, br, layTitle, textStyle, X0, Y0, vals);
                        TopTitle(db, tr, ps, layTitle, textStyle, X0 + da[0], X0 + da[2], Y0 + da[3] - SheetGeom.TitleBand, Y0 + da[3], vals["도면명"], topScale);
                        if (i == 0 || i == n - 1) log.AppendLine($"  장 {i + 1}/{n}: «{vals["도면명"]}» · {vals["도면번호"]} · {vals["축척"]}" + (rangeText.Length > 0 ? " · " + rangeText : "")
                            + (job.Kind == Kind.PlanProf ? $" · 평면 조각 {job.Pieces[i].Count}" : ""));
                    }
                    R.Sheets += n;
                    if (nVp > 63) R.Warns.Add($"{KindName(job.Kind)} 한 탭 뷰포트 {nVp} — 화면에 일부가 비어 보일 수 있음(출력은 정상)");
                    tr.Commit();
                }
            }
            building = "뷰포트 켜기";
            // 뷰포트 켜기 — 지금 배치가 아니면 On 을 못 건다(부지정지 실측) → 그 배치로 잠깐 바꿨다가 되돌림
            string back = lm.CurrentLayout;
            foreach (var (_, t) in temps)
            {
                lm.CurrentLayout = t;
                using var tr = db.TransactionManager.StartTransaction();
                var lo = (Layout)tr.GetObject(lm.GetLayoutId(t), OpenMode.ForRead);
                foreach (ObjectId id in (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead))
                    if (tr.GetObject(id, OpenMode.ForRead) is Viewport v && v.Layer == LayVp && !v.On) { v.UpgradeOpen(); v.On = true; }
                tr.Commit();
            }
            lm.CurrentLayout = back.Length > 0 && temps.All(t => t.Name != back) ? back : "Model";
        }
        catch (System.Exception ex)
        {
            try { if (temps.Any(t => t.Name == lm.CurrentLayout)) lm.CurrentLayout = "Model"; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            foreach (var (_, t) in temps) DeleteLayout(t, log);
            if (frameNew) try { FrameLibrary.PurgeUnused(db, log); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            R.Line = $"도면화 실패 — {building}: {ex.Message} · 옛 탭 그대로" + (hasPP ? " · 모형의 종단 장은 다시 그려짐 → 다시 [작성하기]" : "");
            log.AppendLine("  " + R.Line + "\n  " + ex);
            PipeLog.Append(log.ToString());
            return R;
        }

        // ⑥ 바꿔치기 — 옛 탭 · 옛 페이지 설정 지움 → 임시 탭 이름 바꿈 · 표식 임시 = 0
        foreach (var t in old) DeleteLayout(t.Name, log);
        EraseSetups(db, h, Replaces, log);
        var finals = new List<(Job Job, string Name)>();
        foreach (var (job, temp) in temps)
        {
            string final = UniqueName($"{label} {KindName(job.Kind)}", n => lm.LayoutExists(n));
            string name = temp;
            try { lm.RenameLayout(temp, final); name = final; }
            catch (System.Exception ex) { R.Warns.Add($"탭 이름을 못 바꿈 «{temp}» → «{final}» — {ex.Message}"); }
            try
            {
                using var tr = db.TransactionManager.StartTransaction();
                var lo = (Layout)tr.GetObject(lm.GetLayoutId(name), OpenMode.ForWrite);
                var t0 = ReadXr(tr, lo, TabTag);
                if (t0.Length >= 4) { t0[3] = "0"; WriteXr(tr, lo, TabTag, t0); }
                tr.Commit();
            }
            catch (System.Exception ex) { R.Warns.Add($"탭 표식 «{name}» 못 고침 — {ex.Message}"); }
            finals.Add((job, name));
            R.TabNames.Add(name);
        }

        // ⑦ 페이지 설정 · 탭 차례 · 안 쓰는 도곽 블록
        int nSetups = 0;
        foreach (var (job, name) in finals)
        {
            double ox = 0, oy = 0;
            try
            {
                using var tr = db.TransactionManager.StartTransaction();
                var lo = (Layout)tr.GetObject(lm.GetLayoutId(name), OpenMode.ForRead);
                ox = 0.0 - lo.PlotPaperMargins.MinPoint.X + 0.0; oy = 0.0 - lo.PlotPaperMargins.MinPoint.Y + 0.0;
                tr.Commit();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            nSetups += PageSetups(db, h, label, job.Kind, job.Count, ox, oy, ctb, R.Warns);
        }
        Reorder(db, log);
        try { FrameLibrary.PurgeUnused(db, log); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!PipeLog.Headless && finals.Count > 0) try { lm.CurrentLayout = finals[0].Name; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }

        R.Ok = true; R.Tabs = finals.Count;
        R.Line = $"도면화 — 탭 {R.Tabs} · 장 {R.Sheets}"
            + (R.PlanPieces > 0 ? $" · 평면 조각 {R.PlanPieces}(매치라인 {R.MatchLines} · 폭 맞춤 최대 +{R.MaxStretch * 100:0.0#} %)" : "")
            + $" · 도곽 {frame.Label}" + (R.Warns.Count > 0 ? " · " + string.Join(" · ", R.Warns) : "");
        log.AppendLine($"  끝 — 탭 {string.Join(" · ", finals.Select(f => f.Name))} · 페이지 설정 {nSetups} · {sw.ElapsedMilliseconds} ms");
        PipeLog.Append(log.ToString());
        return R;
    }

    /// <summary>탭 차례 — 우리 탭(노선 · 종류 차례)을 다른 배치 뒤에 모아 둔다(사람이 만든 배치와 부지정지 탭의 차례는 그대로).</summary>
    private static void Reorder(Database db, StringBuilder log)
    {
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var d = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            var ours = new List<(Layout L, string Route, Kind K)>(); var others = new List<Layout>();
            foreach (DBDictionaryEntry de in d)
            {
                var lo = (Layout)tr.GetObject(de.Value, OpenMode.ForRead);
                if (lo.ModelType) continue;
                var t = ReadXr(tr, lo, TabTag);
                if (t.Length >= 4 && t[3] == "0" && FromCode(t[0]) is Kind k) ours.Add((lo, t[1], k)); else others.Add(lo);
            }
            var order = others.OrderBy(o => o.TabOrder).Concat(ours.OrderBy(o => o.Route, StringComparer.Ordinal).ThenBy(o => (int)o.K).Select(o => o.L)).ToList();
            for (int i = 0; i < order.Count; i++) if (order[i].TabOrder != i + 1) { order[i].UpgradeOpen(); order[i].TabOrder = i + 1; }
            tr.Commit();
            log.AppendLine("  탭 차례: " + string.Join(" · ", order.Select(o => o.LayoutName)));
        }
        catch (System.Exception ex) { log.AppendLine("  탭 차례 실패 — " + ex.Message); }
    }

    /// <summary>시험용: 우리 뷰포트 하나의 자리(종이) · 보는 곳(모형).</summary>
    internal sealed record VpInfo(double Cx, double Cy, double W, double H, double Tx, double Ty, double Vx, double Vy, double Twist, double Scale, bool On)
    {
        /// <summary>모형의 점이 종이에서 놓이는 자리 — 보는 곳(ViewTarget)에서 잰 거리를 돌린 각만큼 돌리고 축척을 곱한다.</summary>
        internal (double X, double Y) ToPaper(double mx, double my)
        {
            double dx = mx - Tx, dy = my - Ty, c = Math.Cos(Twist), s = Math.Sin(Twist);
            return (Cx + (dx * c - dy * s - Vx) * Scale, Cy + (dx * s + dy * c - Vy) * Scale);
        }
    }

    /// <summary>시험용: 탭 하나의 (도곽 블록 수 · 우리 뷰포트들 · 종이 위 글 · 방위표 수).</summary>
    internal static (int Frames, List<VpInfo> Vps, List<string> Texts, int Norths) Inspect(Database db, string tabName)
    {
        int frames = 0, norths = 0;
        var vps = new List<VpInfo>(); var texts = new List<string>();
        using var tr = db.TransactionManager.StartTransaction();
        var d = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
        if (d.Contains(tabName))
        {
            var lo = (Layout)tr.GetObject(d.GetAt(tabName), OpenMode.ForRead);
            foreach (ObjectId id in (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead))
            {
                var e = tr.GetObject(id, OpenMode.ForRead);
                if (e is BlockReference br && br.Layer == LayFrame) frames++;
                else if (e is BlockReference nb && nb.Name == NorthBlock) norths++;
                else if (e is Viewport v && v.Layer == LayVp)
                    vps.Add(new VpInfo(v.CenterPoint.X, v.CenterPoint.Y, v.Width, v.Height, v.ViewTarget.X, v.ViewTarget.Y, v.ViewCenter.X, v.ViewCenter.Y, v.TwistAngle, v.CustomScale, v.On));
                else if (e is DBText t && t.Layer == LayTitle) texts.Add(t.TextString);
            }
        }
        tr.Commit();
        return (frames, vps, texts, norths);
    }
}
