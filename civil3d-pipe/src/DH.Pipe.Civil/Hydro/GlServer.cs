using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Npgsql;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «노드에 GL 넣는 것 외엔 의미가 없는데 빠르게 할 방법»] 사내 지도 서버에서 등고선을 <b>메모리로만</b> 받는다
/// (도면에 그리지 않고 지표면도 만들지 않는다). 접속 정보는 소스에 없다 — 설치 폴더의 키 파일(관로 것 먼저 · 없으면 부지정지 것).
/// 값(주소 · 계정)은 기록 · 화면에 적지 않는다. 이 파일은 캐드 부품을 쓰지 않는다(따로 떼어 시험할 수 있게).
/// </summary>
internal static class GlServer
{
    private const int DbSrid = 5186;          // 서버 원본 좌표계(중부원점 2010)
    private const int MaxRows = 400000;

    private sealed class Db { public string Host = "", Database = "", User = "", Password = ""; public int Port = 5432; public bool Ready => Host.Length > 0 && Database.Length > 0 && User.Length > 0; }

    private static IEnumerable<string> KeyFiles()
    {
        string here = Path.GetDirectoryName(typeof(GlServer).Assembly.Location) ?? "";
        yield return Path.Combine(here, "dh.keys.json");
        yield return Path.Combine(here, "..", "dh.keys.json");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "ApplicationPlugins", "DH.Grading.bundle", "Contents", "dh.keys.json");
    }

    private static Db Keys()
    {
        var d = new Db();
        foreach (string p in KeyFiles())
        {
            try
            {
                if (!File.Exists(p)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(p));
                if (!doc.RootElement.TryGetProperty("gisdb", out var g) || g.ValueKind != JsonValueKind.Object) continue;
                string S(string k) => g.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
                d.Host = S("host"); d.Database = S("database"); d.User = S("user"); d.Password = S("password");
                if (g.TryGetProperty("port", out var pt) && pt.ValueKind == JsonValueKind.Number && pt.TryGetInt32(out int port) && port > 0) d.Port = port;
                if (d.Ready) return d;
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        return d;
    }

    /// <summary>오류 글에서 접속 주소 · 계정을 가린다.</summary>
    private static string Clean(string msg, Db d)
    {
        foreach (string s in new[] { d.Host, d.User, d.Password, d.Database })
            if (s.Length > 2) msg = msg.Replace(s, "…");
        return msg.Split('\n')[0].Trim();
    }

    /// <summary>한 번에 묻는 칸 수 · 동시에 묻는 수.</summary>
    internal const int BatchCells = 300, Lanes = 4;
    /// <summary>등고선을 다듬는 정도(m). 크기와 상관없이 같게 — 실측 1208: 2 m 로 성기게 받으면 절점 1,743개 가운데 22개의 지반고가 1 m 넘게 달라졌다.</summary>
    private const double Simplify = 0.5;

    /// <summary>
    /// 모자란 칸의 등고선을 받아 묶음에 보탠다. 반환 = (됐나 · 알림 글).
    /// ★[JACK 1208 «군 · 시 단위 관망해석 — 빨리 노드에 GL»] 칸을 300개씩 묶어 넷씩 동시에 받는다(전: 한 번에 전부 — 4,000칸 한도 · 3,413칸에 21초).
    /// 실측 1208(실제 서버 · 다듬기 0.5 m): 관망 절점 1,743개(칸 372) 2.9초 · 20 km 네모(칸 2,809) 14초 · 76 MB.
    /// 일부 묶음만 실패하면 받은 것은 보태고 «일부만»으로 알린다(다시 누르면 모자란 칸만 받는다). <paramref name="progress"/>(끝난 묶음 · 전체)는 부른 쪽 스레드에서 불린다.
    /// </summary>
    internal static (bool Ok, string Note) Fill(ContourField field, IReadOnlyCollection<(int, int)> cells, int srid, Action<int, int>? progress = null)
    {
        if (cells.Count == 0) return (true, "");
        var d = Keys();
        if (!d.Ready) return (false, "서버 접속 정보 없음(키 파일) → 지반고를 못 읽음");
        var batches = ContourField.Batches(cells, BatchCells);
        const double simp = Simplify;
        var sw = Stopwatch.StartNew();
        string cs;
        try
        {
            cs = new NpgsqlConnectionStringBuilder
            {
                Host = d.Host, Port = d.Port, Database = d.Database, Username = d.User, Password = d.Password,
                SslMode = SslMode.Require, Timeout = 5, CommandTimeout = 120, Pooling = true,
            }.ConnectionString;
        }
        catch (Exception ex) { return (false, "서버 등고선 못 받음 — " + Clean(ex.Message, d)); }
        var got = new List<(double, P2[])>?[batches.Count];
        var errs = new string[batches.Count];
        int done = 0;
        // ★[중간 점검 1209 W10] 화면 스레드가 끝까지 기다려(묶음마다 질의 120초) 서버가 느리면 수 분 멈췄다 → 받기 한 번에 합계 60초 ·
        //   넘으면 새 묶음은 안 묻고 도는 질의는 취소 · 받은 묶음만 보탠다(아래 «일부만» 알림 · 다시 누르면 모자란 칸만)
        using var limit = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(FillLimitSec));
        void One(int i)
        {
            try
            {
                if (limit.IsCancellationRequested) errs[i] = $"시간 한도({FillLimitSec}초) 넘음";
                else got[i] = Fetch(cs, batches[i], srid, simp, limit.Token);
            }
            catch (Exception ex) { errs[i] = limit.IsCancellationRequested ? $"시간 한도({FillLimitSec}초) 넘음" : Clean(ex.InnerException?.Message ?? ex.Message, d); }
            BusyBar.Report(System.Threading.Interlocked.Increment(ref done), batches.Count);
        }
        if (batches.Count == 1) One(0);
        else
        {
            var job = System.Threading.Tasks.Task.Run(() => System.Threading.Tasks.Parallel.For(0, batches.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Lanes }, One));
            while (!job.Wait(150)) progress?.Invoke(System.Threading.Volatile.Read(ref done), batches.Count);
            progress?.Invoke(batches.Count, batches.Count);
        }
        int nLines = 0, nCells = 0, bad = 0; string err = "";
        for (int i = 0; i < batches.Count; i++)
        {
            if (got[i] is { } lines)
            {
                try { field.Add(batches[i], lines); nLines += lines.Count; nCells += batches[i].Count; }
                catch (Exception ex) { bad++; err = ex.Message; }
            }
            else { bad++; err = errs[i] ?? ""; }
        }
        if (bad == batches.Count) return (false, "서버 등고선 못 받음 — " + err);
        if (bad > 0) return (false, $"서버 등고선 일부만 받음(칸 {nCells:N0}/{cells.Count:N0} · {sw.ElapsedMilliseconds:N0} ms) — {err} → [서버에서 노드 ELV. 가져오기] 다시(모자란 칸만 받음)");
        return (true, $"서버 등고선 {nLines}가닥 · 칸 {cells.Count}개 · {sw.ElapsedMilliseconds} ms" + (batches.Count > 1 ? $" · 묶음 {batches.Count}개" : ""));
    }

    /// <summary>★[중간 점검 1209 W10] 등고선 받기 한 번의 합계 시간 한도(초).</summary>
    private const int FillLimitSec = 60;

    /// <summary>칸 한 묶음의 등고선(칸으로 잘린 것). 상한에 닿으면 잘린 채 «받음»으로 적지 않게 던진다. <paramref name="stop"/> 이 오면 도는 질의를 취소한다.</summary>
    private static List<(double, P2[])> Fetch(string cs, List<(int, int)> cells, int srid, double simp, System.Threading.CancellationToken stop)
    {
        var boxes = ContourField.Boxes(cells);
        // 칸(가로로 이어 붙인 네모)마다 색인으로 좁히고 → 도면 좌표계로 옮겨 네모로 자른다(행만 고르면 범위 밖 수 km 가 딸려 온다)
        const string sql = @"
WITH b AS (
  SELECT ST_MakeEnvelope(u.x0,u.y0,u.x1,u.y1,@srid) AS gd,
         ST_Transform(ST_MakeEnvelope(u.x0,u.y0,u.x1,u.y1,@srid), @dbsrid) AS g6
  FROM unnest(@x0::float8[], @y0::float8[], @x1::float8[], @y1::float8[]) AS u(x0,y0,x1,y1)
)
SELECT c.cont, ST_AsBinary(ST_Force2D(d.geom))
FROM b JOIN public.contour c ON c.geom && b.g6 AND ST_Intersects(c.geom, b.g6)
CROSS JOIN LATERAL ST_Dump(
  ST_SimplifyPreserveTopology(
    ST_CollectionExtract(ST_Intersection(ST_Transform(c.geom, @srid), b.gd), 2), @simp)) d
LIMIT @max";
        var lines = new List<(double, P2[])>();
        using var conn = new NpgsqlConnection(cs);
        conn.Open();
        using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("srid", srid);
        cmd.Parameters.AddWithValue("dbsrid", DbSrid);
        cmd.Parameters.AddWithValue("x0", boxes.Select(q => q.X0).ToArray());
        cmd.Parameters.AddWithValue("y0", boxes.Select(q => q.Y0).ToArray());
        cmd.Parameters.AddWithValue("x1", boxes.Select(q => q.X1).ToArray());
        cmd.Parameters.AddWithValue("y1", boxes.Select(q => q.Y1).ToArray());
        cmd.Parameters.AddWithValue("simp", simp);
        cmd.Parameters.AddWithValue("max", MaxRows);
        using var cancel = stop.Register(() => { try { cmd.Cancel(); } catch (Exception ignored) { PipeLog.Swallow(ignored); } });      // ★[중간 점검 1209 W10] 시간 한도 — 서버의 질의를 멈춘다
        stop.ThrowIfCancellationRequested();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            stop.ThrowIfCancellationRequested();
            if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
            double z = Convert.ToDouble(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
            var pts = Line((byte[])r.GetValue(1));
            if (pts != null && pts.Length >= 2) lines.Add((z, pts));
        }
        if (lines.Count >= MaxRows) throw new InvalidOperationException($"서버 등고선이 너무 많음({lines.Count:N0}가닥)");
        return lines;
    }

    /// <summary>
    /// ★[JACK 1203 «좌표계가 난립 — 알기 쉽게 · 사용자가 직관적으로»] 점들을 한 좌표계에서 다른 좌표계로 옮긴다(서버의 좌표 변환 — 원점 · 타원체가 달라도 정확).
    /// 못 하면 null + 까닭.
    /// </summary>
    internal static (List<P2>? Pts, string Note) Transform(IReadOnlyList<P2> pts, int from, int to)
    {
        if (from == to || pts.Count == 0) return (pts.ToList(), "");
        var d = Keys();
        if (!d.Ready) return (null, "서버 접속 정보 없음(키 파일)");
        try
        {
            string cs = new NpgsqlConnectionStringBuilder
            {
                Host = d.Host, Port = d.Port, Database = d.Database, Username = d.User, Password = d.Password,
                SslMode = SslMode.Require, Timeout = 5, CommandTimeout = 120, Pooling = true,
            }.ConnectionString;
            const string sql = @"
SELECT ST_X(g), ST_Y(g)
FROM (SELECT u.ord, ST_Transform(ST_SetSRID(ST_MakePoint(u.x, u.y), @from), @to) AS g
      FROM unnest(@xs::float8[], @ys::float8[]) WITH ORDINALITY AS u(x, y, ord)) q
ORDER BY ord";
            var res = new List<P2>(pts.Count);
            using var conn = new NpgsqlConnection(cs);
            conn.Open();
            using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("from", from); cmd.Parameters.AddWithValue("to", to);
            cmd.Parameters.AddWithValue("xs", pts.Select(q => q.X).ToArray());
            cmd.Parameters.AddWithValue("ys", pts.Select(q => q.Y).ToArray());
            using var r = cmd.ExecuteReader();
            while (r.Read()) res.Add(new P2(r.GetDouble(0), r.GetDouble(1)));
            return res.Count == pts.Count ? (res, "") : (null, "서버가 점의 수를 다르게 돌려줌");
        }
        catch (Exception ex) { return (null, "좌표 변환 실패 — " + Clean(ex.InnerException?.Message ?? ex.Message, d)); }
    }

    /// <summary>WKB 선(LineString) → 점들. 다른 꼴이면 null.</summary>
    private static P2[]? Line(byte[] b)
    {
        if (b.Length < 9) return null;
        bool le = b[0] == 1;
        uint U(int o) => le ? BitConverter.ToUInt32(b, o) : (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
        double D(int o)
        {
            if (le == BitConverter.IsLittleEndian) return BitConverter.ToDouble(b, o);
            var t = new byte[8]; Array.Copy(b, o, t, 0, 8); Array.Reverse(t); return BitConverter.ToDouble(t, 0);
        }
        if ((U(1) & 0xFF) != 2) return null;
        int n = (int)U(5);
        if (n < 2 || b.Length < 9 + n * 16) return null;
        var p = new P2[n];
        for (int i = 0; i < n; i++) p[i] = new P2(D(9 + i * 16), D(9 + i * 16 + 8));
        return p;
    }
}
