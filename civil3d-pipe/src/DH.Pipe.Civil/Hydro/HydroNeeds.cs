using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Civil;

/// <summary>점 시설(배수지 · 유량계 · 제수밸브 · 사고이력 · 민원 …) — 진단용 관망해석의 준비물. Kind = HydroNeeds 의 Key.</summary>
internal sealed class HydroFacility
{
    public string Layer { get; set; } = "";
    public string Kind { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public Dictionary<string, string> Props { get; set; } = new();
}

/// <summary>구역 경계(블록경계) — 닫힌 선이어야 블록마다 묶을 수 있다(Closed = 처음과 끝이 닿음).</summary>
internal sealed class HydroZone
{
    public string Layer { get; set; } = "";
    public string Name { get; set; } = "";
    public List<P2> Pts { get; set; } = new();
    public Dictionary<string, string> Props { get; set; } = new();
}

/// <summary>
/// ★[JACK 1208 «처음 단계에서 일반 관망해석을 수행할지 진단용 관망해석을 수행할지를 고르고 · 어떤 경우에 어떤 SHP 나 DWG 에서 객체를 선택해야 할지를
///   친절히 제시해 주는 쉬운 프로그램» · «1원칙 = 직관적이고 쉬워야 — Dr.Pipe 는 어렵고 직관적이지 않아 실패»]
/// 준비물 — 길(일반 · 진단)마다 무엇이 필요하고 왜 필요한지. 참고자료 «관망해석 필수 shp.xlsx»의 파일 이름으로 저절로 알아본다.
/// Level: 0 = 안 씀 · 1 = 있으면 좋음 · 2 = 권장 · 3 = 필수.
/// </summary>
internal static class HydroNeeds
{
    internal const string Gen = "GEN", Diag = "DIAG";
    internal static string ModeName(string mode) => mode == Diag ? "진단용 관망해석" : "일반 관망해석";

    internal sealed record Need(string Key, string Name, string File, bool Line, int GenLevel, int DiagLevel, string Why, string Without);

    internal static readonly Need[] All =
    {
        new("PIPE", "관(배수 · 송수 · 도수)", "SAA004", true, 3, 3, "관망의 뼈대 — 구경 · 관재질 · 연장", "해석을 할 수 없음"),
        new("METER", "계량기(급수전)", "SA122", false, 2, 3, "수요량을 절점에 싣는 자리 · 블록의 규모", "일반: ④ 에서 수요점을 찍어 넣으면 됨 · 진단: 사용량 · 누수량 분석을 못 함"),
        new("SERVICE", "급수관", "SAA005", true, 1, 2, "계량기를 배수관에 정확히 붙이는 길 · 배경누수(연장)", "계량기를 가장 가까운 관에 곧은 선으로 붙임 · 배경누수의 급수관 몫이 빠짐"),
        new("RESV", "배수지", "SA114", false, 1, 3, "물이 들어오는 자리(표고 + 수위)", "⑤ 에서 공급 점을 손으로 찍어야 함"),
        new("BLOCK", "블록경계", "WTL_BLSM_AS", true, 0, 3, "블록마다 묶는 틀 — 모든 진단의 단위", "구역분할 · 블록별 진단을 못 함"),
        new("FLOW", "유량계", "SA117", false, 0, 3, "블록 유입량 — 무수수량 · 누수량 분석", "유입유량을 표에 직접 넣어야 함"),
        new("LEAK", "사고이력(누수지점)", "SA300", false, 0, 2, "파열누수를 관에 나누는 근거 · 시설진단", "파열누수를 관 길이로만 나눔 · 시설진단의 사고 빈도가 빠짐"),
        new("VALVE", "제수밸브", "SA200", false, 0, 1, "블록 경계밸브 · 관 나누기", "밸브 없이 해석(경계는 블록경계 선으로만 봄)"),
        new("CP", "수압민원", "C_Pressure", false, 0, 1, "출수불량 구역 — 정비 우선순위 1순위", "우선순위에서 수압민원 항목이 빠짐"),
        new("CQ", "수질민원", "C_Quality", false, 0, 1, "적수 등 구역 — 정비 우선순위 2순위 · 수질진단", "우선순위 · 수질진단에서 수질민원 항목이 빠짐"),
    };

