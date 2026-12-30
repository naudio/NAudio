using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudioGuitarRig.Tone3000;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>
/// The TONE3000 window: an introduction, a wait while the user chooses in the browser, and
/// then the details of the tone, with its models to switch between. It also lists the downloads,
/// so that they can be used again or deleted.
/// </summary>
public sealed class ToneBrowserViewModel : ObservableObject, IDisposable
{
    private readonly Tone3000Client client;
    private readonly ToneLibrary library;
    private readonly ToneKind kind;
    private readonly Action<TonePack, ToneModel> use;
    private readonly Func<TonePack, ToneModel?> modelInUse;
    private readonly Func<TonePack, string> usedBy;
    private readonly Action<TonePack> delete;
    private CancellationTokenSource? work;
    private IReadOnlyList<DownloadedTone>? downloads;
    private ToneBadge? badge;
    private ToneModel? selectedModel;
    private string message = "";

    /// <param name="client">The connection to TONE3000.</param>
    /// <param name="library">Where downloads are kept.</param>
    /// <param name="kind">Whether to look for amps or cabinets.</param>
    /// <param name="current">The tone to show first, if there is one.</param>
    /// <param name="currentModel">The model of it that is in use.</param>
    /// <param name="use">Loads a downloaded model into the rig.</param>
    /// <param name="modelInUse">Finds the model of a tone that the rig is using, if any.</param>
    /// <param name="usedBy">Names the presets that need a tone.</param>
    /// <param name="delete">Deletes a tone, and stops using it.</param>
    public ToneBrowserViewModel(Tone3000Client client, ToneLibrary library, ToneKind kind, TonePack? current, ToneModel? currentModel,
        Action<TonePack, ToneModel> use, Func<TonePack, ToneModel?> modelInUse, Func<TonePack, string> usedBy, Action<TonePack> delete)
    {
        this.client = client;
        this.library = library;
        this.kind = kind;
        this.use = use;
        this.modelInUse = modelInUse;
        this.usedBy = usedBy;
        this.delete = delete;
        BrowseCommand = new Command(() => _ = BrowseAsync());
        CancelCommand = new Command(() => work?.Cancel());
        OpenPageCommand = new Command(OpenPage);
        ShowDownloadsCommand = new Command(ShowDownloads);
        HideDownloadsCommand = new Command(HideDownloads);
        if (current != null)
        {
            badge = new ToneBadge(current, library, 400);
            selectedModel = currentModel;
        }
    }

    /// <summary>Raised when the browser has done its part, to bring the rig back to the front.</summary>
    public event EventHandler? Returned;

    public Command BrowseCommand { get; }

    public Command CancelCommand { get; }

    public Command OpenPageCommand { get; }

    public Command ShowDownloadsCommand { get; }

    public Command HideDownloadsCommand { get; }

    public string Introduction => kind == ToneKind.Amp
        ? "TONE3000 is a huge library of Neural Amp Modeler captures of real amps, shared by musicians all over the world. "
            + "Choose one in your browser, and it will be downloaded and loaded into the rig."
        : "TONE3000 also has impulse responses of real speaker cabinets, shared by musicians all over the world. "
            + "Choose one in your browser, and it will be downloaded and loaded into the rig.";

    public bool IsBusy => work != null;

    public bool ShowIntroduction => !IsBusy && !IsListing && badge == null;

    public bool ShowTone => !IsBusy && !IsListing && badge != null;

    /// <summary>True when the downloads are shown instead of a tone.</summary>
    public bool IsListing => !IsBusy && downloads != null;

    public bool IsNotListing => !IsListing;

    public bool HasNoDownloads => downloads is { Count: 0 };

    public IReadOnlyList<DownloadedTone> Downloads => downloads ?? [];

    /// <summary>The tone being shown.</summary>
    public ToneBadge? Badge => badge;

    public string License => badge?.Pack.Tone.LicenseLabel is { Length: > 0 } license ? "License: " + license : "";

    public string Description => badge?.Pack.Tone.Description ?? "";

    public IReadOnlyList<ToneModel> Models => badge?.Pack.Models ?? [];

