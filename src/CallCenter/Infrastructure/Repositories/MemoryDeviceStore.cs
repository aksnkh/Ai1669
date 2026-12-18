using CallCenter.Application.Abstractions;
using CallCenter.Domain.Entities;

namespace CallCenter.Infrastructure.Repositories;

public sealed class MemoryDeviceStore : IDeviceStore
{
    private readonly List<ServiceDevice> items = [];
    private int lastId;
    public bool Persistent => false;

    public Task<IReadOnlyList<ServiceDevice>> ListAsync(CancellationToken token)
    {
        lock (items) return Task.FromResult<IReadOnlyList<ServiceDevice>>(items.ToArray());
    }

    public Task<bool> SaveAsync(int? id, string name, bool active, CancellationToken token)
    {
        lock (items)
        {
            var list = items;
            var index = list.FindIndex(x => x.Id == id);
            if (id.HasValue && index < 0) return Task.FromResult(false);
            if (list.Any(x => x.Id != id && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new DuplicateDeviceException();
            if (index < 0) list.Add(new(++lastId, name, active));
            else list[index] = new(id!.Value, name, active);
            return Task.FromResult(true);
        }
    }

    public Task<bool> DeleteAsync(int id, CancellationToken token)
    {
        lock (items) return Task.FromResult(items.RemoveAll(x => x.Id == id) > 0);
    }
}
