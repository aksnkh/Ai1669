namespace CallCenter.Application.Abstractions;

public sealed record DeviceCorrection(int Id, string Heard, int DeviceId, bool InSentences);

public interface IDeviceCorrectionStore
{
    Task<DeviceCorrection[]> ListAsync(CancellationToken token);
    Task<bool> SaveAsync(DeviceCorrection rule, CancellationToken token);
    Task<bool> DeleteAsync(int id, CancellationToken token);
}
