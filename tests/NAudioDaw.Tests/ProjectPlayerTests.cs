using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class ProjectPlayerTests : IDisposable
{
    private const int Rate = TestProject.Rate;

    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    [TestCase(64)]
    [TestCase(480)]
    [TestCase(5000)]
    public void PlayingSoundsTheSameAsExporting(int block)
    {
        var project = Noise(6);
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var played = Read(player, Rate * 6, block);
        Assert.That(played, Is.EqualTo(files.RenderHeard(project, 0, 6 * Rate, true)));
        Assert.That((player.Dropouts, player.Position), Is.EqualTo((0, 6L * Rate)));
    }

    [Test]
    public void SeekingWhilePlayingMovesWithoutAClickOrAGap()
    {
        var project = Tone(20);
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var output = Read(player, 5000, 480).ToList();
        foreach (var target in new[] { 15 * Rate + 37, 3 * Rate + 11, 100 })
        {
            player.Seek(target);
            Assert.That(player.Position, Is.EqualTo(target), "shown at once");
            output.AddRange(Read(player, 5280, 480));
            Assert.That(player.Position, Is.EqualTo(target + 5280));
        }
        Assert.That(player.Dropouts, Is.Zero);
        AssertSmooth([.. output]);
    }

    [Test]
    public void EditingWhilePlayingDoesNotClick()
    {
        var project = Tone(10);
        var clip = project.Tracks[0].Clips[0];
        var track = project.Tracks[0].Id;
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var output = Read(player, 5000, 480).ToList();
        var edits = new[]
        {
            project.MoveClip(clip.Id, 57),
            project.SetClipGain(clip.Id, -12),
            project.ChangeTrack(track, t => t with { LevelDb = 0, Pan = -0.7f }),
            project.ChangeTrack(track, t => t with { IsMuted = true }),
            project,
            project.RemoveClip(clip.Id),
            project,
            project.RemoveTrack(track),
            project,
        };
        foreach (var edit in edits)
        {
            player.SetProject(edit, files.Folder);
            output.AddRange(Read(player, 9600, 480));
        }
        Assert.That(player.Dropouts, Is.Zero);
        AssertSmooth([.. output]);

        // It ends up sounding the same as if nothing had happened.
        var now = player.Position;
        var after = Read(player, 4800, 480);
        Assert.That(after, Is.EqualTo(files.RenderHeard(project, now, 4800, false)).Within(1e-6f));
    }

    [Test]
    public void StoppingFadesAndStartingAgainCarriesOn()
    {
        var project = Tone(5);
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var output = Read(player, 5000, 480).ToList();
        player.Stop();
        output.AddRange(Read(player, 4800, 480));
        AssertSmooth([.. output]);
        Assert.That(output.TakeLast(8000), Is.All.Zero);
        Assert.That(player.Position, Is.EqualTo(5000));

        player.Play();
        Assert.That(Read(player, 1000, 100), Is.EqualTo(files.RenderHeard(project, 5000, 1000, true)), "with no fade in");
    }

    [Test]
    public void StartingAfterASeekWaitsForTheNewPlace()
    {
        var project = Noise(20);
        using var player = new ProjectPlayer(project, files.Folder);
        for (var i = 0; i < 20; i++)
        {
            var target = i * 7919 % 19 * Rate + i;
            player.Seek(target);
            player.Play();
            var buffer = new float[256];
            while (buffer.All(x => x == 0))
            {
                player.Read(buffer);
                Thread.Yield();
            }
            Assert.That(buffer, Is.EqualTo(files.RenderHeard(project, target, 128, true)), $"attempt {i}");
            player.Stop();
            player.Read(new float[4800]);
        }
        Assert.That(player.Dropouts, Is.Zero);
    }

    [Test]
    public void OutrunningTheDiskIsCountedAndRecoveredFrom()
    {
        var project = Noise(20);
        using var player = new ProjectPlayer(project, files.Folder);
        WaitFor(() => player.IsReady);
        player.Play();
        player.Read(new float[15 * Rate * 2]);
        Assert.That(player.Dropouts, Is.GreaterThan(0));
        Assert.That(player.Position, Is.EqualTo(15 * Rate), "it keeps time");
        // The end of the gap is still on its way through the limiter.
        var skip = player.Latency * 2;
        Assert.That(Read(player, Rate, 480)[skip..], Is.EqualTo(files.RenderHeard(project, 15 * Rate, Rate, false)[skip..]));
    }

    [Test]
    public void AMissingFileIsReportedAndTheRestPlays()
    {
        var project = Noise(1);
        var broken = project.AddTrack(new Track("Lost") { Clips = [new Clip("gone.wav", 100), new Clip("gone.wav", 100) { Start = 500 }, new Clip("bad\0name.wav", 100)] });
        using var player = new ProjectPlayer(broken, files.Folder);
        player.Play();
        Assert.That(Read(player, Rate, 480), Is.EqualTo(files.RenderHeard(project, 0, Rate, true)));
        Assert.That(player.Problems, Has.Count.EqualTo(2));
        Assert.That(player.Problems[0], Does.StartWith("gone.wav"));
        player.SetProject(project, files.Folder);
        WaitFor(() => player.IsReady);
        Assert.That(player.Problems, Is.Empty);
    }

    [Test]
    public void FilesAreClosedWhenNothingUsesThem()
    {
        var project = Noise(1);
        using var player = new ProjectPlayer(project, files.Folder);
        WaitFor(() => player.IsReady);
        Assert.That(() => File.Delete(files.Path("a.wav")), Throws.InstanceOf<IOException>());
        player.SetProject(Project.Create(Rate), files.Folder);
        WaitFor(() => player.IsReady);
        File.Delete(files.Path("a.wav"));
    }

    [Test]
    public void TheAudioThreadDoesNotAllocate()
    {
        var project = Tone(20);
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        Read(player, 9600, 480);
        var buffer = new float[960];
        long allocated = 0;
        for (var i = 0; i < 200; i++)
        {
            if (i % 20 == 10)
                player.SetProject(i % 40 == 10 ? project with { MasterDb = -3 } : project.SetClipGain(project.Tracks[0].Clips[0].Id, -i / 20f), files.Folder);
            if (i % 50 == 25)
                player.Seek(i * 3000);
            WaitFor(() => player.IsReady);
            var before = GC.GetAllocatedBytesForCurrentThread();
            player.Read(buffer);
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(allocated, Is.Zero);
    }

    [Test]
    public void ManyEditsAtOnceAreAllTakenInTheEnd()
    {
        var project = Noise(4);
        using var player = new ProjectPlayer(project, files.Folder);
        player.Play();
        var clip = project.Tracks[0].Clips[0].Id;
        var random = new Random(1);
        var last = project;
        var editing = new Thread(() =>
        {
            for (var i = 0; i < 3000; i++)
            {
                last = project.MoveClip(clip, random.Next(1000)).SetClipGain(clip, -random.Next(12));
                player.SetProject(last, files.Folder);
                if (i % 10 == 0)
                    player.Seek(random.Next(3 * Rate));
            }
        });
        editing.Start();
        var buffer = new float[960];
        while (!editing.Join(0))
        {
            player.Read(buffer);
            Assert.That(buffer.Max(MathF.Abs), Is.LessThan(1f));
        }
        player.Seek(0);
        Read(player, 4800, 480); // anything still fading
        Assert.That(player.Position, Is.EqualTo(4800));
        Assert.That(Read(player, 4800, 480), Is.EqualTo(files.RenderHeard(last, 4800, 4800, false)).Within(1e-6f));
    }

    /// <summary>Two tracks of noise, so that any mistake in the timing shows.</summary>
    private Project Noise(int seconds)
    {
        files.WriteWav("a.wav", seconds * Rate, 2);
        files.WriteWav("b.wav", seconds * Rate);
        return Project.Create(Rate)
            .AddTrack(new Track("A") { Clips = [new Clip("a.wav", seconds * Rate)] })
            .AddTrack(new Track("B") { Pan = 0.3f, LevelDb = -4, Clips = [new Clip("b.wav", seconds * Rate)] });
    }

    private Project Tone(int seconds)
    {
        files.WriteWav("tone.wav", seconds * Rate, sample: (i, _) => (float)(0.4 * Math.Sin(i * 2 * Math.PI * 100 / Rate)));
        return Project.Create(Rate).AddTrack(new Track("Tone") { Clips = [new Clip("tone.wav", seconds * Rate)] });
    }

    /// <summary>Reads without going faster than the disk thread can keep up with, as a sound card wouldn't.</summary>
    private static float[] Read(ProjectPlayer player, int frames, int block)
    {
        var output = new float[frames * 2];
        for (var done = 0; done < frames;)
        {
            var count = Math.Min(block, frames - done);
            WaitFor(() => player.IsReady && player.BufferedTo >= player.Position + count);
            Assert.That(player.Read(output.AsSpan(done * 2, count * 2)), Is.EqualTo(count * 2));
            done += count;
        }
        return output;
    }

    /// <summary>A 100 Hz tone at this level bends by 0.00007 a sample. A jump would be far more.</summary>
    private static void AssertSmooth(float[] output)
    {
        // The tone itself starts with a bend.
        var start = Array.FindIndex(output, x => x != 0);
        for (var i = start + 4; i < output.Length; i++)
        {
            var bend = Math.Abs(output[i] - 2 * output[i - 2] + output[i - 4]);
            Assert.That(bend, Is.LessThan(0.0005f), $"frame {i / 2}");
        }
    }

    private static void WaitFor(Func<bool> condition) => Assert.That(SpinWait.SpinUntil(condition, 10000), "waited too long");
}
