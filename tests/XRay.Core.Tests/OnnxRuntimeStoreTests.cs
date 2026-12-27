using System.Text.RegularExpressions;
using XRay.Core.Faces;
using Xunit;

namespace XRay.Core.Tests;

public sealed partial class OnnxRuntimeStoreTests
{
    private static string Repository([System.Runtime.CompilerServices.CallerFilePath] string path = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    [Fact]
    public void Version_MatchesThePackage()
    {
        var project = File.ReadAllText(Path.Combine(Repository(), "src", "XRay.Core", "XRay.Core.csproj"));

        Assert.Equal(OnnxRuntimeStore.Version, PackageVersion().Match(project).Groups[1].Value);
    }

    [Fact]
    public void WindowsChecksums_MatchOurBuild()
    {
        var built = File.ReadAllLines(Path.Combine(Repository(), "onnxruntime-windows.sha256"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(parts => parts[1].TrimStart('*'), parts => parts[0]);

        Assert.Equal(built, OnnxRuntimeStore.Files["win-x64"].ToDictionary(file => file.Name, file => file.Sha256));
    }

    [Fact]
    public void EachSystem_ListsItsLibraryFirst()
    {
        Assert.Equal("libonnxruntime.so", OnnxRuntimeStore.Files["linux-arm64"][0].Name);
        Assert.Equal("libonnxruntime.dylib", OnnxRuntimeStore.Files["osx-arm64"][0].Name);
        Assert.Equal("onnxruntime.dll", OnnxRuntimeStore.Files["win-x64"][0].Name);
    }

    [Fact]
    public void ThisMachine_IsSupported()
    {
        // Tests run on Linux x64 in CI, where the library is carried.
        Assert.True(OnnxRuntimeStore.IsSupported);
    }

    [GeneratedRegex("Include=\"Microsoft.ML.OnnxRuntime\" Version=\"([^\"]+)\"")]
    private static partial Regex PackageVersion();
}
