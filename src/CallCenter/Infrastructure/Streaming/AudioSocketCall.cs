using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading.Channels;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;
using CallCenter.Domain.Enums;
using CallCenter.Infrastructure.OpenAI;

namespace CallCenter.Infrastructure.Streaming;

internal sealed class AudioSocketCall(Stream line, RealtimeInput realtime, CheckVoiceCoverage coverage,
    OpenAiSpeechClient speech, VoiceHistory history)
{
    private volatile ChannelWriter<byte[]>? listening;
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private long lastWrite = Stopwatch.GetTimestamp();

    public async Task RunAsync(CancellationToken token)
    {
        using var call = CancellationTokenSource.CreateLinkedTokenSource(token);
        call.CancelAfter(TimeSpan.FromSeconds(5));
        var (type, uuid) = await Frame(call.Token);
        if (type != 1 || uuid.Length != 16) throw new InvalidDataException("Expected AudioSocket UUID");
        call.CancelAfter(TimeSpan.FromMinutes(3));

        var conversation = Converse(call.Token);
        var receive = Receive(call.Token);
        var keepAlive = KeepAlive(call.Token);
        await Task.WhenAny(receive, keepAlive, conversation);
        call.Cancel();
        try { await Task.WhenAll(receive, keepAlive, conversation); }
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
            var target = listening;
            if (target != null && !target.TryWrite(bytes))
                throw new IOException("Realtime input queue full");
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

    private async Task Play(Stream pcm, Action first, CancellationToken token)
    {
        var converter = new PhoneAudio();
        var block = new byte[960];
        var clock = new Stopwatch();
        long due = 0;
        while (true)
        {
            int length = await pcm.ReadAtLeastAsync(block, block.Length, false, token);
            if (length == 0) break;
            if (length % 2 != 0) throw new InvalidDataException("Truncated PCM");
            if (length < block.Length) Array.Clear(block, length, block.Length - length);
            if (!clock.IsRunning) clock.Start();
            var pause = due - clock.ElapsedMilliseconds;
            if (pause > 0) await Task.Delay((int)pause, token);
            await Write(converter.Packet(block), token);
            if (due == 0) first();
            due = Math.Max(due + 20, clock.ElapsedMilliseconds + 10);
        }
        if (due == 0) throw new InvalidDataException("Empty speech stream");
        await Task.Delay(60, token);
    }

    private async Task Converse(CancellationToken token)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            var clock = Stopwatch.StartNew();
            var row = new VoiceRequest(Guid.NewGuid(), DateTimeOffset.UtcNow, "۶۲۰", "در انتظار گفتار");
            history.Publish(row);
            try
            {
                var channel = Channel.CreateBounded<byte[]>(500);
                listening = channel.Writer;
                long? stoppedAt = null;
                string text;
                try
                {
                    text = await realtime.ListenAsync(channel.Reader, partial =>
                    {
                        row = row with { Stage = "رونویسی زنده", Transcript = partial };
                        history.Publish(row);
                    }, () => stoppedAt = clock.ElapsedMilliseconds, token);
                }
                finally { listening = null; }

                long start = clock.ElapsedMilliseconds;
                row = row with { Transcript = text, Stage = "تشخیص شهر", Stt = start };
                history.Publish(row);
                var (status, message, city) = text.Length == 0
                    ? (CoverageStatus.NoSpeech, "صداتون رو واضح نشنیدم. می‌شه دوباره بگید؟", null)
                    : await coverage.GetReplyAsync(text, token);
                bool resolved = status is CoverageStatus.Active or CoverageStatus.Inactive;
                if (!resolved && attempt == 3)
                    message = "متأسفم، نتونستم شهر رو تشخیص بدم. لطفاً دوباره تماس بگیرید. خداحافظ.";
                row = row with { Stage = "تولید صدا", Recognition = clock.ElapsedMilliseconds - start,
                    City = city, Status = status.ToString(), Reply = message };
                history.Publish(row);
                start = clock.ElapsedMilliseconds;
                using var output = CancellationTokenSource.CreateLinkedTokenSource(token);
                output.CancelAfter(TimeSpan.FromSeconds(30));
                await speech.StreamPcmAsync(message, (pcm, ct) => Play(pcm, () =>
                {
                    var now = clock.ElapsedMilliseconds;
                    row = row with { Stage = "پخش زنده", Tts = now - start, FirstAudio = now - stoppedAt };
                    history.Publish(row);
                }, ct), output.Token);
                history.Publish(row with { Stage = "تکمیل شد", Total = clock.ElapsedMilliseconds });
                if (resolved) break;
            }
            catch
            {
                history.Publish(row with { Stage = token.IsCancellationRequested ? "قطع تماس" : "خطا در " + row.Stage,
                    Total = clock.ElapsedMilliseconds });
                throw;
            }
        }
        await Write(new byte[3], token);
    }
}
