using Microsoft.ML.OnnxRuntime;
using XRay.Core.Imaging;

namespace XRay.Core.Faces;

/// <summary>YuNet face detection, decoded as OpenCV's <c>FaceDetectorYN</c> does.</summary>
public sealed class YuNetDetector : IFaceDetector
{
    // The published file accepts no other size.
    private const int InputSize = 640;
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
        var scale = (float)InputSize / Math.Max(frame.Width, frame.Height);
        var input = DetectorInput.Create(frame, scale, InputSize, InputSize, blueFirst: true, mean: 0, divisor: 1);
        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1, 3, InputSize, InputSize]);
        using var runOptions = new RunOptions();
        using var outputs = _session.Run(runOptions, [_inputName], [tensor], _outputs);

        var candidates = new List<FaceCandidate>();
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
                scale,
                ScoreThreshold,
                candidates);
        }

        return ScrfdDetector.Suppress(candidates, OverlapThreshold);
    }

    public void Dispose() => _session.Dispose();

    internal static void Decode(
        ReadOnlySpan<float> classes,
        ReadOnlySpan<float> objects,
        ReadOnlySpan<float> boxes,
        ReadOnlySpan<float> landmarks,
        int stride,
        int columns,
        float scale,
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
            var unit = stride / scale;
            var box = boxes.Slice(i * BoxValues, BoxValues);
            var (centreX, centreY) = ((column + box[0]) * unit, (row + box[1]) * unit);
            var (halfWidth, halfHeight) = (MathF.Exp(box[2]) * unit / 2, MathF.Exp(box[3]) * unit / 2);
            var points = new float[LandmarkValues];
            for (var p = 0; p < LandmarkValues; p += 2)
            {
                points[p] = (column + landmarks[(i * LandmarkValues) + p]) * unit;
                points[p + 1] = (row + landmarks[(i * LandmarkValues) + p + 1]) * unit;
            }

            results.Add(new FaceCandidate(
                new FaceBox(centreX - halfWidth, centreY - halfHeight, centreX + halfWidth, centreY + halfHeight),
                score,
                points));
        }
    }
}
