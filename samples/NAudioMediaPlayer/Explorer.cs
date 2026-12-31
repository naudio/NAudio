using System;
using System.Runtime.InteropServices;

namespace NAudioMediaPlayer;

/// <summary>Shows files in Windows Explorer.</summary>
internal static class Explorer
{
    /// <summary>Opens the folder that a file is in, with it selected. Returns false if it isn't there.</summary>
    public static bool Show(string path)
    {
        if (SHParseDisplayName(path, IntPtr.Zero, out var item, 0, out _) != 0)
            return false;
        try
        {
            return SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) == 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint attributes, out uint found);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr children, uint flags);
}
