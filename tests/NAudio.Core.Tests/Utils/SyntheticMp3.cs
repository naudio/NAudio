using System;

namespace NAudio.Core.Tests.Utils;

/// <summary>
/// Generates valid MPEG-1 Layer III frame bytes in memory: 96 kbps, 44.1 kHz, stereo,
/// no padding, no CRC. Frame headers parse cleanly via <c>NAudio.Wave.Mp3Frame</c>;
/// the audio payload is zero-filled. Used by tests that exercise
/// <c>Mp3FileReaderBase</c> reposition / TOC / length logic without invoking a real
/// codec or MediaFoundation encoder. See acm-av-investigation.md for context.
/// </summary>
internal static class SyntheticMp3
{
    // MPEG-1 Layer III, 96 kbps, 44.1 kHz, stereo:
    //   sync 0xFFF, version 11, layer 01, protection bit 1 (no CRC) → bytes 0..1 = 0xFF, 0xFB
    //   bitrate index 0111 (= 96 kbps), samplerate 00 (= 44.1 kHz), padding 0, private 0 → byte 2 = 0x70
    //   channel mode 00 (= stereo), mode-ext 00, copyright 0, original 0, emphasis 00 → byte 3 = 0x00
    // Frame size = floor(144 * bitrate / samplerate) = floor(144 * 96000 / 44100) = 313 bytes (no padding).
    // 1152 samples / 44100 Hz ≈ 26.12 ms per frame.
    /// <summary>Bytes per frame in the generated stream — lets tests map file offsets to frame ordinals.</summary>
    public const int FrameSize = 313;
    public const int SamplesPerFrame = 1152;
    public const int SampleRate = 44100;
    public const int Channels = 2;
    public const int BitRate = 96000;

    public static int FramesForSeconds(double seconds) =>
        (int)Math.Round(seconds * SampleRate / SamplesPerFrame);

    /// <summary>Bytes of a synthetic CBR MP3 with <paramref name="seconds"/> of duration.</summary>
    public static byte[] CreateBytes(double seconds) =>
        CreateFrames(FramesForSeconds(seconds));

    public static byte[] CreateFrames(int frameCount)
    {
        byte[] bytes = new byte[frameCount * FrameSize];
        for (int i = 0; i < frameCount; i++)
        {
            int o = i * FrameSize;
            bytes[o + 0] = 0xFF;
            bytes[o + 1] = 0xFB;
            bytes[o + 2] = 0x70;
            bytes[o + 3] = 0x00;
            // bytes 4..312 are zero (side-info + audio data)
        }
        return bytes;
    }

    /// <summary>
    /// Bytes of a low-bitrate Layer III stream whose frames lean on the bit reservoir: each frame's
    /// <c>main_data_begin</c> reaches back <paramref name="mainDataBegin"/> bytes, or as far as there
    /// is data before it at the start. The rest of each frame is zero, so it only suits
    /// <see cref="BitReservoirModelDecompressor"/>.
    /// </summary>
    /// <param name="mpeg1">
    /// True for MPEG-1 48 kHz stereo at 32 kbps (96-byte frames of 1152 samples, 60 bytes of main
    /// data each), false for MPEG-2 24 kHz mono at 8 kbps (24-byte frames of 576 samples, 11 bytes
    /// of main data each).
    /// </param>
    /// <param name="frameCount">Number of frames to generate.</param>
    /// <param name="mainDataBegin">How far back, in bytes, each frame's main data begins.</param>
    public static byte[] CreateLayer3WithReservoir(bool mpeg1, int frameCount, int mainDataBegin)
    {
        // MPEG-1: FF FB = version 1, layer III, no CRC; 0x14 = 32 kbps, 48 kHz; 0x00 = stereo.
        // MPEG-2: FF F3 = version 2, layer III, no CRC; 0x14 = 8 kbps, 24 kHz; 0xC0 = mono.
        int frameSize = mpeg1 ? 96 : 24;
        int mainDataPerFrame = mpeg1 ? 96 - 4 - 32 : 24 - 4 - 9;
        byte[] bytes = new byte[frameCount * frameSize];
        for (int i = 0; i < frameCount; i++)
        {
            int o = i * frameSize;
            bytes[o + 0] = 0xFF;
            bytes[o + 1] = (byte)(mpeg1 ? 0xFB : 0xF3);
            bytes[o + 2] = 0x14;
            bytes[o + 3] = (byte)(mpeg1 ? 0x00 : 0xC0);
            int begin = Math.Min(mainDataBegin, i * mainDataPerFrame);
            if (mpeg1)
            {
                bytes[o + 4] = (byte)(begin >> 1);
                bytes[o + 5] = (byte)((begin & 1) << 7);
            }
            else
            {
                bytes[o + 4] = (byte)begin;
            }
        }
        return bytes;
    }

    /// <summary>
    /// Bytes of a synthetic MP3 with an injected Xing/Info tag in the first frame's
    /// payload. The reader sees the tag, treats it as a non-audio frame, and reads
    /// <c>frames</c> as the exact frame count for length calculation.
    /// </summary>
    public static byte[] CreateBytesWithInfoHeader(double audioSeconds)
    {
        int audioFrames = FramesForSeconds(audioSeconds);
        // The Info-tag frame is itself a valid (silent) frame, prepended to the audio.
        byte[] bytes = CreateFrames(audioFrames + 1);
        // Xing/Info offset within frame for MPEG-1 stereo: 32 (side-info) + 4 (header) = 36.
        int xingOffset = 36;
        // "Info" signature
        bytes[xingOffset + 0] = (byte)'I';
        bytes[xingOffset + 1] = (byte)'n';
        bytes[xingOffset + 2] = (byte)'f';
        bytes[xingOffset + 3] = (byte)'o';
        // Flags: 0x00000001 = Frames present
        bytes[xingOffset + 4] = 0x00;
        bytes[xingOffset + 5] = 0x00;
        bytes[xingOffset + 6] = 0x00;
        bytes[xingOffset + 7] = 0x01;
        // Audio frame count, big-endian (the audio frames following the Info frame)
        bytes[xingOffset + 8] = (byte)((audioFrames >> 24) & 0xFF);
        bytes[xingOffset + 9] = (byte)((audioFrames >> 16) & 0xFF);
        bytes[xingOffset + 10] = (byte)((audioFrames >> 8) & 0xFF);
        bytes[xingOffset + 11] = (byte)(audioFrames & 0xFF);
        return bytes;
    }
}
