using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.Win32.SafeHandles;
using XRay.Core.Faces;

// Recognises faces on the GPU for GpuFaceAnalyzer, which starts this program and talks to it over stdin and stdout.
if (args.Length != 3)
{
    Console.Error.WriteLine("Started by the X-Ray plugin: xray-gpu <detector> <embedder> <provider library | CUDA folder>");
    return 2;
}

// A folder holds ONNX Runtime's CUDA build with NVIDIA's libraries, which the plugin also puts on the loader's path.
// That build replaces the one shipped beside this program, so it must be chosen before ONNX Runtime first loads.
var cuda = Directory.Exists(args[2]) ? args[2] : null;
if (cuda is not null)
{
    NativeLibrary.SetDllImportResolver(typeof(OrtEnv).Assembly, (name, _, _) =>
        name == "onnxruntime" ? NativeLibrary.Load(Path.Combine(cuda, "libonnxruntime.so")) : IntPtr.Zero);
}

// Drivers may print to stdout, which would corrupt the replies. Keep the real one and point theirs at stderr.
var replies = Native.Duplicate(1);
if (replies < 0 || Native.Replace(2, 1) < 0)
{
    Console.Error.WriteLine("Could not set up the output.");
    return 1;
}

try
{
    var models = new ModelPaths(args[0], args[1]);
    using var analyzer = cuda is not null
        ? OnnxFaceAnalyzer.TryCreateOnCuda(models, new StderrLogger())
        : OnnxFaceAnalyzer.TryCreateOnGpu(models, args[2], NullLogger.Instance);
    if (analyzer is null)
    {
        // The CUDA path has already said why: the plugin reports the last line.
        if (cuda is null)
        {
            Console.Error.WriteLine("No usable GPU found.");
        }

        return 1;
    }

    using var output = new FileStream(new SafeFileHandle(replies, ownsHandle: true), FileAccess.Write);
    using var input = Console.OpenStandardInput();
    GpuProtocol.Serve(input, output, analyzer);
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

/// <summary>Sends warnings to stderr, where the plugin reads why the GPU could not be used.</summary>
internal sealed class StderrLogger : Microsoft.Extensions.Logging.ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

    public void Log<TState>(
        Microsoft.Extensions.Logging.LogLevel logLevel,
        Microsoft.Extensions.Logging.EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            Console.Error.WriteLine(exception is null ? formatter(state, exception) : $"{formatter(state, exception)}: {exception.Message}");
        }
    }
}

internal static class Native
{
    [DllImport("libc", EntryPoint = "dup", SetLastError = true)]
    public static extern int Duplicate(int descriptor);

    [DllImport("libc", EntryPoint = "dup2", SetLastError = true)]
    public static extern int Replace(int source, int target);
}
