using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «컨트롤 Z 로 되돌리기가 안 먹어» — EPANET 모드 모형] EPANET 모드의 되돌리기 · 다시 하기.
/// 원인: 모드는 관망 자료(HydroProject)를 메모리에 두고 모형을 그 자료로 다시 그린다 → 캐드의 U 가 모형 객체를 되돌려도
///   메모리 자료는 그대로라 곧 다시 그려지거나(DHEPAMOVE 가 «되돌림»을 도로 고침) 아무 일도 없는 것처럼 보였다.
/// 방법: 관망 자료를 저장할 때마다(HydroOps.Save) 앞의 자료를 묶어 둔다(압축 · 최근 30번). 되돌리기 = 앞의 자료로 바꾸고 관망을 다시 만들어 다시 그림.
///   · 화면 보기(Nodes · Links 보기 · 범례 · Map Options · 소수 자리)만 바뀐 저장은 한 걸음으로 치지 않는다 · 되돌려도 보기는 지금 것 그대로.
///   · 한 명령 안의 여러 저장은 한 걸음 · 명령 밖(Browser · 속성 창 — 한가할 때 저장)은 저장마다 한 걸음.
///   · 모형 화면에서 Ctrl+Z / Ctrl+Y(또는 Ctrl+Shift+Z) = 가로채서 우리가 한다(캐드의 U 는 안 돈다).
///     표 · 글 칸 · 다른 창에 초점이 있으면 끼어들지 않는다.
///   · 리본 · 빠른 접근 도구막대의 «명령 취소» · U · UNDO · REDO 명령: 캐드가 돈 뒤 같은 일을 한다(EpaMode.OnCmdEnd → AfterCadUndo).
/// </summary>
internal static class EpaUndo
{
    private const int Max = 30;
    private const long MaxBytes = 150L * 1024 * 1024;

    private sealed class Book
    {
        public readonly List<byte[]> Undo = new(), Redo = new();
        public byte[]? Last;                 // 마지막으로 저장된 자료(압축)
        public string LastData = "";         // 그 자료의 «보기를 뺀» 지문
        public int LastCmd = -2;             // 그 저장이 들어 있던 명령 번호(명령 밖 = −1)
        public bool Restoring;
    }

    private static readonly Dictionary<IntPtr, Book> _books = new();
    private static readonly Dictionary<IntPtr, (int Id, bool Active)> _cmd = new();
    private static int _cmdSeq;
    private static bool _hooked;
    private static readonly JsonSerializerOptions Opt = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static Book Of(Database db)
    {
        var key = db.UnmanagedObject;
        if (!_books.TryGetValue(key, out var b)) _books[key] = b = new Book();
        return b;
    }

