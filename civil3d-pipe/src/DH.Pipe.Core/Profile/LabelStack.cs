namespace DH.Pipe.Core.Profile;

/// <summary>
/// ★[JACK 1202 «라벨 자리는 프로그램이 미리 정하지 말고, 종단을 만들거나 축척을 적용할 때 그 기준으로 계산»]
/// 종단의 곡관 · 밸브 라벨이 실제로 얼마나 높이 서는지를 잰다(종이 mm).
/// 배치 규칙은 여기 한 곳에만 있다 — 그리는 쪽(ProfileMarks)도 이 Layout 을 불러 쓴다:
///   · 측점 글은 지시선 아래쪽(지반 위 2.5 mm 부터 세로로 · 글자마다 2.5 mm)
///   · 42 mm 안에 이어 선 지시선은 한 무리 — 오른쪽으로 뻗는 선반은 왼쪽 지시선일수록 높게
///   · 무리가 5개부터이고 앞 무리와 90 mm 넘게 떨어졌으면 왼쪽 절반은 선반을 왼쪽 위로
///   · 한 지시선의 선반 사이 10.5 mm · 선반은 30° 로 33 mm(조각이 둘 이상이면 44 mm) 뻗는다
/// </summary>
public static class LabelStack
{
    /// <summary>지시선 하나: 가로 자리(mm) · 지반의 높이(그래프 바닥에서 mm) · 선반 수 · 측점 글의 글자 수 · 긴 선반(44 mm)이 있는가.</summary>
    public readonly record struct Stem(double X, double Ground, int Count, int StaLen, bool Long);

    private const double Step = 10.5, TextHalf = 5.2;
    private static readonly double C30 = Math.Cos(Math.PI / 6), S30 = Math.Sin(Math.PI / 6);

    /// <summary>지시선 하나의 배치 결과(mm): 가장 낮은 선반의 높이 · 선반을 왼쪽으로 뻗는가 · 측점 글의 아래 · 위 · 측점 글을 안 쓰는가.</summary>
    /// <param name="TextX">측점 글의 가로 자리(글 가운데 · mm) — 보통 지시선 왼쪽 2 mm · 겹치면 더 왼쪽.</param>
    public readonly record struct Placed(double Low, bool Left, double TextLo, double TextHi, bool SkipSta, double TextX);

    /// <summary>측점 글(세로 · 높이 3 mm)끼리의 가로 간격(mm) · 지시선에서 글 가운데까지(mm).</summary>
    public const double StaPitch = 3.8, StaOff = 2.0;

    /// <summary>한 지시선에서 갈라지는 선반 사이(mm).</summary>
    public const double ShelfStep = Step;
    /// <summary>선반에서 글 바깥까지(위 · 아래 · mm).</summary>
    public const double ShelfTextHalf = TextHalf;

    /// <summary>
    /// 부채꼴 배치(지시선은 가로 자리 차례). 그리는 쪽(ProfileMarks)과 높이를 재는 쪽(축척 계산)이 이 한 함수를 쓴다.
    ///   · 측점 글: 지반 위 2.5 mm 부터 세로로(글자마다 2.5 mm) · 지시선 왼쪽에 — 겹치면 왼쪽으로 차례로 민다(생략 없음 · JACK 1207)
    ///   · 42 mm 안에 이어 선 지시선은 한 무리 — 오른쪽으로 뻗는 선반은 왼쪽 지시선일수록 높게
    ///   · 무리가 5개부터이고 앞 무리와 90 mm 넘게 떨어졌으면 왼쪽 절반은 선반을 왼쪽 위로
    /// </summary>
    public static Placed[] Layout(IReadOnlyList<Stem> stems)
    {
        int n = stems.Count;
        var res = new Placed[n];
        if (n == 0) return res;
        var textLo = new double[n]; var textHi = new double[n]; var skip = new bool[n];
        for (int k = 0; k < n; k++)
        {
            textLo[k] = stems[k].Ground + 2.5;
            textHi[k] = textLo[k] + stems[k].StaLen * 2.5;
        }
        // ★[JACK 1207 2D 스샷 «수직선의 좌측에 측점을 표시하되 겹칠 시 겹치는 글씨가 왼쪽으로 이동 · 이동한 글씨가 또 겹치면 다음 겹친 글씨가 왼쪽으로 — 안 겹칠 때까지»]
        //   측점 글은 모두 적는다(생략 없음). 오른쪽 것부터 제자리(지시선 왼쪽)에 두고, 그 왼쪽 글이 겹치면(높이가 걸치고 가로 간격이 모자람) 왼쪽으로 민다 — 차례로.
        var textX = new double[n];
        for (int k = n - 1; k >= 0; k--)
        {
            double cx = stems[k].X - StaOff;
            for (int j = k + 1; j < n && stems[j].X - stems[k].X < 60; j++)
                if (textLo[k] < textHi[j] && textLo[j] < textHi[k]) cx = Math.Min(cx, textX[j] - StaPitch);
            textX[k] = cx;
        }
        var lows = new double[n]; var left = new bool[n];
        static double Drop(double dx) => Math.Max(0, Math.Max(TextHalf + 1.0 - S30 / C30 * dx, (2 * TextHalf - S30 * dx) / C30));
        int c0 = 0;
        double prevRight = double.MinValue;
        while (c0 < n)
        {
            int c1 = c0;
            while (c1 + 1 < n && stems[c1 + 1].X - stems[c1].X < 42) c1++;
            int cnt = c1 - c0 + 1;
            int nLeft = cnt >= 5 && stems[c0].X - prevRight > 90 ? cnt / 2 : 0;
            for (int k = c0; k < c0 + nLeft; k++) left[k] = true;
            for (int k = c1; k >= c0 + nLeft; k--)
            {
                double need = textHi[k] + 3;
                if (k < c1) need = Math.Max(need, lows[k + 1] + Step * (stems[k + 1].Count - 1) + Drop(stems[k + 1].X - stems[k].X));
                lows[k] = need;
            }
            for (int k = c0; k < c0 + nLeft; k++)
            {
                double need = textHi[k] + 3;
                if (k > c0) need = Math.Max(need, lows[k - 1] + Step * (stems[k - 1].Count - 1) + Drop(stems[k].X - stems[k - 1].X));
                lows[k] = need;
            }
            prevRight = stems[c1].X + (nLeft < cnt ? 40 : 0);
            c0 = c1 + 1;
        }
        for (int k = 0; k < n; k++) res[k] = new Placed(lows[k], left[k], textLo[k], textHi[k], skip[k], textX[k]);
        return res;
    }

    /// <summary>지시선마다 라벨의 맨 위(그래프 바닥에서 mm) — 가장 높은 선반의 끝(30° 로 올라간 만큼) + 선반 위의 글.</summary>
    public static double[] Tops(IReadOnlyList<Stem> stems)
    {
        var lay = Layout(stems);
        var tops = new double[stems.Count];
        for (int k = 0; k < stems.Count; k++)
            tops[k] = lay[k].Low + Step * (stems[k].Count - 1) + (stems[k].Long ? 44 : 33) * S30 + TextHalf / C30 + 1.0;
        return tops;
    }
}
