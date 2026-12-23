using System.Reflection;
using AvioX.Core.Abstractions;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace AvioX.App.Services;

public sealed class AppUpdateService : IUpdateService, IDisposable
{
    public const string GitHubRepoUrl = "https://github.com/cong9203/AvioX";

    private readonly UpdateManager _updateManager;
    private readonly string _currentVersion;
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly Lock _checkStateLock = new();

    private UpdateInfo? _pendingUpdate;
    private Action? _beforeRestartShutdown;
    private UpdateStatusSnapshot _status;
    private Task? _inFlightCheckTask;
    private bool _inFlightCheckInteractive;

    public AppUpdateService()
    {
        string? infoVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        _currentVersion = string.IsNullOrWhiteSpace(infoVersion) ? "0.3.1" : infoVersion.Split('+')[0];

        GithubSource source = new(GitHubRepoUrl, accessToken: null, prerelease: false);
        _updateManager = new UpdateManager(source);

        _status = _updateManager.IsInstalled
            ? UpdateStatusSnapshot.Idle(_currentVersion)
            : new UpdateStatusSnapshot(
                UpdateState.NotInstalled,
                CurrentVersion: _currentVersion,
                Message: "Auto-update is available in installed builds.");
    }

    public UpdateStatusSnapshot Status => _status;

    public bool IsUpdateAvailable =>
        _status.State is UpdateState.UpdateAvailable or UpdateState.ReadyToRestart;

    public event EventHandler<UpdateStatusSnapshot>? StatusChanged;

    public void SetBeforeRestartCallback(Action? callback)
    {
        _beforeRestartShutdown = callback;
    }

