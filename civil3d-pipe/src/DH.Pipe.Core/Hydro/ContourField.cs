using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1203 «EPANET 만들 때 원지반을 통째로 가져오는 건 필요 없어 — 노드에 GL 넣는 것 외엔 의미가 없는데»]
/// 등고선 묶음에서 한 자리의 지반고를 바로 읽는다(지표면을 만들지 않는다).
///  · 읽는 법 = 가장 가까운 등고선과, 그 반대쪽에 있는 다른 높이의 등고선 사이를 거리 비례로(반대쪽이 없으면 가까운 등고선의 높이)
///  · 받은 자리 = 400 m 칸 단위로 적어 둔다 → 관을 더 그리거나 절점을 옮기면 모자란 칸만 더 받는다
///  · 도면에 넣어 둘 수 있게 작게 묶는다(cm 정수 · 차이값 · gzip)
/// </summary>
public sealed class ContourField
{
    public const double Cell = 400;          // 받은 자리를 적는 칸(m)
    public const double Reach = 300;         // 한 자리의 높이를 읽는 데 쓰는 둘레(m)
    private const double Grid = 50;          // 찾기 칸(m)

    private readonly List<(double Z, P2[] Pts)> _lines = new();
    private readonly HashSet<(int, int)> _cells = new();
    private Dictionary<(int, int), List<(int L, int K)>>? _index;

    public int LineCount => _lines.Count;
    public int CellCount => _cells.Count;
    public int PointCount { get { int n = 0; foreach (var l in _lines) n += l.Pts.Length; return n; } }

    public static (int, int) CellOf(double x, double y) => ((int)Math.Floor(x / Cell), (int)Math.Floor(y / Cell));

    /// <summary>이 자리의 높이를 읽는 데 필요한 칸들(자리 ± Reach).</summary>
    public static IEnumerable<(int, int)> CellsFor(P2 q)
    {
        var (a0, b0) = CellOf(q.X - Reach, q.Y - Reach);
        var (a1, b1) = CellOf(q.X + Reach, q.Y + Reach);
        for (int a = a0; a <= a1; a++) for (int b = b0; b <= b1; b++) yield return (a, b);
    }

    /// <summary>이 자리에 필요한 칸을 다 받았는가.</summary>
    public bool Covers(P2 q)
    {
        foreach (var c in CellsFor(q)) if (!_cells.Contains(c)) return false;
        return true;
    }

    public bool HasCell((int, int) c) => _cells.Contains(c);

    /// <summary>받은 칸과 그 안의 등고선을 보탠다(등고선은 칸으로 잘려 온 것).</summary>
    public void Add(IEnumerable<(int, int)> cells, IEnumerable<(double Z, P2[] Pts)> lines)
    {
        foreach (var c in cells) _cells.Add(c);
        foreach (var l in lines) if (l.Pts.Length >= 2) _lines.Add(l);
        _index = null;
    }

    private void BuildIndex()
    {
        var ix = new Dictionary<(int, int), List<(int, int)>>();
        for (int li = 0; li < _lines.Count; li++)
        {
            var p = _lines[li].Pts;
            for (int k = 0; k + 1 < p.Length; k++)
            {
                int a0 = (int)Math.Floor(Math.Min(p[k].X, p[k + 1].X) / Grid), a1 = (int)Math.Floor(Math.Max(p[k].X, p[k + 1].X) / Grid);
                int b0 = (int)Math.Floor(Math.Min(p[k].Y, p[k + 1].Y) / Grid), b1 = (int)Math.Floor(Math.Max(p[k].Y, p[k + 1].Y) / Grid);
                for (int a = a0; a <= a1; a++)
                    for (int b = b0; b <= b1; b++)
                    {
                        if (!ix.TryGetValue((a, b), out var l)) ix[(a, b)] = l = new List<(int, int)>();
                        l.Add((li, k));
                    }
            }
        }
        _index = ix;
    }

