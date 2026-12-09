using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// 도면 미리보기(JACK 1130 «목록 + 미리보기») — 고친 뒤의 노선 조각을 도면에 잠깐 그린다. 도면 자료는 안 건드린다(임시 그림).
/// 창의 [옮기기] · [나누기] 단추에 마우스를 올리면 보이고 내리면 사라진다.
/// </summary>
internal static class PipePreview
{
    private static readonly List<object> _shown = new();

    /// <summary>x, y, x, y … 로 준 꺾인 선을 초록 굵은 선 + 가운데 점의 원으로 보인다.</summary>
    internal static void Show(double[]? xy)
    {
        Clear();
        if (xy == null || xy.Length < 4) return;
        ShowCore(xy);
    }

    // AutoCAD 형을 쓰는 몸통은 따로 둔다 — 화면 밖 그리기(AutoCAD 없이 창만 띄움)에서 Clear 가 그 형을 불러오지 않게
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ShowCore(double[] xy)
    {
        try
        {
            double view = 100;
            try { view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int i = 0; i + 1 < xy.Length; i += 2) pl.AddVertexAt(i / 2, new Point2d(xy[i], xy[i + 1]), 0, 0, 0);
            pl.ColorIndex = 3;
            pl.ConstantWidth = view / 300;
            Add(pl);
            for (int i = 2; i + 3 < xy.Length; i += 2)
                Add(new Circle(new Point3d(xy[i], xy[i + 1], 0), Vector3d.ZAxis, view / 90) { ColorIndex = 3 });
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch (System.Exception ex) { PipeLog.Line("[미리보기] " + ex.Message); }
    }

    private static void Add(Drawable d)
    {
        TransientManager.CurrentTransientManager.AddTransient(d, TransientDrawingMode.DirectShortTerm, 128, new IntegerCollection());
        _shown.Add(d);
    }

    internal static void Clear()
    {
        if (_shown.Count == 0) return;
        ClearCore();
    }

    private static readonly List<object> _mark = new();

    /// <summary>
    /// 목록에서 고른 곡관의 자리 표시(JACK 1130 «목록에서 선택한 게 화면에서 어떤 거다 라는 걸 표현») — 주황 겹원 + 십자. 도면 자료는 안 건드린다(임시 그림).
    /// 다른 곡관을 고르거나 <see cref="ClearMark"/> 를 부를 때까지 남는다(화면을 옮겨도 그대로).
    /// </summary>
    internal static void Mark(double x, double y, double r)
    {
        ClearMark();
        MarkCore(x, y, r);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void MarkCore(double x, double y, double r)
    {
        try
        {
            var at = new Point3d(x, y, 0);
            void Put(Drawable d)
            {
                TransientManager.CurrentTransientManager.AddTransient(d, TransientDrawingMode.Main, 128, new IntegerCollection());
                _mark.Add(d);
            }
            // 굵은 고리(폭 있는 폴리선) + 바깥 가는 원 + 네 방향 눈금
            var ring = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            ring.AddVertexAt(0, new Point2d(x - r, y), 1, r * 0.14, r * 0.14);
            ring.AddVertexAt(1, new Point2d(x + r, y), 1, r * 0.14, r * 0.14);
            ring.Closed = true; ring.ColorIndex = 30;
            Put(ring);
            Put(new Circle(at, Vector3d.ZAxis, r * 1.45) { ColorIndex = 2 });
            foreach (var (dx, dy) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
                Put(new Line(new Point3d(x + dx * r * 1.45, y + dy * r * 1.45, 0), new Point3d(x + dx * r * 2.3, y + dy * r * 2.3, 0)) { ColorIndex = 2 });
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch (System.Exception ex) { PipeLog.Line("[표시] " + ex.Message); }
    }

    private static readonly List<object> _span = new();

    /// <summary>
    /// [터파기 구간 설정] 창에서 고른 구간(JACK 1201 «목록을 누르면 해당 구간을 도면에 줌으로 가고 표시») — 굵은 주황 선 + 양 끝 원.
    /// 다른 구간을 고르거나 창을 닫을 때까지 남는다(임시 그림 · 도면 자료는 안 건드린다).
    /// </summary>
    internal static void Span(double[] xy)
    {
        ClearSpan();
        if (xy.Length < 4) return;
        SpanCore(xy);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void SpanCore(double[] xy)
    {
        try
        {
            double view = 100;
            try { view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            void Put(Drawable d)
            {
                TransientManager.CurrentTransientManager.AddTransient(d, TransientDrawingMode.Main, 128, new IntegerCollection());
                _span.Add(d);
            }
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int i = 0; i + 1 < xy.Length; i += 2) pl.AddVertexAt(i / 2, new Point2d(xy[i], xy[i + 1]), 0, 0, 0);
            pl.ColorIndex = 30;
            pl.ConstantWidth = view / 160;
            Put(pl);
            foreach (int i in new[] { 0, xy.Length - 2 })
                Put(new Circle(new Point3d(xy[i], xy[i + 1], 0), Vector3d.ZAxis, view / 60) { ColorIndex = 2 });
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch (System.Exception ex) { PipeLog.Line("[표시] 구간 — " + ex.Message); }
    }

    internal static void ClearSpan()
    {
        if (_span.Count == 0) return;
        ClearSpanCore();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ClearSpanCore()
    {
        try
        {
            foreach (Drawable d in _span)
            {
                try { TransientManager.CurrentTransientManager.EraseTransient(d, new IntegerCollection()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { d.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            _span.Clear();
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch { _span.Clear(); }
    }

    internal static void ClearMark()
    {
        if (_mark.Count == 0) return;
        ClearMarkCore();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ClearMarkCore()
    {
        try
        {
            foreach (Drawable d in _mark)
            {
                try { TransientManager.CurrentTransientManager.EraseTransient(d, new IntegerCollection()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { d.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            _mark.Clear();
        }
        catch { _mark.Clear(); }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ClearCore()
    {
        try
        {
            foreach (Drawable d in _shown)
            {
                try { TransientManager.CurrentTransientManager.EraseTransient(d, new IntegerCollection()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { d.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            _shown.Clear();
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch { _shown.Clear(); }
    }
}
