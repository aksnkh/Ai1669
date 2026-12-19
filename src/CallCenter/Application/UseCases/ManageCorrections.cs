using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;
using CallCenter.Domain.Entities;

namespace CallCenter.Application.UseCases;

public sealed class ManageCorrections(ICorrectionStore store, ICityRepository cities, PersianCityMatcher matcher)
{
    private readonly SemaphoreSlim writes = new(1, 1);
    private sealed record Snapshot(CityCorrection[] Rules, IReadOnlyList<ServiceCity> Cities);
    private volatile Snapshot snapshot = new([], Array.Empty<ServiceCity>());

    public ServiceCity? Match(string transcript)
    {
        var current = snapshot;
        if (current.Rules.Length == 0 || matcher.Find(transcript, current.Cities).Count > 0) return null;
        var rule = CityCorrectionMatcher.Match(transcript, current.Rules);
        return rule == null ? null : current.Cities.FirstOrDefault(c => c.CityId == rule.CityId);
    }

    public async Task<CityCorrection[]> RefreshAsync(CancellationToken token)
    {
        await writes.WaitAsync(token);
        try { return await Load(token); }
        finally { writes.Release(); }
    }

    private async Task<CityCorrection[]> Load(CancellationToken token)
    {
        var list = await store.ListAsync(token);
        var known = await cities.GetCitiesAsync(token);
        snapshot = new(list.Where(r => known.Any(c => c.CityId == r.CityId)
            && matcher.Find(r.Heard, known).Count == 0).ToArray(), known);
        return list;
    }

    public async Task<bool> SaveAsync(int id, string? heard, int cityId, bool inSentences, CancellationToken token)
    {
        if (heard is null || heard.Length > 120 || heard.Any(char.IsControl))
            throw new ArgumentException("عبارت شنیده‌شده باید حداکثر ۱۲۰ نویسه باشد.");
        var key = PersianCityMatcher.Normalize(heard);
        if (key.Length > 120 || !key.Any(char.IsLetter) || key.Any(char.IsDigit))
            throw new ArgumentException("فقط عبارت شنیده‌شده را بدون عدد وارد کنید.");
        return await Change(async () =>
        {
            var known = await cities.GetCitiesAsync(token);
            if (!known.Any(c => c.CityId == cityId))
                throw new ArgumentException("شهر مقصد را انتخاب کنید.");
            if (matcher.Find(key, known).Count > 0)
                throw new ArgumentException("عبارت شامل نام شهر ثبت‌شده است و قابل جایگزینی نیست.");
            if (inSentences && key.Split(' ').Length > 3)
                throw new ArgumentException("برای تطبیق در جمله فقط نام شنیده‌شده را وارد کنید.");
            return await store.SaveAsync(new(id, key, cityId, inSentences), token);
        }, token);
    }

    public Task<bool> DeleteAsync(int id, CancellationToken token) =>
        Change(() => store.DeleteAsync(id, token), token);

    internal async Task<bool> Change(Func<Task<bool>> write, CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            if (!await write()) return false;
            await Load(CancellationToken.None);
            return true;
        }
        finally { writes.Release(); }
    }
}
