using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using XRay.Core.Faces;
using XRay.Core.Imaging;
using XRay.Core.Media;

namespace XRay.Cli;

/// <summary>Compares a GPU's speed and results with the processor's, on frames from all over a video.</summary>
internal static class GpuTrial
{
    private const int FramesPerPlace = 5;
    private const int FrameWidth = 1280;

    public static async Task<int> RunAsync(string video, string modelsFolder, string library, int places, ILogger logger, CancellationToken cancellationToken)
    {
        var frames = await ReadAsync(video, places, cancellationToken);
        Console.WriteLine($"{frames.Count} frames of {frames[0].Width}x{frames[0].Height}, ONNX Runtime {OrtEnv.Instance().GetVersionString()}");
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var works = true;
        foreach (var models in FaceModels.All)
        {
            var paths = await new ModelStore(modelsFolder, http, logger).EnsureAsync(models, cancellationToken);
            Console.WriteLine();
            Console.WriteLine($"== {models.Name}");
            List<IReadOnlyList<DetectedFace>> expected;
            using (var cpu = new OnnxFaceAnalyzer(paths))
            {
                await MeasureAsync("Processor, first time", cpu, frames, cancellationToken);
                expected = await MeasureAsync("Processor", cpu, frames, cancellationToken);
            }

            var started = Stopwatch.GetTimestamp();
            using var gpu = OnnxFaceAnalyzer.TryCreateOnGpu(paths, library, logger);
            if (gpu is null)
            {
                foreach (var device in OrtEnv.Instance().GetEpDevices())
                {
                    Console.WriteLine($"Found: {device.EpName}, {device.HardwareDevice.Type}, {device.HardwareDevice.Vendor}");
                }

                works = false;
                continue;
            }

            Console.WriteLine($"GPU ready after {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s");
            await MeasureAsync("GPU, first time", gpu, frames, cancellationToken);
            var actual = await MeasureAsync("GPU", gpu, frames, cancellationToken);
            Compare(expected, actual);
        }

        Console.WriteLine();
        Console.WriteLine($"Peak memory: {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F2} GB");
        return works ? 0 : 1;
    }

    private static async Task<List<RgbFrame>> ReadAsync(string video, int places, CancellationToken cancellationToken)
    {
        var ffmpeg = new FfmpegOptions();
        var info = await VideoInfo.ProbeAsync(ffmpeg, video, cancellationToken);
        var (width, height) = info.FitWidth(FrameWidth);
        var reader = new FrameReader(ffmpeg);
        var frames = new List<RgbFrame>();
        for (var i = 0; i < places; i++)
        {
            // Not the very start and end, where there are only titles.
            var start = info.Duration * (0.05 + (0.85 * i / places));
            var count = 0;
            await foreach (var frame in reader.ReadAsync(video, FrameChoice.Steady, start, width, height, cancellationToken))
            {
                frames.Add(frame);
                if (++count == FramesPerPlace)
                {
                    break;
                }
            }
        }

        return frames;
    }

    private static async Task<List<IReadOnlyList<DetectedFace>>> MeasureAsync(
        string name,
        OnnxFaceAnalyzer analyzer,
        IReadOnlyList<RgbFrame> frames,
        CancellationToken cancellationToken)
    {
        var results = new List<IReadOnlyList<DetectedFace>>();
        var times = new List<double>();
        using var process = Process.GetCurrentProcess();
        var used = process.TotalProcessorTime;
        foreach (var frame in frames)
        {
            var started = Stopwatch.GetTimestamp();
            results.Add(await analyzer.AnalyzeAsync(frame, cancellationToken));
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        process.Refresh();
        used = process.TotalProcessorTime - used;
        var median = times.Order().ElementAt(times.Count / 2);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{name,-22} {times.Average(),7:F0} ms a frame (median {median:F0}, slowest {times.Max():F0}), {used.TotalMilliseconds / frames.Count:F0} ms of processor time a frame, {results.Sum(r => r.Count)} faces"));
        return results;
    }

    /// <summary>Pairs up the faces both found, which should be the same but for rounding.</summary>
    private static void Compare(List<IReadOnlyList<DetectedFace>> expected, List<IReadOnlyList<DetectedFace>> actual)
    {
        var similarities = new List<double>();
        for (var i = 0; i < expected.Count; i++)
        {
            foreach (var face in expected[i])
            {
                if (actual[i].Where(other => other.Box.Overlap(face.Box) > 0.7f).MaxBy(other => other.Box.Overlap(face.Box)) is { } same)
                {
                    similarities.Add(face.Embedding.Zip(same.Embedding, (a, b) => (double)a * b).Sum());
                }
            }
        }

        var total = expected.Sum(faces => faces.Count);
        Console.WriteLine(similarities.Count == 0
            ? $"None of the processor's {total} faces were found on the GPU"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Same face found on both: {similarities.Count} of {total}. Similarity of the two (1 is identical): lowest {similarities.Min():F4}, average {similarities.Average():F4}"));
    }
}
