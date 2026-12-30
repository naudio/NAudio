using System;
using System.IO;
using NAudioDaw.Engine;
using NUnit.Framework;

namespace NAudioDaw.Tests;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class ProjectFolderTests : IDisposable
{
    private static readonly Project Empty = Project.Create(48000);
    private static readonly Project Used = Empty.AddTrack(new Track("Guitar"));

    private readonly TestProject files = new();

    private string Unsaved => files.Path("Unsaved");

    public void Dispose() => files.Dispose();

    [Test]
    public void SavingForTheFirstTimeMovesTheFolder()
    {
        using var folder = ProjectFolder.CreateUnsaved(Unsaved, Used);
        AddRecording(folder);
        folder.MoveTo(files.Path("Song.daw"));
        Assert.That((folder.Folder, folder.File, folder.IsUnsaved), Is.EqualTo((files.Path("Song"), files.Path("Song/Song.daw").Replace('/', '\\'), false)));
        Assert.That(File.ReadAllText(Path.Combine(folder.Folder, "Audio", "take.wav")), Is.EqualTo("recording"));
        Assert.That(ProjectFile.Load(folder.File).Tracks, Has.Length.EqualTo(1));
        Assert.That(Directory.GetFiles(folder.Folder), Has.Length.EqualTo(1), "no lock left");
        Assert.That(Directory.GetDirectories(Unsaved), Is.Empty);
    }

    [Test]
    public void MovingToAnotherDriveCopiesEverything()
    {
        using var folder = ProjectFolder.CreateUnsaved(Unsaved, Used);
        AddRecording(folder);
        folder.Dispose();
        ProjectFolder.MoveByCopying(folder.Folder, files.Path("Elsewhere"));
        Assert.That(File.ReadAllText(files.Path("Elsewhere/Audio/take.wav")), Is.EqualTo("recording"));
        Assert.That(Directory.Exists(folder.Folder), Is.False);
    }

    [Test]
    public void AFailedCopyKeepsTheOriginal()
    {
        using var folder = ProjectFolder.CreateUnsaved(Unsaved, Used);
        AddRecording(folder);
        using (File.Open(Path.Combine(folder.Folder, "Audio", "take.wav"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.That(() => ProjectFolder.MoveByCopying(folder.Folder, files.Path("Elsewhere")), Throws.InstanceOf<IOException>());
        Assert.That(Directory.Exists(files.Path("Elsewhere")), Is.False);
        Assert.That(File.Exists(Path.Combine(folder.Folder, "Audio", "take.wav")));
    }

    [Test]
    public void SavingNeverReplacesAnotherFolder()
    {
        Directory.CreateDirectory(files.Path("Song"));
        using var folder = ProjectFolder.CreateUnsaved(Unsaved, Used);
        Assert.Throws<IOException>(() => folder.MoveTo(files.Path("Song.daw")));
        Assert.That(folder.IsUnsaved && File.Exists(folder.File));
        Assert.That(ProjectFolder.FindAbandoned(Unsaved), Is.Empty, "it is still in use");
    }

    [Test]
    public void ProjectsLeftByACrashAreFound()
    {
        using var open = ProjectFolder.CreateUnsaved(Unsaved, Used);
        var crashed = ProjectFolder.CreateUnsaved(Unsaved, Used);
        var empty = ProjectFolder.CreateUnsaved(Unsaved, Empty);
        var recorded = ProjectFolder.CreateUnsaved(Unsaved, Empty);
        AddRecording(recorded);
        crashed.Dispose();
        empty.Dispose();
        recorded.Dispose();

        Assert.That(ProjectFolder.FindAbandoned(Unsaved), Is.EquivalentTo(new[] { crashed.File, recorded.File }));
        Assert.That(Directory.Exists(empty.Folder), Is.False);
        using var reopened = ProjectFolder.Reopen(crashed.File);
        Assert.That(reopened.IsUnsaved);
        Assert.That(ProjectFolder.FindAbandoned(Unsaved), Is.EqualTo(new[] { recorded.File }));
    }

    [Test]
    public void ClosingRemovesOnlyEmptyProjects()
    {
        var empty = ProjectFolder.CreateUnsaved(Unsaved, Empty);
        Assert.That(empty.Close(), Is.False);
        Assert.That(Directory.Exists(empty.Folder), Is.False);

        var used = ProjectFolder.CreateUnsaved(Unsaved, Used);
        Assert.That(used.Close(), Is.True);
        Assert.That(File.Exists(used.File));

        var damaged = ProjectFolder.CreateUnsaved(Unsaved, Empty);
        File.WriteAllText(damaged.File, "junk");
        Assert.That(damaged.Close(), Is.True);
        Assert.That(File.Exists(damaged.File));

        // Even with no tracks, a saved project is the user's to delete.
        ProjectFile.Save(files.Path("saved.daw"), Empty);
        Assert.That(ProjectFolder.Open(files.Path("saved.daw")).Close(), Is.False);
        Assert.That(File.Exists(files.Path("saved.daw")));
    }

    private static void AddRecording(ProjectFolder folder)
    {
        var audio = Directory.CreateDirectory(Path.Combine(folder.Folder, ProjectFile.AudioFolder)).FullName;
        File.WriteAllText(Path.Combine(audio, "take.wav"), "recording");
    }
}
