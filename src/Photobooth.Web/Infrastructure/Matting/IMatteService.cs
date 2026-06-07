namespace Photobooth.Web.Infrastructure.Matting;
public enum MatteStatus { None, Processing, Ready, Failed }
public interface IMatteService
{
    /// <summary>Compute (if absent) and cache the alpha matte PNG for a base capture file. Returns the matte path.</summary>
    Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default);
    MatteStatus GetStatus(string baseFileName);
}