    /// <summary>Choosing a model downloads it if necessary and puts it in the rig.</summary>
    public ToneModel? SelectedModel
    {
        get => selectedModel;
        set
        {
            if (value != null && badge != null && !IsBusy && value != selectedModel)
                _ = RunAsync("Downloading…", cancellation => UseAsync(badge.Pack, value, cancellation));
        }
    }

    /// <summary>What is happening, or what went wrong.</summary>
    public string Message
    {
        get => message;
        private set => Set(ref message, value);
    }

    public bool HasOutcome => !IsBusy && message.Length > 0;

    public void Dispose() => work?.Cancel();

    private void ShowDownloads()
    {
        work?.Cancel(); // it may be waiting for the browser
        Message = "";
        ListDownloads();
    }

    private void HideDownloads()
    {
        downloads = null;
        Message = "";
        NotifyAll();
    }

    private void ListDownloads()
    {
        try
        {
            downloads = [.. library.Load().OrderBy(pack => pack.Tone.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(pack => new DownloadedTone(pack, library, usedBy(pack), Choose, Delete))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            downloads = [];
            Message = "Could not read your downloaded tones: " + ex.Message;
        }
        NotifyAll();
    }

    /// <summary>Loads a tone from the list, and shows its details so that the model can be changed.</summary>
    private void Choose(TonePack pack)
    {
        if ((modelInUse(pack) ?? pack.Models.FirstOrDefault(model => library.Has(pack.Tone, model))) is not { } model)
        {
            ListDownloads(); // its files have been deleted since the list was made
            return;
        }
        downloads = null;
        Message = "";
        Use(pack, model);
        NotifyAll();
    }

    private void Delete(TonePack pack)
    {
        try
        {
            delete(pack);
            if (badge?.Pack.Tone.Id == pack.Tone.Id)
            {
                badge = null;
                selectedModel = null;
            }
            Message = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not delete {pack.Tone.Title}: {ex.Message}";
        }
        ListDownloads();
    }

    private Task BrowseAsync() => RunAsync("Choose a tone in your browser. The rig is waiting for it.", async cancellation =>
    {
        var pack = await client.ChooseAsync(kind, cancellation);
        Returned?.Invoke(this, EventArgs.Empty);
        if (pack == null)
            return;
        Message = $"Downloading {pack.Tone.Title}…";
        await client.DownloadPicturesAsync(pack.Tone, cancellation);
        await UseAsync(pack, pack.Models[0], cancellation);
    });

    private async Task UseAsync(TonePack pack, ToneModel model, CancellationToken cancellation)
    {
        await client.DownloadAsync(pack, model, cancellation);
        Use(pack, model);
    }

    private void Use(TonePack pack, ToneModel model)
    {
        badge = new ToneBadge(pack, library, 400);
        selectedModel = model;
        use(pack, model);
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> action)
    {
        if (IsBusy)
            return;
        using var source = new CancellationTokenSource();
        work = source;
        Message = status;
        NotifyAll();
        var outcome = "";
        try
        {
            await action(source.Token);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
        }
        catch (Tone3000Exception ex)
        {
            outcome = ex.Message;
        }
        catch (Exception ex)
        {
            outcome = "That didn't work: " + ex.Message;
        }
        work = null;
        Message = outcome;
        NotifyAll();
    }

    private void OpenPage()
    {
        // The address came from the internet, so make sure that it is a page on their site.
        if (Uri.TryCreate(badge?.Pack.Tone.Url, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps
            && (page.Host == "tone3000.com" || page.Host == "www.tone3000.com"))
            OpenInBrowser(page);
    }

    public static void OpenInBrowser(Uri page) => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });

    private void NotifyAll()
    {
        Notify(nameof(IsBusy));
        Notify(nameof(HasOutcome));
        Notify(nameof(ShowIntroduction));
        Notify(nameof(ShowTone));
        Notify(nameof(IsListing));
        Notify(nameof(IsNotListing));
        Notify(nameof(HasNoDownloads));
        Notify(nameof(Downloads));
        Notify(nameof(Badge));
        Notify(nameof(License));
        Notify(nameof(Description));
        Notify(nameof(Models));
        Notify(nameof(SelectedModel));
    }
}
