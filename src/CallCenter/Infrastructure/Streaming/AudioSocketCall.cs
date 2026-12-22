using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading.Channels;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;
using CallCenter.Infrastructure.OpenAI;

namespace CallCenter.Infrastructure.Streaming;

internal sealed class AudioSocketCall(Stream line, RealtimeInput realtime, CoverageConversation conversation,
    OpenAiSpeechClient speech, VoiceHistory history, ReplyIntros intros)
{
    private readonly object inputLock = new();
    private ChannelWriter<byte[]>? listening;
    private readonly Queue<byte[]> onset = new();
    private int onsetBytes;
    private bool keepOnset;
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private long lastWrite = Stopwatch.GetTimestamp();

    public async Task RunAsync(CancellationToken token)
    {
        using var call = CancellationTokenSource.CreateLinkedTokenSource(token);
        call.CancelAfter(TimeSpan.FromSeconds(5));
        var (type, uuid) = await Frame(call.Token);
        if (type != 1 || uuid.Length != 16) throw new InvalidDataException("Expected AudioSocket UUID");
        call.CancelAfter(TimeSpan.FromMinutes(3));

        var dialogue = Converse(Convert.ToHexString(uuid), uuid[0] == 0x16 && uuid[1] == 0x69 && uuid[2] == 0x06 && uuid[3] == 0x20, call.Token);
        var receive = Receive(call.Token);
        var keepAlive = KeepAlive(call.Token);
        await Task.WhenAny(receive, keepAlive, dialogue);
        call.Cancel();
        try { await Task.WhenAll(receive, keepAlive, dialogue); }
        catch (OperationCanceledException) when (call.IsCancellationRequested) { }
    }

    private async Task<(byte, byte[])> Frame(CancellationToken token)
    {
        byte[] header = new byte[3];
        await line.ReadExactlyAsync(header, token);
        var count = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1));
        if (count > 4096) throw new InvalidDataException("Oversized AudioSocket frame");
        var data = new byte[count];
        await line.ReadExactlyAsync(data, token);
        return (header[0], data);
    }

    private async Task Receive(CancellationToken token)
    {
        while (true)
        {
            var (type, bytes) = await Frame(token);
            if (type == 0) return;
            if (type == 3) continue; // DTMF
            if (type != 0x10 || bytes.Length == 0 || bytes.Length % 2 != 0)
                throw new InvalidDataException("Expected 8 kHz signed linear PCM");
            lock (inputLock)
            {
                if (keepOnset)
                {
                    // Retain the last 400 ms of caller PCM while the device question ends.
                    onset.Enqueue(bytes);
                    onsetBytes += bytes.Length;
                    while (onsetBytes > 6400) onsetBytes -= onset.Dequeue().Length;
                }
                else if (listening != null && !listening.TryWrite(bytes))
                    throw new IOException("Realtime input queue full");
            }
        }
    }

    // Asterisk 22 AudioSocket closes an inactive connection after two seconds.
    private async Task KeepAlive(CancellationToken token)
    {
        byte[] silence = new PhoneAudio().Packet(new byte[960]);
        while (true)
        {
            await Task.Delay(500, token);
            await Write(silence, token, true);
        }
    }

    private async Task Write(byte[] packet, CancellationToken token, bool idleOnly = false)
    {
        await writeLock.WaitAsync(token);
        try
        {
            if (idleOnly && Stopwatch.GetElapsedTime(lastWrite).TotalMilliseconds < 500) return;
            await line.WriteAsync(packet, token);
            lastWrite = Stopwatch.GetTimestamp();
        }
        finally { writeLock.Release(); }
    }

    // Read ahead independently of the phone clock, capped at one second of PCM.
    private static async Task BufferAudio(Stream pcm, ChannelWriter<byte[]> output, CancellationToken token, Action received)
    {
        var converter = new PhoneAudio();
        var block = new byte[960];
        try
        {
            int initial = await pcm.ReadAsync(block, token);
            if (initial == 0) throw new InvalidDataException("Empty PCM");
            received();
            while (true)
            {
                int length = initial + await pcm.ReadAtLeastAsync(block.AsMemory(initial), block.Length - initial, false, token);
                initial = 0;
                if (length == 0) break;
                if (length % 2 != 0) throw new InvalidDataException("Truncated PCM");
                if (length < block.Length) Array.Clear(block, length, block.Length - length);
                await output.WriteAsync(converter.Packet(block), token);
            }
        }
        finally { output.TryComplete(); }
    }

    private async Task Play(Stream pcm, Action first, Action<long> finished, CancellationToken token,
        Task? preceding = null, Action<long, long>? buffered = null, Action<int, long>? gaps = null,
        IncrementalHash? sentAudio = null)
    {
        const int frameMs = 20;
        const int prebufferFrames = 800 / frameMs;
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(token);
        var frames = Channel.CreateBounded<byte[]>(50);
        long received = 0, excess = 0;
        int interruptions = 0;
        var producer = BufferAudio(pcm, frames.Writer, reading.Token, () => received = Stopwatch.GetTimestamp());
        var ready = new Queue<byte[]>();
        var clock = new Stopwatch();
        long due = 0, previous = 0, maxGap = 0;
        try
        {
            // Read the main TTS stream ahead, but never mix it with the local intro.
            while (ready.Count > 0 || await frames.Reader.WaitToReadAsync(token))
            {
                // Start with 800 ms, or the whole reply if shorter. Refill after a true underrun.
                if (ready.Count == 0 && (!clock.IsRunning || clock.ElapsedMilliseconds >= due + frameMs))
                {
                    while (ready.Count < prebufferFrames && await frames.Reader.WaitToReadAsync(token))
                        ready.Enqueue(await frames.Reader.ReadAsync(token));
                }

                if (!clock.IsRunning)
                {
                    buffered?.Invoke(received, (long)Stopwatch.GetElapsedTime(received).TotalMilliseconds);
                    if (preceding != null) await preceding;
                }
                if (!ready.TryDequeue(out var packet))
                    packet = await frames.Reader.ReadAsync(token);
                if (!clock.IsRunning) clock.Start();
                long pause = due - clock.ElapsedMilliseconds;
                if (pause > 0) await Task.Delay((int)pause, token);
                await Write(packet, token);
                sentAudio?.AppendData(packet);
                long now = clock.ElapsedMilliseconds;
                if (due == 0) first();
                else maxGap = Math.Max(maxGap, now - previous);
                if (due != 0 && now - previous > 60)
                {
                    interruptions++;
                    excess += now - previous - frameMs;
                }
                previous = now;
                // Keep the original cadence across timer jitter, but never burst after a stall.
                due = now - due >= frameMs ? now + frameMs : Math.Max(due + frameMs, now + 10);
            }
        }
        finally
        {
            gaps?.Invoke(interruptions, excess);
            reading.Cancel();
            try { await producer; }
            catch (OperationCanceledException) when (reading.IsCancellationRequested) { }
        }
        if (due == 0) throw new InvalidDataException("Empty speech stream");
        finished(maxGap);
        await Task.Delay(60, token);
    }

    private async Task Beep(CancellationToken token)
    {
        byte[] beep = new byte[24000 * 2 / 5];
        for (int i = 0; i < beep.Length / 2; i++)
            BinaryPrimitives.WriteInt16LittleEndian(beep.AsSpan(i * 2), (short)(4000 * Math.Sin(Math.Tau * 800 * i / 24000)));
        using var tone = new MemoryStream(beep);
        await Play(tone, () => { }, _ => { }, token);
    }

    private async Task Converse(string callId, bool welcome, CancellationToken token)
    {
        var speaker = intros.StartCall();
        if (welcome)
        {
            var wav = await intros.WelcomeAsync(speaker, speech, token);
            using var audio = new MemoryStream(wav, 44, wav.Length - 44, writable: false);
            await Play(audio, () => { }, _ => { }, token);
            await Beep(token);
        }
        for (int turn = 1; turn <= 9; turn++)
        {
            var clock = Stopwatch.StartNew();
            bool deviceTurn = conversation.City != null;
            var row = new VoiceRequest(Guid.NewGuid(), DateTimeOffset.UtcNow, "۶۲۰",
                conversation.Confirming ? "در انتظار تأیید دستگاه" : deviceTurn ? "در انتظار نام دستگاه" : "در انتظار گفتار",
                City: conversation.City?.CityName, DeviceTurn: deviceTurn, CallId: callId, Voice: speaker.Voice);
            history.Publish(row);
            using var introLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task intro = Task.CompletedTask;
            try
            {
                var channel = Channel.CreateBounded<byte[]>(500);
                lock (inputLock)
                {
                    keepOnset = false;
                    while (onset.TryDequeue(out var packet))
                        if (!channel.Writer.TryWrite(packet)) throw new IOException("Onset queue full");
                    onsetBytes = 0;
                    listening = channel.Writer;
                }

                string text;
                try
                {
                    if (deviceTurn) await Beep(token);
                    text = await realtime.ListenAsync(row.Id, channel.Reader, partial =>
                    {
                        row = row with { Stage = "رونویسی زنده", Transcript = partial };
                        history.Publish(row);
                    }, clock, timing =>
                    {
                        row = row with { Timing = timing };
                        history.Publish(row);
                    }, token, deviceTurn, conversation.DeviceHints, conversation.Confirming);
                }
                finally { lock (inputLock) listening = null; }

                long start = clock.ElapsedMilliseconds;
                row = row with { Transcript = text, Stage = deviceTurn ? "تشخیص دستگاه" : "تشخیص شهر", Stt = start };
                history.Publish(row);
                long? introStart = null;
                if (turn == 1 && text.Length > 0 && intros.Pick(speaker) is { } clip)
                {
                    row = row with { Intro = clip.Text };
                    var pcm = new MemoryStream(clip.Wave, 44, clip.Wave.Length - 44, writable: false);
                    intro = Play(pcm, () => introStart = clock.ElapsedMilliseconds, _ => { }, introLifetime.Token);
                    history.Publish(row);
                }
                var reply = await conversation.RespondAsync(text, token);
                row = row with { Stage = "تولید صدا", Recognition = clock.ElapsedMilliseconds - start,
                    City = reply.City, Status = reply.Status, Reply = reply.Message, Correction = reply.Correction,
                    Device = reply.Device };
                history.Publish(row);
                start = clock.ElapsedMilliseconds;
                using var output = CancellationTokenSource.CreateLinkedTokenSource(token);
                output.CancelAfter(TimeSpan.FromSeconds(30));
                // Only fingerprint main reply frames successfully written to this call's socket.
                using var sentAudio = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var requested = Stopwatch.GetTimestamp();
                await speech.StreamPcmAsync(reply.Message, (pcm, ct) => Play(pcm, () =>
                {
                    if (conversation.City != null && !reply.Finished)
                        lock (inputLock) keepOnset = true;
                    var now = clock.ElapsedMilliseconds;
                    row = row with { Stage = "پخش زنده", Tts = now - start, FirstAudio = (introStart ?? now) - row.Timing?.StopAtMs };
                    history.Publish(row);
                }, gap => row = row with { MaxGapMs = gap }, ct, intro,
                    (received, buffered) =>
                    {
                        row = row with { Timing = row.Timing! with {
                            PcmMs = (long)Stopwatch.GetElapsedTime(requested, received).TotalMilliseconds,
                            BufferMs = buffered } };
                        history.Publish(row);
                    },
                    (count, duration) => row = row with { Timing = row.Timing! with {
                        Gaps = count, GapTotalMs = duration } }, sentAudio), output.Token, speaker);
                row = row with { ReplyAudioId = Convert.ToHexString(sentAudio.GetHashAndReset().AsSpan(0, 8)) };
                history.Publish(row with { Stage = "تکمیل شد", Total = clock.ElapsedMilliseconds });
                if (reply.Finished) break;
            }
            catch
            {
                introLifetime.Cancel();
                try { await intro; }
                catch (Exception) when (intro.IsCanceled || intro.IsFaulted) { /* Preserve original failure. */ }
                history.Publish(row with { Stage = token.IsCancellationRequested ? "قطع تماس" : "خطا در " + row.Stage,
                    Total = clock.ElapsedMilliseconds });
                throw;
            }
        }
        await Write(new byte[3], token);
    }
}
