namespace XRay.Core.Faces;

/// <param name="Name">File name in the models folder.</param>
/// <param name="Hash">Its SHA-256, in lower case.</param>
/// <param name="Url">Where to get it, or null if it comes in the set's package.</param>
public sealed record ModelFile(string Name, string Hash, string? Url = null);

/// <summary>
/// A detector and an embedder that work together. Vectors from different sets mean different things, even though they
/// are equally long, so whatever keeps vectors also keeps the <see cref="Id"/> of the set they came from.
/// </summary>
/// <param name="Id">Saved in settings and results, so it must never change.</param>
/// <param name="Name">For the log.</param>
/// <param name="MinQuality">Faces whose raw vector is shorter than this are too unclear to identify anyone.</param>
/// <param name="GroupSimilarity">Groups of faces less alike than this, on average, are not joined.</param>
/// <param name="StrangerSimilarity">
/// How much more alike than with InsightFace two different people look. The cut-offs for names were tuned with
/// InsightFace, so they are raised by this.
/// </param>
/// <param name="PackageUrl">A zip file with the files that have no address of their own.</param>
public sealed record FaceModels(string Id, string Name, ModelFile Detector, ModelFile Embedder, float MinQuality, float GroupSimilarity, float StrangerSimilarity = 0, string? PackageUrl = null)
{
    /// <summary>InsightFace's <c>buffalo_l</c>: SCRFD and ArcFace. For non-commercial use only.</summary>
    public static FaceModels InsightFace { get; } = new(
        "buffalo_l",
        "InsightFace",
        new("det_10g.onnx", "5838f7fe053675b1c7a08b633df49e7af5495cee0493c7dcf6697200b85b5b91"),
        new("w600k_r50.onnx", "4c06341c33c2ca1f86781dab0e829f88ad5b64be9fba56e56bc9ebdefc619e43"),
        10,
        0.35f,
        PackageUrl: "https://github.com/deepinsight/insightface/releases/download/v0.7/buffalo_l.zip");

    /// <summary>
    /// YuNet (MIT) and AuraFace (Apache 2.0), which allow any use. AuraFace's own download also has a detector,
    /// <c>scrfd_10g_bnkps.onnx</c>, but that is InsightFace's and under its licence.
    /// </summary>
    public static FaceModels Free { get; } = new(
        "yunet-auraface",
        "YuNet and AuraFace",
        new(
            "face_detection_yunet_2023mar.onnx",
            "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4",
            "https://huggingface.co/opencv/face_detection_yunet/resolve/3cc26e7f1014a5ee5d74a42acee58bafc9d0a310/face_detection_yunet_2023mar.onnx"),
        new(
            "glintr100.onnx",
            "a7933ea5330113b01c9b60351d8f4c33003f145d8470ac5f0e52ee2effe25c60",
            "https://huggingface.co/fal/AuraFace-v1/resolve/af6d057c9b0ec4071d4c49c80e3539258798b609/glintr100.onnx"),
        10,

        // Not raised like the rest: the same person also looks less alike than with InsightFace, so people fell apart
        // into many groups in a real film.
        0.35f,

        // Measured on 440 photos from Labeled Faces in the Wild: one pair of strangers in 10,000 scores 0.36, not 0.26.
        0.08f);

    public static IReadOnlyList<FaceModels> All { get; } = [InsightFace, Free];

    /// <summary>Whether the set with this ID made something that was saved. Nothing saved means InsightFace, once the only one.</summary>
    public static bool AreSame(string? saved, string? other) => (saved ?? InsightFace.Id) == (other ?? InsightFace.Id);

    /// <summary>Returns null if there is no such set.</summary>
    public static FaceModels? Find(string? id) => All.FirstOrDefault(models => models.Id == id);
}
