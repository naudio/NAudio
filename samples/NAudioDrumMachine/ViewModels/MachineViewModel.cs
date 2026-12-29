using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudioDrumMachine.Engine;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>The main window: the pads, the pattern, the selected pad's sound and the audio output.</summary>
public sealed class MachineViewModel : ObservableObject, IDisposable
{
    /// <summary>The keys for the pads, in order. The bottom row of letters plays the bottom row of pads.</summary>
    private const string Keys = "ZXCVASDFQWER1234";

    /// <summary>For devices that don't support low latency.</summary>
    private const int FallbackLatencyMs = 30;

    private readonly DrumMachine machine;
    private readonly string sessionPath;
    private readonly DispatcherTimer timer;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private string? wantedMidiInput;
    private WasapiPlayer? player;
    private PadViewModel selectedPad;
    private int currentStep = -1;
    private double level;
    private bool isMixerShown;
    private string status = "";

    /// <param name="dataFolder">Where to keep the settings.</param>
    public MachineViewModel(string dataFolder)
    {
        machine = new DrumMachine(DrumKit.CreatePads(), GetOutputSampleRate());
        TempoKnob = new("TEMPO", 40, 240, 120, () => machine.Tempo, x => machine.Tempo = Math.Round(x), () => $"{machine.Tempo:0} BPM");
        SwingKnob = new("SWING", 0, 0.6, 0, () => machine.Swing, x => machine.Swing = x, () => $"{machine.Swing * 100:0}%");
        VolumeKnob = new("VOLUME", DrumMachine.SilentDb, 6, 0, () => machine.VolumeDb, x => machine.VolumeDb = (float)x,
            () => machine.VolumeDb <= DrumMachine.SilentDb ? "Off" : $"{machine.VolumeDb:+0.0;-0.0;0.0} dB");

        sessionPath = Path.Combine(dataFolder, "session.json");
        var session = DrumSession.Load(sessionPath);
        var missing = session?.ApplyTo(machine) ?? [];
        if (session == null)
            LoadDemoPattern();

        Pads = [.. Keys.Select((key, i) => new PadViewModel(machine, i, key.ToString()))];
        foreach (var pad in Pads)
            pad.Played += p => StartAudio();
        // The first pad is at the bottom left, as on most hardware.
        PadsFromTop = [.. Pads.Chunk(4).Reverse().SelectMany(row => row)];
        selectedPad = Pads[0];
        selectedPad.IsSelected = true;

        Effects = [new(machine.Effects.Reverb, false), new(machine.Effects.Delay, false), .. machine.Effects.Master.Select(e => new EffectViewModel(e, true))];

        ClearPatternCommand = new Command(() => ChangePattern(Pattern.Clear));
        DemoPatternCommand = new Command(() => ChangePattern(LoadDemoPattern));
        ResetPadCommand = new Command(() => SelectedPad.Reset());

        Status = missing.Count == 0
            ? "Drop audio files on the pads to load them."
            : "Could not load " + string.Join(", ", missing.Select(Path.GetFileName)) + ".";
        StartAudio();

        Midi = new MidiInputs(OnMidiNote, message => Status = message);
        wantedMidiInput = session?.MidiInput;
        _ = Midi.RefreshAsync(wantedMidiInput);

        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Update(), dispatcher);
        timer.Start();
    }

    public IReadOnlyList<PadViewModel> Pads { get; }

    public IReadOnlyList<PadViewModel> PadsFromTop { get; }

    public DrumPattern Pattern => machine.Pattern;

    public KnobViewModel TempoKnob { get; }

    public KnobViewModel SwingKnob { get; }

    public KnobViewModel VolumeKnob { get; }

    public IReadOnlyList<EffectViewModel> Effects { get; }

    /// <summary>Whether to show the mixer and effects, instead of the pattern and the selected pad.</summary>
    public bool IsMixerShown
    {
        get => isMixerShown;
        set
        {
            if (Set(ref isMixerShown, value))
                Notify(nameof(IsPatternShown));
        }
    }

    public bool IsPatternShown
    {
        get => !IsMixerShown;
        set => IsMixerShown = !value;
    }

    public MidiInputs Midi { get; }

    public Command ClearPatternCommand { get; }

    public Command DemoPatternCommand { get; }

    public Command ResetPadCommand { get; }

    /// <summary>Raised when the whole pattern has been replaced.</summary>
    public event Action? PatternReplaced;

    public PadViewModel SelectedPad
    {
        get => selectedPad;
        set
        {
            selectedPad.IsSelected = false;
            value.IsSelected = true;
            Set(ref selectedPad, value);
        }
    }

    public bool IsPlaying
    {
        get => machine.IsPlaying;
        set
        {
            if (value)
            {
                StartAudio();
                machine.Play();
            }
            else
            {
                machine.Stop();
            }
            Notify();
        }
    }

    /// <summary>The step to highlight, or -1 when stopped.</summary>
    public int CurrentStep
    {
        get => currentStep;
        private set => Set(ref currentStep, value);
    }

    /// <summary>The output level, from 0 to 1 over the top 60 dB.</summary>
    public double Level
    {
        get => level;
        private set => Set(ref level, value);
    }

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    /// <summary>Loads files on to a pad and the ones after it.</summary>
    public async Task LoadAsync(PadViewModel first, IReadOnlyList<string> files)
    {
        string? problem = null;
        var loaded = 0;
        SelectedPad = first;
        foreach (var (pad, file) in Pads.Skip(first.Number - 1).Zip(files))
        {
            try
            {
                pad.Load(await Task.Run(() => DrumSound.Load(file)));
                loaded++;
            }
            catch (Exception ex)
            {
                // Windows has many decoders, each with its own exceptions.
                problem = $"Could not load {Path.GetFileName(file)}: {ex.Message}";
            }
        }
        Status = problem ?? (loaded == 1 ? $"Loaded {first.Name}." : $"Loaded {loaded} sounds.");
    }

    public PadViewModel? FindPadForKey(string key) => Pads.FirstOrDefault(p => p.Key == key);

    public void Dispose()
    {
        timer.Stop();
        // If the remembered MIDI device is unplugged today, keep it for next time.
        DrumSession.Capture(machine, Midi.Selected.Id ?? wantedMidiInput).Save(sessionPath);
        Midi.Dispose();
        StopAudio();
    }

    private void LoadDemoPattern()
    {
        DrumKit.LoadDemoPattern(Pattern);
        machine.Tempo = 104;
        machine.Swing = 0.16;
        TempoKnob.Refresh();
        SwingKnob.Refresh();
    }

    private void ChangePattern(Action change)
    {
        change();
        PatternReplaced?.Invoke();
    }

    private void OnMidiNote(int note, int velocity)
    {
        var pad = note - DrumKit.FirstNote;
        if (pad >= 0 && pad < DrumPattern.Pads)
            machine.Hit(pad, velocity);
    }

    private void Update()
    {
        if (Midi.Selected.Id != null)
            wantedMidiInput = null;
        CurrentStep = machine.CurrentStep;
        Level = MoveMeter(Level, machine.TakePeak());
        foreach (var pad in Pads)
            pad.Update();
        foreach (var effect in Effects)
            effect.UpdateReading();
    }

    /// <summary>Works out where to move a meter to. It rises at once and falls slowly.</summary>
    internal static double MoveMeter(double position, float peak)
    {
        var decibels = 20 * Math.Log10(Math.Max(peak, 1e-6));
        return Math.Max(Math.Clamp((decibels + 60) / 60, 0, 1), position - 0.02);
    }

    /// <summary>
    /// Opens the default output if it isn't already running. It then runs all the time, so that
    /// pads respond at once. If the device is unplugged, the next hit opens the new default.
    /// </summary>
    private void StartAudio()
    {
        if (player != null)
            return;
        try
        {
            player = new WasapiPlayerBuilder().WithLowLatency().WithLatency(FallbackLatencyMs).WithMmcssThreadPriority("Pro Audio").Build();
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(machine);
            player.Play();
        }
        catch (Exception ex)
        {
            StopAudio();
            Status = "Could not open the audio output: " + ex.Message;
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, player))
            return;
        StopAudio();
        IsPlaying = false;
        Status = "The audio output stopped. Play something to start it again. " + e.Exception?.Message;
    });

    private void StopAudio()
    {
        var old = player;
        player = null;
        old?.Dispose();
    }

    /// <summary>Low latency needs the device's own sample rate.</summary>
    private static int GetOutputSampleRate()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            using var client = device.CreateAudioClient();
            return client.MixFormat.SampleRate;
        }
        catch (Exception)
        {
            // There may be no output yet. StartAudio will report it.
            return 48000;
        }
    }
}
