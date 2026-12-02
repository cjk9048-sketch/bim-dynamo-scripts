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

// PipePanel 의 한 부분: 종단 — 만들기 · 축척 · 종단뷰 · 종단도면
internal sealed partial class PipePanel : UserControl
{
    // ★[JACK 1202 «넘어가는 것은 프로그램이 인식해 축척 적용 단추가 "축척 재계산 필요"로 바뀌고 깜박»]
    private Button? _scaleBtn;
    private System.Windows.Threading.DispatcherTimer? _scaleBlink;
    private bool _scaleStale;

    /// <summary>[축척 적용] 단추를 평소 모양 ↔ «축척 재계산 필요»(주황 · 깜박임)로 바꾼다.</summary>
    private void ScaleStale(bool on, double overMm)
    {
        if (_scaleBtn == null) return;
        var label = (_scaleBtn.Content as DockPanel)?.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<TextBlock>().FirstOrDefault();
        if (label != null)
        {
            label.Text = on ? "축척 재계산 필요" : "축척 적용";
            label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        _scaleBtn.ToolTip = on
            ? $"라벨 · 관이 종단 자리를 {overMm:0} mm 넘음 — 누르면 지금 설계 기준으로 축척 · 끊는 곳을 다시 계산해 그림(관 높이는 그대로)"
            : "관 높이(손으로 고친 PVI)는 그대로 두고 축척 · 평면 높이만 바꿔 같은 자리에 다시 그림 (DHPIPEPROFPLACE)";
        if (on == _scaleStale) return;
        _scaleStale = on;
        if (!on)
        {
            _scaleBlink?.Stop();
            _scaleBtn.ClearValue(Control.BorderBrushProperty); _scaleBtn.ClearValue(Control.BorderThicknessProperty); _scaleBtn.ClearValue(Control.BackgroundProperty);
            return;
        }
        var edge = new SolidColorBrush(Color.FromRgb(0xD9, 0x78, 0x2D));
        var fillA = new SolidColorBrush(Color.FromRgb(0xFD, 0xEC, 0xDD));
        var fillB = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        _scaleBtn.BorderBrush = edge; _scaleBtn.BorderThickness = new Thickness(1.5); _scaleBtn.Background = fillA;
        bool flip = false;
        _scaleBlink ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _scaleBlink.Tick -= BlinkTick;
        _scaleBlink.Tick += BlinkTick;
        _scaleBlink.Start();
        void BlinkTick(object? sender, EventArgs e) { flip = !flip; if (_scaleBtn != null && _scaleStale) _scaleBtn.Background = flip ? fillB : fillA; }
    }

    /// <summary>명령에 넘기는 끊는 곳의 한도: 지킴 = 한도 없음 · 정한 곳까지 = 칸의 수(1 이상) · 안 끊음 = 0.</summary>
    private string BreakArg() => _pCut.IsChecked == true ? Standards.BreaksFree.ToString(CultureInfo.InvariantCulture) : "0";
}
