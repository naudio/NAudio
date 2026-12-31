using System;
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

    private const int NameLength = 4;
    private const int DelayOffset = 21;

    /// <summary>Reads it from a file's Xing or Info frame, or returns null if it isn't there.</summary>
    public static GaplessInfo? Read(XingHeader? header)
    {
        if (header?.Mp3Frame is not { RawData: { } data } frame || header.Frames <= 0)
            return null;
        // The header comes after the side information, whose size depends on the format.
        var isMono = frame.ChannelMode == ChannelMode.Mono;
        var offset = 4 + (frame.MpegVersion == MpegVersion.Version1 ? isMono ? 17 : 32 : isMono ? 9 : 17);
        if (data.Length < offset + 8)
            return null;
        // Its flags say which fields it has: the frame and byte counts, seek table and quality.
        var flags = data[offset + 7];
        offset += 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
        if (data.Length < offset + DelayOffset + 3)
            return null;
        var name = data.AsSpan(offset, NameLength);
        if (!name.SequenceEqual("LAME"u8) && !name.SequenceEqual("Lavc"u8) && !name.SequenceEqual("Lavf"u8))
            return null;
        // Two 12-bit numbers.
        var packed = data.AsSpan(offset + DelayOffset, 3);
        var delay = packed[0] << 4 | packed[1] >> 4;
        var padding = (packed[1] & 0xF) << 8 | packed[2];
        var frames = (long)header.Frames * frame.SampleCount - delay - padding;
        return frames > 0 ? new GaplessInfo(delay + DecoderDelay, frames) : null;
    }
}
