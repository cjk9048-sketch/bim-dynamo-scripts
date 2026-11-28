using System.Globalization;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// 지층 창의 미리보기 — 보링공마다 기둥 하나(지반에서 아래로 층 띠 · 지하수위 ▽).
/// 표에 넣은 값이 «어느 층이 얼마나 두꺼운지»로 바로 보이게 한다(숫자를 잘못 넣으면 기둥이 이상해진다).
/// 그 공에 넣은 값만으로 그린다 — 공과 공 사이를 잇는 것은 단면 · 종단도면이 한다.
/// </summary>
public static class BoreDrawing
{
    /// <summary>미리보기 채움 색(수량 분류 0 토사 … 4 경암) — 화면이 «#RRGGBB» 무늬 이름을 그 색으로 칠한다.</summary>
    public static readonly string[] RockFill = { "#F1E6C0", "#DDC79C", "#BCCBA9", "#A7B6C6", "#8794A6" };

    /// <summary>지하수위 ▽ 의 색.</summary>
    public const string WaterFill = "#1E55D8";

    /// <summary>마지막 층은 아래로 끝없이 이어진다 — 미리보기에서는 이만큼(m)만 그린다.</summary>
    public const double Tail = 2.0;

    /// <summary>한 공의 층 띠: (위 심도 · 아래 심도 · 이름 · 수량 분류). 심도 = 지반에서 아래로(m). 값이 모자라면 빈 목록.</summary>
    public static List<(double Top, double Bot, string Name, int Rock)> Bands(BoreData d, BoreHole h, double? gl)
    {
        var res = new List<(double, double, string, int)>();
        // 계산과 같은 규칙으로 다듬은 값: 앞 · 사이 빈칸 = 없는 층 · 맨 뒤 빈칸 = 모름 · 지반/위층보다 높은 암선은 누름
        var v = d.Clean(h, gl, out _);
        int last = -1;
        for (int k = 0; k < v.Length; k++) if (!double.IsNaN(v[k])) last = k;
        if (last < 0) return res;
        if (!d.ByThickness)
        {
            // 층별 GL값: 넣은 값 = 암층의 상단 표고 → 지반고를 알아야 심도가 된다
            if (gl == null) return res;
            double top = gl.Value - v[0];
            if (top > 1e-9) res.Add((0, top, "토사", 0));
            for (int k = 0; k <= last; k++)
            {
                double bot = k < last ? gl.Value - v[k + 1] : top + Tail;      // 값을 넣은 마지막 암층은 아래로 이어진다
                if (bot - top > 1e-9) res.Add((top, bot, d.Layers[k].Name, d.Layers[k].Rock));
                top = bot;
            }
            return res;
        }
        // 층별 두께: 값을 넣은 마지막 층의 다음 층이 아래로 이어진다
        double at = 0;
        for (int k = 0; k <= last; k++)
        {
            if (v[k] > 1e-9) res.Add((at, at + v[k], d.Layers[k].Name, d.Layers[k].Rock));
            at += v[k];
        }
        int next = last + 1;
        while (next < d.Layers.Count && string.IsNullOrWhiteSpace(d.Layers[next].Name)) next++;
        if (next < d.Layers.Count) res.Add((at, at + Tail, d.Layers[next].Name, d.Layers[next].Rock));
        return res;
    }

    /// <summary>지하수위의 심도(m). 층별 GL값이면 넣은 값이 표고라 지반고가 있어야 한다.</summary>
    public static double? WaterDepth(BoreData d, BoreHole h, double? gl)
    {
        if (h.Water == null || !double.IsFinite(h.Water.Value)) return null;
        if (d.ByThickness) return Math.Max(0, h.Water.Value);
        return gl == null ? null : Math.Max(0, gl.Value - h.Water.Value);
    }

