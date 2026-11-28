namespace DH.Pipe.Core.Model;

/// <summary>지층 창의 층 하나(도면표시이름 · 수량 분류).</summary>
public sealed class BoreLayer
{
    public string Name { get; set; } = "";
    /// <summary>수량 분류: 0 토사 · 1 풍화암 · 2 연암 · 3 보통암 · 4 경암.</summary>
    public int Rock { get; set; }
}

/// <summary>보링공 하나. 지반고는 넣지 않는다 — 원지반에서 읽는다.</summary>
public sealed class BoreHole
{
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>지하수위 — 층별 GL값이면 표고 · 층별 두께면 심도(지반에서 아래로). 모르면 비움.</summary>
    public double? Water { get; set; }
    /// <summary>층마다 넣은 값(층 목록과 같은 차례) — 층별 GL값이면 그 암층의 상단 표고 · 층별 두께면 두께. 모르면 비움.</summary>
    public List<double?> V { get; set; } = new();
}

/// <summary>
/// 관로 지층 창의 자료 — 도면 안에 둔다(부지정지 지층 창과 같은 꼴: ① 지층 높이 설정(층별 GL값 · 층별 두께) ② 보링공).
/// 층별 GL값: 암층(풍화암 · 연암 · 보통암 · 경암)마다 상단 표고 — 지표에서 첫 암선까지는 저절로 토사.
/// 층별 두께: 층(표토 · 풍화토 · 풍화암 · 연암 · 보통암 · 경암)마다 두께 — 원지반에서 두께만큼씩 내려간다.
/// </summary>
public sealed class BoreData
{
    /// <summary>층별 두께로 넣는가(false = 층별 GL값 · 기본).</summary>
    public bool ByThickness { get; set; }
    public List<BoreLayer> Layers { get; set; } = new();
    public List<BoreHole> Holes { get; set; } = new();
    /// <summary>평면 표식 크기 배율(1 = 종이 지름 4 mm).</summary>
    public double MarkScale { get; set; } = 1.0;

    /// <summary>방식에 따른 층 목록(부지정지와 같다).</summary>
    public static List<BoreLayer> Seed(bool byThickness)
    {
        var rocks = new List<BoreLayer>
        {
            new() { Name = "풍화암", Rock = 1 }, new() { Name = "연암", Rock = 2 }, new() { Name = "보통암", Rock = 3 }, new() { Name = "경암", Rock = 4 },
        };
        if (!byThickness) return rocks;
        rocks.Insert(0, new BoreLayer { Name = "풍화토", Rock = 0 });
        rocks.Insert(0, new BoreLayer { Name = "표토", Rock = 0 });
        return rocks;
    }

    /// <summary>공마다 값 칸 수를 층 수에 맞춘다(모자라면 빈 칸 · 남으면 버림).</summary>
    public void Normalize()
    {
        if (Layers.Count == 0) Layers = Seed(ByThickness);
        foreach (var h in Holes)
        {
            while (h.V.Count < Layers.Count) h.V.Add(null);
            if (h.V.Count > Layers.Count) h.V.RemoveRange(Layers.Count, h.V.Count - Layers.Count);
        }
    }

    /// <summary>
    /// 공 하나의 층 값을 계산에 쓸 꼴로 다듬는다(층 수만큼 · 모르면 NaN). 계산과 미리보기가 이 한 규칙을 쓴다.
    /// ① 넣은 값의 앞 · 사이에 있는 빈칸 = «그 공에는 그 층이 없다» — 층별 GL값이면 바로 아래 층의 상단과 같게(두께 0) · 층별 두께면 0.
    ///    (빈칸을 «모름»으로 두면 그 아래 층의 값까지 못 쓰게 되거나, 아래 암선이 위로 당겨진다 — 1128 검토 높음)
    /// ② 맨 뒤의 빈칸 = 모른다(시추가 거기까지 안 갔다) — NaN 으로 두고 이웃 공의 값으로 잇는다.
    /// ③ 층별 GL값: 지반 · 위층보다 높은 상단은 그 높이로 눌러 내린다 — 그대로 두면 아래 층이 그만큼씩 밀린다. 층별 두께: 음수는 0.
    ///    pressed = 그렇게 고친 칸 수(알림에 쓴다).
    /// 이름을 비운 층의 값은 없는 것으로 본다.
    /// </summary>
    /// <param name="gl">그 공의 지반고(모르면 null — 지반으로 누르는 것만 건너뛴다).</param>
    public double[] Clean(BoreHole h, double? gl, out int pressed)
    {
        pressed = 0;
        int n = Layers.Count, last = -1;
        var v = new double[n];
        for (int i = 0; i < n; i++)
        {
            double? x = i < h.V.Count ? h.V[i] : null;
            v[i] = x.HasValue && double.IsFinite(x.Value) && !string.IsNullOrWhiteSpace(Layers[i].Name) ? x.Value : double.NaN;
            if (!double.IsNaN(v[i])) last = i;
        }
        if (ByThickness)
        {
            for (int i = 0; i <= last; i++)
            {
                if (double.IsNaN(v[i])) v[i] = 0;
                else if (v[i] < 0) { v[i] = 0; pressed++; }
            }
            return v;
        }
        var filled = new bool[n];
        for (int i = last - 1; i >= 0; i--)
            if (double.IsNaN(v[i])) { v[i] = v[i + 1]; filled[i] = true; }
        double cap = gl ?? double.PositiveInfinity;
        for (int i = 0; i <= last; i++)
        {
            if (v[i] > cap + 1e-9)
            {
                v[i] = cap;
                if (!filled[i]) pressed++;
            }
            cap = v[i];
        }
        return v;
    }

    /// <summary>층 값이나 지하수위를 하나라도 넣은 공이 있는가.</summary>
    public bool HasValues => Holes.Any(h => (h.Water.HasValue && double.IsFinite(h.Water.Value)) || h.V.Any(v => v.HasValue && double.IsFinite(v.Value)));

    /// <summary>새 공의 이름 — «BH» + 비어 있는 가장 작은 번호(지운 번호를 다시 쓴다 — 같은 이름이 둘 생기지 않게).</summary>
    public string NextName()
    {
        var used = new HashSet<int>();
        foreach (var h in Holes)
            if (h.Name.StartsWith("BH", StringComparison.Ordinal) && int.TryParse(h.Name.AsSpan(2), out int k)) used.Add(k);
        int n = 1;
        while (used.Contains(n)) n++;
        return "BH" + n;
    }
}
