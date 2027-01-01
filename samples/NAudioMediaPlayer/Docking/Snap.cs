using System;
using System.Collections.Generic;
using System.Linq;

namespace NAudioMediaPlayer.Docking;

/// <summary>Works out how windows stick to each other and to the edges of the screen.</summary>
public static class Snap
{
    /// <summary>How close two edges have to be.</summary>
    public const double Distance = 12;

    /// <summary>Edges this close are touching, allowing for rounding.</summary>
    private const double Touching = 1;

    /// <summary>How much further to move some windows, which are moving together, to line them up with whatever is near.</summary>
    /// <param name="moving">Where the windows would be without this.</param>
    /// <param name="still">The other windows.</param>
    /// <param name="screens">The part of each screen that windows can use.</param>
    public static (double X, double Y) FindOffset(IReadOnlyList<Area> moving, IReadOnlyList<Area> still, IReadOnlyList<Area> screens)
    {
        double? x = null, y = null;
        foreach (var area in moving)
        {
            foreach (var other in still)
            {
                if (IsNear(area.Top, area.Bottom, other.Top, other.Bottom))
                {
                    Consider(ref x, other.Right - area.Left);
                    Consider(ref x, other.Left - area.Right);
                    Consider(ref x, other.Left - area.Left);
                    Consider(ref x, other.Right - area.Right);
                }
                if (IsNear(area.Left, area.Right, other.Left, other.Right))
                {
                    Consider(ref y, other.Bottom - area.Top);
                    Consider(ref y, other.Top - area.Bottom);
                    Consider(ref y, other.Top - area.Top);
                    Consider(ref y, other.Bottom - area.Bottom);
                }
            }
            foreach (var screen in screens.Where(s => Overlaps(area, s)))
            {
                Consider(ref x, screen.Left - area.Left);
                Consider(ref x, screen.Right - area.Right);
                Consider(ref y, screen.Top - area.Top);
                Consider(ref y, screen.Bottom - area.Bottom);
            }
        }
        return (x ?? 0, y ?? 0);
    }

    /// <summary>Lines up the right and bottom edges of a window that is being resized.</summary>
    public static Area Resize(Area area, IReadOnlyList<Area> still, IReadOnlyList<Area> screens)
    {
        double? x = null, y = null;
        foreach (var other in still)
        {
            if (IsNear(area.Top, area.Bottom, other.Top, other.Bottom))
            {
                Consider(ref x, other.Left - area.Right);
                Consider(ref x, other.Right - area.Right);
            }
            if (IsNear(area.Left, area.Right, other.Left, other.Right))
            {
                Consider(ref y, other.Top - area.Bottom);
                Consider(ref y, other.Bottom - area.Bottom);
            }
        }
        foreach (var screen in screens.Where(s => Overlaps(area, s)))
        {
            Consider(ref x, screen.Right - area.Right);
            Consider(ref y, screen.Bottom - area.Bottom);
        }
        return area with { Width = area.Width + (x ?? 0), Height = area.Height + (y ?? 0) };
    }

    /// <summary>Finds the windows that are docked to one, directly or through others. The first is included.</summary>
    /// <returns>Their numbers.</returns>
    public static List<int> FindDocked(IReadOnlyList<Area> areas, int first)
    {
        var docked = new List<int> { first };
        for (var i = 0; i < docked.Count; i++)
        {
            var area = areas[docked[i]];
            docked.AddRange(Enumerable.Range(0, areas.Count).Where(n => !docked.Contains(n) && AreDocked(area, areas[n])).ToArray());
        }
        return docked;
    }

    /// <summary>Finds where to put a window that hasn't been open before: under the others if it fits, or else beside the main one.</summary>
    /// <param name="main">The main window.</param>
    /// <param name="others">Any others that are open.</param>
    /// <param name="width">The width of the new window.</param>
    /// <param name="height">The height of the new window.</param>
    /// <param name="screens">The part of each screen that windows can use.</param>
    public static Area FindSpace(Area main, IReadOnlyList<Area> others, double width, double height, IReadOnlyList<Area> screens)
    {
        var all = others.Prepend(main).ToArray();
        var below = all.Select(a => new Area(a.Left, a.Bottom, width, height));
        Area[] beside = [new(main.Right, main.Top, width, height), new(main.Left - width, main.Top, width, height)];
        return below.Concat(beside).Where(a => screens.Any(s => Contains(s, a)) && !all.Any(o => Covers(a, o)))
            .DefaultIfEmpty(new Area(main.Left, main.Bottom, width, height)).First();
    }

    private static bool Contains(Area screen, Area area) => area.Left >= screen.Left - Touching && area.Right <= screen.Right + Touching
        && area.Top >= screen.Top - Touching && area.Bottom <= screen.Bottom + Touching;

    private static bool Covers(Area a, Area b) => Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > Touching
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > Touching;

    /// <summary>Whether enough of the top of a window is on a screen to be able to drag it.</summary>
    public static bool IsReachable(Area area, IEnumerable<Area> screens) => screens.Any(s =>
        area.Top >= s.Top - Touching && area.Top <= s.Bottom - 20 && Math.Min(area.Right, s.Right) - Math.Max(area.Left, s.Left) >= 60);

    /// <summary>Whether two windows share part of an edge. Meeting only at a corner doesn't count.</summary>
    private static bool AreDocked(Area a, Area b)
    {
        var across = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        var down = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return (Math.Abs(across) <= Touching && down > Touching) || (Math.Abs(down) <= Touching && across > Touching);
    }

    private static bool Overlaps(Area a, Area b) => IsNear(a.Top, a.Bottom, b.Top, b.Bottom) && IsNear(a.Left, a.Right, b.Left, b.Right);

    private static bool IsNear(double start, double end, double otherStart, double otherEnd) =>
        start <= otherEnd + Distance && otherStart <= end + Distance;

    private static void Consider(ref double? best, double offset)
    {
        if (Math.Abs(offset) <= Distance && (best == null || Math.Abs(offset) < Math.Abs(best.Value)))
            best = offset;
    }
}
