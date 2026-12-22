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

    private UpdateInfo? _pendingUpdate;
    private Action? _beforeRestartShutdown;
    private UpdateStatusSnapshot _status;

    public AppUpdateService()
    {
        string? infoVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        _currentVersion = string.IsNullOrWhiteSpace(infoVersion) ? "0.2.7" : infoVersion.Split('+')[0];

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

        if (!await _operationLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!isBackgroundCheck)
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.Checking,
                    CurrentVersion: _currentVersion,
                    Message: "Checking for updates..."));
            }

            UpdateInfo? update = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update is null)
            {
                _pendingUpdate = null;
                if (!isBackgroundCheck)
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
            if (!isBackgroundCheck)
            {
                PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.NotInstalled,
                    CurrentVersion: _currentVersion,
                    Message: "Auto-update is available in installed builds."));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
        {
            if (isBackgroundCheck)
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
            _operationLock.Release();
        }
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
        try
        {
            PublishStatus(new UpdateStatusSnapshot(
                UpdateState.Downloading,
                CurrentVersion: _currentVersion,
                TargetVersion: targetVersion,
                DownloadProgressPercent: 0,
                Message: "Downloading update..."));

            await _updateManager.DownloadUpdatesAsync(
                pending,
                progress => PublishStatus(new UpdateStatusSnapshot(
                    UpdateState.Downloading,
                    CurrentVersion: _currentVersion,
                    TargetVersion: targetVersion,
                    DownloadProgressPercent: Math.Clamp(progress, 0, 100),
                    Message: $"Downloading update... {Math.Clamp(progress, 0, 100)}%")),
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
