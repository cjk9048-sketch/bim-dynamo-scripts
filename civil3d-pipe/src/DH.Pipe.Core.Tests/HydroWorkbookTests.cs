using ClosedXML.Excel;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>JACK 1206 도킹 칸 [수리계산서 엑셀] — 요약 · 절점 · 관 · 펌프 · 밸브 시트와 판정.</summary>
public class HydroWorkbookTests
{
    private const string Inp = @"[TITLE]
DH Pipe

[JUNCTIONS]
N1	100	10
N2	98	0

[RESERVOIRS]
R1	150

[PIPES]
P1	R1	N1	120	300	130	0	Open
P2	N1	N2	80	200	130	0	Open

[VALVES]
V1	N2	N1	200	PRV	30	0

[OPTIONS]
Units	LPS

[END]
";

    /// <summary>★[검토 0.71 J] 값은 그대로(작은 유량 · 손실이 0 이 되지 않게) · 자리는 서식으로.</summary>
    [Fact]
    public void 작은_값도_그대로_자리는_서식으로()
    {
        var net = EpaDockInp.Read(Inp);
        var res = new HydroResult { Ok = true };
        res.Pipes["P1"] = new HydroResult.PipeOut(0.0004, 0.00012, 0.0003);
        string path = Path.Combine(Path.GetTempPath(), "dhpipe-hydrowb-" + Guid.NewGuid().ToString("N")[..8] + ".xlsx");
        try
        {
            HydroWorkbook.Write(new HydroWorkbook.Input { Net = net, Res = res, Criteria = new HydroCriteria(), Verdicts = EpaDockInp.Judge(net, res, new HydroCriteria()) }, path);
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet("관");
            int flowCol = ws.Row(3).CellsUsed().First(c => c.GetString().StartsWith("유량")).Address.ColumnNumber;
            int row = ws.Column(1).CellsUsed().First(c => c.GetString() == "P1").Address.RowNumber;
            var cell = ws.Cell(row, flowCol);
            Assert.Equal(0.0004, cell.GetValue<double>(), 12);
            Assert.Equal("#,##0.00#", cell.Style.NumberFormat.Format);
        }
        finally { try { File.Delete(path); } catch { } }
    }

    [Fact]
    public void 시트_값_판정()
    {
        var net = EpaDockInp.Read(Inp);
        var res = new HydroResult { Ok = true };
        res.Nodes["N1"] = new HydroResult.NodeOut(140, 40, 10);
        res.Nodes["N2"] = new HydroResult.NodeOut(108, 10, 0);
        res.Nodes["R1"] = new HydroResult.NodeOut(150, 0, -10);
        res.Pipes["P1"] = new HydroResult.PipeOut(10, 0.14, 1.2);
        res.Pipes["P2"] = new HydroResult.PipeOut(-120, 3.8, 6.4);
        res.Pipes["V1"] = new HydroResult.PipeOut(0, 0, 0, Status: 2);
        var cr = new HydroCriteria();
        var verdicts = EpaDockInp.Judge(net, res, cr);
        string path = Path.Combine(Path.GetTempPath(), "dhpipe-hydrowb-" + Guid.NewGuid().ToString("N")[..8] + ".xlsx");
        try
        {
            HydroWorkbook.Write(new HydroWorkbook.Input { Title = "수리계산서", Drawing = "시험.dwg", Time = "정상 상태", Net = net, Res = res, Criteria = cr, Verdicts = verdicts }, path);
            using var wb = new XLWorkbook(path);
            Assert.Equal(new[] { "요약", "절점", "관", "펌프 · 밸브" }, wb.Worksheets.Select(w => w.Name).ToArray());
            var sum = wb.Worksheet("요약");
            int Row(string k) => sum.Column(1).CellsUsed().First(c => c.GetString() == k).Address.RowNumber;
            Assert.Equal(1, sum.Cell(Row("압력 부족"), 2).GetValue<int>());      // N2 10 m < 15
            Assert.Equal(1, sum.Cell(Row("유속 초과"), 2).GetValue<int>());      // P2 3.8 > 3.0
            Assert.Equal("LPS", sum.Cell(Row("유량 단위"), 2).GetString());
            var nodes = wb.Worksheet("절점");
            Assert.Equal("ID", nodes.Cell(3, 1).GetString());
            var n2 = nodes.Column(1).CellsUsed().First(c => c.GetString() == "N2").Address.RowNumber;
            Assert.Equal(10, nodes.Cell(n2, 6).GetValue<double>(), 6);
            Assert.Equal("부적합", nodes.Cell(n2, 7).GetString());
            Assert.Contains("최소 15", nodes.Cell(n2, 8).GetString());
            var r1 = nodes.Column(1).CellsUsed().First(c => c.GetString() == "R1").Address.RowNumber;
            Assert.Equal("배수지", nodes.Cell(r1, 2).GetString());
            var pipes = wb.Worksheet("관");
            var p2 = pipes.Column(1).CellsUsed().First(c => c.GetString() == "P2").Address.RowNumber;
            Assert.Equal(-120, pipes.Cell(p2, 7).GetValue<double>(), 6);
            Assert.Equal(3.8, pipes.Cell(p2, 8).GetValue<double>(), 6);
            Assert.Equal(80, pipes.Cell(p2, 10).GetValue<double>(), 6);      // 6.4 m / 80 m × 1000
            Assert.Equal("부적합", pipes.Cell(p2, 12).GetString());
            var p1 = pipes.Column(1).CellsUsed().First(c => c.GetString() == "P1").Address.RowNumber;
            Assert.Equal("적합", pipes.Cell(p1, 12).GetString());
            var sp = wb.Worksheet("펌프 · 밸브");
            Assert.Equal("V1", sp.Cell(4, 1).GetString());
            Assert.Equal("밸브", sp.Cell(4, 2).GetString());
            Assert.Equal("PRV", sp.Cell(4, 3).GetString());
            Assert.Equal("Closed", sp.Cell(4, 6).GetString());
        }
        finally { try { File.Delete(path); } catch { } }
    }
}
