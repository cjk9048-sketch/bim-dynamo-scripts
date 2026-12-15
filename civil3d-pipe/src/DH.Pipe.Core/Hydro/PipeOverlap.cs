using System;
using System.Collections.Generic;
using System.Linq;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1214 «이미 도면에 관로가 있는 상태에서 SHP 를 가져오면 겹쳐져서 생성 — 막을 방법» · «연결된 모양은 똑같은데 나눠진 길이가 다를 경우는?»]
/// 새로 가져올 관이 «이미 있는 관이 깔린 자리»를 지나는지 본다 — 관 단위(양 끝 · 길이)가 아니라 자리로 견주므로 나뉜 자리가 달라도 걸러진다.
///   · 통째로 겹침 = 건너뜀(먼저 있던 관과 그 속성이 남는다)
///   · 일부만 겹침 = 겹친 부분만 잘라 버리고 새로 뻗은 부분만 가져옴(잘린 끝은 기존 관 위로 붙임)
///   · 겹침 = 기존 관에서 tol 안이고 «나란한»(방향 차이 15° 안) 자리 — 건너가거나 T 자로 붙는 관은 겹침이 아니다
/// [독립 검토 1214] 반영: 끊는 점은 남는 조각의 끝으로만 씀(가운데 꼭짓점으로 안 남김) · 방향 조건 · 칸 등록은 토막을 따라(먼 엉터리 꼭짓점에도 안 멈춤) ·
///   가운데만 벗어난 칸도 경계를 찾음 · 기존 관 바로 곁(2·tol)에만 남은 조각은 버림(꼭짓점이 다른 같은 곡선) · 속성 견줄 관 = 길이 가운데 자리의 관
/// </summary>
public static class PipeOverlap
{
    /// <param name="Parts">가져올 관마다 남길 조각(빈 목록 = 건너뜀 · 손대지 않은 관은 원래 꼭짓점 그대로 한 조각).</param>
    /// <param name="Skipped">통째로 겹쳐 건너뛴 관 수.</param>
    /// <param name="Trimmed">일부가 겹쳐 잘라 낸 관 수.</param>
    /// <param name="AttrDiff">건너뛴 관 가운데 기존 관과 속성(관경 등)이 다른 수.</param>
    /// <param name="CutLen">버린 길이의 합(m).</param>
    public sealed record Result(List<List<List<P2>>> Parts, int Skipped, int Trimmed, int AttrDiff, double CutLen);

    /// <summary>겹침으로 보는 가장 짧은 나란한 길이(m) — 이보다 짧게 스치는 것은 겹침이 아니다. 남는 조각도 이보다 짧으면 버린다.</summary>
    public const double MinRun = 0.5;
    /// <summary>겹침으로 보는 거리(m) — 같은 관을 두 자료가 조금 다르게 적은 차이(반올림 · 좌표 변환)를 덮는 값.</summary>
    public const double Tol = 0.05;
    private const double Step = 1.0, Cell = 10.0;
    private static readonly double CosPar = Math.Cos(15 * Math.PI / 180);

