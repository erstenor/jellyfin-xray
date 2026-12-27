using XRay.Core.Media;

namespace XRay.Core.Tests;

public sealed class AmdGpusTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("xray-amd-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Bundle => Path.Combine(_folder, "jellyfin-ffmpeg");

    private string SystemDrivers => Path.Combine(_folder, "system");

    [Theory]
    [InlineData("0x8086")]
    [InlineData("0x10de")]
    public void OtherMakesAreNotAmd(string vendor)
    {
        Card("renderD128", vendor);
        Write(Bundle, "lib/libvulkan.so.1", "share/vulkan/icd.d/radeon_icd.json");

        Assert.Null(Find());
    }

    [Fact]
    public void ACardDockerWasNotGivenIsExplained()
    {
        // Sysfs shows the host's card, but the container has no device for it.
        Card("renderD128", "0x1002");
        File.Delete(Path.Combine(_folder, "dri", "renderD128"));

        Assert.Contains("Docker", Find()?.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ACardJellyfinMayNotOpenIsExplained()
    {
        // Permissions do not stop root.
        if (Environment.IsPrivilegedProcess || OperatingSystem.IsWindows())
        {
            return;
        }

        Card("renderD128", "0x1002");
        Write(Bundle, "ffmpeg", "lib/libvulkan.so.1", "share/vulkan/icd.d/radeon_icd.json");
        File.SetUnixFileMode(Path.Combine(_folder, "dri", "renderD128"), UnixFileMode.None);

        Assert.Contains("renderD128", Find()?.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDriverComesWithJellyfinsFfmpeg()
    {
        Card("renderD128", "0x8086");
        Card("renderD129", "0x1002");
        Write(Bundle, "ffmpeg", "lib/libvulkan.so.1", "share/vulkan/icd.d/intel_icd.json", "share/vulkan/icd.d/radeon_icd.json");
        Write(SystemDrivers, "radeon_icd.x86_64.json");

        // Jellyfin may be set to a link to it.
        var link = Path.Combine(_folder, "ffmpeg");
        File.CreateSymbolicLink(link, Path.Combine(Bundle, "ffmpeg"));
        var card = AmdGpus.Find(link, Path.Combine(_folder, "dri"), Path.Combine(_folder, "drm"), Path.Combine(_folder, "elsewhere"), [SystemDrivers]);

        Assert.NotNull(card);
        Assert.Null(card.Problem);
        Assert.Equal(Path.Combine(Bundle, "share/vulkan/icd.d/radeon_icd.json"), card.Environment["VK_DRIVER_FILES"]);
        Assert.Equal(card.Environment["VK_DRIVER_FILES"], card.Environment["VK_ICD_FILENAMES"]);
        Assert.Equal(Path.Combine(Bundle, "lib"), card.Environment["LD_LIBRARY_PATH"].Split(':')[0]);
    }

    [Fact]
    public void TheSystemsDriverWillDo()
    {
        // Another ffmpeg, without a driver. Mesa's software driver must not be picked instead of the card's.
        Card("renderD128", "0x1002");
        Write(Bundle, "ffmpeg");
        Write(SystemDrivers, "lvp_icd.x86_64.json", "radeon_icd.i686.json", "radeon_icd.x86_64.json");

        var card = Find();

        Assert.NotNull(card);
        Assert.Null(card.Problem);
        Assert.Equal(Path.Combine(SystemDrivers, "radeon_icd.x86_64.json"), card.Environment["VK_DRIVER_FILES"]);
        Assert.False(card.Environment.ContainsKey("LD_LIBRARY_PATH"));
    }

    [Fact]
    public void AMissingDriverIsExplained()
    {
        Card("renderD128", "0x1002");
        Write(SystemDrivers, "lvp_icd.x86_64.json");

        Assert.Contains("Vulkan", Find()?.Problem, StringComparison.Ordinal);
    }

    private static void Write(string folder, params string[] files)
    {
        foreach (var file in files.Select(f => Path.Combine(folder, f)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Empty);
        }
    }

    private AmdGpu? Find()
        => AmdGpus.Find(Path.Combine(Bundle, "ffmpeg"), Path.Combine(_folder, "dri"), Path.Combine(_folder, "drm"), Bundle, [SystemDrivers]);

    private void Card(string name, string vendor)
    {
        Write(Path.Combine(_folder, "dri"), name);
        var device = Directory.CreateDirectory(Path.Combine(_folder, "drm", name, "device")).FullName;
        File.WriteAllText(Path.Combine(device, "vendor"), vendor + "\n");
    }
}
