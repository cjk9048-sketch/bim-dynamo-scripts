using System.Globalization;
using DH.Pipe.Core.Export;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1209 남은 일 ① «SHP 를 불러온 뒤 원본 줄 수 · 순서가 바뀌면 열이 어긋남»] 불러온 SHP 의 줄 지문.
/// 관은 원본의 «줄 번호»(Source = «SHP:12.3»)만 들고 있다 — 불러온 뒤 누가 GIS 에서 줄을 넣거나 지우거나 차례를 바꾸면
/// 같은 번호가 다른 관의 줄을 가리켜, 편집기의 원본 열 · [✓ 적용](다시 읽기)이 다른 관의 값을 읽는다.
/// 그래서 불러올 때 줄마다 지문 둘을 남기고, 다시 읽을 때 «옛 줄 → 지금 줄»을 맞춘다.
///   지문 = 속성 지문(속성 값) · 모양 지문(조각 수 + 조각마다 첫 점 · 끝 점 mm) — FNV-1a 64비트. 온 지문 = 둘을 섞은 것(저장하지 않고 셈).
///   ① 온 지문이 같은 줄 → 그 줄(같은 지문이 여럿이면 차례대로 — 내용이 똑같으니 차례가 바뀌어도 해가 없다).
///   ② 모양 지문이 같은 줄 → «내용이 바뀐 줄»(GIS 에서 값만 고침 — 한 열을 통째로 다시 셈 해도 찾는다).
///   ③ 속성 지문이 같은 줄 → «모양이 바뀐 줄»(GIS 끝점 맞춤 정리처럼 값은 그대로 두고 끝점만 옮김).
///   ★[중간 점검 1209 독립 검토 1 · 13] ② · ③ 은 그 지문이 짝 없는 옛 줄과 짝 없는 지금 줄 «양쪽에 하나뿐»일 때만 짝짓는다
///   (끝점이 같은 두 관 가운데 하나를 지우고 다른 하나를 고치면, 앞에서부터 짝지어 지운 관이 남은 관의 값을 읽었다).
///   ④ 그래도 없으면 0(원본에서 없어짐) — 그 관의 원본 열은 빈칸으로 두고 알린다.
///   ★[중간 점검 1209] «이웃 줄이 맞춰진 자리 옆이면 같은 줄로 짐작»은 뺐다 — 줄을 지우고 그 자리에 다른 관을 넣으면 다른 관으로 짝지어
///   고친 값이 엉뚱한 관에 붙었다. 값과 모양을 다 바꾼 줄은 짐작하지 않고 «없어짐 + 새 줄»로 알린다(빈칸이 틀린 값보다 낫다).
/// 관 출처(Source)는 바꾸지 않는다(EPANET 값 편집의 열쇠라서) — 읽을 때마다 맞춘 표로 지금 줄을 찾는다.
/// </summary>
public static class ShpRows
{
    private const ulong Offset = 14695981039346656037UL, Prime = 1099511628211UL;

    private static ulong Add(ulong h, string s)
    {
        foreach (char c in s) { h ^= c; h *= Prime; }
        h ^= 0x1F; h *= Prime;      // 칸 구분(«ab» + «c» 와 «a» + «bc» 가 같아지지 않게)
        return h;
    }
    private static string Mm(double v) => Math.Round(v * 1000.0).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>모양 지문 — 조각 수 · 조각마다 첫 점 · 끝 점(mm 로 반올림).</summary>
    public static ulong GeoSig(ShapeRec rec)
    {
        ulong h = Add(Offset, rec.Parts.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var part in rec.Parts)
        {
            if (part.Count == 0) { h = Add(h, "-"); continue; }
            var a = part[0]; var b = part[^1];
            h = Add(Add(Add(Add(h, Mm(a.X)), Mm(a.Y)), Mm(b.X)), Mm(b.Y));
        }
        return h;
    }

    /// <summary>속성 지문 — 속성 값(앞뒤 빈칸 뺌).</summary>
    public static ulong AttrSig(ShapeRec rec)
    {
        ulong h = Offset;
        foreach (string a in rec.Attr) h = Add(h, (a ?? "").Trim());
        return h;
    }

