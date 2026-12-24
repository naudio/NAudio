using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudio.Tests.Shared;
using NUnit.Framework;

namespace NAudio.Core.Tests.Aiff;

[TestFixture]
[Category("UnitTest")]
public class AiffFileWriterTests
{
    [Test]
    public void ReaderShouldReadBackSameDataWrittenWithWrite()
    {
        var sourceData = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60 };
        var format = new WaveFormat(16000, 24, 1);

        var roundTripped = WriteAndRead(format, writer => writer.Write(sourceData, 0, sourceData.Length));

        Assert.That(roundTripped, Is.EqualTo(sourceData));
    }

    [Test]
    public void WriteWithOffsetAndCountShouldWriteOnlyRequestedSlice()
    {
        var sourceData = new byte[] { 0xAA, 0x11, 0x22, 0x33, 0x44, 0xBB };
        var expectedSlice = new byte[] { 0x11, 0x22, 0x33, 0x44 };
        var format = new WaveFormat(16000, 16, 1);

        var roundTripped = WriteAndRead(format, writer => writer.Write(sourceData, 1, 4));

        Assert.That(roundTripped, Is.EqualTo(expectedSlice));
    }

    [Test]
    public void WriteSample16BitShouldRoundTripExpectedPcmValue()
    {
        var format = new WaveFormat(44100, 16, 1);

        var roundTripped = WriteAndRead(format, writer => writer.WriteSample(1.0f));

        Assert.That(roundTripped, Is.EqualTo(new byte[] { 0xFF, 0x7F }));
    }

    [Test]
    public void WriteSample24BitShouldRoundTripExpectedPcmValue()
    {
        var format = new WaveFormat(44100, 24, 1);

        var roundTripped = WriteAndRead(format, writer =>
        {
            writer.WriteSample(1.0f);
            writer.WriteSample(0.5f);
        });

        Assert.That(roundTripped, Is.EqualTo(new byte[] { 0xFF, 0xFF, 0x7F, 0xFF, 0xFF, 0x3F }));
    }

    [Test]
    public void WriteSample32BitExtensiblePcmShouldWriteIntegerSample()
    {
        var format = CreateExtensiblePcm32(1);

        var roundTripped = WriteAndRead(format, writer => writer.WriteSample(0.5f));

        Assert.That(BitConverter.ToInt32(roundTripped), Is.EqualTo(int.MaxValue / 2));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void ExtensibleFloatIsWrittenAsFloatByEveryWriteMethod(int channels)
    {
        var format = new WaveFormatExtensible(44100, 32, channels); // 32 bit defaults to an IEEE float SubFormat
        float[] samples = [0f, 0.25f, -0.25f, -1f];
        short[] shorts = [0, 8192, -8192, -32768]; // the same values as 16 bit samples
        var bytes = new byte[samples.Length * 4];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);

        Action<AiffFileWriter>[] writeActions =
        [
            writer => writer.Write(bytes, 0, bytes.Length),
            writer => writer.WriteSamples(samples, 0, samples.Length),
            writer => writer.WriteSamples(shorts, 0, shorts.Length)
        ];
        foreach (var writeAction in writeActions)
        {
            var ms = new MemoryStream();
            using (var writer = new AiffFileWriter(ms, format))
            {
                writeAction(writer);
                Assert.That(writer.Length, Is.EqualTo(bytes.Length));
            }

            ms.Position = 0;
            using var reader = new AiffFileReader(ms);
            Assert.That(reader.WaveFormat, Is.EqualTo(WaveFormat.CreateIeeeFloatWaveFormat(44100, channels)));
            var readBack = new byte[bytes.Length];
            Assert.That(reader.Read(readBack, 0, readBack.Length), Is.EqualTo(bytes.Length));
            Assert.That(readBack, Is.EqualTo(bytes));
        }
    }

    [Test]
    public void ExtensiblePcm32IsWrittenAsPlainAiff()
    {
        var ms = new MemoryStream();
        using (var writer = new AiffFileWriter(ms, CreateExtensiblePcm32(2)))
        {
            writer.Write(new byte[8], 0, 8);
        }

        Assert.That(ms.ToArray().AsSpan(8, 4).ToArray(), Is.EqualTo("AIFF"u8.ToArray()));
        ms.Position = 0;
        using var reader = new AiffFileReader(ms);
        Assert.That(reader.WaveFormat.Encoding, Is.EqualTo(WaveFormatEncoding.Pcm));
    }

    private static WaveFormatExtensible CreateExtensiblePcm32(int channels) =>
        new(44100, 32, channels, AudioMediaSubtypes.MEDIASUBTYPE_PCM, 32, 0);

    [Test]
    public void WriteSampleShouldSupportIeeeFloatFormat()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);

        var roundTripped = WriteAndRead(format, writer => writer.WriteSample(0.5f));

        Assert.That(roundTripped, Is.EqualTo(BitConverter.GetBytes(0.5f)));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void IeeeFloatIsWrittenAsAifcAndReadBackAsFloat(int channels)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, channels);
        float[] samples = [0f, 0.25f, -0.25f, 1f, -1f, 1.5f];
        var ms = new MemoryStream();
        using (var writer = new AiffFileWriter(ms, format))
        {
            writer.WriteSamples(samples, 0, samples.Length);
        }

        // FORM header (12 bytes), FVER (12), then COMM: id, size, channels (2), frames (4), bits (2), rate (10), type (4), name (2)
        var file = ms.ToArray();
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(4)), Is.EqualTo(file.Length - 8));
        Assert.That(file.AsSpan(8, 8).ToArray(), Is.EqualTo("AIFCFVER"u8.ToArray()));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(28)), Is.EqualTo(24));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(34)), Is.EqualTo(samples.Length / channels));
        Assert.That(file.AsSpan(50, 4).ToArray(), Is.EqualTo("fl32"u8.ToArray()));
        Assert.That(file.AsSpan(56, 4).ToArray(), Is.EqualTo("SSND"u8.ToArray()));

        ms.Position = 0;
        using var reader = new AiffFileReader(ms);
        Assert.That(reader.WaveFormat, Is.EqualTo(format));
        var readBack = new float[samples.Length];
        Assert.That(reader.ToSampleProvider().Read(readBack), Is.EqualTo(samples.Length));
        Assert.That(readBack, Is.EqualTo(samples));
    }

    [Test]
    public void WriteSamplesShortTo24BitShouldScaleTo24BitRange()
    {
        var format = new WaveFormat(44100, 24, 1);
        var samples = new short[] { 1, 2 };

        var roundTripped = WriteAndRead(format, writer => writer.WriteSamples(samples, 0, samples.Length));

        Assert.That(roundTripped, Is.EqualTo(new byte[] { 0x00, 0x01, 0x00, 0x00, 0x02, 0x00 }));
    }

    [Test]
    public void WriteSamplesShortTo32BitShouldScaleTo32BitRange()
    {
        var format = CreateExtensiblePcm32(1);
        var samples = new short[] { 1 };

        var roundTripped = WriteAndRead(format, writer => writer.WriteSamples(samples, 0, samples.Length));

        Assert.That(roundTripped, Is.EqualTo(new byte[] { 0x00, 0x00, 0x01, 0x00 }));
    }

    [Test]
    public void CreateAiffFileShouldCreateFileWithExpectedFormatAndLength()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".aiff");
        const int expectedLength = 3000;
        var format = new WaveFormat(22050, 16, 2);

        try
        {
            AiffFileWriter.CreateAiffFile(tempFile, new NullWaveStream(format, expectedLength));

            using var reader = new AiffFileReader(tempFile);
            Assert.That(reader.WaveFormat.SampleRate, Is.EqualTo(format.SampleRate));
            Assert.That(reader.WaveFormat.BitsPerSample, Is.EqualTo(format.BitsPerSample));
            Assert.That(reader.WaveFormat.Channels, Is.EqualTo(format.Channels));
            Assert.That(reader.Length, Is.EqualTo(expectedLength));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [TestCase(8, 1)]
    [TestCase(16, 2)]
    [TestCase(24, 1)]
    [TestCase(32, 2)]
    public void HeaderAndLengthCountOnlyTheAudioData(int bitsPerSample, int channels)
    {
        const int frames = 100;
        var format = new WaveFormat(44100, bitsPerSample, channels);
        var sourceData = new byte[frames * format.BlockAlign];
        var ms = new MemoryStream();
        using (var writer = new AiffFileWriter(ms, format))
        {
            Assert.That(writer.Length, Is.Zero);
            writer.Write(sourceData, 0, sourceData.Length);
            Assert.That(writer.Length, Is.EqualTo(sourceData.Length));
            Assert.That(writer.Position, Is.EqualTo(sourceData.Length));
        }

        // FORM header (12 bytes), then COMM: id, size, channels (2), number of sample frames (4)
        var header = ms.ToArray();
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(22)), Is.EqualTo(frames));
        // SSND follows the 18 byte COMM chunk; its size includes the offset and block size fields
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(42)), Is.EqualTo(sourceData.Length + 8));
    }

    [Test]
    public void StreamConstructorLeavesCallerSuppliedStreamOpen()
    {
        // The stream constructor must not dispose a stream the caller handed in. Disposing
        // the writer still finalizes the header, but leaves the MemoryStream usable.
        var ms = new MemoryStream();
        var sourceData = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60 };
        using (var writer = new AiffFileWriter(ms, new WaveFormat(16000, 24, 1)))
        {
            writer.Write(sourceData, 0, sourceData.Length);
        }

        // If the writer had disposed ms, accessing it would throw ObjectDisposedException.
        Assert.That(ms.CanRead, Is.True, "Caller's stream should still be open");
        ms.Position = 0;
        using var reader = new AiffFileReader(ms);
        var buffer = new byte[(int)reader.Length];
        var read = reader.Read(buffer, 0, buffer.Length);
        Assert.That(read, Is.EqualTo(buffer.Length));
        Assert.That(buffer, Is.EqualTo(sourceData));
    }

    // AIFF 8-bit PCM is signed; the bytes handed to Write are unsigned (WAV-style), so the
    // writer must flip the sign bit. Asserting on the raw on-disk SSND bytes (rather than a
    // round-trip, where the reader's matching flip would cancel the bug out). See #1178.
    [Test]
    public void Write8BitStoresSignedSamplesOnDisk()
    {
        var ms = new MemoryStream();
        var format = new WaveFormat(8000, 8, 1);
        var unsignedInput = new byte[] { 0x80, 0x8A, 0x00, 0xFF }; // 128 (silence), 138, 0, 255

        using (var writer = new AiffFileWriter(ms, format))
        {
            writer.Write(unsignedInput, 0, unsignedInput.Length);
        }

        var onDisk = ExtractSsndSoundData(ms.ToArray());
        Assert.That(onDisk, Is.EqualTo(new byte[] { 0x00, 0x0A, 0x80, 0x7F })); // unsigned ^ 0x80
    }

    [Test]
    public void Write8BitDoesNotMutateCallerBuffer()
    {
        var ms = new MemoryStream();
        var format = new WaveFormat(8000, 8, 1);
        var input = new byte[] { 0x80, 0x8A, 0x00, 0xFF };
        var original = (byte[])input.Clone();

        using (var writer = new AiffFileWriter(ms, format))
        {
            writer.Write(input, 0, input.Length);
        }

        Assert.That(input, Is.EqualTo(original));
    }

    [Test]
    public void EightBitRoundTripsThroughWriterAndReader()
    {
        var format = new WaveFormat(8000, 8, 1);
        var unsigned = new byte[] { 0x00, 0x40, 0x80, 0xC0, 0xFF, 0x8A };

        var roundTripped = WriteAndRead(format, writer => writer.Write(unsigned, 0, unsigned.Length));

        Assert.That(roundTripped, Is.EqualTo(unsigned));
    }

    // Locates the SSND chunk's sound data within a written AIFF file.
    [Test]
    public void LargeWriteRoundTripsThroughWriterAndReader()
    {
        // Larger than the writer's stack buffer, so this exercises the pooled-buffer path
        var sourceData = new byte[4096];
        for (int i = 0; i < sourceData.Length; i++)
        {
            sourceData[i] = (byte)(i * 7);
        }
        var format = new WaveFormat(44100, 16, 2);

        var roundTripped = WriteAndRead(format, writer => writer.Write(sourceData, 0, sourceData.Length));

        Assert.That(roundTripped, Is.EqualTo(sourceData));
    }

    [Test]
    public void SuccessiveWritesOfDifferentSizesRoundTrip()
    {
        // The writer reuses its scratch buffer, so a small write after a large one must only use the requested length
        var large = new byte[4096];
        for (int i = 0; i < large.Length; i++)
        {
            large[i] = (byte)(i * 3);
        }
        var small = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var format = new WaveFormat(44100, 16, 2);

        var roundTripped = WriteAndRead(format, writer =>
        {
            writer.Write(large, 0, large.Length);
            writer.Write(small, 0, small.Length);
        });

        Assert.That(roundTripped, Is.EqualTo(large.Concat(small).ToArray()));
    }

    [TestCase(8, 101, true)]
    [TestCase(8, 100, false)]
    [TestCase(24, 101, true)]
    [TestCase(24, 100, false)]
    public void OddLengthSoundDataIsFollowedByPadByte(int bitsPerSample, int frames, bool expectPadByte)
    {
        var format = new WaveFormat(44100, bitsPerSample, 1);
        var sourceData = Enumerable.Repeat((byte)0x11, frames * format.BlockAlign).ToArray();
        var ms = new MemoryStream();
        using (var writer = new AiffFileWriter(ms, format))
        {
            writer.Write(sourceData, 0, sourceData.Length);
        }

        const int headerLength = 54; // up to the start of the sound data
        var aiff = ms.ToArray();
        Assert.That(aiff, Has.Length.EqualTo(headerLength + sourceData.Length + (expectPadByte ? 1 : 0)));
        if (expectPadByte)
        {
            Assert.That(aiff[^1], Is.Zero);
        }
        // The FORM size includes the pad byte, but the SSND size does not
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(aiff.AsSpan(4)), Is.EqualTo(aiff.Length - 8));
        Assert.That(BinaryPrimitives.ReadUInt32BigEndian(aiff.AsSpan(42)), Is.EqualTo(sourceData.Length + 8));

        ms.Position = 0;
        using var reader = new AiffFileReader(ms);
        var roundTripped = new byte[sourceData.Length + format.BlockAlign];
        Assert.That(reader.Read(roundTripped, 0, roundTripped.Length), Is.EqualTo(sourceData.Length));
        Assert.That(roundTripped.Take(sourceData.Length), Is.EqualTo(sourceData));
    }

    private static byte[] ExtractSsndSoundData(byte[] aiff)
    {
        for (int i = 0; i + 16 <= aiff.Length; i++)
        {
            if (aiff[i] == (byte)'S' && aiff[i + 1] == (byte)'S' &&
                aiff[i + 2] == (byte)'N' && aiff[i + 3] == (byte)'D')
            {
                int ckSize = (aiff[i + 4] << 24) | (aiff[i + 5] << 16) | (aiff[i + 6] << 8) | aiff[i + 7];
                int dataLength = ckSize - 8; // minus the offset(4) + blockSize(4) fields
                return aiff.AsSpan(i + 16, dataLength).ToArray();
            }
        }
        throw new InvalidOperationException("SSND chunk not found");
    }

    private static byte[] WriteAndRead(WaveFormat format, Action<AiffFileWriter> writeAction)
    {
        var ms = new MemoryStream();

        using (var writer = new AiffFileWriter(ms, format))
        {
            writeAction(writer);
        }

        ms.Position = 0;
        using var reader = new AiffFileReader(ms);
        var buffer = new byte[(int)reader.Length];
        var read = reader.Read(buffer, 0, buffer.Length);
        Assert.That(read, Is.EqualTo(buffer.Length));
        return buffer;
    }
}
