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

    /// <summary>보이는 이름 — 얹은 것이 없으면 안쪽 이름 그대로.</summary>
    public string Of(string inner) => Map.TryGetValue(inner, out var v) && v.Length > 0 ? v : inner;

    /// <summary>
    /// ID → 안쪽 이름(얹은 것이 없으면 그 글 그대로). 절점과 선은 이름 칸이 따로다(절점 «2»와 관 «2»가 함께 있을 수 있다) → 어느 쪽인지 알려 줘야 한다.
    /// 안쪽 이름은 절점 = «N…» · 선 = «P…».
    /// </summary>
    public string InnerOf(string id, bool node)
    {
        if (_backNode == null || _backLink == null)
        {
            _backNode = new(); _backLink = new();
            foreach (var (k, v) in Map) (k.StartsWith("N", StringComparison.Ordinal) ? _backNode : _backLink)[v] = k;
        }
        return (node ? _backNode : _backLink).TryGetValue(id, out var inner) ? inner : id;
    }

    public void Set(string inner, string id) { Map[inner] = id; _backNode = _backLink = null; }
    public void Forget(string inner) { if (Map.Remove(inner)) _backNode = _backLink = null; }

    public static bool Valid(string id) => id.Length is > 0 and <= 31 && id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c is '_' or '-'));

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
    public Dictionary<string, string> Apply(HydroNet net)
    {
        var nodeUsed = new HashSet<string>();
        var nmap = new Dictionary<string, string>();
        // 이미 이름이 있는 것부터 자리를 잡는다(새 번호가 그것과 겹치지 않게)
        foreach (var n in net.Nodes) if (Map.TryGetValue(n.Id, out var v) && v.Length > 0) nodeUsed.Add(v);
        foreach (var n in net.Nodes)
        {
            int kind = n.Kind == HydroNodeKind.Reservoir ? (n.Tank ? 2 : 1) : 0;
            string id = Ensure(n.Id, kind, nodeUsed);
            nmap[n.Id] = id; n.Id = id;
        }
        var linkUsed = new HashSet<string>();
        foreach (var p in net.Pipes) if (Map.TryGetValue(p.Id, out var v) && v.Length > 0) linkUsed.Add(v);
        foreach (var p in net.Pipes)
        {
            p.Id = Ensure(p.Id, p.Kind == "Pump" ? 4 : p.Kind == "Valve" ? 5 : 3, linkUsed);
            if (nmap.TryGetValue(p.From, out var a)) p.From = a;
            if (nmap.TryGetValue(p.To, out var b)) p.To = b;
        }
        return nmap;
    }
}
