using CallCenter.Domain.Entities;

namespace CallCenter.Application.Abstractions;

public sealed record CityCoverage(int CityId, string CityName, bool IsActive, int[] DeviceIds)
{
    public ServiceCity ToCity() => new(CityId, CityName, IsActive);
}

public interface ICityCoverageStore
{
    Task<CityCoverage[]> ListAsync(CancellationToken token);
    Task<bool> SaveAsync(CityCoverage city, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}

public sealed class CoverageConflict(string message) : Exception(message);
