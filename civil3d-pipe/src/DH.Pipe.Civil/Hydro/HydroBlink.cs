using System.Globalization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1208 «목록에서 눌렀을 때 해당 관이 모형 탭에서 3회 깜박거리게 · 누를 때마다 · 문제가 있는 지점에서 노란 점이 깜박거리게»]
/// 모형 화면의 깜박임 — 도면에 넣지 않는 화면 그림(transient)이라 도면 · 되돌리기에 남지 않는다.
///  · 차례(JACK 1208 «해당 관이 깜박이고 그다음 해당 지점이 깜박이게»): 먼저 관이 하늘색 굵은 선으로 3번 깜박이고 꺼진다 → 그다음 문제 자리의 노란 점이 계속 깜박인다(다른 줄을 누르거나 창을 닫을 때까지)
///  · 크기는 그때의 화면 높이에 맞춘다(확대 · 축소해도 같은 크기로 보이게 깜박일 때마다 다시 잼)
/// </summary>
internal static class HydroBlink
{
    private static readonly List<Entity> _on = new();
    private static Document? _doc;
    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static int _tick;
    private static List<List<P2>>? _pipe;      // 깜박일 관(여럿일 수 있다 — 독립 관로 덩어리)
    private static P2 _at;

    internal static void Start(Document doc, List<P2>? pipe, P2 at) => Start(doc, pipe == null ? null : new List<List<P2>> { pipe }, at);

    internal static void Start(Document doc, List<List<P2>>? pipes, P2 at)
    {
        Stop();
        var keep = pipes?.Where(q => q.Count >= 2).Take(400).Select(q => q.ToList()).ToList();
        _doc = doc; _pipe = keep is { Count: > 0 } ? keep : null; _at = at; _tick = 0;
        Hook(doc);
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _timer.Tick += (_, _) => Step();
        _timer.Start();
        Step();
    }

    // ★[JACK 1208 «점으로 깜박이는 것은 모형 탭에서 ESC 를 하거나 해당 객체를 누르면 사라지게»] 모형에서 Esc · 객체 고르기(고른 것이 바뀜) · 명령 취소 = 깜박임 끔
    private static Document? _hooked;
    private static void OnPick(object? s, EventArgs e) => Stop();
    private static void OnCancel(object? s, CommandEventArgs e) => Stop();
    private static void OnMessage(object? s, PreTranslateMessageEventArgs e)
    {
        const int WM_KEYDOWN = 0x0100, VK_ESCAPE = 0x1B;
        try { if (e.Message.message == WM_KEYDOWN && (int)e.Message.wParam == VK_ESCAPE) Stop(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }
    private static void Hook(Document doc)
    {
        Unhook();
        _hooked = doc;
        try { doc.ImpliedSelectionChanged += OnPick; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try { doc.CommandCancelled += OnCancel; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try { AcadApp.PreTranslateMessage += OnMessage; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }
    private static void Unhook()
    {
        if (_hooked is not { } d) return;
        _hooked = null;
        try { d.ImpliedSelectionChanged -= OnPick; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try { d.CommandCancelled -= OnCancel; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try { AcadApp.PreTranslateMessage -= OnMessage; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    internal static void Stop()
    {
        Unhook();
        try { _timer?.Stop(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _timer = null;
        Erase();
        _doc = null; _pipe = null;
    }

    private static void Erase()
    {
        if (_on.Count == 0) return;
        try
        {
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            foreach (var e in _on) { try { tm.EraseTransient(e, new IntegerCollection()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { e.Dispose(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _on.Clear();
    }

    private static void Step()
    {
        try
        {
            Erase();
            var doc = _doc;
            if (doc == null) { Stop(); return; }
            bool here;
            try { here = ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc); } catch { Stop(); return; }
            bool on = _tick % 2 == 0;
            int tick = _tick++;
            if (_tick > 1000000) _tick = 6;
            if (!here || !on) { if (here) try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
            double view = 100;
            try { view = Math.Max(1e-6, Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
            void Add(Entity e) { _on.Add(e); tm.AddTransient(e, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost, 128, new IntegerCollection()); }
            // 관 = 처음 3번만(tick 0 · 2 · 4)
            if (_pipe != null && tick < 6)
            {
                foreach (var one in _pipe)
                {
                    var pl = new Polyline();
                    for (int i = 0; i < one.Count; i++) pl.AddVertexAt(i, new Point2d(one[i].X, one[i].Y), 0, 0, 0);
                    pl.ConstantWidth = view * 0.008;
                    pl.Color = Color.FromColorIndex(ColorMethod.ByAci, 4);
                    Add(pl);
                }
            }
            // 문제 자리 = 노란 점(채운 원 — 두 반원 호에 폭을 준 폴리선) — 관이 다 깜박인 다음부터(관 모양이 없으면 처음부터)
            if (_pipe != null && tick < 6) { try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
            double r = view * 0.012;
            var dot = new Polyline();
            dot.AddVertexAt(0, new Point2d(_at.X - r / 2, _at.Y), 1, r, r);
            dot.AddVertexAt(1, new Point2d(_at.X + r / 2, _at.Y), 1, r, r);
            dot.Closed = true;
            dot.Color = Color.FromColorIndex(ColorMethod.ByAci, 2);
            Add(dot);
            try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 깜박임 — " + ex.Message); Stop(); }
    }
}
