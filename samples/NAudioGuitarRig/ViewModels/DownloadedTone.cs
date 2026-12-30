using System;
using NAudioGuitarRig.Tone3000;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>A tone in the list of downloads, to use again or delete. Deleting takes a second press, to confirm.</summary>
public sealed class DownloadedTone : ObservableObject
{
    private bool isConfirming;

    /// <param name="pack">The tone.</param>
    /// <param name="library">Where it is kept.</param>
    /// <param name="usedBy">Names the presets that need it. Empty if none do.</param>
    /// <param name="choose">Loads it into the rig.</param>
    /// <param name="delete">Deletes it.</param>
    public DownloadedTone(TonePack pack, ToneLibrary library, string usedBy, Action<TonePack> choose, Action<TonePack> delete)
    {
        Badge = new ToneBadge(pack, library);
        var models = library.CountModels(pack);
        Usage = (models == 1 ? "1 model" : $"{models} models") + (usedBy.Length == 0 ? "" : " · Used by " + usedBy);
        ChooseCommand = new Command(() => choose(pack));
        DeleteCommand = new Command(() => IsConfirming = true);
        KeepCommand = new Command(() => IsConfirming = false);
        ConfirmCommand = new Command(() => delete(pack));
    }

    public ToneBadge Badge { get; }

    public string Usage { get; }

    public Command ChooseCommand { get; }

    public Command DeleteCommand { get; }

    public Command KeepCommand { get; }

    public Command ConfirmCommand { get; }

    public bool IsConfirming
    {
        get => isConfirming;
        private set
        {
            if (Set(ref isConfirming, value))
                Notify(nameof(IsNotConfirming));
        }
    }

    public bool IsNotConfirming => !isConfirming;
}
