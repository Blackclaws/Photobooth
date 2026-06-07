using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class MatteQueueTests
{
    [Fact]
    public async Task Enqueue_Sets_Pending_And_Is_Dequeued()
    {
        var q = new MatteQueue();
        q.Enqueue("a.jpg");
        Assert.Equal(MatteJobState.Pending, q.GetState("a.jpg"));

        using var cts = new CancellationTokenSource();
        var received = new List<string>();
        var consume = Task.Run(async () =>
        {
            await foreach (var item in q.DequeueAllAsync(cts.Token))
            {
                received.Add(item);
                cts.Cancel();
            }
        });
        try { await consume; } catch (OperationCanceledException) { }
        Assert.Contains("a.jpg", received);
    }

    [Fact]
    public void GetState_Unknown_For_New_File() =>
        Assert.Equal(MatteJobState.Unknown, new MatteQueue().GetState("nope.jpg"));
}