    /// <summary>온 지문 — 속성 지문과 모양 지문을 섞은 것.</summary>
    public static ulong Full(ulong attr, ulong geo) => Add(Add(Offset, attr.ToString(CultureInfo.InvariantCulture)), geo.ToString(CultureInfo.InvariantCulture));

    /// <summary>온 지문(한 줄).</summary>
    public static ulong Sig(ShapeRec rec) => Full(AttrSig(rec), GeoSig(rec));

    /// <summary>모든 줄의 지문을 글 하나로(레이어에 저장) — 줄마다 16바이트(속성 지문 · 모양 지문) · Base64.</summary>
    public static string Sigs(ShapeFile shp)
    {
        var bytes = new byte[shp.Records.Count * 16];
        for (int i = 0; i < shp.Records.Count; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 16, 8), AttrSig(shp.Records[i]));
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 16 + 8, 8), GeoSig(shp.Records[i]));
        }
        return Convert.ToBase64String(bytes);
    }

    /// <summary>저장한 지문 글 → 줄마다 (속성 지문 · 모양 지문) — 비었거나(빈칸만 · 0줄) 깨졌으면 null(→ 부르는 쪽은 지금 파일을 기준으로 삼음).</summary>
    public static (ulong[] Attr, ulong[] Geo)? Parse(string sigs)
    {
        if (string.IsNullOrWhiteSpace(sigs)) return null;
        try
        {
            var bytes = Convert.FromBase64String(sigs);
            if (bytes.Length == 0 || bytes.Length % 16 != 0) return null;
            int m = bytes.Length / 16;
            var attr = new ulong[m]; var geo = new ulong[m];
            for (int i = 0; i < m; i++) { attr[i] = BitConverter.ToUInt64(bytes, i * 16); geo[i] = BitConverter.ToUInt64(bytes, i * 16 + 8); }
            return (attr, geo);
        }
        catch (FormatException) { return null; }
    }

    /// <summary>맞춘 결과 — 옛 줄 번호(1부터) → 지금 줄 번호(1부터 · 0 = 없어짐).</summary>
    public sealed class Match
    {
        public int[] NewOf { get; init; } = Array.Empty<int>();
        /// <summary>파일이 불러올 때와 똑같다(줄 수 · 지문 모두).</summary>
        public bool Same { get; init; }
        /// <summary>자리만 바뀐 줄 · 내용이 바뀐 줄(② — 모양은 같고 값이 바뀜) · 없어진 줄 · 새로 생긴 줄(옛 줄과 짝이 없는 지금 줄).</summary>
        public int Moved { get; init; }
        public int Edited { get; init; }
        public int Gone { get; init; }
        public int Added { get; init; }
        public int OldCount => NewOf.Length;
        public int NowCount { get; init; }
        public int Now(int oldRow) => oldRow >= 1 && oldRow <= NewOf.Length ? NewOf[oldRow - 1] : 0;
        /// <summary>알릴 글(«줄 수 100 → 98 · 자리 바뀜 3 · 내용 바뀜 1 · 없어짐 2») — 같으면 빈 글.</summary>
        public string Note()
        {
            if (Same) return "";
            var s = new List<string>();
            if (OldCount != NowCount) s.Add($"줄 수 {OldCount:N0} → {NowCount:N0}");
            if (Moved > 0) s.Add($"자리 바뀜 {Moved:N0}");
            if (Edited > 0) s.Add($"내용 바뀜 {Edited:N0}");
            if (Gone > 0) s.Add($"없어짐 {Gone:N0}");
            if (Added > 0) s.Add($"새 줄 {Added:N0}");
            return string.Join(" · ", s);
        }
    }

    /// <summary>저장한 지문(불러올 때) ↔ 지금 파일.</summary>
    public static Match Align((ulong[] Attr, ulong[] Geo) old, ShapeFile now)
    {
        int n = now.Records.Count;
        var attr = new ulong[n]; var geo = new ulong[n];
        for (int j = 0; j < n; j++) { attr[j] = AttrSig(now.Records[j]); geo[j] = GeoSig(now.Records[j]); }
        return Align(old.Attr, old.Geo, attr, geo);
    }

    /// <summary>지문 배열끼리 맞춘다(속성 지문 · 모양 지문 — 길이가 줄 수와 같아야 함).</summary>
    public static Match Align(ulong[] oldAttr, ulong[] oldGeo, ulong[] curAttr, ulong[] curGeo)
    {
        int m = Math.Min(oldAttr.Length, oldGeo.Length), n = Math.Min(curAttr.Length, curGeo.Length);
        var oldFull = new ulong[m]; var curFull = new ulong[n];
        for (int i = 0; i < m; i++) oldFull[i] = Full(oldAttr[i], oldGeo[i]);
        for (int j = 0; j < n; j++) curFull[j] = Full(curAttr[j], curGeo[j]);
        if (m == n && oldFull.AsSpan().SequenceEqual(curFull))
            return new Match { NewOf = Enumerable.Range(1, m).ToArray(), Same = true, NowCount = n };
        var newOf = new int[m];
        var taken = new bool[n];
        var edited = new bool[m];
        // ① 온 지문 — 차례대로(같은 지문이 여럿이면 앞의 것부터 · 내용이 똑같으니 해가 없다)
        var by = new Dictionary<ulong, Queue<int>>();
        for (int j = 0; j < n; j++)
        {
            if (!by.TryGetValue(curFull[j], out var q)) by[curFull[j]] = q = new Queue<int>();
            q.Enqueue(j);
        }
        for (int i = 0; i < m; i++)
        {
            if (!by.TryGetValue(oldFull[i], out var q) || q.Count == 0) continue;
            int j = q.Dequeue(); newOf[i] = j + 1; taken[j] = true;
        }
        // ② 모양 지문 · ③ 속성 지문 — 짝 없는 옛 줄 · 지금 줄 양쪽에 그 지문이 하나뿐일 때만(아니면 짐작하지 않음)
        void Unique(ulong[] o, ulong[] c)
        {
            var oc = new Dictionary<ulong, (int Count, int At)>();
            for (int i = 0; i < m; i++) if (newOf[i] == 0) oc[o[i]] = oc.TryGetValue(o[i], out var t) ? (t.Count + 1, t.At) : (1, i);
            var cc = new Dictionary<ulong, (int Count, int At)>();
            for (int j = 0; j < n; j++) if (!taken[j]) cc[c[j]] = cc.TryGetValue(c[j], out var t) ? (t.Count + 1, t.At) : (1, j);
            foreach (var (sig, ov) in oc)
            {
                if (ov.Count != 1 || !cc.TryGetValue(sig, out var cv) || cv.Count != 1) continue;
                newOf[ov.At] = cv.At + 1; taken[cv.At] = true; edited[ov.At] = true;
            }
        }
        Unique(oldGeo, curGeo);
        Unique(oldAttr, curAttr);
        int moved = 0, ed = 0, gone = 0;
        for (int i = 0; i < m; i++)
        {
            if (newOf[i] == 0) gone++;
            else if (edited[i]) ed++;
            else if (newOf[i] != i + 1) moved++;
        }
        return new Match { NewOf = newOf, Moved = moved, Edited = ed, Gone = gone, Added = taken.Count(t => !t), NowCount = n };
    }

    /// <summary>
    /// 관 출처 «SHP:12.3» → 지금 줄로 바꾼 출처(«SHP:15.3») — SHP 출처가 아니거나 없어진 줄이면 null.
    /// 지금 제품 코드는 쓰지 않는다(관 출처는 EPANET 값 편집의 열쇠라 바꾸지 않음 — 읽을 때 Match.Now 로 찾음). 출처를 옮겨야 할 때를 위한 것 · 시험이 지킴.
    /// </summary>
    public static string? MapSource(string source, Match match)
    {
        if (!source.StartsWith("SHP:", StringComparison.Ordinal)) return null;
        string t = source[4..];
        int cut = 0; while (cut < t.Length && char.IsAsciiDigit(t[cut])) cut++;
        if (cut == 0 || !int.TryParse(t.AsSpan(0, cut), NumberStyles.None, CultureInfo.InvariantCulture, out int r)) return null;
        int nr = match.Now(r);
        return nr == 0 ? null : "SHP:" + nr.ToString(CultureInfo.InvariantCulture) + t[cut..];
    }
}