    /// <summary>
    /// [검토 1208] 시설에서 남길 속성 — 이름에 이 말이 든 열만(전부 담으면 제수밸브 · 사고이력 1만 개에 8 ~ 20 MB 가 도면에 붙는다). 진단 계산이 쓰는 것만.
    /// </summary>
    internal static readonly string[] KeepWords =
    {
        "관리번호", "블록", "일자", "년도", "연도", "구경", "관경", "재질", "형식", "용도", "표고", "수위", "용량", "개폐", "상태", "설정", "원인", "부위", "누수", "민원", "분류", "내용", "명",
        "FTR", "IDN", "DIP", "MOP", "DAT", "NAM", "ELE", "HGH", "LOW",
    };
    internal static bool Keep(string field) => KeepWords.Any(w => field.Contains(w, StringComparison.OrdinalIgnoreCase));

    internal static Need? Of(string key) => All.FirstOrDefault(n => n.Key == key);
    internal static int LevelOf(Need n, string mode) => mode == Diag ? n.DiagLevel : n.GenLevel;
    internal static string LevelName(int level) => level switch { 3 => "필수", 2 => "권장", 1 => "선택", _ => "" };

    /// <summary>파일 이름 → 준비물(못 알아보면 null). 표고점 CA002 · 등고선 CAA001 은 «ELEV»(서버에서 가져오므로 안 넣어도 됨).</summary>
    internal static string Classify(string fileName)
    {
        string f = (fileName ?? "").ToUpperInvariant();
        // [검토 1208] 세 번 훑는다 — ① 코드 ② 구체적인 시설 말 ③ 넓은 말(«배수지_유량계» 가 배수지로 · «급수관_계량기» 가 급수관으로 잘못 걸리지 않게)
        if (f.Contains("SAA004")) return "PIPE";
        if (f.Contains("SAA005")) return "SERVICE";
        if (f.Contains("SA122")) return "METER";
        if (f.Contains("SA114")) return "RESV";
        if (f.Contains("SA117")) return "FLOW";
        if (f.Contains("SA200")) return "VALVE";
        if (f.Contains("SA300")) return "LEAK";
        if (f.Contains("BLSM") || f.Contains("BZ00")) return "BLOCK";
        if (f.Contains("C_PRESSURE")) return "CP";
        if (f.Contains("C_QUALITY")) return "CQ";
        if (f.Contains("CAA001") || f.Contains("CA002")) return "ELEV";
        if (f.Contains("수압민원")) return "CP";
        if (f.Contains("수질민원")) return "CQ";
        if (f.Contains("유량계")) return "FLOW";
        if (f.Contains("제수밸브") || f.Contains("밸브")) return "VALVE";
        if (f.Contains("급수전") || f.Contains("계량기") || f.Contains("수도미터")) return "METER";
        if (f.Contains("누수") || f.Contains("사고")) return "LEAK";
        if (f.Contains("등고선") || f.Contains("표고")) return "ELEV";
        if (f.Contains("배수지")) return "RESV";
        if (f.Contains("블록")) return "BLOCK";
        if (f.Contains("급수관")) return "SERVICE";
        if (f.Contains("배수관") || f.Contains("송수관") || f.Contains("도수관") || f.Contains("상수관")) return "PIPE";
        return "";
    }

    /// <summary>뷰 · 목록에서의 색.</summary>
    internal static Color ColorOf(string key) => key switch
    {
        "RESV" => Color.FromRgb(0x3D, 0x8B, 0xFF), "FLOW" => Color.FromRgb(0xFF, 0xB0, 0x2E), "VALVE" => Color.FromRgb(0xB0, 0xB8, 0xC0),
        "LEAK" => Color.FromRgb(0xFF, 0x4A, 0x40), "CP" => Color.FromRgb(0xC0, 0x7A, 0xFF), "CQ" => Color.FromRgb(0x8B, 0x5A, 0x2B),
        "BLOCK" => Color.FromRgb(0xE6, 0xE6, 0x7A), _ => Color.FromRgb(0x9A, 0xA6, 0xAE),
    };
}

/// <summary>처음에 길을 고르는 창 — 일반 관망해석 / 진단용 관망해석. 고른 것은 도면에 기억하고 위쪽 단추로 바꿀 수 있다.</summary>
internal sealed class HydroModeAsk : Window
{
    private string? _picked;

