using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using NAudioDaw.Engine;
using NAudioDaw.ViewModels;

namespace NAudioDaw;

public partial class MainWindow : Window
{
    private const double ZoomStep = 1.25;
    private const string ProjectFilter = "NAudio DAW projects|*" + ProjectFile.Extension;

    private bool isClosing;
    private bool isAsking;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new StudioViewModel(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioDaw"), Recycle);
        Loaded += OnLoaded;
        Lanes.RenameRequested += RenameClip;
        Studio.PluginWindowOpening += window =>
        {
            window.Owner = this;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        };
    }

    private StudioViewModel Studio => (StudioViewModel)DataContext;

    private static void Recycle(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }

    /// <summary>Offers any projects that a crash left unsaved.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Lanes.Focus();
        foreach (var file in Studio.FindAbandoned())
        {
            var answer = MessageBox.Show(this,
                $"A project that was never saved has been found, last changed on {File.GetLastWriteTime(file):f}.\n\n"
                + "Yes: reopen it\nNo: move it to the Recycle Bin\nCancel: ask again next time",
                "Unsaved project", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes)
            {
                await Studio.OpenAsync(file, false, true);
                return;
            }
            if (answer == MessageBoxResult.No)
                Studio.DiscardAbandoned(file);
        }
    }

    /// <summary>The keys work wherever the focus is, apart from while typing.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!Studio.IsReady)
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBoxBase)
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                if (e.Key == Key.Escape && Keyboard.FocusedElement is TextBox box)
                    box.GetBindingExpression(TextBox.TextProperty).UpdateTarget();
                Lanes.Focus();
                e.Handled = true;
            }
            return;
        }
        if (Keyboard.FocusedElement is ComboBox or ComboBoxItem)
            return;
        var key = (Keyboard.Modifiers, e.Key);
        // Nothing else can happen in the middle of a drag.
        if (Lanes.IsMouseCaptured)
        {
            if (e.Key == Key.Escape)
                Lanes.CancelDrag();
            else
                Lanes.UpdateDrag();
            // Including Alt, which would open the window's menu when it is let go.
            e.Handled = true;
            return;
        }
        Action? action = key switch
        {
            (ModifierKeys.None, Key.Space) => () => Studio.IsPlaying = !Studio.IsPlaying,
            (ModifierKeys.None, Key.R) => () => OnRecord(this, e),
            (ModifierKeys.None, Key.Home) => () => Studio.Seek(0),
            (ModifierKeys.None, Key.S) => Studio.Split,
            (ModifierKeys.None, Key.Delete) => Studio.Delete,
            (ModifierKeys.None, Key.L) => () => Studio.IsLooping = !Studio.IsLooping,
            (ModifierKeys.None, Key.F2) => RenameClip,
            (ModifierKeys.None, Key.M) => () => Studio.IsMixerOpen = !Studio.IsMixerOpen,
            (ModifierKeys.None, Key.F) => Studio.View.Fit,
            (_, Key.OemPlus or Key.Add) => () => ZoomBy(ZoomStep),
            (_, Key.OemMinus or Key.Subtract) => () => ZoomBy(1 / ZoomStep),
            (ModifierKeys.Control, Key.D) => Studio.Duplicate,
            (ModifierKeys.Control, Key.C) => Studio.Copy,
            (ModifierKeys.Control, Key.X) => Studio.Cut,
            (ModifierKeys.Control, Key.V) => Studio.Paste,
            (ModifierKeys.Control, Key.Z) => Studio.Undo,
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => Studio.Redo,
            (ModifierKeys.Control, Key.S) => () => OnSave(this, e),
            (ModifierKeys.Control, Key.O) => () => OnOpen(this, e),
            (ModifierKeys.Control, Key.N) => () => StartNew(StudioViewModel.DefaultSampleRate),
            (ModifierKeys.Control, Key.I) => () => OnImport(this, e),
            (ModifierKeys.Control, Key.E) => () => OnExport(this, e),
            _ => null,
        };
        if (action == null)
            return;
        e.Handled = true;
        if (!e.IsRepeat || key.Key is Key.OemPlus or Key.OemMinus or Key.Add or Key.Subtract or Key.Z or Key.Y)
            action();
    }

    private void OnTimelineWheel(object sender, MouseWheelEventArgs e)
    {
        var x = e.GetPosition(Lanes).X;
        if (x < 0)
            return; // over a knob
        if (Keyboard.Modifiers == ModifierKeys.Control)
            Studio.View.Zoom(Math.Pow(ZoomStep, e.Delta / 120.0), x);
        else if (Keyboard.Modifiers == ModifierKeys.Shift)
            Studio.View.Scroll -= e.Delta;
        else
            return;
        e.Handled = true;
    }

    /// <summary>Keeps the playhead still if it is showing, or else the middle of the window.</summary>
    private void ZoomBy(double factor)
    {
        var x = Studio.View.ToX(Studio.Position);
        Studio.View.Zoom(factor, x >= 0 && x <= Studio.View.Width ? x : Studio.View.Width / 2);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop) && !Studio.IsBusy;
        Lanes.ShowDrop(hasFiles ? e.GetPosition(Lanes) : null);
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => Lanes.ShowDrop(null);

    private async void OnDrop(object sender, DragEventArgs e)
    {
        Lanes.ShowDrop(null);
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;
        var (frame, track) = Lanes.FindDrop(e.GetPosition(Lanes));
        await Studio.ImportAsync([.. files.Order()], frame, track);
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import audio at the playhead",
            Filter = "Audio files|*.wav;*.mp3;*.flac;*.aif;*.aiff;*.m4a;*.wma|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
            await Studio.ImportAsync([.. dialog.FileNames.Order()], Studio.Position, null);
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export the mix", Filter = "WAV files|*.wav", FileName = Studio.Name };
        if (dialog.ShowDialog(this) == true)
            await Studio.ExportAsync(dialog.FileName);
    }

    private void OnNew(object sender, RoutedEventArgs e) => StartNew(int.Parse((string)((MenuItem)sender).Tag));

    private async void StartNew(int sampleRate)
    {
        if (await AskToCloseAsync() is { } discard)
            await Studio.NewAsync(discard, sampleRate);
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open a project", Filter = ProjectFilter };
        if (dialog.ShowDialog(this) == true && await AskToCloseAsync() is { } discard)
            await Studio.OpenAsync(dialog.FileName, discard);
    }

    private async void OnSave(object sender, RoutedEventArgs e) => await SaveAsync();

    private async Task<bool> SaveAsync()
    {
        if (!Studio.IsUnsaved)
            return Studio.Save();
        var dialog = new SaveFileDialog
        {
            Title = "Save the project in a new folder with this name",
            Filter = ProjectFilter,
            FileName = "My song",
            // The project goes in a folder, so there is never a file to replace.
            OverwritePrompt = false,
        };
        return dialog.ShowDialog(this) == true && await Studio.SaveAsync(dialog.FileName);
    }

    /// <summary>Asks what to do with the project before it is closed.</summary>
    /// <returns>Whether to discard it, or null if it should stay open.</returns>
    private async Task<bool?> AskToCloseAsync()
    {
        // A recording counts as a change, so it has to be in the project first.
        Studio.StopRecording();
        Studio.FinishEditing();
        if (!Studio.HasUnsavedChanges)
            return false;
        var answer = MessageBox.Show(this, $"Save {Studio.Name} before closing it?"
            + (Studio.IsUnsaved ? "\n\nIf you don't, it will go to the Recycle Bin." : ""),
            "NAudio DAW", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => await SaveAsync() ? false : null,
            MessageBoxResult.No => true,
            _ => null,
        };
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (isClosing)
            return;
        // Closing the project takes a moment, so the window has to wait and then close again.
        e.Cancel = true;
        if (isAsking || !Studio.IsReady)
            return;
        isAsking = true;
        await System.Windows.Threading.Dispatcher.Yield();
        if (await AskToCloseAsync() is { } discard)
        {
            await Studio.CloseAsync(discard);
            Studio.Dispose();
            isClosing = true;
            Close();
        }
        isAsking = false;
    }

    private void OnCleanUp(object sender, RoutedEventArgs e)
    {
        const int Shown = 15;
        var files = Studio.FindUnusedFiles();
        if (files.Count == 0)
            return;
        var list = string.Join('\n', files.Take(Shown).Select(f => $"{f.Name}  ({f.Length / 1048576.0:0.0} MB)"));
        if (files.Count > Shown)
            list += $"\nand {files.Count - Shown} more";
        var answer = MessageBox.Show(this,
            $"No clip uses these files in the project's Audio folder, {files.Sum(f => f.Length) / 1048576.0:0.0} MB in all:\n\n{list}\n\n"
            + "Move them to the Recycle Bin? You won't be able to undo any earlier edits afterwards.",
            "Clean up unused recordings", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
            Studio.RemoveUnusedFiles(files);
    }

    private async void OnRecord(object sender, RoutedEventArgs e) => await Studio.ToggleRecordingAsync();

    private void OnControlPanel(object sender, RoutedEventArgs e) => Studio.ShowControlPanel();

    private void OnMenuButtonClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    private void OnDropDownClosed(object? sender, EventArgs e) => Lanes.Focus();

    private void OnUndo(object sender, RoutedEventArgs e) => Studio.Undo();

    private void OnRedo(object sender, RoutedEventArgs e) => Studio.Redo();

    private void OnGoToStart(object sender, RoutedEventArgs e) => Studio.Seek(0);

    private void OnFit(object sender, RoutedEventArgs e) => Studio.View.Fit();

    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomBy(ZoomStep);

    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomBy(1 / ZoomStep);

    private void OnAddTrack(object sender, RoutedEventArgs e) => Studio.AddTrack();

    private void OnSplit(object sender, RoutedEventArgs e) => Studio.Split();

    private void OnDuplicate(object sender, RoutedEventArgs e) => Studio.Duplicate();

    private void OnCopy(object sender, RoutedEventArgs e) => Studio.Copy();

    private void OnCut(object sender, RoutedEventArgs e) => Studio.Cut();

    private void OnPaste(object sender, RoutedEventArgs e) => Studio.Paste();

    private void OnRepeat(object sender, RoutedEventArgs e) => Studio.Repeat((RepeatStep)((MenuItem)sender).Tag);

    private void OnRename(object sender, RoutedEventArgs e) => RenameClip();

    /// <summary>Starts typing a new name for the selected clip.</summary>
    private void RenameClip()
    {
        if (!Studio.HasSelection)
            return;
        // The name takes the mixer's place.
        Studio.IsMixerOpen = false;
        UpdateLayout();
        ClipNameBox.Focus();
        ClipNameBox.SelectAll();
    }

    private void OnDelete(object sender, RoutedEventArgs e) => Studio.Delete();
}
