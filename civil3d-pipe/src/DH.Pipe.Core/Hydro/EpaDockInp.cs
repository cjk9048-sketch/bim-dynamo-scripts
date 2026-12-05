using System.Globalization;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1204 «골격화는 캐드에서 하고 그걸 도킹 팝업에서 구동하는 EPANET 으로 보내서 화면을 둘로 나눠 연동해서 설계»]
/// 도킹 창의 원본 EPANET(Epanet2w.exe)과 주고받는 INP 를 다루는 캐드 없는 부분.
///  · 보낼 때: 우리 INP 에 관의 꺾인 점([VERTICES])을 넣어 EPANET 지도에서도 관 모양이 보이게
///  · 받을 때: EPANET 이 해석(Run) 때 쓰는 임시 INP(%TEMP%\en*.tmp — Fsimul.pas: ExportDataBase(TempInputFile))를 읽어
///    우리가 보낸 것과 견줘 «EPANET 에서 고친 값»(관경 · 조도 · 부손실 · 상태 · 길이 · 표고 · 수요 · 수두)을 뽑는다
///  · 판정: 결과(EPANET 이 쓴 이진 결과 파일)를 설계 기준으로 적합 · 부적합
/// </summary>
public static class EpaDockInp
{
    public sealed record Pipe(string Id, string N1, string N2, double Length, double Dia, double Rough, double Loss, string Status);
    public sealed record Junction(string Id, double Elev, double Demand);
    /// <summary>
    /// ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …» — 넣은 펌프 · 밸브에 EPANET 속성 창에서 넣은 값] 밸브 · 펌프 하나.
    /// Props = 우리 자료(RawPipe.Props)와 같은 칸: 밸브 Type · Setting · Status(None · Open · Closed) / 펌프 Curve · Power · Speed · Pattern · Status(Open · Closed) · EffCurve · EnergyPrice · PricePattern.
    /// 밸브의 관경(mm) · 부손실은 따로(펌프는 0).
    /// </summary>
    public sealed record Special(string Id, string Kind, double Dia, double Loss, Dictionary<string, string> Props);

    /// <summary>INP 에서 읽은 것(연동에 쓰는 칸만).</summary>
    public sealed class Data
    {
        public string Units = "LPS";
        public Dictionary<string, Pipe> Pipes { get; } = new();
        public Dictionary<string, Junction> Junctions { get; } = new();
        public Dictionary<string, double> Reservoirs { get; } = new();
        public HashSet<string> Tanks { get; } = new();
        public HashSet<string> Pumps { get; } = new();
        public HashSet<string> Valves { get; } = new();
        /// <summary>절점 이름 모두(종류 무관).</summary>
        public IEnumerable<string> NodeIds => Junctions.Keys.Concat(Reservoirs.Keys).Concat(Tanks);
        /// <summary>선 이름 모두(관 · 펌프 · 밸브).</summary>
        public IEnumerable<string> LinkIds => Pipes.Keys.Concat(Pumps).Concat(Valves);
        /// <summary>
        /// 절점 자리([COORDINATES]) — 지도가 든 INP(Export › Network)에만 있다. ★[JACK 1205 결정 «모양의 주인은 캐드»] EPANET 에서 옮긴 절점을 세는 데만 쓴다
        /// (캐드에 안 넣고 되돌림 — EpaDockLink.ShapeDiff).
        /// </summary>
        public Dictionary<string, P2> Coords { get; } = new();
        /// <summary>관의 가운데 꺾인 점([VERTICES]) — 시작 절점 쪽부터.</summary>
        public Dictionary<string, List<P2>> Verts { get; } = new();
        /// <summary>밸브 · 펌프의 값([PUMPS] · [VALVES] · [STATUS] · [ENERGY]) — 이름 → 값.</summary>
        public Dictionary<string, Special> Specials { get; } = new();
        /// <summary>곡선([CURVES]) — 이름 → 점(x, y) 차례대로.</summary>
        public Dictionary<string, List<double[]>> Curves { get; } = new();
    }

