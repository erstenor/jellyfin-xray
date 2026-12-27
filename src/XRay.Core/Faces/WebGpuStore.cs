using Microsoft.Extensions.Logging;

namespace XRay.Core.Faces;

/// <summary>
/// Downloads ONNX Runtime's WebGPU provider on first use. It computes through Vulkan, so AMD cards need nothing beyond
/// the driver that comes with Jellyfin's ffmpeg.
/// </summary>
public sealed class WebGpuStore(string directory, HttpClient http, ILogger logger, IProgress<DownloadProgress>? progress = null)
{
    // Checked with ONNX Runtime 1.32.0 (Microsoft.ML.OnnxRuntime in XRay.Core.csproj). Check it again when either changes:
    // the provider warns that the two may not match if they come from different builds. It also carries its own copy of
    // Microsoft's telemetry, which is off because xray-gpu sets ORT_DISABLE_TELEMETRY before loading anything.
    private const string Version = "0.6.0";
    private const string PackageUrl = $"https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime.ep.webgpu/{Version}/microsoft.ml.onnxruntime.ep.webgpu.{Version}.nupkg";
    private const string PackageHash = "ec1123d85edff3dd4aa6ed40adcf55df6d69c60319f4430732d930e3db5f83e7";
    private const string Library = "libonnxruntime_providers_webgpu.so";

    private readonly string _installed = Path.Combine(directory, "webgpu-" + Version);

    /// <summary>Whether the library is already here.</summary>
    public static bool IsInstalled(string directory) => File.Exists(Path.Combine(directory, "webgpu-" + Version, Library));

    /// <summary>Returns the path of the provider library, downloading it if needed.</summary>
    public async Task<string> EnsureAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_installed))
        {
            Directory.CreateDirectory(directory);
            logger.LogInformation("Downloading AMD GPU support (about 56 MB) from {Url}", PackageUrl);
            await NuGetLibrary.InstallAsync(http, PackageUrl, PackageHash, "AMD GPU support", _installed, progress, cancellationToken).ConfigureAwait(false);
        }

        return Path.Combine(_installed, Library);
    }
}
