using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Core.Tests.Utils;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Core.Tests.Mp3;

/// <summary>
/// Seeking in a low-bitrate Layer III file has to give the same audio as reading up to that point.
/// A frame's main data can begin up to 511 bytes (255 in MPEG-2) back in earlier frames, so after a
/// seek the decoder must be fed enough earlier frames to have it. The reader used to step back a
/// fixed three frames, which at 32 kbps and below left frames around the target undecodable: NLayer
/// then dropped them (so the audio came out ahead of Position), and ACM and DMO played silence.
/// </summary>
/// <remarks>
/// Uses <see cref="BitReservoirModelDecompressor"/> in place of a real codec, so it runs on every
/// platform. NAudio.Windows.Tests checks the same with the ACM and DMO decoders.
/// </remarks>
[TestFixture]
[Category("UnitTest")]
public class Mp3FileReaderReservoirSeekTests
{
    private const int FrameCount = 120;
    private const int BlockAlign = 4; // the model decodes to 16-bit stereo

    private static Mp3FileReaderBase Open(byte[] mp3, ReservoirDecoderStyle style) =>
        new(new MemoryStream(mp3), format => new BitReservoirModelDecompressor(format, style));

    private static byte[] ReadToEnd(Mp3FileReaderBase reader, int maxBytes = int.MaxValue)
    {
        var output = new MemoryStream();
        var buffer = new byte[4096];
        while (output.Length < maxBytes)
        {
            int read = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes - output.Length));
            if (read == 0) break;
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static IEnumerable<long> SeekTargets(int samplesPerFrame)
    {
        // Every frame boundary near the start, where there is little or no data to warm up from,
        // then part-way into frames further in.
        for (int frame = 0; frame < 30; frame++)
        {
            yield return (long)frame * samplesPerFrame;
            yield return (long)frame * samplesPerFrame + samplesPerFrame / 3;
        }
        for (int frame = 30; frame < FrameCount - 5; frame += 7)
        {
            yield return (long)frame * samplesPerFrame + 101;
        }
    }

    [Test]
    public void SeekGivesTheSameAudioAsAReadFromTheStart(
        [Values(true, false)] bool mpeg1,
        [Values] ReservoirDecoderStyle style)
    {
        int samplesPerFrame = mpeg1 ? 1152 : 576;
        var mp3 = SyntheticMp3.CreateLayer3WithReservoir(mpeg1, FrameCount, mpeg1 ? 480 : 250);
        byte[] sequential;
        using (var reader = Open(mp3, style))
        {
            sequential = ReadToEnd(reader);
        }
        Assert.That(sequential.Length, Is.EqualTo(FrameCount * samplesPerFrame * BlockAlign),
            "A read from the start should decode every frame");
        Assert.That(BitConverter.ToInt16(sequential, (FrameCount - 1) * samplesPerFrame * BlockAlign),
            Is.EqualTo(FrameCount - 1), "Every frame should decode correctly in a read from the start");

        var wrong = new List<long>();
        foreach (long target in SeekTargets(samplesPerFrame))
        {
            // One seek per reader: two quick Position writes count as a scrub and read as silence.
            using var reader = Open(mp3, style);
            reader.Position = target * BlockAlign;
            int length = 3 * samplesPerFrame * BlockAlign;
            var afterSeek = ReadToEnd(reader, length);
            if (afterSeek.Length != length ||
                !afterSeek.AsSpan().SequenceEqual(sequential.AsSpan((int)(target * BlockAlign), length)))
            {
                wrong.Add(target);
            }
        }
        Assert.That(wrong, Is.Empty, "Seeks to these sample positions gave different audio to a read from the start");
    }
}