    private static double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    /// <summary>INP 글을 읽는다 — JUNCTIONS · RESERVOIRS · TANKS · PIPES · PUMPS · VALVES · STATUS · ENERGY(펌프) · CURVES · DEMANDS · OPTIONS(Units). 나머지는 건너뛴다.</summary>
    public static Data Read(string text)
    {
        var d = new Data();
        var demands = new Dictionary<string, double>();
        // [STATUS] · [ENERGY] 는 [PUMPS] · [VALVES] 보다 앞에 올 수도 있다 → 모아 두었다가 끝에서
        var status = new Dictionary<string, string>();
        var energy = new List<(string Id, string What, string Val)>();
        string sec = "";
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw;
            int sc = line.IndexOf(';');
            if (sc >= 0) line = line[..sc];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[')) { sec = line.ToUpperInvariant(); continue; }
            var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            switch (sec)
            {
                case "[JUNCTIONS]":
                    d.Junctions[t[0]] = new Junction(t[0], t.Length > 1 ? D(t[1]) : 0, t.Length > 2 ? D(t[2]) : 0);
                    break;
                case "[RESERVOIRS]":
                    d.Reservoirs[t[0]] = t.Length > 1 ? D(t[1]) : 0;
                    break;
                case "[TANKS]": d.Tanks.Add(t[0]); break;
                case "[PUMPS]":
                {
                    // ID 절점1 절점2 + «HEAD 곡선 · POWER 동력 · SPEED 속도 · PATTERN 패턴»(차례 무관 — EpaNetBridge.ReadInp 와 같은 칸)
                    d.Pumps.Add(t[0]);
                    var pp = new Dictionary<string, string> { ["Curve"] = "", ["Power"] = "", ["Speed"] = "1", ["Pattern"] = "", ["Status"] = "Open" };
                    for (int k = 3; k + 1 < t.Length; k += 2)
                        switch (t[k].ToUpperInvariant())
                        {
                            case "HEAD": pp["Curve"] = t[k + 1]; break;
                            case "POWER": pp["Power"] = t[k + 1]; break;
                            case "SPEED": pp["Speed"] = t[k + 1]; break;
                            case "PATTERN": pp["Pattern"] = t[k + 1]; break;
                        }
                    d.Specials[t[0]] = new Special(t[0], "Pump", 0, 0, pp);
                    break;
                }
                case "[VALVES]":
                    // ID 절점1 절점2 관경 종류 설정 부손실
                    d.Valves.Add(t[0]);
                    d.Specials[t[0]] = new Special(t[0], "Valve", t.Length > 3 ? D(t[3]) : 0, t.Length > 6 ? D(t[6]) : 0,
                        new() { ["Type"] = t.Length > 4 ? t[4].ToUpperInvariant() : "PRV", ["Setting"] = t.Length > 5 ? t[5] : "0", ["Status"] = "None" });
                    break;
                case "[STATUS]":
                    if (t.Length >= 2) status[t[0]] = t[1];
                    break;
                case "[ENERGY]":
                    // «Pump ID Efficiency 곡선 · Price 값 · Pattern 패턴»(전체 값 줄은 안 봄)
                    if (t.Length >= 4 && t[0].Equals("PUMP", StringComparison.OrdinalIgnoreCase)) energy.Add((t[1], t[2].ToUpperInvariant(), t[3]));
                    break;
                case "[CURVES]":
                    if (t.Length >= 3) { if (!d.Curves.TryGetValue(t[0], out var cl)) d.Curves[t[0]] = cl = new(); cl.Add(new[] { D(t[1]), D(t[2]) }); }
                    break;
                case "[PIPES]":
                    if (t.Length >= 3)
                        d.Pipes[t[0]] = new Pipe(t[0], t[1], t[2], t.Length > 3 ? D(t[3]) : 0, t.Length > 4 ? D(t[4]) : 0, t.Length > 5 ? D(t[5]) : 0, t.Length > 6 ? D(t[6]) : 0,
                            t.Length > 7 ? NormStatus(t[7]) : "Open");
                    break;
                case "[DEMANDS]":
                    // 여러 수요(범주)가 있으면 [DEMANDS] 가 그 절점의 수요를 대신한다 — 기본 수요의 합(패턴은 안 봄)
                    if (t.Length >= 2) demands[t[0]] = (demands.TryGetValue(t[0], out double q) ? q : 0) + D(t[1]);
                    break;
                case "[OPTIONS]":
                    if (t.Length >= 2 && t[0].Equals("Units", StringComparison.OrdinalIgnoreCase)) d.Units = t[1].ToUpperInvariant();
                    break;
                case "[COORDINATES]":
                    if (t.Length >= 3) d.Coords[t[0]] = new P2(D(t[1]), D(t[2]));
                    break;
                case "[VERTICES]":
                    if (t.Length >= 3) { if (!d.Verts.TryGetValue(t[0], out var vl)) d.Verts[t[0]] = vl = new(); vl.Add(new P2(D(t[1]), D(t[2]))); }
                    break;
            }
        }
        foreach (var (id, q) in demands) if (d.Junctions.TryGetValue(id, out var j)) d.Junctions[id] = j with { Demand = q };
        // 정한 상태: 밸브 = Open · Closed(없으면 None) · 펌프 = Closed(없으면 Open)
        foreach (var (id, st) in status)
            if (d.Specials.TryGetValue(id, out var sp) && st.ToUpperInvariant() is "OPEN" or "CLOSED") sp.Props["Status"] = st.ToUpperInvariant() == "OPEN" ? "Open" : "Closed";
        foreach (var (id, what, val) in energy)
        {
            if (!d.Specials.TryGetValue(id, out var sp) || sp.Kind != "Pump") continue;
            if (what.StartsWith("EFFIC", StringComparison.Ordinal)) sp.Props["EffCurve"] = val;
            else if (what == "PRICE") sp.Props["EnergyPrice"] = val;
            else if (what == "PATTERN") sp.Props["PricePattern"] = val;
        }
        return d;
    }

