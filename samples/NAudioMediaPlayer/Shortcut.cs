using System;
using System.Windows.Input;

namespace NAudioMediaPlayer;

/// <summary>Something that a key does. The same list runs the keys and tells people about them.</summary>
/// <param name="Group">The heading to list it under.</param>
/// <param name="Name">What to call the key.</param>
/// <param name="Description">What it does.</param>
/// <param name="Key">The key.</param>
/// <param name="Modifiers">What has to be held down with it.</param>
/// <param name="Run">Does it.</param>
/// <param name="CanRepeat">Whether holding the key down does it again and again.</param>
public sealed record Shortcut(string Group, string Name, string Description, Key Key, ModifierKeys Modifiers, Action Run, bool CanRepeat = false);
