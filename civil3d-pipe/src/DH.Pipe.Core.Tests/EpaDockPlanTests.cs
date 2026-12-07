using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>JACK 1206 EPANET 도킹 칸의 단추 — 빈 단추 없음 · 도움말에 명령 이름 · 연동 끔 / 다른 도면 / EPANET 없음일 때 흐리게 + 까닭 · 카드를 보일 때.</summary>
public class EpaDockPlanTests
{
    private static EpaDockPlan.State S(bool doc = true, bool mode = false, bool linked = false, bool connected = false, bool other = false, bool alive = false,
        bool running = false, bool free = true, bool result = false, bool stale = false, int periods = 1, bool legend = false, bool join = true)
        => new(doc, mode, linked, connected, other, "다른도면.dwg", alive, running, free, result, stale, periods, legend, join);

    [Fact]
    public void 다섯_카드_모두에_단추가_있고_빈_단추가_없다()
    {
        var cards = EpaDockPlan.Items.GroupBy(i => i.Card).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new[] { EpaDockPlan.CardLink, EpaDockPlan.CardDemand, EpaDockPlan.CardResult, EpaDockPlan.CardEdit, EpaDockPlan.CardData }, cards.Keys.ToArray());
        Assert.All(cards.Values, n => Assert.True(n >= 4));
        // ★[0.72] 수요 · 누수 · 패턴 카드 — 수요 넣기(계량기)도 이 카드로 옮김
        Assert.Equal(new[] { "prep", "demand", "leak", "pattern" }, EpaDockPlan.Items.Where(i => i.Card == EpaDockPlan.CardDemand).Select(i => i.Key).ToArray());
        Assert.Equal(EpaDockPlan.Items.Length, EpaDockPlan.Items.Select(i => i.Key).Distinct().Count());
        foreach (var i in EpaDockPlan.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(i.Text));
            Assert.False(string.IsNullOrWhiteSpace(i.Tip));
            Assert.DoesNotContain("곧 됩니다", i.Tip);
            Assert.DoesNotContain("준비 중", i.Tip);
            // 명령이 있으면 DHEPADOCK… · 없으면 칸에서 바로 하는 창 일(연동 · 앞으로 · 붙이기 · 닫기)
            if (i.Command.Length > 0) Assert.StartsWith("DHEPADOCK", i.Command);
            else Assert.Contains(i.Key, new[] { "link", "front", "dock", "close" });
        }
    }

    [Fact]
    public void 도움말_끝에_명령_이름()
    {
        foreach (var i in EpaDockPlan.Items)
        {
            string tip = EpaDockPlan.Tip(i);
            Assert.EndsWith(i.Command.Length > 0 ? $"({i.Command})" : "(칸에서 바로)", tip);
        }
        Assert.Equal("kind=VALVE", EpaDockPlan.Get("valve").Args);
        Assert.Equal("VALVE", EpaDockPlan.ArgsOf(EpaDockPlan.Get("valve").Args)["kind"]);
        Assert.Equal(new[] { "link", "send", "run" }, EpaDockPlan.Quick.Select(i => i.Key).ToArray());
    }

    [Fact]
    public void 연동_끔이면_캐드에서_넣기만_흐리고_나머지는_쓴다()
    {
        var s = S(linked: false, connected: true, alive: true, running: true);
        foreach (string k in new[] { "junc", "pump", "valve", "res", "tank", "dropj", "drops" }) Assert.Contains("[EPANET 연동하기]", EpaDockPlan.Why(k, s));
        foreach (string k in new[] { "link", "send", "run", "clear", "crit", "join", "reverse", "find", "gl", "prep", "check", "sat", "inp", "load", "close", "front" })
            Assert.Null(EpaDockPlan.Why(k, s));
        // 결과가 없으면 결과 단추만 흐림 · 지난 결과는 그렇게 말함
        Assert.Equal("결과 없음 → [해석 돌리기]", EpaDockPlan.Why("draw", s));
        Assert.Contains("지난 것", EpaDockPlan.Why("xlsx", S(connected: true, stale: true)));
        Assert.Null(EpaDockPlan.Why("draw", S(connected: true, result: true)));
        Assert.Contains("고를 시각 없음", EpaDockPlan.Why("time", S(connected: true, result: true, periods: 1)));
        Assert.Null(EpaDockPlan.Why("time", S(connected: true, result: true, periods: 25)));
        // 범례: 그려져 있으면 결과가 없어도 뺄 수 있다
        Assert.Null(EpaDockPlan.Why("legend", S(legend: true)));
        Assert.NotNull(EpaDockPlan.Why("legend", S()));
    }

    [Fact]
    public void 다른_도면과_연동_중이면_그_도면에서라고_알린다()
    {
        var s = S(linked: true, other: true, alive: true, running: true);
        foreach (string k in new[] { "link", "draw", "xlsx", "junc", "res", "find", "dropj", "drops" }) Assert.Contains("«다른도면.dwg»", EpaDockPlan.Why(k, s));
        // 보내기 · 해석은 이 도면으로 옮겨서 함 · 창 일 · 이 도면의 자료 일은 그대로
        foreach (string k in new[] { "send", "run", "clear", "join", "reverse", "gl", "prep", "demand", "leak", "pattern", "check", "sat", "inp", "load", "close", "front", "dock" }) Assert.Null(EpaDockPlan.Why(k, s));
    }

    [Fact]
    public void EPANET_이_없으면_창_일만_흐리고_해석은_된다()
    {
        var s = S(connected: true, alive: false, running: false);
        Assert.Contains("꺼져 있음", EpaDockPlan.Why("front", s));
        Assert.Contains("꺼져 있음", EpaDockPlan.Why("close", s));
        Assert.Null(EpaDockPlan.Why("run", s));      // 해석 돌리기 = EPANET 을 열거나 · 없으면 같은 엔진으로
        Assert.Null(EpaDockPlan.Why("send", s));
        Assert.Contains("도킹 중", EpaDockPlan.Why("front", S(alive: true, running: true, free: false)));
    }

    [Fact]
    public void 도면_없음_EPANET_모드는_창_일만_남긴다()
    {
        foreach (var i in EpaDockPlan.Items)
        {
            bool win = i.Key is "front" or "dock" or "close";
            Assert.Equal(win, EpaDockPlan.Why(i.Key, S(doc: false, alive: true, running: true)) == null);
            string? m = EpaDockPlan.Why(i.Key, S(mode: true, alive: true, running: true));
            if (win) Assert.Null(m); else Assert.Contains("EPANET 모드", m);
        }
    }

    [Fact]
    public void 상태에_따라_단추_글()
    {
        Assert.Equal("● 연동 중 — 끊기", EpaDockPlan.Text("link", S(linked: true)));
        Assert.Equal("EPANET 연동하기", EpaDockPlan.Text("link", S()));
        Assert.Equal("여기에 붙이기(도킹)", EpaDockPlan.Text("dock", S(free: true)));
        Assert.Equal("창 분리", EpaDockPlan.Text("dock", S(free: false)));
        Assert.Equal("범례 빼기", EpaDockPlan.Text("legend", S(legend: true)));
        Assert.Equal("자동 분할 끔", EpaDockPlan.Text("join", S(join: false)));
        Assert.Equal("관망 점검", EpaDockPlan.Text("check", S()));
    }

    [Fact]
    public void 카드는_분리_꺼짐_다른_도면일_때_도킹으로_덮이면_비운다()
    {
        Assert.True(EpaDockPlan.Cards(free: true, shown: true, away: false));
        Assert.True(EpaDockPlan.Cards(free: false, shown: false, away: false));
        Assert.True(EpaDockPlan.Cards(free: false, shown: true, away: true));
        Assert.False(EpaDockPlan.Cards(free: false, shown: true, away: false));
    }

    [Fact]
    public void 보고_시각_글()
    {
        Assert.Equal("0:00", EpaDockPlan.Clock(0));
        Assert.Equal("3:30", EpaDockPlan.Clock(3 * 3600 + 1800));
        Assert.Equal("24:00", EpaDockPlan.Clock(86400));
    }

    /// <summary>★[검토 0.71 R · 의도] 넣기 단추는 여러 번 찍은 것이 U 한 번에 함께 되돌아감을 풀이에 적는다(★JACK 1206 지우기 단추도).</summary>
    [Fact]
    public void 넣기_단추_풀이에_되돌리기_한_묶음()
    {
        foreach (string key in new[] { "junc", "pump", "valve", "res", "tank", "dropj", "drops" })
            Assert.Contains("U 한 번에 함께 되돌아감", EpaDockPlan.Get(key).Tip);
    }

    /// <summary>★[JACK 1206 «절점지우기 … 밸브, 펌프 지우기도 있어야해»] 지우기 단추 둘 = 넣기 단추 바로 뒤 · 같은 명령(DHEPADOCKDROP)에 kind 만 다름 · 연동 중 · 보낸 관망이 있으면 씀.</summary>
    [Fact]
    public void 지우기_단추는_넣기_뒤에_같은_명령()
    {
        var keys = EpaDockPlan.Items.Select(i => i.Key).ToList();
        Assert.Equal(keys.IndexOf("tank") + 1, keys.IndexOf("dropj"));
        Assert.Equal(keys.IndexOf("dropj") + 1, keys.IndexOf("drops"));
        Assert.Equal("DHEPADOCKDROP", EpaDockPlan.Get("dropj").Command);
        Assert.Equal("DHEPADOCKDROP", EpaDockPlan.Get("drops").Command);
        Assert.Equal("JUNC", EpaDockPlan.ArgsOf(EpaDockPlan.Get("dropj").Args)["kind"]);
        Assert.Equal("SPECIAL", EpaDockPlan.ArgsOf(EpaDockPlan.Get("drops").Args)["kind"]);
        Assert.Null(EpaDockPlan.Why("dropj", S(linked: true, connected: true)));
        Assert.Contains("보낸 관망 없음", EpaDockPlan.Why("drops", S(linked: true)));
    }

    /// <summary>★[JACK 1206 «도킹팝업에 inp파일부르기기능넣어줘»] [INP 불러오기] = 자료 카드의 [INP 저장] 바로 뒤 · 도면만 있으면(연동 · EPANET 과 상관없이) 씀.</summary>
    [Fact]
    public void INP_불러오기는_INP_저장_옆()
    {
        var keys = EpaDockPlan.Items.Select(i => i.Key).ToList();
        Assert.Equal(keys.IndexOf("inp") + 1, keys.IndexOf("load"));
        Assert.Equal(EpaDockPlan.CardData, EpaDockPlan.Get("load").Card);
        Assert.Equal("DHEPADOCKLOAD", EpaDockPlan.Get("load").Command);
        Assert.Null(EpaDockPlan.Why("load", S()));
        Assert.NotNull(EpaDockPlan.Why("load", S(doc: false)));
        Assert.NotNull(EpaDockPlan.Why("load", S(mode: true)));
    }

    /// <summary>★[검토 0.71 G] 범례가 도면에 있으면(앞 세션에서 넣은 것도) 결과가 없어도 «범례 빼기»를 쓴다.</summary>
    [Fact]
    public void 범례가_있으면_결과_없어도_뺀다()
    {
        Assert.Null(EpaDockPlan.Why("legend", S(legend: true, result: false)));
        Assert.Equal("범례 빼기", EpaDockPlan.Text("legend", S(legend: true)));
        Assert.NotNull(EpaDockPlan.Why("legend", S(legend: false, result: false)));
    }
}
