using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Domain.Entities;

namespace CallCenter.Application.UseCases;

// Load once for the phone path. Publish a new list only after a successful write.
public sealed class ManageCities(ICityCoverageStore store, IDeviceStore devices, ICorrectionStore rules) : ICityRepository
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile IReadOnlyList<ServiceCity>? snapshot;

    public async Task<IReadOnlyList<ServiceCity>> GetCitiesAsync(CancellationToken token)
    {
        if (snapshot is { } current) return current;
        await ListAsync(token);
        return snapshot!;
    }

    public async Task<CityCoverage[]> ListAsync(CancellationToken token)
    {
        await gate.WaitAsync(token);
        try { return await Load(token); }
        finally { gate.Release(); }
    }

    private async Task<CityCoverage[]> Load(CancellationToken token)
    {
        var items = await store.ListAsync(token);
        snapshot = items.Select(c => c.ToCity()).ToArray();
        return items;
    }

    public async Task<bool> SaveAsync(int id, string? name, bool? active, int[]? ids, CancellationToken token)
    {
        if (name is null || name.Length > 60 || name.Any(ch => !char.IsLetter(ch) && ch is not (' ' or '‌' or '-')))
            throw new ArgumentException("نام شهر را با حروف و حداکثر ۶۰ نویسه وارد کنید.");
        var key = PersianCityMatcher.Normalize(name);
        if (key == "بندر عباس") key = "بندرعباس";
        if (key.Length is 0 or > 60 || !active.HasValue || ids is null || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("نام، وضعیت شهر و فهرست دستگاه‌ها را بررسی کنید.");
        await gate.WaitAsync(token);
        try
        {
            var known = await store.ListAsync(token);
            if (known.Any(c => c.CityId != id && c.CityName.Equals(key, StringComparison.OrdinalIgnoreCase)))
                throw new CoverageConflict("نام شهر تکراری است.");
            var valid = (await devices.ListAsync(token)).Select(d => d.Id).ToHashSet();
            if (ids.Any(i => !valid.Contains(i))) throw new ArgumentException("دستگاه نامعتبر است.");
            if (!await store.SaveAsync(new(id, key, active.Value, ids), token)) return false;
            await Load(CancellationToken.None);
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if ((await rules.ListAsync(token)).Any(r => r.CityId == id))
                throw new CoverageConflict("ابتدا اصلاحات شنیداری وابسته به شهر را تغییر دهید.");
            if (!await store.DeleteAsync(id, token)) return false;
            await Load(CancellationToken.None);
            return true;
        }
        finally { gate.Release(); }
    }
}
