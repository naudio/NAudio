using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace NAudioMediaPlayer;

/// <summary>Lists what the keys do.</summary>
public partial class KeysWindow : Window
{
    public KeysWindow(IEnumerable<Shortcut> shortcuts)
    {
        InitializeComponent();
        DataContext = shortcuts.GroupBy(s => s.Group).ToArray();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F1)
        {
            Close();
            e.Handled = true;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => DragMove();
}
