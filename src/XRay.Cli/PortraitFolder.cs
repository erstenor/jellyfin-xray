namespace XRay.Cli;

/// <summary>A folder of portraits named after people. A leading number, as in "01 Cary Grant.jpg", sets billing order.</summary>
internal static class PortraitFolder
{
    private static readonly string[] _imageTypes = [".jpg", ".jpeg", ".png", ".webp"];

    public static IReadOnlyList<(string Name, string Path)> Read(string folder)
        => Directory.GetFiles(folder)
            .Where(path => _imageTypes.Contains(Path.GetExtension(path).ToLowerInvariant()))
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileNameWithoutExtension(path).TrimStart("0123456789 ".ToCharArray()), path))
            .ToList();
}
