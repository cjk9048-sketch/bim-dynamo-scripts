using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;
using P2 = DH.Pipe.Core.Geom.P2;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[JACK 1211 «최우선은 버벅임 해결 — 즉각적이지 못하면 방식 자체를 바꿔서라도» · 계획_연동_즉각반영 v2]
//   EPANET 에 «바뀐 것만»(CAPS ADD · Core EpaDockDelta · epanet-gui DhEdit.pas). 화면 없는 시험엔 EPANET 이 없어 «EPANET» 을 INP 글로 흉내 낸다
//   (받은 묶음 = 그 글에 명령을 얹음 · 바탕 표식이 다르면 하나도 안 넣고 ADDFAIL · RELOAD = 캐드가 쓴 INP 그대로 · EXPORT = 그 글).
//   ① 새 선 → 임시 이름 묶음 바로 → 온전한 보내기 = 차이만 → EPANET = 캐드 INP ② 관 가운데에서 나누는 새 선도 ③ EPANET 에서 절점을 옮김 → 받기 = 관 자료 이어 씀 ·
//   다시 보내기 = 차이만(통째로 다시 읽기 없음) ④ 임시 묶음이 얹힌 채 EPANET 이 쓴 EXPORT(사람이 관경 고침) → 임시 관을 도면에 또 그리지 않음 · 고침은 받음 ·
//   EPANET = 캐드 INP ⑤ 묶음 거절(ADDFAIL) → 하나도 안 바뀜 · 다음은 통째로(RELOAD) ⑥ 바뀐 것 없음 → 안 보냄.
public sealed partial class SelfTest
{
    private void DockDelta(Document doc, Database db)
    {
        static P2 Q(double x, double y) => new(x, y);
        var cmd = new Commands.PipeCommands();
        var enc = HydroRunner.InpEncoding();

        Step("㊿-즉2 바뀐 것만 보내기 — 새 선 어림(임시 이름) · 온전한 보내기 = 차이만 · 받기 뒤 다시 보내기 = 차이만 · 임시 묶음 걷어 내기 · 거절 → 통째로", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_바뀐것만";
            var junk = new List<ObjectId>();
            ObjectId Pl(string layer, params (double X, double Y)[] v) { var id = MakePl(db, layer, v); junk.Add(id); return id; }
            bool InData(ObjectId id) => HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "DWG:" + id.Handle) == 1;
            int OnLayer()
            {
                using var tr = db.TransactionManager.StartOpenCloseTransaction();
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                int n = 0;
                foreach (ObjectId oid in ms) if (tr.GetObject(oid, OpenMode.ForRead) is Curve c && c.Layer == lay) n++;
                return n;
            }

            // «EPANET» — 지금 가진 INP 글 · 받은 답(ADDOK · ADDFAIL — 실사용처럼 보낸 뒤에 넣음)
            string epa = "";
            var replies = new List<string>();
            bool failNext = false;
            int batches = 0;
            bool Hook(string text)
            {
                var ls = text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                var mark = EpaDockDelta.Parse(ls[^1]);
                string cur = EpaDockInp.TokenOf(epa);
                if (failNext || mark.Verb != "MARK" || mark.Base.Length > 0 && mark.Base != cur)
                {
                    failNext = false;
                    replies.Add($"ADDFAIL {mark.Id} {ls.Count} {(mark.Base != cur ? "표식 다름" : "시험 — 거절")}");
                    return true;
                }
                // ★[검토 1211 M2] EPANET(DhEdit.pas)과 같은 규칙으로 거절 · 모두 아니면 하나도 안
                if (EpaDockDelta.Check(EpaDockInp.Read(epa), ls.Take(ls.Count - 1).ToList()) is string why) { replies.Add($"ADDFAIL {mark.Id} 0 {why}"); return true; }
                epa = ApplyText(epa, ls);
                batches++;
                replies.Add($"ADDOK {ls.Count} 0 {mark.Id}");
                return true;
            }
            void Flush()
            {
                foreach (string r in replies.ToList())
                {
                    if (r.StartsWith("ADDOK ", StringComparison.Ordinal)) EpaDockLink.AddOk(r[6..]);
                    else EpaDockLink.AddFail(r[8..]);
                }
                replies.Clear();
            }
            // EpaDock.Reload 흉내(화면 없는 시험은 그 안에서 바로 돌아감) — 묶음 · 같음 · 통째로
            string Push()
            {
                string path = EpaDockLink.Cur!.Inp;
                var d = EpaDockLink.TakeDelta(path, out bool same);
                if (d != null) { Hook(d.Text); EpaDockLink.DeltaSent(d); Flush(); return "묶음"; }
                if (same) return "같음";
                epa = File.ReadAllText(path, enc);
                return "통째로";
            }
            var cadNow = () => EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            bool EpaSame() => EpaDockInp.Same(EpaDockInp.Read(epa), cadNow(), 0.0005) && EpaDockInp.TokenOf(epa) == EpaDockLink.Cur!.Token;
            bool NoTmp() => !EpaDockInp.Read(epa).NodeIds.Concat(EpaDockInp.Read(epa).LinkIds).Any(i => i.StartsWith(EpaDockDelta.TmpHead, StringComparison.Ordinal));
            string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Id ?? "";
            try
            {
                // 관망: A(90000 → 90200) · B(→ 90400) · 배수지 = A 시작 · 자동 분할 켬
                var aId = Pl(lay, (90000, 90000), (90200, 90000));
                var bId = Pl(lay, (90200, 90000), (90400, 90000));
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId, bId }, 200));
                p.Sources.Add(new RawSource { At = Q(90000, 90000), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.CapAddForTest = true;
                EpaDockLink.SendForTest = Hook;
                EpaDockLink.Prepare(doc, out _, live: true);      // 연동 첫 보내기 — 통째로(연동 켬 뒤)
                string first = Push();
                Check("㊿-즉2 ⓪ 연동을 켠 뒤 첫 보내기는 통째로 · EPANET = 캐드 INP", first == "통째로" && EpaSame(), $"{first} · 같음 {EpaSame()}");

                // ① 새 선(B 끝 절점에서 위로) → 임시 이름 묶음 바로 → 온전한 보내기 = 차이만(임시 것 지우고 진짜 이름) → EPANET = 캐드 INP
                var c1 = Pl(lay, (90400, 90000), (90400, 90100));
                int sk1 = EpaDockLink.SketchForTest(doc);
                Flush();
                var e1 = EpaDockInp.Read(epa);
                string endB = NodeAt(90400, 90000);
                bool tmp1 = sk1 == 1 && EpaDockLink.LastSketch.Contains("ADDJUNC ~N", StringComparison.Ordinal) && !EpaDockLink.LastSketch.Contains("SETPIPE", StringComparison.Ordinal)
                    && e1.Pipes.Values.Any(q => q.Id.StartsWith('~') && (q.N1 == endB || q.N2 == endB));
                int sk1b = EpaDockLink.SketchForTest(doc);      // 이미 보낸 새 선은 다시 안 보냄
                cmd.EpaDockSync();
                string how1 = Push();
                Check("㊿-즉2 ① 새 선 → 임시 이름 묶음 바로(EPANET 에 보임) · 다시 안 보냄 → 온전한 보내기 = 차이만 · 임시 것 없음 · EPANET = 캐드 INP",
                    tmp1 && sk1b == 0 && how1 == "묶음" && InData(c1) && NoTmp() && EpaSame() && EpaDockLink.LastDelta.Contains("DELNODE ~", StringComparison.Ordinal),
                    $"어림 {sk1} · 다시 {sk1b} · 임시 관이 B 끝에 {tmp1} · 보냄 «{how1}» · 관 자료 {InData(c1)} · 임시 없음 {NoTmp()} · 같음 {EpaSame()} · 묶음: {EpaDockLink.LastDelta.Replace("\n", " | ")}");

                // ② 관 가운데(A 의 90100)에서 아래로 — 어림이 A 를 나눔(SETPIPE) → 온전한 보내기(캐드 선도 자름) = 차이만 → EPANET = 캐드 INP
                var c2 = Pl(lay, (90100, 90000), (90100, 89900));
                int sk2 = EpaDockLink.SketchForTest(doc);
                Flush();
                bool split2 = sk2 == 1 && EpaDockLink.LastSketch.Contains("SETPIPE", StringComparison.Ordinal);
                cmd.EpaDockSync();
                string how2 = Push();
                Check("㊿-즉2 ② 관 가운데에서 그린 새 선 — 어림이 관을 나눔 → 온전한 보내기 = 차이만 · EPANET = 캐드 INP",
                    split2 && how2 == "묶음" && InData(c2) && NoTmp() && EpaSame(), $"나눔 {split2} · «{how2}» · 같음 {EpaSame()} · 어림: {EpaDockLink.LastSketch.Replace("\n", " | ")}");

                // ③ EPANET 에서 절점을 옮김(c1 끝) → EXPORT → 받기 = 관 자료 이어 씀 · 다시 보내기 = 차이만(통째로 다시 읽기 없음) · 캐드도 그 자리
                string top = NodeAt(90400, 90100);
                epa = ApplyText(epa, new[] { $"MOVENODE {top} 90420 90130" });
                string exp3 = Path.Combine(Path.GetTempPath(), "dh_selftest_delta_exp3.inp");
                File.WriteAllText(exp3, Exported(epa), enc);      // EPANET 처럼 좌표 3자리
                EpaDockLink.PutPull(exp3);
                cmd.EpaDockPull();
                string pullSrc3 = EpaDockLink.LastPullSrc, prepSrc3 = EpaDockLink.LastPrepSrc;
                string how3 = Push();
                var at3 = EpaDockLink.Cur!.Nodes.FirstOrDefault(n => n.Id == top);
                bool moved3 = at3 != null && Math.Abs(at3.X - 90420) < 1e-6 && Math.Abs(at3.Y - 90130) < 1e-6;
                Check("㊿-즉2 ③ EPANET 에서 절점 옮김 → 받기 = 관 자료 이어 씀 · 다시 보내기 = 이어 씀 · 차이만(또는 같음 — 통째로 아님) · 캐드 절점도 그 자리 · EPANET = 캐드 INP",
                    top.Length > 0 && pullSrc3 == "이어 씀" && prepSrc3 == "이어 씀" && how3 is "묶음" or "같음" && moved3 && EpaSame(),
                    $"절점 {top} · 받기 «{pullSrc3}» · 보내기 «{prepSrc3}» · «{how3}» · 옮김 {moved3} · 같음 {EpaSame()}");

                // ④ 새 선 어림이 얹힌 채(임시 이름) EPANET 에서 사람이 B 관경을 고침 → EXPORT(임시 표식) → 받기가 임시 관을 «EPANET 에서 더함»으로 그리지 않음 ·
                //   관경은 받음 · 다시 보내기 = 차이만 → 임시 것 없음 · EPANET = 캐드 INP
                var c3 = Pl(lay, (90200, 90000), (90250, 90100));
                int sk3 = EpaDockLink.SketchForTest(doc);
                Flush();
                string provTok = EpaDockInp.TokenOf(epa);
                bool prov4 = sk3 == 1 && EpaDockLink.IsProv(provTok);
                var e4 = EpaDockInp.Read(epa);
                string pipeB = e4.Pipes.Values.Where(q => !q.Id.StartsWith('~') && (q.N1 == endB || q.N2 == endB)
                    && e4.Coords.TryGetValue(q.N1, out var qa) && e4.Coords.TryGetValue(q.N2, out var qb) && Math.Abs(qa.Y - 90000) < 1e-6 && Math.Abs(qb.Y - 90000) < 1e-6).Select(q => q.Id).FirstOrDefault() ?? "";
                epa = SetDia(epa, pipeB, 250);
                int lines0 = OnLayer();
                string exp4 = Path.Combine(Path.GetTempPath(), "dh_selftest_delta_exp4.inp");
                File.WriteAllText(exp4, Exported(epa), enc);
                EpaDockLink.PutPull(exp4);
                cmd.EpaDockPull();
                int lines1 = OnLayer();
                string how4 = Push();
                var cad4 = cadNow();
                bool dia4 = pipeB.Length > 0 && cad4.Pipes.TryGetValue(pipeB, out var pb) && Math.Abs(pb.Dia - 250) < 1e-6;
                Check("㊿-즉2 ④ 임시 묶음이 얹힌 EXPORT(사람이 관경 고침) — 임시 관을 도면에 또 그리지 않음 · 관경 받음 · 새 선 한 번만 · 다시 보내기 = 차이만 · 임시 것 없음 · EPANET = 캐드 INP",
                    prov4 && lines1 == lines0 && dia4 && InData(c3) && how4 == "묶음" && NoTmp() && EpaSame(),
                    $"임시 표식 {prov4} · 도면 선 {lines0} → {lines1} · 관경 {pipeB} {dia4} · 새 선 {InData(c3)} · «{how4}» · 임시 없음 {NoTmp()} · 같음 {EpaSame()}");

                // ⑤ 묶음 거절(ADDFAIL) — EPANET 은 하나도 안 바뀜 · 다음 보내기는 통째로 → EPANET = 캐드 INP · 그다음은 다시 차이만
                string epa5 = epa;
                var c4 = Pl(lay, (90250, 90100), (90300, 90150));
                failNext = true;
                int sk4 = EpaDockLink.SketchForTest(doc);
                Flush();
                bool kept5 = epa == epa5;
                int sk4b = EpaDockLink.SketchForTest(doc);      // 거절 뒤에는 어림 안 함(온전한 보내기 = 통째로)
                cmd.EpaDockSync();
                string how5 = Push();
                bool same5 = EpaSame() && InData(c4);
                var c5 = Pl(lay, (90300, 90150), (90350, 90150));
                cmd.EpaDockSync();
                string how5b = Push();
                Check("㊿-즉2 ⑤ 묶음 거절 — EPANET 그대로 · 거절 뒤 어림 안 함 · 다음 보내기 통째로 · EPANET = 캐드 INP · 그다음은 다시 차이만",
                    sk4 == 1 && kept5 && sk4b == 0 && how5 == "통째로" && same5 && how5b == "묶음" && InData(c5) && EpaSame(),
                    $"어림 {sk4} · 그대로 {kept5} · 거절 뒤 어림 {sk4b} · «{how5}» · 같음 {same5} · 그다음 «{how5b}» · 같음 {EpaSame()}");

                // ⑥ 바뀐 것 없이 보냄 → 견줘 같음 → 안 보냄(표식 그대로)
                string tok6 = EpaDockLink.Cur!.Token;
                int b6 = batches;
                cmd.EpaDockSync();
                string how6 = Push();
                Check("㊿-즉2 ⑥ 바뀐 것 없음 → 같음 · 안 보냄 · 표식 그대로", how6 == "같음" && batches == b6 && EpaDockLink.Cur!.Token == tok6 && EpaSame(), $"«{how6}» · 묶음 {b6} → {batches} · 표식 {tok6} → {EpaDockLink.Cur!.Token}");

                // ⑦ [검토 1211 ③] 어림이 얹힌 사이 EPANET 에서 임시 객체를 고침 — 임시 절점 이름을 J900 으로 · 거기에 새 관 P901(→ J901) · 임시 관 관경 + 진짜 관 B 관경 고침
                //   → 진짜 관 고침만 받음 · 임시 이름 · J900 · P901 이 캐드(짝 표 · 이름 책 · 도면 선)에 안 들어감 · 알림 «안 받음» · 다시 보내기 = 차이만 · EPANET = 캐드 INP
                var c6 = Pl(lay, (90350, 90150), (90400, 90200));
                int sk6 = EpaDockLink.SketchForTest(doc);
                Flush();
                var e7 = EpaDockInp.Read(epa);
                string tN = e7.Coords.Where(kv => EpaDockDelta.IsTmp(kv.Key) && Math.Abs(kv.Value.X - 90400) < 1e-6 && Math.Abs(kv.Value.Y - 90200) < 1e-6).Select(kv => kv.Key).FirstOrDefault() ?? "";
                string tP = e7.Pipes.Values.Where(q => EpaDockDelta.IsTmp(q.Id) && (q.N1 == tN || q.N2 == tN)).Select(q => q.Id).FirstOrDefault() ?? "";
                epa = Rename(epa, tN, "J900");
                epa = ApplyText(epa, new[] { "ADDJUNC J901 90450 90250 0 0", "ADDPIPE P901 J900 J901 70 100 110 - 0 Open" });
                epa = SetDia(epa, tP, 150);
                epa = SetDia(epa, pipeB, 260);
                int lines7a = OnLayer();
                string exp7 = Path.Combine(Path.GetTempPath(), "dh_selftest_delta_exp7.inp");
                File.WriteAllText(exp7, Exported(epa), enc);
                EpaDockLink.PutPull(exp7);
                string note7 = EpaDockLink.Pull(doc, out bool rs7);
                EpaDockLink.TakeNewLines(doc);
                EpaDockLink.Prepare(doc, out _, live: true);
                int lines7b = OnLayer();
                string how7 = Push();
                var data7 = HydroOps.Load(db, saveSynced: false);
                bool clean7 = !data7.Names.Map.Values.Any(v => EpaDockDelta.IsTmp(v) || v is "J900" or "P901")
                    && !EpaDockLink.Cur!.Links.Any(l => EpaDockDelta.IsTmp(l.Id) || l.Id == "P901") && !EpaDockLink.Cur!.Nodes.Any(n => EpaDockDelta.IsTmp(n.Id) || n.Id == "J900");
                bool dia7 = cadNow().Pipes.TryGetValue(pipeB, out var pb7) && Math.Abs(pb7.Dia - 260) < 1e-6;
                Check("㊿-즉2 ⑦ EPANET 에서 임시 객체 고침(이름 바꿈 · 이은 새 관 · 관경) — 진짜 관 고침만 받음 · 임시 이름 · 그 고침이 캐드에 안 들어감 · 알림 · 차이만 · EPANET = 캐드 INP",
                    sk6 == 1 && tN.Length > 0 && tP.Length > 0 && rs7 && note7.Contains("안 받음", StringComparison.Ordinal) && clean7 && dia7 && lines7b == lines7a && InData(c6) && how7 == "묶음" && NoTmp() && EpaSame(),
                    $"임시 {tN} · {tP} · 다시 보냄 {rs7} · 깨끗 {clean7} · 관경 {dia7} · 도면 선 {lines7a} → {lines7b} · «{how7}» · 같음 {EpaSame()} · 알림: {note7}");

                // ⑧ [검토 1211 ③] 어림이 얹힌 사이 EPANET 에서 임시 관 위에 밸브(ADDON VALVE … ~P) — 먼저 온전히 보내 진짜 관으로 · 찍은 자리의 그 관에 밸브 · 임시 이름 없음
                var c7 = Pl(lay, (90400, 90200), (90500, 90200));
                int sk7 = EpaDockLink.SketchForTest(doc);
                Flush();
                string tP8 = EpaDockInp.Read(epa).Pipes.Values.Where(q => EpaDockDelta.IsTmp(q.Id)).Select(q => q.Id).FirstOrDefault() ?? "";
                int valves0 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Kind == "Valve");
                EpaDockLink.PutAddOn($"VALVE 90450 90200 1 {tP8}");
                cmd.EpaDockAddOn();
                var data8 = HydroOps.Load(db, saveSynced: false);
                bool valve8 = data8.Pipes.Count(q => q.Kind == "Valve") == valves0 + 1
                    && data8.Pipes.Any(q => q.Kind == "Valve" && q.Pts.Any(pt => Math.Abs(pt.X - 90450) < 2 && Math.Abs(pt.Y - 90200) < 1e-6));
                bool clean8 = !EpaDockLink.Cur!.Links.Any(l => EpaDockDelta.IsTmp(l.Id)) && !EpaDockLink.Cur!.Nodes.Any(n => EpaDockDelta.IsTmp(n.Id)) && data8.Pipes.Any(q => q.Source == "DWG:" + c7.Handle);
                Check("㊿-즉2 ⑧ 임시 관 위 밸브 — 먼저 온전히 보내 진짜 관으로 · 찍은 자리에 밸브 하나 · 임시 이름 없음",
                    sk7 == 1 && tP8.Length > 0 && valve8 && clean8, $"어림 {sk7} · 임시 관 {tP8} · 밸브 {valves0} → {data8.Pipes.Count(q => q.Kind == "Valve")} · 자리 {valve8} · 깨끗 {clean8}");
                EpaDockLink.TakeDelta(EpaDockLink.Cur!.Inp, out _);      // 이 명령은 두 번 보냄(화면 없는 시험은 앞 묶음을 «EPANET» 에 못 넣음) → 통째로 맞춰 둠
                epa = File.ReadAllText(EpaDockLink.Cur!.Inp, enc);
            }
            finally
            {
                EpaDockLink.SendForTest = null;
                EpaDockLink.CapAddForTest = false;
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaNodeDots.Hide(db); } catch (System.Exception ex) { PipeLog.Line("[자가 시험] ㊿-즉2 걷기 — " + ex.Message); }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    foreach (var id in junk) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase();
                    tr.Commit();
                }
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });
        DockDelta3(doc, db);
        DockDelta4(doc, db);
    }

    /// <summary>
    /// ★[JACK 1211 «그리는 것과 EPANET 반영은 즉각 돼 · 그런데 (캐드의) 관로가 끊어지는 게 늦어»] 어림 순간 모형 그림 선(SHP 관)도 캐드에서 바로 나눔 ·
    /// 온전한 보내기가 진짜 이름으로 바꿈 · 사람의 도면 선을 나누는 어림이면 «도면 선 나눔» 표시(손 뗀 사이 1초 · 2.5초 — 화면이 있어야 재므로 표시만 봄).
    /// </summary>
    private void DockDelta4(Document doc, Database db)
    {
        var cmd = new Commands.PipeCommands();
        var enc = HydroRunner.InpEncoding();
        Step("㊿-즉4 어림 순간 모형 관 선(SHP)도 나눔 · 온전한 보내기가 진짜 이름으로 · 도면 선 나눔이면 손 뗀 사이 짧게", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_바뀐것만4";
            var junk = new List<ObjectId>();
            ObjectId Pl(params (double X, double Y)[] v) { var id = MakePl(db, lay, v); junk.Add(id); return id; }
            var fe = new FakeEpa(enc);
            // 모형 그림 선(«DHP-관망-관») — (이름표 · 왼쪽 X · 오른쪽 X)
            List<(string Tag, double X0, double X1)> Model()
            {
                var res = new List<(string, double, double)>();
                using var tr = db.TransactionManager.StartOpenCloseTransaction();
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId oid in ms)
                {
                    if (tr.GetObject(oid, OpenMode.ForRead) is not Autodesk.AutoCAD.DatabaseServices.Polyline pl || pl.Layer != "DHP-관망-관") continue;
                    var a = pl.GetPoint2dAt(0); var b = pl.GetPoint2dAt(pl.NumberOfVertices - 1);
                    if (Math.Min(a.Y, b.Y) < 92900 || Math.Max(a.Y, b.Y) > 93100 || Math.Min(a.X, b.X) < 92900) continue;      // 이 시험의 자리만
                    string tag = "";
                    using (var xd = pl.GetXDataForApplication(CivilUtil.TagApp))
                        if (xd != null)
                            foreach (TypedValue tv in xd)
                                if (tv.Value is string t && t.StartsWith("L:", StringComparison.Ordinal)) tag = t[2..];
                    res.Add((tag, Math.Min(a.X, b.X), Math.Max(a.X, b.X)));
                }
                return res;
            }
            static bool Piece(List<(string Tag, double X0, double X1)> m, double x0, double x1) => m.Any(q => Math.Abs(q.X0 - x0) < 1e-6 && Math.Abs(q.X1 - x1) < 1e-6);
            try
            {
                // 관망: SHP 관(93000 → 93200 · 도면 선 없음 — 모형 그림 선만) + 도면 선 B(93200 → 93400) · 배수지 = 93000 · 자동 분할 켬
                var shpL = Pl((93000, 93000), (93200, 93000));
                var bId = Pl((93200, 93000), (93400, 93000));
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                var made = HydroOps.FromEntities(db, new[] { shpL, bId }, 200);
                var shp = made.First(q => q.Source == "DWG:" + shpL.Handle);
                shp.Source = "SHP:91"; shp.Layer = "SAA004시험";
                p.Pipes.AddRange(made);
                p.Sources.Add(new RawSource { At = new P2(93000, 93000), Head = 60 });
                using (var tr = db.TransactionManager.StartTransaction()) { tr.GetObject(shpL, OpenMode.ForWrite).Erase(); tr.Commit(); }
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                HydroOps.Draw(doc, HydroOps.Load(db, saveSynced: false).ToRaw(), null, null, null, null, 1000);      // 모형 그림(작성기처럼 — SHP 관 한 줄 = 선 하나)
                EpaDockLink.SetLinked(true);
                EpaDockLink.CapAddForTest = true;
                EpaDockLink.SendForTest = fe.Hook;
                EpaDockLink.Prepare(doc, out _, live: true);
                fe.Push();
                var m0 = Model();

                // ① SHP 관 가운데(93080)에서 아래로 그림 → 어림 순간(온전한 보내기 전) 모형 선이 93080 에서 둘 · 뒤 토막 = 임시 이름 · «도면 선 나눔» 아님
                var c1 = Pl((93080, 93000), (93080, 92950));
                int s1 = EpaDockLink.SketchForTest(doc);
                fe.Flush();
                var m1 = Model();
                bool now1 = s1 == 1 && m0.Count == 1 && m1.Count == 2 && Piece(m1, 93000, 93080) && Piece(m1, 93080, 93200) && m1.Count(q => EpaDockDelta.IsTmp(q.Tag)) == 1
                    && !EpaDockLink.SketchSplitDwg;
                cmd.EpaDockSync();
                string h1 = fe.Push();
                var m2 = Model();
                bool real1 = m2.Count == 2 && Piece(m2, 93000, 93080) && Piece(m2, 93080, 93200) && !m2.Any(q => EpaDockDelta.IsTmp(q.Tag) || q.Tag.Length == 0) && fe.SameAsCad();
                Check("㊿-즉4 ① SHP 관 가운데에서 그린 선 — 어림 순간 캐드의 모형 관 선도 둘로(뒤 토막 = 임시 이름) · 온전한 보내기 뒤 진짜 이름 · EPANET = 캐드 INP",
                    now1 && real1 && h1 == "묶음", $"선 {m0.Count} → 어림 {m1.Count}({string.Join(",", m1.Select(q => q.Tag))}) → 보낸 뒤 {m2.Count}({string.Join(",", m2.Select(q => q.Tag))}) · «{h1}» · 같음 {fe.SameAsCad()}");

                // ② 도면 선 B 가운데(93300)에서 위로 → 어림이 도면 선의 관을 나눔 → «도면 선 나눔»(손 뗀 사이 짧게) · 모형 선은 그대로 · 온전한 보내기 뒤 표시 풂
                var c2 = Pl((93300, 93000), (93300, 93050));
                int s2 = EpaDockLink.SketchForTest(doc);
                fe.Flush();
                bool dwg2 = s2 == 1 && EpaDockLink.SketchSplitDwg && Model().Count == m2.Count;
                cmd.EpaDockSync();
                string h2 = fe.Push();
                bool done2 = !EpaDockLink.SketchSplitDwg && InLayer(db, lay) >= 4 && fe.SameAsCad();
                Check("㊿-즉4 ② 도면 선의 관을 나누는 어림 — «도면 선 나눔» 표시(손 뗀 사이 1초 · 2.5초) · 모형 선 그대로 · 온전한 보내기가 자른 뒤 표시 풂 · EPANET = 캐드 INP",
                    dwg2 && h2 == "묶음" && done2, $"어림 {s2} · 표시 {dwg2} · «{h2}» · 풂 {done2} · 도면 선 {InLayer(db, lay)}");
            }
            finally
            {
                EpaDockLink.SendForTest = null;
                EpaDockLink.CapAddForTest = false;
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaNodeDots.Hide(db); } catch (System.Exception ex) { PipeLog.Line("[자가 시험] ㊿-즉4 걷기 — " + ex.Message); }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    foreach (var id in junk) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase();
                    tr.Commit();
                }
                HydroOps.ModelLinksForget();
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });
    }

    /// <summary>시험용 — 그 레이어의 곡선 수(모형 공간).</summary>
    private static int InLayer(Database db, string layer)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        int n = 0;
        foreach (ObjectId oid in ms) if (tr.GetObject(oid, OpenMode.ForRead) is Curve c && c.Layer == layer) n++;
        return n;
    }

    /// <summary>
    /// ★[검토 1211 M1 · H1 · M3 · M2] 소수 좌표 관망 · EPANET 처럼 EXPORT 좌표 3자리 반올림 · 수요 범주 둘 · 사람이 EPANET 에서 고친 조도(아직 안 받음) · 답(ADDOK · ADDFAIL)을 잃음.
    /// </summary>
    private void DockDelta3(Document doc, Database db)
    {
        var cmd = new Commands.PipeCommands();
        var enc = HydroRunner.InpEncoding();
        Step("㊿-즉3 바뀐 것만 — 받은 좌표 반올림(M1) · 수요 범주 여럿(H1) · 바뀐 칸만(M3) · 답 잃음(M2)", () =>
        {
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_바뀐것만3";
            var junk = new List<ObjectId>();
            ObjectId Pl(params (double X, double Y)[] v) { var id = MakePl(db, lay, v); junk.Add(id); return id; }
            var fe = new FakeEpa(enc);
            string Node(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-5 && Math.Abs(n.Y - y) < 1e-5)?.Id ?? "";
            // EPANET 이 지금 것을 EXPORT(좌표 3자리) → 받기 → 다시 보내기(DHEPADOCKPULL 과 같은 차례) → 보냄 흉내
            string PullNow(string name)
            {
                string path = Path.Combine(Path.GetTempPath(), "dh_selftest_delta3_" + name + ".inp");
                File.WriteAllText(path, Exported(fe.Text), enc);
                EpaDockLink.PutPull(path);
                fe.LastBatch = "";
                EpaDockLink.Pull(doc, out bool rs);
                if (!rs) return "안 보냄";
                EpaDockLink.TakeNewLines(doc);
                EpaDockLink.Prepare(doc, out _, live: true);
                return fe.Push();
            }
            try
            {
                // 관망(소수 좌표 — 캐드 INP 는 6자리 · EPANET EXPORT 는 3자리): A · B(가운데 꺾인 점) · C(A 끝에서 아래로)
                var aId = Pl((92000.123456, 92000.654321), (92200.987654, 92000.111111));
                var bId = Pl((92200.987654, 92000.111111), (92300.333333, 92070.777777), (92400.555555, 92050.444444));
                var cId = Pl((92200.987654, 92000.111111), (92200.987654, 91900.222222));
                var p = new HydroProject { IncludeRoutes = false, AutoJoin = true };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { aId, bId, cId }, 200));
                p.Sources.Add(new RawSource { At = new P2(92000.123456, 92000.654321), Head = 60 });
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);
                EpaDockLink.Prepare(doc, out _);
                EpaDockLink.SetLinked(true);
                EpaDockLink.CapAddForTest = true;
                EpaDockLink.SendForTest = fe.Hook;
                EpaDockLink.Prepare(doc, out _, live: true);
                string h0 = fe.Push();

                // ① M1 — EPANET 에서 C 끝 절점을 옮김 → EXPORT(3자리) → 받기 → 다시 보내기: 나머지 절점 · 꺾인 점의 반올림을 «옮김»으로 안 봄
                string cEnd = Node(92200.987654, 91900.222222);
                fe.Text = ApplyText(fe.Text, new[] { $"MOVENODE {cEnd} 92210.5 91890.25" });
                string h1 = PullNow("m1");
                var b1 = fe.LastBatch.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
                int moves = b1.Count(l => l.StartsWith("MOVENODE", StringComparison.Ordinal));
                bool vert1 = b1.Any(l => l.StartsWith("SETPIPE", StringComparison.Ordinal) && l.Split(' ')[5] != EpaDockDelta.Keep);
                Check("㊿-즉3 ① 받은 EXPORT 좌표 3자리 반올림 — 옮김으로 안 봄(MOVENODE 0 · 꺾인 점 SETPIPE 0 · 통째로 아님) · EPANET = 캐드 INP",
                    h0 == "통째로" && cEnd.Length > 0 && h1 is "묶음" or "같음" && moves == 0 && !vert1 && b1.Count <= 4 && fe.SameAsCad(),
                    $"«{h0}» → «{h1}» · MOVENODE {moves} · 꺾인 점 {vert1} · 묶음 {b1.Count}줄 · 같음 {fe.SameAsCad()} · {string.Join(" | ", b1)}");

                // ② H1 — EPANET 에서 A 끝 절점에 수요 범주 둘(사람) → 받기 → 다시 보내기: 그 절점에 수요를 보내지 않음(통째로 · 또는 수요 «*») · EPANET = 캐드 INP
                string aEnd = Node(92200.987654, 92000.111111);
                fe.Text = WithLines(fe.Text, "[DEMANDS]", new[] { $"{aEnd}\t1.5\t\t;집", $"{aEnd}\t2\t\t;가게" });
                string h2a = PullNow("h1");      // 값만 받음(수요 합) — 다시 안 보냄(EPANET 이 이미 가짐)
                cmd.EpaDockSync();      // 그다음 캐드 보내기 — 범주가 다름(EPANET 둘 · 캐드 한 줄) → 묶음으로 수요를 안 보내고 통째로
                fe.LastBatch = "";
                string h2 = fe.Push();
                bool demandSent = fe.LastBatch.Replace("\r", "").Split('\n').Any(l => l.StartsWith($"SETJUNC {aEnd} ", StringComparison.Ordinal) && l.Split(' ')[3] != EpaDockDelta.Keep);
                Check("㊿-즉3 ② 수요 범주 둘인 절점 — 수요를 묶음으로 안 보냄(범주가 «합 + 나머지»로 불어나지 않게 · 통째로) · EPANET = 캐드 INP",
                    aEnd.Length > 0 && h2 == "통째로" && !demandSent && fe.SameAsCad(), $"받기 «{h2a}» · 보내기 «{h2}» · 수요 보냄 {demandSent} · 같음 {fe.SameAsCad()} · {fe.LastBatch.Replace("\n", " | ")}");

                // ③ M3 — 사람이 EPANET 에서 B 조도를 90 으로(아직 안 받음) + 캐드는 B 관경만 250 → 묶음은 관경만(나머지 «*») · EPANET 의 조도는 사람 값 그대로
                string pipeB = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == bId.Handle.ToString())?.Id ?? "";
                fe.Text = SetCol(fe.Text, pipeB, 5, 90);
                var pd = HydroOps.Load(db, saveSynced: false);
                foreach (var q in pd.Pipes.Where(q => q.Source == "DWG:" + bId.Handle)) q.DiaMm = 250;
                HydroOps.Save(db, pd);
                cmd.EpaDockSync();
                string h3 = fe.Push();
                var e3 = EpaDockInp.Read(fe.Text);
                bool m3 = h3 == "묶음" && e3.Pipes.TryGetValue(pipeB, out var pb3) && Math.Abs(pb3.Dia - 250) < 1e-6 && Math.Abs(pb3.Rough - 90) < 1e-6
                    && fe.LastBatch.Contains($"SETPIPE {pipeB} * * * * 250 * * *", StringComparison.Ordinal);
                string batch3 = fe.LastBatch;
                string h3b = PullNow("m3");      // 사람 고침(조도)을 받음 — 값만이라 다시 안 보냄(EPANET 이 이미 가짐)
                cmd.EpaDockSync();      // 그다음 캐드 보내기 = EPANET 것과 같음(안 보냄)
                string h3c = fe.Push();
                bool rough3 = EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc)).Pipes.TryGetValue(pipeB, out var cb3) && Math.Abs(cb3.Rough - 90) < 1e-6;
                Check("㊿-즉3 ③ 바뀐 칸만 — 캐드 관경만 보냄(«*» 칸) · EPANET 의 사람 조도 그대로 · 받은 뒤 캐드도 조도 90 · 그다음 보내기 = 같음 · EPANET = 캐드 INP",
                    pipeB.Length > 0 && m3 && rough3 && h3c == "같음" && fe.SameAsCad(),
                    $"«{h3}» · {m3} · 받은 뒤 «{h3b}» → «{h3c}» 조도 {rough3} · 같음 {fe.SameAsCad()} · 묶음 {batch3.Replace("\n", " | ")}");

                // ④ M2 — 답을 잃음: (가) 어림의 ADDOK 을 잃어도 다음 보내기는 차이만 (나) 어림의 거절(ADDFAIL)을 잃음 → 다음 묶음이 바탕 다름으로 거절 → 그다음은 통째로
                var d1 = Pl((92210.5, 91890.25), (92260.5, 91890.25));
                fe.DropNext = true;
                int s4 = EpaDockLink.SketchForTest(doc);
                fe.Flush();
                cmd.EpaDockSync();
                string h4a = fe.Push();
                bool ok4a = s4 == 1 && h4a == "묶음" && fe.SameAsCad();
                var d2 = Pl((92260.5, 91890.25), (92310.5, 91890.25));
                fe.FailNext = true; fe.DropNext = true;
                int s4b = EpaDockLink.SketchForTest(doc);
                fe.Flush();
                cmd.EpaDockSync();
                string h4b = fe.Push();
                cmd.EpaDockSync();
                string h4c = fe.Push();
                bool in4 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "DWG:" + d2.Handle) == 1;
                Check("㊿-즉3 ④ 답 잃음 — ADDOK 잃음 → 다음 보내기 차이만 · ADDFAIL 잃음 → 다음 묶음 거절(바탕 다름) → 그다음 통째로 · EPANET = 캐드 INP",
                    ok4a && s4b == 1 && h4b == "거절" && h4c == "통째로" && in4 && fe.SameAsCad(),
                    $"(가) 어림 {s4} · «{h4a}» {ok4a} · (나) 어림 {s4b} · «{h4b}» → «{h4c}» · 새 선 {in4} · 같음 {fe.SameAsCad()}");

                // ⑤ L1 — EPANET 이 어림을 못 받음(바쁨) → 그 새 선은 «보냄» 표시를 안 함(온전한 보내기를 늦추지 않음) · 1초 안엔 다시 안 함 · 1초 뒤 다시 보냄
                var d3 = Pl((92310.5, 91890.25), (92360.5, 91890.25));
                fe.Refuse = true;
                int s5a = EpaDockLink.SketchForTest(doc);
                fe.Refuse = false;
                int s5b = EpaDockLink.SketchForTest(doc);
                System.Threading.Thread.Sleep(1100);
                int s5c = EpaDockLink.SketchForTest(doc);
                fe.Flush();
                cmd.EpaDockSync();
                string h5 = fe.Push();
                Check("㊿-즉3 ⑤ 어림을 못 보냄 → «보냄» 표시 안 함 · 1초 안엔 다시 안 함 · 1초 뒤 보냄 · 온전한 보내기 = 차이만 · EPANET = 캐드 INP",
                    s5a == 0 && s5b == 0 && s5c == 1 && h5 == "묶음" && fe.SameAsCad(), $"못 보냄 {s5a} · 1초 안 {s5b} · 뒤 {s5c} · «{h5}» · 같음 {fe.SameAsCad()}");
            }
            finally
            {
                EpaDockLink.SendForTest = null;
                EpaDockLink.CapAddForTest = false;
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaNodeDots.Hide(db); } catch (System.Exception ex) { PipeLog.Line("[자가 시험] ㊿-즉3 걷기 — " + ex.Message); }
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

    /// <summary>
    /// 시험용 «EPANET»(㊿-즉3) — 지금 가진 INP 글 · 받은 묶음은 EPANET(DhEdit.pas)과 같은 규칙으로 거절하거나 모두 얹음 · 답(ADDOK · ADDFAIL)은 실사용처럼 보낸 뒤에(Flush) ·
    /// FailNext = 다음 묶음을 거절 · DropNext = 다음 답을 잃음.
    /// </summary>
    private sealed class FakeEpa
    {
        public string Text = "";
        public string LastBatch = "";
        /// <summary>Refuse = 통로가 못 받음(EPANET 바쁨 — 보내기 거짓).</summary>
        public bool FailNext, DropNext, Refuse;
        private readonly List<string> _replies = new();
        private readonly System.Text.Encoding _enc;
        public FakeEpa(System.Text.Encoding enc) => _enc = enc;

        public bool Hook(string text)
        {
            if (Refuse) return false;
            var ls = text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
            var mark = EpaDockDelta.Parse(ls[^1]);
            string cur = EpaDockInp.TokenOf(Text);
            string? why = FailNext ? "시험 — 거절" : mark.Verb != "MARK" ? "MARK 없음" : mark.Base.Length > 0 && mark.Base != cur ? "표식 다름"
                : EpaDockDelta.Check(EpaDockInp.Read(Text), ls.Take(ls.Count - 1).ToList());
            bool drop = DropNext;
            FailNext = false; DropNext = false;
            string reply;
            if (why != null) reply = $"ADDFAIL {mark.Id} 0 {why}";
            else { Text = ApplyText(Text, ls); LastBatch = text; reply = $"ADDOK {ls.Count} 0 {mark.Id}"; }
            if (!drop) _replies.Add(reply);
            return true;
        }

        /// <summary>받아 둔 답을 캐드에 넣음 — 돌려줌 = 거절이 있었는가.</summary>
        public bool Flush()
        {
            bool failed = false;
            foreach (string r in _replies.ToList())
            {
                if (r.StartsWith("ADDOK ", StringComparison.Ordinal)) EpaDockLink.AddOk(r[6..]);
                else { failed = true; EpaDockLink.AddFail(r[8..]); }
            }
            _replies.Clear();
            return failed;
        }

        /// <summary>EpaDock.Reload 흉내 — «묶음» · «거절» · «같음» · «통째로».</summary>
        public string Push()
        {
            string path = EpaDockLink.Cur!.Inp;
            var d = EpaDockLink.TakeDelta(path, out bool same);
            if (d != null) { Hook(d.Text); EpaDockLink.DeltaSent(d); return Flush() ? "거절" : "묶음"; }
            if (same) return "같음";
            Text = File.ReadAllText(path, _enc);
            return "통째로";
        }

        public bool SameAsCad() => EpaDockInp.Same(EpaDockInp.Read(Text), EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, _enc)), 0.0005)
            && EpaDockInp.TokenOf(Text) == EpaDockLink.Cur!.Token;
    }

    /// <summary>시험용 — EPANET 의 EXPORT 처럼 [COORDINATES] · [VERTICES] 의 좌표를 3자리(지도 자릿수 처음 값)로 반올림한 글.</summary>
    private static string Exported(string inp)
    {
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        string sec = "";
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i].Trim();
            if (l.StartsWith('[')) { sec = l.ToUpperInvariant(); continue; }
            if (sec is not ("[COORDINATES]" or "[VERTICES]") || l.Length == 0 || l.StartsWith(';')) continue;
            var t = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length < 3) continue;
            string R(string v) => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture).ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            lines[i] = $"{t[0]}\t{R(t[1])}\t{R(t[2])}";
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>시험용 — INP 글의 묶음(head)에 줄을 더한다(없으면 [END] 앞에 묶음째).</summary>
    private static string WithLines(string inp, string head, IEnumerable<string> add)
    {
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        int s = lines.FindIndex(l => l.Trim().Equals(head, StringComparison.OrdinalIgnoreCase));
        if (s < 0)
        {
            int e = lines.FindIndex(l => l.Trim().Equals("[END]", StringComparison.OrdinalIgnoreCase));
            if (e < 0) e = lines.Count;
            lines.InsertRange(e, new[] { head }.Concat(add).Append(""));
        }
        else lines.InsertRange(s + 1, add);
        return string.Join("\r\n", lines);
    }

    /// <summary>시험용 — INP 글의 [PIPES] 에서 관 하나의 k번째 칸(4 = 관경 · 5 = 조도)만 바꾼다(EPANET 에서 사람이 고친 것).</summary>
    private static string SetCol(string inp, string id, int k, double v)
    {
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        bool inPipes = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i].Trim();
            if (l.StartsWith('[')) { inPipes = l.Equals("[PIPES]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inPipes) continue;
            var t = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (t.Count > k && t[0] == id) { t[k] = EpaDockDelta.Fmt(v); lines[i] = string.Join("\t", t); }
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// 시험용 «EPANET» — INP 글에 통로 명령을 얹는다(DhEdit.pas 와 같은 뜻 · [JUNCTIONS] · [PIPES] · [COORDINATES] · [VERTICES] 줄을 더하고 · 바꾸고 · 지움 · MARK = [TITLE] 의 표식 줄).
    /// </summary>
    private static string ApplyText(string inp, IEnumerable<string> cmds)
    {
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        static string[] Tok(string l) { int c = l.IndexOf(';'); if (c >= 0) l = l[..c]; return l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); }
        int Sec(string name) => lines.FindIndex(l => l.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
        int EndOf(int s) { int i = s + 1; while (i < lines.Count && !lines[i].TrimStart().StartsWith('[')) i++; return i; }
        void Ensure(string name)
        {
            if (Sec(name) >= 0) return;
            int e = Sec("[END]");
            if (e < 0) e = lines.Count;
            lines.Insert(e, ""); lines.Insert(e, name);
        }
        void Add(string sec, string line)
        {
            Ensure(sec);
            int s = Sec(sec), at = EndOf(s);
            while (at - 1 > s && lines[at - 1].Trim().Length == 0) at--;
            lines.Insert(at, line);
        }
        void Remove(string sec, string id)
        {
            int s = Sec(sec);
            if (s < 0) return;
            for (int i = EndOf(s) - 1; i > s; i--) { var t = Tok(lines[i]); if (t.Length > 0 && t[0] == id) lines.RemoveAt(i); }
        }
        int Find(string sec, string id)
        {
            int s = Sec(sec);
            if (s < 0) return -1;
            for (int i = s + 1; i < EndOf(s); i++) { var t = Tok(lines[i]); if (t.Length > 0 && t[0] == id) return i; }
            return -1;
        }
        string F(double v) => EpaDockDelta.Fmt(v);
        foreach (string raw in cmds)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var c = EpaDockDelta.Parse(raw);
            switch (c.Verb)
            {
                case "ADDJUNC":
                    Add("[JUNCTIONS]", $"{c.Id}\t{F(c.V[0])}\t{F(c.V[1])}" + (c.Pattern.Length > 0 ? "\t" + c.Pattern : ""));
                    Add("[COORDINATES]", $"{c.Id}\t{F(c.X)}\t{F(c.Y)}");
                    break;
                case "ADDPIPE":
                    Add("[PIPES]", $"{c.Id}\t{c.N1}\t{c.N2}\t{F(c.V[0])}\t{F(c.V[1])}\t{F(c.V[2])}\t{F(c.V[3])}\t{c.Status}");
                    foreach (var v in c.Verts!) Add("[VERTICES]", $"{c.Id}\t{F(v.X)}\t{F(v.Y)}");
                    break;
                case "SETPIPE":
                {
                    int i = Find("[PIPES]", c.Id);
                    var t = Tok(lines[i]).ToList();
                    while (t.Count < 8) t.Add(t.Count == 7 ? "Open" : "0");
                    // «*» 칸은 그대로(DhEdit.pas 와 같게)
                    if (c.N1.Length > 0) t[1] = c.N1;
                    if (c.N2.Length > 0) t[2] = c.N2;
                    if (!double.IsNaN(c.V[0])) t[3] = F(c.V[0]);
                    if (c.Values)
                    {
                        if (!double.IsNaN(c.V[1])) t[4] = F(c.V[1]);
                        if (!double.IsNaN(c.V[2])) t[5] = F(c.V[2]);
                        if (!double.IsNaN(c.V[3])) t[6] = F(c.V[3]);
                        if (c.Status.Length > 0) t[7] = c.Status;
                    }
                    lines[i] = string.Join("\t", t);
                    if (c.Verts != null)
                    {
                        Remove("[VERTICES]", c.Id);
                        foreach (var v in c.Verts) Add("[VERTICES]", $"{c.Id}\t{F(v.X)}\t{F(v.Y)}");
                    }
                    break;
                }
                case "SETJUNC":
                {
                    int i = Find("[JUNCTIONS]", c.Id);
                    var t = Tok(lines[i]).ToList();
                    while (t.Count < 3) t.Add("0");
                    if (!double.IsNaN(c.V[0])) t[1] = F(c.V[0]);
                    if (!double.IsNaN(c.V[1])) t[2] = F(c.V[1]);
                    lines[i] = string.Join("\t", t);
                    break;
                }
                case "MOVENODE":
                {
                    int i = Find("[COORDINATES]", c.Id);
                    lines[i] = $"{c.Id}\t{F(c.X)}\t{F(c.Y)}";
                    break;
                }
                case "DELLINK":
                    foreach (string s in new[] { "[PIPES]", "[PUMPS]", "[VALVES]", "[VERTICES]", "[STATUS]" }) Remove(s, c.Id);
                    break;
                case "DELNODE":
                    foreach (string s in new[] { "[JUNCTIONS]", "[RESERVOIRS]", "[TANKS]", "[COORDINATES]", "[DEMANDS]", "[QUALITY]", "[EMITTERS]", "[SOURCES]", "[MIXING]" }) Remove(s, c.Id);
                    break;
                case "MARK":
                {
                    int s = Sec("[TITLE]");
                    for (int i = s + 1; i < EndOf(s); i++)
                        if (lines[i].TrimStart().StartsWith(EpaDockInp.TokenHead, StringComparison.Ordinal)) { lines[i] = EpaDockInp.TokenHead + c.Id; break; }
                    break;
                }
            }
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>시험용 — INP 글에서 이름 하나를 바꾼다(EPANET 속성 창의 ID 고침 — 그 이름을 쓰는 모든 줄의 낱말).</summary>
    private static string Rename(string inp, string from, string to)
    {
        if (from.Length == 0) return inp;
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i];
            if (l.TrimStart().StartsWith('[') || l.TrimStart().StartsWith(';')) continue;
            var t = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (!t.Contains(from)) continue;
            lines[i] = string.Join("\t", t.Select(x => x == from ? to : x));
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>시험용 — INP 글에서 관 하나의 관경만 바꾼다(EPANET 에서 사람이 고친 것).</summary>
    private static string SetDia(string inp, string id, double dia)
    {
        var lines = inp.Replace("\r\n", "\n").Split('\n').ToList();
        bool inPipes = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i].Trim();
            if (l.StartsWith('[')) { inPipes = l.Equals("[PIPES]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inPipes) continue;
            var t = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (t.Count > 4 && t[0] == id) { t[4] = EpaDockDelta.Fmt(dia); lines[i] = string.Join("\t", t); }
        }
        return string.Join("\r\n", lines);
    }
}
