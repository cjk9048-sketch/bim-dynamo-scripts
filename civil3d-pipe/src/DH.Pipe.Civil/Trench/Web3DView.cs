using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Draw;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «웹 방식 3D가 좋아 · 웹 방식으로 바꿔»] 웹 3D 노선도 — 창 안에 웹 보기(WebView2)를 넣고 Web3D\index.html(WebGL)을 띄운다.
/// 그물은 애드인이 만들어(Trench3DMesh) 폴더에 쓰고, 화면은 그것을 읽어 DH 에어로사이트의 셰이더 식으로 그린다.
/// 웹 보기 부품은 부지정지 애드인과 같은 판(1.0.2478.35)을 쓰고, 자료 폴더는 따로(%LocalAppData%\DHPipe\webview) 잡는다 — 한 Civil 안에서 서로 부딪히지 않게.
/// 못 띄우면 Failed 를 알린다(창이 WPF 3D 로 바꿔 보인다).
/// </summary>
internal sealed class Web3DView : Grid
{
    private const string Host = "dhpipe.3d";
    private static CoreWebView2Environment? _env;
    private static string BaseDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe");
    private static string SceneDir => Path.Combine(BaseDir, "web3d");

    private readonly TextBlock _wait = new() { Text = "3D 여는 중…", Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xD2, 0xD8)), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private WebView2? _web;
    private bool _ready, _starting, _dead;
    private List<TrenchSlice> _slices = new();
    private Func<int, Color> _colorOf = _ => Colors.Gray;
    private PipeSat.Backdrop? _pic;
    private int _sel = -2;
    private bool _everSet;
    private Func<int, double, double, string>? _labelOf;
    private bool _labelsOn = true;

    /// <summary>이름표를 켜고 끈다.</summary>
    internal void ShowLabels(bool on) { _labelsOn = on; Say("{\"cmd\":\"labels\",\"on\":" + (on ? "true" : "false") + "}"); }

    /// <summary>터파기를 눌렀다(구간 번호 · 전체 구간 기본 = −1).</summary>
    internal event Action<int>? Picked;
    /// <summary>뷰 안의 [평면] 단추 · 라벨 체크가 눌렸다.</summary>
    internal event Action? FlatAsked;
    internal event Action? PartsChanged;
    /// <summary>화면이 장면을 다 읽었다(세모 번호 수).</summary>
    internal event Action<int>? Ready;
    /// <summary>화면 밖 시험용 — 지금 웹 보기에 그려진 것을 PNG 로 찍는다.</summary>
    internal async System.Threading.Tasks.Task CaptureAsync(string path)
    {
        if (_web?.CoreWebView2 == null) return;
        using var fs = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }
    /// <summary>웹 3D 를 못 띄웠다(까닭).</summary>
    internal event Action<string>? Failed;

    internal Web3DView()
    {
        Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x3B, 0x4C), Color.FromRgb(0x0E, 0x13, 0x19), 90);
        Children.Add(_wait);
    }

    /// <summary>자료를 넣고 다시 그린다. keepView = 보는 자리를 그대로 둔다(같은 노선을 고쳤을 때).</summary>
    internal void Set(List<TrenchSlice> slices, Func<int, Color> colorOf, bool keepView, Func<int, double, double, string>? labelOf = null)
    {
        _slices = slices; _colorOf = colorOf; _labelOf = labelOf;
        Push(fit: !keepView || !_everSet);
        _everSet = true;
    }

    internal void SetBackdrop(PipeSat.Backdrop? pic) { _pic = pic; if (_everSet) Push(fit: false); }

    /// <summary>구간을 고른다 — 그 구간으로 다가가고 테가 밝아진다.</summary>
    internal void Select(int index, bool fly = true)
    {
        if (_sel == index) return;
        _sel = index;
        Say($"{{\"cmd\":\"sel\",\"i\":{index},\"fly\":{(fly ? "true" : "false")}}}");
    }

    internal void Fit() => Say("{\"cmd\":\"fit\"}");

    private void Say(string json)
    {
        if (!_ready || _web?.CoreWebView2 == null) return;
        try { _web.CoreWebView2.PostWebMessageAsString(json); } catch (Exception ex) { PipeLog.Line("[웹 3D] 말 못 보냄 — " + ex.Message); }
    }

    /// <summary>장면을 폴더에 쓰고 화면에 «다시 읽어라»고 알린다(아직 안 떴으면 띄우기부터).</summary>
    private void Push(bool fit)
    {
        if (_dead) return;
        try
        {
            Web3DScene.Write(SceneDir, _slices, _colorOf, _sel, fit, fly: fit && _sel >= 0, _pic, _labelOf);
        }
        catch (Exception ex) { Fail("장면을 못 씀 — " + ex.Message); return; }
        if (_ready) { Say("{\"cmd\":\"load\"}"); return; }
        if (_starting) return;
        _starting = true;
        _ = InitAsync();
    }

    private async System.Threading.Tasks.Task InitAsync()
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(BaseDir, "webview"));
            // 환경은 프로세스에 하나(부지정지 애드인의 것과는 자료 폴더가 달라 따로 돈다)
            _env ??= await CoreWebView2Environment.CreateAsync(null, Path.Combine(BaseDir, "webview"));
            // 붙이고 나서 띄운다 — 순서를 바꾸면 검은 네모가 된다(부지정지 지도 창에서 겪음)
            var web = new WebView2();
            _web = web;
            try { web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(14, 19, 25); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            Children.Insert(0, web);
            await web.EnsureCoreWebView2Async(_env);
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping(Host, SceneDir, CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) _env = null;
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    Fail("3D 엔진이 멈춤 — " + e.ProcessFailedKind);
            };
            core.NavigationStarting += (_, e) =>
            {
                string u = e.Uri ?? "";
                if (!u.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !u.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => { e.Handled = true; };
            // 띄우는 사이에 고른 구간 · 위성사진이 바뀌었을 수 있다 → 지금 값으로 장면을 한 번 더 쓴 뒤 화면을 연다
            try { Web3DScene.Write(SceneDir, _slices, _colorOf, _sel, fit: true, fly: _sel >= 0, _pic, _labelOf); } catch (Exception ex) { PipeLog.Line("[웹 3D] 장면 다시 쓰기 — " + ex.Message); }
            _ready = true;
            _wait.Visibility = Visibility.Collapsed;
            core.Navigate($"https://{Host}/index.html");          // 화면이 뜨면서 scene.json · scene.bin 을 스스로 읽는다
        }
        catch (Exception ex)
        {
            _starting = false;
            Fail(ex.GetType().Name + " — " + ex.Message);
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var root = doc.RootElement;
            if (root.TryGetProperty("pick", out var p)) Picked?.Invoke((int)Math.Round(p.GetDouble()));
            else if (root.TryGetProperty("ready", out var r)) { if (!_labelsOn) ShowLabels(false); Ready?.Invoke((int)Math.Round(r.GetDouble())); }
            else if (root.TryGetProperty("fail", out var f)) Fail("화면 — " + f.GetString());
            else if (root.TryGetProperty("parts", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.GetArrayLength() == 3)
            {
                for (int i = 0; i < 3; i++) Web3DScene.Show[i] = ps[i].GetBoolean();
                PartsChanged?.Invoke();
            }
            else if (root.TryGetProperty("mode", out _)) FlatAsked?.Invoke();
        }
        catch (Exception ex) { PipeLog.Line("[웹 3D] 받은 말 — " + ex.Message); }
    }

    private void Fail(string why)
    {
        if (_dead) return;
        _dead = true;
        PipeLog.Line("[웹 3D] 못 띄움 — " + why);
        try { if (_web != null) { Children.Remove(_web); _web.Dispose(); _web = null; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _wait.Text = "웹 3D 를 못 띄움";
        _wait.Visibility = Visibility.Visible;
        try { Failed?.Invoke(why); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>창을 닫을 때 — 웹 보기를 내려놓는다.</summary>
    internal void Close()
    {
        _dead = true;
        try { if (_web != null) { Children.Remove(_web); _web.Dispose(); _web = null; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }
}
