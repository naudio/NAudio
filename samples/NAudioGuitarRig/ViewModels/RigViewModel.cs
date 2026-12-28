using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.Wave;
using NAudioGuitarRig.Engine;

namespace NAudioGuitarRig.ViewModels;

/// <summary>A choice of ASIO buffer size; null means whatever the driver prefers.</summary>
public sealed record BufferChoice(string Label, int? Frames);

/// <summary>Drives the main window: owns the rig, and the ASIO or recording playback behind it.</summary>
public sealed class RigViewModel : ObservableObject, IDisposable
{
    private const int PedalsPerSide = 4;
    private const int PedalsOnOnePage = 4;
    private static readonly RigFile NoCabinet = new("No cabinet", "");

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer timer;
    private readonly RigChain chain;
    private readonly AsioRig asio;
    private WasapiPlayer? player;
    private RecordingSource? recording;
    private string recordingPath = AmpCatalog.DemoRecording;

    private readonly string settingsPath;
    private readonly PresetStore presetStore;
    private RigSettings settings;
    private RigPreset? selectedPreset;
    private RigPreset? loadingPreset;
    private string presetName = "";
    private string presetNote = "";
    private bool isAfterPage;

    private RigFile selectedAmp;
    private RigFile selectedCabinet;
    private string ampDescription = "";
    private bool ampIncludesCabinet;
    private int ampLoads;
    private string? selectedDriver;
    private int inputNumber = 1;
    private BufferChoice selectedBuffer;
    private double inputLevel;
    private double outputLevel;
    private string performance = "";
    private string status = "";
    private int meterTicks;

    /// <param name="dataFolder">Where the settings and the user's presets are kept.</param>
    public RigViewModel(string dataFolder)
    {
        settingsPath = Path.Combine(dataFolder, "settings.json");
        settings = RigSettings.Load(settingsPath);
        presetStore = new PresetStore(Path.Combine(dataFolder, "presets.json"));

        chain = new RigChain([], []);
        chain.InputGain.Value = settings.InputGainDb;
        chain.MasterGain.Value = settings.MasterGainDb;
        InputKnob = new KnobViewModel(chain.InputGain);
        MasterKnob = new KnobViewModel(chain.MasterGain);
        Tuner = new TunerViewModel(chain.Tuner) { IsOn = settings.TunerOn };
        ChoicesBeforeAmp = [.. PedalCatalog.Names.Select(name => MakeChoice(name, PedalsBeforeAmp))];
        ChoicesAfterAmp = [.. PedalCatalog.Names.Select(name => MakeChoice(name, PedalsAfterAmp))];

        Amps = new ObservableCollection<RigFile>(AmpCatalog.Amps);
        Cabinets = new ObservableCollection<RigFile>([.. AmpCatalog.Cabinets, NoCabinet]);
        selectedAmp = Amps[0];
        selectedCabinet = Cabinets[0];
        BufferChoices =
        [
            new("Driver default", null),
            .. new[] { 32, 64, 128, 256, 512 }.Select(n => new BufferChoice($"{n} samples", n)),
        ];
        inputNumber = Math.Max(1, settings.InputNumber);
        selectedBuffer = BufferChoices.FirstOrDefault(b => b.Frames == settings.BufferFrames) ?? BufferChoices[0];

        asio = new AsioRig(chain);
        asio.RestartRequested += (_, _) => dispatcher.BeginInvoke(RestartAsio);
        asio.Failed += (_, error) => dispatcher.BeginInvoke(() => StopWith("Audio stopped: " + error.Message));
        Drivers = AsioDevice.GetDriverNames();
        // Don't guess: the list includes drivers for devices that aren't connected.
        selectedDriver = Drivers.FirstOrDefault(d => d == settings.Driver);

        LoadAmpCommand = new Command(BrowseForAmp);
        LoadCabinetCommand = new Command(BrowseForCabinet);
        ChooseRecordingCommand = new Command(BrowseForRecording);
        SavePresetCommand = new Command(SavePreset);
        ReloadPresetCommand = new Command(ReloadPreset);
        DeletePresetCommand = new Command(DeletePreset);

        Status = Drivers.Count == 0 ? "No ASIO driver found. You can still play the demo recording."
            : selectedDriver == null ? "Choose the ASIO device your guitar is plugged into, or play the demo recording."
            : "Press Play live, or play the demo recording.";
        RestoreRig();

        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => UpdateMeters();
        timer.Start();
    }

