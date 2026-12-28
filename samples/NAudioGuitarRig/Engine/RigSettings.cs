using System;
using System.IO;
using System.Text.Json;

namespace NAudioGuitarRig.Engine;

/// <summary>The audio setup that last worked, kept between runs.</summary>
public sealed record RigSettings(string? Driver = null, int InputNumber = 1, int? BufferFrames = null)
{
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioGuitarRig", "settings.json");

    /// <summary>Reads the settings, or gives the defaults if there are none or they can't be read.</summary>
    public static RigSettings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<RigSettings>(File.ReadAllText(path)) ?? new RigSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new RigSettings();
        }
    }

    /// <summary>Saves the settings. Failing to is not worth interrupting the music for.</summary>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
