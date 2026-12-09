using System.Runtime.InteropServices;
using System.Windows.Input;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «노드를 눌렀을 때 급수원을 추적하는 기능 — 노드를 선택하고 Shift 를 누른 상태에서 마우스 휠을 올리면 배수지 방향으로,
///   내리면 하류 방향으로 추적 · 해당 관로들이 선택된 표시가 되면 돼»]
/// EPANET 모드의 모형 탭에서 절점 하나를 골라 둔 채 Shift + 휠:
///   · 휠 올림 = 상류(급수원 · 배수지 쪽)로 한 단 · 휠 내림 = 하류로 한 단(휠 한 칸 = 관망을 한 단 넓힘 — 계속 굴리면 끝까지).
///   · 지난 관들을 캐드에서 고른 상태로 둔다(고른 절점 + 관 — 그립 · 강조 표시). 방향을 바꾸면 그 절점에서 새로 시작.
///   · 흐름 방향 = 지금 보는 시각의 해석 유량(해석 전에는 배수지에서 가까운 쪽을 상류로 — HydroTrace).
/// 절점을 안 골랐거나 · 명령 중 · 다른 글쇠(Ctrl · Alt)를 함께 누르면 끼어들지 않는다(캐드의 확대 · 축소 그대로).
/// </summary>
internal static class EpaTrace
{
    private const int WmWheel = 0x020A;
    private static bool _hooked;
    private static HydroTrace.Walk? _walk;
    private static object? _built;          // 추적을 시작한 관망(다시 만들어지면 새로)
    private static object? _res;            // 그때의 해석 결과
    private static int _period = -1;
    private static int _selCount = -1;      // 우리가 골라 준 개수(사람이 고른 것을 바꾸면 새로 시작)
    private static int _acc;                // 모은 휠 값

    internal static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        try { AcadApp.PreTranslateMessage += OnMessage; }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 추적 휠 걸기 — " + ex.Message); }
    }

    private static void OnMessage(object? sender, Autodesk.AutoCAD.ApplicationServices.PreTranslateMessageEventArgs e)
    {
        try
        {
            if (e.Message.message != WmWheel) return;
            // 휠 메시지에 함께 온 글쇠 상태(MK_SHIFT 4 · MK_CONTROL 8) — Alt 는 따로 본다
            long wp = (long)e.Message.wParam;
            bool shift = (wp & 0x0004) != 0, ctrl = (wp & 0x0008) != 0;
            if (!shift || ctrl || (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || EpaMode.Of(doc) is not { } s || s.Built == null) return;
            if (Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE")) != 0) return;
            if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE")) != 1) return;
            IntPtr hwnd = e.Message.hwnd, dw = doc.Window.Handle;
            if (hwnd != dw && !IsChild(dw, hwnd)) return;
            string? origin = Origin(doc, s, out int selCount);
            if (origin == null) return;                     // 고른 절점이 없다 — 캐드가 하던 대로
            e.Handled = true;
            int delta = unchecked((short)((wp >> 16) & 0xFFFF));
            if (delta == 0) return;
            // 휠 한 칸(120) = 한 단. 잘게 오는 휠(터치패드 · 고해상도 휠)은 한 칸이 찰 때까지 모은다 · 방향이 바뀌면 새로 모은다
            if (Math.Sign(delta) != Math.Sign(_acc)) _acc = 0;
            _acc += delta;
            if (Math.Abs(_acc) < 120) return;
            _acc = 0;
            bool up = delta > 0;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Step(origin, up, selCount)));
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 추적 휠 — " + ex.Message); }
    }

    /// <summary>지금 골라 둔 것 가운데 절점 하나(없거나 여럿이면 우리가 고른 추적 결과 안의 시작 절점).</summary>
    private static string? Origin(Autodesk.AutoCAD.ApplicationServices.Document doc, EpaMode.State s, out int count)
    {
        count = 0;
        var r = doc.Editor.SelectImplied();
        if (r.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK || r.Value == null) return null;
        var ids = r.Value.GetObjectIds();
        count = ids.Length;
        var nodes = new List<string>();
        foreach (var id in ids) if (s.TagOf.TryGetValue(id, out var tag) && tag.StartsWith("N:", StringComparison.Ordinal) && !nodes.Contains(tag)) nodes.Add(tag);
        if (nodes.Count == 0) return null;
        // 우리가 골라 준 추적 결과(시작 절점 + 관)를 그대로 두고 굴리면 이어 간다
        if (_walk != null && count == _selCount && nodes.Contains("N:" + _walk.Origin)) return _walk.Origin;
        return nodes.Count == 1 ? nodes[0][2..] : null;
    }

    private static void Step(string origin, bool up, int selCount)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = EpaMode.Of(doc);
        if (doc == null || s?.Built == null) return;
        try
        {
            var res = s.Res != null && s.Res.Ok ? s.Res : null;
            int period = res?.Period ?? -1;
            bool fresh = _walk == null || _walk.Origin != origin || _walk.Up != up || !ReferenceEquals(_built, s.Built) || !ReferenceEquals(_res, res) || _period != period || selCount != _selCount;
            if (fresh)
            {
                Dictionary<string, double>? flow = null;
                if (res != null) { flow = new Dictionary<string, double>(StringComparer.Ordinal); foreach (var (id, po) in res.Pipes) flow[id] = po.Flow; }
                _walk = HydroTrace.Start(s.Built.Net, origin, up, flow);
                _built = s.Built; _res = res; _period = period;
            }
            var w = _walk!;
            int added = HydroTrace.Step(w);
            // 고르기: 시작 절점을 맨 앞에(속성 창 · Browser 는 그 절점을 그대로 가리킨다) + 지난 관
            var ids = new List<ObjectId>();
            if (s.Ent.TryGetValue("N:" + origin, out var nid) && !nid.IsNull && !nid.IsErased) ids.Add(nid);
            foreach (string pid in w.Pipes) if (s.Ent.TryGetValue("L:" + pid, out var lid) && !lid.IsNull && !lid.IsErased) ids.Add(lid);
            using (doc.LockDocument()) doc.Editor.SetImpliedSelection(ids.ToArray());
            _selCount = ids.Count;
            try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            // 명령줄 한 줄(짧게)
            string dir = up ? "상류" : "하류";
            string how = w.ByFlow ? "" : " · 해석 전: 배수지 거리로 방향 판단";
            string msg;
            if (w.Pipes.Count == 0) msg = $"{dir} 쪽 관 없음{(w.ByFlow ? " (흐름 0 · 닫힌 관)" : how)}";
            else if (w.Done) msg = up
                ? (w.Sources.Count > 0 ? $"급수원: {string.Join(", ", w.Sources)} · 관 {w.Pipes.Count}개 · {w.Steps}단{how}" : $"상류 끝 · 관 {w.Pipes.Count}개 · {w.Steps}단{how}")
                : $"하류 끝 · 관 {w.Pipes.Count}개 · {w.Steps}단{how}";
            else msg = $"{dir} 추적 {w.Steps}단 · 관 {w.Pipes.Count}개{how}";
            if (added > 0 || fresh || w.Done) doc.Editor.WriteMessage("\n[추적] " + msg);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 추적 — " + ex.Message); }
    }

    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
}
