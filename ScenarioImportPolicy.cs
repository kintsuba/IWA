using Windows.ApplicationModel.DataTransfer;

namespace IWA;

// Classify data types and local file names without resolving URLs, reading
// dragged text or opening the source. Only RE inspects or imports files.
internal static class ScenarioImportPolicy
{
    internal const int BatchLimit = 10;

    internal static string? DropRejection(DataPackageView data) => DropRejection(
        data.Contains(StandardDataFormats.StorageItems),
        data.Contains(StandardDataFormats.WebLink) || data.Contains(StandardDataFormats.ApplicationLink) ||
        data.Contains(StandardDataFormats.Uri) || data.Contains(StandardDataFormats.Text) ||
        data.Contains(StandardDataFormats.Html));

    internal static string? DropRejection(bool storageItems, bool linkOrText) =>
        storageItems ? null : linkOrText ? "Error.ImportWebLink" : "Error.ImportDropUnsupported";

    internal static string? ItemRejection(string path, bool folder, bool local)
    {
        if (!local) return "Error.ImportNotLocal";
        if (folder) return null;
        string name = Path.GetFileName(path);
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext is ".url" or ".website" or ".webloc") return "Error.ImportWebLink";
        if (ext is ".zip" or ".wsn" or ".cab" or ".lzh" or ".lha" or ".7z") return null;
        if (name.Equals("Summary.wsm", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Summary.xml", StringComparison.OrdinalIgnoreCase)) return null;
        return "Engine.scenario.unsupported_input";
    }
}
