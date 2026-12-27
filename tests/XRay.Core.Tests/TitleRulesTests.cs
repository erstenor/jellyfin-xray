using XRay.Core.Selection;
using Xunit;

namespace XRay.Core.Tests;

public sealed class TitleRulesTests
{
    [Fact]
    public void NoRules_AnalyseEverything()
    {
        var rules = new TitleRules(null, [], null, ["  "]);

        Assert.True(rules.IsEmpty);
        Assert.Equal(TitleDecision.Full, rules.Decide(["animated"], ["Animation"]));
    }

    [Fact]
    public void MatchesTagsAndGenres_IgnoringCaseAndSpaces()
    {
        var rules = new TitleRules([" No-XRay "], ["animated"], ["Concert"], ["animation"]);

        Assert.Equal(new TitleDecision(TitleMode.Skip, "tag \"No-XRay\""), rules.Decide(["no-xray"], []));
        Assert.Equal(new TitleDecision(TitleMode.Skip, "genre \"Concert\""), rules.Decide([], ["concert"]));
        Assert.Equal(new TitleDecision(TitleMode.VoiceOnly, "tag \"animated\""), rules.Decide(["Animated"], ["Drama"]));
        Assert.Equal(new TitleDecision(TitleMode.VoiceOnly, "genre \"animation\""), rules.Decide([], ["Animation"]));
        Assert.Equal(TitleDecision.Full, rules.Decide(["favourite"], ["Drama", "Comedy"]));
    }

    [Fact]
    public void SkipWinsOverVoiceOnly()
    {
        var rules = new TitleRules(["no-xray"], null, null, ["Animation"]);

        Assert.Equal(TitleMode.Skip, rules.Decide(["no-xray"], ["Animation"]).Mode);
    }

    [Fact]
    public void MatchesTitles_SeriesCoveringEpisodes()
    {
        var show = Guid.NewGuid();
        var film = Guid.NewGuid();
        var rules = new TitleRules(null, null, null, ["Animation"], skipTitles: [show], voiceOnlyTitles: [film]);

        Assert.False(rules.IsEmpty);
        Assert.Equal(new TitleDecision(TitleMode.Skip, "title \"Bad Monkey\""), rules.Decide([], [], [(Guid.NewGuid(), "Pilot"), (Guid.NewGuid(), "Season 1"), (show, "Bad Monkey")]));
        Assert.Equal(new TitleDecision(TitleMode.VoiceOnly, "title \"Charade\""), rules.Decide([], [], [(film, "Charade")]));
        Assert.Equal(TitleDecision.Full, rules.Decide([], [], [(Guid.NewGuid(), "Other")]));
    }

    [Fact]
    public void SkippedTitleWinsOverVoiceOnlyGenre()
    {
        var film = Guid.NewGuid();
        var rules = new TitleRules(null, null, null, ["Animation"], skipTitles: [film]);

        Assert.Equal(TitleMode.Skip, rules.Decide([], ["Animation"], [(film, "Toy Story")]).Mode);
    }

    [Fact]
    public void IgnoresBlankValues()
    {
        var rules = new TitleRules(["no-xray"], null, null, null);

        Assert.Equal(TitleDecision.Full, rules.Decide(["", "  "], [""]));
    }
}
