using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace XRay.Core.Faces;

/// <summary>
/// Downloads Intel's OpenVINO provider for ONNX Runtime on first use. It is far larger than everything else put
/// together and only helps on machines with an Intel GPU.
/// </summary>
public sealed class OpenVinoStore(string directory, HttpClient http, ILogger logger, IProgress<DownloadProgress>? progress = null)
{
    private const string Version = "1.9.0";
    private const string PackageUrl = $"https://api.nuget.org/v3-flatcontainer/intel.ml.onnxruntime.ep.openvino/{Version}/intel.ml.onnxruntime.ep.openvino.{Version}.nupkg";
    private const string PackageHash = "e7ec0477afdece2407141bc6f1e8d7153aea864283c94614ea39b2c4f0e74880";
    private const string Library = "libonnxruntime_providers_openvino_plugin.so";

    /// <summary>Whether a build exists for this machine.</summary>
    public static bool IsSupported => OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>Returns the path of the provider library, downloading it if needed.</summary>
    public async Task<string> EnsureAsync(CancellationToken cancellationToken)
    {
        var installed = Path.Combine(directory, "openvino-" + Version);
        if (Directory.Exists(installed))
        {
            return Path.Combine(installed, Library);
        }

        Directory.CreateDirectory(directory);
        logger.LogInformation("Downloading Intel GPU support (about 130 MB) from {Url}", PackageUrl);
        await NuGetLibrary.InstallAsync(http, PackageUrl, PackageHash, "Intel GPU support", installed, progress, cancellationToken).ConfigureAwait(false);
        return Path.Combine(installed, Library);
    }
}
