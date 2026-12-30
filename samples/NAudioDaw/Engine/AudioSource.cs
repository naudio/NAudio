using System;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>
/// A WAV file that is read a block at a time. One thread loads and drops the blocks, and another can
/// look at the ones that are there at any time.
/// </summary>
internal sealed class AudioSource : IDisposable
{
    /// <summary>Small enough for the garbage collector to clear up cheaply.</summary>
    public const int BlockFrames = 8192;

    private readonly string name;
    private readonly WaveFileReader reader;
    private readonly ISampleProvider samples;
    private readonly float[]?[] blocks;

    /// <exception cref="InvalidDataException">The file isn't one that can be played without converting it.</exception>
    public AudioSource(string path, int sampleRate)
    {
        name = Path.GetFileName(path);
        reader = new WaveFileReader(path);
        if (!CanPlay(reader.WaveFormat, sampleRate))
        {
            reader.Dispose();
            throw new InvalidDataException("The file has been replaced by one in another format.");
        }
        samples = reader.ToSampleProvider();
        Channels = reader.WaveFormat.Channels;
        Frames = reader.Length / reader.WaveFormat.BlockAlign;
        blocks = new float[]?[(Frames + BlockFrames - 1) / BlockFrames];
    }

    public int Channels { get; }

    public long Frames { get; }

    /// <summary>Set if part of the file couldn't be read. That part is silent.</summary>
    public string? Problem { get; private set; }

    /// <summary>The number of frames in a file, or null if it must be converted before it can be played.</summary>
    public static long? CountFrames(string path, int sampleRate)
    {
        if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            return null;
        using var reader = new WaveFileReader(path);
        return CanPlay(reader.WaveFormat, sampleRate) ? reader.Length / reader.WaveFormat.BlockAlign : null;
    }

    /// <summary>The samples, interleaved, or null if they haven't been loaded.</summary>
    public float[]? GetBlock(long index) => Volatile.Read(ref blocks[index]);

    public void Load(long index)
    {
        // The last block has silence after the end of the file.
        var block = new float[BlockFrames * Channels];
        try
        {
            reader.Position = index * BlockFrames * reader.WaveFormat.BlockAlign;
            var filled = 0;
            int read;
            while (filled < block.Length && (read = samples.Read(block.AsSpan(filled))) > 0)
                filled += read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = $"{name}: {ex.Message}"; // the drive may have been unplugged
        }
        Volatile.Write(ref blocks[index], block);
    }

    public void Drop(long index) => Volatile.Write(ref blocks[index], null);

    /// <summary>Closes the file. Blocks that are already loaded can still be used.</summary>
    public void Dispose() => reader.Dispose();

    private static bool CanPlay(WaveFormat format, int sampleRate)
    {
        var standard = format.AsStandardWaveFormat();
        return format.SampleRate == sampleRate && format.Channels is 1 or 2 && standard.Encoding switch
        {
            WaveFormatEncoding.Pcm => standard.BitsPerSample is 8 or 16 or 24 or 32,
            WaveFormatEncoding.IeeeFloat => standard.BitsPerSample is 32 or 64,
            _ => false,
        };
    }
}