    private static string NormStatus(string s) => s.ToUpperInvariant() switch { "CLOSED" => "Closed", "CV" => "CV", _ => "Open" };

    /// <summary>EPANET 에서 고친 값 — 보낸 것(sent)과 받은 것(back)의 다른 칸.</summary>
    public sealed class Changes
    {
        public sealed record PipeChange(string Id, double? Length, double? Dia, double? Rough, double? Loss, string? Status);
        public sealed record NodeChange(string Id, double? Elev, double? Demand);
        /// <summary>밸브 · 펌프의 바뀐 칸(Props — 바뀐 칸만 · 지운 칸은 "") · 밸브 관경 · 부손실.</summary>
        public sealed record SpecialChange(string Id, string Kind, double? Dia, double? Loss, Dictionary<string, string> Props);
        /// <summary>EPANET 에서 더하거나 고친 곡선(점 전부) · 종류는 쓰임새로(펌프 효율 = EFFICIENCY · GPV = HEADLOSS · 그 밖 PUMP).</summary>
        public sealed record CurveChange(string Id, string Type, List<double[]> Pts);
        public List<PipeChange> Pipes { get; } = new();
        public List<NodeChange> Junctions { get; } = new();
        public Dictionary<string, double> ReservoirHeads { get; } = new();
        public List<SpecialChange> Specials { get; } = new();
        public List<CurveChange> Curves { get; } = new();
        /// <summary>EPANET 에서 새로 생긴 것 · 없어진 것(캐드에는 반영하지 않는다 — 모양은 캐드에서).</summary>
        public List<string> Added { get; } = new();
        public List<string> Removed { get; } = new();
        public int Count => Pipes.Count + Junctions.Count + ReservoirHeads.Count + Specials.Count + Curves.Count;
    }

