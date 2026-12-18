using Microsoft.Data.SqlClient;
using CallCenter.Application.Services;

namespace CallCenter.Infrastructure.Repositories;

// The phone path only reads an immutable snapshot. SQL is used at startup and on admin writes.
public sealed class SpeakerSettings(IConfiguration config, ILogger<SpeakerSettings> logger) : BackgroundService
{
    private readonly string? connection = config.GetConnectionString("Coverage");
    public bool Persistent => !string.IsNullOrWhiteSpace(connection);
    private volatile Speaker? saved;
    public Speaker Current => saved ?? Speaker.Default;
    public bool Ready => !Persistent || saved != null;

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!Ready)
        {
            try
            {
                await using var db = new SqlConnection(connection);
                await db.OpenAsync(token);
                using var cmd = new SqlCommand("SELECT Voice, Speed, RandomPerCall FROM dbo.SpeakerSettings WHERE Id=1", db);
                await using var row = await cmd.ExecuteReaderAsync(token);
                if (!await row.ReadAsync(token)) throw new InvalidDataException();
                var value = new Speaker(row.GetString(0), row.GetDecimal(1), row.GetBoolean(2));
                if (!value.Valid()) throw new InvalidDataException();
                saved = value;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                logger.LogWarning("Speaker settings unavailable ({Error}). Check 02-speaker-settings.sql. Retrying in 60 seconds.", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromMinutes(1), token);
            }
        }
    }

    public async Task SaveAsync(Speaker value, CancellationToken token)
    {
        if (!Ready || !value.Valid()) throw new InvalidOperationException();
        if (Persistent)
        {
            await using var db = new SqlConnection(connection);
            await db.OpenAsync(token);
            using var cmd = new SqlCommand("UPDATE dbo.SpeakerSettings SET Voice=@v,Speed=@s,RandomPerCall=@r WHERE Id=1", db);
            cmd.Parameters.AddWithValue("@v", value.Voice);
            cmd.Parameters.AddWithValue("@s", value.Speed);
            cmd.Parameters.AddWithValue("@r", value.RandomPerCall);
            if (await cmd.ExecuteNonQueryAsync(token) != 1) throw new InvalidDataException();
        }
        saved = value;
    }
}
