using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Intel.ML.OnnxRuntime.EP.OpenVINO;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime.EP.WebGpu;
using XRay.Cli;
using XRay.Core;
using XRay.Core.Faces;
using XRay.Core.Imaging;
using XRay.Core.Media;
using XRay.Core.Models;

// Development tool: runs the pipeline on one file without a Jellyfin server.
if (args is ["gpu-trial", var trialVideo, var trialModels, .. var rest])
{
    return await GpuTrial.RunAsync(trialVideo, trialModels, WebGpuEp.GetLibraryPath(), rest.Length > 0 ? int.Parse(rest[0], CultureInfo.InvariantCulture) : 20, new ConsoleLogger(), CancellationToken.None);
}

var webGpu = args.Contains("--webgpu");
args = args.Where(arg => arg != "--webgpu").ToArray();
var useGpu = !args.Contains("--cpu");
args = args.Where(arg => arg != "--cpu").ToArray();
var faceModels = args.Contains("--free-models") ? FaceModels.Free : FaceModels.InsightFace;
args = args.Where(arg => arg != "--free-models").ToArray();
var makeReport = !args.Contains("--no-report");
args = args.Where(arg => arg != "--no-report").ToArray();
faceModels = faceModels with
{
    GroupSimilarity = TakeNumber("--group-similarity=") ?? faceModels.GroupSimilarity,
    StrangerSimilarity = TakeNumber("--stranger-similarity=") ?? faceModels.StrangerSimilarity
};
var trickplay = args.FirstOrDefault(arg => arg.StartsWith("--trickplay=", StringComparison.Ordinal))?["--trickplay=".Length..];
args = args.Where(arg => !arg.StartsWith("--trickplay=", StringComparison.Ordinal)).ToArray();
if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: xray <video> <portraits-folder> <models-folder> [output-folder] [--cpu] [--no-report] [--free-models] [--group-similarity=<number>] [--stranger-similarity=<number>] [--trickplay=<folder of 320 px, 10x10, 10 s sheets>]");
    Console.Error.WriteLine("   or: xray gpu-trial <video> <models-folder> [places in the video, 20 by default]");
    Console.Error.WriteLine("--webgpu recognises faces through Vulkan, for AMD cards. gpu-trial compares that with the processor.");
    Console.Error.WriteLine("Uses an Intel GPU on Linux when there is one; --cpu turns that off.");
    Console.Error.WriteLine("Uses InsightFace's models, which are for non-commercial use only; --free-models uses YuNet and AuraFace.");
    Console.Error.WriteLine("The two similarities replace the cut-offs of those models. Trying others in the same output folder does not read the video again.");
    Console.Error.WriteLine("Portraits are named after the person. Prefix with a number for billing order: \"01 Cary Grant.jpg\".");
    return 2;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

var logger = new ConsoleLogger();
using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
var models = await new ModelStore(args[2], http, logger).EnsureAsync(faceModels, cancellation.Token);
string[] imageTypes = [".jpg", ".jpeg", ".png", ".webp"];
var cast = Directory.GetFiles(args[1])
    .Where(path => imageTypes.Contains(Path.GetExtension(path).ToLowerInvariant()))
    .Order(StringComparer.Ordinal)
    .Select(path => new CastMember(Path.GetFileNameWithoutExtension(path).TrimStart("0123456789 ".ToCharArray()), null, null, null, [path]))
    .ToList();

var renderNode = useGpu && Directory.Exists("/dev/dri") ? Directory.GetFiles("/dev/dri", "renderD*").Order().FirstOrDefault() : null;
using var analyzer = (renderNode is null ? null : OnnxFaceAnalyzer.TryCreateOnGpu(models, webGpu ? WebGpuEp.GetLibraryPath() : OpenVINOEp.GetLibraryPath(), logger, Environment.ProcessorCount))
    ?? new OnnxFaceAnalyzer(models, Environment.ProcessorCount);
var pipeline = new XRayPipeline(analyzer, new FfmpegOptions { VaapiDevice = renderNode }, logger);
var started = Stopwatch.GetTimestamp();
var request = new AnalysisRequest(args[0], cast, [], args.Length > 3 ? Path.Combine(args[3], "progress.bin") : null);
var document = trickplay is null
    ? await pipeline.AnalyzeAsync(request, null, cancellation.Token)
    : await pipeline.PreviewAsync(request, ReadTrickplay(trickplay), null, cancellation.Token);

logger.LogInformation("Analysed in {Seconds:F1} s", Stopwatch.GetElapsedTime(started).TotalSeconds);

foreach (var cluster in document.Clusters)
{
    var name = cluster.PersonId is { } id ? document.People[id].Name : "?";
    Console.WriteLine(string.Create(
        CultureInfo.InvariantCulture,
        $"#{cluster.Id,-3} {name,-20} similarity {cluster.Similarity:F2}  confidence {cluster.Confidence:F2}  {cluster.Appearances.Sum(a => a.Duration),6:F1}s  best at {cluster.Thumbnails[0].Time:F1}s"));
}

if (args.Length > 3)
{
    Directory.CreateDirectory(args[3]);
    var json = JsonSerializer.Serialize(document, XRayDocument.JsonOptions);
    await File.WriteAllTextAsync(Path.Combine(args[3], "xray.json"), json, cancellation.Token);
    if (makeReport)
    {
        var report = Path.Combine(args[3], "report.html");
        await File.WriteAllTextAsync(report, await HtmlReport.CreateAsync(args[0], document, cancellation.Token), cancellation.Token);
        Console.WriteLine($"Report: {Path.GetFullPath(report)}");
    }
}

return 0;

float? TakeNumber(string option)
{
    var given = args.FirstOrDefault(arg => arg.StartsWith(option, StringComparison.Ordinal));
    args = args.Where(arg => arg != given).ToArray();
    return given is null ? null : float.Parse(given[option.Length..], CultureInfo.InvariantCulture);
}

static ThumbnailSheets ReadTrickplay(string folder)
{
    const int Width = 320;
    const int Side = 10;
    var files = Directory.GetFiles(folder, "*.jpg").OrderBy(path => int.Parse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture)).ToList();
    return new ThumbnailSheets(files, Width, ImageLoader.Load(files[0], int.MaxValue)!.Height / Side, Side, Side, files.Count * Side * Side, 10);
}

internal sealed class ConsoleLogger : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {logLevel}: {formatter(state, exception)}");
}
