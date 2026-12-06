using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DH.Pipe.Core.Hydro;

/// <summary>시간 패턴(EPANET 의 Pattern) — 패턴 시간 간격마다의 곱수.</summary>
public sealed class HydroPattern
{
    public string Id { get; set; } = "";
    public string Description { get; set; } = "";
    public List<double> Mult { get; set; } = new();
}

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] INP 의 시간 모의 · 수질 · 에너지 묶음 —
/// [PATTERNS] · [CONTROLS] · [RULES] · [QUALITY] · [SOURCES] · [REACTIONS] · [MIXING] · [ENERGY] · [TIMES] · [REPORT].
/// 값은 EPANET 속성 창 · 옵션 창에서 넣은 것(절점 · 관의 Props · 옵션의 Extra)을 그대로 적는다 — 비어 있으면 그 줄을 안 쓴다(EPANET 의 처음 값).
/// </summary>
public static class HydroInpExtras
{
    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    private static string P(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? (v ?? "").Trim() : "";
    private static bool Num(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary>수질을 푸는가(Quality 옵션의 Parameter 가 None 이 아니다).</summary>
    public static bool HasQuality(HydroOptions o) => o.Ex("Q:Parameter", "None") is not ("None" or "");

    /// <summary>[OPTIONS] 안에 더 적을 줄(수질 · 기본 패턴).</summary>
    public static void Options(StringBuilder sb, HydroNet net)
    {
        var o = net.Options;
        string dp = o.Ex("Default Pattern");
        if (dp.Length > 0 && net.Patterns.Any(p => p.Id == dp)) sb.AppendLine("Pattern\t" + dp);
        string q = o.Ex("Q:Parameter", "None");
        if (q == "Chemical") sb.AppendLine("Quality\tChemical " + o.Ex("Q:MassUnits", "mg/L"));
        else if (q == "Age") sb.AppendLine("Quality\tAge");
        else if (q == "Trace" && o.Ex("Q:TraceNode").Length > 0) sb.AppendLine("Quality\tTrace " + o.Ex("Q:TraceNode"));
        else sb.AppendLine("Quality\tNone");
        if (q is "Chemical" or "Age" or "Trace")
        {
            if (o.Ex("Q:Diffusivity").Length > 0) sb.AppendLine("Diffusivity\t" + o.Ex("Q:Diffusivity"));
            if (o.Ex("Q:Tolerance").Length > 0) sb.AppendLine("Tolerance\t" + o.Ex("Q:Tolerance"));
        }
    }

    /// <summary>[OPTIONS] 뒤에 오는 묶음들 — [TIMES] 까지. allControls = 제어 · 규칙을 거르지 않음(HydroNet.ToInp 의 같은 이름 참고).</summary>
    public static void Sections(StringBuilder sb, HydroNet net, bool allControls = false)
    {
        var o = net.Options;
        if (net.Patterns.Count > 0)
        {
            sb.AppendLine().AppendLine("[PATTERNS]");
            foreach (var p in net.Patterns)
            {
                var m = p.Mult.Count > 0 ? p.Mult : new List<double> { 1 };
                for (int i = 0; i < m.Count; i += 6) sb.AppendLine(p.Id + "\t" + string.Join("\t", m.Skip(i).Take(6).Select(F)));
            }
        }
        // ★[검토 1206 2차 M3] 관망에 없는 이름을 가리키는 제어 줄 · RULE 묶음은 빼고(관망 글 · 관 자료는 그대로 — HydroNet.Sendable)
        var (ctl, rul, _, _) = allControls ? (net.Controls, net.Rules, 0, 0) : net.Sendable();
        if (ctl.Trim().Length > 0) { sb.AppendLine().AppendLine("[CONTROLS]"); sb.AppendLine(ctl.Trim()); }
        if (rul.Trim().Length > 0) { sb.AppendLine().AppendLine("[RULES]"); sb.AppendLine(rul.Trim()); }

        // 수질: 처음 농도 · 공급원
        var init = net.Nodes.Where(n => Num(P(n.Props, "InitQual"), out _)).ToList();
        if (init.Count > 0) { sb.AppendLine().AppendLine("[QUALITY]"); foreach (var n in init) sb.AppendLine(n.Id + "\t" + P(n.Props, "InitQual")); }
        var srcs = net.Nodes.Where(n => Num(P(n.Props, "SrcQual"), out _)).ToList();
        if (srcs.Count > 0)
        {
            sb.AppendLine().AppendLine("[SOURCES]");
            foreach (var n in srcs)
            {
                string type = P(n.Props, "SrcType"); if (type.Length == 0) type = "CONCEN";
                string pat = P(n.Props, "SrcPattern");
                sb.AppendLine(n.Id + "\t" + type + "\t" + P(n.Props, "SrcQual") + (pat.Length > 0 ? "\t" + pat : ""));
            }
        }
        // 반응
        var rx = new List<string>();
        if (o.Ex("R:BulkOrder").Length > 0) rx.Add("Order Bulk\t" + o.Ex("R:BulkOrder"));
        if (o.Ex("R:WallOrder").Length > 0) rx.Add("Order Wall\t" + (o.Ex("R:WallOrder") == "Zero" ? "0" : "1"));
        if (o.Ex("R:GlobalBulk").Length > 0) rx.Add("Global Bulk\t" + o.Ex("R:GlobalBulk"));
        if (o.Ex("R:GlobalWall").Length > 0) rx.Add("Global Wall\t" + o.Ex("R:GlobalWall"));
        if (o.Ex("R:Limit").Length > 0) rx.Add("Limiting Potential\t" + o.Ex("R:Limit"));
        if (o.Ex("R:Correlation").Length > 0) rx.Add("Roughness Correlation\t" + o.Ex("R:Correlation"));
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0))
        {
            if (Num(p.Prop("Kbulk"), out _)) rx.Add("Bulk\t" + p.Id + "\t" + p.Prop("Kbulk"));
            if (Num(p.Prop("Kwall"), out _)) rx.Add("Wall\t" + p.Id + "\t" + p.Prop("Kwall"));
        }
        foreach (var n in net.Nodes.Where(n => n.Tank && Num(P(n.Props, "Kbulk"), out _))) rx.Add("Tank\t" + n.Id + "\t" + P(n.Props, "Kbulk"));
        // ★[검토 1206 조건 2] 수질을 안 풀어도 적는다 — EPANET 에서 넣은 반응 값이 연동의 다시 보내기로 지워지지 않게(엔진은 수질이 없으면 안 씀)
        if (rx.Count > 0) { sb.AppendLine().AppendLine("[REACTIONS]"); foreach (string l in rx) sb.AppendLine(l); }
        // 탱크 섞임
        var mix = net.Nodes.Where(n => n.Tank && P(n.Props, "MixModel") is "2Comp" or "FIFO" or "LIFO").ToList();
        if (mix.Count > 0)
        {
            sb.AppendLine().AppendLine("[MIXING]");
            foreach (var n in mix) sb.AppendLine(n.Id + "\t" + P(n.Props, "MixModel").ToUpperInvariant() + (P(n.Props, "MixFraction").Length > 0 ? "\t" + P(n.Props, "MixFraction") : ""));
        }
        // 에너지
        var en = new List<string>();
        if (o.Ex("E:Efficiency").Length > 0) en.Add("Global Efficiency\t" + o.Ex("E:Efficiency"));
        if (o.Ex("E:Price").Length > 0) en.Add("Global Price\t" + o.Ex("E:Price"));
        if (o.Ex("E:PricePattern").Length > 0 && net.Patterns.Any(p => p.Id == o.Ex("E:PricePattern"))) en.Add("Global Pattern\t" + o.Ex("E:PricePattern"));
        if (o.Ex("E:DemandCharge").Length > 0) en.Add("Demand Charge\t" + o.Ex("E:DemandCharge"));
        foreach (var p in net.Pipes.Where(p => p.Kind == "Pump"))
        {
            if (p.Prop("EffCurve").Length > 0 && net.Curves.Any(c => c.Id == p.Prop("EffCurve"))) en.Add("Pump\t" + p.Id + "\tEfficiency\t" + p.Prop("EffCurve"));
            if (Num(p.Prop("EnergyPrice"), out _)) en.Add("Pump\t" + p.Id + "\tPrice\t" + p.Prop("EnergyPrice"));
            if (p.Prop("PricePattern").Length > 0 && net.Patterns.Any(q => q.Id == p.Prop("PricePattern"))) en.Add("Pump\t" + p.Id + "\tPattern\t" + p.Prop("PricePattern"));
        }
        if (en.Count > 0) { sb.AppendLine().AppendLine("[ENERGY]"); foreach (string l in en) sb.AppendLine(l); }
        // 시간
        sb.AppendLine().AppendLine("[TIMES]");
        sb.AppendLine("Duration\t" + o.Ex("T:Duration", "0"));
        void T(string key, string name) { if (o.Ex(key).Length > 0) sb.AppendLine(name + "\t" + o.Ex(key)); }
        T("T:HydStep", "Hydraulic Timestep"); T("T:QualStep", "Quality Timestep"); T("T:PatStep", "Pattern Timestep"); T("T:PatStart", "Pattern Start");
        T("T:RptStep", "Report Timestep"); T("T:RptStart", "Report Start"); T("T:ClockStart", "Start ClockTime");
        if (o.Ex("T:Statistic", "None") is "Average" or "Minimum" or "Maximum" or "Range") sb.AppendLine("Statistic\t" + o.Ex("T:Statistic"));
        // 보고
        sb.AppendLine().AppendLine("[REPORT]");
        sb.AppendLine("Status\t" + (o.Ex("Status Report", "No") is "Yes" or "Full" ? o.Ex("Status Report") : "No"));
        sb.AppendLine("Summary\tNo");
    }

    /// <summary>패턴 이름이 실제로 있으면 그 이름, 없으면 빈 글(없는 패턴을 적으면 엔진이 입력 오류를 낸다).</summary>
    public static string Pat(HydroNet net, string id) => id.Length > 0 && net.Patterns.Any(p => p.Id == id) ? id : "";

    /// <summary>시:분(또는 시) 글 → 초. 못 읽으면 0.</summary>
    public static int Seconds(string t)
    {
        t = (t ?? "").Trim();
        if (t.Length == 0) return 0;
        var parts = t.Split(':');
        if (parts.Length == 1) return Num(parts[0], out double h) ? (int)Math.Round(h * 3600) : 0;
        int hh = int.TryParse(parts[0], out int a) ? a : 0, mm = int.TryParse(parts[1], out int b) ? b : 0, ss = parts.Length > 2 && int.TryParse(parts[2], out int c) ? c : 0;
        return hh * 3600 + mm * 60 + ss;
    }
}
