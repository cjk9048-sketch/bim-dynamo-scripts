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
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaDockTools.ClearLegend(db); PumpBlocks.Hide(db, HydroOps.Load(db, saveSynced: false)); } catch { }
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
