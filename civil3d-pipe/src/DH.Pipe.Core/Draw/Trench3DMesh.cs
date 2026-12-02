using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;

namespace DH.Pipe.Core.Draw;

/// <summary>3D 노선도의 이름표 한 개(자리는 장면의 원점 기준).</summary>
public sealed class Label3D
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public string Text { get; set; } = "";
    public int Span { get; set; }
    /// <summary>이 이름표가 가리키는 토막의 시작 · 끝 측점(m).</summary>
    public double From { get; set; }
    public double To { get; set; }
}

/// <summary>
/// 웹 3D 화면에 넘기는 장면 — 꼭짓점 · 세모 번호 · 이름표.
/// 꼭짓점 하나 = 실수 14개: 자리 3(원점 기준 m) · 법선 3 · 바탕 색 3 · 덧값 4(재질 번호 · 그늘 · 가로 자리 둘) · 구간 번호 1.
/// </summary>
public sealed class Scene3D
{
    public const int Stride = 14;
    public double Ox { get; set; }
    public double Oy { get; set; }
    public double Oz { get; set; }
    public List<float> V { get; } = new();
    public List<int> I { get; } = new();
    public List<Label3D> Labels { get; } = new();
    /// <summary>노선의 평면 범위(원점 기준 · x0 y0 x1 y1).</summary>
    public double[] Box { get; set; } = new double[4];
    public bool HasTrench { get; set; }
}

/// <summary>
/// ★[JACK 1202 «웹 방식 3D로 · 에어로사이트 구현 그대로»] 3D 노선도의 그물을 만든다.
/// 그리기(색 무늬 · 빛)는 웹 화면의 셰이더가 한다 — 여기서는 에어로사이트(map3d.js pitMesh · shore · pipeRun)와 같은 재질 번호 · 그늘 값을 꼭짓점에 실어 보낸다.
///   재질: 0 민색(테) · 1 포장 단면 · 2 흙벽 · 3 바닥 · 8 강재 판 · 9 나무 토류판 · 10 H형강 · 11 시트파일 · 12 노란 버팀대 · 20 땅(위성사진) · 21 관
/// </summary>
public static class Trench3DMesh
{
    public const int Plain = 0, Asph = 1, Wall = 2, Floor = 3, Panel = 8, Wood = 9, Hp = 10, Sheet = 11, Yel = 12, Land = 20, Pipe = 21;
    private const int NoSpan = -9;

