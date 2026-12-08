using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «File 기능들도 EPANET 으로 구현 — Save 하면 net 파일로 저장되어야 하고 Export 로 하면 inp 로 저장되는 등 기존 그대로»]
/// EPANET 모드의 File 메뉴: Save · Save As(.net) · Open(.net · .inp) · New · Import Network(.inp) · Export Network(.inp).
/// 파일의 꼴은 엔진의 EpaNetFile(원본 소스 그대로 · EPANET 2.2 가 쓴 파일과 한 바이트도 안 다르게 되쓰는 것을 시험으로 확인).
/// 관망 자료는 지금처럼 도면 안에도 그대로 남는다 — 파일은 EPANET 과 주고받는 길.
/// </summary>
internal static class EpaFiles
{
    /// <summary>지금 관망 → .net 그릇(표시 옵션 포함).</summary>
    internal static EpaNetFile ToFile(Document doc, EpaMode.State s, string title)
    {
        // 파일에는 있는 것 전부(끊긴 관 · 외톨이 절점 포함) — 해석용 관망이 아니라 온전한 관망으로 쓴다
        var (full, linkPts) = EpaMode.FullNet(doc, s);
        var verts = new Dictionary<string, IReadOnlyList<P2>>();
        foreach (var (id, pts) in linkPts) if (pts.Count > 2) verts[id] = pts.GetRange(1, pts.Count - 2);
        var f = EpaNetBridge.FromNet(full, id => verts.TryGetValue(id, out var v) ? v : null, s.P.Edits, s.P.Title.Length > 0 ? s.P.Title : title);
        f.Notes = s.P.Notes.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
        f.IdIncrement = s.P.Names.Increment;
        foreach (var lb in s.P.Labels) f.Labels.Add(new EpaNetFile.Label { Text = lb.Text, X = lb.X, Y = lb.Y, Anchor = lb.Anchor, FontSize = lb.FontSize, MeterType = lb.MeterType == "Node" ? 1 : lb.MeterType == "Link" ? 2 : 0, MeterId = lb.MeterId });
        for (int i = 0; i < 6 && i < s.P.Names.Prefix.Length; i++) f.IdPrefix[i] = s.P.Names.Prefix[i] ?? "";
        var m = s.P.Map;
        f.MapFlags[0] = m.NodeIds; f.MapFlags[1] = m.NodeValues; f.MapFlags[4] = m.LinkIds; f.MapFlags[5] = m.LinkValues;
        f.MapInts[0] = m.NodeSize; f.MapInts[1] = m.LinkSize; f.MapInts[2] = m.Arrows == "None" ? 0 : 2; f.MapInts[3] = m.ArrowSize;
        return f;
    }

    /// <summary>.net 으로 저장. 명령 안에서 부른다.</summary>
    internal static string Save(Document doc, EpaMode.State s, string path)
    {
        EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
        var f = ToFile(doc, s, Path.GetFileNameWithoutExtension(path));
        File.WriteAllBytes(path, f.Write());
        s.P.NetPath = path;
        HydroOps.Save(doc.Database, s.P);
        return $"{Path.GetFileName(path)} — 절점 {f.Junctions.Count} · 배수지 {f.Reservoirs.Count} · 관 {f.Pipes.Count} · 펌프 {f.Pumps.Count} · 밸브 {f.Valves.Count}";
    }

    /// <summary>관망을 비운다(신설 노선은 도면의 노선이라 그대로 — «신설 노선 포함»을 끈다).</summary>
    internal static void Clear(EpaMode.State s)
    {
        s.P.Pipes.Clear(); s.P.Meters.Clear(); s.P.Roads.Clear(); s.P.Sources.Clear(); s.P.Loose.Clear(); s.P.Layers.Clear(); s.P.Curves.Clear();
        s.P.Facilities.Clear(); s.P.Zones.Clear();      // [검토 1208] 진단용 시설 · 블록경계도(레이어 줄이 없어졌는데 뷰 · 준비물에 남지 않게)
        s.P.Edits = new HydroEdits(); s.P.Book = new NodeBook(); s.P.NextUid = 1; s.P.NetPath = "";
        s.P.Patterns.Clear(); s.P.Controls = ""; s.P.Rules = ""; s.P.Title = ""; s.P.Notes = ""; s.P.Labels.Clear();
        s.P.Names = new HydroNames { Epanet = true };      // 새 관망 = EPANET 의 이름 규칙
        s.P.Epsg = 0;                                        // ★[검토 1203] 앞 관망의 좌표 원점을 물려받지 않는다(부르는 쪽이 받아 둔 등고선도 버린다)
        s.P.IncludeRoutes = false;
    }

