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

// PipePanel 의 한 부분: 도면에서 자료 모으기 · 창 채우기
internal sealed partial class PipePanel : UserControl
{
    // ---------------------------------------------------------------- 다시 읽기
    /// <summary>도면에서 읽어(Gather) 화면에 채운다(Fill). 명령이 도는 중이면 잠글 수 없어 다음 기회로 미룬다.</summary>
    internal void Refresh(bool manual = false)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            PanelData d;
            if (doc == null) { d = new PanelData { RouteText = "도면 없음" }; _dataDb = IntPtr.Zero; }
            else
            {
                // 전체 계산이 오래 걸리는 도면이면 저절로 하는 새로 고침은 가볍게(검토 보통 — 명령마다 화면이 멈추지 않게).
                // 가벼운 새로 고침 = 도면(지표면 · 선형 · 구역)을 읽지 않고 저장된 노선 값만 다시 보인다. 노선이나 도면이 바뀌면 전체로.
                IntPtr now = doc.Database.UnmanagedObject;
                bool sameDb = now == _dataDb;
                bool full = manual || !_light || !sameDb;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (doc.LockDocument()) d = Gather(doc, full, _routeData?.AlignHandle);
                if (!d.Light)
                {
                    // 그 도면의 첫 새로 고침에는 원지반을 처음 읽는 시간이 들어 있다 → 빠르기 판단에서 뺀다(중간 크기 도면이 가벼운 쪽에 머물지 않게)
                    bool slow = sameDb && sw.ElapsedMilliseconds > SlowMs;
                    if (slow != _light) PipeLog.Line($"[창] 새로 고침 {sw.ElapsedMilliseconds} ms → 저절로 하는 새로 고침 {(slow ? "가볍게" : "전체로")}");
                    _light = slow;
                }
                _dataDb = now;
            }
            Fill(d);
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[창] 새로 고침 못 함 — " + ex.Message);
        }
        finally { _busy = false; }
    }

    /// <summary>도면에서 창에 보일 것을 읽는다(Civil 을 만지는 곳은 여기뿐).</summary>
    private static PanelData Gather(Document doc, bool full, string? shownRoute = null)
    {
        var d = new PanelData();
        var db = doc.Database;
        // 노선(선형)을 도면에서 지웠으면 남은 평면 표시(측점 · 라벨)를 지운다 — 창이 다시 읽을 때마다 본다
        try { PlanOps.CleanOrphanMarks(db); } catch (System.Exception ex) { PipeLog.Line("[창] 남은 표시 정리 실패 — " + ex.Message); }
        var surfs = RouteBuilder.Surfaces(db);
        var route = PipeStore.Current(db);
        d.Route = route;
        var sid = route != null ? RouteBuilder.FindSurface(db, route, out _) : (surfs.Count == 1 ? surfs[0].Id : default);
        string sname = surfs.FirstOrDefault(s => s.Id == sid).Name ?? "";
        d.Surfaces = surfs.Select(x => x.Name).ToList();
        d.SurfCurrent = sname;
        d.SurfText = surfs.Count == 0 ? "원지반 없음 → [원지반 만들기]" : sname != "" ? "원지반 = " + sname : $"지표면 {surfs.Count}개 → 아래에서 고르기";
        if (route == null) { d.RouteText = "노선 없음 → [노선 만들기]"; return d; }
        if (!full && route.AlignHandle == shownRoute) { d.Light = true; return d; }
        Built? b = null;
        try { b = RouteBuilder.Build(db, route, needProfile: false); }
        catch (InvalidOperationException ex) { d.RouteText = $"«{route.Name}» · {ex.Message}"; }
        if (b == null) return d;
        d.SetRoute(route, b.Ctx.Plan.Length, b.Ctx.Plan.Deflections().Count, b.Ctx.Zones.Count, b.Notes);
        d.FeatText = Ops.ExistSummary(b.Ctx);
        try
        {
            // ★[JACK 1130] 굽은 점 목록 = 판정 엔진의 결과 · ⚠ 줄에는 [옮기기] · [나누기]와 미리보기 좌표를 함께 싣는다
            var pv = PlanOps.Vertices(db, route);
            foreach (var bp in BendPlan.Evaluate(route, new PlanLine(pv)))
            {
                var st = bp.Verdict.Status;
                if (!PipeStage.BendInPlan)
                {
                    // 평면 = 번호 · 측점 · 꺾인 각만(곡관은 종단 단계에서)
                    var plain = new BendRow { Text = $"IP.{bp.Ip}  No.{StationPlan.Name(bp.Sta, route.Std.StationInterval)}  {(bp.Deg > 0 ? "좌" : "우")} {Math.Abs(bp.Deg):0.0}°", Vertex = bp.Vertex, Key = bp.Key };
                    d.BendRows.Add(plain);
                    d.Bends.Add(plain.Text);
                    continue;
                }
                bool warn = st is BendStatus.Unresolved or BendStatus.NoData;
                var row = new BendRow
                {
                    Text = $"IP.{bp.Ip}  No.{StationPlan.Name(bp.Sta, route.Std.StationInterval)}  {(bp.Deg > 0 ? "좌" : "우")} {Math.Abs(bp.Deg):0.0}°  →  {(warn ? "⚠ " : "")}{bp.Verdict.Text}",
                    Warn = warn, Vertex = bp.Vertex, Key = bp.Key, Choice = bp.Choice,
                    Degs = FittingCatalog.Bends(bp.Pipe.Material, bp.Pipe.Dn).Select(x => x.Deg).ToList(),
                };
                if (st == BendStatus.Unresolved)
                {
                    var split = bp.Verdict.Splits.FirstOrDefault(x => x.Fits);
                    if (split != null)
                    {
                        var two = BendPlan.ApplySplit(pv, bp, split);
                        row.SplitText = split.Name;
                        row.SplitXy = new[] { two[bp.Vertex - 1].X, two[bp.Vertex - 1].Y, two[bp.Vertex].X, two[bp.Vertex].Y, two[bp.Vertex + 1].X, two[bp.Vertex + 1].Y, two[bp.Vertex + 2].X, two[bp.Vertex + 2].Y };
                    }
                    else row.SplitWhy = bp.Verdict.Splits.Count > 0 ? bp.Verdict.Splits[0].Name + ": " + bp.Verdict.Splits[0].Why : "맞는 짝 없음";
                    var mv = BendFix.Move(route, pv, bp.Vertex, route.Std.SnapTol, out string mwhy);
                    if (mv != null)
                    {
                        row.MoveText = $"{mv.Shift:0.00} m → {mv.Name}";
                        row.MoveXy = new[] { pv[bp.Vertex - 1].X, pv[bp.Vertex - 1].Y, mv.To.X, mv.To.Y, pv[bp.Vertex + 1].X, pv[bp.Vertex + 1].Y };
                    }
                    else row.MoveWhy = mwhy;
                }
                d.BendRows.Add(row);
                d.Bends.Add(row.Text);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 굽은 점 판정 — " + ex.Message); }
        try
        {
            // 종단의 곡관(수평 = 평면 꺾임 · 수직 = PVI 꺾임) — 가장 가까운 규격 · 수량
            if (!b.Ctx.Profile.IsEmpty)
            {
                var pm = BendLabel.List(route, b.Ctx.Plan, b.Ctx.Profile);
                foreach (var m in pm)
                {
                    string line = $"No.{StationPlan.Name(m.Sta, route.Std.StationInterval)}  {m.Title} {m.Deg:0.0}°  →  {m.Text}";
                    d.ProfBends.Add(line);
                    var (ok, res, lim) = BendLabel.Check(route, m);
                    d.ProfBendRows.Add(new ProfBendRow { Sta = m.Sta, Vertical = m.Vertical, Text = line, Ok = ok, Note = ok ? $"남는 각 {res:0.0}°" : $"남는 각 {res:0.0}° > 이음 허용 {lim * 2:0.0}°(양쪽 {lim:0.0}°씩)" });
                    // 작은 꺾임인데 이음으로 못 받아 곡관이 된 것은 그 까닭을 먼저 보인다(JointLayout)
                    if (m.Why.Length > 0) d.ProfBendRows[^1].Note = m.Why + " → 곡관 · " + d.ProfBendRows[^1].Note;
                }
                d.ProfBendSum = pm.Count == 0 ? "" : "수량: " + string.Join(" · ", BendLabel.Count(pm).GroupBy(x => (x.Dn, x.Deg)).Select(g => $"D{g.Key.Dn} {BendLabel.Name(g.Key.Deg)}° {g.Sum(x => x.Count)}개"));
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 종단 곡관 — " + ex.Message); }
        if (b.Ctx.Bore is { HasLayers: true } bore)
            d.StrataText = $"지층 = 보링공 {bore.Holes}: {string.Join(" · ", bore.Names.Where((_, k) => bore.Has[k]))}" + (bore.HasWater ? " · 지하수위" : b.Ctx.WaterTin != null ? " · 지하수위 면" : "");
        else
        {
            // 보링공에 수위만 있으면: 층은 지층면 · 땅속 값 그대로, 수위만 보링공의 것
            d.SetStrata(route, b.Ctx.Strata.Select(x => x.Name + "=" + Q.RockName[Math.Clamp(x.Rock, 0, Q.RockCount - 1)]).ToList(), b.Ctx.Bore == null && b.Ctx.WaterTin != null);
            if (b.Ctx.Bore is { HasWater: true } wb) d.StrataText += $" · 지하수위 = 보링공 {wb.Holes}";
        }
        try
        {
            d.Sheet = SheetInput.Load(db);
            d.SheetText = PipeSheets.Status(db, route.AlignHandle);
            d.Frames = FrameLibrary.Items();
            d.FrameCurrent = FrameLibrary.CurrentItemId();
        }
        catch (System.Exception ex) { d.SheetText = "원인: " + ex.Message; }
        if (b.Ctx.Profile.IsEmpty) { d.ProfText = "종단 없음 → [처음 종단]"; return d; }
        d.HasProfile = true;
        try { d.ScaleOverMm = Ops.ScaleOverMm(route, b, b.Ctx.Profile); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try
        {
            var c = Ops.Compute(db, route, b);
            d.SetCalc(route, c.B.Ctx.Profile.Pvi.Count, c.Rows, c.Earth, c.Issues.Count);
            // 검사 결과를 창에(명령줄 [검사]와 같은 줄)
            string Sta(double x) => "No." + StationPlan.Name(x, route.Std.StationInterval);
            foreach (string n in c.Notes) d.Issues.Add("[알림] " + n);
            foreach (var i in c.Issues) d.Issues.Add($"[{i.Kind}] {Sta(i.StaFrom)}" + (i.StaTo - i.StaFrom > 0.01 ? $" ~ {Sta(i.StaTo)}" : "") + " " + i.Text);
            foreach (var r in c.Rows.Where(r => !r.After.Ok || !r.Before.Ok)) d.Issues.Add($"[단면] No.{r.Name} " + string.Join(" · ", r.After.Messages.Concat(r.Before.Messages).Distinct()));
        }
        catch (InvalidOperationException ex) { d.ProfText = ex.Message; }
        catch (System.Exception ex) { d.ProfText = "원인: " + ex.Message; PipeLog.Line("[창] 계산 실패 — " + ex); }
        return d;
    }

    /// <summary>읽은 것을 화면에 채운다(Civil 을 안 만짐 — 화면 밖 그리기 도구도 이 함수를 쓴다).</summary>
    internal void Fill(PanelData d)
    {
        _routeData = d.Route;
        _surf.Text = d.SurfText;
        _filling = true;
        try
        {
            _surfPick.Items.Clear();
            foreach (string nm in d.Surfaces) _surfPick.Items.Add(nm);
            _surfPick.SelectedIndex = d.Surfaces.IndexOf(d.SurfCurrent);
            _surfPick.IsEnabled = d.Surfaces.Count > 0;
        }
        finally { _filling = false; }
        // 가벼운 새로 고침: 길이 · 종단 · 단면 · 수량은 지난 계산 그대로 두고 맨 위에 한 줄로 알린다(칸마다 옛 값일 수 있으므로)
        _stale.Visibility = d.Light ? Visibility.Visible : Visibility.Collapsed;
        if (!d.Light)
        {
            _route.Text = d.RouteText;
            _featText.Text = d.FeatText;
            _prof.Text = d.ProfText;
            _prof.Foreground = d.ProfWarn ? DhBrand.Warn : DhBrand.Sub;
            _draw.Text = d.DrawText;
            _qty.Text = d.QtyText;
            _bendList.Children.Clear();
            PipePreview.Clear();
            foreach (var row in d.BendRows) _bendList.Children.Add(BendRowView(row));
            if (d.BendRows.Count == 0) _bendList.Children.Add(new TextBlock { Text = d.Route == null ? "노선 없음" : "굽은 점 없음", Foreground = DhBrand.Sub });
            _hasProfile = d.HasProfile;
            _profText.Text = d.HasProfile ? "종단 다시 만들기" : "종단 만들기";
            _pBends.Children.Clear();
            // ★[JACK 1130 «목록을 누르면 해당 위치로 · 누른 상태에서 자동 조정 · 맞추면 색이 변하며 정상으로 들어오는 것이 바로 보이게»]
            //   줄 = ● 초록(정상 — 남는 각이 이음 허용 안) / 주황(조정 필요) · 누르면 그 곡관으로 화면 이동 + 고름
            if (d.ProfBendRows.Count > 0)
            {
                _bendRows = d.ProfBendRows;
                foreach (var row in d.ProfBendRows) _pBends.Children.Add(ProfBendView(row));
                int bad = d.ProfBendRows.Count(r => !r.Ok);
                _pBendState.Text = bad == 0 ? "모두 허용각 안" : $"허용각 밖 {bad}곳 — 줄을 누르면 단추가 나옴";
                _pBendState.Foreground = bad == 0 ? Brushes.SeaGreen : new SolidColorBrush(Color.FromRgb(0xD6, 0x45, 0x45));
            }
            else foreach (string line in d.ProfBends)
                _pBends.Children.Add(new TextBlock { Text = line, Foreground = line.Contains("수직") ? Brushes.SeaGreen : DhBrand.Ink, Margin = new Thickness(0, 1, 0, 1) });
            if (d.ProfBends.Count == 0) _pBends.Children.Add(new TextBlock { Text = d.HasProfile ? "곡관 없음" : "종단 없음 → [종단 만들기]", Foreground = DhBrand.Sub });
            _pBendSum.Text = d.ProfBendSum;
            _issues.Children.Clear();
            foreach (string line in d.Issues)
                _issues.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Foreground = line.StartsWith("[알림]", StringComparison.Ordinal) ? DhBrand.Sub : DhBrand.Warn, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
        }
        _methods.Children.Clear();
        _obstList.Children.Clear();
        _strataList.Children.Clear();
        if (d.Route != null)
        {
            var rt = d.Route;
            string Sta(double x) => "No." + StationPlan.Name(x, rt.Std.StationInterval);
            string I(int i) => i.ToString(CultureInfo.InvariantCulture);
            FillStd(rt.Std);
            // 지난번 종단의 세로 축척 결과 한 줄 — 넣은 축척이 바뀌어 그려졌으면 눈에 띄는 색으로
            {
                string sn = rt.ProfileScaleNote ?? "";
                bool changed = sn.StartsWith("세로") && sn.Contains("→");
                bool stale = d.ScaleOverMm > 0.5;
                if (stale) sn = $"라벨 · 관이 종단 자리를 {d.ScaleOverMm:0} mm 넘음 → [축척 재계산 필요]를 누를 것";
                _pScaleNote.Text = sn.Length > 0 ? (stale ? sn : "결과: " + sn) : "";
                _pScaleNote.Visibility = sn.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                _pScaleNote.Foreground = changed || stale ? new SolidColorBrush(Color.FromRgb(0xB8, 0x5C, 0x10)) : DhBrand.Sub;
                _pScaleNote.FontWeight = changed || stale ? FontWeights.SemiBold : FontWeights.Normal;
                ScaleStale(stale, d.ScaleOverMm);
            }
            if (rt.AlignHandle != _formFor)
            {
                // 칸의 처음 값 = 이 노선의 기준값(그 뒤로는 사용자가 고친 대로 둔다)
                _formFor = rt.AlignHandle;
                string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                _hs.Text = F(rt.Std.ProfileHScale); _vs.Text = F(rt.Std.ProfileVAsked > 0 ? rt.Std.ProfileVAsked : rt.Std.ProfileVScale); _sc.Text = F(rt.Std.XsecScale);
                _pCut.IsChecked = rt.Std.ProfileBreaks > 0;
                _planH.Text = F(rt.Std.PlanBandMm > 0 ? rt.Std.PlanBandMm : 140);
                if (!_notes.IsKeyboardFocusWithin) _notes.Text = (rt.Std.SheetNotes ?? "").Replace("\r", "").Replace("\n", "\r\n");

                if (rt.Runs.Count > 0)
                {
                    _rMat.SelectedIndex = rt.Runs[0].Pipe.Material == "SP" ? 1 : 0;
                    _rDn.Text = rt.Runs[0].Pipe.Dn.ToString("0", CultureInfo.InvariantCulture);
                }
            }
            _lblText.Text = "라벨 글을 끌어 옮기면 다시 그려도 그 자리(곡관 · 밸브는 첫 글을 옮기면 지시선이 따라감)" + (rt.LabelMoves.Count > 0 ? $" · 옮긴 라벨 {rt.LabelMoves.Count}" : "");
            _staText.Text = $"간격 {rt.Std.StationInterval:0.##} m마다 눈금 · 이름(매개변수에서 바꿈)" + (rt.ExtraStations.Count > 0 ? $" · 더한 측점 {rt.ExtraStations.Count}곳" : "");
            _staList.Children.Clear();
            for (int i = 0; i < rt.ExtraStations.Count; i++)
                _staList.Children.Add(DelRow(Sta(rt.ExtraStations[i]), "DHPIPESTA", D(("i", I(i))), "이 측점 지우기"));
            _apptList.Children.Clear();
            for (int i = 0; i < rt.Appts.Count; i++)
            {
                var ap = rt.Appts[i];
                _apptList.Children.Add(DelRow($"{Sta(ap.Sta)}  {Appurtenance.NameOf(ap.Kind)}" + (ap.Auto ? " · 가이드안" : ""), "DHPIPEAPPTDEL", D(("i", I(i))), "이 밸브 지우기"));
            }
            if (rt.Appts.Count == 0) _apptList.Children.Add(new TextBlock { Text = "밸브 없음", Foreground = DhBrand.Sub });
            _teeList.Children.Clear();
            for (int i = 0; i < rt.Tees.Count; i++)
            {
                var t = rt.Tees[i];
                _teeList.Children.Add(DelRow($"{Sta(t.Sta)}  {t.NameOn(rt.PipeAt(t.Sta).Dn)} · {(t.Side > 0 ? "왼쪽" : "오른쪽")}", "DHPIPETEEDEL", D(("i", I(i))), "이 분기 지우기"));
            }
            if (rt.Tees.Count == 0) _teeList.Children.Add(new TextBlock { Text = "분기 없음", Foreground = DhBrand.Sub });
            {
                _trenchText.Text = rt.TrenchTypes.Count == 0 ? "횡단 없음 = 전 구간 기본" : "횡단: " + string.Join(" · ", rt.TrenchTypes.Select(x => x.Name + (x.Name == rt.DefaultTrenchType ? "(기본)" : "")));
            }
            if (rt.Methods.Count == 0) _methods.Children.Add(new TextBlock { Text = "구간 없음 = 전부 Open Cut", Foreground = DhBrand.Sub });
            for (int i = 0; i < rt.Methods.Count; i++)
            {
                var m = rt.Methods[i];
                _methods.Children.Add(DelRow($"{Sta(m.StaFrom)} ~ {Sta(m.StaTo)}  {MethodSpan.NameOf(m.Kind)}{(m.TrenchType.Length > 0 ? "(" + m.TrenchType + ")" : "")}", "DHPIPEMETHODDEL", D(("i", I(i))), "이 구간 지우기 → Open Cut"));
            }
            for (int i = 0; i < rt.Obstacles.Count; i++)
            {
                var o = rt.Obstacles[i];
                string size = o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.##}×{o.Height:0.##}";
                string top = o.TopElev.HasValue ? $"윗면 EL {o.TopElev.Value:0.00}" : $"깊이 {o.Depth:0.##}";
                _obstList.Children.Add(DelRow($"{Sta(o.Sta)}  {o.Kind} {size} · {top}", "DHPIPEOBSTDEL", D(("i", I(i))), "이 지장물 지우기"));
            }
            if (rt.Obstacles.Count > 1) _obstList.Children.Add(ClearAll("DHPIPEOBSTDEL", D(("what", "A"))));
            if (rt.Obstacles.Count == 0) _obstList.Children.Add(new TextBlock { Text = "지장물 없음", Foreground = DhBrand.Sub });
            for (int i = 0; i < rt.Strata.Count; i++)
            {
                var p = rt.Strata[i];
                string t = $"{Sta(p.Sta)}  토사 {(p.SoilThk.HasValue ? p.SoilThk.Value.ToString("0.#") : "끝없이")} · 풍화암 {(p.WrThk.HasValue ? p.WrThk.Value.ToString("0.#") : "-")} · 수위 {(p.WaterDepth.HasValue ? p.WaterDepth.Value.ToString("0.#") : "없음")}";
                _strataList.Children.Add(DelRow(t, "DHPIPESTRATA", D(("sop", "A"), ("i", I(i))), "이 값 지우기"));
            }
        }
        if (d.Light) return;
        _strata.Text = d.StrataText;
        FillSheet(d);
        _secs = d.Secs;
        _keys = d.Keys;
        double keep = _slider.Value;
        _slider.Maximum = Math.Max(0, _secs.Count - 1);
        _slider.Value = Math.Min(keep, _slider.Maximum);
        ShowSection();
    }
}