    private readonly record struct V3(double X, double Y, double Z)
    {
        public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Len => Math.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Unit() { double l = Len; return l < 1e-12 ? new V3(0, 0, 1) : new V3(X / l, Y / l, Z / l); }
        public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    private static readonly (double, double, double) ColPav = (0.40, 0.40, 0.42), ColSoil = (0.47, 0.33, 0.21), ColFloor = (0.80, 0.72, 0.56),
        ColPanel = (0.56, 0.60, 0.64), ColYel = (0.88, 0.66, 0.13), ColHp = (0.34, 0.34, 0.35), ColSheet = (0.36, 0.35, 0.33), ColWood = (0.52, 0.37, 0.22),
        ColPipe = (0.25, 0.25, 0.26), ColBell = (0.325, 0.325, 0.338), ColLand = (0.45, 0.49, 0.42);

    private sealed class B
    {
        public Scene3D S = new();
        public void Vtx(V3 p, V3 n, (double, double, double) c, double mat, double shade, double la, double lb, int span)
        {
            var v = S.V;
            v.Add((float)p.X); v.Add((float)p.Y); v.Add((float)p.Z);
            v.Add((float)n.X); v.Add((float)n.Y); v.Add((float)n.Z);
            v.Add((float)c.Item1); v.Add((float)c.Item2); v.Add((float)c.Item3);
            v.Add((float)mat); v.Add((float)shade); v.Add((float)la); v.Add((float)lb);
            v.Add(span);
        }
        public int Count => S.V.Count / Scene3D.Stride;

        /// <summary>평평한 면(네모 · 여러모) — 법선은 꼭짓점 순서에서 낸다(앞뒤는 화면에서 보는 쪽으로 뒤집는다).</summary>
        public void Face(V3[] ps, (double, double, double) col, int mat, int span, double[]? shade = null, (double, double)[]? lat = null)
        {
            var n = new V3(0, 0, 0);
            for (int i = 0; i < ps.Length; i++)
            {
                var a = ps[i]; var b = ps[(i + 1) % ps.Length];
                n = new V3(n.X + (a.Y - b.Y) * (a.Z + b.Z), n.Y + (a.Z - b.Z) * (a.X + b.X), n.Z + (a.X - b.X) * (a.Y + b.Y));
            }
            if (n.Len < 1e-12) return;
            n = n.Unit();
            int b0 = Count;
            for (int i = 0; i < ps.Length; i++) Vtx(ps[i], n, col, mat, shade != null ? shade[i] : 1, lat != null ? lat[i].Item1 : 99, lat != null ? lat[i].Item2 : 99, span);
            for (int i = 1; i + 1 < ps.Length; i++) { S.I.Add(b0); S.I.Add(b0 + i); S.I.Add(b0 + i + 1); }
        }

        /// <summary>둥근 토막(끝 반지름이 달라도 됨) — 법선을 둘레 방향으로 주어 매끈하게 보인다.</summary>
        public void Tube(V3 a, V3 b, double ra, double rb, (double, double, double) col, int sides = 24, bool caps = false)
        {
            var d = b - a;
            if (d.Len < 1e-6) return;
            d = d.Unit();
            var u = V3.Cross(d, Math.Abs(d.Z) > 0.95 ? new V3(1, 0, 0) : new V3(0, 0, 1)).Unit();
            var v = V3.Cross(u, d);
            int i0 = Count;
            for (int k = 0; k <= sides; k++)
            {
                double t = 2 * Math.PI * k / sides;
                var n = u * Math.Cos(t) + v * Math.Sin(t);
                Vtx(a + n * ra, n, col, Pipe, 1, 99, 99, NoSpan);
                Vtx(b + n * rb, n, col, Pipe, 1, 99, 99, NoSpan);
            }
            for (int k = 0; k < sides; k++)
            {
                int p = i0 + k * 2;
                S.I.Add(p); S.I.Add(p + 2); S.I.Add(p + 1);
                S.I.Add(p + 1); S.I.Add(p + 2); S.I.Add(p + 3);
            }
            if (!caps) return;
            foreach (var (c, nrm, r) in new[] { (a, d * -1, ra), (b, d, rb) })
            {
                int ci = Count;
                Vtx(c, nrm, col, Pipe, 1, 99, 99, NoSpan);
                for (int k = 0; k <= sides; k++) { double t = 2 * Math.PI * k / sides; Vtx(c + (u * Math.Cos(t) + v * Math.Sin(t)) * r, nrm, col, Pipe, 1, 99, 99, NoSpan); }
                for (int k = 0; k < sides; k++) { S.I.Add(ci); S.I.Add(ci + 1 + k); S.I.Add(ci + 2 + k); }
            }
        }
    }

    /// <summary>두 장 사이의 한 구덩이 토막 — 측점 비율 f(0~1)로 벽 · 땅 · 바닥을 내어 준다.</summary>
    private sealed class Pair
    {
        public TrenchSlice A = null!, Bs = null!;
        public double Ox, Oy, Oz;
        public double XlA, XrA, XlB, XrB, GlA, GrA, GlB, GrB, LowA, LowB;
        public double Len => Bs.Sta - A.Sta;
        public double F(double sta) => (sta - A.Sta) / Len;
        public double Wall(double f, int side) => side < 0 ? XlA + (XlB - XlA) * f : XrA + (XrB - XrA) * f;
        public double G(double f, int side) => side < 0 ? GlA + (GlB - GlA) * f : GrA + (GrB - GrA) * f;
        public double Gmin(double f) => Math.Min(G(f, -1), G(f, 1));
        public double Zs(double f) => LowA + (LowB - LowA) * f;
        public V3 At(double f, double off, double z)
        {
            double x = A.X + (Bs.X - A.X) * f, y = A.Y + (Bs.Y - A.Y) * f;
            // 방향 벡터는 길이를 고치지 않고 그대로 잇는다 — 굽은 점의 단면은 1 / cos(반각) 만큼 긴 벡터라, 이렇게 이어야 벽이 곧고 폭이 일정하다
            double rx = A.Rx + (Bs.Rx - A.Rx) * f, ry = A.Ry + (Bs.Ry - A.Ry) * f;
            return new V3(x + rx * off - Ox, y + ry * off - Oy, z - Oz);
        }
        /// <summary>
        /// 노선에 직각으로 가로지르는 것(버팀대)의 자리 — 중심에서 f 인 곳을 지나 노선에 직각인 선이 가로 off 의 벽과 만나는 곳의 f.
        /// 굽은 점 곁에서는 단면 방향이 기울어 있어(반각) 같은 f 를 쓰면 버팀대가 비스듬해진다.
        /// </summary>
        public double Fp(double f, double off)
        {
            double tx = Bs.X - A.X, ty = Bs.Y - A.Y, tl = Math.Sqrt(tx * tx + ty * ty);
            if (tl < 1e-6) return f;
            tx /= tl; ty /= tl;
            double aA = A.Rx * tx + A.Ry * ty, aB = Bs.Rx * tx + Bs.Ry * ty, den = tl + off * (aB - aA);
            return Math.Abs(den) < 1e-6 ? f : Math.Clamp((f * tl - off * aA) / den, 0, 1);
        }
        /// <summary>가시설의 그늘(땅 위 = 1 · 땅 아래로 갈수록 0.68 까지).</summary>
        public double Sh(double f, int side, double z)
        {
            double g = G(f, side), zs = Zs(f);
            return z >= g ? 1 : 1 - 0.32 * Math.Clamp((g - z) / Math.Max(g - zs, 1e-3), 0, 1);
        }
    }

    /// <param name="colorOf">구간 번호 → 구간 색(0~1) — 터파기 위 끝의 테에 쓴다.</param>
    public static Scene3D Build(List<TrenchSlice> slices, Func<int, (double R, double G, double B)> colorOf)
    {
        var b = new B();
        var s = b.S;
        var use = slices.Where(q => q.Ground.Count >= 2).ToList();
        if (use.Count < 2) return s;
        s.Ox = use.Average(q => q.X); s.Oy = use.Average(q => q.Y); s.Oz = use.Average(q => Trench3D.ZAt(q.Ground, 0));
        s.Box = new[] { use.Min(q => q.X) - s.Ox, use.Min(q => q.Y) - s.Oy, use.Max(q => q.X) - s.Ox, use.Max(q => q.Y) - s.Oy };
        V3 L(TrenchSlice q, double off, double z) => new(q.X + q.Rx * off - s.Ox, q.Y + q.Ry * off - s.Oy, z - s.Oz);

        // ---- 땅: 장과 장 사이를 띠로(터파기 자리는 비운다 → 파인 것이 보인다)
        const int N = 10;
        (double[] X, double[] Z) Side(TrenchSlice q, bool left)
        {
            double g0 = q.Ground[0].X, g1 = q.Ground[^1].X;
            bool cut = q.Trench.Count >= 3;
            double a = left ? g0 : (cut ? Math.Min(g1, q.Trench[^1].X) : 0), e = left ? (cut ? Math.Max(g0, q.Trench[0].X) : 0) : g1;
            var xs = new double[N + 1]; var zs = new double[N + 1];
            for (int k = 0; k <= N; k++) { xs[k] = a + (e - a) * k / N; zs[k] = Trench3D.ZAt(q.Ground, xs[k]); }
            return (xs, zs);
        }
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var s0 = use[i]; var s1 = use[i + 1];
            if (s1.Sta - s0.Sta < 1e-6) continue;
            foreach (bool left in new[] { true, false })
            {
                var (xa, za) = Side(s0, left); var (xb, zb) = Side(s1, left);
                for (int k = 0; k < N; k++)
                    b.Face(new[] { L(s0, xa[k], za[k]), L(s0, xa[k + 1], za[k + 1]), L(s1, xb[k + 1], zb[k + 1]), L(s1, xb[k], zb[k]) }, ColLand, Land, NoSpan);
            }
        }

        // ---- 터파기 · 가시설 · 관
        const int M = 16;
        const double PipeLen = 6.0;
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var s0 = use[i]; var s1 = use[i + 1];
            if (s1.Sta - s0.Sta < 1e-6) continue;
            if (s0.Trench.Count >= 3 && s1.Trench.Count >= 3 && s0.Span == s1.Span)
            {
                s.HasTrench = true;
                int span = s0.Span;
                bool same = s0.Trench.Count == s1.Trench.Count;
                var a = same ? s0.Trench : Trench3D.Resample(s0.Trench, M);
                var e = same ? s1.Trench : Trench3D.Resample(s1.Trench, M);
                double lowA = a.Min(q => q.Y), lowB = e.Min(q => q.Y), topA = a.Max(q => q.Y), topB = e.Max(q => q.Y);
                bool shore = s0.Shore && s1.Shore;
                double pav = Math.Min(s0.PaveT, s1.PaveT);
                double Dk(double top, double low, double z) => 1 - 0.35 * Math.Clamp((top - z) / Math.Max(top - low, 1e-3), 0, 1);
                // 관 그림자: 가로 자리를 관 반지름으로 나눈 값 둘(관 바로 밑 · 해 반대쪽으로 민 것) — 셰이더가 이것으로 바닥을 어둡게 한다
                double r0 = Math.Max(s0.PipeR, 0.005), r1 = Math.Max(s1.PipeR, 0.005);
                double Sl(TrenchSlice q) => 0.45 * -q.Rx + -0.55 * -q.Ry;
                (double, double) Lat(TrenchSlice q, double x, double r) { double w = -(x - q.PipeX) / r; return (w, w - Sl(q)); }
                for (int k = 0; k + 1 < a.Count; k++)
                {
                    bool floor = Math.Max(a[k].Y, a[k + 1].Y) - lowA < 0.03 && Math.Max(e[k].Y, e[k + 1].Y) - lowB < 0.03;
                    if (floor)
                    {
                        // 바닥: 세 띠(벽 쪽 0.12 m 는 그늘 0.7 → 0.82)
                        double wa = a[k + 1].X - a[k].X, wb = e[k + 1].X - e[k].X;
                        double ea = Math.Min(0.12, 0.3 * Math.Abs(wa) / 2) * Math.Sign(wa), eb = Math.Min(0.12, 0.3 * Math.Abs(wb) / 2) * Math.Sign(wb);
                        double[] xa = { a[k].X, a[k].X + ea, a[k + 1].X - ea, a[k + 1].X }, xb = { e[k].X, e[k].X + eb, e[k + 1].X - eb, e[k + 1].X };
                        double[] ao = { 0.7, 0.82, 0.82, 0.7 };
                        bool hasPipe = s0.PipeR > 0.01 && s1.PipeR > 0.01;
                        for (int q = 0; q < 3; q++)
                            b.Face(new[] { L(s0, xa[q], a[k].Y), L(s0, xa[q + 1], a[k].Y), L(s1, xb[q + 1], e[k].Y), L(s1, xb[q], e[k].Y) }, ColFloor, Floor, span,
                                new[] { ao[q], ao[q + 1], ao[q + 1], ao[q] },
                                hasPipe ? new[] { Lat(s0, xa[q], r0), Lat(s0, xa[q + 1], r0), Lat(s1, xb[q + 1], r1), Lat(s1, xb[q], r1) } : null);
                    }
                    else
                    {
                        // 벽: 위쪽 포장 두께만큼은 포장 단면 · 그 아래는 흙 — 깊을수록 어둡게
                        bool inPave = pav > 0.01 && Math.Min(a[k].Y, a[k + 1].Y) >= topA - pav - 0.02 && Math.Min(e[k].Y, e[k + 1].Y) >= topB - pav - 0.02;
                        b.Face(new[] { L(s0, a[k].X, a[k].Y), L(s0, a[k + 1].X, a[k + 1].Y), L(s1, e[k + 1].X, e[k + 1].Y), L(s1, e[k].X, e[k].Y) },
                            inPave ? ColPav : ColSoil, inPave ? Asph : Wall, span,
                            new[] { Dk(topA, lowA, a[k].Y), Dk(topA, lowA, a[k + 1].Y), Dk(topB, lowB, e[k + 1].Y), Dk(topB, lowB, e[k].Y) });
                    }
                }
                var pr = new Pair
                {
                    A = s0, Bs = s1, Ox = s.Ox, Oy = s.Oy, Oz = s.Oz, LowA = lowA, LowB = lowB,
                    XlA = a.First(q => q.Y - lowA < 0.03).X, XrA = a.Last(q => q.Y - lowA < 0.03).X, XlB = e.First(q => q.Y - lowB < 0.03).X, XrB = e.Last(q => q.Y - lowB < 0.03).X,
                    GlA = s0.Trench[0].Y, GrA = s0.Trench[^1].Y, GlB = s1.Trench[0].Y, GrB = s1.Trench[^1].Y,
                };
                // 위 끝의 테 = 구간 색(멀리서도 어느 구간인지 보이게 — 에어로사이트에는 없는 우리 표시)
                var rim = colorOf(span);
                foreach (bool left in new[] { true, false })
                {
                    P2 e0 = left ? s0.Trench[0] : s0.Trench[^1], e1 = left ? s1.Trench[0] : s1.Trench[^1];
                    double d = left ? -1 : 1;
                    const double w = 0.08, up = 0.04;
                    double off = shore ? 0.05 : 0;
                    b.Face(new[]
                    {
                        L(s0, e0.X + d * off, Trench3D.ZAt(s0.Ground, e0.X) + up), L(s0, e0.X + d * (off + w), Trench3D.ZAt(s0.Ground, e0.X + d * (off + w)) + up),
                        L(s1, e1.X + d * (off + w), Trench3D.ZAt(s1.Ground, e1.X + d * (off + w)) + up), L(s1, e1.X + d * off, Trench3D.ZAt(s1.Ground, e1.X) + up),
                    }, rim, Plain, span);
                }
                if (shore) Shore(b, pr, span);
            }
        }

