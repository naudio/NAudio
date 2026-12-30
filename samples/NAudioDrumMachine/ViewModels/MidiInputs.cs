using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using NAudio.Midi;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>A MIDI input to choose. <paramref name="Id"/> is null for none.</summary>
public sealed record MidiChoice(string? Id, string Name);

/// <summary>Lists the MIDI inputs and listens to the chosen one.</summary>
public sealed class MidiInputs : ObservableObject, IDisposable
{
    private static readonly MidiChoice None = new(null, "No MIDI input");

    private readonly Action<int, int> play;
    private readonly Action<string> report;
    private MidiChoice selected = None;
    private WinRTMidiIn? input;
    private int openings;

    /// <param name="play">Called with a note and velocity, on the MIDI thread so that nothing delays it.</param>
    /// <param name="report">Shows a message.</param>
    public MidiInputs(Action<int, int> play, Action<string> report)
    {
        this.play = play;
        this.report = report;
    }

    public ObservableCollection<MidiChoice> Choices { get; } = [None];

    public MidiChoice Selected
    {
        get => selected;
        set
        {
            // The list box clears its selection when the chosen device is unplugged.
            if (Set(ref selected, value ?? None))
                _ = OpenAsync();
        }
    }

    /// <summary>Looks for devices again, and chooses one if it is there.</summary>
    public async Task RefreshAsync(string? idToSelect = null)
    {
        try
        {
            var devices = await WinRTMidiIn.GetDevicesAsync();
            foreach (var gone in Choices.Where(c => c.Id != null && devices.All(d => d.Id != c.Id)).ToList())
                Choices.Remove(gone);
            foreach (var device in devices.Where(d => Choices.All(c => c.Id != d.Id)))
                Choices.Add(new MidiChoice(device.Id, device.Name));
            if (idToSelect != null && Choices.FirstOrDefault(c => c.Id == idToSelect) is { } choice)
                Selected = choice;
        }
        catch (Exception ex)
        {
            report("Could not list the MIDI inputs: " + ex.Message);
        }
    }

    public void Dispose()
    {
        openings++;
        Close();
    }

    private async Task OpenAsync()
    {
        var opening = ++openings;
        Close();
        if (selected.Id == null)
            return;
        try
        {
            var opened = await WinRTMidiIn.CreateAsync(selected.Id);
            if (opening != openings)
            {
                // Another was chosen while this one was opening.
                opened.Dispose();
                return;
            }
            input = opened;
            input.MessageReceived += OnMessage;
            input.Start();
            report($"Listening to {selected.Name}.");
        }
        catch (Exception ex)
        {
            if (opening != openings)
                return;
            report($"Could not open {selected.Name}: {ex.Message}");
            Selected = None;
        }
    }

    private void Close()
    {
        input?.Dispose();
        input = null;
    }

    private void OnMessage(object? sender, MidiInMessageEventArgs e)
    {
        // A note on with no velocity means note off.
        if (e.MidiEvent is NoteOnEvent { Velocity: > 0 } note)
            play(note.NoteNumber, note.Velocity);
    }
}
