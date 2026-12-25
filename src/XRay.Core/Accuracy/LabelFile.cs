using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace XRay.Core.Accuracy;

/// <param name="Number">What stands for them in the samples, from 1 in billing order.</param>
/// <param name="JellyfinId">Jellyfin person item ID, when known.</param>
/// <param name="HasPortrait">Without one nobody can be recognised, so missing them is not the analysis's fault.</param>
public sealed record LabelledPerson(int Number, string Name, string? Role = null, string? JellyfinId = null, bool HasPortrait = true);

public enum LabelState
{
    /// <summary>Not looked at yet.</summary>
    Empty,

    /// <summary>The people listed are on screen.</summary>
    People,

    /// <summary>Nobody from the cast is on screen.</summary>
    Nobody,

    /// <summary>Whoever is on screen could not be identified, so the sample does not count.</summary>
    Unsure
}

/// <param name="Time">Seconds into the title.</param>
/// <param name="People">Numbers of the people whose face is visible.</param>
/// <param name="Unidentified">Someone else is on screen too, who may or may not be in the cast.</param>
/// <param name="Hinted">Whoever filled it in had seen what a model thought.</param>
public sealed record LabelledSample(
    double Time,
    LabelState State = LabelState.Empty,
    IReadOnlyList<int>? People = null,
    bool Unidentified = false,
    string Notes = "",
    bool Hinted = false)
{
    public IReadOnlyList<int> People { get; init; } = People ?? [];
}

/// <summary>
/// Moments of a title with who is really on screen, filled in by a person, to measure results against. Saved as CSV
/// under a list of the cast, so it can also be edited by hand. Reads the labels of the Castline project as well.
/// </summary>
/// <remarks>
/// In the <c>personIds</c> column, <c>1;3</c> lists people, <c>-</c> means nobody from the cast, <c>?</c> means
/// unsure, <c>1;?</c> means person 1 and somebody unknown, and empty means not looked at yet.
/// </remarks>
public sealed partial record LabelFile(IReadOnlyList<LabelledPerson> Cast, IReadOnlyList<LabelledSample> Samples)
{
    private const string Nobody = "-";
    private const string Unknown = "?";
    private const string Header = "time,hms,personIds,notes,hinted";

    /// <summary>Length of the video that was labelled, if noted. Another length means another cut.</summary>
    public double? Duration { get; init; }

    /// <summary>Lines at the top that mean nothing here, kept as they were.</summary>
    public IReadOnlyList<string> OtherComments { get; init; } = [];

    /// <summary>Picks different whole seconds at random, in order.</summary>
    public static IReadOnlyList<LabelledSample> PickSamples(double duration, int count, Random random)
    {
        // The very last second may have no picture.
        var seconds = Enumerable.Range(0, Math.Max(1, (int)duration - 1)).ToArray();
        random.Shuffle(seconds);
        return seconds.Take(count).Order().Select(second => new LabelledSample(second)).ToList();
    }

    /// <exception cref="InvalidDataException">The file makes no sense.</exception>
    public static LabelFile Read(string path) => Parse(File.ReadAllLines(path));

