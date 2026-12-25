using System.Globalization;
using System.Net;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using XRay.Core.Accuracy;
using XRay.Core.Media;

namespace XRay.Cli;

/// <summary>
/// Serves a page on which a person says who is on screen at random moments of a video. Writes nothing but the labels.
/// </summary>
internal sealed class LabelCommand
{
    private const int FrameHeight = 720;
    private const int MaxRequest = 65536;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private readonly string _video;
    private readonly string _labelsPath;
    private readonly double _duration;
    private readonly Dictionary<int, string> _portraits;
    private readonly FramePictures _pictures = new(new FfmpegOptions());
    private readonly Lock _saving = new();

    // The page shows frames of the video, so other devices and other websites must not be able to open it.
    private readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private LabelCommand(string video, string labelsPath, double duration, Dictionary<int, string> portraits)
    {
        _video = video;
        _labelsPath = labelsPath;
        _duration = duration;
        _portraits = portraits;
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var files = args.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (files.Count != 3
            || !int.TryParse(Option("samples") ?? "40", CultureInfo.InvariantCulture, out var count) || count < 1
            || !ushort.TryParse(Option("port") ?? "8790", CultureInfo.InvariantCulture, out var port) || port == 0)
        {
            Console.Error.WriteLine("Usage: xray label <video> <portraits-folder> <labels.csv> [--samples=40] [--port=8790] [--network]");
            Console.Error.WriteLine("Carries on with the labels file if it exists. --network lets other devices open the page.");
            return 2;
        }

        try
        {
            var portraits = PortraitFolder.Read(files[1]);
            var video = await VideoInfo.ProbeAsync(new FfmpegOptions(), files[0], cancellationToken);
            if (!File.Exists(files[2]))
            {
                if (portraits.Count == 0)
                {
                    Console.Error.WriteLine($"There are no portraits in {files[1]}.");
                    return 1;
                }

                var cast = portraits.Select((p, i) => new LabelledPerson(i + 1, p.Name)).ToList();
                new LabelFile(cast, LabelFile.PickSamples(video.Duration, count, Random.Shared))
                {
                    Duration = video.Duration,
                    OtherComments = ["# xray-labels v1", "# personIds: cast numbers such as 1;3, - for nobody from the cast, ? for unsure, 1;? for 1 and somebody unknown"]
                }.Save(files[2]);
            }

            var labels = LabelFile.Read(files[2]);
            if (labels.Samples.Any(s => s.Time >= video.Duration) || (labels.Duration is { } duration && Math.Abs(duration - video.Duration) > 1))
            {
                Console.Error.WriteLine("Warning: these labels were made for a video of another length.");
            }

            var command = new LabelCommand(files[0], files[2], video.Duration, Match(labels.Cast, portraits));
            await command.ServeAsync(port, args.Contains("--network"), cancellationToken);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or HttpListenerException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        string? Option(string name)
            => args.FirstOrDefault(arg => arg.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];
    }

    private static Dictionary<int, string> Match(IReadOnlyList<LabelledPerson> cast, IReadOnlyList<(string Name, string Path)> portraits)
    {
        var paths = new Dictionary<int, string>();
        foreach (var person in cast)
        {
            if (portraits.FirstOrDefault(p => string.Equals(p.Name, person.Name, StringComparison.OrdinalIgnoreCase)).Path is { } path)
            {
                paths[person.Number] = path;
            }
        }

        return paths;
    }

    private async Task ServeAsync(int port, bool network, CancellationToken cancellationToken)
    {
        using var listener = new HttpListener();
        string[] hosts = network ? ["+"] : ["localhost", "127.0.0.1"];
        foreach (var host in hosts)
        {
            listener.Prefixes.Add($"http://{host}:{port}/");
        }

        listener.Start();
        Console.WriteLine($"Open http://{(network ? "<this computer's address>" : "localhost")}:{port}/?token={_token}");
        Console.WriteLine($"Labels are saved to {Path.GetFullPath(_labelsPath)} as you go. Press Ctrl+C to stop.");
        using var stopping = cancellationToken.Register(listener.Stop);
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => AnswerAsync(context, cancellationToken), CancellationToken.None);
        }
    }

