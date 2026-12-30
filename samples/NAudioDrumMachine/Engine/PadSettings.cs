using System;
using System.Collections.Generic;

namespace NAudioDrumMachine.Engine;

/// <summary>The saved settings of a pad.</summary>
/// <param name="File">The audio file that the sound came from. Null for the built-in sound.</param>
/// <param name="Pitch">In semitones.</param>
/// <param name="Attack">In seconds.</param>
/// <param name="Decay">In seconds.</param>
/// <param name="LowCut">In Hz.</param>
/// <param name="HighCut">In Hz.</param>
/// <param name="Level">In dB.</param>
/// <param name="Pan">From -1 to 1.</param>
/// <param name="ChokeGroup">0 for none.</param>
/// <param name="ReverbSend">From 0 to 1.</param>
/// <param name="DelaySend">From 0 to 1.</param>
/// <param name="IsMuted">Whether the pad is muted.</param>
/// <param name="IsSoloed">Whether the pad is soloed.</param>
/// <param name="Name">What the pad has been renamed to. Null if it goes by the name of its sound.</param>
public sealed record PadSettings(string? File, float Pitch, float Attack, float Decay, float LowCut, float HighCut,
    float Level, float Pan, int ChokeGroup, float ReverbSend = 0f, float DelaySend = 0f, bool IsMuted = false, bool IsSoloed = false,
    string? Name = null)
{
    public static PadSettings Capture(DrumPad pad) => new(pad.Sound.Path, pad.PitchSemitones, pad.AttackSeconds, pad.DecaySeconds,
        pad.LowCut, pad.HighCut, pad.LevelDb, pad.Pan, pad.ChokeGroup, pad.ReverbSend, pad.DelaySend, pad.IsMuted, pad.IsSoloed, pad.CustomName);

    /// <summary>Loads the sound, or gives null for the built-in one.</summary>
    /// <param name="missing">Gets the file if it couldn't be loaded.</param>
    public DrumSound? LoadSound(ICollection<string> missing)
    {
        if (File == null)
            return null;
        try
        {
            return DrumSound.Load(File);
        }
        catch (Exception)
        {
            // Decoders throw many kinds of exception, and none should lose the rest of the kit.
            missing.Add(File);
            return null;
        }
    }

    /// <summary>Changes a pad to match, except for its sound.</summary>
    public void ApplyTo(DrumPad pad)
    {
        // The file could hold anything, so keep to what the controls allow.
        pad.PitchSemitones = Math.Clamp(Pitch, -DrumPad.PitchRange, DrumPad.PitchRange);
        pad.AttackSeconds = Attack;
        pad.DecaySeconds = Decay;
        pad.LowCut = LowCut;
        pad.HighCut = HighCut;
        pad.LevelDb = Math.Clamp(Level, DrumPad.SilentDb, DrumPad.HighestLevelDb);
        pad.Pan = Math.Clamp(Pan, -1f, 1f);
        pad.ChokeGroup = Math.Clamp(ChokeGroup, 0, DrumPad.ChokeGroups);
        pad.ReverbSend = Math.Clamp(ReverbSend, 0f, 1f);
        pad.DelaySend = Math.Clamp(DelaySend, 0f, 1f);
        pad.IsMuted = IsMuted;
        pad.IsSoloed = IsSoloed;
        pad.CustomName = Name;
    }
}
