using System.Buffers.Binary;
using System.Text;
using DH.Pipe.Core.Export;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>SHP 읽기(JACK 1130 «지장물은 shp으로 가져오기») — 손으로 쓴 작은 파일을 되읽는다(선 둘 · 칸 둘 · 한글 값).</summary>
public class ShapeFileTests
{
    static void Be(BinaryWriter w, int v) => w.Write(BinaryPrimitives.ReverseEndianness(v));

    static string Write(bool z)
    {
        string dir = Path.Combine(Path.GetTempPath(), "dhpipe_shp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string shp = Path.Combine(dir, "pipe.shp");
        var lines = new[] { new[] { (10.0, 20.0, 5.5), (30.0, 40.0, 5.0) }, new[] { (0.0, 0.0, 1.0), (5.0, 5.0, 1.0), (9.0, 2.0, 1.0) } };
        using (var w = new BinaryWriter(File.Create(shp)))
        {
            Be(w, 9994); for (int i = 0; i < 5; i++) w.Write(0); Be(w, 0); w.Write(1000); w.Write(z ? 13 : 3);
            w.Write(0.0); w.Write(0.0); w.Write(30.0); w.Write(40.0); for (int i = 0; i < 4; i++) w.Write(0.0);
            int no = 1;
            foreach (var ln in lines)
            {
                int bytes = 4 + 32 + 4 + 4 + 4 + 16 * ln.Length + (z ? 16 + 8 * ln.Length : 0);
                Be(w, no++); Be(w, bytes / 2);
                w.Write(z ? 13 : 3); for (int i = 0; i < 4; i++) w.Write(0.0);
                w.Write(1); w.Write(ln.Length); w.Write(0);
                foreach (var p in ln) { w.Write(p.Item1); w.Write(p.Item2); }
                if (z) { w.Write(0.0); w.Write(9.0); foreach (var p in ln) w.Write(p.Item3); }
            }
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var kr = Encoding.GetEncoding(949);
        using (var w = new BinaryWriter(File.Create(Path.ChangeExtension(shp, ".dbf"))))
        {
            (string Name, int Len)[] f = { ("관경", 6), ("KIND", 10) };
            int recLen = 1 + f.Sum(x => x.Len), headLen = 32 + 32 * f.Length + 1;
            w.Write((byte)3); w.Write(new byte[3]); w.Write(2); w.Write((ushort)headLen); w.Write((ushort)recLen); w.Write(new byte[20]);
            foreach (var (name, len) in f)
            {
                var nb = new byte[11]; var src = kr.GetBytes(name); Array.Copy(src, nb, Math.Min(src.Length, 10));
                w.Write(nb); w.Write((byte)'C'); w.Write(new byte[4]); w.Write((byte)len); w.Write(new byte[15]);
            }
            w.Write((byte)0x0D);
            foreach (var (a, b) in new[] { ("300", "상수"), ("1,200", "하수") })
            {
                w.Write((byte)' ');
                w.Write(kr.GetBytes(a.PadRight(6))); var kb = kr.GetBytes(b); w.Write(kb); w.Write(Enumerable.Repeat((byte)' ', 10 - kb.Length).ToArray());
            }
        }
        return shp;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 선과_속성을_읽는다(bool z)
    {
        string shp = Write(z);
        try
        {
            Assert.Equal(new[] { "관경", "KIND" }, ShapeFile.ReadFields(shp));
            var sf = ShapeFile.Read(shp);
            Assert.True(sf.IsLine);
            Assert.Equal(2, sf.Records.Count);
            Assert.Equal(0, sf.Skipped);
            Assert.Equal(3, sf.Records[1].Parts[0].Count);
            Assert.Equal((30.0, 40.0), (sf.Records[0].Parts[0][1].X, sf.Records[0].Parts[0][1].Y));
            Assert.Equal(z ? 5.5 : 0.0, sf.Records[0].Parts[0][0].Z);
            Assert.Equal(z, sf.Records[0].HasZ);
            Assert.Equal("상수", sf.Records[0].Attr[1]);
            Assert.Equal(300.0, sf.Number(sf.Records[0], "관경"));
            Assert.Equal(1200.0, sf.Number(sf.Records[1], "관경"));
            Assert.Null(sf.Number(sf.Records[1], "없는칸"));
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(shp)!, true); } catch { } }
    }
}
