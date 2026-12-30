using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NAudio.Wave;
using NAudioDaw.Engine;
using NAudioDaw.Plugins;
using NAudioSamples.Shared;

namespace NAudioDaw.ViewModels;

/// <summary>Connects the window to the open project and its player.</summary>
public sealed class StudioViewModel : ObservableObject, IDisposable
{
    /// <summary>How long a knob has to stay still for its next change to be a separate step to undo.</summary>
    private static readonly TimeSpan AdjustPause = TimeSpan.FromMilliseconds(600);

    private const string NeedsAsio = "Recording needs an ASIO device. Choose one with the Audio button.";
    private const string WindowsDevice = "Windows output (can't record)";

    private readonly string unsavedFolder;
    private readonly string settingsPath;
    private readonly Action<string> recycle;
    private readonly DispatcherTimer clock;
    private readonly DispatcherTimer adjustTimer;
    private readonly DispatcherTimer pluginTimer;
    private readonly PluginLoader loader;
    private readonly Dictionary<Guid, PluginWindow> pluginWindows = [];

    private ProjectFolder folder;
    private UndoHistory history;
    private Project savedProject;
    private ProjectPlayer player = null!;
    private PluginRack plugins = null!;
    private IAudioDevice output = null!;
    private Recorder? recorder;
    private long recordingStart;
    private int recordingLatency;
    private AppSettings settings;
    private (string Name, Guid Target)? adjusting;
    private CancellationTokenSource? working;
    private Task work = Task.CompletedTask;
    private Guid? selectedClip;
    private (Clip Clip, Guid Track, string TrackName)? copied;
    private EffectViewModel? selectedEffect;
    private bool isMixerOpen;
    private double masterLeft;
    private double masterRight;
    private GridSize grid = GridSize.Beat;
    private long position;
    private LoopRange? loopRange;
    private bool isLooping;
    private int dropouts;
    private int problems;
    private string status = "";
    private bool isReady;
    private string pluginProblems = "";

