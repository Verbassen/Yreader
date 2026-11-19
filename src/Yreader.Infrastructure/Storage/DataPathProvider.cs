namespace Yreader.Infrastructure.Storage;

public sealed class DataPathProvider
{
    public DataPathProvider(string executableDirectory, string? rootOverride = null)
    {
        var portableMarker = Path.Combine(executableDirectory, "portable.flag");
        IsPortable = rootOverride is not null || File.Exists(portableMarker);
        RootPath = rootOverride ?? (IsPortable
            ? Path.Combine(executableDirectory, "Data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yreader-Match"));
    }

    public bool IsPortable { get; }

    public string RootPath { get; }

    public string DatabasePath => Path.Combine(RootPath, "yreader.db");

    public string SettingsPath => Path.Combine(RootPath, "settings.json");

    public string LogPath => Path.Combine(RootPath, "logs");

    public void EnsureWritable()
    {
        Directory.CreateDirectory(RootPath);
        var probe = Path.Combine(RootPath, $".write-test-{Guid.NewGuid():N}");
        using (File.Create(probe))
        {
        }

        File.Delete(probe);
    }
}
