using CallCenter.Application.Abstractions;
using CallCenter.Domain.Entities;

namespace CallCenter.Infrastructure.Repositories;

public sealed class MemoryCorrectionStore : ICorrectionStore
{
    private readonly List<CityCorrection> rules = [];
    private int lastId;

    public Task<CityCorrection[]> ListAsync(CancellationToken token)
    {
        lock (rules) return Task.FromResult(rules.ToArray());
    }

    public Task<bool> SaveAsync(CityCorrection rule, CancellationToken token)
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
