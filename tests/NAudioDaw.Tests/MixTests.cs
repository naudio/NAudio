using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class MixTests : IDisposable
{
    private const int Rate = TestProject.Rate;

    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    [Test]
    public void TheMixIsAccurateToTheSample()
    {
        // Long enough to cross blocks, both of the file and of the mix.
        var mono = files.WriteWav("mono.wav", 30000);
        var stereo = files.WriteWav("stereo.wav", 25000, 2);
        var a = new Clip("mono.wav", 30000) { Start = 777, Offset = 1234, Length = 20000, GainDb = -6, FadeIn = 3000, FadeOut = 5000 };
        var b = new Clip("stereo.wav", 25000) { Start = 10000 };
        var c = new Clip("mono.wav", 30000) { Start = 12345, Length = 9000 }; // overlaps a
        var project = Project.Create(Rate)
            .AddTrack(new Track("Mono") { LevelDb = -3, Clips = [a, c] })
            .AddTrack(new Track("Stereo") { Pan = 1, Clips = [b] }) with
        { MasterDb = 2 };

        var expected = new double[35000 * 2];
        for (var i = 0; i < 20000; i++)
        {
            var fade = Math.Min(1.0, i / 3000.0) * Math.Min(1.0, (20000 - i) / 5000.0);
            Add(777 + i, mono[1234 + i], mono[1234 + i], Gain(-6) * fade * Gain(-3));
        }
        for (var i = 0; i < 9000; i++)
            Add(12345 + i, mono[i], mono[i], Gain(-3));
        for (var i = 0; i < 25000; i++)
            Add(10000 + i, 0, stereo[i * 2 + 1], 1);

        // The limiter can act on this noise, which peaks higher between the samples.
        var mix = files.Render(project.SwitchLimiter(false));
        Assert.That(mix, Has.Length.EqualTo(expected.Length));
        for (var i = 0; i < mix.Length; i++)
            Assert.That(mix[i], Is.EqualTo(expected[i]).Within(2e-6), $"sample {i}");

        void Add(int frame, float left, float right, double gain)
        {
            expected[frame * 2] += left * gain * Gain(2);
            expected[frame * 2 + 1] += right * gain * Gain(2);
        }
    }

    [Test]
    public void SplittingDoesNotChangeTheSound()
    {
        files.WriteWav("a.wav", 30000, 2);
        var clip = new Clip("a.wav", 30000) { Start = 100, FadeIn = 500, FadeOut = 700 };
        var whole = Project.Create(Rate).AddTrack(new Track("A") { Clips = [clip] });
        var split = whole.SplitClip(clip.Id, 8192).SplitClip(clip.Id, 5001);
        Assert.That(split.Tracks[0].Clips, Has.Length.EqualTo(3));
        Assert.That(files.Render(split), Is.EqualTo(files.Render(whole)));
    }

    [Test]
    public void ACrossfadeKeepsTheLevel()
    {
        files.WriteWav("flat.wav", 3000, sample: (_, _) => 0.5f);
        var clip = new Clip("flat.wav", 3000);
        var project = Project.Create(Rate).AddTrack(new Track("A")
        {
            Clips = [clip with { FadeOut = 1000 }, clip with { Id = Guid.NewGuid(), Start = 2000, FadeIn = 1000 }],
        });
        Assert.That(files.Render(project), Is.All.EqualTo(0.5f).Within(1e-6f));
    }

    [Test]
    public void SoloOverridesMute()
    {
        files.WriteWav("a.wav", 100, sample: (_, _) => 0.1f);
        files.WriteWav("b.wav", 100, sample: (_, _) => 0.2f);
        var a = new Track("A") { Clips = [new Clip("a.wav", 100)] };
        var b = new Track("B") { Clips = [new Clip("b.wav", 100)] };
        var project = Project.Create(Rate).AddTrack(a).AddTrack(b);
        Assert.That(Level(project), Is.EqualTo(0.3f).Within(1e-6f));
        Assert.That(Level(project.ChangeTrack(a.Id, t => t with { IsMuted = true })), Is.EqualTo(0.2f).Within(1e-6f));
        Assert.That(Level(project.ChangeTrack(a.Id, t => t with { IsMuted = true, IsSoloed = true })), Is.EqualTo(0.1f).Within(1e-6f));
        Assert.That(Level(project.ChangeTrack(a.Id, t => t with { LevelDb = Project.SilentDb })), Is.EqualTo(0.2f).Within(1e-6f));

        float Level(Project p) => files.Render(p)[50];
    }

    [TestCase(16)]
    [TestCase(24)]
    public void IntegerFilesPlayToo(int bits)
    {
        using (var writer = new WaveFileWriter(files.Path("pcm.wav"), new WaveFormat(Rate, bits, 1)))
        {
            for (var i = 0; i < 20000; i++)
                writer.WriteSample(MathF.Sin(i * 0.05f) * 0.5f);
        }
        var clip = AudioImporter.Import(files.Path("pcm.wav"), Rate, files.Folder);
        Assert.That((clip.File, clip.FileFrames), Is.EqualTo(("pcm.wav", 20000L)));
        var mix = files.Render(Project.Create(Rate).AddTrack(new Track("A") { Clips = [clip] }));
        for (var i = 0; i < 20000; i++)
            Assert.That(mix[i * 2], Is.EqualTo(MathF.Sin(i * 0.05f) * 0.5f).Within(1e-4f));
    }

    [Test]
    public void AudioThatIsNotLoadedIsSilentAndReported()
    {
        files.WriteWav("a.wav", 1000);
        using var cache = new DiskCache();
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip("a.wav", 1000)] });
        var plan = cache.MakePlan(project, files.Folder);
        var mixer = new Mixer(Rate);
        var output = new float[200];
        Assert.That(mixer.Render(output, new Voice(plan, 0, true), default, mixer.FadeFrames), Is.False);
        Assert.That(output, Is.All.Zero);
        cache.Load(plan, 0, 100);
        Assert.That(mixer.Render(output, new Voice(plan, 0, true), default, mixer.FadeFrames), Is.True);
        Assert.That(output, Is.Not.All.Zero);
    }

    [Test]
    public void ExportingWritesTheMix()
    {
        files.WriteWav("a.wav", 30000, 2);
        var project = Project.Create(Rate).AddTrack(new Track("A") { LevelDb = 3, Clips = [new Clip("a.wav", 30000) { Start = 4000 }] });
        var path = files.Path("mix.wav");
        var peak = ProjectExporter.Export(project, files.Folder, path);

        var expected = files.Render(project);
        Assert.That(peak, Is.EqualTo(20 * Math.Log10(expected.Max(MathF.Abs))).Within(0.001));
        using var reader = new WaveFileReader(path);
        Assert.That((reader.WaveFormat.BitsPerSample, reader.SampleCount), Is.EqualTo((24, 34000L)));
        var written = new float[expected.Length];
        Assert.That(reader.ToSampleProvider().Read(written), Is.EqualTo(written.Length));
        for (var i = 0; i < written.Length; i++)
            Assert.That(written[i], Is.EqualTo(expected[i]).Within(3e-7f), $"sample {i}");
    }

    [Test]
    public void AnExportThatIsTooLoudIsClippedAndReported()
    {
        files.WriteWav("a.wav", 100, sample: (i, _) => i % 2 == 0 ? 0.9f : -0.9f);
        var project = Project.Create(Rate).AddTrack(new Track("A") { LevelDb = 6, Clips = [new Clip("a.wav", 100)] })
            .SwitchLimiter(false);
        Assert.That(ProjectExporter.Export(project, files.Folder, files.Path("mix.wav")), Is.EqualTo(5.08f).Within(0.01f));
        using var reader = new WaveFileReader(files.Path("mix.wav"));
        var written = new float[4];
        reader.ToSampleProvider().Read(written);
        Assert.That(written, Is.EqualTo(new[] { 1f, 1f, -1f, -1f }).Within(1e-6f));
    }

    [Test]
    public void AFailedExportLeavesNoFile()
    {
        files.WriteWav("a.wav", 5000);
        var clip = new Clip("a.wav", 5000);
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [clip] });
        var path = files.Path("mix.wav");
        Assert.Throws<OperationCanceledException>(() => ProjectExporter.Export(project, files.Folder, path, null, new CancellationToken(true)));
        Assert.Throws<InvalidOperationException>(() => ProjectExporter.Export(Project.Create(Rate), files.Folder, path));
        var missing = project.AddClip(project.Tracks[0].Id, new Clip("gone.wav", 10));
        Assert.That(() => ProjectExporter.Export(missing, files.Folder, path), Throws.InvalidOperationException.With.Message.Contains("gone.wav"));
        Assert.That(File.Exists(path), Is.False);

        // Nor may it replace a file that the project is made from.
        Assert.That(() => ProjectExporter.Export(project, files.Folder, files.Path("a.wav")), Throws.InstanceOf<IOException>());
        Assert.That(files.Render(project), Has.Length.EqualTo(10000));
    }

    private static double Gain(double decibels) => Math.Pow(10, decibels / 20);
}
