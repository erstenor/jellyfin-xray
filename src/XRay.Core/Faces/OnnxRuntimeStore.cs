using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;

namespace XRay.Core.Faces;

/// <summary>
/// Downloads ONNX Runtime's native library for this system on first use, so the plugin carries only the one most
/// servers need (Linux on x64). The files are attached to our release onnxruntime-&lt;version&gt;, compressed, and checked
/// against the checksums below: Microsoft's NuGet package for ARM Linux and Macs, our own build without telemetry for
/// Windows (see onnxruntime-windows.yml).
/// </summary>
public sealed class OnnxRuntimeStore(string directory, HttpClient http, ILogger logger, IProgress<DownloadProgress>? progress = null)
{
    /// <summary>Must equal the version of the Microsoft.ML.OnnxRuntime package.</summary>
    internal const string Version = "1.32.0";

    private const string ReleaseUrl = $"https://github.com/jobinlawrance/jellyfin-xray/releases/download/onnxruntime-{Version}/";

    private static readonly Lock _lock = new();
    private static string? _used;

    /// <summary>The files for each system, the library itself first, with the SHA-256 of each once unpacked.</summary>
    internal static readonly IReadOnlyDictionary<string, (string Name, string Sha256)[]> Files = new Dictionary<string, (string, string)[]>
    {
        ["linux-arm64"] =
        [
            ("libonnxruntime.so", "fd1db07c49cb1ad11370ef4393a405eef959fa9622fb5b2880f85d025757e719"),
            ("libonnxruntime_providers_shared.so", "f91fa2b0a2b8dba9cbc319254d342fa8201fd94b5912b9ce717f82e2207ee3d5")
        ],
        ["osx-arm64"] =
        [
            ("libonnxruntime.dylib", "21ff304871400e846a30c8a1165d15173add56598afb45f98227e2dfc716a497")
        ],
        ["win-x64"] =
        [
            ("onnxruntime.dll", "61302de00f6912421d35da524ec9443ded73bd03f545a23af49194af63f7819d"),
            ("onnxruntime_providers_shared.dll", "4f7b81b484a2b58ee4a2df2441eff6565243c86430ad2b97eba199cedcb1db87")
        ]
    };

    /// <summary>This system, as ONNX Runtime's packages name it.</summary>
    internal static string System => (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux")
        + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    /// <summary>The plugin carries this system's library, or none exists.</summary>
    public static bool IsBundled => System == "linux-x64";

    /// <summary>Whether X-Ray can run here at all.</summary>
    public static bool IsSupported => IsBundled || Files.ContainsKey(System);

    /// <summary>Downloads this system's library if needed and makes ONNX Runtime use it. Does nothing where it is bundled.</summary>
    /// <exception cref="PlatformNotSupportedException">No build exists for this system.</exception>
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (IsBundled)
        {
            return;
        }

        if (!Files.TryGetValue(System, out var files))
        {
            throw new PlatformNotSupportedException($"X-Ray has no face recognition library for {System}. It runs on Linux (x64 and ARM64), Windows (x64) and Macs with Apple silicon.");
        }

        var installed = Path.Combine(directory, $"onnxruntime-{Version}-{System}");
        if (!Directory.Exists(installed))
        {
            await DownloadAsync(installed, files, cancellationToken).ConfigureAwait(false);
        }

        Use(Path.Combine(installed, files[0].Name));
    }

    /// <summary>Points ONNX Runtime at the library. Must happen before ONNX Runtime first loads, and only once.</summary>
    private void Use(string library)
    {
        lock (_lock)
        {
            if (_used == library)
            {
                return;
            }

            if (_used is not null)
            {
                throw new InvalidOperationException("ONNX Runtime is already loaded from " + _used);
            }

            // ONNX Runtime looks in runtimes/<system>/native beside itself unless told another program decides.
            OrtEnv.DisableDllImportResolver = true;
            NativeLibrary.SetDllImportResolver(typeof(OrtEnv).Assembly, (name, _, _) =>
                name == "onnxruntime" ? NativeLibrary.Load(library) : IntPtr.Zero);
            _used = library;
            logger.LogInformation("Using ONNX Runtime {Version} for {System}", Version, System);
        }
    }

    private async Task DownloadAsync(string installed, (string Name, string Sha256)[] files, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var unpacked = installed + ".tmp";
        if (Directory.Exists(unpacked))
        {
            Directory.Delete(unpacked, recursive: true);
        }

        Directory.CreateDirectory(unpacked);
        foreach (var (name, sha256) in files)
        {
            var url = $"{ReleaseUrl}{System}-{name}.gz";
            logger.LogInformation("Downloading the face recognition library for {System} from {Url}", System, url);
            var packed = Path.Combine(unpacked, name + ".gz");
            await Download.ToFileAsync(http, url, packed, "Face recognition library", progress, cancellationToken).ConfigureAwait(false);
            var target = Path.Combine(unpacked, name);
            await using (var source = new GZipStream(File.OpenRead(packed), CompressionMode.Decompress))
            await using (var output = File.Create(target))
            {
                await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            File.Delete(packed);
            await using (var check = File.OpenRead(target))
            {
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancellationToken).ConfigureAwait(false));
                if (hash != sha256)
                {
                    Directory.Delete(unpacked, recursive: true);
                    throw new InvalidDataException($"{name} failed its checksum.");
                }
            }
        }

        // Renamed only once complete, so an interrupted download is never mistaken for a finished one.
        Directory.Move(unpacked, installed);
    }
}
