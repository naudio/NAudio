using System;
using System.IO;
using System.Linq;
using NAudioMediaPlayer.Engine;
using NUnit.Framework;

namespace NAudioMediaPlayer.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class SavedListTests : IDisposable
{
    private readonly TestAudio files = new();
    private readonly string folder;
    private readonly SavedLists lists;

    public SavedListTests()
    {
        folder = Path.Combine(files.Folder, "Lists");
        lists = new SavedLists(folder);
    }

    public void Dispose() => files.Dispose();

    [Test]
    public void AListComesBackAsItWasLeft()
    {
        lists.Save(SavedList.Create("One", @"C:\One") with { IsEdited = true, Removed = [@"C:\One\x.mp3"] }, Tracks("b", "a", "c"), 1);
        lists.Save(SavedList.Create("Two"), Tracks("d"), -1);
        var again = new SavedLists(folder);
        Assert.That(again.Lists.Select(l => l.Name), Is.EqualTo(new[] { "Two", "One" }));
        var one = again.Lists[1];
        Assert.That((one.Count, one.Current, one.IsEdited, one.Source, one.Removed.Single()), Is.EqualTo((3, 1, true, @"C:\One", @"C:\One\x.mp3")));
        Assert.That(Names(again.Read(one)), Is.EqualTo("bac"));
    }

    [Test]
    public void SavingAgainReplacesItAndMakesItTheLatest()
    {
        var one = lists.Save(SavedList.Create("One"), Tracks("a"), 0);
        lists.Save(SavedList.Create("Two"), Tracks("b"), 0);
        lists.Save(one, Tracks("a", "z"), 0);
        Assert.That(lists.Lists.Select(l => l.Name), Is.EqualTo(new[] { "One", "Two" }));
        Assert.That(Names(lists.Read(lists.Lists[0])), Is.EqualTo("az"));
        Assert.That(PlaylistFiles, Has.Length.EqualTo(2));
    }

    [TestCase(false, 1)]
    [TestCase(true, 2, Description = "The changes would be lost")]
    public void OpeningTheSameFolderAgainOnlyKeepsTheOldListIfItWasChanged(bool isEdited, int expected)
    {
        lists.Save(SavedList.Create("Music", @"C:\Music") with { IsEdited = isEdited }, Tracks("a"), 0);
        lists.Save(SavedList.Create("Music", @"c:\music"), Tracks("a", "b"), 0);
        Assert.That(lists.Lists, Has.Count.EqualTo(expected));
        Assert.That(PlaylistFiles, Has.Length.EqualTo(expected));
        Assert.That(Names(lists.Read(lists.Lists[0])), Is.EqualTo("ab"));
    }

    [Test]
    public void TheOldestAreForgotten()
    {
        for (var i = 0; i < SavedLists.MostLists + 5; i++)
            lists.Save(SavedList.Create($"{i}"), Tracks("a"), 0);
        Assert.That(lists.Lists.Select(l => l.Name), Is.EqualTo(Enumerable.Range(5, SavedLists.MostLists).Reverse().Select(i => $"{i}")));
        Assert.That(PlaylistFiles, Has.Length.EqualTo(SavedLists.MostLists));
    }

    [Test]
    public void FindsNewFilesButNotOnesThatWereTakenOut()
    {
        var kept = files.MakeTrack("Music/a.wav", 10, _ => 0);
        var removed = files.MakeTrack("Music/b.wav", 10, _ => 0);
        files.MakeTrack("Music/Sub/c.wav", 10, _ => 0);
        var source = Path.Combine(files.Folder, "Music");
        var list = SavedList.Create("Music", source) with { Removed = [removed.Path.ToUpperInvariant()] };
        Assert.That(Names(SavedLists.FindNew(list, [kept])), Is.EqualTo("c"));
        Assert.That(SavedLists.FindNew(list with { Source = source + "2" }, [kept]), Is.Empty, "the folder has gone");
        Assert.That(SavedLists.FindNew(list with { Source = null }, [kept]), Is.Empty);
    }

    [Test]
    public void DamagedOrEditedIndexesDoNoHarm()
    {
        lists.Save(SavedList.Create("One"), Tracks("a"), 0);
        var index = Path.Combine(folder, "lists.json");
        var good = File.ReadAllText(index);
        File.WriteAllText(index, good[..^5]);
        Assert.That(new SavedLists(folder).Lists, Is.Empty);
        // This would be a way to delete other files.
        File.WriteAllText(index, good.Replace(lists.Lists[0].Id, @"..\\precious", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(files.Folder, "precious.m3u8"), "");
        Assert.That(new SavedLists(folder).Lists, Is.Empty);
        File.WriteAllText(index, "[null, {}]");
        Assert.That(new SavedLists(folder).Lists, Is.Empty);
    }

    private string[] PlaylistFiles => Directory.GetFiles(folder, "*.m3u8");

    private static Track[] Tracks(params string[] names) => [.. names.Select(n => new Track($@"C:\Files\{n}.mp3"))];

    private static string Names(System.Collections.Generic.IEnumerable<Track> tracks) => string.Concat(tracks.Select(t => Path.GetFileNameWithoutExtension(t.Path)));
}
