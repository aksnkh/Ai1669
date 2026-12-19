using CallCenter.Application.Abstractions;

namespace CallCenter.Infrastructure.Repositories;

public sealed class MemoryCityCoverageStore(IDeviceStore devices) : ICityCoverageStore
{
    private CityCoverage[] items = InMemoryCityRepository.Cities
        .Select(c => new CityCoverage(c.CityId, c.CityName, c.IsActive, [])).ToArray();
    private int lastId = InMemoryCityRepository.Cities.Max(c => c.CityId);

    public async Task<DeviceCoverage[]> DevicesForCityAsync(int cityId, CancellationToken token)
    {
        var city = items.FirstOrDefault(c => c.CityId == cityId);
        return (await devices.ListAsync(token)).Select(d => new DeviceCoverage(d.Name,
            d.Active && city is { IsActive: true } && city.DeviceIds.Contains(d.Id), d.Id)).ToArray();
    }

    public async Task<CityCoverage[]> ListAsync(CancellationToken token)
    {
        var ids = (await devices.ListAsync(token)).Select(d => d.Id).ToHashSet();
        return items.Select(c => c with { DeviceIds = c.DeviceIds.Where(ids.Contains).ToArray() }).ToArray();
    }

    public Task<bool> SaveAsync(CityCoverage city, CancellationToken token)
    {
        if (city.CityId == 0) items = [..items, city with { CityId = ++lastId }];
        else
        {
            if (!items.Any(c => c.CityId == city.CityId)) return Task.FromResult(false);
            items = items.Select(c => c.CityId == city.CityId ? city : c).ToArray();
        }
        return Task.FromResult(true);
    }

    public Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        int count = items.Length;
        items = items.Where(c => c.CityId != id).ToArray();
        return Task.FromResult(items.Length != count);
    }
}
