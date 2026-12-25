using XRay.Core.Models;

namespace XRay.Core.Accuracy;

/// <param name="Findable">False for somebody the analysis could never have named: no portrait, or not in its cast.</param>
public sealed record Mistake(double Time, string Name, bool Findable = true);

/// <summary>How names compare with who was really there, over all samples.</summary>
/// <param name="Right">People named who were there.</param>
/// <param name="Wrong">People named who were not.</param>
/// <param name="Missed">People there who were not named.</param>
/// <param name="Unjudged">People named who may have been there: somebody on screen was not identified, or they are not in the labels' cast.</param>
public sealed record AccuracyScore(int Right, IReadOnlyList<Mistake> Wrong, IReadOnlyList<Mistake> Missed, int Unjudged)
{
    /// <summary>How many of those named were right, or null if nobody was named.</summary>
    public double? Precision => Share(Right, Wrong.Count);

    /// <summary>How many of those on screen were named, or null if nobody was on screen.</summary>
    public double? Recall => Share(Right, Missed.Count);

    /// <summary><see cref="Recall"/> among people the analysis could have named.</summary>
    public double? FindableRecall => Share(Right, Missed.Count(m => m.Findable));

    private static double? Share(int right, int others) => right + others == 0 ? null : (double)right / (right + others);
}

/// <param name="Samples">How many samples counted.</param>
/// <param name="Faces">Names on faces at that moment. This is what tells one model from another.</param>
/// <param name="Listed">
/// What viewers see. Its wrong names are not all errors: people stay listed for a while after their face is gone.
/// </param>
public sealed record AccuracyReport(int Samples, AccuracyScore Faces, AccuracyScore Listed);

/// <summary>Measures a result against labels.</summary>
public static class AccuracyCheck
{
    /// <param name="document">The result.</param>
    /// <param name="cast">The cast the samples refer to.</param>
    /// <param name="samples">Those not filled in, or unsure, are left out.</param>
    /// <param name="minConfidence">Names less certain than this are hidden from viewers, so they do not count.</param>
    public static AccuracyReport Measure(
        XRayDocument document,
        IReadOnlyList<LabelledPerson> cast,
        IEnumerable<LabelledSample> samples,
        double minConfidence)
    {
        var usable = samples.Where(s => s.State is LabelState.People or LabelState.Nobody).OrderBy(s => s.Time).ToList();
        var numbers = document.People.ToDictionary(p => p.Id, p => NumberOf(p, cast));
        var shown = document.Clusters.Where(c => c.IsShown(minConfidence)).ToList();
        var timeline = Timeline.Build(document, minConfidence);
        return new AccuracyReport(
            usable.Count,
            Score(time => shown.Where(c => c.Appearances.Any(a => a.Contains(time))).Select(c => c.PersonId!.Value)),
            Score(time => timeline.Where(s => time >= s.Start && time < s.End).SelectMany(s => s.People)));

        AccuracyScore Score(Func<double, IEnumerable<int>> namedAt)
        {
            var (right, unjudged) = (0, 0);
            var (wrong, missed) = (new List<Mistake>(), new List<Mistake>());
            foreach (var sample in usable)
            {
                var named = namedAt(sample.Time).Distinct().Select(id => numbers[id]).ToList();
                unjudged += named.Count(number => number is null);
                foreach (var person in cast)
                {
                    switch (named.Contains(person.Number), sample.People.Contains(person.Number))
                    {
                        case (true, true):
                            right++;
                            break;
                        case (true, false) when sample.Unidentified:
                            unjudged++;
                            break;
                        case (true, false):
                            wrong.Add(new Mistake(sample.Time, person.Name));
                            break;
                        case (false, true):
                            missed.Add(new Mistake(sample.Time, person.Name, person.HasPortrait && numbers.ContainsValue(person.Number)));
                            break;
                    }
                }
            }

            return new AccuracyScore(right, wrong, missed, unjudged);
        }
    }

    /// <summary>By ID where both have one, since two actors can share a name.</summary>
    private static int? NumberOf(XRayPerson person, IReadOnlyList<LabelledPerson> cast)
        => (cast.FirstOrDefault(p => LabelFile.SameId(p.JellyfinId, person.JellyfinId))
            ?? cast.FirstOrDefault(p => (p.JellyfinId is null || person.JellyfinId is null)
                && string.Equals(p.Name, person.Name, StringComparison.OrdinalIgnoreCase)))?.Number;
}
