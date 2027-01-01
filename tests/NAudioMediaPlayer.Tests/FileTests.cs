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

    [TestCase("sweep.m4a")]
    [TestCase("sweep.wma")]
    public void ReadsTagsWithTrackNumbers(string file) => Assert.That(TagReader.Read(TestAudio.TestFile(file)),
        Is.EqualTo(new TrackTags("Größe", "Sweep", "Halves") { AlbumArtist = "Various", Number = 3, Disc = 2 }));

    [Test]
    public void ReadsTheDiscAndPictureFromAWmaFile()
    {
        // Track numbers can be text or a number.
        byte[] more = [4, 0, .. WmaItem("WM/AlbumTitle", 0, Encoding.Unicode.GetBytes("Halves\0")), .. WmaItem("WM/TrackNumber", 3, [7, 0, 0, 0]),
            .. WmaItem("WM/PartOfSet", 0, Encoding.Unicode.GetBytes("2/3\0")), .. WmaItem("WM/Picture", 1, [3, 4, 0, 0, 0, .. "i\0/\0\0\0"u8, 0, 0, 9, 8, 7, 6])];
        byte[] file = [.. new Guid("75B22630-668E-11CF-A6D9-00AA0062CE6C").ToByteArray(), .. BitConverter.GetBytes(54L + more.Length), 1, 0, 0, 0, 1, 2,
            .. new Guid("D2D0A440-E307-11D2-97F0-00A0C95EA850").ToByteArray(), .. BitConverter.GetBytes(24L + more.Length), .. more];
        var tags = TagReader.Read(new MemoryStream(file), true);
        Assert.That(tags, Is.Not.Null);
        Assert.That((tags!.Album, tags.Number, tags.Disc), Is.EqualTo(("Halves", 7, 2)));
        Assert.That(tags.Picture, Is.EqualTo(new byte[] { 9, 8, 7, 6 }));

        static byte[] WmaItem(string name, byte type, byte[] value) =>
            [(byte)(name.Length * 2 + 2), 0, .. Encoding.Unicode.GetBytes(name + "\0"), type, 0, (byte)value.Length, 0, .. value];
    }

    [Test]
    public void FindsThePictureInAnM4aFile()
    {
        var picture = TagReader.Read(TestAudio.TestFile("sweep.m4a"), true)?.Picture;
        Assert.That(picture, Is.Not.Null);
        Assert.That(picture.AsSpan(1, 3).SequenceEqual("PNG"u8));
    }

    [TestCase("3/12", 3)]
    [TestCase("03", 3)]
    [TestCase("0", null)]
    [TestCase("A1", null)]
    public void ReadsTrackNumbersFromId3AndVorbisTags(string text, int? expected)
    {
        byte[] value = [0, .. Encoding.ASCII.GetBytes(text)];
        byte[] frames = [.. "TIT2"u8, 0, 0, 0, 2, 0, 0, 0, (byte)'x', .. "TRCK"u8, 0, 0, 0, (byte)value.Length, 0, 0, .. value];
        byte[] id3 = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, (byte)(frames.Length + 4), .. frames, 0, 0, 0, 0];
        Assert.That(TagReader.Read(new MemoryStream(id3))?.Number, Is.EqualTo(expected));

        byte[] number = Encoding.ASCII.GetBytes("tracknumber=" + text);
        byte[] comments = [0, 0, 0, 0, 2, 0, 0, 0, 7, 0, 0, 0, .. "TITLE=x"u8, (byte)number.Length, 0, 0, 0, .. number];
        byte[] flac = [.. "fLaC"u8, 0x84, 0, 0, (byte)comments.Length, .. comments];
        Assert.That(TagReader.Read(new MemoryStream(flac))?.Number, Is.EqualTo(expected));
    }

    [Test]
    public void DamagedTagsAreNotFatal()
    {
        foreach (var name in new[] { "sweep-1.mp3", "sweep-2.mp3", "sweep.ogg", "sweep.flac", "sweep.m4a", "sweep.wma" })
        {
            // The tags of M4A files can be at the end.
            var original = name == "sweep.m4a" ? File.ReadAllBytes(TestAudio.TestFile(name)) : File.ReadAllBytes(TestAudio.TestFile(name))[..2000];
            var tagStart = name == "sweep.m4a" ? original.AsSpan().IndexOf("udta"u8) - 4 : 0;
            var random = new Random(1);
            for (var i = 0; i < 3000; i++)
            {
                var damaged = original[..(i % 2 == 0 ? original.Length : random.Next(original.Length))];
                for (var j = 0; j < 5 && damaged.Length > tagStart; j++)
                    damaged[tagStart + random.Next(Math.Min(damaged.Length - tagStart, 500))] = (byte)random.Next(256);
                Assert.DoesNotThrow(() => TagReader.Read(new MemoryStream(damaged), true), $"{name} {i}");
            }
        }
    }
}
