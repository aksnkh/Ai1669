using CallCenter.Application.UseCases;

namespace CallCenter.Infrastructure.Repositories;

public sealed class CorrectionLoader(ManageCorrections corrections, ILogger<CorrectionLoader> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await corrections.RefreshAsync(stoppingToken);
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("City corrections unavailable ({Error}). Retrying in 60 seconds.", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
        }
    }
}
