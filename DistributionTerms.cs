using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal static class DistributionTerms
{
    internal static string TermsPath(string app)
    {
        return Path.Combine(app, "DistributionLicenses", "DistributionTerms.txt");
    }

    internal static string DefaultReceiptDirectory
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CardWirth REIWA", "DistributionTerms");
        }
    }

    internal static string Fingerprint(string app)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(TermsPath(app)))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    internal static bool IsAccepted(string app, string receiptDirectory)
    {
        string fingerprint = Fingerprint(app);
        string path = Path.Combine(receiptDirectory, fingerprint + ".txt");
        return File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == fingerprint;
    }

    // Only called in response to an explicit agreement by the local user.
    internal static void Accept(string app, string receiptDirectory, string displayedFingerprint)
    {
        if (Fingerprint(app) != displayedFingerprint)
            throw new IOException("利用条件が変更されました。もう一度確認してください。");
        Directory.CreateDirectory(receiptDirectory);
        File.WriteAllText(Path.Combine(receiptDirectory, displayedFingerprint + ".txt"),
            displayedFingerprint, new UTF8Encoding(false));
    }
}
