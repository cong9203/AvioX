namespace AvioX.Core.Abstractions;

public enum UpdateState
{
    Idle = 0,
    Checking = 1,
    UpToDate = 2,
    UpdateAvailable = 3,
    Downloading = 4,
    ReadyToRestart = 5,
    NotInstalled = 6,
    Error = 7,
    Preparing = 8
}

public sealed record UpdateStatusSnapshot(
    UpdateState State,
    string? CurrentVersion = null,
    string? TargetVersion = null,
    int? DownloadProgressPercent = null,
    string? Message = null,
    string? ReleaseNotesSummary = null)
{
    public static UpdateStatusSnapshot Idle(string? currentVersion = null) =>
        new(UpdateState.Idle, CurrentVersion: currentVersion);
}

public interface IUpdateService
{
    UpdateStatusSnapshot Status { get; }

    bool IsUpdateAvailable { get; }

    event EventHandler<UpdateStatusSnapshot>? StatusChanged;

    Task CheckForUpdatesAsync(bool isBackgroundCheck = false, CancellationToken cancellationToken = default);

    Task DownloadUpdatesAsync(CancellationToken cancellationToken = default);

    void ApplyUpdatesAndRestart();
}
