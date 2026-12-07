using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;
using P2 = DH.Pipe.Core.Geom.P2;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[0.72 · JACK 1206 «INP 작성기 자체를 없애고 도킹 팝업창에서 … 수요량 배분 · 누수량 검토 · 패턴 만들기»]
//   도킹 칸 «수요 · 누수 · 패턴» 카드의 명령 셋(DHEPADOCKDEMAND · DHEPADOCKLEAK · DHEPADOCKPATTERN)을 화면 없는 Civil 에서 실제로 돌린다 —
//   값은 인자로(창이 넘기는 것과 같은 키) · 넣은 값이 관 자료에 남고 · 다시 만든 관망 · 보낸 INP 에 실리는지.
public sealed partial class SelfTest
{
    private void DockDemand(Document doc, Database db)
    {
        var cmd = new Commands.PipeCommands();
        void Go(Action run, Dictionary<string, string>? args = null) { EpaDockTools.ClearLast(); PipeArgs.Set("", args ?? new()); run(); }
        static Dictionary<string, string> A(params (string K, string V)[] kv) => kv.ToDictionary(t => t.K, t => t.V);
        string last() => EpaDockTools.Last;
        static bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

        Step("㊿ [수요 배분 · 누수 배분 · 패턴 만들기] — 길이 비례 · 더하기 + 관경 범위 · 계획 급수량 · 값 없으면 거절 · 일괄 누수 emitter · 지우기 · 패턴(기본 패턴) · 연동 중 곧바로 보냄(0.72)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_수요";
            var junk = new List<ObjectId>();
            string dir = Path.Combine(Path.GetTempPath(), "dhpipe-demand-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                // 배수지(70000,70000) ─ 300 m(D200) ─ A(70300,70000) ─ 400 m(D200) ─ B(70700,70000) · A ─ 300 m(D100) ─ C(70300,70300)
                var aId = MakePl(db, lay, (70000, 70000), (70300, 70000));
                var bId = MakePl(db, lay, (70300, 70000), (70700, 70000));
                var cId = MakePl(db, lay, (70300, 70000), (70300, 70300));
                junk.AddRange(new[] { aId, bId, cId });
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId, bId }, 200));
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { cId }, 100));
                p.Sources.Add(new RawSource { At = new P2(70000, 70000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.Prepare(doc, out _);

                HydroNet Net() => EpaDockTools.Build(doc).Built!.Net;
                double At(HydroNet n, double x, double y) => n.Nodes.Where(q => q.Kind == HydroNodeKind.Junction && Near(q.X, x, 0.01) && Near(q.Y, y, 0.01)).Select(q => q.Demand).DefaultIfEmpty(double.NaN).First();
                double Sum(HydroNet n) => n.Nodes.Where(q => q.Kind == HydroNodeKind.Junction).Sum(q => q.Demand);

                // ① 관 길이 비례 10 L/s — 관의 몫 3 · 4 · 3 → 배수지 쪽 관은 A 에 모두 · 나머지는 양 끝에 반씩: A 6.5 · B 2 · C 1.5
                Go(() => cmd.EpaDockDemand(), A(("method", "length"), ("total", "10")));
                var n1 = Net();
                Check("㊿ ① 수요 배분(관 길이 비례 10 L/s) = A 6.5 · B 2 · C 1.5(배수지 쪽 관의 몫은 다른 끝에 모두) · 합 10 · 관 자료에 남음",
                    Near(At(n1, 70300, 70000), 6.5) && Near(At(n1, 70700, 70000), 2) && Near(At(n1, 70300, 70300), 1.5) && Near(Sum(n1), 10) && last().StartsWith("수요 배분(관 길이 비례 · 바꾸기)"),
                    $"A {At(n1, 70300, 70000):0.###} · B {At(n1, 70700, 70000):0.###} · C {At(n1, 70300, 70300):0.###} · 합 {Sum(n1):0.###} · {last()}");

                // ② 더하기 + 관경 100 이하만 3 L/s — 가지 관(D100) 하나: A + 1.5 · C + 1.5
                Go(() => cmd.EpaDockDemand(), A(("method", "length"), ("total", "3"), ("maxd", "100"), ("mode", "add")));
                var n2 = Net();
                Check("㊿ ② 더하기 + 받을 관경 100 mm 이하(가지 관만) 3 L/s = A 8 · B 2 · C 3 · 합 13",
                    Near(At(n2, 70300, 70000), 8) && Near(At(n2, 70700, 70000), 2) && Near(At(n2, 70300, 70300), 3) && Near(Sum(n2), 13),
                    $"A {At(n2, 70300, 70000):0.###} · B {At(n2, 70700, 70000):0.###} · C {At(n2, 70300, 70300):0.###} · 합 {Sum(n2):0.###}");

                // ③ 계획 급수량 864 ㎥/일 × 50 % × 시간계수 2 = 10 L/s · 바꾸기
                Go(() => cmd.EpaDockDemand(), A(("method", "plan"), ("daily", "864"), ("share", "50"), ("peak", "2")));
                var n3 = Net();
                Check("㊿ ③ 계획 급수량 864 ㎥/일 × 50 % × 2 = 10 L/s · 바꾸기 = 합 10(앞 13 을 갈음) · A 6.5",
                    Near(Sum(n3), 10) && Near(At(n3, 70300, 70000), 6.5), $"합 {Sum(n3):0.###} · A {At(n3, 70300, 70000):0.###} · {last()}");

                // ④ 값이 없거나 틀리면 거절 — 관 자료 그대로
                Go(() => cmd.EpaDockDemand(), A(("method", "length")));
                string no1 = last();
                Go(() => cmd.EpaDockDemand(), A(("method", "length"), ("total", "5"), ("mind", "500")));
                string no2 = last();
                Check("㊿ ④ 총 수요 없음 · 받을 관 없음(관경 500 이상) = «못 함 — …» · 수요 그대로",
                    no1.StartsWith("못 함") && no1.Contains("총 수요") && no2.StartsWith("못 함") && Near(Sum(Net()), 10), $"«{no1}» · «{no2}» · 합 {Sum(Net()):0.###}");

                // ⑤ 일괄 누수 86.4 ㎥/일(= 1 L/s) · 평균 수압 40 m · N1 1 → 접합점 셋에 emitter 1/3 ÷ 40 · 옵션 Emitter Exponent 1 · INP [EMITTERS] 3줄
                Go(() => cmd.EpaDockLeak(), A(("method", "uniform"), ("total", "86.4"), ("avgp", "40"), ("n1", "1")));
                string leakNote = last();
                var s5 = EpaDockTools.Build(doc);
                var em5 = s5.Built!.Net.Nodes.Where(q => q.Props.TryGetValue("Emitter", out var ev) && (ev ?? "").Trim().Length > 0).ToList();
                string inp5 = EpaDockTools.InpOf(s5);
                var d5 = EpaDockInp.Read(inp5);
                double per = HydroOptions.PerLps(s5.P.Hydro.FlowUnits);      // INP 의 수요 · emitter 계수는 관망의 흐름 단위(이 도면의 처음 값 — L/s 가 아닐 수 있음)
                int emLines = 0; bool inEm = false;
                foreach (string ln in inp5.Replace("\r", "").Split('\n'))
                {
                    string t = ln.Trim();
                    if (t.StartsWith("[")) { inEm = t.Equals("[EMITTERS]", StringComparison.OrdinalIgnoreCase); continue; }
                    if (inEm && t.Length > 0 && !t.StartsWith(";")) emLines++;
                }
                bool c5 = em5.Count == 3 && em5.All(q => double.TryParse(q.Props["Emitter"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double cv) && Near(cv, 1.0 / 3 / 40 * per, 1e-6 * per));
                Check("㊿ ⑤ 누수 배분(일괄 86.4 ㎥/일 · 평균 수압 40 m · N1 1) = 접합점 3곳 emitter 계수 0.008333 L/s/m(흐름 단위로 적음) · 지수 1 · INP [EMITTERS] 3줄 · 수요는 그대로 10 L/s",
                    c5 && s5.P.Hydro.Ex("Emitter Exponent") == "1" && emLines == 3 && Near(d5.Junctions.Values.Sum(j => j.Demand) / per, 10) && leakNote.StartsWith("일괄 — 총누수 86.4"),
                    $"emitter {em5.Count}곳({string.Join("/", em5.Select(q => q.Props["Emitter"]))}) · 지수 «{s5.P.Hydro.Ex("Emitter Exponent")}» · INP {emLines}줄 · 흐름 단위 {s5.P.Hydro.FlowUnits}(× {per}) · 수요 합 {d5.Junctions.Values.Sum(j => j.Demand) / per:0.###} L/s · {leakNote}");

                // ⑥ 기준 수압이 없으면 거절 · 지우기 = emitter 없음
                Go(() => cmd.EpaDockLeak(), A(("method", "uniform"), ("total", "50")));
                string no6 = last();
                Go(() => cmd.EpaDockLeak(), A(("method", "clear")));
                var s6 = EpaDockTools.Build(doc);
                int left = s6.Built!.Net.Nodes.Count(q => q.Props.TryGetValue("Emitter", out var ev) && (ev ?? "").Trim().Length > 0);
                Check("㊿ ⑥ 누수 — 기준 수압 없음(해석 결과 · 평균 수압 둘 다 없음) = 거절 · [넣은 누수 지우기] = emitter 0곳",
                    no6.StartsWith("못 함") && no6.Contains("기준 수압 없음") && left == 0 && last().StartsWith("누수 지우기"), $"«{no6}» · 남은 emitter {left} · {last()}");

                // ⑦ 패턴 — 이틀 치 1시간 기록(낮 사인 · 야간 최소 3시 = 10) · 야간사용량 4 → 패턴 둘(24칸) · 기본 패턴 = 사용량 · INP 에 실림
                var sb = new System.Text.StringBuilder("시각,유량\n");
                for (int d = 3; d <= 4; d++)
                    for (int h = 0; h < 24; h++)
                        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"2026-11-{d:00} {h:00}:00,{(h == 3 ? 10 : 30 + 10 * Math.Sin((h - 9) / 24.0 * 2 * Math.PI)):0.###}\n");
                string csv = Path.Combine(dir, "유량.csv");
                File.WriteAllText(csv, sb.ToString(), new System.Text.UTF8Encoding(true));
                Go(() => cmd.EpaDockPattern(), A(("file", csv), ("nightuse", "4"), ("prefix", "B1"), ("base", "1")));
                var p7 = HydroOps.Load(db, saveSynced: false);
                var sup = p7.Patterns.FirstOrDefault(q => q.Id == "B1_SUPPLY");
                var use = p7.Patterns.FirstOrDefault(q => q.Id == "B1_USE");
                string inp7 = EpaDockTools.InpOf(EpaDockTools.Build(doc));
                // ★[검토 1207 H1] INP [OPTIONS] 에 «Pattern B1_USE» 줄이 있어야 함([PATTERNS] 의 이름만으로는 기본 패턴이 아님)
                bool optPat = false, inOpt = false;
                foreach (string ln in inp7.Replace("\r", "").Split('\n'))
                {
                    string t = ln.Trim();
                    if (t.StartsWith("[")) { inOpt = t.Equals("[OPTIONS]", StringComparison.OrdinalIgnoreCase); continue; }
                    var cells = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (inOpt && cells.Length >= 2 && cells[0].Equals("Pattern", StringComparison.OrdinalIgnoreCase) && cells[^1] == "B1_USE") optPat = true;
                }
                // ★[검토 1207 M1] 천 단위 쉼표 = 12500(전: 12.5) · «12,5» 는 숫자 아님
                var numOk = EpaFormWindow.Num(new Dictionary<string, string> { ["a"] = "12,500", ["b"] = "12,5", ["c"] = "1,234,567.5", ["d"] = "0.25" }, "a") == 12500
                    && EpaFormWindow.Num(new Dictionary<string, string> { ["b"] = "12,5" }, "b") == null
                    && EpaFormWindow.Num(new Dictionary<string, string> { ["c"] = "1,234,567.5" }, "c") == 1234567.5
                    && EpaFormWindow.Num(new Dictionary<string, string> { ["d"] = "0.25" }, "d") == 0.25;
                Check("㊿ ⑦-0 숫자 칸 — 천 단위 쉼표(12,500 = 12500) · 틀린 쉼표(12,5)는 숫자 아님", numOk);
                Check("㊿ ⑦ 패턴 만들기(CSV 48줄 · 야간사용량 4 · 앞붙임 B1) = «B1_SUPPLY» · «B1_USE» 24칸(평균 1) · 누수 패턴은 안 더함 · 기본 패턴 = B1_USE · INP 에 실림",
                    sup != null && use != null && sup.Mult.Count == 24 && use.Mult.Count == 24 && Near(use.Mult.Average(), 1, 1e-6) && p7.Patterns.All(q => q.Id != "B1_LEAK")
                    && p7.Hydro.Ex("Default Pattern") == "B1_USE" && optPat && last().StartsWith("패턴 만들기 — «B1_SUPPLY»"),
                    $"패턴 {string.Join(", ", p7.Patterns.Select(q => q.Id + "(" + q.Mult.Count + ")"))} · 사용 평균 {(use == null ? double.NaN : use.Mult.Average()):0.####} · 기본 «{p7.Hydro.Ex("Default Pattern")}» · INP [OPTIONS] 의 Pattern 줄 {optPat} · {last()}");
                Go(() => cmd.EpaDockPattern(), A(("file", Path.Combine(dir, "없는파일.csv"))));
                Check("㊿ ⑦-2 패턴 — 파일 없음 = 거절 · 패턴 수 그대로", last().StartsWith("못 함") && last().Contains("파일 없음") && HydroOps.Load(db, saveSynced: false).Patterns.Count == p7.Patterns.Count, last());

                // ⑧ 연동 중 — 넣자마자 보낸 INP 가 바뀜(다시 보내기를 따로 안 누름)
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                string tok0 = EpaDockLink.Cur!.Token;
                Go(() => cmd.EpaDockDemand(), A(("method", "length"), ("total", "20")));
                var sent = EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding()));
                Check("㊿ ⑧ 연동 중 수요 배분 20 L/s = 곧바로 보낸 INP 의 접합점 수요 합 20 · 알림에 «EPANET 에 바로 적용»",
                    Near(sent.Junctions.Values.Sum(j => j.Demand) / HydroOptions.PerLps(sent.Units), 20, 1e-4) && last().Contains("EPANET 에 바로 적용"),
                    $"보낸 INP 수요 합 {sent.Junctions.Values.Sum(j => j.Demand) / HydroOptions.PerLps(sent.Units):0.####} L/s({sent.Units}) · 표식 {tok0} → {EpaDockLink.Cur!.Token} · {last()}");

                // ⑨ ★[JACK 1207 «연동모드 끄면 캐드에서는 관망해석과 관련된 객체는 다 없애는 기능»] 펌프를 넣고(기호 1) 연동을 끈 뒤 걷기 = 기호 0 · 펌프는 관 자료에 그대로(블록 손잡이만 비움) ·
                //    연동 중에는 안 걷음 · 다시 연동하면 기호를 새로 그림(펌프를 지우지 않음)
                int sym0 = SymHandles(db).Count;
                Go(() => cmd.EpaDockPut(), A(("kind", "PUMP"), ("x", "70500"), ("y", "70000.2")));
                int sym1 = SymHandles(db).Count;
                Go(() => cmd.EpaDockClean());
                int symLinked = SymHandles(db).Count;
                EpaDockLink.SetLinked(false);
                Go(() => cmd.EpaDockClean());
                var pc = HydroOps.Load(db, saveSynced: false);
                int sym2 = SymHandles(db).Count, pumps2 = pc.Pipes.Count(q => q.Kind == "Pump");
                bool keyGone = pc.Pipes.Where(q => q.Kind == "Pump").All(q => !q.Props.ContainsKey(PumpBlocks.Key));
                string cleanSay = EpaDockTools.Last.Length > 0 ? EpaDockTools.Last : "";
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                int sym3 = SymHandles(db).Count, pumps3 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Kind == "Pump");
                Check("㊿ ⑨ 연동을 끄면 관망해석 객체 걷기(DHEPADOCKCLEAN) — 연동 중엔 안 걷음 · 끈 뒤 기호 0 · 펌프는 관 자료에 그대로 · 다시 연동 = 기호 새로(펌프 안 지움)",
                    sym1 == sym0 + 1 && symLinked == sym1 && sym2 == 0 && pumps2 == 1 && keyGone && sym3 == 1 && pumps3 == 1 && CivilUtil.GroupCount(db, EpaDockLink.Group) == 0,
                    $"기호 {sym0} → 넣은 뒤 {sym1} → 연동 중 걷기 {symLinked} → 끈 뒤 {sym2} → 다시 연동 {sym3} · 펌프 {pumps2}/{pumps3} · 손잡이 비움 {keyGone}");

                // ⑩ ★[JACK 1207 «연동모드일 때는 캐드 관망도에 절점도 생성되게 하고 절점을 끌어서 움직일 수 있게»] 절점 기호 = 보낸 관망의 절점 수 ·
                //    기호를 옮기면(끌기 흉내) DHEPADOCKNODEMOVE = 붙은 관 끝이 따라가고 · 넣은 수요도 그 절점에 그대로 · 기호 수 그대로 · 연동을 끄고 걷으면 0
                int dots0 = EpaNodeDots.Count(db), nodes0 = EpaDockLink.Cur!.Nodes.Count;
                var nodeC = EpaDockLink.Cur!.Nodes.First(q => Near(q.X, 70300, 0.01) && Near(q.Y, 70300, 0.01));
                double demC = At(Net(), 70300, 70300);
                using (var trm = db.TransactionManager.StartTransaction())
                {
                    var msm = (BlockTableRecord)trm.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    foreach (ObjectId oid in msm)
                    {
                        if (trm.GetObject(oid, OpenMode.ForRead) is not BlockReference br || br.Name != EpaNodeDots.JuncName) continue;
                        using var xd = br.GetXDataForApplication(EpaDockLink.XApp);
                        if (xd == null || !xd.AsArray().Any(tv => tv.Value as string == "N:" + nodeC.Id)) continue;
                        br.UpgradeOpen();
                        br.Position = new Autodesk.AutoCAD.Geometry.Point3d(70350, 70320, 0);
                        EpaDockLink.DotTouched(br.Handle.ToString());      // 사람이 끈 것으로 표시(화면에서는 객체 바뀜 사건이 함)
                    }
                    trm.Commit();
                }
                // ★[검토 1207 H1] 넣기 전에 다른 보내기가 먼저 돌아도(받기 뒤 다시 보내기 · [다시 보내기]) 끈 기호는 그 자리에 남아 있어야 함
                EpaDockLink.Prepare(doc, out _, live: true);
                Go(() => cmd.EpaDockNodeMove());
                string moveSay = last();
                double endX, endY;
                using (var trc = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var cc = (Curve)trc.GetObject(cId, OpenMode.ForRead);
                    var far = cc.StartPoint.DistanceTo(new Autodesk.AutoCAD.Geometry.Point3d(70300, 70000, 0)) < 1 ? cc.EndPoint : cc.StartPoint;
                    endX = far.X; endY = far.Y;
                }
                var nodeC2 = EpaDockLink.Cur!.Nodes.FirstOrDefault(q => q.Id == nodeC.Id);
                double demC2 = At(Net(), 70350, 70320);
                int dots1 = EpaNodeDots.Count(db);
                Check("㊿ ⑩ 절점 기호 — 연동 중 보낸 관망의 절점마다 하나 · 기호를 옮기면 붙은 관 끝 · 절점 · 넣은 수요가 따라감(DHEPADOCKNODEMOVE) · 기호 수 그대로",
                    dots0 == nodes0 && dots0 >= 4 && Near(endX, 70350, 0.01) && Near(endY, 70320, 0.01) && nodeC2 != null && Near(nodeC2.X, 70350, 0.01) && Near(nodeC2.Y, 70320, 0.01)
                    && Near(demC2, demC, 1e-6) && demC > 0 && dots1 == EpaDockLink.Cur!.Nodes.Count,
                    $"기호 {dots0}(절점 {nodes0}) → {dots1} · 관 끝 ({endX:0.###}, {endY:0.###}) · 절점 {nodeC.Id} ({nodeC2?.X:0.###}, {nodeC2?.Y:0.###}) · 수요 {demC:0.###} → {demC2:0.###} · «{moveSay}»");

                // ⑩-2 ★[JACK 1207 «노드가 찍히는 게 아니라 관로 끝이 선택될 때가 있어서 드래그하면 노드가 또 생겨»] 절점에 붙은 관 끝의 그립을 끎(끝 꼭짓점만 옮김) →
                //    저절로 보내기(DHEPADOCKSYNC)가 절점 옮기기로 바꿈: 절점 수 그대로(새 절점 안 생김) · 그 절점이 놓은 자리로 · 넣은 수요 그대로
                int nodesG0 = EpaDockLink.Cur!.Nodes.Count;
                using (var trg = db.TransactionManager.StartTransaction())
                {
                    var pg = (Autodesk.AutoCAD.DatabaseServices.Polyline)trg.GetObject(cId, OpenMode.ForWrite);
                    int gi = pg.GetPoint2dAt(0).GetDistanceTo(new Autodesk.AutoCAD.Geometry.Point2d(70300, 70000)) < 1 ? pg.NumberOfVertices - 1 : 0;
                    pg.SetPointAt(gi, new Autodesk.AutoCAD.Geometry.Point2d(70380, 70340));
                    trg.Commit();
                }
                EpaDockLink.EndTouched(cId.Handle.ToString());
                Go(() => cmd.EpaDockSync());
                string gripSay = last();
                var nodeC3 = EpaDockLink.Cur!.Nodes.FirstOrDefault(q => q.Id == nodeC.Id);
                double demC3 = At(Net(), 70380, 70340);
                Check("㊿ ⑩-2 관 끝 그립 끌기 = 절점 끌기 — 절점 수 그대로(새 절점 안 생김) · 그 절점이 놓은 자리로 · 넣은 수요 그대로 · 기호 수 = 절점 수",
                    EpaDockLink.Cur!.Nodes.Count == nodesG0 && nodeC3 != null && Near(nodeC3.X, 70380, 0.01) && Near(nodeC3.Y, 70340, 0.01) && Near(demC3, demC, 1e-6)
                    && EpaNodeDots.Count(db) == nodesG0,
                    $"절점 {nodesG0} → {EpaDockLink.Cur!.Nodes.Count} · {nodeC.Id} ({nodeC3?.X:0.###}, {nodeC3?.Y:0.###}) · 수요 {demC:0.###} → {demC3:0.###} · 기호 {EpaNodeDots.Count(db)} · «{gripSay}»");

                // ⑪ ★[JACK 1207 «펌프나 밸브는 방향도 중요하기 때문에 EPANET 과 1:1 로 동기화»] 캐드에서 펌프 방향 뒤집기 = 보낸 INP 의 양 끝이 맞바뀌고 기호가 180° ·
                //    EPANET 에서 뒤집은 것(양 끝을 맞바꾼 관망을 받음) = 캐드도 그 방향으로(다시 보낸 INP 가 EPANET 과 같음)
                (string N1, string N2) EndsOf(string linkId)
                {
                    var d = EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding()));
                    return d.Ends.TryGetValue(linkId, out var e) ? (e.N1, e.N2) : ("", "");
                }
                double SymRot()
                {
                    using var trs = db.TransactionManager.StartOpenCloseTransaction();
                    var mss = (BlockTableRecord)trs.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    foreach (ObjectId oid in mss)
                        if (trs.GetObject(oid, OpenMode.ForRead) is BlockReference br && br.Name == PumpBlocks.PumpName) return br.Rotation;
                    return double.NaN;
                }
                string pumpId = EpaDockLink.Cur!.Links.First(l => l.Kind == "Pump").Id;
                var e0 = EndsOf(pumpId);
                double r0 = SymRot();
                Go(() => cmd.EpaDockReverse(), A(("id", pumpId)));
                string revSay = last();
                var e1 = EndsOf(pumpId);
                double r1 = SymRot();
                bool cadFlip = e1 == (e0.N2, e0.N1) && Math.Abs(Math.IEEERemainder(r1 - r0 - Math.PI, 2 * Math.PI)) < 1e-6 && revSay.StartsWith("펌프 " + pumpId + " 방향 뒤집음");
                // EPANET 에서 다시 뒤집은 관망(보낸 INP 의 [PUMPS] 줄에서 양 끝만 맞바꿈)을 받음
                var sbp = new System.Text.StringBuilder();
                bool inPumps = false;
                foreach (string ln in File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding()).Replace("\r", "").Split('\n'))
                {
                    string t = ln.Trim();
                    if (t.StartsWith("[")) inPumps = t.Equals("[PUMPS]", StringComparison.OrdinalIgnoreCase);
                    var cells = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (inPumps && cells.Length >= 3 && cells[0] == pumpId) { (cells[1], cells[2]) = (cells[2], cells[1]); sbp.Append(string.Join("\t", cells)).Append("\r\n"); }
                    else sbp.Append(ln).Append("\r\n");
                }
                string flipPath = Path.Combine(dir, "뒤집은_관망.inp");
                File.WriteAllText(flipPath, sbp.ToString(), HydroRunner.InpEncoding());
                EpaDockLink.PutPull(flipPath);
                Go(() => cmd.EpaDockPull());
                var e2 = EndsOf(pumpId);
                double r2 = SymRot();
                Check("㊿ ⑪ 펌프 방향 1:1 — 캐드 [방향 뒤집기] = 보낸 INP 의 양 끝 맞바뀜 · 기호 180° / EPANET 에서 뒤집은 관망을 받음 = 캐드도 그 방향(다시 보낸 INP · 기호)",
                    cadFlip && e2 == e0 && Math.Abs(Math.IEEERemainder(r2 - r0, 2 * Math.PI)) < 1e-6,
                    $"처음 {e0.N1}→{e0.N2}({r0:0.###}) · 캐드 뒤집기 {e1.N1}→{e1.N2}({r1:0.###}) «{revSay}» · EPANET 뒤집기 받음 {e2.N1}→{e2.N2}({r2:0.###}) «{last()}»");

                // ⑫ 연동을 끄고 걷으면 절점 기호도 0
                EpaDockLink.SetLinked(false);
                Go(() => cmd.EpaDockClean());
                Check("㊿ ⑫ 연동을 끄고 걷기 = 절점 기호 0 · 펌프 기호 0(관 · 관 자료는 그대로)", EpaNodeDots.Count(db) == 0 && SymHandles(db).Count == 0 && HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Kind == "Pump") == 1,
                    $"절점 기호 {EpaNodeDots.Count(db)} · 펌프 기호 {SymHandles(db).Count}");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaDockTools.ClearLegend(db); PumpBlocks.Hide(db, HydroOps.Load(db, saveSynced: false)); EpaNodeDots.Hide(db); } catch { }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    foreach (var id in junk)
                        try { if (!id.IsNull && !id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase(); } catch { }
                    tr.Commit();
                }
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }
}
