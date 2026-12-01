using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DH.Grading.Civil;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «만드는 창들 전부 그래픽 수준 · 스타일을 올려 / 글씨체는 전부 통일 · 단순 검은 글씨 금지 · 미세하게 회색빛 도는 글씨 · 색은 경우에 따라»]
/// 관로 창의 한 벌 모양: 글씨체 하나(<see cref="Font"/>) · 회색빛 먹색 글자(<see cref="Ink"/>) · 머리띠 · 흰 카드 · 색 띠 단추.
/// 그림(단면 · 노선도) 속 글자도 같은 글씨체 · 같은 먹색을 쓴다.
/// </summary>
internal static class PipeUi
{
    private static SolidColorBrush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    /// <summary>모든 글자의 글씨체(창 · 단추 · 그림).</summary>
    internal static readonly FontFamily Font = DhBrand.Ui;
    internal static readonly Typeface Face = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    internal static readonly Typeface FaceBold = new(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>글자 색 — 검정이 아니라 회색빛이 도는 먹색.</summary>
    internal static readonly Color InkColor = Color.FromRgb(0x46, 0x52, 0x56);
    internal static readonly SolidColorBrush Ink = B(0x46, 0x52, 0x56);
    /// <summary>옅은 글자(이름표 · 도움 글).</summary>
    internal static readonly SolidColorBrush Sub = B(0x7C, 0x8A, 0x8D);
    /// <summary>강조(제목 · 고른 것).</summary>
    internal static readonly SolidColorBrush Accent = DhBrand.Brand;
    internal static readonly SolidColorBrush Warn = DhBrand.Warn;
    internal static readonly SolidColorBrush Line = DhBrand.Line;
    internal static readonly SolidColorBrush Wall = DhBrand.Wall;
    internal static readonly SolidColorBrush Card = DhBrand.Card;
    internal static readonly SolidColorBrush Tint = DhBrand.BrandDim;

    /// <summary>구간 · 범례 색(차례로 돌려 쓴다) — 채도를 낮춘 한 벌.</summary>
    internal static readonly Color[] Palette =
    {
        Color.FromRgb(0x1F, 0x8A, 0x8F), Color.FromRgb(0xE0, 0x7B, 0x39), Color.FromRgb(0x5B, 0x6F, 0xC9), Color.FromRgb(0xB8, 0x4F, 0x8E),
        Color.FromRgb(0x6A, 0x9A, 0x3A), Color.FromRgb(0xC9, 0x9A, 0x1E), Color.FromRgb(0x8A, 0x63, 0xB8), Color.FromRgb(0xC2, 0x4D, 0x4D),
        Color.FromRgb(0x3A, 0x8F, 0xC2), Color.FromRgb(0x7A, 0x7F, 0x45),
    };
    /// <summary>구간을 안 정한 곳(기본)의 색.</summary>
    internal static readonly Color BaseColor = Color.FromRgb(0x8E, 0x9A, 0x9D);

    internal static TextBlock Lab(string t) => new() { Text = t, Foreground = Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 6) };
    internal static TextBlock Text(string t, double size = 12) => new() { Text = t, Foreground = Ink, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    internal static TextBlock Note(string t) => new() { Text = t, Foreground = Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };

    /// <summary>흰 카드 — 왼쪽 색 띠가 달린 제목 + 내용.</summary>
    internal static Border CardOf(string title, UIElement body, Thickness? margin = null)
    {
        var sp = new StackPanel();
        if (title.Length > 0)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new Border { Width = 3, Height = 13, Background = Accent, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = title, Foreground = Accent, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(head);
        }
        sp.Children.Add(body);
        return new Border
        {
            Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 10, 6), Margin = margin ?? new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    /// <summary>그림 자리(흰 바탕 · 둥근 테두리).</summary>
    internal static Border Frame(UIElement child) => new()
    {
        Background = Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = child,
    };

    internal static Button Btn(string text, string tip, Action run, bool primary = false)
    {
        var b = new Button { Content = text, Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip, Foreground = Ink };
        if (primary) Primary(b);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>기본 동작 단추(청록 바탕 · 흰 글자).</summary>
    internal static void Primary(Button b)
    {
        try { if (DhBrand.Skin is { } sk && sk["DhPrimary"] is Style st) { b.Style = st; b.ClearValue(Control.ForegroundProperty); return; } } catch { }
        b.Background = Accent; b.BorderBrush = Accent; b.Foreground = Brushes.White; b.FontWeight = FontWeights.SemiBold;
    }

    /// <summary>작은 색 네모(범례 · 목록의 구간 색).</summary>
    internal static Border Swatch(Color c, double size = 12) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
    };

    /// <summary>
    /// 창 한 벌: 청록 띠 · 머리띠(로고 · 제목 · 닫기) · 본문(창 크기에 맞춰 늘어남) · 바닥(왼쪽 상태 글 + 오른쪽 단추).
    /// 꾸미다 실패하면 본문만 붙인다(창은 뜬다).
    /// </summary>
    internal static void Shell(Window w, string title, string? subtitle, UIElement body, UIElement? status, params Button[] buttons)
    {
        try
        {
            try { DhBrand.Apply(w); }
            catch
            {
                // Civil 없이 띄울 때(화면 밖 그리기)는 창 자리 맞춤만 빼고 같은 모양표를 입힌다
                if (DhBrand.Skin is { } sk && !w.Resources.MergedDictionaries.Contains(sk)) w.Resources.MergedDictionaries.Add(sk);
                TextElement.SetFontFamily(w, Font);
                TextElement.SetFontSize(w, 12);
            }
            TextElement.SetForeground(w, Ink);
            w.Foreground = Ink;
            w.FontFamily = Font;
            w.WindowStyle = WindowStyle.None;
            w.ResizeMode = ResizeMode.CanResizeWithGrip;
            w.Background = Wall;
            w.ShowInTaskbar = false;
            w.Title = title;

            var grid = new Grid();
            for (int i = 0; i < 6; i++) grid.RowDefinitions.Add(new RowDefinition { Height = i == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            void Put(UIElement e, int r) { Grid.SetRow(e, r); grid.Children.Add(e); }
            Put(DhBrand.Accent(), 0);
            Put(DhBrand.Header(title, subtitle, w, w.Close), 1);
            Put(DhBrand.Rule(), 2);
            if (body is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(14, 12, 14, 10);
            Put(new Border { Background = Wall, Child = body }, 3);
            Put(DhBrand.Rule(), 4);
            var bar = new DockPanel { Margin = new Thickness(16, 10, 22, 10), LastChildFill = true };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in buttons) { b.Margin = new Thickness(6, 0, 0, 0); b.MinWidth = 84; b.Height = 30; right.Children.Add(b); }
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(right);
            if (status != null) bar.Children.Add(status);
            Put(new Border { Background = Card, Child = bar }, 5);
            w.Content = new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = grid };
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[창] 꾸미기 실패 — " + ex.Message);
            try { w.WindowStyle = WindowStyle.SingleBorderWindow; w.Content = body; } catch { }
        }
    }
}
