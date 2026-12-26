using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace XRay.Core.Faces;

/// <summary>
/// Downloads what recognising faces on an NVIDIA card needs, on first use: ONNX Runtime's CUDA build from NuGet and
/// NVIDIA's CUDA 13.0 libraries from NVIDIA's own packages on PyPI. About 1.1 GB, so only fetched when a usable card
/// is found. Everything goes in one folder, which xray-gpu loads ONNX Runtime from and is given as its library path.
/// </summary>
public sealed class CudaStore(string directory, HttpClient http, ILogger logger, IProgress<DownloadProgress>? progress = null)
{
    /// <summary>Changes whenever a package below does, so an old folder is never reused.</summary>
    private const string Version = "1.32.0-cuda13.0";

    /// <summary>Approximate, for the log.</summary>
    private const int TotalMegabytes = 1170;

    /// <summary>
    /// ONNX Runtime must match the managed library's version. CUDA stays at 13.0, the version ONNX Runtime is built
    /// with, as newer minor versions can need newer drivers. cuDNN 9.14 is the release made for CUDA 13.0.
    /// </summary>
    private static readonly Package[] _packages =
    [
        new(
            "ONNX Runtime for NVIDIA",
            "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime.gpu.linux/1.32.0/microsoft.ml.onnxruntime.gpu.linux.1.32.0.nupkg",
            "3d01949bc846d41961b37988d1e63d782a6effcb93b650a6e0577fef982d38b5",
            "runtimes/linux-x64/native/"),
        new(
            "CUDA runtime",
            "https://files.pythonhosted.org/packages/2e/24/d1558f3b68b1d26e706813b1d10aa1d785e4698c425af8db8edc3dced472/nvidia_cuda_runtime-13.0.96-py3-none-manylinux2014_x86_64.manylinux_2_17_x86_64.whl",
            "7f82250d7782aa23b6cfe765ecc7db554bd3c2870c43f3d1821f1d18aebf0548",
            "nvidia/"),
        new(
            "cuBLAS",
            "https://files.pythonhosted.org/packages/28/d4/30e630055d8e0f7058cc0d39e562c965d692f4735537d3f02f45d579a280/nvidia_cublas-13.0.2.14-py3-none-manylinux_2_27_x86_64.whl",
            "0cf238ffdbe46c00cb9aa98e7bca745c223a5ca5a53e686ac8b3e5a08fe80d6c",
            "nvidia/"),
        new(
            "cuRAND",
            "https://files.pythonhosted.org/packages/a5/9f/be0a41ca4a4917abf5cb9ae0daff1a6060cc5de950aec0396de9f3b52bc5/nvidia_curand-10.4.0.35-py3-none-manylinux_2_27_x86_64.whl",
            "1aee33a5da6e1db083fe2b90082def8915f30f3248d5896bcec36a579d941bfc",
            "nvidia/"),
        new(
            "cuDNN",
            "https://files.pythonhosted.org/packages/f6/7c/8dac39238533dba5fdab06ea19a0876a3df15f6b38d9183e953ef9b5af5c/nvidia_cudnn_cu13-9.14.0.64-py3-none-manylinux_2_27_x86_64.whl",
            "024ce8f7571d322991ecadbe82907df2e89b5f36597d03436413ec6dd7c9fe54",
            "nvidia/"),
        new(
            "NVRTC",
            "https://files.pythonhosted.org/packages/c3/68/483a78f5e8f31b08fb1bb671559968c0ca3a065ac7acabfc7cee55214fd6/nvidia_cuda_nvrtc-13.0.88-py3-none-manylinux2010_x86_64.manylinux_2_12_x86_64.whl",
            "ad9b6d2ead2435f11cbb6868809d2adeeee302e9bb94bcf0539c7a40d80e8575",
            "nvidia/"),
    ];

    /// <summary>Whether the libraries are already here.</summary>
    public bool IsInstalled => Directory.Exists(Path.Combine(directory, "cuda-" + Version));

    /// <summary>Returns the folder holding every library, downloading them if needed.</summary>
    public async Task<string> EnsureAsync(CancellationToken cancellationToken)
    {
        var installed = Path.Combine(directory, "cuda-" + Version);
        if (Directory.Exists(installed))
        {
            return installed;
        }

        Directory.CreateDirectory(directory);
        var unpacked = installed + ".tmp";
        if (Directory.Exists(unpacked))
        {
            Directory.Delete(unpacked, recursive: true);
        }

        Directory.CreateDirectory(unpacked);
        logger.LogInformation("Downloading NVIDIA GPU support (about {Size} MB, {Count} packages)", TotalMegabytes, _packages.Length);
        foreach (var package in _packages)
        {
            await InstallAsync(package, unpacked, cancellationToken).ConfigureAwait(false);
        }

        // Renamed only once complete, so an interrupted download is never mistaken for a finished one.
        Directory.Move(unpacked, installed);
        return installed;
    }

    private async Task InstallAsync(Package package, string target, CancellationToken cancellationToken)
    {
        var file = Path.Combine(directory, "cuda-package.tmp");
        try
        {
            await Download.ToFileAsync(http, package.Url, file, $"NVIDIA GPU support: {package.Name}", progress, cancellationToken).ConfigureAwait(false);
            await using (var stream = File.OpenRead(file))
            {
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
                if (hash != package.Hash)
                {
                    throw new InvalidDataException($"The {package.Name} package failed its checksum.");
                }
            }

            // NuGet and Python packages are both zip files. Only the Linux libraries are kept, all in one folder.
            using var archive = ZipFile.OpenRead(file);
            foreach (var entry in archive.Entries.Where(e => IsLibrary(e, package.Folder)))
            {
                entry.ExtractToFile(Path.Combine(target, entry.Name), overwrite: true);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static bool IsLibrary(ZipArchiveEntry entry, string folder)
        => entry.FullName.StartsWith(folder, StringComparison.Ordinal)
            && entry.Name.Length > 0
            && (entry.Name.EndsWith(".so", StringComparison.Ordinal) || entry.Name.Contains(".so.", StringComparison.Ordinal));

    private sealed record Package(string Name, string Url, string Hash, string Folder);
}