    public ObservableCollection<PedalViewModel> PedalsBeforeAmp { get; } = [];

    public ObservableCollection<PedalViewModel> PedalsAfterAmp { get; } = [];

    public IReadOnlyList<PedalChoice> ChoicesBeforeAmp { get; }

    public IReadOnlyList<PedalChoice> ChoicesAfterAmp { get; }

    public bool HasRoomBeforeAmp => PedalsBeforeAmp.Count < PedalsPerSide;

    public bool HasRoomAfterAmp => PedalsAfterAmp.Count < PedalsPerSide;

    /// <summary>
    /// A long chain is split in two, so that the pedals stay large enough to read: one page
    /// for each side of the amp, with the amp on both.
    /// </summary>
    public bool IsPaged => PedalsBeforeAmp.Count + PedalsAfterAmp.Count > PedalsOnOnePage;

    public bool IsBeforePage
    {
        get => !isAfterPage;
        set => IsAfterPage = !value;
    }

    public bool IsAfterPage
    {
        get => isAfterPage;
        set
        {
            if (Set(ref isAfterPage, value))
                NotifyPages();
        }
    }

    public bool ShowBeforeAmp => !IsPaged || !isAfterPage;

    public bool ShowAfterAmp => !IsPaged || isAfterPage;

    public bool CanAddBeforeAmp => ShowBeforeAmp && HasRoomBeforeAmp;

    public bool CanAddAfterAmp => ShowAfterAmp && HasRoomAfterAmp;

    public TunerViewModel Tuner { get; }

    public KnobViewModel InputKnob { get; }

    public KnobViewModel MasterKnob { get; }

    public Command LoadAmpCommand { get; }

    public Command LoadCabinetCommand { get; }

    public Command ChooseRecordingCommand { get; }

    // ---- Presets ----

    public ObservableCollection<RigPreset> Presets { get; } = [];

    /// <summary>Choosing a preset loads it. Null while a new name is being typed.</summary>
    public RigPreset? SelectedPreset
    {
        get => selectedPreset;
        set
        {
            if (Set(ref selectedPreset, value) && value != null)
                LoadPreset(value);
        }
    }

    /// <summary>The name of the selected preset, or a new one to save as.</summary>
    public string PresetName
    {
        get => presetName;
        set
        {
            if (Set(ref presetName, value))
                UpdatePresetNote();
        }
    }

    /// <summary>Says if the rig is no longer what the preset name suggests. Otherwise empty.</summary>
    public string PresetNote
    {
        get => presetNote;
        private set => Set(ref presetNote, value);
    }

    public Command SavePresetCommand { get; }

    public Command ReloadPresetCommand { get; }

    public Command DeletePresetCommand { get; }

    // ---- Amp and cabinet ----

    public ObservableCollection<RigFile> Amps { get; }

    public ObservableCollection<RigFile> Cabinets { get; }

    public RigFile SelectedAmp
    {
        get => selectedAmp;
        set
        {
            if (value != null && Set(ref selectedAmp, value))
                _ = LoadAmpAsync(value);
        }
    }

    public RigFile SelectedCabinet
    {
        get => selectedCabinet;
        set
        {
            if (value != null && Set(ref selectedCabinet, value))
                LoadCabinet(value);
        }
    }

    public string AmpDescription
    {
        get => ampDescription;
        private set => Set(ref ampDescription, value);
    }

    /// <summary>False when the capture already includes a speaker, so a second one isn't added.</summary>
    public bool CanChooseCabinet => !ampIncludesCabinet;

    public bool IsCabinetBuiltIn => ampIncludesCabinet;

    // ---- Audio ----

    public IReadOnlyList<string> Drivers { get; }

    public bool HasDrivers => Drivers.Count > 0;

    public string? SelectedDriver
    {
        get => selectedDriver;
        set => Set(ref selectedDriver, value);
    }

    /// <summary>The input the guitar is plugged into, counting from 1.</summary>
    public int InputNumber
    {
        get => inputNumber;
        set => Set(ref inputNumber, Math.Max(1, value));
    }

    public IReadOnlyList<BufferChoice> BufferChoices { get; }

    public BufferChoice SelectedBuffer
    {
        get => selectedBuffer;
        set => Set(ref selectedBuffer, value);
    }

