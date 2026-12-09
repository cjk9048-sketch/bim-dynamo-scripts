using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.AutoCAD.Windows;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>표의 층 한 줄.</summary>
internal sealed class LayerVm : INotifyPropertyChanged
{
    private readonly BoreLayer _l;
    /// <summary>값이 바뀌었을 때(창이 «아직 안 쓴 값 있음»을 바로 안다).</summary>
    internal Action? Touched;
    internal LayerVm(BoreLayer l) { _l = l; }
    public string Name
    {
        get => _l.Name;
        set { if (_l.Name == value) return; _l.Name = value ?? ""; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); Touched?.Invoke(); }
    }
    public string RockText => Q.RockName[Math.Clamp(_l.Rock, 0, Q.RockCount - 1)];
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>표의 보링공 한 줄. 층 값은 «[번호]»로 묶는다(층 수가 방식에 따라 달라진다).</summary>
internal sealed class HoleVm : INotifyPropertyChanged
{
    internal readonly BoreHole H;
    private double? _gl;
    /// <summary>값이 바뀌었을 때(창이 «아직 안 쓴 값 있음»을 바로 안다).</summary>
    internal Action? Touched;
    internal HoleVm(BoreHole h) { H = h; }
    public string Name => H.Name;
    // 숫자가 아닌 값(NaN · 끝없음)은 받지 않는다 — 저장(JSON)이 못 쓰는 값이라 한 번 들어오면 저장이 내내 실패한다
    public double X { get => H.X; set { if (!double.IsFinite(value) || Same(H.X, value)) return; H.X = Math.Round(value, 3); Raise(nameof(X)); Moved = true; Touched?.Invoke(); } }
    public double Y { get => H.Y; set { if (!double.IsFinite(value) || Same(H.Y, value)) return; H.Y = Math.Round(value, 3); Raise(nameof(Y)); Moved = true; Touched?.Invoke(); } }
    /// <summary>지반고 — 원지반에서 읽는다(사람이 넣지 않는다).</summary>
    public double? Gl { get => _gl; set { _gl = value; Raise(nameof(Gl)); } }
    public double? Water { get => H.Water; set { value = Clean(value); if (Nullable.Equals(H.Water, value)) return; H.Water = value; Raise(nameof(Water)); Touched?.Invoke(); } }
    public double? this[int i]
    {
        get => i >= 0 && i < H.V.Count ? H.V[i] : null;
        set
        {
            if (i < 0) return;
            value = Clean(value);
            while (H.V.Count <= i) H.V.Add(null);
            if (Nullable.Equals(H.V[i], value)) return;
            H.V[i] = value;
            Raise("Item[]");
            Touched?.Invoke();
        }
    }
    private static double? Clean(double? v) => v.HasValue && double.IsFinite(v.Value) ? v : null;
    /// <summary>자리가 바뀌었다(지반고를 다시 읽어야 한다).</summary>
    internal bool Moved;
    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-9;
    private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// 도킹 창 «DH 관로 지층»(JACK 1128 «관로에 지층 창은 따로 둬 · 지층은 부지정지 때 참고») — 부지정지 지층 창과 같은 짜임:
/// ① 지층 높이 설정(층별 GL값 · 층별 두께 + 층 표) ② 보링공(평면에서 찍기 · 표 · 엑셀 붙여넣기) + 넣은 값의 기둥 미리보기.
/// 다른 점: 값이 바뀔 때마다 도면에 저장한다(창을 닫아도 · 도면을 다시 열어도 남는다) · 지층면을 만들지 않고 계산할 때 바로 잰다.
/// </summary>
internal sealed class PipeStrataPanel : UserControl
{
    private BoreData _d = new();
    private readonly ObservableCollection<LayerVm> _layers = new();
    private readonly ObservableCollection<HoleVm> _holes = new();
    private readonly DataGrid _gLayer = new(), _gBore = new();
    private readonly RadioButton _rbGl = new() { Content = "층별 GL값", GroupName = "DHP지층높이", Margin = new Thickness(0, 0, 14, 0) };
    private readonly RadioButton _rbTh = new() { Content = "층별 두께", GroupName = "DHP지층높이" };
    private readonly TextBlock _hint = new() { Foreground = DhBrand.Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBlock _status = new() { Foreground = DhBrand.Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _ground = new() { Foreground = DhBrand.Sub, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) };
    private readonly DrawCanvas _preview = new() { Height = 190 };
    private readonly Slider _size = new() { Minimum = 0.2, Maximum = 2.6, Width = 90, SmallChange = 0.1, LargeChange = 0.5, VerticalAlignment = VerticalAlignment.Center, ToolTip = "평면 표식 크기" };
    private readonly TextBlock _sizeText = new() { Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    /// <summary>칸이 무엇인지(붙여넣기가 이 차례로 넣는다) — 열을 만들면서 함께 채운다.</summary>
    private readonly List<(char Kind, int Layer)> _cols = new();
    private Func<double, double, double?> _groundAt = (_, _) => null;
    private IntPtr _dataDb;
    private bool _filling, _dirty;
    /// <summary>방식을 바꾸기 직전의 자료 — 값이 비워졌을 때 [되돌리기]로 한 번 되살린다(값은 바뀌는 대로 도면에 저장되므로, 잘못 누르면 되찾을 길이 없다).</summary>
    private BoreData? _beforeMode;
    private readonly Button _undo = new() { Content = "되돌리기", Height = 24, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, ToolTip = "방식을 바꾸기 전의 값으로" };
    private System.Windows.Threading.DispatcherTimer? _saveTimer;
    /// <summary>잇달아 저장에 실패한 횟수(명령이 오래 도는 중 … ) — 많아지면 다시 하기를 멈추고 알린다.</summary>
    private int _saveFails;
    private const int MaxSaveFails = 40;
    /// <summary>도면 없이 창만 그려 볼 때(화면 밖 그림 도구) — 저장하지 않는다.</summary>
    internal bool Offline { get; set; }
    /// <summary>지금 창이 든 자료(시험이 붙여넣기 결과를 본다).</summary>
    internal BoreData Data => _d;

    internal const int PanelWidth = 640;
    private const double WName = 50, WXy = 78, WGl = 60, WWater = 84, WLayer = 54;

    private static string HintFor(bool byThickness) => byThickness
        ? "층 두께(m) — 원지반에서 두께만큼씩 내려감 · 지하수위 = 심도"
        : "암층 상단 표고(GL.m) — 지표 ~ 첫 암선 = 토사 · 지하수위 = 표고";

    public PipeStrataPanel()
    {
        var stack = new StackPanel { Margin = new Thickness(10, 10, 10, 6) };

        // ① 지층 높이 설정
        var c1 = new StackPanel();
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var rb in new[] { _rbGl, _rbTh })
        {
            rb.Foreground = DhBrand.Ink;
            try { DhBrand.StyleOne(rb); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            modes.Children.Add(rb);
        }
        _rbGl.Checked += (_, _) => SetMode(false);
        _rbTh.Checked += (_, _) => SetMode(true);
        c1.Children.Add(modes);
        c1.Children.Add(_hint);
        Skin(_gLayer);
        _gLayer.ItemsSource = _layers;
        _gLayer.AutoGenerateColumns = false;
        _gLayer.CanUserAddRows = false;
        _gLayer.CanUserSortColumns = false;
        _gLayer.Columns.Add(new DataGridTextColumn { Header = "도면표시이름", Binding = new Binding("Name") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _gLayer.Columns.Add(new DataGridTextColumn { Header = "수량 분류", Binding = new Binding("RockText") { Mode = BindingMode.OneWay }, Width = 90, IsReadOnly = true });
        _gLayer.CellEditEnding += (_, _) => Later(() => { if (_dirty) { RebuildColumns(); Changed(); } });      // 이름이 바뀌었을 때만(열 머리도 따라 바꾼다)
        c1.Children.Add(_gLayer);
        stack.Children.Add(Card("①", "지층 높이 설정", c1));

        // ② 보링공
        var c2 = new StackPanel();
        c2.Children.Add(_ground);
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(Btn("평면에서 찍기", "pick", "평면에서 보링공 자리를 찍기(DHPIPEBOREPICK) — Enter 로 끝", () =>
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) { Say("도면 없음"); return; }
            if (doc.Database.UnmanagedObject != _dataDb) Reload(discard: true);       // 창이 다른 도면의 값을 들고 있다 → 지금 도면의 값을 읽는다
            CommitAll();
            _dirty = true;
            if (!FlushSave()) { Say("명령 중 → 끝낸 뒤 다시"); return; }
            Send("DHPIPEBOREPICK");
        }, primary: true));
        bar.Children.Add(Btn("선택 삭제", "del", "고른 보링공 지우기", DeleteSelected));
        bar.Children.Add(Btn("▲", null, "한 줄 위로", () => MoveRow(-1), narrow: true));
        bar.Children.Add(Btn("▼", null, "한 줄 아래로", () => MoveRow(+1), narrow: true));
        bar.Children.Add(new TextBlock { Text = "크기", Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) });
        _size.ValueChanged += (_, _) =>
        {
            _sizeText.Text = $"×{_size.Value:0.0}";
            if (_filling) return;
            _d.MarkScale = Math.Round(_size.Value, 2);
            Changed();
        };
        bar.Children.Add(_size);
        bar.Children.Add(_sizeText);
        c2.Children.Add(bar);
        Skin(_gBore);
        _gBore.ItemsSource = _holes;
        _gBore.AutoGenerateColumns = false;
        _gBore.CanUserAddRows = false;
        _gBore.CanUserSortColumns = false;          // 정렬하면 화면 줄 차례와 자료 차례가 달라져 붙여넣기가 엉뚱한 공에 들어간다
        _gBore.CanUserReorderColumns = false;
        _gBore.MinHeight = 120;
        _gBore.MaxHeight = 300;
        _gBore.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _gBore.CellEditEnding += (_, _) => Later(AfterEdit);
        _gBore.SelectionChanged += (_, _) => Redraw();
        _gBore.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.V || (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0) return;
            e.Handled = true;
            // 키 처리 도중의 예외는 WPF 가 받아 주지 않는다(Civil 이 죽을 수 있다) → 여기서 막는다
            try { Paste(); }
            catch (System.Exception ex) { Say("붙여넣기 실패 — " + ex.Message); PipeLog.Line("[지층 창] 붙여넣기 — " + ex); }
        };
        c2.Children.Add(_gBore);
        c2.Children.Add(new TextBlock { Text = "엑셀 값은 칸을 고르고 Ctrl+V (X · Y · 지하수위 · 층 차례 — 지반고 칸은 건너뜀)", Foreground = DhBrand.Sub, FontSize = 11, Margin = new Thickness(0, 4, 0, 6) });
        c2.Children.Add(new Border { BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _preview });
        stack.Children.Add(Card("②", "보링공", c2));

        var statusRow = new DockPanel();
        DockPanel.SetDock(_undo, Dock.Right);
        _undo.Click += (_, _) => UndoMode();
        statusRow.Children.Add(_undo);
        statusRow.Children.Add(_status);
        stack.Children.Add(new Border
        {
            Background = DhBrand.Wall, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 8), Child = statusRow,
        });
        var ok = Btn("확인 — 단면 · 종단에 반영", null, "값을 저장하고 DH 관로 창으로 돌아가기", Confirm, primary: true);
        ok.Height = 36;
        ok.FontSize = 13;
        ok.FontWeight = FontWeights.SemiBold;
        ok.Margin = new Thickness(0, 0, 0, 6);
        ok.HorizontalAlignment = HorizontalAlignment.Stretch;
        stack.Children.Add(ok);

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = stack, Background = DhBrand.Wall };
        try { DhBrand.Apply(this); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        MinWidth = 340;
        // 창을 떠나거나(다른 창 · 리본 · 명령 줄을 누름) 창이 숨겨질 때: 치던 칸을 확정하고 곧바로 저장한다 —
        // 0.45초 미룸을 기다리지 않는다(그 사이에 누른 계산 명령이 옛 값으로 세지 않게 · 값이 사라지지 않게 — 1128 검토 보통)
        IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false) SaveNow(); };
        IsVisibleChanged += (_, e) => { if (e.NewValue is false) SaveNow(); };
        Fill(new BoreData(), (_, _) => null, "");
    }

    /// <summary>치던 칸을 확정한다(값이 자료로 넘어간다). 숫자가 아니라 확정이 안 되면 그 칸은 버린다. 자리가 바뀐 공은 지반고를 다시 읽는다.</summary>
    private void CommitAll()
    {
        foreach (var g in new[] { _gBore, _gLayer })
        {
            try { if (!g.CommitEdit(DataGridEditingUnit.Cell, true) || !g.CommitEdit(DataGridEditingUnit.Row, true)) g.CancelEdit(); }
            catch { try { g.CancelEdit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        }
        foreach (var h in _holes)
        {
            if (!h.Moved) continue;
            h.Moved = false;
            h.Gl = Read(h.H);
        }
    }

    /// <summary>치던 칸을 확정하고, 안 쓴 값이 있으면 지금 쓴다.</summary>
    internal void SaveNow()
    {
        if (_filling || _savingNow) return;
        _savingNow = true;                 // 칸을 확정하는 동안 초점이 옮겨 다니며 다시 불릴 수 있다
        try
        {
            CommitAll();
            if (_dirty) FlushSave();
        }
        catch (System.Exception ex) { PipeLog.Line("[지층 창] 바로 저장 — " + ex.Message); }
        finally { _savingNow = false; }
    }
    private bool _savingNow;

    // ---------------------------------------------------------------- 만들기 도우미
    private static Border Card(string no, string title, UIElement body)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = DhBrand.Brand, Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = no, Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center });
        var sp = new StackPanel();
        sp.Children.Add(head);
        sp.Children.Add(body);
        return new Border
        {
            Background = DhBrand.Card, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 10, 10), Margin = new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    private static Button Btn(string text, string? icon, string tip, Action click, bool primary = false, bool narrow = false)
    {
        object content = text;
        if (icon != null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            try { row.Children.Add(new Image { Source = PipeIcons.Glyph(icon, 16), Width = 16, Height = 16, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            content = row;
        }
        var b = new Button { Content = content, Height = 28, Padding = narrow ? new Thickness(8, 0, 8, 0) : new Thickness(9, 0, 10, 0), Margin = new Thickness(0, 0, narrow ? 3 : 6, 0), ToolTip = tip };
        if (primary) { b.FontWeight = FontWeights.SemiBold; b.Background = DhBrand.Brand; b.BorderBrush = DhBrand.Brand; b.Foreground = Brushes.White; }
        b.Click += (_, _) => { try { click(); } catch (System.Exception ex) { PipeLog.Line("[지층 창] " + ex.Message); } };
        return b;
    }

    private static void Skin(DataGrid g)
    {
        g.Background = DhBrand.Card;
        g.BorderBrush = DhBrand.Line;
        g.BorderThickness = new Thickness(1);
        g.RowBackground = DhBrand.Card;
        g.AlternatingRowBackground = DhBrand.Zebra;
        g.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        g.HorizontalGridLinesBrush = DhBrand.Line;
        g.Foreground = DhBrand.Ink;
        g.FontSize = 12;
        g.RowHeight = 24;
        g.HeadersVisibility = DataGridHeadersVisibility.Column;
        g.CanUserResizeRows = false;
        g.SelectionUnit = DataGridSelectionUnit.FullRow;
        g.SelectionMode = DataGridSelectionMode.Single;
        var hs = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        hs.Setters.Add(new Setter(BackgroundProperty, DhBrand.Wall));
        hs.Setters.Add(new Setter(ForegroundProperty, DhBrand.Sub));
        hs.Setters.Add(new Setter(FontWeightProperty, FontWeights.SemiBold));
        hs.Setters.Add(new Setter(FontSizeProperty, 11.0));
        hs.Setters.Add(new Setter(PaddingProperty, new Thickness(6, 4, 6, 4)));
        hs.Setters.Add(new Setter(BorderBrushProperty, DhBrand.Line));
        hs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        g.ColumnHeaderStyle = hs;
        var cs = new Style(typeof(DataGridCell));
        cs.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
        cs.Setters.Add(new Setter(PaddingProperty, new Thickness(6, 2, 6, 2)));
        var sel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(BackgroundProperty, DhBrand.BrandDim));
        sel.Setters.Add(new Setter(ForegroundProperty, DhBrand.Ink));
        cs.Triggers.Add(sel);
        g.CellStyle = cs;
    }

    private static Binding Num(string path, string format) => new(path)
    {
        StringFormat = format, TargetNullValue = "", Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
        ConverterCulture = CultureInfo.InvariantCulture,
    };

    private void Later(Action a) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, a);

    private static void Send(string command)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        doc?.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
        try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // Ctrl+Z 가 도면으로 가게
    }

    internal void Say(string s) => _status.Text = s;

    // ---------------------------------------------------------------- 채우기
    /// <summary>자료를 창에 채운다(도면에서 읽었을 때 · 시험 그림).</summary>
    internal void Fill(BoreData d, Func<double, double, double?> groundAt, string groundName, bool groundOk = true)
    {
        _filling = true;
        try
        {
            _d = d;
            _d.Normalize();
            _groundAt = groundAt;
            _ground.Text = !groundOk ? groundName : groundName.Length > 0 ? "지반고 = 원지반 «" + groundName + "»에서 읽음" : "지반고 = 원지반에서 읽음";
            _ground.Foreground = groundOk ? DhBrand.Sub : DhBrand.Warn;
            (_d.ByThickness ? _rbTh : _rbGl).IsChecked = true;
            _hint.Text = HintFor(_d.ByThickness);
            _size.Value = Math.Clamp(_d.MarkScale, _size.Minimum, _size.Maximum);
            _sizeText.Text = $"×{_size.Value:0.0}";
            _layers.Clear();
            foreach (var l in _d.Layers) _layers.Add(new LayerVm(l) { Touched = Touch });
            _gLayer.Height = 34 + 24 * _d.Layers.Count;       // 층이 다 보이게(넷 또는 여섯 줄)
            _holes.Clear();
            foreach (var h in _d.Holes) _holes.Add(new HoleVm(h) { Gl = Read(h), Touched = Touch });
            RebuildColumns();
        }
        finally { _filling = false; }
        _dirty = false;
        _beforeMode = null;
        _undo.Visibility = Visibility.Collapsed;
        Redraw();
        Say(_d.Holes.Count == 0 ? "① 방식을 고르고 ② [평면에서 찍기]로 보링공 자리를 찍기" : Summary());
    }

    /// <summary>표의 값이 바뀌었다(줄 모델이 부른다) — 저장은 <see cref="Changed"/> · <see cref="SaveNow"/> 가 한다.</summary>
    private void Touch() { if (!_filling) _dirty = true; }

    private double? Read(BoreHole h)
    {
        try { return _groundAt(h.X, h.Y); } catch { return null; }
    }

    /// <summary>도면에서 다시 읽는다(창을 열 때 · 도면을 바꿀 때 · 찍기 뒤).</summary>
    /// <param name="discard">창의 안 쓴 값을 버리고 읽는다(되돌리기 UNDO 뒤 — 도면의 값이 옳다).</param>
    internal void Reload(bool discard = false)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) { Fill(new BoreData(), (_, _) => null, ""); _dataDb = IntPtr.Zero; return; }
        // 같은 도면의 안 쓴 값이 있으면 먼저 쓴다. 못 쓰면(명령 중) 창의 값을 지키려고 다시 읽지 않는다
        if (!discard && _dirty && doc.Database.UnmanagedObject == _dataDb)
        {
            CommitAll();
            if (!FlushSave()) return;
        }
        _saveTimer?.Stop();
        try
        {
            var db = doc.Database;
            var (ground, gname, gok) = PipeBore.Ground(db, PipeStore.Current(db));
            Fill(PipeBore.Load(db), ground, gname, gok);
            _dataDb = db.UnmanagedObject;
        }
        catch (System.Exception ex) { Say("원인: " + ex.Message); PipeLog.Line("[지층 창] 읽기 실패 — " + ex); }
    }

    /// <summary>보링공 표의 열: 이름 · X · Y · 지반고 · 지하수위 · 층들(방식에 따라 넷 또는 여섯).</summary>
    private void RebuildColumns()
    {
        try { _gBore.CommitEdit(DataGridEditingUnit.Row, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _gBore.Columns.Clear();
        _cols.Clear();
        void Col(DataGridColumn c, char kind, int layer = -1) { _gBore.Columns.Add(c); _cols.Add((kind, layer)); }
        // 읽기 전용 칸(이름 · 지반고 = 우리가 정하는 값)을 앞에 모은다 — X 부터 끝까지가 사람이 넣는 칸이라
        // 엑셀에서 X · Y · 지하수위 · 층 값을 복사해 X 칸에 붙이면 한 칸도 밀리지 않는다(지반고가 가운데 있으면 그 뒤가 한 칸씩 밀렸다 — 1128 검토 보통)
        Col(new DataGridTextColumn { Header = "이름", Binding = new Binding("Name") { Mode = BindingMode.OneWay }, Width = WName, IsReadOnly = true }, 'N');
        Col(new DataGridTextColumn { Header = "지반고", Binding = new Binding("Gl") { Mode = BindingMode.OneWay, StringFormat = "0.00", TargetNullValue = "밖" }, Width = WGl, IsReadOnly = true }, 'G');
        Col(new DataGridTextColumn { Header = "X", Binding = Num("X", "0.###"), Width = WXy }, 'X');
        Col(new DataGridTextColumn { Header = "Y", Binding = Num("Y", "0.###"), Width = WXy }, 'Y');
        Col(new DataGridTextColumn { Header = _d.ByThickness ? "지하수위 심도" : "지하수위 표고", Binding = Num("Water", "0.###"), Width = WWater }, 'W');
        for (int i = 0; i < _d.Layers.Count; i++)
        {
            string head = string.IsNullOrWhiteSpace(_d.Layers[i].Name) ? $"층{i + 1}" : _d.Layers[i].Name;
            Col(new DataGridTextColumn { Header = head, Binding = Num($"[{i}]", "0.###"), Width = WLayer }, 'L', i);
        }
    }

    // ---------------------------------------------------------------- 바뀜 → 저장
    /// <summary>값이 바뀌었다 — 미리보기를 다시 그리고 잠깐 뒤 도면에 저장한다(치는 동안에는 미룬다).</summary>
    private void Changed()
    {
        _dirty = true;
        Redraw();
        if (Offline) return;
        _saveTimer ??= MakeTimer();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private System.Windows.Threading.DispatcherTimer MakeTimer()
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        t.Tick += (_, _) => { t.Stop(); FlushSave(); };
        return t;
    }

    /// <summary>지금 값을 도면에 쓴다(표식도 다시). 명령이 도는 중이라 못 쓰면 조금 뒤 다시 한다.</summary>
    internal bool FlushSave()
    {
        _saveTimer?.Stop();
        if (!_dirty || Offline) return true;
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return false;
        if (doc.Database.UnmanagedObject != _dataDb) { Say("도면 바뀜 → 창을 다시 열 것"); return false; }
        try
        {
            using (doc.LockDocument())
            {
                PipeBore.Save(doc.Database, _d);
                PipeBore.DrawMarks(doc.Database, _d, PipeStore.Current(doc.Database)?.Std.ProfileHScale ?? 1000);
            }
            _dirty = false;
            _saveFails = 0;
            try { doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return true;
        }
        catch (System.Exception ex)
        {
            if (_saveFails++ == 0) PipeLog.Line("[지층 창] 저장 미룸 — " + ex.Message);
            if (_saveFails > MaxSaveFails)
            {
                // 명령이 오래 돌거나 못 쓰는 값이 있다 — 끝없이 다시 하지 않는다([확인] · 창을 떠날 때 다시 쓴다)
                Say("저장 못 함 → 명령을 끝낸 뒤 [확인]");
                PipeLog.Line("[지층 창] 저장을 그만 다시 함 — " + ex);
                return false;
            }
            _saveTimer ??= MakeTimer();
            _saveTimer.Start();
            return false;
        }
    }

    private void AfterEdit()
    {
        foreach (var h in _holes)
        {
            if (!h.Moved) continue;
            h.Moved = false;
            h.Gl = Read(h.H);
        }
        Redraw();
        if (!_dirty) return;               // 칸을 열었다 그냥 닫았다(값이 안 바뀜)
        Changed();
        Say(Summary());
    }

    private void Redraw()
    {
        try
        {
            int sel = _gBore.SelectedItem is HoleVm v ? _holes.IndexOf(v) : -1;
            _preview.Set(BoreDrawing.Columns(_d, _holes.Select(h => h.Gl).ToList(), sel));
        }
        catch (System.Exception ex) { PipeLog.Line("[지층 창] 미리보기 — " + ex.Message); }
    }

    private string Summary()
    {
        int n = _d.Holes.Count, off = _holes.Count(h => h.Gl == null), filled = _d.Holes.Count(h => h.Water.HasValue || h.V.Any(v => v.HasValue));
        if (n == 0) return "보링공 없음 → [평면에서 찍기]";
        string s = $"보링공 {n} · 값 넣은 공 {filled}";
        if (off > 0) s += $" · 원지반 밖 {off}(계산에서 빠짐)";
        if (filled == 0) s += " → 표에 값 넣기";
        else if (filled < 3 && !_d.ByThickness) s += " · 3개 미만 = 지형과 나란히";
        return s;
    }

    // ---------------------------------------------------------------- 단추
    /// <summary>방식을 바꾼다 — 넣은 값의 뜻이 달라지므로(표고 ↔ 두께) 층 값과 지하수위를 비운다.</summary>
    private void SetMode(bool byThickness)
    {
        if (_filling || _d.ByThickness == byThickness) return;
        CommitAll();
        bool had = _d.HasValues;
        if (had) _beforeMode = PipeJson.Clone(_d);
        _d.ByThickness = byThickness;
        _d.Layers = BoreData.Seed(byThickness);
        foreach (var h in _d.Holes) { h.V.Clear(); h.Water = null; }
        _d.Normalize();
        _hint.Text = HintFor(byThickness);
        _layers.Clear();
        foreach (var l in _d.Layers) _layers.Add(new LayerVm(l) { Touched = Touch });
        _gLayer.Height = 34 + 24 * _d.Layers.Count;
        var gls = _holes.Select(h => h.Gl).ToList();
        _holes.Clear();
        for (int i = 0; i < _d.Holes.Count; i++) _holes.Add(new HoleVm(_d.Holes[i]) { Gl = i < gls.Count ? gls[i] : null, Touched = Touch });
        RebuildColumns();
        Changed();
        _undo.Visibility = had ? Visibility.Visible : Visibility.Collapsed;
        Say((byThickness ? "층별 두께" : "층별 GL값") + (had ? " — 값의 뜻이 달라져 층 값 · 지하수위 비움" : ""));
    }

    /// <summary>방식을 바꾸기 전의 값으로 되돌린다.</summary>
    private void UndoMode()
    {
        if (_beforeMode == null) return;
        var back = _beforeMode;
        var ground = _groundAt;
        string gtext = _ground.Text;
        var gbrush = _ground.Foreground;
        Fill(back, ground, "");
        _ground.Text = gtext;
        _ground.Foreground = gbrush;
        _dirty = true;
        Changed();
        Say("되돌림 — " + Summary());
    }

    private void DeleteSelected()
    {
        if (_gBore.SelectedItem is not HoleVm v) { Say("지울 보링공을 먼저 고르기"); return; }
        CommitAll();
        _d.Holes.Remove(v.H);
        _holes.Remove(v);
        _dirty = true;
        Changed();
        Say($"{v.Name} 지움 · 남은 보링공 {_d.Holes.Count}");
    }

    /// <summary>고른 공을 한 줄 위 · 아래로(이름은 그대로 — 평면 표식의 글과 어긋나지 않게).</summary>
    private void MoveRow(int delta)
    {
        if (_gBore.SelectedItem is not HoleVm v) { Say("옮길 보링공을 먼저 고르기"); return; }
        int i = _holes.IndexOf(v), j = i + delta;
        if (i < 0 || j < 0 || j >= _holes.Count) return;
        CommitAll();
        _holes.Move(i, j);
        _d.Holes.RemoveAt(i);
        _d.Holes.Insert(j, v.H);
        _gBore.SelectedItem = v;
        _dirty = true;
        Changed();
    }

    /// <summary>[확인] — 저장하고(이미 저장돼 있어도) 쓸 수 있는지 알린 뒤 «DH 관로» 창으로 돌아간다.</summary>
    private void Confirm()
    {
        CommitAll();
        _dirty = true;
        _saveFails = 0;
        if (!FlushSave()) { Say("명령 중 → 끝낸 뒤 [확인]"); return; }
        var notes = new List<string>();
        var m = PipeBore.Model(_d, _groundAt, notes);
        string line = m != null ? $"지층 반영 — 보링공 {m.Holes} · 층 {string.Join(" · ", m.Names.Where((_, k) => m.Has[k]))}" + (m.HasWater ? " · 지하수위" : "")
            : _d.HasValues ? "" : "넣은 값 없음 — 지층 없이 계산(전부 토사)";
        if (notes.Count > 0) line += (line.Length > 0 ? " · " : "") + string.Join(" · ", notes);
        Say(line);
        PipeCommands_Say(line);
        if (m == null && _d.HasValues) return;        // 못 쓰는 값이면 창에 남아 고치게 한다
        try { PipePalette.Show(); } catch (System.Exception ex) { PipeLog.Line("[지층 창] 관로 창 열기 — " + ex.Message); }
    }

    private static void PipeCommands_Say(string text)
    {
        try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n[DH 관로] " + text + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    // ---------------------------------------------------------------- 엑셀에서 붙여넣기
    private static double? ParseNum(string s, out bool bad)
    {
        bad = false;
        s = (s ?? "").Trim().Replace(",", "");
        if (s.Length == 0) return null;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) return v;
        bad = true;
        return null;
    }

    /// <summary>
    /// 클립보드(탭 = 열 · 줄바꿈 = 행)를 지금 고른 칸부터 넣는다. 이름 · 지반고 칸은 건너뛴다(우리가 정하는 값).
    /// 줄이 모자라면 X · Y 가 함께 온 줄만 새 공으로 만든다(자리를 모르는 공은 만들지 않는다). 가운데 빈 줄은 그대로 한 줄로 센다.
    /// </summary>
    internal void Paste()
    {
        string text;
        try { text = Clipboard.GetText(); } catch (System.Exception ex) { Say("클립보드 못 읽음 — " + ex.Message); return; }
        PasteText(text);
    }

    /// <param name="row">붙이기 시작할 줄(없으면 지금 고른 줄).</param>
    /// <param name="col">붙이기 시작할 칸(없으면 지금 고른 칸 · 고른 칸이 없으면 X).</param>
    internal void PasteText(string text, int? row = null, int? col = null)
    {
        if (string.IsNullOrWhiteSpace(text)) { Say("클립보드 빔 → 엑셀에서 칸을 복사한 뒤 다시"); return; }
        CommitAll();              // 치던 칸을 끝낸다(숫자가 아니면 버린다) — 편집 중에는 표를 새로 그릴 수 없다
        var all = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int last = all.Length;
        while (last > 0 && all[last - 1].Length == 0) last--;       // 맨 끝의 빈 줄만 뗀다(가운데 빈 줄을 버리면 아래 줄이 한 칸씩 당겨진다)
        if (last == 0) { Say("붙여넣을 줄 없음"); return; }
        int row0 = row ?? (_gBore.CurrentItem is HoleVm cur ? Math.Max(0, _holes.IndexOf(cur)) : 0);
        int col0 = col ?? (_gBore.CurrentColumn != null ? _gBore.Columns.IndexOf(_gBore.CurrentColumn) : -1);
        if (col0 < 0) col0 = _cols.FindIndex(c => c.Kind == 'X');
        // 붙일 칸의 차례 = 고른 칸부터 오른쪽으로, 지반고 칸은 빼고. 지반고는 화면에만 있는 값(원지반에서 읽음)이라 엑셀 표에는 그 열이 없다 —
        // 끼워 세면 «이름 · X · Y · …» 표를 이름 칸에 붙일 때 X 값이 지반고 칸에 먹혀 그 뒤가 한 칸씩 밀린다(1128 재검토 낮음)
        var target = Enumerable.Range(0, _cols.Count).Where(i => i >= col0 && _cols[i].Kind != 'G').ToList();
        int nCell = 0, nNew = 0, nBad = 0, nSkip = 0, nOver = 0;
        for (int r = 0; r < last; r++)
        {
            var cells = all[r].Split('\t');
            int ri = row0 + r;
            HoleVm hv;
            if (ri < _holes.Count) hv = _holes[ri];
            else
            {
                double? nx = null, ny = null;
                for (int c = 0; c < cells.Length && c < target.Count; c++)
                {
                    int ci = target[c];
                    if (_cols[ci].Kind == 'X') nx = ParseNum(cells[c], out _);
                    else if (_cols[ci].Kind == 'Y') ny = ParseNum(cells[c], out _);
                }
                if (nx == null || ny == null) { nOver += last - r; break; }
                var h = new BoreHole { Name = _d.NextName(), X = Math.Round(nx.Value, 3), Y = Math.Round(ny.Value, 3) };
                _d.Holes.Add(h);
                _d.Normalize();
                hv = new HoleVm(h) { Moved = true, Touched = Touch };
                _holes.Add(hv);
                _dirty = true;
                nNew++;
            }
            for (int c = 0; c < cells.Length && c < target.Count; c++)
            {
                var (kind, li) = _cols[target[c]];
                if (kind == 'N') { nSkip++; continue; }          // 이름은 우리가 짓는다(겹치면 안 된다) — 엑셀의 공 이름 열은 건너뛴다
                double? v = ParseNum(cells[c], out bool bad);
                if (bad) { nBad++; continue; }
                switch (kind)
                {
                    case 'X': if (v != null) hv.X = v.Value; break;          // 좌표는 빈 칸을 받지 않는다(있던 값 그대로)
                    case 'Y': if (v != null) hv.Y = v.Value; break;
                    case 'W': hv.Water = v; break;
                    case 'L': hv[li] = v; break;
                }
                nCell++;
            }
        }
        try { _gBore.Items.Refresh(); } catch (System.Exception ex) { PipeLog.Line("[지층 창] 표 새로 그리기 미룸 — " + ex.Message); }
        AfterEdit();
        string msg = $"붙여넣기 — 칸 {nCell}";
        if (nNew > 0) msg += $" · 새 보링공 {nNew}";
        if (nSkip > 0) msg += $" · 이름 칸 {nSkip} 건너뜀";
        if (nBad > 0) msg += $" · 숫자 아님 {nBad}";
        if (nOver > 0) msg += $" · 좌표 없는 줄 {nOver} 못 넣음";
        Say(msg);
    }
}

/// <summary>도킹 창 «DH 관로 지층»을 연다(오른쪽 도킹 — «DH 관로» 창 자리에 번갈아 뜬다).</summary>
internal static class PipeStrataPalette
{
    private const string Title = "DH 관로 지층";
    private static PaletteSet? _ps;
    private static PipeStrataPanel? _panel;
    private static bool _hooked;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    internal static void Show()
    {
        if (PipeLog.Headless) return;
        double k = 1.0;
        try { k = Math.Clamp(GetDpiForSystem() / 96.0, 1.0, 4.0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (_ps == null)
        {
            _panel = new PipeStrataPanel();
            _ps = new PaletteSet(Title)
            {
                Style = PaletteSetStyles.ShowPropertiesMenu | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton,
                DockEnabled = DockSides.Left | DockSides.Right,
                MinimumSize = new System.Drawing.Size(360, 420),
            };
            _ps.AddVisual(Title, DockClose.Wrap(_panel, () => _ps));
            try { _ps.Size = new System.Drawing.Size((int)(PipeStrataPanel.PanelWidth * k), (int)(780 * k)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        if (!_hooked)
        {
            _hooked = true;
            try { AcadApp.DocumentManager.DocumentActivated += (_, e) => { HookUndo(e.Document); Reload(); }; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            // 다른 도면으로 넘어가기 직전: 치던 칸 · 아직 안 쓴 값(0.45초 미룸)을 지금 도면에 쓴다 — 안 그러면 새 도면을 읽으면서 사라진다
            try { AcadApp.DocumentManager.DocumentToBeDeactivated += (_, _) => _panel?.SaveNow(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { AcadApp.DocumentManager.DocumentToBeDestroyed += (_, e) => { try { Undoable.Remove(e.Document.UnmanagedObject); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        HookUndo(AcadApp.DocumentManager.MdiActiveDocument);
        DhDock.ShowRight(_ps, Title, (int)(PipeStrataPanel.PanelWidth * k));
        _panel?.Reload();
    }

    private static readonly HashSet<IntPtr> Undoable = new();

    /// <summary>
    /// 되돌리기(U · UNDO · REDO) 뒤에는 창이 든 값이 낡는다 — 도면의 값을 다시 읽는다.
    /// 안 그러면 다음에 칸 하나를 고칠 때 창의 낡은 값 전체가 다시 쓰여 되돌린 것이 무효가 된다(1128 검토 낮음).
    /// </summary>
    private static void HookUndo(Autodesk.AutoCAD.ApplicationServices.Document? doc)
    {
        try
        {
            if (doc == null || !Undoable.Add(doc.UnmanagedObject)) return;
            doc.CommandEnded += (_, e) =>
            {
                string n = (e.GlobalCommandName ?? "").ToUpperInvariant();
                if (n is not ("U" or "UNDO" or "REDO" or "MREDO")) return;
                try { if (_ps != null && _ps.Visible) _panel?.Reload(discard: true); } catch (System.Exception ex) { PipeLog.Line("[지층 창] " + ex.Message); }
            };
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>창이 떠 있으면 도면에서 다시 읽는다(도면 바꿈).</summary>
    internal static void Reload()
    {
        try { if (_ps != null && _ps.Visible) _panel?.Reload(); } catch (System.Exception ex) { PipeLog.Line("[지층 창] " + ex.Message); }
    }

    /// <summary>
    /// [평면에서 찍기]가 도는 동안 창을 잠근다 · 끝나면 풀고 도면의 값을 다시 읽는다.
    /// 찍는 동안 표를 고치면 두 쪽(명령이 든 값 · 창이 든 값)이 서로를 덮어써, 찍은 공이나 고친 값 가운데 하나가 사라진다(1128 재검토 보통) —
    /// 찍는 동안에는 명령만 값을 쓴다.
    /// </summary>
    internal static void Picking(bool on)
    {
        try
        {
            if (_panel == null) return;
            if (on) _panel.SaveNow();          // 창의 안 쓴 값을 먼저 쓴다 — 명령은 이 뒤에 도면에서 읽는다
            _panel.IsEnabled = !on;
            if (!on && _ps != null && _ps.Visible) _panel.Reload(discard: true);
        }
        catch (System.Exception ex) { PipeLog.Line("[지층 창] " + ex.Message); }
    }
}
