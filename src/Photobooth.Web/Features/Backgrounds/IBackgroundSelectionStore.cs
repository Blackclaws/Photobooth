using Photobooth.Shared;

namespace Photobooth.Web.Features.Backgrounds;

public interface IBackgroundSelectionStore
{
    void Save(string baseFileName, string backgroundId, HarmonizationSettings? harmonization = null);
    string? Read(string baseFileName);
    HarmonizationSettings? ReadSettings(string baseFileName);
    void Delete(string baseFileName);
}
