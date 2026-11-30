using System.Globalization;
using System.Text;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// 라벨 글 꼴(기획서 5.4 «라벨 표현식 및 필드») — 고정 글이 아니라 «{필드}»를 값으로 바꿔 만든다.
/// «{연장:0.0}»처럼 숫자 꼴을 줄 수 있고, 값이 없는 필드는 빈 글이 된다. 모르는 필드는 그대로 둔다(오타가 눈에 보이게).
/// </summary>
public static class LabelFormat
{
    /// <summary>라벨 종류 → 기본 글 꼴. 평면 창의 «라벨 글»에서 바꾼다.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        ["Sta"] = "No.{측점}",
        ["Run"] = "{관종} D{관경} L={연장:0.0}m",
        ["Bend1"] = "IP.{번호}  No.{측점}",
        ["Bend2"] = "Δ={꺾인각:0.0}°",          // 평면은 꺾인 각만 — 곡관 규격은 종단 단계에서 적는다(JACK 1130)
        ["Tee"] = "T D{관경}×D{분기관경}",
        ["Appt"] = "{약호}",
        ["Obst"] = "{종류}",
        ["Method"] = "{공법} L={연장:0.0}m",
    };

    /// <summary>라벨 종류의 우리말 이름(창에 보이는 이름).</summary>
    public static readonly (string Key, string Name, string Fields)[] Kinds =
    {
        ("Sta", "측점", "측점"), ("Run", "관 이름표", "관종 · 관경 · 연장 · 외경"), ("Bend1", "굽은 점 첫 줄", "번호 · 측점 · 꺾인각"),
        ("Bend2", "굽은 점 둘째 줄", "꺾인각 · 관종 · 관경"), ("Tee", "분기", "관경 · 분기관경 · 측점 · 방향"),
        ("Appt", "밸브", "약호 · 이름 · 측점"), ("Obst", "지장물", "종류 · 크기 · 깊이 · 측점"), ("Method", "공법 구간", "공법 · 연장"),
    };

    public static string Of(IReadOnlyDictionary<string, string>? user, string kind)
        => user != null && user.TryGetValue(kind, out string? t) && !string.IsNullOrWhiteSpace(t) ? t : Defaults[kind];

    public static string Apply(string template, IReadOnlyDictionary<string, object?> values)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            int a = template.IndexOf('{', i);
            int b = a < 0 ? -1 : template.IndexOf('}', a + 1);
            if (a < 0 || b < 0) { sb.Append(template, i, template.Length - i); break; }
            sb.Append(template, i, a - i);
            string inner = template.Substring(a + 1, b - a - 1);
            int c = inner.IndexOf(':');
            string name = (c < 0 ? inner : inner[..c]).Trim(), fmt = c < 0 ? "" : inner[(c + 1)..];
            if (!values.TryGetValue(name, out object? v)) sb.Append('{').Append(inner).Append('}');
            else if (v is double d) sb.Append(d.ToString(fmt.Length > 0 ? fmt : "0.##", CultureInfo.InvariantCulture));
            else if (v is int n) sb.Append(n.ToString(fmt, CultureInfo.InvariantCulture));
            else sb.Append(v?.ToString() ?? "");
            i = b + 1;
        }
        return sb.ToString();
    }
}
