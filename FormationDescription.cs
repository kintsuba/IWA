using System.Text;

namespace IWA;

// Only collapse descriptions that match the engine's original generation exactly.
internal static class FormationDescription
{
    internal static bool IsGenerated(string? description, string? aptitude, string[]? traits)
    {
        if (description is null || string.IsNullOrEmpty(aptitude) || traits is null) return false;
        var expected = new StringBuilder().Append('　', 8).Append(aptitude);
        for (int i = 0; i < traits.Length; i++)
        {
            if (i == 0) expected.Append("\n\n");
            else if (i % 3 == 0) expected.Append('\n');
            else expected.Append('　', Math.Max(1, 7 - traits[i - 1].EnumerateRunes().Count()));
            expected.Append(traits[i]);
        }
        return description.ReplaceLineEndings("\n") == expected.ToString();
    }

    internal static string TraitsOnly(string description)
    {
        string normalized = description.ReplaceLineEndings("\n");
        int start = normalized.IndexOf("\n\n", StringComparison.Ordinal);
        return start < 0 ? "" : normalized[(start + 2)..];
    }
}
