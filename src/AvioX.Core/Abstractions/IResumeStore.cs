using AvioX.Core.Models;

namespace AvioX.Core.Abstractions;

public interface IResumeStore
{
    Task<ResumeEntry?> GetAsync(string sourceKey, CancellationToken cancellationToken = default);
    Task SaveAsync(ResumeEntry entry, CancellationToken cancellationToken = default);
    Task RemoveAsync(string sourceKey, CancellationToken cancellationToken = default);
}
