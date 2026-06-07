namespace Photobooth.Web.Features.Backgrounds;
public interface IBackgroundSelectionStore
{
    void Save(string baseFileName, string backgroundId);
    string? Read(string baseFileName);
    void Delete(string baseFileName);
}
