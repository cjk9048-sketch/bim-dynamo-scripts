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
            try { view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")); } catch { }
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

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ClearCore()
    {
        try
        {
            foreach (Drawable d in _shown)
            {
                try { TransientManager.CurrentTransientManager.EraseTransient(d, new IntegerCollection()); } catch { }
                try { d.Dispose(); } catch { }
            }
            _shown.Clear();
            AcadApp.DocumentManager.MdiActiveDocument?.Editor.UpdateScreen();
        }
        catch { _shown.Clear(); }
    }
}
