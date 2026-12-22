using System.Net;
using System.Net.Sockets;
using CallCenter.Application.Services;
using CallCenter.Application.UseCases;
using CallCenter.Configuration;
using CallCenter.Infrastructure.OpenAI;
using Microsoft.Extensions.Options;

namespace CallCenter.Infrastructure.Streaming;

public sealed class AudioSocketServer(IServiceScopeFactory scopes, IConfiguration config,
    IOptions<OpenAiOptions> settings, ILogger<AudioSocketServer> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            var options = config.GetSection("Streaming620");
            var bind = IPAddress.Parse(options["Bind"] ?? "192.168.77.10");
            var peer = IPAddress.Parse(options["Peer"] ?? "192.168.77.30");
            var endpoint = new Uri("wss://api.openai.com/v1/realtime?intent=transcription");
            if (IPAddress.IsLoopback(bind) && IPAddress.IsLoopback(peer) && options["MockEndpoint"] is string test)
            {
                endpoint = new Uri(test);
                if (!endpoint.IsLoopback || settings.Value.ApiKey != "mock")
                    throw new InvalidOperationException("Mock requires loopback and mock key");
            }
            if (string.IsNullOrWhiteSpace(settings.Value.ApiKey)) throw new OpenAiConfigurationException();
            using var listener = new TcpListener(bind, options.GetValue("Port", 9092));
            const int capacity = 2;
            listener.Start(4);
            log.LogInformation("620 AudioSocket listening on {Endpoint}, capacity {Capacity}", listener.LocalEndpoint, capacity);
            // Only the accept loop mutates this list. Each task owns its socket and service scope.
            var active = new List<Task>(capacity);
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync(stoppingToken);
                    active.RemoveAll(task => task.IsCompleted);
                    if (client.Client.RemoteEndPoint is not IPEndPoint source || !peer.Equals(source.Address)
                        || active.Count >= capacity)
                    {
                        client.Dispose();
                        continue;
                    }
                    active.Add(Handle(client, endpoint, stoppingToken));
                }
            }
            finally { await Task.WhenAll(active); }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex) { log.LogError(ex, "620 unavailable. HTTP service remains independent."); }
    }

    private async Task Handle(TcpClient client, Uri endpoint, CancellationToken token)
    {
        using (client)
        try
        {
            client.NoDelay = true;
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            using var input = new RealtimeInput(settings.Value, endpoint,
                    services.GetRequiredService<InputSettings>().Current, services.GetRequiredService<InputSample>());
            var call = new AudioSocketCall(client.GetStream(), input,
                services.GetRequiredService<CoverageConversation>(), services.GetRequiredService<OpenAiSpeechClient>(),
                services.GetRequiredService<VoiceHistory>(), services.GetRequiredService<ReplyIntros>());
            await call.RunAsync(token);
        }
        catch (EndOfStreamException) { }
        catch (OperationCanceledException) { log.LogInformation("620 timed out or disconnected"); }
        catch (Exception ex) { log.LogWarning(ex, "620 call ended"); }
    }
}
