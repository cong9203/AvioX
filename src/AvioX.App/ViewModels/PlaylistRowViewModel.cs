using System.Globalization;

namespace AvioX.App.ViewModels;

public sealed class PlaylistRowViewModel
{
    public PlaylistRowViewModel(int index, string displayName, bool isActive)
    {
        Index = index;
        IndexLabel = (index + 1).ToString("D2", CultureInfo.InvariantCulture);
        DisplayName = displayName;
        IsActive = isActive;
    }

    public int Index { get; }

    public string IndexLabel { get; }

    public string DisplayName { get; }

    public bool IsActive { get; }
}
