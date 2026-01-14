using System.Text.Json;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.Storage;

/// <summary>
/// File-based repository that stores image filenames in a JSON file.
/// </summary>
public sealed class JsonFileImageRepository : IImageRepository
{
    private readonly string _dataFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger<JsonFileImageRepository> _logger;

    public JsonFileImageRepository(
        IOptions<PhotoboothOptions> options,
        ILogger<JsonFileImageRepository> logger)
    {
        _dataFilePath = Path.Combine(options.Value.DataDirectory, "data.json");
        _logger = logger;

        // Ensure directory exists
        var directory = Path.GetDirectoryName(_dataFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public async Task<IReadOnlyList<string>> GetAllFileNamesAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            return await ReadListAsync(ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddAsync(string fileName, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var list = await ReadListAsync(ct);
            if (!list.Contains(fileName))
            {
                list.Add(fileName);
                await WriteListAsync(list, ct);
                _logger.LogInformation("Added image to repository: {FileName}", fileName);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(string fileName, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var list = await ReadListAsync(ct);
            if (list.Remove(fileName))
            {
                await WriteListAsync(list, ct);
                _logger.LogInformation("Removed image from repository: {FileName}", fileName);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await WriteListAsync([], ct);
            _logger.LogInformation("Cleared image repository");
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<List<string>> ReadListAsync(CancellationToken ct)
    {
        if (!File.Exists(_dataFilePath))
        {
            return [];
        }

        try
        {
            var json = await File.ReadAllTextAsync(_dataFilePath, ct);
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read data file, returning empty list");
            return [];
        }
    }

    private async Task WriteListAsync(List<string> list, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(list, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        await File.WriteAllTextAsync(_dataFilePath, json, ct);
    }
}
