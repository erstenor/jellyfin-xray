using XRay.Core.Media;

namespace XRay.Core.Tests;

public sealed class NvidiaGpusTests : IDisposable
{
    private const string Proprietary = "NVRM version: NVIDIA UNIX x86_64 Kernel Module  580.95.05  Tue Sep 23 09:55:41 UTC 2025\nGCC version:  gcc version 12.2.0\n";
    private const string Open = "NVRM version: NVIDIA UNIX Open Kernel Module for x86_64  590.44.01  Release Build  (dvs-builder@U16-I3-B03-4-3)\n";
    private const string Old = "NVRM version: NVIDIA UNIX x86_64 Kernel Module  570.172.08  Tue Jul  8 18:17:16 UTC 2025\n";

    private readonly string _folder = Directory.CreateTempSubdirectory("xray-nvidia-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Devices => Path.Combine(_folder, "dev");

    private string Drm => Path.Combine(_folder, "drm");

    private string DriverFile => Path.Combine(_folder, "version");

    private string Cache => Path.Combine(_folder, "ld.so.cache");

    private string Libraries => Path.Combine(_folder, "lib");

    [Theory]
    [InlineData(Proprietary, "580.95.05")]
    [InlineData(Open, "590.44.01")]
    [InlineData(Old, "570.172.08")]
    [InlineData("nonsense", null)]
    public void ReadsTheDriverVersion(string text, string? expected)
        => Assert.Equal(expected, NvidiaGpus.ParseDriver(text));

    [Fact]
    public void NoSignOfACardIsNone()
    {
        Directory.CreateDirectory(Devices);
        Card(Drm, "card0", "0x8086");
        Assert.Null(Find());
    }

    [Fact]
    public void AUsableCardHasNoProblem()
    {
        Passed();
        File.WriteAllText(DriverFile, Proprietary);
        Cached("libcuda.so.1");

        var card = Find();

        Assert.NotNull(card);
        Assert.Null(card.Problem);
        Assert.Equal("580.95.05", card.Driver);
    }

    [Fact]
    public void ACardDockerWasNotGivenIsExplained()
    {
        // The host's card shows in sysfs, but the container has no device for it.
        Directory.CreateDirectory(Devices);
        Card(Drm, "card1", "0x10de");

        var card = Find();

        Assert.NotNull(card);
        Assert.Contains("container runtime", card.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingCudaIsExplained()
    {
        Passed();
        File.WriteAllText(DriverFile, Proprietary);
        Cached("libnvidia-encode.so.1", "libnvcuvid.so.1");

        Assert.Contains("NVIDIA_DRIVER_CAPABILITIES", Find()?.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void CudaIsAlsoFoundOutsideTheCache()
    {
        Passed();
        Directory.CreateDirectory(Libraries);
        File.WriteAllText(Path.Combine(Libraries, "libcuda.so.1"), string.Empty);

        Assert.Null(Find()?.Problem);
    }

    [Fact]
    public void AnOldDriverIsExplained()
    {
        Passed();
        File.WriteAllText(DriverFile, Old);
        Cached("libcuda.so.1");

        Assert.Contains("too old", Find()?.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownDriverIsTried()
    {
        Passed();
        Cached("libcuda.so.1");

        var card = Find();

        Assert.Null(card?.Problem);
        Assert.Null(card?.Driver);
    }

    [Fact]
    public void OnlyNvidiaRenderNodesAreTold()
    {
        Card(Drm, "renderD128", "0x10de");
        Card(Drm, "renderD129", "0x8086");

        Assert.True(RenderNodes.IsNvidia("/dev/dri/renderD128", Drm));
        Assert.False(RenderNodes.IsNvidia("/dev/dri/renderD129", Drm));
        Assert.False(RenderNodes.IsNvidia("/dev/dri/renderD130", Drm));
    }

    private NvidiaGpu? Find() => NvidiaGpus.Find(Devices, Drm, DriverFile, Cache, [Libraries]);

    /// <summary>The devices NVIDIA's container runtime adds.</summary>
    private void Passed()
    {
        Directory.CreateDirectory(Devices);
        foreach (var name in new[] { "nvidia0", "nvidiactl", "nvidia-uvm" })
        {
            File.WriteAllText(Path.Combine(Devices, name), string.Empty);
        }
    }

    /// <summary>Writes a cache shaped like ldconfig's: names and paths as strings ending in a zero byte.</summary>
    private void Cached(params string[] names)
    {
        using var file = File.Create(Cache);
        file.Write("glibc-ld.so.cache1.1\0"u8);
        foreach (var name in names)
        {
            file.Write(System.Text.Encoding.ASCII.GetBytes($"{name}\0/usr/lib/x86_64-linux-gnu/{name}\0"));
        }
    }

    private static void Card(string drm, string name, string vendor)
    {
        var device = Directory.CreateDirectory(Path.Combine(drm, name, "device")).FullName;
        File.WriteAllText(Path.Combine(device, "vendor"), vendor + "\n");
    }
}
