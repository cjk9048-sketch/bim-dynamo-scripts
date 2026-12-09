using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «밸브를 종단이든 평면이든 객체를 누르고 지우면 삭제시켜 줘 · 측점도»] 밸브 기호(블록)를 캐드의 지우기(Delete · ERASE)로 지우면
/// 그 밸브를 노선 자료에서도 지운다 — 안 그러면 표식을 다시 그릴 때 되살아난다. 밸브 자리의 측점은 밸브에서 나오는 것이라 함께 빠지고,
/// 원래 있던 측점(정측점 · 굽은 점 · PVI · 손으로 더한 측점)은 그대로다.
/// 우리가 표식을 다시 그리느라 지우는 것은 «지우기 명령이 아니므로» 건드리지 않는다.
/// </summary>
internal static class ApptWatch
{
    private static readonly HashSet<IntPtr> _hooked = new();
    private static readonly Dictionary<IntPtr, HashSet<string>> _erased = new();
    private static readonly Dictionary<IntPtr, string> _cmd = new();

    internal static void Hook(Document doc)
    {
        try
        {
            if (PipeLog.Headless || !_hooked.Add(doc.UnmanagedObject)) return;
            IntPtr key = doc.UnmanagedObject;
            doc.CommandWillStart += (_, e) => _cmd[key] = e.GlobalCommandName ?? "";
            doc.Database.ObjectErased += (_, e) =>
            {
                try
                {
                    if (!e.Erased || e.DBObject is not BlockReference) return;
                    if (!_cmd.TryGetValue(key, out string? c) || !c.Equals("ERASE", StringComparison.OrdinalIgnoreCase)) return;
                    string id = Ops.ApptIdOf(e.DBObject);
                    if (id.Length == 0) return;
                    if (!_erased.TryGetValue(key, out var set)) _erased[key] = set = new HashSet<string>();
                    set.Add(id);
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            };
            void End(object? s, CommandEventArgs e)
            {
                _cmd[key] = "";
                if (!_erased.TryGetValue(key, out var set) || set.Count == 0) return;
                string ids = string.Join(",", set);
                set.Clear();
                PipeArgs.Set("DHPIPEAPPTDEL", new Dictionary<string, string> { ["ids"] = ids });
                doc.SendStringToExecute("DHPIPEAPPTDEL ", true, false, true);
            }
            doc.CommandEnded += End;
            doc.CommandCancelled += End;
        }
        catch (System.Exception ex) { PipeLog.Line("[밸브] 지우기 지켜보기 — " + ex.Message); }
    }
}
