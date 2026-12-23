using AvioX.App.Services;
using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class UpdateViewModelTests
{
    [Fact]
    public async Task SettingsViewModelReflectsAllUpdateStatesAndRestartDelegation()
    {
        InMemorySettingsStore store = new();
        FakeUpdateService updates = new();
        FakeFileAssociationService associations = new();

        using SettingsViewModel vm = new(store, updateService: updates, fileAssociationService: associations);

        Assert.True(vm.IsFileAssociationSupported);
        Assert.False(vm.AreVideoFilesAssociated);
        vm.AreVideoFilesAssociated = true;
        Assert.True(associations.IsRegistered());
        vm.AreVideoFilesAssociated = false;
        Assert.False(associations.IsRegistered());

        Assert.Equal(UpdateState.Idle, vm.UpdateState);
        Assert.True(vm.CanCheckForUpdates);
        Assert.False(vm.IsUpdateBusy);
        Assert.False(vm.IsUpdateAvailable);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.Checking, "0.3.0", Message: "Checking for updates…"));
        Assert.True(vm.IsCheckingForUpdates);
        Assert.True(vm.IsUpdateBusy);
        Assert.False(vm.IsUpdateProgressVisible);
        Assert.False(vm.CanCheckForUpdates);
        Assert.Equal("Checking…", vm.UpdateBusyButtonLabel);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.UpToDate, "0.3.0", Message: "You're up to date (v0.3.0)"));
        Assert.False(vm.IsUpdateBusy);
        Assert.True(vm.CanCheckForUpdates);
        Assert.Equal("You're up to date (v0.3.0)", vm.UpdateStatusMessage);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.UpdateAvailable, "0.3.0", "0.3.1", Message: "AvioX v0.3.1 is available"));
        Assert.True(vm.IsUpdateAvailable);
        Assert.True(vm.IsUpdateDownloadReady);
        Assert.Equal("0.3.1", vm.UpdateTargetVersion);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.Downloading, "0.3.0", "0.3.1", DownloadProgressPercent: 35, Message: "Downloading update… 35%"));
        Assert.True(vm.IsDownloadingUpdate);
        Assert.False(vm.IsPreparingUpdate);
        Assert.True(vm.IsUpdateBusy);
        Assert.True(vm.IsUpdateProgressVisible);
        Assert.Equal("35%", vm.DownloadProgressLabel);
        Assert.Equal("35%", vm.UpdateBusyButtonLabel);
        Assert.Equal(0.5, vm.DownloadProgressFraction, precision: 3);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.Preparing, "0.3.0", "0.3.1", DownloadProgressPercent: 70, Message: "Verifying & preparing update…"));
        Assert.False(vm.IsDownloadingUpdate);
        Assert.True(vm.IsPreparingUpdate);
        Assert.True(vm.IsUpdateBusy);
        Assert.True(vm.IsUpdateProgressVisible);
        Assert.Equal("Preparing…", vm.UpdateBusyButtonLabel);
        Assert.Equal(1.0, vm.DownloadProgressFraction, precision: 3);
        Assert.Equal("Verifying & preparing update…", vm.UpdateStatusMessage);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.ReadyToRestart, "0.3.0", "0.3.1", DownloadProgressPercent: 100, Message: "Ready to restart"));
        Assert.True(vm.IsUpdateReadyToRestart);
        Assert.True(vm.IsUpdateAvailable);
        Assert.False(vm.IsUpdateBusy);
        Assert.False(vm.IsUpdateProgressVisible);

        vm.ApplyUpdateAndRestart();
        Assert.Equal(1, updates.ApplyRestartCount);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.NotInstalled, "0.2.0", Message: "Auto-update is available in installed builds."));
        Assert.False(vm.IsUpdateAvailable);
        Assert.True(vm.CanCheckForUpdates);

        updates.Emit(new UpdateStatusSnapshot(UpdateState.Error, "0.2.0", Message: "Could not check for updates."));
        Assert.False(vm.IsUpdateBusy);
        Assert.True(vm.CanCheckForUpdates);

        await vm.CheckForUpdatesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, updates.CheckCallCount);
        await vm.DownloadAndInstallUpdateAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, updates.DownloadCallCount);
    }

    [Theory]
    [InlineData(-5, UpdateState.Downloading, 0, "Downloading update… 0%")]
    [InlineData(0, UpdateState.Downloading, 0, "Downloading update… 0%")]
    [InlineData(42, UpdateState.Downloading, 42, "Downloading update… 42%")]
    [InlineData(69, UpdateState.Downloading, 69, "Downloading update… 69%")]
    [InlineData(70, UpdateState.Preparing, 70, "Verifying & preparing update…")]
    [InlineData(85, UpdateState.Preparing, 85, "Verifying & preparing update…")]
    [InlineData(105, UpdateState.Preparing, 100, "Verifying & preparing update…")]
    public void MapDownloadProgressTransitionsCleanlyToPreparingAtSeventyPercent(
        int rawProgress,
        UpdateState expectedState,
        int expectedPercent,
        string expectedMessage)
    {
        UpdateStatusSnapshot snapshot = AppUpdateService.MapDownloadProgressSnapshot("0.3.0", "0.3.1", rawProgress);

        Assert.Equal(expectedState, snapshot.State);
        Assert.Equal(expectedPercent, snapshot.DownloadProgressPercent);
        Assert.Equal(expectedMessage, snapshot.Message);
        Assert.Equal("0.3.1", snapshot.TargetVersion);
    }

    private sealed class FakeUpdateService : IUpdateService
    {
        public UpdateStatusSnapshot Status { get; private set; } = UpdateStatusSnapshot.Idle("0.2.0");

        public bool IsUpdateAvailable =>
            Status.State is UpdateState.UpdateAvailable or UpdateState.ReadyToRestart;

        public int CheckCallCount { get; private set; }
        public int DownloadCallCount { get; private set; }
        public int ApplyRestartCount { get; private set; }

        public event EventHandler<UpdateStatusSnapshot>? StatusChanged;

        public void Emit(UpdateStatusSnapshot snapshot)
        {
            Status = snapshot;
            StatusChanged?.Invoke(this, snapshot);
        }

        public Task CheckForUpdatesAsync(bool isBackgroundCheck = false, CancellationToken cancellationToken = default)
        {
            CheckCallCount++;
            return Task.CompletedTask;
        }

        public Task DownloadUpdatesAsync(CancellationToken cancellationToken = default)
        {
            DownloadCallCount++;
            return Task.CompletedTask;
        }

        public void ApplyUpdatesAndRestart()
        {
            ApplyRestartCount++;
        }
    }

    private sealed class FakeFileAssociationService : IFileAssociationService
    {
        private bool _registered;

        public IReadOnlyList<string> SupportedExtensions => AvioX.Core.Packaging.FileAssociationSpec.SupportedExtensions;

        public bool IsRegistered() => _registered;

        public void Register() => _registered = true;

        public void Unregister() => _registered = false;
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public AppSettings Current { get; private set; } = AppSettings.Default;

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings.Normalize();
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }

        public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            await SaveAsync(AppSettings.Default, cancellationToken);
            return Current;
        }
    }
}
