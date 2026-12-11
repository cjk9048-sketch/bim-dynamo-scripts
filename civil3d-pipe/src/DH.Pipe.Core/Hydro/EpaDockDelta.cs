using System.Globalization;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1211 «최우선은 버벅임 해결 — 즉각적이지 못하면 방식 자체를 바꿔서라도 즉각적이게»] 도킹 EPANET 에 «바뀐 것만» 보내는 통로 명령(CAPS ADD ·
/// epanet-gui DhEdit.pas)을 다룬다 — 캐드 없는 계산만.
///  · <see cref="Commands"/>: EPANET 이 가진 관망(has) → 보낼 관망(want)으로 바꾸는 명령(절점 · 관의 더함 · 지움 · 옮김 · 값) — 그 밖이 다르면 null(통째로 다시 읽기)
///  · <see cref="Apply"/>: 명령을 얹은 관망(캐드가 «EPANET 이 지금 가진 것»으로 삼음)
///  · <see cref="Sketch"/>: 새로 그린 선 → 임시 이름 묶음(선이 닿는 순간 바로 보냄 · 이름은 뒤의 온전한 보내기가 바로잡음)
///  · <see cref="Unapply"/>: 임시 묶음이 얹힌 채 EPANET 이 쓴 관망에서 그 묶음을 걷어 낸 것(받기가 «사람이 고친 것»만 보게)
/// 명령 줄(한 줄 = 하나 · 숫자는 소수점 «.»):
///   ADDJUNC id x y elev [demand [pattern]] · ADDPIPE id n1 n2 len dia rough verts [loss [status]] · SETPIPE id n1 n2 len verts [dia rough loss status] ·
///   SETJUNC id elev demand · MOVENODE id x y · DELLINK id · DELNODE id · MARK new [base]   (verts = «x,y;x,y» · 없으면 «-»)
/// </summary>
public static class EpaDockDelta
{
    /// <summary>임시 이름 머리(새 선 어림) — 캐드 이름 책 · EPANET 이름과 겹치지 않게.</summary>
    public const string TmpHead = "~";

    /// <summary>숫자 → 통로 글(소수점 «.» · 되읽으면 같은 값).</summary>
    public static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Verts(IReadOnlyList<P2>? v) => v == null || v.Count == 0 ? "-" : string.Join(";", v.Select(q => Fmt(q.X) + "," + Fmt(q.Y)));
    private static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ───────────────────────────────────────── 차이 → 명령
    /// <summary>
    /// has(EPANET 이 지금 가진 것) → want(보낼 것) 명령. 둘이 같으면 빈 목록 · 명령으로 못 바꾸는 차이(단위 · 배수지 · 탱크 · 펌프 · 밸브 · 곡선 · 옵션 · 제어 ·
    /// 패턴 정의 · 지도 글 · 남는 객체의 나머지 칸 …)가 있거나 명령이 max 를 넘으면 null — 부르는 쪽은 통째로 다시 읽힌다(RELOAD).
    /// tol = 자리 · 꺾인 점이 같다고 볼 거리(m).
    /// </summary>
    public static List<string>? Commands(EpaDockInp.Data has, EpaDockInp.Data want, double tol = 0.0005, int max = 600)
    {
        bool Eq(double a, double b) => Math.Abs(a - b) <= Math.Max(0.005, Math.Abs(a) * 1e-6);
        bool EqQ(double a, double b) => Math.Abs(a - b) <= Math.Max(1e-9, Math.Max(Math.Abs(a), Math.Abs(b)) * 1e-6);
        if (!has.Units.Equals(want.Units, StringComparison.OrdinalIgnoreCase)) return null;
        // ★[재검토 1211 낮음 ③] «*»(SETPIPE · SETJUNC 의 «그대로» 표시)라는 이름은 명령에 못 씀(EPANET 도 거절) → 통째로
        if (has.NodeIds.Concat(has.LinkIds).Concat(want.NodeIds).Concat(want.LinkIds).Contains(Keep)) return null;
        // 명령이 없는 것은 그대로여야 함
        if (!SameKeys(has.Reservoirs.Keys, want.Reservoirs.Keys) || !has.Tanks.SetEquals(want.Tanks) || !has.Pumps.SetEquals(want.Pumps) || !has.Valves.SetEquals(want.Valves)) return null;
        foreach (var (id, h) in has.Reservoirs) if (!Eq(h, want.Reservoirs[id])) return null;
        foreach (string id in has.Pumps.Concat(has.Valves))
        {
            if (!has.Ends.TryGetValue(id, out var e1) || !want.Ends.TryGetValue(id, out var e2) || e1 != e2) return null;
            if (!SameVerts(Vs(has, id), Vs(want, id), tol)) return null;
        }
        if (!SameKeys(has.Curves.Keys, want.Curves.Keys)) return null;
        foreach (var (id, a) in has.Curves)
        {
            var b = want.Curves[id];
            if (a.Count != b.Count || a.Zip(b).Any(z => !Eq(z.First[0], z.Second[0]) || !Eq(z.First[1], z.Second[1]))) return null;
        }
        var ch = EpaDockInp.Diff(has, want);
        if (ch.Specials.Count > 0 || ch.ReservoirHeads.Count > 0 || !EpaDockInp.SameTanks(has, want)) return null;
        var goneJ = has.Junctions.Keys.Where(id => !want.Junctions.ContainsKey(id)).ToList();
        var newJ = want.Junctions.Keys.Where(id => !has.Junctions.ContainsKey(id)).ToList();
        var goneP = has.Pipes.Keys.Where(id => !want.Pipes.ContainsKey(id)).ToList();
        var newP = want.Pipes.Keys.Where(id => !has.Pipes.ContainsKey(id)).ToList();
        // 절점 이름이 종류를 바꿈(절점 ↔ 배수지) · 선 이름이 종류를 바꿈(관 ↔ 펌프) — 명령으로 못 함
        if (newJ.Any(id => has.Reservoirs.ContainsKey(id) || has.Tanks.Contains(id)) || newP.Any(id => has.Pumps.Contains(id) || has.Valves.Contains(id))) return null;
        var goneJs = new HashSet<string>(goneJ); var newJs = new HashSet<string>(newJ);
        var goneLs = new HashSet<string>(goneP); var newLs = new HashSet<string>(newP);
        // 나머지 칸: 남는 객체 · 전체 칸은 같아야 함 · 지운 객체의 칸은 따라 지워짐 · 더한 절점은 패턴만(ADDJUNC 가 실음)
        foreach (string k in has.Extras.Keys.Union(want.Extras.Keys))
        {
            if (EpaDockInp.NoteOnly(k)) continue;
            string? a = has.Extras.TryGetValue(k, out var e1) ? e1 : null, b = want.Extras.TryGetValue(k, out var e2) ? e2 : null;
            var obj = ObjOf(k);
            if (obj is { } o)
            {
                if (o.Node ? goneJs.Contains(o.Id) : goneLs.Contains(o.Id)) continue;
                if (o.Node ? newJs.Contains(o.Id) : newLs.Contains(o.Id))
                {
                    if (k.StartsWith("PATTERN|", StringComparison.Ordinal)) continue;
                    if (b == null || EpaDockInp.SameExtra(k, null, b)) continue;      // 처음 값
                    return null;
                }
            }
            if (!EpaDockInp.SameExtra(k, a, b)) return null;
        }
        if (newJ.Any(want.MultiDemand.Contains)) return null;
        // 자리가 없는 관망(해석 때 쓰는 INP)은 명령으로 못 맞춤
        if (newJ.Any(id => !want.Coords.ContainsKey(id))) return null;
        var res = new List<string>();
        foreach (string id in goneP) res.Add("DELLINK " + id);
        foreach (string id in newJ)
        {
            var j = want.Junctions[id]; var q = want.Coords[id];
            string pat = want.Extras.TryGetValue("PATTERN|" + id, out var pv) && pv.Length > 0 ? " " + pv : "";
            res.Add($"ADDJUNC {id} {Fmt(q.X)} {Fmt(q.Y)} {Fmt(j.Elev)} {Fmt(j.Demand)}{pat}");
        }
        // 남는 절점(모든 종류): 자리 · 표고 · 수요
        foreach (string id in has.NodeIds)
        {
            if (goneJs.Contains(id)) continue;
            bool hc = has.Coords.TryGetValue(id, out var qa), wc = want.Coords.TryGetValue(id, out var qb);
            if (hc != wc) return null;
            if (hc && Dist(qa, qb) > tol) res.Add($"MOVENODE {id} {Fmt(qb.X)} {Fmt(qb.Y)}");
            if (!has.Junctions.TryGetValue(id, out var ja)) continue;
            var jb = want.Junctions[id];
            // ★[검토 1211 H1] 수요 범주가 둘 이상인 절점 — 읽은 수요는 범주의 합인데 EPANET 의 수요 칸은 첫 범주라, 수요를 보내면 «합 + 나머지»로 불어난다
            //   → 범주(있고 없음 · 줄)가 다르거나 수요가 바뀌면 명령으로 못 함(통째로) · 표고만 바뀌면 수요 칸은 «그대로»(*)
            bool multi = has.MultiDemand.Contains(id) || want.MultiDemand.Contains(id);
            if (multi && (has.MultiDemand.Contains(id) != want.MultiDemand.Contains(id)
                || Canon(has.Extras.GetValueOrDefault("DEMANDS|" + id)) != Canon(want.Extras.GetValueOrDefault("DEMANDS|" + id)))) return null;
            bool de = !Eq(ja.Elev, jb.Elev), dd = !EqQ(ja.Demand, jb.Demand);
            if (!de && !dd) continue;
            if (dd && multi) return null;
            // ★[검토 1211 M3] 바뀐 칸만 — 안 바뀐 칸은 «*»(EPANET 은 그 칸을 안 건드림 · 사람이 EPANET 에서 고친 다른 칸을 덮지 않게)
            res.Add($"SETJUNC {id} {(de ? Fmt(jb.Elev) : Keep)} {(dd ? Fmt(jb.Demand) : Keep)}");
        }
        foreach (var (id, a) in has.Pipes)
        {
            if (goneLs.Contains(id)) continue;
            var b = want.Pipes[id];
            bool e1 = a.N1 == b.N1, e2 = a.N2 == b.N2, el = Eq(a.Length, b.Length), ev = SameVerts(Vs(has, id), Vs(want, id), tol);
            bool ed = Eq(a.Dia, b.Dia), er = Eq(a.Rough, b.Rough), eo = Eq(a.Loss, b.Loss), es = string.Equals(a.Status, b.Status, StringComparison.OrdinalIgnoreCase);
            if (e1 && e2 && el && ev && ed && er && eo && es) continue;
            // ★[검토 1211 M3] 바뀐 칸만(안 바뀐 칸 = «*») — 사람이 EPANET 에서 조도를 고쳤는데(아직 안 받음) 캐드는 관경만 바꿨으면 조도는 그대로
            res.Add($"SETPIPE {id} {(e1 ? Keep : b.N1)} {(e2 ? Keep : b.N2)} {(el ? Keep : Fmt(b.Length))} {(ev ? Keep : Verts(Vs(want, id)))} "
                + $"{(ed ? Keep : Fmt(b.Dia))} {(er ? Keep : Fmt(b.Rough))} {(eo ? Keep : Fmt(b.Loss))} {(es ? Keep : b.Status)}");
        }
        foreach (string id in newP)
        {
            var b = want.Pipes[id];
            res.Add($"ADDPIPE {id} {b.N1} {b.N2} {Fmt(b.Length)} {Fmt(b.Dia)} {Fmt(b.Rough)} {Verts(Vs(want, id))} {Fmt(b.Loss)} {b.Status}");
        }
        foreach (string id in goneJ) res.Add("DELNODE " + id);
        return res.Count > max ? null : res;
    }

    /// <summary>★[검토 1211 M3] SETPIPE · SETJUNC 의 «그 칸은 그대로»(EPANET 이 안 건드림). 꺾인 점 칸의 «-»(꺾인 점 없음)와 다르다.</summary>
    public const string Keep = "*";
    private static string Canon(string? s) => s == null ? "" : string.Join(" ", s.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    private static bool SameKeys<T>(IEnumerable<T> a, IEnumerable<T> b) => new HashSet<T>(a).SetEquals(b);
    private static List<P2> Vs(EpaDockInp.Data d, string id) => d.Verts.TryGetValue(id, out var v) ? v : new List<P2>();
    private static bool SameVerts(List<P2> a, List<P2> b, double tol) => a.Count == b.Count && a.Zip(b).All(z => Dist(z.First, z.Second) <= tol);

    /// <summary>나머지 칸 열쇠가 매인 객체(절점 · 선 이름) — 전체 칸이면 null.</summary>
    private static (bool Node, string Id)? ObjOf(string k)
    {
        int b = k.IndexOf('|');
        if (b < 0) return null;
        string head = k[..b], rest = k[(b + 1)..];
        switch (head)
        {
            case "PATTERN": case "QUALITY": case "SOURCES": case "EMITTERS": case "MIXING": case "DEMANDS": return (true, rest);
            case "REACTIONS":
                if (rest.StartsWith("BULK|", StringComparison.Ordinal) || rest.StartsWith("WALL|", StringComparison.Ordinal)) return (false, rest[5..]);
                if (rest.StartsWith("TANK|", StringComparison.Ordinal)) return (true, rest[5..]);
                return null;
            case "DESC": case "TAGS":
                if (rest.Length > 2 && rest[1] == '|') return (rest[0] == 'N', rest[2..]);
                return null;
        }
        return null;
    }

    // ───────────────────────────────────────── 명령 읽기 · 얹기
    /// <summary>명령 한 줄을 읽은 것.</summary>
    public sealed class Cmd
    {
        /// <summary>SETPIPE 의 N1 · N2 · Status 가 «*»(그대로)면 "" · 값 칸이 «*»면 NaN · 꺾인 점이 «*»면 Verts = null.</summary>
        public string Verb = "", Id = "", N1 = "", N2 = "", Base = "";
        public double X, Y;
        /// <summary>값(ADDJUNC: elev · demand · ADDPIPE: len · dia · rough · loss · SETPIPE: len (dia rough loss) · SETJUNC: elev · demand).</summary>
        public double[] V = Array.Empty<double>();
        public string Pattern = "", Status = "";
        public List<P2>? Verts = new();
        public bool Values;
    }

    private static double N(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static double NK(string s) => s == Keep ? double.NaN : N(s);
    private static string SK(string s) => s == Keep ? "" : s;
    private static List<P2> ReadVerts(string s) => s == "-" ? new List<P2>() : s.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(t => { var xy = t.Split(','); return new P2(N(xy[0]), N(xy[1])); }).ToList();

    /// <summary>명령 한 줄 → <see cref="Cmd"/>(틀리면 예외).</summary>
    public static Cmd Parse(string line)
    {
        var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var c = new Cmd { Verb = t[0].ToUpperInvariant(), Id = t.Length > 1 ? t[1] : "" };
        switch (c.Verb)
        {
            case "ADDJUNC":
                c.X = N(t[2]); c.Y = N(t[3]);
                c.V = new[] { N(t[4]), t.Length > 5 ? N(t[5]) : 0 };
                c.Pattern = t.Length > 6 ? t[6] : "";
                break;
            case "ADDPIPE":
                c.N1 = t[2]; c.N2 = t[3];
                c.V = new[] { N(t[4]), N(t[5]), N(t[6]), t.Length > 8 ? N(t[8]) : 0 };
                c.Verts = ReadVerts(t[7]);
                c.Status = t.Length > 9 ? t[9] : "Open";
                break;
            case "SETPIPE":
                if (t.Length is not (6 or 10)) throw new FormatException("SETPIPE 칸 수 틀림");
                c.N1 = SK(t[2]); c.N2 = SK(t[3]);
                c.Values = t.Length > 9;
                c.V = c.Values ? new[] { NK(t[4]), NK(t[6]), NK(t[7]), NK(t[8]) } : new[] { NK(t[4]) };
                c.Verts = t[5] == Keep ? null : ReadVerts(t[5]);
                c.Status = c.Values ? SK(t[9]) : "";
                break;
            case "SETJUNC": c.V = new[] { NK(t[2]), NK(t[3]) }; break;
            case "MOVENODE": c.X = N(t[2]); c.Y = N(t[3]); break;
            case "DELLINK": case "DELNODE": break;
            case "MARK": c.Base = t.Length > 2 ? t[2] : ""; break;
            default: throw new FormatException("모르는 명령: " + c.Verb);
        }
        return c;
    }

    private static string NormStatus(string s) => s.ToUpperInvariant() switch { "CLOSED" => "Closed", "CV" => "CV", _ => "Open" };

    /// <summary>관망 사본(속 목록까지 — 얹기 · 걷어 내기가 원본을 안 건드리게).</summary>
    public static EpaDockInp.Data Clone(EpaDockInp.Data d)
    {
        var c = new EpaDockInp.Data { Units = d.Units };
        foreach (var kv in d.Pipes) c.Pipes[kv.Key] = kv.Value;
        foreach (var kv in d.Junctions) c.Junctions[kv.Key] = kv.Value;
        foreach (var kv in d.Reservoirs) c.Reservoirs[kv.Key] = kv.Value;
        c.Tanks.UnionWith(d.Tanks); c.Pumps.UnionWith(d.Pumps); c.Valves.UnionWith(d.Valves); c.MultiDemand.UnionWith(d.MultiDemand);
        foreach (var kv in d.Coords) c.Coords[kv.Key] = kv.Value;
        foreach (var kv in d.Ends) c.Ends[kv.Key] = kv.Value;
        foreach (var kv in d.TankProps) c.TankProps[kv.Key] = new Dictionary<string, string>(kv.Value);
        foreach (var kv in d.Verts) c.Verts[kv.Key] = new List<P2>(kv.Value);
        foreach (var kv in d.Specials) c.Specials[kv.Key] = kv.Value with { Props = new Dictionary<string, string>(kv.Value.Props) };
        foreach (var kv in d.Curves) c.Curves[kv.Key] = kv.Value.Select(p => (double[])p.Clone()).ToList();
        foreach (var kv in d.Extras) c.Extras[kv.Key] = kv.Value;
        return c;
    }

    private static void DropNode(EpaDockInp.Data d, string id)
    {
        d.Junctions.Remove(id); d.Reservoirs.Remove(id); d.Tanks.Remove(id); d.Coords.Remove(id); d.TankProps.Remove(id); d.MultiDemand.Remove(id);
        foreach (string k in d.Extras.Keys.Where(k => ObjOf(k) is { Node: true } o && o.Id == id).ToList()) d.Extras.Remove(k);
    }

    private static void DropLink(EpaDockInp.Data d, string id)
    {
        d.Pipes.Remove(id); d.Pumps.Remove(id); d.Valves.Remove(id); d.Ends.Remove(id); d.Verts.Remove(id); d.Specials.Remove(id);
        foreach (string k in d.Extras.Keys.Where(k => ObjOf(k) is { Node: false } o && o.Id == id).ToList()) d.Extras.Remove(k);
    }

    private static void SetVerts(EpaDockInp.Data d, string id, List<P2> v) { if (v.Count > 0) d.Verts[id] = new List<P2>(v); else d.Verts.Remove(id); }

    /// <summary>has 에 명령을 얹은 사본 — EPANET 이 그 묶음을 받은 뒤 가질 관망(캐드 쪽 셈 · MARK 는 안 봄).</summary>
    public static EpaDockInp.Data Apply(EpaDockInp.Data has, IEnumerable<string> cmds)
    {
        var d = Clone(has);
        foreach (string line in cmds)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            ApplyOne(d, Parse(line));
        }
        return d;
    }

    private static double Or(double v, double keep) => double.IsNaN(v) ? keep : v;
    private static string Or(string v, string keep) => v.Length == 0 ? keep : v;

    /// <summary>명령 하나를 그 자리에서 얹는다(«*» 칸은 그대로).</summary>
    private static void ApplyOne(EpaDockInp.Data d, Cmd c)
    {
        switch (c.Verb)
        {
            case "ADDJUNC":
                d.Junctions[c.Id] = new EpaDockInp.Junction(c.Id, c.V[0], c.V[1]);
                d.Coords[c.Id] = new P2(c.X, c.Y);
                if (c.Pattern.Length > 0) d.Extras["PATTERN|" + c.Id] = c.Pattern;
                break;
            case "ADDPIPE":
                d.Pipes[c.Id] = new EpaDockInp.Pipe(c.Id, c.N1, c.N2, c.V[0], c.V[1], c.V[2], c.V[3], NormStatus(c.Status));
                d.Ends[c.Id] = (c.N1, c.N2);
                SetVerts(d, c.Id, c.Verts!);
                break;
            case "SETPIPE":
            {
                var a = d.Pipes[c.Id];
                a = a with { N1 = Or(c.N1, a.N1), N2 = Or(c.N2, a.N2), Length = Or(c.V[0], a.Length) };
                if (c.Values) a = a with { Dia = Or(c.V[1], a.Dia), Rough = Or(c.V[2], a.Rough), Loss = Or(c.V[3], a.Loss), Status = c.Status.Length == 0 ? a.Status : NormStatus(c.Status) };
                d.Pipes[c.Id] = a;
                d.Ends[c.Id] = (a.N1, a.N2);
                if (c.Verts != null) SetVerts(d, c.Id, c.Verts);
                break;
            }
            case "SETJUNC": { var j = d.Junctions[c.Id]; d.Junctions[c.Id] = j with { Elev = Or(c.V[0], j.Elev), Demand = Or(c.V[1], j.Demand) }; break; }
            case "MOVENODE": d.Coords[c.Id] = new P2(c.X, c.Y); break;
            case "DELLINK": DropLink(d, c.Id); break;
            case "DELNODE": DropNode(d, c.Id); break;
        }
    }

    /// <summary>
    /// ★[검토 1211 M2] 묶음을 EPANET(DhEdit.pas Check)과 같은 규칙으로 미리 견줌 — has 위에서 차례로: 더할 이름이 이미 있음(절점끼리 · 선끼리 · 대소문자 무관) ·
    /// 고칠 관 · 절점이 없음 · 끝 절점이 없음 · 양 끝이 같음 · 지울 절점에 링크가 남음 · 수요 범주가 여럿인 절점의 수요. 돌려줌 = null(됨) · «n번째 줄 — 까닭».
    /// 캐드는 보내기 전에 이것으로 걸러(틀린 묶음은 보내지 않고 통째로) · 화면 없는 시험의 «EPANET» 흉내도 이것으로 거절한다.
    /// </summary>
    public static string? Check(EpaDockInp.Data has, IReadOnlyList<string> cmds)
    {
        var d = Clone(has);
        var nodes = new HashSet<string>(d.NodeIds, StringComparer.OrdinalIgnoreCase);
        var links = new HashSet<string>(d.LinkIds, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cmds.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(cmds[i])) continue;
            Cmd c;
            try { c = Parse(cmds[i]); } catch (Exception ex) { return $"{i + 1}번째 줄 — 못 읽음({ex.Message})"; }
            string? why = null;
            switch (c.Verb)
            {
                case "ADDJUNC": if (!nodes.Add(c.Id)) why = "절점 이름 있음: " + c.Id; break;
                case "ADDPIPE":
                case "SETPIPE":
                {
                    if (c.Verb == "ADDPIPE" && links.Contains(c.Id)) { why = "링크 이름 있음: " + c.Id; break; }
                    if (c.Verb == "SETPIPE" && !d.Pipes.ContainsKey(c.Id)) { why = "관 없음: " + c.Id; break; }
                    var cur = d.Pipes.TryGetValue(c.Id, out var cp) ? cp : null;
                    string n1 = c.N1.Length > 0 ? c.N1 : cur?.N1 ?? "", n2 = c.N2.Length > 0 ? c.N2 : cur?.N2 ?? "";
                    if (!nodes.Contains(n1)) why = "절점 없음: " + n1;
                    else if (!nodes.Contains(n2)) why = "절점 없음: " + n2;
                    else if (string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase)) why = "양 끝이 같음: " + c.Id;
                    else if (c.Verb == "ADDPIPE") links.Add(c.Id);
                    break;
                }
                case "SETJUNC":
                    if (!d.Junctions.ContainsKey(c.Id)) why = "절점 없음: " + c.Id;
                    else if (!double.IsNaN(c.V[1]) && d.MultiDemand.Contains(c.Id)) why = "수요 범주 여럿: " + c.Id;
                    break;
                case "MOVENODE": if (!nodes.Contains(c.Id)) why = "절점 없음: " + c.Id; break;
                case "DELLINK": if (!links.Remove(c.Id)) why = "링크 없음: " + c.Id; break;
                case "DELNODE":
                    if (!nodes.Contains(c.Id)) why = "절점 없음: " + c.Id;
                    else if (d.Ends.FirstOrDefault(kv => string.Equals(kv.Value.N1, c.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(kv.Value.N2, c.Id, StringComparison.OrdinalIgnoreCase)).Key is string at)
                        why = "절점에 링크가 붙어 있음: " + c.Id + " — " + at;
                    else nodes.Remove(c.Id);
                    break;
            }
            if (why != null) return $"{i + 1}번째 줄 — {why}";
            ApplyOne(d, c);
        }
        return null;
    }

    /// <summary>
    /// ★[검토 1211 M1] 받은 EXPORT(EPANET 은 좌표 · 꺾인 점을 지도 자릿수 — 처음 3자리 — 로 반올림해 씀)의 좌표를 그 앞에 EPANET 이 가졌던 정밀 좌표(reference)로 맞춘 사본 —
    /// 허용차(tol — 받기의 ShapeTol) 안이면 안 옮긴 것(EPANET 안의 값은 보낸 그대로 정밀). «EPANET 이 가진 것»을 이것으로 두면 다음 견줌이 반올림을 «옮김»으로 안 봄
    /// (전: 절점의 약 1/5 이 MOVENODE → 600줄 넘어 통째로).
    /// </summary>
    public static EpaDockInp.Data Snap(EpaDockInp.Data back, EpaDockInp.Data? reference, double tol)
    {
        if (reference == null) return back;
        var c = Clone(back);
        foreach (var (id, q) in back.Coords) if (reference.Coords.TryGetValue(id, out var r) && Dist(q, r) <= tol) c.Coords[id] = r;
        foreach (var (id, v) in back.Verts) if (reference.Verts.TryGetValue(id, out var rv) && SameVerts(v, rv, tol)) c.Verts[id] = new List<P2>(rv);
        return c;
    }

    /// <summary>
    /// EPANET 이 임시 묶음(cmds — pre 위에 얹어 post 가 된 것)을 가진 채 쓴 관망(back)에서 그 묶음을 걷어 낸 것 — «묶음이 없었다면 EPANET 이 가졌을 것 + 사람이 고친 것».
    /// 묶음이 더한 것은 빼고 · 지운 것은 pre 에서 되살리고 · 바꾼 칸은 사람이 그 칸을 안 고쳤으면(back = post) pre 값으로(고쳤으면 사람 값 그대로).
    /// 받기(Pull)가 임시 이름(~)의 관 · 절점을 «EPANET 에서 더함»으로 보아 캐드에 선을 또 그리지 않게.
    /// </summary>
    /// <param name="tol">자리가 «안 옮김»인 거리 — EPANET 은 좌표를 지도 자릿수로 반올림해 쓴다(받기의 ShapeTol).</param>
    public static EpaDockInp.Data Unapply(EpaDockInp.Data back, EpaDockInp.Data pre, EpaDockInp.Data post, IReadOnlyList<string> cmds, double tol = 1e-6)
    {
        var d = Clone(back);
        bool Eq(double a, double b) => Math.Abs(a - b) <= Math.Max(1e-9, Math.Abs(a) * 1e-9);      // 값은 보낸 글 그대로 돌아옴
        for (int i = cmds.Count - 1; i >= 0; i--)
        {
            if (string.IsNullOrWhiteSpace(cmds[i])) continue;
            var c = Parse(cmds[i]);
            switch (c.Verb)
            {
                case "ADDJUNC": DropNode(d, c.Id); break;
                case "ADDPIPE": DropLink(d, c.Id); break;
                case "SETPIPE":
                {
                    // 묶음이 바꾼 칸만(«*» 칸은 사람 것 그대로) — 양 끝 · 꺾인 점은 바탕으로 · 길이 · 값은 사람이 안 고쳤으면(back = post) 바탕으로
                    if (!d.Pipes.TryGetValue(c.Id, out var b) || !pre.Pipes.TryGetValue(c.Id, out var a) || !post.Pipes.TryGetValue(c.Id, out var p)) break;
                    b = b with
                    {
                        N1 = c.N1.Length > 0 ? a.N1 : b.N1, N2 = c.N2.Length > 0 ? a.N2 : b.N2,
                        Length = !double.IsNaN(c.V[0]) && Eq(b.Length, p.Length) ? a.Length : b.Length,
                    };
                    if (c.Values)
                        b = b with
                        {
                            Dia = !double.IsNaN(c.V[1]) && Eq(b.Dia, p.Dia) ? a.Dia : b.Dia, Rough = !double.IsNaN(c.V[2]) && Eq(b.Rough, p.Rough) ? a.Rough : b.Rough,
                            Loss = !double.IsNaN(c.V[3]) && Eq(b.Loss, p.Loss) ? a.Loss : b.Loss, Status = c.Status.Length > 0 && b.Status == p.Status ? a.Status : b.Status,
                        };
                    d.Pipes[c.Id] = b;
                    d.Ends[c.Id] = (b.N1, b.N2);
                    if (c.Verts != null) SetVerts(d, c.Id, Vs(pre, c.Id));
                    break;
                }
                case "SETJUNC":
                {
                    if (!d.Junctions.TryGetValue(c.Id, out var b) || !pre.Junctions.TryGetValue(c.Id, out var a) || !post.Junctions.TryGetValue(c.Id, out var p)) break;
                    d.Junctions[c.Id] = b with
                    {
                        Elev = !double.IsNaN(c.V[0]) && Eq(b.Elev, p.Elev) ? a.Elev : b.Elev,
                        Demand = !double.IsNaN(c.V[1]) && Eq(b.Demand, p.Demand) ? a.Demand : b.Demand,
                    };
                    break;
                }
                case "MOVENODE":
                    if (d.Coords.TryGetValue(c.Id, out var qb) && post.Coords.TryGetValue(c.Id, out var qp) && pre.Coords.TryGetValue(c.Id, out var qa) && Dist(qb, qp) <= tol) d.Coords[c.Id] = qa;
                    break;
                case "DELLINK":
                    if (!d.Ends.ContainsKey(c.Id) && pre.Pipes.TryGetValue(c.Id, out var pp))
                    {
                        d.Pipes[c.Id] = pp; d.Ends[c.Id] = (pp.N1, pp.N2); SetVerts(d, c.Id, Vs(pre, c.Id));
                        foreach (var kv in pre.Extras.Where(kv => ObjOf(kv.Key) is { Node: false } o && o.Id == c.Id)) d.Extras[kv.Key] = kv.Value;
                    }
                    break;
                case "DELNODE":
                    if (!d.Junctions.ContainsKey(c.Id) && pre.Junctions.TryGetValue(c.Id, out var pj))
                    {
                        d.Junctions[c.Id] = pj;
                        if (pre.Coords.TryGetValue(c.Id, out var pq)) d.Coords[c.Id] = pq;
                        foreach (var kv in pre.Extras.Where(kv => ObjOf(kv.Key) is { Node: true } o && o.Id == c.Id)) d.Extras[kv.Key] = kv.Value;
                    }
                    break;
            }
        }
        return d;
    }

    /// <summary>임시 이름(새 선 어림이 붙인 «~…»)인가.</summary>
    public static bool IsTmp(string id) => id.StartsWith(TmpHead, StringComparison.Ordinal);

    /// <summary>
    /// ★[검토 1211 ③ «임시 이름이 캐드로 되돌아오면 안 됨»] 임시 묶음이 얹힌 채 EPANET 에서 사람이 임시 객체를 고친 곳 수 — 지움 · 옮김 · 값 · 양 끝 · 꺾인 점,
    /// 그리고 어림이 나눈 진짜 관의 모양(양 끝 · 길이 · 꺾인 점). 이 고침은 받지 않는다(받기가 걷어 냄 · 알림에 이 수).
    /// </summary>
    public static int TmpEdits(EpaDockInp.Data back, EpaDockInp.Data post, IReadOnlyList<string> cmds, double tol)
    {
        bool Eq(double a, double b) => Math.Abs(a - b) <= Math.Max(1e-9, Math.Abs(a) * 1e-9);
        int n = 0;
        foreach (string id in post.Junctions.Keys.Where(IsTmp))
        {
            if (!back.Junctions.TryGetValue(id, out var b)) { n++; continue; }
            var a = post.Junctions[id];
            bool moved = post.Coords.TryGetValue(id, out var qa) && back.Coords.TryGetValue(id, out var qb) && Dist(qa, qb) > tol;
            if (moved || !Eq(a.Elev, b.Elev) || !Eq(a.Demand, b.Demand)) n++;
        }
        var split = new HashSet<string>(cmds.Where(c => c.StartsWith("SETPIPE ", StringComparison.Ordinal)).Select(c => Parse(c).Id));
        foreach (var (id, a) in post.Pipes)
        {
            bool tmp = IsTmp(id);
            if (!tmp && !split.Contains(id)) continue;
            if (!back.Pipes.TryGetValue(id, out var b)) { if (tmp) n++; continue; }
            bool vals = tmp && (!Eq(a.Dia, b.Dia) || !Eq(a.Rough, b.Rough) || !Eq(a.Loss, b.Loss) || a.Status != b.Status);
            bool shape = a.N1 != b.N1 || a.N2 != b.N2 || !Eq(a.Length, b.Length) || !SameVerts(Vs(post, id), Vs(back, id), tol);
            if (vals || shape) n++;
        }
        return n;
    }

    /// <summary>
    /// ★[검토 1211 ③] 걷어 낸 관망(un — <see cref="Unapply"/>)에서 임시 객체에 매인 것을 뺀다 — 묶음 바탕(pre)에 없는 것 가운데
    /// (가) 이름이 «~» 이거나 임시 절점 자리(tol 안)의 절점 = EPANET 에서 이름만 바꾼 임시 절점 → 뺌
    /// (나) 없는 절점에 이은 링크 — 새 링크(이름 바꾼 임시 관 · 임시 절점에 이은 관 · 펌프 · 밸브)는 뺌 · 바탕에 있던 링크(양 끝을 임시 절점으로 바꿈)는 바탕 모양으로.
    /// 임시 이름 · 그 이름이 바뀐 것이 «EPANET 에서 더함»으로 캐드에 들어가지 않게. 돌려줌 = 뺀 · 되돌린 수(알림).
    /// </summary>
    public static int DropTmpTouched(EpaDockInp.Data un, EpaDockInp.Data pre, EpaDockInp.Data post, double tol)
    {
        int n = 0;
        var tmpAt = post.Coords.Where(kv => IsTmp(kv.Key)).Select(kv => kv.Value).ToList();
        var preNodes = new HashSet<string>(pre.NodeIds);
        foreach (string id in un.NodeIds.ToList())
        {
            if (preNodes.Contains(id)) continue;
            if (IsTmp(id) || un.Coords.TryGetValue(id, out var q) && tmpAt.Any(t => Dist(t, q) <= tol)) { DropNode(un, id); n++; }
        }
        var nodes = new HashSet<string>(un.NodeIds);
        foreach (string id in un.LinkIds.ToList())
        {
            bool ok = !IsTmp(id) && un.Ends.TryGetValue(id, out var e) && nodes.Contains(e.N1) && nodes.Contains(e.N2);
            if (ok) continue;
            n++;
            if (!IsTmp(id) && pre.Ends.TryGetValue(id, out var pe) && nodes.Contains(pe.N1) && nodes.Contains(pe.N2))
            {
                un.Ends[id] = pe;
                if (un.Pipes.TryGetValue(id, out var up) && pre.Pipes.TryGetValue(id, out var pp)) un.Pipes[id] = up with { N1 = pp.N1, N2 = pp.N2, Length = pp.Length };
                SetVerts(un, id, Vs(pre, id));
            }
            else DropLink(un, id);
        }
        return n;
    }

    // ───────────────────────────────────────── 새 선 어림(임시 이름)
    /// <summary>새 선 어림의 결과 — 보낼 명령 · 얹은 관망 · 센 것.</summary>
    public sealed class SketchResult
    {
        public List<string> Cmds { get; } = new();
        public EpaDockInp.Data Post { get; set; } = new();
        public int Pipes, Nodes, Splits;
        /// <summary>나눠 생긴 뒤 토막(임시 이름) → 나뉜 관(앞 토막 이름) — 그 원본(도면 선 · SHP)을 물려받는다(만든 차례).</summary>
        public Dictionary<string, string> Parent { get; } = new();
        /// <summary>새로 그린 선의 관(임시 이름) — 사람의 도면 선 그대로.</summary>
        public List<string> NewPipes { get; } = new();
    }

    /// <summary>
    /// 새로 그린 선들(lines — 꺾은선)을 EPANET 이 가진 관망(has)에 바로 얹을 명령으로 어림한다(임시 이름 «~N1» · «~P1»).
    /// 선 끝마다: 절점 자리(tol 안)면 그 절점 · split 이고 관 가운데(tol 안)면 그 관을 거기서 나눔(앞 토막 = 그 이름 · 뒤 토막 = 임시 이름 · 값은 그 관 것) ·
    /// 아니면 그 끝에 새 절점(표고 = 이어진 절점 것 · 나눈 자리는 양 끝 사이 비례). 새 관 = 선 그대로(꺾인 점 · 길이) · 관경 dia · 조도 rough.
    /// 이름 · 표고 · 정확한 이음은 뒤의 온전한 보내기가 <see cref="Commands"/> 로 바로잡는다. 넣을 것이 없으면 null.
    /// </summary>
    public static SketchResult? Sketch(EpaDockInp.Data has, IEnumerable<IReadOnlyList<P2>> lines, double tol, bool split, double dia, double rough, ref int seq)
    {
        var d = Clone(has);
        var r = new SketchResult();
        var used = new HashSet<string>(d.NodeIds.Concat(d.LinkIds), StringComparer.OrdinalIgnoreCase);
        int s = seq;
        string NewId(string kind) { string id; do id = TmpHead + kind + (++s).ToString(CultureInfo.InvariantCulture); while (!used.Add(id)); return id; }
        double ElevOf(string id) => d.Junctions.TryGetValue(id, out var j) ? j.Elev : d.Reservoirs.TryGetValue(id, out double h) ? h : 0;
        List<P2> PathOf(string pid)
        {
            var p = d.Pipes[pid];
            var pts = new List<P2> { d.Coords[p.N1] };
            pts.AddRange(Vs(d, pid));
            pts.Add(d.Coords[p.N2]);
            return pts;
        }
        string? NodeAt(P2 q)
        {
            string? best = null; double bd = tol;
            foreach (var (id, c) in d.Coords) { double dd = Dist(c, q); if (dd <= bd) { bd = dd; best = id; } }
            return best;
        }
        // 관 가운데에 닿은 자리 — (관, 꺾은선 위 점, 그 앞 꼭짓점 차례, 시작에서 거리)
        (string Id, P2 At, int Seg, double Along)? PipeAt(P2 q)
        {
            (string, P2, int, double)? best = null; double bd = tol;
            foreach (string pid in d.Pipes.Keys)
            {
                var p = d.Pipes[pid];
                if (!d.Coords.ContainsKey(p.N1) || !d.Coords.ContainsKey(p.N2)) continue;
                var pts = PathOf(pid);
                double run = 0;
                for (int k = 0; k + 1 < pts.Count; k++)
                {
                    P2 a = pts[k], b = pts[k + 1];
                    double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy, seg = Math.Sqrt(l2);
                    double t = l2 > 0 ? Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy) / l2, 0, 1) : 0;
                    var at = new P2(a.X + t * dx, a.Y + t * dy);
                    double dd = Dist(at, q);
                    if (dd <= bd) { bd = dd; best = (pid, at, k, run + t * seg); }
                    run += seg;
                }
            }
            return best;
        }
        string EndNode(P2 q, string? other)
        {
            if (NodeAt(q) is string n) return n;
            if (split && PipeAt(q) is { } hit)
            {
                var (pid, at, seg, along) = hit;
                var p = d.Pipes[pid];
                var pts = PathOf(pid);
                double total = 0; for (int k = 0; k + 1 < pts.Count; k++) total += Dist(pts[k], pts[k + 1]);
                // 끝 가까이(tol 안)면 그 끝 절점(위 NodeAt 이 못 찾은 작은 어긋남)
                if (Dist(at, pts[0]) <= tol) return p.N1;
                if (Dist(at, pts[^1]) <= tol) return p.N2;
                double frac = total > 0 ? along / total : 0.5;
                string nid = NewId("N");
                double z = ElevOf(p.N1) + (ElevOf(p.N2) - ElevOf(p.N1)) * frac;
                r.Cmds.Add($"ADDJUNC {nid} {Fmt(at.X)} {Fmt(at.Y)} {Fmt(Math.Round(z, 3))} 0");
                d.Junctions[nid] = new EpaDockInp.Junction(nid, Math.Round(z, 3), 0); d.Coords[nid] = at;
                var front = pts.Skip(1).Take(seg).ToList();                    // 앞 토막의 꺾인 점(시작 다음 ~ 나눈 자리 앞)
                var back = pts.Skip(seg + 1).Take(pts.Count - seg - 2).ToList();     // 뒤 토막의 꺾인 점(나눈 자리 뒤 ~ 끝 앞)
                double l1 = p.Length * frac, l2 = p.Length - l1;
                r.Cmds.Add($"SETPIPE {pid} {p.N1} {nid} {Fmt(Math.Round(l1, 3))} {Verts(front)}");
                d.Pipes[pid] = p with { N2 = nid, Length = Math.Round(l1, 3) }; d.Ends[pid] = (p.N1, nid); SetVerts(d, pid, front);
                string tid = NewId("P");
                r.Cmds.Add($"ADDPIPE {tid} {nid} {p.N2} {Fmt(Math.Round(l2, 3))} {Fmt(p.Dia)} {Fmt(p.Rough)} {Verts(back)} {Fmt(p.Loss)} {p.Status}");
                d.Pipes[tid] = new EpaDockInp.Pipe(tid, nid, p.N2, Math.Round(l2, 3), p.Dia, p.Rough, p.Loss, p.Status); d.Ends[tid] = (nid, p.N2); SetVerts(d, tid, back);
                r.Parent[tid] = pid;
                r.Nodes++; r.Splits++;
                return nid;
            }
            string fid = NewId("N");
            double fz = other != null ? ElevOf(other) : 0;
            r.Cmds.Add($"ADDJUNC {fid} {Fmt(q.X)} {Fmt(q.Y)} {Fmt(fz)} 0");
            d.Junctions[fid] = new EpaDockInp.Junction(fid, fz, 0); d.Coords[fid] = q;
            r.Nodes++;
            return fid;
        }
        foreach (var line in lines)
        {
            if (line == null || line.Count < 2) continue;
            P2 a = line[0], b = line[^1];
            if (Dist(a, b) <= tol) continue;      // 닫힌 선 · 점 — 관이 아님
            string? na0 = NodeAt(a), nb0 = NodeAt(b);
            string n1 = EndNode(a, nb0);
            string n2 = EndNode(b, n1);
            if (n1 == n2) continue;
            var inner = line.Skip(1).Take(line.Count - 2).ToList();
            double len = 0; for (int k = 0; k + 1 < line.Count; k++) len += Dist(line[k], line[k + 1]);
            string pid = NewId("P");
            r.Cmds.Add($"ADDPIPE {pid} {n1} {n2} {Fmt(Math.Round(len, 3))} {Fmt(dia)} {Fmt(rough)} {Verts(inner)} 0 Open");
            d.Pipes[pid] = new EpaDockInp.Pipe(pid, n1, n2, Math.Round(len, 3), dia, rough, 0, "Open"); d.Ends[pid] = (n1, n2); SetVerts(d, pid, inner);
            r.NewPipes.Add(pid);
            r.Pipes++;
        }
        if (r.Cmds.Count == 0) return null;
        seq = s;
        r.Post = d;
        return r;
    }
}
