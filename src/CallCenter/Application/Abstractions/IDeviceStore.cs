using CallCenter.Domain.Entities;

namespace CallCenter.Application.Abstractions;

public interface IDeviceStore
{
    bool Persistent { get; }
    Task<IReadOnlyList<ServiceDevice>> ListAsync(CancellationToken token);
    Task<bool> SaveAsync(int? id, string name, bool active, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}

public sealed class DuplicateDeviceException : Exception;
