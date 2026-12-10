using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>[JACK 1210] 사용량 엑셀 — 시트 목록 · 불일치 줄(표에는 있는데 계량기에 없는 수용가번호).</summary>
public class UsageSheetTests
{
    [Fact]
    public void 엑셀의_모든_시트를_이름과_함께_읽는다()
    {
        string path = Path.Combine(Path.GetTempPath(), "dhpipe_usage_" + Path.GetRandomFileName() + ".xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var a = wb.AddWorksheet("4월");
                a.Cell(1, 1).Value = "수용가번호"; a.Cell(1, 2).Value = "사용량";
                a.Cell(2, 1).Value = "A-1"; a.Cell(2, 2).Value = 30;
                var b = wb.AddWorksheet("5월");
                b.Cell(1, 1).Value = "수용가번호"; b.Cell(1, 2).Value = "사용량";
                b.Cell(2, 1).Value = "A-1"; b.Cell(2, 2).Value = 62;
                b.Cell(3, 1).Value = "A-2"; b.Cell(3, 2).Value = 31;
                wb.SaveAs(path);
            }
            var sheets = NetImport.ReadSheets(path);
            Assert.Equal(new[] { "4월", "5월" }, sheets.Select(s => s.Name).ToArray());
            Assert.Equal(2, sheets[0].Rows.Count);
            Assert.Equal(3, sheets[1].Rows.Count);
            Assert.Equal("62", sheets[1].Rows[1][1]);
            Assert.Equal(NetImport.ReadTable(path).Count, sheets[0].Rows.Count);      // 첫 시트 = 전의 읽기와 같음
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 불일치는_표에만_있는_번호의_줄이고_계량기만_있는_것은_아니다()
    {
        var rows = new List<string[]>
        {
            new[] { "요금자료", "" },
            new[] { "수용가번호", "사용량" },
            new[] { "A-1", "30" },
            new[] { "B-9", "12" },      // 계량기에 없음 → 불일치
            new[] { "", "5" },          // 번호 없는 줄은 뺌
            new[] { "A-2.0", "40" },
        };
        var meters = new List<RawMeter> { new() { Key = "A-1" }, new() { Key = "A-2.0" }, new() { Key = "Z-7" } };      // Z-7 = 표에 없는 계량기(그냥 넘어감)
        Assert.Equal(new[] { 3 }, NetImport.UnmatchedRows(meters, rows, "수용가번호").ToArray());
        Assert.Empty(NetImport.UnmatchedRows(meters, rows, "없는 칸"));
    }
}
