using System.Text;
using System.Text.RegularExpressions;

namespace XRay.Core.Media;

/// <summary>An NVIDIA card and whether this process could compute on it.</summary>
/// <param name="Driver">The driver's version as NVIDIA writes it, such as 580.95.05, when the kernel says.</param>
/// <param name="Problem">Why faces cannot be recognised on it, in words for the admin, or null if they can.</param>
public sealed record NvidiaGpu(string? Driver, string? Problem);

/// <summary>
/// Finds NVIDIA cards without loading any of NVIDIA's libraries, which must stay out of Jellyfin's own process. Docker
/// containers see a card only when started with NVIDIA's runtime, and can compute on it only with the "compute"
/// capability, which adds libcuda.
/// </summary>
public static partial class NvidiaGpus
{
    /// <summary>The oldest driver CUDA 13, which ONNX Runtime's GPU build needs, runs on.</summary>
    public const int MinimumDriver = 580;

    private const string Nvidia = "0x10de";

    private static readonly string[] _libraryFolders =
        ["/usr/lib/x86_64-linux-gnu", "/usr/lib64", "/usr/lib", "/usr/local/nvidia/lib64", "/usr/local/nvidia/lib", "/usr/lib/wsl/lib"];

    /// <summary>Returns the card, or null if this machine shows no sign of one.</summary>
    public static NvidiaGpu? Find(
        string devices = "/dev",
        string drm = "/sys/class/drm",
        string driverVersion = "/proc/driver/nvidia/version",
        string libraryCache = "/etc/ld.so.cache",
        IEnumerable<string>? libraryFolders = null)
    {
        var cardDevices = Directory.Exists(devices)
            ? Directory.GetFiles(devices, "nvidia*").Where(path => CardDevice().IsMatch(Path.GetFileName(path))).ToList()
            : [];
        var driver = ReadDriver(driverVersion);
        var listed = File.Exists(driverVersion) || cardDevices.Count > 0 || AnyVendor(drm, Nvidia);
        if (!listed)
        {
            return null;
        }

        string? problem = null;
        if (cardDevices.Count == 0 || !File.Exists(Path.Combine(devices, "nvidiactl")))
        {
            problem = "the card is not available here: in Docker, start Jellyfin with NVIDIA's container runtime (--gpus all)";
        }
        else if (!HasLibrary("libcuda.so.1", libraryCache, libraryFolders ?? _libraryFolders))
        {
            problem = "CUDA (libcuda.so.1) is missing: in Docker, add compute to NVIDIA_DRIVER_CAPABILITIES";
        }
        else if (driver is not null && int.Parse(driver.AsSpan(0, driver.IndexOf('.')), System.Globalization.CultureInfo.InvariantCulture) < MinimumDriver)
        {
            problem = $"driver {driver} is too old: CUDA 13 needs {MinimumDriver} or newer";
        }

        return new NvidiaGpu(driver, problem);
    }

    /// <summary>Reads the version from a line such as "NVRM version: NVIDIA UNIX x86_64 Kernel Module  580.95.05  ...".</summary>
    public static string? ParseDriver(string text)
        => DriverVersion().Match(text) is { Success: true } match ? match.Groups[1].Value : null;

    private static string? ReadDriver(string path)
    {
        try
        {
            return File.Exists(path) ? ParseDriver(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool AnyVendor(string drm, string vendor)
    {
        if (!Directory.Exists(drm))
        {
            return false;
        }

        foreach (var card in Directory.GetDirectories(drm))
        {
            try
            {
                var file = Path.Combine(card, "device", "vendor");
                if (File.Exists(file) && File.ReadAllText(file).Trim() == vendor)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Not readable: not evidence either way.
            }
        }

        return false;
    }

    /// <summary>Whether the dynamic loader would find the library, without loading it.</summary>
    private static bool HasLibrary(string name, string cache, IEnumerable<string> folders)
    {
        try
        {
            // The cache lists every library ldconfig found, NVIDIA's runtime included, as plain strings.
            if (File.Exists(cache) && Contains(File.ReadAllBytes(cache), Encoding.ASCII.GetBytes(name + "\0")))
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to looking in the usual places.
        }

        return folders.Any(folder => File.Exists(Path.Combine(folder, name)));
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    [GeneratedRegex(@"^nvidia\d+$")]
    private static partial Regex CardDevice();

    [GeneratedRegex(@"Kernel Module.*?\s(\d{3,}\.\d+(?:\.\d+)?)\s")]
    private static partial Regex DriverVersion();
}
