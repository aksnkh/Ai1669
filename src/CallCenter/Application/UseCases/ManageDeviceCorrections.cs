using CallCenter.Application.Abstractions;
using CallCenter.Application.Services;

namespace CallCenter.Application.UseCases;

public sealed class ManageDeviceCorrections(IDeviceCorrectionStore store, IDeviceStore devices)
{
    public async Task<bool> SaveAsync(DeviceCorrection rule, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(rule.Heard) || rule.Heard.Length > 120 || rule.Heard.Any(char.IsControl))
            throw new ArgumentException("عبارت شنیده‌شده را تا ۱۲۰ نویسه وارد کنید.");
        var heard = PersianCityMatcher.Normalize(rule.Heard);
        if (!heard.Any(char.IsLetter) || heard.Length > 120)
            throw new ArgumentException("عبارت معتبر وارد کنید.");
        var catalog = await devices.ListAsync(token);
        if (!catalog.Any(d => d.Id == rule.DeviceId))
            throw new ArgumentException("دستگاه مقصد را انتخاب کنید.");
        if (PersianDeviceMatcher.Find(heard, catalog.Select(d => new DeviceCoverage(d.Name, false)).ToArray()).Length > 0)
            throw new ArgumentException("عبارت شامل نام دستگاه ثبت‌شده است.");
        return await store.SaveAsync(rule with { Heard = heard }, token);
    }

    public async Task<DeviceCoverage?> MatchAsync(string text, DeviceCoverage[] catalog, CancellationToken token)
    {
        var key = PersianCityMatcher.Normalize(text);
        if (key.Length is 0 or > 180) return null;
        var rules = await store.ListAsync(token);
        var match = rules.FirstOrDefault(r => r.Heard == key);
        if (match == null)
        {
            var candidates = rules.Where(r => r.InSentences &&
                (key == $"دستگاه من {r.Heard}" || key == $"دستگاهم {r.Heard}" ||
                 key == $"{r.Heard} خراب شده" || key == $"{r.Heard} دارم" ||
                 key == $"دستگاه من {r.Heard} هست")).Take(2).ToArray();
            if (candidates.Length != 1) return null;
            match = candidates[0];
        }
        return catalog.FirstOrDefault(d => d.Id == match.DeviceId);
    }
}
