using System;
using System.IO;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class FormatTests : IDisposable
{
    private const int OpusRate = 48000;
    private const int OpusFrames = OpusRate * 5 + 123;
    private const int EncoderDelay = 312;

    private readonly TestAudio files = new();

    public void Dispose() => files.Dispose();

    [TestCase("sweep-1.mp3", 0, TestAudio.SweepSplit)]
    [TestCase("sweep-2.mp3", TestAudio.SweepSplit, TestAudio.SweepEnd)]
    [Platform("Win")]
    public void Mp3FilesHaveTheirPaddingRemoved(string file, int start, int end)
    {
        using var reader = AudioFiles.Open(TestAudio.TestFile(file));
        var audio = TestAudio.ReadAll(reader);
        Assert.That(audio, Has.Length.EqualTo(end - start));
        Assert.That(reader.Duration.TotalSeconds, Is.EqualTo((double)(end - start) / TestAudio.Rate).Within(1e-6));
        Assert.That(TestAudio.Difference(audio, i => TestAudio.Sweep(start + i)), Is.LessThan(0.02));

        // The same again after seeking.
        reader.Seek(TimeSpan.FromSeconds(0.25));
        var rest = TestAudio.ReadAll(reader);
        Assert.That(rest, Has.Length.EqualTo(end - start - TestAudio.Rate / 4));
        Assert.That(TestAudio.Difference(rest, i => TestAudio.Sweep(start + TestAudio.Rate / 4 + i)), Is.LessThan(0.02));
    }

    [Test]
    [Platform("Win")]
    public void MonoMp3FilesHaveTheirPaddingRemovedToo()
    {
        using var reader = AudioFiles.Open(TestAudio.TestFile("sweep-mono.mp3"));
        var audio = TestAudio.ReadAll(reader);
        Assert.That(audio, Has.Length.EqualTo(TestAudio.SweepSplit / 2).Within(1));
        Assert.That(TestAudio.Difference(audio, i => TestAudio.Sweep(i * 2)), Is.LessThan(0.02));
    }

    [Test]
    public void VorbisFilesAreTheRightLength()
    {
        using var reader = AudioFiles.Open(TestAudio.TestFile("sweep.ogg"));
        var audio = TestAudio.ReadAll(reader);
        Assert.That(audio, Has.Length.EqualTo(TestAudio.SweepSplit));
        Assert.That(TestAudio.Difference(audio, TestAudio.Sweep), Is.LessThan(0.02));
    }

    [TestCase(".opus")]
    [TestCase(".ogg")]
    public void OpusFilesPlayInTimeAndSeekExactly(string extension)
    {
        using var reader = AudioFiles.Open(MakeOpus(extension));
        var audio = TestAudio.ReadAll(reader);
        // The file writer here doesn't record the encoder's delay or where the audio ends, so there is some silence at
        // each end. Files from the usual encoder don't have it.
        Assert.That(audio, Has.Length.InRange(OpusFrames, OpusFrames + 5000));
        Assert.That(TestAudio.Difference(audio.AsSpan(EncoderDelay, OpusFrames - EncoderDelay), OpusSignal), Is.LessThan(0.02));
        foreach (var target in new[] { 0, 1, 5000, 100001, 200000, 30000 })
        {
            reader.Seek(TimeSpan.FromSeconds((double)target / OpusRate));
            var after = new float[4000];
            for (var total = 0; total < after.Length;)
                total += reader.Read(after.AsSpan(total));
            for (var i = 0; i < after.Length; i += 2)
                after[i / 2] = after[i];
            // Decoding from an earlier point settles to nearly the same audio.
            Assert.That(TestAudio.Difference(after.AsSpan(0, 2000), i => audio[target + i]), Is.LessThan(0.01), $"at {target}");
        }
    }

    [Test]
    public void AFileThatIsNotAudioSaysSo()
    {
        var path = Path.Combine(files.Folder, "text.opus");
        File.WriteAllText(path, "This isn't music.");
        Assert.Throws<InvalidDataException>(() => AudioFiles.Open(path));
    }

    /// <summary>Two tones that aren't in step at any two places, so that a wrong position shows.</summary>
    private static float OpusSignal(int frame) =>
        (float)(0.25 * Math.Sin(2 * Math.PI * 311 * frame / OpusRate) + 0.25 * Math.Sin(2 * Math.PI * (100 + 40.0 * frame / OpusRate) * frame / OpusRate));

    private string MakeOpus(string extension)
    {
        var path = Path.Combine(files.Folder, "tones" + extension);
        var samples = new float[OpusFrames * 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = OpusSignal(i / 2);
        using var file = File.Create(path);
        var encoder = OpusCodecFactory.CreateEncoder(OpusRate, 2, OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = 160000;
        var writer = new OpusOggWriteStream(encoder, file, null, OpusRate);
        writer.WriteSamples(samples, 0, samples.Length);
        writer.Finish();
        return path;
    }
}
