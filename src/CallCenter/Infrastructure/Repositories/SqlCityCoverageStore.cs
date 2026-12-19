using System.Data;
using System.Xml.Linq;
using CallCenter.Application.Abstractions;
using Microsoft.Data.SqlClient;

namespace CallCenter.Infrastructure.Repositories;

public sealed class SqlCityCoverageStore(string connectionString) : ICityCoverageStore
{
    public async Task<DeviceCoverage[]> DevicesForCityAsync(int cityId, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT d.Name, CAST(CASE WHEN c.Active=1 AND d.Active=1 AND m.DeviceId IS NOT NULL
                                    THEN 1 ELSE 0 END AS bit), d.Id
            FROM dbo.ServiceDevices d
            LEFT JOIN dbo.ServiceCities c ON c.Id=@CityId
            LEFT JOIN dbo.CityDeviceCoverage m ON m.CityId=c.Id AND m.DeviceId=d.Id
            """;
        cmd.Parameters.Add("@CityId", SqlDbType.Int).Value = cityId;
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var results = new List<DeviceCoverage>();
        while (await reader.ReadAsync(token))
            results.Add(new(reader.GetString(0), reader.GetBoolean(1), reader.GetInt32(2)));
        return results.ToArray();
    }

    public async Task<CityCoverage[]> ListAsync(CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT c.Id,c.Name,c.Active,m.DeviceId FROM dbo.ServiceCities c
            LEFT JOIN dbo.CityDeviceCoverage m ON m.CityId=c.Id
            ORDER BY c.Id,m.DeviceId
            """;
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var rows = new List<(int Id, string Name, bool Active, int? Device)>();
        while (await reader.ReadAsync(token))
            rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetBoolean(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3)));
        return rows.GroupBy(r => (r.Id, r.Name, r.Active))
            .Select(g => new CityCoverage(g.Key.Id, g.Key.Name, g.Key.Active,
                g.Where(x => x.Device.HasValue).Select(x => x.Device!.Value).ToArray())).ToArray();
    }

    public async Task<bool> SaveAsync(CityCoverage city, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = new SqlCommand("dbo.SaveCityCoverage", db) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = city.CityId;
        cmd.Parameters.Add("@Name", SqlDbType.NVarChar, 60).Value = city.CityName;
        cmd.Parameters.Add("@Active", SqlDbType.Bit).Value = city.IsActive;
        cmd.Parameters.Add("@Devices", SqlDbType.Xml).Value = new XElement("devices",
            city.DeviceIds.Select(id => new XElement("device", new XAttribute("id", id)))).ToString();
        try { await cmd.ExecuteNonQueryAsync(token); return true; }
        catch (SqlException ex) when (ex.Number == 50101) { return false; }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        { throw new CoverageConflict("نام شهر تکراری است."); }
        catch (SqlException ex) when (ex.Number == 547)
        { throw new CoverageConflict("فهرست دستگاه‌ها تغییر کرده است. صفحه را تازه کنید."); }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(token);
        using var cmd = new SqlCommand("DELETE FROM dbo.ServiceCities WHERE Id=@Id", db);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;
        try { return await cmd.ExecuteNonQueryAsync(token) > 0; }
        catch (SqlException ex) when (ex.Number == 547)
        { throw new CoverageConflict("ابتدا اصلاحات شنیداری وابسته به شهر را تغییر دهید."); }
    }
}
