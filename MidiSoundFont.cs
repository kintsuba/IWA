using MeltySynth;
using System.Buffers.Binary;

namespace IWA;

internal sealed record MidiSoundFont(string? Path, SoundFont? Bank, string? Error)
{
    internal const int SampleRate = 44100;
    private const long MaxSoundFontSize = 256L * 1024 * 1024;
    private static readonly string BundledPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Audio", "Aspirin.sf2");
    private static readonly Lazy<SoundFont> Bundled = new(() => new SoundFont(BundledPath));

    internal static MidiSoundFont Default { get; } = new(null, null, null);
    internal SoundFont ResolvedBank => Bank ?? Bundled.Value;
    internal static bool HasBundledBank => File.Exists(BundledPath);
    internal bool IsAvailable => Bank is not null || HasBundledBank;
    internal string Name => Bank is not null ? System.IO.Path.GetFileName(Path!) :
        HasBundledBank ? "同梱音源（Aspirin）" : "音源未設定";
    internal string? FallbackNotice => !IsAvailable
        ? (Error is null ? "" : Error + " ") + "SoundFontまたはMIDI出力先を指定してください。"
        : Error is null ? null : $"{Error} 同梱音源を使用します。";

    internal static MidiSoundFont Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Default;
        if (!System.IO.Path.IsPathFullyQualified(path) ||
            !string.Equals(System.IO.Path.GetExtension(path), ".sf2", StringComparison.OrdinalIgnoreCase))
            return new(path, null, "SoundFont（.sf2）ファイルを指定してください。");
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length > MaxSoundFontSize)
                return new(path, null, "256 MBを超えるSoundFontは読み込めません。");
            Span<byte> header = stackalloc byte[12];
            input.ReadExactly(header);
            if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("sfbk"u8) ||
                BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]) != input.Length - 8)
                return new(path, null, "SoundFontファイルの形式が正しくありません。");
            input.Position = 0;
            var bank = new SoundFont(input);
            // Check that the bank can create a synthesizer before saving it as a preference.
            _ = new Synthesizer(bank, SampleRate);
            return new(path, bank, null);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException
                                      or System.Security.SecurityException)
        {
            return new(path, null, "指定したSoundFontファイルを開けません。");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A malformed bank can fail at several points in the SoundFont parser.
            // Never include the exception text: it can contain the user's local path.
            return new(path, null, "指定したSoundFontを読み込めません。");
        }
    }
}
