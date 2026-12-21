using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Dmo;
using NAudio.Wave;
using NAudio.Windows.Tests.Utils;
using NUnit.Framework;

namespace NAudio.Windows.Tests.Mp3;

/// <summary>
/// Seeking in a low-bitrate MP3 with the ACM and DMO decoders has to give the same audio as reading
/// up to that point. In a 24 kbps MPEG-2 file a frame's main data reaches back through several
/// earlier frames, further than the three frames the reader used to decode before a seek target, so
/// most seeks played silence and then the wrong audio. NAudio.Core.Tests covers the same with a
/// model decoder.
/// </summary>
[TestFixture]
[Category("IntegrationTest")]
public class Mp3FileReaderLowBitrateSeekTests
{
    private const int SampleRate = 24000;
    private const int SamplesPerFrame = 576; // MPEG-2 Layer III
    private const int BlockAlign = 2; // 16-bit mono
    private static string mp3File;

    [OneTimeSetUp]
    public void CreateFile() =>
        mp3File = TestFileBuilder.CreateSweepMp3File(3, SampleRate, 1, 8000, "LowBitrateSweep.mp3");

    [OneTimeTearDown]
    public void DeleteFile() => File.Delete(mp3File);

    private static readonly Dictionary<string, Mp3FileReaderBase.FrameDecompressorBuilder> Decoders = new()
    {
        ["ACM"] = format => new AcmMp3FrameDecompressor(format),
        ["DMO"] = format => new DmoMp3FrameDecompressor(format),
    };

    private static byte[] Read(WaveStream reader, int maxBytes = int.MaxValue)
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

    private static int FrameCount()
    {
        using var stream = File.OpenRead(mp3File);
        int frames = 0;
        while (Mp3Frame.LoadFromStream(stream, readData: false) != null) frames++;
        return frames;
    }

    [TestCase("ACM")]
    [TestCase("DMO")]
    public void SeekGivesTheSameAudioAsAReadFromTheStart(string decoder)
    {
        byte[] sequential;
        using (var reader = new Mp3FileReaderBase(mp3File, Decoders[decoder]))
        {
            Assert.That(reader.Mp3WaveFormat.SampleRate, Is.EqualTo(SampleRate));
            sequential = Read(reader);
        }

        int length = 2000 * BlockAlign;
        var wrong = new List<long>();
        int seeks = 0;
        for (long target = 0; (target * BlockAlign) + length <= sequential.Length; target += 397)
        {
            seeks++;
            // One seek per reader: two quick Position writes count as a scrub and read as silence.
            using var reader = new Mp3FileReaderBase(mp3File, Decoders[decoder]);
            reader.Position = target * BlockAlign;
            var afterSeek = Read(reader, length);
            if (afterSeek.Length != length ||
                !afterSeek.AsSpan().SequenceEqual(sequential.AsSpan((int)(target * BlockAlign), length)))
            {
                wrong.Add(target);
            }
        }
        Assert.That(seeks, Is.GreaterThan(100));
        Assert.That(wrong, Is.Empty, $"{decoder}: seeks to these sample positions gave different audio to a read from the start");
    }

    /// <summary>
    /// The DMO decoder holds back 528 samples whenever it starts, so its output used to run short
    /// of the frames decoded and lag the ACM decoder's by that much. It now begins with that much
    /// silence instead, so both decode a frame's worth of samples for every frame.
    /// </summary>
    [TestCase("ACM")]
    [TestCase("DMO")]
    public void ReadFromTheStartDecodesEveryFrame(string decoder)
    {
        using var reader = new Mp3FileReaderBase(mp3File, Decoders[decoder]);
        Assert.That(Read(reader).Length, Is.EqualTo(FrameCount() * SamplesPerFrame * BlockAlign));
    }
}