    /// <summary>Starts with a new project.</summary>
    /// <param name="dataFolder">Where to keep settings, and projects until they are saved.</param>
    /// <param name="recycle">Sends a file or folder to the Recycle Bin.</param>
    public StudioViewModel(string dataFolder, Action<string> recycle)
    {
        unsavedFolder = Path.Combine(dataFolder, "Unsaved");
        settingsPath = Path.Combine(dataFolder, "settings.json");
        settings = AppSettings.Load(settingsPath);
        loader = new PluginLoader(dataFolder);
        Catalog = new PluginCatalog(Path.Combine(dataFolder, "plugins.json"), Environment.ProcessPath!);
        Devices = [WindowsDevice, .. AsioDevice.GetDriverNames()];
        this.recycle = recycle;
        savedProject = Project.Create(DefaultSampleRate);
        history = new UndoHistory(savedProject);
        folder = ProjectFolder.CreateUnsaved(unsavedFolder, savedProject);

        Master = new KnobViewModel("Master", Project.SilentDb, Project.HighestLevelDb, () => Project.MasterDb,
            x => Adjust("Change master level", default, p => p with { MasterDb = x }), KnobViewModel.FormatDecibels);
        ClipGain = new KnobViewModel("Clip gain", Project.SilentDb, Project.HighestLevelDb, () => SelectedClip?.GainDb ?? 0,
            x => { if (selectedClip is { } clip) Adjust("Change clip gain", clip, p => p.SetClipGain(clip, x)); }, KnobViewModel.FormatDecibels);

        clock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) };
        clock.Tick += (_, _) => UpdatePosition();
        adjustTimer = new DispatcherTimer { Interval = AdjustPause };
        adjustTimer.Tick += (_, _) => FinishAdjusting();
        pluginTimer = new DispatcherTimer { Interval = AdjustPause };
        pluginTimer.Tick += (_, _) => SavePlugins([]);
        Use(folder, savedProject);
        Status = "Drop audio files on the timeline to begin.";
        clock.Start();
    }

    public const int DefaultSampleRate = 48000;

    /// <summary>Raised when the clips need to be drawn again.</summary>
    public event Action? ClipsChanged;

    public TimeView View { get; } = new();

    public WaveformStore Waveforms { get; } = new();

    public ObservableCollection<TrackViewModel> Tracks { get; } = [];

    public KnobViewModel Master { get; }

    public KnobViewModel ClipGain { get; }

    public EffectViewModel Reverb { get; private set; } = null!;

    public EffectViewModel Delay { get; private set; } = null!;

    public EffectViewModel Limiter { get; private set; } = null!;

    /// <summary>The mixer is showing, instead of the clip's controls.</summary>
    public bool IsMixerOpen
    {
        get => isMixerOpen;
        set => Set(ref isMixerOpen, value);
    }

    /// <summary>The effect whose controls are showing in the mixer.</summary>
    public EffectViewModel? SelectedEffect
    {
        get => selectedEffect;
        set
        {
            var before = selectedEffect;
            if (!Set(ref selectedEffect, value))
                return;
            before?.NotifySelected();
            value?.NotifySelected();
            Notify(nameof(HasSelectedEffect));
        }
    }

    public bool HasSelectedEffect => selectedEffect != null;

    /// <summary>The plug-ins that can be added.</summary>
    internal PluginCatalog Catalog { get; }

    /// <summary>The level of the finished mix, from 0 to 1.</summary>
    public double MasterLeft
    {
        get => masterLeft;
        private set => Set(ref masterLeft, value);
    }

    public double MasterRight
    {
        get => masterRight;
        private set => Set(ref masterRight, value);
    }

    public Project Project => history.Current;

    public string Title => $"{Name}{(!folder.IsUnsaved && HasUnsavedChanges ? "*" : "")} - NAudio DAW";

    public string Name => folder.IsUnsaved ? "New project" : Path.GetFileNameWithoutExtension(folder.File);

    /// <summary>The ASIO drivers, after the Windows output.</summary>
    public IReadOnlyList<string> Devices { get; }

    public string Device
    {
        get => settings.AsioDriver ?? WindowsDevice;
        set
        {
            if (value != null && value != Device && !IsRecording && IsReady)
            {
                IsPlaying = false;
                output.Dispose();
                settings = settings with { AsioDriver = value == WindowsDevice ? null : value };
                CreateDevice();
                // Find out now whether it works, while the user is still choosing.
                if (StartDevice())
                    SaveSettings();
            }
            NotifyDevice();
        }
    }

    public bool IsAsio => settings.AsioDriver != null;

    public string DeviceText => output.Description;

    /// <summary>Moves recordings earlier, in milliseconds, for a driver that reports the wrong latency.</summary>
    public double RecordingOffset
    {
        get => settings.RecordingOffsetMs;
        set
        {
            if (double.IsFinite(value))
                settings = settings with { RecordingOffsetMs = Math.Clamp(value, -500, 500) };
            SaveSettings();
            Notify();
        }
    }

    public bool HasMetronome
    {
        get => settings.HasMetronome;
        set
        {
            settings = settings with { HasMetronome = value };
            player.HasMetronome = value;
            SaveSettings();
            Notify();
        }
    }

    public bool HasCountIn
    {
        get => settings.HasCountIn;
        set
        {
            settings = settings with { HasCountIn = value };
            SaveSettings();
            Notify();
        }
    }

    public bool IsRecording => recorder != null;

    public string Format => $"{Project.SampleRate / 1000.0:0.#} kHz";

    public bool IsUnsaved => folder.IsUnsaved;

    /// <summary>Whether closing the project now would lose anything.</summary>
    public bool HasUnsavedChanges => folder.IsUnsaved ? !ProjectFolder.IsEmpty(folder.Folder) : history.Current != savedProject;

    public string Status
    {
        get => status;
        set => Set(ref status, value);
    }

    /// <summary>False while a project is being moved or closed, when nothing can be changed.</summary>
    public bool IsReady
    {
        get => isReady;
        private set => Set(ref isReady, value);
    }

    /// <summary>Files are being imported or exported.</summary>
    public bool IsBusy => working != null;

    public IReadOnlyList<Choice<GridSize>> GridSizes { get; } =
        [new("Off", GridSize.Off), new("Bars", GridSize.Bar), new("Beats", GridSize.Beat), new("1/2 beats", GridSize.HalfBeat), new("1/4 beats", GridSize.QuarterBeat)];

    public GridSize Grid
    {
        get => grid;
        set
        {
            if (Set(ref grid, value))
                ClipsChanged?.Invoke();
        }
    }

    public double Tempo
    {
        get => Project.Tempo;
        set
        {
            if (double.IsFinite(value))
                Do("Change tempo", p => p with { Tempo = Math.Clamp(value, 20, 400) });
            Notify();
        }
    }

    public IReadOnlyList<int> BeatsPerBarChoices { get; } = [2, 3, 4, 5, 6, 7, 8, 9, 12];

    public int BeatsPerBar
    {
        get => Project.BeatsPerBar;
        set => Do("Change beats in a bar", p => p with { BeatsPerBar = value });
    }

    public bool IsPlaying
    {
        get => player.IsPlaying;
        set
        {
            if (value == player.IsPlaying)
                return;
            if (value)
                Play();
            else if (IsRecording)
                StopRecording();
            else
                player.Stop();
            Notify();
        }
    }

    /// <summary>The part of the timeline that has been chosen to loop, which isn't part of the project.</summary>
    public LoopRange? LoopRange
    {
        get => loopRange;
        private set
        {
            if (Set(ref loopRange, value))
                ClipsChanged?.Invoke();
        }
    }

    /// <summary>Play the chosen range over and over, except while recording.</summary>
    public bool IsLooping
    {
        get => isLooping;
        set
        {
            if (value && LoopRange == null)
                Status = "Drag along the bar numbers above the tracks to choose what to loop.";
            else if (Set(ref isLooping, value))
                UpdateLoop();
            Notify();
            ClipsChanged?.Invoke();
        }
    }

    /// <summary>The next frame to play.</summary>
    public long Position
    {
        get => position;
        private set
        {
            if (!Set(ref position, value))
                return;
            Notify(nameof(PositionText));
            Notify(nameof(TimeText));
        }
    }

    public string PositionText => new TimeGrid(Project).FormatBeat(position);

    public string TimeText => new TimeGrid(Project).FormatTime(position);

    public string DropoutText => dropouts == 0 ? "" : $"The disk was too slow {dropouts} times";

    public Guid? SelectedClipId
    {
        get => selectedClip;
        set
        {
            if (selectedClip == value)
                return;
            FinishAdjusting();
            selectedClip = value;
            NotifySelection();
            ClipsChanged?.Invoke();
        }
    }

    public Clip? SelectedClip => selectedClip is { } id ? Project.FindClip(id) : null;

    public bool HasSelection => SelectedClip != null;

    /// <summary>Clear it to go back to the name of the file.</summary>
    public string SelectedClipName
    {
        get => SelectedClip?.DisplayName ?? "No clip selected";
        set
        {
            if (SelectedClip is { } clip && value.Trim() != clip.DisplayName)
                Do("Rename clip", p => p.RenameClip(clip.Id, value));
            Notify();
        }
    }

    public string SelectedClipText => SelectedClip is { } clip
        ? $"Length {Seconds(clip.Length)}, fade in {Seconds(clip.FadeIn)}, fade out {Seconds(clip.FadeOut)}"
        : "Click a clip to change it.";

    public string UndoText => history.UndoName is { } name ? $"Undo: {name} (Ctrl+Z)" : "Nothing to undo";

    public string RedoText => history.RedoName is { } name ? $"Redo: {name} (Ctrl+Y)" : "Nothing to redo";

    public bool CanUndo => history.UndoName != null;

    public bool CanRedo => history.RedoName != null;

    public string GetFullPath(Clip clip) => Path.GetFullPath(clip.File, folder.Folder);

    /// <summary>Makes an edit that is a step of its own to undo.</summary>
    public void Do(string name, Func<Project, Project> edit)
    {
        FinishAdjusting();
        history.Do(name, edit);
        AfterStep();
    }

    /// <summary>Changes a value that keeps changing while a knob turns. That is all one step to undo.</summary>
    /// <param name="name">What to call it.</param>
    /// <param name="target">What it belongs to.</param>
    /// <param name="edit">Sets the latest value.</param>
    public void Adjust(string name, Guid target, Func<Project, Project> edit)
    {
        if (adjusting != (name, target))
            FinishAdjusting();
        adjusting = (name, target);
        history.Preview(edit);
        adjustTimer.Stop();
        adjustTimer.Start();
    }

    /// <summary>Shows the project as it would be if a drag ended now.</summary>
    public void PreviewDrag(Func<Project, Project> edit)
    {
        FinishAdjusting();
        history.Preview(edit);
    }

    public void CommitDrag(string name)
    {
        history.Commit(name);
        AfterStep();
    }

    public void CancelDrag() => history.Cancel();

    public void Undo()
    {
        FinishAdjusting();
        history.Undo();
        AfterStep();
    }

    public void Redo()
    {
        FinishAdjusting();
        history.Redo();
        AfterStep();
    }

    /// <summary>Shows a range while it is being dragged out.</summary>
    /// <returns>False if it is too short to loop.</returns>
    public bool PreviewLoop(LoopRange range)
    {
        // A tenth of a second is a buzz already.
        if (range.Length < Project.SampleRate / 10)
            return false;
        LoopRange = range;
        return true;
    }

    /// <summary>Starts looping the range that has been dragged out, or goes back to an earlier one.</summary>
    public void FinishLoop(LoopRange? range)
    {
        LoopRange = range;
        if (range == null)
            IsLooping = false;
        else if (IsLooping)
            UpdateLoop();
        else
            IsLooping = true;
    }

    /// <summary>Adds a plug-in to a track, and shows its window.</summary>
    /// <returns>The effect, or null if it couldn't be loaded.</returns>
    public Guid? AddPlugin(Guid track, PluginInfo info)
    {
        FinishAdjusting();
        EffectSlot? effect = null;
        if (!TryPlugin("add", info.Name, () => effect = plugins.Add(info)))
            return null;
        Do($"Add {info.Name}", p => p.AddEffect(track, effect!));
        Status = $"Added {info.Name}.";
        ShowPlugin(effect!.Id);
        return effect.Id;
    }

    /// <summary>It is loaded, so it has a window to show.</summary>
    public bool HasPlugin(Guid effect) => plugins.Get(effect) != null;

    /// <summary>Opens a plug-in's own window, or brings it to the front.</summary>
    public void ShowPlugin(Guid effect)
    {
        if (pluginWindows.TryGetValue(effect, out var open))
        {
            open.Activate();
            return;
        }
        if (plugins.Get(effect) is not VstEffect plugin || Project.FindEffect(effect) is not { } slot)
            return;
        TryPlugin("open", slot.Name, () =>
        {
            if (plugin.CreateView() is not { } view)
            {
                Status = $"{slot.Name} doesn't have a window.";
                return;
            }
            var window = new PluginWindow(view) { Title = $"{slot.Name} - {Project.Tracks.First(t => t.Effects.Contains(slot)).Name}" };
            pluginWindows[effect] = window;
            window.Closed += (_, _) =>
            {
                pluginWindows.Remove(effect);
                // Not everything that can be changed in there is reported.
                SavePlugins([effect]);
            };
            try
            {
                PluginWindowOpening?.Invoke(window);
                window.Show();
                plugins.OnWindowOpened(effect);
            }
            catch
            {
                window.Close();
                throw;
            }
        });
    }

    /// <summary>Raised before a plug-in's window is shown, to say where it goes.</summary>
    public event Action<System.Windows.Window>? PluginWindowOpening;

    /// <summary>Adds an empty track, which starts with the same input as the last one.</summary>
    public void AddTrack() => Do("Add track", p =>
    {
        var last = p.Tracks.LastOrDefault();
        return p.AddTrack(new Track($"Track {p.Tracks.Length + 1}") { Input = last?.Input ?? 0, IsInputStereo = last?.IsInputStereo ?? false });
    });

    /// <summary>The inputs that a track can choose from. The one that it has is always there, even if the device isn't.</summary>
    public IReadOnlyList<InputChoice> GetInputs(Track track)
    {
        var names = output.Inputs;
        var choices = new List<InputChoice>();
        for (var i = 0; i < names.Count; i++)
            choices.Add(new InputChoice(i, false, $"{i + 1}: {names[i]}"));
        for (var i = 0; i + 1 < names.Count; i += 2)
            choices.Add(new InputChoice(i, true, $"{i + 1}+{i + 2}: stereo"));
        if (!choices.Any(c => c.First == track.Input && c.IsStereo == track.IsInputStereo))
            choices.Add(new InputChoice(track.Input, track.IsInputStereo, track.IsInputStereo ? $"{track.Input + 1}+{track.Input + 2}" : $"{track.Input + 1}"));
        return choices;
    }

    /// <summary>A track has been armed or monitored, or stopped being.</summary>
    public void OnInputsUsed(bool isUsed)
    {
        if (isUsed && !IsAsio)
            Status = NeedsAsio;
        else if (isUsed)
            StartDevice();
        UpdateRoutes();
    }

    /// <summary>Opens the driver's own settings.</summary>
    public void ShowControlPanel()
    {
        if (!StartDevice())
            return;
        try
        {
            (output as AsioAudio)?.ShowControlPanel();
        }
        catch (Exception ex)
        {
            Status = "Could not open the driver's settings: " + ex.Message;
        }
    }

    /// <summary>Records the armed tracks from the playhead, or stops.</summary>
    public async Task ToggleRecordingAsync()
    {
        if (IsRecording)
        {
            StopRecording();
            return;
        }
        if (IsBusy || !IsReady)
            return;
        var armed = Tracks.Where(t => t.IsArmed).ToArray();
        if (!IsAsio || armed.Length == 0)
        {
            Status = !IsAsio ? NeedsAsio : "Arm a track first, with the red button beside it.";
            return;
        }
        if (!StartDevice() || output.Live is not { } live)
            return;
        if (armed.FirstOrDefault(t => t.Route.Right >= live.Inputs.Length) is { } wrong)
        {
            Status = $"Choose another input for {wrong.Name}. This device doesn't have that one.";
            return;
        }
        FinishAdjusting();
        // The audio thread has to stop before it can start again with a count-in.
        player.Stop();
        player.SetLoop(null);
        for (var i = 0; (player.IsRunning || !player.IsReady) && i < 100; i++)
            await Task.Delay(10);
        if (IsRecording || !IsReady || output.Live != live)
        {
            UpdateLoop();
            return;
        }
        if (player.IsRunning || !player.IsReady)
        {
            Status = "The audio is taking too long to get ready. Try again in a moment.";
            UpdateLoop();
            Notify(nameof(IsPlaying));
            return;
        }

        var countIn = HasCountIn ? (int)Math.Round(new TimeGrid(Project).FramesPerBar) : 0;
        // What is heard, and so played along to, is late by the effects as well as the device.
        recordingLatency = player.Latency;
        var latency = output.Latency + recordingLatency + (long)Math.Round(RecordingOffset * Project.SampleRate / 1000);
        recordingStart = player.Position;
        if (!TryFile("record", () => recorder = new Recorder(folder.Folder, Project.SampleRate,
            armed.Select(t => (Project.Tracks.First(x => x.Id == t.Id), t.Route)), recordingStart, countIn, latency)))
        {
            UpdateLoop();
            return;
        }
        live.Recorder = recorder;
        player.Play(countIn);
        Status = armed.Length == 1 ? $"Recording {armed[0].Name}." : $"Recording {armed.Length} tracks.";
        NotifyRecording();
    }

    /// <summary>Ends any recording, and adds it to the project. The playhead goes back to where it began.</summary>
    public void StopRecording()
    {
        if (recorder is not { } ending)
            return;
        recorder = null;
        if (output.Live is { } live)
            live.Recorder = null;
        player.Stop();
        var takes = ending.Finish();
        ending.Dispose();
        if (takes.Count > 0)
        {
            Do("Record", p => p.AddTakes(takes));
            SelectedClipId = takes[0].Clip.Id;
        }
        TryFile("tidy up", () => Recorder.ForgetNotes(folder.Folder));
        Status = ending.Problem is { } problem ? "The recording stopped early, as it couldn't be saved: " + problem
            : ending.LostFrames > 0 ? $"Recorded, but the disk was too slow, so {Seconds(ending.LostFrames)} is silent."
            : takes.Count == 0 ? "Stopped before there was anything to keep."
            : "Recorded. Press Play to hear it, or undo to try again.";
        NotifyRecording();
        UpdateLoop();
        Seek(recordingStart);
    }

    /// <summary>The clips being recorded, as they are so far.</summary>
    public IEnumerable<(Guid Track, Clip Clip, Func<long, long, Peak> FindPeak)> GetRecordingProgress() => recorder?.GetProgress() ?? [];

    /// <summary>Finds the recordings and converted files that no clip uses, now or in the last save.</summary>
    public IReadOnlyList<FileInfo> FindUnusedFiles()
    {
        IReadOnlyList<FileInfo> files = [];
        if (IsRecording || IsBusy)
            Status = "Wait for the recording, import or export to finish.";
        else if (TryFile("look for unused files", () => files = folder.FindUnused(Project, savedProject)) && files.Count == 0)
            Status = "There are no unused recordings."
                + (!folder.IsUnsaved && HasUnsavedChanges ? " If you have just deleted some, save the project first." : "");
        return files;
    }

    /// <summary>Sends unused files to the Recycle Bin. Nothing can be undone after that, as it might need one of them.</summary>
    public void RemoveUnusedFiles(IReadOnlyList<FileInfo> files)
    {
        FinishAdjusting();
        history.Clear();
        NotifyHistory();
        if (copied is { } c && files.Any(f => string.Equals(f.FullName, GetFullPath(c.Clip), StringComparison.OrdinalIgnoreCase)))
            copied = null;
        var removed = 0;
        foreach (var file in files)
        {
            if (TryFile("remove a file", () => recycle(file.FullName)))
                removed++;
        }
        if (removed == files.Count)
            Status = removed == 1 ? "Moved 1 file to the Recycle Bin." : $"Moved {removed} files to the Recycle Bin.";
    }

    /// <summary>Splits the selected clip where the playhead is, or every clip there if none is selected.</summary>
    public void Split()
    {
        var clips = SelectedClip is { } selected ? [selected] : Project.Tracks.SelectMany(t => t.Clips).ToArray();
        var at = Position;
        var cut = clips.Where(c => c.Start < at && at < c.End).ToArray();
        if (cut.Length == 0)
            Status = selectedClip != null ? "Move the playhead over the selected clip to split it." : "Move the playhead over a clip to split it.";
        else
            Do(cut.Length == 1 ? "Split clip" : "Split clips", p => cut.Aggregate(p, (project, clip) => project.SplitClip(clip.Id, at)));
    }

    public void Duplicate()
    {
        if (SelectedClip is not { } clip)
            return;
        var before = Project.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
        Do("Duplicate clip", p => p.DuplicateClip(clip.Id));
        SelectedClipId = Project.Tracks.SelectMany(t => t.Clips).First(c => !before.Contains(c.Id)).Id;
    }

    public void Copy()
    {
        if (SelectedClip is not { } clip)
        {
            Status = "Select a clip to copy.";
            return;
        }
        var track = Project.Tracks.First(t => t.Clips.Contains(clip));
        copied = (clip, track.Id, track.Name);
        Status = $"Copied {clip.DisplayName}. Paste puts it at the playhead.";
    }

    public void Cut()
    {
        Copy();
        Delete();
    }

    /// <summary>
    /// Adds what was copied at the playhead, on the track that it came from. The playhead moves on to
    /// the next step of the grid after it, ready for another.
    /// </summary>
    public void Paste()
    {
        if (copied is not { } from)
        {
            Status = "Copy a clip first.";
            return;
        }
        var time = new TimeGrid(Project);
        // Nobody can hit the exact frame while it is moving.
        var clip = from.Clip with { Id = Guid.NewGuid(), Start = player.IsRunning ? Math.Max(0, time.Snap(Position, Grid)) : Position };
        Do("Paste clip", p => p.Tracks.Any(t => t.Id == from.Track)
            ? p.AddClip(from.Track, clip)
            : p.AddTrack(new Track(from.TrackName) { Clips = [clip] }));
        SelectedClipId = clip.Id;
        if (!player.IsRunning)
            Seek(time.SnapForward(clip.End, Grid));
    }

    /// <summary>Fills the loop range with copies of the selected clip, or the rest of the project if there isn't one.</summary>
    public void Repeat(RepeatStep step)
    {
        if (SelectedClip is not { } clip)
            return;
        var before = Project.Tracks.Sum(t => t.Clips.Length);
        var range = LoopRange ?? new LoopRange(0, Project.Length);
        Do("Repeat clip", p => p.RepeatClip(clip.Id, step, range.Start, range.End));
        var added = Project.Tracks.Sum(t => t.Clips.Length) - before;
        Status = added > 0 ? $"Added {(added == 1 ? "1 copy" : $"{added} copies")} of {clip.DisplayName}."
            : LoopRange != null ? "There is no room for more copies after the clip in the loop range."
            : "There is no room for more copies before the end of the project. Drag along the bar numbers to choose a range to fill.";
    }

    public void Delete()
    {
        if (SelectedClip is { } clip)
            Do("Delete clip", p => p.RemoveClip(clip.Id));
    }

    public void Seek(long frame)
    {
        // A recording has to stay lined up with what it began with.
        if (IsRecording)
            return;
        player.Seek(frame);
        UpdatePosition();
        ShowPlayhead();
    }

    /// <summary>Adds audio files at a place on the timeline.</summary>
    /// <param name="paths">The first goes on the track, and the others on new ones.</param>
    /// <param name="at">Where to put them.</param>
    /// <param name="track">The track, or null for a new one.</param>
    public Task ImportAsync(IReadOnlyList<string> paths, long at, Guid? track) => WorkAsync(async cancellation =>
    {
        var clips = new List<(string Name, Clip Clip)>();
        var problems = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            Status = $"Importing {name}...";
            try
            {
                var clip = await Task.Run(() => AudioImporter.Import(path, Project.SampleRate, folder.Folder, cancellation), cancellation);
                clips.Add((name, clip with { Start = at }));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Which exception depends on the format, and it could be any file at all.
                problems.Add($"Could not import {Path.GetFileName(path)}: {ex.Message}");
            }
        }
        if (clips.Count > 0)
        {
            Do(clips.Count == 1 ? "Import" : "Import files", p =>
            {
                foreach (var (name, clip) in clips)
                {
                    p = clip == clips[0].Clip && track is { } id && p.Tracks.Any(t => t.Id == id)
                        ? p.AddClip(id, clip)
                        : p.AddTrack(new Track(name) { Clips = [clip] });
                }
                return p;
            });
            SelectedClipId = clips[0].Clip.Id;
        }
        Status = problems.Count > 0 ? string.Join(" ", problems) : clips.Count == 1 ? $"Imported {clips[0].Name}." : $"Imported {clips.Count} files.";
    });

    public Task ExportAsync(string path) => WorkAsync(async cancellation =>
    {
        FinishEditing();
        var project = Project;
        var progress = new Progress<double>(x =>
        {
            if (IsBusy)
                Status = $"Exporting: {x:P0}";
        });
        try
        {
            // Second copies of the plug-ins, as the first ones are still listening to the inputs.
            using var exportPlugins = new PluginRack(project.SampleRate, info => loader.Open(info, project.SampleRate, false));
            var missing = exportPlugins.Load(project);
            var peak = await Task.Run(() => ProjectExporter.Export(project, folder.Folder, path, new EveryPercent(progress), cancellation, exportPlugins), cancellation);
            if (exportPlugins.TakeProblem() is { } problem)
                missing = [.. missing, problem];
            Status = missing.Count > 0
                ? $"Exported {Path.GetFileName(path)}, but some plug-ins are missing from it. {string.Join(" ", missing)}"
                : peak > 0
                ? $"Exported {Path.GetFileName(path)}, but it is {peak:0.0} dB too loud and will distort. Switch on the limiter, or turn down the master level."
                : $"Exported {Path.GetFileName(path)}. Its loudest point is {peak:0.0} dB.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = "Could not export: " + ex.Message;
        }
    });

    /// <summary>Saves the project where it is. One that is new has to be given a place with <see cref="SaveAsync"/>.</summary>
    /// <returns>Whether it worked.</returns>
    public bool Save()
    {
        FinishEditing();
        if (!TryFile("save", () => folder.Save(Project)))
            return false;
        savedProject = Project;
        Status = $"Saved {Name}.";
        Notify(nameof(Title));
        return true;
    }

    /// <summary>Saves a new project for the first time, in a folder of its own.</summary>
    /// <param name="path">Where the user would like the project file. The folder is made next to it.</param>
    /// <returns>Whether it worked.</returns>
    public async Task<bool> SaveAsync(string path)
    {
        StopRecording();
        if (IsBusy)
        {
            Status = "Wait for the import or export to finish.";
            return false;
        }
        FinishEditing();
        var at = Position;
        var saved = false;
        await WorkAsync(async _ =>
        {
            // The folder can't move while any of its files are open.
            await StopUsingFilesAsync();
            try
            {
                await Task.Run(() =>
                {
                    folder.Save(Project);
                    folder.MoveTo(path);
                });
                savedProject = Project;
                saved = true;
                Status = $"Saved {Name} in {folder.Folder}.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status = "Could not save: " + ex.Message;
            }
            StartPlayer();
            player.Seek(at);
            Refresh();
        });
        return saved;
    }

    /// <summary>Closes this project, whatever state it is in, and starts another.</summary>
    /// <param name="discard">Send it to the Recycle Bin, if it was never saved.</param>
    /// <param name="sampleRate">The rate of the new one.</param>
    public async Task NewAsync(bool discard, int sampleRate)
    {
        ProjectFolder? created = null;
        var project = Project.Create(sampleRate);
        if (!TryFile("start a project", () => created = ProjectFolder.CreateUnsaved(unsavedFolder, project)))
            return;
        await CloseAsync(discard);
        Use(created!, project);
        Status = $"This is a new project, at {Format}.";
    }

    /// <summary>Closes this project, whatever state it is in, and opens another. This one stays if the other can't be opened.</summary>
    /// <param name="path">The project file.</param>
    /// <param name="discard">Send this one to the Recycle Bin, if it was never saved.</param>
    /// <param name="isUnsaved">The other is one that was found after a crash.</param>
    public async Task OpenAsync(string path, bool discard, bool isUnsaved = false)
    {
        Project? project = null;
        ProjectFolder? opened = null;
        if (!TryFile("open the project", () =>
        {
            project = ProjectFile.Load(path);
            opened = isUnsaved ? ProjectFolder.Reopen(path) : ProjectFolder.Open(path);
        }))
            return;
        await CloseAsync(discard);
        Use(opened!, project!);
        Status = isUnsaved ? "Reopened the project that wasn't saved." : $"Opened {Name}.";
        var interrupted = Recorder.FindInterrupted(folder.Folder, Project.SampleRate);
        if (interrupted.Count > 0)
        {
            Do("Recover recording", p => p.AddTakes(interrupted));
            Status = $"Opened {Name}, and recovered what was being recorded when the app closed.";
        }
        Status += pluginProblems;
        TryFile("tidy up", () => Recorder.ForgetNotes(folder.Folder));
        View.Fit();
    }

    public IReadOnlyList<string> FindAbandoned() => ProjectFolder.FindAbandoned(unsavedFolder);

    /// <summary>Sends a project that was found after a crash to the Recycle Bin.</summary>
    public void DiscardAbandoned(string file) => TryFile("discard the project", () => recycle(Path.GetDirectoryName(file)!));

    /// <summary>Stops everything and lets go of the project. Nothing else can be used until another is opened.</summary>
    public async Task CloseAsync(bool discard)
    {
        StopRecording();
        FinishEditing();
        working?.Cancel();
        await work;
        // First, as it looks for changes, which go to the player.
        foreach (var window in pluginWindows.Values.ToArray())
            window.Close();
        await StopUsingFilesAsync();
        pluginTimer.Stop();
        plugins.Dispose();
        if (folder.Close() && discard)
            TryFile("discard the project", () => recycle(folder.Folder));
    }

    /// <summary>Only after <see cref="CloseAsync"/>.</summary>
    public void Dispose()
    {
        clock.Stop();
        recorder?.Dispose();
        output.Dispose();
        player.Dispose();
        Waveforms.Dispose();
    }

    private static string Seconds(long frames, int rate) => $"{(double)frames / rate:0.00} s";

    private string Seconds(long frames) => Seconds(frames, Project.SampleRate);

    private void Use(ProjectFolder newFolder, Project project)
    {
        folder = newFolder;
        plugins = new PluginRack(project.SampleRate, info => loader.Open(info, project.SampleRate, true));
        plugins.Changed += () => OnPlugin(() =>
        {
            pluginTimer.Stop();
            pluginTimer.Start();
        });
        plugins.LatencyChanged += () => OnPlugin(() =>
        {
            if (IsReady)
                player.RefreshEffects();
        });
        savedProject = project;
        history = new UndoHistory(project);
        history.Changed += OnProjectChanged;
        selectedClip = null;
        copied = null; // its file could belong to the old project
        SelectedEffect = null;
        // Not through the properties, as the old player has gone.
        (loopRange, isLooping) = (null, false);
        Notify(nameof(IsLooping));
        // These belong to the project, unlike the ones on tracks, which are replaced with their tracks.
        (Reverb, Delay, Limiter) = (new(this, project.Reverb, false), new(this, project.Delay, false), new(this, project.Limiter, false));
        foreach (var name in new[] { nameof(Reverb), nameof(Delay), nameof(Limiter) })
            Notify(name);
        pluginProblems = LoadPlugins();
        StartPlayer();
        View.Scroll = 0;
        Refresh();
    }

    private void StartPlayer()
    {
        player = new ProjectPlayer(Project, folder.Folder, plugins) { HasMetronome = HasMetronome };
        problems = 0;
        UpdateLoop();
        CreateDevice();
        IsReady = true;
        if (Tracks.Any(t => t.IsMonitored))
            StartDevice();
    }

    private void CreateDevice()
    {
        output = settings.AsioDriver is { } driver ? new AsioAudio(player, driver) : new WindowsAudio(player);
        output.Stopped += OnOutputStopped;
        output.Interrupted += OnOutputInterrupted;
        NotifyDevice();
    }

    private bool StartDevice()
    {
        try
        {
            output.Start();
            UpdateRoutes();
            return true;
        }
        catch (Exception ex)
        {
            Status = "Could not open the audio device: " + ex.Message;
            return false;
        }
        finally
        {
            NotifyDevice();
        }
    }

    /// <summary>Tells the audio thread which inputs go to which tracks.</summary>
    private void UpdateRoutes()
    {
        if (output.Live is { } live)
            live.Routes = [.. Tracks.Select(t => t.Route).Where(r => r.Right < live.Inputs.Length)];
    }

    private async Task StopUsingFilesAsync()
    {
        IsReady = false;
        output.Dispose();
        player.Stop();
        player.Dispose();
        Notify(nameof(IsPlaying));
        await Waveforms.ClearAsync();
    }

    private void Play()
    {
        if (IsLooping && LoopRange is { } range)
        {
            if (!range.Contains(player.Position))
                Seek(range.Start);
        }
        // From the end, there would be nothing to hear.
        else if (player.Position >= Project.Length)
            Seek(0);
        if (StartDevice())
            player.Play();
    }

    private void UpdateLoop()
    {
        player.SetLoop(IsLooping && !IsRecording ? LoopRange : null);
        // It would never come back from after the end.
        if (IsLooping && player.IsPlaying && LoopRange is { } range && player.Position >= range.End)
            Seek(range.Start);
    }

    private void OnOutputStopped(Exception? problem)
    {
        IsPlaying = false;
        Status = "The audio device stopped. Press Play to start it again. " + problem?.Message;
        NotifyDevice();
    }

    /// <summary>The driver's settings are changing. It will carry on playing afterwards.</summary>
    private void OnOutputInterrupted()
    {
        if (!IsRecording)
            return;
        StopRecording();
        Status = "The recording ended because the driver's settings changed.";
    }

    private void OnProjectChanged()
    {
        if (LoadPlugins() is { Length: > 0 } text)
            Status = text.Trim();
        player.SetProject(Project, folder.Folder);
        foreach (var (effect, window) in pluginWindows.ToArray())
        {
            if (Project.FindEffect(effect) == null)
                window.Close();
        }
        Refresh();
    }

    /// <summary>Loads the project's plug-ins, and gives them its settings.</summary>
    /// <returns>What went wrong, or nothing.</returns>
    private string LoadPlugins() => plugins.Load(Project) is { Count: > 0 } found ? " Some plug-ins aren't working. " + string.Join(" ", found) : "";

    /// <summary>Puts what has been changed in the plug-ins' windows into the project, as a step to undo.</summary>
    private void SavePlugins(IReadOnlyCollection<Guid> alsoCheck)
    {
        pluginTimer.Stop();
        if (history.IsPreviewing || !IsReady)
        {
            // Once the drag has ended, or the project has been saved.
            pluginTimer.Start();
            return;
        }
        var project = plugins.Save(Project, alsoCheck);
        if (project == Project)
            return;
        var changed = project.Tracks.SelectMany(t => t.Effects).Except(Project.Tracks.SelectMany(t => t.Effects)).ToArray();
        history.Do(changed.Length == 1 ? $"Change {changed[0].Name}" : "Change plug-ins", _ => project);
        AfterStep();
    }

    /// <summary>Plug-ins can call from any thread.</summary>
    private void OnPlugin(Action action)
    {
        if (clock.Dispatcher.CheckAccess())
            action();
        else
            clock.Dispatcher.BeginInvoke(action);
    }

    /// <summary>Does something with a plug-in, which can fail in any way at all.</summary>
    private bool TryPlugin(string what, string name, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Could not {what} {name}: {ex.Message}";
            return false;
        }
    }

    /// <summary>A step to undo has been added or used, and nothing is still being dragged.</summary>
    private void AfterStep()
    {
        if (folder.IsUnsaved)
            TryFile("save", () => folder.Save(Project));
        NotifyHistory();
    }

    private void FinishAdjusting()
    {
        adjustTimer.Stop();
        if (adjusting is { } last)
        {
            adjusting = null;
            history.Commit(last.Name);
            AfterStep();
        }
        if (pluginTimer.IsEnabled)
            SavePlugins([]);
    }

    /// <summary>Gets everything into the project, before it is saved or closed.</summary>
    public void FinishEditing()
    {
        FinishAdjusting();
        SavePlugins(pluginWindows.Keys);
    }

    private void Refresh()
    {
        var tracks = Project.Tracks;
        for (var i = 0; i < tracks.Length; i++)
        {
            while (i < Tracks.Count && Tracks[i].Id != tracks[i].Id && tracks.All(t => t.Id != Tracks[i].Id))
                Tracks.RemoveAt(i);
            if (i < Tracks.Count && Tracks[i].Id == tracks[i].Id)
                Tracks[i].Refresh(tracks[i], i);
            else
                Tracks.Insert(i, new TrackViewModel(this, tracks[i], i));
        }
        while (Tracks.Count > tracks.Length)
            Tracks.RemoveAt(Tracks.Count - 1);

        if (SelectedClip == null)
            selectedClip = null;
        Reverb.Refresh(Project.Reverb);
        Delay.Refresh(Project.Delay);
        Limiter.Refresh(Project.Limiter);
        if (SelectedEffect is { IsOnTrack: true } effect && !Tracks.Any(t => t.Effects.Contains(effect)))
            SelectedEffect = null;
        UpdateRoutes();
        View.Length = Project.Length;
        Master.Refresh();
        foreach (var name in new[] { nameof(Tempo), nameof(BeatsPerBar), nameof(Format), nameof(PositionText) })
            Notify(name);
        NotifySelection();
        NotifyHistory();
        ClipsChanged?.Invoke();
    }

    private void NotifySelection()
    {
        ClipGain.Refresh();
        foreach (var name in new[] { nameof(HasSelection), nameof(SelectedClipName), nameof(SelectedClipText) })
            Notify(name);
    }

    private void NotifyRecording()
    {
        Notify(nameof(IsRecording));
        Notify(nameof(IsPlaying));
        View.Length = Project.Length;
        ClipsChanged?.Invoke();
    }

    private void NotifyDevice()
    {
        foreach (var name in new[] { nameof(Device), nameof(DeviceText), nameof(IsAsio) })
            Notify(name);
        foreach (var track in Tracks)
            track.RefreshInputs();
    }

    private void SaveSettings() => settings.Save(settingsPath);

    private void NotifyHistory()
    {
        foreach (var name in new[] { nameof(UndoText), nameof(RedoText), nameof(CanUndo), nameof(CanRedo), nameof(Title) })
            Notify(name);
    }

    private void UpdatePosition()
    {
        var wasShowing = View.ToX(position) is >= 0 and var x && x <= View.Width;
        var last = position;
        Position = player.Position;
        if (dropouts != player.Dropouts)
        {
            dropouts = player.Dropouts;
            Notify(nameof(DropoutText));
        }
        ShowInputs();
        ShowLevels();
        if (recorder?.Problem != null)
        {
            StopRecording();
        }
        else if (IsRecording && player.IsReady && player.Latency != recordingLatency)
        {
            // The rest wouldn't line up with the beginning.
            StopRecording();
            Status = "The recording ended because an effect was added or removed that changes the timing of the mix.";
        }
        if (plugins.TakeProblem() is { } problem)
            Status = problem;
        if (player.Problems is var found && found.Count != problems)
        {
            if (found.Count > problems)
                Status = "Some audio can't be played. " + string.Join(" ", found);
            problems = found.Count;
        }
        if (!player.IsPlaying)
            return;
        // Follow it, unless the user has scrolled away.
        if (wasShowing)
            ShowPlayhead();
        if (IsRecording)
        {
            View.Length = Math.Max(Project.Length, position);
            ClipsChanged?.Invoke();
            return;
        }
        if (last < Project.Length && position >= Project.Length && !(IsLooping && LoopRange is { } range && range.Contains(position)))
            IsPlaying = false;
    }

    private void ShowInputs()
    {
        // Two tracks can share an input, so each peak can only be taken once.
        var live = output.Live;
        var peaks = live == null ? [] : new float[live.Inputs.Length];
        for (var i = 0; i < peaks.Length; i++)
            peaks[i] = live!.TakePeak(i);
        foreach (var track in Tracks)
            track.ShowInput(track.Route.Right < peaks.Length ? Math.Max(peaks[track.Route.Left], peaks[track.Route.Right]) : 0);
    }

    private void ShowLevels()
    {
        foreach (var track in Tracks)
            track.ShowOutput(player.TakePeak(track.Id));
        var (left, right) = player.TakeMasterPeaks();
        MasterLeft = TrackViewModel.MoveMeter(masterLeft, left);
        MasterRight = TrackViewModel.MoveMeter(masterRight, right);
        Limiter.ShowReduction(player.GetGainReduction(Limiter.Id));
        if (SelectedEffect is { HasReduction: true, IsOnTrack: true } effect)
            effect.ShowReduction(player.GetGainReduction(effect.Id));
    }

    private void ShowPlayhead()
    {
        var x = View.ToX(position);
        if (x < 0 || x > View.Width)
            View.Scroll += x - View.Width * 0.1;
    }

    /// <summary>Does something slow with files, one at a time.</summary>
    private async Task WorkAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy || IsRecording)
        {
            Status = "Wait for the recording, import or export to finish.";
            return;
        }
        using var cancellation = working = new CancellationTokenSource();
        Notify(nameof(IsBusy));
        var done = new TaskCompletionSource();
        work = done.Task;
        try
        {
            await action(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled.";
        }
        finally
        {
            working = null;
            Notify(nameof(IsBusy));
            done.SetResult();
        }
    }

    private bool TryFile(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = $"Could not {what}: {ex.Message}";
            return false;
        }
    }

    /// <summary>The exporter reports every block, which would keep the window busy.</summary>
    private sealed class EveryPercent(IProgress<double> target) : IProgress<double>
    {
        private int last;

        public void Report(double value)
        {
            var percent = (int)(value * 100);
            if (percent == last)
                return;
            last = percent;
            target.Report(value);
        }
    }
}

/// <summary>Something to choose from a list.</summary>
public sealed record Choice<T>(string Name, T Value);
