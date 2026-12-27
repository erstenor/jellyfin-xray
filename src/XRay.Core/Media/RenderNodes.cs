namespace XRay.Core.Media;

/// <summary>The GPUs Linux offers for decoding and computing.</summary>
public static class RenderNodes
{
    private const string Intel = "0x8086";

    /// <summary>Paths such as <c>/dev/dri/renderD128</c>, in order.</summary>
    /// <param name="folders">Whether to look for folders, as in <c>/sys/class/drm</c>, instead of devices.</param>
    public static IReadOnlyList<string> All(string devices = "/dev/dri", bool folders = false)
        => Directory.Exists(devices)
            ? (folders ? Directory.GetDirectories(devices, "renderD*") : Directory.GetFiles(devices, "renderD*")).Order(StringComparer.Ordinal).ToList()
            : [];

    /// <summary>
    /// Whether any GPU is Intel's, not just the one used for decoding: a machine may decode on another make and still
    /// recognise faces on Intel's. One whose make cannot be read counts, so that it is tried rather than ignored.
    /// </summary>
    public static bool AnyMayBeIntel(string devices = "/dev/dri", string details = "/sys/class/drm")
        => All(devices).Any(node => Vendor(Path.Combine(details, Path.GetFileName(node), "device", "vendor")) is null or Intel);

    /// <summary>Whether the node is known to be an NVIDIA card's.</summary>
    public static bool IsNvidia(string node, string details = "/sys/class/drm")
        => Vendor(Path.Combine(details, Path.GetFileName(node), "device", "vendor")) == "0x10de";

    /// <summary>Whether the node is known to be an AMD card's.</summary>
    public static bool IsAmd(string node, string details = "/sys/class/drm")
        => Vendor(Path.Combine(details, Path.GetFileName(node), "device", "vendor")) == "0x1002";

    private static string? Vendor(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
