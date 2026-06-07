using System.Runtime.CompilerServices;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>No-op queue used when the matting feature is disabled (no worker to drain a real queue).</summary>
public sealed class NullMatteQueue : IMatteQueue
{
    public void Enqueue(string baseFileName) { }
    public MatteJobState GetState(string baseFileName) => MatteJobState.Unknown;
    public void SetState(string baseFileName, MatteJobState state) { }

    public async IAsyncEnumerable<string> DequeueAllAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        yield break;
    }
}
