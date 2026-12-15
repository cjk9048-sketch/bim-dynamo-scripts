using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1215 «DBF편집기 마우스 오른쪽 메뉴 스타일이 너무 올드해 — 에어로사이트 참고»]
/// 오른쪽 단추 메뉴의 한 벌 모양(에어로사이트 map3d #ctxMenu 꼴): 어두운 둥근 상자 · 줄마다 청록 아이콘 · 둥근 강조 줄 · 오른쪽에 옅은 글(단축키 · 개수).
/// 이 파일은 다른 창 코드에 기대지 않는다(모양만 따로 그려 볼 수 있게). 하위 메뉴는 없다.
/// </summary>
internal static class PipeMenu
{
    private static ResourceDictionary? _look;
    private static ResourceDictionary Look => _look ??= (ResourceDictionary)XamlReader.Parse(LookXaml);

    /// <summary>빈 메뉴 — title 이 있으면 맨 위에 작은 옅은 글(열 이름).</summary>
    internal static ContextMenu New(string title = "")
    {
        var m = new ContextMenu();
        m.Resources.MergedDictionaries.Add(Look);
        m.Style = (Style)Look["PipeMenuBox"];
        if (title.Length > 0) m.Items.Add(Head(title));
        return m;
    }

    /// <summary>누를 수 없는 작은 제목 줄.</summary>
    internal static MenuItem Head(string text) => new() { Header = text, IsEnabled = false, Style = (Style)Look["PipeMenuHead"] };

    /// <param name="icon">아이콘 이름(Icons 의 열쇠) · 빈 글 = 아이콘 없음.</param>
    /// <param name="hint">오른쪽 옅은 글(단축키 · 개수).</param>
    /// <param name="warn">지우는 일 — 올리면 붉게.</param>
    internal static MenuItem Item(string text, string icon, Action run, bool enabled = true, string hint = "", bool warn = false)
    {
        var it = new MenuItem { Header = text, IsEnabled = enabled, InputGestureText = hint, Tag = warn ? "warn" : null };
        if (Icons.TryGetValue(icon, out string? d)) it.Icon = System.Windows.Media.Geometry.Parse(d);
        it.Click += (_, _) => run();
        return it;
    }

    /// <summary>구분선 — 맨 앞이거나 바로 앞이 구분선 · 제목이면 안 넣는다.</summary>
    internal static void Split(ContextMenu m)
    {
        if (m.Items.Count == 0 || m.Items[^1] is Separator) return;
        if (m.Items.Count == 1 && m.Items[0] is MenuItem { IsEnabled: false, Icon: null }) return;
        m.Items.Add(new Separator());
    }

