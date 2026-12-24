using System.IO;
using NAudio.Midi;
using NUnit.Framework;

namespace NAudio.Core.Tests.Midi;

[TestFixture]
[Category("UnitTest")]
public class SmpteOffsetEventTests
{
    [Test]
    public void ConstructorSetsProperties()
    {
        var smpteOffsetEvent = new SmpteOffsetEvent(1, 2, 3, 4, 5);

        Assert.That(smpteOffsetEvent.CommandCode, Is.EqualTo(MidiCommandCode.MetaEvent));
        Assert.That(smpteOffsetEvent.MetaEventType, Is.EqualTo(MetaEventType.SmpteOffset));
        Assert.That(smpteOffsetEvent.AbsoluteTime, Is.EqualTo(0));
        Assert.That(smpteOffsetEvent.Hours, Is.EqualTo(1));
        Assert.That(smpteOffsetEvent.Minutes, Is.EqualTo(2));
        Assert.That(smpteOffsetEvent.Seconds, Is.EqualTo(3));
        Assert.That(smpteOffsetEvent.Frames, Is.EqualTo(4));
        Assert.That(smpteOffsetEvent.SubFrames, Is.EqualTo(5));
    }

    [Test]
    public void ExportWritesDeltaMetaTypeLengthAndData()
    {
        var smpteOffsetEvent = new SmpteOffsetEvent(1, 2, 3, 4, 5) { AbsoluteTime = 10 };

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        long absoluteTime = 0;
        smpteOffsetEvent.Export(ref absoluteTime, writer);

        Assert.That(absoluteTime, Is.EqualTo(10));
        Assert.That(ms.ToArray(), Is.EqualTo(new byte[] { 0x0A, 0xFF, 0x54, 0x05, 0x01, 0x02, 0x03, 0x04, 0x05 }));
    }
}
