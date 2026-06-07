namespace Photobooth.Web.Infrastructure.Matting;
public enum MatteJobState { Unknown, Pending, Processing, Done, Failed }
public interface IMatteQueue
{
    void Enqueue(string baseFileName);
    MatteJobState GetState(string baseFileName);
    IAsyncEnumerable<string> DequeueAllAsync(CancellationToken ct);
    void SetState(string baseFileName, MatteJobState state);
}
