using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Hydro;
using P2 = DH.Pipe.Core.Geom.P2;

namespace DH.Pipe.Civil;

// SelfTest 의 한 부분: ★[JACK 1206 «EPANET과 캐드 연동사이에서 할수있는 기능들을 여기 도킹팝업창에 버튼으로»] 도킹 칸의 새 명령(DHEPADOCKRUN … DHEPADOCKSAVE)을
//   화면 없는 Civil 에서 되는 데까지 실제로 돌린다. 칸(WPF) 자체 · 작성기 창 · 위성지도 받기(지도 부품)는 화면에서만 — 단추 규칙은 엔진 시험(EpaDockPlanTests)이 지킨다.
public sealed partial class SelfTest
{
    private void DockTools(Document doc, Database db)
    {
        Step("㊻ EPANET 도킹 칸 단추(해석 · 결과 · 고치기 · 점검)", () =>
        {
            static P2 Q(double x, double y) => new(x, y);
            static Dictionary<string, string> A(params (string K, string V)[] kv) => kv.ToDictionary(t => t.K, t => t.V);
            var cmd = new Commands.PipeCommands();
            void Go(Action run, Dictionary<string, string>? args = null) { EpaDockTools.ClearLast(); PipeArgs.Set("", args ?? new()); run(); }
            string last() => EpaDockTools.Last;
            var enc = HydroRunner.InpEncoding();
            var before = HydroOps.Load(db, saveSynced: false);
            const string lay = "DHP시험_도킹칸";
            try
            {
                // 관망: 설계 평면선 A(20000 → 20100 · 200) · 불러온 관 B(→ 20200 · 150) · C(20200 위로 100 m · 100) · 배수지 · C 끝 계량기 20 L/s · 2시간(보고 3시각)
                ObjectId plA = MakePl(db, lay, (20000, 20000), (20100, 20000));
                string hA = plA.Handle.ToString();
                var p = new HydroProject { IncludeRoutes = false };
                p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plA }, 200));
                p.Pipes.Add(new RawPipe { Pts = new() { Q(20100, 20000), Q(20200, 20000) }, DiaMm = 150, Rough = 130 });
                p.Pipes.Add(new RawPipe { Pts = new() { Q(20200, 20000), Q(20200, 20100) }, DiaMm = 100, Rough = 130 });
                p.Sources.Add(new RawSource { At = Q(20000, 20000), Head = 60 });
                p.Meters.Add(new RawMeter { At = Q(20200, 20100), Demand = 20 });
                p.Hydro.Extra["T:Duration"] = "2:00"; p.Hydro.Extra["T:HydStep"] = "1:00"; p.Hydro.Extra["T:RptStep"] = "1:00";
                HydroOps.Save(db, p);
                EpaDockLink.SetLinked(false);

                // ① [해석 돌리기] — 화면 없음 = EPANET 프로그램 없이 같은 엔진으로 풀어 바로 반영
                Go(cmd.EpaDockRun);
                var cur = EpaDockLink.Cur;
                var run = EpaDockTools.Result(doc);
                int drawn = CivilUtil.GroupCount(db, EpaDockLink.Group);
                var (periods, _, step) = run != null ? EpaDockTools.Times(run.Out) : (0, 0, 0);
                Check("㊻ [해석 돌리기] DHEPADOCKRUN — EPANET 없이 같은 엔진(2.2)으로 보낸 관망을 풀어 바로 도면에(표식 맞음 · 보고 3시각)",
                    cur != null && run != null && run.Token == cur.Token && drawn >= 6 && periods == 3 && step == 3600 && last().Contains("해석"),
                    $"보낸 관 {cur?.Links.Count} · 결과 {(run != null ? Path.GetFileName(run.Out) : "없음")} · 그린 객체 {drawn} · 시각 {periods} · 간격 {step} · «{last()}»");

                // ② [기준 적용 · 넘는 곳 목록]
                Go(cmd.EpaDockCrit, A(("minp", "70"), ("maxp", "200"), ("maxv", "0.05")));
                var cr = HydroOps.Load(db, saveSynced: false).Criteria;
                var over = EpaDockTools.Over;
                bool low = over.Any(s => s.Text.StartsWith("절점", StringComparison.Ordinal) && s.Text.Contains("최소 70"));
                bool fast = over.Any(s => s.Text.StartsWith("관", StringComparison.Ordinal) && s.Text.Contains("유속"));
                Check("㊻ [기준 적용 · 넘는 곳 목록] DHEPADOCKCRIT — 기준 저장 · 다시 판정 · 압력 부족 · 유속 초과 목록(자리 · EPANET 이름 · 압력 부족 먼저)",
                    cr.MinPressure == 70 && cr.MaxPressure == 200 && Math.Abs(cr.MaxVelocity - 0.05) < 1e-9 && low && fast && EpaDockTools.SameDb(EpaDockTools.OverDb, db)
                    && over.All(s => s.Id.Length > 0) && over[0].Node && EpaDockTools.OverNote.Contains("압력 부족") && EpaDockTools.OverNote.Contains("유속 초과"),
                    $"기준 {EpaDockTools.CritText(cr)} · 목록 {over.Count} · {EpaDockTools.OverNote} · 첫 줄 «{over.FirstOrDefault()?.Text}»");
                Go(cmd.EpaDockCrit, A(("minp", "80"), ("maxp", "50")));
                Check("㊻ 기준 — 최소 ≥ 최대면 저장 안 함 · «못 함» 알림", last().StartsWith("못 함", StringComparison.Ordinal) && HydroOps.Load(db, saveSynced: false).Criteria.MinPressure == 70, $"«{last()}»");

                // ③ [시간 고르기] · [결과 그리기]
                Go(cmd.EpaDockDraw, A(("period", "1")));
                bool t1 = EpaDockTools.Shown == 1 && last().Contains("1:00") && CivilUtil.GroupCount(db, EpaDockLink.Group) >= 6;
                string say1 = last();
                Go(cmd.EpaDockDraw, A(("period", "-1")));
                Check("㊻ [시간 고르기 · 결과 그리기] DHEPADOCKDRAW — 1:00 으로 다시 판정 · 그림 · -1 = 가장 나쁜 값",
                    t1 && EpaDockTools.Shown == -1 && last().Contains("가장 나쁜 값"), $"«{say1}» · «{last()}»");

                // ③-1 ★[JACK 1207 «결과색 글그리기는 EPANET처럼 … 브라우저창의 노드와 링크»] 보기 항목 — 처음 값 Pressure · Velocity · 글 없음 ·
                //    고르면 그 값의 범례 구간 색(관경 150 미만 = 파랑 5 · 150 ~ 300 = 청록 4 …) · 없는 항목은 거절 · 범례 = 항목마다 다섯 색
                (int Texts, List<short> LinkColors, List<short> NodeColors) Drawn()
                {
                    int texts = 0; var lc = new List<short>(); var nc = new List<short>();
                    using var trv = db.TransactionManager.StartOpenCloseTransaction();
                    var gd = (DBDictionary)trv.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                    if (!gd.Contains(EpaDockLink.Group)) return (0, lc, nc);
                    foreach (ObjectId gid in ((Group)trv.GetObject(gd.GetAt(EpaDockLink.Group), OpenMode.ForRead)).GetAllEntityIds())
                    {
                        if (gid.IsErased || trv.GetObject(gid, OpenMode.ForRead) is not Entity ge) continue;
                        if (ge is DBText) texts++;
                        else if (ge.Layer == EpaDockLink.LPipe) lc.Add((short)ge.ColorIndex);
                        else if (ge.Layer == EpaDockLink.LNode) nc.Add((short)ge.ColorIndex);
                    }
                    return (texts, lc, nc);
                }
                var v0 = EpaDockTools.ViewsOf(HydroOps.Load(db, saveSynced: false));
                var d0 = Drawn();
                Go(cmd.EpaDockView, A(("link", "Diameter"), ("node", "No View")));
                var d1 = Drawn();
                var pvw = HydroOps.Load(db, saveSynced: false);
                var sentNet = EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, HydroRunner.InpEncoding()));
                var wantLink = sentNet.Pipes.Values.Select(ip => ip.Dia < 150 ? (short)5 : ip.Dia < 300 ? (short)4 : ip.Dia < 600 ? (short)3 : ip.Dia < 900 ? (short)2 : (short)1).OrderBy(x => x).ToList();
                string sayV = last();
                Go(cmd.EpaDockView, A(("link", "없는항목")));
                string noV = last();
                Go(cmd.EpaDockLegend, A(("on", "1"), ("x", "0"), ("y", "0")));
                int legN = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup);
                Go(cmd.EpaDockLegend);
                Check("㊻ [보기 항목] DHEPADOCKVIEW — 처음 값 Pressure · Velocity · 글 없음 · 관 = Diameter 로 바꾸면 범례 구간 색(150 · 300 · 600 · 900) · 절점 No View = 회색 · 없는 항목 거절 · 범례(관 항목 6줄 + 값 없음 · 시각 · 기준)",
                    v0 == ("Pressure", "Velocity") && d0.Texts == 0 && d0.LinkColors.Count > 0 && d1.Texts == 0
                    && d1.LinkColors.OrderBy(x => x).SequenceEqual(wantLink) && d1.NodeColors.Count > 0 && d1.NodeColors.All(c => c == 8)
                    && pvw.LinkView == "Diameter" && pvw.NodeView == "No View" && sayV.StartsWith("보기 — 절점 No View · 관 Diameter") && noV.StartsWith("못 함") && noV.Contains("없는항목") && legN >= 10,
                    $"처음 {v0} · 글 {d0.Texts}/{d1.Texts} · 관 색 {string.Join(",", d1.LinkColors.OrderBy(x => x))}(기대 {string.Join(",", wantLink)}) · 절점 색 {string.Join(",", d1.NodeColors.Distinct())} · «{sayV}» · «{noV}» · 범례 객체 {legN}");
                Go(cmd.EpaDockView, A(("link", "Velocity"), ("node", "Pressure")));

                // ③-2 [시각 맞추기] «TIME k» — 통로 흉내(보낸 글을 모음 · busy 번 바쁨) · CAPS 흉내 · EPANET 에서 온 시각 받기(도킹 창의 TIME 받기와 같은 길)
                var sent = new List<string>();
                int busy = 0;
                var wire0 = EpaDockTools.TimeWire;
                bool cap0 = EpaDockTools.TimeCap;
                EpaDockTools.TimeWire = t => { sent.Add(t); return busy-- > 0 ? -1 : 1; };
                try
                {
                    EpaDockTools.Caps("RELOADRUN EXPORT PIN");      // 옛 exe — TIME 모름
                    Go(cmd.EpaDockDraw, A(("period", "1")));
                    bool oldExe = sent.Count == 0 && EpaDockTools.Shown == 1;
                    EpaDockTools.Caps("RELOADRUN EXPORT PIN TIME");
                    Go(cmd.EpaDockDraw, A(("period", "2")));
                    bool out2 = sent.SequenceEqual(new[] { "TIME 2" }) && EpaDockTools.Shown == 2 && last().Contains("EPANET 도 이 시각");
                    Go(cmd.EpaDockDraw, A(("period", "-1")));
                    bool worst = sent.Count == 1 && EpaDockTools.Shown == -1;
                    Check("㊻ [시각 맞추기 · 보내기] DHEPADOCKDRAW period=k → «TIME k»(차례 그대로) · CAPS 에 TIME 이 없으면 안 보냄 · 가장 나쁜 값은 안 보냄",
                        oldExe && out2 && worst, $"옛 exe {oldExe} · 보낸 글 {string.Join(" · ", sent)} · «{last()}»");

                    // 받기: EPANET 에서 시각 1, 곧바로 2(재생) → 그리기 명령은 하나만 보냄(TimeAsk) → DHEPADOCKTIME 이 돌 때 받아 둔 마지막 시각(2)을 그림 · 다시 안 보냄
                    bool in1 = EpaDockTools.TimeIn("1");
                    bool ask1 = EpaDockTools.TimeAsk();
                    EpaDockTools.TimeIn("2");
                    bool ask2 = EpaDockTools.TimeAsk();      // 보낸 명령이 아직 안 돎 — 또 보내지 않음(솎아내기)
                    EpaDockTools.ClearLast();
                    cmd.EpaDockTime();
                    bool noEcho = in1 && ask1 && !ask2 && EpaDockTools.Shown == 2 && EpaDockTools.ShownByEpa && sent.Count == 1 && EpaDockTools.TimeWant == -1
                        && last().Contains("EPANET 에서 고름") && !EpaDockTools.TimeAsk();
                    string say2 = last();
                    // ★[검토 0.71 B] 연동이 저절로 부르는 명령 — 되풀이 기록(Enter) · 되돌리기 표시를 안 남김
                    var tflags = ((Autodesk.AutoCAD.Runtime.CommandMethodAttribute)typeof(Commands.PipeCommands).GetMethod(nameof(Commands.PipeCommands.EpaDockTime))!
                        .GetCustomAttributes(typeof(Autodesk.AutoCAD.Runtime.CommandMethodAttribute), false)[0]).Flags;
                    bool quietCmd = tflags.HasFlag(Autodesk.AutoCAD.Runtime.CommandFlags.NoHistory) && tflags.HasFlag(Autodesk.AutoCAD.Runtime.CommandFlags.NoUndoMarker);
                    bool bad = !EpaDockTools.TimeIn("x") && !EpaDockTools.TimeIn("-1") && EpaDockTools.TimeIn("9") && EpaDockTools.TimeDue(doc) == -1 && EpaDockTools.TimeWant == -1 && EpaDockTools.Shown == 2;
                    Check("㊻ [시각 맞추기 · 받기] EPANET «TIME k» → DHEPADOCKTIME(되풀이 기록 · 되돌리기 표시 없음)이 받아 둔 마지막 시각만 그림(명령 하나) · 메아리 없음 · 없는 시각 · 엉뚱한 글은 버림",
                        noEcho && quietCmd && bad, $"그린 시각 {EpaDockTools.Shown} · 보낸 글 {sent.Count} · 명령 보냄 {ask1}/{ask2} · 기록 · 되돌리기 표시 없음 {quietCmd}({tflags}) · 버림 {bad} · «{say2}»");

                    // 바쁨: 못 보낸 시각은 다시(TimeRetry) · 그사이 EPANET 에서 고르면 못 보낸 것은 버림(EPANET 에서 고른 것이 나중)
                    busy = 1;
                    Go(cmd.EpaDockDraw, A(("period", "0")));
                    int owe = EpaDockTools.TimeOwe;
                    EpaDockTools.TimeRetry();
                    bool retried = owe == 0 && EpaDockTools.TimeOwe == -1 && sent.Count == 3 && sent[^1] == "TIME 0";
                    busy = 1;
                    Go(cmd.EpaDockDraw, A(("period", "2")));
                    int owe2 = EpaDockTools.TimeOwe;
                    EpaDockTools.TimeIn("1");
                    EpaDockTools.TimeRetry();
                    bool dropped = owe2 == 2 && EpaDockTools.TimeOwe == -1 && sent.Count == 4;
                    Check("㊻ [시각 맞추기 · 바쁨] EPANET 이 바쁘면 다시 보냄 · 그사이 EPANET 에서 고르면 못 보낸 것은 버림",
                        retried && dropped, $"보낸 글 {string.Join(" · ", sent)} · 못 보낸 것 {owe} → {owe2}");
                }
                finally
                {
                    EpaDockTools.TimeReset();
                    EpaDockTools.TimeCap = cap0;
                    EpaDockTools.TimeWire = wire0;
                }
                Go(cmd.EpaDockDraw, A(("period", "-1")));      // 뒤 시험은 가장 나쁜 값의 목록으로(전과 같게)

                // ③-3 ★[검토 0.71 P] 시간 통계로 푼 결과(보고 시각 1개)는 «정상 상태»가 아니라 통계 이름 — 결과 파일 머리의 12번째 정수(통계 표시)를 읽음
                string sto = Path.Combine(Path.GetTempPath(), "dhpipe-epadock-stat.out");
                using (var bw = new BinaryWriter(File.Create(sto)))
                {
                    for (int i = 0; i < 24; i++) bw.Write(i == 11 ? 3 : 0);      // 머리: 12번째 = 3(최대)
                    bw.Write(1); bw.Write(0); bw.Write(0);      // 꼬리: 보고 시각 수 1 · 경고 · 끝 표시
                }
                string stLabel = EpaDockTools.TimeLabel(-1, EpaDockTools.Times(sto).Periods, 0, 0, EpaDockTools.Stat(sto));
                Check("㊻ [시각 글 · 시간 통계] 보고 시각 1개 — 통계면 «시간 최대 …» · 아니면 «정상 상태»",
                    stLabel.StartsWith("시간 최대", StringComparison.Ordinal) && EpaDockTools.TimeLabel(-1, 1, 0, 0, 0).StartsWith("정상 상태", StringComparison.Ordinal),
                    $"«{stLabel}» · 통계 표시 {EpaDockTools.Stat(sto)}");

                // ③-4 ★[검토 0.71 D] 기준을 바꾼 뒤 U · REDO — 명령이 끝나면 기억한 기준을 잊어 저장된 글을 다시 읽음(칸의 기준 칸 · 판정이 되돌린 값)
                int cv0 = EpaDockTools.CritVer;
                bool notUndo = !EpaDockTools.AfterCommand("LINE") && EpaDockTools.CritVer == cv0;
                var pu = HydroOps.Load(db, saveSynced: false);
                pu.Criteria.MinPressure = 65;
                HydroOps.Save(db, pu);      // 저장된 글만 바뀜(U 가 되돌린 것처럼) — 기억한 기준은 70 그대로
                double kept = EpaDockTools.CritOf(db).MinPressure;
                // ★[재검토 4] 넘는 곳 목록도 되돌린 기준으로 다시 판정(70 → 65 · 그림은 U 가 이미 되돌림)
                bool had70 = EpaDockTools.Over.Any(s => s.Text.Contains("최소 70"));
                int ver0 = EpaDockTools.Ver;
                bool undo = EpaDockTools.AfterCommand("U", doc) && EpaDockTools.CritVer == cv0 + 1 && EpaDockTools.CritOf(db).MinPressure == 65;
                bool rejudged = had70 && EpaDockTools.Ver > ver0 && !EpaDockTools.Over.Any(s => s.Text.Contains("최소 70"));
                bool redo = EpaDockTools.AfterCommand("REDO") && EpaDockTools.CritVer == cv0 + 2;
                pu.Criteria.MinPressure = 70;
                HydroOps.Save(db, pu);
                EpaDockTools.CritForget();
                int ver1 = EpaDockTools.Ver;
                EpaDockTools.AfterCommand("REDO", doc);
                bool back70 = EpaDockTools.Ver > ver1 && EpaDockTools.Over.Any(s => s.Text.Contains("최소 70"));
                int ver2 = EpaDockTools.Ver;
                EpaDockTools.AfterCommand("U", doc);      // 기준이 그대로인 U — 목록을 다시 판정하지 않음
                bool calmCrit = EpaDockTools.Ver == ver2;
                Check("㊻ [기준 · 되돌리기] U · REDO 가 끝나면 기준을 다시 읽음(칸의 기준 칸이 되돌린 값으로) · 넘는 곳 목록도 되돌린 기준으로 · 기준이 그대로면 목록 그대로 · 다른 명령은 그대로",
                    notUndo && kept == 70 && undo && redo && rejudged && back70 && calmCrit,
                    $"다른 명령 {notUndo} · 기억 {kept} · U 뒤 {undo} · REDO 뒤 {redo} · 목록 다시 판정 {rejudged}(앞 70 {had70}) · 70 으로 {back70} · 그대로 {calmCrit} · {EpaDockTools.OverNote}");

                // ③-5 ★[칸 재검토 3차 1 · 4차 1 · 2] U · REDO 가 결과 그림을 되돌리면 다시 그리지 않고 도면의 «그린 시각 표시»(표식|결과 파일|시각 — 그린 명령 · 결과 반영 안에서 적어
                //   U 와 함께 돌아감)를 따름: 칸 시각 = 그 시각 · 지금 결과의 보고 시각 범위 안이면 EPANET 도(TIME k · 가장 나쁜 값은 안 보냄) · 다른 것만 되돌린 U 는 그대로 ·
                //   다시 그리기 명령(DHEPADOCKTIME)이 안 끼어 REDO 가 그대로 · 다른 결과의 그림(옛 꼴 표시 · 다시 Run 한 결과)이면 목록 그대로 · 띠에 알림.
                //   ★[칸 5차] 표시에 보고 시계(초) — 다른 결과는 같은 시계의 차례로 · [기준 적용]도 표시를 적음 · 다른 결과여도 기준을 되돌린 U 는 목록 다시 판정 · 정상 상태 결과는 시각 0 을 안 따름.
                //   (화면 없는 시험은 진짜 U 를 못 돌려 — U · REDO 가 돌려 놓는 표시를 그대로 적어 흉내)
                var runU = EpaDockTools.Result(doc)!;
                EpaDockTools.AfterApply(doc);
                string markA = PipeStore.GetText(db, EpaDockTools.ShownKey);      // 결과 반영 = «표식|결과 파일|-1|»
                var sentU = new List<string>();
                var wireU = EpaDockTools.TimeWire;
                bool capU = EpaDockTools.TimeCap;
                EpaDockTools.TimeWire = t => { sentU.Add(t); return 1; };
                EpaDockTools.TimeCap = true;
                string markB = "", markC = "", sayU = "", sayO = "", sayR = "", markR2 = "", markK = "", sayK = "", sayC = "", sayH = "", sayM = "", sayT = "", sayS = "";
                bool calmU = false, undo1 = false, redo1 = false, twice = false, other = false, none = false, rerun = false;
                bool critMark = false, critCalm = false, critOther = false, clockHit = false, clockMiss = false, old3 = false, steady = false;
                int drawnU = CivilUtil.GroupCount(db, EpaDockLink.Group);
                string outR = Path.Combine(Path.GetDirectoryName(runU.Out)!, "엔진해석_시험_다시.out");      // 다시 Run 한 결과(사본) — 시험 끝에 지움
                string outS = Path.Combine(Path.GetTempPath(), "dhpipe-epadock-steady.out");      // 정상 상태 결과 흉내(보고 시각 1개) — 시험 끝에 지움
                try
                {
                    Go(cmd.EpaDockDraw, A(("period", "0")));
                    markB = PipeStore.GetText(db, EpaDockTools.ShownKey);      // «표식|결과 파일|0|0»
                    Go(cmd.EpaDockDraw, A(("period", "2")));
                    markC = PipeStore.GetText(db, EpaDockTools.ShownKey);      // «표식|결과 파일|2|7200»
                    int sent0 = sentU.Count;
                    EpaDockTools.AfterCommand("U", doc);      // 다른 것만 되돌린 U — 표시 그대로
                    calmU = EpaDockTools.Shown == 2 && sentU.Count == sent0;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markB);      // U — 2 의 그림이 0 의 그림으로
                    EpaDockTools.AfterCommand("U", doc);
                    sayU = last();
                    undo1 = EpaDockTools.Shown == 0 && !EpaDockTools.ShownByEpa && sentU.Count == sent0 + 1 && sentU[^1] == "TIME 0" && EpaDockTools.TimeWant == -1 && !EpaDockTools.TimeAsk();
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markC);      // REDO — 다시 2
                    EpaDockTools.AfterCommand("REDO", doc);
                    redo1 = EpaDockTools.Shown == 2 && sentU[^1] == "TIME 2" && EpaDockTools.TimeWant == -1;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markB);
                    EpaDockTools.AfterCommand("U", doc);
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markA);      // U 두 번 — 결과 반영 뒤 그림(가장 나쁜 값 · EPANET 에는 안 보냄)
                    EpaDockTools.AfterCommand("U", doc);
                    twice = EpaDockTools.Shown == -1 && sentU[^1] == "TIME 0" && EpaDockTools.TimeWant == -1 && !EpaDockTools.TimeAsk();
                    int n2 = sentU.Count, verO = EpaDockTools.Ver;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, runU.Token + "|1");      // 옛 꼴 표시(«표식|시각») = 다른 결과로(안전 쪽) — 칸 · EPANET 은 차례로 따르고(글은 «차례 2» — 시계를 모름) 목록 그대로 · 띠 알림
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayO = last();
                    other = EpaDockTools.Shown == 1 && sentU.Count == n2 + 1 && sentU[^1] == "TIME 1" && EpaDockTools.Ver == verO && sayO.Contains("도면 그림은 앞 결과") && sayO.Contains("차례 2");
                    PipeStore.SetText(db, EpaDockTools.ShownKey, "");      // 결과를 그리기 전으로 — 칸 그대로 · 다시 안 그림
                    EpaDockTools.AfterCommand("U", doc);
                    none = EpaDockTools.Shown == 1 && EpaDockTools.TimeWant == -1;
                    // 다시 Run 한 다른 결과 — 보낸 관망 그대로(표식 같음) · 결과 파일만 다름(EPANET 에서 값만 고쳐 다시 Run) → U 가 앞 결과의 2 그림으로
                    Go(cmd.EpaDockDraw, A(("period", "2")));
                    string markR = PipeStore.GetText(db, EpaDockTools.ShownKey);
                    File.Copy(runU.Out, outR, true);
                    EpaDock.PutRun(new EpaDock.Run(runU.Token, runU.Inp, outR));
                    string applied = EpaDockLink.ApplyPending(doc);
                    EpaDockTools.AfterApply(doc);
                    markR2 = PipeStore.GetText(db, EpaDockTools.ShownKey);      // 결과 ② 반영 = «표식|② 파일|-1|»
                    int verR = EpaDockTools.Ver, nR = sentU.Count;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markR);      // U — 도면은 결과 ① 의 2 그림(시계 2:00 = ② 의 차례 2)
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayR = last();
                    rerun = applied.StartsWith("EPANET 결과", StringComparison.Ordinal) && EpaDockTools.Result(doc)?.Out == outR && markR2 == EpaDockTools.ShownMark(EpaDockTools.Result(doc)!, -1)
                        && markR.StartsWith(runU.Token + "|", StringComparison.Ordinal) && EpaDockTools.Shown == 2 && EpaDockTools.Ver == verR && sentU.Count == nR + 1 && sentU[^1] == "TIME 2"
                        && sayR.Contains("도면 그림은 앞 결과") && sayR.Contains("시각 2:00") && EpaDockTools.TimeWant == -1;

                    // ★[칸 5차 2] 앞 결과 그림 위에서 [기준 적용] — 지금 결과로 다시 그리므로 표시도 지금 결과 · 그 뒤 다른 것만 되돌린 U 는 «앞 결과»라 안 함
                    Go(cmd.EpaDockCrit);
                    markK = PipeStore.GetText(db, EpaDockTools.ShownKey);
                    critMark = markK == EpaDockTools.ShownMark(EpaDockTools.Result(doc)!, 2) && EpaDockTools.Shown == 2;
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayK = last();
                    critCalm = !sayK.Contains("앞 결과") && EpaDockTools.Shown == 2;

                    // ★[칸 5차 5] 앞 결과 그림인데 U 가 기준을 되돌림(저장된 글만 바꿔 흉내 — 최소 압력 70 → 65) → 지금 결과 목록만 다시 판정 · 띠의 «앞 결과» 알림은 그대로
                    var pk = HydroOps.Load(db, saveSynced: false);
                    double min0 = pk.Criteria.MinPressure;
                    bool had70K = EpaDockTools.Over.Any(s => s.Text.Contains("최소 70"));
                    pk.Criteria.MinPressure = 65;
                    HydroOps.Save(db, pk);
                    PipeStore.SetText(db, EpaDockTools.ShownKey, markR);
                    int verK = EpaDockTools.Ver;
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayC = last();
                    critOther = had70K && EpaDockTools.Ver > verK && !EpaDockTools.Over.Any(s => s.Text.Contains("최소 70")) && EpaDockTools.Over.Any(s => s.Text.Contains("최소 65"))
                        && sayC.Contains("도면 그림은 앞 결과");
                    pk.Criteria.MinPressure = min0;
                    HydroOps.Save(db, pk);
                    EpaDockTools.CritForget();

                    // ★[칸 5차 3] 보고 시작 · 간격이 다른 앞 결과(결과 파일 이름만 다른 표시로 흉내): 시계 1:00 = 지금 결과의 차례 1 → 칸 · EPANET 이 차례 1(«시각 1:00»)
                    //   · 시계 1:30 = 지금 결과에 없음 → 칸 · EPANET 그대로 · 띠만 · 시계 없는 4차 꼴(3조각)은 차례로 따르고 글은 «차례 k+1»
                    string prev = runU.Token + "|엔진해석_시험_앞.out|";
                    int nC = sentU.Count;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, prev + "0|3600");
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayH = last();
                    clockHit = EpaDockTools.Shown == 1 && sentU.Count == nC + 1 && sentU[^1] == "TIME 1" && sayH.Contains("시각 1:00") && sayH.Contains("도면 그림은 앞 결과");
                    PipeStore.SetText(db, EpaDockTools.ShownKey, prev + "3|5400");
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayM = last();
                    clockMiss = EpaDockTools.Shown == 1 && sentU.Count == nC + 1 && sayM.Contains("1:30") && sayM.Contains("지금 결과에 없어") && !sayM.Contains("따름");
                    PipeStore.SetText(db, EpaDockTools.ShownKey, prev + "2");
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayT = last();
                    old3 = EpaDockTools.Shown == 2 && sentU.Count == nC + 2 && sentU[^1] == "TIME 2" && sayT.Contains("차례 3") && sayT.Contains("도면 그림은 앞 결과");

                    // ★[칸 5차 4] 지금 결과가 보고 시각 1개(정상 상태 — 머리 · 꼬리만 쓴 흉내 결과 파일 · 반영 대기 없이 바꿔 끼움) — 앞 그림의 시각 0 을 따르지 않음(늘 -1 · TIME 안 보냄)
                    using (var bw = new BinaryWriter(File.Create(outS)))
                    {
                        for (int i = 0; i < 24; i++) bw.Write(0);
                        bw.Write(1); bw.Write(0); bw.Write(0);      // 꼬리: 보고 시각 수 1 · 경고 · 끝 표시
                    }
                    EpaDock.PutRun(new EpaDock.Run(runU.Token, runU.Inp, outS));
                    EpaDock.TakeRun();
                    int nS = sentU.Count;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, runU.Token + "|" + Path.GetFileName(outS) + "|0|");      // 같은 결과 · 시각 0
                    EpaDockTools.AfterCommand("U", doc);
                    bool steadySame = EpaDockTools.Shown == -1 && sentU.Count == nS;
                    PipeStore.SetText(db, EpaDockTools.ShownKey, prev + "0");      // 앞 결과(연장 시간)의 시각 0 — 시계 없는 꼴(차례로 따르던 길)
                    EpaDockTools.ClearLast();
                    EpaDockTools.AfterCommand("U", doc);
                    sayS = last();
                    steady = steadySame && EpaDockTools.Result(doc)?.Out == outS && EpaDockTools.Shown == -1 && sentU.Count == nS && sayS.Contains("도면 그림은 앞 결과") && !sayS.Contains("따름");
                }
                finally
                {
                    EpaDockTools.TimeReset();
                    EpaDockTools.TimeCap = capU;
                    EpaDockTools.TimeWire = wireU;
                    // ★[칸 5차 6] 결과를 원래 것으로 되돌리고(반영 대기 없이) 사본 · 흉내 결과 파일을 지움 — 뒤 시험의 결과 · 엔진 결과 폴더에 남기지 않음
                    EpaDock.PutRun(runU);
                    EpaDock.TakeRun();
                    try { File.Delete(outR); } catch { }
                    try { File.Delete(outS); } catch { }
                }
                bool restored = EpaDockTools.Result(doc) == runU && !File.Exists(outR) && !File.Exists(outS);
                Check("㊻ [되돌리기 · 그린 시각 따르기] U · REDO 뒤 = 다시 그리지 않고 도면 그림의 결과 · 시각을 따름(칸 · EPANET) · U 두 번에도 다시 그리기 명령 없음 · 다른 결과(옛 꼴 표시 · 다시 Run 한 결과) = 목록 그대로 · 띠 알림 · 표시 없음 = 그대로",
                    markA == EpaDockTools.ShownMark(runU, -1) && markB == EpaDockTools.ShownMark(runU, 0) && markC == EpaDockTools.ShownMark(runU, 2)
                    && calmU && undo1 && redo1 && twice && other && none && rerun && drawnU > 0,
                    $"표시 «{markA}» «{markB}» «{markC}» · 다른 U {calmU} · U {undo1} · REDO {redo1} · U 두 번 {twice} · 옛 꼴 {other} · 표시 없음 {none} · 다시 Run {rerun}(«{markR2}») · 보낸 글 {string.Join(" ", sentU)} · «{sayU}» · «{sayO}» · «{sayR}»");
                Check("㊻ [되돌리기 · 칸 5차] [기준 적용]도 표시를 지금 결과로(그 뒤 U 가 «앞 결과»라 안 함) · 다른 결과여도 기준을 되돌린 U 는 지금 결과 목록을 다시 판정(띠 알림 그대로) · 다른 결과는 같은 보고 시계의 차례로(없으면 그대로 · 시계 없는 꼴은 «차례 k+1») · 정상 상태 결과는 시각 0 을 안 따름 · 시험 결과 사본 지움",
                    critMark && critCalm && critOther && clockHit && clockMiss && old3 && steady && restored,
                    $"기준 표시 {critMark}(«{markK}») · 그 뒤 U {critCalm}(«{sayK}») · 기준 되돌린 U {critOther}(«{sayC}») · 시계 1:00 {clockHit}(«{sayH}») · 시계 1:30 {clockMiss}(«{sayM}») · 3조각 {old3}(«{sayT}») · 정상 상태 {steady}(«{sayS}») · 되돌림 {restored} · 보낸 글 {string.Join(" ", sentU)}");
                Go(cmd.EpaDockDraw, A(("period", "-1")));      // 뒤 시험은 가장 나쁜 값의 목록으로(전과 같게)

                // ④ [범례 넣기 · 빼기]
                Go(cmd.EpaDockLegend);
                int leg1 = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup);
                Go(cmd.EpaDockLegend);
                int leg2 = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup);
                Go(cmd.EpaDockLegend, A(("x", "19800"), ("y", "20200")));
                int leg3 = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup);
                Check("㊻ [범례 넣기 · 빼기] DHEPADOCKLEGEND — 넣기 · 다시 누르면 빼기 · 자리 주면 그 자리",
                    leg1 >= 10 && leg2 == 0 && leg3 == leg1 && EpaDockTools.LegendOn(doc), $"넣음 {leg1} · 뺌 {leg2} · 다시 {leg3} · «{last()}»");
                // ★[검토 0.71 G] 앞 세션에서 넣고 저장한 범례(이 실행의 기억 없음)도 칸이 알아보고 결과 없이도 뺌
                EpaDockTools.LegendForget();
                bool legIn = EpaDockTools.LegendIn(doc) && !EpaDockTools.LegendOn(doc);
                bool legRule = EpaDockPlan.Why("legend", new EpaDockPlan.State(true, false, false, false, false, "", false, false, true, false, false, 1, true, true)) == null;
                Go(cmd.EpaDockLegend);
                bool legBusy = EpaDockTools.LegendIn(doc, busy: true);      // ★[재검토 6] 명령이 도는 중 = 도면을 안 열고 앞 값(빼기 전 «있음»)
                bool legOut = CivilUtil.GroupCount(db, EpaDockTools.LegendGroup) == 0 && last() == "범례 뺌" && !EpaDockTools.LegendIn(doc);
                string legSay = last();
                Go(cmd.EpaDockLegend, A(("x", "19800"), ("y", "20200")));      // 뒤 시험(결과 지우기)을 위해 다시 넣음
                Check("㊻ [범례 빼기 · 앞 세션] 도면에 남은 범례 = 칸이 «범례 빼기»(결과 없어도) · 누르면 뺌 · 명령이 도는 중에는 도면을 안 열고 앞 값",
                    legIn && legRule && legOut && legBusy && EpaDockTools.LegendOn(doc), $"남은 범례 알아봄 {legIn} · 단추 규칙 {legRule} · 바쁠 때 앞 값 {legBusy} · «{legSay}»");

                // ⑤ [수리계산서 엑셀]
                string tdir = Path.Combine(Path.GetTempPath(), "dhpipe-epadock-test");
                Directory.CreateDirectory(tdir);
                string xl = Path.Combine(tdir, "수리계산서_시험.xlsx");
                if (File.Exists(xl)) File.Delete(xl);
                Go(cmd.EpaDockXlsx, A(("path", xl)));
                string[] sheets = Array.Empty<string>();
                int pipeRows = 0;
                if (File.Exists(xl))
                    using (var wb = new ClosedXML.Excel.XLWorkbook(xl))
                    {
                        sheets = wb.Worksheets.Select(w => w.Name).ToArray();
                        pipeRows = wb.Worksheet("관").RowsUsed().Count();
                    }
                int nPipes = EpaDockLink.Cur!.Links.Count(l => l.Kind == "Pipe");
                Check("㊻ [수리계산서 엑셀] DHEPADOCKXLSX — 요약 · 절점 · 관 시트 · 관마다 한 줄",
                    File.Exists(xl) && sheets.Length >= 3 && sheets[0] == "요약" && sheets[1] == "절점" && sheets[2] == "관" && pipeRows >= nPipes + 1,
                    $"시트 {string.Join(" · ", sheets)} · 관 시트 줄 {pipeRows} · 보낸 관 {nPipes} · «{last()}»");
                // ★[검토 0.71 J] 못 쓰는 자리(그 이름이 폴더)면 일반 «원인:»이 아니라 «못 함 — 엑셀 파일을 못 씀 — 까닭»(칸의 띠)
                string xlBad = Path.Combine(tdir, "폴더인_이름.xlsx");
                Directory.CreateDirectory(xlBad);
                Go(cmd.EpaDockXlsx, A(("path", xlBad)));
                string xf = last();
                Check("㊻ [수리계산서 엑셀 · 못 씀] 저장 실패는 모두 «못 함 — 엑셀 파일을 못 씀 — 까닭»",
                    xf.StartsWith("못 함 — 엑셀 파일을 못 씀 — ", StringComparison.Ordinal), $"«{xf}»");

                // ⑥ [이름으로 찾기] · 목록 줄
                string pid = EpaDockLink.Cur!.Links.First(l => l.Kind == "Pipe").Id;
                Go(cmd.EpaDockFind, A(("id", pid)));
                string f1 = last();
                Go(cmd.EpaDockFind, A(("id", "없는이름")));
                string f2 = last();
                var sp0 = EpaDockTools.Over[0];
                Go(cmd.EpaDockFind, A(("x", sp0.At.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)), ("y", sp0.At.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)), ("r", "10"), ("id", sp0.Id), ("kind", "node")));
                string f3 = last();
                Check("㊻ [이름으로 찾기] DHEPADOCKFIND — 이름 → 그 자리 · 없는 이름 = 못 함 · 목록 줄(자리 + 이름)",
                    f1.StartsWith("찾음 — 관 " + pid, StringComparison.Ordinal) && f2.StartsWith("못 함", StringComparison.Ordinal) && f2.Contains("없음") && f3.StartsWith("그 자리로 — 절점 " + sp0.Id, StringComparison.Ordinal),
                    $"«{f1}» · «{f2}» · «{f3}»");

                // ⑦ [관 방향 뒤집기] — 설계 평면선(캐드 선 방향 · 관 자료가 따라감) · 불러온 관(관 자료)
                string idA = EpaDockLink.Cur!.Links.First(l => l.Handle == hA).Id;
                // ★[검토 0.71 Q] 잠긴 레이어 = «못 함 — 레이어 잠김»(일반 «원인: eOnLockedLayer» 아님) · 선은 그대로
                void LockLay(bool on)
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                    ((LayerTableRecord)tr.GetObject(lt[lay], OpenMode.ForWrite)).IsLocked = on;
                    tr.Commit();
                }
                LockLay(true);
                string lockSay;
                bool lockKept;
                try
                {
                    Go(cmd.EpaDockReverse, A(("id", idA)));
                    lockSay = last();
                    lockKept = Near2(LayerCurves(db, lay).First(c => c.H == hA).A, 20000, 20000);
                }
                finally { LockLay(false); }
                Check("㊻ [관 방향 뒤집기 · 잠긴 레이어] «못 함 — 레이어 잠김» · 선 그대로",
                    lockSay.StartsWith("못 함", StringComparison.Ordinal) && lockSay.Contains("잠겨") && lockKept, $"«{lockSay}»");
                Go(cmd.EpaDockReverse, A(("id", idA)));
                var crv = LayerCurves(db, lay).First(c => c.H == hA);
                var rawA = HydroOps.Load(db, saveSynced: false).Pipes.First(r => r.Source == "DWG:" + hA);
                bool revA = Near2(crv.A, 20100, 20000) && Near2(crv.B, 20000, 20000) && Math.Abs(rawA.Pts[0].X - 20100) < 1e-6;
                string r1 = last();
                var lkC = EpaDockLink.Cur!.Links.First(l => l.Kind == "Pipe" && l.Handle.Length == 0 && l.Pts.Any(q => Math.Abs(q[1] - 20100) < 1e-6));
                Go(cmd.EpaDockReverse, A(("id", lkC.Id)));
                var rawC = HydroOps.Load(db, saveSynced: false).Pipes.First(r => r.Source.Length == 0 && r.Pts.Any(q => Math.Abs(q.Y - 20100) < 1e-6));
                bool revC = Math.Abs(rawC.Pts[0].Y - 20100) < 1e-6 && Math.Abs(rawC.Pts[^1].Y - 20000) < 1e-6;
                Check("㊻ [관 방향 뒤집기] DHEPADOCKREVERSE — 설계 평면선은 캐드 선 방향째(관 자료가 따라감) · 불러온 관은 관 자료 · 연동 끔이면 다시 보내기 뒤에",
                    revA && revC && r1.Contains("설계 평면선") && last().Contains("불러온 관"), $"평면선 {crv.A.X},{crv.A.Y} → {crv.B.X},{crv.B.Y} · 관 자료 A 시점 {rawA.Pts[0].X} · C 시점 {rawC.Pts[0].Y} · «{r1}» · «{last()}»");

                // ⑧ [관 위에 절점 · 밸브 넣기 · 배수지 · 탱크] — EPANET 의 ADDON 과 같은 길(연동 중에만)
                Go(cmd.EpaDockPut, A(("kind", "JUNC"), ("x", "20150"), ("y", "20000"), ("gap", "1")));
                string put0 = last();
                EpaDockLink.Prepare(doc, out _, live: true);
                EpaDockLink.SetLinked(true);
                int links0 = EpaDockLink.Cur!.Links.Count, nodes0 = EpaDockLink.Cur.Nodes.Count, raw0 = HydroOps.Load(db, saveSynced: false).Pipes.Count;
                Go(cmd.EpaDockPut, A(("kind", "JUNC"), ("x", "20150"), ("y", "20000.3"), ("gap", "1")));
                int links1 = EpaDockLink.Cur!.Links.Count, nodes1 = EpaDockLink.Cur.Nodes.Count, raw1 = HydroOps.Load(db, saveSynced: false).Pipes.Count;
                Check("㊻ [관 위에 절점 넣기] DHEPADOCKPUT kind=JUNC — 찍은 자리에서 관을 둘로 · 바로 다시 보냄 · 연동 끔이면 못 함",
                    put0.StartsWith("못 함", StringComparison.Ordinal) && put0.Contains("연동하기") && links1 == links0 + 1 && nodes1 == nodes0 + 1 && raw1 == raw0 + 1,
                    $"«{put0}» · 관 {links0} → {links1} · 절점 {nodes0} → {nodes1} · 관 자료 {raw0} → {raw1} · «{last()}»");
                Go(cmd.EpaDockPut, A(("kind", "VALVE"), ("x", "20050"), ("y", "20000"), ("gap", "1")));
                var m2 = EpaDockLink.Cur!;
                var valve = m2.Links.FirstOrDefault(l => l.Kind == "Valve");
                int curves2 = LayerCurves(db, lay).Count;
                Check("㊻ [관 위에 밸브 넣기] kind=VALVE — 관 둘 + 밸브 · 설계 평면선도 그 자리에서 자름",
                    valve != null && m2.Links.Count == links1 + 2 && curves2 == 2, $"관 · 밸브 {links1} → {m2.Links.Count} · 밸브 {valve?.Id} · 평면선 {curves2} · «{last()}»");
                Go(cmd.EpaDockReverse, A(("id", valve?.Id ?? "")));
                string rv = last();
                var juncAt = EpaDockLink.Cur!.Nodes.First(n => Math.Abs(n.X - 20150) < 0.01 && Math.Abs(n.Y - 20000) < 0.01);
                Go(cmd.EpaDockPut, A(("kind", "TANK"), ("x", juncAt.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture)), ("y", "20000"), ("gap", "1")));
                var srcs = HydroOps.Load(db, saveSynced: false).Sources;
                Check("㊻ [절점에 탱크 놓기] kind=TANK — 찍은 절점에 탱크 · 밸브도 방향 뒤집음(JACK 1207 — 전: 못 함)",
                    srcs.Count == 2 && srcs.Count(s => s.Tank) == 1 && rv.StartsWith("밸브 ", StringComparison.Ordinal) && rv.Contains("방향 뒤집음"),
                    $"공급 점 {srcs.Count}(탱크 {srcs.Count(s => s.Tank)}) · «{rv}» · «{last()}»");

                // ⑧-2 ★[검토 0.71 A] EPANET 에서 고친 것을 받는 중(EXPORT 가 오는 중)이면 EPANET 에 다시 보내는 단추는 고치기 전에 거절 — 받지 않은 EPANET 고침이 덮이지 않게
                string tokA = EpaDockLink.Cur!.Token;
                string Shape() => string.Join("|", HydroOps.Load(db, saveSynced: false).Pipes.Select(r => string.Join(";", r.Pts.Select(q => $"{q.X:0.###},{q.Y:0.###}"))));
                string shapeA = Shape();
                string anyPipe = EpaDockLink.Cur.Links.First(l => l.Kind == "Pipe").Id;
                var refused = new List<string>();
                EpaDockLink.ExportWait(true);
                try
                {
                    Go(cmd.EpaDockReverse, A(("id", anyPipe))); refused.Add(last());
                    Go(cmd.EpaDockGl); refused.Add(last());
                    Go(cmd.EpaDockPut, A(("kind", "JUNC"), ("x", "20180"), ("y", "20000"), ("gap", "1"))); refused.Add(last());
                    Go(cmd.EpaDockRun); refused.Add(last());
                    Go(cmd.EpaDockPrep); refused.Add(last());
                }
                finally { EpaDockLink.ExportWait(false); }
                Check("㊻ [받는 중 거절] EPANET 고침을 받는 중이면 뒤집기 · 표고 · 넣기 · 해석 · 수요 넣기 = «못 함 — 받는 중» · 관망 · 보낸 표식 그대로",
                    refused.All(s => s.StartsWith("못 함", StringComparison.Ordinal) && s.Contains("받는 중")) && EpaDockLink.Cur!.Token == tokA && Shape() == shapeA,
                    $"{string.Join(" | ", refused)} · 표식 그대로 {EpaDockLink.Cur!.Token == tokA} · 관망 그대로 {Shape() == shapeA}");

                // ⑨ [절점 표고 다시 읽기]
                var pg = HydroOps.Load(db, saveSynced: false);
                pg.Edits.Nodes["N시험표고1"] = new HydroEdits.NodeEdit { Elev = 999, Tag = "남김" };
                pg.Edits.Nodes["N시험표고2"] = new HydroEdits.NodeEdit { Elev = 998 };
                HydroOps.Save(db, pg);
                string tok0 = EpaDockLink.Cur!.Token;
                Go(cmd.EpaDockGl);
                var eg = HydroOps.Load(db, saveSynced: false).Edits.Nodes;
                Check("㊻ [절점 표고 다시 읽기] DHEPADOCKGL — EPANET 에서 넣은 표고만 버림(다른 값은 남김) · 연동 중이면 다시 보냄",
                    !eg.Values.Any(e => e.Elev != null) && eg.ContainsKey("N시험표고1") && !eg.ContainsKey("N시험표고2")
                    && System.Text.RegularExpressions.Regex.Match(last(), @"표고 (\d+)개 버림") is { Success: true } mg && int.Parse(mg.Groups[1].Value) >= 2 && EpaDockLink.Cur!.Token != tok0,
                    $"남은 표고 {eg.Values.Count(e => e.Elev != null)} · «{last()}»");
                // ★[검토 0.71 C] 연동을 끈 채면 EPANET 을 다시 열지 않음(EPANET 에서 고친 것을 지우지 않게) — 다른 단추와 같이 «[다시 보내기] 뒤에»
                EpaDockLink.SetLinked(false);
                string tokG = EpaDockLink.Cur!.Token;
                Go(cmd.EpaDockGl);
                string glOff = last();
                bool glKept = EpaDockLink.Cur!.Token == tokG;
                EpaDockLink.SetLinked(true);
                Check("㊻ [절점 표고 · 연동 끔] 다시 보내지 않고 «[다시 보내기] 뒤에 들어감»(다른 단추와 같은 규칙)",
                    glKept && glOff.Contains("[다시 보내기] 뒤에"), $"표식 그대로 {glKept} · «{glOff}»");

                // ⑩ [관망 점검] — 겹친 관 · 아주 짧은 관 · 안 이어진 관
                var pc = HydroOps.Load(db, saveSynced: false);
                int keep = pc.Pipes.Count;
                pc.Pipes.Add(new RawPipe { Pts = new() { Q(20200, 20100), Q(20200, 20000) }, DiaMm = 100, Rough = 130 });
                pc.Pipes.Add(new RawPipe { Pts = new() { Q(20200, 20100), Q(20200.5, 20100) }, DiaMm = 100, Rough = 130 });
                pc.Pipes.Add(new RawPipe { Pts = new() { Q(21000, 21000), Q(21010, 21000) }, DiaMm = 100, Rough = 130 });
                HydroOps.Save(db, pc);
                Go(cmd.EpaDockCheck);
                var iss = EpaDockTools.Issues;
                bool dup = iss.Any(s => s.Text.StartsWith("겹친 관", StringComparison.Ordinal)), shortP = iss.Any(s => s.Text.StartsWith("아주 짧은 관", StringComparison.Ordinal));
                bool lone = iss.Any(s => s.Text.Contains("안 이어진") && s.At.X > 20990);
                Check("㊻ [관망 점검] DHEPADOCKCHECK — 겹친 관 · 아주 짧은 관 · 안 이어진 관 목록(누르면 그 자리)",
                    dup && shortP && lone && EpaDockTools.SameDb(EpaDockTools.IssueDb, db), $"{EpaDockTools.IssueNote} · 줄 {iss.Count}");
                pc = HydroOps.Load(db, saveSynced: false);
                pc.Pipes.RemoveRange(keep, pc.Pipes.Count - keep);
                HydroOps.Save(db, pc);
                Go(cmd.EpaDockCheck);
                bool clean = !EpaDockTools.Issues.Any(s => s.Text.StartsWith("겹친 관", StringComparison.Ordinal) || s.At.X > 20990);
                Check("㊻ 관망 점검 — 고친 뒤 다시 점검하면 그 줄은 없음", clean, EpaDockTools.IssueNote);

                // ⑪ [INP 저장] — 보낸 연동 · 표식은 그대로
                string inp = Path.Combine(tdir, "관망_시험.inp");
                if (File.Exists(inp)) File.Delete(inp);
                string tok1 = EpaDockLink.Cur!.Token, sentInp = EpaDockLink.Cur.Inp;
                DateTime sentAt = File.GetLastWriteTimeUtc(sentInp);
                Go(cmd.EpaDockSave, A(("path", inp)));
                string saved = File.Exists(inp) ? File.ReadAllText(inp, enc) : "";
                Check("㊻ [INP 저장] DHEPADOCKSAVE — 지금 관망을 INP 로(관 · 밸브 · 탱크) · 보낸 연동 · 표식 그대로",
                    saved.Contains("[PIPES]") && saved.Contains("[VALVES]") && saved.Contains("[TANKS]") && EpaDockLink.Cur!.Token == tok1 && File.GetLastWriteTimeUtc(sentInp) == sentAt,
                    $"글 {saved.Length} · 표식 그대로 {EpaDockLink.Cur!.Token == tok1} · «{last()}»");
                // ★[검토 0.71 L · 재검토 1 · 5] EPANET 에서 값만 고친 뒤(관경) 받기 — 모양 · 이름 그대로라 다시 안 보냄(보낸 INP 는 옛 관경 · 받은 값은 관 자료에) →
                //   [INP 저장]은 지금 관 자료에서 보내기와 같은 선택값으로 = 고친 관경이 파일에 · 빈 자리에 놓은 절점도 · 알림의 수 = 파일의 수
                static List<string[]> RowsOf(string text, params string[] secs)
                {
                    var rows = new List<string[]>();
                    string sec = "";
                    foreach (string raw in text.Split('\n'))
                    {
                        string l = raw.Trim();
                        if (l.StartsWith('[')) { sec = l.ToUpperInvariant(); continue; }
                        if (l.Length > 0 && !l.StartsWith(';') && secs.Contains(sec)) rows.Add(l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
                    }
                    return rows;
                }
                static double Num(string s) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
                static double DiaOf(string text, string id) => RowsOf(text, "[PIPES]").FirstOrDefault(r => r.Length > 4 && r[0] == id) is { } row ? Num(row[4]) : double.NaN;
                string pidV = EpaDockLink.Cur!.Links.First(l => l.Kind == "Pipe").Id;
                var outV = new List<string>();
                string secV = "";
                foreach (string line in File.ReadAllText(sentInp, enc).Replace("\r\n", "\n").Split('\n'))
                {
                    if (line.TrimStart().StartsWith('[')) secV = line.Trim().ToUpperInvariant();
                    var t = line.Split('\t');
                    if (secV == "[PIPES]" && t.Length > 4 && t[0].Trim() == pidV) { t[4] = "123"; outV.Add(string.Join("\t", t)); continue; }
                    outV.Add(line);
                }
                string exV = EpaDockLink.ExportPath()!;
                File.WriteAllText(exV, string.Join("\r\n", outV), enc);
                EpaDockLink.PutPull(exV);
                cmd.EpaDockPull();
                bool valueOnly = EpaDockLink.Cur!.Token == tok1 && DiaOf(File.ReadAllText(sentInp, enc), pidV) != 123;      // 다시 안 보냄 · 보낸 INP 는 옛 관경
                var pv = HydroOps.Load(db, saveSynced: false);
                pv.Loose.Add(Q(20300, 20300));      // 빈 자리에 놓은 절점(관은 나중에) — 연동 중 보내기는 넣음
                HydroOps.Save(db, pv);
                Go(cmd.EpaDockSave, A(("path", inp)));
                string saved2 = File.Exists(inp) ? File.ReadAllText(inp, enc) : "";
                string say2s = last();
                double diaV = DiaOf(saved2, pidV);
                bool looseIn = RowsOf(saved2, "[COORDINATES]").Any(t => t.Length >= 3 && Math.Abs(Num(t[1]) - 20300) < 0.01 && Math.Abs(Num(t[2]) - 20300) < 0.01);
                int nNodes = RowsOf(saved2, "[JUNCTIONS]", "[RESERVOIRS]", "[TANKS]").Count, nLinks = RowsOf(saved2, "[PIPES]", "[PUMPS]", "[VALVES]").Count;
                var mc = System.Text.RegularExpressions.Regex.Match(say2s, @"절점 ([\d,]+) · 관 ([\d,]+)");
                bool counts = mc.Success && int.Parse(mc.Groups[1].Value.Replace(",", "")) == nNodes && int.Parse(mc.Groups[2].Value.Replace(",", "")) == nLinks;
                pv = HydroOps.Load(db, saveSynced: false);
                pv.Loose.RemoveAll(q => Math.Abs(q.X - 20300) < 0.01 && Math.Abs(q.Y - 20300) < 0.01);
                HydroOps.Save(db, pv);
                Check("㊻ [INP 저장 · 받은 값] EPANET 에서 값만 받은 뒤(다시 안 보냄) 저장 = 고친 관경이 파일에 · 연동 중 보내기와 같은 규칙(빈 자리 절점까지) · 알림의 수 = 파일의 수",
                    valueOnly && diaV == 123 && looseIn && counts && say2s.Contains("보내기와 같은 규칙") && EpaDockLink.Cur!.Token == tok1,
                    $"값만 받음 {valueOnly} · 관 {pidV} 관경 {diaV} · 빈 자리 절점 {looseIn} · 파일 절점 {nNodes} · 관 {nLinks} · «{say2s}»");
                // ★[칸 재검토 3차 2 · 3] 지도 위 글(Labels)도 저장 파일에(보내기와 한 벌 — EpaDockLink.InpBody) ·
                //   설계 평면선 OD 에서 막 고친 조도(보내기가 아직 안 받음)도 이 파일에만 얹음(OD 기준 · 관 자료는 그대로 — 받기는 다음 보내기)
                //   (화면 없는 시험엔 객체 자료(OD)가 없어 OD 읽기를 시험 사전으로 대신 — 공용 ㊺ F1 과 같은 길)
                var pl = HydroOps.Load(db, saveSynced: false);
                pl.Labels.Add(new EpaLabel { Text = "시험글", X = 20050, Y = 20020 });
                HydroOps.Save(db, pl);
                var aIds = EpaDockLink.Cur!.Links.Where(l => l.Handle == hA && l.Kind == "Pipe").Select(l => l.Id).ToList();
                var odNow = new Dictionary<string, string[]>();
                EpaDockLink.OdReadForTest = (_, ids) => ids.Where(i => odNow.ContainsKey(i.Handle.ToString())).ToDictionary(i => i, i => (string[])odNow[i.Handle.ToString()].Clone());
                string saved3 = "", say3 = "";
                double roughOd = double.NaN;
                bool baseKept = false, dataKept = false;
                try
                {
                    var row = Enumerable.Repeat("", EpaOd.ColEndP + 1).ToArray();
                    row[EpaOd.ColRough] = "110";
                    EpaDockLink.OdBaseForTest.Clear();
                    EpaDockLink.OdBaseForTest[hA] = row;
                    odNow[hA] = (string[])row.Clone();
                    odNow[hA][EpaOd.ColRough] = "137";      // 사람이 OD 를 고침(아직 안 보냄)
                    Go(cmd.EpaDockSave, A(("path", inp)));
                    saved3 = File.Exists(inp) ? File.ReadAllText(inp, enc) : "";
                    say3 = last();
                    var rs = RowsOf(saved3, "[PIPES]").Where(t => t.Length > 5 && aIds.Contains(t[0])).Select(t => Num(t[5])).ToList();
                    roughOd = rs.Count > 0 && rs.All(r => r == 137) ? 137 : rs.FirstOrDefault(double.NaN);
                    baseKept = EpaDockLink.OdBaseForTest.TryGetValue(hA, out var bk) && bk[EpaOd.ColRough] == "110";
                    dataKept = !HydroOps.Load(db, saveSynced: false).Edits.Pipes.Values.Any(e => e.Rough == 137);
                }
                finally { EpaDockLink.OdReadForTest = null; EpaDockLink.OdBaseForTest.Clear(); }
                bool labelIn = saved3.Contains("[LABELS]") && saved3.Contains("\"시험글\"") && RowsOf(saved3, "[LABELS]").Any(t => t.Length >= 3 && Math.Abs(Num(t[0]) - 20050) < 0.01 && Math.Abs(Num(t[1]) - 20020) < 0.01);
                pl = HydroOps.Load(db, saveSynced: false);
                pl.Labels.RemoveAll(l => l.Text == "시험글");
                HydroOps.Save(db, pl);
                Check("㊻ [INP 저장 · 지도 위 글 · OD] 지도 위 글이 파일에(보내기와 한 벌) · OD 에서 막 고친 조도(137)가 파일에 · OD 기준 · 관 자료는 그대로(받기는 다음 보내기)",
                    labelIn && aIds.Count > 0 && roughOd == 137 && baseKept && dataKept && say3.Contains("OD 에서 고친 값 1칸"),
                    $"지도 위 글 {labelIn} · 관 {string.Join(",", aIds)} 조도 {roughOd} · OD 기준 그대로 {baseKept} · 관 자료 그대로 {dataKept} · «{say3}»");

                // ⑫ 화면에서만 하는 것 — 작성기 창 · 위성지도 받기는 알림만(화면 없는 Civil)
                Go(cmd.EpaDockPrep);
                string prep = last();
                Go(cmd.EpaDockBack);
                string mapR = EpaDockTools.MapRange((1, 2, 3.5, 4));      // ★[검토 0.71 I] 위성지도 범위 = 월드 좌표(«*»)
                Check("㊻ [수요 넣기] DHEPADOCKPREP · [위성지도] DHEPADOCKBACK — 화면 없는 Civil 은 알림만(창 · 지도 부품은 화면에서) · 위성지도 범위는 월드 좌표(«*x,y»)",
                    prep.Contains("화면에서만") && (last().Contains("관망 범위") || last().Contains("지움")) && mapR == "*1,2 *3.5,4", $"«{prep}» · «{last()}» · 범위 «{mapR}»");

                // ⑬ 결과 지우기 = 결과 그림 + 범례
                new Commands.PipeCommands().EpaDockClear();
                Check("㊻ [결과 지우기] DHEPADOCKCLEAR — 결과 그림 · 범례 모두",
                    CivilUtil.GroupCount(db, EpaDockLink.Group) == 0 && CivilUtil.GroupCount(db, EpaDockTools.LegendGroup) == 0 && !EpaDockTools.LegendOn(doc),
                    $"결과 {CivilUtil.GroupCount(db, EpaDockLink.Group)} · 범례 {CivilUtil.GroupCount(db, EpaDockTools.LegendGroup)}");
            }
            finally
            {
                EpaDockLink.SetLinked(false);
                try { EpaDockLink.ClearResults(db); EpaDockTools.ClearLegend(db); } catch { }
                EpaDockLink.Forget();
                HydroOps.Save(db, before);
            }
        });
    }
}
