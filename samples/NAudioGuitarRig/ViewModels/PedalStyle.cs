using System.Collections.Generic;
using System.Windows.Media;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>A pedal's paint job: enclosure colours, lettering colour and artwork.</summary>
public sealed record PedalStyle(Color Light, Color Dark, Color Ink, string Tagline, string Artwork)
{
    private static readonly Dictionary<string, PedalStyle> Styles = new()
    {
        // Two plates squeezing a wave.
        ["Silver Press"] = Paint(0xD5D9DE, 0x7C838C, 0x23272C, "COMPRESSOR",
            "M10,6 L80,6 M10,42 L80,42 M12,24 Q18,12 24,24 T36,24 T48,24 T60,24 T72,24 T80,24"),
        // Mountains with a rising sun.
        ["Jade Drive"] = Paint(0x5FC48A, 0x146B45, 0xFBF6DF, "OVERDRIVE",
            "M0,40 L18,16 L28,28 L44,4 L62,30 L72,20 L90,40 M8,40 L20,26 L28,34 M34,40 L45,18 L58,38 M66,12 A8,8 0 1 1 82,12 A8,8 0 1 1 66,12"),
        // A horse's head and mane.
        ["Golden Steed"] = Paint(0xE9C766, 0x9A6B14, 0x3A2204, "TRANSPARENT DRIVE",
            "M22,42 L26,26 L18,30 L12,24 L28,8 L32,2 L36,8 Q56,12 62,42 M30,14 L31,15 M40,10 L48,8 M47,15 L56,14 M52,22 L62,22 M56,31 L66,32"),
        // Hills under a wide sky.
        ["Sky Blues"] = Paint(0x86C8F2, 0x2C6FB0, 0xFFFFFF, "BLUES OVERDRIVE",
            "M2,40 Q24,22 46,36 T90,30 M12,14 L30,14 M20,8 L42,8 M52,18 L78,18 M60,12 L84,12"),
        // Ears, eyes and whiskers.
        ["Black Rodent"] = Paint(0x4A4A4E, 0x121214, 0xF2F2F2, "DISTORTION",
            "M28,16 A9,9 0 1 1 42,8 M48,8 A9,9 0 1 1 62,16 M28,16 L45,42 L62,16 Q45,2 28,16 M38,20 L39,21 M51,20 L52,21 M40,34 L20,30 M41,37 L20,40 M50,34 L70,30 M49,37 L70,40"),
        // The sliders take the place of the artwork.
        ["White Lines"] = Paint(0xFBFBF8, 0xC9CCD0, 0x24282E, "GRAPHIC EQUALIZER", ""),
        // Two reels and the tape between them.
        ["Rust Tape"] = Paint(0xD98A54, 0x7A3514, 0xFFF1DF, "TAPE ECHO",
            "M8,18 A12,12 0 1 1 32,18 A12,12 0 1 1 8,18 M17,18 A3,3 0 1 1 23,18 A3,3 0 1 1 17,18 M58,18 A12,12 0 1 1 82,18 A12,12 0 1 1 58,18 M67,18 A3,3 0 1 1 73,18 A3,3 0 1 1 67,18 M10,25 L34,40 L56,40 L80,25"),
        // Buckets passing water along.
        ["Cocoa Bucket"] = Paint(0xA98467, 0x4B3222, 0xFFF4E6, "ANALOG DELAY",
            "M4,16 L24,16 L20,38 L8,38 Z M4,16 Q14,2 24,16 M35,16 L55,16 L51,38 L39,38 Z M35,16 Q45,2 55,16 M39,27 L51,27 M66,16 L86,16 L82,38 L70,38 Z M66,16 Q76,2 86,16 M69,32 L83,32"),
        // The corner of a room.
        ["Moss Room"] = Paint(0x9DB36B, 0x46581F, 0xFBFFEC, "ROOM REVERB",
            "M6,4 L30,14 L30,34 L6,44 M84,4 L60,14 L60,34 L84,44 M30,14 L60,14 M30,34 L60,34 M40,34 L40,21 L50,21 L50,34"),
        // A coiled spring.
        ["Mint Spring"] = Paint(0xB5EBD3, 0x4FA586, 0x103A2C, "SPRING REVERB",
            "M2,24 L12,24 C12,4 26,4 26,24 C26,42 18,42 18,24 C18,4 36,4 36,24 C36,42 28,42 28,24 C28,4 46,4 46,24 C46,42 38,42 38,24 C38,4 56,4 56,24 C56,42 48,42 48,24 C48,4 66,4 66,24 C66,42 58,42 58,24 C58,4 76,4 76,24 L88,24"),
        // A steel sheet hung in a frame.
        ["Pearl Plate"] = Paint(0xEDE6F2, 0xA79DB8, 0x352C45, "PLATE REVERB",
            "M4,4 L86,4 L86,44 L4,44 Z M16,12 L74,12 L74,36 L16,36 Z M4,4 L16,12 M86,4 L74,12 M86,44 L74,36 M4,44 L16,36 M30,30 L42,18 M44,30 L56,18"),
        // A moon through its phases.
        ["Amber Phase"] = Paint(0xF7A93B, 0xC25A0C, 0x2B1605, "PHASER",
            "M4,24 A9,9 0 1 1 22,24 A9,9 0 1 1 4,24 M36,24 A9,9 0 1 1 54,24 A9,9 0 1 1 36,24 M45,15 Q38,24 45,33 M68,24 A9,9 0 1 1 86,24 A9,9 0 1 1 68,24 M77,15 Q90,24 77,33"),
        // Waves a little out of step.
        ["Aqua Chorus"] = Paint(0x6FD6D8, 0x16737F, 0xF3FFFF, "CHORUS",
            "M2,14 Q13,2 24,14 T46,14 T68,14 T90,14 M2,26 Q13,14 24,26 T46,26 T68,26 T90,26 M2,38 Q13,26 24,38 T46,38 T68,38 T90,38"),
        // A string shaking about its rest position.
        ["Coral Vibrato"] = Paint(0xFF9C86, 0xB8432F, 0xFFF6EE, "VIBRATO",
            "M2,24 L90,24 M2,24 Q46,-4 90,24 M2,24 Q46,52 90,24 M2,24 Q46,10 90,24 M2,24 Q46,38 90,24"),
        // Bars swelling and shrinking.
        ["Crimson Trem"] = Paint(0xD8505A, 0x74121F, 0xFFF0E2, "TREMOLO",
            "M4,20 L4,28 M14,14 L14,34 M24,6 L24,42 M34,14 L34,34 M44,20 L44,28 M54,14 L54,34 M64,6 L64,42 M74,14 L74,34 M84,20 L84,28"),
        // A note and its fading repeats.
        ["Blue Echo"] = Paint(0x5B9BE0, 0x1B3F8C, 0xF2F6FF, "DIGITAL DELAY",
            "M6,4 L6,40 M22,10 L22,38 M37,15 L37,36 M51,19 L51,34 M64,23 L64,32 M76,26 L76,31 M87,28 L87,30"),
        // Arches receding down a hall.
        ["Violet Hall"] = Paint(0xA586D6, 0x4A2C7E, 0xFBF3FF, "HALL REVERB",
            "M4,40 L4,24 A41,24 0 0 1 86,24 L86,40 M18,40 L18,27 A27,17 0 0 1 72,27 L72,40 M31,40 L31,30 A14,11 0 0 1 59,30 L59,40"),
    };

    private static readonly PedalStyle Plain = Paint(0x9A9A9A, 0x4A4A4A, 0xFFFFFF, "", "M10,24 L80,24");

    public static PedalStyle For(string pedalName) => Styles.GetValueOrDefault(pedalName, Plain);

    private static PedalStyle Paint(int light, int dark, int ink, string tagline, string artwork) =>
        new(Rgb(light), Rgb(dark), Rgb(ink), tagline, artwork);

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}

/// <summary>An entry in the menu of pedals to add.</summary>
public sealed record PedalChoice(string Name, string Tagline, Brush Swatch, Command Add);
