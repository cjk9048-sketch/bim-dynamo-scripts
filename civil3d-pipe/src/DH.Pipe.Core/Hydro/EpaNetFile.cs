using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1203 «File 기능들도 EPANET 으로 — Save 하면 net 파일로 저장 · 기존 그대로»] EPANET 2 의 프로젝트 파일(.net) 읽기 · 쓰기.
/// 꼴은 원본 소스(Delphi_GUI/epanet2w/Ufileio.pas 의 SaveProject · ReadNetFile) 그대로 — 델파이의 TWriter 낱말 줄
/// (낱말마다 앞에 종류 바이트: 1 목록 시작 · 0 목록 끝 · 2/3/4 정수 · 5 실수(80비트) · 6 짧은 글 · 12 긴 글 · 18 유니코드 글 · 20 UTF-8 글 · 8/9 거짓/참).
/// 자료 칸(Data)의 차례는 Uglobals.pas 의 *_INDEX 상수. 쓰는 판 = 20201(EPANET 2.2) · 읽는 판 = 20005 ~ 20201.
/// </summary>
public sealed class EpaNetFile
{
    public const int Version1 = 20005, Version2 = 20201;
    public const int NodeProps = 27, LinkProps = 26, OptionCount = 45;

    public sealed class Pattern { public string Id = "", Comment = ""; public List<string> Multipliers = new(); }
    public sealed class Curve { public string Id = "", Comment = "", Type = "PUMP"; public List<string> X = new(), Y = new(); }
    public sealed class Node { public string Id = ""; public double X, Y; public string[] Data = Blank(NodeProps); public List<string> Demands = new(); }
    public sealed class Link { public string Id = "", Node1 = "", Node2 = ""; public List<(double X, double Y)> Vertices = new(); public string[] Data = Blank(LinkProps); }
    public sealed class Label { public string Text = "", Anchor = "", FontName = "Arial", MeterId = ""; public double X, Y; public int FontSize = 10, MeterType; public bool Bold, Italic; }

    public int Version = Version2;
    public string Title = "";
    public List<string> Notes = new();
    public string[] Options = DefaultOptions();
    public bool AutoLength;
    public List<Pattern> Patterns = new();
    public List<Curve> Curves = new();
    public List<Node> Junctions = new(), Reservoirs = new(), Tanks = new();
    public List<Link> Pipes = new(), Pumps = new(), Valves = new();
    public List<string> SimpleControls = new(), Rules = new();
    public List<Label> Labels = new();
    // 지도 · 표시 · 기본값 · 범례 · 쪽 설정(파일의 뒤쪽)
    public double[] MapDims = { 0, 0, 10000, 10000 };
    public int MapUnits = 3;                                  // 0 Feet · 1 Meters · 2 Degrees · 3 None
    public string Backdrop = "";
    public double BackX, BackY;
    /// <summary>DispNodeIDs · DispNodeValues · DispNodesBySize · DispNodeBorder · DispLinkIDs · DispLinkValues · DispLinksBySize · DispJuncs · DispTanks · DispPumps · DispValves · DispEmitters · DispSources · DispLabels · LabelsTranspar · NotationTranspar</summary>
    public bool[] MapFlags = { false, false, false, true, false, false, false, true, true, true, true, true, true, true, true, false };
    /// <summary>NodeSize · LinkSize · ArrowStyle · ArrowSize · ColorIndex · NotationZoom · LabelZoom · SymbolZoom · ArrowZoom</summary>
    public int[] MapInts = { 3, 1, 0, 5, 1, 100, 100, 100, 100 };
    public int[] NodeColors = { 0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF }, LinkColors = { 0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF };
    public string[] Calib = Blank(7);                         // 절점 4(Demand ~ Quality) + 관 3(Flow ~ Headloss)
    public int IdIncrement = 1;
    public string[] IdPrefix = Blank(10);
    public string[][] DefProps = DefaultProps();
    /// <summary>범례 구간 — 절점 보기 7가지 × 4 + 관 보기 10가지 × 4.</summary>
    public double[] Legends = DefaultLegends();
    public double[] Margins = { 1, 1.5, 1, 1 };
    public string Header = "", Footer = "EPANET 2";
    public int HeaderAlign = 2, FooterAlign, PageNumbers = 6, Orientation;
    public bool HeaderOn = true, FooterOn = true, TitleAsHeader = true;