    public bool CanChangeDevice => !IsLive;

    public bool IsLive
    {
        get => asio.IsRunning;
        set
        {
            if (value)
                StartLive();
            else
                StopWith("Stopped.");
        }
    }

    public bool IsPlayingRecording
    {
        get => player != null;
        set
        {
            if (value)
                PlayRecording();
            else
                StopWith("Stopped.");
        }
    }

    public bool IsMuted
    {
        get => chain.Muted;
        set
        {
            chain.Muted = value;
            Notify();
        }
    }

    // ---- Readouts ----

    /// <summary>Input level on the meter, 0 to 1 over a 60 dB range.</summary>
    public double InputLevel
    {
        get => inputLevel;
        private set => Set(ref inputLevel, value);
    }

    public double OutputLevel
    {
        get => outputLevel;
        private set => Set(ref outputLevel, value);
    }

    public string Performance
    {
        get => performance;
        private set => Set(ref performance, value);
    }

    public string Status
    {
        get => status;
        private set => Set(ref status, value);
    }

    public void Dispose()
    {
        timer.Stop();
        SaveSettings();
        StopAudio();
        asio.Dispose();
    }

    // ---- The board ----

    private PedalChoice MakeChoice(string name, ObservableCollection<PedalViewModel> side)
    {
        var style = PedalStyle.For(name);
        var swatch = new LinearGradientBrush(style.Light, style.Dark, 65);
        swatch.Freeze();
        return new PedalChoice(name, style.Tagline, swatch, new Command(() =>
        {
            if (side.Count >= PedalsPerSide)
                return;
            side.Add(MakePedal(PedalCatalog.Create(name)));
            IsAfterPage = side == PedalsAfterAmp;
            UpdateBoard();
        }));
    }

    private PedalViewModel MakePedal(RigPedal pedal) => new(pedal, MovePedal, RemovePedal);

    private void MovePedal(PedalViewModel pedal, int direction)
    {
        var isBefore = PedalsBeforeAmp.Contains(pedal);
        var side = isBefore ? PedalsBeforeAmp : PedalsAfterAmp;
        var from = side.IndexOf(pedal);
        var to = from + direction;
        if (from < 0)
            return;
        if (to >= 0 && to < side.Count)
        {
            side.Move(from, to);
        }
        else if (isBefore == direction > 0 && (isBefore ? HasRoomAfterAmp : HasRoomBeforeAmp))
        {
            // Across the amp, where it runs in stereo rather than mono, so it takes a copy.
            var copy = MakePedal(PedalCatalog.Create(pedal.Pedal.GetState())!);
            side.RemoveAt(from);
            if (isBefore)
                PedalsAfterAmp.Insert(0, copy);
            else
                PedalsBeforeAmp.Add(copy);
            IsAfterPage = isBefore; // follow it
        }
        UpdateBoard();
    }

    private void RemovePedal(PedalViewModel pedal)
    {
        if (PedalsBeforeAmp.Remove(pedal) || PedalsAfterAmp.Remove(pedal))
            UpdateBoard();
    }

    /// <summary>Tells the engine and the buttons that the pedals have changed.</summary>
    private void UpdateBoard()
    {
        chain.SetPedals([.. PedalsBeforeAmp.Select(p => p.Pedal)], [.. PedalsAfterAmp.Select(p => p.Pedal)]);
        for (var i = 0; i < PedalsBeforeAmp.Count; i++)
        {
            PedalsBeforeAmp[i].CanMoveLeft = i > 0;
            PedalsBeforeAmp[i].CanMoveRight = i < PedalsBeforeAmp.Count - 1 || HasRoomAfterAmp;
        }
        for (var i = 0; i < PedalsAfterAmp.Count; i++)
        {
            PedalsAfterAmp[i].CanMoveLeft = i > 0 || HasRoomBeforeAmp;
            PedalsAfterAmp[i].CanMoveRight = i < PedalsAfterAmp.Count - 1;
        }
        NotifyPages();
    }

    private void NotifyPages()
    {
        Notify(nameof(IsPaged));
        Notify(nameof(IsBeforePage));
        Notify(nameof(ShowBeforeAmp));
        Notify(nameof(ShowAfterAmp));
        Notify(nameof(CanAddBeforeAmp));
        Notify(nameof(CanAddAfterAmp));
    }