    /// <param name="gls">공마다의 지반고(원지반에서 읽은 값 · 못 읽었으면 null) — 공 목록과 같은 차례.</param>
    /// <param name="selected">고른 공(굵은 테두리). 없으면 −1.</param>
    public static DrawList Columns(BoreData d, IReadOnlyList<double?> gls, int selected = -1)
    {
        var dl = new DrawList();
        int n = d.Holes.Count;
        if (n == 0) return dl;
        // 공이 많으면 고른 공 둘레 12개만
        const int Max = 12;
        int from = 0, to = n;
        if (n > Max)
        {
            from = Math.Clamp((selected < 0 ? 0 : selected) - Max / 2, 0, n - Max);
            to = from + Max;
        }
        const double W = 1.6, G = 1.5;
        var all = new List<List<(double Top, double Bot, string Name, int Rock)>>();
        double maxD = 4;
        for (int i = from; i < to; i++)
        {
            double? gl = i < gls.Count ? gls[i] : null;
            var b = Bands(d, d.Holes[i], gl);
            all.Add(b);
            foreach (var x in b) maxD = Math.Max(maxD, x.Bot);
            double? wd = WaterDepth(d, d.Holes[i], gl);
            if (wd != null) maxD = Math.Max(maxD, wd.Value + 0.5);
        }
        double step = maxD <= 6 ? 1 : maxD <= 14 ? 2 : maxD <= 35 ? 5 : 10;
        maxD = Math.Ceiling(maxD / step) * step;
        // 깊이 눈금(왼쪽)
        double ax = -0.9;
        dl.Line(Lay.Depth, ax, 0, ax, -maxD);
        for (double z = 0; z <= maxD + 1e-9; z += step)
        {
            dl.Line(Lay.Depth, ax - 0.25, -z, ax, -z);
            dl.Text(Lay.Depth, ax - 0.4, -z, 0.5, z.ToString("0", CultureInfo.InvariantCulture), 2, 0, 1);
        }
        var seen = new List<(string Name, int Rock)>();
        for (int i = from; i < to; i++)
        {
            double x0 = (i - from) * (W + G), x1 = x0 + W, xc = 0.5 * (x0 + x1);
            var h = d.Holes[i];
            double? gl = i < gls.Count ? gls[i] : null;
            var bands = all[i - from];
            dl.Text(Lay.Text, xc, 1.25, 0.62, h.Name, 1);
            dl.Text(Lay.Depth, xc, 0.3, 0.46, gl == null ? "원지반 밖" : "GL " + gl.Value.ToString("0.00", CultureInfo.InvariantCulture), 1);
            foreach (var (top, bot, name, rock) in bands)
            {
                dl.Fill(Lay.Hatch, new[] { new P2(x0, -top), new P2(x1, -top), new P2(x1, -bot), new P2(x0, -bot) }, RockFill[Math.Clamp(rock, 0, RockFill.Length - 1)]);
                dl.Line(Lay.Pave, x0, -top, x1, -top);
                if (!seen.Contains((name, rock))) seen.Add((name, rock));
            }
            double bottom = bands.Count > 0 ? bands[^1].Bot : 0;
            string edge = i == selected ? Lay.Trench : Lay.Text;
            if (bands.Count > 0)
            {
                // 옆 · 위 테두리(아래는 열어 둔다 — 마지막 층은 더 이어진다)
                dl.Line(edge, x0, 0, x0, -bottom);
                dl.Line(edge, x1, 0, x1, -bottom);
                dl.Line(edge, x0, 0, x1, 0);
            }
            else dl.Line(edge, x0, 0, x1, 0);
            double? wd = WaterDepth(d, h, gl);
            if (wd != null)
            {
                double y = -wd.Value, u = 0.32;
                dl.Line(Lay.Water, x0 - 0.15, y, x1 + 0.75, y);
                dl.Fill(Lay.Water, new[] { new P2(x1 + 0.4 - u, y + 1.6 * u), new P2(x1 + 0.4 + u, y + 1.6 * u), new P2(x1 + 0.4, y) }, WaterFill);
            }
        }
        // 범례(아래 한 줄)
        double lx = 0, ly = -maxD - 1.3;
        foreach (var (name, rock) in seen.OrderBy(s => s.Rock))
        {
            dl.Fill(Lay.Hatch, new[] { new P2(lx, ly), new P2(lx + 0.7, ly), new P2(lx + 0.7, ly - 0.55), new P2(lx, ly - 0.55) }, RockFill[Math.Clamp(rock, 0, RockFill.Length - 1)]);
            dl.Rect(Lay.Pave, lx, ly - 0.55, lx + 0.7, ly);
            dl.Text(Lay.Text, lx + 0.9, ly - 0.5, 0.5, name);
            lx += 0.9 + DrawList.TextWidth(name, 0.5) + 0.8;
        }
        if (n > Max) dl.Text(Lay.Depth, (to - from) * (W + G), 1.25, 0.5, $"{from + 1} ~ {to} / {n}", 2);
        return dl;
    }
}
