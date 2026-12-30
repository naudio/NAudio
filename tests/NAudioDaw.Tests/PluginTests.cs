using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

/// <summary>Checks everything around the plug-ins, with a simple one that isn't VST.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class PluginTests : IDisposable
{
    private const int Rate = TestProject.Rate;

    private static readonly PluginInfo Info = new("Fake.vst3", "0123", "Fake", "Nobody");

    private readonly TestProject files = new();
    private readonly List<FakePlugin> made = [];
    private readonly PluginRack rack;

    public PluginTests() => rack = new PluginRack(Rate, info =>
    {
        if (info != Info)
            throw new FileNotFoundException("it isn't installed.");
        made.Add(new FakePlugin());
        return made[^1];
    });

    public void Dispose()
    {
        rack.Dispose();
        files.Dispose();
    }

    [Test]
    public void TracksStayInTimeWhenAPluginIsLate()
    {
        var project = Click(out var track);
        project = project.AddEffect(track, rack.Add(Info));
        made[0].LatencySamples = 700;
        made[0].Delay = 700;
        made[0].RaiseLatencyChanged();
        var mix = Export(project);
        Assert.That(Loud(mix), Is.EqualTo(new[] { 1000 }));
        Assert.That(mix[2000], Is.EqualTo(0.5f).Within(1e-4f), "both tracks");
    }

    [Test]
    public void AChangeOfLatencyWhilePlayingIsCaughtUpWith()
    {
        files.WriteWav("clicks.wav", 30 * Rate, sample: (i, _) => i % 4800 == 1000 ? 0.25f : 0f);
        var project = Project.Create(Rate).SwitchLimiter(false)
            .AddTrack(new Track("A") { Clips = [new Clip("clicks.wav", 30 * Rate)] })
            .AddTrack(new Track("B") { Clips = [new Clip("clicks.wav", 30 * Rate)] });
        project = project.AddEffect(project.Tracks[0].Id, rack.Add(Info));
        using var player = new ProjectPlayer(project, files.Folder, rack);
        rack.LatencyChanged += player.RefreshEffects;
        player.Play();
        WaitFor(() => player.IsReady);
        Read(player, Rate);
        var before = player.Latency; // the master limiter always has some
        (made[0].LatencySamples, made[0].Delay) = (700, 700);
        made[0].RaiseLatencyChanged();
        WaitFor(() => player.IsReady);
        Read(player, Rate);
        Assert.That(player.Latency, Is.EqualTo(before + 700));
        var output = Read(player, Rate);
        Assert.That(output.Where(x => Math.Abs(x) > 0.01f), Is.All.EqualTo(0.5f).Within(1e-3f), "the clicks land together");
        Assert.That(output.Count(x => Math.Abs(x) > 0.01f), Is.InRange(18, 22));
    }

    [Test]
    public void PluginsAreToldWhereTheyAreOnTheTimeline()
    {
        var project = Click(out var track) with { Tempo = 90, BeatsPerBar = 3 };
        project = project.AddEffect(track, rack.Add(Info)).AddEffect(track, rack.Add(Info));
        (made[0].LatencySamples, made[0].Delay) = (700, 700);
        made[0].RaiseLatencyChanged();
        Export(project);
        foreach (var (plugin, start) in new[] { (made[0], 0L), (made[1], -700L) })
        {
            var next = start;
            // The first block only warms it up.
            foreach (var (position, isPlaying, grid, frames) in plugin.Blocks.SkipWhile(b => b.Grid == null))
            {
                Assert.That((position, isPlaying), Is.EqualTo((next, true)));
                Assert.That((grid!.Value.Tempo, grid.Value.BeatsPerBar), Is.EqualTo((90.0, 3)));
                next += frames;
            }
            Assert.That(next, Is.GreaterThan(start + 5000));
        }
    }

    /// <summary>A second change, while the first is still fading in, swaps the effects partway through a block.</summary>
    [Test]
    public void ThePositionNeverJumpsWhenEffectsAreAdded()
    {
        files.WriteWav("tone.wav", 10 * Rate, sample: (i, _) => (float)(0.3 * Math.Sin(i * 0.01)));
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip("tone.wav", 10 * Rate)] });
        var track = project.Tracks[0].Id;
        project = project.AddEffect(track, rack.Add(Info));
        using var player = new ProjectPlayer(project, files.Folder, rack);
        player.Play();
        WaitFor(() => player.IsReady);
        Read(player, Rate / 4);
        project = project.AddEffect(track, rack.Add(Info));
        player.SetProject(project, files.Folder);
        WaitFor(() => player.IsReady);
        player.Read(new float[2 * (Rate / 200 + 100)]); // the old ones fade out, and 100 frames of the new ones
        player.SetProject(project.AddEffect(track, rack.Add(Info)), files.Folder);
        WaitFor(() => player.IsReady);
        Read(player, Rate / 4);

        var blocks = made[0].Blocks.Where(b => b.IsPlaying).ToArray();
        Assert.That(blocks.Count(b => b.Frames == 100), Is.EqualTo(2), "split in the middle of a fade");
        for (var i = 1; i < blocks.Length; i++)
            Assert.That(blocks[i].Position, Is.EqualTo(blocks[i - 1].Position + blocks[i - 1].Frames), $"block {i}");
        foreach (var added in made.Skip(1))
            Assert.That(blocks.Select(b => b.Position), Does.Contain(added.Blocks.First(b => b.IsPlaying).Position), "it starts in step");
    }

    [Test]
    public void ChangesInAPluginsWindowCanBeUndone()
    {
        var project = Click(out var track);
        project = project.AddEffect(track, rack.Add(Info));
        var id = project.Tracks[0].Effects[0].Id;
        var changes = 0;
        rack.Changed += () => changes++;
        Assert.That(rack.Save(project, [id]), Is.SameAs(project), "nothing has changed");

        made[0].Gain = 0.5f;
        made[0].RaiseChanged();
        Assert.That(changes, Is.EqualTo(1));
        var changed = rack.Save(project, []);
        Assert.That(changed.FindEffect(id)!.State, Is.EqualTo("0.5"));
        Assert.That(rack.Load(changed), Is.Empty);
        Assert.That(made[0].Loads, Is.Zero, "it already has them");

        rack.Load(project);
        Assert.That((made[0].Gain, made[0].Loads), Is.EqualTo((1f, 1)), "undone");
        rack.Load(changed);
        Assert.That((made[0].Gain, made[0].Loads), Is.EqualTo((0.5f, 2)), "redone");
        Assert.That(made, Has.Count.EqualTo(1));

        made[0].Gain = 0.25f;
        Assert.That(rack.Save(changed, []), Is.SameAs(changed), "it didn't say");
        Assert.That(rack.Save(changed, [id]).FindEffect(id)!.State, Is.EqualTo("0.25"), "but its window has closed");
    }

    [Test]
    public void OpeningAWindowIsNotAChange()
    {
        var project = Click(out var track);
        project = project.AddEffect(track, rack.Add(Info));
        var id = project.Tracks[0].Effects[0].Id;
        made[0].Gain = 0.9f; // stands for something that only the window uses
        rack.OnWindowOpened(id);
        Assert.That(rack.Save(project, [id]), Is.SameAs(project));

        made[0].Gain = 0.5f;
        made[0].RaiseChanged();
        rack.OnWindowOpened(id);
        Assert.That(rack.Save(project, []).FindEffect(id)!.State, Is.EqualTo("0.5"), "a real change isn't lost");
    }

    [Test]
    public void ARemovedPluginComesBackAsItWas()
    {
        var project = Click(out var track);
        project = project.AddEffect(track, rack.Add(Info));
        rack.Load(project.RemoveEffect(project.Tracks[0].Effects[0].Id));
        Assert.That(made[0].IsDisposed, Is.False);
        rack.Load(project);
        Assert.That(made, Has.Count.EqualTo(1));
        rack.Dispose();
        Assert.That(made[0].IsDisposed, Is.True);
    }

    [Test]
    public void SettingsAreSavedInTheProject()
    {
        var project = Click(out var track);
        project = project.AddEffect(track, rack.Add(Info));
        made[0].Gain = 0;
        made[0].RaiseChanged();
        project = rack.Save(project, []);
        ProjectFile.Save(files.Path("a.naudiodaw"), project);
        var opened = ProjectFile.Load(files.Path("a.naudiodaw"));
        Assert.That(rack.Load(opened), Is.Empty);
        Assert.That(opened.Tracks[0].Effects[0], Has.Property("Plugin").EqualTo(Info).And.Property("State").EqualTo("0"));
        Assert.That(Export(opened)[2000], Is.EqualTo(0.25f).Within(1e-4f), "only the other track");
    }

    [Test]
    public void AMissingPluginLetsTheSoundThroughAndKeepsItsSettings()
    {
        var project = Click(out var track);
        var missing = new EffectSlot(EffectCatalog.Plugin) { Plugin = Info with { Module = "Other.vst3" }, State = "secret" };
        project = project.AddEffect(track, missing);
        Assert.That(rack.Load(project), Is.EqualTo(new[] { "Fake: it isn't installed." }));
        Assert.That(rack.Load(project), Is.Empty, "it only says so once");
        Assert.That(rack.Save(project, [missing.Id]), Is.SameAs(project));
        Assert.That(Export(project)[2000], Is.EqualTo(0.5f).Within(1e-4f));
        ProjectFile.Save(files.Path("a.naudiodaw"), project);
        Assert.That(ProjectFile.Load(files.Path("a.naudiodaw")).Tracks[0].Effects[0].State, Is.EqualTo("secret"));
    }

    [Test]
    public void ExportsWaitForAPluginToFallSilent()
    {
        var project = Click(out var track);
        var without = Export(project).Length / 2;
        project = project.AddEffect(track, rack.Add(Info));
        made[0].Feedback = 0.9f; // a tenth of a second for each repeat
        var with = Export(project).Length / 2;
        // 0.25 falls to -70 dB in 64 repeats.
        Assert.That((with - without) / (double)Rate, Is.InRange(6.5, 8));
        made[0].Feedback = 1;
        Assert.That((Export(project).Length / 2 - without) / (double)Rate, Is.EqualTo(15.1).Within(0.001), "it never does, and every effect gets a tenth");
    }

    [Test]
    public void APluginThatStopsWorkingIsReportedOnce()
    {
        rack.Add(Info);
        Assert.That(rack.TakeProblem(), Is.Null);
        made[0].Problem = "bang";
        Assert.That(rack.TakeProblem(), Is.EqualTo("Fake has stopped working: bang"));
        Assert.That(rack.TakeProblem(), Is.Null);
    }

    [TestCase("\"Type\": \"VST 3\"", "\"Type\": \"EQ\"")]
    [TestCase("\"ClassId\": \"0123\"", "\"ClassId\": null")]
    public void ADamagedPluginIsRefused(string text, string damaged)
    {
        var project = Click(out var track);
        ProjectFile.Save(files.Path("a.naudiodaw"), project.AddEffect(track, rack.Add(Info)));
        var json = File.ReadAllText(files.Path("a.naudiodaw"));
        Assert.That(json, Does.Contain(text));
        File.WriteAllText(files.Path("a.naudiodaw"), json.Replace(text, damaged));
        Assert.That(() => ProjectFile.Load(files.Path("a.naudiodaw")), Throws.InstanceOf<InvalidDataException>());
    }

    private static int[] Loud(float[] mix) => [.. Enumerable.Range(0, mix.Length / 2).Where(i => Math.Abs(mix[i * 2]) > 0.001f)];

    private static float[] Read(ProjectPlayer player, int frames)
    {
        var output = new float[frames * 2];
        for (var i = 0; i < output.Length; i += 960)
        {
            player.Read(output.AsSpan(i, 960));
            Thread.Sleep(1);
        }
        return output;
    }

    private static void WaitFor(Func<bool> condition) => Assert.That(SpinWait.SpinUntil(condition, 10000), "waited too long");

    /// <summary>The same click on two tracks.</summary>
    private Project Click(out Guid track)
    {
        files.WriteWav("click.wav", 5000, sample: (i, _) => i == 1000 ? 0.25f : 0f);
        var project = Project.Create(Rate).SwitchLimiter(false)
            .AddTrack(new Track("A") { Clips = [new Clip("click.wav", 5000)] })
            .AddTrack(new Track("B") { Clips = [new Clip("click.wav", 5000)] });
        track = project.Tracks[0].Id;
        return project;
    }

    private float[] Export(Project project)
    {
        ProjectExporter.Export(project, files.Folder, files.Path("mix.wav"), plugins: rack);
        using var reader = new WaveFileReader(files.Path("mix.wav"));
        var samples = new float[reader.SampleCount * 2];
        reader.ToSampleProvider().Read(samples);
        return samples;
    }

    /// <summary>A gain, which can also be late, or repeat.</summary>
    private sealed class FakePlugin : IPluginEffect
    {
        private readonly Queue<float> late = new();
        private readonly float[] echo = new float[9600];
        private int at;
        private (long Position, bool IsPlaying, TimeGrid? Grid) transport;

        public event Action? Changed;

        public event Action? LatencyChanged;

        public string? Problem { get; set; }

        public float Gain { get; set; } = 1;

        public float Feedback { get; set; }

        public int Delay { get; set; }

        public int Loads { get; private set; }

        public bool IsDisposed { get; private set; }

        public List<(long Position, bool IsPlaying, TimeGrid? Grid, int Frames)> Blocks { get; } = [];

        public int LatencySamples { get; set; }

        public void RaiseChanged() => Changed?.Invoke();

        public void RaiseLatencyChanged() => LatencyChanged?.Invoke();

        public void SetTransport(long position, bool isPlaying, TimeGrid grid) => transport = (position, isPlaying, grid);

        public string Save() => FormattableString.Invariant($"{Gain}");

        public void Load(string state)
        {
            Loads++;
            Gain = float.Parse(state, System.Globalization.CultureInfo.InvariantCulture);
        }

        public void Configure(WaveFormat format)
        {
        }

        public void Process(Span<float> buffer)
        {
            Blocks.Add((transport.Position, transport.IsPlaying, transport.Grid, buffer.Length / 2));
            for (var i = 0; i < buffer.Length; i++)
            {
                late.Enqueue(buffer[i]);
                var x = late.Count > Delay * 2 ? late.Dequeue() : 0;
                buffer[i] = echo[at] = x * Gain + echo[at] * Feedback;
                at = (at + 1) % echo.Length;
            }
        }

        public void Reset()
        {
        }

        public void Dispose() => IsDisposed = true;
    }
}
