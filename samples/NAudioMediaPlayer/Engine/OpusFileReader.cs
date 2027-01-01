using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Concentus;
using NAudio.Wave;

namespace NAudioMediaPlayer.Engine;

/// <summary>Reads an Ogg Opus file as 48 kHz stereo, which is how Opus always works inside.</summary>
public sealed class OpusFileReader : WaveStream
{
    private const int Rate = 48000;
    private const int Channels = 2;
    private const int LongestPacket = Rate * 120 / 1000;

    /// <summary>How long the decoder needs to settle after a jump, according to the Opus specification.</summary>
    private const int PreRoll = Rate * 80 / 1000;

    private readonly FileStream file;
    private readonly OggPackets packets;
    private readonly List<OggPackets.Page> pages;
    private readonly IOpusDecoder decoder;
    private readonly float gain;
    private readonly int preSkip;
    private readonly long frames;
    private readonly float[] decoded = new float[LongestPacket * Channels];
    private int decodedStart;
    private int decodedEnd;
    private long position;
    private long toDrop;

    public OpusFileReader(string path)
    {
        file = File.OpenRead(path);
        try
        {
            packets = new OggPackets(file);
            var head = packets.Read();
            if (head == null || head.Length < 19 || !head.AsSpan(0, 8).SequenceEqual("OpusHead"u8))
                throw new InvalidDataException("This isn't an Opus file.");
            if (head[9] > Channels || head[18] != 0)
                throw new NotSupportedException("Surround Opus files aren't supported.");
            preSkip = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(10));
            gain = MathF.Pow(10f, BinaryPrimitives.ReadInt16LittleEndian(head.AsSpan(16)) / 256f / 20f);
            // After the tags, the audio starts on a new page.
            if (packets.Read() == null)
                throw new InvalidDataException("This Opus file has no audio.");
            pages = packets.ReadIndex();
            frames = Math.Max(0, pages.Select(p => p.Granule).DefaultIfEmpty().Max() - preSkip);
            decoder = OpusCodecFactory.CreateDecoder(Rate, Channels);
            GoTo(0);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public override WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, Channels);

    public override long Length => frames * WaveFormat.BlockAlign;

    public override long Position
    {
        get => position * WaveFormat.BlockAlign;
        set => GoTo(Math.Clamp(value / WaveFormat.BlockAlign, 0, frames));
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var output = MemoryMarshal.Cast<byte, float>(buffer);
        output = output[..(output.Length / Channels * Channels)];
        var total = 0;
        while (total < output.Length && position < frames)
        {
            if (decodedStart == decodedEnd && !Decode())
                break;
            var count = (int)Math.Min(Math.Min(output.Length - total, decodedEnd - decodedStart), (frames - position) * Channels);
            decoded.AsSpan(decodedStart, count).CopyTo(output[total..]);
            decodedStart += count;
            total += count;
            position += count / Channels;
        }
        return total * sizeof(float);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            decoder.Dispose();
            file.Dispose();
        }
        base.Dispose(disposing);
    }

    private void GoTo(long frame)
    {
        position = frame;
        decodedStart = decodedEnd = 0;
        decoder.ResetState();
        if (pages.Count == 0)
            return;
        var target = frame + preSkip;
        long start = 0;
        var chosen = 0;
        long end = 0;
        for (var i = 0; i < pages.Count && end <= target - PreRoll; i++)
        {
            // Packets that began on an earlier page can't be decoded from here.
            if (!pages[i].IsContinued)
                (chosen, start) = (i, end);
            end = Math.Max(end, pages[i].Granule);
        }
        packets.Seek(pages[chosen].Offset);
        toDrop = target - start;
    }

    /// <summary>Decodes until there is something to play.</summary>
    private bool Decode()
    {
        while (packets.Read() is { } packet)
        {
            if (packet.Length == 0)
                continue;
            var count = decoder.Decode(packet, decoded, LongestPacket);
            var drop = (int)Math.Min(toDrop, count);
            toDrop -= drop;
            if (drop == count)
                continue;
            (decodedStart, decodedEnd) = (drop * Channels, count * Channels);
            if (gain != 1f)
            {
                foreach (ref var sample in decoded.AsSpan(decodedStart, decodedEnd - decodedStart))
                    sample *= gain;
            }
            return true;
        }
        return false;
    }
}
