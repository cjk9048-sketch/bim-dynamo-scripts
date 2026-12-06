using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[JACK 1206 «도킹팝업에 inp파일부르기기능넣어줘 inp부르면 관망도로 들어오게» · 관망이 있으면 «더하기»]
//   [INP 불러오기](DHEPADOCKLOAD · EpaInpLoad)를 화면 없는 Civil 에서 실제로 돌린다 — 빈 도면 왕복(개수 · 길이 · 관경 · 수요 · 툴킷 압력) ·
//   더하기(이름 겹침 · 흐름 단위 · 같은 자리 절점 · 연동 중 곧바로 보냄) · 기호 블록 · 좌표 없는 파일 거절 · 관 약 2,000개 걸린 시간.
public sealed partial class SelfTest
{
    private void DockLoad(Document doc, Database db)
    {
        var cmd = new Commands.PipeCommands();
        void Go(Action run, Dictionary<string, string>? args = null) { EpaDockTools.ClearLast(); PipeArgs.Set("", args ?? new()); run(); }
        string last() => EpaDockTools.Last;
        var enc = HydroRunner.InpEncoding();
        static bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

        Step("㊾ [INP 불러오기] — 빈 도면 왕복 · 더하기(이름 겹침 · 단위 · 같은 자리 절점) · 기호 블록 · 좌표 없으면 거절 · 관 2,000개(JACK 1206)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            var sym0 = SymHandles(db);
            string dir = Path.Combine(Path.GetTempPath(), "dhpipe-inpload-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var layers = new List<string>();
            string Put(string name, string text) { string f = Path.Combine(dir, name); File.WriteAllText(f, text.Replace("\r", ""), enc); layers.Add(EpaInpLoad.LayerOf(f)); return f; }
            int NewSyms() => SymHandles(db).Count(h => !sym0.Contains(h));
            try
            {
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, new HydroProject { IncludeRoutes = false });

                // ① 빈 도면 — 관 7(P2 는 꺾인 점 하나 · 파일 길이 250 ≠ 모양 223.6) · 펌프 · 밸브 · 배수지 · 탱크 · 패턴 · 곡선 · 제어
                const string inp1 = @"[TITLE]
DH 시험 — INP 불러오기 왕복

[JUNCTIONS]
;ID  Elev  Demand  Pattern
 J1  10  1
 J2  12  5  PAT1
 J3  11  3
 J4  9   2
 J5  9   0
 J6  8   1
 J7  9   3
 J8  9   2

[RESERVOIRS]
 R1  60

[TANKS]
 T1  40  3  0  6  12  0

[PIPES]
 P1  R1  J1  100  300  120  0    Open
 P2  J1  J2  250  200  110  0.5  Open
 P3  J2  J3  200  150  100  0    Open
 P4  J3  T1  200  150  100  0    Open
 P5  J1  J4  200  150  100  0    Open
 P6  J5  J6  100  150  100  0    Open
 P7  J7  J8  100  100  100  0    Open

[PUMPS]
 PU1  J4  J5  HEAD C1

[VALVES]
 V1  J6  J7  150  PRV  30  0

[PATTERNS]
 PAT1  1.0  1.2  0.8

[CURVES]
 C1  10  20

[CONTROLS]
 LINK P3 CLOSED IF NODE T1 ABOVE 5.5

[TIMES]
 Duration 0

[OPTIONS]
 Units LPS
 Headloss H-W

[COORDINATES]
 J1  70100  70000
 J2  70100  70200
 J3  70300  70200
 J4  70300  70000
 J5  70400  70000
 J6  70500  70000
 J7  70600  70000
 J8  70700  70000
 R1  70000  70000
 T1  70300  70400

[VERTICES]
 P2  70150  70100

[END]
";
                string f1 = Put("DHP시험_불러오기왕복.inp", inp1);
                Go(cmd.EpaDockLoad, new() { ["path"] = f1 });
                string say1 = last();
                var p1 = HydroOps.Load(db, saveSynced: false);
                var cur1 = EpaDockLink.Cur;
                var orig = EpaDockInp.Read(inp1);
                string NameOf(HydroProject p, RawPipe q) => p.Names.Of("P" + q.Uid);
                var linkIds = cur1?.Links.Select(l => l.Id).OrderBy(x => x, StringComparer.Ordinal).ToList() ?? new();
                var nodeIds = cur1?.Nodes.Select(n => n.Id).OrderBy(x => x, StringComparer.Ordinal).ToList() ?? new();
                bool idsOk = linkIds.SequenceEqual(orig.LinkIds.OrderBy(x => x, StringComparer.Ordinal)) && nodeIds.SequenceEqual(orig.NodeIds.OrderBy(x => x, StringComparer.Ordinal));
                var p2Pipe = p1.Pipes.FirstOrDefault(q => q.Kind.Length == 0 && NameOf(p1, q) == "P2");
                bool lenOk = p2Pipe != null && p2Pipe.Pts.Count == 3 && p1.Edits.Pipes.TryGetValue("P2", out var e2) && e2.Length is double l2 && Near(l2, 250) && Near(e2.Loss ?? 0, 0.5)
                    && !(p1.Edits.Pipes.TryGetValue("P1", out var e1) && e1.Length != null);
                int lines1 = LayerCurves(db, layers[0]).Count;
                bool shapeOk = p1.Pipes.Count(q => q.Kind.Length == 0) == 7 && p1.Pipes.Count(q => q.Kind == "Pump") == 1 && p1.Pipes.Count(q => q.Kind == "Valve") == 1
                    && p1.Sources.Count == 2 && lines1 == 7 && p1.Pipes.Where(q => q.Kind.Length == 0).All(q => q.Source.StartsWith("DWG:", StringComparison.Ordinal) && q.Label == layers[0]);
                bool optOk = p1.Hydro.FlowUnits == "LPS" && p1.Hydro.Headloss == "H-W" && p1.Title.Contains("왕복") && p1.Names.Epanet && p1.Controls.Contains("LINK P3 CLOSED IF NODE T1 ABOVE 5.5")
                    && p1.Patterns.Any(x => x.Id == "PAT1") && p1.Curves.Any(x => x.Id == "C1");
                int syms1 = NewSyms();
                Check("㊾ ① 빈 도면에 불러오기 = 관 7 · 펌프 · 밸브 · 배수지 · 탱크(이름 = 파일 그대로) · 파일 이름 레이어의 폴리선 7(꺾인 점 그대로) · 다른 길이 = 넣은 길이 · 파일의 옵션 · 제목 · 제어 · 기호 블록 2",
                    idsOk && lenOk && shapeOk && optOk && syms1 == 2 && say1.StartsWith("INP 불러오기", StringComparison.Ordinal) && say1.Contains("빈 관망"),
                    $"이름 {idsOk}({string.Join(",", linkIds)} / {string.Join(",", nodeIds)}) · 길이 {lenOk} · 모양 {shapeOk}(선 {lines1}) · 옵션 {optOk} · 기호 {syms1} · «{say1}»");

                // 보낸 INP 의 값 = 파일의 값(관 길이 · 관경 · 부손실 · 절점 표고 · 수요) · 툴킷 압력 = 파일을 그대로 푼 압력
                Go(cmd.EpaDockRun);
                var run = EpaDockTools.Result(doc);
                var sent = run != null ? EpaDockInp.Read(run.Inp) : null;
                var valFails = new List<string>();
                if (sent == null) valFails.Add("보낸 INP 없음");
                else
                {
                    foreach (var (id, op) in orig.Pipes)
                        if (!sent.Pipes.TryGetValue(id, out var sp) || !Near(sp.Length, op.Length, 0.01) || !Near(sp.Dia, op.Dia) || !Near(sp.Loss, op.Loss) || !Near(sp.Rough, op.Rough)) valFails.Add("관 " + id);
                    foreach (var (id, oj) in orig.Junctions)
                        if (!sent.Junctions.TryGetValue(id, out var sj) || !Near(sj.Elev, oj.Elev) || !Near(sj.Demand, oj.Demand, 1e-6)) valFails.Add("절점 " + id);
                }
                double worst = double.NaN;
                var miss = new List<string>();
                if (run != null && sent != null)
                {
                    var mine = EpaDockInp.Result(sent, run.Out);
                    string outO = EpaDockTools.RunEngine(inp1, Path.Combine(dir, "엔진"));
                    var theirs = EpaDockInp.Result(orig, outO);
                    worst = 0;
                    foreach (string id in orig.NodeIds)
                        if (mine.Nodes.TryGetValue(id, out var a) && theirs.Nodes.TryGetValue(id, out var b)) worst = Math.Max(worst, Math.Abs(a.Pressure - b.Pressure));
                        else miss.Add(id);
                }
                Check("㊾ ① 왕복 값 — 보낸 INP 의 관 길이 · 관경 · 조도 · 부손실 · 절점 표고 · 수요 = 파일 · 툴킷(2.2) 압력 = 파일을 그대로 푼 압력(0.01 m 안)",
                    valFails.Count == 0 && miss.Count == 0 && worst < 0.01, $"다른 값 {valFails.Count}({string.Join(",", valFails.Take(5))}) · 없는 절점 {miss.Count} · 압력 차 최대 {worst:0.0000} m");

                // ② 연동 중 더하기 — 흐름 단위 CMH · 손실 공식 D-W · 이름 겹침(J1 · P1 · PAT1) · X8 = J8 자리(이음) · FCV 36 CMH = 10 L/s · 제어 글의 이름
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);
                string tok1 = EpaDockLink.Cur!.Token;
                const string inp2 = @"[TITLE]
더하기

[JUNCTIONS]
 J1  15  36
 K2  14  18  PAT1
 X8  9   0
 K3  13  0

[PIPES]
 P1  X8  J1  100  150  0.1  0  Open
 Q2  J1  K2  100  100  0.1  0  Open

[VALVES]
 V9  K2  K3  100  FCV  36  0

[PATTERNS]
 PAT1  1  1  1

[CONTROLS]
 LINK P1 CLOSED IF NODE J1 ABOVE 100

[OPTIONS]
 Units CMH
 Headloss D-W

[COORDINATES]
 J1  70800  70000
 K2  70800  70100
 X8  70700  70000
 K3  70800  70200

[END]
";
                string f2 = Put("DHP시험_불러오기더하기.inp", inp2);
                Go(cmd.EpaDockLoad, new() { ["path"] = f2 });
                string say2 = last();
                var p2 = HydroOps.Load(db, saveSynced: false);
                var cur2 = EpaDockLink.Cur!;
                var l2Ids = cur2.Links.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
                var n2Ids = cur2.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
                bool namesOk = l2Ids.IsSupersetOf(new[] { "P1", "P1_2", "Q2", "V9" }) && n2Ids.IsSupersetOf(new[] { "J1", "J1_2", "K2", "K3", "J8" }) && !n2Ids.Contains("X8");
                var atJ8 = cur2.Nodes.Where(n => Near(n.X, 70700, 1e-3) && Near(n.Y, 70000, 1e-3)).ToList();
                var p12 = cur2.Links.FirstOrDefault(l => l.Id == "P1_2");
                bool joinOk = atJ8.Count == 1 && atJ8[0].Id == "J8" && p12 != null && p12.Pts.Count >= 2
                    && (Near(p12.Pts[0][0], 70700, 1e-3) && Near(p12.Pts[^1][0], 70800, 1e-3) || Near(p12.Pts[^1][0], 70700, 1e-3) && Near(p12.Pts[0][0], 70800, 1e-3));
                double dJ = p2.Edits.Nodes.TryGetValue("J1_2", out var nj) ? nj.Demand ?? double.NaN : double.NaN;
                double dK = p2.Edits.Nodes.TryGetValue("K2", out var nk) ? nk.Demand ?? double.NaN : double.NaN;
                string patK = nk != null && nk.Extra.TryGetValue("Pattern", out var pk) ? pk : "";
                var v9 = p2.Pipes.FirstOrDefault(q => q.Kind == "Valve" && NameOf(p2, q) == "V9");
                string set9 = v9 != null && v9.Props.TryGetValue("Setting", out var s9) ? s9 : "";
                bool unitOk = Near(dJ, 10, 1e-9) && Near(dK, 5, 1e-9) && patK == "PAT1_2" && p2.Patterns.Any(x => x.Id == "PAT1") && p2.Patterns.Any(x => x.Id == "PAT1_2")
                    && double.TryParse(set9, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double fcv) && Near(fcv, 10, 1e-6)
                    && p2.Hydro.FlowUnits == "LPS" && p2.Hydro.Headloss == "H-W" && !p2.Edits.Nodes.ContainsKey("X8") && p2.Edits.Nodes.TryGetValue("J8", out var n8) && Near(n8.Demand ?? double.NaN, 2);
                bool ctlOk = p2.Controls.Contains("LINK P1_2 CLOSED IF NODE J1_2 ABOVE 100") && p2.Controls.Contains("LINK P3 CLOSED IF NODE T1 ABOVE 5.5");
                bool sayOk = say2.Contains("지금 관망에 더함") && say2.Contains("흐름 단위가 다름") && say2.Contains("손실 공식이 다름") && say2.Contains("이음") && say2.Contains("새 이름") && say2.Contains("EPANET 에 바로 적용");
                int syms2 = NewSyms();
                Check("㊾ ② 연동 중 더하기 = 지금 옵션 그대로(LPS · H-W) · 수요 · FCV 를 지금 단위로(36 CMH = 10 L/s) · 겹친 이름 = 새 이름(P1_2 · J1_2 · PAT1_2 · 제어 글도) · 같은 자리 절점 = 지금 절점(J8)에 이음 · 곧바로 다시 보냄 · 기호 블록 +1",
                    namesOk && joinOk && unitOk && ctlOk && sayOk && syms2 == 3 && cur2.Token != tok1,
                    $"이름 {namesOk} · 이음 {joinOk}(J8 자리 절점 {atJ8.Count}) · 단위 {unitOk}(J1_2 {dJ} · K2 {dK} · 패턴 {patK} · FCV {set9}) · 제어 {ctlOk} · 기호 {syms2} · 다시 보냄 {cur2.Token != tok1} · «{say2}»");

                // ③ 좌표가 없는 절점(Z2) = 못 불러옴(까닭) · 아무것도 안 바뀜
                const string inp3 = @"[JUNCTIONS]
 Z1  10  1
 Z2  10  1

[RESERVOIRS]
 RZ  50

[PIPES]
 PZ1  RZ  Z1  100  100  100  0  Open
 PZ2  Z1  Z2  100  100  100  0  Open

[COORDINATES]
 RZ  71000  71000
 Z1  71100  71000

[END]
";
                int pipes3 = HydroOps.Load(db, saveSynced: false).Pipes.Count;
                string f3 = Put("DHP시험_불러오기좌표없음.inp", inp3);
                Go(cmd.EpaDockLoad, new() { ["path"] = f3 });
                string say3 = last();
                Check("㊾ ③ 좌표([COORDINATES])가 없는 절점이 있으면 못 불러옴(까닭 · 그 절점 이름) · 관 자료 · 선 그대로",
                    say3.StartsWith("못 함", StringComparison.Ordinal) && say3.Contains("좌표") && say3.Contains("Z2") && HydroOps.Load(db, saveSynced: false).Pipes.Count == pipes3 && LayerCurves(db, layers[2]).Count == 0,
                    $"«{say3}»");

                // ④ 관 약 2,000개(32 × 32 격자 · 1,985 관) — 빈 도면에 불러오기 + 보내기(관망 만들기) 걸린 시간
                EpaDockLink.SetLinked(false);
                EpaDockLink.Forget();
                HydroOps.Save(db, new HydroProject { IncludeRoutes = false });
                var sb = new System.Text.StringBuilder();
                const int G = 32;
                string Gn(int i, int j) => $"G{i}_{j}";
                sb.Append("[JUNCTIONS]\n");
                for (int i = 0; i < G; i++) for (int j = 0; j < G; j++) sb.Append($" {Gn(i, j)}  10  0.1\n");
                sb.Append("\n[RESERVOIRS]\n RG  60\n\n[PIPES]\n");
                int np = 0;
                sb.Append(" GP0  RG  G0_0  50  300  120  0  Open\n"); np++;
                for (int i = 0; i < G; i++)
                    for (int j = 0; j < G; j++)
                    {
                        if (i + 1 < G) { sb.Append($" GH{i}_{j}  {Gn(i, j)}  {Gn(i + 1, j)}  50  150  110  0  Open\n"); np++; }
                        if (j + 1 < G) { sb.Append($" GV{i}_{j}  {Gn(i, j)}  {Gn(i, j + 1)}  50  150  110  0  Open\n"); np++; }
                    }
                sb.Append("\n[OPTIONS]\n Units LPS\n Headloss H-W\n\n[COORDINATES]\n RG  99950  100000\n");
                for (int i = 0; i < G; i++) for (int j = 0; j < G; j++) sb.Append($" {Gn(i, j)}  {100000 + i * 50}  {100000 + j * 50}\n");
                sb.Append("\n[END]\n");
                string f4 = Put("DHP시험_불러오기격자.inp", sb.ToString());
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Go(cmd.EpaDockLoad, new() { ["path"] = f4 });
                long ms = sw.ElapsedMilliseconds;
                string say4 = last();
                var p4 = HydroOps.Load(db, saveSynced: false);
                var cur4 = EpaDockLink.Cur;
                PipeLog.Line($"[자가 시험] INP 불러오기 관 {np:N0} · 절점 {G * G + 1:N0} — 불러오기 + 보내기 {ms:N0} ms");
                Check($"㊾ ④ 관 {np:N0}개 · 절점 {G * G + 1:N0}개 INP = 다 들어옴 · 보냄(걸린 시간 {ms:N0} ms · 2분 안)",
                    p4.Pipes.Count == np && cur4 != null && cur4.Links.Count == np && cur4.Nodes.Count == G * G + 1 && LayerCurves(db, layers[3]).Count == np && ms < 120000,
                    $"관 자료 {p4.Pipes.Count} · 보낸 관 {cur4?.Links.Count} · 보낸 절점 {cur4?.Nodes.Count} · {ms:N0} ms · «{say4}»");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); } catch { }
                EpaDockLink.Forget();
                // 불러온 선 · 기호 지움
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    var gone = new List<ObjectId>();
                    foreach (ObjectId oid in ms)
                        if (tr.GetObject(oid, OpenMode.ForRead) is Entity e
                            && (layers.Contains(e.Layer) || e is BlockReference br && (br.Name == PumpBlocks.PumpName || br.Name == PumpBlocks.ValveName) && !sym0.Contains(br.Handle.ToString())))
                            gone.Add(oid);
                    foreach (var oid in gone) tr.GetObject(oid, OpenMode.ForWrite).Erase();
                    tr.Commit();
                }
                HydroOps.Save(db, before);
                try { Directory.Delete(dir, true); } catch { }
            }
        });
    }
}
