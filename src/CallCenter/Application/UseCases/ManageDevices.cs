using CallCenter.Application.Abstractions;

namespace CallCenter.Application.UseCases;

public sealed class ManageDevices(IDeviceStore store)
{
    public Task<bool> SaveAsync(int? id, string? name, bool active, CancellationToken token)
    {
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 80 || !name.Any(char.IsLetterOrDigit) || name.Any(char.IsControl))
            throw new ArgumentException("نام معتبر تا ۸۰ نویسه وارد کنید.");
        return store.SaveAsync(id, name, active, token);
    }
}
