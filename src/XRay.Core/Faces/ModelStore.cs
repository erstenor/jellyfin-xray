using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace XRay.Core.Faces;

public sealed record ModelPaths(FaceModels Models, string Detector, string Embedder);

/// <summary>Downloads face models on first use. They are large, and not all may be shared by everyone, so none are bundled.</summary>
public sealed class ModelStore(string directory, HttpClient http, ILogger logger, IProgress<DownloadProgress>? progress = null)
{
    /// <summary>Returns verified model files, downloading them if they are missing or damaged.</summary>
    public async Task<ModelPaths> EnsureAsync(FaceModels models, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var missing = new List<ModelFile>();
        foreach (var file in new[] { models.Detector, models.Embedder })
        {
            if (!await MatchesAsync(PathOf(file), file.Hash, cancellationToken).ConfigureAwait(false))
            {
                missing.Add(file);
            }
        }

        foreach (var file in missing.Where(f => f.Url is not null))
        {
            logger.LogInformation("Downloading a face model from {Url}", file.Url);
            await InstallAsync(
                file,
                temporary => Download.ToFileAsync(http, file.Url!, temporary, "face models", progress, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }

        var packaged = missing.Where(f => f.Url is null).ToList();
        if (packaged.Count > 0)
        {
            await UnpackAsync(models.PackageUrl!, packaged, cancellationToken).ConfigureAwait(false);
        }

        return new ModelPaths(models, PathOf(models.Detector), PathOf(models.Embedder));
    }

    private static async Task<bool> MatchesAsync(string path, string expected, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return string.Equals(Convert.ToHexStringLower(hash), expected, StringComparison.Ordinal);
    }

    private string PathOf(ModelFile file) => Path.Combine(directory, file.Name);

    private async Task UnpackAsync(string url, IReadOnlyList<ModelFile> files, CancellationToken cancellationToken)
    {
        logger.LogInformation("Downloading face models from {Url}", url);
        var package = Path.Combine(directory, "package.zip.tmp");
        try
        {
            await Download.ToFileAsync(http, url, package, "face models", progress, cancellationToken).ConfigureAwait(false);
            using var archive = ZipFile.OpenRead(package);
            foreach (var file in files)
            {
                var entry = archive.Entries.FirstOrDefault(e => e.Name == file.Name)
                    ?? throw new InvalidDataException($"{file.Name} is missing from the model package.");
                await InstallAsync(
                    file,
                    temporary =>
                    {
                        entry.ExtractToFile(temporary, overwrite: true);
                        return Task.CompletedTask;
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            File.Delete(package);
        }
    }

    /// <summary>Puts a file in place only once it is complete and correct.</summary>
    private async Task InstallAsync(ModelFile file, Func<string, Task> write, CancellationToken cancellationToken)
    {
        var temporary = PathOf(file) + ".tmp";
        try
        {
            await write(temporary).ConfigureAwait(false);
            if (!await MatchesAsync(temporary, file.Hash, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidDataException($"{file.Name} failed its checksum.");
            }

            File.Move(temporary, PathOf(file), overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