        // ---- 관: 곡관 자리에는 곡관(규격표의 곡률 반지름 · 양 끝 소켓), 그 사이 직관은 6 m 마다 이음(남는 길이는 절단관)
        //   ★[JACK 1202 «관의 이음은 애드인의 치수로 — 곡관 위치에 곡관 · 직관은 6 m 단위로 끊고»]
        {
            int i0 = 0;
            while (i0 < use.Count)
            {
                if (use[i0].PipeR <= 0.01) { i0++; continue; }
                int i1 = i0;
                while (i1 + 1 < use.Count && use[i1 + 1].PipeR > 0.01) i1++;
                var pts = new List<V3>(); var src = new List<TrenchSlice>();
                for (int k = i0; k <= i1; k++)
                {
                    var p = L(use[k], use[k].PipeX, use[k].PipeZ);
                    if (pts.Count > 0 && (p - pts[^1]).Len < 0.02) { if (use[k].BendPieces > src[^1].BendPieces) src[^1] = use[k]; continue; }   // 구간 경계의 두 장
                    pts.Add(p); src.Add(use[k]);
                }
                if (pts.Count >= 2) PipeRun(b, pts, src, PipeLen);
                i0 = i1 + 1;
            }
        }

        // ---- 가물막이(하천 횡단): 둑을 따라 낮은 벽 — 톤마대 = 넓은 모래색 둑 · 시트파일 = 얇은 강판
        if (slices is SliceList sl0)
            foreach (var dam in sl0.Dams)
            {
                bool bag = dam.Kind == DamKind.Bag;
                double hw = bag ? 0.55 : 0.1, hh = dam.Height;
                var colD = bag ? (0.74, 0.68, 0.54) : ColSheet;
                int matD = bag ? Plain : Sheet;
                for (int k = 0; k + 1 < dam.Pts.Count; k++)
                {
                    var p0 = dam.Pts[k]; var p1 = dam.Pts[k + 1];
                    double dx = p1.X - p0.X, dy = p1.Y - p0.Y, dl = Math.Sqrt(dx * dx + dy * dy);
                    if (dl < 0.05) continue;
                    double nx = -dy / dl * hw, ny = dx / dl * hw;
                    double z0 = dam.Z[k] - 0.2, z1 = dam.Z[k + 1] - 0.2;
                    V3 P(P2 q, double sx, double z) => new(q.X + nx * sx - s.Ox, q.Y + ny * sx - s.Oy, z - s.Oz);
                    V3 a0 = P(p0, -1, z0), a1 = P(p1, -1, z1), a2 = P(p1, 1, z1), a3 = P(p0, 1, z0);
                    V3 t0 = P(p0, -1, dam.Z[k] + hh), t1 = P(p1, -1, dam.Z[k + 1] + hh), t2 = P(p1, 1, dam.Z[k + 1] + hh), t3 = P(p0, 1, dam.Z[k] + hh);
                    b.Face(new[] { t0, t1, t2, t3 }, colD, matD, NoSpan);
                    b.Face(new[] { a0, a1, t1, t0 }, colD, matD, NoSpan);
                    b.Face(new[] { a3, a2, t2, t3 }, colD, matD, NoSpan);
                    if (k == 0) b.Face(new[] { a0, a3, t3, t0 }, colD, matD, NoSpan);
                    if (k + 2 == dam.Pts.Count) b.Face(new[] { a1, a2, t2, t1 }, colD, matD, NoSpan);
                }
            }

