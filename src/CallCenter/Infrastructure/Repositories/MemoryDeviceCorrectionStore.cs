using CallCenter.Application.Abstractions;

namespace CallCenter.Infrastructure.Repositories;

public sealed class MemoryDeviceCorrectionStore(IDeviceStore devices) : IDeviceCorrectionStore
{
    private readonly List<DeviceCorrection> rules = [];
    private int lastId;

    public async Task<DeviceCorrection[]> ListAsync(CancellationToken token)
    {
        var ids = (await devices.ListAsync(token)).Select(d => d.Id).ToHashSet();
        lock (rules) return rules.Where(r => ids.Contains(r.DeviceId)).ToArray();
    }

    public Task<bool> SaveAsync(DeviceCorrection rule, CancellationToken token)
    {
        lock (rules)
        {
            if (rules.Any(x => x.Heard == rule.Heard && x.Id != rule.Id))
                throw new DuplicateCorrectionException();
            if (rule.Id == 0) rules.Add(rule with { Id = ++lastId });
            else
            {
                var index = rules.FindIndex(x => x.Id == rule.Id);
                if (index < 0) return Task.FromResult(false);
                rules[index] = rule;
            }
            return Task.FromResult(true);
        }
    }

    public Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        lock (rules) return Task.FromResult(rules.RemoveAll(r => r.Id == id) != 0);
    }
}
