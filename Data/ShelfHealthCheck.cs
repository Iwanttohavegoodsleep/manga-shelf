using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MangaShelf.Data;

/// <summary>Healthy when the shelf can be read.</summary>
public class ShelfHealthCheck(MangaRepository repository) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await repository.GetSavedAsync(0);
        return HealthCheckResult.Healthy();
    }
}
