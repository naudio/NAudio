namespace NAudioSamples.Shared;

/// <summary>The ways that NAudio can play sound on Windows.</summary>
public enum OutputKind
{
    /// <summary>The usual way, which mixes with other apps.</summary>
    Wasapi,

    /// <summary>Has the device to itself, so nothing else can be heard.</summary>
    WasapiExclusive,

    Asio,
    WaveOut,
    DirectSound,
}

/// <summary>What to play through.</summary>
public sealed record OutputSettings
{
    public OutputKind Kind { get; init; }

    /// <summary>Which device, or null for the default one.</summary>
    public string? Device { get; init; }

    /// <summary>What the device is called, which is worth keeping for when it isn't there to ask.</summary>
    public string? DeviceName { get; init; }

    /// <summary>How long sound takes to come out. ASIO drivers have their own setting for this.</summary>
    public int DelayMs { get; init; } = 100;
}

/// <summary>Something to play through.</summary>
/// <param name="Id">What to put in the settings, which is null for the default device.</param>
/// <param name="Name">What to call it.</param>
public sealed record OutputDevice(string? Id, string Name);
