using System;
using System.IO;
using System.Text;

namespace NAudio.Midi;

/// <summary>
/// Represents a MIDI sysex message
/// </summary>
public class SysexEvent : MidiEvent
{
    private const byte EndByte = 0xF7;

    private byte[] data;
    // A sysex message split over several packets has no 0xF7 at the end of its first packet
    private bool isUnterminated;

    /// <summary>
    /// Creates a new sysex event
    /// </summary>
    public SysexEvent()
        : base(0, 1, MidiCommandCode.Sysex)
    {
        data = [];
    }

    /// <summary>
    /// Creates a new sysex event with the specified payload.
    /// Payload data should not include the 0xF0 status byte or the 0xF7 terminator byte.
    /// </summary>
    /// <param name="absoluteTime">Absolute time of this event</param>
    /// <param name="data">Sysex payload bytes (excluding 0xF0/0xF7)</param>
    public SysexEvent(long absoluteTime, byte[] data)
        : base(absoluteTime, 1, MidiCommandCode.Sysex)
    {
        ArgumentNullException.ThrowIfNull(data);
        this.data = (byte[])data.Clone();
    }

    /// <summary>
    /// The sysex payload bytes, excluding the leading 0xF0 status byte and the 0xF7 terminator
    /// (the same form the constructor accepts). Returns a copy, so mutating it does not affect
    /// this event.
    /// </summary>
    public byte[] Data => (byte[])(data ?? []).Clone();

    /// <summary>
    /// Reads a sysex message from a MIDI file, positioned just after the 0xF0 status byte.
    /// In a MIDI file this is followed by the number of bytes in the message (a variable length
    /// quantity that includes the 0xF7 terminator) and then by the bytes themselves.
    /// </summary>
    /// <param name="br">Stream of MIDI data</param>
    /// <returns>a new sysex message</returns>
    public static SysexEvent ReadSysexEvent(BinaryReader br)
    {
        int length = ReadVarInt(br);
        byte[] message = br.ReadBytes(length);
        if (message.Length != length)
        {
            throw new FormatException("Failed to read sysex data fully");
        }

        bool isTerminated = length > 0 && message[^1] == EndByte;
        return new SysexEvent
        {
            data = isTerminated ? message[..^1] : message,
            isUnterminated = !isTerminated
        };
    }

    /// <summary>
    /// Creates a deep clone of this MIDI event.
    /// </summary>
    public override MidiEvent Clone()
    {
        var clone = (SysexEvent)MemberwiseClone();
        clone.data = (byte[])data.Clone();
        return clone;
    }

    /// <summary>
    /// Describes this sysex message
    /// </summary>
    /// <returns>A string describing the sysex message</returns>
    public override string ToString()
    {
        var sysexData = data ?? [];
        var sb = new StringBuilder();
        foreach (byte b in sysexData)
        {
            sb.AppendFormat("{0:X2} ", b);
        }
        return $"{this.AbsoluteTime} Sysex: {sysexData.Length} bytes\r\n{sb}";
    }

    /// <summary>
    /// Calls base class export first, then exports the data 
    /// specific to this event
    /// <seealso cref="MidiEvent.Export">MidiEvent.Export</seealso>
    /// </summary>
    public override void Export(ref long absoluteTime, BinaryWriter writer)
    {
        base.Export(ref absoluteTime, writer);
        var sysexData = data ?? [];
        WriteVarInt(writer, isUnterminated ? sysexData.Length : sysexData.Length + 1);
        writer.Write(sysexData, 0, sysexData.Length);
        if (!isUnterminated)
        {
            writer.Write(EndByte);
        }
    }
}
