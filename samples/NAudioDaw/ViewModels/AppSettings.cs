using System;
using System.IO;
using System.Text.Json;

namespace NAudioDaw.ViewModels;

/// <summary>What the app remembers between projects.</summary>
public sealed record AppSettings
{
    /// <summary>Null to play through Windows, without recording.</summary>
    public string? AsioDriver { get; init; }

    /// <summary>How much earlier to move recordings, on top of the latency that the driver reports.</summary>
    public double RecordingOffsetMs { get; init; }

    public bool HasMetronome { get; init; }

    public bool HasCountIn { get; init; } = true;

    public static AppSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They will have to be chosen again next time.
        }
    }
}
