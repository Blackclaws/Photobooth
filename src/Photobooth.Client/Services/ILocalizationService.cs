namespace Photobooth.Client.Services;

/// <summary>
/// Service for retrieving localized strings.
/// </summary>
public interface ILocalizationService
{
    /// <summary>
    /// Gets the current language code.
    /// </summary>
    string CurrentLanguage { get; }

    /// <summary>
    /// Initializes the service with the specified language.
    /// </summary>
    Task InitializeAsync(string language);

    /// <summary>
    /// Gets a localized string by key path (e.g., "common.gallery").
    /// </summary>
    string this[string key] { get; }

    /// <summary>
    /// Gets a localized string with format arguments.
    /// </summary>
    string Format(string key, params object[] args);
}
