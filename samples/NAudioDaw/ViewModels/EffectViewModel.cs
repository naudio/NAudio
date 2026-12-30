using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.Effects;
using NAudioDaw.Engine;
using NAudioSamples.Shared;

namespace NAudioDaw.ViewModels;

/// <summary>An effect on a track, or the reverb, delay or limiter that they all share.</summary>
public sealed class EffectViewModel : ObservableObject
{
    /// <summary>Turning the sound down by this much fills the meter.</summary>
    private const double FullReductionDb = 20;

    private readonly StudioViewModel studio;
    private EffectSlot slot;
    private double reduction;

    /// <param name="studio">Makes the changes.</param>
    /// <param name="slot">The effect.</param>
    /// <param name="isOnTrack">It can be moved and removed.</param>
    public EffectViewModel(StudioViewModel studio, EffectSlot slot, bool isOnTrack)
    {
        this.studio = studio;
        this.slot = slot;
        IsOnTrack = isOnTrack;
        Controls = [.. EffectCatalog.GetControls(slot.Type).Select(MakeControl)];
        MoveEarlierCommand = new Command(() => studio.Do("Move effect", p => p.MoveEffect(Id, -1)));
        MoveLaterCommand = new Command(() => studio.Do("Move effect", p => p.MoveEffect(Id, 1)));
        RemoveCommand = new Command(() => studio.Do("Remove effect", p => p.RemoveEffect(Id)));
        OpenCommand = new Command(() => studio.ShowPlugin(Id));
    }

    public Guid Id => slot.Id;

    public string Name => slot.Name + (IsPlugin && !HasPlugin ? " (missing)" : "");

    public bool IsPlugin => slot.Plugin != null;

    /// <summary>It is a plug-in, and has loaded.</summary>
    public bool HasPlugin => IsPlugin && studio.HasPlugin(Id);

    public bool IsOnTrack { get; }

    /// <summary>A <see cref="KnobViewModel"/> or <see cref="ChoiceViewModel"/> for each setting.</summary>
    public IReadOnlyList<ObservableObject> Controls { get; }

    public Command MoveEarlierCommand { get; }

    public Command MoveLaterCommand { get; }

    public Command RemoveCommand { get; }

    /// <summary>Shows a plug-in's own window.</summary>
    public Command OpenCommand { get; }

    public bool IsOn
    {
        get => slot.IsOn;
        set => studio.Do($"Switch {Name} {(value ? "on" : "off")}", p => p.ChangeEffect(Id, e => e with { IsOn = value }));
    }

    /// <summary>Its controls are showing.</summary>
    public bool IsSelected
    {
        get => studio.SelectedEffect == this;
        set => studio.SelectedEffect = value ? this : null;
    }

    public bool HasReduction => slot.Type is "Compressor" or "Gate" or EffectCatalog.Limiter;

    /// <summary>How much it is turning the sound down, from 0 to 1.</summary>
    public double Reduction
    {
        get => reduction;
        private set
        {
            if (Set(ref reduction, value))
                Notify(nameof(ReductionText));
        }
    }

    public string ReductionText => reduction < 0.0025 ? "0 dB" : $"-{reduction * FullReductionDb:0.0} dB";

    public void ShowReduction(float decibels) => Reduction = Math.Clamp(decibels / FullReductionDb, 0, 1);

    public void NotifySelected() => Notify(nameof(IsSelected));

    public void Refresh(EffectSlot newSlot)
    {
        if (newSlot == slot)
            return;
        slot = newSlot;
        Notify(nameof(IsOn));
        foreach (var control in Controls)
        {
            if (control is KnobViewModel knob)
                knob.Refresh();
            else if (control is ChoiceViewModel choice)
                choice.Refresh();
        }
    }

    private ObservableObject MakeControl(EffectParameter control)
    {
        if (control.Choices is { } choices)
            return new ChoiceViewModel(control.Name, choices, () => (int)slot.GetSetting(control), i => studio.Do($"Change {Name} {control.Name}", Set(i)));
        Func<float, string> format = control switch
        {
            { Name: "Level" } => KnobViewModel.FormatDecibels,
            { Unit: "dB", Minimum: < 0, Maximum: > 0 } => v => $"{v:+0.0;-0.0;0.0} dB",
            { Unit: "dB" } => v => $"{v:0.0} dB",
            { Unit: "Hz" } => v => v >= 1000 ? $"{v / 1000:0.0} kHz" : v >= 10 ? $"{v:0} Hz" : $"{v:0.0} Hz",
            { Unit: "ms" } => v => v < 10 ? $"{v:0.0} ms" : $"{v:0} ms",
            { Unit: "s" } => v => $"{v:0.0} s",
            { Unit: ":1" } => v => $"{v:0.0}:1",
            _ => v => $"{v:0}{control.Unit}",
        };
        return new KnobViewModel(control.Name, control.Minimum, control.Maximum, () => slot.GetSetting(control),
            v => studio.Adjust($"Change {Name} {control.Name}", Id, Set(v)), format, control.DefaultValue);

        Func<Project, Project> Set(float value) => p => p.ChangeEffect(Id, e => e with { Settings = e.Settings.SetItem(control.Name, value) });
    }
}

/// <summary>A setting that is picked from a list.</summary>
public sealed class ChoiceViewModel(string name, IReadOnlyList<string> choices, Func<int> get, Action<int> set) : ObservableObject
{
    public string Name => name;

    public IReadOnlyList<string> Choices => choices;

    public int Index
    {
        get => get();
        set
        {
            if (value >= 0 && value != get())
                set(value);
        }
    }

    public void Refresh() => Notify(nameof(Index));
}