    /// <summary>
    /// 두 INP 를 견준다. 값은 «받은 것의 단위»로 돌려준다(수요는 L/s 로 바꿔 준다 — 우리 자료는 수요를 L/s 로 지닌다).
    /// tol = 같다고 볼 차이(관경 0.01 mm · 길이 0.01 m 쯤 — INP 의 자릿수 차이를 넘기 위함).
    /// </summary>
    public static Changes Diff(Data sent, Data back, double tol = 0.005)
    {
        var c = new Changes();
        bool Same(double a, double b) => Math.Abs(a - b) <= Math.Max(tol, Math.Abs(a) * 1e-6);
        // 수요는 L/s 로 견주므로 절대 허용차를 쓰면 CMD 의 작은 고침(1.2 → 1.5 ㎥/d = 0.0035 L/s)을 놓친다(검토 1204) → INP 의 자릿수(소수 6자리)만 넘기는 비율 허용차
        bool SameQ(double a, double b) => Math.Abs(a - b) <= Math.Max(1e-7, Math.Max(Math.Abs(a), Math.Abs(b)) * 1e-6);
        double qBack = HydroOptions.PerLps(back.Units), qSent = HydroOptions.PerLps(sent.Units);
        foreach (var (id, b) in back.Pipes)
        {
            if (!sent.Pipes.TryGetValue(id, out var a)) { c.Added.Add("Pipe " + id); continue; }
            double? len = Same(a.Length, b.Length) ? null : b.Length, dia = Same(a.Dia, b.Dia) ? null : b.Dia, rough = Same(a.Rough, b.Rough) ? null : b.Rough, loss = Same(a.Loss, b.Loss) ? null : b.Loss;
            string? st = a.Status == b.Status ? null : b.Status;
            if (len != null || dia != null || rough != null || loss != null || st != null) c.Pipes.Add(new(id, len, dia, rough, loss, st));
        }
        foreach (var (id, b) in back.Junctions)
        {
            if (!sent.Junctions.TryGetValue(id, out var a)) { c.Added.Add("Junction " + id); continue; }
            double? elev = Same(a.Elev, b.Elev) ? null : b.Elev;
            double qa = a.Demand / qSent, qb = b.Demand / qBack;      // L/s 로 견줌(단위를 EPANET 에서 바꿨어도)
            double? dem = SameQ(qa, qb) ? null : qb;
            if (elev != null || dem != null) c.Junctions.Add(new(id, elev, dem));
        }
        foreach (var (id, h) in back.Reservoirs)
        {
            if (!sent.Reservoirs.TryGetValue(id, out double a)) { c.Added.Add("Reservoir " + id); continue; }
            if (!Same(a, h)) c.ReservoirHeads[id] = h;
        }
        foreach (string id in back.Tanks) if (!sent.Tanks.Contains(id)) c.Added.Add("Tank " + id);
        foreach (string id in back.Pumps) if (!sent.Pumps.Contains(id)) c.Added.Add("Pump " + id);
        foreach (string id in back.Valves) if (!sent.Valves.Contains(id)) c.Added.Add("Valve " + id);
        foreach (string id in sent.Pipes.Keys) if (!back.Pipes.ContainsKey(id)) c.Removed.Add("Pipe " + id);
        foreach (string id in sent.Junctions.Keys) if (!back.Junctions.ContainsKey(id)) c.Removed.Add("Junction " + id);
        foreach (string id in sent.Reservoirs.Keys) if (!back.Reservoirs.ContainsKey(id)) c.Removed.Add("Reservoir " + id);
        // ★[JACK 1205 «모양의 주인은 캐드»] 지운 탱크 · 펌프 · 밸브도 센다(모양 차이 — 받지 않고 되돌림)
        foreach (string id in sent.Tanks) if (!back.Tanks.Contains(id)) c.Removed.Add("Tank " + id);
        foreach (string id in sent.Pumps) if (!back.Pumps.Contains(id)) c.Removed.Add("Pump " + id);
        foreach (string id in sent.Valves) if (!back.Valves.Contains(id)) c.Removed.Add("Valve " + id);
        // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] 캐드가 넣은 밸브 · 펌프에 EPANET 속성 창에서 넣은 값(Type · Setting · Status · Curve · Power · Speed …) —
        //   칸마다 견줘 바뀐 칸만(숫자는 자릿수 차이를 넘어서 · 글은 대소문자 무관). 더하거나 지운 밸브 · 펌프는 위 Added · Removed(모양 차이 — 캐드에서 · EpaDockLink.Pull 이 되돌림)
        bool SameText(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase)
            || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && Same(x, y);
        foreach (var (id, b) in back.Specials)
        {
            if (!sent.Specials.TryGetValue(id, out var a) || a.Kind != b.Kind) continue;
            var props = new Dictionary<string, string>();
            foreach (string k in a.Props.Keys.Union(b.Props.Keys))
            {
                string va = a.Props.TryGetValue(k, out var v1) ? v1 : "", vb = b.Props.TryGetValue(k, out var v2) ? v2 : "";
                if (!SameText(va, vb)) props[k] = vb.Trim();
            }
            double? dia = b.Kind == "Valve" && !Same(a.Dia, b.Dia) ? b.Dia : null, loss = b.Kind == "Valve" && !Same(a.Loss, b.Loss) ? b.Loss : null;
            if (props.Count > 0 || dia != null || loss != null) c.Specials.Add(new(id, b.Kind, dia, loss, props));
        }
        // 곡선: 더하거나 점을 고친 것만(지운 것은 안 셈 — 해석 때 쓰는 INP 에 안 쓰인 곡선이 빠지더라도 우리 자료를 잃지 않게)
        foreach (var (id, pts) in back.Curves)
        {
            if (sent.Curves.TryGetValue(id, out var ap) && ap.Count == pts.Count && ap.Zip(pts).All(z => Same(z.First[0], z.Second[0]) && Same(z.First[1], z.Second[1]))) continue;
            string type = back.Specials.Values.Any(s => s.Kind == "Pump" && s.Props.TryGetValue("EffCurve", out var ec) && ec == id) ? "EFFICIENCY"
                : back.Specials.Values.Any(s => s.Kind == "Valve" && s.Props.TryGetValue("Type", out var vt) && vt.Equals("GPV", StringComparison.OrdinalIgnoreCase)
                    && s.Props.TryGetValue("Setting", out var vs) && vs == id) ? "HEADLOSS" : "PUMP";
            c.Curves.Add(new(id, type, pts));
        }
        return c;
    }

