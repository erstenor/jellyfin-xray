namespace XRay.Core.Media;

/// <summary>An AMD card and what recognising faces on it takes.</summary>
/// <param name="Environment">Variables that make a program use the card's Vulkan driver, and no other.</param>
/// <param name="Problem">Why faces cannot be recognised on it, in words for the admin, or null if they can.</param>
public sealed record AmdGpu(IReadOnlyDictionary<string, string> Environment, string? Problem);

/// <summary>
/// Finds AMD cards and their Vulkan driver, without loading it. Jellyfin's ffmpeg brings the driver along, but in its
/// own folder, where other programs do not look.
/// </summary>
public static class AmdGpus
{
    private const string BundledFolder = "/usr/lib/jellyfin-ffmpeg";

    /// <summary>Returns the card, or null if there is none.</summary>
    /// <param name="ffmpeg">Path of Jellyfin's ffmpeg.</param>
    /// <param name="systemDrivers">Where the system lists its own Vulkan drivers.</param>
    public static AmdGpu? Find(
        string? ffmpeg,
        string devices = "/dev/dri",
        string details = "/sys/class/drm",
        string bundledFolder = BundledFolder,
        IEnumerable<string>? systemDrivers = null)
    {
        var nodes = RenderNodes.All(devices).Where(node => RenderNodes.IsAmd(node, details)).ToList();
        if (nodes.Count == 0)
        {
            // The system's list of cards is the host's, even in a container that was not given them.
            return RenderNodes.All(details, folders: true).Any(node => RenderNodes.IsAmd(node, details))
                ? Unusable("Jellyfin has no access to it: in Docker, pass /dev/dri to the container")
                : null;
        }

        if (!nodes.Any(MayUse))
        {
            return Unusable($"Jellyfin's user may not use {nodes[0]}: add it to the group that owns it, usually render");
        }

        foreach (var folder in new[] { FolderOf(ffmpeg), bundledFolder }.OfType<string>())
        {
            var libraries = Path.Combine(folder, "lib");
            if (File.Exists(Path.Combine(libraries, "libvulkan.so.1")) && Driver(Path.Combine(folder, "share", "vulkan", "icd.d")) is { } bundled)
            {
                var others = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
                return new AmdGpu(
                    new Dictionary<string, string>(Only(bundled)) { ["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(others) ? libraries : $"{libraries}:{others}" },
                    null);
            }
        }

        return (systemDrivers ?? ["/usr/share/vulkan/icd.d", "/etc/vulkan/icd.d"]).Select(Driver).FirstOrDefault(d => d is not null) is { } installed
            ? new AmdGpu(Only(installed), null)
            : Unusable("its Vulkan driver is missing: use Jellyfin's own ffmpeg (jellyfin-ffmpeg), or install Mesa's Vulkan drivers");
    }

    private static AmdGpu Unusable(string problem) => new(new Dictionary<string, string>(), problem);

    /// <summary>Whether the card may be opened, which Vulkan needs. Its own error would only say that there is no card.</summary>
    private static bool MayUse(string node)
    {
        try
        {
            using var handle = File.OpenHandle(node, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            // Something else: let Vulkan try, and say what is wrong.
            return true;
        }
    }

    /// <summary>Without this, a machine that also has Mesa's software driver could end up computing on the CPU, very slowly.</summary>
    private static Dictionary<string, string> Only(string driver) => new()
    {
        ["VK_DRIVER_FILES"] = driver,

        // The same, for Vulkan before 1.3.207.
        ["VK_ICD_FILENAMES"] = driver
    };

    private static string? Driver(string folder)
        => Directory.Exists(folder)
            ? Directory.GetFiles(folder, "radeon*.json").Order(StringComparer.Ordinal).FirstOrDefault(file => !file.Contains("i686", StringComparison.Ordinal))
            : null;

    private static string? FolderOf(string? ffmpeg)
    {
        try
        {
            return File.Exists(ffmpeg) ? Path.GetDirectoryName(File.ResolveLinkTarget(ffmpeg, returnFinalTarget: true)?.FullName ?? ffmpeg) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
