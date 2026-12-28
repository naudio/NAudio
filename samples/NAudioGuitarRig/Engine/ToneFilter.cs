using System;

namespace NAudioGuitarRig.Engine;

/// <summary>
/// One band of an equaliser that can be moved smoothly while playing without allocating.
/// These are Andrew Simper's state variable filters. The caller keeps the state, so a band
/// can be replaced without a click.
/// </summary>
internal readonly record struct ToneFilter(float A1, float A2, float A3, float Input, float Band, float Low)
{
    private const float ShelfQ = 0.707f;

    /// <summary>Raises or lowers the area around a frequency.</summary>
    public static ToneFilter Peak(float frequency, float q, float decibels, int sampleRate)
    {
        var amplitude = Amplitude(decibels);
        var k = 1f / (q * amplitude);
        return Create(Warp(frequency, sampleRate), k, 1f, k * (amplitude * amplitude - 1f), 0f);
    }

    /// <summary>Raises or lowers everything below a frequency, which gets half of the change.</summary>
    public static ToneFilter LowShelf(float frequency, float decibels, int sampleRate)
    {
        var amplitude = Amplitude(decibels);
        const float k = 1f / ShelfQ;
        return Create(Warp(frequency, sampleRate) / MathF.Sqrt(amplitude), k, 1f, k * (amplitude - 1f), amplitude * amplitude - 1f);
    }

    /// <summary>Raises or lowers everything above a frequency, which gets half of the change.</summary>
    public static ToneFilter HighShelf(float frequency, float decibels, int sampleRate)
    {
        var amplitude = Amplitude(decibels);
        const float k = 1f / ShelfQ;
        return Create(Warp(frequency, sampleRate) * MathF.Sqrt(amplitude), k, amplitude * amplitude, k * (1f - amplitude) * amplitude, 1f - amplitude * amplitude);
    }

    /// <summary>Filters one channel of an interleaved buffer.</summary>
    public void Process(Span<float> buffer, int channel, int channels, ref (float First, float Second) state)
    {
        var (first, second) = state;
        for (var i = channel; i < buffer.Length; i += channels)
        {
            var x = buffer[i];
            var v3 = x - second;
            var v1 = A1 * first + A2 * v3;
            var v2 = second + A2 * first + A3 * v3;
            first = 2f * v1 - first;
            second = 2f * v2 - second;
            buffer[i] = Input * x + Band * v1 + Low * v2;
        }
        state = (first, second);
    }

    private static float Amplitude(float decibels) => MathF.Pow(10f, decibels / 40f);

    private static float Warp(float frequency, int sampleRate) => MathF.Tan(MathF.PI * MathF.Min(frequency, sampleRate * 0.45f) / sampleRate);

    private static ToneFilter Create(float g, float k, float input, float band, float low)
    {
        var a1 = 1f / (1f + g * (g + k));
        return new ToneFilter(a1, g * a1, g * g * a1, input, band, low);
    }
}
