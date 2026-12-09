using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using DH.Grading.Civil;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «만드는 창들 전부 그래픽 수준 · 스타일을 올려 / 글씨체는 전부 통일 · 단순 검은 글씨 금지 · 회색빛 도는 글씨»
///   → 스샷 «드론 에어로사이트에서 쓴 이 테마 좋거든 — 그 느낌으로 작성기 두 개만 다시 꾸며»]
/// 관로 팝업 창의 한 벌 모양(에어로사이트 느낌): 어두운 바탕 · 둥근 카드 · 청록 강조 · 회색빛 흰 글자 · 글씨체 하나.
/// 터파기 구간 설정 · 터파기 횡단 작성기 두 창이 쓴다(도킹 창은 그대로 밝은 모양).
/// </summary>
internal static class PipeUi
{
    private static SolidColorBrush B(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }

    /// <summary>모든 글자의 글씨체(창 · 단추 · 그림).</summary>
    internal static readonly FontFamily Font = DhBrand.Ui;
    internal static readonly Typeface Face = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    internal static readonly Typeface FaceBold = new(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>글자 색 — 순백이 아니라 회색빛이 도는 흰색.</summary>
    internal static readonly Color InkColor = Color.FromRgb(0xDF, 0xE5, 0xE9);
    internal static readonly SolidColorBrush Ink = B(0xDF, 0xE5, 0xE9);
    /// <summary>밝은 바탕(도킹 창의 미리보기)에서 쓰는 먹색.</summary>
    internal static readonly Color LightInk = Color.FromRgb(0x46, 0x52, 0x56);
    /// <summary>옅은 글자(이름표 · 도움 글).</summary>
    internal static readonly SolidColorBrush Sub = B(0x8D, 0x97, 0x9E);
    /// <summary>강조(제목 · 고른 것 · 기본 단추) — 에어로사이트의 청록.</summary>
    internal static readonly Color AccentColor = Color.FromRgb(0x27, 0xC8, 0xE6);
    internal static readonly SolidColorBrush Accent = B(0x27, 0xC8, 0xE6);
    internal static readonly SolidColorBrush Warn = B(0xFF, 0x7E, 0x70);
    internal static readonly SolidColorBrush Line = B(0x38, 0x3C, 0x41);
    internal static readonly SolidColorBrush Wall = B(0x18, 0x19, 0x1C);
    internal static readonly SolidColorBrush Card = B(0x22, 0x24, 0x27);
    internal static readonly SolidColorBrush Field = B(0x1B, 0x1D, 0x20);
    /// <summary>고른 줄 · 올린 단추의 옅은 청록.</summary>
    internal static readonly SolidColorBrush Tint = B(0x1C, 0x3A, 0x43);
    /// <summary>그림 자리(단면 · 노선도)의 바탕.</summary>
    internal static readonly Color ViewColor = Color.FromRgb(0x13, 0x15, 0x17);
    internal static readonly SolidColorBrush View = B(0x13, 0x15, 0x17);

    /// <summary>구간 · 범례 색(차례로 돌려 쓴다) — 어두운 바탕에서 또렷한 한 벌.</summary>
    internal static readonly Color[] Palette =
    {
        Color.FromRgb(0x27, 0xC8, 0xE6), Color.FromRgb(0xF2, 0x8C, 0x4B), Color.FromRgb(0x7F, 0x92, 0xF0), Color.FromRgb(0xE0, 0x6A, 0xB0),
        Color.FromRgb(0x8F, 0xCB, 0x52), Color.FromRgb(0xE8, 0xBE, 0x3A), Color.FromRgb(0xB0, 0x8A, 0xE6), Color.FromRgb(0xF0, 0x6E, 0x6E),
        Color.FromRgb(0x4F, 0xB0, 0xEA), Color.FromRgb(0xB5, 0xBC, 0x66),
    };
    /// <summary>구간을 안 정한 곳(기본)의 색.</summary>
    internal static readonly Color BaseColor = Color.FromRgb(0x6F, 0x79, 0x80);

    internal static TextBlock Lab(string t) => new() { Text = t, Foreground = Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 6) };
    internal static TextBlock Text(string t, double size = 12) => new() { Text = t, Foreground = Ink, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    internal static TextBlock Note(string t) => new() { Text = t, Foreground = Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };

    /// <summary>둥근 카드 — 제목(청록) + 내용.</summary>
    internal static Border CardOf(string title, UIElement body, Thickness? margin = null)
    {
        var sp = new StackPanel();
        if (title.Length > 0)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 9) };
            head.Children.Add(new Border { Width = 3, Height = 13, Background = Accent, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = title, Foreground = Ink, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(head);
        }
        sp.Children.Add(body);
        return new Border
        {
            Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 12, 8), Margin = margin ?? new Thickness(0, 0, 0, 10), Child = sp,
        };
    }

    /// <summary>
    /// 남는 높이를 다 쓰는 카드 — 내용이 길면 그 안에서 스크롤된다.
    /// (CardOf 는 내용을 제 높이대로 쌓아서, 안의 스크롤 칸이 끝없이 늘어나 스크롤이 안 생긴다 — JACK 1202 «구간 목록이 많아져도 스크롤이 안 생겨»)
    /// </summary>
    internal static Border CardFill(string title, UIElement body, Thickness? margin = null)
    {
        var dock = new DockPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 9) };
        head.Children.Add(new Border { Width = 3, Height = 13, Background = Accent, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock { Text = title, Foreground = Ink, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(body);
        return new Border
        {
            Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 12, 8), Margin = margin ?? new Thickness(0, 0, 0, 10), Child = dock,
        };
    }

    /// <summary>그림 자리(어두운 바탕 · 둥근 테두리).</summary>
    internal static Border Frame(UIElement child) => new()
    {
        Background = View, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = child,
    };

    internal static Button Btn(string text, string tip, Action run, bool primary = false)
    {
        var b = new Button { Content = text, Height = 30, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip };
        if (primary) Primary(b);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>기본 동작 단추(청록 바탕 · 어두운 글자).</summary>
    internal static void Primary(Button b)
    {
        try { if (Skin["PipePrimary"] is Style st) b.Style = st; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>작은 색 네모(범례 · 목록의 구간 색).</summary>
    internal static Border Swatch(Color c, double size = 12) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
    };

    // ---------------------------------------------------------------- 모양표(어두운 한 벌)
    private static ResourceDictionary? _skin;
    internal static ResourceDictionary Skin => _skin ??= (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(SkinXaml);

    private const string SkinXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <SolidColorBrush x:Key="Ink" Color="#DFE5E9"/>
  <SolidColorBrush x:Key="Sub" Color="#8D979E"/>
  <SolidColorBrush x:Key="Line" Color="#3A3E44"/>
  <SolidColorBrush x:Key="Field" Color="#1B1D20"/>
  <SolidColorBrush x:Key="Raise" Color="#2B2E32"/>
  <SolidColorBrush x:Key="RaiseHi" Color="#35393E"/>
  <SolidColorBrush x:Key="Accent" Color="#27C8E6"/>
  <SolidColorBrush x:Key="AccentHi" Color="#5AD8EF"/>
  <SolidColorBrush x:Key="Tint" Color="#1C3A43"/>

  <Style TargetType="TextBox">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="CaretBrush" Value="{StaticResource Accent}"/>
    <Setter Property="SelectionBrush" Value="{StaticResource Accent}"/>
    <Setter Property="Padding" Value="7,0"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TextBox">
          <Border x:Name="bd" Background="{StaticResource Field}" BorderBrush="{StaticResource Line}" BorderThickness="1" CornerRadius="6">
            <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="BorderBrush" Value="#565C63"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="bd" Property="BorderBrush" Value="{StaticResource Accent}"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="Button">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="bd" Background="{StaticResource Raise}" BorderBrush="{StaticResource Line}" BorderThickness="1" CornerRadius="7">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center" Margin="{TemplateBinding Padding}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="{StaticResource RaiseHi}"/><Setter TargetName="bd" Property="BorderBrush" Value="#5A6068"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="bd" Property="Background" Value="{StaticResource Tint}"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.4"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="PipePrimary" TargetType="Button">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="FontWeight" Value="SemiBold"/>
    <Setter Property="Foreground" Value="#06272E"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="bd" Background="{StaticResource Accent}" CornerRadius="8">
            <Border.Effect><DropShadowEffect Color="#27C8E6" BlurRadius="14" ShadowDepth="0" Opacity="0.35"/></Border.Effect>
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" Margin="{TemplateBinding Padding}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="{StaticResource AccentHi}"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="bd" Property="Opacity" Value="0.4"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <ControlTemplate x:Key="ComboToggle" TargetType="ToggleButton">
    <Border x:Name="bd" Background="{StaticResource Field}" BorderBrush="{StaticResource Line}" BorderThickness="1" CornerRadius="6">
      <Path HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,10,0" Data="M 0,0 L 4.5,4.5 L 9,0" Stroke="{StaticResource Sub}" StrokeThickness="1.5" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="BorderBrush" Value="#565C63"/></Trigger>
      <Trigger Property="IsChecked" Value="True"><Setter TargetName="bd" Property="BorderBrush" Value="{StaticResource Accent}"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <Style TargetType="ComboBox">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBox">
          <Grid x:Name="root">
            <ToggleButton Template="{StaticResource ComboToggle}" Focusable="False" ClickMode="Press"
                          IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"/>
            <ContentPresenter IsHitTestVisible="False" Margin="9,0,26,0" VerticalAlignment="Center" HorizontalAlignment="Left"
                              Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"/>
            <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade"
                   IsOpen="{TemplateBinding IsDropDownOpen}">
              <Border Background="#26292D" BorderBrush="#4A4F56" BorderThickness="1" CornerRadius="8" Margin="0,3,0,0" Padding="3"
                      MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="{TemplateBinding MaxDropDownHeight}">
                <ScrollViewer VerticalScrollBarVisibility="Auto"><ItemsPresenter/></ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="root" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ComboBoxItem">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBoxItem">
          <Border x:Name="bd" Background="Transparent" CornerRadius="5" Padding="8,5">
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="bd" Property="Background" Value="{StaticResource Tint}"/></Trigger>
            <Trigger Property="IsSelected" Value="True"><Setter Property="Foreground" Value="{StaticResource Accent}"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="CheckBox">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <StackPanel Orientation="Horizontal" Background="Transparent">
            <Border x:Name="box" Width="17" Height="17" CornerRadius="4" Background="{StaticResource Field}" BorderBrush="#565C63" BorderThickness="1" VerticalAlignment="Center">
              <Path x:Name="tick" Data="M 3.5,8.5 L 7,12 L 13,5" Stroke="#06272E" StrokeThickness="2" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Visibility="Collapsed"/>
            </Border>
            <ContentPresenter Margin="7,0,0,0" VerticalAlignment="Center"/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="tick" Property="Visibility" Value="Visible"/>
              <Setter TargetName="box" Property="Background" Value="{StaticResource Accent}"/>
              <Setter TargetName="box" Property="BorderBrush" Value="{StaticResource Accent}"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ToolTip">
    <Setter Property="FontFamily" Value="Malgun Gothic"/>
    <Setter Property="Foreground" Value="{StaticResource Ink}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ToolTip">
          <Border Background="#2B2E32" BorderBrush="#4A4F56" BorderThickness="1" CornerRadius="6" Padding="9,6">
            <ContentPresenter/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="9"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Track x:Name="PART_Track" IsDirectionReversed="True">
            <Track.Thumb>
              <Thumb>
                <Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#4A4F56" CornerRadius="4" Margin="2,0"/></ControlTemplate></Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <!-- ★[JACK 1207 «가로 스크롤바가 이상해 — 다 그래»] 가로는 폭 9 · 세로 방향 그대로 쓰여 가운데 가는 막대만 보였다 → 가로 전용(높이 9 · 왼쪽 → 오른쪽) -->
    <Style.Triggers>
      <Trigger Property="Orientation" Value="Horizontal">
        <Setter Property="Width" Value="Auto"/>
        <Setter Property="Height" Value="9"/>
        <Setter Property="Template">
          <Setter.Value>
            <ControlTemplate TargetType="ScrollBar">
              <Track x:Name="PART_Track" IsDirectionReversed="False">
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#4A4F56" CornerRadius="4" Margin="0,2"/></ControlTemplate></Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>
</ResourceDictionary>
""";

    /// <summary>
    /// 창 한 벌(에어로사이트 느낌): 어두운 머리띠(흰 로고 · 제목 · 닫기) · 본문 · 바닥(왼쪽 상태 글 + 오른쪽 단추).
    /// 꾸미다 실패하면 본문만 붙인다(창은 뜬다).
    /// </summary>
    internal static void Shell(Window w, string title, string? subtitle, UIElement body, UIElement? status, params Button[] buttons)
    {
        try
        {
            try { DhBrand.KeepOnCivil(w); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (!w.Resources.MergedDictionaries.Contains(Skin)) w.Resources.MergedDictionaries.Add(Skin);
            TextElement.SetFontFamily(w, Font);
            TextElement.SetFontSize(w, 12);
            TextElement.SetForeground(w, Ink);
            w.Foreground = Ink;
            w.FontFamily = Font;
            w.WindowStyle = WindowStyle.None;
            w.ResizeMode = ResizeMode.CanResizeWithGrip;
            w.Background = Wall;
            w.ShowInTaskbar = false;
            w.Title = title;

            // ---- 머리띠: 흰 로고 | 제목 · 부제 | 닫기
            var bar = new DockPanel { Margin = new Thickness(18, 12, 10, 12), LastChildFill = true, Background = Brushes.Transparent };
            var close = new Button { Content = "✕", Width = 34, Height = 30, Padding = new Thickness(0), ToolTip = "닫기", FontSize = 12 };
            close.Click += (_, _) => w.Close();
            DockPanel.SetDock(close, Dock.Right);
            bar.Children.Add(close);
            try
            {
                {
                    // 회사 이름(흰 글자) — 로고 그림은 바탕이 불투명이라 어두운 머리띠에 못 쓴다
                    var white = new TextBlock { Text = "DOHWA", Foreground = Ink, FontSize = 18, FontWeight = FontWeights.ExtraBold, FontFamily = new FontFamily("Segoe UI"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                    DockPanel.SetDock(white, Dock.Left);
                    bar.Children.Add(white);
                    var sep = new Border { Width = 1, Height = 22, Background = Line, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(sep, Dock.Left);
                    bar.Children.Add(sep);
                }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            var titles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock { Text = title, Foreground = Accent, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            if (!string.IsNullOrEmpty(subtitle)) titles.Children.Add(new TextBlock { Text = subtitle, Foreground = Sub, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 1, 0, 0) });
            bar.Children.Add(titles);
            var head = new Border { Background = B(0x14, 0x15, 0x18), Child = bar };
            head.MouseLeftButtonDown += (_, e) => { try { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };

            var grid = new Grid();
            for (int i = 0; i < 5; i++) grid.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            void Put(UIElement e, int r) { Grid.SetRow(e, r); grid.Children.Add(e); }
            Put(head, 0);
            Put(new Border { Height = 1, Background = Line }, 1);
            if (body is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(14, 14, 14, 12);
            Put(new Border { Background = Wall, Child = body }, 2);
            Put(new Border { Height = 1, Background = Line }, 3);
            var foot = new DockPanel { Margin = new Thickness(18, 10, 24, 10), LastChildFill = true };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in buttons) { b.Margin = new Thickness(8, 0, 0, 0); b.MinWidth = 96; b.Height = 34; right.Children.Add(b); }
            DockPanel.SetDock(right, Dock.Right);
            foot.Children.Add(right);
            if (status != null) foot.Children.Add(status);
            Put(new Border { Background = B(0x14, 0x15, 0x18), Child = foot }, 4);
            w.Content = new Border { BorderBrush = B(0x4A, 0x4F, 0x56), BorderThickness = new Thickness(1), Child = grid };
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[창] 꾸미기 실패 — " + ex.Message);
            try { w.WindowStyle = WindowStyle.SingleBorderWindow; w.Content = body; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }
}
