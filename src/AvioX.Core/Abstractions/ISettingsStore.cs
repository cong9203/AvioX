using AvioX.Core.Models;

namespace AvioX.Core.Abstractions;

public interface ISettingsStore
{
    AppSettings Current { get; }

    event EventHandler<AppSettings>? SettingsChanged;

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
    Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default);
}