    private static string[] Blank(int n) { var a = new string[n]; for (int i = 0; i < n; i++) a[i] = ""; return a; }

    /// <summary>EPANET 2.2 의 처음 옵션(미터계 · LPS). 차례 = *_INDEX(Flow Units · Headloss … Pressure Exponent).</summary>
    public static string[] DefaultOptions() => new[]
    {
        "LPS", "H-W", "1.0", "1.0", "40", "0.001", "Continue", "", "1.0", "0.5", "Yes",
        "None", "mg/L", "1.0", "", "0.01", "",
        "1", "First", "0.0", "0.0", "0.0", "0.0",
        "0", "1:00", "0:05", "1:00", "0:00", "1:00", "0:00", "12 am", "None", "75", "0.0", "", "0.0",
        "2", "10", "0",
        "0", "0", "DDA", "0", "0.1", "0.5",
    };

    /// <summary>처음 속성(Defaults) — 절점 · 배수지 · 탱크 · 관 · 펌프 · 밸브마다 45칸(원본의 TDefProp).</summary>
    public static string[][] DefaultProps()
    {
        var d = new string[6][];
        for (int i = 0; i < 6; i++) d[i] = Blank(OptionCount);
        d[0][2] = "0"; d[0][5] = "1"; d[0][10] = "CONCEN";                                   // Junction: Elevation
        d[1][2] = "0"; d[1][7] = "CONCEN";                                                    // Reservoir
        d[2][2] = "0"; d[2][3] = "10"; d[2][4] = "0"; d[2][5] = "20"; d[2][6] = "50"; d[2][7] = "0"; d[2][9] = "Mixed"; d[2][15] = "CONCEN"; d[2][16] = "No";
        d[3][2] = "1000"; d[3][3] = "12"; d[3][4] = "100"; d[3][5] = "0"; d[3][6] = "Open";   // Pipe: Length · Diameter · Roughness
        d[4][4] = "1"; d[4][6] = "Open";                                                      // Pump
        d[5][2] = "12"; d[5][3] = "PRV"; d[5][4] = "0"; d[5][5] = "0"; d[5][6] = "None";      // Valve
        return d;
    }

    public static double[] DefaultLegends() => new double[]
    {
        25, 50, 75, 100, 25, 50, 75, 100, 0.2, 0.4, 0.6, 0.8, 25, 50, 75, 100, 25, 50, 75, 100, 25, 50, 75, 100, 0.2, 0.4, 0.6, 0.8,
        6, 12, 24, 36, 50, 75, 100, 125, 0.25, 0.5, 0.75, 1, 0.25, 0.5, 0.75, 1, 25, 50, 75, 100, 0.01, 0.1, 1, 2,
        0.025, 0.05, 0.075, 0.1, 0.001, 0.01, 0.1, 1, 0.1, 0.5, 1, 5, 0.2, 0.4, 0.6, 0.8,
    };

    // ───────────────────────────────────────────────────────── 낱말 읽기
    private sealed class Reader
    {
        private readonly byte[] _b; private int _i;
        public Reader(byte[] b) { _b = b; }
        public bool AtEnd => _i >= _b.Length;
        private byte Peek => _b[_i];
        private byte Take() { if (_i >= _b.Length) throw new InvalidDataException("파일이 중간에서 끝남"); return _b[_i++]; }
        private int I32() { int v = BitConverter.ToInt32(_b, _i); _i += 4; return v; }

        public int Int()
        {
            byte t = Take();
            switch (t)
            {
                case 2: return unchecked((sbyte)Take());
                case 3: { short v = BitConverter.ToInt16(_b, _i); _i += 2; return v; }
                case 4: return I32();
                default: throw new InvalidDataException($"정수 자리에 다른 낱말({t})");
            }
        }

        public double Float()
        {
            byte t = Take();
            if (t == 5)
            {
                ulong m = BitConverter.ToUInt64(_b, _i); ushort se = BitConverter.ToUInt16(_b, _i + 8); _i += 10;
                int e = se & 0x7FFF;
                if (e == 0 && m == 0) return 0;
                double v = Math.ScaleB((double)m, e - 16383 - 63);
                return (se & 0x8000) != 0 ? -v : v;
            }
            if (t == 15) { float v = BitConverter.ToSingle(_b, _i); _i += 4; return v; }
            if (t == 21) { double v = BitConverter.ToDouble(_b, _i); _i += 8; return v; }
            _i--;
            return Int();                                    // 정수로 적힌 실수
        }

