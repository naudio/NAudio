using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>
/// The silence that an MP3 encoder added, which LAME and FFmpeg record after the Xing or Info header.
/// Without removing it, there is a gap between the tracks of a continuous album.
/// </summary>
/// <param name="Skip">Frames to drop from the start of what <see cref="Mp3FileReader"/> decodes.</param>
/// <param name="Frames">The length of the original audio.</param>
public readonly record struct GaplessInfo(int Skip, long Frames)
{
    /// <summary>Decoding delays the audio by this much, on top of the encoder's own delay.</summary>
    private const int DecoderDelay = 529;

    /// <summary>Reads it from a file's Xing or Info frame, or returns null if it isn't there.</summary>
    public static GaplessInfo? Read(XingHeader? header)
    {
        if (header is not { Frames: > 0, EncoderDelay: >= 0 })
            return null;
        var frames = (long)header.Frames * header.Mp3Frame.SampleCount - header.EncoderDelay - header.EncoderPadding;
        return frames > 0 ? new GaplessInfo(header.EncoderDelay + DecoderDelay, frames) : null;
    }
}
