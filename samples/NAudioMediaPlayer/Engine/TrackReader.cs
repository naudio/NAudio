using System;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads any file as stereo, without any silence that its encoder added.</summary>
public sealed class TrackReader : IDisposable
{
    private readonly GaplessInfo? gapless;
    private readonly Func<WaveStream>? reopen;
    private WaveStream stream;
    private ISampleProvider stereo;
    private long position;
    private bool mustSeek;
    private bool hasSeeked;

    /// <param name="stream">The file, which this will dispose.</param>
    /// <param name="gapless">What to leave out.</param>
    /// <param name="reopen">
    /// Opens the file again, for a stream that can't be moved twice. <see cref="Mp3FileReader"/> takes two moves close
    /// together to be somebody dragging a slider, and returns silence for a moment. Decoding ahead, that could be minutes of it.
    /// </param>
    public TrackReader(WaveStream stream, GaplessInfo? gapless = null, Func<WaveStream>? reopen = null)
    {
        this.stream = stream;
        this.gapless = gapless;
        this.reopen = reopen;
        stereo = MakeStereo(stream);
        Duration = gapless is { } info ? TimeSpan.FromSeconds((double)info.Frames / SampleRate) : stream.TotalTime;
        mustSeek = gapless != null;
    }

    public int SampleRate => stereo.WaveFormat.SampleRate;

    public TimeSpan Duration { get; }

    /// <summary>Reads interleaved stereo. It returns 0 only at the end.</summary>
    public int Read(Span<float> buffer)
    {
        if (mustSeek)
            Move();
        if (gapless is { } info)
            buffer = buffer[..(int)Math.Min(buffer.Length, (info.Frames - position) * 2)];
        var read = buffer.IsEmpty ? 0 : stereo.Read(buffer);
        position += read / 2;
        return read;
    }

    /// <summary>Chooses where the next read starts.</summary>
    public void Seek(TimeSpan time)
    {
        position = (long)Math.Round(Math.Clamp(time.TotalSeconds, 0, Duration.TotalSeconds) * SampleRate);
        mustSeek = true;
    }

    public void Dispose() => stream.Dispose();

    private void Move()
    {
        if (hasSeeked && reopen != null)
        {
            stream.Dispose();
            stream = reopen();
            stereo = MakeStereo(stream);
        }
        mustSeek = false;
        hasSeeked = true;
        var frame = position + (gapless?.Skip ?? 0);
        stream.Position = Math.Min(frame * stream.WaveFormat.BlockAlign, stream.Length);
    }

    private static ISampleProvider MakeStereo(WaveStream stream)
    {
        var source = stream.ToSampleProvider();
        var channels = source.WaveFormat.Channels;
        return channels == 2 ? source : new ChannelMixerSampleProvider(source, MakeMix(channels));
    }

    private static float[,] MakeMix(int channels)
    {
        if (channels == 1)
            return new float[,] { { 1, 1 } };
        // The usual surround order: front left and right, centre, bass, then left and right pairs. The bass channel is
        // left out, as is normal. The levels add up to 1 so that it can't clip.
        const float side = 0.7071f;
        var mix = new float[channels, 2];
        float total = 0;
        for (var i = 0; i < channels; i++)
        {
            var isMiddle = channels is 3 or >= 5 && i == 2;
            var level = i < 2 ? 1 : channels >= 6 && i == 3 ? 0 : side;
            if (isMiddle || i % 2 == (channels == 5 && i > 2 ? 1 : 0))
                mix[i, 0] = level;
            if (isMiddle || i % 2 == (channels == 5 && i > 2 ? 0 : 1))
                mix[i, 1] = level;
            total += mix[i, 0];
        }
        for (var i = 0; i < channels; i++)
        {
            mix[i, 0] /= total;
            mix[i, 1] /= total;
        }
        return mix;
    }
}