    /// <summary>.net · .inp 를 읽어 이 도면의 관망을 그것으로 바꾼다. 명령 안에서 부른다. 반환 = 알림 글들.</summary>
    internal static List<string> Open(Document doc, EpaMode.State s, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        EpaNetFile f;
        bool net = true;
        try { f = EpaNetFile.Read(bytes); }
        catch (InvalidDataException)
        {
            // .net 이 아니면 INP 글로 읽는다(EPANET 의 Open 과 같은 차례)
            net = false;
            f = EpaNetBridge.ReadInp(DecodeText(bytes));
            if (f.Junctions.Count + f.Reservoirs.Count + f.Tanks.Count == 0) throw new InvalidDataException("EPANET 의 .net · .inp 파일이 아님");
        }
        var im = EpaNetBridge.ToImport(f);
        Clear(s);
        HydroOps.ClearField(doc.Database);
        string layer = Path.GetFileNameWithoutExtension(path);
        s.P.Layers.Add(new HydroLayer { Name = layer, Path = path, Kind = "도면" });
        foreach (var p in im.Pipes) p.Layer = layer;
        s.P.Pipes.AddRange(im.Pipes); s.P.Sources.AddRange(im.Sources); s.P.Loose.AddRange(im.Loose); s.P.Curves.AddRange(im.Curves);
        s.P.Hydro = im.Options;
        s.P.Patterns.AddRange(im.Patterns); s.P.Controls = im.Controls; s.P.Rules = im.Rules;
        foreach (var lb in f.Labels) s.P.Labels.Add(new EpaLabel { Text = lb.Text, X = lb.X, Y = lb.Y, Anchor = lb.Anchor, FontSize = Math.Clamp(lb.FontSize, 4, 40), MeterType = lb.MeterType == 1 ? "Node" : lb.MeterType == 2 ? "Link" : "None", MeterId = lb.MeterId });
        s.P.Title = f.Title.Trim(); s.P.Notes = string.Join("\n", f.Notes);
        if (net)
        {
            s.P.Map.NodeIds = f.MapFlags[0]; s.P.Map.NodeValues = f.MapFlags[1]; s.P.Map.LinkIds = f.MapFlags[4]; s.P.Map.LinkValues = f.MapFlags[5];
            s.P.Map.NodeSize = Math.Clamp(f.MapInts[0], 1, 9); s.P.Map.LinkSize = Math.Clamp(f.MapInts[1], 1, 9);
            s.P.Map.Arrows = f.MapInts[2] == 0 ? "None" : "Filled"; s.P.Map.ArrowSize = Math.Clamp(f.MapInts[3], 1, 9);
            s.P.NetPath = path;
        }
        // 이름(ID): 파일의 이름을 그대로 — 관 = 고유 번호에 · 절점 = 그 자리의 이름표에 얹는다
        s.P.ToRaw();
        var usedLinks = new HashSet<string>(); var usedNodes = new HashSet<string>();
        var renamed = new Dictionary<string, string>();
        for (int i = 0; i < im.Pipes.Count; i++)
        {
            // ★[검토 1203 높음] 파일의 이름이 쓸 수 없는 꼴(한글 · 공백 …)이면 쓸 수 있게 고쳐서라도 «그 이름»으로 값을 넣는다(예전에는 값을 잃었다)
            string fileLink = im.Pipes[i].Label, safeLink = HydroNames.Safe(fileLink, usedLinks);
            if (safeLink != fileLink) renamed[fileLink] = safeLink;
            s.P.Names.Set("P" + im.Pipes[i].Uid, safeLink);
            string pid = safeLink;
            im.Pipes[i].Label = "";
            var (loss, status, desc, tag) = im.PipeVals[i];
            if (loss == 0 && status == "Open" && desc.Length == 0 && tag.Length == 0) continue;
            s.P.Edits.Pipes[pid] = new HydroEdits.PipeEdit { Loss = loss != 0 ? loss : null, Status = status == "Open" ? "" : status, Description = desc, Tag = tag };
        }
        string NodeName(P2 at, string fileId)
        {
            string inner = "N" + s.P.Book.At(at, s.P.Options.Tol);
            if (!s.P.Names.Map.ContainsKey(inner))
            {
                string safe = HydroNames.Safe(fileId, usedNodes);
                if (safe != fileId) renamed[fileId] = safe;
                s.P.Names.Set(inner, safe);
            }
            return s.P.Names.Of(inner);
        }
        foreach (var src in im.Sources) NodeName(src.At, src.Label);
        int lostNodes = 0;
        for (int ji = 0; ji < im.Junctions.Count; ji++)
        {
            var (at, elev, demand, desc, tag, fid) = im.Junctions[ji];
            string id = NodeName(at, fid);
            if (id != fid && !(renamed.TryGetValue(fid, out var rn) && rn == id)) lostNodes++;
            s.P.Edits.Nodes[id] = new HydroEdits.NodeEdit { Elev = elev, Demand = demand, Description = desc, Tag = tag, Extra = ji < im.JunctionExtra.Count ? im.JunctionExtra[ji] : new() };
        }
        if (lostNodes > 0) im.Notes.Add($"자리가 겹쳐 제 이름을 못 받은 절점 {lostNodes}개");
        if (renamed.Count > 0)
        {
            // 고친 이름은 제어 · 규칙의 글에서도 같이 고친다(낱말 단위)
            string Fix(string text)
            {
                foreach (var (old, neo) in renamed) text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<=^|\s)" + System.Text.RegularExpressions.Regex.Escape(old) + @"(?=\s|$)", neo, System.Text.RegularExpressions.RegexOptions.Multiline);
                return text;
            }
            s.P.Controls = Fix(s.P.Controls); s.P.Rules = Fix(s.P.Rules);
            im.Notes.Add($"쓸 수 없는 글자가 든 이름 {renamed.Count}개를 고침(예: «{renamed.First().Key}» → «{renamed.First().Value}»)");
        }
        // (관망을 만들기 전에 — 틀린 원점으로 등고선을 헛받지 않게) 좌표 원점: 파일의 표고와 서버 지반고를 견줘 가장 맞는 원점으로(새로 그리는 절점의 GL 이 엉뚱한 곳에서 읽히지 않게)
        try
        {
            var known = im.Junctions.Where(q => Math.Abs(q.Elev) > 0.5).Select(q => (q.At, q.Elev)).ToList();
            if (HydroOps.GuessEpsg(doc.Database, s.P, known) is { } g)
            {
                int now = HydroOps.EpsgFor(doc.Database, s.P, out _);
                PipeLog.Line($"[지반고] 원점 맞추기 — 가장 맞는 것 EPSG {g.Epsg}(어긋남 {g.Off:0.0} m) · 지금 EPSG {now}(어긋남 {(g.NowOff is double d ? d.ToString("0.0") : "못 읽음")} m)");
                // 지금 원점에서 높이를 못 읽었을 때(견줄 것이 없을 때)는 훨씬 잘 맞아야 바꾼다 — 100 km 떨어진 곳이 우연히 비슷할 수 있다(★검토 1203)
                if (g.Epsg != now && (g.NowOff == null ? g.Off < 8 : g.Off < 25 && g.NowOff > g.Off * 2 + 10))
                {
                    HydroOps.SetEpsg(doc.Database, s.P, g.Epsg);
                    im.Notes.Add($"좌표 원점 = {HydroOps.EpsgChoices.First(c => c.Epsg == g.Epsg).Name} 로 맞춤(파일의 표고와 서버 지반고를 견줌)");
                }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[지반고] 원점 맞추기 — " + ex.Message); }
        // 도면에 좌표계가 없으면 관망의 원점으로 적어 둔다(새 원점일 때만 이름이 있다 — 옛 원점이면 «GL 설정 › 새 원점으로 옮기기»를 알림)
        if (!PipeLog.Headless)
        {
            string csNote = HydroOps.AssignCsIfMissing(doc.Database, HydroOps.EpsgFor(doc.Database, s.P, out _));
            if (csNote.Length > 0) im.Notes.Add(csNote);
        }
        HydroOps.Save(doc.Database, s.P);
        EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
        return im.Notes;
    }

    /// <summary>INP 글의 문자 꼴 — BOM 이 있으면 그것 · 없으면 UTF-8(깨지면 한국어 Windows 꼴).</summary>
    internal static string DecodeText(byte[] b)
    {
        try { return new System.Text.UTF8Encoding(false, true).GetString(b); }
        catch { try { return System.Text.Encoding.GetEncoding(949).GetString(b); } catch { return System.Text.Encoding.Latin1.GetString(b); } }
    }
}
