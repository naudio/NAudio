using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Vst3;
using NAudioDaw.Engine;

namespace NAudioDaw.Plugins;

/// <summary>The effects that are installed. It remembers what is in each file, so only new and updated ones have to be scanned.</summary>
/// <param name="path">Where to remember them.</param>
/// <param name="executable">The app, which <see cref="PluginScanner"/> runs.</param>
/// <param name="findModules">Finds the files, or null for all that are installed.</param>
internal sealed class PluginCatalog(string path, string executable, Func<IEnumerable<string>>? findModules = null)
{
    private Dictionary<string, Module>? known;

    /// <summary>Finds the effects, by maker and then by name.</summary>
    /// <param name="scanAll">Scan every file again, including those that couldn't be loaded.</param>
    /// <param name="progress">Told the name of each file that is scanned, and how far it has got.</param>
    /// <param name="cancellation">Stops it. The next time carries on from there.</param>
    public async Task<IReadOnlyList<PluginInfo>> FindEffectsAsync(bool scanAll, IProgress<string> progress, CancellationToken cancellation)
    {
        known ??= scanAll ? [] : Read();
        if (scanAll)
            known.Clear();
        var files = await Task.Run(() => (findModules?.Invoke() ?? Vst3PluginScanner.EnumerateInstalled().Select(m => m.Path))
            .Select(p => (Path: p, Time: File.GetLastWriteTimeUtc(p))).ToArray(), cancellation);
        var waiting = files.Where(f => !known.TryGetValue(f.Path, out var module) || module.Time != f.Time).ToArray();
        using var scanner = new PluginScanner(executable);
        try
        {
            for (var i = 0; i < waiting.Length; i++)
            {
                var (file, time) = waiting[i];
                progress.Report($"Looking at {Path.GetFileNameWithoutExtension(file)} ({i + 1} of {waiting.Length})...");
                known[file] = new Module(time, await scanner.ScanAsync(file, cancellation));
            }
        }
        finally
        {
            if (waiting.Length > 0)
                Write();
        }
        return [.. files.SelectMany(f => (known[f.Path].Classes ?? []).Where(c => c.IsEffect).Select(c => new PluginInfo(Path.GetFileName(f.Path), c.ClassId, c.Name, c.Vendor)))
            .Distinct().OrderBy(p => p.Vendor, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private Dictionary<string, Module> Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Module>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Write()
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(known));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They will be scanned again next time.
        }
    }

    /// <param name="Time">When the file was changed.</param>
    /// <param name="Classes">Null if it couldn't be loaded.</param>
    private sealed record Module(DateTime Time, ScannedClass[]? Classes);
}
