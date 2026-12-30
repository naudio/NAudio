using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Vst3;
using NAudioDaw.Engine;

namespace NAudioDaw.Plugins;

/// <summary>
/// Loads the VST 3 plug-ins that are installed. If one crashes the app while it loads, it is left out
/// the next time, so that the project can still be opened.
/// </summary>
internal sealed class PluginLoader
{
    private readonly string notePath;
    private readonly string? crashed;
    private readonly Dictionary<string, Vst3Module> modules = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="dataFolder">Where to note which plug-in is loading.</param>
    public PluginLoader(string dataFolder)
    {
        notePath = Path.Combine(dataFolder, "loading.txt");
        try
        {
            if (File.Exists(notePath))
            {
                crashed = File.ReadAllText(notePath);
                File.Delete(notePath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another copy of the app could be loading one now.
        }
    }

    /// <summary>Makes a plug-in. This has to be on the thread that will show its window.</summary>
    /// <param name="info">Which one.</param>
    /// <param name="sampleRate">The project's.</param>
    /// <param name="isRealtime">False to export.</param>
    public IPluginEffect Open(PluginInfo info, int sampleRate, bool isRealtime)
    {
        if (info.Module == crashed)
            throw new InvalidOperationException("the app closed while loading it last time, so it has been left out. Open the project again after a restart to try once more.");
        // Only the name comes from the project. It is always one of the installed files.
        var paths = Vst3PluginScanner.EnumerateInstalled().Select(m => m.Path)
            .Where(p => string.Equals(Path.GetFileName(p), info.Module, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (paths.Length == 0)
            throw new FileNotFoundException("it isn't installed.");
        Note(info.Module);
        try
        {
            foreach (var path in paths)
            {
                // These stay loaded, as many plug-ins don't expect to be unloaded.
                if (!modules.TryGetValue(path, out var module))
                    modules[path] = module = Vst3Module.Load(path);
                if (module.GetClasses().FirstOrDefault(c => c.IsEffect && c.ClassId == info.ClassId) is { } found)
                    return new VstEffect(module.CreatePlugin(found, sampleRate, Mixer.MaxFrames, isRealtime));
            }
        }
        finally
        {
            Note(null);
        }
        throw new InvalidOperationException("the file doesn't have this effect in it any more.");
    }

    private void Note(string? module)
    {
        try
        {
            if (module != null)
                File.WriteAllText(notePath, module);
            else
                File.Delete(notePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It only matters if the plug-in then crashes.
        }
    }
}
