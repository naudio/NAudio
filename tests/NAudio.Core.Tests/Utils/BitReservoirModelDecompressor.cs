using System;
using NAudio.Wave;

namespace NAudio.Core.Tests.Utils;

/// <summary>
/// How <see cref="BitReservoirModelDecompressor"/> mimics a real decoder's output.
/// </summary>
public enum ReservoirDecoderStyle
{
    /// <summary>Returns no samples for a frame whose main data is missing, as NLayer does.</summary>
    DropsUndecodableFrames,
    /// <summary>Returns a frame of silence for a frame whose main data is missing, as DMO does.</summary>
    SilencesUndecodableFrames,
    /// <summary>
    /// Returns nothing for the first frame after creation or <see cref="IMp3FrameDecompressor.Reset"/>,
    /// then that frame and the next together, then one frame at a time, as ACM does.
    /// </summary>
    DelaysFirstFrame,
}

/// <summary>
/// Test-only <see cref="IMp3FrameDecompressor"/> that models the state a Layer III decoder carries
/// from frame to frame, without decoding audio. A frame decodes correctly only if all the main data
/// it reaches back for through <c>main_data_begin</c> has been fed in since the last reset, and the
/// frame before it did too (its overlap is part of this frame's output). Correct frames are stamped
/// with their frame index in the left channel and the sample index in the right; anything else
/// comes out as silence. So the PCM after a seek matches a sequential read only if the reader's
/// warm-up rebuilt the decoder state.
/// </summary>
/// <remarks>Expects frames from <see cref="SyntheticMp3.CreateLayer3WithReservoir"/>, which have no CRC.</remarks>
internal sealed class BitReservoirModelDecompressor : IMp3FrameDecompressor
{
    private readonly ReservoirDecoderStyle style;
    private int reservoirBytes;
    private bool previousFrameHadData;
    private bool awaitingFirstFrame = true;
    private byte[] heldFrame;

    public BitReservoirModelDecompressor(WaveFormat sourceFormat, ReservoirDecoderStyle style)
    {
        this.style = style;
        OutputFormat = new WaveFormat(sourceFormat.SampleRate, 16, 2);
    }

    public WaveFormat OutputFormat { get; }

    public int DecompressFrame(Mp3Frame frame, byte[] dest, int destOffset)
        => DecompressFrame(frame, dest.AsSpan(destOffset));

    public int DecompressFrame(Mp3Frame frame, Span<byte> dest)
    {
        var data = frame.RawData;
        bool mpeg1 = frame.MpegVersion == MpegVersion.Version1;
        bool mono = frame.ChannelMode == ChannelMode.Mono;
        int mainDataBegin = mpeg1 ? (data[4] << 1) | (data[5] >> 7) : data[4];
        int sideInfo = mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);

        bool hasData = mainDataBegin <= reservoirBytes;
        // Before the first frame of the stream, a reset decoder is in exactly the right state.
        bool correct = hasData && (previousFrameHadData || frame.FileOffset == 0);
        previousFrameHadData = hasData;
        reservoirBytes += frame.FrameLength - 4 - sideInfo;

        if (!hasData && style == ReservoirDecoderStyle.DropsUndecodableFrames) return 0;

        int frameBytes = frame.SampleCount * 4;
        var pcm = new byte[frameBytes];
        if (correct)
        {
            short frameIndex = (short)(frame.FileOffset / frame.FrameLength);
            for (int i = 0; i < frame.SampleCount; i++)
            {
                BitConverter.TryWriteBytes(pcm.AsSpan(i * 4), frameIndex);
                BitConverter.TryWriteBytes(pcm.AsSpan(i * 4 + 2), (short)i);
            }
        }

        if (style != ReservoirDecoderStyle.DelaysFirstFrame)
        {
            pcm.CopyTo(dest);
            return frameBytes;
        }
        if (awaitingFirstFrame)
        {
            awaitingFirstFrame = false;
            heldFrame = pcm;
            return 0;
        }
        int written = 0;
        if (heldFrame != null)
        {
            heldFrame.CopyTo(dest);
            written = heldFrame.Length;
            heldFrame = null;
        }
        pcm.CopyTo(dest.Slice(written));
        return written + frameBytes;
    }

    public void Reset()
    {
        reservoirBytes = 0;
        previousFrameHadData = false;
        awaitingFirstFrame = true;
        heldFrame = null;
    }

    public void Dispose() { }
}
