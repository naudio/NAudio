using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.SoundFile.Tests;

[TestFixture]
public class SoundFileBitrateModeTests : SoundFileTestBase
{
    [TestCase(44100, 2, 128, true)]
    [TestCase(48000, 1, 192, false)]
    [TestCase(22050, 2, 80, true)]
    [TestCase(8000, 1, 32, true)]
    public void Mp3ConstantBitrateMatchesAudioFrameHeaders(int sampleRate, int channels, int kbps, bool useStream)
    {
        RequireFormat(SoundFileMajorFormat.Mp3);

        // libsndfile 1.2.x maps the compression level to an integer
        // bitrate, with different ranges for MPEG-1, MPEG-2 and MPEG-2.5.
        // Aim inside, rather than at the edge of, its truncation bin.
        int min = sampleRate >= 32000 ? 32 : 8;
        int max = sampleRate >= 32000 ? 320 : sampleRate >= 16000 ? 160 : 64;
        double level = (max - kbps - 0.25) / (max - min);
        var options = new SoundFileWriterOptions
        {
            BitrateMode = SoundFileBitrateMode.Constant,
            CompressionLevel = level
        };

        var frames = EncodeMp3(sampleRate, channels, options, useStream);
        Assert.That(frames.Count, Is.GreaterThan(5));
        var metadata = XingHeader.LoadXingHeader(frames[0]);
        Assert.That(metadata, Is.Not.Null);
        // The metadata frame need not have the same bitrate as the
        // ordinary audio frames. Padding also changes frame byte sizes.
        Assert.Multiple(() =>
        {
            Assert.That(metadata!.Frames, Is.EqualTo(frames.Count - 1));
            Assert.That(frames.Skip(1).All(f => f.BitRate == kbps * 1000), Is.True);
            Assert.That(frames.All(f => f.SampleRate == sampleRate), Is.True);
            Assert.That(frames.All(f => (f.ChannelMode == ChannelMode.Mono ? 1 : 2) == channels), Is.True);
        });
    }

