namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Sibling-file convention for composited variants. The active composite for a
/// capture is "{base}__bg.jpg" in the same images directory; its existence means
/// "a background is applied". The original "{base}.jpg" is never modified.
/// </summary>
public static class ImageVariants
{
    public const string CompositeSuffix = "__bg";

    public static string CompositeFileName(string baseFileName)
    {
        var name = Path.GetFileNameWithoutExtension(baseFileName);
        return $"{name}{CompositeSuffix}.jpg";
    }

    public static bool IsComposite(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName).EndsWith(CompositeSuffix, StringComparison.Ordinal);

    /// <summary>The filename print/share/gallery should use: composite if it exists, else the original.</summary>
    public static string EffectiveFileName(string baseFileName, string imagesDirectory)
    {
        var composite = CompositeFileName(baseFileName);
        return File.Exists(Path.Combine(imagesDirectory, composite)) ? composite : baseFileName;
    }
}
