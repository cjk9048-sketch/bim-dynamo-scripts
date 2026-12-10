using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class ShpWriterTests
{
    private static string Tmp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "dhpipe-shpwriter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    [Fact]
    public void 선_SHP_를_쓰고_다시_읽으면_도형과_속성이_같은_줄에_있다()
    {
        string path = Tmp("관.shp");
        var shapes = new List<IReadOnlyList<P2>>
        {
            new[] { new P2(200000.5, 500000.25), new P2(200010, 500000), new P2(200020, 500030) },
            new[] { new P2(200100, 500100), new P2(200150, 500100) },
        };
        var rows = new List<IReadOnlyList<string>> { new[] { "150", "DCIP", "P00001" }, new[] { "", "PE", "P00002" } };
        ShpWriter.Write(path, false, shapes, new[] { "구경", "관재질", "관리번호" }, rows);
        Assert.True(File.Exists(Path.ChangeExtension(path, ".shx")) && File.Exists(Path.ChangeExtension(path, ".dbf")));
        // .shx 길이 = 머리 100 + 줄마다 8
        Assert.Equal(100 + 8 * 2, new FileInfo(Path.ChangeExtension(path, ".shx")).Length);
        var back = ShapeFile.Read(path);
        Assert.True(back.IsLine);
        Assert.Equal(2, back.Records.Count);
        Assert.Equal(new[] { "구경", "관재질", "관리번호" }, back.Fields);
        Assert.Equal(3, back.Records[0].Parts[0].Count);
        Assert.Equal((200000.5, 500000.25), (back.Records[0].Parts[0][0].X, back.Records[0].Parts[0][0].Y));
        Assert.Equal((200150.0, 500100.0), (back.Records[1].Parts[0][1].X, back.Records[1].Parts[0][1].Y));
        Assert.Equal("DCIP", back.Records[0].Attr[1].Trim());
        Assert.Equal("P00002", back.Records[1].Attr[2].Trim());
        Assert.Equal("", back.Records[1].Attr[0].Trim());
        Assert.Equal(200000.5, back.MinX, 9); Assert.Equal(500100, back.MaxY, 9);
    }

    [Fact]
    public void 관을_나누면_뒤_토막이_속성을_물려받고_관리번호는_원래번호_n()
    {
        var net = new DH.Pipe.Core.Hydro.RawNet();
        var a = new DH.Pipe.Core.Hydro.RawPipe { Pts = new List<P2> { new(0, 0), new(100, 0) }, DiaMm = 150, Source = "SHP:7" };
        a.Props["DBF:관재질"] = "DCIP"; a.Props[DH.Pipe.Core.Hydro.NetRepair.IdKey] = "P00007"; a.Props["MinorLoss"] = "0.5";
        net.Pipes.Add(a);
        Assert.True(DH.Pipe.Core.Hydro.NetRepair.SplitAt(net, 0, new P2(40, 0), 0.01));
        Assert.Equal(2, net.Pipes.Count);
        var tail = net.Pipes[1];
        Assert.Equal("P00007", net.Pipes[0].Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]);      // 앞 토막 = 원래 번호
        Assert.Equal("P00007_1", tail.Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]);
        Assert.Equal("DCIP", tail.Props["DBF:관재질"]);
        Assert.False(tail.Props.ContainsKey("MinorLoss"));                                    // EPANET 값은 여기서 안 옮김
        Assert.Equal("SHP:7", tail.Source);
        // 뒤 토막(_1)을 또 나누면 _1_1 이 아니라 _2
        Assert.True(DH.Pipe.Core.Hydro.NetRepair.SplitAt(net, 1, new P2(70, 0), 0.01));
        Assert.Equal("P00007_1", net.Pipes[1].Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]);
        Assert.Equal("P00007_2", net.Pipes[2].Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]);
        // 앞 토막을 또 나누면 다음 빈 번호 _3
        Assert.True(DH.Pipe.Core.Hydro.NetRepair.SplitAt(net, 0, new P2(20, 0), 0.01));
        Assert.Equal("P00007_3", net.Pipes[3].Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]);
        Assert.Equal(4, net.Pipes.Select(q => q.Props[DH.Pipe.Core.Hydro.NetRepair.IdKey]).Distinct().Count());
    }

    [Fact]
    public void 점_SHP_를_쓰고_다시_읽는다_수가_다르면_거절()
    {
        string path = Tmp("계량기.shp");
        var shapes = new List<IReadOnlyList<P2>> { new[] { new P2(1, 2) }, new[] { new P2(3, 4) }, new[] { new P2(5, 6) } };
        var rows = new List<IReadOnlyList<string>> { new[] { "0012" }, new[] { "0013" }, new[] { "0014" } };
        ShpWriter.Write(path, true, shapes, new[] { "수용가번호" }, rows);
        var back = ShapeFile.Read(path);
        Assert.False(back.IsLine);
        Assert.Equal(3, back.Records.Count);
        Assert.Equal((5.0, 6.0), (back.Records[2].Parts[0][0].X, back.Records[2].Parts[0][0].Y));
        Assert.Equal("0013", back.Records[1].Attr[0].Trim());      // 앞의 0 을 잃지 않음
        Assert.Throws<ArgumentException>(() => ShpWriter.Write(path, true, shapes, new[] { "수용가번호" }, rows.Take(2).ToList()));
        Assert.Throws<ArgumentException>(() => ShpWriter.Write(path, false, shapes, new[] { "수용가번호" }, rows));      // 선인데 점 하나
    }
}
