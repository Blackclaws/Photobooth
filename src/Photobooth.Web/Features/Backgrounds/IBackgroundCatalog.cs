using Photobooth.Shared;
namespace Photobooth.Web.Features.Backgrounds;
public interface IBackgroundCatalog
{
    IReadOnlyList<BackgroundInfo> List();
    string? ResolveFullPath(string id);   // null if not found / invalid
}
