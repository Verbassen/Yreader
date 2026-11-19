using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Yreader.Core.Abstractions;
using Yreader.Core.Models;

namespace Yreader.Infrastructure.Storage;

public sealed class AtomicJsonSettingsStore(DataPathProvider paths) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(paths.SettingsPath))
        {
            return new AppSettings();
        }

        try
        {
            await using var stream = new FileStream(paths.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var json = await JsonNode.ParseAsync(stream,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true }, cancellationToken: cancellationToken);
            // Retired mode names would otherwise make JsonStringEnumConverter reject the entire settings file.
            if (json?["Hotkeys"] is JsonArray hotkeys)
            {
                for (var index = hotkeys.Count - 1; index >= 0; index--)
                {
                    if (hotkeys[index]?["Action"] is not JsonValue action) continue;
                    var supported = action.TryGetValue<string>(out var name)
                        ? Enum.TryParse<HotkeyAction>(name, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                        : action.TryGetValue<int>(out var number) && Enum.IsDefined((HotkeyAction)number);
                    if (!supported) hotkeys.RemoveAt(index);
                }
            }
            return json?.Deserialize<AppSettings>(Options) ?? new AppSettings();
        }
        catch (JsonException)
        {
            var backup = $"{paths.SettingsPath}.invalid-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Copy(paths.SettingsPath, backup, overwrite: false);
            return new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.RootPath);
        var temporary = $"{paths.SettingsPath}.{Guid.NewGuid():N}.tmp";
        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024, FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, settings, Options, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        if (File.Exists(paths.SettingsPath))
        {
            File.Replace(temporary, paths.SettingsPath, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporary, paths.SettingsPath);
        }
    }
}
