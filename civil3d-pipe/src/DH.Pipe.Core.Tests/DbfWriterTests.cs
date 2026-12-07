using System.Text;
using DH.Pipe.Core.Export;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class DbfWriterTests
{
    /// <summary>JACK 1207 — 속성편집기 표를 DBF 파일로: 열 이름 · 종류 · 값이 그대로 읽히는가.</summary>
    [Fact]
    public void 표를_DBF로_쓰고_다시_읽으면_같다()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var kr = Encoding.GetEncoding(949);
        string dir = Path.Combine(Path.GetTempPath(), "dhdbf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "t.dbf");
            var heads = new[] { "번호", "구경", "관재질", "길이 m", "관리번호", "아주긴열이름입니다요", "아주긴열이름입니다만" };
            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "1", "250", "PFP", "3.6", "0012", "가", "나" },
                new[] { "2", "", "덕타일주철관", "481.25", "PL26900", "", "" },
            };
            var f = DbfWriter.Write(path, heads, rows);
            Assert.Equal(new[] { 'N', 'N', 'C', 'N', 'C', 'C', 'C' }, f.Select(x => x.Type).ToArray());
            Assert.Equal("길이_m", f[3].Name);
            Assert.Equal(2, f[3].Decimals);
            Assert.All(f, x => Assert.True(kr.GetByteCount(x.Name) <= 10));
            Assert.Equal(f.Count, f.Select(x => x.Name).Distinct().Count());      // 잘려서 겹친 이름은 번호로 가름
            Assert.Equal(f.Select(x => x.Name).ToList(), ShapeFile.ReadFields(Path.ChangeExtension(path, ".shp")));

            var b = File.ReadAllBytes(path);
            int n = BitConverter.ToInt32(b, 4), headLen = BitConverter.ToInt16(b, 8), recLen = BitConverter.ToInt16(b, 10);
            Assert.Equal(2, n);
            Assert.Equal(1 + f.Sum(x => x.Width), recLen);
            Assert.Equal(headLen + n * recLen + 1, b.Length);
            string Cell(int row, int col)
            {
                int at = headLen + row * recLen + 1 + f.Take(col).Sum(x => x.Width);
                return kr.GetString(b, at, f[col].Width).Trim();
            }
            Assert.Equal("250", Cell(0, 1));
            Assert.Equal("", Cell(1, 1));                 // 빈 숫자 칸 = 빈칸(0 이 아님)
            Assert.Equal("덕타일주철관", Cell(1, 2));
            Assert.Equal("3.60", Cell(0, 3));
            Assert.Equal("0012", Cell(0, 4));             // 앞의 0 은 글로 지킴
            Assert.Equal("CP949", File.ReadAllText(Path.ChangeExtension(path, ".cpg")));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
