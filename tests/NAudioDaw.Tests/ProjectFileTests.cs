using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class ProjectFileTests : IDisposable
{
    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    [Test]
    public void EverythingIsRestored()
    {
        var path = files.Path("song" + ProjectFile.Extension);
        var project = Example() with { Tempo = 97.5, BeatsPerBar = 3, MasterDb = -2 };
        ProjectFile.Save(path, Project.Create(8000));
        ProjectFile.Save(path, project);
        var loaded = ProjectFile.Load(path);

        Assert.That((loaded.SampleRate, loaded.Tempo, loaded.BeatsPerBar, loaded.MasterDb), Is.EqualTo((48000, 97.5, 3, -2f)));
        Assert.That(loaded.Tracks, Has.Length.EqualTo(2));
        foreach (var (before, after) in project.Tracks.Zip(loaded.Tracks))
        {
            Assert.That(after with { Clips = before.Clips }, Is.EqualTo(before));
            Assert.That(after.Clips, Is.EqualTo(before.Clips));
        }
        Assert.That(Directory.GetFiles(files.Folder), Has.Length.EqualTo(1), "nothing left over");
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("not json")]
    [TestCase("""{"Version":1,"Project":{"SampleRate":48000}}""")]
    [TestCase("""{"Version":1,"Project":{"SampleRate":48000,"Tracks":[null]}}""")]
    public void OtherFilesAreRefused(string contents)
    {
        File.WriteAllText(files.Path("x.daw"), contents);
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(files.Path("x.daw")));
    }

    [TestCase("Start", "-1")]
    [TestCase("Offset", "9999")]
    [TestCase("Length", "0")]
    [TestCase("Length", "9223372036854775807")]
    [TestCase("FadeIn", "9999")]
    [TestCase("File", "\"\"")]
    [TestCase("Id", "\"00000000-0000-0000-0000-000000000000\"")] // used twice
    public void ImpossibleClipsAreRefused(string property, string value)
    {
        var path = files.Path("x.daw");
        ProjectFile.Save(path, Example());
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var clip in json["Project"]!["Tracks"]!.AsArray().SelectMany(t => t!["Clips"]!.AsArray()))
        {
            Assert.That(clip![property], Is.Not.Null);
            clip[property] = JsonNode.Parse(value);
        }
        File.WriteAllText(path, json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(path));
    }

    [Test]
    public void AProjectFromANewerVersionSaysSo()
    {
        var path = files.Path("x.daw");
        ProjectFile.Save(path, Example());
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Version\": 1", "\"Version\": 2", StringComparison.Ordinal));
        Assert.That(() => ProjectFile.Load(path), Throws.TypeOf<InvalidDataException>().With.Message.Contains("newer"));
    }

    [Test]
    public void AWavFileAtTheRightRateIsUsedWhereItIs()
    {
        using var elsewhere = new TestProject();
        elsewhere.WriteWav("loop.wav", 1234, 2);
        var clip = AudioImporter.Import(elsewhere.Path("loop.wav"), TestProject.Rate, files.Folder);
        Assert.That((clip.File, clip.FileFrames, clip.Length), Is.EqualTo((elsewhere.Path("loop.wav"), 1234L, 1234L)));
        Assert.That(Directory.Exists(files.Path("Audio")), Is.False);
    }

    [Test]
    public void AFileAtAnotherRateIsConvertedIntoTheProject()
    {
        using var elsewhere = new TestProject();
        elsewhere.WriteWav("tone.wav", 44100, 1, 44100, (i, _) => 0.5f * MathF.Sin(i * 2 * MathF.PI * 441 / 44100));
        var first = AudioImporter.Import(elsewhere.Path("tone.wav"), TestProject.Rate, files.Folder);
        var second = AudioImporter.Import(elsewhere.Path("tone.wav"), TestProject.Rate, files.Folder);
        Assert.That(first.File, Is.EqualTo(Path.Combine("Audio", "tone.wav")));
        Assert.That(second.File, Is.EqualTo(Path.Combine("Audio", "tone (2).wav")));
        Assert.That(first.FileFrames, Is.EqualTo(48000).Within(2));

        // Still a 441 Hz tone, in the same place.
        var mix = files.Render(Project.Create(TestProject.Rate).AddTrack(new Track("Tone") { Clips = [first] }));
        for (var i = 1000; i < 47000; i++)
            Assert.That(mix[i * 2], Is.EqualTo(0.5f * MathF.Sin(i * 2 * MathF.PI * 441 / 48000)).Within(0.001f), $"frame {i}");
    }

    [Test]
    public void OnlyTheFirstTwoChannelsAreKept()
    {
        files.WriteWav("surround.wav", 500, 6, sample: (_, channel) => channel / 10f);
        var clip = AudioImporter.Import(files.Path("surround.wav"), TestProject.Rate, files.Folder);
        using var reader = new WaveFileReader(files.Path(clip.File));
        Assert.That((reader.WaveFormat.Channels, clip.FileFrames), Is.EqualTo((2, 500L)));
        var frame = new float[2];
        reader.ToSampleProvider().Read(frame);
        Assert.That(frame, Is.EqualTo(new[] { 0f, 0.1f }));
    }

    [Test]
    public void ACancelledOrBadImportLeavesNothing()
    {
        files.WriteWav("long.wav", 20000, rate: 44100);
        files.WriteWav("empty.wav", 0);
        File.WriteAllText(files.Path("junk.wav"), "not audio");
        Assert.Throws<OperationCanceledException>(() => AudioImporter.Import(files.Path("long.wav"), 48000, files.Folder, new CancellationToken(true)));
        Assert.Throws<InvalidDataException>(() => AudioImporter.Import(files.Path("empty.wav"), 48000, files.Folder));
        Assert.That(() => AudioImporter.Import(files.Path("junk.wav"), 48000, files.Folder), Throws.InstanceOf<Exception>());
        Assert.That(Directory.GetFiles(files.Path("Audio")), Is.Empty);
    }

    private static Project Example() => Project.Create(48000)
        .AddTrack(new Track("Guitar")
        {
            LevelDb = -3,
            Pan = 0.25f,
            IsMuted = true,
            Clips = [new Clip(@"C:\a.wav", 1000) { Start = 5, Offset = 10, Length = 900, GainDb = 2, FadeIn = 7, FadeOut = 8 }, new Clip("Audio/b.wav", 30)],
        })
        .AddTrack(new Track("Bass") { IsSoloed = true });
}