    // ---- Presets ----

    private void RestoreRig()
    {
        foreach (var preset in RigPreset.BuiltIn)
            Presets.Add(preset);
        try
        {
            foreach (var preset in presetStore.Load())
                Presets.Add(preset);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not read your presets: " + ex.Message;
        }
        var rig = settings.Rig ?? RigPreset.BuiltIn[0];
        selectedPreset = FindPreset(rig.Name);
        presetName = rig.Name ?? "";
        SetPedals(rig); // now rather than when the amp has loaded, so the board isn't empty at first
        LoadPreset(rig);
    }

    /// <summary>
    /// Loads a preset. The old sound carries on until the new amp is ready, and then
    /// everything changes together.
    /// </summary>
    private void LoadPreset(RigPreset preset)
    {
        loadingPreset = preset;
        var amp = FindFile(Amps, preset.Amp, Amps.Count);
        if (amp == null)
            Status = $"This preset's amp was not found, so the current one is still in use: {preset.Amp}";
        selectedAmp = amp ?? selectedAmp;
        Notify(nameof(SelectedAmp));
        _ = LoadAmpAsync(selectedAmp);
    }

    /// <summary>Changes the rest of the rig, now that the preset's amp has loaded.</summary>
    private void FinishPreset()
    {
        if (loadingPreset is not { } preset)
            return;
        loadingPreset = null;
        var cabinet = FindFile(Cabinets, preset.Cabinet, Cabinets.Count - 1);
        if (cabinet == null)
            Status = $"This preset's cabinet was not found, so the current one is still in use: {preset.Cabinet}";
        selectedCabinet = cabinet ?? selectedCabinet;
        Notify(nameof(SelectedCabinet));
        LoadCabinet(selectedCabinet);
        if (!SamePedals(PedalsBeforeAmp, preset.BeforeAmp) || !SamePedals(PedalsAfterAmp, preset.AfterAmp))
            SetPedals(preset);
        UpdatePresetNote();

        static bool SamePedals(IEnumerable<PedalViewModel> pedals, IReadOnlyList<PedalState>? states) =>
            JsonSerializer.Serialize(pedals.Select(p => p.Pedal.GetState())) == JsonSerializer.Serialize(states);
    }

    private void UpdatePresetNote()
    {
        if (loadingPreset != null)
            return; // half of the rig is still the old one
        PresetNote = FindPreset(presetName) is not { } preset ? "Not saved"
            : IsUnchanged(preset) ? ""
            : "Edited";
    }

    private bool IsUnchanged(RigPreset preset)
    {
        return Same(selectedAmp.Key, preset.Amp) && Same(selectedCabinet.Key, preset.Cabinet)
            && SameSide(PedalsBeforeAmp, preset.BeforeAmp) && SameSide(PedalsAfterAmp, preset.AfterAmp);

        static bool Same(string key, string? saved) => string.Equals(key, saved, StringComparison.OrdinalIgnoreCase);

        static bool SameSide(ObservableCollection<PedalViewModel> pedals, IReadOnlyList<PedalState>? states) =>
            pedals.Count == (states?.Count ?? 0) && pedals.Select((pedal, i) => states![i].Matches(pedal.Pedal)).All(same => same);
    }

    private void SetPedals(RigPreset preset)
    {
        Fill(PedalsBeforeAmp, preset.BeforeAmp);
        Fill(PedalsAfterAmp, preset.AfterAmp);
        UpdateBoard();

        void Fill(ObservableCollection<PedalViewModel> side, IReadOnlyList<PedalState>? states)
        {
            side.Clear();
            foreach (var pedal in (states ?? []).Select(PedalCatalog.Create).OfType<RigPedal>().Take(PedalsPerSide))
                side.Add(MakePedal(pedal));
        }
    }

    private RigPreset GetRig(string name) => loadingPreset is { } preset
        ? preset with { Name = name }
        : new RigPreset(name, [.. PedalsBeforeAmp.Select(p => p.Pedal.GetState())], [.. PedalsAfterAmp.Select(p => p.Pedal.GetState())],
            selectedAmp.Key, selectedCabinet.Key);

    private RigPreset? FindPreset(string? name) => Presets.FirstOrDefault(p => PresetStore.SameName(p.Name, name?.Trim() ?? ""));

