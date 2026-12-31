using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;
using NAudioMediaPlayer.Engine;

namespace NAudioMediaPlayer;

/// <summary>
/// Tells Windows about the player, for one person, which an installer would normally do. It adds the player to "Open with"
/// and to the Start menu, whose shortcut gives Windows a name for the panel that shows what is playing.
/// </summary>
/// <param name="classes">The registry key for file types.</param>
/// <param name="startMenu">The folder to put the shortcut in.</param>
/// <param name="program">The path of the player.</param>
public sealed class WindowsRegistration(RegistryKey classes, string startMenu, string program)
{
    /// <summary>What Windows knows the player by.</summary>
    public const string AppId = "NAudio.MediaPlayer";

    private const string AppName = "NAudio Media Player";
    private const string FileType = "NAudio.MediaPlayer.File";

    private readonly string shortcut = Path.Combine(startMenu, AppName + ".lnk");

    private static IEnumerable<string> Extensions => AudioFiles.Extensions.Concat(PlaylistFile.Extensions);

    private string Command => $"\"{program}\" \"%1\"";

    /// <summary>Whether this copy of the player is the one that is registered.</summary>
    public bool IsRegistered => string.Equals(RegisteredCommand, Command, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a copy in another folder is.</summary>
    public bool IsAnotherRegistered => RegisteredCommand != null && !IsRegistered;

    private string? RegisteredCommand
    {
        get
        {
            using var key = classes.OpenSubKey($@"{FileType}\shell\open\command");
            return key?.GetValue(null) as string;
        }
    }

    public static WindowsRegistration ForThisUser() => new(
        Registry.CurrentUser.CreateSubKey(@"Software\Classes"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.ProcessPath ?? throw new InvalidOperationException("The player's path isn't known."));

    /// <summary>Has to be called before there are any windows. It only means something to Windows once the player is registered.</summary>
    public static void UseAppId() => Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppId));

    public void Register()
    {
        using (var type = classes.CreateSubKey(FileType))
        {
            type.SetValue(null, "Audio");
            SetDefault(type, "DefaultIcon", $"\"{program}\",0");
            using (var open = type.CreateSubKey(@"shell\open"))
                open.SetValue("FriendlyAppName", AppName);
            SetDefault(type, @"shell\open\command", Command);
        }
        foreach (var extension in Extensions)
        {
            // This only adds a choice. Which one is the default is up to whoever uses the computer.
            using var choices = classes.CreateSubKey($@"{extension}\OpenWithProgids");
            choices.SetValue(FileType, "");
        }
        Directory.CreateDirectory(startMenu);
        SaveShortcut();
        SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Takes out everything that <see cref="Register"/> added, and nothing else.</summary>
    public void Unregister()
    {
        classes.DeleteSubKeyTree(FileType, false);
        foreach (var extension in Extensions)
        {
            using var choices = classes.OpenSubKey($@"{extension}\OpenWithProgids", true);
            choices?.DeleteValue(FileType, false);
        }
        File.Delete(shortcut);
        SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    private static void SetDefault(RegistryKey parent, string name, string value)
    {
        using var key = parent.CreateSubKey(name);
        key.SetValue(null, value);
    }

    private void SaveShortcut()
    {
        var link = (IShellLink)(object)new ShellLink();
        link.SetPath(program);
        link.SetWorkingDirectory(Path.GetDirectoryName(program)!);
        var properties = (IPropertyStore)link;
        var name = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        // A string in a PROPVARIANT, which Windows copies.
        var id = new PropertyValue { Type = 31, Pointer = Marshal.StringToCoTaskMemUni(AppId) };
        try
        {
            properties.SetValue(ref name, ref id);
            properties.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(id.Pointer);
        }
        ((IPersistFile)link).Save(shortcut, true);
    }

    private const int AssociationsChanged = 0x08000000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink;

    /// <summary>Only the first methods matter here, but they all have to be in the right place.</summary>
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLink
    {
        void GetPath(IntPtr file, int length, IntPtr data, uint flags);

        void GetIDList(out IntPtr list);

        void SetIDList(IntPtr list);

        void GetDescription(IntPtr name, int length);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory(IntPtr folder, int length);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);

        void GetArguments(IntPtr arguments, int length);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        void GetHotkey(out short key);

        void SetHotkey(short key);

        void GetShowCmd(out int command);

        void SetShowCmd(int command);

        void GetIconLocation(IntPtr path, int length, out int index);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);

        void Resolve(IntPtr window, uint flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PropertyKey key);

        void GetValue(ref PropertyKey key, out PropertyValue value);

        void SetValue(ref PropertyKey key, ref PropertyValue value);

        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly record struct PropertyKey(Guid Group, uint Id);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public IntPtr Pointer;
        public IntPtr Extra;
    }
}
