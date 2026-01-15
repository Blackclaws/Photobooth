using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Photobooth.Client.Services;

/// <summary>
/// JSON-based localization service with fallback support.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly HttpClient _http;
    private readonly ILogger<LocalizationService> _logger;

    private Dictionary<string, string> _translations = new();
    private Dictionary<string, string> _fallbackTranslations = new();

    private const string FallbackLanguage = "en";

    public string CurrentLanguage { get; private set; } = "de";

    public LocalizationService(HttpClient http, ILogger<LocalizationService> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task InitializeAsync(string language)
    {
        CurrentLanguage = language;

        // Load fallback first
        if (language != FallbackLanguage)
        {
            _fallbackTranslations = await LoadTranslationsAsync(FallbackLanguage);
        }

        // Load primary language
        _translations = await LoadTranslationsAsync(language);

        // If primary load failed, use fallback as primary
        if (_translations.Count == 0 && _fallbackTranslations.Count > 0)
        {
            _logger.LogWarning("Primary language {Language} failed to load, using fallback", language);
            _translations = _fallbackTranslations;
            _fallbackTranslations = new();
        }

        _logger.LogInformation("Localization initialized: {Language} ({Count} strings)",
            CurrentLanguage, _translations.Count);
    }

    private async Task<Dictionary<string, string>> LoadTranslationsAsync(string language)
    {
        try
        {
            var json = await _http.GetFromJsonAsync<JsonElement>($"locales/{language}.json");
            return FlattenJson(json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load translations for {Language}", language);
            return new();
        }
    }

    private static Dictionary<string, string> FlattenJson(JsonElement element, string prefix = "")
    {
        var result = new Dictionary<string, string>();

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";

                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var nested in FlattenJson(property.Value, key))
                    {
                        result[nested.Key] = nested.Value;
                    }
                }
                else if (property.Value.ValueKind == JsonValueKind.String)
                {
                    result[key] = property.Value.GetString() ?? key;
                }
            }
        }

        return result;
    }

    public string this[string key]
    {
        get
        {
            if (_translations.TryGetValue(key, out var value))
            {
                return value;
            }

            if (_fallbackTranslations.TryGetValue(key, out var fallback))
            {
                return fallback;
            }

            _logger.LogWarning("Missing translation for key: {Key}", key);
            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        var template = this[key];
        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            _logger.LogWarning("Format error for key {Key} with {ArgCount} args", key, args.Length);
            return template;
        }
    }
}
