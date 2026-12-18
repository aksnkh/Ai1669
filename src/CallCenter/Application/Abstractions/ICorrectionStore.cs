using CallCenter.Domain.Entities;

namespace CallCenter.Application.Abstractions;

public interface ICorrectionStore
{
    Task<CityCorrection[]> ListAsync(CancellationToken token);
    Task<bool> SaveAsync(CityCorrection rule, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}

public sealed class DuplicateCorrectionException : Exception;