    private static (double D, P2 At) Near(P2 q, P2 a, P2 b)
    {
        double vx = b.X - a.X, vy = b.Y - a.Y, len2 = vx * vx + vy * vy;
        double t = len2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * vx + (q.Y - a.Y) * vy) / len2, 0, 1);
        var p = new P2(a.X + vx * t, a.Y + vy * t);
        double dx = q.X - p.X, dy = q.Y - p.Y;
        return (Math.Sqrt(dx * dx + dy * dy), p);
    }

    /// <summary>
    /// ★[JACK 1210 «해외 DEM 참고하지 않고 최대한 API 등고선 표고를 참고하는 방향으로»] 가장 가까운 등고선의 높이와 그 거리 — 평지처럼 둘레(Reach) 안에 선이 없는 자리에 쓴다
    /// (평지는 높이가 거의 같아 가장 가까운 등고선 높이가 가장 그럴듯한 값 · 오차는 등고선 간격 안). reach 안에 없으면 null.
    /// </summary>
    public (double Z, double D)? Nearest(P2 q, double reach)
    {
        if (_lines.Count == 0) return null;
        if (_index == null) BuildIndex();
        int ca = (int)Math.Floor(q.X / Grid), cb = (int)Math.Floor(q.Y / Grid), maxRing = (int)Math.Ceiling(reach / Grid);
        double bd = double.MaxValue, bz = 0;
        for (int ring = 0; ring <= maxRing; ring++)
        {
            if (bd < double.MaxValue && (ring - 1) * Grid > bd) break;      // 더 먼 고리에는 더 가까운 선이 없다
            for (int a = ca - ring; a <= ca + ring; a++)
                for (int b = cb - ring; b <= cb + ring; b++)
                {
                    if (Math.Max(Math.Abs(a - ca), Math.Abs(b - cb)) != ring) continue;
                    if (!_index!.TryGetValue((a, b), out var segs)) continue;
                    foreach (var (li, k) in segs)
                    {
                        var (z, p) = _lines[li];
                        double d = Near(q, p[k], p[k + 1]).D;
                        if (d < bd) { bd = d; bz = z; }
                    }
                }
        }
        return bd <= reach ? (bz, bd) : null;
    }

    /// <summary>이 자리의 지반고. 둘레(Reach) 안에 등고선이 없으면 null.</summary>
    public double? At(P2 q)
    {
        if (_lines.Count == 0) return null;
        if (_index == null) BuildIndex();
        int ca = (int)Math.Floor(q.X / Grid), cb = (int)Math.Floor(q.Y / Grid), ring = (int)Math.Ceiling(Reach / Grid);
        // 둘레 안의 선분을 높이마다 가장 가까운 것 하나씩
        var best = new Dictionary<double, (double D, P2 At)>();
        for (int a = ca - ring; a <= ca + ring; a++)
            for (int b = cb - ring; b <= cb + ring; b++)
            {
                if (!_index!.TryGetValue((a, b), out var segs)) continue;
                foreach (var (li, k) in segs)
                {
                    var (z, p) = _lines[li];
                    var n = Near(q, p[k], p[k + 1]);
                    if (n.D > Reach) continue;
                    if (!best.TryGetValue(z, out var cur) || n.D < cur.D) best[z] = n;
                }
            }
        if (best.Count == 0) return null;
        double z1 = 0, d1 = double.MaxValue; P2 p1 = q;
        foreach (var kv in best) if (kv.Value.D < d1) { d1 = kv.Value.D; z1 = kv.Key; p1 = kv.Value.At; }
        if (d1 < 0.01) return z1;
        // 반대쪽(가까운 등고선을 등지고 선 쪽)의 다른 높이 가운데 가장 가까운 것
        double ux = p1.X - q.X, uy = p1.Y - q.Y;
        double z2 = 0, d2 = double.MaxValue;
        foreach (var kv in best)
        {
            if (kv.Key == z1) continue;
            double wx = kv.Value.At.X - q.X, wy = kv.Value.At.Y - q.Y;
            if (ux * wx + uy * wy >= 0) continue;
            if (kv.Value.D < d2) { d2 = kv.Value.D; z2 = kv.Key; }
        }
        if (d2 == double.MaxValue) return z1;
        return z1 + (z2 - z1) * d1 / (d1 + d2);
    }

    // ───────────────────────────────────────────────────────── 묶기 · 풀기
    public byte[] Pack()
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true))
        using (var w = new BinaryWriter(gz))
        {
            w.Write((byte)1);
            w.Write(_cells.Count);
            foreach (var (a, b) in _cells) { w.Write(a); w.Write(b); }
            w.Write(_lines.Count);
            foreach (var (z, p) in _lines)
            {
                w.Write((int)Math.Round(z * 100));
                w.Write(p.Length);
                long px = 0, py = 0;
                for (int i = 0; i < p.Length; i++)
                {
                    long x = (long)Math.Round(p[i].X * 100), y = (long)Math.Round(p[i].Y * 100);
                    if (i == 0) { w.Write(x); w.Write(y); } else { w.Write((int)(x - px)); w.Write((int)(y - py)); }
                    px = x; py = y;
                }
            }
        }
        return ms.ToArray();
    }

    public static ContourField Unpack(byte[] data)
    {
        var f = new ContourField();
        if (data == null || data.Length == 0) return f;
        using var ms = new MemoryStream(data);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var r = new BinaryReader(gz);
        if (r.ReadByte() != 1) return f;
        int nc = r.ReadInt32();
        for (int i = 0; i < nc; i++) { int a = r.ReadInt32(), b = r.ReadInt32(); f._cells.Add((a, b)); }
        int nl = r.ReadInt32();
        for (int i = 0; i < nl; i++)
        {
            double z = r.ReadInt32() / 100.0;
            int n = r.ReadInt32();
            var p = new P2[n];
            long px = 0, py = 0;
            for (int k = 0; k < n; k++)
            {
                if (k == 0) { px = r.ReadInt64(); py = r.ReadInt64(); } else { px += r.ReadInt32(); py += r.ReadInt32(); }
                p[k] = new P2(px / 100.0, py / 100.0);
            }
            if (n >= 2) f._lines.Add((z, p));
        }
        return f;
    }

    /// <summary>★[JACK 1208 군 · 시 단위 관망] 모자란 칸을 줄 차례로 늘어놓고 <paramref name="size"/>개씩 묶는다 — 묶음마다 따로 받는다(한꺼번에 받다 시간 초과 · 상한에 걸리지 않게).</summary>
    public static List<List<(int, int)>> Batches(IEnumerable<(int, int)> cells, int size)
    {
        var all = new List<(int A, int B)>(cells);
        all.Sort((p, q) => p.B != q.B ? p.B.CompareTo(q.B) : p.A.CompareTo(q.A));
        var res = new List<List<(int, int)>>();
        size = Math.Max(1, size);
        for (int i = 0; i < all.Count; i += size) res.Add(all.GetRange(i, Math.Min(size, all.Count - i)).ConvertAll(c => (c.A, c.B)));
        return res;
    }

    /// <summary>모자란 칸을 가로로 이어 붙여 네모로(질의 수를 줄인다). 반환 = (x0, y0, x1, y1).</summary>
    public static List<(double X0, double Y0, double X1, double Y1)> Boxes(IEnumerable<(int, int)> cells)
    {
        var rows = new SortedDictionary<int, SortedSet<int>>();
        foreach (var (a, b) in cells) { if (!rows.TryGetValue(b, out var s)) rows[b] = s = new SortedSet<int>(); s.Add(a); }
        var res = new List<(double, double, double, double)>();
        foreach (var kv in rows)
        {
            int start = int.MinValue, prev = int.MinValue;
            foreach (int a in kv.Value)
            {
                if (start == int.MinValue) { start = prev = a; continue; }
                if (a == prev + 1) { prev = a; continue; }
                res.Add((start * Cell, kv.Key * Cell, (prev + 1) * Cell, (kv.Key + 1) * Cell));
                start = prev = a;
            }
            if (start != int.MinValue) res.Add((start * Cell, kv.Key * Cell, (prev + 1) * Cell, (kv.Key + 1) * Cell));
        }
        return res;
    }
}
