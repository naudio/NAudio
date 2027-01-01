using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer.ViewModels;

/// <summary>Chooses what to play through.</summary>
public sealed class OutputViewModel : ObservableObject
{
    private readonly AudioOutput output;

    /// <summary>What is shown, which can still need a device to be chosen.</summary>
    private OutputSettings shown;
    private string status = "";
    private bool isProblem;
    private int changes;
    private bool isChanging;

    public OutputViewModel(AudioOutput output)
    {
        this.output = output;
        shown = output.Settings;
        Status = Describe();
    }

    public static IReadOnlyList<OutputKind> Kinds { get; } = Enum.GetValues<OutputKind>();

    public static IReadOnlyList<int> Delays { get; } = [30, 50, 100, 200, 400];

    public string KindName => OutputDevices.GetName(shown.Kind);

    public string DeviceName => shown.DeviceName ?? (shown.Kind == OutputKind.Asio ? "Choose a driver" : OutputDevices.Default.Name);

    public string DelayName => $"{shown.DelayMs} ms";

    public bool IsAsio => shown.Kind == OutputKind.Asio;

    public bool HasDelay => !IsAsio;

    /// <summary>What it is doing, or what went wrong.</summary>
    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    public bool IsProblem
    {
        get => isProblem;
        private set => Set(ref isProblem, value);
    }

    /// <summary>Goes back to showing what is in use, if the last choice wasn't finished or didn't work.</summary>
    public void ShowCurrent()
    {
        if (isChanging)
            return;
        Show(output.Settings);
        IsProblem = false;
        Status = Describe();
    }

    public IReadOnlyList<OutputDevice> GetDevices() => OutputDevices.Get(shown.Kind);

    public Task ChooseKindAsync(OutputKind kind)
    {
        var next = new OutputSettings { Kind = kind, DelayMs = shown.DelayMs };
        if (kind != OutputKind.Asio)
            return ChangeAsync(next);
        isChanging = false;
        // There is no default driver, and opening one that isn't connected can take a while, so wait to be told which.
        changes++;
        Show(next);
        IsProblem = false;
        Status = GetDevices().Count == 0 ? "There are no ASIO drivers on this computer." : "Choose a driver to start using ASIO.";
        return Task.CompletedTask;
    }

    public Task ChooseDeviceAsync(OutputDevice device) => ChangeAsync(shown with { Device = device.Id, DeviceName = device.Id == null ? null : device.Name });

    public Task ChooseDelayAsync(int milliseconds) => ChangeAsync(shown with { DelayMs = milliseconds });

    /// <summary>Opens the ASIO driver's own settings, starting the driver first if it is resting.</summary>
    public async Task ShowDriverSettingsAsync()
    {
        try
        {
            if (output.Settings != shown)
                return;
            await output.StartAsync();
            output.ShowDriverSettings();
        }
        catch (Exception ex)
        {
            ShowProblem(ex);
        }
    }

    private async Task ChangeAsync(OutputSettings next)
    {
        var change = ++changes;
        isChanging = true;
        Show(next);
        IsProblem = false;
        Status = "Opening...";
        try
        {
            await output.ChangeAsync(next);
            // Something else could have been chosen while it opened.
            if (change == changes)
                Status = Describe();
        }
        catch (Exception ex)
        {
            // Drivers can throw anything.
            if (change == changes)
                ShowProblem(ex);
        }
        if (change == changes)
            isChanging = false;
    }

    private void ShowProblem(Exception problem)
    {
        IsProblem = true;
        var current = output.Settings;
        Status = $"{AudioOutput.Explain(problem)} Still using {OutputDevices.GetName(current.Kind)}, {current.DeviceName ?? OutputDevices.Default.Name}.";
    }

    private void Show(OutputSettings settings)
    {
        shown = settings;
        Notify(nameof(KindName));
        Notify(nameof(DeviceName));
        Notify(nameof(DelayName));
        Notify(nameof(IsAsio));
        Notify(nameof(HasDelay));
    }

    private string Describe() => output.Settings switch
    {
        { Kind: OutputKind.Asio } => $"Sound takes {output.Latency.TotalMilliseconds:0.#} ms. The driver's own settings can change that.",
        { Kind: OutputKind.WasapiExclusive } => "Other apps can't make any sound while this plays.",
        { Kind: OutputKind.Wasapi, Device: null } => "This moves along when you change the Windows output.",
        _ => "This is in use.",
    };
}