        // ---- 구간이 바뀌는 곳의 마구리 벽: 같은 측점의 앞 · 뒤 두 장은 단면이 다르다(예: 넓은 Open Cut ↔ 좁은 흙막이).
        //   한쪽만 파인 자리(넓은 쪽의 어깨 · 더 깊은 쪽의 아래)를 흙벽으로 막는다 → 각지게 끊긴다(평면의 터파기 테두리와 같은 꼴)
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var p = use[i]; var q = use[i + 1];
            if (q.Sta - p.Sta >= 1e-6 || (p.Trench.Count < 3 && q.Trench.Count < 3)) continue;
            var xs = new SortedSet<double>();
            foreach (var t in p.Trench) xs.Add(t.X);
            foreach (var t in q.Trench) xs.Add(t.X);
            var xl = xs.ToList();
            // 그 가로 자리에서 파인 바닥(안 파인 곳은 땅 높이)
            double Low(TrenchSlice sl, double x) => sl.Trench.Count >= 3 && x > sl.Trench[0].X && x < sl.Trench[^1].X ? Math.Min(Trench3D.ZAt(sl.Trench, x), Trench3D.ZAt(sl.Ground, x)) : Trench3D.ZAt(sl.Ground, x);
            for (int k = 0; k + 1 < xl.Count; k++)
            {
                double xa = xl[k] + 1e-4, xb = xl[k + 1] - 1e-4;
                if (xb - xa < 1e-3) continue;
                double pa = Low(p, xa), pb = Low(p, xb), qa = Low(q, xa), qb = Low(q, xb);
                double la = Math.Min(pa, qa), lb = Math.Min(pb, qb), ha = Math.Max(pa, qa), hb = Math.Max(pb, qb);
                if (ha - la < 0.01 && hb - lb < 0.01) continue;
                // 더 깊이 판 쪽의 구간에 딸린 벽(누르면 그 구간이 골라진다)
                var owner = pa + pb < qa + qb ? p : q;
                double top = Math.Max(Trench3D.ZAt(owner.Ground, xa), Trench3D.ZAt(owner.Ground, xb)), low = Math.Min(la, lb);
                double Dk(double z) => 1 - 0.35 * Math.Clamp((top - z) / Math.Max(top - low, 1e-3), 0, 1);
                b.Face(new[] { L(p, xa, la), L(p, xb, lb), L(p, xb, hb), L(p, xa, ha) }, ColSoil, Wall, owner.Span, new[] { Dk(la), Dk(lb), Dk(hb), Dk(ha) });
            }
        }

        // ---- 이름표: 구간마다(이어진 토막마다) 가운데 위에 «D300 · 토피 1.2 m»
        for (int i = 0; i < use.Count;)
        {
            int j = i;
            while (j + 1 < use.Count && use[j + 1].Span == use[i].Span) j++;
            var run = use.Skip(i).Take(j - i + 1).Where(q => q.PipeR > 0.01 && q.Trench.Count >= 3).ToList();
            if (run.Count > 0)
            {
                var m = run[run.Count / 2];
                var p = L(m, m.PipeX, Trench3D.ZAt(m.Ground, m.PipeX) + 0.5);
                s.Labels.Add(new Label3D { X = p.X, Y = p.Y, Z = p.Z, Span = m.Span, From = use[i].Sta, To = use[j].Sta, Text = $"D{m.Dn} · 토피 {m.Cover.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} m" });
            }
            i = j + 1;
        }
        return s;
    }

    /// <summary>벽에 붙는 상자(에어로사이트 wbox): 측점 f0~f1 · 벽면에서 안쪽으로 d0~d1(음수 = 벽 뒤 흙 속) · 높이 z0(f)~z1(f).</summary>
    private static void WBox(B b, Pair p, double f0, double f1, int side, double d0, double d1, Func<double, double> z0, Func<double, double> z1, (double, double, double) col, int mat, int span)
    {
        if (f1 - f0 < 1e-9) return;
        V3 C(double f, double d, double z) => p.At(f, p.Wall(f, side) - side * d, z);
        double[] zz = { z0(f0), z0(f1), z1(f0), z1(f1) };
        V3 a0 = C(f0, d0, zz[0]), a1 = C(f1, d0, zz[1]), a2 = C(f1, d1, zz[1]), a3 = C(f0, d1, zz[0]);
        V3 b0 = C(f0, d0, zz[2]), b1 = C(f1, d0, zz[3]), b2 = C(f1, d1, zz[3]), b3 = C(f0, d1, zz[2]);
        double sa0 = p.Sh(f0, side, zz[0]), sa1 = p.Sh(f1, side, zz[1]), sb0 = p.Sh(f0, side, zz[2]), sb1 = p.Sh(f1, side, zz[3]);
        b.Face(new[] { a0, a1, b1, b0 }, col, mat, span, new[] { sa0, sa1, sb1, sb0 });
        b.Face(new[] { a3, a2, b2, b3 }, col, mat, span, new[] { sa0, sa1, sb1, sb0 });
        b.Face(new[] { b0, b1, b2, b3 }, col, mat, span, new[] { sb0, sb1, sb1, sb0 });
        b.Face(new[] { a0, a1, a2, a3 }, col, mat, span, new[] { sa0, sa1, sa1, sa0 });
        b.Face(new[] { a0, a3, b3, b0 }, col, mat, span, new[] { sa0, sa0, sb0, sb0 });
        b.Face(new[] { a1, a2, b2, b1 }, col, mat, span, new[] { sa1, sa1, sb1, sb1 });
    }

    /// <summary>
    /// 관 한 줄기(이어진 점들)를 부품으로 그린다:
    ///   · 곡관이 놓인 점 = 앞뒤 직선에 닿는 호(곡률 반지름 = 규격표 R · 없으면 끝 길이로 정함) + 양 끝 소켓(조각이 둘이면 가운데에도)
    ///   · 곡관과 곡관 사이 = 직관 — 앞 부품의 끝에서 6 m 마다 소켓(남는 길이는 절단관)
    /// 소켓(주철관): 길이 Lb = 0.08 + 0.25 D · 반지름 1.18 r 의 통 + 0.4 Lb 로 좁아지는 목.
    /// </summary>
    private static void PipeRun(B b, List<V3> pts, List<TrenchSlice> src, double pipeLen)
    {
        int n = pts.Count;
        double r = Math.Max(src[0].PipeR, 0.005);
        double lb = 0.08 + 0.25 * 2 * r, rb = 1.18 * r;
        void Bell(V3 at, V3 dir)
        {
            b.Tube(at, at + dir * lb, rb, rb, ColBell, 24, caps: true);
            b.Tube(at + dir * lb, at + dir * (lb * 1.4), rb, r * 1.002, ColBell);
        }
        // 점마다: 곡관이면 앞 · 뒤로 물러나는 길이 t(곡관의 끝) — 이웃 길이의 45 % 를 넘지 않게
        var cut = new double[n];
        for (int i = 1; i + 1 < n; i++)
        {
            if (src[i].BendPieces <= 0) continue;
            V3 d0 = (pts[i] - pts[i - 1]).Unit(), d1 = (pts[i + 1] - pts[i]).Unit();
            double cs = Math.Clamp(d0.X * d1.X + d0.Y * d1.Y + d0.Z * d1.Z, -1, 1), th = Math.Acos(cs);
            if (th < 0.5 * Math.PI / 180) continue;
            double t = src[i].BendR > 0.01 ? src[i].BendR * Math.Tan(th / 2) : src[i].BendLeg > 0.01 ? src[i].BendLeg : 3 * r;
            t = Math.Max(t, 1.5 * r);
            cut[i] = Math.Min(t, 0.45 * Math.Min((pts[i] - pts[i - 1]).Len, (pts[i + 1] - pts[i]).Len));
        }
        // 곡관
        for (int i = 1; i + 1 < n; i++)
        {
            if (cut[i] <= 0) continue;
            V3 d0 = (pts[i] - pts[i - 1]).Unit(), d1 = (pts[i + 1] - pts[i]).Unit();
            V3 a = pts[i] - d0 * cut[i], e = pts[i] + d1 * cut[i];
            double cs = Math.Clamp(d0.X * d1.X + d0.Y * d1.Y + d0.Z * d1.Z, -1, 1), th = Math.Acos(cs);
            double rad = cut[i] / Math.Tan(th / 2);
            V3 o = pts[i] + (d1 - d0).Unit() * (rad / Math.Cos(th / 2));
            V3 u = (a - o).Unit(), w = (e - o).Unit();
            int seg = Math.Max(4, (int)Math.Ceiling(th * 180 / Math.PI / 6));
            V3 On(double f)
            {
                double s0 = Math.Sin((1 - f) * th) / Math.Sin(th), s1 = Math.Sin(f * th) / Math.Sin(th);
                return o + (u * s0 + w * s1) * rad;
            }
            var prev = a;
            for (int k = 1; k <= seg; k++) { var p = On(k / (double)seg); b.Tube(prev, p, r * 1.05, r * 1.05, ColBell, 24, caps: k == 1 || k == seg); prev = p; }
            Bell(a, d0 * -1);                       // 들어오는 쪽 소켓(직관을 받는다)
            Bell(e, d1);                            // 나가는 쪽 소켓
            if (src[i].BendPieces >= 2) { var m = On(0.5); var md = (On(0.52) - On(0.48)).Unit(); b.Tube(m - md * (lb * 0.5), m + md * (lb * 0.5), rb, rb, ColBell, 24, caps: true); }
        }
        // 직관: 부품 끝에서 다음 부품 시작까지 — 6 m 마다 소켓
        double run = 0;
        for (int i = 0; i + 1 < n; i++)
        {
            V3 d = (pts[i + 1] - pts[i]).Unit();
            V3 a = pts[i] + d * cut[i], e = pts[i + 1] - d * cut[i + 1];
            if (cut[i] > 0) run = 0;                // 곡관 끝에서 새 관이 시작한다
            double len = (e - a).Len;
            if (len < 1e-4) continue;
            b.Tube(a, e, r, r, ColPipe);
            // 추진 구간: 관 바깥에 케이싱(강관)을 한 겹 — 수직구 안에서 관을 감싼 모습으로 보인다
            double cr = Math.Min(src[i].CasingR, src[i + 1].CasingR);
            if (cr > r + 0.01) b.Tube(a, e, cr, cr, ColPanel, 24, caps: true);
            for (double st = pipeLen - run; st < len - 0.3; st += pipeLen) Bell(a + d * st, d);
            run = (run + len) % pipeLen;
        }
    }

    /// <summary>가로지르는 상자(에어로사이트 xbox): 측점 f0~f1 · 양쪽 벽에서 d 만큼 안쪽 사이 · 높이 z0~z1 (버팀대).</summary>
    private static void XBox(B b, Pair p, double f0, double f1, double d, double z0, double z1, (double, double, double) col, int mat, int span)
    {
        V3 C(double f, int side, double z) { double off = p.Wall(f, side) - side * d; return p.At(p.Fp(f, off), off, z); }
        V3 a0 = C(f0, 1, z0), a1 = C(f1, 1, z0), a2 = C(f1, -1, z0), a3 = C(f0, -1, z0), b0 = C(f0, 1, z1), b1 = C(f1, 1, z1), b2 = C(f1, -1, z1), b3 = C(f0, -1, z1);
        double fm = (f0 + f1) / 2, sl = p.Sh(fm, 1, z0), sh = p.Sh(fm, 1, z1);
        b.Face(new[] { a0, a1, a2, a3 }, col, mat, span, new[] { sl, sl, sl, sl });
        b.Face(new[] { b0, b1, b2, b3 }, col, mat, span, new[] { sh, sh, sh, sh });
        b.Face(new[] { a0, a3, b3, b0 }, col, mat, span, new[] { sl, sl, sh, sh });
        b.Face(new[] { a1, a2, b2, b1 }, col, mat, span, new[] { sl, sl, sh, sh });
        b.Face(new[] { a0, a1, b1, b0 }, col, mat, span, new[] { sl, sl, sh, sh });
        b.Face(new[] { a3, a2, b2, b3 }, col, mat, span, new[] { sl, sl, sh, sh });
    }

    /// <summary>버팀대의 높이들(에어로사이트 strutZ): 땅 아래 0.6 m · 깊으면(2.5 m 넘게) 바닥 위 0.9 m 에 한 단 더.</summary>
    public static List<double> StrutZ(double g, double zs, double d)
    {
        var res = new List<double>();
        double lo = zs + d + 0.25, z1 = Math.Max(g - 0.6, lo);
        if (z1 > g - 0.15) return res;
        res.Add(z1);
        if (g - zs > 2.5) { double z2 = Math.Max(lo, zs + 0.9); if (z1 - z2 >= 0.8) res.Add(z2); }
        return res;
    }

    /// <summary>
    /// 가시설 한 토막(에어로사이트 pitMesh.shore 의 치수 그대로):
    ///   조립식 · 조절식 = 2.5 m 판(두께 0.1 · 가로 보강 0.6 m 마다 · 이음 기둥) + 판마다 가운데 노란 버팀대(0.12 각 · 받침판)
    ///   H파일 = 1.8 m 마다 H형강(플랜지 둘 + 웨브) + 나무 토류판 + 버팀대(0.2 각) · 시트파일 = 0.8 m 주기의 꺾인 강판 + 버팀대(0.2 각)
    /// </summary>
    private static void Shore(B b, Pair p, int span)
    {
        double sa = p.A.Sta, sb = p.Bs.Sta, d = Math.Max(2 * p.A.PipeR, 0.1), emb = Math.Max(p.A.Embed, p.Bs.Embed);
        Func<double, double> zs = p.Zs;
        double Du(double m) => m / p.Len;
        void Strut(double sta, double w, (double, double, double) col, int mat, double din)
        {
            double f = p.F(sta);
            foreach (double z in StrutZ(p.Gmin(f), p.Zs(f), d))
            {
                XBox(b, p, f - Du(w / 2), f + Du(w / 2), din, z - w / 2, z + w / 2, col, mat, span);
                foreach (int sg in new[] { 1, -1 }) { double fc = p.Fp(f, p.Wall(f, sg) - sg * din); WBox(b, p, fc - Du(0.15), fc + Du(0.15), sg, din, din + 0.025, _ => z - 0.15, _ => z + 0.15, col, mat, span); }   // 받침판 = 버팀대 끝 자리
            }
        }
        switch (p.A.Kind)
        {
            case MethodKind.HPile:
            {
                const double Pitch = 1.8;
                for (double st = Math.Ceiling((sa - 1e-6) / Pitch) * Pitch; st < sb - 1e-6; st += Pitch)
                {
                    double f = p.F(st), fw = Du(0.15);
                    double f0 = Math.Max(0, f - fw), f1 = Math.Min(1, f + fw);
                    foreach (int sg in new[] { 1, -1 })
                    {
                        Func<double, double> z0 = q => p.Zs(q) - emb, z1 = q => p.G(q, sg) + 0.2;
                        WBox(b, p, f0, f1, sg, 0.01, 0.03, z0, z1, ColHp, Hp, span);
                        WBox(b, p, f0, f1, sg, -0.27, -0.25, z0, z1, ColHp, Hp, span);
                        WBox(b, p, Math.Max(0, f - Du(0.0075)), Math.Min(1, f + Du(0.0075)), sg, -0.25, 0.01, z0, z1, ColHp, Hp, span);
                    }
                }
                foreach (int sg in new[] { 1, -1 }) WBox(b, p, 0, 1, sg, -0.07, 0.01, zs, q => p.G(q, sg), ColWood, Wood, span);
                for (double st = Math.Ceiling((sa - 1e-6) / 3.6) * 3.6 + 0.9; st < sb - 1e-6; st += 3.6) Strut(st, 0.2, ColHp, Hp, 0.03);
                break;
            }
            case MethodKind.SheetPile:
            {
                const double PT = 0.8, T2 = 0.006;
                var prof = new[] { (0.0, 0.01), (0.25, 0.01), (0.4, 0.16), (0.65, 0.16), (0.8, 0.01) };
                for (double m0 = Math.Floor(sa / PT) * PT; m0 < sb - 1e-6; m0 += PT)
                    for (int i = 0; i + 1 < prof.Length; i++)
                    {
                        double u0 = m0 + prof[i].Item1, u1 = m0 + prof[i + 1].Item1, c0 = Math.Max(u0, sa), c1 = Math.Min(u1, sb);
                        if (c1 - c0 < 1e-4) continue;
                        double DAt(double u) => prof[i].Item2 + (prof[i + 1].Item2 - prof[i].Item2) * (u - u0) / (u1 - u0);
                        double e0 = DAt(c0), e1 = DAt(c1), f0 = p.F(c0), f1 = p.F(c1);
                        foreach (int sg in new[] { 1, -1 })
                        {
                            V3 C(double f, double dd, double z) => p.At(f, p.Wall(f, sg) - sg * dd, z);
                            double z00 = p.Zs(f0) - emb, z01 = p.Zs(f1) - emb, z10 = p.G(f0, sg) + 0.3, z11 = p.G(f1, sg) + 0.3;
                            double[] sh = { p.Sh(f0, sg, z00), p.Sh(f1, sg, z01), 1, 1 };
                            b.Face(new[] { C(f0, e0 + T2, z00), C(f1, e1 + T2, z01), C(f1, e1 + T2, z11), C(f0, e0 + T2, z10) }, ColSheet, Sheet, span, sh);
                            b.Face(new[] { C(f0, e0 - T2, z00), C(f1, e1 - T2, z01), C(f1, e1 - T2, z11), C(f0, e0 - T2, z10) }, ColSheet, Sheet, span, sh);
                            b.Face(new[] { C(f0, e0 - T2, z10), C(f1, e1 - T2, z11), C(f1, e1 + T2, z11), C(f0, e0 + T2, z10) }, ColSheet, Sheet, span);
                        }
                    }
                for (double st = Math.Ceiling((sa - 1e-6) / 3.2) * 3.2 + 1.6; st < sb - 1e-6; st += 3.2) Strut(st, 0.2, ColHp, Hp, 0.16);
                break;
            }
            default:
            {
                const double Mod = 2.5, TH = 0.1;
                for (double m0 = Math.Floor(sa / Mod) * Mod; m0 < sb - 1e-6; m0 += Mod)
                {
                    double m1 = m0 + Mod, c0 = Math.Max(m0, sa), c1 = Math.Min(m1, sb);
                    if (c1 - c0 < 1e-4) continue;
                    bool j0 = Math.Abs(c0 - m0) < 1e-6, j1 = Math.Abs(c1 - m1) < 1e-6;
                    double f0 = p.F(c0 + (j0 ? 0.012 : 0)), f1 = p.F(c1 - (j1 ? 0.012 : 0));
                    foreach (int sg in new[] { 1, -1 })
                    {
                        Func<double, double> top = q => p.G(q, sg) + 0.1;
                        double depth = Math.Max(p.G(f0, sg) - p.Zs(f0), p.G(f1, sg) - p.Zs(f1));
                        if (depth > 2.7)
                        {
                            WBox(b, p, f0, f1, sg, 0, TH, zs, q => p.Zs(q) + 2.4, ColPanel, Panel, span);
                            WBox(b, p, f0, f1, sg, 0, TH, q => p.Zs(q) + 2.43, top, ColPanel, Panel, span);
                        }
                        else WBox(b, p, f0, f1, sg, 0, TH, zs, top, ColPanel, Panel, span);
                        double r0 = p.F(c0 + (j0 ? 0.09 : 0)), r1 = p.F(c1 - (j1 ? 0.09 : 0));
                        for (double z = 0.45; z + 0.07 < Math.Min(p.G(f0, sg) - p.Zs(f0), p.G(f1, sg) - p.Zs(f1)); z += 0.6)
                        {
                            double zz = z;
                            WBox(b, p, r0, r1, sg, TH, TH + 0.035, q => p.Zs(q) + zz, q => p.Zs(q) + zz + 0.07, ColPanel, Panel, span);
                        }
                        if (j0) WBox(b, p, f0, p.F(c0 + 0.07), sg, 0, TH + 0.045, zs, top, ColPanel, Panel, span);
                        if (j1) WBox(b, p, p.F(c1 - 0.07), f1, sg, 0, TH + 0.045, zs, top, ColPanel, Panel, span);
                    }
                    double sc = (m0 + m1) / 2;
                    if (sc >= sa - 1e-6 && sc < sb - 1e-6) Strut(sc, 0.12, ColYel, Yel, TH);
                }
                break;
            }
        }
    }

    /// <summary>장면을 웹 화면이 읽는 2진 꼴로: [실수 개수(4바이트)][번호 개수(4바이트)][실수들(4바이트씩)][번호들(4바이트씩)].</summary>
    public static byte[] ToBinary(Scene3D s)
    {
        var buf = new byte[8 + s.V.Count * 4 + s.I.Count * 4];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 4), s.V.Count);
        BitConverter.TryWriteBytes(buf.AsSpan(4, 4), s.I.Count);
        Buffer.BlockCopy(s.V.ToArray(), 0, buf, 8, s.V.Count * 4);
        Buffer.BlockCopy(s.I.ToArray(), 0, buf, 8 + s.V.Count * 4, s.I.Count * 4);
        return buf;
    }
}
