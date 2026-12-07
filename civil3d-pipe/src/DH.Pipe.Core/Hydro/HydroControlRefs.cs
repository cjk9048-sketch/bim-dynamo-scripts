using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[검토 1206 M3] 제어([CONTROLS]) · 규칙([RULES]) 글 속의 이름 — 앞 낱말(LINK · PIPE · PUMP · VALVE = 선 · NODE · JUNCTION · RESERVOIR · TANK = 절점)로 종류를 가린다.
///  · 지운 펌프 · 밸브 · 절점을 가리키는 제어 줄 · 규칙(RULE 묶음 통째)을 뺀다(EPANET 툴킷의 지우기처럼 — 남기면 EPANET 이 입력 오류로 거절)
///  · ★[검토 1206 2차 M3] INP 로 보낼 때 관망에 없는 이름을 가리키는 제어 줄 · 규칙을 뺀 글(KeepKnown — 관 자료는 그대로)
///  · (이름 바꾸기는 EpaDockInp.RenameInText)
///  · 관망에 없는 이름 찾기(보내기 전 점검의 경고)
/// 주석(«;» 뒤)은 안 봄. 앞 낱말은 대소문자를 안 가림(툴킷의 낱말 견주기 match 와 같게).
/// ★[검토 1206 2차 c] 이름은 대소문자를 가린다 — EPANET 2.2 툴킷이 이름을 strcmp 로 찾음(툴킷 소스 hash.c:134 hashtable_find ·
///   제어 input3.c:851 findlink · 규칙 rules.c:624 · 644 · 737 findnode · findlink) — 넘기는 이름 묶음도 대소문자를 가리는 것(StringComparer.Ordinal)으로.
/// </summary>
public static class HydroControlRefs
{
    private static readonly Regex Ref = new(@"(?<=^|\s)(LINK|PIPE|PUMP|VALVE|NODE|JUNCTION|RESERVOIR|TANK)(\s+)([^\s;]+)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
    /// <summary>★[검토 1206 2차 b] 규칙 머리 줄(RULE 뒤 빈칸 · 탭 — 이름 없는 «RULE» 도).</summary>
    private static readonly Regex RuleHead = new(@"^\s*RULE(\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsNode(string word) => word.ToUpperInvariant() is "NODE" or "JUNCTION" or "RESERVOIR" or "TANK";

    private static string Code(string line) { int sc = line.IndexOf(';'); return sc >= 0 ? line[..sc] : line; }

    /// <summary>글이 가리키는 이름 모두(절점인가 · 이름).</summary>
    public static IEnumerable<(bool Node, string Id)> Refs(string text)
    {
        foreach (string line in (text ?? "").Replace("\r", "").Split('\n'))
            foreach (Match m in Ref.Matches(Code(line)))
                yield return (IsNode(m.Groups[1].Value), m.Groups[3].Value);
    }

    /// <summary>
    /// 그 이름(절점 · 선)을 가리키는 제어 줄과 규칙(RULE 부터 다음 RULE 앞까지 통째)을 뺀다.
    /// 돌려줌 = (남은 제어 · 남은 규칙 · 뺀 제어 줄 수 · 뺀 규칙 수).
    /// </summary>
    public static (string Controls, string Rules, int Lines, int RulesDropped) Drop(string controls, string rules, ISet<string> nodes, ISet<string> links)
    {
        if (nodes.Count + links.Count == 0) return (controls ?? "", rules ?? "", 0, 0);
        return Filter(controls, rules, (node, id) => (node ? nodes : links).Contains(id));
    }

    /// <summary>
    /// ★[검토 1206 2차 M3] 관망에 없는 이름(nodes · links 밖)을 가리키는 제어 줄과 규칙(묶음 통째)을 뺀다 — INP 를 만들 때만(관 자료의 글은 그대로:
    /// 캐드에서 선을 지워 빠진 펌프 · 밸브 · 관을 가리키는 줄이 EPANET 입력 오류(Error 203 · 204)가 되지 않게 · 되돌리기로 이름이 되살면 다시 보냄).
    /// 돌려줌 = (보낼 제어 · 보낼 규칙 · 뺀 제어 줄 수 · 뺀 규칙 수).
    /// </summary>
    public static (string Controls, string Rules, int Lines, int RulesDropped) KeepKnown(string controls, string rules, ISet<string> nodes, ISet<string> links)
        => Filter(controls, rules, (node, id) => !(node ? nodes : links).Contains(id));

    /// <summary>
    /// ★[1207 P1] KeepKnown 이 뺀 쪽 — 관망에 없는 이름을 가리키는 제어 줄 · 규칙 묶음(없으면 ""). 받기에서 EPANET 의 글이 관 자료의 글을 바꿀 때
    /// 보낼 때 뺀 줄을 다시 붙이려고(Rejoin).
    /// </summary>
    public static (string Controls, string Rules) Unknown(string controls, string rules, ISet<string> nodes, ISet<string> links)
    {
        var dropC = new List<string>();
        var dropR = new List<string>();
        Filter(controls, rules, (node, id) => !(node ? nodes : links).Contains(id), dropC, dropR);
        return (string.Join("\n", dropC), string.Join("\n", dropR));
    }

    /// <summary>
    /// ★[1207 P1] 글(EPANET 에서 받은 제어 · 규칙) 뒤에 뺀 줄(Unknown)을 다시 붙인다 — 이미 같은 줄(제어) · 같은 머리의 RULE 묶음(규칙)이 있으면 안 붙임.
    /// rules = 규칙 글인가(묶음 단위) · 아니면 제어(줄 단위). 견줌은 앞뒤 빈칸 · 대소문자 무시.
    /// </summary>
    public static string Rejoin(string text, string dropped, bool rules)
    {
        text ??= ""; dropped ??= "";
        if (dropped.Trim().Length == 0) return text;
        var have = new HashSet<string>(text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0), StringComparer.OrdinalIgnoreCase);
        var add = new List<string>();
        bool skip = false;
        foreach (string raw in dropped.Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (rules)
            {
                if (RuleHead.IsMatch(Code(raw))) skip = have.Contains(line);
                if (!skip) add.Add(raw.TrimEnd());
            }
            else if (line.Length > 0 && have.Add(line)) add.Add(raw.TrimEnd());
        }
        if (add.All(l => l.Trim().Length == 0)) return text;
        string head = text.TrimEnd('\n', '\r', ' ', '\t');
        return (head.Length > 0 ? head + "\n" : "") + string.Join("\n", add);
    }

    private static (string Controls, string Rules, int Lines, int RulesDropped) Filter(string controls, string rules, Func<bool, string, bool> bad,
        List<string>? dropC = null, List<string>? dropR = null)
    {
        controls ??= ""; rules ??= "";
        bool Hits(string line) => Ref.Matches(Code(line)).Any(m => bad(IsNode(m.Groups[1].Value), m.Groups[3].Value));
        int nl = 0, nr = 0;
        var keepC = new List<string>();
        foreach (string line in controls.Split('\n'))
        {
            if (Hits(line)) { nl++; dropC?.Add(line.TrimEnd('\r')); continue; }
            keepC.Add(line);
        }
        var keepR = new List<string>();
        var block = new List<string>();
        bool hit = false;
        // ★[1207 P5] 첫 «RULE» 머리 앞 줄들도 한 묶음으로 본다 — 그 줄이 걸리면 그 앞 묶음을 빼고 센다(전: 머리 앞 줄은 걸려도 그대로 보내고 알림도 없었음)
        void Flush()
        {
            if (hit) { nr++; dropR?.AddRange(block.Select(l => l.TrimEnd('\r'))); }
            else keepR.AddRange(block);
            block.Clear(); hit = false;
        }
        foreach (string line in rules.Split('\n'))
        {
            if (RuleHead.IsMatch(Code(line))) Flush();
            block.Add(line);
            if (Hits(line)) hit = true;
        }
        Flush();
        return (nl > 0 ? string.Join("\n", keepC) : controls, nr > 0 ? string.Join("\n", keepR) : rules, nl, nr);
    }

    /// <summary>관망에 없는 이름(절점인가 · 이름 — 겹친 것은 하나로) — 보내기 전 점검의 경고. ★[검토 1206 2차 c] 대소문자를 가림(툴킷과 같게).</summary>
    public static List<(bool Node, string Id)> Missing(string controls, string rules, IEnumerable<string> nodes, IEnumerable<string> links)
    {
        var n = new HashSet<string>(nodes, StringComparer.Ordinal);
        var l = new HashSet<string>(links, StringComparer.Ordinal);
        var res = new List<(bool, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (node, id) in Refs(controls).Concat(Refs(rules)))
            if (!(node ? n : l).Contains(id) && seen.Add((node ? "N:" : "L:") + id)) res.Add((node, id));
        return res;
    }
}
