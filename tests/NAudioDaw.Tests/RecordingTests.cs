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
public sealed class RecordingTests : IDisposable
{
    private const int Rate = TestProject.Rate;

    private readonly TestProject files = new();

    public void Dispose() => files.Dispose();

    /// <summary>
    /// The output is connected to the input, so whatever plays is recorded late. If it's lined up
    /// properly, the recording matches what was already there to the sample.
    /// </summary>
    [TestCase(64, 0, 0, 192)]
    [TestCase(480, 0, 1, 1111)]
    [TestCase(2048, 30011, 1, 4096 + 37)]
    [TestCase(333, 30011, 0, 700)]
    [TestCase(256, 1000, 2, 256)]
    public void RecordingsLineUp(int block, int start, int countInBars, int latency)
    {
        var project = Noise(4);
        var countIn = countInBars * 2 * Rate;
        using var player = new ProjectPlayer(project, files.Folder);
        var live = new LiveAudio(player, 3, block);
        var armed = new Track("Take: 1");
        var stereo = new Track("Pair");
        player.Seek(start);
        SpinWait.SpinUntil(() => player.IsReady, 5000);
        using var recorder = new Recorder(files.Folder, Rate,
            [(armed, new InputRoute(armed.Id, 1, 1, false)), (stereo, new InputRoute(stereo.Id, 1, 2, false))], start, countIn, latency + player.Latency);
        live.Recorder = recorder;
        var loop = new Loopback(live, player, latency, block);
        loop.Run(1000); // stopped, so none of this is recorded
        player.Play(countIn);
        loop.Run(countIn + 2 * Rate);
        live.Recorder = null;

        var takes = recorder.Finish();
        Assert.That(takes, Has.Count.EqualTo(2));
        Assert.That(takes.Select(t => t.Clip.Start), Is.All.EqualTo(start));
        var frames = (int)takes[0].Clip.Length;
        Assert.That(frames, Is.EqualTo(2 * Rate - latency - player.Latency).Within(block));
        var expected = files.Render(project, start, frames);
        var mono = files.Render(Project.Create(Rate).AddTrack(armed).AddTakes(takes.Take(1)), start, frames);
        var pair = files.Render(Project.Create(Rate).AddTakes(takes.Skip(1)), start, frames);
        for (var i = 0; i < frames; i++)
        {
            Assert.That(mono[i * 2], Is.EqualTo(expected[i * 2]), $"frame {i}");
            Assert.That(mono[i * 2 + 1], Is.EqualTo(expected[i * 2]), $"frame {i}");
        }
        Assert.That(pair, Is.EqualTo(expected));
        Assert.That((player.Dropouts, recorder.LostFrames, recorder.Problem), Is.EqualTo((0, 0L, (string?)null)));
    }

    [Test]
    public void AnOffsetCanMoveARecordingLater()
    {
        var track = new Track("A");
        using var recorder = new Recorder(files.Folder, Rate, [(track, new InputRoute(track.Id, 0, 0, false))], 500, 0, -200);
        recorder.Write([new float[1000]], new RunningPart(0, 1000, 500));
        var clip = recorder.Finish().Single().Clip;
        Assert.That((clip.Start, clip.Offset, clip.Length), Is.EqualTo((700, 0, 1000)));
    }

    [Test]
    public void TheCountInClicksOnTheBeat()
    {
        using var player = new ProjectPlayer(Project.Create(Rate) with { BeatsPerBar = 3 }, files.Folder);
        var output = new float[Rate * 2 * 5];
        SpinWait.SpinUntil(() => player.IsReady, 5000);
        player.Play(3 * Rate / 2);
        player.Read(output);
        // One bar at 120 bpm, and then silence, as the metronome is off.
        var clicks = Enumerable.Range(1, output.Length / 2 - 1).Where(i => output[i * 2] != 0 && Enumerable.Range(Math.Max(0, i - 200), Math.Min(i, 200)).All(j => output[j * 2] == 0)).ToArray();
        Assert.That(clicks, Is.EqualTo(new[] { 1, Rate / 2 + 1, Rate + 1 }.Select(x => x + player.Latency)), "each starts from zero, one frame earlier, and is as late as the mix");
        Assert.That(player.Position, Is.EqualTo(Rate * 5 - 3 * Rate / 2));

        player.HasMetronome = true;
        Array.Clear(output);
        player.Read(output);
        Assert.That(output.Count(x => x != 0), Is.GreaterThan(1000));
    }

