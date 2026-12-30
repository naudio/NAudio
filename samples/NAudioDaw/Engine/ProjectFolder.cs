using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NAudioDaw.Engine;

/// <summary>
/// Where a project lives. A new one has a real folder from the start, among the unsaved ones, so
/// there is always somewhere to record to. Saving it for the first time moves the folder.
/// </summary>
public sealed class ProjectFolder : IDisposable
{
    private const string UnsavedName = "Unsaved" + ProjectFile.Extension;
    private const string LockName = ".lock";

    private FileStream? inUse;

    private ProjectFolder(string file, bool isUnsaved)
    {
        Folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        File = file;
        IsUnsaved = isUnsaved;
        if (isUnsaved)
            inUse = Lock(Folder);
    }

    public string Folder { get; private set; }

    /// <summary>The project file.</summary>
    public string File { get; private set; }

    /// <summary>It hasn't been given a name and place yet.</summary>
    public bool IsUnsaved { get; private set; }

    public static ProjectFolder CreateUnsaved(string unsavedFolder, Project project)
    {
        var name = DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
        var folder = Path.Combine(unsavedFolder, name);
        for (var i = 2; Directory.Exists(folder); i++)
            folder = Path.Combine(unsavedFolder, $"{name} ({i})");
        Directory.CreateDirectory(folder);
        var created = new ProjectFolder(Path.Combine(folder, UnsavedName), true);
        created.Save(project);
        return created;
    }

    public static ProjectFolder Open(string file) => new(file, false);

    /// <summary>Opens one of those that <see cref="FindAbandoned"/> found.</summary>
    public static ProjectFolder Reopen(string file) => new(file, true);

    /// <summary>
    /// Finds unsaved projects from a crash, latest first, but not those that another copy of the app
    /// is using. Empty ones are removed.
    /// </summary>
    public static IReadOnlyList<string> FindAbandoned(string unsavedFolder)
    {
        if (!Directory.Exists(unsavedFolder))
            return [];
        var found = new List<string>();
        foreach (var folder in Directory.GetDirectories(unsavedFolder).OrderDescending())
        {
            var file = Path.Combine(folder, UnsavedName);
            if (!System.IO.File.Exists(file))
                continue;
            try
            {
                Lock(folder).Dispose();
                if (!RemoveIfEmpty(folder))
                    found.Add(file);
            }
            catch (IOException)
            {
                // Another copy of the app has it open.
            }
        }
        return found;
    }

    public void Save(Project project) => ProjectFile.Save(File, project);

    /// <summary>
    /// Moves an unsaved project to a folder of its own, with the same name as its file. None of its
    /// files can be open.
    /// </summary>
    /// <param name="path">Where the user would like the project file. The new folder is made next to it.</param>
    public void MoveTo(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, name);
        if (Path.Exists(folder))
            throw new IOException($"There is already something called {name} there.");
        inUse?.Dispose();
        try
        {
            if (string.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(Folder), StringComparison.OrdinalIgnoreCase))
                Directory.Move(Folder, folder);
            else
                MoveByCopying(Folder, folder);
        }
        catch
        {
            inUse = Lock(Folder);
            throw;
        }
        inUse = null;
        IsUnsaved = false;
        Folder = folder;
        File = Path.Combine(folder, Path.GetFileName(File));
        var renamed = Path.Combine(folder, name + ProjectFile.Extension);
        System.IO.File.Move(File, renamed);
        File = renamed;
    }

    /// <summary>Finds the files in the project's own audio folder that no clip uses.</summary>
    /// <param name="projects">Any project that might still be wanted, such as the last one saved.</param>
    public IReadOnlyList<FileInfo> FindUnused(params Project[] projects)
    {
        var audio = new DirectoryInfo(Path.Combine(Folder, ProjectFile.AudioFolder));
        if (!audio.Exists)
            return [];
        var used = projects.SelectMany(p => p.Tracks).SelectMany(t => t.Clips)
            .Select(c => Path.GetFullPath(c.File, Folder)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. audio.GetFiles().Where(f => !used.Contains(f.FullName)).OrderBy(f => f.Name)];
    }

    /// <summary>Lets go of the folder, and removes it if it is unsaved and nothing was ever put in it.</summary>
    /// <returns>True if there is an unsaved project left behind.</returns>
    public bool Close()
    {
        Dispose();
        return IsUnsaved && !RemoveIfEmpty(Folder);
    }

    public void Dispose()
    {
        inUse?.Dispose();
        inUse = null;
    }

    /// <summary>Whether there is nothing in an unsaved project that anyone could want to keep.</summary>
    public static bool IsEmpty(string folder)
    {
        try
        {
            var audio = Path.Combine(folder, ProjectFile.AudioFolder);
            return ProjectFile.Load(Path.Combine(folder, UnsavedName)).Tracks.IsEmpty
                && (!Directory.Exists(audio) || !Directory.EnumerateFileSystemEntries(audio).Any());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Copies a folder, checks the copy, and only then deletes the original.</summary>
    internal static void MoveByCopying(string from, string to)
    {
        try
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                System.IO.File.Copy(file, copy);
                if (!AreSame(file, copy))
                    throw new IOException($"{Path.GetFileName(file)} was not copied correctly.");
            }
        }
        catch
        {
            if (Directory.Exists(to))
                Directory.Delete(to, true);
            throw;
        }
        try
        {
            Directory.Delete(from, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The project is safe in its new place. What is left will be offered again next time.
        }
    }

    private static bool AreSame(string first, string second)
    {
        using var a = System.IO.File.OpenRead(first);
        using var b = System.IO.File.OpenRead(second);
        if (a.Length != b.Length)
            return false;
        var (bufferA, bufferB) = (new byte[1 << 16], new byte[1 << 16]);
        int read;
        while ((read = a.ReadAtLeast(bufferA, bufferA.Length, false)) > 0)
        {
            if (b.ReadAtLeast(bufferB, read, false) < read || !bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read)))
                return false;
        }
        return true;
    }

    private static bool RemoveIfEmpty(string folder)
    {
        if (!IsEmpty(folder))
            return false;
        try
        {
            System.IO.File.Delete(Path.Combine(folder, UnsavedName));
            var audio = Path.Combine(folder, ProjectFile.AudioFolder);
            if (Directory.Exists(audio))
                Directory.Delete(audio);
            // Fails if there is anything else in it, which is just as well.
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return true;
    }

    /// <summary>Windows deletes the file when the app closes, even if it crashes.</summary>
    private static FileStream Lock(string folder) =>
        new(Path.Combine(folder, LockName), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
}