    public async Task CheckForUpdatesAsync(bool isBackgroundCheck = false, CancellationToken cancellationToken = default)
    {
        if (!_updateManager.IsInstalled)
        {
            if (!isBackgroundCheck)
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.NotInstalled,
                    CurrentVersion: _currentVersion,
                    Message: "Auto-update is available in installed builds."));
            }

            return;
        }

        Task? existingCheck;
        bool promotedToInteractive = false;

        lock (_checkStateLock)
        {
            existingCheck = _inFlightCheckTask;
            if (existingCheck is not null)
            {
                if (!isBackgroundCheck && !_inFlightCheckInteractive)
                {
                    _inFlightCheckInteractive = true;
                    promotedToInteractive = true;
                }
            }
            else
            {
                _inFlightCheckInteractive = !isBackgroundCheck;
                _inFlightCheckTask = RunCheckCoreAsync(cancellationToken);
                existingCheck = _inFlightCheckTask;
            }
        }

        if (promotedToInteractive)
        {
            // A silent startup background check was already in flight when the user clicked
            // "Check for Updates". Promote it to interactive so the spinner renders immediately.
            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.Checking,
                CurrentVersion: _currentVersion,
                Message: "Checking for updates…"));
        }

        await existingCheck.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCheckCoreAsync(CancellationToken cancellationToken)
    {
        bool lockAcquired = false;
        try
        {
            if (!await _operationLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            lockAcquired = true;

            if (IsCurrentCheckInteractive())
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.Checking,
                    CurrentVersion: _currentVersion,
                    Message: "Checking for updates…"));

                // Yield so the UI thread commits the Checking spinner state before Velopack begins work.
                await Task.Yield();
            }

            UpdateInfo? update = await Task.Run(
                () => _updateManager.CheckForUpdatesAsync(),
                cancellationToken).ConfigureAwait(false);

            if (update is null)
            {
                _pendingUpdate = null;
                if (IsCurrentCheckInteractive())
                {
                    PublishStatus(new UpdateStatusSnapshot(
                        UpdateState.UpToDate,
                        CurrentVersion: _currentVersion,
                        Message: $"You're up to date (v{_currentVersion})"));
                }

                return;
            }

            _pendingUpdate = update;
            string targetVersion = update.TargetFullRelease.Version.ToString();
            string? notes = string.IsNullOrWhiteSpace(update.TargetFullRelease.NotesMarkdown)
                ? null
                : update.TargetFullRelease.NotesMarkdown.Trim();

            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.UpdateAvailable,
                CurrentVersion: _currentVersion,
                TargetVersion: targetVersion,
                Message: $"AvioX v{targetVersion} is available",
                ReleaseNotesSummary: notes));
        }
        catch (NotInstalledException)
        {
            if (IsCurrentCheckInteractive())
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.NotInstalled,
                    CurrentVersion: _currentVersion,
                    Message: "Auto-update is available in installed builds."));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
        {
            if (!IsCurrentCheckInteractive())
            {
                // Silently stay Idle on background network/HTTP/404 errors.
                PublishStatus(UpdateStatusSnapshot.Idle(_currentVersion));
            }
            else
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.Error,
                    CurrentVersion: _currentVersion,
                    Message: "Could not check for updates. Please check your connection and try again."));
            }
        }
        finally
        {
            lock (_checkStateLock)
            {
                _inFlightCheckTask = null;
                _inFlightCheckInteractive = false;
            }

            if (lockAcquired)
            {
                _operationLock.Release();
            }
        }
    }

    private bool IsCurrentCheckInteractive()
    {
        lock (_checkStateLock)
        {
            return _inFlightCheckInteractive;
        }
    }

    internal static UpdateStatusSnapshot MapDownloadProgressSnapshot(
        string currentVersion,
        string targetVersion,
        int rawProgress)
    {
        int clamped = Math.Clamp(rawProgress, 0, 100);
        if (clamped >= 70)
        {
            // Velopack reports 0-70% for HTTP download and pauses at 70% while verifying checksums,
            // applying deltas, and staging the package on disk before completing at 100%.
            return new UpdateStatusSnapshot(
                UpdateState.Preparing,
                CurrentVersion: currentVersion,
                TargetVersion: targetVersion,
                DownloadProgressPercent: clamped,
                Message: "Verifying & preparing update…");
        }

        return new UpdateStatusSnapshot(
            UpdateState.Downloading,
            CurrentVersion: currentVersion,
            TargetVersion: targetVersion,
            DownloadProgressPercent: clamped,
            Message: $"Downloading update… {clamped}%");
    }

    public async Task DownloadUpdatesAsync(CancellationToken cancellationToken = default)
    {
        UpdateInfo? pending = _pendingUpdate;
        if (!_updateManager.IsInstalled || pending is null)
        {
            return;
        }

        if (!await _operationLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string targetVersion = pending.TargetFullRelease.Version.ToString();
        bool enteredPreparing = false;
        try
        {
            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.Downloading,
                CurrentVersion: _currentVersion,
                TargetVersion: targetVersion,
                DownloadProgressPercent: 0,
                Message: "Downloading update… 0%"));

            await _updateManager.DownloadUpdatesAsync(
                pending,
                progress =>
                {
                    UpdateStatusSnapshot snapshot = MapDownloadProgressSnapshot(
                        _currentVersion,
                        targetVersion,
                        progress);

                    if (snapshot.State == UpdateState.Preparing)
                    {
                        if (enteredPreparing)
                        {
                            return;
                        }

                        enteredPreparing = true;
                    }

                    PublishStatus(snapshot);
                },
                cancelToken: cancellationToken).ConfigureAwait(false);

            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.ReadyToRestart,
                CurrentVersion: _currentVersion,
                TargetVersion: targetVersion,
                DownloadProgressPercent: 100,
                Message: $"AvioX v{targetVersion} is ready. Restart to finish updating."));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
        {
            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.Error,
                CurrentVersion: _currentVersion,
                TargetVersion: targetVersion,
                Message: "Download failed. Please try again."));
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public void ApplyUpdatesAndRestart()
    {
        UpdateInfo? pending = _pendingUpdate;
        if (!_updateManager.IsInstalled || pending is null)
        {
            return;
        }

        // Synchronously flush settings, cloak MainWindow, stop libmpv, and release IPC before restarting.
        _beforeRestartShutdown?.Invoke();
        _updateManager.ApplyUpdatesAndRestart(pending);
    }

    public void Dispose()
    {
        _operationLock.Dispose();
    }

    private void PublishStatus(UpdateStatusSnapshot snapshot)
    {
        _status = snapshot;
        StatusChanged?.Invoke(this, snapshot);
    }
}
