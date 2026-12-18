using CallCenter.Application.DTOs;

namespace CallCenter.Application.Services;

// One explicitly requested pilot sample. Only the local development panel can arm it.
public sealed class TestRecording : IDisposable
{
    private readonly object gate = new();
    private Timer? expiry;
    private Guid? requestId;
    private byte[]? sample;

    public void Arm()
    {
        lock (gate)
        {
            Clear();
            Schedule(TimeSpan.FromMinutes(2));
        }
    }

    private void Schedule(TimeSpan delay)
    {
        expiry?.Dispose();
        Timer? current = null;
        current = new Timer(_ =>
        {
            lock (gate)
                if (expiry == current) Clear();
        }, null, delay, Timeout.InfiniteTimeSpan);
        expiry = current;
    }

    public void Clear()
    {
        lock (gate)
        {
            expiry?.Dispose();
            expiry = null;
            requestId = null;
            sample = null;
        }
    }

    public string State
    {
        get
        {
            lock (gate)
                return requestId?.ToString() ?? (expiry is null ? "off" : "armed");
        }
    }

    public byte[]? Read(Guid id)
    {
        lock (gate) return requestId == id ? sample : null;
    }

    public async Task CaptureAsync(Guid id, AudioUpload audio, CancellationToken token)
    {
        var stream = audio.Content;
        Timer? pending;
        lock (gate)
        {
            if (expiry is null || requestId.HasValue || audio.MediaType != "audio/wav" || !stream.CanSeek)
                return;
            pending = expiry;
        }

        var start = stream.Position;
        var length = stream.Length - start;
        if (length is < 44 or > 1048576) return;
        var bytes = new byte[length];
        try { await stream.ReadExactlyAsync(bytes, token); }
        catch (IOException) { return; }
        finally { stream.Position = start; }

        if (!bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !bytes.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            return;

        lock (gate)
        {
            if (expiry != pending) return;
            requestId = id;
            sample = bytes;
            Schedule(TimeSpan.FromMinutes(5));
        }
    }

    public void Dispose() => Clear();
}
