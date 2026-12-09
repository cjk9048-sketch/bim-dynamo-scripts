using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// EPANET 파일(.net · .inp) ↔ 우리 관망. 우리 쪽은 늘 미터계(m · mm · L/s) — 미국 단위 파일(GPM · CFS …)은 읽을 때 미터계로 바꾼다.
///  · 쓰기(Save · Save As): 지금 해석용 관망(절점 · 배수지 · 관 · 펌프 · 밸브 · 곡선 · 옵션)을 EPANET 2.2 의 .net 으로
///  · 읽기(Open · Import Network): .net · .inp → 관(굽은 점 포함) · 공급 점 · 절점 값 · 곡선 · 옵션
/// 아직 우리 쪽에 없는 것(탱크 · 패턴 · 제어 · 수질)은 읽을 때 알림에 적는다(탱크는 그때 수위의 배수지로 읽는다).
/// </summary>
public static class EpaNetBridge
{
    private static string F(double v, string fmt = "0.######") => v.ToString(fmt, CultureInfo.InvariantCulture);
    private static double N(string? s, double fallback = 0) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

    // ───────────────────────────────────────────────────────── 쓰기
    /// <param name="vertices">관 이름 → 가운데 꺾인 점들(양 끝 절점 제외). 없으면 곧은 선.</param>
    /// <param name="edits">설명 · 꼬리표(절점 · 관).</param>
    public static EpaNetFile FromNet(HydroNet net, Func<string, IReadOnlyList<P2>?>? vertices = null, HydroEdits? edits = null, string title = "")
    {
        var f = new EpaNetFile { Title = title };
        var o = net.Options;
        double qf = HydroOptions.PerLps(o.FlowUnits);
        f.Options[0] = HydroOptions.UnitName(o.FlowUnits);
        f.Options[1] = o.Headloss is "D-W" or "C-M" ? o.Headloss : "H-W";
        f.Options[2] = F(o.SpecificGravity > 0 ? o.SpecificGravity : 1); f.Options[3] = F(o.Viscosity > 0 ? o.Viscosity : 1);
        f.Options[4] = Math.Clamp(o.Trials, 1, 10000).ToString(CultureInfo.InvariantCulture); f.Options[5] = F(Math.Clamp(o.Accuracy, 1e-8, 0.1), "0.########");
        f.Options[6] = o.Unbalanced == "Stop" ? "Stop" : "Continue"; f.Options[8] = F(o.DemandMultiplier > 0 ? o.DemandMultiplier : 1);
        f.Options[39] = F(o.HeadError); f.Options[40] = F(o.FlowChange); f.Options[41] = o.DemandModel == "PDA" ? "PDA" : "DDA";
        f.Options[42] = F(o.MinPressure); f.Options[43] = F(o.RequiredPressure); f.Options[44] = F(o.PressureExponent);
        // 옵션 창의 나머지 줄(이름 → 파일의 칸 번호)
        foreach (var (key, ix) in OptionSlots) if (o.Ex(key).Length > 0) f.Options[ix] = o.Ex(key);
        string qp = o.Ex("Q:Parameter", "None");
        f.Options[11] = qp == "Chemical" ? (o.Ex("Q:ChemName", "Chemical")) : qp;
        foreach (var p in net.Patterns) f.Patterns.Add(new EpaNetFile.Pattern { Id = p.Id, Comment = p.Description, Multipliers = p.Mult.Select(m => F(m)).ToList() });
        f.SimpleControls = net.Controls.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        f.Rules = net.Rules.Replace("\r", "").Split('\n').ToList();
        while (f.Rules.Count > 0 && f.Rules[^1].Trim().Length == 0) f.Rules.RemoveAt(f.Rules.Count - 1);
        foreach (var n in net.Nodes)
        {
            var ed = edits?.Node(n.Id);
            var e = new EpaNetFile.Node { Id = n.Id, X = n.X, Y = n.Y };
            e.Data[0] = ed?.Description ?? ""; e.Data[1] = ed?.Tag ?? "";
            string P(string k, string d) => n.Props.TryGetValue(k, out var v) && (v ?? "").Trim().Length > 0 ? v.Trim() : d;
            if (n.Kind == HydroNodeKind.Reservoir && n.Tank)
            {
                e.Data[2] = P("Elev", "0"); e.Data[3] = P("InitLevel", "10"); e.Data[4] = P("MinLevel", "0"); e.Data[5] = P("MaxLevel", "20"); e.Data[6] = P("Diameter", "50");
                e.Data[7] = P("MinVol", ""); e.Data[8] = P("VolCurve", ""); e.Data[9] = P("MixModel", "Mixed"); e.Data[10] = P("MixFraction", ""); e.Data[11] = P("Kbulk", "");
                e.Data[12] = P("InitQual", ""); e.Data[13] = P("SrcQual", ""); e.Data[14] = P("SrcPattern", ""); e.Data[15] = P("SrcType", "CONCEN"); e.Data[16] = P("Overflow", "No");
                f.Tanks.Add(e);
            }
            else if (n.Kind == HydroNodeKind.Reservoir)
            {
                e.Data[2] = F(n.Head); e.Data[3] = P("Pattern", ""); e.Data[4] = P("InitQual", ""); e.Data[5] = P("SrcQual", ""); e.Data[6] = P("SrcPattern", ""); e.Data[7] = P("SrcType", "CONCEN");
                f.Reservoirs.Add(e);
            }
            else
            {
                string d = F(n.Demand * qf);
                e.Data[2] = F(n.Elev); e.Data[3] = d; e.Data[4] = P("Pattern", ""); e.Data[5] = "1"; e.Data[6] = P("Emitter", "");
                e.Data[7] = P("InitQual", ""); e.Data[8] = P("SrcQual", ""); e.Data[9] = P("SrcPattern", ""); e.Data[10] = P("SrcType", "CONCEN");
                e.Demands.Add(d + "\r" + (P("Pattern", "").Length > 0 ? P("Pattern", "") : " ") + "\r ");
                f.Junctions.Add(e);
            }
        }
        foreach (var p in net.Pipes)
        {
            var ed = edits?.Pipe(p.Id);
            var l = new EpaNetFile.Link { Id = p.Id, Node1 = p.From, Node2 = p.To };
            var vs = vertices?.Invoke(p.Id);
            if (vs != null) foreach (var q in vs) l.Vertices.Add((q.X, q.Y));
            l.Data[0] = ed?.Description ?? ""; l.Data[1] = ed?.Tag ?? "";
            if (p.Kind == "Pump")
            {
                l.Data[2] = p.Prop("Curve"); l.Data[3] = p.Prop("Power"); l.Data[4] = p.Prop("Speed").Length > 0 ? p.Prop("Speed") : "1"; l.Data[5] = p.Prop("Pattern"); l.Data[6] = p.Prop("Status") == "Closed" ? "Closed" : "Open";
                l.Data[7] = p.Prop("EffCurve"); l.Data[8] = p.Prop("EnergyPrice"); l.Data[9] = p.Prop("PricePattern");
                f.Pumps.Add(l);
            }
            else if (p.Kind == "Valve")
            {
                l.Data[2] = F(p.DiaMm); l.Data[3] = p.Prop("Type").Length > 0 ? p.Prop("Type") : "PRV"; l.Data[4] = p.Prop("Setting").Length > 0 ? p.Prop("Setting") : "0";
                l.Data[5] = F(Math.Max(0, p.Loss)); l.Data[6] = p.Prop("Status") is "Open" or "Closed" ? p.Prop("Status") : "None";
                f.Valves.Add(l);
            }
            else
            {
                // ★[중간 점검 1209] 일괄 조도가 관별 고정 조도(RoughFixed)를 덮었다 — HydroModel 과 같게 고정 조도는 지킨다.
                l.Data[2] = F(p.Length); l.Data[3] = F(p.DiaMm); l.Data[4] = F(o.RoughAll > 0 && !p.RoughFixed ? o.RoughAll : p.Rough); l.Data[5] = F(Math.Max(0, p.Loss));
                l.Data[6] = p.Status is "Closed" or "CV" ? p.Status : "Open";
                l.Data[7] = p.Prop("Kbulk"); l.Data[8] = p.Prop("Kwall");
                f.Pipes.Add(l);
            }
        }
        foreach (var c in net.Curves)
        {
            var e = new EpaNetFile.Curve { Id = c.Id, Comment = c.Description, Type = c.Type };
            foreach (var q in c.Pts) if (q.Length >= 2) { e.X.Add(F(q[0])); e.Y.Add(F(q[1])); }
            f.Curves.Add(e);
        }
        if (net.Nodes.Count > 0)
        {
            double x0 = net.Nodes.Min(n => n.X), y0 = net.Nodes.Min(n => n.Y), x1 = net.Nodes.Max(n => n.X), y1 = net.Nodes.Max(n => n.Y);
            double mx = Math.Max(1, (x1 - x0) * 0.05), my = Math.Max(1, (y1 - y0) * 0.05);
            f.MapDims = new[] { x0 - mx, y0 - my, x1 + mx, y1 + my };
        }
        f.MapUnits = 1;      // Meters
        return f;
    }

