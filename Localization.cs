using System.Globalization;
using System.Resources;

namespace IWA;

// Messages.resx is the Japanese fallback. Localized satellites use Messages.<culture>.resx.
internal static class L
{
    private static readonly ResourceManager Messages = new("IWA.Resources.Messages", typeof(L).Assembly);

    internal static string? Find(string key) => Messages.GetString(key, CultureInfo.CurrentUICulture);

    internal static string Get(string key) =>
        Find(key) ?? throw new MissingManifestResourceException(key);

    internal static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}
