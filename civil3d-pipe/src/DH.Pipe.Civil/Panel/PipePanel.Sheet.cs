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

// PipePanel 의 한 부분: 도면화(배치탭)
internal sealed partial class PipePanel : UserControl
{
    private static readonly (string Key, string Label, string Tip)[] SheetFields =
    {
        ("Project", "공사명", "표제란의 공사명"), ("Prefix", "도면명 앞말", "비우면 노선 이름 — 뒤에 «평면 및 종단면도» · «횡단면도»"),
        ("NoPrefix", "도면번호 앞말", "예: C-"), ("NoStart", "시작 번호", "평면 및 종단 → 횡단 차례로 이어 매김"),
        ("Date", "날짜", "비우면 오늘"),
    };

    /// <summary>⑦ 도면화 — 배치탭에 도곽 · 뷰포트 · 표제란까지(부지정지 도면화와 같은 방식).</summary>
    private Border SheetCard()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (key, label, tip) in SheetFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, ToolTip = tip };
            tb.TextChanged += (_, _) => { if (!_filling) _sheetDirty = true; };
            _sh[key] = tb;
            cell.Children.Add(tb);
            grid.Children.Add(cell);
        }
        var body = new StackPanel();
        body.Children.Add(_sheet);
        body.Children.Add(grid);
        // 도곽: 이 PC 에 저장한 도곽 · 기본 K-water · 단순 도곽(부지정지와 같은 보관함)
        var fr = new DockPanel { Margin = new Thickness(0, 0, 6, 4) };
        var pick = new Button { Content = "도곽 파일…", Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(6, 0, 0, 0), ToolTip = "도곽 DWG 를 골라 이 PC 에 저장(DHPIPEFRAME)" };
        pick.Click += (_, _) => Send("DHPIPEFRAME");
        DockPanel.SetDock(pick, Dock.Right);
        fr.Children.Add(pick);
        var fl = new TextBlock { Text = "도곽", Foreground = DhBrand.Sub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(fl, Dock.Left);
        fr.Children.Add(fl);
        _frame.SelectionChanged += (_, _) =>
        {
            if (_filling || _frame.SelectedIndex < 0 || _frame.SelectedIndex >= _frames.Count) return;
            try
            {
                var (ok, msg) = FrameLibrary.Select(_frames[_frame.SelectedIndex].Id);
                if (!ok) PipeCommands_Say("도곽 못 고름 — " + msg);
            }
            catch (System.Exception ex) { PipeLog.Line("[도곽] 고르기 실패 — " + ex.Message); }
        };
        fr.Children.Add(_frame);
        body.Children.Add(fr);
        var checks = new WrapPanel();
        foreach (var cb in new[] { _shPP, _shXsec })
        {
            cb.Click += (_, _) => _sheetDirty = true;
            checks.Children.Add(cb);
        }
        body.Children.Add(checks);
        var make = new Button { Content = "작성하기", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "배치탭에 도면 만들기(DHPIPESHEET) — 평면 및 종단면도는 종단 장을 다시 그려 맞춤 · 횡단면도는 [횡단도] 먼저" };
        make.Click += (_, _) => { if (SaveSheet()) Send("DHPIPESHEET"); };
        _byName["작성하기"] = make;
        var del = new Button { Content = "지우기", Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "이 노선의 도면화 탭 지우기(DHPIPESHEETDEL)" };
        del.Click += (_, _) => Send("DHPIPESHEETDEL");
        return Card("도면화 — 배치탭", body, make, del);
    }

    /// <summary>도면화 칸의 값을 모은다.</summary>
    internal SheetInput ReadSheet()
    {
        string T(string k) => _sh[k].Text.Trim();
        int.TryParse(T("NoStart"), out int no);
        return new SheetInput
        {
            Project = T("Project"), Prefix = T("Prefix"), NoPrefix = _sh["NoPrefix"].Text, NoStart = Math.Max(0, no), Date = T("Date"),
            PlanProf = _shPP.IsChecked == true, Xsec = _shXsec.IsChecked == true,
        };
    }

    /// <summary>도면화 칸의 값을 도면에 저장한다([작성하기] 직전). 못 쓰면 false.</summary>
    private bool SaveSheet()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return false; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return false; }
        try
        {
            using (doc.LockDocument()) ReadSheet().Save(doc.Database);
            _sheetDirty = false;
            return true;
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 [작성하기]");
            PipeLog.Line("[도면화] 값 못 씀 — " + ex.Message);
            return false;
        }
    }

    private void FillSheet(PanelData d)
    {
        _sheet.Text = d.SheetText;
        string who = _routeData?.AlignHandle ?? "";
        _filling = true;
        try
        {
            // 도곽 목록은 늘 다시(다른 창 · 명령에서 바뀔 수 있다)
            _frames = d.Frames;
            _frame.Items.Clear();
            foreach (var (_, label) in _frames) _frame.Items.Add(label);
            _frame.SelectedIndex = _frames.FindIndex(f => f.Id == d.FrameCurrent);
            if (_sheetDirty && who == _sheetFor) return;      // 적어 놓고 아직 안 쓴 값은 덮지 않는다
            _sheetFor = who;
            var v = d.Sheet;
            _sh["Project"].Text = v.Project;
            _sh["Prefix"].Text = v.Prefix;
            _sh["NoPrefix"].Text = v.NoPrefix;
            _sh["NoStart"].Text = v.NoStart.ToString(CultureInfo.InvariantCulture);
            _sh["Date"].Text = v.Date;
            _shPP.IsChecked = v.PlanProf;
            _shXsec.IsChecked = v.Xsec;
        }
        finally { _filling = false; }
        _sheetDirty = false;
    }
}
