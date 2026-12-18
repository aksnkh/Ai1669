using System.Data;
using CallCenter.Application.Abstractions;
using CallCenter.Domain.Entities;
using Microsoft.Data.SqlClient;

namespace CallCenter.Infrastructure.Repositories;

public sealed class SqlDeviceStore(string connectionString) : IDeviceStore
{
    public bool Persistent => true;

    public async Task<IReadOnlyList<ServiceDevice>> ListAsync(CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Id, Name, Active FROM dbo.ServiceDevices ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync(token);
        var items = new List<ServiceDevice>();
        while (await reader.ReadAsync(token))
            items.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetBoolean(2)));
        return items;
    }

    public Task<bool> DeleteAsync(int id, CancellationToken token) =>
        WriteAsync(id, null, false, token);

    public Task<bool> SaveAsync(int? id, string name, bool active, CancellationToken token) =>
        WriteAsync(id, name, active, token);

    private async Task<bool> WriteAsync(int? id, string? name, bool active, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var command = db.CreateCommand();
        if (id.HasValue) command.Parameters.Add("@id", SqlDbType.Int).Value = id.Value;
        if (name is null)
            command.CommandText = "DELETE FROM dbo.ServiceDevices WHERE Id=@id";
        else
        {
            command.Parameters.Add("@name", SqlDbType.NVarChar, 80).Value = name;
            command.Parameters.Add("@active", SqlDbType.Bit).Value = active;
            command.CommandText = id.HasValue
                ? "UPDATE dbo.ServiceDevices SET Name=@name, Active=@active WHERE Id=@id"
                : "INSERT INTO dbo.ServiceDevices (Name, Active) VALUES (@name,@active)";
        }
        try
        {
            return await command.ExecuteNonQueryAsync(token) > 0;
        }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            throw new DuplicateDeviceException();
        }
    }
}
