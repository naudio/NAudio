using System.IO;
using System.Text;
using NAudio.Core.Tests.Utils;
using NAudio.Wave;
using NUnit.Framework;

namespace NAudio.Core.Tests.Mp3;

[TestFixture]
[Category("UnitTest")]
public class XingHeaderTests
{
    // MPEG-2 Layer III, 8 kbps, 24 kHz, no CRC: the smallest frame there is, 24 bytes
    private static Mp3Frame TinyFrame(bool mono, string tag, uint flags)
    {
        var frame = new byte[24];
        frame[0] = 0xFF;
        frame[1] = 0xF3;
        frame[2] = 0x14;
        frame[3] = mono ? (byte)0xC0 : (byte)0x00;
        int offset = mono ? 13 : 21;
        var tagBytes = Encoding.ASCII.GetBytes(tag);
        for (int i = 0; i < tagBytes.Length && offset + i < frame.Length; i++) frame[offset + i] = tagBytes[i];
        if (offset + 8 <= frame.Length)
        {
            frame[offset + 4] = (byte)(flags >> 24);
            frame[offset + 5] = (byte)(flags >> 16);
            frame[offset + 6] = (byte)(flags >> 8);
            frame[offset + 7] = (byte)flags;
        }
        var loaded = Mp3Frame.LoadFromStream(new MemoryStream(frame));
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded.FrameLength, Is.EqualTo(24));
        return loaded;
    }

    [Test]
    public void FrameTooSmallToHoldATagHasNoXingHeader()
    {
        // the stereo side-info offset (21) leaves no room for the tag in a 24-byte frame
        var frame = TinyFrame(mono: false, "Xing", 0);
        Assert.That(XingHeader.LoadXingHeader(frame), Is.Null);
    }

    [Test]
    public void TagWhoseFlaggedFieldsDoNotFitIsIgnored()
    {
        // frames + bytes + TOC + VBR scale: 112 bytes of fields in an 24-byte frame
        var frame = TinyFrame(mono: true, "Xing", 0xF);
        Assert.That(XingHeader.LoadXingHeader(frame), Is.Null);
    }

    [Test]
    public void TagWithFieldsThatFitIsRead()
    {
        var frame = TinyFrame(mono: true, "Info", 0);
        Assert.That(XingHeader.LoadXingHeader(frame), Is.Not.Null);
    }

    // The encoder's tag follows whichever of the Xing fields there are.
    private static XingHeader HeaderWithEncoderTag(byte flags, string encoder)
    {
        var bytes = SyntheticMp3.CreateFrames(1);
        Encoding.ASCII.GetBytes("Info").CopyTo(bytes, 36);
        bytes[43] = flags;
        int offset = 44 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
        Encoding.ASCII.GetBytes(encoder).CopyTo(bytes, offset);
        // 576 is 0x240 and 1234 is 0x4D2
        bytes[offset + 21] = 0x24;
        bytes[offset + 22] = 0x04;
        bytes[offset + 23] = 0xD2;
        var frame = Mp3Frame.LoadFromStream(new MemoryStream(bytes));
        Assert.That(frame, Is.Not.Null);
        var header = XingHeader.LoadXingHeader(frame);
        Assert.That(header, Is.Not.Null);
        return header;
    }

    [Test]
    public void EncoderDelayAndPaddingAreRead([Values(0, 1, 3, 7, 15)] byte flags, [Values("LAME3.100", "Lavc60.3", "Lavf")] string encoder)
    {
        var header = HeaderWithEncoderTag(flags, encoder);
        Assert.That(header.EncoderDelay, Is.EqualTo(576));
        Assert.That(header.EncoderPadding, Is.EqualTo(1234));
    }

    [Test]
    public void EncoderDelayIsUnknownForOtherEncoders()
    {
        var header = HeaderWithEncoderTag(15, "Other");
        Assert.That(header.EncoderDelay, Is.EqualTo(-1));
        Assert.That(header.EncoderPadding, Is.EqualTo(-1));
    }

    [Test]
    public void EncoderDelayIsUnknownWhenThereIsNoRoomForIt()
    {
        // the header fits in this 24-byte frame, but nothing after it does
        var header = XingHeader.LoadXingHeader(TinyFrame(mono: true, "Info", 0));
        Assert.That(header, Is.Not.Null);
        Assert.That(header.EncoderDelay, Is.EqualTo(-1));
        Assert.That(header.EncoderPadding, Is.EqualTo(-1));
    }

    // MPEG-2.5 Layer III, 16 kbps, 11.025 kHz, mono, no CRC: 104-byte frames. The first one
    // carries a Xing tag; MPEG-2.5 has the MPEG-2 side info size, so the tag is at 4 + 9 = 13.
    private static byte[] Mpeg25Stream(int audioFrames)
    {
        var bytes = new byte[(audioFrames + 1) * 104];
        for (int o = 0; o < bytes.Length; o += 104)
        {
            bytes[o] = 0xFF;
            bytes[o + 1] = 0xE3;
            bytes[o + 2] = 0x20;
            bytes[o + 3] = 0xC0;
        }
        Encoding.ASCII.GetBytes("Xing").CopyTo(bytes, 13);
        bytes[20] = 0x01; // flags: frames field present
        bytes[24] = (byte)audioFrames;
        return bytes;
    }

    [Test]
    public void Mpeg25TagIsRead()
    {
        var frame = Mp3Frame.LoadFromStream(new MemoryStream(Mpeg25Stream(47)));
        Assert.That(frame, Is.Not.Null);
        Assert.That(frame.MpegVersion, Is.EqualTo(MpegVersion.Version25));

        var xing = XingHeader.LoadXingHeader(frame);
        Assert.That(xing, Is.Not.Null);
        Assert.That(xing.Frames, Is.EqualTo(47));
    }

    [Test]
    public void Mpeg25TagGivesExactLength()
    {
        using var reader = new Mp3FileReaderBase(new MemoryStream(Mpeg25Stream(47)), fmt => new FakeMp3FrameDecompressor(fmt));
        Assert.That(reader.XingHeader, Is.Not.Null);
        Assert.That(reader.IsLengthExact, Is.True);
        Assert.That(reader.Length, Is.EqualTo(47 * 576 * reader.WaveFormat.BlockAlign));
    }
}
