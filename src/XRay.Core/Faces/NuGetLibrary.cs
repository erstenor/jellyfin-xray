using System.IO.Compression;
using System.Security.Cryptography;

namespace XRay.Core.Faces;

/// <summary>Installs the Linux libraries of a NuGet package.</summary>
internal static class NuGetLibrary
{
    private const string NativeFolder = "runtimes/linux-x64/native/";

    /// <param name="installed">The folder to put them in, which must not exist yet.</param>
    /// <param name="name">What the package is, for the dashboard and errors.</param>
    /// <param name="hash">The package's SHA-256, in lower case.</param>
    public static async Task InstallAsync(
        HttpClient http,
        string url,
        string hash,
        string name,
        string installed,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var package = installed + ".nupkg.tmp";
        var unpacked = installed + ".tmp";
        try
        {
            await Download.ToFileAsync(http, url, package, name, progress, cancellationToken).ConfigureAwait(false);
            await using (var stream = File.OpenRead(package))
            {
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)) != hash)
                {
                    throw new InvalidDataException($"The package with {name} failed its checksum.");
                }
            }

            if (Directory.Exists(unpacked))
            {
                Directory.Delete(unpacked, recursive: true);
            }

            Directory.CreateDirectory(unpacked);
            using (var archive = ZipFile.OpenRead(package))
            {
                foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith(NativeFolder, StringComparison.Ordinal) && e.Name.Length > 0))
                {
                    entry.ExtractToFile(Path.Combine(unpacked, entry.Name));
                }
            }

            // Renamed only once complete, so an interrupted download is never mistaken for a finished one.
            Directory.Move(unpacked, installed);
        }
        finally
        {
            File.Delete(package);
        }
    }
}