        public string Str()
        {
            byte t = Take();
            switch (t)
            {
                case 6: { int n = Take(); string s = Ansi.GetString(_b, _i, n); _i += n; return s; }
                case 12: { int n = I32(); string s = Ansi.GetString(_b, _i, n); _i += n; return s; }
                case 18: { int n = I32(); string s = Encoding.Unicode.GetString(_b, _i, n * 2); _i += n * 2; return s; }
                case 20: { int n = I32(); string s = Encoding.UTF8.GetString(_b, _i, n); _i += n; return s; }
                default: throw new InvalidDataException($"글 자리에 다른 낱말({t})");
            }
        }

        public bool Bool()
        {
            byte t = Take();
            if (t == 8) return false;
            if (t == 9) return true;
            throw new InvalidDataException($"참 · 거짓 자리에 다른 낱말({t})");
        }

        public List<string> List()
        {
            if (Take() != 1) throw new InvalidDataException("목록 시작이 아님");
            var l = new List<string>();
            while (Peek != 0) l.Add(Str());
            _i++;
            return l;
        }

        /// <summary>원본의 ReadArray — 적힌 개수만큼 읽되 받는 칸보다 많으면 버린다.</summary>
        public void Array(string[] into)
        {
            int n = Int();
            for (int k = 0; k < n; k++) { string s = Str(); if (k < into.Length) into[k] = s; }
        }
    }

    // ★[JACK 1204 «디스크립션이나 등등 한글 깨짐»] 원본(델파이)의 ANSI 글 = 윈도우의 글자표(한국어 = CP949). 전에는 서유럽 글자표로 읽어 한글이 깨졌다
    private static readonly Encoding Ansi = HydroRunner.InpEncoding();

    public static EpaNetFile Read(byte[] bytes)
    {
        var r = new Reader(bytes);
        var f = new EpaNetFile();
        if (r.Str().Trim() != "<EPANET2>") throw new InvalidDataException("EPANET 의 .net 파일이 아님");
        f.Version = r.Int();
        if (f.Version < Version1 || f.Version > Version2) throw new InvalidDataException($"모르는 판({f.Version})");
        for (int i = 0; i < 10; i++) r.Int();                 // 구성 요소 수(읽기에는 안 쓴다)
        f.Title = r.Str();
        f.Notes = r.List();
        r.Array(f.Options);
        f.AutoLength = r.Bool();
        int n = r.Int();
        for (int i = 0; i < n; i++) f.Patterns.Add(new Pattern { Id = r.Str(), Comment = r.Str(), Multipliers = r.List() });
        n = r.Int();
        for (int i = 0; i < n; i++) f.Curves.Add(new Curve { Id = r.Str(), Comment = r.Str(), Type = r.Str(), X = r.List(), Y = r.List() });
        n = r.Int();
        for (int i = 0; i < n; i++)
        {
            var j = new Node { Id = r.Str(), X = r.Float(), Y = r.Float() };
            r.Array(j.Data); j.Demands = r.List();
            f.Junctions.Add(j);
        }
        foreach (var list in new[] { f.Reservoirs, f.Tanks })
        {
            n = r.Int();
            for (int i = 0; i < n; i++)
            {
                var nd = new Node { Id = r.Str(), X = r.Float(), Y = r.Float() };
                r.Array(nd.Data);
                if (ReferenceEquals(list, f.Tanks) && f.Version < Version2) nd.Data[16] = "No";
                list.Add(nd);
            }
        }
        foreach (var list in new[] { f.Pipes, f.Pumps, f.Valves })
        {
            n = r.Int();
            for (int i = 0; i < n; i++)
            {
                var l = new Link { Id = r.Str(), Node1 = r.Str(), Node2 = r.Str() };
                int nv = r.Int();
                for (int k = 0; k < nv; k++) l.Vertices.Add((r.Float(), r.Float()));
                r.Array(l.Data);
                list.Add(l);
            }
        }
        f.SimpleControls = r.List();
        f.Rules = r.List();
        n = r.Int();
        for (int i = 0; i < n; i++)
            f.Labels.Add(new Label { Text = r.Str(), X = r.Float(), Y = r.Float(), Anchor = r.Str(), FontName = r.Str(), FontSize = r.Int(), Bold = r.Bool(), Italic = r.Bool(), MeterType = r.Int(), MeterId = r.Str() });
        // 여기서부터는 표시 설정 — 옛 파일이 짧게 끝나도 관망은 이미 읽었다
        try
        {
            for (int i = 0; i < 4; i++) f.MapDims[i] = r.Float();
            f.MapUnits = r.Int();
            f.Backdrop = r.Str(); f.BackX = r.Float(); f.BackY = r.Float();
            for (int i = 0; i < f.MapFlags.Length; i++) f.MapFlags[i] = r.Bool();
            for (int i = 0; i < f.MapInts.Length; i++) f.MapInts[i] = r.Int();
            n = r.Int(); f.NodeColors = new int[n]; for (int i = 0; i < n; i++) f.NodeColors[i] = r.Int();
            n = r.Int(); f.LinkColors = new int[n]; for (int i = 0; i < n; i++) f.LinkColors[i] = r.Int();
            for (int i = 0; i < f.Calib.Length; i++) f.Calib[i] = r.Str();
            f.IdIncrement = r.Int();
            r.Array(f.IdPrefix);
            for (int i = 0; i < 6; i++) r.Array(f.DefProps[i]);
            for (int i = 0; i < f.Legends.Length; i++) f.Legends[i] = r.Float();
            for (int i = 0; i < 4; i++) f.Margins[i] = r.Float();
            f.Header = r.Str(); f.HeaderAlign = r.Int(); f.HeaderOn = r.Bool();
            f.Footer = r.Str(); f.FooterAlign = r.Int(); f.FooterOn = r.Bool();
            f.PageNumbers = r.Int(); f.TitleAsHeader = r.Bool(); f.Orientation = r.Int();
        }
        catch (Exception) when (f.Junctions.Count + f.Reservoirs.Count + f.Tanks.Count > 0) { }
        return f;
    }

