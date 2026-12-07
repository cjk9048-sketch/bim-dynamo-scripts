using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Hydro;
using P2 = DH.Pipe.Core.Geom.P2;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[JACK 1206 «펌프나 밸브를 캐드에서 넣을때 캐드에도 해당 객체가 보이게 블록으로 넣어줘» · «캐드에서 객체를 다지워도 관망해석엔 펌프랑 밸브가 남아있어» ·
//   «관위에 절점넣기가있으면 절점지우기 …, 밸브, 펌프 지우기도 있어야해» · «새로 그린 선»(관망 레이어가 아닌 레이어에 그린 선이 관망에 안 들어감)]
//   펌프 · 밸브 기호 블록(PumpBlocks) · [관 위 절점 지우기] · [펌프 · 밸브 지우기](DHEPADOCKDROP) · 관망에 닿은 새 선 받기를 화면 없는 Civil 에서 실제로 돌린다.
//   ★[검토 1206] ㊼-2 = 지우기 검토 고침(M1 · M2 · M3 · M4 · L1 · L3 · L7) · ㊽ = 새 선 받기 검토 고침(H1 · H2).
public sealed partial class SelfTest
{
    /// <summary>모형 공간의 펌프 · 밸브 기호 블록 손잡이(㊺ 받기 시험도 씀).</summary>
    private static HashSet<string> SymHandles(Database db)
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId oid in ms)
            if (tr.GetObject(oid, OpenMode.ForRead) is BlockReference br && (br.Name == PumpBlocks.PumpName || br.Name == PumpBlocks.ValveName)) res.Add(br.Handle.ToString());
        return res;
    }

    private void DockSym(Document doc, Database db)
    {
        static P2 Q(double x, double y) => new(x, y);
        static Dictionary<string, string> A(params (string K, string V)[] kv) => kv.ToDictionary(t => t.K, t => t.V);
        static string F(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var cmd = new Commands.PipeCommands();
        void Go(Action run, Dictionary<string, string>? args = null) { EpaDockTools.ClearLast(); PipeArgs.Set("", args ?? new()); run(); }
        string last() => EpaDockTools.Last;

        // 모형 공간의 펌프 · 밸브 기호 블록(손잡이 · 이름 · 자리 · 방향 · 크기 · 레이어 · 확장 자료의 고유 번호)
        List<(string H, string Name, Point3d At, double Rot, double Scale, string Layer, string Uid)> Blocks()
        {
            var res = new List<(string H, string Name, Point3d At, double Rot, double Scale, string Layer, string Uid)>();
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId oid in ms)
                if (tr.GetObject(oid, OpenMode.ForRead) is BlockReference br && (br.Name == PumpBlocks.PumpName || br.Name == PumpBlocks.ValveName))
                {
                    using var xd = br.GetXDataForApplication(PumpBlocks.App);
                    string uid = xd?.AsArray().Skip(1).Select(t => t.Value as string).FirstOrDefault() ?? "";
                    res.Add((br.Handle.ToString(), br.Name, br.Position, br.Rotation, br.ScaleFactors.X, br.Layer, uid));
                }
            return res;
        }
        void Erase(string h)
        {
            using var tr = db.TransactionManager.StartTransaction();
            tr.GetObject(CivilUtil.FromHandle(db, h), OpenMode.ForWrite).Erase();
            tr.Commit();
        }
        static bool Same(Point3d a, P2 b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;
        static bool SameAng(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI)) < 1e-9;

        Step("㊼ 연동 — 펌프 · 밸브 기호 블록 · 기호 지우기 = 펌프 · 밸브 지우기 · 절점 지우기 · 다 지우면 펌프 · 밸브도(JACK 1206)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_기호";
            int Curves() => LayerCurves(db, lay).Count;
            try
            {
                // 관망: A(50000 → 50200) · B(→ 50400) · 50400 에서 분기 — C(위로 200) · D(→ 50600) · C 끝에 C2(위로 200) · 배수지 = A 시작
                var aId = MakePl(db, lay, (50000, 50000), (50200, 50000));
                var bId = MakePl(db, lay, (50200, 50000), (50400, 50000));
                var cId = MakePl(db, lay, (50400, 50000), (50400, 50200));
                var c2Id = MakePl(db, lay, (50400, 50200), (50400, 50400));
                var dId = MakePl(db, lay, (50400, 50000), (50600, 50000));
                string hA = aId.Handle.ToString(), hB = bId.Handle.ToString(), hC = cId.Handle.ToString(), hC2 = c2Id.Handle.ToString();
                var p = new HydroProject { IncludeRoutes = false };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId, bId, cId, c2Id, dId }, 200));
                p.Sources.Add(new RawSource { At = Q(50000, 50000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);      // 연동 첫 보내기 — 앞 시험이 남긴 주인 없는 기호도 지움
                int blk0 = Blocks().Count;

                // ① [관 위에 펌프 넣기] A 위 50050 · [관 위에 밸브 넣기] C 위 50100 → 기호 블록 둘(자리 = 토막 가운데 · 방향 = 흐름 · 레이어 · 고유 번호 · 손잡이 짝)
                Go(cmd.EpaDockPut, A(("kind", "PUMP"), ("x", "50050"), ("y", "50000.3")));
                string putP = last();
                Go(cmd.EpaDockPut, A(("kind", "VALVE"), ("x", "50400.3"), ("y", "50100")));
                string putV = last();
                var st = HydroOps.Load(db, saveSynced: false);
                var pump = st.Pipes.FirstOrDefault(q => q.Kind == "Pump");
                var valve = st.Pipes.FirstOrDefault(q => q.Kind == "Valve");
                var bl = Blocks();
                string hPb = pump?.Props.GetValueOrDefault(PumpBlocks.Key) ?? "", hVb = valve?.Props.GetValueOrDefault(PumpBlocks.Key) ?? "";
                var pb = bl.FirstOrDefault(b => b.H == hPb);
                var vb = bl.FirstOrDefault(b => b.H == hVb);
                bool putOk = pump != null && valve != null && bl.Count == 2 && pb.H != null && vb.H != null
                    && pb.Name == PumpBlocks.PumpName && vb.Name == PumpBlocks.ValveName && pb.Layer == PumpBlocks.Layer && vb.Layer == PumpBlocks.Layer
                    && Same(pb.At, EpaMode.MidOf(pump.Pts).At) && Same(vb.At, EpaMode.MidOf(valve.Pts).At) && SameAng(pb.Rot, 0) && SameAng(vb.Rot, Math.PI / 2)
                    && pb.Uid == pump.Uid && vb.Uid == valve.Uid && pb.Scale > 0 && Math.Abs(pb.Scale - vb.Scale) < 1e-9;
                string inp = File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding());
                bool inpClean = !inp.Contains("SRC:", StringComparison.Ordinal) && EpaDockLink.Cur!.Links.Count(l => l.Kind == "Pump") == 1 && EpaDockLink.Cur!.Links.Count(l => l.Kind == "Valve") == 1;
                Check("㊼ ① 관 위에 펌프 · 밸브 넣기 = 기호 블록(펌프 · 밸브 모양 · 토막 가운데 · 흐름 방향 0° · 90° · 기호 레이어 · 확장 자료 = 고유 번호 · 토막에 블록 손잡이) · INP 에는 안 감",
                    blk0 == 0 && putOk && inpClean,
                    $"처음 기호 {blk0} · 기호 {bl.Count} · 펌프 {pb.Name}@({pb.At.X:0.###},{pb.At.Y:0.###}) {pb.Rot:0.###} · 밸브 {vb.Name} {vb.Rot:0.###} · 크기 {pb.Scale:0.###} · INP 깨끗 {inpClean} · «{putP}» · «{putV}»");

                // ①-2 ★[JACK 1207 «펌프 이미지가 뒤집어졌어»] 펌프 기호는 늘 바로 — 왼쪽으로 가는 관(180°)이면 세로 배율을 뒤집어 토출구가 위(크기는 그대로) · 밸브는 그대로
                var upL = PumpBlocks.Upright(new Scale3d(2), Math.PI, "Pump");
                var upR = PumpBlocks.Upright(new Scale3d(2, -2, 2), 0.3, "Pump");
                var upV = PumpBlocks.Upright(new Scale3d(2), Math.PI, "Valve");
                Check("㊼ ①-2 펌프 기호 바로 서기 — 왼쪽으로 가는 관 = 세로 배율 −(토출구 위) · 오른쪽 = + (뒤집혀 있던 것도 되돌림) · 밸브는 그대로(JACK 1207)",
                    upL.X == 2 && upL.Y == -2 && upR.Y == 2 && upV.Y == 2, $"왼쪽 {upL.Y} · 오른쪽 {upR.Y} · 밸브 {upV.Y}");

                // ② 선 고침(펌프가 앞 선 끝을 따라감) → 기호도 따라감(자리 · 방향)
                var cs = LayerCurves(db, lay);
                string hA2 = cs.FirstOrDefault(c => Near2(c.A, 50050, 50000)).H ?? "";
                SetVertex(db, hA, 1, 50060, 50010);
                if (hA2.Length > 0) SetVertex(db, hA2, 0, 50060, 50010);
                cmd.EpaDockSync();
                var pump2 = HydroOps.Load(db, saveSynced: false).Pipes.FirstOrDefault(q => q.Kind == "Pump");
                var pb2 = Blocks().FirstOrDefault(b => b.H == hPb);
                var (at2, ang2) = pump2 != null ? EpaMode.MidOf(pump2.Pts) : (default, 0);
                bool relayOk = hA2.Length > 0 && pump2 != null && pb2.H != null && Same(pb2.At, at2) && SameAng(pb2.Rot, ang2) && ang2 > 0.1;
                Check("㊼ ② 선을 고쳐 펌프가 따라가면 기호도 따라감(자리 = 토막 가운데 · 방향 = 새 흐름)", relayOk,
                    $"기호 ({pb2.At.X:0.###},{pb2.At.Y:0.###}) {pb2.Rot:0.####} · 토막 가운데 ({at2.X:0.###},{at2.Y:0.###}) {ang2:0.####}");

                // ③ 기호를 복사함 → 다음 보내기가 복사본을 지움(펌프 하나 = 기호 하나)
                string hCopy;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var src = (BlockReference)tr.GetObject(CivilUtil.FromHandle(db, hPb), OpenMode.ForRead);
                    var cp = (BlockReference)src.Clone();
                    cp.TransformBy(Matrix3d.Displacement(new Vector3d(30, 30, 0)));
                    ms.AppendEntity(cp);
                    tr.AddNewlyCreatedDBObject(cp, true);
                    using (var xd = src.GetXDataForApplication(PumpBlocks.App)) if (xd != null) cp.XData = xd;
                    hCopy = cp.Handle.ToString();
                    tr.Commit();
                }
                bool dCopy = EpaDockLink.Dirty;
                cmd.EpaDockSync();
                var bl3 = Blocks();
                Check("㊼ ③ 복사한 기호 = 다음 보내기가 지움(원래 기호 · 펌프는 그대로)", dCopy && bl3.Count == 2 && bl3.All(b => b.H != hCopy) && bl3.Any(b => b.H == hPb)
                    && HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Kind.Length > 0) == 2,
                    $"다시 보냄 {dCopy} · 기호 {bl3.Count} · {EpaDockLink.LastSymNote}");

                // ④ 되돌리기(U) 뒤 다시 보내기 = 기호를 안 고침(관 자료만 되돌아가 블록 손잡이가 없어도 새로 안 그리고 · 있는 기호도 안 지움)
                string dataNow = PipeStore.GetText(db, HydroOps.Key);
                var pu = HydroOps.Load(db, saveSynced: false);
                foreach (var q in pu.Pipes.Where(q => q.Kind == "Valve")) { q.Props = new Dictionary<string, string>(q.Props); q.Props.Remove(PumpBlocks.Key); }
                HydroOps.Save(db, pu);
                string dataOld = PipeStore.GetText(db, HydroOps.Key);
                PipeStore.SetText(db, HydroOps.Key, dataNow);
                EpaDockLink.DataSaved(db, dataNow);      // (시험이 위에서 저장한 지문을 지금 자료의 것으로 — 되돌리기가 «관 자료 바뀜»으로 보게)
                var hs0 = Blocks().Select(b => b.H).OrderBy(x => x).ToList();
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, dataOld);
                EpaDockLink.AfterUndo(doc, "U");
                bool dU = EpaDockLink.Dirty;
                cmd.EpaDockSync();
                var hs1 = Blocks().Select(b => b.H).OrderBy(x => x).ToList();
                bool quietU = dU && hs0.SequenceEqual(hs1) && EpaDockLink.LastSymNote.Length == 0;
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, dataNow);      // (다시 하기 셈 — 관 자료를 지금으로)
                EpaDockLink.AfterUndo(doc, "U");
                cmd.EpaDockSync();
                Check("㊼ ④ 되돌리기 뒤 다시 보내기 = 기호를 안 고침(새로 안 그림 · 안 지움 — 되돌린 것을 곧바로 다시 고치지 않게)", quietU,
                    $"다시 보냄 {dU} · 기호 {string.Join(",", hs0)} → {string.Join(",", hs1)}");

                // ⑤ 펌프 기호를 지움 → 다음 보내기가 그 펌프를 지움: 앞 관 + 펌프 자리 + 뒤 관 = 관 하나(이름 = 앞 관 · 수리 길이 = 합) · 캐드 선도 하나(앞 선 손잡이)
                var st5 = HydroOps.Load(db, saveSynced: false);
                var head5 = st5.Pipes.FirstOrDefault(q => q.Source == "DWG:" + hA && q.Kind.Length == 0);
                var far5 = st5.Pipes.FirstOrDefault(q => q.Source == "DWG:" + hA2 && q.Kind.Length == 0);
                double sum5 = (head5?.HydLength ?? 0) + (far5?.HydLength ?? 0);
                string nameA = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hA && l.Kind == "Pipe")?.Id ?? "?";
                int c5 = Curves();
                Erase(hPb);
                bool d5 = EpaDockLink.Dirty;
                cmd.EpaDockSync();
                var st6 = HydroOps.Load(db, saveSynced: false);
                var a6 = st6.Pipes.Where(q => q.Source == "DWG:" + hA).ToList();
                var la6 = LayerCurves(db, lay).FirstOrDefault(c => c.H == hA);
                bool mergeOk = d5 && head5 != null && far5 != null && !st6.Pipes.Any(q => q.Kind == "Pump") && a6.Count == 1 && Math.Abs(a6[0].HydLength - sum5) < 1e-6
                    && Curves() == c5 - 1 && CivilUtil.FromHandle(db, hA2).IsNull && la6.H != null && Near2(la6.A, 50000, 50000) && Near2(la6.B, 50200, 50000)
                    && a6[0].Pts.Any(q => Math.Abs(q.X - 50060) < 1e-6 && Math.Abs(q.Y - 50010) < 1e-6)
                    && EpaDockLink.Cur!.Links.Any(l => l.Id == nameA && l.Handle == hA) && EpaDockLink.Cur!.Links.All(l => l.Kind != "Pump") && Blocks().All(b => b.H != hPb);
                Check("㊼ ⑤ 펌프 기호를 지우면 그 펌프를 지움 — 앞 관 + 펌프 자리 + 뒤 관 = 관 하나(이름 · 손잡이 = 앞 관 · 두 절점 자리 = 꺾인 점 · 수리 길이 = 합) · 캐드 선도 하나로",
                    mergeOk, $"다시 보냄 {d5} · 관 {a6.Count} · 길이 {(a6.Count > 0 ? a6[0].HydLength : 0):0.###} / {sum5:0.###} · 선 {c5} → {Curves()} · 이름 {nameA} · {EpaDockLink.LastSymNote}");

                // ⑥ [관 위 절점 지우기] — 못 지움 넷(끝 · 분기 · 밸브가 붙음 · 수요(물음 → 화면 없음 = 아니오)) · 지움 둘(A + B · 수요 있는 절점 yes=1)
                int pipes6 = HydroOps.Load(db, saveSynced: false).Pipes.Count, c6 = Curves();
                string Drop(double x, double y, string? yes = null)
                {
                    var args = A(("kind", "JUNC"), ("x", F(x)), ("y", F(y)));
                    if (yes != null) args["yes"] = yes;
                    Go(cmd.EpaDockDrop, args);
                    return last();
                }
                bool Same6() => HydroOps.Load(db, saveSynced: false).Pipes.Count == pipes6 && Curves() == c6;
                string rEnd = Drop(50400, 50400); bool sEnd = Same6();
                string rBr = Drop(50400, 50000); bool sBr = Same6();
                string rV = Drop(50400, 50100); bool sV = Same6();
                string idN = EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - 50400) < 1e-6 && Math.Abs(n.Y - 50200) < 1e-6)?.Id ?? "?";
                var pd = HydroOps.Load(db, saveSynced: false);
                pd.Edits.Nodes[idN] = new HydroEdits.NodeEdit { Demand = 5 };
                HydroOps.Save(db, pd);
                string rD = Drop(50400, 50200); bool sD = Same6();
                bool refuse = rEnd.Contains("끝 절점") && rBr.Contains("분기") && rV.Contains("펌프 · 밸브가 붙음") && rD.Contains("절점 지우기 안 함") && rD.Contains("수요")
                    && sEnd && sBr && sV && sD;
                Check("㊼ ⑥ 절점 지우기 못 함(아무것도 안 바꿈) — 끝 절점 · 분기 · 밸브가 붙은 절점 · 수요가 있는 절점(물음 · 처음 값 = 아니오)", refuse,
                    $"«{rEnd}» · «{rBr}» · «{rV}» · «{rD}»");
                var a7 = HydroOps.Load(db, saveSynced: false).Pipes.FirstOrDefault(q => q.Source == "DWG:" + hA);
                double lenA7 = a7?.HydLength ?? 0;
                string jName = EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - 50200) < 1e-6 && Math.Abs(n.Y - 50000) < 1e-6)?.Id ?? "?";
                string rJ = Drop(50200, 50000);
                var st7 = HydroOps.Load(db, saveSynced: false);
                var a8 = st7.Pipes.Where(q => q.Source == "DWG:" + hA).ToList();
                bool juncOk = a8.Count == 1 && Math.Abs(a8[0].HydLength - (lenA7 + 200)) < 1e-6 && !st7.Pipes.Any(q => q.Source == "DWG:" + hB) && CivilUtil.FromHandle(db, hB).IsNull
                    && Curves() == c6 - 1 && EpaDockLink.Cur!.Nodes.All(n => n.Id != jName) && EpaDockLink.Cur!.Nodes.All(n => Math.Abs(n.X - 50200) > 1e-6 || Math.Abs(n.Y - 50000) > 1e-6)
                    && rJ.Contains($"절점 {jName} 지움") && rJ.Contains("캐드 선도 하나로");
                string rDy = Drop(50400, 50200, "1");
                var st8 = HydroOps.Load(db, saveSynced: false);
                bool demOk = rDy.Contains("지움") && rDy.Contains("넣은 값은 뺌") && !st8.Edits.Nodes.ContainsKey(idN) && CivilUtil.FromHandle(db, hC2).IsNull && Curves() == c6 - 2;
                Check("㊼ ⑥ 절점 지우기 — 두 관 사이 절점 = 관 하나(앞 관 이름 · 수리 길이 = 합 · 캐드 선도 하나로 · 절점 없어짐) · 수요 있는 절점은 yes=1 이면 지움(넣은 수요도 뺌)",
                    juncOk && demOk, $"«{rJ}» · 길이 {(a8.Count > 0 ? a8[0].HydLength : 0):0.###} / {lenA7 + 200:0.###} · «{rDy}»");

                // ⑦ [펌프 · 밸브 지우기] DHEPADOCKDROP kind=SPECIAL — 기호를 찍음 → 밸브를 지우고 앞뒤 관 = 하나(C 선 손잡이 · 길이 = 합) · 기호도 없어짐
                var vb7 = Blocks().FirstOrDefault(b => b.H == hVb);
                var s9 = HydroOps.Load(db, saveSynced: false);
                double sumC = s9.Pipes.Where(q => q.Kind.Length == 0 && q.Pts.All(w => Math.Abs(w.X - 50400) < 1e-6)).Sum(q => q.HydLength);      // 밸브 앞 관(C) + 뒤 관(C' + C2)
                Go(cmd.EpaDockDrop, A(("kind", "SPECIAL"), ("x", F(vb7.At.X + 0.2)), ("y", F(vb7.At.Y))));
                string rS = last();
                var s10 = HydroOps.Load(db, saveSynced: false);
                var cPipe = s10.Pipes.Where(q => q.Source == "DWG:" + hC).ToList();
                var lc = LayerCurves(db, lay).FirstOrDefault(c => c.H == hC);
                bool spOk = vb7.H != null && !s10.Pipes.Any(q => q.Kind.Length > 0) && cPipe.Count == 1 && Math.Abs(cPipe[0].HydLength - sumC) < 1e-6 && Math.Abs(sumC - 400) < 1e-6
                    && lc.H != null && Near2(lc.A, 50400, 50000) && Near2(lc.B, 50400, 50400) && Blocks().Count == 0 && rS.Contains("밸브") && rS.Contains("지움")
                    && EpaDockLink.Cur!.Links.All(l => l.Kind == "Pipe");
                Check("㊼ ⑦ [펌프 · 밸브 지우기] 기호를 찍으면 밸브를 지우고 앞뒤 관 = 관 하나(수리 길이 100 + 300 = 400 · 캐드 선도 하나) · 기호도 없어짐", spOk,
                    $"«{rS}» · 관 {cPipe.Count} · 길이 {(cPipe.Count > 0 ? cPipe[0].HydLength : 0):0.###} / {sumC:0.###} · 기호 {Blocks().Count}");

                // ⑧ JACK 이 겪은 일 — 펌프 · 밸브를 넣은 뒤 캐드에서 선을 다 지움 → 관망해석에 펌프 · 밸브 · 기호가 안 남음
                Go(cmd.EpaDockPut, A(("kind", "PUMP"), ("x", "50500"), ("y", "50000.3")));
                Go(cmd.EpaDockPut, A(("kind", "VALVE"), ("x", "50400.3"), ("y", "50300")));
                int sp8 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Kind.Length > 0), bl8 = Blocks().Count;
                foreach (var c in LayerCurves(db, lay)) Erase(c.H);
                cmd.EpaDockSync();
                var s11 = HydroOps.Load(db, saveSynced: false);
                bool allGone = sp8 == 2 && bl8 == 2 && s11.Pipes.Count == 0 && Blocks().Count == 0 && EpaDockLink.Cur!.Links.Count == 0;
                Check("㊼ ⑧ JACK 이 겪은 일 — 캐드에서 선을 다 지우면 관망해석에도 관 · 펌프 · 밸브가 안 남음(기호도 지움)", allGone,
                    $"넣은 펌프 · 밸브 {sp8} · 기호 {bl8} → 남은 관 자료 {s11.Pipes.Count} · 기호 {Blocks().Count} · 보낸 선 {EpaDockLink.Cur!.Links.Count} · {EpaDockLink.LastSymNote}");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });

        Step("㊼-2 연동 — 펌프 · 밸브 · 절점 지우기 검토 고침(EPA 펌프 두 선 사이 · 이름 · 상태 · 부손실 · 제어 · 되돌리기 · 남의 손잡이 · 잠긴 레이어 · 고리 · LINE + 폴리선)(검토 1206)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_기호2";
            void SetLock(string name, bool on)
            {
                using var tr = db.TransactionManager.StartTransaction();
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (lt.Has(name)) ((LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForWrite)).IsLocked = on;
                tr.Commit();
            }
            try
            {
                // 관망: 배수지 70000 · Pa(70000 → 70200) · EPA 펌프 PU1(70200 → 70220) · Pb(70220 → 70400) · EPA 펌프 PU2(70400 → 70420 · 끝)
                //       고리: Ra(70000,71000 → 70100,71100) · EPA 펌프 PU3(70100,71100 → 70120,71100) · Rb(70120,71100 → 70000,71000) — 두 관의 먼 끝이 같은 절점
                //       LINE + 폴리선(둘 다 거꾸로): Q1 = 선(70200,70500 → 70000,70500) · Q2 = 폴리선(70400,70500 → 70200,70500)
                var paId = MakePl(db, lay, (70000, 70000), (70200, 70000));
                var pbId = MakePl(db, lay, (70220, 70000), (70400, 70000));
                var raId = MakePl(db, lay, (70000, 71000), (70100, 71100));
                var rbId = MakePl(db, lay, (70120, 71100), (70000, 71000));
                ObjectId q1Id;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var ln = new Line(new Point3d(70200, 70500, 0), new Point3d(70000, 70500, 0)) { Layer = lay };
                    ms.AppendEntity(ln); tr.AddNewlyCreatedDBObject(ln, true);
                    q1Id = ln.ObjectId;
                    tr.Commit();
                }
                var q2Id = MakePl(db, lay, (70400, 70500), (70200, 70500));
                string hPa = paId.Handle.ToString(), hPb = pbId.Handle.ToString(), hQ1 = q1Id.Handle.ToString(), hQ2 = q2Id.Handle.ToString();
                static RawPipe Pump(double x0, double y0, double x1, double y1)
                    => new() { Kind = "Pump", Pts = new() { new P2(x0, y0), new P2(x1, y1) }, DiaMm = 200, Rough = 130, Source = "EPA", Layer = "EPANET", Props = new() { ["Power"] = "10" } };
                var p = new HydroProject { IncludeRoutes = false };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { paId, pbId, raId, rbId, q1Id, q2Id }, 200));
                p.Pipes.Add(Pump(70200, 70000, 70220, 70000));
                p.Pipes.Add(Pump(70400, 70000, 70420, 70000));
                p.Pipes.Add(Pump(70100, 71100, 70120, 71100));
                p.Sources.Add(new RawSource { At = Q(70000, 70000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);      // 연동 첫 보내기 — 기호 셋을 그림
                static RawPipe? PumpAt(HydroProject s, double x, double y) => s.Pipes.FirstOrDefault(q => q.Kind == "Pump" && Math.Abs(q.Pts[0].X - x) < 1e-6 && Math.Abs(q.Pts[0].Y - y) < 1e-6);
                string LinkOf(string h) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == h && l.Kind == "Pipe")?.Id ?? "?";
                string PumpName(double x, double y) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Kind == "Pump" && l.Pts.Count >= 2 && Math.Abs(l.Pts[0][0] - x) < 1e-6 && Math.Abs(l.Pts[0][1] - y) < 1e-6)?.Id ?? "?";
                string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Id ?? "?";
                static string SymOf(RawPipe? q) => q?.Props.GetValueOrDefault(PumpBlocks.Key) ?? "";
                var s0 = HydroOps.Load(db, saveSynced: false);
                string hPu1 = SymOf(PumpAt(s0, 70200, 70000)), hPu2 = SymOf(PumpAt(s0, 70400, 70000)), hPu3 = SymOf(PumpAt(s0, 70100, 71100));
                bool made = new[] { hPu1, hPu2, hPu3 }.All(h => h.Length > 0 && Blocks().Any(b => b.H == h));

                // ① EPA 펌프(두 다른 선 사이)의 기호를 지움 → 앞 관 + 펌프 자리(곧은 토막) + 뒤 관 = 관 하나 · 캐드 선도 하나(앞 선) · 이름 = 앞 관의 EPANET 이름 ·
                //    부손실 1 + 2 = 3 · 설명이 다름 = 알림 · 없어진 절점의 넣은 값 지움 · 제어의 뒤 관 이름 → 앞 관 이름
                //    (★[검토 1206 2차 e] 상태가 다르면 자동 길은 안 합침 — ㊼-3 ③ · 명령 길의 물음은 ⑥)
                string nPa = LinkOf(hPa), nPb = LinkOf(hPb), nPu2 = PumpName(70400, 70000), j1 = NodeAt(70200, 70000), rId = NodeAt(70000, 70000);
                var e1 = HydroOps.Load(db, saveSynced: false);
                e1.Edits.Pipes[nPa] = new HydroEdits.PipeEdit { Loss = 1, At = HydroEdits.AtText((70000, 70000), (70200, 70000)) };
                e1.Edits.Pipes[nPb] = new HydroEdits.PipeEdit { Loss = 2, Description = "뒤 관", At = HydroEdits.AtText((70220, 70000), (70400, 70000)) };
                e1.Edits.Nodes[j1] = new HydroEdits.NodeEdit { Elev = 11, At = HydroEdits.AtText((70200, 70000)) };
                e1.Controls = $"LINK {nPu2} OPEN IF NODE {rId} BELOW 50\nLINK {nPu2} CLOSED IF NODE {rId} ABOVE 70\nLINK {nPb} OPEN AT TIME 2";
                e1.Rules = $"RULE R1\nIF NODE {rId} HEAD BELOW 50\nTHEN PUMP {nPu2} STATUS IS OPEN\n\nRULE R2\nIF SYSTEM CLOCKTIME >= 6 AM\nTHEN PIPE {nPa} STATUS IS OPEN\n";
                HydroOps.Save(db, e1);
                cmd.EpaDockSync();
                Erase(hPu1);
                cmd.EpaDockSync();
                var s1 = HydroOps.Load(db, saveSynced: false);
                var a1 = s1.Pipes.Where(q => q.Source == "DWG:" + hPa).ToList();
                var la1 = LayerCurves(db, lay).FirstOrDefault(c => c.H == hPa);
                bool joinOk = made && PumpAt(s1, 70200, 70000) == null && a1.Count == 1 && Math.Abs(a1[0].HydLength - 380) < 1e-6 && CivilUtil.FromHandle(db, hPb).IsNull
                    && la1.H != null && Near2(la1.A, 70000, 70000) && Near2(la1.B, 70400, 70000)
                    && EpaDockLink.Cur!.Links.Any(l => l.Id == nPa && l.Handle == hPa) && EpaDockLink.Cur!.Links.All(l => l.Id != nPb);
                var ea1 = s1.Edits.Pipes.GetValueOrDefault(nPa);
                string note1 = EpaDockLink.LastSymNote;
                bool valOk = ea1 != null && Math.Abs((ea1.Loss ?? 0) - 3) < 1e-9 && (ea1.Status.Length == 0 || ea1.Status == "Open") && !s1.Edits.Pipes.ContainsKey(nPb)
                    && note1.Contains("부손실 더함") && note1.Contains("설명") && !s1.Edits.Nodes.ContainsKey(j1)
                    && s1.Controls.Contains($"LINK {nPa} OPEN AT TIME 2") && HydroControlRefs.Refs(s1.Controls).All(r => r.Id != nPb);
                Check("㊼-2 ① EPA 펌프(두 다른 선 사이)의 기호를 지움 = 관 하나(곧은 토막으로 이음 · 캐드 선도 하나 · 수리 길이 200 + 180) · 이름 = 앞 관의 EPANET 이름(이름으로 확인)",
                    joinOk, $"관 {a1.Count} · 길이 {(a1.Count > 0 ? a1[0].HydLength : 0):0.###} · 선 {la1.A.X:0.#}~{la1.B.X:0.#} · 이름 {nPa} · {note1}");
                Check("㊼-2 ① 합칠 때 — 부손실 더함(1 + 2 = 3) · 설명이 다르면 알림 · 없어진 절점의 넣은 값 지움 · 제어의 뒤 관 이름 → 앞 관 이름(검토 1206 M2 · L7 · M3)",
                    valOk, $"부손실 {ea1?.Loss} · 상태 «{ea1?.Status}» · 절점 값 남음 {s1.Edits.Nodes.ContainsKey(j1)} · 제어 «{s1.Controls.Replace("\n", " / ")}»");

                // ② 수위 제어가 붙은 펌프(PU2 · 끝 절점)의 기호를 지움 → 펌프 지움 · 그 이름의 제어 2줄 · 규칙 1개(묶음 통째) 뺌 · 다른 제어 · 규칙은 그대로
                string data2 = PipeStore.GetText(db, HydroOps.Key);
                Erase(hPu2);
                cmd.EpaDockSync();
                var s2 = HydroOps.Load(db, saveSynced: false);
                string note2 = EpaDockLink.LastSymNote;
                bool ctrlOk = PumpAt(s2, 70400, 70000) == null && EpaDockLink.Cur!.Links.All(l => l.Id != nPu2)
                    && HydroControlRefs.Refs(s2.Controls).All(r => r.Id != nPu2) && s2.Controls.Contains($"LINK {nPa} OPEN AT TIME 2")
                    && !s2.Rules.Contains("RULE R1") && s2.Rules.Contains("RULE R2") && note2.Contains("제어 2줄 · 규칙 1개 뺌");
                Check("㊼-2 ② 수위 제어가 붙은 펌프를 지움 = 그 펌프를 가리키는 제어 줄 · 규칙(RULE 묶음 통째)을 빼고 알림 · 다른 제어 · 규칙은 그대로(검토 1206 M3)", ctrlOk,
                    $"제어 «{s2.Controls.Replace("\n", " / ")}» · 규칙 «{s2.Rules.Replace("\n", " / ")}» · {note2}");

                // ③ 되돌리기(U) 한 번 = 관 자료만 펌프가 있던 때로(기호는 지운 채) → 다음 보내기들이 펌프를 또 지우지 않고 기호를 새로 그림(검토 1206 M1)
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, data2);
                EpaDockLink.AfterUndo(doc, "U");
                cmd.EpaDockSync();      // 되돌린 뒤 보내기
                cmd.EpaDockSync();      // 그다음 보내기(기호 맞추기) — 전: 펌프를 또 지움
                var s3 = HydroOps.Load(db, saveSynced: false);
                string hPu2b = SymOf(PumpAt(s3, 70400, 70000));
                string note3 = EpaDockLink.LastSymNote;
                cmd.EpaDockSync();
                bool reviveOk = PumpAt(s3, 70400, 70000) != null && hPu2b.Length > 0 && hPu2b != hPu2 && Blocks().Any(b => b.H == hPu2b)
                    && PumpAt(HydroOps.Load(db, saveSynced: false), 70400, 70000) != null && EpaDockLink.Cur!.Links.Any(l => l.Kind == "Pump" && l.Id == nPu2);
                Check("㊼-2 ③ 기호를 지워 펌프를 지운 뒤 되돌리기(U) 한 번 = 다음 보내기들이 펌프를 또 지우지 않고 기호를 새로 그림(검토 1206 M1)", reviveOk,
                    $"펌프 {(PumpAt(s3, 70400, 70000) != null)} · 기호 {hPu2} → {hPu2b} · {note3}");

                // ④ 펌프의 블록 손잡이가 지워진 남의 객체(우리 기호 아님)를 가리킴 → 사람이 지운 것으로 안 봄: 펌프 그대로 · 기호를 새로(검토 1206 L3)
                var junkId = MakePl(db, "DHP시험_딴것", (72000, 72000), (72010, 72000));
                string hJunk = junkId.Handle.ToString();
                Erase(hJunk);
                var s4 = HydroOps.Load(db, saveSynced: false);
                var pu2c = PumpAt(s4, 70400, 70000);
                if (pu2c != null) pu2c.Props = new Dictionary<string, string>(pu2c.Props) { [PumpBlocks.Key] = hJunk };
                HydroOps.Save(db, s4);
                cmd.EpaDockSync();
                var s5 = HydroOps.Load(db, saveSynced: false);
                string hPu2d = SymOf(PumpAt(s5, 70400, 70000));
                bool foreignOk = pu2c != null && PumpAt(s5, 70400, 70000) != null && hPu2d.Length > 0 && hPu2d != hJunk && Blocks().Any(b => b.H == hPu2d) && Blocks().All(b => b.H != hPu2b);
                Check("㊼-2 ④ 블록 손잡이가 지워진 남의 객체를 가리킴 = 사람이 지운 기호로 안 봄(펌프 그대로 · 기호를 새로 · 옛 기호는 주인 없는 것으로 지움)(검토 1206 L3)", foreignOk,
                    $"펌프 {(PumpAt(s5, 70400, 70000) != null)} · 손잡이 {hJunk} → {hPu2d}");

                // ⑤ 기호가 잠긴 레이어 → [펌프 · 밸브 지우기] 거절(까닭 · 아무것도 안 바꿈) · 잠금을 풀면 — 고리(두 관의 먼 끝이 같은 절점)라 앞뒤 관은 안 합치고 펌프만 지움
                var pb3 = Blocks().FirstOrDefault(b => b.H == hPu3);
                int c5 = LayerCurves(db, lay).Count;
                SetLock(PumpBlocks.Layer, true);
                Go(cmd.EpaDockDrop, A(("kind", "SPECIAL"), ("x", F(pb3.At.X)), ("y", F(pb3.At.Y))));
                string rLock = last();
                bool lockOk = pb3.H != null && rLock.Contains("잠긴 레이어") && PumpAt(HydroOps.Load(db, saveSynced: false), 70100, 71100) != null && Blocks().Any(b => b.H == hPu3);
                SetLock(PumpBlocks.Layer, false);
                Go(cmd.EpaDockDrop, A(("kind", "SPECIAL"), ("x", F(pb3.At.X)), ("y", F(pb3.At.Y))));
                string rLoop = last();
                var s6 = HydroOps.Load(db, saveSynced: false);
                bool loopOk = rLoop.Contains("먼 끝이 같은 절점") && PumpAt(s6, 70100, 71100) == null && s6.Pipes.Count(q => q.Source == "DWG:" + raId.Handle) == 1
                    && s6.Pipes.Count(q => q.Source == "DWG:" + rbId.Handle) == 1 && LayerCurves(db, lay).Count == c5 && Blocks().All(b => b.H != hPu3);
                Check("㊼-2 ⑤ 기호가 잠긴 레이어면 [펌프 · 밸브 지우기] 거절(까닭) · 풀면 지움 — 두 관 고리(먼 끝이 같은 절점)는 합치지 않음(양 끝이 같은 관이 안 생기게)(검토 1206 L7 · L1)",
                    lockOk && loopOk, $"«{rLock}» · «{rLoop}» · 선 {c5} → {LayerCurves(db, lay).Count}");

                // ⑥ [관 위 절점 지우기] LINE(거꾸로) + 폴리선(거꾸로) · 두 관의 상태가 다름(Q1 Closed) — 물음(처음 값 = 아니오 → 안 바꿈) · yes=1 이면 하나로(폴리선이 남음 · 앞 관 이름 · 상태 = 앞 관)
                string nQ1 = LinkOf(hQ1), nQ2 = LinkOf(hQ2);
                var e6 = HydroOps.Load(db, saveSynced: false);
                e6.Edits.Pipes[nQ1] = new HydroEdits.PipeEdit { Status = "Closed", At = HydroEdits.AtText((70200, 70500), (70000, 70500)) };
                HydroOps.Save(db, e6);
                cmd.EpaDockSync();
                int c6 = LayerCurves(db, lay).Count;
                Go(cmd.EpaDockDrop, A(("kind", "JUNC"), ("x", "70200"), ("y", "70500")));
                string rNo = last();
                bool askOk = rNo.Contains("지우기 안 함") && rNo.Contains("상태") && LayerCurves(db, lay).Count == c6 && HydroOps.Load(db, saveSynced: false).Pipes.Any(q => q.Source == "DWG:" + hQ1);
                Go(cmd.EpaDockDrop, A(("kind", "JUNC"), ("x", "70200"), ("y", "70500"), ("yes", "1")));
                string rYes = last();
                var s7 = HydroOps.Load(db, saveSynced: false);
                var keep = s7.Pipes.Where(q => q.Source == "DWG:" + hQ2).ToList();
                var lq = LayerCurves(db, lay).FirstOrDefault(c => c.H == hQ2);
                bool lineOk = rYes.Contains("지움") && rYes.Contains("상태가 달라") && keep.Count == 1 && Math.Abs(keep[0].HydLength - 400) < 1e-6 && CivilUtil.FromHandle(db, hQ1).IsNull
                    && lq.H != null && Near2(lq.A, 70400, 70500) && Near2(lq.B, 70000, 70500) && LayerCurves(db, lay).Count == c6 - 1
                    && EpaDockLink.Cur!.Links.Any(l => l.Id == nQ2 && l.Handle == hQ2) && !s7.Edits.Pipes.ContainsKey(nQ1);
                Check("㊼-2 ⑥ 절점 지우기 — 두 관의 상태가 다르면 물음(처음 값 = 아니오 · 안 바꿈) · yes=1 = LINE(거꾸로) + 폴리선(거꾸로)을 폴리선 하나로(앞 관 이름 · 상태 = 앞 관)(검토 1206 M2 · M4)",
                    askOk && lineOk, $"«{rNo}» · «{rYes}» · 관 {keep.Count} · 길이 {(keep.Count > 0 ? keep[0].HydLength : 0):0.###} · 선 {lq.A.X:0.#}~{lq.B.X:0.#}");
            }
            finally
            {
                SetLock(PumpBlocks.Layer, false);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });

        Step("㊼-3 연동 — 기호 지우기: 합친 자리 곁(0.3 m)의 산 절점 값 · 제어는 그대로 · 앞뒤 관의 상태가 다르면 안 합침(검토 1206 2차 N3 · e)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_기호3";
            try
            {
                // 펌프장: 배수지 75000 — N0 — J0(75100) — 0.3 m 관 N1 — Ja(75100.3) — EPA 펌프 PA — Jb(75120.3) — N2 — 75300 — E1 — EPA 펌프 PC(75500 → 75520) — E2 — 75700
                var n0Id = MakePl(db, lay, (75000, 75000), (75100, 75000));
                var n1Id = MakePl(db, lay, (75100, 75000), (75100.3, 75000));
                var n2Id = MakePl(db, lay, (75120.3, 75000), (75300, 75000));
                var e1Id = MakePl(db, lay, (75300, 75000), (75500, 75000));
                var e2Id = MakePl(db, lay, (75520, 75000), (75700, 75000));
                string hN1 = n1Id.Handle.ToString(), hE1 = e1Id.Handle.ToString(), hE2 = e2Id.Handle.ToString();
                static RawPipe Pump(double x0, double y0, double x1, double y1)
                    => new() { Kind = "Pump", Pts = new() { new P2(x0, y0), new P2(x1, y1) }, DiaMm = 200, Rough = 130, Source = "EPA", Layer = "EPANET", Props = new() { ["Power"] = "10" } };
                var p = new HydroProject { IncludeRoutes = false };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { n0Id, n1Id, n2Id, e1Id, e2Id }, 200));
                p.Pipes.Add(Pump(75100.3, 75000, 75120.3, 75000));
                p.Pipes.Add(Pump(75500, 75000, 75520, 75000));
                p.Sources.Add(new RawSource { At = Q(75000, 75000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                static RawPipe? PumpAt(HydroProject s, double x, double y) => s.Pipes.FirstOrDefault(q => q.Kind == "Pump" && Math.Abs(q.Pts[0].X - x) < 1e-6 && Math.Abs(q.Pts[0].Y - y) < 1e-6);
                string LinkOf(string h) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == h && l.Kind == "Pipe")?.Id ?? "?";
                string PumpName(double x, double y) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Kind == "Pump" && l.Pts.Count >= 2 && Math.Abs(l.Pts[0][0] - x) < 1e-6 && Math.Abs(l.Pts[0][1] - y) < 1e-6)?.Id ?? "?";
                string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Id ?? "?";
                static string SymOf(RawPipe? q) => q?.Props.GetValueOrDefault(PumpBlocks.Key) ?? "";
                var s0 = HydroOps.Load(db, saveSynced: false);
                string hPa = SymOf(PumpAt(s0, 75100.3, 75000)), hPc = SymOf(PumpAt(s0, 75500, 75000));
                string j0 = NodeAt(75100, 75000), ja = NodeAt(75100.3, 75000), pc = PumpName(75500, 75000), nE1 = LinkOf(hE1);
                var e0 = HydroOps.Load(db, saveSynced: false);
                e0.Edits.Nodes[j0] = new HydroEdits.NodeEdit { Elev = 12, Demand = 0.5, At = HydroEdits.AtText((75100, 75000)) };
                e0.Controls = $"LINK {pc} OPEN IF NODE {j0} BELOW 50";
                HydroOps.Save(db, e0);
                cmd.EpaDockSync();

                // ① 펌프 PA 의 기호를 지움 → N1(0.3 m) + PA 자리 + N2 = 관 하나 · 없어진 절점 = Ja · Jb 뿐 — 0.3 m 곁의 산 절점 J0 의 표고 · 수요 · 다른 펌프(PC)의 제어는 그대로
                Erase(hPa);
                cmd.EpaDockSync();
                var s1 = HydroOps.Load(db, saveSynced: false);
                string note1 = EpaDockLink.LastSymNote;
                bool merged = hPa.Length > 0 && PumpAt(s1, 75100.3, 75000) == null && s1.Pipes.Count(q => q.Source == "DWG:" + hN1) == 1 && note1.Contains("앞뒤 관 합침 1");
                bool keepJ0 = s1.Edits.Nodes.TryGetValue(j0, out var ne0) && ne0.Elev == 12 && ne0.Demand == 0.5
                    && s1.Controls.Contains($"LINK {pc} OPEN IF NODE {j0} BELOW 50") && EpaDockLink.Cur!.Nodes.Any(n => n.Id == j0 && Math.Abs(n.X - 75100) < 1e-6)
                    && EpaDockLink.Cur!.Nodes.All(n => Math.Abs(n.X - 75100.3) > 1e-6 || Math.Abs(n.Y - 75000) > 1e-6);
                Check("㊼-3 ① 펌프장 J0 —0.3 m 관— Ja —펌프— Jb 에서 펌프 기호를 지움 = 합침 · J0(산 절점)의 표고 · 수요 · 다른 펌프 제어는 그대로(지우기는 오차범위 안 · 관 끝이 남은 자리는 뺌)(검토 1206 2차 N3)",
                    merged && keepJ0, $"합침 {merged} · J0 {j0} 값 {(ne0 == null ? "없음" : $"표고 {ne0.Elev} · 수요 {ne0.Demand}")} · Ja {ja} · 제어 «{s1.Controls.Replace("\n", " / ")}» · {note1}");

                // ② E1 = 닫힘(Closed) · E2 = 열림 — 사이 펌프 PC 의 기호를 지움(자동 길) → 합치지 않고 펌프만 뺌(EPANET 의 지우기처럼) · 두 관 · 두 선 그대로 · 상태 띠 알림 · PC 의 제어는 뺌
                var e2x = HydroOps.Load(db, saveSynced: false);
                e2x.Edits.Pipes[nE1] = new HydroEdits.PipeEdit { Status = "Closed", At = HydroEdits.AtText((75300, 75000), (75500, 75000)) };
                HydroOps.Save(db, e2x);
                cmd.EpaDockSync();
                Erase(hPc);
                cmd.EpaDockSync();
                var s2 = HydroOps.Load(db, saveSynced: false);
                string note2 = EpaDockLink.LastSymNote;
                var pE1 = s2.Pipes.Where(q => q.Source == "DWG:" + hE1 && q.Kind.Length == 0).ToList();
                bool apart = hPc.Length > 0 && PumpAt(s2, 75500, 75000) == null && pE1.Count == 1 && Math.Abs(pE1[0].Pts[^1].X - 75500) < 1e-6
                    && s2.Pipes.Count(q => q.Source == "DWG:" + hE2) == 1 && !CivilUtil.FromHandle(db, hE2).IsNull && EpaDockLink.Cur!.Links.All(l => l.Id != pc)
                    && s2.Edits.Pipes.TryGetValue(nE1, out var pe1) && pe1.Status == "Closed"
                    && note2.Contains("상태가 달라 안 합침") && PumpBlocks.LastStatusNote.Contains("상태가 달라 안 합침") && HydroControlRefs.Refs(s2.Controls).All(r => r.Id != pc);
                Check("㊼-3 ② 앞뒤 관의 상태가 다른 펌프의 기호를 지움(자동 길) = 합치지 않고 펌프만 뺌 · 두 관 · 두 선 · 상태 그대로 · 상태 띠 알림(검토 1206 2차 e)", apart,
                    $"펌프 {(PumpAt(s2, 75500, 75000) != null)} · E1 관 {pE1.Count} · E2 선 {!CivilUtil.FromHandle(db, hE2).IsNull} · «{PumpBlocks.LastStatusNote}» · {note2}");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });

        Step("㊼-4 연동 — 캐드에서 펌프가 든 선을 지움 = 그 펌프를 가리키는 제어 · 규칙은 INP 에 안 보냄 · 알림 · 관 자료엔 남음 · 툴킷 해석 성공(검토 1206 2차 M3)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_기호4";
            static string Sec(string inp, string name)
            {
                int i = inp.IndexOf("[" + name + "]", StringComparison.Ordinal);
                if (i < 0) return "";
                int j = inp.IndexOf("\n[", i + 1, StringComparison.Ordinal);
                return j < 0 ? inp[i..] : inp[i..j];
            }
            try
            {
                // 본관 M(77000 → 77300) · 가지 Q(77300,77000 → 77300,77200) — Q 끝에 펌프(같은 선의 토막 · 관 위 넣기가 선 끝에 둔 꼴)
                var mId = MakePl(db, lay, (77000, 77000), (77300, 77000));
                var qId = MakePl(db, lay, (77300, 77000), (77300, 77200));
                string hM = mId.Handle.ToString(), hQ = qId.Handle.ToString();
                var p = new HydroProject { IncludeRoutes = false };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { mId, qId }, 200));
                var qp = p.Pipes.Single(q => q.Source == "DWG:" + hQ);
                qp.Pts = new() { new P2(77300, 77000), new P2(77300, 77196) };
                p.Pipes.Add(new RawPipe { Kind = "Pump", Pts = new() { new P2(77300, 77196), new P2(77300, 77200) }, DiaMm = 200, Rough = 130, Source = qp.Source, Props = new() { ["Power"] = "10" } });
                p.Sources.Add(new RawSource { At = Q(77000, 77000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                var enc = HydroRunner.InpEncoding();
                string pu = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Kind == "Pump")?.Id ?? "?";
                string nM = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hM && l.Kind == "Pipe")?.Id ?? "?";
                string jT = EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - 77300) < 1e-6 && Math.Abs(n.Y - 77000) < 1e-6)?.Id ?? "?";
                var e0 = HydroOps.Load(db, saveSynced: false);
                e0.Controls = $"LINK {pu} OPEN IF NODE {jT} BELOW 50\nLINK {nM} OPEN AT TIME 1";
                e0.Rules = $"RULE R9\nIF NODE {jT} PRESSURE BELOW 10\nTHEN PUMP {pu} STATUS IS OPEN\n\nRULE R10\nIF SYSTEM CLOCKTIME >= 6 AM\nTHEN PIPE {nM} STATUS IS OPEN\n";
                HydroOps.Save(db, e0);
                cmd.EpaDockSync();
                string inp0 = File.ReadAllText(EpaDockLink.Cur!.Inp, enc);
                bool sent0 = EpaDockLink.LastCtrlNote.Length == 0 && Sec(inp0, "CONTROLS").Contains($"LINK {pu} OPEN") && Sec(inp0, "RULES").Contains("RULE R9");

                // 펌프가 든 가지 선 Q 를 지움(ERASE) → 다음 보내기: 관 자료에서 펌프 · 관이 빠짐 · 그 펌프의 제어 줄 · RULE 묶음은 INP 에 안 감 · 다른 줄은 감 · 알림 · 관 자료의 글은 그대로
                Erase(hQ);
                cmd.EpaDockSync();
                string inp1 = File.ReadAllText(EpaDockLink.Cur!.Inp, enc);
                string c1 = Sec(inp1, "CONTROLS"), r1 = Sec(inp1, "RULES");
                var s1 = HydroOps.Load(db, saveSynced: false);
                bool cut = EpaDockLink.Cur!.Links.All(l => l.Kind != "Pump") && HydroControlRefs.Refs(c1 + "\n" + r1).All(r => r.Id != pu)
                    && c1.Contains($"LINK {nM} OPEN AT TIME 1") && r1.Contains("RULE R10") && !r1.Contains("RULE R9")
                    && EpaDockLink.LastCtrlNote.StartsWith("관망에 없는 이름이라 안 보낸 제어 · 규칙 2줄", StringComparison.Ordinal)
                    && s1.Controls.Contains($"LINK {pu} OPEN IF NODE {jT} BELOW 50") && s1.Rules.Contains("RULE R9");
                // 툴킷 해석(같은 INP 만들기 — HydroNet.ToInp) — 입력 오류 없이 성공 · 경고에 알림
                var st = new EpaMode.State { P = HydroOps.Load(db, saveSynced: false) };
                EpaMode.Rebuild(doc, st);
                var res = HydroRunner.Run(st.Built!.Net, HydroOps.RunnerPath(), Path.Combine(Path.GetTempPath(), "dhpipe-epadock-test", "run-m3"));
                bool runOk = res.Ok && res.Warnings.Any(w => w.StartsWith("관망에 없는 이름이라 안 보낸", StringComparison.Ordinal));
                Check("㊼-4 펌프가 든 선을 지움(ERASE) = 그 펌프의 제어 줄 · RULE 묶음은 보낸 INP 에 없음(다른 줄은 감) · 알림 «관망에 없는 이름이라 안 보낸 제어 · 규칙 n줄» · 관 자료엔 남음 · 툴킷 해석 성공(검토 1206 2차 M3)",
                    sent0 && cut && runOk, $"지우기 전 보냄 {sent0} · 뺌 {cut} · «{EpaDockLink.LastCtrlNote}» · 해석 {res.Ok} {res.Error} · 경고 {string.Join(" / ", res.Warnings.Take(3))}");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });

        Step("㊽ 연동 — 관망 레이어가 아닌 레이어에 사람이 작도 명령으로 그린 선(끝이 관망에 닿음) = 관 · 자동 분할 · 그 레이어는 관망 레이어로 안 올림(JACK 1206 «새로 그린 선» · 검토 1206 H1 · H2)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_새선관망";
            var junk = new List<ObjectId>();
            try
            {
                EpaDockLink.CmdForTest = "LINE";      // 화면 없는 시험 — 사람이 LINE · PLINE 으로 그리는 것처럼(★검토 1206 H1: 작도 명령으로 생긴 선만 후보)
                var aId = MakePl(db, lay, (60000, 60000), (60300, 60000));
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId }, 200));
                p.Sources.Add(new RawSource { At = Q(60000, 60000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                int Pipes() => EpaDockLink.Cur!.Links.Count(l => l.Kind == "Pipe");
                bool InData(ObjectId id) => HydroOps.Load(db, saveSynced: false).Pipes.Any(q => q.Source == "DWG:" + id.Handle);
                bool Touched(ObjectId id) { var qs = HydroOps.Load(db, saveSynced: false).Pipes.Where(q => q.Source == "DWG:" + id.Handle).ToList(); return qs.Count > 0 && qs.All(q => q.Props.ContainsKey(EpaDockLink.TouchKey)); }
                int n0 = Pipes();

                // ① 관망에 안 닿은 선(다른 레이어) = 안 받음 · 버리지 않고 다음 보내기 뒤 다시 볼 줄에(검토 1206 H2)
                var farId = MakePl(db, "DHP시험_딴선", (60500, 60500), (60600, 60600));
                bool wait1 = EpaDockLink.MaybePending;
                cmd.EpaDockSync();
                bool farOk = wait1 && Pipes() == n0 && !InData(farId) && EpaDockLink.MaybeCount == 1;
                Check("㊽ ① 관망에 안 닿은 선(관망 레이어가 아닌 레이어) = 관으로 안 받음 · 버리지 않고 다음 보내기 뒤 다시 봄(검토 1206 H2)", farOk,
                    $"기다림 {wait1} · 관 {n0} → {Pipes()} · 다시 볼 후보 {EpaDockLink.MaybeCount}");
                Erase(farId.Handle.ToString());

                // ② JACK 이 겪은 일 — 레이어 0 의 폴리선, 시작 = 관 가운데(60100) → 관으로 받고 자동 분할(관망 관 +2 · 캐드 선도 그 자리에서 자름) · 레이어는 그대로 · 닿아서 받은 표시 · 알림
                var zId = MakePl(db, "0", (60100, 60000), (60100, 60150));
                cmd.EpaDockSync();
                var cs = LayerCurves(db, lay);
                string zLay;
                using (var tr = db.TransactionManager.StartOpenCloseTransaction()) zLay = ((Entity)tr.GetObject(zId, OpenMode.ForRead)).Layer;
                bool zOk = Pipes() == n0 + 2 && InData(zId) && cs.Count == 2 && cs.Any(c => Near2(c.A, 60000, 60000) && Near2(c.B, 60100, 60000)) && zLay == "0"
                    && EpaDockLink.Cur!.Nodes.Any(n => Math.Abs(n.X - 60100) < 1e-6 && Math.Abs(n.Y - 60000) < 1e-6)
                    && Touched(zId) && EpaDockLink.LastTouchNote.Contains("레이어 «0» 의 선 1개를 관망에 닿아 관으로 받음");
                Check("㊽ ② 레이어 0 에 관 가운데에서 시작하는 폴리선 = 관으로 받고 그 자리에서 자동 분할(관 +2 · 캐드 선도 자름 · 레이어 그대로 · 닿아서 받은 표시 · 처음 받은 레이어 알림)", zOk,
                    $"관 {n0} → {Pipes()} · 관 자료 {InData(zId)} · 관망 레이어 선 {cs.Count} · 레이어 {zLay} · 표시 {Touched(zId)} · «{EpaDockLink.LastTouchNote}»");

                // ③ ★[검토 1206 H1] 받은 선의 레이어(0)는 관망 레이어로 안 올림 — 그 레이어의 새 선은 닿아야만 관(닿은 선 = 받음 · 안 닿은 선 = 안 받음) ·
                //    치수 레이어에 관 위에서 시작하는 선을 복사(COPY)로 만듦 = 후보 아님 · 기호 블록을 분해(EXPLODE)한 조각 = 기호 레이어(옛 정의 «0» 도 맞추기가 고침)
                List<string> DefLayers()
                {
                    using var tr = db.TransactionManager.StartOpenCloseTransaction();
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    return new[] { PumpBlocks.PumpName, PumpBlocks.ValveName }.Where(n => bt.Has(n))
                        .SelectMany(n => ((BlockTableRecord)tr.GetObject(bt[n], OpenMode.ForRead)).Cast<ObjectId>().Select(i => ((Entity)tr.GetObject(i, OpenMode.ForRead)).Layer)).ToList();
                }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    // 옛 블록 정의(속 객체 레이어 «0») 흉내
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    foreach (string n in new[] { PumpBlocks.PumpName, PumpBlocks.ValveName }.Where(n => bt.Has(n)))
                        foreach (ObjectId i in (BlockTableRecord)tr.GetObject(bt[n], OpenMode.ForRead)) ((Entity)tr.GetObject(i, OpenMode.ForWrite)).LayerId = db.LayerZero;
                    tr.Commit();
                }
                bool oldDef = DefLayers().Count > 0 && DefLayers().All(l => l == "0");
                int n3 = Pipes();
                var z2Id = MakePl(db, "0", (60100, 60150), (60200, 60150));      // z 끝에 닿음
                var z3Id = MakePl(db, "0", (61000, 61000), (61100, 61000));      // 어디에도 안 닿음
                junk.Add(z3Id);
                bool pend3 = EpaDockLink.PendingNew > 0;      // 관망 레이어였다면 곧바로 새 선 모음에
                EpaDockLink.CmdForTest = "COPY";
                var cpId = MakePl(db, "DHP시험_치수", (60250, 60000), (60250, 60080));      // 관 위에서 시작 — 복사(COPY)로 생김
                junk.Add(cpId);
                EpaDockLink.CmdForTest = "LINE";
                cmd.EpaDockSync();
                bool defFixed = DefLayers().Count > 0 && DefLayers().All(l => l == PumpBlocks.Layer);
                var pieces = new List<ObjectId>();
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    // 기호 블록을 관 위에 놓고 분해(EXPLODE) — 조각의 끝이 관에 닿게 크게(작도 명령 중이라고 해도 후보가 안 되어야)
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var had = new HashSet<ObjectId>(ms.Cast<ObjectId>());
                    var br = new BlockReference(new Point3d(60200, 60000, 0), bt[PumpBlocks.PumpName]) { ScaleFactors = new Scale3d(100) };
                    ms.AppendEntity(br); tr.AddNewlyCreatedDBObject(br, true);
                    had.Add(br.ObjectId);
                    br.ExplodeToOwnerSpace();
                    foreach (ObjectId i in ms) if (!had.Contains(i)) pieces.Add(i);
                    br.Erase();
                    tr.Commit();
                }
                junk.AddRange(pieces);
                bool pieceLay;
                using (var tr = db.TransactionManager.StartOpenCloseTransaction()) pieceLay = pieces.Count > 0 && pieces.All(i => ((Entity)tr.GetObject(i, OpenMode.ForRead)).Layer == PumpBlocks.Layer);
                cmd.EpaDockSync();
                bool h1Ok = oldDef && defFixed && pieceLay && !pend3 && Pipes() == n3 + 1 && InData(z2Id) && Touched(z2Id) && !InData(z3Id) && !InData(cpId) && pieces.All(i => !InData(i));
                Check("㊽ ③ 받은 선의 레이어(0)는 관망 레이어로 안 올림 — 그 레이어의 새 선은 닿은 것만 관 · 안 닿은 선 · 관 위에서 시작하는 복사(COPY) 선 · 기호 분해 조각(옛 정의도 기호 레이어로 고침) = 관 아님(검토 1206 H1)",
                    h1Ok, $"옛 정의 {oldDef} → 고침 {defFixed} · 조각 {pieces.Count}(기호 레이어 {pieceLay}) · 새 선 모음 {pend3} · 관 {n3} → {Pipes()} · 닿은 선 {InData(z2Id)} · 안 닿은 선 {InData(z3Id)} · 복사 {InData(cpId)}");

                // ④ LINE 명령처럼 이어 그린 두 토막(관망 레이어 아님 · 뒤 토막을 먼저 그림) — 관 끝(60300)에 닿은 토막 + 그 끝에 이은 토막 = 둘 다 관
                const string chain = "DHP시험_사슬";
                ObjectId l2Id, l1Id;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    CivilUtil.EnsureLayer(db, tr, chain, 3);
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var l2 = new Line(new Point3d(60300, 60100, 0), new Point3d(60400, 60100, 0)) { Layer = chain };
                    var l1 = new Line(new Point3d(60300, 60000, 0), new Point3d(60300, 60100, 0)) { Layer = chain };
                    ms.AppendEntity(l2); tr.AddNewlyCreatedDBObject(l2, true);
                    ms.AppendEntity(l1); tr.AddNewlyCreatedDBObject(l1, true);
                    l2Id = l2.ObjectId; l1Id = l1.ObjectId;
                    tr.Commit();
                }
                int n4 = Pipes();
                string dataBefore = PipeStore.GetText(db, HydroOps.Key);
                cmd.EpaDockSync();
                bool chainOk = Pipes() == n4 + 2 && InData(l1Id) && InData(l2Id);
                // 되돌리기 뒤 다시 찾기 — 관 자료만 받기 전으로(선은 그대로) → 되돌린 뒤 보내기가 두 선을 다시 넣음(같은 기준)
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, dataBefore);
                EpaDockLink.AfterUndo(doc, "U");
                cmd.EpaDockSync();
                bool rescan = Pipes() == n4 + 2 && InData(l1Id) && InData(l2Id) && Touched(l1Id) && Touched(l2Id);
                Check("㊽ ④ 이어 그린 선(LINE 토막 둘 · 뒤 토막을 먼저 그림) = 둘 다 관 · 되돌리기 뒤 다시 찾기도 같은 기준", chainOk && rescan,
                    $"관 {n4} → 받음 {chainOk} · 되돌린 뒤 {rescan}({Pipes()})");

                // ⑤ ★[검토 1206 H2] 두 명령에 걸쳐 이어 그린 선 — L1(배수지 자리 = 관 끝에 닿음)을 받은 뒤 아직 안 보낸 사이 L2(L1 끝에서 시작 · 보낸 관망에는 안 닿음) = 둘 다 관
                const string seq = "DHP시험_이음";
                var h1Id = MakePl(db, seq, (60000, 60000), (59900, 60000));
                int t1 = EpaDockLink.TakeTouching(db);      // 한가할 때 받음(아직 안 보냄)
                var h2Id = MakePl(db, seq, (59900, 60000), (59900, 59900));
                int t2 = EpaDockLink.TakeTouching(db);
                int n5 = Pipes();
                cmd.EpaDockSync();
                bool seqOk = t1 == 1 && t2 == 1 && InData(h1Id) && InData(h2Id) && Pipes() == n5 + 2;
                // 거꾸로 — 안 닿는 L4 를 먼저(기다림) · 다음 명령에 L2 끝에서 L4 시작까지 L3 → 보낸 뒤 L4 도 다시 봐서 관
                var h4Id = MakePl(db, seq, (59800, 59800), (59700, 59800));
                int t4 = EpaDockLink.TakeTouching(db);
                var h3Id = MakePl(db, seq, (59900, 59900), (59800, 59800));
                cmd.EpaDockSync();
                bool l4wait = InData(h3Id) && !InData(h4Id);
                int t5 = EpaDockLink.TakeTouching(db);      // 보낸 뒤 한가할 때 — 이제 L3 에 닿음
                cmd.EpaDockSync();
                bool againOk = t4 == 0 && l4wait && t5 == 1 && InData(h4Id);
                Check("㊽ ⑤ 두 명령에 걸쳐 이어 그린 선(앞 선이 아직 안 보내진 사이 L1 → L2) = 둘 다 관 · 안 닿아 기다린 선(L4)은 보낸 뒤 다시 봐서 이어졌으면 관(검토 1206 H2)",
                    seqOk && againOk, $"L1 {t1} · L2 {t2} · 관 {n5} → +{Pipes() - n5} · L4 기다림 {t4 == 0} → L3 뒤 {l4wait} → 다시 봄 {t5} · 관 자료 {InData(h4Id)}");

                // ⑥ 결과 그림 · 범례(우리가 그림) = 관 아님
                int n6 = Pipes(), m6 = EpaDockLink.MaybeCount;
                Go(cmd.EpaDockRun);
                int drawn = CivilUtil.GroupCount(db, EpaDockLink.Group);
                Go(cmd.EpaDockLegend, A(("x", "59800"), ("y", "60300")));
                int legend = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup);
                bool waitR = EpaDockLink.PendingNew > 0 || EpaDockLink.MaybeCount > m6;
                cmd.EpaDockSync();
                Check("㊽ ⑥ 결과 색 · 글 · 범례를 그려도 관이 안 늘어남(우리가 그린 것은 새 선으로 안 받음)", drawn > 0 && legend > 0 && !waitR && Pipes() == n6,
                    $"결과 {drawn} · 범례 {legend} · 새 후보 {waitR} · 관 {n6} → {Pipes()}");

                // ⑦ ★[검토 1206 2차 a] 관망 레이어가 아닌 레이어의 닫힌 선 = 후보 아님 — 첫 점 = 끝 점(관 끝 60300 에서 시작해 돌아옴) · 닫힌 폴리선(꼭짓점이 관 가운데 60250)
                int n7 = Pipes();
                var ringId = MakePl(db, "0", (60300, 60000), (60350, 59950), (60400, 60000), (60300, 60000));
                junk.Add(ringId);
                ObjectId boxId;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = "0" };
                    pl.AddVertexAt(0, new Point2d(60250, 60000), 0, 0, 0);
                    pl.AddVertexAt(1, new Point2d(60250, 59900), 0, 0, 0);
                    pl.AddVertexAt(2, new Point2d(60200, 59900), 0, 0, 0);
                    pl.Closed = true;
                    boxId = ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                    tr.Commit();
                }
                junk.Add(boxId);
                cmd.EpaDockSync();
                bool ringOk = Pipes() == n7 && !InData(ringId) && !InData(boxId);
                Check("㊽ ⑦ 관망 레이어가 아닌 레이어의 닫힌 선(첫 점 = 끝 점 · 닫힌 폴리선) = 관망에 닿아도 관 후보 아님(검토 1206 2차 a)", ringOk,
                    $"관 {n7} → {Pipes()} · 첫 점 = 끝 점 {InData(ringId)} · 닫힌 폴리선 {InData(boxId)}");

                // ⑧ ★[검토 1206 2차 N2] 안 닿아 기다린 선은 «보내기 2번 또는 2분» 가운데 먼저 오는 때까지만 다시 봄 — 보내기 2번 뒤 버림 · 2분이 지나면(시험은 0분) 곧바로 버림
                var w1Id = MakePl(db, "DHP시험_딴선", (62000, 62000), (62100, 62000));
                junk.Add(w1Id);
                var seen = new bool[4];
                seen[0] = EpaDockLink.MaybeHas(w1Id);      // 그림 → 후보
                cmd.EpaDockSync();                          // 처음 봄: 안 닿음 → 기다림 · 보낸 뒤 다시 볼 줄에(보내기 1)
                seen[1] = EpaDockLink.MaybeHas(w1Id);
                cmd.EpaDockSync();                          // 다시 봄 → 기다림(보내기 2)
                seen[2] = EpaDockLink.MaybeHas(w1Id);
                cmd.EpaDockSync();                          // 다시 봄 → 보내기 2번이 지남 → 버림
                seen[3] = EpaDockLink.MaybeHas(w1Id);
                EpaDockLink.WaitFor = TimeSpan.Zero;
                var w2Id = MakePl(db, "DHP시험_딴선", (62000, 62100), (62100, 62100));
                junk.Add(w2Id);
                cmd.EpaDockSync();                          // 처음 봄 → 기다림 → 보낸 뒤: 기다린 시간이 지남 → 다시 안 보고 버림
                bool w2Gone = !EpaDockLink.MaybeHas(w2Id);
                EpaDockLink.WaitFor = TimeSpan.FromMinutes(2);
                bool waitOk = seen[0] && seen[1] && seen[2] && !seen[3] && w2Gone && !InData(w1Id) && !InData(w2Id);
                Check("㊽ ⑧ 안 닿아 기다린 선 = 보내기 2번 뒤엔 다시 안 봄(버림) · 기다린 시간(2분 — 시험은 0분)이 지나면 곧바로 버림(검토 1206 2차 N2)", waitOk,
                    $"후보 {string.Join(" → ", seen)} · 시간 지남 버림 {w2Gone}");

                // ⑨ ★[검토 1206 2차 N1] 닿아서 받은 선을 편집 명령으로 고침 — JOIN(LINE 둘 → 폴리선 하나 · 옛 선 둘 지움) · BREAK(선을 줄이고 뒤 토막을 새 선으로)
                //    = 같은 명령에 같은 레이어에 생긴 선도 후보(닿음 검사 그대로) · 관 수 · 관경(넣은 값)이 그대로 · EPANET 에서 넣은 값(부손실 · 설명)도 새 선으로
                const string ed = "DHP시험_편집";
                ObjectId k1Id, k2Id, k3Id;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    CivilUtil.EnsureLayer(db, tr, ed, 5);
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    ObjectId L(double x0, double y0, double x1, double y1)
                    {
                        var l = new Line(new Point3d(x0, y0, 0), new Point3d(x1, y1, 0)) { Layer = ed };
                        ms.AppendEntity(l); tr.AddNewlyCreatedDBObject(l, true);
                        return l.ObjectId;
                    }
                    k1Id = L(60400, 60100, 60400, 60200);      // 사슬 L2 끝(60400,60100)에 닿음
                    k2Id = L(60400, 60200, 60500, 60200);      // K1 끝에서 꺾임
                    k3Id = L(60400, 60200, 60300, 60200);      // 꺾인 자리의 가지(JOIN 뒤에도 그 자리가 절점)
                    tr.Commit();
                }
                cmd.EpaDockSync();
                string hK1 = k1Id.Handle.ToString(), hK2 = k2Id.Handle.ToString(), hK3 = k3Id.Handle.ToString();
                bool kIn = Touched(k1Id) && Touched(k2Id) && Touched(k3Id);
                // 넣은 값: 관경 300(관 자료) · K1 에 EPANET 에서 넣은 부손실 2.5 · 설명
                var dk = HydroOps.Load(db, saveSynced: false);
                foreach (var q in dk.Pipes.Where(q => q.Source == "DWG:" + hK1 || q.Source == "DWG:" + hK2 || q.Source == "DWG:" + hK3)) q.DiaMm = 300;
                string nK1 = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hK1)?.Id ?? "?";
                dk.Edits.Pipes[nK1] = new HydroEdits.PipeEdit { Loss = 2.5, Description = "K1 값", At = HydroEdits.AtText((60400, 60100), (60400, 60200)), Src = "DWG:" + hK1 };
                HydroOps.Save(db, dk);
                cmd.EpaDockSync();
                List<RawPipe> OnEd() => HydroOps.Load(db, saveSynced: false).Pipes.Where(q => q.Kind.Length == 0 && q.Label == ed).ToList();
                int nJ = Pipes(), eJ = OnEd().Count;
                // JOIN 흉내 — 명령 시작 · 폴리선 하나를 그림 · 옛 LINE 둘을 지움 · 명령 끝
                EpaDockLink.CmdForTest = "JOIN";
                EpaDockLink.CmdBegin(doc, "JOIN");
                var jId = MakePl(db, ed, (60400, 60100), (60400, 60200), (60500, 60200));
                Erase(hK1); Erase(hK2);
                EpaDockLink.CmdEnd(doc, "JOIN");
                EpaDockLink.CmdForTest = "LINE";
                cmd.EpaDockSync();
                var afterJ = OnEd();
                var inpJ = EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding()));
                bool lossJ = inpJ.Pipes.Values.Any(ip => Math.Abs(ip.Loss - 2.5) < 1e-9);
                bool editJ = HydroOps.Load(db, saveSynced: false).Edits.Pipes.Values.Any(e => e.Description == "K1 값" && e.Src != "DWG:" + hK1);
                int pJ = Pipes();
                bool joinOk = kIn && pJ == nJ && afterJ.Count == eJ && afterJ.All(q => Math.Abs(q.DiaMm - 300) < 1e-6) && InData(jId) && Touched(jId) && lossJ && editJ;
                // BREAK 흉내 — K3(60400 → 60300)를 60350 까지로 줄이고 뒤 토막(60350 → 60300)을 새 선으로
                EpaDockLink.CmdForTest = "BREAK";
                EpaDockLink.CmdBegin(doc, "BREAK");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    ((Line)tr.GetObject(k3Id, OpenMode.ForWrite)).EndPoint = new Point3d(60350, 60200, 0);
                    tr.Commit();
                }
                var bId = MakePl(db, ed, (60350, 60200), (60300, 60200));
                EpaDockLink.CmdEnd(doc, "BREAK");
                EpaDockLink.CmdForTest = "LINE";
                cmd.EpaDockSync();
                var k3p = HydroOps.Load(db, saveSynced: false).Pipes.Where(q => q.Kind.Length == 0 && (q.Source == "DWG:" + hK3 || q.Source == "DWG:" + bId.Handle)).ToList();
                bool breakOk = Pipes() == pJ + 1 && k3p.Count == 2 && k3p.All(q => Math.Abs(q.DiaMm - 300) < 1e-6) && Touched(bId);
                Check("㊽ ⑨ 닿아서 받은 LINE 둘을 JOIN(폴리선 하나 · 옛 선 지움) = 관 수 · 관경 300 그대로 · EPANET 에서 넣은 값(부손실 · 설명)도 새 선으로 · BREAK 로 나눔 = 관 둘(관경 그대로)(검토 1206 2차 N1)",
                    joinOk && breakOk,
                    $"받음 {kIn} · JOIN: 관 {nJ} → {pJ} · 편집 레이어 관 {eJ} → {afterJ.Count}(관경 {string.Join("/", afterJ.Select(q => q.DiaMm))}) · 새 선 {InData(jId)} · 부손실 {lossJ} · 넣은 값 {editJ} · "
                    + $"BREAK: 관 {pJ} → {Pipes()} · 토막 {k3p.Count}(관경 {string.Join("/", k3p.Select(q => q.DiaMm))}) · 표시 {Touched(bId)}");

                // ⑩ ★[1207 P2 · P4] 편집 명령(EXPLODE 흉내)이 지켜보던 선을 지우며 같은 레이어에 새 선 둘 — 옛 관과 겹치는 선(같은 자리)은 받고(관경 그대로),
                //    옛 관 끝에 한 점만 닿은 선(건물 조각 같은 것)은 후보도 아니고 값도 안 물려받음(전: 같은 레이어면 후보 → 닿아서 관이 됨)
                int pB = Pipes();
                EpaDockLink.CmdForTest = "EXPLODE";
                EpaDockLink.CmdBegin(doc, "EXPLODE");
                Erase(bId.Handle.ToString());
                var b2Id = MakePl(db, ed, (60350, 60200), (60300, 60200));
                var xId = MakePl(db, ed, (60300, 60200), (60300, 60300));
                junk.Add(xId);
                EpaDockLink.CmdEnd(doc, "EXPLODE");
                EpaDockLink.CmdForTest = "LINE";
                cmd.EpaDockSync();
                var b2p = HydroOps.Load(db, saveSynced: false).Pipes.Where(q => q.Kind.Length == 0 && q.Source == "DWG:" + b2Id.Handle).ToList();
                Check("㊽ ⑩ 편집 명령이 만든 새 선 — 옛 관과 겹치는 선만 후보(관경 그대로) · 한 점만 닿은 같은 레이어의 새 선은 관이 아님(1207 P2 · P4)",
                    Pipes() == pB && b2p.Count == 1 && Math.Abs(b2p[0].DiaMm - 300) < 1e-6 && !InData(xId),
                    $"관 {pB} → {Pipes()} · 겹치는 새 선 {b2p.Count}(관경 {string.Join("/", b2p.Select(q => q.DiaMm))}) · 한 점만 닿은 선이 관 자료에 {InData(xId)}");
            }
            finally
            {
                EpaDockLink.CmdForTest = null;
                EpaDockLink.WaitFor = TimeSpan.FromMinutes(2);
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaDockTools.ClearLegend(db); } catch { }
                foreach (var id in junk)
                    try { if (!id.IsErased) Erase(id.Handle.ToString()); } catch { }
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });
    }
}