    /// <summary>INP 에 [VERTICES](관의 가운데 꺾인 점)를 넣는다 — [END] 앞. 이미 [VERTICES] 가 있으면 그대로 둔다.</summary>
    public static string WithVertices(string inp, IEnumerable<(string Id, IReadOnlyList<P2> Pts)> links)
    {
        if (inp.Contains("[VERTICES]", StringComparison.OrdinalIgnoreCase)) return inp;
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        foreach (var (id, pts) in links)
            for (int k = 1; k + 1 < pts.Count; k++) sb.Append(id).Append('\t').Append(F(pts[k].X)).Append('\t').Append(F(pts[k].Y)).Append('\n');
        if (sb.Length == 0) return inp;
        string block = "[VERTICES]\n" + sb + "\n";
        string nl = inp.Contains("\r\n") ? "\r\n" : "\n";
        if (nl != "\n") block = block.Replace("\n", nl);
        int end = inp.LastIndexOf("[END]", StringComparison.OrdinalIgnoreCase);
        return end >= 0 ? inp[..end] + block + inp[end..] : inp + nl + block;
    }

    // ───────────────────────────────────────── 보낸 관망의 표식
    /// <summary>[TITLE] 의 메모 줄에 넣는 표식 머리. EPANET 은 [TITLE] 첫 줄 = 제목 · 나머지 = 메모로 읽고 해석 때 둘 다 그대로 다시 쓴다(Uimport · Uexport).</summary>
    public const string TokenHead = "DHDOCK ";

    /// <summary>
    /// ★[검토 1204 높음] 받은 해석이 «우리가 보낸 관망»인지 가리려고 [TITLE] 두 번째 줄에 표식을 넣는다 — 사용자가 따로 띄운 EPANET · 도킹 EPANET 에서 연 다른 파일의 해석을 받지 않게.
    /// (첫 줄에 넣지 않는 까닭: 사용자가 EPANET 에서 제목을 고칠 수 있다)
    /// </summary>
    public static string WithToken(string inp, string token)
    {
        string nl = inp.Contains("\r\n") ? "\r\n" : "\n";
        int t = inp.IndexOf("[TITLE]", StringComparison.OrdinalIgnoreCase);
        if (t < 0) return "[TITLE]" + nl + "DH Pipe" + nl + TokenHead + token + nl + nl + inp;
        int l1 = inp.IndexOf('\n', t);                              // [TITLE] 줄 끝
        if (l1 < 0) return inp + nl + "DH Pipe" + nl + TokenHead + token + nl;
        int l2 = inp.IndexOf('\n', l1 + 1);                         // 제목 줄 끝
        string title = l2 < 0 ? inp[(l1 + 1)..] : inp[(l1 + 1)..l2];
        if (title.Trim().Length == 0 || title.TrimStart().StartsWith('[')) return inp[..(l1 + 1)] + "DH Pipe" + nl + TokenHead + token + nl + inp[(l1 + 1)..];
        return l2 < 0 ? inp + nl + TokenHead + token + nl : inp[..(l2 + 1)] + TokenHead + token + nl + inp[(l2 + 1)..];
    }

