using System.Text.Json;

namespace CallCenter.Infrastructure.Streaming;

public sealed record InputProfile(bool Enabled, int GainDb, double Threshold)
{
    public static InputProfile Default => new(false, 0, 0.65);
    public bool Valid() => GainDb is >= -6 and <= 6 && Threshold is >= 0.35 and <= 0.85;
    internal double VadThreshold => Enabled ? Threshold : 0.5;
}

// Local to this telephone host. Only non-sensitive controls are persisted.
public sealed class InputSettings
{
    private readonly string path;
    private readonly object gate = new();
    private volatile InputProfile current = InputProfile.Default;
    public InputProfile Current => current;

    public InputSettings(IConfiguration config, ILogger<InputSettings> logger)
    {
        var folder = config["Streaming620:InputDirectory"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ai1669");
        path = Path.Combine(folder, "input620.json");
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<InputProfile>(File.ReadAllText(path)) is { } saved && saved.Valid())
                current = saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("Cannot read 620 input settings. Using original telephone audio.");
        }
    }

    public void Save(InputProfile profile)
    {
        if (!profile.Valid()) throw new ArgumentOutOfRangeException(nameof(profile));
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(profile));
                File.Move(temp, path, true);
                current = profile;
            }
            finally { File.Delete(temp); }
        }
    }
}
