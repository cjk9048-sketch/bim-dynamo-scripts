using ClosedXML.Excel;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Core.Export;

/// <summary>
/// ★[JACK 1206 «EPANET과 캐드 연동사이에서 할수있는 기능들을 도킹팝업창에 버튼으로»] 수리계산서 엑셀 — EPANET 해석 결과(보낸 INP + 결과)를 표로:
/// 요약(기준 · 시각 · 개수 · 부적합) · 절점(표고 · 수요 · 수두 · 압력 · 판정) · 관(시점 · 종점 · 길이 · 관경 · 조도 · 유량 · 유속 · 손실 · 동수경사 · 판정) · 펌프 · 밸브.
/// 판정은 도면 색과 같은 규칙(EpaDockInp.Judge).
/// </summary>
public static class HydroWorkbook
{
    public sealed class Input
    {
        public string Title { get; set; } = "수리계산서";
        public string Drawing { get; set; } = "";
        public string Made { get; set; } = "";
        /// <summary>표에 담은 시각(«가장 나쁜 값(24시각)» · «3:00» · «정상 상태»).</summary>
        public string Time { get; set; } = "";
        public EpaDockInp.Data Net { get; set; } = new();
        public HydroResult Res { get; set; } = new();
        public HydroCriteria Criteria { get; set; } = new();
        public List<HydroCriteria.Verdict> Verdicts { get; set; } = new();
    }

    public static void Write(Input a, string path)
    {
        using var wb = new XLWorkbook();
        var why = new Dictionary<string, HydroCriteria.Verdict>();
        foreach (var v in a.Verdicts) why[(v.IsPipe ? "L:" : "N:") + v.Id] = v;
        Summary(wb, a);
        Nodes(wb, a, why);
        Pipes(wb, a, why);
        Specials(wb, a);
        wb.SaveAs(path);
    }

    private static IXLWorksheet Sheet(XLWorkbook wb, string name, string title, Input a)
    {
        var ws = wb.AddWorksheet(name);
        ws.Style.Font.FontName = "맑은 고딕";
        ws.Style.Font.FontSize = 10;
        ws.Cell(1, 1).Value = $"{a.Title} — {title}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        return ws;
    }

    private static void Head(IXLRange r)
    {
        r.Style.Font.Bold = true;
        r.Style.Fill.BackgroundColor = XLColor.FromArgb(230, 236, 245);
        r.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        r.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        r.Style.Alignment.WrapText = true;
    }

    private static void Box(IXLRange r)
    {
        r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        r.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
    }

    /// <summary>머리 줄(3행) · 값 줄 · 테두리 · 폭.</summary>
    private static int Table(IXLWorksheet ws, string[] heads, List<object?[]> rows, int bad = -1)
    {
        const int r0 = 3;
        for (int c = 0; c < heads.Length; c++) ws.Cell(r0, c + 1).Value = heads[c];
        Head(ws.Range(r0, 1, r0, heads.Length));
        int row = r0 + 1;
        foreach (var v in rows)
        {
            for (int c = 0; c < v.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                switch (v[c])
                {
                    case null: break;
                    case double d: cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.00#"; break;      // 값은 그대로 · 자리는 서식으로(0.0004 같은 작은 유량 · 손실이 0 이 되지 않게 — 검토 0.71 J)
                    case int n: cell.Value = n; break;
                    case string s: cell.Value = s; break;
                    default: cell.Value = v[c]!.ToString(); break;
                }
            }
            if (bad >= 0 && v[bad] is string j && j == "부적합") ws.Range(row, 1, row, heads.Length).Style.Font.FontColor = XLColor.FromArgb(176, 48, 40);
            row++;
        }
        if (row > r0 + 1) Box(ws.Range(r0, 1, row - 1, heads.Length));
        ws.SheetView.FreezeRows(r0);
        // 폭은 정해서 준다(글꼴 재기는 PC 마다 글꼴이 달라 흔들림 — 사유 칸만 넓게)
        for (int c = 1; c <= heads.Length; c++) ws.Column(c).Width = heads[c - 1] == "사유" ? 34 : c == 1 ? 14 : 12;
        return row - r0 - 1;
    }

    private static string Judge(Dictionary<string, HydroCriteria.Verdict> why, string key, out string reason)
    {
        reason = "";
        if (!why.TryGetValue(key, out var v)) return "";
        reason = v.Why;
        return v.Ok ? "적합" : v.Why == "결과 없음" ? "결과 없음" : "부적합";
    }

