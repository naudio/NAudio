using NAudioDrumMachine.Engine;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>The button for one of the patterns.</summary>
public sealed class PatternSlotViewModel : ObservableObject
{
    private readonly MachineViewModel machine;
    private readonly DrumPattern pattern;
    private bool isPlaying;
    private bool isEmpty;

    public PatternSlotViewModel(MachineViewModel machine, DrumPattern pattern, int index)
    {
        this.machine = machine;
        this.pattern = pattern;
        Index = index;
        Name = ((char)('A' + index)).ToString();
    }

    public int Index { get; }

    public string Name { get; }

    public string FullName => $"Pattern {Name}";

    public string Hint => $"{FullName} (F{Index + 1}). While playing, it starts when the current pattern ends.";

    public bool IsSelected
    {
        get => machine.SelectedPattern == Index;
        set
        {
            if (value)
                machine.SelectedPattern = Index;
        }
    }

    public bool IsPlaying
    {
        get => isPlaying;
        private set => Set(ref isPlaying, value);
    }

    public bool IsEmpty
    {
        get => isEmpty;
        private set => Set(ref isEmpty, value);
    }

    public void Update(int playingPattern)
    {
        IsPlaying = playingPattern == Index;
        IsEmpty = pattern.IsEmpty;
    }

    public void RefreshSelection() => Notify(nameof(IsSelected));
}

/// <summary>An entry in the menu of ready-made patterns.</summary>
public sealed record PresetViewModel(string Name, string Tempo, Command Load);
