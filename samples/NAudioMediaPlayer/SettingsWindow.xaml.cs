using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NAudioMediaPlayer.ViewModels;
using NAudioSamples.Shared;

namespace NAudioMediaPlayer;

/// <summary>Everything that can be changed. It takes effect straight away.</summary>
public partial class SettingsWindow : Window
{
    private readonly WindowsRegistration registration;

    /// <param name="player">What to change.</param>
    /// <param name="registration">Tells Windows about the player.</param>
    public SettingsWindow(PlayerViewModel player, WindowsRegistration registration)
    {
        this.registration = registration;
        InitializeComponent();
        DataContext = player;
        Output.ShowCurrent();
        ShowRegistration("");
    }

    private OutputViewModel Output => ((PlayerViewModel)DataContext).Output;

    private void OnKinds(object sender, RoutedEventArgs e) =>
        ShowMenu(KindButton, OutputViewModel.Kinds.Select(k => (OutputDevices.GetName(k), (Func<Task>)(() => Output.ChooseKindAsync(k)))));

    private void OnDevices(object sender, RoutedEventArgs e) =>
        ShowMenu(DeviceButton, Output.GetDevices().Select(d => (d.Name, (Func<Task>)(() => Output.ChooseDeviceAsync(d)))));

    private void OnDelays(object sender, RoutedEventArgs e) =>
        ShowMenu(DelayButton, OutputViewModel.Delays.Select(d => ($"{d} ms", (Func<Task>)(() => Output.ChooseDelayAsync(d)))));

    private async void OnDriverSettings(object sender, RoutedEventArgs e) => await Output.ShowDriverSettingsAsync();

    private static void ShowMenu(Button button, IEnumerable<(string Name, Func<Task> Choose)> choices)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, MinWidth = button.ActualWidth };
        foreach (var (name, choose) in choices)
        {
            // In a text block, underscores aren't taken for shortcuts.
            var item = new MenuItem { Header = new TextBlock { Text = name } };
            item.Click += async (_, _) => await choose();
            menu.Items.Add(item);
        }
        button.ContextMenu = menu;
        menu.IsOpen = menu.Items.Count > 0;
    }

    private void OnRegister(object sender, RoutedEventArgs e) => ChangeRegistration(registration.Register, "Restart the player for its name to appear in the media panel.");

    private void OnUnregister(object sender, RoutedEventArgs e) => ChangeRegistration(registration.Unregister, "");

    private void ChangeRegistration(Action change, string note)
    {
        try
        {
            change();
            ShowRegistration(note);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or COMException)
        {
            ShowRegistration(ex.Message);
        }
    }

    private void ShowRegistration(string note)
    {
        RegisterButton.Content = registration.IsAnotherRegistered ? "Register this copy instead" : "Register with Windows";
        RegisterButton.Visibility = registration.IsRegistered ? Visibility.Collapsed : Visibility.Visible;
        UnregisterButton.Visibility = registration.IsRegistered || registration.IsAnotherRegistered ? Visibility.Visible : Visibility.Collapsed;
        var state = registration.IsRegistered
            ? "The player is in the Start menu, and in \"Open with\" for audio files and playlists."
            : registration.IsAnotherRegistered
                ? "Windows opens files with a copy of the player that is in another folder."
                : "This adds the player to the Start menu, and to \"Open with\" for audio files and playlists. It doesn't change what opens them now, and only affects your account.";
        WindowsNote.Text = $"{state} {note}".Trim();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        Close();
        e.Handled = true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => DragMove();
}