    /// <summary>옵션 창의 나머지 줄 이름 → .net 의 옵션 칸 번호(Uglobals.pas 의 *_INDEX).</summary>
    private static readonly (string Key, int Index)[] OptionSlots =
    {
        ("Default Pattern", 7), ("Emitter Exponent", 9), ("Status Report", 10),
        ("Q:MassUnits", 12), ("Q:Diffusivity", 13), ("Q:TraceNode", 14), ("Q:Tolerance", 15),
        ("R:BulkOrder", 17), ("R:WallOrder", 18), ("R:GlobalBulk", 19), ("R:GlobalWall", 20), ("R:Limit", 21), ("R:Correlation", 22),
        ("T:Duration", 23), ("T:HydStep", 24), ("T:QualStep", 25), ("T:PatStep", 26), ("T:PatStart", 27), ("T:RptStep", 28), ("T:RptStart", 29), ("T:ClockStart", 30), ("T:Statistic", 31),
        ("E:Efficiency", 32), ("E:Price", 33), ("E:PricePattern", 34), ("E:DemandCharge", 35),
        ("CHECKFREQ", 36), ("MAXCHECK", 37), ("DAMPLIMIT", 38),
    };

    // ───────────────────────────────────────────────────────── 읽기
    public sealed class Imported
    {
        public List<RawPipe> Pipes { get; } = new();
        /// <summary>관마다의 값(관 차례와 같다): 부손실 · 처음 상태 · 설명 · 꼬리표.</summary>
        public List<(double Loss, string Status, string Description, string Tag)> PipeVals { get; } = new();
        public List<RawSource> Sources { get; } = new();
        /// <summary>절점(자리 · 표고 · 수요 L/s · 설명 · 꼬리표). 배수지 · 탱크는 빼고.</summary>
        public List<(P2 At, double Elev, double Demand, string Description, string Tag, string Id)> Junctions { get; } = new();
        /// <summary>어느 관에도 안 붙은 절점의 자리.</summary>
        public List<P2> Loose { get; } = new();
        public List<HydroCurve> Curves { get; } = new();
        public List<HydroPattern> Patterns { get; } = new();
        public string Controls { get; set; } = "";
        public string Rules { get; set; } = "";
        /// <summary>절점의 나머지 줄(자리 차례는 Junctions 와 같다): 패턴 · 방출 계수 · 수질.</summary>
        public List<Dictionary<string, string>> JunctionExtra { get; } = new();
        public HydroOptions Options { get; } = new();
        public List<string> Notes { get; } = new();
    }