    internal static string? Ask(Window? owner, string now)
    {
        if (PipeLog.Headless) return null;
        var w = new HydroModeAsk(now);
        try { if (owner != null && owner.IsVisible) w.Owner = owner; } catch { }
        // [검토 1208] 주인 창이 없으면(처음 열 때) 캐드의 막는 창으로 — 캐드 뒤로 숨어 멈춘 것처럼 보이지 않게
        if (w.Owner == null) { try { return Autodesk.AutoCAD.ApplicationServices.Application.ShowModalWindow(w) == true ? w._picked : null; } catch { } }
        return w.ShowDialog() == true ? w._picked : null;
    }

    private HydroModeAsk(string now)
    {
        Title = "관망해석"; Width = 720; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var body = new Grid { Margin = new Thickness(18, 14, 18, 8) };
        body.ColumnDefinitions.Add(new ColumnDefinition()); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); body.ColumnDefinitions.Add(new ColumnDefinition());
        Border Card(string mode, string title, string what, string[] needs, string steps)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, Foreground = PipeUi.Accent, FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(new TextBlock { Text = what, Foreground = PipeUi.Ink, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            sp.Children.Add(new TextBlock { Text = "준비물", Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) });
            foreach (string n in needs) sp.Children.Add(new TextBlock { Text = "·  " + n, Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 1) });
            sp.Children.Add(new TextBlock { Text = "차례", Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 3) });
            sp.Children.Add(new TextBlock { Text = steps, Foreground = PipeUi.Sub, FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
            var b = new Border { Child = sp, Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(10), Background = PipeUi.Field, Cursor = System.Windows.Input.Cursors.Hand,
                BorderBrush = mode == now ? PipeUi.Accent : PipeUi.Line, BorderThickness = new Thickness(mode == now ? 2 : 1) };
            b.MouseEnter += (_, _) => b.BorderBrush = PipeUi.Accent;
            b.MouseLeave += (_, _) => b.BorderBrush = mode == now ? PipeUi.Accent : PipeUi.Line;
            b.MouseLeftButtonUp += (_, _) => { _picked = mode; DialogResult = true; };
            return b;
        }
        var gen = Card(HydroNeeds.Gen, "일반 관망해석", "관망 모델을 만들어 수압 · 유속을 봅니다. 신설 관로 설계와 기존 관망 검토에 씁니다.",
            new[] { "관(배수 · 송수 · 도수) — 필수", "계량기 — 있으면 사용량을 붙이고, 없으면(신설) 수요점을 찍어 넣음", "급수관 · 배수지 — 있으면 더 정확" },
            "불러오기 → 검증 · 보정 → 지반고 → 사용량 → INP · 해석");
        var diag = Card(HydroNeeds.Diag, "진단용 관망해석", "수자원공사 기준의 관망 진단까지 갑니다. 블록마다 누수량을 나눠 싣고 수압 · 수질 · 시설을 진단합니다.",
            new[] { "관 · 계량기 · 배수지 — 필수", "블록경계 · 유량계 — 필수(블록별 누수량)", "급수관 · 사고이력 — 권장", "제수밸브 · 수압민원 · 수질민원 — 있으면 좋음" },
            "불러오기 → 검증 · 보정 → 지반고 → 구역분할 → 사용량 · 누수량 → 해석 → 진단 → 종합");
        Grid.SetColumn(diag, 2);
        body.Children.Add(gen); body.Children.Add(diag);
        var state = new TextBlock { Text = "하나를 누르면 시작 — 나중에 위쪽 단추로 바꿀 수 있고, 만든 관망은 그대로 이어 씀", Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        var cancel = PipeUi.Btn("취소", "창 닫기", () => { DialogResult = false; });
        PipeUi.Shell(this, "관망해석", "무엇을 할지 먼저 고르기", body, state, cancel);
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; DialogResult = false; } };
    }
}
