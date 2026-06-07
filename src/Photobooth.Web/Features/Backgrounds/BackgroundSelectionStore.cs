using System.Text.Json;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Features.Backgrounds;

/// <summary>Records the currently-applied backdrop id per capture as a JSON sidecar.</summary>
public sealed class BackgroundSelectionStore : IBackgroundSelectionStore
{
    private sealed record Selection(string BackgroundId);
    private readonly string _dir;

    public BackgroundSelectionStore(IOptions<PhotoboothOptions> options) =>
        _dir = Path.Combine(options.Value.DataDirectory, "backgrounds");

    private string PathFor(string baseFileName) =>
        Path.Combine(_dir, Path.ChangeExtension(Path.GetFileName(baseFileName), ".json"));

    public void Save(string baseFileName, string backgroundId)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathFor(baseFileName), JsonSerializer.Serialize(new Selection(backgroundId)));
    }

    public string? Read(string baseFileName)
    {
        var p = PathFor(baseFileName);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<Selection>(File.ReadAllText(p))?.BackgroundId; }
        catch { return null; }
    }

    public void Delete(string baseFileName)
    {
        var p = PathFor(baseFileName);
        if (File.Exists(p)) File.Delete(p);
    }
}