    [TestCase(SoundFileBitrateMode.Average)]
    [TestCase(SoundFileBitrateMode.Variable)]
    public void Mp3AverageAndVariableModeAreDistinct(SoundFileBitrateMode mode)
    {
        RequireFormat(SoundFileMajorFormat.Mp3);
        var frames = EncodeMp3(44100, 2, new SoundFileWriterOptions
        {
            BitrateMode = mode,
            CompressionLevel = 2.0 / 3.0
        }, useStream: true);

        // LAME puts the encoding method in the low nibble of the
        // revision/method byte after the nine-byte encoder version.
        // ABR is method 2; variable modes use one of the VBR methods
        // (method 4 is the current default, not an API requirement).
        var raw = frames[0].RawData!;
        Assert.That(XingHeader.LoadXingHeader(frames[0]), Is.Not.Null);
        const int xingOffset = 36; // MPEG-1 stereo, no CRC
        Assert.That(raw.AsSpan(xingOffset, 4).SequenceEqual("Xing"u8), Is.True);
        int flags = raw[xingOffset + 7];
        int lameOffset = xingOffset + 8 + ((flags & 1) != 0 ? 4 : 0)
            + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0)
            + ((flags & 8) != 0 ? 4 : 0);
        Assert.That(raw.AsSpan(lameOffset, 4).SequenceEqual("LAME"u8), Is.True);
        int actualMethod = raw[lameOffset + 9] & 15;
        Assert.That(actualMethod, mode == SoundFileBitrateMode.Average ? Is.EqualTo(2) : Is.InRange(3, 6));
        Assert.That(frames.Skip(1).Select(f => f.BitRate).Distinct().Count(), Is.GreaterThan(1));
    }

    [Test]
    public void Mp3BitrateModeAloneInitializesCompressionLevel()
    {
        RequireFormat(SoundFileMajorFormat.Mp3);
        var mode = SoundFileBitrateMode.Constant;
        var implicitLevel = EncodeMp3(44100, 2, new SoundFileWriterOptions { BitrateMode = mode }, useStream: true);
        var explicitLevel = EncodeMp3(44100, 2, new SoundFileWriterOptions { BitrateMode = mode, CompressionLevel = 0.5 }, useStream: true);
        Assert.That(implicitLevel.Skip(1).Select(f => f.BitRate), Is.EqualTo(explicitLevel.Skip(1).Select(f => f.BitRate)));
        Assert.That(implicitLevel.Skip(1).Select(f => f.BitRate).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void Mp3ExplicitVariableModeSupportsVbrQuality()
    {
        RequireFormat(SoundFileMajorFormat.Mp3);
        var defaults = EncodeMp3(44100, 2, new SoundFileWriterOptions { VbrQuality = 0.7 }, useStream: true);
        var explicitMode = EncodeMp3(44100, 2, new SoundFileWriterOptions
        {
            BitrateMode = SoundFileBitrateMode.Variable,
            VbrQuality = 0.7
        }, useStream: true);
        Assert.That(explicitMode.Select(f => f.BitRate), Is.EqualTo(defaults.Select(f => f.BitRate)));
        Assert.That(explicitMode.Skip(1).Select(f => f.BitRate).Distinct().Count(), Is.GreaterThan(1));
    }

    [TestCase(SoundFileBitrateMode.Constant)]
    [TestCase(SoundFileBitrateMode.Average)]
    public void NonVariableModeRejectsVbrQuality(SoundFileBitrateMode mode)
    {
        using var stream = new MemoryStream();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        var options = new SoundFileWriterOptions { BitrateMode = mode, VbrQuality = 0.5 };
        Assert.Throws<ArgumentException>(() => new SoundFileWriter(stream, format, SoundFileMajorFormat.Mp3, options));
        Assert.That(stream.Length, Is.Zero);
    }

    [Test]
    public void UnknownBitrateModeIsRejectedBeforeOpening()
    {
        using var stream = new MemoryStream();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        var options = new SoundFileWriterOptions { BitrateMode = (SoundFileBitrateMode)99 };
        Assert.Throws<ArgumentOutOfRangeException>(() => new SoundFileWriter(stream, format, SoundFileMajorFormat.Mp3, options));
        Assert.That(stream.Length, Is.Zero);
    }

    [Test]
    public void UnsupportedBitrateModeThrowsAndLeavesBackingStreamOpen()
    {
        RequireFormat(SoundFileMajorFormat.Flac);
        using var stream = new MemoryStream();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        var options = new SoundFileWriterOptions { BitrateMode = SoundFileBitrateMode.Constant, CompressionLevel = 0.5 };
        var exception = Assert.Throws<SoundFileException>(() =>
            new SoundFileWriter(stream, format, SoundFileMajorFormat.Flac, options));
        Assert.That(exception!.Message, Does.Contain("bitrate mode"));
        // A rejected option aborts construction, but never takes ownership
        // of the caller's stream.
        Assert.That(stream.CanWrite, Is.True);
        stream.SetLength(0);
        stream.Position = 0;
        using (var writer = new SoundFileWriter(stream, format, SoundFileMajorFormat.Wav))
        {
            writer.WriteSamples(new float[32]);
        }
        Assert.That(stream.Length, Is.GreaterThan(0));
    }

    private static List<Mp3Frame> EncodeMp3(int sampleRate, int channels, SoundFileWriterOptions options, bool useStream)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        // A nontrivial deterministic input with distinct channel phases.
        var samples = new float[(sampleRate + 3) * channels];
        for (int i = 0; i < samples.Length; i++)
        {
            double phase = i / channels * 0.23 + i % channels * 0.71;
            samples[i] = (float)(0.5 * Math.Sin(phase) + 0.21 * Math.Sin(i * 0.77));
        }

        if (useStream)
        {
            using var stream = new MemoryStream();
            using (var writer = new SoundFileWriter(stream, format, SoundFileMajorFormat.Mp3, options))
            {
                writer.WriteSamples(samples);
            }
            stream.Position = 0;
            return ReadFrames(stream);
        }

        string path = Path.Combine(Path.GetTempPath(), $"naudio-bitrate-{Guid.NewGuid():N}.mp3");
        try
        {
            using (var writer = new SoundFileWriter(path, format, SoundFileMajorFormat.Mp3, options))
            {
                writer.WriteSamples(samples);
            }
            using var stream = File.OpenRead(path);
            return ReadFrames(stream);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<Mp3Frame> ReadFrames(Stream stream)
    {
        var frames = new List<Mp3Frame>();
        while (Mp3Frame.LoadFromStream(stream) is { } frame)
        {
            if (frames.Count != 0)
            {
                Assert.That(frame.FileOffset, Is.EqualTo(frames[^1].FileOffset + frames[^1].FrameLength));
            }
            frames.Add(frame);
        }
        return frames;
    }
}
