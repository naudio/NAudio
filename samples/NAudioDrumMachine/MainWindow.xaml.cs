using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NAudioDrumMachine.Engine;
using NAudioDrumMachine.ViewModels;

namespace NAudioDrumMachine;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Use(new MachineViewModel(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAudioDrumMachine")));
    }

    private MachineViewModel Machine => (MachineViewModel)DataContext;

    protected override void OnClosed(EventArgs e)
    {
        Machine.Dispose();
        base.OnClosed(e);
    }

    private void Use(MachineViewModel machine)
    {
        DataContext = machine;
        machine.PatternReplaced += Steps.InvalidateVisual;
    }

    /// <summary>
    /// The keys play wherever the focus is. That means Space can't press the button that has
    /// the focus, but Enter still does.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ~ModifierKeys.Shift) != 0)
            return;
        if (e.Key == Key.Space)
        {
            if (!e.IsRepeat)
                Machine.IsPlaying = !Machine.IsPlaying;
            e.Handled = true;
        }
        else if (Machine.FindPadForKey(KeyName(e.Key)) is { } pad)
        {
            if (!e.IsRepeat)
                pad.Hit(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? DrumPattern.Accent : DrumPattern.NormalHit);
            e.Handled = true;
        }
    }

    private static string KeyName(Key key) => key is >= Key.D0 and <= Key.D9 ? (key - Key.D0).ToString() : key.ToString();

    private void OnPadClick(object sender, RoutedEventArgs e) => Machine.SelectedPad = PadOf(sender);

    private void OnPadDragOver(object sender, DragEventArgs e)
    {
        var hasFiles = e.Data.GetDataPresent(DataFormats.FileDrop);
        PadOf(sender).IsDropTarget = hasFiles;
        e.Effects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnPadDragLeave(object sender, DragEventArgs e) => PadOf(sender).IsDropTarget = false;

    private async void OnPadDrop(object sender, DragEventArgs e)
    {
        var pad = PadOf(sender);
        pad.IsDropTarget = false;
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            await Machine.LoadAsync(pad, [.. files.Order()]);
    }

    private async void OnLoad(object sender, RoutedEventArgs e)
    {
        var pad = Machine.SelectedPad;
        var dialog = new OpenFileDialog
        {
            Title = $"Choose a sound for pad {pad.Number}",
            Filter = "Audio files|*.wav;*.aif;*.aiff;*.mp3;*.flac;*.m4a;*.wma|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
            await Machine.LoadAsync(pad, dialog.FileNames);
    }

    private async void OnMidiListOpened(object sender, EventArgs e) => await Machine.Midi.RefreshAsync();

    private static PadViewModel PadOf(object sender) => (PadViewModel)((FrameworkElement)sender).DataContext;
}
