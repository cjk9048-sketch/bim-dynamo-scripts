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

// PipePanel 의 한 부분: 기준값 · 매개변수 읽고 쓰기
internal sealed partial class PipePanel : UserControl
{
    /// <summary>창에 보이는 매개변수 — 평면에서 곡관을 판정하지 않는 동안 보정 허용폭 · 단관 길이는 숨긴다.</summary>
    private static (string Key, string Label, string Tip)[] ParFields => ParAll.Where(p => PipeStage.BendInPlan || p.Key is not ("SnapTol" or "BendGap")).ToArray();

    private static readonly (string Key, string Label, string Tip)[] ParAll =
    {
        ("StationInterval", "측점 간격(m)", "측점 눈금 · 이름을 이 간격마다"), ("ProfileHScale", "표시 축척 1:", "평면 표시(글 · 눈금 · 지시선)의 크기 — 평면도 축척"),
        ("PaveCutExtra", "포장 절단 여유(m)", "터파기 윗폭 바깥 한쪽"),
        ("SnapTol", "보정 허용폭(m)", "보정 때 ⚠ 굽은 점을 옮겨도 되는 거리 — 넘어야 맞는 곳은 그대로 두고 알림"),
        ("BendGap", "단관 길이(m · 0 = 관경별)", "굽은 점을 나눌 때 두 곡관 사이에 넣는 단관의 길이(접속 끝 사이) — 0 이면 관경별 기본값"),
    };
    private static readonly (string Key, string Label, string Tip)[] XstdFields =
    {
        ("DepthLimit", "깊이 구분(m)", "터파기 깊이 구분 · 0 = 안 나눔"), ("FeatureNear", "근접 알림(m)", "현황 시설이 터파기 끝에서 이 거리 안이면 «근접»으로 알림"),
        ("XsecViewLeft", "횡단 폭 좌(m)", "횡단면도에 그리는 폭 — 관 중심에서 왼쪽 · 0 = 터파기 둘레만"), ("XsecViewRight", "횡단 폭 우(m)", "횡단면도에 그리는 폭 — 관 중심에서 오른쪽 · 0 = 터파기 둘레만"),
    };
    private static readonly (string Key, string Label)[] StdFields =
    {
        ("StationInterval", "측점 간격(m)"),
    };

