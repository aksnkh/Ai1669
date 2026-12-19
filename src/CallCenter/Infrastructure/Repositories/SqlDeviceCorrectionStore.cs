using System.Data;
using CallCenter.Application.Abstractions;
using Microsoft.Data.SqlClient;

namespace CallCenter.Infrastructure.Repositories;

public sealed class SqlDeviceCorrectionStore(string connectionString) : IDeviceCorrectionStore
{
    public async Task<DeviceCorrection[]> ListAsync(CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = new SqlCommand("SELECT Id, Heard, DeviceId, InSentences FROM dbo.DeviceCorrections ORDER BY Id", db);
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var rules = new List<DeviceCorrection>();
        while (await reader.ReadAsync(token))
            rules.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetBoolean(3)));
        return rules.ToArray();
    }

    public async Task<bool> SaveAsync(DeviceCorrection rule, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = rule.Id == 0
            ? "INSERT dbo.DeviceCorrections (Heard,DeviceId,InSentences) VALUES (@heard,@device,@sentences)"
            : "UPDATE dbo.DeviceCorrections SET Heard=@heard,DeviceId=@device,InSentences=@sentences WHERE Id=@id";
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = rule.Id;
        cmd.Parameters.Add("@heard", SqlDbType.NVarChar, 120).Value = rule.Heard;
        cmd.Parameters.Add("@device", SqlDbType.Int).Value = rule.DeviceId;
        cmd.Parameters.Add("@sentences", SqlDbType.Bit).Value = rule.InSentences;
        try { return await cmd.ExecuteNonQueryAsync(token) > 0; }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        { throw new DuplicateCorrectionException(); }
        catch (SqlException error) when (error.Number == 547)
        { throw new ArgumentException("دستگاه انتخابی دیگر موجود نیست."); }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = new SqlCommand("DELETE FROM dbo.DeviceCorrections WHERE Id=@id", db);
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return await cmd.ExecuteNonQueryAsync(token) > 0;
    }
}
