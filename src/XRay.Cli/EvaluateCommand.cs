using System.Globalization;
using System.Text.Json;
using XRay.Core.Accuracy;
using XRay.Core.Models;

namespace XRay.Cli;

/// <summary>Prints how results compare with labels.</summary>
internal static class EvaluateCommand
{
    private const string Option = "--min-confidence=";

    public static int Run(string[] args)
    {
        // The plugin's default setting.
        var minConfidence = 0.4;
        if (args.FirstOrDefault(arg => arg.StartsWith(Option, StringComparison.Ordinal)) is { } option
            && !double.TryParse(option[Option.Length..], CultureInfo.InvariantCulture, out minConfidence))
        {
            Console.Error.WriteLine($"{option} is not a number from 0 to 1.");
            return 2;
        }

        var files = args.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (files.Count < 2)
        {
            Console.Error.WriteLine("Usage: xray evaluate <labels.csv> <result.xray.json>... [--min-confidence=0.4]");
            Console.Error.WriteLine("Several results, such as from different settings, are measured one after another.");
            return 2;
        }

        try
        {
            var labels = LabelFile.Read(files[0]);
            foreach (var file in files.Skip(1))
            {
                var document = JsonSerializer.Deserialize<XRayDocument>(File.ReadAllText(file), XRayDocument.JsonOptions);
                if (document is not { Version: XRayDocument.CurrentVersion })
                {
                    throw new InvalidDataException($"{file} was made by another version of X-Ray.");
                }

                Print(file, document, labels, minConfidence);
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void Print(string file, XRayDocument document, LabelFile labels, double minConfidence)
    {
        Console.WriteLine(file);
        if (document.Preview)
        {
            Console.WriteLine("  Note: this is the rough result made from trickplay images.");
        }

        if (document.Clusters.Count(c => c.Corrected) is > 0 and var corrected)
        {
            Console.WriteLine($"  Note: people have fixed {corrected} names in this result, so it says less about the analysis itself.");
        }

        // Two copies of the same cut can differ by a fraction of a second.
        if (labels.Duration is { } duration ? Math.Abs(duration - document.Duration) > 1 : labels.Samples.Any(s => s.Time >= document.Duration))
        {
            Console.WriteLine("  Warning: the labels were made for a video of another length, so times may not match.");
        }

        var report = AccuracyCheck.Measure(document, labels.Cast, labels.Samples, minConfidence);
        Console.WriteLine(Invariant($"  {report.Samples} of {labels.Samples.Count} samples count; the rest are unsure or not filled in"));
        PrintScore("Names on visible faces", report.Faces);
        if (labels.Samples.Any(s => s.Hinted))
        {
            PrintScore("  without a model's hint", AccuracyCheck.Measure(document, labels.Cast, labels.Samples.Where(s => !s.Hinted), minConfidence).Faces);
            PrintScore("  after seeing a hint", AccuracyCheck.Measure(document, labels.Cast, labels.Samples.Where(s => s.Hinted), minConfidence).Faces);
        }

        Console.WriteLine(Invariant($"  List viewers see: {Share(report.Listed.Recall, report.Listed.Right, report.Listed.Missed.Count)} of visible people listed, plus {report.Listed.Wrong.Count} listed with no visible face (often on purpose)"));
        foreach (var (label, mistake) in report.Faces.Wrong.Select(m => ("wrong ", m)).Concat(report.Faces.Missed.Select(m => ("missed", m))).OrderBy(m => m.m.Time))
        {
            Console.WriteLine($"    {LabelFile.Clock(mistake.Time)}  {label}  {mistake.Name}{(mistake.Findable ? string.Empty : " (no portrait, or not in the result's cast)")}");
        }
    }

    private static void PrintScore(string name, AccuracyScore score)
    {
        Console.WriteLine($"  {name}: precision {Share(score.Precision, score.Right, score.Wrong.Count)}, recall {Share(score.Recall, score.Right, score.Missed.Count)}");
        if (score.Missed.Any(m => !m.Findable))
        {
            Console.WriteLine($"    recall among people it could have named: {Share(score.FindableRecall, score.Right, score.Missed.Count(m => m.Findable))}");
        }

        if (score.Unjudged > 0)
        {
            Console.WriteLine($"    {score.Unjudged} names could not be judged");
        }
    }

    private static string Share(double? share, int right, int others)
        => share is { } value ? Invariant($"{100 * value:F0}% ({right} of {right + others})") : "n/a";

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
