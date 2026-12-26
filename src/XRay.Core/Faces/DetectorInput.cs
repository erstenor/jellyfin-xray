using XRay.Core.Imaging;

namespace XRay.Core.Faces;

/// <summary>Finds faces in a picture.</summary>
internal interface IFaceDetector : IDisposable
{
    IReadOnlyList<FaceCandidate> Detect(RgbFrame frame);
}

internal static class DetectorInput
{
    /// <summary>Scales a frame, from the given corner on, into a planar input. Whatever lies outside the frame is black.</summary>
    /// <param name="blueFirst">Whether the network wants blue, green, red.</param>
    /// <param name="mean">Subtracted from each value (0 to 255), which is then divided by <paramref name="divisor"/>.</param>
    public static float[] Create(RgbFrame frame, float scale, int width, int height, bool blueFirst, float mean, float divisor, float left = 0, float top = 0)
    {
        var plane = width * height;
        var input = new float[plane * 3];
        for (var y = 0; y < height; y++)
        {
            var sourceY = top + ((y + 0.5f) / scale) - 0.5f;
            for (var x = 0; x < width; x++)
            {
                var sourceX = left + ((x + 0.5f) / scale) - 0.5f;
                for (var channel = 0; channel < 3; channel++)
                {
                    var value = FaceAligner.Sample(frame, sourceX, sourceY, blueFirst ? 2 - channel : channel);
                    input[(channel * plane) + (y * width) + x] = (value - mean) / divisor;
                }
            }
        }

        return input;
    }
}
