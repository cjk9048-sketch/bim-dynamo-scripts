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
        foreach (var n in net.Nodes)
        {
            var ed = edits?.Node(n.Id);
            var e = new EpaNetFile.Node { Id = n.Id, X = n.X, Y = n.Y };
            e.Data[0] = ed?.Description ?? ""; e.Data[1] = ed?.Tag ?? "";
            if (n.Kind == HydroNodeKind.Reservoir && n.Tank)
            {
                string P(string k, string d) => n.Props.TryGetValue(k, out var v) && (v ?? "").Trim().Length > 0 ? v.Trim() : d;
                e.Data[2] = P("Elev", "0"); e.Data[3] = P("InitLevel", "10"); e.Data[4] = P("MinLevel", "0"); e.Data[5] = P("MaxLevel", "20"); e.Data[6] = P("Diameter", "50");
                e.Data[7] = P("MinVol", ""); e.Data[8] = P("VolCurve", ""); e.Data[9] = P("MixModel", "Mixed"); e.Data[10] = P("MixFraction", ""); e.Data[15] = "CONCEN"; e.Data[16] = P("Overflow", "No");
                f.Tanks.Add(e);
            }
            else if (n.Kind == HydroNodeKind.Reservoir) { e.Data[2] = F(n.Head); e.Data[7] = "CONCEN"; f.Reservoirs.Add(e); }
            else
            {
                string d = F(n.Demand * qf);
                e.Data[2] = F(n.Elev); e.Data[3] = d; e.Data[5] = "1"; e.Data[10] = "CONCEN";
                if (n.Props.TryGetValue("Emitter", out var em)) e.Data[6] = em;
                e.Demands.Add(d + "\r \r ");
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
                l.Data[2] = p.Prop("Curve"); l.Data[3] = p.Prop("Power"); l.Data[4] = p.Prop("Speed").Length > 0 ? p.Prop("Speed") : "1"; l.Data[6] = p.Prop("Status") == "Closed" ? "Closed" : "Open";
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
                l.Data[2] = F(p.Length); l.Data[3] = F(p.DiaMm); l.Data[4] = F(o.RoughAll > 0 ? o.RoughAll : p.Rough); l.Data[5] = F(Math.Max(0, p.Loss));
                l.Data[6] = p.Status is "Closed" or "CV" ? p.Status : "Open";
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
        double lenK = us ? 0.3048 : 1, diaK = us ? 25.4 : 1, presK = us ? 0.70325 : 1;       // ft → m · in → mm · psi → m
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

        var at = new Dictionary<string, P2>();
        var used = new HashSet<string>();
        foreach (var n in f.Junctions.Concat(f.Reservoirs).Concat(f.Tanks)) at[n.Id] = new P2(n.X, n.Y);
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
            }
            im.Pipes.Add(rp);
            im.PipeVals.Add((loss, status, l.Data[0], l.Data[1]));
        }
        foreach (var l in f.Pipes) AddLink(l, "");
        foreach (var l in f.Pumps) AddLink(l, "Pump");
        foreach (var l in f.Valves) AddLink(l, "Valve");
        foreach (var n in f.Junctions)
        {
            var p = at[n.Id];
            im.Junctions.Add((p, N(n.Data[2]) * lenK, N(n.Data[3]) * qk, n.Data[0], n.Data[1], n.Id));
            if (!used.Contains(n.Id)) im.Loose.Add(p);
        }
        foreach (var n in f.Reservoirs)
        {
            im.Sources.Add(new RawSource { At = at[n.Id], Head = N(n.Data[2]) * lenK, Label = n.Id });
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
            src.Head = src.Level;
            im.Sources.Add(src);
            if (!used.Contains(n.Id)) im.Loose.Add(at[n.Id]);
        }
        foreach (var c in f.Curves)
        {
            var hc = new HydroCurve { Id = c.Id, Description = c.Comment, Type = c.Type.Trim().Length > 0 ? c.Type.Trim().ToUpperInvariant() : "PUMP" };
            bool pump = hc.Type == "PUMP";
            for (int i = 0; i < Math.Min(c.X.Count, c.Y.Count); i++)
                hc.Pts.Add(new[] { N(c.X[i]) * (pump ? qk * HydroOptions.PerLps(o.FlowUnits) : 1), N(c.Y[i]) * (pump ? lenK : 1) });
            im.Curves.Add(hc);
        }
        if (f.Patterns.Count > 0) im.Notes.Add($"패턴 {f.Patterns.Count}개는 안 읽음(시간 모의는 3단계에서)");
        if (f.SimpleControls.Count + f.Rules.Count > 0) im.Notes.Add("제어(Controls · Rules)는 안 읽음(3단계에서)");
        return im;
    }

    // ───────────────────────────────────────────────────────── INP 글 읽기
    /// <summary>EPANET 입력 글(.inp) → 같은 그릇(EpaNetFile). 읽는 묶음: TITLE · JUNCTIONS · RESERVOIRS · TANKS · PIPES · PUMPS · VALVES · STATUS · CURVES · PATTERNS · OPTIONS · COORDINATES · VERTICES · TAGS.</summary>
    public static EpaNetFile ReadInp(string text)
    {
        var f = new EpaNetFile();
        f.Options[0] = "GPM";                                   // EPANET 의 처음 값(Units 줄이 없으면)
        var nodes = new Dictionary<string, EpaNetFile.Node>();
        var links = new Dictionary<string, EpaNetFile.Link>();
        var curves = new Dictionary<string, EpaNetFile.Curve>();
        var pats = new Dictionary<string, EpaNetFile.Pattern>();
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
            switch (sec)
            {
                case "TITLE": if (f.Title.Length == 0) f.Title = line; else f.Notes.Add(line); break;
                case "JUNCTIONS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    n.Data[2] = T(1); n.Data[3] = T(2).Length > 0 ? T(2) : "0"; n.Data[4] = T(3); n.Data[5] = "1"; n.Data[10] = "CONCEN";
                    n.Demands.Add(n.Data[3] + "\r" + (T(3).Length > 0 ? T(3) : " ") + "\r ");
                    nodes[n.Id] = n; f.Junctions.Add(n);
                    break;
                }
                case "RESERVOIRS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    n.Data[2] = T(1); n.Data[3] = T(2); n.Data[7] = "CONCEN";
                    nodes[n.Id] = n; f.Reservoirs.Add(n);
                    break;
                }
                case "TANKS":
                {
                    var n = new EpaNetFile.Node { Id = T(0) };
                    for (int k = 1; k <= 7; k++) n.Data[k + 1] = T(k);
                    n.Data[9] = "Mixed"; n.Data[15] = "CONCEN"; n.Data[16] = "No";
                    nodes[n.Id] = n; f.Tanks.Add(n);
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
                    break;
                }
            }
        }
        // 펌프 곡선으로 쓰인 곡선은 PUMP
        foreach (var c in f.Curves) c.Type = "PUMP";
        return f;
    }
}
