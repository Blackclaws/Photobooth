namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>Single-threaded consumer: computes one matte at a time to protect a 2-core box.</summary>
public sealed class MatteQueueWorker : BackgroundService
{
    private readonly IMatteQueue _queue;
    private readonly IMatteService _matte;
    private readonly ILogger<MatteQueueWorker> _logger;

    public MatteQueueWorker(IMatteQueue queue, IMatteService matte, ILogger<MatteQueueWorker> logger)
    {
        _queue = queue;
        _matte = matte;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var baseFile in _queue.DequeueAllAsync(stoppingToken))
        {
            _queue.SetState(baseFile, MatteJobState.Processing);
            try
            {
                await _matte.EnsureMatteAsync(baseFile, stoppingToken);
                _queue.SetState(baseFile, MatteJobState.Done);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _queue.SetState(baseFile, MatteJobState.Failed);
                _logger.LogError(ex, "Background matte job failed for {File}", baseFile);
            }
        }
    }
}
