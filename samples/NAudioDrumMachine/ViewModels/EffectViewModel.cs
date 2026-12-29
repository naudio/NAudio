using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudioDrumMachine.Engine;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>An effect in the mixer: its knobs, and a switch or a list to choose from if it has one.</summary>
public sealed class EffectViewModel : ObservableObject
{
    /// <summary>The gain reduction that fills the meter.</summary>
    private const float FullReductionDb = 12f;
    private const double MeterFall = 0.015;

    private readonly EffectUnit unit;
    private readonly EffectParameter? choice;
    private double reduction;

    public EffectViewModel(EffectUnit unit, bool hasSwitch)
    {
        this.unit = unit;
        HasSwitch = hasSwitch;
        choice = unit.Parameters.FirstOrDefault(p => p.Choices != null);
        Knobs = [.. unit.Parameters.Where(p => p.Choices == null).Select(MakeKnob)];
    }

    public string Name => unit.Name;

    public string Title => unit.Name.ToUpperInvariant();

    public IReadOnlyList<KnobViewModel> Knobs { get; }

    /// <summary>The master effects can be switched off. A send does nothing until a pad uses it.</summary>
    public bool HasSwitch { get; }

    public bool IsOn
    {
        get => unit.IsOn;
        set
        {
            unit.IsOn = value;
            Notify();
        }
    }

    public bool HasChoices => choice != null;

    public IReadOnlyList<string>? Choices => choice?.Choices;

    public string ChoiceName => $"{unit.Name} {choice?.Name}";

    public int Choice
    {
        get => (int)(choice?.Value ?? 0);
        set
        {
            if (choice != null && value >= 0)
                choice.Value = value;
            Notify();
        }
    }

    /// <summary>Whether it is a compressor, which has a meter.</summary>
    public bool HasMeter => unit.IsCompressor;

    /// <summary>How much the compressor is turning the sound down, from 0 to 1 over 12 dB.</summary>
    public double Reduction
    {
        get => reduction;
        private set => Set(ref reduction, value);
    }

    /// <summary>Moves the meter, which rises at once and falls slowly.</summary>
    public void UpdateMeter() => Reduction = Math.Max(Math.Min(unit.GainReductionDb / FullReductionDb, 1), Math.Max(0, Reduction - MeterFall));

    private static KnobViewModel MakeKnob(EffectParameter parameter) => new(parameter.Name.ToUpperInvariant(),
        parameter.Minimum, parameter.Maximum, parameter.DefaultValue, () => parameter.Value, x => parameter.Value = (float)x,
        () => parameter.Unit switch
        {
            _ when parameter.Name == "Return" && parameter.Value <= parameter.Minimum => "Off",
            "dB" => $"{parameter.Value:+0.0;-0.0;0.0} dB",
            "%" => $"{parameter.Value:0}%",
            ":1" => $"{parameter.Value:0.0}:1",
            var unit => $"{parameter.Value:0.0} {unit}",
        });
}