    /// <summary>파일의 흐름 단위 → (미국 단위인가 · L/s 로 바꾸는 곱).</summary>
    private static (bool Us, double ToLps) Unit(string u) => (u ?? "").Trim().ToUpperInvariant() switch
    {
        "CFS" => (true, 28.316847), "GPM" => (true, 0.0630902), "MGD" => (true, 43.812636), "IMGD" => (true, 52.616782), "AFD" => (true, 14.276410),
        "LPM" => (false, 1 / 60.0), "MLD" => (false, 11.574074), "CMH" => (false, 1 / 3.6), "CMD" => (false, 1 / 86.4), _ => (false, 1),
    };

    public static Imported ToImport(EpaNetFile f)
    {
        var im = new Imported();
        var (us, qk) = Unit(f.Options[0]);
        double sg = N(f.Options[2], 1); if (sg <= 0) sg = 1;
        double lenK = us ? 0.3048 : 1, diaK = us ? 25.4 : 1, presK = us ? 0.3048 / (0.4333 * sg) : 1;       // ft → m · in → mm · psi → m(엔진: 0.4333 psi/ft × 비중)
        // 벽 반응 계수: 1차 = 길이/일(ft → m) · 0차 = 질량/넓이/일(1/ft² → 1/m²)
        bool wallZero = f.Options[18].Trim().Equals("Zero", StringComparison.OrdinalIgnoreCase) || f.Options[18].Trim() == "0";
        double wallK = !us ? 1 : wallZero ? 1 / (0.3048 * 0.3048) : 0.3048;
        string hl = f.Options[1].Trim().ToUpperInvariant();
        var o = im.Options;
        string fu = f.Options[0].Trim().ToUpperInvariant();
        o.FlowUnits = !us && Array.IndexOf(HydroOptions.Units, fu) >= 0 ? fu : "LPS";
        o.Headloss = hl is "D-W" or "C-M" ? hl : "H-W";
        o.SpecificGravity = N(f.Options[2], 1); o.Viscosity = N(f.Options[3], 1);
        o.Trials = (int)Math.Clamp(N(f.Options[4], 40), 1, 10000); o.Accuracy = Math.Clamp(N(f.Options[5], 0.001), 1e-8, 0.1);
        o.Unbalanced = f.Options[6].Trim().StartsWith("Stop", StringComparison.OrdinalIgnoreCase) ? "Stop" : "Continue";
        o.DemandMultiplier = N(f.Options[8], 1);
        o.HeadError = N(f.Options[39]) * lenK; o.FlowChange = N(f.Options[40]) * qk * HydroOptions.PerLps(o.FlowUnits);
        o.DemandModel = f.Options[41].Trim().ToUpperInvariant() == "PDA" ? "PDA" : "DDA";
        o.MinPressure = N(f.Options[42]) * presK; o.RequiredPressure = N(f.Options[43], 0.1) * presK; o.PressureExponent = N(f.Options[44], 0.5);
        if (us) im.Notes.Add($"미국 단위 파일({fu}) → 미터계로 바꿔 읽음(m · mm · L/s)");
        // 옵션 창의 나머지 줄 · 수질
        foreach (var (key, ix) in OptionSlots) if (ix < f.Options.Length && f.Options[ix].Trim().Length > 0) o.Extra[key] = f.Options[ix].Trim();
        if (us && o.Extra.TryGetValue("R:GlobalWall", out var gw) && gw.Length > 0) o.Extra["R:GlobalWall"] = F(N(gw) * wallK);
        string qparam = f.Options[11].Trim();
        if (qparam.Length > 0 && !qparam.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            if (qparam.Equals("Age", StringComparison.OrdinalIgnoreCase) || qparam.Equals("Trace", StringComparison.OrdinalIgnoreCase)) o.Extra["Q:Parameter"] = char.ToUpperInvariant(qparam[0]) + qparam[1..].ToLowerInvariant();
            else { o.Extra["Q:Parameter"] = "Chemical"; o.Extra["Q:ChemName"] = qparam; }
        }
        else o.Extra["Q:Parameter"] = "None";
        foreach (var p in f.Patterns) im.Patterns.Add(new HydroPattern { Id = p.Id, Description = p.Comment, Mult = p.Multipliers.Select(m => N(m, 1)).ToList() });

        var at = new Dictionary<string, P2>();
        var used = new HashSet<string>();
        // ★검토 1203: 같은 자리의 절점은 하나로 합쳐져 버린다(우리 쪽은 자리로 절점을 가린다) → 조금 떼어 놓고 알린다. 좌표가 아예 없으면(모두 한 점) 못 읽는다
        var allNodes = f.Junctions.Concat(f.Reservoirs).Concat(f.Tanks).ToList();
        if (allNodes.Count > 1 && allNodes.All(n => Math.Abs(n.X - allNodes[0].X) < 1e-9 && Math.Abs(n.Y - allNodes[0].Y) < 1e-9))
            throw new System.IO.InvalidDataException("절점의 자리(좌표)가 없는 파일 — [COORDINATES] 가 있어야 함");
        var place = new Dictionary<(long, long), int>();
        int nudged = 0;
        foreach (var n in allNodes)
        {
            var key = ((long)Math.Round(n.X * 20), (long)Math.Round(n.Y * 20));      // 5 cm 칸
            double x = n.X, y = n.Y;
            if (place.TryGetValue(key, out int cnt)) { x += 0.1 * cnt; nudged++; place[key] = cnt + 1; } else place[key] = 1;
            at[n.Id] = new P2(x, y);
        }
        if (nudged > 0) im.Notes.Add($"같은 자리에 겹친 절점 {nudged}개 → 10 cm 씩 떼어 놓음");
        double RoughOf(string s) => hl == "D-W" && us ? N(s) * 0.3048 : N(s);       // D-W: 천분의 피트 → mm
        void AddLink(EpaNetFile.Link l, string kind)
        {
            if (!at.TryGetValue(l.Node1, out var a) || !at.TryGetValue(l.Node2, out var b)) { im.Notes.Add($"{l.Id}: 끝 절점 없음 → 뺌"); return; }
            used.Add(l.Node1); used.Add(l.Node2);
            var pts = new List<P2> { a };
            foreach (var (x, y) in l.Vertices) pts.Add(new P2(x, y));
            pts.Add(b);
            var rp = new RawPipe { Pts = pts, Existing = true, Source = "EPA", Layer = "EPANET", Label = l.Id, Kind = kind };
            double loss = 0; string status = "Open";
            if (kind == "Pump")
            {
                string power = l.Data[3].Trim();
                rp.Props = new() { ["Curve"] = l.Data[2].Trim(), ["Power"] = power.Length > 0 && us ? F(N(power) * 0.7457) : power, ["Speed"] = l.Data[4].Trim().Length > 0 ? l.Data[4].Trim() : "1", ["Status"] = l.Data[6].Trim().Equals("Closed", StringComparison.OrdinalIgnoreCase) ? "Closed" : "Open" };
                if (l.Data[5].Trim().Length > 0) rp.Props["Pattern"] = l.Data[5].Trim();
                if (l.Data[7].Trim().Length > 0) rp.Props["EffCurve"] = l.Data[7].Trim();
                if (l.Data[8].Trim().Length > 0) rp.Props["EnergyPrice"] = l.Data[8].Trim();
                if (l.Data[9].Trim().Length > 0) rp.Props["PricePattern"] = l.Data[9].Trim();
            }
            else if (kind == "Valve")
            {
                string type = l.Data[3].Trim().ToUpperInvariant(); if (type.Length == 0) type = "PRV";
                double set = N(l.Data[4]);
                string setting = type is "PRV" or "PSV" or "PBV" ? F(set * presK) : type == "FCV" ? F(set * qk * HydroOptions.PerLps(o.FlowUnits)) : l.Data[4].Trim();
                rp.DiaMm = N(l.Data[2]) * diaK; loss = N(l.Data[5]);
                string st = l.Data[6].Trim();
                rp.Props = new() { ["Type"] = type, ["Setting"] = setting, ["Status"] = st.Equals("Open", StringComparison.OrdinalIgnoreCase) ? "Open" : st.Equals("Closed", StringComparison.OrdinalIgnoreCase) ? "Closed" : "None" };
            }
            else
            {
                rp.Len = N(l.Data[2]) * lenK; rp.DiaMm = N(l.Data[3]) * diaK; rp.Rough = RoughOf(l.Data[4]); loss = N(l.Data[5]);
                string st = l.Data[6].Trim();
                status = st.Equals("Closed", StringComparison.OrdinalIgnoreCase) ? "Closed" : st.Equals("CV", StringComparison.OrdinalIgnoreCase) ? "CV" : "Open";
                if (rp.Len is double ln && ln <= 0) rp.Len = null;
                if (l.Data[7].Trim().Length > 0) rp.Props["Kbulk"] = l.Data[7].Trim();
                if (l.Data[8].Trim().Length > 0) rp.Props["Kwall"] = us ? F(N(l.Data[8]) * wallK) : l.Data[8].Trim();
            }
            im.Pipes.Add(rp);
            im.PipeVals.Add((loss, status, l.Data[0], l.Data[1]));
        }
        foreach (var l in f.Pipes) AddLink(l, "");
        foreach (var l in f.Pumps) AddLink(l, "Pump");
        foreach (var l in f.Valves) AddLink(l, "Valve");
        int multiCat = 0;
        foreach (var n in f.Junctions)
        {
            var p = at[n.Id];
            // 수요 범주가 여럿이면(생활 · 상업 …) 합계로 읽는다 — 범주마다의 패턴은 첫 범주의 것만 남는다(★검토 1203 높음: 첫 범주만 읽어 수요가 모자랐다)
            double baseDemand = N(n.Data[3]);
            if (n.Demands.Count > 1) { baseDemand = n.Demands.Sum(dm => N(dm.Split('\r')[0])); multiCat++; }
            im.Junctions.Add((p, N(n.Data[2]) * lenK, baseDemand * qk, n.Data[0], n.Data[1], n.Id));
            var ex = new Dictionary<string, string>();
            void Keep(string key, string v) { if (v.Trim().Length > 0) ex[key] = v.Trim(); }
            Keep("Pattern", n.Data[4]); Keep("InitQual", n.Data[7]); Keep("SrcQual", n.Data[8]); Keep("SrcPattern", n.Data[9]);
            if (n.Data[10].Trim().Length > 0 && !n.Data[10].Trim().Equals("CONCEN", StringComparison.OrdinalIgnoreCase)) ex["SrcType"] = n.Data[10].Trim().ToUpperInvariant();
            // 방출 계수: 유량 / 압력^지수 — 미국 단위(gpm · psi)면 L/s · m 로
            if (n.Data[6].Trim().Length > 0) ex["Emitter"] = us ? F(N(n.Data[6]) * qk / Math.Pow(presK, N(f.Options[9], 0.5))) : n.Data[6].Trim();
            im.JunctionExtra.Add(ex);
            if (!used.Contains(n.Id)) im.Loose.Add(p);
        }
        foreach (var n in f.Reservoirs)
        {
            var rs = new RawSource { At = at[n.Id], Head = N(n.Data[2]) * lenK, Label = n.Id };
            if (n.Data[3].Trim().Length > 0) rs.Props["Pattern"] = n.Data[3].Trim();
            if (n.Data[4].Trim().Length > 0) rs.Props["InitQual"] = n.Data[4].Trim();
            if (n.Data[5].Trim().Length > 0) rs.Props["SrcQual"] = n.Data[5].Trim();
            if (n.Data[6].Trim().Length > 0) rs.Props["SrcPattern"] = n.Data[6].Trim();
            if (n.Data[7].Trim().Length > 0 && !n.Data[7].Trim().Equals("CONCEN", StringComparison.OrdinalIgnoreCase)) rs.Props["SrcType"] = n.Data[7].Trim().ToUpperInvariant();
            im.Sources.Add(rs);
            if (!used.Contains(n.Id)) im.Loose.Add(at[n.Id]);
        }
        foreach (var n in f.Tanks)
        {
            // 탱크: 높이 · 지름은 길이 단위(ft → m) · 부피는 ft³ → m³
            string L(string v) => v.Trim().Length == 0 ? "" : F(N(v) * lenK);
            var src = new RawSource { At = at[n.Id], Label = n.Id, Tank = true };
            src.Props = new()
            {
                ["Elev"] = L(n.Data[2]), ["InitLevel"] = L(n.Data[3]), ["MinLevel"] = L(n.Data[4]), ["MaxLevel"] = L(n.Data[5]), ["Diameter"] = L(n.Data[6]),
                ["MinVol"] = n.Data[7].Trim().Length == 0 ? "" : F(N(n.Data[7]) * lenK * lenK * lenK), ["VolCurve"] = n.Data[8].Trim(),
                ["MixModel"] = n.Data[9].Trim().Length > 0 ? n.Data[9].Trim() : "Mixed", ["MixFraction"] = n.Data[10].Trim(), ["Overflow"] = n.Data[16].Trim().Length > 0 ? n.Data[16].Trim() : "No",
            };
            if (n.Data[11].Trim().Length > 0) src.Props["Kbulk"] = n.Data[11].Trim();
            if (n.Data[12].Trim().Length > 0) src.Props["InitQual"] = n.Data[12].Trim();
            if (n.Data[13].Trim().Length > 0) src.Props["SrcQual"] = n.Data[13].Trim();
            if (n.Data[14].Trim().Length > 0) src.Props["SrcPattern"] = n.Data[14].Trim();
            if (n.Data[15].Trim().Length > 0 && !n.Data[15].Trim().Equals("CONCEN", StringComparison.OrdinalIgnoreCase)) src.Props["SrcType"] = n.Data[15].Trim().ToUpperInvariant();
            src.Head = src.Level;
            im.Sources.Add(src);
            if (!used.Contains(n.Id)) im.Loose.Add(at[n.Id]);
        }
        foreach (var c in f.Curves)
        {
            var hc = new HydroCurve { Id = c.Id, Description = c.Comment, Type = c.Type.Trim().Length > 0 ? c.Type.Trim().ToUpperInvariant() : "PUMP" };
            // 종류마다의 축: PUMP = 유량 · 양정 / EFFICIENCY = 유량 · % / VOLUME = 높이 · 부피 / HEADLOSS = 유량 · 손실(★검토 1203 높음: 펌프 곡선만 바꿨다)
            double flowK = qk * HydroOptions.PerLps(o.FlowUnits);
            (double kx, double ky) = hc.Type switch
            {
                "EFFICIENCY" => (flowK, 1.0), "VOLUME" => (lenK, lenK * lenK * lenK), "HEADLOSS" => (flowK, lenK), _ => (flowK, lenK),
            };
            for (int i = 0; i < Math.Min(c.X.Count, c.Y.Count); i++)
                hc.Pts.Add(new[] { N(c.X[i]) * kx, N(c.Y[i]) * ky });
            im.Curves.Add(hc);
        }
        if (multiCat > 0) im.Notes.Add($"수요 범주가 여럿인 절점 {multiCat}곳 → 합계로 읽음(범주마다의 패턴은 첫 범주의 것)");
        // 제어: 탱크 수위 · 절점 압력의 문턱 값을 미터계로(«… IF NODE 2 BELOW 110» — 탱크면 ft → m · 절점이면 psi → m)
        var tankIds = new HashSet<string>(f.Tanks.Select(t => t.Id));
        var ctl = new List<string>();
        foreach (string line in f.SimpleControls)
        {
            string l = line;
            if (us)
            {
                var m = System.Text.RegularExpressions.Regex.Match(l, @"^(.*\bIF\s+NODE\s+(\S+)\s+(?:ABOVE|BELOW)\s+)([-+0-9.eE]+)(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) l = m.Groups[1].Value + F(N(m.Groups[3].Value) * (tankIds.Contains(m.Groups[2].Value) ? lenK : presK)) + m.Groups[4].Value;
            }
            ctl.Add(l);
        }
        im.Controls = string.Join("\n", ctl);
        im.Rules = string.Join("\n", f.Rules);
        if (us && f.Rules.Any(r => r.Trim().Length > 0)) im.Notes.Add("규칙(Rule-Based Controls)의 값은 미국 단위 그대로 — 손으로 미터계로 고칠 것");
        if (us && f.SimpleControls.Any(c => System.Text.RegularExpressions.Regex.IsMatch(c, @"^\s*LINK\s+\S+\s+[-+0-9.]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            im.Notes.Add("제어에서 밸브 · 펌프의 설정값(«LINK 이름 값 …»)은 미국 단위 그대로 — 손으로 고칠 것");
        return im;
    }

    // ───────────────────────────────────────────────────────── INP 글 읽기
    /// <summary>EPANET 입력 글(.inp) → 같은 그릇(EpaNetFile). 읽는 묶음: TITLE · JUNCTIONS · RESERVOIRS · TANKS · PIPES · PUMPS · VALVES · STATUS · CURVES · PATTERNS · OPTIONS · COORDINATES · VERTICES · TAGS.</summary>
    public static EpaNetFile ReadInp(string text)
    {
        var f = new EpaNetFile();
        f.Options[0] = "GPM";                                   // EPANET 의 처음 값(Units 줄이 없으면)
        var nodes = new Dictionary<string, EpaNetFile.Node>();
        // ★[중간 점검 1209] [EMITTERS] · [QUALITY] · [SOURCES] · [MIXING] 줄마다 List.Contains(선형)이던 것을 집합으로 — 절점 수만큼 곱해졌다.
        var junctionSet = new HashSet<EpaNetFile.Node>(); var reservoirSet = new HashSet<EpaNetFile.Node>(); var tankSet = new HashSet<EpaNetFile.Node>();
        var links = new Dictionary<string, EpaNetFile.Link>();
        var curves = new Dictionary<string, EpaNetFile.Curve>();
        var pats = new Dictionary<string, EpaNetFile.Pattern>();
        var overflow = new HashSet<string>();
        var demandLines = new Dictionary<string, List<(string Base, string Pat)>>();
        var effCurves = new HashSet<string>();
        string sec = "";
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw;
            int sc = line.IndexOf(';');
            if (sc >= 0) line = line[..sc];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("[", StringComparison.Ordinal)) { sec = line.Trim('[', ']').Trim().ToUpperInvariant(); continue; }
            var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string T(int i) => i < t.Length ? t[i] : "";
            // 제어 · 규칙은 줄 그대로
            if (sec == "CONTROLS") { f.SimpleControls.Add(line); continue; }
            if (sec == "RULES") { f.Rules.Add(line); continue; }
            switch (sec)
            {
                case "TIMES":
                {
                    string k1 = T(0).ToUpperInvariant(), k2 = (T(0) + " " + T(1)).ToUpperInvariant();
                    string Rest(int from) => string.Join(" ", t.Skip(from));
                    if (k1 == "DURATION") f.Options[23] = Rest(1);
                    else if (k2 == "HYDRAULIC TIMESTEP") f.Options[24] = Rest(2);
                    else if (k2 == "QUALITY TIMESTEP") f.Options[25] = Rest(2);
                    else if (k2 == "PATTERN TIMESTEP") f.Options[26] = Rest(2);
                    else if (k2 == "PATTERN START") f.Options[27] = Rest(2);
                    else if (k2 == "REPORT TIMESTEP") f.Options[28] = Rest(2);
                    else if (k2 == "REPORT START") f.Options[29] = Rest(2);
                    else if (k2 == "START CLOCKTIME") f.Options[30] = Rest(2);
                    else if (k1 == "STATISTIC") f.Options[31] = T(1).Length > 0 ? char.ToUpperInvariant(T(1)[0]) + T(1)[1..].ToLowerInvariant() : "None";
                    break;
                }
                case "DEMANDS":
                    if (nodes.ContainsKey(T(0)) && T(1).Length > 0) { if (!demandLines.TryGetValue(T(0), out var dl)) demandLines[T(0)] = dl = new(); dl.Add((T(1), T(2))); }
                    break;
                case "MIXING":
                    if (nodes.TryGetValue(T(0), out var mxn) && tankSet.Contains(mxn))
                    {
                        string mm = T(1).ToUpperInvariant();
                        mxn.Data[9] = mm == "2COMP" ? "2Comp" : mm is "FIFO" or "LIFO" ? mm : "Mixed"; mxn.Data[10] = T(2);
                    }
                    break;
                case "ENERGY":
                {
                    string e1 = T(0).ToUpperInvariant(), e2 = (T(0) + " " + T(1)).ToUpperInvariant();
                    if (e2 == "GLOBAL EFFICIENCY") f.Options[32] = T(2);
                    else if (e2 == "GLOBAL PRICE") f.Options[33] = T(2);
                    else if (e2 == "GLOBAL PATTERN") f.Options[34] = T(2);
                    else if (e2 == "DEMAND CHARGE") f.Options[35] = T(2);
                    else if (e1 == "PUMP" && links.TryGetValue(T(1), out var epl))
                    {
                        string what = T(2).ToUpperInvariant();
                        if (what.StartsWith("EFFIC", StringComparison.Ordinal)) { epl.Data[7] = T(3); effCurves.Add(T(3)); }
                        else if (what == "PRICE") epl.Data[8] = T(3);
                        else if (what == "PATTERN") epl.Data[9] = T(3);
                    }
                    break;
                }
                case "QUALITY":
                    if (nodes.TryGetValue(T(0), out var qn)) qn.Data[junctionSet.Contains(qn) ? 7 : reservoirSet.Contains(qn) ? 4 : 12] = T(1);
                    break;
                case "EMITTERS":
                    if (nodes.TryGetValue(T(0), out var en) && junctionSet.Contains(en)) en.Data[6] = T(1);
                    break;
                case "SOURCES":
                    if (nodes.TryGetValue(T(0), out var sn))
                    {
                        int b0 = junctionSet.Contains(sn) ? 8 : reservoirSet.Contains(sn) ? 5 : 13;
                        sn.Data[b0] = T(2); sn.Data[b0 + 1] = T(3); sn.Data[b0 + 2] = T(1).ToUpperInvariant();
                    }
                    break;
                case "REACTIONS":
                {
                    string k1 = T(0).ToUpperInvariant(), k2 = (T(0) + " " + T(1)).ToUpperInvariant();
                    if (k2 == "ORDER BULK") f.Options[17] = T(2);
                    else if (k2 == "ORDER WALL") f.Options[18] = T(2) == "0" ? "Zero" : "First";
                    else if (k2 == "GLOBAL BULK") f.Options[19] = T(2);
                    else if (k2 == "GLOBAL WALL") f.Options[20] = T(2);
                    else if (k2 == "LIMITING POTENTIAL") f.Options[21] = T(2);
                    else if (k2 == "ROUGHNESS CORRELATION") f.Options[22] = T(2);
                    else if (k1 == "BULK" && links.TryGetValue(T(1), out var bl)) bl.Data[7] = T(2);
                    else if (k1 == "WALL" && links.TryGetValue(T(1), out var wl)) wl.Data[8] = T(2);
                    else if (k1 == "TANK" && nodes.TryGetValue(T(1), out var tn2)) tn2.Data[11] = T(2);
                    break;
                }
                case "TITLE": if (f.Title.Length == 0) f.Title = line; else f.Notes.Add(line); break;
                case "JUNCTIONS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    n.Data[2] = T(1); n.Data[3] = T(2).Length > 0 ? T(2) : "0"; n.Data[4] = T(3); n.Data[5] = "1"; n.Data[10] = "CONCEN";
                    n.Demands.Add(n.Data[3] + "\r" + (T(3).Length > 0 ? T(3) : " ") + "\r ");
                    nodes[n.Id] = n; f.Junctions.Add(n); junctionSet.Add(n);
                    break;
                }
                case "RESERVOIRS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    n.Data[2] = T(1); n.Data[3] = T(2); n.Data[7] = "CONCEN";
                    nodes[n.Id] = n; f.Reservoirs.Add(n); reservoirSet.Add(n);
                    break;
                }
                case "TANKS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    for (int k = 1; k <= 7; k++) n.Data[k + 1] = T(k) == "*" ? "" : T(k);
                    if (T(8).Equals("YES", StringComparison.OrdinalIgnoreCase)) overflow.Add(n.Id);
                    n.Data[9] = "Mixed"; n.Data[15] = "CONCEN"; n.Data[16] = overflow.Contains(n.Id) ? "Yes" : "No";
                    nodes[n.Id] = n; f.Tanks.Add(n); tankSet.Add(n);
                    break;
                }
                case "PIPES":
                {
                    var l = new EpaNetFile.Link { Id = T(0), Node1 = T(1), Node2 = T(2) };
                    l.Data[2] = T(3); l.Data[3] = T(4); l.Data[4] = T(5); l.Data[5] = T(6).Length > 0 ? T(6) : "0";
                    string st = T(7).ToUpperInvariant();
                    l.Data[6] = st == "CLOSED" ? "Closed" : st == "CV" ? "CV" : "Open";
                    links[l.Id] = l; f.Pipes.Add(l);
                    break;
                }
                case "PUMPS":
                {
                    var l = new EpaNetFile.Link { Id = T(0), Node1 = T(1), Node2 = T(2) };
                    l.Data[4] = "1"; l.Data[6] = "Open";
                    for (int k = 3; k + 1 < t.Length; k += 2)
                    {
                        string key = t[k].ToUpperInvariant(), val = t[k + 1];
                        if (key == "HEAD") l.Data[2] = val; else if (key == "POWER") l.Data[3] = val; else if (key == "SPEED") l.Data[4] = val; else if (key == "PATTERN") l.Data[5] = val;
                    }
                    links[l.Id] = l; f.Pumps.Add(l);
                    break;
                }
                case "VALVES":
                {
                    var l = new EpaNetFile.Link { Id = T(0), Node1 = T(1), Node2 = T(2) };
                    l.Data[2] = T(3); l.Data[3] = T(4).ToUpperInvariant(); l.Data[4] = T(5); l.Data[5] = T(6).Length > 0 ? T(6) : "0"; l.Data[6] = "None";
                    links[l.Id] = l; f.Valves.Add(l);
                    break;
                }
                case "STATUS":
                    if (links.TryGetValue(T(0), out var sl))
                    {
                        string st = T(1).ToUpperInvariant();
                        if (st is "OPEN" or "CLOSED") sl.Data[6] = st == "OPEN" ? "Open" : "Closed";
                    }
                    break;
                case "TAGS":
                    if (T(0).Equals("NODE", StringComparison.OrdinalIgnoreCase) && nodes.TryGetValue(T(1), out var tn)) tn.Data[1] = T(2);
                    else if (T(0).Equals("LINK", StringComparison.OrdinalIgnoreCase) && links.TryGetValue(T(1), out var tl)) tl.Data[1] = T(2);
                    break;
                case "CURVES":
                {
                    if (!curves.TryGetValue(T(0), out var c)) { curves[T(0)] = c = new EpaNetFile.Curve { Id = T(0) }; f.Curves.Add(c); }
                    c.X.Add(T(1)); c.Y.Add(T(2));
                    break;
                }
                case "PATTERNS":
                {
                    if (!pats.TryGetValue(T(0), out var p)) { pats[T(0)] = p = new EpaNetFile.Pattern { Id = T(0) }; f.Patterns.Add(p); }
                    for (int k = 1; k < t.Length; k++) p.Multipliers.Add(t[k]);
                    break;
                }
                case "COORDINATES":
                    if (nodes.TryGetValue(T(0), out var cn)) { cn.X = N(T(1)); cn.Y = N(T(2)); }
                    break;
                case "VERTICES":
                    if (links.TryGetValue(T(0), out var vl)) vl.Vertices.Add((N(T(1)), N(T(2))));
                    break;
                case "OPTIONS":
                {
                    string key = T(0).ToUpperInvariant(), key2 = (T(0) + " " + T(1)).ToUpperInvariant();
                    if (key == "UNITS") f.Options[0] = T(1).ToUpperInvariant();
                    else if (key == "HEADLOSS") f.Options[1] = T(1).ToUpperInvariant();
                    else if (key2 == "SPECIFIC GRAVITY") f.Options[2] = T(2);
                    else if (key == "VISCOSITY") f.Options[3] = T(1);
                    else if (key == "TRIALS") f.Options[4] = T(1);
                    else if (key == "ACCURACY") f.Options[5] = T(1);
                    else if (key == "UNBALANCED") f.Options[6] = T(1).Equals("STOP", StringComparison.OrdinalIgnoreCase) ? "Stop" : "Continue";
                    else if (key2 == "DEMAND MULTIPLIER") f.Options[8] = T(2);
                    else if (key2 == "DEMAND MODEL") f.Options[41] = T(2).ToUpperInvariant();
                    else if (key2 == "MINIMUM PRESSURE") f.Options[42] = T(2);
                    else if (key2 == "REQUIRED PRESSURE") f.Options[43] = T(2);
                    else if (key2 == "PRESSURE EXPONENT") f.Options[44] = T(2);
                    else if (key == "HEADERROR") f.Options[39] = T(1);
                    else if (key == "FLOWCHANGE") f.Options[40] = T(1);
                    else if (key == "PATTERN") f.Options[7] = T(1);
                    else if (key == "QUALITY") { f.Options[11] = T(1).Equals("CHEMICAL", StringComparison.OrdinalIgnoreCase) ? "Chemical" : T(1); if (T(2).Length > 0 && !T(1).Equals("TRACE", StringComparison.OrdinalIgnoreCase)) f.Options[12] = T(2); else if (T(2).Length > 0) f.Options[14] = T(2); }
                    else if (key == "DIFFUSIVITY") f.Options[13] = T(1);
                    else if (key == "TOLERANCE") f.Options[15] = T(1);
                    else if (key2 == "EMITTER EXPONENT") f.Options[9] = T(2);
                    else if (key is "CHECKFREQ" or "MAXCHECK" or "DAMPLIMIT") f.Options[key == "CHECKFREQ" ? 36 : key == "MAXCHECK" ? 37 : 38] = T(1);
                    break;
                }
            }
        }
        // [DEMANDS] 가 있으면 [JUNCTIONS] 의 수요를 갈음한다(EPANET 의 규칙) — 범주마다 한 줄
        foreach (var (nid, dls) in demandLines)
        {
            var n = nodes[nid];
            n.Data[3] = dls[0].Base; if (dls[0].Pat.Length > 0) n.Data[4] = dls[0].Pat;
            n.Demands = dls.Select(d => d.Base + "\r" + (d.Pat.Length > 0 ? d.Pat : " ") + "\r ").ToList();
        }
        // 곡선의 종류는 쓰임새로: 탱크의 부피 곡선 = VOLUME · 펌프의 효율 곡선 = EFFICIENCY · GPV 의 설정 = HEADLOSS · 그 밖 = PUMP
        var volCurves = new HashSet<string>(f.Tanks.Select(t2 => t2.Data[8]).Where(v => v.Length > 0));
        var lossCurves = new HashSet<string>(f.Valves.Where(v => v.Data[3] == "GPV").Select(v => v.Data[4]));
        foreach (var c in f.Curves) c.Type = volCurves.Contains(c.Id) ? "VOLUME" : effCurves.Contains(c.Id) ? "EFFICIENCY" : lossCurves.Contains(c.Id) ? "HEADLOSS" : "PUMP";
        return f;
    }
}