    /// <summary>Finds an amp or cabinet in the list, adding it if it is a file that isn't listed yet.</summary>
    private static RigFile? FindFile(ObservableCollection<RigFile> files, string? key, int insertAt)
    {
        var file = files.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
        if (file == null && Path.IsPathFullyQualified(key ?? "") && File.Exists(key))
        {
            file = new RigFile(Path.GetFileNameWithoutExtension(key), key);
            files.Insert(insertAt, file);
        }
        return file;
    }

    private void SavePreset()
    {
        var name = presetName.Trim();
        var existing = FindPreset(name);
        if (name.Length == 0 || (existing != null && RigPreset.BuiltIn.Contains(existing)))
        {
            Status = "Type a new name in the preset box, then press Save. The built-in presets can't be changed.";
            return;
        }
        var preset = GetRig(name);
        if (!TryChangePresets(() => presetStore.Save(preset)))
            return;
        if (existing == null)
            Presets.Add(preset);
        else
            Presets[Presets.IndexOf(existing)] = preset;
        ShowPreset(preset);
        UpdatePresetNote();
        Status = $"Saved {name}.";
    }

    private void ReloadPreset()
    {
        if (FindPreset(presetName) is not { } preset)
        {
            Status = "There is no preset with that name.";
            return;
        }
        Status = $"Loaded {preset.Name}.";
        ShowPreset(preset);
        LoadPreset(preset);
    }

    private void DeletePreset()
    {
        if (FindPreset(presetName) is not { } preset || RigPreset.BuiltIn.Contains(preset))
        {
            Status = "Only presets you have saved can be deleted.";
            return;
        }
        if (!TryChangePresets(() => presetStore.Delete(preset.Name)))
            return;
        Presets.Remove(preset);
        ShowPreset(null);
        PresetName = preset.Name;
        UpdatePresetNote();
        Status = $"Deleted {preset.Name}. Press Save to put it back.";
    }

