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
        /// 절점 자리([COORDINATES]) — 지도가 든 INP(Export › Network)에만 있다.
        /// ★[JACK 1206 «epanet연동하기 모드면 양방향 링크되어야해»] EPANET 에서 옮긴 절점 · 더한 절점의 자리 — 캐드에 넣는다(EpaDockLink.PullShape).
        /// </summary>
        public Dictionary<string, P2> Coords { get; } = new();
        /// <summary>★[JACK 1206] 선(관 · 펌프 · 밸브)의 양 끝 절점 — 끝 절점을 바꾼 선 · 더한 펌프 · 밸브 · 이름 바꾸기를 가리는 데.</summary>
        public Dictionary<string, (string N1, string N2)> Ends { get; } = new();
        /// <summary>★[JACK 1206] 탱크의 값([TANKS]) — 우리 자료(RawSource.Props)와 같은 칸: Elev · InitLevel · MinLevel · MaxLevel · Diameter · MinVol · VolCurve · Overflow.</summary>
        public Dictionary<string, Dictionary<string, string>> TankProps { get; } = new();
        /// <summary>관의 가운데 꺾인 점([VERTICES]) — 시작 절점 쪽부터.</summary>
        public Dictionary<string, List<P2>> Verts { get; } = new();
        /// <summary>밸브 · 펌프의 값([PUMPS] · [VALVES] · [STATUS] · [ENERGY]) — 이름 → 값.</summary>
        public Dictionary<string, Special> Specials { get; } = new();
        /// <summary>곡선([CURVES]) — 이름 → 점(x, y) 차례대로.</summary>
        public Dictionary<string, List<double[]>> Curves { get; } = new();
        /// <summary>
        /// ★[검토 1206 조건 2] 나머지 칸(관 · 절점 · 곡선 밖) — 칸 열쇠 → 값(숫자는 한 꼴 · 빈칸은 하나로). 열쇠:
        /// «OPTIONS|이름» · «TIMES|이름» · «REACTIONS|이름»(관 · 탱크 줄 = «REACTIONS|BULK|관» · «…|WALL|관» · «…|TANK|탱크») · «ENERGY|이름»(전체 값 줄만) ·
        /// «PATTERNS|패턴» · «CONTROLS» · «RULES» · «LABELS»(줄은 줄바꿈으로) · «QUALITY|절점» · «SOURCES|절점» · «EMITTERS|절점» · «MIXING|탱크» · «PATTERN|절점»(절점 · 배수지의 패턴 열).
        /// 받기(TakeExtras)가 보낸 것과 견줘 EPANET 에서 고친 칸만 캐드 관 자료에 넣는다 — 다시 보내기가 캐드 값으로 덮지 않게.
        /// </summary>
        public Dictionary<string, string> Extras { get; } = new();
        /// <summary>★[검토 1206 M3] 수요 범주([DEMANDS])가 둘 이상인 절점 — 기본 수요의 합만 받는다(범주 · 범주별 패턴은 캐드에 없음 → 따로 알림).</summary>
        public HashSet<string> MultiDemand { get; } = new();
    }

    private static double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    /// <summary>INP 글을 읽는다 — JUNCTIONS · RESERVOIRS · TANKS · PIPES · PUMPS · VALVES · STATUS · ENERGY(펌프) · CURVES · DEMANDS · OPTIONS(Units). 나머지는 건너뛴다.</summary>
    public static Data Read(string text)
    {
        var d = new Data();
        var demands = new Dictionary<string, double>();
        var dcat = new Dictionary<string, List<string>>();
        // [STATUS] · [ENERGY] 는 [PUMPS] · [VALVES] 보다 앞에 올 수도 있다 → 모아 두었다가 끝에서
        var status = new Dictionary<string, string>();
        var energy = new List<(string Id, string What, string Val)>();
        // ★[검토 1206 조건 2] 여러 줄 칸(제어 · 규칙 · 글 · 패턴)은 모았다가 끝에서 한 값으로
        var ctl = new List<string>(); var rul = new List<string>(); var lab = new List<string>();
        var pats = new Dictionary<string, List<string>>();
        string sec = "";
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw;
            int sc = line.IndexOf(';');
            string note = "";
            if (sc >= 0) { note = line[(sc + 1)..].Trim(); line = line[..sc]; }
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[')) { sec = line.ToUpperInvariant(); continue; }
            var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            // ★[검토 1206 M3] 줄 끝 설명(«;설명» — EPANET 속성 창의 Description) — 캐드 관 자료에 칸이 없어 못 받음(받은 알림에 «못 받음»으로)
            if (note.Length > 0 && sec is "[JUNCTIONS]" or "[RESERVOIRS]" or "[TANKS]" or "[PIPES]" or "[PUMPS]" or "[VALVES]")
                d.Extras["DESC|" + (sec is "[PIPES]" or "[PUMPS]" or "[VALVES]" ? "L|" : "N|") + t[0]] = note;
            switch (sec)
            {
                case "[JUNCTIONS]":
                    d.Junctions[t[0]] = new Junction(t[0], t.Length > 1 ? D(t[1]) : 0, t.Length > 2 ? D(t[2]) : 0);
                    if (t.Length > 3) d.Extras["PATTERN|" + t[0]] = t[3];
                    break;
                case "[RESERVOIRS]":
                    d.Reservoirs[t[0]] = t.Length > 1 ? D(t[1]) : 0;
                    if (t.Length > 2) d.Extras["PATTERN|" + t[0]] = t[2];
                    break;
                case "[TANKS]":
                {
                    // ID 바닥 표고 처음 수위 최저 최고 지름 최소 부피 부피 곡선(* = 없음) 넘침
                    d.Tanks.Add(t[0]);
                    var tp = new Dictionary<string, string>();
                    string[] keys = { "Elev", "InitLevel", "MinLevel", "MaxLevel", "Diameter", "MinVol" };
                    for (int k = 0; k < keys.Length && k + 1 < t.Length; k++) tp[keys[k]] = t[k + 1];
                    if (t.Length > 7 && t[7] != "*") tp["VolCurve"] = t[7];
                    tp["Overflow"] = t.Length > 8 && t[8].Equals("YES", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No";
                    d.TankProps[t[0]] = tp;
                    break;
                }
                case "[PUMPS]":
                {
                    // ID 절점1 절점2 + «HEAD 곡선 · POWER 동력 · SPEED 속도 · PATTERN 패턴»(차례 무관 — EpaNetBridge.ReadInp 와 같은 칸)
                    d.Pumps.Add(t[0]);
                    if (t.Length >= 3) d.Ends[t[0]] = (t[1], t[2]);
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
                    if (t.Length >= 3) d.Ends[t[0]] = (t[1], t[2]);
                    d.Specials[t[0]] = new Special(t[0], "Valve", t.Length > 3 ? D(t[3]) : 0, t.Length > 6 ? D(t[6]) : 0,
                        new() { ["Type"] = t.Length > 4 ? t[4].ToUpperInvariant() : "PRV", ["Setting"] = t.Length > 5 ? t[5] : "0", ["Status"] = "None" });
                    break;
                case "[STATUS]":
                    if (t.Length >= 2) status[t[0]] = t[1];
                    break;
                case "[ENERGY]":
                    // «Pump ID Efficiency 곡선 · Price 값 · Pattern 패턴»(전체 값 줄은 안 봄)
                    if (t.Length >= 4 && t[0].Equals("PUMP", StringComparison.OrdinalIgnoreCase)) energy.Add((t[1], t[2].ToUpperInvariant(), t[3]));
                    else if (t.Length >= 2) { var (k, v) = KeyVal(t); d.Extras["ENERGY|" + k] = v; }
                    break;
                case "[CURVES]":
                    if (t.Length >= 3) { if (!d.Curves.TryGetValue(t[0], out var cl)) d.Curves[t[0]] = cl = new(); cl.Add(new[] { D(t[1]), D(t[2]) }); }
                    break;
                case "[PIPES]":
                    if (t.Length >= 3) d.Ends[t[0]] = (t[1], t[2]);
                    if (t.Length >= 3)
                        d.Pipes[t[0]] = new Pipe(t[0], t[1], t[2], t.Length > 3 ? D(t[3]) : 0, t.Length > 4 ? D(t[4]) : 0, t.Length > 5 ? D(t[5]) : 0, t.Length > 6 ? D(t[6]) : 0,
                            t.Length > 7 ? NormStatus(t[7]) : "Open");
                    break;
                case "[DEMANDS]":
                    // 여러 수요(범주)가 있으면 [DEMANDS] 가 그 절점의 수요를 대신한다 — 기본 수요의 합(패턴은 안 봄)
                    if (t.Length >= 2)
                    {
                        demands[t[0]] = (demands.TryGetValue(t[0], out double q) ? q : 0) + D(t[1]);
                        if (!dcat.TryGetValue(t[0], out var dl)) dcat[t[0]] = dl = new();
                        dl.Add(Nz(t[1]) + (t.Length > 2 ? " " + t[2] : "") + (note.Length > 0 ? " ;" + note : ""));
                    }
                    break;
                case "[TAGS]":
                    // ★[검토 1206 M3] 꼬리표 — 캐드 관 자료에 칸이 없어 못 받음(알림)
                    if (t.Length >= 3) d.Extras["TAGS|" + (t[0].Equals("LINK", StringComparison.OrdinalIgnoreCase) ? "L|" : "N|") + t[1]] = string.Join(" ", t.Skip(2));
                    break;
                case "[OPTIONS]":
                    if (t.Length >= 2 && t[0].Equals("Units", StringComparison.OrdinalIgnoreCase)) d.Units = t[1].ToUpperInvariant();
                    if (t.Length >= 2) { var (k, v) = KeyVal(t); d.Extras["OPTIONS|" + k] = v; }
                    break;
                case "[TIMES]":
                    if (t.Length >= 2) { var (k, v) = KeyVal(t); d.Extras["TIMES|" + k] = v; }
                    break;
                case "[REACTIONS]":
                    if (t.Length >= 3 && t[0].ToUpperInvariant() is "BULK" or "WALL" or "TANK") d.Extras["REACTIONS|" + t[0].ToUpperInvariant() + "|" + t[1]] = Nz(t[2]);
                    else if (t.Length >= 2) { var (k, v) = KeyVal(t); d.Extras["REACTIONS|" + k] = v; }
                    break;
                case "[PATTERNS]":
                    if (t.Length >= 2) { if (!pats.TryGetValue(t[0], out var pl)) pats[t[0]] = pl = new(); pl.AddRange(t.Skip(1).Select(Nz)); }
                    break;
                case "[CONTROLS]": ctl.Add(string.Join(" ", t)); break;
                case "[RULES]": rul.Add(string.Join(" ", t)); break;
                case "[LABELS]": lab.Add(string.Join(" ", t.Select((x, i) => i < 2 ? Nz(x) : x))); break;
                case "[QUALITY]":
                    if (t.Length >= 2) d.Extras["QUALITY|" + t[0]] = Nz(t[1]);
                    break;
                case "[EMITTERS]":
                    if (t.Length >= 2) d.Extras["EMITTERS|" + t[0]] = Nz(t[1]);
                    break;
                case "[SOURCES]":
                    if (t.Length >= 3) d.Extras["SOURCES|" + t[0]] = t[1].ToUpperInvariant() + " " + Nz(t[2]) + (t.Length > 3 ? " " + t[3] : "");
                    break;
                case "[MIXING]":
                    if (t.Length >= 2) d.Extras["MIXING|" + t[0]] = t[1].ToUpperInvariant() + (t.Length > 2 ? " " + Nz(t[2]) : "");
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
        // ★[검토 1206 M3] 범주가 둘 이상 = 합만 받음 · 범주 · 범주별 패턴은 «못 받음»(열쇠 «DEMANDS|절점» — 받을 곳이 없음)
        foreach (var (id, dl) in dcat) if (dl.Count >= 2) { d.Extras["DEMANDS|" + id] = string.Join("\n", dl); d.MultiDemand.Add(id); }
        if (ctl.Count > 0) d.Extras["CONTROLS"] = string.Join("\n", ctl);
        if (rul.Count > 0) d.Extras["RULES"] = string.Join("\n", rul);
        if (lab.Count > 0) d.Extras["LABELS"] = string.Join("\n", lab);
        foreach (var (id, m) in pats) d.Extras["PATTERNS|" + id] = string.Join(" ", m);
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
        /// <summary>EPANET 에서 새로 생긴 것 · 없어진 것(값 견주기는 안 함 — 모양 · 더하고 지운 것은 EpaDockLink.PullShape 가 캐드에 넣음).</summary>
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
        // 지운 탱크 · 펌프 · 밸브도 센다
        foreach (string id in sent.Tanks) if (!back.Tanks.Contains(id)) c.Removed.Add("Tank " + id);
        foreach (string id in sent.Pumps) if (!back.Pumps.Contains(id)) c.Removed.Add("Pump " + id);
        foreach (string id in sent.Valves) if (!back.Valves.Contains(id)) c.Removed.Add("Valve " + id);
        // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] 캐드가 넣은 밸브 · 펌프에 EPANET 속성 창에서 넣은 값(Type · Setting · Status · Curve · Power · Speed …) —
        //   칸마다 견줘 바뀐 칸만(숫자는 자릿수 차이를 넘어서 · 글은 대소문자 무관). 더하거나 지운 밸브 · 펌프는 위 Added · Removed(캐드에 넣는 것은 EpaDockLink.PullShape)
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

    // ───────────────────────────────────────── 이름 바꾸기(EPANET 속성 창의 ID)
    /// <summary>
    /// ★[JACK 1206 «EPANET의 원래기능은 다되어야해»] EPANET 에서 이름(ID)만 바꾼 것을 찾는다 — 지우고 더한 것으로 보면 그 관 · 절점의 넣은 값 · OD 를 잃는다.
    ///  · 절점: 보낸 것에서 없어진 절점과 새로 생긴 절점이 종류가 같고 자리가 같으면(tol 안) 같은 절점
    ///  · 선(관 · 펌프 · 밸브): 없어진 선과 새 선이 종류가 같고 양 끝 절점(바뀐 절점 이름을 옛 이름으로 돌려 봄)이 같고(방향 무관) 꺾인 점이 같으면 같은 선
    /// 돌려줌 = 새 이름 → 옛 이름(절점 · 선). 자리가 없는 INP(해석 때 쓰는 INP)는 절점을 못 가려 선만 끝 절점 이름으로 본다.
    /// </summary>
    public static (Dictionary<string, string> Nodes, Dictionary<string, string> Links) Renames(Data cad, Data back, double tol)
    {
        var nodes = new Dictionary<string, string>();
        var links = new Dictionary<string, string>();
        static string KindN(Data d, string id) => d.Junctions.ContainsKey(id) ? "J" : d.Reservoirs.ContainsKey(id) ? "R" : d.Tanks.Contains(id) ? "T" : "";
        static string KindL(Data d, string id) => d.Pipes.ContainsKey(id) ? "P" : d.Pumps.Contains(id) ? "U" : d.Valves.Contains(id) ? "V" : "";
        static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        var cadNodes = new HashSet<string>(cad.NodeIds);
        var backNodes = new HashSet<string>(back.NodeIds);
        var goneN = cad.NodeIds.Where(i => !backNodes.Contains(i)).ToList();
        foreach (string id in back.NodeIds.Where(i => !cadNodes.Contains(i)).ToList())
        {
            if (!back.Coords.TryGetValue(id, out var q)) continue;
            string k = KindN(back, id);
            string? best = null; double bd = tol;
            foreach (string o in goneN)
            {
                if (KindN(cad, o) != k || !cad.Coords.TryGetValue(o, out var oq)) continue;
                double d = Dist(q, oq);
                if (d <= bd) { bd = d; best = o; }
            }
            if (best != null) { nodes[id] = best; goneN.Remove(best); }
        }
        // ★[검토 1206 보통 2 · R2] 같은 받기에서 절점을 지우고 그 이름을 다른 절점에 다시 씀 — 이름은 그대로인데 보낸 자리에서 멀리 갔고(tol 밖) 새 자리가
        //   없어진 절점(같은 종류)의 자리 · 옛 자리엔 받은 절점이 없음 → 없어진 절점의 이름을 바꾼 것(같은 이름의 옛 절점은 지움). 전: «멀리 옮긴 절점»으로 보아 엉뚱한 선을 옮겼다
        if (goneN.Count > 0)
            foreach (string id in back.NodeIds.Where(cadNodes.Contains).ToList())
            {
                if (goneN.Count == 0) break;
                if (!back.Coords.TryGetValue(id, out var q) || !cad.Coords.TryGetValue(id, out var was) || Dist(q, was) <= tol) continue;
                string k = KindN(back, id);
                string? best = null; double bd = tol;
                foreach (string o in goneN)
                {
                    if (KindN(cad, o) != k || !cad.Coords.TryGetValue(o, out var oq)) continue;
                    double d = Dist(q, oq);
                    if (d <= bd) { bd = d; best = o; }
                }
                if (best == null || back.Coords.Values.Any(x => Dist(x, was) <= tol)) continue;
                nodes[id] = best; goneN.Remove(best);
            }
        string Old(string n) => nodes.TryGetValue(n, out var o) ? o : n;
        bool SameVerts(List<P2> a, List<P2> b) => a.Count == b.Count && a.Zip(b).All(z => Dist(z.First, z.Second) <= Math.Max(tol, 0.0011));
        var cadLinks = new HashSet<string>(cad.LinkIds);
        var backLinks = new HashSet<string>(back.LinkIds);
        var goneL = cad.LinkIds.Where(i => !backLinks.Contains(i)).ToList();
        foreach (string id in back.LinkIds.Where(i => !cadLinks.Contains(i)).ToList())
        {
            if (!back.Ends.TryGetValue(id, out var be)) continue;
            string a = Old(be.N1), b = Old(be.N2), k = KindL(back, id);
            var bv = back.Verts.TryGetValue(id, out var v1) ? v1 : new List<P2>();
            string? best = null;
            foreach (string o in goneL)
            {
                if (KindL(cad, o) != k || !cad.Ends.TryGetValue(o, out var ce)) continue;
                var cv = cad.Verts.TryGetValue(o, out var v2) ? v2 : new List<P2>();
                if (ce.N1 == a && ce.N2 == b && SameVerts(bv, cv) || ce.N1 == b && ce.N2 == a && SameVerts(bv, Enumerable.Reverse(cv).ToList())) { best = o; break; }
            }
            if (best != null) { links[id] = best; goneL.Remove(best); }
        }
        // ★[검토 1206 보통 2 · R1] 같은 받기에서 선을 지우고 그 이름을 다른 선에 다시 씀 — 이름은 그대로인데 양 끝이 모두 바뀌었고 그 양 끝 · 꺾인 점이
        //   없어진 선(같은 종류)과 같음 → 없어진 선의 이름을 바꾼 것(같은 이름의 옛 선은 지움). 전: 양 끝을 바꾼 선으로 보아 그 선을 없어진 선 자리로 옮겼다
        if (goneL.Count > 0)
            foreach (string id in back.LinkIds.Where(cadLinks.Contains).ToList())
            {
                if (goneL.Count == 0) break;
                if (!back.Ends.TryGetValue(id, out var be) || !cad.Ends.TryGetValue(id, out var ce0)) continue;
                string a = Old(be.N1), b = Old(be.N2), k = KindL(back, id);
                if (a == ce0.N1 || a == ce0.N2 || b == ce0.N1 || b == ce0.N2 || KindL(cad, id) != k) continue;      // 한 끝이라도 그대로 = 끝 절점을 바꾼 선(그대로)
                var bv = back.Verts.TryGetValue(id, out var v1) ? v1 : new List<P2>();
                string? best = null;
                foreach (string o in goneL)
                {
                    if (KindL(cad, o) != k || !cad.Ends.TryGetValue(o, out var ce)) continue;
                    var cv = cad.Verts.TryGetValue(o, out var v2) ? v2 : new List<P2>();
                    if (ce.N1 == a && ce.N2 == b && SameVerts(bv, cv) || ce.N1 == b && ce.N2 == a && SameVerts(bv, Enumerable.Reverse(cv).ToList())) { best = o; break; }
                }
                if (best != null) { links[id] = best; goneL.Remove(best); }
            }
        return (nodes, links);
    }

    /// <summary>받은 관망의 이름을 옛 이름으로 돌린 사본(nodes · links = 새 이름 → 옛 이름) — 견주기 · 받기는 보낸 이름으로 하고 이름 짝만 따로 바꾸려고.</summary>
    public static Data Renamed(Data d, IReadOnlyDictionary<string, string> nodes, IReadOnlyDictionary<string, string> links)
    {
        string N(string id) => nodes.TryGetValue(id, out var o) ? o : id;
        string L(string id) => links.TryGetValue(id, out var o) ? o : id;
        var r = new Data { Units = d.Units };
        foreach (var (id, p) in d.Pipes) r.Pipes[L(id)] = p with { Id = L(id), N1 = N(p.N1), N2 = N(p.N2) };
        foreach (var (id, j) in d.Junctions) r.Junctions[N(id)] = j with { Id = N(id) };
        foreach (var (id, h) in d.Reservoirs) r.Reservoirs[N(id)] = h;
        foreach (string id in d.Tanks) r.Tanks.Add(N(id));
        foreach (string id in d.Pumps) r.Pumps.Add(L(id));
        foreach (string id in d.Valves) r.Valves.Add(L(id));
        foreach (var (id, q) in d.Coords) r.Coords[N(id)] = q;
        foreach (var (id, v) in d.Verts) r.Verts[L(id)] = v;
        foreach (var (id, e) in d.Ends) r.Ends[L(id)] = (N(e.N1), N(e.N2));
        foreach (var (id, t) in d.TankProps) r.TankProps[N(id)] = t;
        foreach (var (id, sp) in d.Specials) r.Specials[L(id)] = sp with { Id = L(id) };
        foreach (var (id, c) in d.Curves) r.Curves[id] = c;
        foreach (string id in d.MultiDemand) r.MultiDemand.Add(N(id));
        // ★[검토 1206 조건 2] 나머지 칸의 절점 · 선 이름도(제어 · 규칙 글 안의 이름까지 — RenameInText)
        foreach (var (k, v) in d.Extras)
        {
            var part = k.Split('|');
            string key = part.Length == 2 && part[0] is "QUALITY" or "EMITTERS" or "SOURCES" or "MIXING" or "PATTERN" or "DEMANDS" ? part[0] + "|" + N(part[1])
                : part.Length == 3 && part[0] == "REACTIONS" ? part[0] + "|" + part[1] + "|" + (part[1] == "TANK" ? N(part[2]) : L(part[2]))
                : part.Length == 3 && part[0] is "DESC" or "TAGS" ? part[0] + "|" + part[1] + "|" + (part[1] == "N" ? N(part[2]) : L(part[2])) : k;
            r.Extras[key] = k is "CONTROLS" or "RULES" ? RenameInText(v, nodes, links) : v;
        }
        return r;
    }

    /// <summary>
    /// 제어 · 규칙 글([CONTROLS] · [RULES])의 이름을 바꾼다 — 낱말 NODE · JUNCTION · TANK · RESERVOIR 뒤 = 절점 이름 · LINK · PIPE · PUMP · VALVE 뒤 = 선 이름(old → new).
    /// (EPANET 은 이름을 바꾸면 제 제어 글도 바꾼다 — 우리 자료의 글도 같게)
    /// </summary>
    public static string RenameInText(string text, IReadOnlyDictionary<string, string> nodes, IReadOnlyDictionary<string, string> links)
    {
        if (string.IsNullOrEmpty(text) || nodes.Count + links.Count == 0) return text ?? "";
        return System.Text.RegularExpressions.Regex.Replace(text, @"(?<![^\s])(NODE|JUNCTION|TANK|RESERVOIR|LINK|PIPE|PUMP|VALVE)(\s+)([^\s;]+)", m =>
        {
            bool node = m.Groups[1].Value.ToUpperInvariant() is "NODE" or "JUNCTION" or "TANK" or "RESERVOIR";
            string id = m.Groups[3].Value;
            return (node ? nodes : links).TryGetValue(id, out var nw) ? m.Groups[1].Value + m.Groups[2].Value + nw : m.Value;
        }, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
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

    // ───────────────────────────────────────── ★[검토 1206 조건 2] 나머지 칸 — 옵션 · 시간 · 패턴 · 제어 · 규칙 · 수질 · 반응 · 에너지 · 지도 글
    //   받기: 보낸 INP 와 견줘 EPANET 에서 고친 칸만 캐드 관 자료(옵션 · 패턴 · 제어 · 규칙 · 절점 · 관 · 공급 점의 값 · 지도 글)에 넣는다(TakeExtras) →
    //   다시 보내기는 그 관 자료로 쓴다(HydroNet.ToInp · HydroInpExtras · 글은 EpaDockLink.Prepare) = EPANET 에서 고친 것이 RELOAD 로 덮이지 않음.
    //   어느 쪽이 이기나(나중 것): 칸마다 «마지막으로 고친 쪽» — EPANET 에서 고친 칸(보낸 것과 다른 칸)만 캐드에 넣고, 안 고친 칸은 캐드 값 그대로
    //   (캐드에서 고친 것은 다음 보내기로 EPANET 에). 받기 사이에 양쪽이 같은 칸을 함께 고치면 나중에 받은 EPANET 값이 이긴다.
    private static readonly HashSet<string> Key2 = new(StringComparer.OrdinalIgnoreCase)
    {
        "SPECIFIC GRAVITY", "DEMAND MULTIPLIER", "EMITTER EXPONENT", "DEMAND MODEL", "MINIMUM PRESSURE", "REQUIRED PRESSURE", "PRESSURE EXPONENT",
        "HYDRAULIC TIMESTEP", "QUALITY TIMESTEP", "RULE TIMESTEP", "PATTERN TIMESTEP", "PATTERN START", "REPORT TIMESTEP", "REPORT START", "START CLOCKTIME",
        "ORDER BULK", "ORDER WALL", "ORDER TANK", "GLOBAL BULK", "GLOBAL WALL", "LIMITING POTENTIAL", "ROUGHNESS CORRELATION",
        "GLOBAL EFFICIENCY", "GLOBAL PRICE", "GLOBAL PATTERN", "DEMAND CHARGE",
    };

    /// <summary>숫자면 한 꼴(0.50 = 0.5 · 1e-4 = 0.0001)로.</summary>
    private static string Nz(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v.ToString("R", CultureInfo.InvariantCulture) : s;

    /// <summary>«이름 값…» 줄 → (대문자 이름(두 낱말 이름은 둘 다), 값). </summary>
    private static (string Key, string Val) KeyVal(string[] t)
    {
        int n = t.Length >= 2 && Key2.Contains(t[0] + " " + t[1]) ? 2 : 1;
        return (string.Join(" ", t.Take(n)).ToUpperInvariant(), string.Join(" ", t.Skip(n).Select(Nz)));
    }

    /// <summary>시각 글 → 초(«1:30» · «1.5» · «90 MIN» · «12 AM» …) — 못 읽으면 null.</summary>
    private static long? TimeSec(string u)
    {
        var t = u.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length == 0) return null;
        double h;
        if (t[0].Contains(':'))
        {
            var p = t[0].Split(':');
            if (p.Length > 3 || !p.All(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))) return null;
            h = int.Parse(p[0], CultureInfo.InvariantCulture) + (p.Length > 1 ? int.Parse(p[1], CultureInfo.InvariantCulture) / 60.0 : 0) + (p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) / 3600.0 : 0);
        }
        else if (!double.TryParse(t[0], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) return null;
        if (t.Length > 1)
        {
            string w = t[1].ToUpperInvariant();
            if (w.StartsWith("SEC", StringComparison.Ordinal)) h /= 3600;
            else if (w.StartsWith("MIN", StringComparison.Ordinal)) h /= 60;
            else if (w.StartsWith("DAY", StringComparison.Ordinal)) h *= 24;
            else if (w == "AM") h = h >= 12 ? h - 12 : h;
            else if (w == "PM") h = h < 12 ? h + 12 : h;
        }
        return (long)Math.Round(h * 3600);
    }

    /// <summary>견주기 꼴 — 대문자 · 시각은 초 · 넘침 허용(Unbalanced)은 Stop / Continue 만.</summary>
    private static string? Canon(string key, string? v)
    {
        if (v == null) return null;
        string u = string.Join(" ", v.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        if (key.StartsWith("TIMES|", StringComparison.Ordinal) && key != "TIMES|STATISTIC" && TimeSec(u) is long s) return s.ToString(CultureInfo.InvariantCulture);
        if (key == "OPTIONS|UNBALANCED")      // ★[검토 1206 M3] «Continue N» 의 N 도 견줌(N 이 없으면 EPANET 처럼 10)
        {
            if (u.StartsWith("STOP", StringComparison.Ordinal)) return "STOP";
            var w = u.Split(' ');
            return "CONTINUE " + (w.Length > 1 && int.TryParse(w[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nx) ? nx : 10).ToString(CultureInfo.InvariantCulture);
        }
        if (key == "OPTIONS|QUALITY" && u.Split(' ')[0] is "NONE" or "AGE") return u.Split(' ')[0];      // «None mg/L» = «None»
        if (key == "TIMES|STATISTIC") return u.StartsWith("AVERAGE", StringComparison.Ordinal) ? "AVERAGE" : u;
        return u;
    }

    /// <summary>EPANET 이 처음 값으로 적는 칸(보낸 것엔 없고 받은 것에만 있으면 고친 것이 아님).</summary>
    private static readonly Dictionary<string, string> Defaults = new()
    {
        ["OPTIONS|PATTERN"] = "1", ["OPTIONS|EMITTER EXPONENT"] = "0.5", ["OPTIONS|CHECKFREQ"] = "2", ["OPTIONS|MAXCHECK"] = "10", ["OPTIONS|DAMPLIMIT"] = "0",
        ["OPTIONS|HEADERROR"] = "0", ["OPTIONS|FLOWCHANGE"] = "0", ["OPTIONS|DIFFUSIVITY"] = "1", ["OPTIONS|TOLERANCE"] = "0.01", ["OPTIONS|QUALITY"] = "NONE",
        ["OPTIONS|MINIMUM PRESSURE"] = "0", ["OPTIONS|REQUIRED PRESSURE"] = "0.1", ["OPTIONS|PRESSURE EXPONENT"] = "0.5", ["OPTIONS|DEMAND MODEL"] = "DDA",
        ["TIMES|HYDRAULIC TIMESTEP"] = "1:00", ["TIMES|QUALITY TIMESTEP"] = "0:05", ["TIMES|PATTERN TIMESTEP"] = "1:00", ["TIMES|PATTERN START"] = "0:00",
        ["TIMES|REPORT TIMESTEP"] = "1:00", ["TIMES|REPORT START"] = "0:00", ["TIMES|START CLOCKTIME"] = "12 AM", ["TIMES|STATISTIC"] = "NONE", ["TIMES|RULE TIMESTEP"] = "0:06",
        ["REACTIONS|ORDER BULK"] = "1", ["REACTIONS|ORDER WALL"] = "1", ["REACTIONS|ORDER TANK"] = "1", ["REACTIONS|GLOBAL BULK"] = "0", ["REACTIONS|GLOBAL WALL"] = "0",
        ["REACTIONS|LIMITING POTENTIAL"] = "0", ["REACTIONS|ROUGHNESS CORRELATION"] = "0",
        ["ENERGY|GLOBAL EFFICIENCY"] = "75", ["ENERGY|GLOBAL PRICE"] = "0", ["ENERGY|DEMAND CHARGE"] = "0",
    };

    private static bool IsDefault(string key, string v)
    {
        string c = Canon(key, v) ?? "";
        if (key.StartsWith("MIXING|", StringComparison.Ordinal)) return c.StartsWith("MIXED", StringComparison.Ordinal);
        if (key.StartsWith("EMITTERS|", StringComparison.Ordinal) || key.StartsWith("QUALITY|", StringComparison.Ordinal)) return c == "0";
        if (!Defaults.TryGetValue(key, out var d)) return false;
        string cd = Canon(key, d) ?? "";
        return c == cd || c.StartsWith(cd + " ", StringComparison.Ordinal);      // «Quality None mg/L» = 처음 값
    }

    /// <summary>받은 나머지 칸을 넣을 곳(캐드 관 자료) — 옵션 · 패턴은 그 자리에서 고침 · 제어 · 규칙 · 글은 바뀌면 새 글.</summary>
    public sealed class ExtraTarget
    {
        public HydroOptions Options { get; init; } = new();
        public List<HydroPattern> Patterns { get; init; } = new();
        public string Controls { get; set; } = "";
        public string Rules { get; set; } = "";
        /// <summary>절점 · 배수지 · 탱크 이름 → 그 값 칸(넣은 값의 Extra · 공급 점의 Props) — 못 찾으면 null(안 넣음).</summary>
        public Func<string, Dictionary<string, string>?> NodeProps { get; init; } = _ => null;
        /// <summary>관 이름 → 그 값 칸(넣은 값의 Extra) — 못 찾으면 null.</summary>
        public Func<string, Dictionary<string, string>?> PipeProps { get; init; } = _ => null;
        /// <summary>지도 위 글([LABELS] 줄 — «X Y "글" 기준»)이 바뀌었으면 새 줄들(아니면 null).</summary>
        public List<string>? Labels { get; set; }
        /// <summary>★[검토 1206 M3] EPANET 에서 고쳤지만 캐드에 받을 곳이 없어 못 받은 칸의 열쇠(설명 · 꼬리표 · 수요 범주 · 모르는 옵션 …) — 알림은 <see cref="LostText"/>.</summary>
        public List<string> Lost { get; } = new();
        /// <summary>★[검토 1206 L1] 캐드에서도 고친 칸을 EPANET 값으로 덮은 것(«칸 캐드 «값» → EPANET «값»») — TakeExtras 에 지금 캐드 값(now)을 줄 때만.</summary>
        public List<string> Overwrote { get; } = new();
    }

    /// <summary>못 받은 칸 열쇠 → 알림 글(칸 이름 · 여럿이면 수 — «설명 3 · [TAGS] 2 · [OPTIONS] HYDRAULICS»).</summary>
    public static string LostText(IEnumerable<string> keys) =>
        string.Join(" · ", keys.GroupBy(KeyLabel).Select(g => g.Count() > 1 ? $"{g.Key} {g.Count()}" : g.Key));

    /// <summary>칸 열쇠의 이름(알림용).</summary>
    public static string KeyLabel(string key)
    {
        var p = key.Split('|');
        return p[0] switch
        {
            "DESC" => "설명",
            "TAGS" => "[TAGS] 꼬리표",
            "DEMANDS" => "[DEMANDS] 수요 범주",
            "OPTIONS" or "TIMES" or "ENERGY" => $"[{p[0]}] {(p.Length > 1 ? p[1] : "")}".TrimEnd(),
            "REACTIONS" => $"[REACTIONS] {(p.Length > 1 ? p[1] : "")}".TrimEnd(),
            "PATTERN" => "절점 패턴",
            _ => "[" + p[0] + "]",
        };
    }

    /// <summary>절점 · 관 하나의 칸이면 그 이름(« J1») — 전체 칸(옵션 · 시간 · 에너지 · 반응 전체 값 · 제어 …)이면 "".</summary>
    private static string Who(string key)
    {
        var p = key.Split('|');
        if (p.Length < 2 || p[0] is "OPTIONS" or "TIMES" or "ENERGY" || p[0] == "REACTIONS" && p.Length == 2) return "";
        return " " + p[^1];
    }

    /// <summary>★[검토 1206 M3] 알림 전용 칸(설명 · 꼬리표 · 수요 범주) — 캐드가 쓰지 않으므로 «같은 관망인가»(Same)에서는 안 본다(받은 뒤 다시 읽히게 하지 않음).</summary>
    public static bool NoteOnly(string key) => key.StartsWith("DESC|", StringComparison.Ordinal) || key.StartsWith("TAGS|", StringComparison.Ordinal) || key.StartsWith("DEMANDS|", StringComparison.Ordinal);

    /// <summary>
    /// ★[검토 1206 조건 2] 보낸 것(sent)과 받은 것(back)의 나머지 칸을 견줘 EPANET 에서 고친 칸만 t 에 넣는다. 돌려줌 = 넣은 칸 수.
    /// 받은 것에만 있는 칸이 EPANET 의 처음 값이면 안 넣음 · 옵션 · 시간 · 반응 · 에너지의 «받은 것에 없는 칸»은 EPANET 이 모르는 칸 → 캐드 값 그대로 ·
    /// 절점 · 관의 칸이 없어졌으면(EPANET 에서 비움) 캐드에서도 비움(그 절점 · 관이 받은 것에 있을 때만 — 지운 절점 · 관은 모양 받기가 다룸).
    /// </summary>
    /// <param name="now">★[검토 1206 L1] 지금 캐드 값(받기 전 · 같은 꼴의 INP 를 읽은 것) — 주면 캐드에서도 고친 칸을 덮을 때 t.Overwrote 에 적는다(이김 규칙은 그대로 — EPANET 값).</param>
    public static int TakeExtras(Data sent, Data back, ExtraTarget t, Data? now = null)
    {
        int n = 0;
        var nodes = new HashSet<string>(back.NodeIds);
        var links = new HashSet<string>(back.LinkIds);
        foreach (string k in sent.Extras.Keys.Union(back.Extras.Keys).OrderBy(x => x, StringComparer.Ordinal).ToList())
        {
            string? a = sent.Extras.TryGetValue(k, out var x1) ? x1 : null, b = back.Extras.TryGetValue(k, out var x2) ? x2 : null;
            if (Canon(k, a) == Canon(k, b)) continue;
            if (a == null && IsDefault(k, b!) || b == null && IsDefault(k, a!)) continue;
            var part = k.Split('|');
            if (b == null)
            {
                if (part[0] is "OPTIONS" or "TIMES" or "ENERGY" || part[0] == "REACTIONS" && part.Length == 2) continue;
                string id = part[^1];
                bool link = part[0] == "REACTIONS" && part.Length == 3 && part[1] != "TANK";
                if (part.Length > 1 && part[0] != "PATTERNS" && !(link ? links : nodes).Contains(id)) continue;
            }
            // ★[검토 1206 L1] 양쪽이 고친 칸 — 전체 칸(옵션 · 시간 · 반응 · 에너지 전체 값 · 패턴 · 제어 · 규칙)만 견줌(now 는 그 칸만 쓴 캐드 INP)
            string? clash = null;
            if (now != null && (Who(k).Length == 0 && k != "LABELS" || k.StartsWith("PATTERNS|", StringComparison.Ordinal)))
            {
                string? c = now.Extras.TryGetValue(k, out var x3) ? x3 : null;
                string? cc = Canon(k, c);
                bool cadSame = cc == Canon(k, a) || c == null && a != null && IsDefault(k, a) || a == null && c != null && IsDefault(k, c);
                if (!cadSame && cc != Canon(k, b)) clash = $"{KeyLabel(k)}{Who(k)} 캐드 «{Short(c)}» → EPANET «{Short(b)}»";
            }
            if (Put(k, b, t)) { n++; if (clash != null) t.Overwrote.Add(clash); }
            else t.Lost.Add(k);
        }
        return n;
    }

    private static string Short(string? v) => v == null ? "없음" : v.Length > 24 ? v[..24].Replace('\n', ' ') + "…" : v.Replace('\n', ' ');

    private static bool Put(string k, string? v, ExtraTarget t)
    {
        var o = t.Options;
        int bar = k.IndexOf('|');
        string sec = bar < 0 ? k : k[..bar], name = bar < 0 ? "" : k[(bar + 1)..];
        double D(double fallback) => v != null && double.TryParse(v.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : fallback;
        bool Ex(string key) { if (v == null || v.Trim().Length == 0) o.Extra.Remove(key); else o.Extra[key] = v.Trim(); return true; }
        bool Prop(Dictionary<string, string>? d, string key) { if (d == null) return false; if (v == null || v.Trim().Length == 0) d.Remove(key); else d[key] = v.Trim(); return true; }
        switch (sec)
        {
            case "OPTIONS":
                if (v == null) return false;
                switch (name)
                {
                    case "UNITS": { string u = v.Split(' ')[0].ToUpperInvariant(); if (Array.IndexOf(HydroOptions.Units, u) < 0) return false; o.FlowUnits = u; return true; }
                    case "HEADLOSS": { string h = v.Trim().ToUpperInvariant(); if (h is not ("H-W" or "D-W" or "C-M")) return false; o.Headloss = h; return true; }
                    case "TRIALS": o.Trials = (int)Math.Round(D(o.Trials)); return true;
                    case "ACCURACY": o.Accuracy = D(o.Accuracy); return true;
                    case "DEMAND MULTIPLIER": o.DemandMultiplier = D(1); return true;
                    case "SPECIFIC GRAVITY": o.SpecificGravity = D(1); return true;
                    case "VISCOSITY": o.Viscosity = D(1); return true;
                    case "UNBALANCED":
                    {
                        // ★[검토 1206 M3] «Continue N» — Stop · Continue 는 그대로(속성 창의 고르기) · N 은 옵션의 «Unbalanced N»(10 이면 안 둠)
                        var w = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (w.Length > 0 && w[0].StartsWith("STOP", StringComparison.OrdinalIgnoreCase)) { o.Unbalanced = "Stop"; o.Extra.Remove("Unbalanced N"); return true; }
                        o.Unbalanced = "Continue";
                        if (w.Length > 1 && int.TryParse(w[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nx) && nx != 10) o.Extra["Unbalanced N"] = nx.ToString(CultureInfo.InvariantCulture);
                        else o.Extra.Remove("Unbalanced N");
                        return true;
                    }
                    case "DEMAND MODEL": o.DemandModel = v.TrimStart().StartsWith("PDA", StringComparison.OrdinalIgnoreCase) ? "PDA" : "DDA"; return true;
                    case "MINIMUM PRESSURE": o.MinPressure = D(0); return true;
                    case "REQUIRED PRESSURE": o.RequiredPressure = D(0.1); return true;
                    case "PRESSURE EXPONENT": o.PressureExponent = D(0.5); return true;
                    case "HEADERROR": o.HeadError = D(0); return true;
                    case "FLOWCHANGE": o.FlowChange = D(0); return true;
                    case "EMITTER EXPONENT": return Ex("Emitter Exponent");
                    case "CHECKFREQ": case "MAXCHECK": case "DAMPLIMIT": return Ex(name);
                    case "PATTERN": return Ex("Default Pattern");
                    case "DIFFUSIVITY": return Ex("Q:Diffusivity");
                    case "TOLERANCE": return Ex("Q:Tolerance");
                    case "QUALITY":
                    {
                        var q = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        string w = q.Length > 0 ? q[0].ToUpperInvariant() : "NONE";
                        if (w == "NONE") o.Extra["Q:Parameter"] = "None";
                        else if (w == "AGE") o.Extra["Q:Parameter"] = "Age";
                        else if (w == "TRACE") { o.Extra["Q:Parameter"] = "Trace"; if (q.Length > 1) o.Extra["Q:TraceNode"] = q[1]; }
                        else { o.Extra["Q:Parameter"] = "Chemical"; if (q.Length > 1) o.Extra["Q:MassUnits"] = q[1]; }      // 화학 물질(이름은 Chemical 로)
                        return true;
                    }
                }
                return false;
            case "TIMES":
            {
                if (v == null) return false;
                string? tk = name switch
                {
                    "DURATION" => "T:Duration", "HYDRAULIC TIMESTEP" => "T:HydStep", "QUALITY TIMESTEP" => "T:QualStep", "PATTERN TIMESTEP" => "T:PatStep",
                    "PATTERN START" => "T:PatStart", "REPORT TIMESTEP" => "T:RptStep", "REPORT START" => "T:RptStart", "START CLOCKTIME" => "T:ClockStart", "STATISTIC" => "T:Statistic", _ => null,
                };
                if (tk == null) return false;
                if (tk == "T:Statistic")
                {
                    string st = v.Trim().ToUpperInvariant();
                    o.Extra[tk] = st.StartsWith("AVERAGE", StringComparison.Ordinal) ? "Average" : st.StartsWith("MIN", StringComparison.Ordinal) ? "Minimum" : st.StartsWith("MAX", StringComparison.Ordinal) ? "Maximum" : st.StartsWith("RANGE", StringComparison.Ordinal) ? "Range" : "None";
                    return true;
                }
                return Ex(tk);
            }
            case "REACTIONS":
            {
                if (name.StartsWith("BULK|", StringComparison.Ordinal) || name.StartsWith("WALL|", StringComparison.Ordinal)) return Prop(t.PipeProps(name[5..]), name.StartsWith("BULK", StringComparison.Ordinal) ? "Kbulk" : "Kwall");
                if (name.StartsWith("TANK|", StringComparison.Ordinal)) return Prop(t.NodeProps(name[5..]), "Kbulk");
                if (v == null) return false;
                string? rk = name switch
                {
                    "ORDER BULK" => "R:BulkOrder", "ORDER WALL" => "R:WallOrder", "GLOBAL BULK" => "R:GlobalBulk", "GLOBAL WALL" => "R:GlobalWall",
                    "LIMITING POTENTIAL" => "R:Limit", "ROUGHNESS CORRELATION" => "R:Correlation", _ => null,
                };
                if (rk == null) return false;
                if (rk == "R:WallOrder") { o.Extra[rk] = Math.Abs(D(1)) < 1e-12 ? "Zero" : "First"; return true; }
                return Ex(rk);
            }
            case "ENERGY":
            {
                if (v == null) return false;
                string? ek = name switch { "GLOBAL EFFICIENCY" => "E:Efficiency", "GLOBAL PRICE" => "E:Price", "GLOBAL PATTERN" => "E:PricePattern", "DEMAND CHARGE" => "E:DemandCharge", _ => null };
                return ek != null && Ex(ek);
            }
            case "PATTERNS":
            {
                int i = t.Patterns.FindIndex(x => x.Id == name);
                if (v == null) { if (i < 0) return false; t.Patterns.RemoveAt(i); return true; }
                var m = v.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) ? y : 1).ToList();
                if (i < 0) t.Patterns.Add(new HydroPattern { Id = name, Mult = m }); else t.Patterns[i].Mult = m;
                return true;
            }
            case "CONTROLS": t.Controls = v ?? ""; return true;
            case "RULES": t.Rules = v ?? ""; return true;
            case "LABELS": t.Labels = v == null ? new List<string>() : v.Split('\n').ToList(); return true;
            case "QUALITY": return Prop(t.NodeProps(name), "InitQual");
            case "EMITTERS": return Prop(t.NodeProps(name), "Emitter");
            case "PATTERN": return Prop(t.NodeProps(name), "Pattern");
            case "SOURCES":
            {
                var d = t.NodeProps(name);
                if (d == null) return false;
                if (v == null) { d.Remove("SrcType"); d.Remove("SrcQual"); d.Remove("SrcPattern"); return true; }
                var q = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                d["SrcType"] = q.Length > 0 ? q[0].ToUpperInvariant() : "CONCEN";
                d["SrcQual"] = q.Length > 1 ? q[1] : "0";
                if (q.Length > 2) d["SrcPattern"] = q[2]; else d.Remove("SrcPattern");
                return true;
            }
            case "MIXING":
            {
                var d = t.NodeProps(name);
                if (d == null) return false;
                var q = (v ?? "MIXED").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                d["MixModel"] = (q.Length > 0 ? q[0].ToUpperInvariant() : "") switch { "2COMP" => "2Comp", "FIFO" => "FIFO", "LIFO" => "LIFO", _ => "Mixed" };
                if (q.Length > 1) d["MixFraction"] = q[1]; else d.Remove("MixFraction");
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// ★[검토 1206 조건 1 ⓑ] 두 INP 가 같은 관망인가 — 이름 · 종류 · 양 끝(방향까지) · 절점 자리 · 꺾인 점(tol 안) · 값(INP 자릿수 차이는 같게) · 탱크 값 · 나머지 칸
    /// (EPANET 이 처음 값으로만 적은 칸은 같게). 받기 뒤 다시 보낼 관망이 EPANET 이 보낸 것과 같으면 다시 읽히지 않는다(EpaDockLink.Prepare).
    /// </summary>
    public static bool Same(Data a, Data b, double tol)
    {
        static double Dist(P2 p, P2 q) => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));
        static bool SetEq(IEnumerable<string> x, IEnumerable<string> y) { var s = new HashSet<string>(x); return s.SetEquals(y); }
        if (!a.Units.Equals(b.Units, StringComparison.OrdinalIgnoreCase)) return false;
        if (!SetEq(a.Junctions.Keys, b.Junctions.Keys) || !SetEq(a.Reservoirs.Keys, b.Reservoirs.Keys) || !a.Tanks.SetEquals(b.Tanks)
            || !SetEq(a.Pipes.Keys, b.Pipes.Keys) || !a.Pumps.SetEquals(b.Pumps) || !a.Valves.SetEquals(b.Valves)) return false;
        if (a.Ends.Count != b.Ends.Count || a.Ends.Any(kv => !b.Ends.TryGetValue(kv.Key, out var e) || e != kv.Value)) return false;
        if (a.Coords.Count != b.Coords.Count || a.Coords.Any(kv => !b.Coords.TryGetValue(kv.Key, out var q) || Dist(q, kv.Value) > tol)) return false;
        foreach (string id in a.Verts.Keys.Union(b.Verts.Keys))
        {
            var va = a.Verts.TryGetValue(id, out var x) ? x : new List<P2>();
            var vb = b.Verts.TryGetValue(id, out var y) ? y : new List<P2>();
            if (va.Count != vb.Count || va.Zip(vb).Any(z => Dist(z.First, z.Second) > tol)) return false;
        }
        var ch = Diff(a, b);
        if (ch.Count > 0 || ch.Added.Count > 0 || ch.Removed.Count > 0) return false;
        if (!SameTanks(a, b)) return false;
        foreach (string k in a.Extras.Keys.Union(b.Extras.Keys))
        {
            if (NoteOnly(k)) continue;
            string? x = a.Extras.TryGetValue(k, out var e1) ? e1 : null, y = b.Extras.TryGetValue(k, out var e2) ? e2 : null;
            if (!SameExtra(k, x, y)) return false;
        }
        return true;
    }

    /// <summary>★[JACK 1211 즉각 — EpaDockDelta] 나머지 칸 하나가 같은가(Same 의 규칙 — 대문자 · 시각은 초 · 한쪽에만 있으면 EPANET 처음 값일 때 같음).</summary>
    public static bool SameExtra(string key, string? x, string? y)
        => Canon(key, x) == Canon(key, y) || x == null && y != null && IsDefault(key, y) || y == null && x != null && IsDefault(key, x);

    /// <summary>★[JACK 1211 즉각 — EpaDockDelta] 탱크 값([TANKS])이 모두 같은가(숫자는 한 꼴 · 대소문자 무관 — Same 의 규칙).</summary>
    public static bool SameTanks(Data a, Data b)
    {
        foreach (string id in a.TankProps.Keys.Union(b.TankProps.Keys))
        {
            var ta = a.TankProps.TryGetValue(id, out var p1) ? p1 : new Dictionary<string, string>();
            var tb = b.TankProps.TryGetValue(id, out var p2) ? p2 : new Dictionary<string, string>();
            foreach (string k in ta.Keys.Union(tb.Keys))
                if (!string.Equals(Nz(ta.TryGetValue(k, out var u1) ? u1.Trim() : ""), Nz(tb.TryGetValue(k, out var u2) ? u2.Trim() : ""), StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>INP 에 묶음 하나(head = «[LABELS]» 꼴)를 넣는다 — [END] 앞. 이미 그 묶음이 있거나 줄이 없으면 그대로.</summary>
    public static string WithSection(string inp, string head, IEnumerable<string> lines)
    {
        if (inp.Contains(head, StringComparison.OrdinalIgnoreCase)) return inp;
        var sb = new System.Text.StringBuilder();
        foreach (string l in lines) sb.Append(l).Append('\n');
        if (sb.Length == 0) return inp;
        string block = head + "\n" + sb + "\n";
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
    /// ★[검토 1206 N1] 끝까지 쓴 INP 인가 — 파일 끝(빈 줄 · 공백 뺌)이 [END]. EPANET 이 같은 EXPORT 파일을 다시 쓰는 도중(다시 부탁이 겹침 · 옛 EPANET)에 읽은 글은
    /// 잘려 있어, 받으면 꺾인 점 · 패턴 · 제어 · 규칙이 «EPANET 에서 지움»으로 보이고 줄 가운데서 잘린 글이 고침으로 들어간다 → 받지 않는다.
    /// </summary>
    public static bool Whole(string inp) => inp.AsSpan().TrimEnd().EndsWith("[END]", StringComparison.OrdinalIgnoreCase);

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
