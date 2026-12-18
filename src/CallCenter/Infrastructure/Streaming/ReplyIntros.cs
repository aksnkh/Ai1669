using System.Security.Cryptography;
using System.Text;
using CallCenter.Infrastructure.OpenAI;

namespace CallCenter.Infrastructure.Streaming;

public sealed class ReplyIntros(IConfiguration config, ILogger<ReplyIntros> log)
{
    private static readonly string[] Phrases =
    [
        "بله، اجازه بدین بررسی کنم...",
        "یه لحظه لطف می‌کنین...",
        "خب، خدمتتون عرض کنم که...",
        "میگما"
    ];

    private readonly string folder = config["Streaming620:IntroDirectory"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ai1669", "ReplyIntros");
    private readonly SemaphoreSlim update = new(1, 1);
    private string Marker => Path.Combine(folder, "enabled");
    private string FileFor(int index)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Phrases[index]));
        return Path.Combine(folder, $"{index + 1}-{Convert.ToHexString(hash)[..10]}.wav");
    }

    private bool Ready(int index) => new FileInfo(FileFor(index)) is { Exists: true, Length: > 44 and <= 480044 } file
        && file.Length % 2 == 0;

    public object State() => new
    {
        enabled = File.Exists(Marker),
        items = Phrases.Select((text, index) => new { text, index, ready = Ready(index) }).ToArray()
    };

    public string? Preview(int index) =>
        index >= 0 && index < Phrases.Length && Ready(index) ? FileFor(index) : null;

    public async Task SetAsync(bool enabled, OpenAiSpeechClient speech, CancellationToken token)
    {
        await update.WaitAsync(token);
        try
        {
            if (!enabled)
            {
                if (File.Exists(Marker)) File.Delete(Marker);
                return;
            }

            Directory.CreateDirectory(folder);
            for (int i = 0; i < Phrases.Length; i++)
            {
                if (Ready(i)) continue;
                await speech.StreamPcmAsync(Phrases[i], async (pcm, ct) =>
                {
                    using var data = new MemoryStream();
                    await pcm.CopyToAsync(data, ct);
                    if (data.Length is < 2 or > 480000 || data.Length % 2 != 0)
                        throw new InvalidDataException("Invalid reply intro");
                    var path = FileFor(i);
                    var temp = path + ".tmp";
                    try
                    {
                        using (var wav = new BinaryWriter(File.Create(temp)))
                        {
                            int size = (int)data.Length;
                            wav.Write("RIFF"u8);
                            wav.Write(size + 36);
                            wav.Write("WAVEfmt "u8);
                            wav.Write(16);
                            wav.Write((short)1);
                            wav.Write((short)1);
                            wav.Write(24000);
                            wav.Write(48000);
                            wav.Write((short)2);
                            wav.Write((short)16);
                            wav.Write("data"u8);
                            wav.Write(size);
                            wav.Write(data.GetBuffer(), 0, size);
                        }
                        File.Move(temp, path, true);
                    }
                    finally { File.Delete(temp); }
                }, token);
            }
            File.WriteAllText(Marker, "1");
        }
        finally { update.Release(); }
    }

    public (string Text, byte[] Wave)? Pick()
    {
        if (!File.Exists(Marker)) return null;
        try
        {
            var available = Enumerable.Range(0, Phrases.Length).Where(Ready).ToArray();
            if (available.Length == 0) return null;
            int index = available[Random.Shared.Next(available.Length)];
            var bytes = File.ReadAllBytes(FileFor(index));
            if (bytes.Length > 44 && bytes.Length % 2 == 0 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                && bytes.AsSpan(36, 4).SequenceEqual("data"u8))
                return (Phrases[index], bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "Skipping unavailable 620 intro");
        }
        return null;
    }
}
