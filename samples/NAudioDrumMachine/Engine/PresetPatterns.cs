using System.Collections.Generic;

namespace NAudioDrumMachine.Engine;

/// <summary>A ready-made pattern for the built-in kit, with the tempo and swing that suit it.</summary>
public sealed record PresetPattern(string Name, double Tempo, double Swing, IReadOnlyList<(int Pad, string Hits)> Rows)
{
    /// <summary>How many steps it has. Every row is as long.</summary>
    public int Length => Rows[0].Hits.Length;

    public void LoadInto(DrumPattern pattern)
    {
        pattern.Clear();
        pattern.Length = Length;
        foreach (var (pad, hits) in Rows)
            pattern.SetRow(pad, hits);
    }
}

/// <summary>The patterns that come with the app.</summary>
public static class PresetPatterns
{
    private const int Kick = 0;
    private const int Rim = 1;
    private const int Snare = 2;
    private const int Clap = 3;
    private const int TightSnare = 4;
    private const int LowTom = 5;
    private const int ClosedHat = 6;
    private const int MidTom = 7;
    private const int PedalHat = 8;
    private const int HighTom = 9;
    private const int OpenHat = 10;
    private const int Cowbell = 11;
    private const int Conga = 12;
    private const int Crash = 13;
    private const int Shaker = 14;
    private const int Ride = 15;

    /// <summary>A groove and three patterns to switch to from it. The app starts with these.</summary>
    public static IReadOnlyList<PresetPattern> Demo { get; } =
    [
        new("Demo groove", 104, 0.16,
        [
            (Kick, "X..x..x...x....."), (Snare, "....X.......X..x"), (Clap, "............x..."), (ClosedHat, "X.x.X.x.X.x.X..."),
            (OpenHat, "..............x."), (Conga, "...x......x....."), (Shaker, "x.xxx.xxx.xxx.xx"),
        ]),
        new("Demo lift", 104, 0.16,
        [
            (Kick, "X..x..x...x..x.."), (Rim, "..x..x....x..x.."), (Snare, "....X..o.o..X..x"), (Clap, "....x.......x..."), (OpenHat, "..x...x...x...x."),
            (Cowbell, "x...x...x...x..."), (Conga, "...x..xx..x...xx"), (Shaker, "xoxoxoxoxoxoxoxo"),
        ]),
        new("Demo breakdown", 104, 0.16,
        [
            (Kick, "X.........x....."), (Rim, "...x..x...x..x.."), (PedalHat, "....x.......x..."), (Conga, "...x..x...x..xx."), (Shaker, "xoxoxoxoxoxoxoxo"),
        ]),
        new("Demo fill", 104, 0.16,
        [
            (Kick, "X..x..x.X...X..."), (Snare, "....X...xxX....."), (HighTom, "..........xx...."), (MidTom, "............xx.."), (LowTom, "..............XX"),
            (ClosedHat, "X.x.X.x........."), (Crash, "X..............."),
        ]),
    ];

    public static IReadOnlyList<PresetPattern> All { get; } =
    [
        .. Demo,
        new("House", 124, 0,
        [
            (Kick, "X...X...X...X..."), (Clap, "....X.......X..."), (ClosedHat, "x.o.x.o.x.o.x.o."), (OpenHat, "..x...x...x...x."), (Shaker, "oxoooxoooxoooxoo"),
        ]),
        new("Techno", 132, 0,
        [
            (Kick, "X...X...X...X..."), (Rim, "...x..x....x..x."), (Clap, "............x..."), (ClosedHat, "ooxoooxoooxoooxo"), (LowTom, ".......x......x."), (Ride, "..x...x...x...x."),
        ]),
        new("Disco", 118, 0,
        [
            (Kick, "X...X...X...X..."), (Snare, "....X.......X..."), (ClosedHat, "xx.xxx.xxx.xxx.x"), (OpenHat, "..x...x...x...x."), (Cowbell, "x..x..x.x..x..x."),
        ]),
        new("Boom bap", 90, 0.28,
        [
            (Kick, "X......x..X....."), (Snare, "....X.......X..o"), (ClosedHat, "x.x.x.x.x.x.x.x."), (PedalHat, "..............x."),
        ]),
        new("Trap", 140, 0,
        [
            (Kick, "X.....x...X....."), (Clap, "........X......."), (ClosedHat, "x.x.xxx.x.x.xoxo"), (OpenHat, "..............x."), (Rim, "...x.......x...."),
        ]),
        new("Rock", 116, 0,
        [
            (Kick, "X......xX.x....."), (Snare, "....X.......X..."), (ClosedHat, "X.x.X.x.X.x.X.x."),
        ]),
        new("Funk", 100, 0.1,
        [
            (Kick, "X.x...x...x..x.."), (TightSnare, "....X..o.o.oX..o"), (ClosedHat, "x.x.x.x...x.x.x."), (OpenHat, "........x......."),
        ]),
        new("Drum and bass", 174, 0,
        [
            (Kick, "X.........X....."), (TightSnare, "....X..o.o..X..."), (ClosedHat, "x.x.x.x.x.x.x.x."), (Ride, "x...x...x...x..."),
        ]),
        new("Reggaeton", 94, 0,
        [
            (Kick, "X...X...X...X..."), (Snare, "...x..x....x..x."), (ClosedHat, "x.x.x.x.x.x.x.x."), (Rim, "...x..x....x..x."),
        ]),
        new("Bossa nova", 130, 0,
        [
            (Kick, "X..xX..xX..xX..x"), (Rim, "x..x..x...x..x.."), (PedalHat, "....x.......x..."), (Shaker, "xoxoxoxoxoxoxoxo"),
        ]),
        new("6/8 ballad", 84, 0,
        [
            (Kick, "X.........x."), (Snare, "......X....."), (ClosedHat, "X.x.x.X.x.x."),
        ]),
        new("6/8 bembé", 100, 0,
        [
            (Kick, "X.....X....."), (Cowbell, "X.x.xx.x.x.x"), (Conga, "..xx....xx.."), (Shaker, "xooxooxooxoo"),
        ]),
    ];
}
