using System.IO;
using NAudio.Midi;
using NUnit.Framework;

namespace NAudio.Core.Tests.Midi;

[TestFixture]
[Category("UnitTest")]
public class TrackSequenceNumberEventTests
{
    [Test]
    public void ConstructorSetsProperties()
    {
        var sequenceNumberEvent = new TrackSequenceNumberEvent(0x1234);

        Assert.That(sequenceNumberEvent.CommandCode, Is.EqualTo(MidiCommandCode.MetaEvent));
        Assert.That(sequenceNumberEvent.MetaEventType, Is.EqualTo(MetaEventType.TrackSequenceNumber));
        Assert.That(sequenceNumberEvent.AbsoluteTime, Is.EqualTo(0));
    }

    [Test]
    public void ExportWritesDeltaMetaTypeLengthAndData()
    {
        var sequenceNumberEvent = new TrackSequenceNumberEvent(0x1234);

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        long absoluteTime = 0;
        sequenceNumberEvent.Export(ref absoluteTime, writer);

        Assert.That(ms.ToArray(), Is.EqualTo(new byte[] { 0x00, 0xFF, 0x00, 0x02, 0x12, 0x34 }));
    }
}
