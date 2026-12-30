using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace NAudioDrumMachine.Engine;

/// <summary>An audio file and its place in its folder, counting from 1.</summary>
public sealed record FolderSample(string Path, int Number, int Count);

/// <summary>Finds the audio files beside another, to step through a folder.</summary>
public static class SampleFolder
{
    /// <summary>The kinds of file to look for.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".wav", ".aif", ".aiff", ".mp3", ".flac", ".m4a", ".wma"];

    /// <summary>
    /// Lists the other audio files in the folder, starting with the next one (or the one before)
    /// and going round to the other end. The file itself needn't still be there.
    /// </summary>
    public static IReadOnlyList<FolderSample> GetOthers(string file, bool forwards)
    {
        var name = SortKey(file);
        var all = Directory.EnumerateFiles(Path.GetDirectoryName(file)!)
            .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(SortKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var samples = all.Select((f, i) => new FolderSample(f, i + 1, all.Length)).ToArray();
        var before = samples.Where(s => Compare(s) < 0);
        var after = samples.Where(s => Compare(s) > 0);
        return forwards ? [.. after, .. before] : [.. before.Reverse(), .. after.Reverse()];

        int Compare(FolderSample sample) => StringComparer.OrdinalIgnoreCase.Compare(SortKey(sample.Path), name);
    }

    /// <summary>Pads out the numbers, so that "Kick 2" comes before "Kick 10", as it does in Explorer.</summary>
    private static string SortKey(string file) => Regex.Replace(Path.GetFileName(file), "[0-9]+", m => m.Value.PadLeft(12, '0'));
}
