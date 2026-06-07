using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Photobooth.Web.Infrastructure.Matting;

public sealed class MatteQueue : IMatteQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, MatteJobState> _state = new();

    public void Enqueue(string baseFileName)
    {
        _state[baseFileName] = MatteJobState.Pending;
        _channel.Writer.TryWrite(baseFileName);
    }

    public MatteJobState GetState(string baseFileName) =>
        _state.TryGetValue(baseFileName, out var s) ? s : MatteJobState.Unknown;

    public void SetState(string baseFileName, MatteJobState state) => _state[baseFileName] = state;

    public IAsyncEnumerable<string> DequeueAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}
