using AvioX.Core.Abstractions;
using AvioX.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvioX.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;

    [ObservableProperty]
    private string _windowTitle = "AvioX";

    [ObservableProperty]
    private bool _isLiveBlurEnabled;

    [ObservableProperty]
    private bool _isMaximized;

    [ObservableProperty]
    private string _activeBackendLabel;

    public MainWindowViewModel(ISettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _isLiveBlurEnabled = _settingsStore.Current.EnableLiveBlur;
        _activeBackendLabel = App.ActiveRenderingBackend == RenderingBackend.Angle ? "ANGLE" : "WGL";
    }

    public string IdleHeadline { get; } = "AvioX";

    public string IdleSubtitle { get; } = "Drop a video file here or press Ctrl+O to play";
}
