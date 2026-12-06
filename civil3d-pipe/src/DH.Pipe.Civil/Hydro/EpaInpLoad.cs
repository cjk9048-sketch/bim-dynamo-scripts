using System.IO;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1206 «도킹팝업에 inp파일부르기기능넣어줘 inp부르면 관망도로 들어오게» · 관망이 이미 있으면 «더하기»(JACK 고름)]
/// [INP 불러오기](DHEPADOCKLOAD) — EPANET 파일(.inp · .net)을 읽어 이 도면의 관망에 더한다(지금 관망은 비우지 않음). 읽기 = 캐드 EPANET 모드의 Open 과 같은 엔진(EpaNetBridge).
///  · 관 = 파일 이름의 새 레이어에 폴리선 하나씩(꺾인 점 포함) — 설계 평면선과 같은 관(원본 «DWG:손잡이» · 모양 지문) · 관경 · 조도 · 부손실 · 상태 · 설명 · 꼬리표 ·
///    길이(파일의 길이가 모양 길이와 다르면 넣은 길이로)
///  · 절점 = 표고 · 수요(L/s) · 패턴 … 넣은 값 · 배수지 · 탱크 = 공급 점 · 펌프 · 밸브 = 두 절점 사이 토막 + 기호 블록(PumpBlocks)
///  · 빈 관망이면 파일의 옵션 · 제목 · 메모 · 지도 위 글을 받고, 아니면 지금 옵션 그대로 — 흐름 단위가 다르면 곡선 · FCV 설정 · 방출 계수를 지금 단위로(수요는 늘 L/s) ·
///    손실 공식이 다르면 알림(조도는 파일 값 그대로)
///  · 이름이 겹치면(관 · 절점 · 패턴 · 곡선 · 규칙) 새 이름 — 제어 · 규칙 글 · 펌프 · 밸브 · 절점 값의 이름도 같이 고침
///  · 지금 관망의 절점과 같은 자리(오차범위)의 절점 = 그 절점에 이음(값 · 이름은 지금 것) · 관 가운데에 닿은 끝은 자동 분할이 자름(연동 · 자동 분할 켬)
///  · 좌표가 없는 절점이 있으면 못 불러옴(까닭)
/// 한 트랜잭션(레이어 · 선 · 블록 · 관 자료 저장) = U 한 번.
/// </summary>
internal static class EpaInpLoad
{
    internal sealed class Result
    {
        public int Pipes, Specials, Nodes, Sources, Joined, Renamed;
        public string Layer = "";
        public bool Empty;
        public List<string> Notes = new();
        public Extents3d? Ext;
        public long Ms;
    }

