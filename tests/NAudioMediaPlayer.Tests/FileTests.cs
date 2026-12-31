using System;
using System.IO;
using System.Linq;
using System.Text;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class FileTests : IDisposable
{
    private readonly TestAudio files = new();

    public void Dispose() => files.Dispose();

    [Test]
    public void PlaylistsComeBackAsTheyWere()
    {
        var path = Path.Combine(files.Folder, "list.m3u8");
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere.mp3");
        Track[] tracks =
        [
            new(Path.Combine(files.Folder, "Album", "Café.mp3")) { Artist = "Someone", Title = "Café", Duration = TimeSpan.FromSeconds(61.4) },
            new(Path.Combine(files.Folder, "#1.mp3")),
            new(outside),
            new("https://example.com/stream?id=1"),
        ];
        PlaylistFile.Write(path, tracks);
        var read = PlaylistFile.Read(path);
        Assert.That(read.Select(t => t.Path), Is.EqualTo(tracks.Select(t => t.Path)));
        Assert.That((read[0].DisplayName, read[0].Duration), Is.EqualTo(("Someone - Café", (TimeSpan?)TimeSpan.FromSeconds(61))));
        Assert.That(read[1].Duration, Is.Null);
        Assert.That(File.ReadAllText(path), Does.Contain(Path.Combine("Album", "Café.mp3")).And.Not.Contain(Path.Combine(files.Folder, "Album")));
    }

    [Test]
    public void ReadsOldAndUntidyPlaylists()
    {
        var path = Path.Combine(files.Folder, "old.m3u");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes("#EXTM3U\n#EXTINF:12 logo=\"x\",Café, live\n\n  caf\u00e9.mp3  \r\n# a comment\nother.mp3"));
        var tracks = PlaylistFile.Read(path);
        Assert.That(tracks.Select(t => Path.GetFileName(t.Path)), Is.EqualTo(new[] { "café.mp3", "other.mp3" }));
        Assert.That(tracks.Select(t => t.Title), Is.EqualTo(new[] { "Café, live", null }));
        Assert.That(tracks[0].Duration, Is.EqualTo(TimeSpan.FromSeconds(12)));
    }

    [Test]
    public void FindsTheAudioInAFolderInANaturalOrder()
    {
        foreach (var name in new[] { "Track 10.mp3", "track 2.MP3", "cover.jpg", "all.m3u", "CD 2/1.flac", "CD 10/1.ogg", "CD 2/Extra/3.opus" })
        {
            var path = Path.Combine(files.Folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        var found = FileFinder.Find([files.Folder]).Select(t => Path.GetRelativePath(files.Folder, t.Path).Replace('\\', '/'));
        Assert.That(found, Is.EqualTo(new[] { "CD 2/1.flac", "CD 2/Extra/3.opus", "CD 10/1.ogg", "track 2.MP3", "Track 10.mp3" }));
    }

    [Test]
    public void OpensPlaylistsThatAreChosenDirectly()
    {
        var path = Path.Combine(files.Folder, "list.m3u");
        File.WriteAllText(path, "a.mp3\nb.mp3");
        Assert.That(FileFinder.Find([path]), Has.Count.EqualTo(2));
    }

    [TestCase("sweep-1.mp3", "Första", "Sweep", "Halves")]
    [TestCase("sweep-2.mp3", "Second", null, null)]
    [TestCase("sweep.ogg", "Vorbis sweep", "Sweep", null)]
    [TestCase("sweep.flac", "Flac sweep", null, "Halves")]
    public void ReadsTags(string file, string? title, string? artist, string? album) =>
        Assert.That(TagReader.Read(TestAudio.TestFile(file)), Is.EqualTo(new TrackTags(title, artist, album)));

    [Test]
    public void DamagedTagsAreNotFatal()
    {
        foreach (var name in new[] { "sweep-1.mp3", "sweep-2.mp3", "sweep.ogg", "sweep.flac" })
        {
            var original = File.ReadAllBytes(TestAudio.TestFile(name))[..2000];
            var random = new Random(1);
            for (var i = 0; i < 3000; i++)
            {
                var damaged = original[..random.Next(original.Length)];
                for (var j = 0; j < 5 && damaged.Length > 0; j++)
                    damaged[random.Next(Math.Min(damaged.Length, 200))] = (byte)random.Next(256);
                Assert.DoesNotThrow(() => TagReader.Read(new MemoryStream(damaged)), $"{name} {i}");
            }
        }
    }
}
