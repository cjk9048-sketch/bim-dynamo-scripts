using System;
using System.Collections.Generic;
using System.Linq;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] 이름(ID) — EPANET 처럼 사용자가 정하는 글.
/// 안쪽 이름(자리에 매인 «N12» · 관의 고유 번호 «P7»)은 그대로 두고, 그 위에 «보이는 이름»을 얹는다(안쪽 이름 → ID).
///  · 옛 자료(Epanet = false): 얹은 이름이 없으면 안쪽 이름 그대로(N12 · P7) — 아무것도 안 바뀐다
///  · EPANET 식(Epanet = true — 새 관망 · 파일을 연 관망): 이름 없는 객체는 EPANET 의 규칙으로 다음 번호(머리글 + 숫자 · 늘림 간격)
/// 절점류(Junction · Reservoir · Tank)끼리 · 선류(Pipe · Pump · Valve)끼리 이름이 겹치면 안 된다(EPANET 과 같다).
/// </summary>
public sealed class HydroNames
{
    /// <summary>안쪽 이름 → ID.</summary>
    public Dictionary<string, string> Map { get; set; } = new();
    public bool Epanet { get; set; }
    /// <summary>머리글: Junctions · Reservoirs · Tanks · Pipes · Pumps · Valves(EPANET 의 Defaults › ID Labels — 처음 값 모두 빈칸).</summary>
    public string[] Prefix { get; set; } = { "", "", "", "", "", "" };
    public int Increment { get; set; } = 1;

    private Dictionary<string, string>? _backNode, _backLink;
    /// <summary>
    /// ★[검토 1206 보통 4] 뒤 표에서 뺀 ID(«N|…» · «L|…») — 같은 ID 를 가진 다른 짝(자료 오류)이 있을 수 있어 그 ID 를 물으면 표를 다시 만든다.
    /// 전: Set · Forget 마다 뒤 표를 버려 InnerOf 가 관망 전체를 다시 훑었다(받기에서 지운 관 3천 개 · 관 6만 = 22초).
    /// </summary>
    private HashSet<string>? _gone;

    /// <summary>보이는 이름 — 얹은 것이 없으면 안쪽 이름 그대로.</summary>
    public string Of(string inner) => Map.TryGetValue(inner, out var v) && v.Length > 0 ? v : inner;

    /// <summary>
    /// ID → 안쪽 이름(얹은 것이 없으면 그 글 그대로). 절점과 선은 이름 칸이 따로다(절점 «2»와 관 «2»가 함께 있을 수 있다) → 어느 쪽인지 알려 줘야 한다.
    /// 안쪽 이름은 절점 = «N…» · 선 = «P…».
    /// </summary>
    public string InnerOf(string id, bool node)
    {
        if (_backNode == null || _backLink == null) Build();
        if ((node ? _backNode! : _backLink!).TryGetValue(id, out var inner)) return inner;
        if (_gone == null || !_gone.Contains((node ? "N|" : "L|") + id)) return id;
        Build();
        return (node ? _backNode! : _backLink!).TryGetValue(id, out inner) ? inner : id;
    }

    private void Build()
    {
        _backNode = new(); _backLink = new(); _gone = null;
        foreach (var (k, v) in Map) (k.StartsWith("N", StringComparison.Ordinal) ? _backNode : _backLink)[v] = k;
    }

    /// <summary>뒤 표에서 그 짝을 뺀다(그 자리에서 — 표를 버리지 않음).</summary>
    private void Unback(string inner, string id)
    {
        bool node = inner.StartsWith("N", StringComparison.Ordinal);
        var back = node ? _backNode : _backLink;
        if (back == null || !back.TryGetValue(id, out var cur) || cur != inner) return;
        back.Remove(id);
        (_gone ??= new()).Add((node ? "N|" : "L|") + id);
    }

    public void Set(string inner, string id)
    {
        if (Map.TryGetValue(inner, out var old)) { if (old == id) return; Unback(inner, old); }
        Map[inner] = id;
        if (_backNode == null || _backLink == null) return;
        bool node = inner.StartsWith("N", StringComparison.Ordinal);
        (node ? _backNode : _backLink)[id] = inner;
        _gone?.Remove((node ? "N|" : "L|") + id);
    }

    public void Forget(string inner) { if (Map.Remove(inner, out var old)) Unback(inner, old); }

    /// <summary>
    /// EPANET 이 받는 이름: 31 «바이트» 안 · 공백 · «;» · 따옴표 없음.
    /// ★[JACK 1204 «디스크립션이나 등등 한글 깨짐»] 한글 이름도 받는다 — EPANET 프로그램처럼 윈도우의 글자표(한국어 = CP949 · 한글 2바이트)로 세고 적는다
    /// (전에는 엔진에 UTF-8 로 넘겨 글자 수 셈이 달라졌고, 그래서 한글 이름을 «_» 로 바꿨다).
    /// </summary>
    public static bool Valid(string id) => id.Length > 0 && id.All(Ok) && Bytes(id) <= 31;