    // ───────────────────────────────────────────────────────── 낱말 쓰기
    private sealed class Writer
    {
        private readonly MemoryStream _m = new();
        public byte[] Bytes => _m.ToArray();
        public void Int(int v)
        {
            if (v >= sbyte.MinValue && v <= sbyte.MaxValue) { _m.WriteByte(2); _m.WriteByte(unchecked((byte)(sbyte)v)); }
            else if (v >= short.MinValue && v <= short.MaxValue) { _m.WriteByte(3); _m.Write(BitConverter.GetBytes((short)v)); }
            else { _m.WriteByte(4); _m.Write(BitConverter.GetBytes(v)); }
        }
        public void Float(double v)
        {
            _m.WriteByte(5);
            ulong m = 0; ushort se = 0;
            if (v != 0 && !double.IsNaN(v))
            {
                long bits = BitConverter.DoubleToInt64Bits(v);
                int exp = (int)((bits >> 52) & 0x7FF);
                ulong frac = (ulong)bits & 0xFFFFFFFFFFFFFUL;
                int e;
                if (exp == 0x7FF) { m = 0x8000000000000000UL | (frac << 11); e = 0x7FFF; }
                else
                {
                    ulong mm;
                    if (exp == 0) { mm = frac; e = -1022; while ((mm & (1UL << 52)) == 0) { mm <<= 1; e--; } }
                    else { mm = (1UL << 52) | frac; e = exp - 1023; }
                    m = mm << 11; e += 16383;
                }
                se = (ushort)((bits < 0 ? 0x8000 : 0) | e);
            }
            _m.Write(BitConverter.GetBytes(m)); _m.Write(BitConverter.GetBytes(se));
        }
        /// <summary>EPANET 2.2 가 쓰는 꼴: 빈 글 = 유니코드 글(길이 0) · 영문 · 숫자 255자 안 = 짧은 글 · 그 밖 = 유니코드 글.</summary>
        public void Str(string? s)
        {
            s ??= "";
            bool ascii = s.Length > 0 && s.Length <= 255;
            if (ascii) foreach (char c in s) if (c > 127) { ascii = false; break; }
            if (ascii) { _m.WriteByte(6); _m.WriteByte((byte)s.Length); _m.Write(Encoding.ASCII.GetBytes(s)); }
            else { _m.WriteByte(18); _m.Write(BitConverter.GetBytes(s.Length)); _m.Write(Encoding.Unicode.GetBytes(s)); }
        }
        public void Bool(bool v) => _m.WriteByte(v ? (byte)9 : (byte)8);
        public void List(IEnumerable<string> l) { _m.WriteByte(1); foreach (string s in l) Str(s); _m.WriteByte(0); }
        public void Array(string[] a) { Int(a.Length); foreach (string s in a) Str(s); }
    }

