using System;
using System.Collections.Generic;

namespace NAudioMediaPlayer.Engine;

/// <summary>Sorts names as people do, with "Track 2" before "Track 10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static NaturalComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (x == null || y == null)
            return string.CompareOrdinal(x, y);
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            var left = TakeRun(x, ref i);
            var right = TakeRun(y, ref j);
            int result;
            if (char.IsAsciiDigit(left[0]) && char.IsAsciiDigit(right[0]))
            {
                left = left.TrimStart('0');
                right = right.TrimStart('0');
                result = left.Length != right.Length ? left.Length - right.Length : left.SequenceCompareTo(right);
            }
            else
            {
                result = left.CompareTo(right, StringComparison.CurrentCultureIgnoreCase);
            }
            if (result != 0)
                return result;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }

    /// <summary>Takes a number, or everything up to the next one or the next folder.</summary>
    private static ReadOnlySpan<char> TakeRun(string text, ref int index)
    {
        var start = index++;
        if (text[start] == '\\')
            return text.AsSpan(start, 1);
        var isNumber = char.IsAsciiDigit(text[start]);
        while (index < text.Length && text[index] != '\\' && char.IsAsciiDigit(text[index]) == isNumber)
            index++;
        return text.AsSpan(start, index - start);
    }
}