    private bool TryChangePresets(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not save your presets: " + ex.Message;
            return false;
        }
    }

    /// <summary>Shows a preset as selected without loading it.</summary>
    private void ShowPreset(RigPreset? preset)
    {
        selectedPreset = preset;
        Notify(nameof(SelectedPreset));
        PresetName = preset?.Name ?? "";
    }

    private void SaveSettings()
    {
        settings = settings with
        {
            InputGainDb = chain.InputGain.Value,
            MasterGainDb = chain.MasterGain.Value,
            Rig = GetRig(presetName.Trim()),
            TunerOn = Tuner.IsOn,
        };
        settings.Save(settingsPath);
    }

    // ---- Loading ----

    private async Task LoadAmpAsync(RigFile file)
    {
        var load = ++ampLoads;
        try
        {
            var amp = await Task.Run(() => AmpCatalog.LoadAmp(file));
            if (load != ampLoads)
                return; // another amp was chosen meanwhile
            chain.Amp.Load(amp.Effect, amp.Gain);
            AmpDescription = amp.Description;
            if (ampIncludesCabinet != amp.IncludesCabinet)
            {
                ampIncludesCabinet = amp.IncludesCabinet;
                Notify(nameof(CanChooseCabinet));
                Notify(nameof(IsCabinetBuiltIn));
                LoadCabinet(selectedCabinet);
            }
        }
        catch (Exception ex)
        {
            if (load != ampLoads)
                return;
            Status = $"Could not load {file.Label}: {ex.Message}";
        }
        FinishPreset();
    }

    private void LoadCabinet(RigFile file)
    {
        try
        {
            chain.Cabinet.Load(ampIncludesCabinet || file == NoCabinet ? null : AmpCatalog.LoadCabinet(file.Path));
        }
        catch (Exception ex)
        {
            Status = $"Could not load {file.Label}: {ex.Message}";
        }
    }

    private void BrowseForAmp()
    {
        if (Browse("NAM captures (*.nam)|*.nam") is { } path)
        {
            var file = new RigFile(Path.GetFileNameWithoutExtension(path), path);
            Amps.Add(file);
            SelectedAmp = file;
        }
    }

    private void BrowseForCabinet()
    {
        if (Browse("Impulse responses (*.wav)|*.wav") is { } path)
        {
            var file = new RigFile(Path.GetFileNameWithoutExtension(path), path);
            Cabinets.Insert(Cabinets.Count - 1, file);
            SelectedCabinet = file;
        }
    }

    private void BrowseForRecording()
    {
        if (Browse("Dry guitar recordings (*.wav)|*.wav") is { } path)
        {
            recordingPath = path;
            PlayRecording();
        }
    }

    private static string? Browse(string filter)
    {
        var dialog = new OpenFileDialog { Filter = filter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private void StartLive()
    {
        StopAudio();
        if (selectedDriver == null)
        {
            StopWith("Choose the ASIO device your guitar is plugged into first.");
            return;
        }
        try
        {
            // Start silent, in case the input is a microphone next to the speakers.
            IsMuted = true;
            asio.Start(selectedDriver, inputNumber - 1, selectedBuffer.Frames);
            // Only now, so that a setup that doesn't work is never remembered.
            settings = settings with { Driver = selectedDriver, InputNumber = inputNumber, BufferFrames = selectedBuffer.Frames };
            SaveSettings();
            Status = "Live, and muted for safety. Press Mute to hear it. Turn off direct monitoring on your interface.";
        }
        catch (Exception ex)
        {
            StopAudio();
            Status = ex.Message;
        }
        NotifyAudioState();
    }

    private void RestartAsio()
    {
        try
        {
            asio.Restart();
        }
        catch (Exception ex)
        {
            StopWith("Could not restart after the driver's settings changed: " + ex.Message);
        }
    }

    private void PlayRecording()
    {
        StopAudio();
        try
        {
            var (samples, sampleRate) = RecordingSource.LoadWav(recordingPath);
            recording = new RecordingSource(chain, samples, sampleRate);
            IsMuted = false;
            chain.Begin(sampleRate);
            player = new WasapiPlayerBuilder().Build();
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(recording);
            player.Play();
            Status = $"Looping {Path.GetFileNameWithoutExtension(recordingPath)} through the rig.";
        }
        catch (Exception ex)
        {
            StopAudio();
            Status = "Could not play the recording: " + ex.Message;
        }
        NotifyAudioState();
    }

    /// <summary>The recording loops for ever, so an unexpected stop means the device failed.</summary>
    private void OnPlaybackStopped(object? sender, StoppedEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (ReferenceEquals(sender, player))
            StopWith("Playback stopped" + (e.Exception == null ? "." : ": " + e.Exception.Message));
    });

    private void StopWith(string message)
    {
        StopAudio();
        Status = message;
        NotifyAudioState();
    }

    private void StopAudio()
    {
        asio.Stop();
        var stopping = player;
        player = null;
        recording = null;
        if (stopping != null)
        {
            stopping.Dispose(); // waits for the playback thread
            chain.End();
        }
    }

    private void NotifyAudioState()
    {
        Notify(nameof(IsLive));
        Notify(nameof(IsPlayingRecording));
        Notify(nameof(CanChangeDevice));
    }

    private void UpdateMeters()
    {
        InputLevel = Fall(inputLevel, chain.TakeInputPeak());
        OutputLevel = Fall(outputLevel, chain.TakeOutputPeak());
        Tuner.Update();
        if (asio.TakeFeedbackDetected())
        {
            Notify(nameof(IsMuted));
            Status = "Muted: the output was stuck at full level, which usually means feedback.";
        }

        // Checking now and then is simpler than having every knob, switch and list report changes.
        if (++meterTicks % 4 == 0)
            UpdatePresetNote();

        // Numbers are unreadable if they change as fast as the meters.
        if (meterTicks % 10 != 0)
            return;
        var meter = asio.IsRunning ? asio.Meter : recording?.Meter;
        if (meter == null)
        {
            Performance = "";
            return;
        }
        var (average, worst) = meter.TakeLoad();
        var text = $"DSP {average:P0} (peak {worst:P0})   Late buffers {meter.LateCallbacks}";
        if (asio.IsRunning)
            text = $"{chain.SampleRate / 1000.0:0.#} kHz   {asio.BufferFrames} samples   Latency {asio.LatencyMilliseconds:0.0} ms   " + text;
        Performance = text;
    }

    private static double Fall(double shown, float peak)
    {
        var level = peak > 0 ? Math.Clamp(1 + 20 * Math.Log10(peak) / 60, 0, 1) : 0;
        return Math.Max(level, shown - 0.04);
    }
}
