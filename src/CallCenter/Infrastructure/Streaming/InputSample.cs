namespace CallCenter.Infrastructure.Streaming;

// One explicitly armed turn, associated with its dashboard history id.
// An old upload cannot write into a newly armed recording.
public sealed class InputSample : IDisposable
{
    private readonly object gate = new();
    private Timer? expiry;
    private string state = "off";
    private Guid? id;
    private MemoryStream? raw, sent;
    public string State { get { lock (gate) return state; } }

    public void Arm(bool device)
    {
        lock (gate)
        {
            Clear();
            state = device ? "device" : "city";
            Schedule(TimeSpan.FromMinutes(2));
        }
    }

    public bool Begin(Guid turn, bool device)
    {
        lock (gate)
        {
            if (state != (device ? "device" : "city")) return false;
            id = turn;
            state = "recording";
            raw = new();
            sent = new();
            Schedule(TimeSpan.FromSeconds(60));
            return true;
        }
    }

    public void Append(Guid turn, byte[] input, byte[] uploaded)
    {
        lock (gate)
        {
            if (turn != id || state != "recording" || raw!.Length + input.Length > 40 * 16000) return;
            raw.Write(input);
            sent!.Write(uploaded);
        }
    }

    public void Finish(Guid turn)
    {
        lock (gate)
        {
            if (turn != id) return;
            if (raw!.Length == 0) { Clear(); return; }
            state = turn.ToString();
            Schedule(TimeSpan.FromMinutes(5));
        }
    }

    public byte[]? Read(Guid turn, bool processed)
    {
        lock (gate)
        {
            if (turn != id || state == "recording") return null;
            var pcm = processed ? sent! : raw!;
            int size = (int)pcm.Length;
            int rate = processed ? 24000 : 8000;
            using var output = new MemoryStream(size + 44);
            using var writer = new BinaryWriter(output);
            writer.Write("RIFF"u8);
            writer.Write(size + 36);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(size);
            writer.Write(pcm.GetBuffer(), 0, size);
            return output.ToArray();
        }
    }

    private void Schedule(TimeSpan duration)
    {
        expiry?.Dispose();
        Timer? timer = null;
        timer = new Timer(_ =>
        {
            lock (gate)
                if (expiry == timer) Clear();
        }, null, duration, Timeout.InfiniteTimeSpan);
        expiry = timer;
    }

    public void Clear()
    {
        lock (gate)
        {
            expiry?.Dispose();
            expiry = null;
            id = null;
            raw?.Dispose();
            sent?.Dispose();
            raw = sent = null;
            state = "off";
        }
    }

    public void Dispose() => Clear();
}
