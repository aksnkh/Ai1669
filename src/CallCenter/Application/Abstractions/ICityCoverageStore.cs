using CallCenter.Domain.Entities;

namespace CallCenter.Application.Abstractions;

public sealed record CityCoverage(int CityId, string CityName, bool IsActive, int[] DeviceIds)
{
    public ServiceCity ToCity() => new(CityId, CityName, IsActive);
}

public sealed record DeviceCoverage(string Name, bool Covered, int Id = 0);

public interface ICityCoverageStore
{
    Task<DeviceCoverage[]> DevicesForCityAsync(int cityId, CancellationToken token);
    Task<CityCoverage[]> ListAsync(CancellationToken token);
    Task<bool> SaveAsync(CityCoverage city, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}

public sealed class CoverageConflict(string message) : Exception(message);
