using System;
using System.IO;
using System.Reflection;
using NAudio.Midi;
using NUnit.Framework;

namespace NAudio.Core.Tests.Midi;

[TestFixture]
[Category("UnitTest")]
public class SysexEventTests
{
    [Test]
    public void Constructor_SetsAbsoluteTimeAndPayload()
    {
        var payload = new byte[] { 0x01, 0x02 };
        var sysex = new SysexEvent(123, payload);

        Assert.That(sysex.AbsoluteTime, Is.EqualTo(123));
        Assert.That(sysex.CommandCode, Is.EqualTo(MidiCommandCode.Sysex));
        Assert.That(sysex.Channel, Is.EqualTo(1));
        Assert.That(GetData(sysex), Is.EqualTo(payload));
    }

    [Test]
    public void Constructor_ClonesPayload()
    {
        var payload = new byte[] { 0x01, 0x02 };
        var sysex = new SysexEvent(0, payload);

        payload[0] = 0x7F;

        Assert.That(GetData(sysex), Is.EqualTo(new byte[] { 0x01, 0x02 }));
    }

    [Test]
    public void Constructor_RejectsNullPayload()
    {
        Assert.Throws<ArgumentNullException>(() => new SysexEvent(0, null));
    }

    [Test]
    public void ReadSysexEvent_ReadsLengthThenDataAndRemovesTerminator()
    {
        using var ms = new MemoryStream(new byte[] { 0x04, 0x01, 0x02, 0x03, 0xF7 });
        using var br = new BinaryReader(ms);
        var sysex = SysexEvent.ReadSysexEvent(br);

        var data = GetData(sysex);
        Assert.That(data, Is.EqualTo(new byte[] { 0x01, 0x02, 0x03 }));
        Assert.That(ms.Position, Is.EqualTo(5));
    }

    [Test]
    public void ReadSysexEvent_RejectsLengthPastEndOfStream()
    {
        using var ms = new MemoryStream(new byte[] { 0x05, 0x01, 0x02, 0x03, 0xF7 });
        using var br = new BinaryReader(ms);

        Assert.Throws<FormatException>(() => SysexEvent.ReadSysexEvent(br));
    }

    [Test]
    public void ReadNextEvent_ParsesSysexEventAndAssignsBaseFields()
    {
        using var ms = new MemoryStream(new byte[] { 0x05, 0xF0, 0x03, 0x10, 0x20, 0xF7 });
        using var br = new BinaryReader(ms);
        var midiEvent = MidiEvent.ReadNextEvent(br, null);

        Assert.That(midiEvent, Is.TypeOf<SysexEvent>());
        Assert.That(midiEvent.DeltaTime, Is.EqualTo(5));
        Assert.That(midiEvent.Channel, Is.EqualTo(1));
        Assert.That(midiEvent.CommandCode, Is.EqualTo(MidiCommandCode.Sysex));
        Assert.That(GetData((SysexEvent)midiEvent), Is.EqualTo(new byte[] { 0x10, 0x20 }));
    }

    [Test]
    public void Export_WritesDeltaStatusLengthDataAndTerminator()
    {
        var sysex = ReadViaMidiEvent(new byte[] { 0x01, 0x02 });
        sysex.AbsoluteTime = 10;

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        long absoluteTime = 0;
        sysex.Export(ref absoluteTime, writer);

        Assert.That(absoluteTime, Is.EqualTo(10));
        Assert.That(ms.ToArray(), Is.EqualTo(new byte[] { 0x0A, 0xF0, 0x03, 0x01, 0x02, 0xF7 }));
    }

    [Test]
    public void Export_GmSystemOn_WritesLengthBeforePayload()
    {
        // A MIDI file stores the message F0 7E 7F 09 01 F7 as F0 05 7E 7F 09 01 F7
        var sysex = new SysexEvent(0, new byte[] { 0x7E, 0x7F, 0x09, 0x01 });

        Assert.That(ExportToBytes(sysex), Is.EqualTo(new byte[] { 0x00, 0xF0, 0x05, 0x7E, 0x7F, 0x09, 0x01, 0xF7 }));
    }

    [Test]
    public void Export_KeepsPacketWithoutTerminatorUnchanged()
    {
        // First packet of a message that continues in a later F7 packet
        var bytes = new byte[] { 0x00, 0xF0, 0x03, 0x43, 0x12, 0x00 };
        using var ms = new MemoryStream(bytes);
        using var br = new BinaryReader(ms);
        var sysex = (SysexEvent)MidiEvent.ReadNextEvent(br, null);

        Assert.That(sysex.Data, Is.EqualTo(new byte[] { 0x43, 0x12, 0x00 }));
        Assert.That(ExportToBytes(sysex), Is.EqualTo(bytes));
        Assert.That(ExportToBytes(sysex.Clone()), Is.EqualTo(bytes));
    }

