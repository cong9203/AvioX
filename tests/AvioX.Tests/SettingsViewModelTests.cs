using AvioX.App.ViewModels;
using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using Xunit;

namespace AvioX.Tests;

public sealed class SettingsViewModelTests
{
    [Fact]
    public async Task AllTwentyThreePropertiesLoadEditAndPersistCleanly()
    {
        InMemorySettingsStore store = new();
        SettingsViewModel vm = new(store);

        // Edit AppSettings properties
        vm.ResumePlayback = ResumePlaybackMode.Off;
        vm.AutoLoadFolderToPlaylist = false;
        vm.SeekStepSeconds = 15;
        vm.EndOfPlaybackAction = EndOfPlaybackAction.Repeat;
        vm.PauseOnMinimize = false;
        vm.SmartAutoPause = false;

        vm.HardwareDecodingMode = HardwareDecodingMode.Software;
        vm.HdrToneMapping = HdrToneMapping.Spline;
        vm.HdrComputePeak = false;
        vm.PreferredAudioLanguages = "jpn,eng";
        vm.VolumeBoostEnabled = true;
        vm.EnableStableVolume = true;

        vm.PreferredSubtitleLanguages = "vie,eng";
        vm.ExternalSubtitleAutoLoad = ExternalSubtitleAutoLoad.Exact;
        vm.SubtitleFontFamily = "Segoe UI";
        vm.SubtitleFontScalePercent = 120;
        vm.SubtitleVerticalMarginPercent = 12;

        vm.AppTheme = AppTheme.Light;
        vm.GlassTransparency = GlassTransparencyMode.Frosted;
        vm.ControlsAutoHideSeconds = 4.0;
        vm.ShowChapterMarkers = false;
        vm.WindowResizeBehavior = WindowResizeBehavior.FitVideoAspectRatio;

        vm.ShowSpeedBadge = false;
        vm.ShowResolutionBadge = false;
        vm.ShowHdrBadge = false;
        vm.AutoCheckForUpdates = false;

        await vm.CommitTextSettingsAsync(TestContext.Current.CancellationToken);

        AppSettings saved = store.Current;
        Assert.Equal(ResumePlaybackMode.Off, saved.ResumePlayback);
        Assert.Equal(0, vm.ResumePlaybackIndex);
        Assert.False(saved.AutoLoadFolderToPlaylist);
        Assert.Equal(15, saved.SeekStepSeconds);
        Assert.Equal(EndOfPlaybackAction.Repeat, saved.EndOfPlaybackAction);
        Assert.False(saved.PauseOnMinimize);
        Assert.False(saved.SmartAutoPause);

        Assert.Equal(RenderingBackend.D3D11, saved.RenderingBackend);
        Assert.Equal(HardwareDecodingMode.Software, saved.HardwareDecodingMode);
        Assert.Equal(HdrToneMapping.Spline, saved.HdrToneMapping);
        Assert.False(saved.HdrComputePeak);
        Assert.Equal("jpn,eng", saved.PreferredAudioLanguages);
        Assert.True(saved.VolumeBoostEnabled);
        Assert.Equal(150, saved.EffectiveMaxVolumePercent);
        Assert.True(saved.EnableStableVolume);

        Assert.Equal("vie,eng", saved.PreferredSubtitleLanguages);
        Assert.Equal(ExternalSubtitleAutoLoad.Exact, saved.ExternalSubtitleAutoLoad);
        Assert.Equal("Segoe UI", saved.SubtitleFontFamily);
        Assert.Equal(120, saved.SubtitleFontScalePercent);
        Assert.Equal(12, saved.SubtitleVerticalMarginPercent);

        Assert.Equal(AppTheme.Light, saved.AppTheme);
        Assert.Equal(GlassTransparencyMode.Frosted, saved.GlassTransparency);
        Assert.True(vm.IsTransparencyFrosted);
        Assert.False(vm.IsTransparencyDefault);
        Assert.Equal(4.0, saved.ControlsAutoHideSeconds);
        Assert.False(saved.ShowChapterMarkers);
        Assert.Equal(WindowResizeBehavior.FitVideoAspectRatio, saved.WindowResizeBehavior);

        Assert.False(saved.ShowSpeedBadge);
        Assert.False(saved.ShowResolutionBadge);
        Assert.False(saved.ShowHdrBadge);
        Assert.False(saved.AutoCheckForUpdates);

        vm.GlassTransparency = GlassTransparencyMode.Clear;
        Assert.True(vm.IsTransparencyClear);
        Assert.False(vm.IsTransparencyFrosted);
    }