    private static bool Ok(char c) => c > 32 && c != 127 && c != ';' && c != '"';
    private static int Bytes(string s) => HydroRunner.InpEncoding().GetByteCount(s);

    /// <summary>파일에서 온 이름을 쓸 수 있는 꼴로 — 못 쓰는 글자(공백 · «;» · 따옴표)는 «_» · 31바이트로 자름 · 겹치면 끝에 번호.</summary>
    public static string Safe(string id, ISet<string> used)
    {
        string s = new string((id ?? "").Trim().Select(c => Ok(c) ? c : '_').ToArray());
        if (s.Length == 0) s = "_";
        while (Bytes(s) > 31) s = s[..^1];
        string pick = s;
        for (int k = 2; used.Contains(pick); k++)
        {
            string tail = "_" + k.ToString(System.Globalization.CultureInfo.InvariantCulture), head = s;
            while (Bytes(head) + tail.Length > 31) head = head[..^1];
            pick = head + tail;
        }
        used.Add(pick);
        return pick;
    }

    /// <summary>다음 이름 — 머리글 + 숫자(늘림 간격의 배수) 가운데 안 쓰인 가장 작은 것.</summary>
    public string Next(int kind, ISet<string> used)
    {
        string pre = kind >= 0 && kind < Prefix.Length ? Prefix[kind] ?? "" : "";
        int step = Math.Max(1, Increment);
        for (int n = step; ; n += step)
        {
            string id = pre + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!used.Contains(id)) return id;
        }
    }

    /// <summary>이름이 없으면 붙인다(EPANET 식일 때만 새 번호 · 아니면 안쪽 이름 그대로). 반환 = 보이는 이름.</summary>
    public string Ensure(string inner, int kind, ISet<string> used)
    {
        if (Map.TryGetValue(inner, out var v) && v.Length > 0) { used.Add(v); return v; }
        if (!Epanet) { used.Add(inner); return inner; }
        string id = Next(kind, used);
        Set(inner, id); used.Add(id);
        return id;
    }

    /// <summary>
    /// 만든 관망의 안쪽 이름을 보이는 이름으로 바꾼다(절점 · 관 · 관의 양 끝). 반환 = 절점의 안쪽 이름 → ID.
    /// 종류 번호: 0 Junction · 1 Reservoir · 2 Tank · 3 Pipe · 4 Pump · 5 Valve.
    /// </summary>
    /// <param name="reservedNodes">관망에는 없지만 이미 쓰고 있는 절점 이름(관이 안 붙은 절점) — 새 번호가 이것과 겹치지 않게.</param>
    public Dictionary<string, string> Apply(HydroNet net, IEnumerable<string>? reservedNodes = null)
    {
        var nodeUsed = new HashSet<string>();
        if (reservedNodes != null) foreach (string r in reservedNodes) nodeUsed.Add(r);
        var nmap = new Dictionary<string, string>();
        // 이미 이름이 있는 것부터 자리를 잡는다(새 번호가 그것과 겹치지 않게) —
        // ★[검토 1205 보통 3] 이름 책의 모든 짝(지금 관망에 없는 묵은 것까지)의 ID 를 먼저 잡는다: 잠시 없어진 관(되돌리기 · 자르기)의 ID 를 새 관이 가져갔다가
        //   그 관이 다시 생기면 보이는 ID 가 둘이 되었다(전: 지금 관망에 있는 것만 잡음)
        var linkUsed = new HashSet<string>();
        foreach (var (k, v) in Map) if (v.Length > 0) (k.StartsWith("N", StringComparison.Ordinal) ? nodeUsed : linkUsed).Add(v);
        // 이 고침 전에 이미 두 짝이 같은 ID 를 받아 둔 자료 — 지금 관망에서 뒤의 것은 새 번호(관 이름 겹침으로 막히지 않게)
        var claimed = new HashSet<string>();
        foreach (var n in net.Nodes) if (Map.TryGetValue(n.Id, out var v) && v.Length > 0 && !claimed.Add(v)) Forget(n.Id);
        claimed.Clear();
        foreach (var p in net.Pipes) if (Map.TryGetValue(p.Id, out var v) && v.Length > 0 && !claimed.Add(v)) Forget(p.Id);
        foreach (var n in net.Nodes)
        {
            int kind = n.Kind == HydroNodeKind.Reservoir ? (n.Tank ? 2 : 1) : 0;
            string id = Ensure(n.Id, kind, nodeUsed);
            nmap[n.Id] = id; n.Id = id;
        }
        foreach (var p in net.Pipes)
        {
            p.Id = Ensure(p.Id, p.Kind == "Pump" ? 4 : p.Kind == "Valve" ? 5 : 3, linkUsed);
            if (nmap.TryGetValue(p.From, out var a)) p.From = a;
            if (nmap.TryGetValue(p.To, out var b)) p.To = b;
        }
        return nmap;
    }
}
