namespace Photobooth.Web.Configuration;

/// <summary>
/// Configuration options for printing.
/// </summary>
public sealed class PrintOptions
{
    public const string SectionName = "Print";

    /// <summary>
    /// Command to execute for printing an image. Use {0} as placeholder for filename.
    /// </summary>
    public string Command { get; set; } = "lp -o landscape -o fit-to-page {0}";
}
