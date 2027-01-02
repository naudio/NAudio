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
    private const string BuiltInKit = "Built-in kit";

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
    private string kitName = BuiltInKit;
    private DrumPattern? copiedPattern;
    private bool isBrowsing;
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
            LoadDemo();
        kitName = session?.KitName ?? BuiltInKit;
        PatternSlots = [.. machine.Patterns.Select((p, i) => new PatternSlotViewModel(this, p, i))];
        Presets = [.. PresetPatterns.All.Select(p => new PresetViewModel(p.Name, $"{p.Tempo:0} BPM", new Command(() => LoadPreset(p))))];

        Pads = [.. Keys.Select((key, i) => new PadViewModel(machine, i, key.ToString()))];
        foreach (var pad in Pads)
            pad.Played += p => StartAudio();
        // The first pad is at the bottom left, as on most hardware.
        PadsFromTop = [.. Pads.Chunk(4).Reverse().SelectMany(row => row)];
        selectedPad = Pads[0];
        selectedPad.IsSelected = true;

        Effects = [new(machine.Effects.Reverb, false), new(machine.Effects.Delay, false), .. machine.Effects.Master.Select(e => new EffectViewModel(e, true))];

        ClearPatternCommand = new Command(() => ChangePattern(Pattern.Clear));
        CopyPatternCommand = new Command(CopyPattern);
        PastePatternCommand = new Command(PastePattern);
        BuiltInKitCommand = new Command(LoadBuiltInKit);
        ResetPadCommand = new Command(() => SelectedPad.Reset());

        Status = missing.Count == 0
            ? "Drop audio files on the pads to load them. In the pattern, click to add hits and right-click for accents."
            : DescribeMissing(missing);
        StartAudio();

        Midi = new MidiInputs(OnMidiNote, message => Status = message);
        wantedMidiInput = session?.MidiInput;
        _ = Midi.RefreshAsync(wantedMidiInput);

        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Update(), dispatcher);
        timer.Start();
    }

    public IReadOnlyList<PadViewModel> Pads { get; }

    public IReadOnlyList<PadViewModel> PadsFromTop { get; }

    /// <summary>The selected pattern.</summary>
    public DrumPattern Pattern => machine.Pattern;

    /// <summary>How many steps the selected pattern has.</summary>
    public int PatternLength
    {
        get => Pattern.Length;
        set
        {
            Pattern.Length = value;
            Notify();
            Notify(nameof(PatternLengthText));
        }
    }

    public string PatternLengthText => PatternLength == 1 ? "1 step" : $"{PatternLength} steps";

    public IReadOnlyList<PatternSlotViewModel> PatternSlots { get; }

    public IReadOnlyList<PresetViewModel> Presets { get; }

    /// <summary>The pattern to show and play. While playing, the change is heard when the current pattern ends.</summary>
    public int SelectedPattern
    {
        get => machine.SelectedPattern;
        set
        {
            machine.SelectedPattern = value;
            Notify();
            Notify(nameof(Pattern));
            Notify(nameof(PatternLength));
            Notify(nameof(PatternLengthText));
            foreach (var slot in PatternSlots)
                slot.RefreshSelection();
        }
    }

    public string KitName
    {
        get => kitName;
        private set => Set(ref kitName, value);
    }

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

    public Command CopyPatternCommand { get; }

    public Command PastePatternCommand { get; }

    public Command BuiltInKitCommand { get; }

    public Command ResetPadCommand { get; }

    /// <summary>Raised when the whole pattern has been replaced.</summary>
    public event Action? PatternReplaced;

    public PadViewModel SelectedPad
    {
        get => selectedPad;
        set
        {
            if (value != selectedPad)
                selectedPad.FinishRenaming(true);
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

    /// <summary>The step to highlight, or -1 if the selected pattern isn't playing.</summary>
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

    /// <summary>Loads files on to a pad and the ones after it, or loads a kit.</summary>
    public async Task LoadAsync(PadViewModel first, IReadOnlyList<string> files)
    {
        if (files.FirstOrDefault(IsKit) is { } kit)
        {
            await LoadKitAsync(kit);
            return;
        }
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
        Status = problem ?? (loaded == 1 ? $"Loaded {first.Sound.Name}." : $"Loaded {loaded} sounds.");
    }

    /// <summary>
    /// Loads the next sound in the folder on to the selected pad, or the one before, passing over
    /// any that can't be read. Plays it too, unless the pattern is playing.
    /// </summary>
    public async Task BrowseAsync(bool forwards)
    {
        var pad = SelectedPad;
        if (isBrowsing || pad.Sound.Path is not { } file)
            return;
        isBrowsing = true;
        try
        {
            var found = await Task.Run(() => FindSound(file, forwards));
            if (found is not var (sound, sample))
            {
                Status = $"There are no other sounds in {Path.GetDirectoryName(file)}.";
                return;
            }
            pad.Load(sound);
            Status = $"Loaded {Path.GetFileName(sample.Path)} ({sample.Number} of {sample.Count} in the folder).";
            if (!IsPlaying)
                pad.Audition();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Could not open the folder: {ex.Message}";
        }
        finally
        {
            isBrowsing = false;
        }
    }

    public async Task LoadKitAsync(string path)
    {
        try
        {
            var kit = await Task.Run(() => KitFile.Load(path));
            kit.ApplyTo(machine.Pads);
            foreach (var pad in Pads)
                pad.Refresh();
            KitName = Path.GetFileNameWithoutExtension(path);
            Status = kit.Missing.Count == 0 ? $"Loaded the kit {KitName}." : DescribeMissing(kit.Missing);
        }
        catch (Exception ex)
        {
            // The file could be anything, and so could the exception.
            Status = $"Could not load {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    public async Task SaveKitAsync(string path)
    {
        if (await SaveAsync(path, () => KitFile.Save(path, machine.Pads)))
            KitName = Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>Saves the selected pattern, or all of them one after another, as a WAV or MIDI file.</summary>
    public async Task ExportAsync(string path, bool allPatterns, bool midi)
    {
        if (allPatterns ? machine.Patterns.All(p => p.IsEmpty) : Pattern.IsEmpty)
        {
            Status = "There is nothing to export yet. Add some hits first.";
            return;
        }
        var exporter = new GrooveExporter(machine);
        Action<string> export = (allPatterns, midi) switch
        {
            (false, false) => exporter.SaveWavLoop,
            (true, false) => exporter.SaveWavSong,
            (false, true) => exporter.SaveMidiLoop,
            (true, true) => exporter.SaveMidiSong,
        };
        await SaveAsync(path, () => export(path));
    }

    /// <summary>A name to suggest for an exported file.</summary>
    public string GetExportName(bool allPatterns) =>
        $"{(allPatterns ? "All patterns" : PatternSlots[SelectedPattern].FullName)} {machine.Tempo:0} BPM";

    public PadViewModel? FindPadForKey(string key) => Pads.FirstOrDefault(p => p.Key == key);

    public void Dispose()
    {
        timer.Stop();
        SelectedPad.FinishRenaming(true);
        // If the remembered MIDI device is unplugged today, keep it for next time.
        DrumSession.Capture(machine, Midi.Selected.Id ?? wantedMidiInput, KitName).Save(sessionPath);
        Midi.Dispose();
        StopAudio();
    }

    private static string DescribeMissing(IReadOnlyList<string> files) => $"Could not load {string.Join(", ", files.Select(Path.GetFileName))}.";

    private static bool IsKit(string file) => Path.GetExtension(file).Equals(KitFile.Extension, StringComparison.OrdinalIgnoreCase);

    private static (DrumSound Sound, FolderSample Sample)? FindSound(string file, bool forwards)
    {
        foreach (var sample in SampleFolder.GetOthers(file, forwards))
        {
            try
            {
                return (DrumSound.Load(sample.Path), sample);
            }
            catch (Exception)
            {
                // Try the one after. Each decoder has its own exceptions.
            }
        }
        return null;
    }

    private async Task<bool> SaveAsync(string path, Action save)
    {
        var name = Path.GetFileName(path);
        Status = $"Saving {name}…";
        try
        {
            await Task.Run(save);
            Status = $"Saved {name}.";
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Could not save {name}: {ex.Message}";
            return false;
        }
    }

    private void LoadDemo()
    {
        foreach (var (pattern, preset) in machine.Patterns.Zip(PresetPatterns.Demo))
            preset.LoadInto(pattern);
        SetTempo(PresetPatterns.Demo[0]);
    }

    private void LoadPreset(PresetPattern preset)
    {
        ChangePattern(() => preset.LoadInto(Pattern));
        SetTempo(preset);
        Status = $"Loaded {preset.Name} into pattern {PatternSlots[SelectedPattern].Name}.";
    }

    private void SetTempo(PresetPattern preset)
    {
        machine.Tempo = preset.Tempo;
        machine.Swing = preset.Swing;
        TempoKnob.Refresh();
        SwingKnob.Refresh();
    }

    private void CopyPattern()
    {
        copiedPattern = new DrumPattern();
        copiedPattern.CopyFrom(Pattern);
        Status = $"Copied pattern {PatternSlots[SelectedPattern].Name}. Choose another pattern and paste.";
    }

    private void PastePattern()
    {
        if (copiedPattern == null)
            Status = "Copy a pattern first.";
        else
            ChangePattern(() => Pattern.CopyFrom(copiedPattern));
    }

    private void LoadBuiltInKit()
    {
        foreach (var pad in Pads)
            pad.Reset();
        KitName = BuiltInKit;
    }

    private void ChangePattern(Action change)
    {
        change();
        Notify(nameof(PatternLength));
        Notify(nameof(PatternLengthText));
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
        var playing = machine.PlayingPattern;
        CurrentStep = playing == SelectedPattern ? machine.CurrentStep : -1;
        foreach (var slot in PatternSlots)
            slot.Update(playing);
        Level = MoveMeter(Level, machine.TakePeak());
        foreach (var pad in Pads)
            pad.Update();
        foreach (var effect in Effects)
            effect.UpdateMeter();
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