    [Test]
    public void PositionRunsUpToTheStartDuringACountIn()
    {
        using var player = new ProjectPlayer(Project.Create(Rate), files.Folder);
        SpinWait.SpinUntil(() => player.IsReady, 5000);
        player.Play(1000);
        player.Read(new float[2 * 400]);
        Assert.That((player.Position, player.IsRunning), Is.EqualTo((-600, true)));
        player.Stop();
        player.Read(new float[2 * 100]);
        Assert.That((player.Position, player.IsRunning), Is.EqualTo((0, false)), "back to where it would have started");
        player.Play();
        player.Read(new float[2 * 100]);
        Assert.That(player.Position, Is.EqualTo(100), "no count-in this time");
    }

    [Test]
    public void MonitoringGoesThroughTheTrack()
    {
        var track = new Track("Guitar") { Pan = 1, LevelDb = -6 };
        using var player = new ProjectPlayer(Project.Create(Rate).AddTrack(track), files.Folder);
        SpinWait.SpinUntil(() => player.IsReady, 5000);
        var live = new LiveAudio(player, 2, 4800) { Routes = [new InputRoute(track.Id, 1, 1, false)] };
        Array.Fill(live.Inputs[1], 0.5f);
        var output = new float[9600];
        live.Process(output);
        Assert.That(output, Is.All.Zero);
        Assert.That((live.TakePeak(0), live.TakePeak(1), live.TakePeak(1)), Is.EqualTo((0f, 0.5f, 0f)));

        live.Routes = [new InputRoute(track.Id, 1, 1, true)];
        live.Process(output);
        Assert.That(output[1], Is.LessThan(0.01f), "fades in");
        live.Process(output);
        Assert.That(output[^1], Is.EqualTo(0.5f * MathF.Pow(10, -0.3f)).Within(0.001f));
        Assert.That(output[^2], Is.Zero.Within(1e-6f));
    }

