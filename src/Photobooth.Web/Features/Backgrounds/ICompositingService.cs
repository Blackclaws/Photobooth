namespace Photobooth.Web.Features.Backgrounds;
public interface ICompositingService
{
    Task ApplyAsync(string baseFileName, string backgroundId, CancellationToken ct = default);
    Task RemoveAsync(string baseFileName, CancellationToken ct = default);
}
