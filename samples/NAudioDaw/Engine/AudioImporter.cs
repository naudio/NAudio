using System;
using System.IO;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NAudioDaw.Engine;

/// <summary>Makes clips from audio files.</summary>
public static class AudioImporter
{
    /// <summary>
    /// Uses a WAV file where it is, if it has the right sample rate. Anything else is converted to one in
    /// the project's folder: other formats can be slow to seek in, or not land on the exact sample.
    /// </summary>
    /// <param name="path">Any file that <see cref="AudioFileReader"/> can read. Channels after the second are left out.</param>
    /// <param name="sampleRate">The project's sample rate.</param>
    /// <param name="projectFolder">The project's folder.</param>
    /// <param name="cancellation">Stops a conversion, and deletes what there is of it.</param>
    public static Clip Import(string path, int sampleRate, string projectFolder, CancellationToken cancellation = default)
    {
        path = Path.GetFullPath(path);
        if (AudioSource.CountFrames(path, sampleRate) is not { } frames)
            (path, frames) = Convert(path, sampleRate, Path.Combine(projectFolder, ProjectFile.AudioFolder), cancellation);
        if (frames == 0)
            throw new InvalidDataException("There is no audio in this file.");
        var relative = Path.GetRelativePath(projectFolder, path);
        var isInside = !Path.IsPathRooted(relative) && !relative.StartsWith("..", StringComparison.Ordinal);
        return new Clip(isInside ? relative : path, frames);
    }

    private static (string Path, long Frames) Convert(string path, int sampleRate, string folder, CancellationToken cancellation)
    {
        using var reader = new AudioFileReader(path);
        ISampleProvider source = reader;
        if (reader.WaveFormat.SampleRate != sampleRate)
            source = new WdlResamplingSampleProvider(reader, sampleRate);
        var channels = source.WaveFormat.Channels;
        var kept = Math.Min(channels, 2);
        var buffer = new float[4096 * channels];
        var converted = MakeUnique(folder, Path.GetFileNameWithoutExtension(path));
        Directory.CreateDirectory(folder);
        long frames = 0;
        try
        {
            using var writer = new WaveFileWriter(converted, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, kept));
            int read;
            while ((read = source.Read(buffer) / channels) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var i = 0; i < read; i++)
                {
                    for (var channel = 0; channel < kept; channel++)
                        writer.WriteSample(buffer[i * channels + channel]);
                }
                frames += read;
            }
        }
        catch
        {
            File.Delete(converted);
            throw;
        }
        if (frames == 0)
            File.Delete(converted);
        return (converted, frames);
    }

    /// <summary>Finds a name for a WAV file that isn't taken.</summary>
    internal static string MakeUnique(string folder, string name)
    {
        var path = Path.Combine(folder, name + ".wav");
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{name} ({i}).wav");
        return path;
    }
}
