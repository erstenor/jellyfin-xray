namespace XRay.Core.Selection;

/// <summary>How much of a title to analyse.</summary>
public enum TitleMode
{
    /// <summary>Faces, and voices once voice matching exists.</summary>
    Full,

    /// <summary>Only the audio, for animation. Until voice matching exists, nothing runs.</summary>
    VoiceOnly,

    /// <summary>Nothing.</summary>
    Skip
}

/// <summary>What the rules decided for a title, and which rule decided it.</summary>
/// <param name="Rule">Such as <c>tag "animated"</c>; null when no rule applies.</param>
public sealed record TitleDecision(TitleMode Mode, string? Rule)
{
    public static TitleDecision Full { get; } = new(TitleMode.Full, null);
}

/// <summary>
/// Admin-chosen rules that leave titles out by title, tag or genre, or analyse only their voices. Nothing is left out unless
/// an admin chose it. Skip wins over voice only. Matching ignores case and surrounding spaces.
/// </summary>
public sealed class TitleRules
{
    private readonly HashSet<string> _skipTags;
    private readonly HashSet<string> _voiceOnlyTags;
    private readonly HashSet<string> _skipGenres;
    private readonly HashSet<string> _voiceOnlyGenres;
    private readonly HashSet<Guid> _skipTitles;
    private readonly HashSet<Guid> _voiceOnlyTitles;

    public TitleRules(
        IEnumerable<string>? skipTags,
        IEnumerable<string>? voiceOnlyTags,
        IEnumerable<string>? skipGenres,
        IEnumerable<string>? voiceOnlyGenres,
        IEnumerable<Guid>? skipTitles = null,
        IEnumerable<Guid>? voiceOnlyTitles = null)
    {
        _skipTags = Set(skipTags);
        _voiceOnlyTags = Set(voiceOnlyTags);
        _skipGenres = Set(skipGenres);
        _voiceOnlyGenres = Set(voiceOnlyGenres);
        _skipTitles = new HashSet<Guid>(skipTitles ?? []);
        _voiceOnlyTitles = new HashSet<Guid>(voiceOnlyTitles ?? []);
    }

    public bool IsEmpty => _skipTags.Count + _voiceOnlyTags.Count + _skipGenres.Count + _voiceOnlyGenres.Count + _skipTitles.Count + _voiceOnlyTitles.Count == 0;

    /// <summary>Decides how much of a title to analyse.</summary>
    /// <param name="tags">The title's tags, with those of its series and season for an episode.</param>
    /// <param name="genres">Its genres, likewise.</param>
    /// <param name="titles">The film, or the episode with its season and series, by ID with a name for the rule.</param>
    public TitleDecision Decide(IEnumerable<string> tags, IEnumerable<string> genres, IEnumerable<(Guid Id, string Name)>? titles = null)
    {
        if (IsEmpty)
        {
            return TitleDecision.Full;
        }

        var titleList = (titles ?? []).ToList();
        var tagList = tags.Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        var genreList = genres.Select(g => g.Trim()).Where(g => g.Length > 0).ToList();
        return Match(titleList, _skipTitles, TitleMode.Skip)
            ?? Match(tagList, _skipTags, "tag", TitleMode.Skip)
            ?? Match(genreList, _skipGenres, "genre", TitleMode.Skip)
            ?? Match(titleList, _voiceOnlyTitles, TitleMode.VoiceOnly)
            ?? Match(tagList, _voiceOnlyTags, "tag", TitleMode.VoiceOnly)
            ?? Match(genreList, _voiceOnlyGenres, "genre", TitleMode.VoiceOnly)
            ?? TitleDecision.Full;
    }

    // Named as the admin wrote it, so one rule is counted once whatever the titles' spelling.
    private static TitleDecision? Match(List<string> values, HashSet<string> chosen, string kind, TitleMode mode)
    {
        foreach (var value in values)
        {
            if (chosen.TryGetValue(value, out var rule))
            {
                return new TitleDecision(mode, $"{kind} \"{rule}\"");
            }
        }

        return null;
    }

    private static TitleDecision? Match(List<(Guid Id, string Name)> titles, HashSet<Guid> chosen, TitleMode mode)
        => titles.FirstOrDefault(t => chosen.Contains(t.Id)) is { Name: not null } title ? new TitleDecision(mode, $"title \"{title.Name}\"") : null;

    private static HashSet<string> Set(IEnumerable<string>? values)
        => new((values ?? []).Select(v => v.Trim()).Where(v => v.Length > 0), StringComparer.OrdinalIgnoreCase);
}