    // ---------------------------------------------------------------- 요약
    private static void Summary(XLWorkbook wb, Input a)
    {
        var ws = Sheet(wb, "요약", "요약", a);
        var c = a.Criteria;
        int lowP = 0, highP = 0, fastV = 0, slowV = 0, grad = 0, none = 0;
        foreach (var v in a.Verdicts.Where(v => !v.Ok))
        {
            if (v.Why == "결과 없음") none++;
            else if (v.Why.StartsWith("압력") && v.Why.Contains("최소")) lowP++;
            else if (v.Why.StartsWith("압력")) highP++;
            else if (v.Why.StartsWith("유속") && v.Why.Contains("최대")) fastV++;
            else if (v.Why.StartsWith("유속")) slowV++;
            else grad++;
        }
        var rows = new List<(string, object?)>
        {
            ("도면", a.Drawing), ("만든 때", a.Made), ("시각", a.Time), ("유량 단위", a.Net.Units),
            ("절점(Junction)", a.Net.Junctions.Count), ("배수지(Reservoir)", a.Net.Reservoirs.Count), ("탱크(Tank)", a.Net.Tanks.Count),
            ("관(Pipe)", a.Net.Pipes.Count), ("펌프(Pump)", a.Net.Pumps.Count), ("밸브(Valve)", a.Net.Valves.Count),
            ("기준 — 최소 압력(m)", c.MinPressure), ("기준 — 최대 압력(m)", c.MaxPressure), ("기준 — 최대 유속(m/s)", c.MaxVelocity),
            ("기준 — 최소 유속(m/s · 0 = 안 봄)", c.MinVelocity), ("기준 — 허용 동수경사(m/km · 0 = 안 봄)", c.MaxGradient),
            ("압력 부족", lowP), ("압력 초과", highP), ("유속 초과", fastV), ("유속 부족", slowV), ("동수경사 초과", grad), ("결과 없음", none),
        };
        ws.Cell(3, 1).Value = "항목"; ws.Cell(3, 2).Value = "값";
        Head(ws.Range(3, 1, 3, 2));
        int r = 4;
        foreach (var (k, v) in rows)
        {
            ws.Cell(r, 1).Value = k;
            switch (v)
            {
                case int n: ws.Cell(r, 2).Value = n; break;
                case double d: ws.Cell(r, 2).Value = d; break;
                default: ws.Cell(r, 2).Value = v?.ToString() ?? ""; break;
            }
            r++;
        }
        Box(ws.Range(3, 1, r - 1, 2));
        ws.Column(1).Width = 34; ws.Column(2).Width = 40;
    }

    // ---------------------------------------------------------------- 절점
    private static void Nodes(XLWorkbook wb, Input a, Dictionary<string, HydroCriteria.Verdict> why)
    {
        var ws = Sheet(wb, "절점", "절점(수두 · 압력)", a);
        var rows = new List<object?[]>();
        foreach (string id in a.Net.NodeIds)
        {
            string kind = a.Net.Junctions.ContainsKey(id) ? "절점" : a.Net.Tanks.Contains(id) ? "탱크" : "배수지";
            double? elev = a.Net.Junctions.TryGetValue(id, out var j) ? j.Elev : null;
            double? head = null, pres = null, dem = null;
            if (a.Res.Nodes.TryGetValue(id, out var o)) { head = o.Head; pres = o.Pressure; dem = o.Demand; }
            else if (j != null) dem = j.Demand;
            string jd = Judge(why, "N:" + id, out string reason);
            rows.Add(new object?[] { id, kind, elev, dem, head, pres, jd, reason });
        }
        Table(ws, new[] { "ID", "종류", "표고(m)", $"수요({a.Net.Units})", "수두(m)", "압력(m)", "판정", "사유" }, rows, 6);
    }

    // ---------------------------------------------------------------- 관
    private static void Pipes(XLWorkbook wb, Input a, Dictionary<string, HydroCriteria.Verdict> why)
    {
        var ws = Sheet(wb, "관", "관(유량 · 유속 · 손실)", a);
        var rows = new List<object?[]>();
        foreach (var p in a.Net.Pipes.Values)
        {
            double? q = null, v = null, hl = null, g = null;
            if (a.Res.Pipes.TryGetValue(p.Id, out var o))
            {
                q = o.Flow; v = Math.Abs(o.Velocity); hl = Math.Abs(o.Headloss);
                g = p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : null;
            }
            string jd = Judge(why, "L:" + p.Id, out string reason);
            rows.Add(new object?[] { p.Id, p.N1, p.N2, p.Length, p.Dia, p.Rough, q, v, hl, g, p.Status, jd, reason });
        }
        Table(ws, new[] { "ID", "시점", "종점", "길이(m)", "관경(mm)", "조도", $"유량({a.Net.Units})", "유속(m/s)", "손실 수두(m)", "동수경사(m/km)", "상태", "판정", "사유" }, rows, 11);
    }

    // ---------------------------------------------------------------- 펌프 · 밸브
    private static void Specials(XLWorkbook wb, Input a)
    {
        var ids = a.Net.Pumps.Concat(a.Net.Valves).ToList();
        if (ids.Count == 0) return;
        var ws = Sheet(wb, "펌프 · 밸브", "펌프 · 밸브", a);
        var rows = new List<object?[]>();
        foreach (string id in ids)
        {
            string kind = a.Net.Pumps.Contains(id) ? "펌프" : "밸브";
            string type = a.Net.Specials.TryGetValue(id, out var sp) && sp.Props.TryGetValue("Type", out string? t) ? t : "";
            double? q = null, hl = null;
            string st = "";
            if (a.Res.Pipes.TryGetValue(id, out var o)) { q = o.Flow; hl = o.Headloss; st = HydroResult.StatusText(o.Status); }
            rows.Add(new object?[] { id, kind, type, q, hl, st });
        }
        Table(ws, new[] { "ID", "종류", "형식", $"유량({a.Net.Units})", "수두(m · 펌프 = 올림 −)", "상태" }, rows);
    }
}
