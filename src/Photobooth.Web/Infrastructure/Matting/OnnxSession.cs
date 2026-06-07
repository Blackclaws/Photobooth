using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>Real ONNX Runtime session. Thread-safe for Run(); construct once (singleton).</summary>
public sealed class OnnxSession : IOnnxSession, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _outputName;

    public OnnxSession(string modelPath)
    {
        var so = new Microsoft.ML.OnnxRuntime.SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _session = new InferenceSession(modelPath, so);
        _inputName = _session.InputMetadata.Keys.First();
        _outputName = _session.OutputMetadata.Keys.First();
    }

    public float[] Run(ReadOnlySpan<float> chwInput, int size)
    {
        var input = new DenseTensor<float>(chwInput.ToArray(), new[] { 1, 3, size, size });
        using var results = _session.Run(
            new[] { NamedOnnxValue.CreateFromTensor(_inputName, input) },
            new[] { _outputName });
        var outTensor = results.First().AsTensor<float>();
        // Output may be (1,1,S,S) or (1,S,S); flatten the last S*S values.
        var flat = outTensor.ToArray();
        if (flat.Length == size * size) return flat;
        var tail = new float[size * size];
        Array.Copy(flat, flat.Length - size * size, tail, 0, size * size);
        return tail;
    }

    public void Dispose() => _session.Dispose();
}
