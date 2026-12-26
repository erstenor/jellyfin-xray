using Microsoft.ML.OnnxRuntime;
using XRay.Core.Imaging;

namespace XRay.Core.Faces;

/// <summary>YuNet face detection, decoded as OpenCV's <c>FaceDetectorYN</c> does.</summary>
public sealed class YuNetDetector : IFaceDetector
{
    // The published file accepts no other size.
    private const int InputSize = 640;

    // How much closer the second look must be to be worth the time.
    private const float MinCloser = 1.25f;

    // Of neighbouring views, in input pixels.
    private const int Overlap = 128;
    private const int BoxValues = 4;
    private const int LandmarkValues = 10;
    private static readonly int[] _strides = [8, 16, 32];
    private static readonly string[] _outputs = [.. _strides.SelectMany(s => new[] { $"cls_{s}", $"obj_{s}", $"bbox_{s}", $"kps_{s}" })];

    private readonly InferenceSession _session;
    private readonly string _inputName;

    public YuNetDetector(string modelPath, SessionOptions options)
    {
        _session = new InferenceSession(modelPath, options);
        _inputName = _session.InputNames[0];
    }

    public float ScoreThreshold { get; init; } = 0.7f;

    public float OverlapThreshold { get; init; } = 0.3f;

    public IReadOnlyList<FaceCandidate> Detect(RgbFrame frame)
    {
        var candidates = new List<FaceCandidate>();
        foreach (var view in Views(frame.Width, frame.Height))
        {
            candidates.AddRange(Look(frame, view).Where(face => IsWhole(face.Box, view, frame.Width, frame.Height)));
        }

        return ScrfdDetector.Suppress(candidates, OverlapThreshold);
    }

    public void Dispose() => _session.Dispose();

    /// <summary>
    /// The whole picture, then closer squares side by side when it had to be shrunk a lot. YuNet misses many small faces
    /// that SCRFD finds at the same size.
    /// </summary>
    internal static IReadOnlyList<View> Views(int width, int height)
    {
        var (longest, shortest) = (Math.Max(width, height), Math.Min(width, height));
        var views = new List<View> { new(0, 0, (float)InputSize / longest) };
        var scale = Math.Min(1, (float)InputSize / shortest);
        if (scale < views[0].Scale * MinCloser)
        {
            return views;
        }

        // Neighbours overlap, so that a face on the edge of one is whole in the next. Larger faces are in the first view.
        var length = longest * scale;
        var count = (int)MathF.Ceiling((length - Overlap) / (InputSize - Overlap));
        for (var i = 0; i < count; i++)
        {
            var start = (length - InputSize) * i / (count - 1) / scale;
            views.Add(width >= height ? new(start, 0, scale) : new(0, start, scale));
        }

        return views;
    }

    /// <summary>Whether a face does not run into an edge where the view cuts through the picture.</summary>
    internal static bool IsWhole(FaceBox box, View view, int width, int height)
    {
        const float Margin = 2;
        var side = InputSize / view.Scale;
        return (view.Left <= 0 || box.Left > view.Left + Margin)
            && (view.Top <= 0 || box.Top > view.Top + Margin)
            && (view.Left + side >= width - 1 || box.Right < view.Left + side - Margin)
            && (view.Top + side >= height - 1 || box.Bottom < view.Top + side - Margin);
    }

    internal static void Decode(
        ReadOnlySpan<float> classes,
        ReadOnlySpan<float> objects,
        ReadOnlySpan<float> boxes,
        ReadOnlySpan<float> landmarks,
        int stride,
        int columns,
        View view,
        float minScore,
        List<FaceCandidate> results)
    {
        for (var i = 0; i < classes.Length; i++)
        {
            var score = MathF.Sqrt(Math.Clamp(classes[i], 0, 1) * Math.Clamp(objects[i], 0, 1));
            if (score < minScore)
            {
                continue;
            }

            // Predictions are offsets from the cell, in strides. Sizes are logarithms.
            var (column, row) = (i % columns, i / columns);
            var unit = stride / view.Scale;
            var box = boxes.Slice(i * BoxValues, BoxValues);
            var (centreX, centreY) = (view.Left + ((column + box[0]) * unit), view.Top + ((row + box[1]) * unit));
            var (halfWidth, halfHeight) = (MathF.Exp(box[2]) * unit / 2, MathF.Exp(box[3]) * unit / 2);
            var points = new float[LandmarkValues];
            for (var p = 0; p < LandmarkValues; p += 2)
            {
                points[p] = view.Left + ((column + landmarks[(i * LandmarkValues) + p]) * unit);
                points[p + 1] = view.Top + ((row + landmarks[(i * LandmarkValues) + p + 1]) * unit);
            }

            results.Add(new FaceCandidate(
                new FaceBox(centreX - halfWidth, centreY - halfHeight, centreX + halfWidth, centreY + halfHeight),
                score,
                points));
        }
    }

    private List<FaceCandidate> Look(RgbFrame frame, View view)
    {
        var input = DetectorInput.Create(
            frame, view.Scale, InputSize, InputSize, blueFirst: true, mean: 0, divisor: 1, left: view.Left, top: view.Top);
        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1, 3, InputSize, InputSize]);
        using var runOptions = new RunOptions();
        using var outputs = _session.Run(runOptions, [_inputName], [tensor], _outputs);
        var faces = new List<FaceCandidate>();
        for (var level = 0; level < _strides.Length; level++)
        {
            var first = level * (_outputs.Length / _strides.Length);
            Decode(
                outputs[first].GetTensorDataAsSpan<float>(),
                outputs[first + 1].GetTensorDataAsSpan<float>(),
                outputs[first + 2].GetTensorDataAsSpan<float>(),
                outputs[first + 3].GetTensorDataAsSpan<float>(),
                _strides[level],
                InputSize / _strides[level],
                view,
                ScoreThreshold,
                faces);
        }

        return faces;
    }

    /// <summary>A square part of the picture: where it starts, in picture pixels, and how much it is scaled.</summary>
    internal readonly record struct View(float Left, float Top, float Scale);
}