    public static Result Filter(IReadOnlyList<RawPipe> have, IReadOnlyList<RawPipe> incoming, double tol = Tol, Func<RawPipe, RawPipe, bool>? differ = null)
    {
        tol = Math.Max(tol, 1e-4);
        double minRun = Math.Max(MinRun, 4 * tol);
        differ ??= (a, b) => a.DiaMm >= 1 && b.DiaMm >= 1 && Math.Abs(a.DiaMm - b.DiaMm) > 0.5;
        // 칸 등록 — 토막을 따라가며(칸 반 간격) 둘레 3 × 3 칸에: 칸 수가 토막 길이에 비례한다(범위 상자 전체가 아니라)
        var cells = new Dictionary<(long, long), List<(int Pipe, int Seg)>>();
        double reach = Math.Max(tol * 2, 0.5);
        for (int i = 0; i < have.Count; i++)
        {
            var pts = have[i].Pts;
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                P2 a = pts[k], b = pts[k + 1];
                double len = RawPipe.Dist(a, b);
                if (!(len < 1e7)) continue;      // 숫자가 아닌 좌표 · 터무니없이 긴 토막(엉터리 꼭짓점)은 견줄 관에서 뺀다
                int n = Math.Max(1, (int)Math.Ceiling(len / (Cell * 0.5)));
                long lx = long.MinValue, ly = long.MinValue;
                for (int j = 0; j <= n; j++)
                {
                    double x = a.X + (b.X - a.X) * j / n, y = a.Y + (b.Y - a.Y) * j / n;
                    long cx = (long)Math.Floor(x / Cell), cy = (long)Math.Floor(y / Cell);
                    if (cx == lx && cy == ly) continue;
                    lx = cx; ly = cy;
                    for (long ix = cx - 1; ix <= cx + 1; ix++)
                        for (long iy = cy - 1; iy <= cy + 1; iy++)
                        {
                            var l = cells.TryGetValue((ix, iy), out var had) ? had : cells[(ix, iy)] = new();
                            if (l.Count == 0 || l[^1] != (i, k)) l.Add((i, k));
                        }
                }
            }
        }
        // 그 점에서 within 안의 기존 관(가장 가까운 것) — 없으면 −1. (dx, dy) = 새 관의 그 자리 방향(0 이면 방향을 안 봄). Q = 그 관 위의 가장 가까운 점
        (int Pipe, P2 Q) Near(P2 p, double dx, double dy, double within)
        {
            int best = -1; double bd = within; P2 bq = p;
            if (!cells.TryGetValue(((long)Math.Floor(p.X / Cell), (long)Math.Floor(p.Y / Cell)), out var l)) return (-1, p);
            double dl = Math.Sqrt(dx * dx + dy * dy);
            foreach (var (pi, k) in l)
            {
                P2 a = have[pi].Pts[k], b = have[pi].Pts[k + 1];
                double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / l2, 0, 1);
                var q = new P2(a.X + vx * t, a.Y + vy * t);
                double d = RawPipe.Dist(p, q);
                if (d > bd) continue;
                if (dl > 1e-9 && l2 > 1e-18 && Math.Abs(dx * vx + dy * vy) < CosPar * dl * Math.Sqrt(l2)) continue;      // 나란하지 않음(건넘 · T)
                bd = d; best = pi; bq = q;
            }
            return (best, bq);
        }
        static P2 Lerp(P2 a, P2 b, double f) => new(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
        static double LenOfLine(List<P2> l) { double s = 0; for (int k = 0; k + 1 < l.Count; k++) s += RawPipe.Dist(l[k], l[k + 1]); return s; }

        var parts = new List<List<List<P2>>>(incoming.Count);
        int skipped = 0, trimmed = 0, attr = 0; double cut = 0;
        foreach (var q in incoming)
        {
            var src = q.Pts;
            if (cells.Count == 0 || src.Count < 2) { parts.Add(new() { src }); continue; }
            // 표본(꼭짓점 + 토막을 Step 안으로 나눈 점) — S = 처음부터의 길이 · Vtx = 원래 꼭짓점인가 · Host = 겹친 기존 관
            var sm = new List<(P2 P, double S, int Host, bool Vtx, double Dx, double Dy)>();
            double acc = 0;
            for (int k = 0; k + 1 < src.Count; k++)
            {
                double len = RawPipe.Dist(src[k], src[k + 1]);
                double dx = src[k + 1].X - src[k].X, dy = src[k + 1].Y - src[k].Y;
                int n = Math.Max(1, (int)Math.Ceiling(len / Step));
                for (int j = sm.Count == 0 ? 0 : 1; j <= n; j++)
                {
                    P2 p = j == n ? src[k + 1] : Lerp(src[k], src[k + 1], (double)j / n);
                    int host = Near(p, dx, dy, tol).Pipe;
                    // 꺾이는 꼭짓점 — 앞 토막 방향으로 안 맞아도 뒤 토막 방향으로 맞으면 겹침
                    if (host < 0 && j == n && k + 2 < src.Count) host = Near(p, src[k + 2].X - src[k + 1].X, src[k + 2].Y - src[k + 1].Y, tol).Pipe;
                    sm.Add((p, acc + len * j / n, host, j == 0 || j == n, dx, dy));
                }
                acc += len;
            }
            double total = acc;
            if (total < 1e-9 || !sm.Any(s => s.Host >= 0)) { parts.Add(new() { src }); continue; }
            // 끊는 자리(겹침이 바뀌는 곳)를 넣은 점 목록 + 구간마다 겹침 여부. 끊는 점은 Vtx = false — 남는 조각의 «끝»으로만 쓰인다
            var pt = new List<(P2 P, double S, bool Vtx)>(); var cov = new List<bool>();
            pt.Add((sm[0].P, sm[0].S, true));
            for (int k = 0; k + 1 < sm.Count; k++)
            {
                var a = sm[k]; var b = sm[k + 1];
                double dx = b.Dx, dy = b.Dy;      // 이 구간의 방향(b 가 속한 토막)
                bool On(double f) => Near(Lerp(a.P, b.P, f), dx, dy, tol).Pipe >= 0;
                // f0(상태 s0) ~ f1(상태 !s0) 사이의 바뀌는 자리
                (double F, P2 P) Edge(double f0, double f1, bool s0)
                {
                    double lo = f0, hi = f1;
                    for (int it = 0; it < 12; it++) { double m = (lo + hi) / 2; if (On(m) == s0) lo = m; else hi = m; }
                    double f = s0 ? lo : hi;      // 겹친 쪽의 끝
                    P2 e = Lerp(a.P, b.P, f);
                    var snap = Near(e, dx, dy, tol * 1.5);
                    return (f, snap.Pipe >= 0 ? snap.Q : e);
                }
                void Add(double f, P2 p, bool vtx, bool c) { pt.Add((p, a.S + (b.S - a.S) * f, vtx)); cov.Add(c); }
                bool aOn = a.Host >= 0 || On(0), bOn = b.Host >= 0 || On(1), mid = On(0.5);
                if (aOn == bOn && mid == aOn) { Add(1, b.P, b.Vtx, aOn); continue; }
                if (aOn == bOn)
                {
                    // 양 끝은 같은데 가운데만 다름(기존 관 사이의 벌어진 자리 · 잠깐 스침) — 양쪽에서 경계를 찾는다
                    var e1 = Edge(0, 0.5, aOn); var e2 = Edge(1, 0.5, bOn);
                    Add(e1.F, e1.P, false, aOn); Add(e2.F, e2.P, false, !aOn); Add(1, b.P, b.Vtx, bOn);
                    continue;
                }
                var e0 = Edge(0, 1, aOn);
                Add(e0.F, e0.P, false, aOn); Add(1, b.P, b.Vtx, bOn);
            }
            // 이어진 구간을 묶는다 → (처음 점 번호, 끝 점 번호, 겹침)
            var runs = new List<(int A, int B, bool Cov)>();
            for (int k = 0; k < cov.Count; k++)
            {
                if (runs.Count > 0 && runs[^1].Cov == cov[k]) runs[^1] = (runs[^1].A, k + 1, cov[k]);
                else runs.Add((k, k + 1, cov[k]));
            }
            double LenOf((int A, int B, bool Cov) r) => pt[r.B].S - pt[r.A].S;
            // 짧게 스친 겹침은 겹침이 아니다 — 관 전체가 겹친 것만 길이와 상관없이 겹침
            for (int k = 0; k < runs.Count; k++) if (runs[k].Cov && runs.Count > 1 && LenOf(runs[k]) < minRun) runs[k] = (runs[k].A, runs[k].B, false);
            var merged = new List<(int A, int B, bool Cov)>();
            foreach (var r in runs) { if (merged.Count > 0 && merged[^1].Cov == r.Cov) merged[^1] = (merged[^1].A, r.B, r.Cov); else merged.Add(r); }
            if (merged.All(r => !r.Cov)) { parts.Add(new() { src }); continue; }
            var keep = new List<List<P2>>();
            foreach (var r in merged.Where(r => !r.Cov))
            {
                if (LenOf(r) < minRun) continue;      // 겹친 관 끝에 남은 자투리
                var line = new List<P2>();
                for (int k = r.A; k <= r.B; k++)
                    if (k == r.A || k == r.B || pt[k].Vtx) { if (line.Count == 0 || RawPipe.Dist(line[^1], pt[k].P) > 1e-9) line.Add(pt[k].P); }
                if (line.Count < 2) continue;
                // 꼭짓점이 다른 같은 곡선(현 사이가 tol 을 살짝 넘음) — 조각 전체가 기존 관 바로 곁(2·tol)이면 새로 뻗은 것이 아니다
                bool beside = true;
                for (int k = 0; k + 1 < line.Count && beside; k++)
                {
                    int n = Math.Max(1, (int)Math.Ceiling(RawPipe.Dist(line[k], line[k + 1]) / 0.5));
                    for (int j = 0; j <= n && beside; j++) if (Near(Lerp(line[k], line[k + 1], (double)j / n), 0, 0, tol * 2).Pipe < 0) beside = false;
                }
                if (!beside) keep.Add(line);
            }
            cut += Math.Max(0, total - keep.Sum(LenOfLine));
            if (keep.Count == 0)
            {
                skipped++;
                // 속성을 견줄 기존 관 = 길이 가운데 자리의 관(없으면 겹친 표본 가운데 가장 많이 나온 관)
                var midS = sm.Where(s => s.Host >= 0).OrderBy(s => Math.Abs(s.S - total / 2)).First();
                if (differ(q, have[midS.Host])) attr++;
            }
            else trimmed++;
            parts.Add(keep);
        }
        return new Result(parts, skipped, trimmed, attr, cut);
    }
}