    [Fact]
    public async Task StepperBoundsClampAndResetRestoresDefaults()
    {
        InMemorySettingsStore store = new();
        SettingsViewModel vm = new(store);

        vm.StepSubtitleFontScale(500);
        Assert.Equal(AppSettings.MaxSubtitleFontScalePercent, vm.SubtitleFontScalePercent);

        vm.StepSubtitleFontScale(-500);
        Assert.Equal(AppSettings.MinSubtitleFontScalePercent, vm.SubtitleFontScalePercent);

        vm.StepSubtitleVerticalMargin(100);
        Assert.Equal(AppSettings.MaxSubtitleVerticalMarginPercent, vm.SubtitleVerticalMarginPercent);

        vm.StepSubtitleVerticalMargin(-100);
        Assert.Equal(AppSettings.MinSubtitleVerticalMarginPercent, vm.SubtitleVerticalMarginPercent);

        vm.AppTheme = AppTheme.Light;
        vm.VolumeBoostEnabled = true;
        vm.EnableStableVolume = true;
        vm.ShowSpeedBadge = false;
        vm.ShowResolutionBadge = false;
        vm.ShowHdrBadge = false;
        vm.AutoCheckForUpdates = false;
        await vm.ResetToDefaultsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(AppSettings.Default, store.Current);
        Assert.Equal(ResumePlaybackMode.Ask, vm.ResumePlayback);
        Assert.Equal(1, vm.ResumePlaybackIndex);
        Assert.True(vm.SmartAutoPause);
        Assert.Equal(AppTheme.Dark, vm.AppTheme);
        Assert.False(vm.VolumeBoostEnabled);
        Assert.False(vm.EnableStableVolume);
        Assert.Equal(100, vm.SubtitleFontScalePercent);
        Assert.Equal(5, vm.SubtitleVerticalMarginPercent);
        Assert.True(vm.ShowSpeedBadge);
        Assert.True(vm.ShowResolutionBadge);
        Assert.True(vm.ShowHdrBadge);
        Assert.True(vm.AutoCheckForUpdates);
        Assert.False(vm.IsResetConfirmationVisible);
    }