    /// <summary>INP 의 [TITLE] 안에서 표식을 찾는다 — 없으면 "".</summary>
    public static string TokenOf(string inp)
    {
        bool inTitle = false;
        foreach (string raw in inp.Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('[')) { if (inTitle) break; inTitle = line.Equals("[TITLE]", StringComparison.OrdinalIgnoreCase); continue; }
            if (inTitle && line.StartsWith(TokenHead, StringComparison.Ordinal)) return line[TokenHead.Length..].Trim();
        }
        return "";
    }

    /// <summary>
    /// ★[검토 1204] 시간 모의(안별 검토 등 보고 시각이 여럿)면 첫 시각만 보면 뒤 시각의 부적합을 놓친다 → 시각마다 보고 «가장 나쁜 값»을 모은 결과를 만든다.
    /// 절점 = 가장 낮은 압력(최대 압력을 넘는 시각이 있고 최저는 기준 안이면 그 최대) · 관 = 유속이 가장 큰 시각의 유량 · 유속 · 손실. 돌려줌 = (모은 결과, 시각 수).
    /// </summary>
    public static (HydroResult Res, int Periods) Worst(Data net, HydroResult res, HydroCriteria cr)
    {
        if (res.Out == null || res.Out.Periods <= 1) return (res, res.Out?.Periods ?? 1);
        var minP = new Dictionary<string, HydroResult.NodeOut>(); var maxP = new Dictionary<string, HydroResult.NodeOut>();
        var maxV = new Dictionary<string, HydroResult.PipeOut>();
        for (int k = 0; k < res.Out.Periods; k++)
        {
            res.Show(k);
            foreach (var (id, o) in res.Nodes)
            {
                if (!minP.TryGetValue(id, out var a) || o.Pressure < a.Pressure) minP[id] = o;
                if (!maxP.TryGetValue(id, out var b) || o.Pressure > b.Pressure) maxP[id] = o;
            }
            foreach (var (id, o) in res.Pipes) if (!maxV.TryGetValue(id, out var v) || Math.Abs(o.Velocity) > Math.Abs(v.Velocity)) maxV[id] = o;
        }
        var w = new HydroResult { Out = res.Out, Ok = res.Ok, Error = res.Error, Report = res.Report };
        foreach (var (id, lo) in minP)
        {
            var hi = maxP[id];
            w.Nodes[id] = lo.Pressure >= cr.MinPressure - 1e-9 && hi.Pressure > cr.MaxPressure + 1e-9 ? hi : lo;
        }
        foreach (var (id, o) in maxV) w.Pipes[id] = o;
        foreach (var (id, l) in res.Lengths) w.Lengths[id] = l;
        res.Show(0);
        return (w, res.Out.Periods);
    }

    /// <summary>판정 — HydroCriteria.Judge 와 같은 규칙을 INP 에서 읽은 관망으로(절점 = Junction 만 · 관 = PIPES 만).</summary>
    public static List<HydroCriteria.Verdict> Judge(Data net, HydroResult res, HydroCriteria cr)
    {
        var list = new List<HydroCriteria.Verdict>();
        foreach (string id in net.Junctions.Keys)
        {
            if (!res.Nodes.TryGetValue(id, out var o)) { list.Add(new(id, false, false, "결과 없음")); continue; }
            string why = o.Pressure < cr.MinPressure - 1e-9 ? $"압력 {o.Pressure:0.0} m < 최소 {cr.MinPressure:0.#}" : o.Pressure > cr.MaxPressure + 1e-9 ? $"압력 {o.Pressure:0.0} m > 최대 {cr.MaxPressure:0.#}" : "";
            list.Add(new(id, false, why.Length == 0, why));
        }
        foreach (var p in net.Pipes.Values)
        {
            if (!res.Pipes.TryGetValue(p.Id, out var o)) { list.Add(new(p.Id, true, false, "결과 없음")); continue; }
            double v = Math.Abs(o.Velocity), grad = p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0;
            string why = v > cr.MaxVelocity + 1e-9 ? $"유속 {v:0.00} m/s > 최대 {cr.MaxVelocity:0.##}"
                : cr.MinVelocity > 0 && v < cr.MinVelocity - 1e-9 ? $"유속 {v:0.00} m/s < 최소 {cr.MinVelocity:0.##}"
                : cr.MaxGradient > 0 && grad > cr.MaxGradient + 1e-9 ? $"동수경사 {grad:0.0} m/km > 허용 {cr.MaxGradient:0.#}" : "";
            list.Add(new(p.Id, true, why.Length == 0, why));
        }
        return list;
    }

    /// <summary>EPANET 이 쓴 이진 결과 파일 → 결과(보고 시각 period). 관 길이는 INP 에서(단위 손실 → 관 전체 손실 수두).</summary>
    public static HydroResult Result(Data net, string outPath, int period = 0)
    {
        var res = new HydroResult { Out = EpaOutFile.Read(outPath) };
        foreach (var p in net.Pipes.Values) res.Lengths[p.Id] = p.Length;
        if (res.Out.Periods == 0) { res.Error = "결과가 비어 있음(보고 시각 0개)"; return res; }
        res.Show(period);
        res.Ok = true;
        return res;
    }
}