    public byte[] Write()
    {
        var w = new Writer();
        w.Str("<EPANET2>");
        w.Int(Version2);
        foreach (int c in new[] { Junctions.Count, Reservoirs.Count, Tanks.Count, Pipes.Count, Pumps.Count, Valves.Count, Labels.Count, Patterns.Count, Curves.Count, 2 }) w.Int(c);
        w.Str(Title); w.List(Notes); w.Array(Fit(Options, OptionCount)); w.Bool(AutoLength);
        w.Int(Patterns.Count);
        foreach (var p in Patterns) { w.Str(p.Id); w.Str(p.Comment); w.List(p.Multipliers); }
        w.Int(Curves.Count);
        foreach (var c in Curves) { w.Str(c.Id); w.Str(c.Comment); w.Str(c.Type); w.List(c.X); w.List(c.Y); }
        w.Int(Junctions.Count);
        foreach (var j in Junctions) { w.Str(j.Id); w.Float(j.X); w.Float(j.Y); w.Array(Fit(j.Data, NodeProps)); w.List(j.Demands); }
        foreach (var list in new[] { Reservoirs, Tanks })
        {
            w.Int(list.Count);
            foreach (var nd in list) { w.Str(nd.Id); w.Float(nd.X); w.Float(nd.Y); w.Array(Fit(nd.Data, NodeProps)); }
        }
        foreach (var list in new[] { Pipes, Pumps, Valves })
        {
            w.Int(list.Count);
            foreach (var l in list)
            {
                w.Str(l.Id); w.Str(l.Node1); w.Str(l.Node2);
                w.Int(l.Vertices.Count);
                foreach (var (x, y) in l.Vertices) { w.Float(x); w.Float(y); }
                w.Array(Fit(l.Data, LinkProps));
            }
        }
        w.List(SimpleControls); w.List(Rules);
        w.Int(Labels.Count);
        foreach (var l in Labels) { w.Str(l.Text); w.Float(l.X); w.Float(l.Y); w.Str(l.Anchor); w.Str(l.FontName); w.Int(l.FontSize); w.Bool(l.Bold); w.Bool(l.Italic); w.Int(l.MeterType); w.Str(l.MeterId); }
        foreach (double d in MapDims) w.Float(d);
        w.Int(MapUnits);
        w.Str(Backdrop); w.Float(BackX); w.Float(BackY);
        foreach (bool b in MapFlags) w.Bool(b);
        foreach (int i in MapInts) w.Int(i);
        w.Int(NodeColors.Length); foreach (int c in NodeColors) w.Int(c);
        w.Int(LinkColors.Length); foreach (int c in LinkColors) w.Int(c);
        foreach (string s in Calib) w.Str(s);
        w.Int(IdIncrement);
        w.Array(Fit(IdPrefix, 10));
        for (int i = 0; i < 6; i++) w.Array(Fit(DefProps[i], OptionCount));
        foreach (double d in Legends) w.Float(d);
        foreach (double d in Margins) w.Float(d);
        w.Str(Header); w.Int(HeaderAlign); w.Bool(HeaderOn);
        w.Str(Footer); w.Int(FooterAlign); w.Bool(FooterOn);
        w.Int(PageNumbers); w.Bool(TitleAsHeader); w.Int(Orientation);
        w.Int(-1);
        return w.Bytes;
    }

    private static string[] Fit(string[] a, int n)
    {
        if (a.Length == n) return a;
        var b = Blank(n);
        Array.Copy(a, b, Math.Min(a.Length, n));
        return b;
    }
}