    private Border StdCard()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (key, label) in StdFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, TextAlignment = TextAlignment.Right };
            tb.TextChanged += (_, _) => { if (!_filling) _stdDirty = true; };
            _std[key] = tb;
            cell.Children.Add(tb);
            grid.Children.Add(cell);
        }
        var body = new StackPanel();
        body.Children.Add(grid);
        var checks = new WrapPanel();
        checks.Children.Add(_odDn);
        checks.Children.Add(_dist);
        foreach (var cb in new[] { _odDn, _dist }) cb.Click += (_, _) => _stdDirty = true;
        body.Children.Add(checks);
        var apply = new Button { Content = "적용", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "기준값을 이 노선에 저장" };
        apply.Click += (_, _) => ApplyStd(_std);
        return Card("기준값", body, apply);
    }

    private static double Get(Standards s, string key) => key switch
    {
        "SmoothBand" => s.SmoothBand, "CoverSmall" => s.CoverSmall, "CoverLarge" => s.CoverLarge, "Bedding" => s.Bedding,
        "ZoneTop" => s.ZoneTop, "Clearance" => s.Clearance, "SlopeSoil" => s.SlopeSoil, "SlopeWr" => s.SlopeWr,
        "SlopeRock" => s.SlopeRock, "FeatureNear" => s.FeatureNear, "XsecViewLeft" => s.XsecViewLeft, "XsecViewRight" => s.XsecViewRight, "DepthLimit" => s.DepthLimit, "StationInterval" => s.StationInterval, "PaveCutExtra" => s.PaveCutExtra,
        "ProfileHScale" => s.ProfileHScale, "JointAdjustDeg" => s.JointAdjustDeg,
        "AbsorbDegDcip" => s.AbsorbDegDcip, "AbsorbDegSp" => s.AbsorbDegSp, "SnapTol" => s.SnapTol, "BendGap" => s.BendGap,
        _ => 0,
    };

    private static void Put(Standards s, string key, double v)
    {
        switch (key)
        {
            case "SmoothBand": s.SmoothBand = Math.Clamp(v, 0.05, 10); break;
            case "CoverSmall": s.CoverSmall = Math.Clamp(v, 0, 20); break;
            case "CoverLarge": s.CoverLarge = Math.Clamp(v, 0, 20); break;
            case "Bedding": s.Bedding = Math.Clamp(v, 0, 2); break;
            case "ZoneTop": s.ZoneTop = Math.Clamp(v, 0, 2); break;
            case "Clearance": s.Clearance = Math.Clamp(v, 0, 5); break;
            case "SlopeSoil": s.SlopeSoil = Math.Clamp(v, 0, 5); break;
            case "SlopeWr": s.SlopeWr = Math.Clamp(v, 0, 5); break;
            case "SlopeRock": s.SlopeRock = Math.Clamp(v, 0, 5); break;
            case "DepthLimit": s.DepthLimit = Math.Clamp(v, 0, 50); break;
            case "FeatureNear": s.FeatureNear = Math.Clamp(v, 0, 10); break;
            case "XsecViewLeft": s.XsecViewLeft = Math.Clamp(v, 0, 100); break;
            case "XsecViewRight": s.XsecViewRight = Math.Clamp(v, 0, 100); break;
            case "StationInterval": s.StationInterval = Math.Clamp(v, 1, 200); break;
            case "PaveCutExtra": s.PaveCutExtra = Math.Clamp(v, 0, 2); break;
            case "ProfileHScale": s.ProfileHScale = Math.Clamp(v, 50, 20000); break;
            case "JointAdjustDeg": s.JointAdjustDeg = Math.Clamp(v, 0, 11.25); break;
            case "AbsorbDegDcip": s.AbsorbDegDcip = Math.Clamp(v, 0, 5.625); break;
            case "AbsorbDegSp": s.AbsorbDegSp = Math.Clamp(v, 0, 5.625); break;
            case "SnapTol": s.SnapTol = Math.Clamp(v, 0, 1000); break;
            case "BendGap": s.BendGap = Math.Clamp(v, 0.1, 50); break;
        }
    }

    /// <summary>칸의 값을 이 노선의 기준값에 저장한다(boxes = 기준값 칸 또는 평면 창의 매개변수 칸). 저장했으면 true.</summary>
    /// <summary>«포장을 안 그린 곳»의 지표를 이 노선에 저장하고 단면 · 평면 표시를 다시 그린다.</summary>
    private void SaveBaseSurface()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null || doc.Database.UnmanagedObject != _dataDb) return;
        try
        {
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) return;
                route.Std.DefaultSurface = (SurfaceKind)Math.Clamp(_fBase.SelectedIndex, 0, 3);
                PipeStore.Save(doc.Database, route);
            }
            Send("DHPIPEMARKS");
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[현황] 기본 지표 못 씀 — " + ex.Message);
        }
    }

    private bool ApplyStd(Dictionary<string, TextBox> boxes)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return false; }
        // 창의 자료가 다른 도면 것이면 쓰지 않는다(도면을 바꾼 뒤 새로 고침이 안 됐을 때 — 검토 보통)
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return false; }
        try
        {
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return false; }
                foreach (var (key, tb) in boxes)
                {
                    string t = tb.Text.Trim().Replace(',', '.');
                    if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) Put(route.Std, key, v);
                }
                if (ReferenceEquals(boxes, _par) && PipeStage.BendInPlan)
                {
                    route.Std.Joint = _joint.SelectedIndex == 1 ? JointKind.Tyton : JointKind.KpMechanical;
                    route.Std.Allow90InSplit = _allow90.IsChecked == true;
                }
                if (ReferenceEquals(boxes, _std))
                {
                    route.Std.OdEqualsDn = _odDn.IsChecked == true;
                    route.Std.Use = _dist.IsChecked == true ? PipeUse.Distribution : PipeUse.Transmission;
                }
                PipeStore.Save(doc.Database, route);
            }
            PipeLog.Line("[기준값] 적용");
            _stdDirty = false;
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 [적용]");
            PipeLog.Line("[기준값] 못 씀 — " + ex.Message);
            return false;
        }
        Refresh(true);
        return true;
    }

    private void FillStd(Standards s)
    {
        // 사용자가 적어 놓고 아직 [적용] 안 한 값은 덮지 않는다(노선이 바뀌면 새 노선 값으로) — 검토 낮음
        string who = _routeData?.AlignHandle ?? "";
        if (_stdDirty && who == _stdFor) return;
        _stdFor = who;
        _filling = true;
        try
        {
            foreach (var (key, _) in StdFields) _std[key].Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _par) tb.Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _xstd) tb.Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _lbl) tb.Text = LabelFormat.Of(s.Labels, key);
            _snapOn.IsChecked = s.BendSnap; _snapOff.IsChecked = !s.BendSnap;
            _joint.SelectedIndex = s.Joint == JointKind.Tyton ? 1 : 0;
            _smallBend.IsChecked = s.SmallBendByJoints;
            _pRef.SelectedIndex = Math.Clamp(s.ProfileRef, 0, 2);
            _pCover.Text = s.CoverSmall.ToString("0.##", CultureInfo.InvariantCulture);
            _pBand.Text = s.SmoothBand.ToString("0.##", CultureInfo.InvariantCulture);
            _scaleAuto.IsChecked = s.ScaleAuto;
            _fBase.SelectedIndex = Math.Clamp((int)s.DefaultSurface, 0, 3);
            _pAvoid.IsChecked = s.AvoidObstacles;
            if (!_pClear.IsKeyboardFocusWithin) _pClear.Text = s.ObstacleClearance.ToString("0.##", CultureInfo.InvariantCulture);
            _allow90.IsChecked = s.Allow90InSplit;
            _odDn.IsChecked = s.OdEqualsDn;
            _dist.IsChecked = s.Use == PipeUse.Distribution;
        }
        finally { _filling = false; }
        _stdDirty = false;
    }
}
