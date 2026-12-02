using DH.Pipe.Core.Fitting;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

// PipePanel 의 한 부분: 터파기 구간 · 횡단면도 · 수량
internal sealed partial class PipePanel : UserControl
{
    /// <summary>터파기 설정 창을 띄우고, [확인]이면 기본값 · 유형을 이 노선에 저장한다.</summary>
    private void EditTrench()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return; }
        try
        {
            var now = PipeStore.Load(doc.Database, _routeData.AlignHandle);
            if (now == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
            int i = (int)Math.Round(_slider.Value);
            var sample = i >= 0 && i < _secs.Count ? _secs[i] : null;
            double od = sample == null ? 0 : TableItems.Number(sample, TableItems.Od), cover = sample == null ? 0 : sample.L(Q.Cover);
            var w = TrenchTypeWindow.ShowIt(now.Std, now.TrenchTypes, now.DefaultTrenchType, od, cover);
            if (!w.Ok) return;
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
                foreach (var m in route.Methods) if (m.TrenchType.Length > 0 && w.Renamed.TryGetValue(m.TrenchType, out string? nn)) m.TrenchType = nn;
                route.TrenchTypes = w.Types;
                route.DefaultTrenchType = w.DefaultName;
                route.ApplyTrenchTypes();
                PipeStore.Save(doc.Database, route);
            }
            PipeLog.Line($"[터파기 횡단 작성기] 저장 — 횡단 {w.Types.Count}개");
            Send("DHPIPEMARKS");
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[터파기 설정] 실패 — " + ex.Message);
        }
    }

    /// <summary>토적표 만들기 창을 띄우고, [확인]이면 이 노선에 저장한다.</summary>
    private void EditTable()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return; }
        try
        {
            var now = PipeStore.Load(doc.Database, _routeData.AlignHandle);
            if (now == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
            int i = (int)Math.Round(_slider.Value);
            var sample = i >= 0 && i < _secs.Count ? _secs[i] : _secs.FirstOrDefault(s => s.Ok);
            var w = XsecTableWindow.ShowIt(now.XsecTable, sample, _keys, now.Std.DepthLimit, now.Std.XsecScale, _secs);
            if (!w.Ok) return;
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
                route.XsecTable = w.Result;
                PipeStore.Save(doc.Database, route);
            }
            _routeData.XsecTable = w.Result;
            // 횡단면도를 이미 그렸으면 같은 자리에 다시 그린다(표 크기가 바뀌면 칸 배치 · 장 수도 다시)
            bool drawn = now.XsecAt is { Length: 2 };
            if (drawn) Send("DHPIPEXSEC", D(("redo", "Y"), ("sc", _sc.Text)));
            _tableText.Text = (w.Result == null ? "토적표: 샘플 꼴" : $"토적표: {(w.Result.Name.Length > 0 ? w.Result.Name + " · " : "")}{w.Result.Rows.Count}줄 {w.Result.Cols}열") + (drawn ? " → 횡단면도 다시 그림" : "");
            PipeLog.Line("[토적표] 모양 저장 — " + (w.Result == null ? "저절로" : $"{w.Result.Rows.Count}줄 {w.Result.Cols}열"));
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[토적표] 실패 — " + ex.Message);
        }
    }

    /// <summary>미리보기 측점을 옮긴다(화면 밖 그리기용).</summary>
    internal void Go(int index) { _slider.Value = Math.Clamp(index, 0, _slider.Maximum); ShowSection(); }

    private void ShowSection()
    {
        int i = (int)Math.Round(_slider.Value);
        if (_secs.Count == 0 || i < 0 || i >= _secs.Count || _routeData == null)
        {
            _canvas.Set(null);
            _secInfo.Text = _secQty.Text = _secWarn.Text = "";
            return;
        }
        var r = _secs[i];
        try { _canvas.Set(SectionDrawing.Cell(r, _keys, _routeData.Std.DepthLimit, _routeData.Std.XsecScale, table: false).Draw); }
        catch (System.Exception ex) { _canvas.Set(null); PipeLog.Line("[창] 단면 그림 실패 — " + ex.Message); }
        _secInfo.Text = $"No.{r.Label} · {MethodSpan.NameOf(r.Method)} · {i + 1}/{_secs.Count}";
        _secInfo.Foreground = DhBrand.Ink;
        _secQty.Text = r.Ok
            ? $"터파기 {r.ExcTotal:0.00} · 되메우기 {r.BackfillTotal:0.00} ㎡ · 윗폭 {r.L(Q.TopWidth):0.00} · 깊이 {r.L(Q.Depth):0.00} · 토피 {r.L(Q.Cover):0.00}"
            : "단면 없음";
        // 이 단면의 부대공(걸린 포장 폭 · 걸린 시설)
        var aux = new List<string>();
        foreach (var (ck, nm) in new[] { (Q.CutAsp, "아스콘"), (Q.CutCon, "콘크리트"), (Q.CutBlk, "보도블록") }) if (r.L(ck) > 0.004) aux.Add($"{nm} 복구 {r.L(ck):0.00}");
        foreach (var fs in r.Features) if (fs.State != FeatureState.Keep) aux.Add(fs.Label);
        if (r.Ok && aux.Count > 0) _secQty.Text += "\n부대공: " + string.Join(" · ", aux);
        _secWarn.Text = string.Join(" · ", r.Messages);
    }
}
