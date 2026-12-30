using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NAudioDaw.Engine;

namespace NAudioDaw.Plugins;

/// <summary>Chooses one of the installed effects.</summary>
public sealed partial class PluginPicker : Window, IDisposable
{
    private readonly PluginCatalog catalog;
    private readonly CancellationTokenSource closing = new();

    internal PluginPicker(PluginCatalog catalog)
    {
        this.catalog = catalog;
        InitializeComponent();
    }

    /// <summary>What was chosen, once the dialog has returned true.</summary>
    public PluginInfo? Chosen { get; private set; }

    /// <summary>Whether a plug-in matches every word of a search.</summary>
    internal static bool IsMatch(PluginInfo plugin, string search) =>
        Array.TrueForAll(search.Split(' ', StringSplitOptions.RemoveEmptyEntries), word => $"{plugin.Vendor} {plugin.Name}".Contains(word, StringComparison.CurrentCultureIgnoreCase));

    public void Dispose() => closing.Dispose();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        await ShowAsync(false);
    }

    private async void OnScan(object sender, RoutedEventArgs e) => await ShowAsync(true);

    private async Task ShowAsync(bool scanAll)
    {
        ScanButton.IsEnabled = false;
        try
        {
            var plugins = await catalog.FindEffectsAsync(scanAll, new Progress<string>(text =>
            {
                if (!ScanButton.IsEnabled)
                    StatusText.Text = text;
            }), closing.Token);
            var view = new ListCollectionView(new List<PluginInfo>(plugins));
            view.GroupDescriptions!.Add(new PropertyGroupDescription(nameof(PluginInfo.Vendor)));
            view.Filter = p => IsMatch((PluginInfo)p, SearchBox.Text);
            List.ItemsSource = view;
            StatusText.Text = plugins.Count == 0 ? "No VST 3 effects are installed." : $"{plugins.Count} effects";
            ScanButton.IsEnabled = true;
        }
        catch (OperationCanceledException)
        {
            // The window has closed.
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            StatusText.Text = "Could not look for plug-ins: " + ex.Message;
            ScanButton.IsEnabled = true;
        }
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (List.ItemsSource is not ListCollectionView view)
            return;
        view.Refresh();
        List.SelectedIndex = view.IsEmpty || SearchBox.Text.Length == 0 ? -1 : 0;
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e) => AddButton.IsEnabled = List.SelectedItem != null;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: PluginInfo })
            Add();
    }

    private void OnAdd(object sender, RoutedEventArgs e) => Add();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Enter when List.SelectedItem != null && !AddButton.IsFocused && !ScanButton.IsFocused:
                Add();
                break;
            case Key.Down or Key.Up when SearchBox.IsFocused && List.Items.Count > 0:
                List.SelectedIndex = Math.Clamp(List.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, List.Items.Count - 1);
                List.ScrollIntoView(List.SelectedItem);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Add()
    {
        if (List.SelectedItem is not PluginInfo plugin)
            return;
        Chosen = plugin;
        DialogResult = true;
    }

    private void OnClosed(object? sender, EventArgs e) => closing.Cancel();
}
