using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using XRay.Core.Faces;

namespace XRay.Core.Tests;

public sealed class FaceModelsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("xray-models-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ResultsWithoutModelsAreInsightFaces()
    {
        Assert.True(FaceModels.AreSame(null, FaceModels.InsightFace.Id));
        Assert.False(FaceModels.AreSame(null, FaceModels.Free.Id));
        Assert.True(FaceModels.AreSame(FaceModels.Free.Id, FaceModels.Free.Id));
        Assert.Null(FaceModels.Find("something else"));
        Assert.All(FaceModels.All, models => Assert.Same(models, FaceModels.Find(models.Id)));
    }

    [Fact]
    public async Task Store_DownloadsOnlyTheChosenModelsAndOnlyOnce()
    {
        var web = new FakeWeb { ["http://one/a"] = "detector"u8.ToArray(), ["http://two/b"] = "embedder"u8.ToArray() };
        var models = Models(new("a.onnx", Hash("detector"), "http://one/a"), new("b.onnx", Hash("embedder"), "http://two/b"));

        var paths = await EnsureAsync(web, models);
        await EnsureAsync(web, models);

        Assert.Equal("detector", await File.ReadAllTextAsync(paths.Detector));
        Assert.Equal("embedder", await File.ReadAllTextAsync(paths.Embedder));
        Assert.Same(models, paths.Models);
        Assert.Equal(["http://one/a", "http://two/b"], web.Asked);

        // One damaged file does not bring back the other.
        await File.WriteAllTextAsync(paths.Embedder, "broken");
        await EnsureAsync(web, models);
        Assert.Equal("embedder", await File.ReadAllTextAsync(paths.Embedder));
        Assert.Equal(["http://one/a", "http://two/b", "http://two/b"], web.Asked);
    }

    [Fact]
    public async Task Store_TakesFilesOutOfAPackage()
    {
        using var package = new MemoryStream();
        using (var archive = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in new[] { "a", "b", "unused" })
            {
                using var entry = archive.CreateEntry($"folder/{name}.onnx").Open();
                entry.Write(Encoding.UTF8.GetBytes(name));
            }
        }

        var web = new FakeWeb { ["http://package/"] = package.ToArray() };
        var models = Models(new("a.onnx", Hash("a")), new("b.onnx", Hash("b"))) with { PackageUrl = "http://package/" };

        await EnsureAsync(web, models);

        Assert.Equal(["a.onnx", "b.onnx"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
        Assert.Single(web.Asked);
    }

    [Fact]
    public async Task Store_RefusesAFileThatHasChanged()
    {
        var web = new FakeWeb { ["http://one/a"] = "something else"u8.ToArray() };
        var models = Models(new("a.onnx", Hash("detector"), "http://one/a"), new("b.onnx", Hash("embedder"), "http://two/b"));

        await Assert.ThrowsAsync<InvalidDataException>(() => EnsureAsync(web, models));

        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void YuNet_PlacesFacesInTheOriginalPicture()
    {
        // Two rows of three cells, 16 px each, in a view that starts 100 px in and is shrunk to half its size. Only the fifth cell is sure enough.
        float[] classes = [0, 0.9f, 0, 0, 1.2f, 0];
        float[] objects = [0, 0.2f, 0, 0, 0.81f, 0];
        var boxes = new float[6 * 4];
        var landmarks = new float[6 * 10];
        new[] { 0.5f, 0.25f, MathF.Log(2), MathF.Log(3) }.CopyTo(boxes, 4 * 4);
        new[] { 0f, 0, 1, 0, 0.5f, 0.5f, 0, 1, 1, 1 }.CopyTo(landmarks, 4 * 10);

        var found = new List<FaceCandidate>();
        YuNetDetector.Decode(classes, objects, boxes, landmarks, stride: 16, columns: 3, new(100, 0, 0.5f), minScore: 0.7f, found);

        var face = Assert.Single(found);
        Assert.Equal(0.9f, face.Score, 1e-5f);
        Assert.Equal(116, face.Box.Left, 1e-3f);
        Assert.Equal(-8, face.Box.Top, 1e-3f);
        Assert.Equal(180, face.Box.Right, 1e-3f);
        Assert.Equal(88, face.Box.Bottom, 1e-3f);
        Assert.Equal([132, 32, 164, 32, 148, 48, 132, 64, 164, 64], face.Landmarks);
    }

    [Theory]
    [InlineData(320, 180, 0)]
    [InlineData(640, 480, 0)]
    [InlineData(1280, 720, 2)]
    [InlineData(1280, 536, 3)]
    [InlineData(720, 1280, 2)]
    [InlineData(1280, 200, 3)]
    public void YuNet_LooksCloserAtLargePictures(int width, int height, int closer)
    {
        var views = YuNetDetector.Views(width, height);

        Assert.Equal(1 + closer, views.Count);
        Assert.Equal(640f / Math.Max(width, height), views[0].Scale);

        // A face of 100 px is whole in at least one of them, wherever it is.
        for (var x = 0; x + 100 <= width; x += 5)
        {
            for (var y = 0; y + 100 <= height; y += 5)
            {
                var face = new FaceBox(x, y, x + 100, y + 100);
                Assert.True(closer == 0 || views.Skip(1).Any(v => Contains(v, face) && YuNetDetector.IsWhole(face, v, width, height)));
            }
        }

        static bool Contains(YuNetDetector.View view, FaceBox face)
            => face.Left >= view.Left && face.Top >= view.Top
                && face.Right <= view.Left + (640 / view.Scale) + 1 && face.Bottom <= view.Top + (640 / view.Scale) + 1;
    }

    private static string Hash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static FaceModels Models(ModelFile detector, ModelFile embedder) => new("test", "Test", detector, embedder, 10, 0.35f);

    private async Task<ModelPaths> EnsureAsync(FakeWeb web, FaceModels models)
    {
        using var http = new HttpClient(web, disposeHandler: false);
        return await new ModelStore(_folder, http, NullLogger.Instance).EnsureAsync(models, default);
    }

    private sealed class FakeWeb : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = [];

        public List<string> Asked { get; } = [];

        public byte[] this[string url]
        {
            set => _files[url] = value;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Asked.Add(url);
            return Task.FromResult(_files.TryGetValue(url, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