    /// <summary>INP 글에서 [COORDINATES] 에 자리가 있는 절점 이름.</summary>
    private static HashSet<string> CoordIds(string text)
    {
        var ids = new HashSet<string>();
        bool on = false;
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string l = raw;
            int sc = l.IndexOf(';');
            if (sc >= 0) l = l[..sc];
            l = l.Trim();
            if (l.Length == 0) continue;
            if (l.StartsWith('[')) { on = l.StartsWith("[COORD", StringComparison.OrdinalIgnoreCase); continue; }
            if (!on) continue;
            var t = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length >= 3) ids.Add(t[0]);
        }
        return ids;
    }

    /// <summary>파일 이름 → 캐드 레이어 이름(못 쓰는 글자는 «_»).</summary>
    internal static string LayerOf(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).Trim();
        name = Regex.Replace(name, @"[<>/\\"":;?*|,=`]", "_");
        if (name.Length == 0) name = "INP";
        if (name.Length > 200) name = name[..200];
        try { SymbolUtilityServices.ValidateSymbolName(name, false); }
        catch { name = Regex.Replace(name, @"[^\w\-. 가-힣]", "_"); }
        return name;
    }

    /// <summary>
    /// 제어 · 규칙 글의 이름을 바꿈 — 앞 낱말(LINK · PIPE · PUMP · VALVE = 선 · NODE · JUNCTION · RESERVOIR · TANK = 절점)로 어느 이름인지 가리고 한 번에 바꿈
    /// (절점 «1»과 관 «1»이 따로 바뀌어도 · «P1 → P1_2» 와 «P1_2 → P1_2_2» 가 겹쳐 두 번 바뀌지 않게).
    /// </summary>
    private static string Fix(string text, Dictionary<string, string> nodes, Dictionary<string, string> links)
    {
        if (nodes.Count + links.Count == 0 || text.Length == 0) return text;
        return Regex.Replace(text, @"(?<=^|\s)(LINK|PIPE|PUMP|VALVE|NODE|JUNCTION|RESERVOIR|TANK)(\s+)(\S+)", m =>
        {
            bool node = m.Groups[1].Value.ToUpperInvariant() is "NODE" or "JUNCTION" or "RESERVOIR" or "TANK";
            return (node ? nodes : links).TryGetValue(m.Groups[3].Value, out var neo) ? m.Groups[1].Value + m.Groups[2].Value + neo : m.Value;
        }, RegexOptions.IgnoreCase | RegexOptions.Multiline);
    }

    internal static Result Load(Document doc, string path)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var db = doc.Database;
        var res = new Result();
        byte[] bytes = File.ReadAllBytes(path);
        EpaNetFile f;
        HashSet<string>? xy = null;
        bool net = true;
        try { f = EpaNetFile.Read(bytes); }
        catch (InvalidDataException)
        {
            net = false;
            string text = EpaFiles.DecodeText(bytes);
            f = EpaNetBridge.ReadInp(text);
            xy = CoordIds(text);
        }
        var allNodes = f.Junctions.Concat(f.Reservoirs).Concat(f.Tanks).ToList();
        if (allNodes.Count == 0) throw new InvalidDataException("EPANET 의 .inp · .net 파일이 아님(절점 없음)");
        var noXy = allNodes.Where(n => xy != null ? !xy.Contains(n.Id) : double.IsNaN(n.X) || Math.Abs(n.X) > 1e9 || Math.Abs(n.Y) > 1e9).Select(n => n.Id).ToList();
        if (noXy.Count > 0)
            throw new InvalidDataException($"좌표([COORDINATES])가 없는 절점 {noXy.Count}개(예: {string.Join(", ", noXy.Take(3))}) — 관망도에 놓을 자리가 없어 못 불러옴(EPANET 에서 자리를 정해 저장한 뒤 다시)");
        var im = EpaNetBridge.ToImport(f);
        res.Notes.AddRange(im.Notes);

        var p = HydroOps.Load(db, saveSynced: false);
        p.ToRaw();
        double tol = Math.Max(p.Options.Tol, 1e-6);
        // 빈 관망 = 관 자료(관 · 펌프 · 밸브) · 공급 점 · 홀로 절점이 없고 해석에 넣는 설계 노선도 없음
        bool empty = p.Pipes.Count == 0 && p.Sources.Count == 0 && p.Loose.Count == 0 && !(p.IncludeRoutes && HydroOps.RoutePipes(db).Count > 0);
        res.Empty = empty;
        var o = im.Options;

        // ── 단위 · 옵션: 빈 관망 = 파일의 것 · 아니면 지금 것(흐름 단위가 다르면 파일의 흐름 값을 지금 단위로)
        double qk = 1;
        if (empty)
        {
            // 살아 있는 객체가 없음 → 지운 것의 이름표 · 넣은 값 · 제어 · 규칙 · 같은 이름의 패턴 · 곡선은 파일의 것으로(다 지우고 다시 불러도 «_2» 이름이 안 생기게)
            foreach (string k in p.Names.Map.Keys.ToList()) p.Names.Forget(k);
            p.Edits.Pipes.Clear(); p.Edits.Nodes.Clear();
            p.Controls = ""; p.Rules = "";
            var filePat = new HashSet<string>(im.Patterns.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            var fileCurve = new HashSet<string>(im.Curves.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
            p.Patterns.RemoveAll(x => filePat.Contains(x.Id)); p.Curves.RemoveAll(x => fileCurve.Contains(x.Id));
            p.Hydro = o;
            p.Title = f.Title.Trim(); p.Notes = string.Join("\n", f.Notes);
            p.Names.Epanet = true;
            if (net) { for (int i = 0; i < 6 && i < f.IdPrefix.Length; i++) p.Names.Prefix[i] = f.IdPrefix[i] ?? ""; p.Names.Increment = Math.Max(1, f.IdIncrement); }
            foreach (var lb in f.Labels)
                p.Labels.Add(new EpaLabel { Text = lb.Text, X = lb.X, Y = lb.Y, Anchor = lb.Anchor, FontSize = Math.Clamp(lb.FontSize, 4, 40), MeterType = lb.MeterType == 1 ? "Node" : lb.MeterType == 2 ? "Link" : "None", MeterId = lb.MeterId });
        }
        else
        {
            string cu = p.Hydro.FlowUnits, fu = o.FlowUnits;
            if (!string.Equals(cu, fu, StringComparison.OrdinalIgnoreCase))
            {
                qk = HydroOptions.PerLps(cu) / HydroOptions.PerLps(fu);
                res.Notes.Add($"흐름 단위가 다름(파일 {fu} · 지금 {cu}) → 곡선 · FCV 설정 · 방출 계수를 {cu} 로 바꿈(수요는 L/s 로 같음)");
            }
            if (!string.Equals(p.Hydro.Headloss, o.Headloss, StringComparison.OrdinalIgnoreCase))
                res.Notes.Add($"⚠ 손실 공식이 다름(파일 {o.Headloss} · 지금 {p.Hydro.Headloss}) — 더한 관의 조도는 파일 값 그대로(지금 공식에 맞게 고칠 것)");
            if (p.Labels.Count == 0 && f.Labels.Count > 0) res.Notes.Add($"지도 위 글 {f.Labels.Count}개는 안 더함(빈 관망일 때만)");
        }
        string Q(string v)
        {
            if (Math.Abs(qk - 1) < 1e-12 || v.Trim().Length == 0) return v;
            return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d)
                ? (d * qk).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : v;
        }

        // ── 이름 — 지금 관망의 이름(이름 책 · 보낸 관망 · 옛 자료의 안쪽 이름)과 겹치면 새 이름
        //   (빈 관망이면 겹칠 것이 없음 — 위에서 옛 이름표를 비움)
        var usedLinks = new HashSet<string>(); var usedNodes = new HashSet<string>();
        if (!empty)
        {
            foreach (var (k, v) in p.Names.Map) if (v.Length > 0) (k.StartsWith("N", StringComparison.Ordinal) ? usedNodes : usedLinks).Add(v);
            if (EpaDockLink.Cur is { } cur && ReferenceEquals(EpaDockLink.Doc, doc))
            {
                foreach (var l in cur.Links) usedLinks.Add(l.Id);
                foreach (var n in cur.Nodes) usedNodes.Add(n.Id);
            }
            if (!p.Names.Epanet)
            {
                foreach (var q in p.Pipes) if (q.Uid.Length > 0) usedLinks.Add(p.Names.Of("P" + q.Uid));
                foreach (var m in p.Book.Marks) usedNodes.Add(p.Names.Of("N" + m.N));
            }
            foreach (var s0 in p.Sources) if (s0.Label.Length > 0) usedNodes.Add(s0.Label);
            usedNodes.UnionWith(p.Edits.Nodes.Keys); usedLinks.UnionWith(p.Edits.Pipes.Keys);      // 지금 넣은 값의 이름도(이름표가 없는 옛 자료 · 덮어쓰지 않게)
        }
        var nodeRen = new Dictionary<string, string>(); var linkRen = new Dictionary<string, string>();
        var patRen = new Dictionary<string, string>(); var curveRen = new Dictionary<string, string>();
        // ★[검토 1206 L6] 기본 수요 패턴(암묵) — EPANET 규칙: 옵션 «Pattern» · 없으면 «1» · 그것도 없으면 없음. 관망이 있는 도면에 더하면 옵션은 지금 것이므로
        //   파일에서 패턴을 안 적은 절점에 파일의 기본 패턴을 명시로 붙인다(수리가 파일과 같게 · 이름이 겹쳐 바뀌면 바뀐 이름 — 아래 Pat). 파일 패턴을 더하기 전에 셈.
        string DefPat(string opt, IEnumerable<HydroPattern> pats)
        {
            var ids = pats.Select(x => x.Id).ToList();
            return ids.FirstOrDefault(x => opt.Length > 0 && string.Equals(x, opt, StringComparison.OrdinalIgnoreCase)) ?? ids.FirstOrDefault(x => x == "1") ?? "";
        }
        string fileDef = empty ? "" : DefPat((o.Extra.GetValueOrDefault("Default Pattern") ?? "").Trim(), im.Patterns);
        string curDef = empty ? "" : DefPat((p.Hydro.Extra.GetValueOrDefault("Default Pattern") ?? "").Trim(), p.Patterns);
        var usedPat = new HashSet<string>(p.Patterns.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
        var usedCurve = new HashSet<string>(p.Curves.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var pt in im.Patterns)
        {
            string id = pt.Id;
            if (usedPat.Contains(id)) { string neo = HydroNames.Safe(id, usedPat); patRen[id] = neo; pt.Id = neo; }
            else usedPat.Add(id);
            p.Patterns.Add(pt);
        }
        foreach (var c in im.Curves)
        {
            string id = c.Id;
            if (usedCurve.Contains(id)) { string neo = HydroNames.Safe(id, usedCurve); curveRen[id] = neo; c.Id = neo; }
            else usedCurve.Add(id);
            if (Math.Abs(qk - 1) > 1e-12 && c.Type is "PUMP" or "EFFICIENCY" or "HEADLOSS") foreach (var xyv in c.Pts) if (xyv.Length >= 2) xyv[0] *= qk;
            p.Curves.Add(c);
        }
        string Pat(string v) => patRen.TryGetValue(v, out var n) ? n : v;
        string Cur(string v) => curveRen.TryGetValue(v, out var n) ? n : v;

        // ── 지금 관망의 절점 자리(같은 자리 = 이음) — 칸 나눔
        double cell = Math.Max(tol * 4, 1.0);
        var spots = new Dictionary<(long, long), List<P2>>();
        void Spot(P2 q) { var k = ((long)Math.Floor(q.X / cell), (long)Math.Floor(q.Y / cell)); if (!spots.TryGetValue(k, out var l)) spots[k] = l = new(); l.Add(q); }
        bool Taken(P2 q)
        {
            long cx = (long)Math.Floor(q.X / cell), cy = (long)Math.Floor(q.Y / cell);
            for (long x = cx - 1; x <= cx + 1; x++)
                for (long y = cy - 1; y <= cy + 1; y++)
                    if (spots.TryGetValue((x, y), out var l) && l.Any(w => RawPipe.DistPublic(w, q) <= tol)) return true;
            return false;
        }
        foreach (var q in p.Pipes) if (q.Pts.Count >= 2) { Spot(q.Pts[0]); Spot(q.Pts[^1]); }
        foreach (var s0 in p.Sources) Spot(s0.At);
        foreach (var l0 in p.Loose) Spot(l0);      // (보낸 관망은 안 봄 — 그 뒤 캐드에서 지운 절점에 잇지 않게)

        // ★[검토 1206 L5] 보낸 관망의 절점 — 칸 나눔(이은 절점 이름 찾기가 절점마다 전부 훑지 않게)
        var curCells = new Dictionary<(long, long), List<(P2 At, string Id)>>();
        bool curHere = EpaDockLink.Cur != null && ReferenceEquals(EpaDockLink.Doc, doc);
        if (curHere)
            foreach (var n in EpaDockLink.Cur!.Nodes)
            {
                var w = new P2(n.X, n.Y);
                var k = ((long)Math.Floor(w.X / cell), (long)Math.Floor(w.Y / cell));
                if (!curCells.TryGetValue(k, out var l)) curCells[k] = l = new();
                l.Add((w, n.Id));
            }
        string? CurNodeAt(P2 q)
        {
            long cx = (long)Math.Floor(q.X / cell), cy = (long)Math.Floor(q.Y / cell);
            string? id = null; double best = double.MaxValue;
            for (long x = cx - 1; x <= cx + 1; x++)
                for (long y = cy - 1; y <= cy + 1; y++)
                    if (curCells.TryGetValue((x, y), out var l))
                        foreach (var (w, nid) in l) { double d = RawPipe.DistPublic(w, q); if (d <= tol && d < best) { best = d; id = nid; } }
            return id;
        }

        // 절점 이름: 자리 → 안쪽 이름(이름 책) · 지금 관망의 절점 자리면 그 절점의 이름(값은 지금 것) · 파일 안에서 자리가 겹친 절점 = 앞 절점 하나로
        var joined = new HashSet<string>();
        var mine = new Dictionary<string, string>();      // 이번에 붙인 안쪽 이름 → 이름
        int dupInFile = 0;
        string NodeName(P2 at, string fileId)
        {
            bool old = Taken(at);
            string inner = "N" + p.Book.At(at, tol);
            if (old)
            {
                string have = (curHere ? CurNodeAt(at) : null) ?? p.Names.Of(inner);
                if (have != fileId) nodeRen[fileId] = have;
                joined.Add(fileId);
                return have;
            }
            if (mine.TryGetValue(inner, out string? first))
            {
                if (first != fileId) { nodeRen[fileId] = first; if (joined.Add(fileId)) dupInFile++; }
                return first;
            }
            // 이름표가 남은 자리(지운 절점의 옛 이름)라도 이 파일의 이름으로 — 값을 옛 이름에 묻지 않게
            string safe = HydroNames.Safe(fileId, usedNodes);
            if (safe != fileId) nodeRen[fileId] = safe;
            p.Names.Set(inner, safe);
            mine[inner] = safe;
            return safe;
        }

        // ── 공급 점(배수지 · 탱크)
        foreach (var src in im.Sources)
        {
            bool onOld = Taken(src.At);
            string id = NodeName(src.At, src.Label);
            if (onOld && p.Sources.Any(s0 => RawPipe.DistPublic(s0.At, src.At) <= tol)) { res.Notes.Add($"배수지 · 탱크 {src.Label} — 그 자리에 이미 공급 점(안 더함)"); continue; }
            src.Label = id;
            foreach (string k in new[] { "Pattern", "SrcPattern" }) if (src.Props.TryGetValue(k, out var v)) src.Props[k] = Pat(v);
            if (src.Props.TryGetValue("VolCurve", out var vc)) src.Props["VolCurve"] = Cur(vc);
            p.Sources.Add(src);
            res.Sources++;
        }
        // ── 절점 값(새 절점만 — 이은 절점은 지금 값 그대로)
        int patSet = 0, patCur = 0;
        for (int ji = 0; ji < im.Junctions.Count; ji++)
        {
            var (at, elev, demand, desc, tag, fid) = im.Junctions[ji];
            string id = NodeName(at, fid);
            if (joined.Contains(fid)) continue;
            var ex = ji < im.JunctionExtra.Count ? new Dictionary<string, string>(im.JunctionExtra[ji]) : new();
            foreach (string k in new[] { "Pattern", "SrcPattern" }) if (ex.TryGetValue(k, out var v)) ex[k] = Pat(v);
            if (!empty && (ex.GetValueOrDefault("Pattern") ?? "").Trim().Length == 0)
            {
                if (fileDef.Length > 0) { ex["Pattern"] = Pat(fileDef); patSet++; }      // ★[검토 1206 L6] 파일의 기본 패턴을 명시로
                else if (curDef.Length > 0 && Math.Abs(demand) > 1e-12) patCur++;
            }
            if (ex.TryGetValue("Emitter", out var em)) ex["Emitter"] = Q(em);
            p.Edits.Nodes[id] = new HydroEdits.NodeEdit { Elev = elev, Demand = demand, Description = desc, Tag = tag, Extra = ex, At = HydroEdits.AtText((at.X, at.Y)) };
            res.Nodes++;
        }
        res.Joined = joined.Count - dupInFile;
        if (patSet > 0)
            res.Notes.Add($"파일의 기본 수요 패턴 «{fileDef}»{(Pat(fileDef) != fileDef ? $"(이름이 겹쳐 «{Pat(fileDef)}»)" : "")} 을 패턴을 안 적은 절점 {patSet}개에 붙임 — 수리가 파일과 같게(지금 관망의 옵션 · 기본 패턴은 그대로)");
        else if (patCur > 0)
            res.Notes.Add($"⚠ 파일엔 기본 수요 패턴이 없음 — 더한 절점 {patCur}개(패턴 안 적음 · 수요 있음)에는 지금 관망의 기본 패턴 «{curDef}» 이 걸림(파일과 수리가 다를 수 있음)");
        foreach (var lp in im.Loose) if (!p.Loose.Any(q => RawPipe.DistPublic(q, lp) <= tol)) p.Loose.Add(lp);

        // ── 관 · 펌프 · 밸브 — 관 = 새 레이어의 폴리선(한 트랜잭션 · 기호 블록도)
        string layer = LayerOf(path);
        res.Layer = layer;
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        void Grow(P2 q) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        EpaDockLink.Cutting = true;      // 우리가 그린 선 — 지켜보기가 새 선으로 모으지 않게(관 자료에는 여기서 넣음)
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var layId = CivilUtil.EnsureLayer(db, tr, layer, 5);
            var specials = new List<RawPipe>();
            var named = new List<(RawPipe Q, string Id)>();      // 고유 번호는 다 넣은 뒤 한 번에(관마다 ToRaw = 관 수의 제곱)
            for (int i = 0; i < im.Pipes.Count; i++)
            {
                var rp = im.Pipes[i];
                var (loss, status, desc, tag) = im.PipeVals[i];
                string fileId = rp.Label;
                string id = HydroNames.Safe(fileId, usedLinks);
                if (id != fileId) linkRen[fileId] = id;
                foreach (var q in rp.Pts) Grow(q);
                var a = rp.Pts[0]; var c = rp.Pts[^1];
                if (rp.Kind.Length == 0)
                {
                    var pl = new AcPolyline { LayerId = layId };
                    for (int k = 0; k < rp.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(rp.Pts[k].X, rp.Pts[k].Y), 0, 0, 0);
                    ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                    string src = "DWG:" + pl.Handle;
                    double? fileLen = rp.Len;
                    var props = new Dictionary<string, string>(rp.Props) { [HydroOps.SigKey] = HydroOps.EntitySig(tr, pl) };
                    var np = new RawPipe { Pts = rp.Pts, DiaMm = rp.DiaMm > 0 ? rp.DiaMm : p.Defaults.PipeDia, Rough = rp.Rough > 0 ? rp.Rough : p.Defaults.PipeRough, Existing = true, Source = src, Label = layer, Props = props };
                    p.Pipes.Add(np);
                    named.Add((np, id));
                    var pe = new HydroEdits.PipeEdit { At = HydroEdits.AtText((a.X, a.Y), (c.X, c.Y)), Src = src, Description = desc, Tag = tag };
                    double geo = np.Length;
                    if (fileLen is double fl && fl > 0 && Math.Abs(fl - geo) > Math.Max(0.01, geo * 1e-3)) pe.Length = fl;
                    if (Math.Abs(loss) > 1e-12) pe.Loss = loss;
                    if (status != "Open") pe.Status = status;
                    if (!pe.IsEmpty) p.Edits.Pipes[id] = pe; else p.Edits.Pipes.Remove(id);
                    res.Pipes++;
                }
                else
                {
                    var sp = new RawPipe { Kind = rp.Kind, Pts = rp.Pts, DiaMm = rp.DiaMm > 0 ? rp.DiaMm : p.Defaults.PipeDia, Rough = p.Defaults.PipeRough, Source = "EPA", Layer = "EPANET", Props = new Dictionary<string, string>(rp.Props) };
                    foreach (string k in new[] { "Pattern", "PricePattern" }) if (sp.Props.TryGetValue(k, out var v)) sp.Props[k] = Pat(v);
                    foreach (string k in new[] { "Curve", "EffCurve" }) if (sp.Props.TryGetValue(k, out var v)) sp.Props[k] = Cur(v);
                    if (sp.Kind == "Valve" && sp.Props.TryGetValue("Type", out var vt))
                    {
                        if (vt == "GPV" && sp.Props.TryGetValue("Setting", out var gs)) sp.Props["Setting"] = Cur(gs);
                        if (vt == "FCV" && sp.Props.TryGetValue("Setting", out var fs)) sp.Props["Setting"] = Q(fs);
                    }
                    p.Pipes.Add(sp);
                    named.Add((sp, id));
                    var pe = new HydroEdits.PipeEdit { At = HydroEdits.AtText((a.X, a.Y), (c.X, c.Y)), Src = "EPA", Description = desc, Tag = tag };
                    if (sp.Kind == "Valve" && Math.Abs(loss) > 1e-12) pe.Loss = loss;
                    if (!pe.IsEmpty) p.Edits.Pipes[id] = pe; else p.Edits.Pipes.Remove(id);
                    specials.Add(sp);
                    res.Specials++;
                }
            }
            p.ToRaw();
            foreach (var (q, id) in named) p.Names.Set("P" + q.Uid, id);
            foreach (var s0 in im.Sources) Grow(s0.At);
            foreach (var j in im.Junctions) Grow(j.At);
            // 펌프 · 밸브 기호 블록(같은 트랜잭션)
            if (specials.Count > 0)
            {
                double scale = PumpBlocks.ScaleOf(p);
                foreach (var sp in specials) PumpBlocks.Make(db, tr, p, sp, scale);
            }
            // 제어 · 규칙 — 고친 이름으로 · 규칙 이름(RULE …)이 겹치면 새 이름
            string ctl = Fix(im.Controls, nodeRen, linkRen), rules = Fix(im.Rules, nodeRen, linkRen);
            if (rules.Trim().Length > 0)
            {
                var usedRule = new HashSet<string>(Regex.Matches(p.Rules, @"^\s*RULE\s+(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value), StringComparer.OrdinalIgnoreCase);
                rules = Regex.Replace(rules, @"^(\s*RULE\s+)(\S+)", m => m.Groups[1].Value + HydroNames.Safe(m.Groups[2].Value, usedRule), RegexOptions.Multiline | RegexOptions.IgnoreCase);
            }
            if (ctl.Trim().Length > 0) p.Controls = p.Controls.Trim().Length > 0 ? p.Controls.TrimEnd() + "\n" + ctl : ctl;
            if (rules.Trim().Length > 0) p.Rules = p.Rules.Trim().Length > 0 ? p.Rules.TrimEnd() + "\n\n" + rules : rules;
            res.Renamed = nodeRen.Count(kv => !joined.Contains(kv.Key)) + linkRen.Count + patRen.Count + curveRen.Count;
            if (res.Renamed > 0)
            {
                var ex = nodeRen.Where(kv => !joined.Contains(kv.Key)).Concat(linkRen).Concat(patRen).Concat(curveRen).First();
                res.Notes.Add($"이름이 겹쳐(또는 못 쓰는 글자) 새 이름 {res.Renamed}개(예: «{ex.Key}» → «{ex.Value}») — 제어 · 규칙 글도 같이 고침");
            }
            if (res.Joined > 0) res.Notes.Add($"지금 관망의 절점과 같은 자리 {res.Joined}곳 → 그 절점에 이음(값 · 이름은 지금 것)");
            if (!empty && res.Pipes + res.Specials > 0 && res.Joined >= allNodes.Count - dupInFile)
                res.Notes.Add("⚠ 파일의 절점이 모두 지금 관망의 자리 — 같은 관망을 두 번 불러왔으면 관이 겹침(U 로 되돌리기)");
            if (dupInFile > 0) res.Notes.Add($"파일 안에서 자리가 겹친 절점 {dupInFile}개 → 앞 절점 하나로(뒤 절점의 값은 안 씀)");
            HydroOps.Save(db, p, rethrow: true);
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = false; }
        if (x0 <= x1) res.Ext = new Extents3d(new Point3d(x0, y0, 0), new Point3d(Math.Max(x1, x0 + 1), Math.Max(y1, y0 + 1), 0));
        res.Ms = sw.ElapsedMilliseconds;
        PipeLog.Line($"[EPANET 도킹] INP 불러오기 — {Path.GetFileName(path)} → 레이어 «{layer}» · 관 {res.Pipes} · 펌프 · 밸브 {res.Specials} · 절점 {res.Nodes} · 공급 점 {res.Sources} · 이음 {res.Joined} · "
            + $"{(empty ? "빈 관망(파일의 옵션)" : "더하기(지금 옵션)")} · {res.Ms} ms" + (res.Notes.Count > 0 ? " · " + string.Join(" · ", res.Notes) : ""));
        return res;
    }

}
