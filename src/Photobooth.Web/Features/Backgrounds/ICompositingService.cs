using Photobooth.Shared;

namespace Photobooth.Web.Features.Backgrounds;

public interface ICompositingService
{
    Task ApplyAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, CancellationToken ct = default);
    Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default);
    Task RemoveAsync(string baseFileName, CancellationToken ct = default);
}
