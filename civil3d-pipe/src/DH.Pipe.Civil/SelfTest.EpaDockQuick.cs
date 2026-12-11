using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;
using P2 = DH.Pipe.Core.Geom.P2;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[JACK 1211 «연동 후 추가도 했는데 너무 느려 · 즉각 되게 해 주고 사용자가 눈치 채지 않는 방법으로 업데이트» · 계획_연동_즉각반영]
//   새 선 받기가 관 자료를 이어 쓰고(도면에서 다시 안 읽음 · 1단계 나) · 저장은 보내기의 한 번만(다) · 절점 기호는 새것만(가) — 그 결과가
//   «통째로 다시 보낸 것»(도면에서 다시 읽기 · 기호 전체 훑기)과 같은지: 관 자료 글 · INP(표식 줄 뺌) · 절점 기호(이름마다 하나 · 절점 자리).
//   새 선 1개 · 잇달아 5개(관망 레이어 4 + 닿은 다른 레이어 1) · 보낸 뒤 U · 보내기 전 U · 저장 실패(되돌림 · 막음 · 다음에 한 번만).
//   임시 절점 기호(화면 그림)와 «손을 뗀 사이» 보내기는 화면이 있어야 해 여기서는 못 잰다(설치 뒤 화면 확인).
public sealed partial class SelfTest
{
    private void DockQuick(Document doc, Database db)
    {
        static P2 Q(double x, double y) => new(x, y);
        var cmd = new Commands.PipeCommands();

        Step("㊿-즉 연동 즉각 반영 — 새 선 받기 = 관 자료 이어 씀 · 저장 한 번 · 절점 기호 새것만 = 통째로 다시 보낸 결과와 같음(새 선 1 · 잇달아 5 · 보낸 뒤 U · 보내기 전 U · 저장 실패)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_즉각";
            var junk = new List<ObjectId>();
            ObjectId Pl(string layer, params (double X, double Y)[] v) { var id = MakePl(db, layer, v); junk.Add(id); return id; }
            bool InData(ObjectId id) => HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "DWG:" + id.Handle) == 1;
            int Links() => EpaDockLink.Cur!.Links.Count;

            // 지금 보낸 결과 — 관 자료 글 · INP(표식 줄 뺌) · 절점 기호가 절점마다 하나 · 그 자리인지
            (string Data, string Inp, int Dots, bool DotsOk) Snap()
            {
                var cur = EpaDockLink.Cur!;
                string inp = string.Join("\n", File.ReadAllLines(cur.Inp, HydroRunner.InpEncoding()).Where(l => !l.Contains(cur.Token, StringComparison.Ordinal)));
                var at = cur.Nodes.ToDictionary(n => n.Id, n => Q(n.X, n.Y), StringComparer.Ordinal);
                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                int off = 0;
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                    foreach (ObjectId oid in ms)
                    {
                        if (tr.GetObject(oid, OpenMode.ForRead) is not BlockReference br || !EpaNodeDots.IsDot(br)) continue;
                        string tag = "";
                        using (var xd = br.GetXDataForApplication(EpaDockLink.XApp))
                            if (xd != null)
                                foreach (TypedValue tv in xd)
                                    if (tv.Value is string t && t.StartsWith("N:", StringComparison.Ordinal)) tag = t[2..];
                        seen[tag] = seen.GetValueOrDefault(tag) + 1;
                        if (!at.TryGetValue(tag, out var q) || Math.Abs(br.Position.X - q.X) > 1e-6 || Math.Abs(br.Position.Y - q.Y) > 1e-6) off++;
                    }
                }
                bool ok = off == 0 && at.Keys.All(seen.ContainsKey) && seen.Values.All(v => v == 1);
                return (PipeStore.GetText(db, HydroOps.Key), inp, seen.Values.Sum(), ok);
            }
            // 통째로 다시 보냄 — 이어 쓸 관 자료를 버리고(도면에서 다시 읽음) · 절점 기호 전체 훑기
            (string Data, string Inp, int Dots, bool DotsOk) Whole()
            {
                EpaDockLink.DropKept();
                EpaNodeDots.NeedFull();
                EpaDockLink.Prepare(doc, out _, live: true);
                return Snap();
            }
            string Diff((string Data, string Inp, int Dots, bool DotsOk) a, (string Data, string Inp, int Dots, bool DotsOk) b)
                => $"관 자료 같음 {a.Data == b.Data} · INP 같음 {a.Inp == b.Inp} · 기호 {a.Dots}/{b.Dots} · 기호 자리 {a.DotsOk}/{b.DotsOk}";
            bool Same((string Data, string Inp, int Dots, bool DotsOk) a, (string Data, string Inp, int Dots, bool DotsOk) b)
                => a.Data == b.Data && a.Inp == b.Inp && a.Dots == b.Dots && a.DotsOk && b.DotsOk && a.Dots == EpaDockLink.Cur!.Nodes.Count;
            try
            {
                // 관망: A(80000 → 80200) · B(→ 80400) · 배수지 = A 시작 · 자동 분할 켬
                var aId = Pl(lay, (80000, 80000), (80200, 80000));
                var bId = Pl(lay, (80200, 80000), (80400, 80000));
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId, bId }, 200));
                p.Sources.Add(new RawSource { At = Q(80000, 80000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.Prepare(doc, out _, live: true);      // 연동 첫 보내기 — 절점 기호 통째로
                int n0 = Links();

                // ① 새 선 1개(관망 레이어 · B 끝 절점에서 위로) → 저절로 보내기 한 번 = 관 자료 이어 씀 · 저장 한 번 · 기호 새것만 · 통째로 다시 보낸 것과 같음
                var c1 = Pl(lay, (80400, 80000), (80400, 80100));
                int pend1 = EpaDockLink.PendingNew;
                long v0 = PipeStore.TextVer;
                cmd.EpaDockSync();
                long saves1 = PipeStore.TextVer - v0;
                string src1 = EpaDockLink.LastTakeSrc;
                bool quick1 = EpaNodeDots.LastQuick;
                var q1 = Snap();
                var f1 = Whole();
                Check("㊿-즉 ① 새 선 1개 — 관 자료 이어 씀(다시 안 읽음) · 저장 한 번(전: 두 번) · 절점 기호 새것만 · 관 +1 = 통째로 다시 보낸 결과와 같음",
                    pend1 == 1 && saves1 == 1 && src1 == "자료 이어 씀" && quick1 && InData(c1) && Links() == n0 + 1 && Same(q1, f1),
                    $"모은 새 선 {pend1} · 저장 {saves1}번 · «{src1}» · 새것만 {quick1} · 관 {n0} → {Links()} · {Diff(q1, f1)}");

                // ② 잇달아 5개(관망 레이어 4 + 다른 레이어(0)에 그려 끝이 닿은 선 1 — 앞 선이 아직 안 보내진 사이) → 한 번에 = 통째로와 같음 · 저장 한 번
                EpaDockLink.CmdForTest = "LINE";
                int n2 = Links();
                var d1 = Pl(lay, (80400, 80100), (80500, 80100));
                var d2 = Pl(lay, (80500, 80100), (80600, 80100));
                var d3 = Pl(lay, (80600, 80100), (80700, 80100));
                var d4 = Pl("0", (80700, 80100), (80700, 80200));
                var d5 = Pl(lay, (80700, 80200), (80800, 80200));
                int pend2 = EpaDockLink.PendingNew, maybe2 = EpaDockLink.MaybeCount;
                long v2 = PipeStore.TextVer;
                cmd.EpaDockSync();
                long saves2 = PipeStore.TextVer - v2;
                bool quick2 = EpaNodeDots.LastQuick;
                var q2 = Snap();
                var f2 = Whole();
                bool all5 = new[] { d1, d2, d3, d4, d5 }.All(InData);
                Check("㊿-즉 ② 잇달아 5개(관망 레이어 4 + 닿은 다른 레이어 1) — 한 번에 넣음 · 저장 한 번 · 기호 새것만 = 통째로 다시 보낸 결과와 같음",
                    pend2 == 4 && maybe2 == 1 && saves2 == 1 && quick2 && all5 && Links() == n2 + 5 && Same(q2, f2),
                    $"모은 새 선 {pend2} · 닿음 후보 {maybe2} · 저장 {saves2}번 · 새것만 {quick2} · 다 들어감 {all5} · 관 {n2} → {Links()} · {Diff(q2, f2)}");
                EpaDockLink.CmdForTest = null;

                // ③ 보낸 뒤 U — 새 선을 넣은 보내기를 되돌림(관 자료만 옛 글 · 선은 남음 · 화면 없는 시험은 UNDO 를 못 불러 시작 · 끝 사건과 글로 흉내)
                //   → 이어 쓸 자료 버림 · 다시 보냄 · 그 선을 한 번만 다시 넣음 · 기호 통째로 = 통째로 다시 보낸 것과 같음
                var e1 = Pl(lay, (80800, 80200), (80900, 80200));
                string dataE = PipeStore.GetText(db, HydroOps.Key);
                cmd.EpaDockSync();
                bool inE = InData(e1);
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, dataE);
                EpaDockLink.AfterUndo(doc, "U");
                bool dirtyE = EpaDockLink.Dirty;
                cmd.EpaDockSync();
                string srcE = EpaDockLink.LastTakeSrc;
                bool fullE = !EpaNodeDots.LastQuick;
                var q3 = Snap();
                var f3 = Whole();
                Check("㊿-즉 ③ 보낸 뒤 U — 다시 보냄 · 관 자료를 다시 읽음(이어 쓰지 않음) · 그 선은 한 번만 다시 넣음 · 기호 통째로 = 통째로 다시 보낸 결과와 같음",
                    inE && dirtyE && srcE == "자료 읽음" && fullE && InData(e1) && Same(q3, f3),
                    $"처음 넣음 {inE} · U 뒤 다시 보냄 {dirtyE} · «{srcE}» · 통째로 {fullE} · 한 번만 {InData(e1)} · {Diff(q3, f3)}");

                // ④ 보내기 전 U — 그린 선을 손을 떼기 전에 되돌림(선이 빠짐 — 지움으로 흉내) → 관 자료 · 관망 그대로 = 통째로와 같음
                int n4 = Links();
                var g1 = Pl(lay, (80900, 80200), (81000, 80200));
                bool pend4 = EpaDockLink.PendingNew == 1;
                EpaDockLink.BeforeUndo(doc, "U");
                using (var tr = db.TransactionManager.StartTransaction()) { tr.GetObject(g1, OpenMode.ForWrite).Erase(); tr.Commit(); }
                EpaDockLink.AfterUndo(doc, "U");
                cmd.EpaDockSync();
                bool gone4 = !HydroOps.Load(db, saveSynced: false).Pipes.Any(q => q.Source == "DWG:" + g1.Handle) && Links() == n4;
                var q4 = Snap();
                var f4 = Whole();
                Check("㊿-즉 ④ 보내기 전 U(그린 선이 빠짐) — 관 자료 · 보낸 관망 그대로 · 기호 그대로 = 통째로 다시 보낸 결과와 같음",
                    pend4 && gone4 && Same(q4, f4), $"모았음 {pend4} · 안 들어감 · 관 {n4} → {Links()} {gone4} · {Diff(q4, f4)}");

                // ⑤ 저장 실패 — 새 선을 모은 새 선으로 되돌림 · 저절로 보내기 막음 · 보낸 관망 그대로 → 다음 보내기에서 한 번만 = 통째로와 같음
                int n5 = Links();
                var h1 = Pl(lay, (80900, 80200), (80900, 80300));
                string tok5 = EpaDockLink.Cur!.Token;
                HydroOps.SaveFailForTest = "시험 — 저장 실패";
                try { cmd.EpaDockSync(); }
                finally { HydroOps.SaveFailForTest = null; }
                bool back5 = EpaDockLink.PendingNew == 1 && EpaDockLink.SyncHeld && !InData(h1) && Links() == n5 && EpaDockLink.Cur!.Token == tok5;
                cmd.EpaDockSync();
                bool once5 = InData(h1) && Links() == n5 + 1 && EpaDockLink.PendingNew == 0;
                var q5 = Snap();
                var f5 = Whole();
                Check("㊿-즉 ⑤ 저장 실패 — 새 선을 되돌려 모음 · 저절로 보내기 막음 · 보낸 관망 그대로 → 다음 보내기에서 한 번만 = 통째로 다시 보낸 결과와 같음",
                    back5 && once5 && Same(q5, f5), $"되돌림 · 막음 · 그대로 {back5} · 다음에 한 번만 {once5} · {Diff(q5, f5)}");
            }
            finally
            {
                HydroOps.SaveFailForTest = null;
                EpaDockLink.CmdForTest = null;
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaNodeDots.Hide(db); } catch (System.Exception ex) { PipeLog.Line("[자가 시험] ㊿-즉 걷기 — " + ex.Message); }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    foreach (var id in junk) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase();
                    tr.Commit();
                }
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });
    }
}