    [Fact]
    public void ShortcutsListIsPopulatedWithNonEmptyKeyAndActionEntries()
    {
        InMemorySettingsStore store = new();
        SettingsViewModel vm = new(store);

        Assert.NotEmpty(vm.Shortcuts);
        Assert.True(vm.Shortcuts.Count >= 10);
        Assert.All(vm.Shortcuts, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Keys));
            Assert.False(string.IsNullOrWhiteSpace(entry.Action));
        });
    }

    [Theory]
    [InlineData(0, true, false, false, false, false, "General")]
    [InlineData(1, false, true, false, false, false, "Video & HDR")]
    [InlineData(2, false, false, true, false, false, "Audio & Subtitles")]
    [InlineData(3, false, false, false, true, false, "Shortcuts")]
    [InlineData(4, false, false, false, false, true, "About")]
    public void FiveSidebarTabsToggleMutuallyExclusively(
        int tabIndex,
        bool expectedGeneral,
        bool expectedVideo,
        bool expectedAudioSubtitles,
        bool expectedShortcuts,
        bool expectedAbout,
        string expectedTitle)
    {
        InMemorySettingsStore store = new();
        SettingsViewModel vm = new(store)
        {
            SelectedTabIndex = tabIndex
        };

        Assert.Equal(expectedGeneral, vm.IsTabGeneral);
        Assert.Equal(expectedVideo, vm.IsTabVideo);
        Assert.Equal(expectedAudioSubtitles, vm.IsTabAudioSubtitles);
        Assert.Equal(expectedShortcuts, vm.IsTabShortcuts);
        Assert.Equal(expectedAbout, vm.IsTabAbout);
        Assert.Equal(expectedTitle, vm.ActiveTabTitle);
    }

    [Fact]
    public void AboutMetadataRefreshesLibMpvVersionGeneratesReleaseNotesUrlAndTogglesLicensesViewer()
    {
        InMemorySettingsStore store = new();
        StubMediaEngine engine = new();

        using SettingsViewModel vm = new(store, mediaEngine: engine);

        Assert.Equal("0.4.0", vm.AppVersion);
        Assert.Equal("https://github.com/cong9203/AvioX", vm.GitHubRepoUrl);
        Assert.Equal("https://github.com/cong9203/AvioX/releases/tag/v0.4.0", vm.ReleaseNotesUrl);
        Assert.Equal("libmpv: unavailable", vm.LibMpvBadgeLabel);
        Assert.Equal(".NET 11", vm.DotNetBadgeLabel);
        Assert.Equal("C# 15", vm.CSharpBadgeLabel);
        Assert.Equal("Avalonia 12.2", vm.AvaloniaBadgeLabel);
        Assert.False(vm.HasUpdateStatusMessage);

        // Simulate late OpenGL libmpv initialization after DI construction
        engine.EngineVersion = "0.39.0";
        vm.RefreshRuntimeInfo();
        Assert.Equal("libmpv: 0.39.0", vm.LibMpvBadgeLabel);

        // Third-Party Licenses viewer open/close & tab-switch reset
        vm.SelectedTabIndex = 4;
        Assert.False(vm.IsLicensesViewerOpen);
        vm.OpenLicensesViewer();
        Assert.True(vm.IsLicensesViewerOpen);
        Assert.Contains("Inter", vm.ThirdPartyNoticesText, StringComparison.Ordinal);
        Assert.Contains("Phosphor Icons", vm.ThirdPartyNoticesText, StringComparison.Ordinal);
        Assert.DoesNotContain("Material.Icons", vm.ThirdPartyNoticesText, StringComparison.Ordinal);
        Assert.DoesNotContain("LiquidGlassAvaloniaUI", vm.ThirdPartyNoticesText, StringComparison.Ordinal);

        vm.SelectedTabIndex = 0;
        Assert.False(vm.IsLicensesViewerOpen);

        vm.OpenLicensesViewer();
        vm.CloseLicensesViewer();
        Assert.False(vm.IsLicensesViewerOpen);
    }

    [Theory]
    [InlineData(RenderingBackend.D3D11)]
    [InlineData(RenderingBackend.Angle)]
    public async Task SavingUnrelatedSettingsPreservesConfiguredRenderingBackend(RenderingBackend configuredBackend)
    {
        InMemorySettingsStore store = new(AppSettings.Default with { RenderingBackend = configuredBackend });
        SettingsViewModel vm = new(store)
        {
            SeekStepSeconds = 10
        };

        await vm.SaveCurrentAsync(TestContext.Current.CancellationToken);

        Assert.Equal(configuredBackend, store.Current.RenderingBackend);
        Assert.Equal(10, store.Current.SeekStepSeconds);
    }

    private sealed class StubMediaEngine : IMediaEngine
    {
        public PlaybackState State => PlaybackState.Idle;
        public IMediaSource? CurrentSource => null;
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.Zero;
        public double Volume => 100.0;
        public bool IsMuted => false;
        public double Speed => 1.0;
        public (int Width, int Height) VideoSize => (0, 0);
        public int VideoWidth => 0;
        public int VideoHeight => 0;
        public bool IsHdrContent => false;
        public string? MediaTitle => null;
        public bool IsHardwareDecodingActive => false;
        public string? EngineVersion { get; set; }
        public bool IsSubtitleVisible => true;
        public IReadOnlyList<MediaTrack> Tracks => Array.Empty<MediaTrack>();
        public IReadOnlyList<ChapterInfo> Chapters => Array.Empty<ChapterInfo>();

        public event EventHandler<PlaybackState>? StateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? PositionChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? DurationChanged { add { } remove { } }
        public event EventHandler<double>? VolumeChanged { add { } remove { } }
        public event EventHandler<bool>? MuteChanged { add { } remove { } }
        public event EventHandler<double>? SpeedChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<MediaTrack>>? TracksChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<ChapterInfo>>? ChaptersChanged { add { } remove { } }
        public event EventHandler<(int Width, int Height)>? VideoSizeChanged { add { } remove { } }
        public event EventHandler? VideoInfoChanged { add { } remove { } }
        public event EventHandler<string?>? MediaTitleChanged { add { } remove { } }
        public event EventHandler<bool>? HardwareDecodingChanged { add { } remove { } }
        public event EventHandler<bool>? SubtitleVisibilityChanged { add { } remove { } }
        public event EventHandler<string>? PlaybackError { add { } remove { } }

        public Task LoadAsync(IMediaSource source, TimeSpan? startPosition = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PlayAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task PauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetVolumeAsync(double volumePercent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetMutedAsync(bool isMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSpeedAsync(double speed, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectTrackAsync(TrackType trackType, int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task AddExternalSubtitleAsync(string filePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleScaleAsync(double scale, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitlePositionAsync(int position, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAbLoopAsync(TimeSpan? pointA, TimeSpan? pointB, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StepFrameAsync(bool forward, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetVideoTransformAsync(VideoTransformState transform, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SelectSecondarySubtitleTrackAsync(int? trackId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleVisibilityAsync(bool isVisible, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioDelayAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetSubtitleMarginYAsync(int marginY, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ApplySettingsAsync(AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public PlaybackStatsSnapshot? GetPlaybackStats() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public InMemorySettingsStore(AppSettings? initial = null)
        {
            Current = (initial ?? AppSettings.Default).Normalize();
        }

        public AppSettings Current { get; private set; }

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Current);
        }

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
