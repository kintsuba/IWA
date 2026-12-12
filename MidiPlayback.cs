using MeltySynth;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;

namespace IWA;

internal static class MidiPlayback
{
    private const int SampleRate = 44100;
    private const int BlockSize = 882;
    private static SoundFont? _soundFont;

    internal static MediaSource? Open(Stream input, int loopCount)
    {
        // MCI also accepted RIFF-wrapped standard MIDI files.
        var midi = ReadMidi(input);
        if (midi.Length <= TimeSpan.Zero) return null;
        _soundFont ??= new SoundFont(Path.Combine(AppContext.BaseDirectory, "Audio", "Aspirin.sf2"));
        var sequencer = new MidiFileSequencer(new Synthesizer(_soundFont, SampleRate));
        bool loop = loopCount == 0;
        sequencer.Play(midi, loop);

        var format = AudioEncodingProperties.CreatePcm(SampleRate, 2, 16);
        var source = new MediaStreamSource(new AudioStreamDescriptor(format))
        {
            BufferTime = TimeSpan.FromMilliseconds(100)
        };
        long frames = 0;
        long sequenceFrames = (long)Math.Ceiling(midi.Length.TotalSeconds * SampleRate);
        long nextRepeat = sequenceFrames;
        int repeats = loopCount - 1;
        long duration = sequenceFrames * loopCount + SampleRate / 5;
        var left = new float[BlockSize];
        var right = new float[BlockSize];
        source.SampleRequested += (sender, args) =>
        {
            if (!loop && repeats > 0 && frames == nextRepeat)
            {
                sequencer.Play(midi, false);
                repeats--;
                nextRepeat += sequenceFrames;
            }
            long end = repeats > 0 ? nextRepeat : duration;
            int count = loop ? BlockSize : (int)Math.Min(BlockSize, end - frames);
            if (count == 0) return;
            try
            {
                sequencer.Render(left.AsSpan(0, count), right.AsSpan(0, count));
                var buffer = new byte[count * 4];
                var pcm = MemoryMarshal.Cast<byte, short>(buffer.AsSpan());
                for (int i = 0; i < count; i++)
                {
                    pcm[2 * i] = ToPcm(left[i]);
                    pcm[2 * i + 1] = ToPcm(right[i]);
                }
                var time = Timestamp(frames);
                frames += count;
                var sample = MediaStreamSample.CreateFromBuffer(buffer.AsBuffer(), time);
                sample.Duration = Timestamp(frames) - time;
                args.Request.Sample = sample;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning("MIDI rendering failed: {0}", error);
                sender.NotifyError(MediaStreamSourceErrorStatus.Other);
            }
        };
        return MediaSource.CreateFromMediaStreamSource(source);
    }

    private static short ToPcm(float sample) => (short)Math.Clamp(sample * 32768, short.MinValue, short.MaxValue);

    private static TimeSpan Timestamp(long frames) => TimeSpan.FromTicks(frames * TimeSpan.TicksPerSecond / SampleRate);

    private static MidiFile ReadMidi(Stream input)
    {
        using var reader = new BinaryReader(input, System.Text.Encoding.ASCII, leaveOpen: true);
        if (reader.ReadUInt32() != 0x46464952) // RIFF
        {
            input.Position = 0;
            return new MidiFile(input);
        }
        long end = 8L + reader.ReadUInt32();
        if (end > input.Length || reader.ReadUInt32() != 0x44494D52) // RMID
            throw new InvalidDataException("Invalid RIFF MIDI.");
        while (input.Position + 8 <= end)
        {
            uint chunk = reader.ReadUInt32();
            uint length = reader.ReadUInt32();
            long next = input.Position + length + (length & 1);
            if (next > end) break;
            if (chunk == 0x61746164) // data
            {
                using var midi = new MemoryStream(reader.ReadBytes(checked((int)length)));
                return new MidiFile(midi);
            }
            input.Position = next;
        }
        throw new InvalidDataException("RIFF MIDI data is missing.");
    }
}