    [Test]
    public void ExportedMidiFile_RoundTripsSysexLongerThan127Bytes()
    {
        var payload = new byte[200];
        for (int n = 0; n < payload.Length; n++)
        {
            payload[n] = (byte)(n & 0x7F);
        }
        var events = new MidiEventCollection(0, 480);
        var track = events.AddTrack();
        track.Add(new SysexEvent(0, payload));
        track.Add(new ControlChangeEvent(10, 1, MidiController.MainVolume, 100));
        track.Add(new MetaEvent(MetaEventType.EndTrack, 0, 10));

        using var ms = new MemoryStream();
        MidiFile.Export(ms, events);
        ms.Position = 0;
        var reloaded = new MidiFile(ms, true).Events[0];

        // The length needs two bytes: 201 is 0x81 0x49 as a variable length quantity
        Assert.That(ms.ToArray()[22..26], Is.EqualTo(new byte[] { 0x00, 0xF0, 0x81, 0x49 }));
        Assert.That(reloaded.Count, Is.EqualTo(3));
        Assert.That(((SysexEvent)reloaded[0]).Data, Is.EqualTo(payload));
        Assert.That(reloaded[1], Is.TypeOf<ControlChangeEvent>());
        Assert.That(reloaded[1].AbsoluteTime, Is.EqualTo(10));
    }

    [Test]
    public void Clone_CopiesBaseProperties()
    {
        var sysex = ReadViaMidiEvent(new byte[] { 0x7D, 0x7E });
        sysex.AbsoluteTime = 42;
        sysex.Channel = 4;

        var clone = (SysexEvent)sysex.Clone();

        Assert.That(clone, Is.Not.SameAs(sysex));
        Assert.That(clone.AbsoluteTime, Is.EqualTo(sysex.AbsoluteTime));
        Assert.That(clone.Channel, Is.EqualTo(sysex.Channel));
        Assert.That(clone.CommandCode, Is.EqualTo(sysex.CommandCode));
        Assert.That(clone.DeltaTime, Is.EqualTo(sysex.DeltaTime));
    }

    [Test]
    public void Clone_DeepCopiesDataArray()
    {
        var sysex = ReadViaMidiEvent(new byte[] { 0x01, 0x02, 0x03 });
        var clone = (SysexEvent)sysex.Clone();

        var originalData = GetData(sysex);
        var cloneData = GetData(clone);

        Assert.That(cloneData, Is.EqualTo(originalData));
        Assert.That(cloneData, Is.Not.SameAs(originalData));
    }

    [Test]
    public void Export_IgnoresChannelForSysexStatusByte()
    {
        var sysex = ReadViaMidiEvent(new byte[] { 0x55 });
        sysex.Channel = 6;

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        long absoluteTime = 0;
        sysex.Export(ref absoluteTime, writer);

        var bytes = ms.ToArray();
        Assert.That(bytes[1], Is.EqualTo(0xF0));
    }

    [Test]
    public void ToString_HandlesEmptySysexEvent()
    {
        var sysex = new SysexEvent();

        Assert.DoesNotThrow(() => sysex.ToString());
    }

    [Test]
    public void Data_ReturnsPayloadExcludingFraming()
    {
        var sysex = ReadViaMidiEvent(new byte[] { 0x10, 0x20, 0x30 });

        Assert.That(sysex.Data, Is.EqualTo(new byte[] { 0x10, 0x20, 0x30 }));
    }

    [Test]
    public void Data_ReturnsCopy()
    {
        var sysex = new SysexEvent(0, new byte[] { 0x01, 0x02 });

        sysex.Data[0] = 0x7F; // mutating the returned array must not affect the event

        Assert.That(sysex.Data, Is.EqualTo(new byte[] { 0x01, 0x02 }));
    }

    [Test]
    public void Data_EmptyEvent_ReturnsEmpty()
    {
        Assert.That(new SysexEvent().Data, Is.Empty);
    }

    private static SysexEvent ReadViaMidiEvent(byte[] data)
    {
        var bytes = new byte[3 + data.Length + 1];
        bytes[0] = 0x00;
        bytes[1] = 0xF0;
        bytes[2] = (byte)(data.Length + 1);
        Array.Copy(data, 0, bytes, 3, data.Length);
        bytes[bytes.Length - 1] = 0xF7;

        using var ms = new MemoryStream(bytes);
        using var br = new BinaryReader(ms);
        return (SysexEvent)MidiEvent.ReadNextEvent(br, null);
    }

    private static byte[] ExportToBytes(MidiEvent midiEvent)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        long absoluteTime = 0;
        midiEvent.Export(ref absoluteTime, writer);
        return ms.ToArray();
    }

    private static byte[] GetData(SysexEvent sysex)
    {
        var field = typeof(SysexEvent).GetField("data", BindingFlags.Instance | BindingFlags.NonPublic);
        return (byte[])field.GetValue(sysex);
    }
}
