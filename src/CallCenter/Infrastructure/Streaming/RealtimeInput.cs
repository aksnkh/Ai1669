using System.Diagnostics;
using CallCenter.Application.Services;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using CallCenter.Configuration;

namespace CallCenter.Infrastructure.Streaming;

internal sealed class RealtimeInput(OpenAiOptions options, Uri endpoint, InputProfile profile, InputSample sample) : IDisposable
{
    private ClientWebSocket? socket;
    public void Dispose() => socket?.Dispose();

    public async Task<string> ListenAsync(Guid turn, ChannelReader<byte[]> input, Action<string> partial,
        Stopwatch clock, Action<TurnTiming> report, CancellationToken token, bool deviceTurn, string deviceHints, bool confirming)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        var timing = new TurnTiming();
        var begin = clock.ElapsedMilliseconds;
        var update = new
        {
            type = "session.update",
            session = new
            {
                type = "transcription",
                audio = new
                {
                    input = new
                    {
                        format = new { type = "audio/pcm", rate = 24000 },
                        transcription = new
                        {
                            model = options.TranscriptionModel, language = "fa",
                            prompt = confirming
                                ? "پاسخ تلفنی فارسی به پرسش تأیید نام دستگاه است. ممکن است بله، خیر، آره، نه یا نام دستگاه دیگری باشد. عین گفتار را بنویس."
                                : deviceTurn
                                ? "پاسخ تلفنی فارسی به پرسش «دستگاه شما چیه؟» ممکن است تنها یک کلمه یا نام چندبخشی یک وسیله باشد. فقط گفتار واقعی را بنویس. نام را حدس نزن. واژگان مرتبط: " + deviceHints
                                : "پاسخ تلفنی فارسی به پرسش «از کدوم شهر تماس می‌گیرین؟» ممکن است فقط نام یک شهر ایران باشد. فقط آنچه را شنیده می‌شود بنویس و نام شهر را حدس نزن."
                        },
                        noise_reduction = new { type = "near_field" },
                        turn_detection = new { type = "server_vad", threshold = profile.VadThreshold,
                            prefix_padding_ms = deviceTurn ? 1000 : 800, silence_duration_ms = deviceTurn ? 1100 : 700 }
                    }
                }
            }
        };

        async Task Configure(ClientWebSocket connection, bool reuse)
        {
            // The update acknowledgement is a barrier for pending events from the previous turn.
            if (reuse) await Send(connection, new { type = "input_audio_buffer.clear" }, limit.Token);
            await Send(connection, update, limit.Token);
            while ((await Next(connection, limit.Token)).GetProperty("type").GetString() != "session.updated")
                limit.Token.ThrowIfCancellationRequested();
        }

        limit.CancelAfter(TimeSpan.FromSeconds(10));
        if (socket?.State == WebSocketState.Open)
        {
            try
            {
                await Configure(socket, true);
                timing = timing with { Reused = true };
            }
            catch (Exception ex) when (!limit.IsCancellationRequested && ex is WebSocketException or IOException or InvalidDataException)
            {
                // Safe to reconnect here: no audio from this turn has been consumed.
                socket.Dispose();
                socket = null;
            }
        }
        if (!timing.Reused)
        {
            socket?.Dispose();
            socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + options.ApiKey.Trim());
            var connecting = clock.ElapsedMilliseconds;
            await socket.ConnectAsync(endpoint, limit.Token);
            timing = timing with { ConnectMs = clock.ElapsedMilliseconds - connecting };
            report(timing);
            await Configure(socket, false);
        }
        var ws = socket!;
        var ready = clock.ElapsedMilliseconds;
        timing = timing with { SetupMs = ready - begin - (timing.ConnectMs ?? 0) };
        report(timing);
        limit.CancelAfter(TimeSpan.FromSeconds(deviceTurn ? 10 : 7));
        Guid? recording = sample.Begin(turn, deviceTurn) ? turn : null;
        using var upload = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var sending = Upload(ws, input, limit, upload.Token, recording);
        long onset = 0;
        var started = false;
        string? item = null;
        var text = "";
        try
        {
            while (true)
            {
                var evt = await Next(ws, limit.Token);
                var id = evt.TryGetProperty("item_id", out var key) ? key.GetString() : null;
                if (item != null && id != null && id != item) continue;
                switch (evt.GetProperty("type").GetString())
                {
                    case "input_audio_buffer.speech_started":
                        started = true;
                        onset = clock.ElapsedMilliseconds;
                        timing = timing with { WaitMs = onset - ready };
                        report(timing);
                        item = id;
                        limit.CancelAfter(TimeSpan.FromSeconds(20));
                        partial("");
                        break;
                    case "input_audio_buffer.speech_stopped":
                        var stop = clock.ElapsedMilliseconds;
                        timing = timing with { StopAtMs = stop, SpeechMs = started ? stop - onset : null };
                        report(timing);
                        limit.CancelAfter(TimeSpan.FromSeconds(10));
                        break;
                    case "conversation.item.input_audio_transcription.delta":
                        text += evt.GetProperty("delta").GetString();
                        partial(text);
                        break;
                    case "conversation.item.input_audio_transcription.completed":
                        report(timing with { FinalMs = clock.ElapsedMilliseconds - timing.StopAtMs });
                        return evt.GetProperty("transcript").GetString()?.Trim() ?? "";
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !started && !sending.IsFaulted)
        {
            report(timing with { WaitMs = clock.ElapsedMilliseconds - ready });
            return "";
        }
        finally
        {
            // Cancel the channel read, never interrupt a WebSocket send on normal completion.
            upload.Cancel();
            try { await sending; }
            catch (OperationCanceledException) when (upload.IsCancellationRequested) { }
            finally { if (recording.HasValue) sample.Finish(turn); }
        }
    }

    private async Task Upload(ClientWebSocket ws, ChannelReader<byte[]> input, CancellationTokenSource limit, CancellationToken reading, Guid? recording)
    {
        var converter = new PhoneAudio();
        var filter = new TelephoneFilter(profile);
        try
        {
            await foreach (var packet in input.ReadAllAsync(reading))
            {
                reading.ThrowIfCancellationRequested();
                var pcm = converter.Upsample(filter.Process(packet));
                var audio = Convert.ToBase64String(pcm);
                await Send(ws, new { type = "input_audio_buffer.append", audio }, limit.Token);
                if (recording is Guid id) sample.Append(id, packet, pcm);
            }
        }
        catch (OperationCanceledException) when (reading.IsCancellationRequested) { }
        catch
        {
            limit.Cancel();
            throw;
        }
    }

    private static ValueTask Send(ClientWebSocket ws, object value, CancellationToken token) =>
        ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value).AsMemory(), WebSocketMessageType.Text, true, token);

    private static async Task<JsonElement> Next(ClientWebSocket ws, CancellationToken token)
    {
        var buffer = new byte[65536];
        int offset = 0;
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer.AsMemory(offset), token);
            if (result.MessageType != WebSocketMessageType.Text) throw new IOException("Realtime disconnected");
            offset += result.Count;
            if (result.EndOfMessage) break;
            if (offset >= buffer.Length) throw new InvalidDataException("Realtime event too large");
        }
        var evt = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, offset));
        if (evt.GetProperty("type").GetString() is "error" or "conversation.item.input_audio_transcription.failed")
        {
            var code = evt.GetProperty("error").GetProperty("code").GetString();
            throw new InvalidDataException("Realtime error: " + code);
        }
        return evt;
    }
}
