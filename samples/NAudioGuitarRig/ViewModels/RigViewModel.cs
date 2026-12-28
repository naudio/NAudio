using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
    private static readonly RigFile NoCabinet = new("No cabinet", "");

    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer timer;
    private readonly RigChain chain;
    private readonly AsioRig asio;
    private WasapiPlayer? player;
    private RecordingSource? recording;
    private string recordingPath = AmpCatalog.DemoRecording;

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

    public RigViewModel()
    {
        var drive = RigPedal.CreateDrive();
        var delay = RigPedal.CreateDelay();
        var reverb = RigPedal.CreateReverb();
        chain = new RigChain([drive], [delay, reverb]);
        InputKnob = new KnobViewModel(chain.InputGain);
        MasterKnob = new KnobViewModel(chain.MasterGain);

        PedalsBeforeAmp =
        [
            new PedalViewModel(drive, new PedalStyle(Color.FromRgb(0x5F, 0xC4, 0x8A), Color.FromRgb(0x14, 0x6B, 0x45),
                Color.FromRgb(0xFB, 0xF6, 0xDF), "OVERDRIVE",
                // Mountains with a rising sun.
                "M0,40 L18,16 L28,28 L44,4 L62,30 L72,20 L90,40 M8,40 L20,26 L28,34 M34,40 L45,18 L58,38 M66,12 A8,8 0 1 1 82,12 A8,8 0 1 1 66,12"),
                isOn: false),
        ];
        PedalsAfterAmp =
        [
            new PedalViewModel(delay, new PedalStyle(Color.FromRgb(0x5B, 0x9B, 0xE0), Color.FromRgb(0x1B, 0x3F, 0x8C),
                Color.FromRgb(0xF2, 0xF6, 0xFF), "DIGITAL DELAY",
                // A note and its fading repeats.
                "M6,4 L6,40 M22,10 L22,38 M37,15 L37,36 M51,19 L51,34 M64,23 L64,32 M76,26 L76,31 M87,28 L87,30"),
                isOn: false),
            new PedalViewModel(reverb, new PedalStyle(Color.FromRgb(0xA5, 0x86, 0xD6), Color.FromRgb(0x4A, 0x2C, 0x7E),
                Color.FromRgb(0xFB, 0xF3, 0xFF), "REVERB",
                // Arches receding down a hall.
                "M4,40 L4,24 A41,24 0 0 1 86,24 L86,40 M18,40 L18,27 A27,17 0 0 1 72,27 L72,40 M31,40 L31,30 A14,11 0 0 1 59,30 L59,40"),
                isOn: true),
        ];

        Amps = new ObservableCollection<RigFile>(AmpCatalog.Amps);
        Cabinets = new ObservableCollection<RigFile>([.. AmpCatalog.Cabinets, NoCabinet]);
        selectedAmp = Amps[0];
        selectedCabinet = Cabinets[0];
        BufferChoices =
        [
            new("Driver default", null),
            .. new[] { 32, 64, 128, 256, 512 }.Select(n => new BufferChoice($"{n} samples", n)),
        ];
        var settings = RigSettings.Load(RigSettings.DefaultPath);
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

        Status = Drivers.Count == 0 ? "No ASIO driver found. You can still play the demo recording."
            : selectedDriver == null ? "Choose the ASIO device your guitar is plugged into, or play the demo recording."
            : "Press Play live, or play the demo recording.";
        _ = LoadAmpAsync(selectedAmp);
        LoadCabinet(selectedCabinet);

        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => UpdateMeters();
        timer.Start();
    }

    public IReadOnlyList<PedalViewModel> PedalsBeforeAmp { get; }

    public IReadOnlyList<PedalViewModel> PedalsAfterAmp { get; }

    public KnobViewModel InputKnob { get; }

    public KnobViewModel MasterKnob { get; }

    public Command LoadAmpCommand { get; }

    public Command LoadCabinetCommand { get; }

    public Command ChooseRecordingCommand { get; }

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
        StopAudio();
        asio.Dispose();
    }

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
                LoadCabinet(selectedCabinet);
            }
        }
        catch (Exception ex)
        {
            if (load == ampLoads)
                Status = $"Could not load {file.Label}: {ex.Message}";
        }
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
            new RigSettings(selectedDriver, inputNumber, selectedBuffer.Frames).Save(RigSettings.DefaultPath);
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
        if (asio.TakeFeedbackDetected())
        {
            Notify(nameof(IsMuted));
            Status = "Muted: the output was stuck at full level, which usually means feedback.";
        }

        // Numbers are unreadable if they change as fast as the meters.
        if (++meterTicks % 10 != 0)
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
