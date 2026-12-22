using System.Reflection;

namespace AvioX.App.Services;

public static class ThirdPartyNoticesLoader
{
    public const string ResourceName = "AvioX.App.Resources.THIRD-PARTY-NOTICES.txt";

    public static string Load()
    {
        Assembly assembly = typeof(ThirdPartyNoticesLoader).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return "Third-party license notices could not be loaded.";
        }

        using StreamReader reader = new(stream);
        return reader.ReadToEnd().Trim();
    }
}