    /// <summary>24 × 24 칸의 선 그림.</summary>
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["copy"] = "M 9,9 H 20 V 20 H 9 Z M 5,15 H 4 V 4 H 15 V 5",
        ["paste"] = "M 8,5 H 5 V 21 H 19 V 5 H 16 M 8,3 H 16 V 7 H 8 Z M 9,12 H 15 M 9,16 H 15",
        ["erase"] = "M 8,20 L 3,15 L 14,4 L 21,11 L 12,20 Z M 8.5,9.5 L 15.5,16.5 M 12,20 H 21",
        ["only"] = "M 2,12 C 5,6.5 8.5,5 12,5 C 15.5,5 19,6.5 22,12 C 19,17.5 15.5,19 12,19 C 8.5,19 5,17.5 2,12 Z M 9,12 A 3,3 0 1 1 15,12 A 3,3 0 1 1 9,12 Z",
        ["find"] = "M 4,11 A 7,7 0 1 1 18,11 A 7,7 0 1 1 4,11 Z M 16,16 L 21,21",
        ["pick"] = "M 5,12 A 7,7 0 1 1 19,12 A 7,7 0 1 1 5,12 Z M 12,2 V 8 M 12,16 V 22 M 2,12 H 8 M 16,12 H 22",
        ["pickall"] = "M 3,8 V 3 H 8 M 16,3 H 21 V 8 M 21,16 V 21 H 16 M 8,21 H 3 V 16 M 8,8 H 16 V 16 H 8 Z",
        ["left"] = "M 13,4 H 20 V 20 H 13 Z M 6,9 V 15 M 3,12 H 9",
        ["right"] = "M 4,4 H 11 V 20 H 4 Z M 18,9 V 15 M 15,12 H 21",
        ["trash"] = "M 3,6 H 21 M 8,6 V 3 H 16 V 6 M 6,6 L 7,21 H 17 L 18,6 M 10,11 V 16 M 14,11 V 16",
        ["asc"] = "M 7,20 V 4 M 3,8 L 7,4 L 11,8 M 14,6 H 16 M 14,12 H 18.5 M 14,18 H 21",
        ["desc"] = "M 7,4 V 20 M 3,16 L 7,20 L 11,16 M 14,6 H 21 M 14,12 H 18.5 M 14,18 H 16",
        ["filter"] = "M 3,4 H 21 L 14,12.5 V 19 L 10,21 V 12.5 Z",
        ["unfilter"] = "M 10,4 H 21 L 14,12.5 V 19 L 10,21 V 12.5 L 7.5,9.5 M 2,2 L 7,7 M 7,2 L 2,7",
        ["rename"] = "M 4,20 L 5,15.5 L 16,4.5 L 19.5,8 L 8.5,19 Z M 13.5,7 L 17,10.5",
    };

    private const string LookXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <SolidColorBrush x:Key="MInk" Color="#DFE5E9"/>
  <SolidColorBrush x:Key="MSub" Color="#8D979E"/>
  <SolidColorBrush x:Key="MAcc" Color="#27C8E6"/>
  <SolidColorBrush x:Key="MHi" Color="#363A3F"/>

  <Style x:Key="PipeMenuBox" TargetType="ContextMenu">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="FontSize" Value="12.5"/>
    <Setter Property="Foreground" Value="{StaticResource MInk}"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="Grid.IsSharedSizeScope" Value="True"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ContextMenu">
          <Grid Margin="4,2,18,20">
            <Border Background="#1F2124" CornerRadius="10">
              <Border.Effect><DropShadowEffect Color="#000000" BlurRadius="18" ShadowDepth="4" Direction="270" Opacity="0.5"/></Border.Effect>
            </Border>
            <Border Background="#1F2124" BorderBrush="#43484E" BorderThickness="1" CornerRadius="10" Padding="4" MinWidth="212">
              <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" CanContentScroll="False" Focusable="False">
                <ScrollViewer.Resources>
                  <Style TargetType="ScrollBar">
                    <Setter Property="Width" Value="8"/>
                    <Setter Property="MinWidth" Value="8"/>
                    <Setter Property="Template">
                      <Setter.Value>
                        <ControlTemplate TargetType="ScrollBar">
                          <Track x:Name="PART_Track" IsDirectionReversed="True">
                            <Track.Thumb>
                              <Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#565C63" CornerRadius="3" Margin="1,0"/></ControlTemplate></Thumb.Template></Thumb>
                            </Track.Thumb>
                          </Track>
                        </ControlTemplate>
                      </Setter.Value>
                    </Setter>
                  </Style>
                </ScrollViewer.Resources>
                <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/>
              </ScrollViewer>
            </Border>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="PipeMenuHead" TargetType="MenuItem">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="MenuItem">
          <TextBlock Text="{TemplateBinding Header}" Foreground="{StaticResource MSub}" FontSize="11" Margin="9,4,9,5" MaxWidth="320" HorizontalAlignment="Left" TextTrimming="CharacterEllipsis"/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="MenuItem">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Foreground" Value="{StaticResource MInk}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="MenuItem">
          <Border x:Name="bd" Background="Transparent" CornerRadius="7" Height="28" Padding="8,0,10,0">
            <Grid x:Name="row">
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width="25"/>
                <ColumnDefinition Width="*"/>
                <ColumnDefinition Width="Auto" SharedSizeGroup="PipeMenuHint"/>
              </Grid.ColumnDefinitions>
              <Viewbox Width="16" Height="16" HorizontalAlignment="Left" VerticalAlignment="Center">
                <Canvas Width="24" Height="24">
                  <Path x:Name="ic" Data="{Binding Icon, RelativeSource={RelativeSource TemplatedParent}}" Stroke="{StaticResource MAcc}" StrokeThickness="1.9" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round"/>
                  <Path x:Name="tick" Data="M 4,12.5 L 10,18.5 L 20,6.5" Stroke="{StaticResource MAcc}" StrokeThickness="2.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Visibility="Collapsed"/>
                </Canvas>
              </Viewbox>
              <TextBlock Grid.Column="1" Text="{TemplateBinding Header}" Foreground="{TemplateBinding Foreground}" VerticalAlignment="Center" MaxWidth="300" HorizontalAlignment="Left" TextTrimming="CharacterEllipsis"/>
              <TextBlock Grid.Column="2" Text="{TemplateBinding InputGestureText}" Foreground="{StaticResource MSub}" FontSize="11" VerticalAlignment="Center" HorizontalAlignment="Right" Margin="22,0,0,0"/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True"><Setter TargetName="tick" Property="Visibility" Value="Visible"/></Trigger>
            <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="bd" Property="Background" Value="{StaticResource MHi}"/></Trigger>
            <MultiTrigger>
              <MultiTrigger.Conditions><Condition Property="IsHighlighted" Value="True"/><Condition Property="Tag" Value="warn"/></MultiTrigger.Conditions>
              <Setter TargetName="bd" Property="Background" Value="#3A2426"/>
              <Setter TargetName="ic" Property="Stroke" Value="#F87171"/>
            </MultiTrigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="row" Property="Opacity" Value="0.38"/><Setter TargetName="bd" Property="Background" Value="Transparent"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Separator"><Border Height="1" Margin="6,4" Background="#35393E"/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>
""";
}
