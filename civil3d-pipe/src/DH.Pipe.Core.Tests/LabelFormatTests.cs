using DH.Pipe.Core.Draw;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>라벨 글 꼴(기획서 5.4) — 필드를 값으로 · 숫자 꼴 · 모르는 필드는 그대로.</summary>
public class LabelFormatTests
{
    [Fact]
    public void 필드를_값으로_바꾼다()
    {
        var v = new Dictionary<string, object?> { ["관종"] = "DCIP", ["관경"] = 300, ["연장"] = 125.04, ["곡관"] = null };
        Assert.Equal("DCIP D300 L=125.0m", LabelFormat.Apply(LabelFormat.Defaults["Run"], v));
        Assert.Equal("DCIP Ø300, 125.04 m", LabelFormat.Apply("{관종} Ø{관경}, {연장} m", v));
        Assert.Equal("곡관 []", LabelFormat.Apply("곡관 [{곡관}]", v));
        Assert.Equal("{없는칸} DCIP", LabelFormat.Apply("{없는칸} {관종}", v));
        Assert.Equal("닫히지 않은 {관종", LabelFormat.Apply("닫히지 않은 {관종", v));
    }

    [Fact]
    public void 사용자_글_꼴이_비면_기본값()
    {
        var user = new Dictionary<string, string> { ["Run"] = "{관종} Ø{관경}", ["Tee"] = "  " };
        Assert.Equal("{관종} Ø{관경}", LabelFormat.Of(user, "Run"));
        Assert.Equal(LabelFormat.Defaults["Tee"], LabelFormat.Of(user, "Tee"));
        Assert.Equal(LabelFormat.Defaults["Sta"], LabelFormat.Of(null, "Sta"));
    }
}