    [Test]
    public void RecordingDoesNotAllocateOnTheAudioThread()
    {
        Allocations.AssertNone(Run);

        long Run()
        {
            var project = Noise(4);
            using var player = new ProjectPlayer(project, files.Folder);
            var id = project.Tracks[0].Id;
            var live = new LiveAudio(player, 2, 480) { Routes = [new InputRoute(id, 0, 1, true)] };
            using var recorder = new Recorder(files.Folder, Rate, [(project.Tracks[0], live.Routes[0])], 0, 4800, 100);
            live.Recorder = recorder;
            SpinWait.SpinUntil(() => player.IsReady && player.BufferedTo > Rate, 5000);
            player.HasMetronome = true;
            player.Play(4800);
            var output = new float[960];
            live.Process(output);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 90; i++)
                live.Process(output);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Test]
    public void ASlowDiskLeavesSilenceButKeepsTime()
    {
        var track = new Track("A");
        using var recorder = new Recorder(files.Folder, Rate, [(track, new InputRoute(track.Id, 0, 0, false))], 0, 0, 0);
        // Each sample says where it belongs. The first 30 seconds arrive at once, which is more than fits in memory.
        const int Block = Rate / 4;
        var input = new float[Block];
        for (var block = 0; block < 300; block++)
        {
            for (var i = 0; i < Block; i++)
                input[i] = block * Block + i + 1;
            recorder.Write([input], new RunningPart(0, Block, block * Block));
            if (block > 120)
                Thread.Sleep(5);
        }
        var lost = recorder.LostFrames;
        var clip = recorder.Finish().Single().Clip;
        var samples = new float[clip.Length];
        using var reader = new WaveFileReader(files.Path(clip.File));
        reader.ToSampleProvider().Read(samples);
        var silent = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            if (samples[i] == 0)
                silent++;
            else if (samples[i] != i + 1)
                Assert.Fail($"frame {i} is {samples[i]}");
        }
        Assert.That(silent, Is.GreaterThan(0).And.EqualTo(lost));
        Assert.That(samples[^1], Is.EqualTo(300 * Block), "it recovers");
    }

    [Test]
    public void ARecordingSurvivesACrash()
    {
        var track = new Track("Bass");
        var recorder = new Recorder(files.Folder, Rate, [(track, new InputRoute(track.Id, 0, 0, false))], 700, 1000, 50);
        var input = Enumerable.Range(0, 5000).Select(i => i / 5000f).ToArray();
        recorder.Write([input], new RunningPart(0, 5000, -300));
        Thread.Sleep(1300); // so that it is flushed
        // What a crash would leave, copied while the recorder still has it open.
        using var crashed = new TestProject();
        Directory.CreateDirectory(crashed.Path("Audio"));
        foreach (var file in Directory.GetFiles(files.Folder, "*", SearchOption.AllDirectories))
        {
            using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var to = File.Create(crashed.Path(Path.GetRelativePath(files.Folder, file)));
            from.CopyTo(to);
        }
        var found = Recorder.FindInterrupted(crashed.Folder, Rate);
        var clip = found.Single().Clip;
        Assert.That((clip.Start, clip.Offset, clip.Length), Is.EqualTo((700, 1050, 3950)));
        var project = Project.Create(Rate).AddTakes(found);
        Assert.That(project.Tracks.Single().Name, Is.EqualTo("Bass"), "its track had gone");
        Assert.That(crashed.Render(project, 700, 1)[0], Is.EqualTo(1050 / 5000f));

        Recorder.ForgetNotes(crashed.Folder);
        Assert.That(Recorder.FindInterrupted(crashed.Folder, Rate), Is.Empty);
        File.WriteAllText(crashed.Path("recording.json"), "[{\"File\":\"\\u0000\"}, null]");
        Assert.That(Recorder.FindInterrupted(crashed.Folder, Rate), Is.Empty);
        recorder.Dispose();
    }

    [Test]
    public void StoppingDuringTheCountInLeavesNothing()
    {
        var track = new Track("A/B?");
        using var recorder = new Recorder(files.Folder, Rate, [(track, new InputRoute(track.Id, 0, 0, false))], 0, 5000, 0);
        recorder.Write([new float[1000]], new RunningPart(0, 1000, -5000));
        Assert.That(File.Exists(files.Path("Audio/A_B_.wav")));
        Assert.That(recorder.Finish(), Is.Empty);
        Assert.That(Directory.GetFiles(files.Path("Audio")), Is.Empty);
    }

    [Test]
    public void OnlyUnusedFilesInTheProjectAreOffered()
    {
        Directory.CreateDirectory(files.Path("Audio"));
        foreach (var name in new[] { "used", "old", "saved" })
            files.WriteWav($"Audio/{name}.wav", 10);
        files.WriteWav("outside.wav", 10);
        var now = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip(@"audio\USED.wav", 10)] });
        var saved = Project.Create(Rate).AddTrack(new Track("A") { Clips = [new Clip(files.Path("Audio/saved.wav"), 10)] });
        using var folder = ProjectFolder.Open(files.Path("x.daw"));
        Assert.That(folder.FindUnused(now, saved).Select(f => f.Name), Is.EqualTo(new[] { "old.wav" }));
    }

    private Project Noise(int seconds)
    {
        files.WriteWav("noise.wav", seconds * Rate, 2);
        return Project.Create(Rate).AddTrack(new Track("Noise") { Clips = [new Clip("noise.wav", seconds * Rate)] });
    }

    /// <summary>A sound card with its output wired to inputs 2 and 3. As with a real one, the latency is at least a block.</summary>
    private sealed class Loopback(LiveAudio live, ProjectPlayer player, int latency, int block)
    {
        private readonly float[] wire = new float[(latency + 1) * 2];
        private long time;

        public void Run(int frames)
        {
            var output = new float[block * 2];
            for (var done = 0; done < frames; done += block)
            {
                for (var i = 0; i < block; i++)
                {
                    var from = (int)((time + i) % (latency + 1)) * 2;
                    (live.Inputs[1][i], live.Inputs[2][i]) = (wire[from], wire[from + 1]);
                }
                SpinWait.SpinUntil(() => player.IsReady && player.BufferedTo >= player.Position + block, 5000);
                live.Process(output);
                for (var i = 0; i < block; i++)
                {
                    var to = (int)((time + i + latency) % (latency + 1)) * 2;
                    (wire[to], wire[to + 1]) = (output[i * 2], output[i * 2 + 1]);
                }
                time += block;
            }
        }
    }
}
