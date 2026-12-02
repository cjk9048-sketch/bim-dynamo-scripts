using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «관망해석을 Civil 3D 안에서 — 기존 관은 부적절한 관로를, 신설은 해석이 OK 인 노선을 실시설계»]
/// 관망해석 창 — 위에서 아래로 한 단계씩: ① 관 ② 수요 ③ 공급 점 ④ 검증 · 보정 ⑤ 해석. 오른쪽 = 검증 목록 / 관 · 절점 결과(줄을 누르면 도면이 그 자리로).
/// 명령(DHPIPENET) 안에서 뜨는 창이라 도면을 바로 고친다. 도면에서 찍는 동안은 창이 잠깐 숨는다.
/// </summary>
internal sealed class HydroWindow : Window
{
    private readonly Document? _docOrNull;
    private Document _doc => _docOrNull!;
    private readonly HydroProject _p;
    private RawNet _raw = new();                 // 지금 관망(불러온 것 + 신설 노선 · 보정 반영)
    private NetRepair.Built? _built;
    private HydroResult? _res;
    private List<HydroCriteria.Verdict>? _verdicts;
    private List<NetIssue> _issues = new();
    private double _scale = 1000;

    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _pipeSum = PipeUi.Note(""), _meterSum = PipeUi.Note(""), _srcSum = PipeUi.Note(""), _checkSum = PipeUi.Note(""), _runSum = PipeUi.Note("");
    private readonly ComboBox _diaField = Combo(120), _keyField = Combo(120), _useKey = Combo(110), _useVal = Combo(110), _useUnit = Combo(84);
    private readonly TextBox _defDia = Box("150", "레이어 이름에 관경 숫자가 없는 선의 관경(mm)"), _factor = Box("1.0", "사용량에 곱하는 값(시간계수 = 계획시간최대 ÷ 평균)"),
        _demand = Box("1.0", "찍는 자리의 수요량(L/s)"), _head = Box("60", "공급 점의 수두(m · 수위 표고)"),
        _tol = Box("0.01", "오차범위(m) — 이보다 가까우면 같은 점"), _gap = Box("1", "보정범위(m) — 끝이 이 안에서 벌어져 있으면 붙임"), _iso = Box("5", "독립 관로로 보는 덩어리의 관 수(이하)"),
        _pMin = Box("15", "최소 압력(m)"), _pMax = Box("70", "최대 압력(m)"), _vMax = Box("3.0", "최대 유속(m/s)"), _grad = Box("0", "허용 동수경사(m/km) — 0 = 안 봄"), _depth = Box("1.5", "기존 관의 관 중심 깊이(m) — 절점 표고 = 지반 − 이 값");
    private readonly CheckBox _routes = new() { Content = "신설 노선 포함", Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 0, 6) },
        _join = new() { Content = "엇갈린 곳도 잇기", Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 0, 6), ToolTip = "가운데끼리 엇갈린 관을 이어진 것으로 봄 — 위아래로 지나가는 관일 수 있으니 확인 뒤에" };
    private readonly StackPanel _rows = new();
    private readonly TextBlock _listTitle = new() { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(2, 0, 0, 8) };
    private string _shpPipes = "", _shpMeters = "", _usagePath = "";
    private List<string[]> _usageRows = new();

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private static TextBox Box(string text, string tip) => new() { Text = text, Width = 56, Height = 26, TextAlignment = System.Windows.TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = tip };
    private static double Num(TextBox b, double fallback) => double.TryParse(b.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

    internal static void ShowIt(Document doc)
    {
        var w = new HydroWindow(doc);
        AcadApp.ShowModalWindow(w);
    }

    /// <summary>화면 밖 그리기 · 시험용 — 도면 없이 창의 모습만(자료를 넣어 줄 수 있다).</summary>
    internal static HydroWindow Make(HydroProject? sample = null) => new(null, sample);

    private HydroWindow(Document? doc, HydroProject? sample = null)
    {
        _docOrNull = doc;
        _p = doc != null ? HydroOps.Load(doc.Database) : sample ?? new HydroProject();
        try { if (doc != null) _scale = Math.Max(1, PipeStore.Current(doc.Database)?.Std.ProfileHScale ?? 1000); } catch { }
        Title = "관망해석";
        Width = 1240; Height = 820; MinWidth = 900; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Button B(string text, string tip, Action run, bool primary = false) { var b = PipeUi.Btn(text, tip, () => Safe(run), primary); b.Height = 28; b.Padding = new Thickness(11, 0, 11, 0); return b; }
        WrapPanel Row(params UIElement[] items) { var w = new WrapPanel(); foreach (var e in items) w.Children.Add(e); return w; }

        // ① 관
        var c1 = new StackPanel();
        c1.Children.Add(Row(B("SHP 고르기", "기존 관의 선 SHP — 고른 뒤 관경 칸을 정하고 [넣기]", PickPipeShp), PipeUi.Lab("관경 칸"), _diaField, B("넣기", "고른 SHP 의 관을 넣음(조각마다 관 하나)", AddPipeShp, true)));
        c1.Children.Add(Row(B("도면에서 고르기", "도면의 선 · 폴리선을 골라 관으로 — 관경은 레이어 이름의 숫자(없으면 오른쪽 값)", PickEntities), PipeUi.Lab("기본 관경"), _defDia, B("모두 지우기", "불러온 관을 모두 지움(신설 노선은 그대로)", ClearPipes)));
        _routes.IsChecked = _p.IncludeRoutes;
        _routes.Click += (_, _) => { _p.IncludeRoutes = _routes.IsChecked == true; Rebuild(); };
        c1.Children.Add(_routes);
        c1.Children.Add(_pipeSum);

        // ② 수요
        var c2 = new StackPanel();
        c2.Children.Add(Row(B("계량기 SHP", "급수 계량기의 점 SHP", PickMeterShp), PipeUi.Lab("수용가번호 칸"), _keyField, B("넣기", "계량기를 넣음", AddMeters, true)));
        foreach (string u in new[] { "㎥/월", "㎥/일", "L/s" }) _useUnit.Items.Add(u);
        _useUnit.SelectedIndex = 0;
        c2.Children.Add(Row(B("사용량 엑셀", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV", PickUsage), PipeUi.Lab("번호"), _useKey, PipeUi.Lab("사용량"), _useVal));
        c2.Children.Add(Row(PipeUi.Lab("단위"), _useUnit, PipeUi.Lab("시간계수"), _factor, B("적용", "계량기마다 수용가번호로 사용량을 찾아 수요량(L/s)으로", ApplyUsage, true)));
        c2.Children.Add(Row(PipeUi.Lab("수요량(L/s)"), _demand, B("수요점 찍기", "신설 관 — 자리를 찍고 그 자리에 수요량을 넣음(여러 번 · Enter 로 끝)", PickDemand), B("도로 받기", "관망 범위의 도로 중심선을 받음 — 계량기를 앞 도로의 관에 잇는 데 씀", FetchRoads)));
        c2.Children.Add(_meterSum);

        // ③ 공급 점
        var c3 = new StackPanel();
        c3.Children.Add(Row(PipeUi.Lab("수두(m)"), _head, B("공급 점 찍기", "배수지 · 수원 자리를 찍음 — 가장 가까운 절점이 수두 고정 점", PickSource, true), B("지우기", "공급 점을 모두 지움", () => { _p.Sources.Clear(); Rebuild(); })));
        c3.Children.Add(_srcSum);

        // ④ 검증 · 보정
        var c4 = new StackPanel();
        _tol.Text = _p.Options.Tol.ToString("0.###", CultureInfo.InvariantCulture); _gap.Text = _p.Options.Gap.ToString("0.###", CultureInfo.InvariantCulture); _iso.Text = _p.Options.IsolatedMax.ToString(CultureInfo.InvariantCulture);
        _join.IsChecked = _p.Options.JoinCross;
        c4.Children.Add(Row(PipeUi.Lab("오차범위"), _tol, PipeUi.Lab("보정범위"), _gap, PipeUi.Lab("독립 관로"), _iso));
        c4.Children.Add(_join);
        c4.Children.Add(Row(B("검증", "관망의 오류를 찾음 — 길이 0 · 겹침 · 안 나뉨 · 벌어진 끝 · 엇갈림 · 독립 관로 · 관경 없음", () => { Check(); ShowIssues(); }, true),
            B("자동 보정", "고칠 수 있는 것을 고침 — 겹침 지우기 → 길이 0 지우기 → 벌어진 끝 붙이기 → 연결 자리에서 나누기 → 독립 관로 지우기", AutoFix)));
        c4.Children.Add(_checkSum);

        // ⑤ 해석
        var c5 = new StackPanel();
        _pMin.Text = _p.Criteria.MinPressure.ToString("0.##", CultureInfo.InvariantCulture); _pMax.Text = _p.Criteria.MaxPressure.ToString("0.##", CultureInfo.InvariantCulture);
        _vMax.Text = _p.Criteria.MaxVelocity.ToString("0.##", CultureInfo.InvariantCulture); _grad.Text = _p.Criteria.MaxGradient.ToString("0.##", CultureInfo.InvariantCulture);
        _depth.Text = _p.Depth.ToString("0.##", CultureInfo.InvariantCulture);
        c5.Children.Add(Row(PipeUi.Lab("압력(m) 최소"), _pMin, PipeUi.Lab("최대"), _pMax, PipeUi.Lab("유속(m/s) 최대"), _vMax));
        c5.Children.Add(Row(PipeUi.Lab("동수경사(m/km)"), _grad, PipeUi.Lab("관 깊이(m)"), _depth));
        c5.Children.Add(Row(B("해석 실행", "EPANET 으로 정상 상태 해석 — 결과를 도면에 색으로(적합 초록 · 부적합 빨강)", Run, true),
            B("관 결과", "관마다 유량 · 유속 · 손실", () => ShowPipes(false)), B("부적합만", "기준에 안 맞는 관 · 절점만", () => ShowPipes(true)), B("절점 결과", "절점마다 수두 · 압력", ShowNodes)));
        c5.Children.Add(_runSum);

        var left = new StackPanel();
        left.Children.Add(PipeUi.CardOf("① 관 — 기존 관 · 신설 노선", c1));
        left.Children.Add(PipeUi.CardOf("② 수요 — 계량기 · 사용량 · 수요점", c2, new Thickness(0, 8, 0, 0)));
        left.Children.Add(PipeUi.CardOf("③ 공급 점 — 배수지 · 수원", c3, new Thickness(0, 8, 0, 0)));
        left.Children.Add(PipeUi.CardOf("④ 검증 · 보정", c4, new Thickness(0, 8, 0, 0)));
        left.Children.Add(PipeUi.CardOf("⑤ 해석 · 판정", c5, new Thickness(0, 8, 0, 0)));
        var leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 6, 0) };

        var rightBody = new DockPanel();
        DockPanel.SetDock(_listTitle, Dock.Top);
        rightBody.Children.Add(_listTitle);
        rightBody.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        var right = PipeUi.CardFill("목록 — 줄을 누르면 도면이 그 자리로", rightBody);

        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(560), MinWidth = 420 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
        mid.Children.Add(leftScroll);
        var split = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(split, 1); mid.Children.Add(split);
        Grid.SetColumn(right, 2); mid.Children.Add(right);
        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 8) };
        root.Children.Add(mid);

        var close = PipeUi.Btn("닫기", "창 닫기 — 자료는 도면에 저장됨", Close);
        PipeUi.Shell(this, "관망해석", "관 → 수요 → 공급 점 → 검증 · 보정 → 해석", root, _state, close);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch { }
        Closed += (_, _) => { ReadOptions(); if (_docOrNull != null) HydroOps.Save(_doc.Database, _p); };
        Rebuild(draw: false);
    }

    // ───────────────────────────────────────────────────────── 공통
    private void Say(string msg, bool warn = false) { _state.Text = msg; _state.Foreground = warn ? PipeUi.Warn : PipeUi.Sub; PipeLog.Line("[관망] " + msg); }

    private void Safe(Action run)
    {
        try { run(); }
        catch (System.Exception ex) { Say("못 함 — " + ex.Message, true); }
    }

    private void ReadOptions()
    {
        _p.Options.Tol = Math.Clamp(Num(_tol, 0.01), 0.0001, 1);
        _p.Options.Gap = Math.Clamp(Num(_gap, 1), _p.Options.Tol, 20);
        _p.Options.IsolatedMax = (int)Math.Clamp(Num(_iso, 5), 0, 1000);
        _p.Options.JoinCross = _join.IsChecked == true;
        _p.Criteria.MinPressure = Num(_pMin, 15); _p.Criteria.MaxPressure = Num(_pMax, 70);
        _p.Criteria.MaxVelocity = Num(_vMax, 3); _p.Criteria.MaxGradient = Math.Max(0, Num(_grad, 0));
        _p.Depth = Math.Clamp(Num(_depth, 1.5), 0, 20);
    }

    /// <summary>지금 자료로 관망(불러온 관 + 신설 노선)을 다시 모으고 요약 글 · 도면을 고친다. 해석 결과는 버린다(자료가 바뀌었다).</summary>
    private void Rebuild(bool draw = true)
    {
        ReadOptions();
        _raw = _p.ToRaw();
        int nRoute = 0;
        if (_p.IncludeRoutes && _docOrNull != null) { var rp = HydroOps.RoutePipes(_doc.Database); nRoute = rp.Count; _raw.Pipes.AddRange(rp); }
        _built = null; _res = null; _verdicts = null;
        int noDia = _raw.Pipes.Count(q => q.DiaMm < 1);
        _pipeSum.Text = $"기존 관 {_p.Pipes.Count:N0}개({_p.Pipes.Sum(q => q.Length):N0} m) · 신설 노선 {nRoute}개" + (noDia > 0 ? $" · 관경 없음 {noDia}개" : "");
        int noUse = _p.Meters.Count(m => m.NoUsage);
        _meterSum.Text = $"계량기 · 수요점 {_p.Meters.Count:N0}개 · 수요 합 {_p.Meters.Sum(m => m.Demand):0.###} L/s" + (noUse > 0 ? $" · 사용량 없음 {noUse}개" : "") + $" · 도로 {_p.Roads.Count:N0}줄";
        _srcSum.Text = _p.Sources.Count == 0 ? "공급 점 없음 → 하나 이상 찍기" : string.Join(" · ", _p.Sources.Select(s => $"{s.Label} H={s.Head:0.#}"));
        _runSum.Text = "";
        if (draw) Redraw();
    }

    private void Redraw()
    {
        if (_docOrNull == null) return;
        try { HydroOps.Draw(_doc, _raw, _built, _res, _verdicts, _issues, _scale); _doc.Editor.UpdateScreen(); }
        catch (System.Exception ex) { PipeLog.Line("[관망] 그리기 — " + ex.Message); }
    }

    private static string? OpenFile(string title, string filter)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    private static void Fill(ComboBox box, IEnumerable<string> names, params string[] guess)
    {
        box.Items.Clear();
        foreach (string n in names) box.Items.Add(n);
        int pick = -1;
        foreach (string g in guess) { for (int i = 0; i < box.Items.Count && pick < 0; i++) if (((string)box.Items[i]).Contains(g, StringComparison.OrdinalIgnoreCase)) pick = i; }
        box.SelectedIndex = pick >= 0 ? pick : box.Items.Count > 0 ? 0 : -1;
    }

    // ───────────────────────────────────────────────────────── ① 관
    private void PickPipeShp()
    {
        string? path = OpenFile("기존 관 SHP(선)", "SHP (*.shp)|*.shp");
        if (path == null) return;
        _shpPipes = path;
        Fill(_diaField, ShapeFile.ReadFields(path), "구경", "관경", "DIA", "PIPE_D", "D_");
        Say($"{Path.GetFileName(path)} — 관경 칸을 확인하고 [넣기]");
    }

    private void AddPipeShp()
    {
        if (_shpPipes.Length == 0) { Say("SHP 를 먼저 고르기", true); return; }
        var shp = ShapeFile.Read(_shpPipes, 2000000);
        if (!shp.IsLine) { Say("선 SHP 아님 → 관로 선 SHP", true); return; }
        var list = NetImport.Pipes(shp, _diaField.SelectedItem as string ?? "");
        _p.Pipes.AddRange(list);
        Say($"관 {list.Count:N0}개 넣음(관경 없음 {list.Count(q => q.DiaMm < 1)}개 · 여러 조각 {list.Count(q => q.FromMulti)}개)");
        Rebuild();
        ZoomAll();
    }

    private void PickEntities()
    {
        using (_doc.Editor.StartUserInteraction(this))
        {
            var opt = new PromptSelectionOptions { MessageForAdding = "\n관으로 넣을 선 · 폴리선 고르기: " };
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE") });
            var r = _doc.Editor.GetSelection(opt, filter);
            if (r.Status != PromptStatus.OK) return;
            var list = HydroOps.FromEntities(_doc.Database, r.Value.GetObjectIds(), Num(_defDia, 150));
            _p.Pipes.AddRange(list);
            Say($"도면에서 관 {list.Count:N0}개 넣음");
        }
        Rebuild();
    }

    private void ClearPipes() { _p.Pipes.Clear(); _issues.Clear(); Rebuild(); Say("불러온 관을 모두 지움"); }

    private void ZoomAll()
    {
        if (_raw.Pipes.Count == 0) return;
        double x0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.X)), x1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.X)), y0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.Y)), y1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.Y));
        HydroOps.ZoomTo(_doc, (x0 + x1) / 2, (y0 + y1) / 2, Math.Max(x1 - x0, y1 - y0) * 0.6 + 10);
    }

    // ───────────────────────────────────────────────────────── ② 수요
    private void PickMeterShp()
    {
        string? path = OpenFile("급수 계량기 SHP(점)", "SHP (*.shp)|*.shp");
        if (path == null) return;
        _shpMeters = path;
        Fill(_keyField, ShapeFile.ReadFields(path), "수용가", "CUST", "수전", "번호");
        Say($"{Path.GetFileName(path)} — 수용가번호 칸을 확인하고 [넣기]");
    }

    private void AddMeters()
    {
        if (_shpMeters.Length == 0) { Say("계량기 SHP 를 먼저 고르기", true); return; }
        var shp = ShapeFile.Read(_shpMeters, 2000000);
        if (shp.IsLine) { Say("점 SHP 아님 → 계량기 점 SHP", true); return; }
        var list = NetImport.Meters(shp, _keyField.SelectedItem as string ?? "");
        foreach (var m in list) m.NoUsage = true;
        _p.Meters.AddRange(list);
        Say($"계량기 {list.Count:N0}개 넣음 → [사용량 엑셀] 로 수요량 넣기");
        Rebuild();
    }

    private void PickUsage()
    {
        string? path = OpenFile("사용량 표", "엑셀 · CSV (*.xls;*.xlsx;*.csv)|*.xls;*.xlsx;*.csv");
        if (path == null) return;
        _usagePath = path;
        _usageRows = NetImport.ReadTable(path);
        var names = NetImport.Header(_usageRows).Names.Where(n => n.Length > 0).ToList();
        Fill(_useKey, names, "수용가", "번호");
        Fill(_useVal, names, "사용량", "수량", "㎥", "m3");
        Say($"{Path.GetFileName(path)} — {_usageRows.Count:N0}줄 · 번호 칸 · 사용량 칸 · 단위를 확인하고 [적용]");
    }

    private void ApplyUsage()
    {
        if (_usageRows.Count == 0) { Say("사용량 엑셀을 먼저 고르기", true); return; }
        var keyed = _p.Meters.Where(m => m.Key.Length > 0).ToList();
        if (keyed.Count == 0) { Say("수용가번호가 있는 계량기 없음 → [계량기 SHP]", true); return; }
        var unit = _useUnit.SelectedIndex switch { 1 => UsageUnit.M3PerDay, 2 => UsageUnit.Lps, _ => UsageUnit.M3PerMonth };
        var (found, missing) = NetImport.ApplyUsage(keyed, _usageRows, _useKey.SelectedItem as string ?? "", _useVal.SelectedItem as string ?? "", unit, Math.Max(0, Num(_factor, 1)));
        Say($"사용량 적용 — 찾음 {found:N0} · 못 찾음 {missing:N0} · 수요 합 {_p.Meters.Sum(m => m.Demand):0.###} L/s", missing > 0);
        Rebuild();
    }

    private void PickDemand()
    {
        double q = Math.Max(0, Num(_demand, 1));
        int n = 0;
        using (_doc.Editor.StartUserInteraction(this))
            while (true)
            {
                var r = _doc.Editor.GetPoint(new PromptPointOptions($"\n수요점 자리({q:0.###} L/s) <Enter = 끝>: ") { AllowNone = true });
                if (r.Status != PromptStatus.OK) break;
                var w = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
                _p.Meters.Add(new RawMeter { At = new P2(w.X, w.Y), Demand = q });
                n++;
            }
        if (n > 0) { Say($"수요점 {n}개({q:0.###} L/s 씩) 넣음"); Rebuild(); }
    }

    private void FetchRoads()
    {
        if (_raw.Pipes.Count == 0) { Say("관이 먼저 있어야 범위를 앎", true); return; }
        double x0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.X)) - 100, x1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.X)) + 100, y0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.Y)) - 100, y1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.Y)) + 100;
        string cs = "";
        try { cs = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(_doc.Database).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; } catch { }
        var (roads, note) = HydroOps.FetchRoads(x0, y0, x1, y1, HydroOps.EpsgOf(cs));
        if (roads.Count == 0) { Say("도로 못 받음 — " + note, true); return; }
        _p.Roads = roads;
        Say($"도로 중심선 {roads.Count:N0}줄 받음" + (cs.Length == 0 ? " · 도면 좌표계 미지정 → 중부원점으로 봄" : ""));
        Rebuild();
    }

    // ───────────────────────────────────────────────────────── ③ 공급 점
    private void PickSource()
    {
        using (_doc.Editor.StartUserInteraction(this))
        {
            var r = _doc.Editor.GetPoint("\n공급 점(배수지 · 수원) 자리: ");
            if (r.Status != PromptStatus.OK) return;
            var w = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
            _p.Sources.Add(new RawSource { At = new P2(w.X, w.Y), Head = Num(_head, 60), Label = "배수지" + (_p.Sources.Count + 1) });
        }
        Rebuild();
        Say($"공급 점 {_p.Sources.Count}개");
    }

    // ───────────────────────────────────────────────────────── ④ 검증 · 보정
    /// <summary>화면 밖 그리기 · 시험용 — 검증 목록을 띄운 모습.</summary>
    internal void DemoCheck() { Check(); ShowIssues(); }

    private void Check()
    {
        ReadOptions();
        _issues = NetRepair.Check(_raw, _p.Options);
        var by = _issues.GroupBy(i => i.Kind).OrderBy(g => g.Key).Select(g => $"{NameOf(g.Key)} {g.Count():N0}");
        _checkSum.Text = _issues.Count == 0 ? "오류 없음" : string.Join(" · ", by);
        Say(_issues.Count == 0 ? "검증 — 오류 없음" : $"검증 — {_issues.Count:N0}건(고칠 수 있는 것 {_issues.Count(i => i.Fixable):N0})", _issues.Count > 0);
        Redraw();
    }

    private void AutoFix()
    {
        ReadOptions();
        // 신설 노선은 고치지 않는다(설계자가 그린 것) — 불러온 관만 보정하되, 노선과 닿는 자리에서는 불러온 관을 나눈다
        var done = NetRepair.Fix(_raw, _p.Options);
        _p.TakePipes(_raw);
        string what = done.Count == 0 ? "고칠 것 없음" : string.Join(" · ", done.Select(kv => $"{NameOf(kv.Key)} {kv.Value:N0}"));
        Rebuild(draw: false);
        Check();
        ShowIssues();
        Say("자동 보정 — " + what);
    }

    private static string NameOf(NetCheck k) => k switch
    {
        NetCheck.ShortPipe => "길이 0", NetCheck.Duplicate => "겹침", NetCheck.MultiPart => "여러 조각", NetCheck.Unsplit => "안 나뉨", NetCheck.Gap => "벌어진 끝",
        NetCheck.Cross => "엇갈림", NetCheck.Isolated => "독립 관로", NetCheck.NoDia => "관경 없음", NetCheck.MeterFar => "먼 계량기", _ => k.ToString(),
    };

    // ───────────────────────────────────────────────────────── ⑤ 해석
    private void Run()
    {
        ReadOptions();
        using var tr = _doc.Database.TransactionManager.StartTransaction();
        var elev = HydroOps.ElevFunc(_doc.Database, tr, _p);
        _built = NetRepair.Build(_raw, _p.Options, elev, _p.Depth);
        tr.Commit();
        var bad = _built.Net.Validate();
        if (bad.Any(i => i.Fatal))
        {
            _res = null; _verdicts = null;
            Say("해석 못 함 — " + string.Join(" · ", bad.Where(i => i.Fatal).Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)) + (bad.Count(i => i.Fatal) > 3 ? $" 외 {bad.Count(i => i.Fatal) - 3}건" : "") + " → [검증] · [자동 보정]", true);
            Redraw();
            return;
        }
        string work = Path.Combine(Path.GetTempPath(), "dhpipe-hydro");
        _res = HydroRunner.Run(_built.Net, HydroOps.RunnerPath(), work);
        if (!_res.Ok) { _verdicts = null; Say("해석 실패 — " + _res.Error, true); Redraw(); return; }
        _verdicts = _p.Criteria.Judge(_built.Net, _res);
        int badP = _verdicts.Count(v => v.IsPipe && !v.Ok), badN = _verdicts.Count(v => !v.IsPipe && !v.Ok);
        double pmin = _res.Nodes.Where(kv => _built.Net.Node(kv.Key)?.Kind == HydroNodeKind.Junction).Select(kv => kv.Value.Pressure).DefaultIfEmpty(0).Min();
        double vmax = _res.Pipes.Values.Select(o => Math.Abs(o.Velocity)).DefaultIfEmpty(0).Max();
        _runSum.Text = $"관 {_built.Net.Pipes.Count:N0} · 절점 {_built.Net.Nodes.Count:N0} · 수요 {_built.DemandTotal:0.###} L/s · 최소 압력 {pmin:0.0} m · 최대 유속 {vmax:0.00} m/s"
            + (_built.Notes.Count > 0 ? "\n" + string.Join(" · ", _built.Notes) : "") + (_res.Warnings.Count > 0 ? "\n" + string.Join(" · ", _res.Warnings.Take(3)) : "");
        Say(badP + badN == 0 ? "해석 끝 — 모두 기준 안" : $"해석 끝 — 부적합 관 {badP:N0} · 절점 {badN:N0}", badP + badN > 0);
        Redraw();
        ShowPipes(badP + badN > 0);
    }

    // ───────────────────────────────────────────────────────── 목록
    private void ListRows(string title, string[] heads, double[] widths, IEnumerable<(string[] Cells, P2 At, bool Bad)> rows, int total)
    {
        _rows.Children.Clear();
        _listTitle.Text = title;
        Grid Line(string[] cells, Brush ink, bool bold)
        {
            var g = new Grid();
            for (int c = 0; c < widths.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });
            for (int c = 0; c < cells.Length && c < widths.Length; c++)
            {
                var t = new TextBlock { Text = cells[c], Foreground = ink, FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(t, c); g.Children.Add(t);
            }
            return g;
        }
        _rows.Children.Add(new Border { Child = Line(heads, PipeUi.Sub, true), Padding = new Thickness(0, 4, 0, 6), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
        int shown = 0;
        foreach (var (cells, at, bad) in rows)
        {
            if (shown++ >= 600) break;
            var row = new Border { Child = Line(cells, bad ? PipeUi.Warn : PipeUi.Ink, false), Padding = new Thickness(0, 5, 0, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            row.MouseEnter += (_, _) => row.Background = PipeUi.Tint;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => { if (_docOrNull == null) return; HydroOps.ZoomTo(_doc, at.X, at.Y, Math.Max(30, _scale * 0.06)); _doc.Editor.UpdateScreen(); };
            _rows.Children.Add(row);
        }
        if (total > 600) _rows.Children.Add(PipeUi.Note($"… {total - 600:N0}줄 더 있음(처음 600줄만 보임)"));
        if (total == 0) _rows.Children.Add(PipeUi.Note("없음"));
    }

    private void ShowIssues()
    {
        var list = _issues.OrderBy(i => i.Kind).ToList();
        ListRows($"검증 목록 — {list.Count:N0}건", new[] { "종류", "관", "내용", "보정" }, new[] { 90.0, 60, 330, 60 },
            list.Select(i => (new[] { NameOf(i.Kind), i.Pipe >= 0 ? (i.Pipe + 1).ToString(CultureInfo.InvariantCulture) : "-", i.Text, i.Fixable ? "자동" : "확인" }, i.At, !i.Fixable)), list.Count);
    }

    private P2 MidOf(int rawIndex)
    {
        var p = _raw.Pipes[rawIndex];
        var a = p.Pts[(p.Pts.Count - 1) / 2]; var b = p.Pts[(p.Pts.Count - 1) / 2 + 1];
        return new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }

    private void ShowPipes(bool onlyBad)
    {
        if (_built == null || _res == null || _verdicts == null) { Say("해석 결과 없음 → [해석 실행]", true); return; }
        var why = _verdicts.ToDictionary(v => (v.IsPipe ? "P:" : "N:") + v.Id, v => v.Why);
        var rows = new List<(string[], P2, bool)>();
        for (int i = 0; i < _built.Net.Pipes.Count; i++)
        {
            var p = _built.Net.Pipes[i];
            if (!_res.Pipes.TryGetValue(p.Id, out var o)) continue;
            string w = why.TryGetValue("P:" + p.Id, out string? s) ? s : "";
            if (onlyBad && w.Length == 0) continue;
            double grad = p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0;
            rows.Add((new[] { p.Id, p.Existing ? "기존" : "신설", $"D{p.DiaMm:0}", p.Length.ToString("0.0", CultureInfo.InvariantCulture), Math.Abs(o.Flow).ToString("0.00", CultureInfo.InvariantCulture),
                Math.Abs(o.Velocity).ToString("0.00", CultureInfo.InvariantCulture), grad.ToString("0.0", CultureInfo.InvariantCulture), w }, MidOf(_built.PipeOf[i]), w.Length > 0));
        }
        if (onlyBad)
            foreach (var n in _built.Net.Nodes)
                if (why.TryGetValue("N:" + n.Id, out string? s) && s.Length > 0 && _res.Nodes.TryGetValue(n.Id, out var o))
                    rows.Add((new[] { n.Id, "절점", "", "", "", "", "", s }, new P2(n.X, n.Y), true));
        ListRows(onlyBad ? $"부적합 — {rows.Count:N0}건" : $"관 결과 — {rows.Count:N0}개", new[] { "이름", "구분", "관경", "길이 m", "유량 L/s", "유속 m/s", "경사 m/km", "판정" }, new[] { 64.0, 46, 54, 64, 70, 70, 76, 220 }, rows, rows.Count);
    }

    private void ShowNodes()
    {
        if (_built == null || _res == null || _verdicts == null) { Say("해석 결과 없음 → [해석 실행]", true); return; }
        var why = _verdicts.Where(v => !v.IsPipe).ToDictionary(v => v.Id, v => v.Why);
        var rows = new List<(string[], P2, bool)>();
        foreach (var n in _built.Net.Nodes)
        {
            if (!_res.Nodes.TryGetValue(n.Id, out var o)) continue;
            string w = why.TryGetValue(n.Id, out string? s) ? s : "";
            rows.Add((new[] { n.Id, n.Kind == HydroNodeKind.Reservoir ? "공급" : "절점", n.Elev.ToString("0.00", CultureInfo.InvariantCulture), n.Demand.ToString("0.000", CultureInfo.InvariantCulture),
                o.Head.ToString("0.00", CultureInfo.InvariantCulture), o.Pressure.ToString("0.0", CultureInfo.InvariantCulture), w }, new P2(n.X, n.Y), w.Length > 0));
        }
        ListRows($"절점 결과 — {rows.Count:N0}개", new[] { "이름", "구분", "표고 m", "수요 L/s", "수두 m", "압력 m", "판정" }, new[] { 64.0, 50, 70, 76, 70, 66, 240 }, rows, rows.Count);
    }
}
