using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// EPANET 모드의 창 모양 — 이 PC 에 깔린 EPANET(윈도우 11 의 기본 조작 부품)과 같은 꼴.
/// ★[JACK 1203 «창들도 EPANET 보다 우리 게 더 옛날 스타일 — 스타일도 EPANET 과 똑같이 · 버튼들까지»]
///   WPF 의 기본 꼴(각진 회색 단추)이 옛날 것으로 보였다 → 단추 = 흰 바탕 · 둥근 모서리 · 옅은 테 / 글 칸 = 흰 바탕 · 아래 줄 / 고르는 칸 = 둥근 테 + 꺾쇠.
///   EPANET 쪽 창은 모두 여기의 ShowModal · ShowModeless 로 띄운다.
/// </summary>
internal static class EpaStyle
{
    private const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='Button'>
    <Setter Property='Background' Value='#FDFDFD'/>
    <Setter Property='BorderBrush' Value='#D0D0D0'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Foreground' Value='#1B1B1B'/>
    <Setter Property='Padding' Value='8,1'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='4'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' Margin='{TemplateBinding Padding}' RecognizesAccessKey='True'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsDefaulted' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#0067C0'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#0067C0'/></Trigger>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='#E0EEF9'/><Setter TargetName='bd' Property='BorderBrush' Value='#0078D4'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='bd' Property='Background' Value='#CCE4F7'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.5'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='White'/>
    <Setter Property='BorderBrush' Value='#8A8A8A'/>
    <Setter Property='BorderThickness' Value='0,0,0,1'/>
    <Setter Property='Padding' Value='3,1'/>
    <Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' SnapsToDevicePixels='True'>
            <ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden' Margin='{TemplateBinding Padding}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#0067C0'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='bd' Property='Opacity' Value='0.6'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ComboBox'>
    <Setter Property='Background' Value='White'/>
    <Setter Property='BorderBrush' Value='#8A8A8A'/>
    <Setter Property='Foreground' Value='#1B1B1B'/>
    <Setter Property='ScrollViewer.VerticalScrollBarVisibility' Value='Auto'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ComboBox'>
          <Grid SnapsToDevicePixels='True'>
            <ToggleButton x:Name='tg' Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
              <ToggleButton.Template>
                <ControlTemplate TargetType='ToggleButton'>
                  <Border x:Name='bd' Background='White' BorderBrush='#8A8A8A' BorderThickness='1' CornerRadius='3'>
                    <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,1,8,0' Data='M0 0 L4 4 L8 0' Stroke='#404040' StrokeThickness='1.1'/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='#0078D4'/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter IsHitTestVisible='False' Margin='6,1,24,1' VerticalAlignment='Center' HorizontalAlignment='Left' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'/>
            <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='None' IsOpen='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}}'>
              <Border Background='White' BorderBrush='#8A8A8A' BorderThickness='1' MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                <ScrollViewer><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

    private static ResourceDictionary? _dict;
    private static bool _failed;

    /// <summary>창에 EPANET 꼴을 입힌다(여러 번 불러도 한 번만).</summary>
    internal static void Apply(Window w)
    {
        if (_failed) return;
        try
        {
            _dict ??= (ResourceDictionary)XamlReader.Parse(Xaml);
            if (!w.Resources.MergedDictionaries.Contains(_dict)) w.Resources.MergedDictionaries.Add(_dict);
            w.FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            w.UseLayoutRounding = true;
        }
        catch (System.Exception ex) { _failed = true; PipeLog.Line("[EPANET] 창 꼴 — " + ex.Message); }
    }

    internal static bool? ShowModal(Window w) { Apply(w); return AcadApp.ShowModalWindow(w); }
    internal static void ShowModeless(Window w) { Apply(w); AcadApp.ShowModelessWindow(w); }
}
