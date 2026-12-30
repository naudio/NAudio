using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudioGuitarRig.Tone3000;

namespace NAudioGuitarRig.ViewModels;

/// <summary>Shows where a tone from TONE3000 came from: its picture, title, kind and creator.</summary>
public sealed class ToneBadge
{
    public ToneBadge(TonePack pack, ToneLibrary library, int pictureWidth = 96)
    {
        Pack = pack;
        Picture = LoadPicture(library.ImagePathOf(pack.Tone), pictureWidth);
        Avatar = LoadPicture(library.AvatarPathOf(pack.Tone), 48);
    }

    public TonePack Pack { get; }

    public string Title => Pack.Tone.Title ?? "Untitled";

    public string Creator => "@" + (Pack.Tone.User?.Username ?? "unknown");

    public string Details => $"{Pack.Tone.GearLabel} · {Pack.Tone.FormatLabel} · {Creator}";

    public ImageSource? Picture { get; }

    public ImageSource? Avatar { get; }

    private static BitmapImage? LoadPicture(string path, int width)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // so that the file can be closed
            image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // damaged, or a format that Windows has no decoder for; it is only decoration
        }
    }
}
