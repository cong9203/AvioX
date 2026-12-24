namespace AvioX.Core.Models;

public enum ResumePlaybackMode
{
    Off = 0,
    Ask = 1,
    Auto = 2
}

public enum EndOfPlaybackAction
{
    PlayNext = 0,
    Pause = 1,
    Repeat = 2
}

public enum RenderingBackend
{
    Wgl = 0,
    Angle = 1,
    D3D11 = 2
}

public enum HardwareDecodingMode
{
    AutoSafe = 0,
    Software = 1
}

public enum HdrToneMapping
{
    Bt2390 = 0,
    Spline = 1,
    Clip = 2
}

public enum ExternalSubtitleAutoLoad
{
    Fuzzy = 0,
    Exact = 1,
    Off = 2
}

public enum AppTheme
{
    Dark = 0,
    Light = 1,
    System = 2
}

public enum GlassTransparencyMode
{
    Off = 0,
    Clear = 1,
    Default = 2,
    Frosted = 3
}

public enum WindowResizeBehavior
{
    KeepCurrentSize = 0,
    FitVideoAspectRatio = 1
}
