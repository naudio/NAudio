using System;
using System.Collections.Generic;

namespace NAudioGuitarRig.Tone3000;

/// <summary>What to look for: something for the amp, or for the cabinet.</summary>
public enum ToneKind
{
    Amp,
    Cabinet,
}

/// <summary>A pack of captures or impulse responses on TONE3000, made by one of its users.</summary>
public sealed record Tone(
    long Id,
    string? Title,
    string? Description,
    string? Gear,
    string? Format,
    string? License,
    string? Url,
    IReadOnlyList<string>? Images,
    ToneCreator? User)
{
    public bool IsImpulseResponse => Format == "ir";

    public string GearLabel => Gear switch
    {
        "amp" => "Amp Head",
        "amp-cab" => "Amp + Cab",
        "cab" => "Cabinet",
        null => "",
        _ => Gear,
    };

    public string FormatLabel => (Format ?? "").ToUpperInvariant();

    public string LicenseLabel => License switch
    {
        null => "",
        "t3k" => "TONE3000",
        "cco" => "CC0",
        _ => License.ToUpperInvariant(),
    };
}

public sealed record ToneCreator(string? Username, string? AvatarUrl);

/// <summary>One file in a tone: a capture at certain settings, or one microphone position.</summary>
public sealed record ToneModel(long Id, string? Name, string? ModelUrl);

/// <summary>A tone with all its models.</summary>
public sealed record TonePack(Tone Tone, IReadOnlyList<ToneModel> Models);

/// <summary>A problem with TONE3000, with a message to show the user.</summary>
public sealed class Tone3000Exception : Exception
{
    public Tone3000Exception(string message)
        : base(message)
    {
    }
}