    // ───────────────────────────────────────────────────────── 저장 · 불러오기에서 부름(HydroOps)
    /// <summary>자료를 불러왔다 — 아직 기록이 없으면 지금 것을 출발점으로.</summary>
    internal static void Loaded(Database db, HydroProject p)
    {
        if (PipeLog.Headless) return;
        try
        {
            Hook();
            var b = Of(db);
            if (!ModeOn(db)) { b.Last = null; return; }      // [JACK 1210] EPANET 모드가 아니면 출발점을 안 만든다(아래 Saved 와 같이)
            if (b.Last != null) return;
            string json = JsonSerializer.Serialize(p, Opt);
            b.Last = Zip(json); b.LastData = DataSig(p); b.LastCmd = -2;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 되돌리기 기록(불러오기) — " + ex.Message); }
    }

    /// <summary>그 도면이 지금 EPANET 모드인가.</summary>
    private static bool ModeOn(Database db)
    {
        try
        {
            foreach (Document d in Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager)
                if (d.Database.UnmanagedObject == db.UnmanagedObject) return EpaMode.Of(d) != null;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return false;
    }

    /// <summary>자료를 저장했다(json = 저장한 글) — 앞의 자료를 한 걸음으로 묶어 둔다.</summary>
    internal static void Saved(Database db, HydroProject p, string json)
    {
        if (PipeLog.Headless) return;
        try
        {
            Hook();
            var b = Of(db);
            // ★[JACK 1210 «선 하나에 10초» · 독립 검토 ②] 이 기록은 EPANET 모드의 Ctrl+Z 전용인데, 모드가 꺼져 있을 때(도킹 연동 · 관망해석 창)도 저장마다
            //   관 자료를 한 번 더 글로 만들고(지문) 통째로 압축했다 — 관 3만 개면 저장마다 초 단위. 모드가 아니면 건너뛰고 출발점을 비운다(모드를 켜면 Loaded 가 다시 잡음)
            if (!ModeOn(db)) { b.Last = null; b.Undo.Clear(); b.Redo.Clear(); return; }
            string sig = DataSig(p);
            var now = Zip(json);
            if (b.Restoring || b.Last == null) { b.Last = now; b.LastData = sig; b.LastCmd = CmdNow(db); return; }
            if (sig == b.LastData) { b.Last = now; return; }      // 보기만 바뀜 — 걸음이 아니다(되돌릴 때 쓸 자료는 새것으로)
            int cmd = CmdNow(db);
            bool sameCmd = cmd >= 0 && cmd == b.LastCmd;
            if (!sameCmd)
            {
                b.Undo.Add(b.Last);
                while (b.Undo.Count > Max || (b.Undo.Count > 1 && b.Undo.Sum(x => (long)x.Length) > MaxBytes)) b.Undo.RemoveAt(0);
                b.Redo.Clear();
            }
            b.Last = now; b.LastData = sig; b.LastCmd = cmd;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 되돌리기 기록 — " + ex.Message); }
    }

    /// <summary>캐드의 U · UNDO · REDO 명령이 끝났다(EpaMode.OnCmdEnd) — 같은 걸음을 우리 자료에도. 명령 밖에서 하도록 미룬다.</summary>
    internal static void AfterCadUndo(Document doc, bool redo)
    {
        if (PipeLog.Headless) return;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Step(doc, redo)));
    }

    // ───────────────────────────────────────────────────────── 되돌리기 · 다시 하기
    internal static void Step(Document doc, bool redo)
    {
        try
        {
            var s = EpaMode.Of(doc);
            if (s == null) return;
            var db = doc.Database;
            var b = Of(db);
            using (doc.LockDocument())
            {
                // 아직 저장하지 않은 고침(Browser · 속성 창)이 있으면 먼저 저장해 한 걸음으로 남긴다
                if (s.SaveDirty) { s.SaveDirty = false; HydroOps.Save(db, s.P); }
                var from = redo ? b.Redo : b.Undo;
                if (from.Count == 0 || b.Last == null) { Say(doc, redo ? "다시 할 것 없음" : "되돌릴 것 없음"); return; }
                var target = from[^1];
                from.RemoveAt(from.Count - 1);
                (redo ? b.Undo : b.Redo).Add(b.Last);
                var p = JsonSerializer.Deserialize<HydroProject>(Unzip(target), Opt);
                if (p == null) { Say(doc, "기록을 못 읽음"); return; }
                // 보기는 지금 것 그대로(되돌리기는 관망 자료만)
                p.NodeView = s.P.NodeView; p.LinkView = s.P.LinkView; p.Legends = s.P.Legends; p.Map = s.P.Map; p.Prefs = s.P.Prefs; p.AutoJoin = s.P.AutoJoin;
                p.RoadAreas = s.P.RoadAreas; p.Buildings = s.P.Buildings; p.Forests = s.P.Forests;      // [독립 검토 1210] 도로 경계 면은 사본에 없다(따로 저장) — 지금 것을 그대로
                s.P = p;
                s.Res = null; s.Status = "";
                s.Moved.Clear(); s.Reverted = false; s.Erased.Clear(); s.NewEnts.Clear(); s.LinkTouched.Clear();
                b.Restoring = true;      // 저장하면서 되돌린 관 모양이 설계 평면선에도 간다(HydroOps.Save → DesignLink · 지웠던 평면선은 되살림)
                try { HydroOps.Save(db, p); } finally { b.Restoring = false; }
                b.LastCmd = -2;
                EpaMode.Rebuild(doc, s);
                EpaMode.Draw(doc, s);
            }
            EpaMode.ReloadBrowser();
            Say(doc, (redo ? "다시 함" : "되돌림") + $" · 남은 되돌리기 {b.Undo.Count} · 다시 하기 {b.Redo.Count}");
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 되돌리기 — " + ex.Message); Say(doc, "되돌리기 못 함 — " + ex.Message); }
    }

    private static void Say(Document doc, string text)
    {
        try { doc.Editor.WriteMessage("\n[EPANET] " + text + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line("[EPANET] " + text);
    }

    // ───────────────────────────────────────────────────────── 걸이(명령 번호 · Ctrl+Z)
    private static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        try
        {
            var dm = AcadApp.DocumentManager;
            foreach (Document d in dm) Watch(d);
            dm.DocumentCreated += (_, e) => Watch(e.Document);
            dm.DocumentToBeDestroyed += (_, e) => { try { var k = e.Document.Database.UnmanagedObject; _books.Remove(k); _cmd.Remove(k); DesignLink.Forget(k); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
            AcadApp.PreTranslateMessage += OnMessage;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 되돌리기 걸기 — " + ex.Message); }
    }

    private static void Watch(Document d)
    {
        try
        {
            d.CommandWillStart += (_, _) => { try { _cmd[d.Database.UnmanagedObject] = (++_cmdSeq, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
            void End(object? o, CommandEventArgs e) { try { var k = d.Database.UnmanagedObject; if (_cmd.TryGetValue(k, out var c)) _cmd[k] = (c.Id, false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            d.CommandEnded += End; d.CommandCancelled += End; d.CommandFailed += End;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>지금 도는 명령의 번호(명령 밖이면 −1).</summary>
    private static int CmdNow(Database db) => _cmd.TryGetValue(db.UnmanagedObject, out var c) && c.Active ? c.Id : -1;

    private const int WmKeyDown = 0x0100, VkZ = 0x5A, VkY = 0x59, VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12;

    private static void OnMessage(object? sender, PreTranslateMessageEventArgs e)
    {
        try
        {
            if (e.Message.message != WmKeyDown) return;
            int key = (int)(long)e.Message.wParam;
            if (key != VkZ && key != VkY) return;
            if (GetKeyState(VkControl) >= 0 || GetKeyState(VkMenu) < 0) return;
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || EpaMode.Of(doc) == null) return;
            if (Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE")) != 0) return;
            // 모형 화면에 초점이 있을 때만(표 · 글 칸 · 다른 창의 Ctrl+Z 는 그 창의 것)
            IntPtr hwnd = e.Message.hwnd, dw = doc.Window.Handle;
            if (hwnd != dw && !IsChild(dw, hwnd)) return;
            e.Handled = true;
            bool redo = key == VkY || GetKeyState(VkShift) < 0;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Step(doc, redo)));
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] Ctrl+Z — " + ex.Message); }
    }

    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);

    // ───────────────────────────────────────────────────────── 자료 지문 · 압축
    /// <summary>보기용 항목을 뺀 자료의 지문 — 보기만 바뀐 저장을 가려낸다.</summary>
    private static string DataSig(HydroProject p)
    {
        var (nv, lv, lg, map, pf, cs, aj) = (p.NodeView, p.LinkView, p.Legends, p.Map, p.Prefs, p.CsAsked, p.AutoJoin);
        try
        {
            p.NodeView = ""; p.LinkView = ""; p.Legends = new(); p.Map = new(); p.Prefs = new(); p.CsAsked = false; p.AutoJoin = true;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(p, Opt);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        finally { p.NodeView = nv; p.LinkView = lv; p.Legends = lg; p.Map = map; p.Prefs = pf; p.CsAsked = cs; p.AutoJoin = aj; }
    }

    private static byte[] Zip(string json)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true)) { var raw = Encoding.UTF8.GetBytes(json); gz.Write(raw, 0, raw.Length); }
        return ms.ToArray();
    }

    private static string Unzip(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var rd = new StreamReader(gz, Encoding.UTF8);
        return rd.ReadToEnd();
    }
}
