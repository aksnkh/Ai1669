using System.Data;
using CallCenter.Application.Abstractions;
using CallCenter.Domain.Entities;
using Microsoft.Data.SqlClient;

namespace CallCenter.Infrastructure.Repositories;

public sealed class SqlCorrectionStore(string connectionString) : ICorrectionStore
{
    public async Task<CityCorrection[]> ListAsync(CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id, Heard, CityId, InSentences FROM dbo.CityCorrections ORDER BY Id";
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var rules = new List<CityCorrection>();
        while (await reader.ReadAsync(token))
            rules.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetBoolean(3)));
        return rules.ToArray();
    }

    public async Task<bool> SaveAsync(CityCorrection rule, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = rule.Id == 0
            ? "INSERT dbo.CityCorrections (Heard,CityId,InSentences) VALUES (@heard,@city,@sentences)"
            : """
              UPDATE dbo.CityCorrections SET Heard=@heard, CityId=@city, InSentences=@sentences,
                  UpdatedUtc=SYSUTCDATETIME() WHERE Id=@id
              """;
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = rule.Id;
        cmd.Parameters.Add("@heard", SqlDbType.NVarChar, 120).Value = rule.Heard;
        cmd.Parameters.Add("@city", SqlDbType.Int).Value = rule.CityId;
        cmd.Parameters.Add("@sentences", SqlDbType.Bit).Value = rule.InSentences;
        try { return await cmd.ExecuteNonQueryAsync(token) > 0; }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            throw new DuplicateCorrectionException();
        }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM dbo.CityCorrections WHERE Id=@id";
        cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return await cmd.ExecuteNonQueryAsync(token) > 0;
    }
}
