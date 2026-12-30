using System;
using NAudioGuitarRig.Engine;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>What the tuner display shows.</summary>
public sealed class TunerViewModel : ObservableObject
{
    /// <summary>Close enough that the difference is hard to hear.</summary>
    private const double InTuneCents = 3;

    /// <summary>How long the last note stays up after it fades, in updates.</summary>
    private const int HoldUpdates = 12;

    private readonly Tuner tuner;
    private string note = "–";
    private string detail = "Play a note";
    private double cents;
    private bool hasNote;
    private bool isInTune;
    private int updatesSinceNote;

    public TunerViewModel(Tuner tuner)
    {
        this.tuner = tuner;
    }

    public bool IsOn
    {
        get => tuner.IsOn;
        set
        {
            tuner.IsOn = value;
            Notify();
            Clear();
        }
    }

    public string Note
    {
        get => note;
        private set => Set(ref note, value);
    }

    public string Detail
    {
        get => detail;
        private set => Set(ref detail, value);
    }

    /// <summary>Where the needle points, from -50 to 50.</summary>
    public double Cents
    {
        get => cents;
        private set => Set(ref cents, value);
    }

    public bool HasNote
    {
        get => hasNote;
        private set => Set(ref hasNote, value);
    }

    public bool IsInTune
    {
        get => isInTune;
        private set => Set(ref isInTune, value);
    }

    public void Update()
    {
        if (tuner.Read() is { } reading)
        {
            updatesSinceNote = 0;
            var rounded = (int)Math.Round(reading.Cents);
            HasNote = true;
            Note = $"{reading.Note}{reading.Octave}";
            Cents = reading.Cents;
            IsInTune = Math.Abs(reading.Cents) <= InTuneCents;
            Detail = IsInTune ? "In tune" : rounded < 0 ? $"{-rounded} cents flat" : $"{rounded} cents sharp";
        }
        else if (hasNote && ++updatesSinceNote > HoldUpdates)
        {
            Clear();
        }
    }

    private void Clear()
    {
        HasNote = false;
        IsInTune = false;
        Note = "–";
        Cents = 0;
        Detail = "Play a note";
    }
}
