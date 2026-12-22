namespace CallCenter.Application.Services;

public sealed record TurnTiming(bool Reused = false, long? ConnectMs = null, long? SetupMs = null,
    long? WaitMs = null, long? SpeechMs = null, long? StopAtMs = null, long? FinalMs = null,
    long? PcmMs = null, long? BufferMs = null, int? Gaps = null, long? GapTotalMs = null);

public sealed record VoiceRequest(Guid Id, DateTimeOffset Started, string Source, string Stage,
    string? Transcript = null, string? City = null, string? Status = null, string? Reply = null,
    long? Stt = null, long? Recognition = null, long? Tts = null, long? Total = null, long? FirstAudio = null,
    long? MaxGapMs = null, string? Intro = null, string? Correction = null,
    bool DeviceTurn = false, string? Device = null, string? CallId = null, string? Voice = null, TurnTiming? Timing = null,
    string? ReplyAudioId = null);

public sealed class VoiceHistory(bool enabled)
{
    private readonly List<VoiceRequest> requests = [];

    public void Publish(VoiceRequest request)
    {
        if (!enabled) return;
        lock (requests)
        {
            var index = requests.FindIndex(x => x.Id == request.Id);
            if (index >= 0) requests[index] = request;
            else
            {
                requests.Insert(0, request);
                if (requests.Count > 20) requests.RemoveAt(20);
            }
        }
    }

    public VoiceRequest[] Snapshot()
    {
        lock (requests) return requests.ToArray();
    }
}