    /// <summary>Never leaves a half-written file behind.</summary>
    public void Save(string path)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Format());
        File.Move(temporary, path, overwrite: true);
    }

    internal static LabelFile Parse(IEnumerable<string> lines)
    {
        var cast = new List<LabelledPerson>();
        var comments = new List<string>();
        var samples = new List<LabelledSample>();
        double? duration = null;
        List<string>? columns = null;
        foreach (var line in lines.Where(line => !string.IsNullOrWhiteSpace(line)))
        {
            if (line.StartsWith('#'))
            {
                if (PersonLine().Match(line) is { Success: true } person)
                {
                    cast.Add(new LabelledPerson(
                        int.Parse(person.Groups["number"].Value, CultureInfo.InvariantCulture),
                        person.Groups["name"].Value,
                        person.Groups["role"] is { Success: true } role ? role.Value : null,
                        person.Groups["id"] is { Success: true } id ? id.Value : null,
                        !person.Groups["none"].Success));
                }
                else if (DurationLine().Match(line) is { Success: true } length)
                {
                    duration = double.Parse(length.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                else
                {
                    comments.Add(line);
                }
            }
            else if (columns is null)
            {
                columns = SplitRow(line);
                if (!columns.Contains("time") || !columns.Contains("personIds"))
                {
                    throw new InvalidDataException("This is not a labels file: it has no time and personIds columns.");
                }
            }
            else
            {
                samples.Add(ParseSample(SplitRow(line), columns, cast));
            }
        }

        if (columns is null)
        {
            throw new InvalidDataException("This is not a labels file: it has no samples.");
        }

        if (cast.Count == 0)
        {
            throw new InvalidDataException("The labels file does not list the cast.");
        }

        return new LabelFile(cast, samples) { Duration = duration, OtherComments = comments };
    }

    internal string Format()
    {
        var text = new StringBuilder();
        foreach (var comment in OtherComments)
        {
            text.Append(comment).Append('\n');
        }

        if (Duration is { } duration)
        {
            text.Append(CultureInfo.InvariantCulture, $"# duration={duration:0.###}\n");
        }

        foreach (var person in Cast)
        {
            text.Append(CultureInfo.InvariantCulture, $"# cast {person.Number} = {person.Name}")
                .Append(person.Role is null ? string.Empty : $" ({person.Role})")
                .Append(person.JellyfinId is null ? string.Empty : $" = {person.JellyfinId}")
                .Append(person.HasPortrait ? string.Empty : " [no headshot]")
                .Append('\n');
        }

        text.Append(Header).Append('\n');
        foreach (var sample in Samples)
        {
            string[] values =
            [
                sample.Time.ToString(CultureInfo.InvariantCulture),
                Clock(sample.Time),
                FormatPeople(sample),
                sample.Notes,
                sample.Hinted ? "1" : string.Empty
            ];
            text.AppendJoin(',', values.Select(Quote)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Such as 01:23:45.</summary>
    public static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Floor(seconds)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    private static LabelledSample ParseSample(List<string> values, List<string> columns, List<LabelledPerson> cast)
    {
        if (!double.TryParse(Value("time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var time) || !double.IsFinite(time) || time < 0)
        {
            throw new InvalidDataException($"\"{Value("time")}\" is not a time in seconds.");
        }

        var sample = new LabelledSample(time, Notes: Value("notes"), Hinted: Value("hinted") == "1");
        var entries = Value("personIds").Split([';', ' '], StringSplitOptions.RemoveEmptyEntries);
        switch (entries)
        {
            case []:
                return sample;
            case [Nobody]:
                return sample with { State = LabelState.Nobody };
            case [Unknown]:
                return sample with { State = LabelState.Unsure };
        }

        var people = entries
            .Where(entry => entry != Unknown)
            .Select(entry => cast.Find(p => p.Number.ToString(CultureInfo.InvariantCulture) == entry || SameId(p.JellyfinId, entry))?.Number
                ?? throw new InvalidDataException($"At {Clock(time)}, \"{entry}\" is nobody in the cast list."))
            .Distinct()
            .Order()
            .ToList();
        return sample with { State = LabelState.People, People = people, Unidentified = entries.Contains(Unknown) };

        string Value(string column)
        {
            var index = columns.IndexOf(column);
            return index >= 0 && index < values.Count ? values[index].Trim() : string.Empty;
        }
    }

    internal static bool SameId(string? left, string? right)
        => Guid.TryParse(left, out var a) && Guid.TryParse(right, out var b) && a == b;

    private static string FormatPeople(LabelledSample sample) => sample.State switch
    {
        LabelState.Nobody => Nobody,
        LabelState.Unsure => Unknown,
        LabelState.People => string.Join(';', sample.People) + (sample.Unidentified ? ";" + Unknown : string.Empty),
        _ => string.Empty
    };

    private static string Quote(string value)
    {
        // One sample per line, always.
        value = value.ReplaceLineEndings(" ");
        return value.AsSpan().IndexOfAny(',', '"') < 0 ? value : $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static List<string> SplitRow(string line)
    {
        var values = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    value.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (line[i] == ',' && !quoted)
            {
                values.Add(value.ToString());
                value.Clear();
            }
            else
            {
                value.Append(line[i]);
            }
        }

        values.Add(value.ToString());
        return values;
    }

    [GeneratedRegex(@"^# cast (?<number>\d+) = (?<name>.+?)(?: \((?<role>.*)\))?(?: = (?<id>[0-9a-fA-F-]{32,36}))?(?<none> \[no headshot\])?\s*$")]
    private static partial Regex PersonLine();

    [GeneratedRegex(@"^# duration=(\d+(?:\.\d+)?)\s*$")]
    private static partial Regex DurationLine();
}