    private async Task AnswerAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var response = context.Response;
        try
        {
            var (status, type, body) = await RespondAsync(context.Request, cancellationToken);
            response.StatusCode = (int)status;
            response.ContentType = type;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body, cancellationToken);
            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The browser has moved on to another frame, or the program is stopping.
            response.Abort();
        }
    }

    private async Task<(HttpStatusCode Status, string Type, byte[] Body)> RespondAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.QueryString["token"] ?? string.Empty), Encoding.UTF8.GetBytes(_token)))
        {
            return Text(HttpStatusCode.Forbidden, "Open the address that was printed when this started.");
        }

        try
        {
            switch (request.HttpMethod, request.Url!.AbsolutePath)
            {
                case ("GET", "/"):
                    await using (var page = typeof(LabelCommand).Assembly.GetManifestResourceStream("label.html")!)
                    {
                        using var copy = new MemoryStream();
                        await page.CopyToAsync(copy, cancellationToken);
                        return (HttpStatusCode.OK, "text/html; charset=utf-8", copy.ToArray());
                    }

                case ("GET", "/labels"):
                    return Json(Describe(LabelFile.Read(_labelsPath)));

                case ("GET", "/frame"):
                    var time = double.Parse(request.QueryString["time"] ?? string.Empty, CultureInfo.InvariantCulture);
                    time = Math.Clamp(time, 0, Math.Max(0, _duration - 1));
                    return (HttpStatusCode.OK, MediaTypeNames.Image.Jpeg, await _pictures.FrameAsync(_video, time, FrameHeight, cancellationToken));

                case ("GET", "/portrait") when int.TryParse(request.QueryString["person"], CultureInfo.InvariantCulture, out var number)
                    && _portraits.TryGetValue(number, out var path):
                    return (HttpStatusCode.OK, ImageType(path), await File.ReadAllBytesAsync(path, cancellationToken));

                case ("POST", "/labels") when request.ContentLength64 is > 0 and <= MaxRequest:
                    var sample = await JsonSerializer.DeserializeAsync<LabelledSample>(request.InputStream, _json, cancellationToken)
                        ?? throw new InvalidDataException("Nothing to save.");
                    return Json(Save(sample));

                default:
                    return Text(HttpStatusCode.NotFound, "Not found");
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidDataException)
        {
            return Text(HttpStatusCode.BadRequest, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return Text(HttpStatusCode.InternalServerError, ex.Message);
        }
    }

    private LabelledSample Save(LabelledSample sample)
    {
        lock (_saving)
        {
            // Read again, in case somebody has edited the file by hand.
            var labels = LabelFile.Read(_labelsPath);
            var index = labels.Samples.ToList().FindIndex(s => Math.Abs(s.Time - sample.Time) < 0.001);
            if (index < 0)
            {
                throw new InvalidDataException("There is no such sample.");
            }

            var isPeople = sample.State == LabelState.People;
            if (isPeople && (sample.People.Count == 0 || sample.People.Any(n => labels.Cast.All(p => p.Number != n))))
            {
                throw new InvalidDataException("Choose at least one person from the cast.");
            }

            var saved = labels.Samples[index] with
            {
                State = sample.State,
                People = isPeople ? sample.People.Distinct().Order().ToList() : [],
                Unidentified = isPeople && sample.Unidentified,
                Notes = sample.Notes.ReplaceLineEndings(" ").Trim()
            };
            (labels with { Samples = [.. labels.Samples.Take(index), saved, .. labels.Samples.Skip(index + 1)] }).Save(_labelsPath);
            return saved;
        }
    }

    private object Describe(LabelFile labels) => new
    {
        Title = Path.GetFileNameWithoutExtension(_video),
        Cast = labels.Cast.Select(p => new { p.Number, p.Name, p.Role, HasPortrait = _portraits.ContainsKey(p.Number) }),
        labels.Samples
    };

    private static string ImageType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => MediaTypeNames.Image.Png,
        ".webp" => MediaTypeNames.Image.Webp,
        _ => MediaTypeNames.Image.Jpeg
    };

    private static (HttpStatusCode, string, byte[]) Json(object value)
        => (HttpStatusCode.OK, MediaTypeNames.Application.Json, JsonSerializer.SerializeToUtf8Bytes(value, _json));

    private static (HttpStatusCode, string, byte[]) Text(HttpStatusCode status, string message)
        => (status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(message));
}
