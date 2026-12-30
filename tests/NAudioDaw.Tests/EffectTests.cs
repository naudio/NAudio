using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class EffectTests : IDisposable
{
    private const int Rate = TestProject.Rate;

    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    /// <summary>A click on two tracks, one with a limiter on it, which looks ahead. They have to land together.</summary>
    [TestCase(1)]
    [TestCase(3)]
    public void TracksStayInTimeWithEachOther(int limiters)
    {
        files.WriteWav("click.wav", 5000, sample: (i, _) => i == 1000 ? 0.25f : 0f);
        var clip = new Clip("click.wav", 5000);
        var project = Project.Create(Rate)
            .AddTrack(new Track("Left") { Pan = -1, Clips = [clip], Effects = [.. Enumerable.Range(0, limiters).Select(_ => new EffectSlot("Limiter"))] })
            .AddTrack(new Track("Right") { Pan = 1, Clips = [clip with { Id = Guid.NewGuid() }] });
        foreach (var isOn in new[] { true, false })
        {
            var mix = files.Render(project.ChangeEffect(project.Tracks[0].Effects[0].Id, e => e with { IsOn = isOn }));
            for (var i = 0; i < mix.Length; i++)
                Assert.That(mix[i], Is.EqualTo(i / 2 == 1000 ? 0.25f : 0f).Within(1e-6f), $"frame {i / 2}, {isOn}");
        }
    }

    [Test]
    public void EffectsThatAreOffLeaveTheSoundAlone()
    {
        var project = Noise(1);
        var before = files.Render(project);
        foreach (var type in EffectCatalog.ForTracks)
        {
            var effect = new EffectSlot(type) { IsOn = false };
            var withEffect = project.AddEffect(project.Tracks[0].Id, effect);
            Assert.That(files.Render(withEffect), Is.EqualTo(before), type);
            // A limiter does nothing to a quiet sound.
            if (type != "Limiter" && type != "Gate" && type != "Compressor")
                Assert.That(files.Render(Shape(withEffect, effect)), Is.Not.EqualTo(before).Within(0.001f), type);
        }

        static Project Shape(Project p, EffectSlot e) => p.ChangeEffect(e.Id, x => x with { IsOn = true, Settings = x.Settings.Add("High", 10) });
    }

    [Test]
    public void EveryControlReachesItsEffect()
    {
        // Loud and quiet in turn, so that the gate and compressor have work to do.
        files.WriteWav("a.wav", 2 * Rate, 2, sample: (i, c) => (float)(new Random(i * 2 + c).NextDouble() - 0.5) * (i / 9600 % 2 == 0 ? 1.4f : 0.02f));
        var track = new Track("A") { Clips = [new Clip("a.wav", 2 * Rate)], ReverbDb = 0, DelayDb = 0 };
        foreach (var type in EffectCatalog.ForTracks.Append("Reverb").Append("Delay"))
        {
            var project = Project.Create(Rate).AddTrack(track).SwitchLimiter(false);
            if (EffectCatalog.ForTracks.Contains(type))
                project = project.AddEffect(track.Id, new EffectSlot(type) { Settings = Start(type) });
            var id = type switch { "Reverb" => project.Reverb.Id, "Delay" => project.Delay.Id, _ => project.Tracks[0].Effects[0].Id };
            var before = files.Render(project);
            foreach (var control in EffectCatalog.GetControls(type))
            {
                var now = project.FindEffect(id)!.GetSetting(control);
                var other = now < (control.Minimum + control.Maximum) / 2 ? control.Maximum : control.Minimum;
                var changed = files.Render(project.ChangeEffect(id, e => e with { Settings = e.Settings.SetItem(control.Name, other) }));
                Assert.That(Difference(before, changed), Is.GreaterThan(0.001), $"{type} {control.Name}");
            }
        }

        static ImmutableSortedDictionary<string, float> Start(string type)
        {
            var settings = ImmutableSortedDictionary<string, float>.Empty;
            return type switch
            {
                "EQ" => settings.Add("Mid", 12),
                "Limiter" => settings.Add("Ceiling", -10),
                "Gate" => settings.Add("Threshold", -20),
                _ => settings,
            };
        }

        static double Difference(float[] a, float[] b) => a.Zip(b, (x, y) => Math.Abs((double)x - y)).Max();
    }

    /// <summary>Nothing that can be done to the effects while they play may click.</summary>
    [Test]
    public void ChangingEffectsWhilePlayingDoesNotClick()
    {
        files.WriteWav("tone.wav", 40 * Rate, sample: (i, _) => (float)(0.3 * Math.Sin(i * 2 * Math.PI * 100 / Rate)));
        var project = Project.Create(Rate)
            .AddTrack(new Track("A") { Clips = [new Clip("tone.wav", 40 * Rate)] })
            .AddTrack(new Track("B") { Clips = [new Clip("tone.wav", 40 * Rate)], LevelDb = -6 });
        var track = project.Tracks[0].Id;
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var output = Read(player, 9600).ToList();
        var gain = Effect("EQ", ("Low", -6));
        var limiter = Effect("Limiter", ("Ceiling", -12));
        var chorus = Effect("Chorus");
        var steps = new List<(string Name, Func<Project, Project> Edit)>
        {
            ("add EQ", p => p.AddEffect(track, gain)),
            ("add limiter", p => p.AddEffect(track, limiter)),
            ("add chorus", p => p.AddEffect(track, chorus)),
            ("move", p => p.MoveEffect(chorus.Id, -2)),
            ("EQ off", p => p.ChangeEffect(gain.Id, e => e with { IsOn = false })),
            ("EQ on", p => p.ChangeEffect(gain.Id, e => e with { IsOn = true })),
            ("limiter off", p => p.ChangeEffect(limiter.Id, e => e with { IsOn = false })),
            ("EQ setting", p => Set(p, gain.Id, "Low", 6)),
            ("EQ frequency", p => Set(p, gain.Id, "Mid at", 400)),
            ("send to delay", p => p.ChangeTrack(track, t => t with { DelayDb = -6 })),
            ("send to reverb", p => p.ChangeTrack(track, t => t with { ReverbDb = -6 })),
            ("reverb level", p => Set(p, project.Reverb.Id, "Level", -20)),
            ("reverb decay", p => Set(p, project.Reverb.Id, "Decay", 5)),
            ("delay repeats", p => Set(p, project.Delay.Id, "Repeats", 0)),
            ("delay off", p => p.ChangeEffect(project.Delay.Id, e => e with { IsOn = false })),
            ("master limiter off", p => p.SwitchLimiter(false)),
            ("master limiter on", p => p.SwitchLimiter(true)),
            ("remove limiter", p => p.RemoveEffect(limiter.Id)),
            ("remove others", p => p.RemoveEffect(gain.Id).RemoveEffect(chorus.Id)),
            ("remove track", p => p.RemoveTrack(track)),
        };
        var marks = new List<(int At, string Name)>();
        foreach (var (name, edit) in steps)
        {
            marks.Add((output.Count, name));
            project = edit(project);
            player.SetProject(project, files.Folder);
            output.AddRange(Read(player, 24000));
        }
        Assert.That(player.Dropouts, Is.Zero);
        var start = output.FindIndex(x => x != 0) + 6;
        // A jump of a tenth of the level would bend it by 0.03. The fades and the EQ bend it by much less.
        for (var i = start; i < output.Count; i++)
        {
            var bend = Math.Abs(output[i] - 2 * output[i - 2] + output[i - 4]);
            Assert.That(bend, Is.LessThan(0.002f), () => $"after {marks.Last(m => m.At <= i).Name}, frame {(i - marks.Last(m => m.At <= i).At) / 2}");
        }

        static EffectSlot Effect(string type, params (string Name, float Value)[] settings) =>
            new(type) { Settings = settings.ToImmutableSortedDictionary(s => s.Name, s => s.Value) };
        static Project Set(Project p, Guid id, string name, float value) =>
            p.ChangeEffect(id, e => e with { Settings = e.Settings.SetItem(name, value) });
    }

    [Test]
    public void SendsReturnOnlyTheEffect()
    {
        files.WriteWav("click.wav", Rate, sample: (i, _) => i == 0 ? 0.5f : 0f);
        var track = new Track("A") { Clips = [new Clip("click.wav", Rate)] };
        var project = Project.Create(Rate).AddTrack(track);
        var dry = files.Render(project);
        var delayed = files.Render(project.ChangeTrack(track.Id, t => t with { DelayDb = 0 }));
        // A dotted eighth at 120 beats a minute. The first echo is on the left.
        var echo = Rate * 3 / 8;
        Assert.That(delayed[..(echo * 2 - 4)], Is.EqualTo(dry[..(echo * 2 - 4)]).Within(1e-6f), "nothing before the first echo");
        Assert.That(delayed[echo * 2], Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(delayed[echo * 2 + 1], Is.Zero.Within(1e-6f));

        var reverb = files.Render(project.ChangeTrack(track.Id, t => t with { ReverbDb = 0 }));
        Assert.That(reverb[0], Is.EqualTo(0.5f).Within(1e-6f), "none of the dry sound comes back");
        Assert.That(reverb.Skip(4000).Max(MathF.Abs), Is.GreaterThan(0.001f));

        // They come after the level, so a track that is muted sends nothing.
        var muted = project.ChangeTrack(track.Id, t => t with { ReverbDb = 0, DelayDb = 0, IsMuted = true });
        Assert.That(files.Render(muted), Is.All.Zero.Within(1e-9f));
        Assert.That(files.Render(project.ChangeTrack(track.Id, t => t with { DelayDb = 0 }).ChangeEffect(project.Delay.Id, e => e with { IsOn = false })), Is.EqualTo(dry).Within(1e-9f));
    }

    [Test]
    public void AChorusSavedWithNoDepthCanBeTurnedUp()
    {
        files.WriteWav("a.wav", Rate, sample: (i, _) => (float)Math.Sin(i * 0.05) * 0.3f);
        var settings = ImmutableSortedDictionary<string, float>.Empty.Add("Mix", 100).Add("Depth", 8);
        var deep = new EffectSlot("Chorus") { Settings = settings };
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip("a.wav", Rate)], Effects = [deep] });
        var (one, other) = (EffectCatalog.Make(deep, Rate), EffectCatalog.Make(deep with { Settings = settings.SetItem("Depth", 0) }, Rate));
        other.Start(EffectCatalog.GetSettings(deep));
        var (a, b) = (new float[2000], new float[2000]);
        for (var i = 0; i < 40; i++)
        {
            for (var j = 0; j < 1000; j++)
                a[j * 2] = a[j * 2 + 1] = b[j * 2] = b[j * 2 + 1] = MathF.Sin((i * 1000 + j) * 0.05f);
            one.Process(a);
            other.Process(b);
            Assert.That(b, Is.EqualTo(a));
        }
        Assert.That(files.Render(project).Max(), Is.GreaterThan(0.29f));
    }

    [Test]
    public void TheDelayFollowsTheTempo()
    {
        files.WriteWav("click.wav", Rate, sample: (i, _) => i == 0 ? 0.5f : 0f);
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip("click.wav", Rate)], DelayDb = 0 }) with { Tempo = 90 };
        Assert.That(files.Render(project)[Rate / 2 * 2], Is.EqualTo(0.5f).Within(0.001f));
    }

    [Test]
    public void TheMasterLimiterKeepsTheMixBelowItsCeiling()
    {
        files.WriteWav("a.wav", Rate, 2, sample: (i, _) => (float)(0.9 * Math.Sin(i * 0.05)));
        var project = Project.Create(Rate).AddTrack(new Track("A") { LevelDb = 9, Clips = [new Clip("a.wav", Rate)] });
        var ceiling = MathF.Pow(10, -0.3f / 20);
        Assert.That(files.Render(project).Max(MathF.Abs), Is.EqualTo(ceiling).Within(0.01f).And.LessThanOrEqualTo(ceiling + 1e-6f));
        Assert.That(files.Render(project.SwitchLimiter(false)).Max(MathF.Abs), Is.GreaterThan(2f));
    }

    [Test]
    public void AnExportGoesOnUntilTheEchoesEnd()
    {
        files.WriteWav("click.wav", 1000, sample: (i, _) => i == 0 ? 0.5f : 0f);
        var project = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip("click.wav", 1000)] });
        Assert.That(Export(project), Has.Length.EqualTo(2000));
        var echoes = Export(project.ChangeTrack(project.Tracks[0].Id, t => t with { DelayDb = 0 }));
        Assert.That(echoes[Rate * 3 / 8 * 2], Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(echoes.Length, Is.GreaterThan(3 * Rate));
        Assert.That(echoes.TakeLast(2000).Max(MathF.Abs), Is.LessThan(0.5f * MathF.Pow(10, -65 / 20f)));
        var reverb = Export(project.ChangeTrack(project.Tracks[0].Id, t => t with { ReverbDb = 0 }));
        Assert.That(reverb.TakeLast(2000).Max(MathF.Abs), Is.LessThan(reverb.Skip(4000).Max(MathF.Abs) * MathF.Pow(10, -55 / 20f)));

        float[] Export(Project p)
        {
            ProjectExporter.Export(p, files.Folder, files.Path("mix.wav"));
            using var reader = new WaveFileReader(files.Path("mix.wav"));
            var samples = new float[reader.SampleCount * 2];
            reader.ToSampleProvider().Read(samples);
            return samples;
        }
    }

    [Test]
    public void EffectsDoNotAllocateOnTheAudioThread()
    {
        Allocations.AssertNone(Run);

        long Run()
        {
            var project = Noise(20);
            var track = project.Tracks[0].Id;
            foreach (var type in EffectCatalog.ForTracks)
                project = project.AddEffect(track, new EffectSlot(type));
            project = project.ChangeTrack(track, t => t with { ReverbDb = -10, DelayDb = -10 });
            using var player = new ProjectPlayer(project, files.Folder);
            player.Play();
            Read(player, 9600);
            var buffer = new float[960];
            long allocated = 0;
            for (var i = 0; i < 200; i++)
            {
                if (i % 5 == 0)
                {
                    // One of each kind of change in turn.
                    var effect = project.Tracks[0].Effects[i / 5 % project.Tracks[0].Effects.Length];
                    project = (i / 5 % 4) switch
                    {
                        0 => project.MoveEffect(effect.Id, 1),
                        1 => project.ChangeEffect(effect.Id, e => e with { IsOn = !e.IsOn }),
                        2 => project.RemoveEffect(effect.Id).AddEffect(track, new EffectSlot(effect.Type)),
                        _ => project.ChangeEffect(effect.Id, e => e with { Settings = Jumble(e, i) }),
                    };
                    player.SetProject(project, files.Folder);
                }
                WaitFor(() => player.IsReady);
                var before = GC.GetAllocatedBytesForCurrentThread();
                player.Read(buffer);
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            return allocated;
        }

        static ImmutableSortedDictionary<string, float> Jumble(EffectSlot effect, int seed)
        {
            var random = new Random(seed);
            return EffectCatalog.GetControls(effect.Type).ToImmutableSortedDictionary(c => c.Name, c => c.Minimum + random.NextSingle() * (c.Maximum - c.Minimum));
        }
    }

    [Test]
    public void MetersShowTheLevelAfterTheFader()
    {
        files.WriteWav("a.wav", Rate, sample: (_, _) => 0.5f);
        var track = new Track("A") { LevelDb = -6, Pan = -1, Clips = [new Clip("a.wav", Rate)], Effects = [new EffectSlot("Compressor")] };
        using var player = new ProjectPlayer(Project.Create(Rate).AddTrack(track), files.Folder);
        player.Play();
        Read(player, 9600);
        player.TakePeak(track.Id);
        player.TakeMasterPeaks();
        Read(player, 4800);
        var reduction = player.GetGainReduction(track.Effects[0].Id);
        Assert.That(reduction, Is.GreaterThan(3f));
        var expected = 0.5f * MathF.Pow(10, (-6 - reduction) / 20);
        Assert.That(player.TakePeak(track.Id), Is.EqualTo(expected).Within(0.002f));
        Assert.That(player.TakePeak(track.Id), Is.Zero);
        var (left, right) = player.TakeMasterPeaks();
        Assert.That((left, right), Is.EqualTo((expected, 0f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) < 0.002 && a.Item2 == b.Item2));
        Assert.That(player.GetGainReduction(Guid.NewGuid()), Is.Zero);
    }

    [Test]
    public void EffectsCanBeEditedAndSaved()
    {
        var track = new Track("A");
        var (a, b, c) = (new EffectSlot("EQ"), new EffectSlot("Gate"), new EffectSlot("Chorus"));
        var project = Project.Create(Rate).AddTrack(track).AddEffect(track.Id, a).AddEffect(track.Id, b).AddEffect(track.Id, c);
        Assert.That(Order(project.MoveEffect(c.Id, -1)), Is.EqualTo(new[] { "EQ", "Chorus", "Gate" }));
        Assert.That(Order(project.MoveEffect(a.Id, 1)), Is.EqualTo(new[] { "Gate", "EQ", "Chorus" }));
        Assert.That(project.MoveEffect(a.Id, -1), Is.SameAs(project), "it is already first");
        Assert.That(Order(project.RemoveEffect(b.Id)), Is.EqualTo(new[] { "EQ", "Chorus" }));

        project = project
            .ChangeEffect(a.Id, e => e with { IsOn = false, Settings = e.Settings.Add("Mid", 3.5f) })
            .ChangeEffect(project.Reverb.Id, e => e with { Settings = e.Settings.Add("Decay", 4f) })
            .ChangeTrack(track.Id, t => t with { ReverbDb = -12 });
        ProjectFile.Save(files.Path("x.daw"), project);
        var loaded = ProjectFile.Load(files.Path("x.daw"));
        Assert.That(Describe(loaded), Is.EqualTo(Describe(project)));

        static IEnumerable<string> Order(Project p) => p.Tracks[0].Effects.Select(e => e.Type);
        static string[] Describe(Project p) =>
        [
            $"{p.Tracks[0].ReverbDb} {p.Tracks[0].DelayDb}",
            .. p.Tracks[0].Effects.Append(p.Reverb).Append(p.Delay).Append(p.Limiter)
                .Select(e => $"{e.Id} {e.Type} {e.IsOn} {string.Join(",", e.Settings.Select(s => $"{s.Key}={s.Value}"))}"),
        ];
    }

    [Test]
    public void ProjectsFromBeforeEffectsStillOpen()
    {
        System.IO.File.WriteAllText(files.Path("old.daw"), """
            {"Version":1,"Project":{"SampleRate":48000,"Tracks":[{"Name":"A","Id":"5f0c3f5e-0d0a-4a53-9d9b-111111111111","Clips":[],"LevelDb":-3}]}}
            """);
        var project = ProjectFile.Load(files.Path("old.daw"));
        Assert.That((project.Tracks[0].Effects.Length, project.Tracks[0].ReverbDb, project.Limiter.IsOn), Is.EqualTo((0, Project.SilentDb, true)));
    }

    [TestCase("\"Type\":\"EQ\"", "\"Type\":\"Reverb\"")]
    [TestCase("\"Type\":\"EQ\"", "\"Type\":\"Vocoder\"")]
    [TestCase("\"Type\":\"Limiter\"", "\"Type\":\"EQ\"")]
    [TestCase("\"Settings\":{}", "\"Settings\":null")]
    public void DamagedEffectsAreRefused(string find, string replace)
    {
        var path = files.Path("x.daw");
        ProjectFile.Save(path, Project.Create(Rate).AddTrack(new Track("A") { Effects = [new EffectSlot("EQ")] }));
        var text = System.IO.File.ReadAllText(path).Replace("\": ", "\":", StringComparison.Ordinal);
        Assert.That(text, Does.Contain(find));
        var at = text.IndexOf(find, StringComparison.Ordinal);
        System.IO.File.WriteAllText(path, text.Remove(at, find.Length).Insert(at, replace));
        Assert.Throws<System.IO.InvalidDataException>(() => ProjectFile.Load(path));
    }

    private Project Noise(int seconds)
    {
        files.WriteWav("noise.wav", seconds * Rate, 2);
        return Project.Create(Rate).AddTrack(new Track("Noise") { Clips = [new Clip("noise.wav", seconds * Rate)] });
    }

    private static float[] Read(ProjectPlayer player, int frames)
    {
        var output = new float[frames * 2];
        for (var done = 0; done < frames; done += 480)
        {
            WaitFor(() => player.IsReady && player.BufferedTo >= player.Position + 480);
            player.Read(output.AsSpan(done * 2, 960));
        }
        return output;
    }

    private static void WaitFor(Func<bool> condition) => Assert.That(SpinWait.SpinUntil(condition, 10000), "waited too long");
}
