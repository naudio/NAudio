using System;

namespace NAudio.Dsp;

/// <summary>
/// Integer-factor (1×, 2×, 4× or 8×) oversampler for a single channel. Low-pass
/// filters on the way up and again on the way down, so a non-linear stage
/// (saturation, clipping) can run at a higher rate where most of the alias products
/// it generates fall above the original Nyquist and are filtered out. A factor of 1
/// is a transparent pass-through.
/// </summary>
/// <remarks>
/// Each doubling of the rate is a polyphase half-band filter made of all-pass
/// sections. The response is flat to about 0.45 of the base sample rate (20 kHz at
/// 44.1 kHz) and at least 100 dB down from 0.55 of it. The filters are recursive, so
/// they delay the signal by only a few samples, but the delay rises near the top of
/// the band.
/// </remarks>
public sealed class Oversampler
{
    // Elliptic half-band designs (Valenzuela and Constantinides, "Digital signal
    // processing schemes for efficient interpolation and decimation", 1983). The first
    // doubling needs a steep filter. Later ones have progressively more room between the
    // audio and its images, so they need fewer sections.
    private static readonly float[][] StageCoefficients =
    [
        [0.0375886135f, 0.1401281928f, 0.2826922489f, 0.4379787166f, 0.5862345005f, 0.7185968076f, 0.8356366745f, 0.9446985055f],
        [0.0424547099f, 0.1707398505f, 0.3933198932f, 0.7457135887f],
        [0.0559073537f, 0.2435296328f, 0.6471531143f],
    ];

    private readonly int factor;
    private readonly HalfBandFilter[] upFilters;
    private readonly HalfBandFilter[] downFilters;

    /// <summary>
    /// Creates an oversampler.
    /// </summary>
    /// <param name="factor">Oversampling factor: 1, 2, 4 or 8.</param>
    /// <param name="sampleRate">The (base) sample rate in Hz.</param>
    public Oversampler(int factor, int sampleRate)
    {
        if (factor != 1 && factor != 2 && factor != 4 && factor != 8)
            throw new ArgumentOutOfRangeException(nameof(factor), "Factor must be 1, 2, 4 or 8");
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive");
        this.factor = factor;

        var stages = factor switch { 8 => 3, 4 => 2, 2 => 1, _ => 0 };
        upFilters = new HalfBandFilter[stages];
        downFilters = new HalfBandFilter[stages];
        for (var i = 0; i < stages; i++)
        {
            upFilters[i] = new HalfBandFilter(StageCoefficients[i]);
            downFilters[i] = new HalfBandFilter(StageCoefficients[i]);
        }
    }

    /// <summary>
    /// The oversampling factor.
    /// </summary>
    public int Factor => factor;

    /// <summary>
    /// Upsamples one input sample into <paramref name="destination"/>, which must be
    /// at least <see cref="Factor"/> long.
    /// </summary>
    public void Upsample(float input, Span<float> destination)
    {
        if (destination.Length < factor)
            throw new ArgumentException("Destination must be at least Factor samples long.", nameof(destination));

        destination[0] = input;
        var count = 1;
        foreach (var filter in upFilters)
        {
            // Each sample becomes a pair, so work backwards to do it in place.
            for (var i = count - 1; i >= 0; i--)
                destination[2 * i] = destination[i];
            for (var i = 0; i < count; i++)
                filter.Upsample(destination[2 * i], out destination[2 * i], out destination[2 * i + 1]);
            count *= 2;
        }
    }

    /// <summary>
    /// Low-pass filters the high-rate samples and returns the single decimated
    /// output sample. <paramref name="source"/> must be at least <see cref="Factor"/>
    /// long.
    /// </summary>
    public float Downsample(ReadOnlySpan<float> source)
    {
        if (source.Length < factor)
            throw new ArgumentException("Source must be at least Factor samples long.", nameof(source));

        Span<float> work = stackalloc float[8];
        source[..factor].CopyTo(work);
        var count = factor;
        for (var stage = downFilters.Length - 1; stage >= 0; stage--)
        {
            count /= 2;
            for (var i = 0; i < count; i++)
                work[i] = downFilters[stage].Downsample(work[2 * i], work[2 * i + 1]);
        }
        return work[0];
    }

    /// <summary>
    /// Clears the anti-alias filter state.
    /// </summary>
    public void Reset()
    {
        foreach (var filter in upFilters)
            filter.Reset();
        foreach (var filter in downFilters)
            filter.Reset();
    }

    /// <summary>
    /// A half-band low-pass split into two branches of all-pass sections, which both
    /// run at the lower of the two rates. Even-numbered sections are on one branch and
    /// odd-numbered sections on the other.
    /// </summary>
    private sealed class HalfBandFilter
    {
        private readonly float[] coefficients;

        // The previous input of each section, then the previous output of each branch.
        // The section two along takes this one's output, so that is stored only once.
        private readonly float[] state;

        public HalfBandFilter(float[] coefficients)
        {
            this.coefficients = coefficients;
            state = new float[coefficients.Length + 2];
        }

        public void Upsample(float input, out float first, out float second)
        {
            first = Branch(input, 0);
            second = Branch(input, 1);
        }

        public float Downsample(float first, float second) => 0.5f * (Branch(second, 0) + Branch(first, 1));

        public void Reset() => Array.Clear(state);

        private float Branch(float sample, int section)
        {
            var c = coefficients;
            var s = state;
            for (; section < c.Length; section += 2)
            {
                var output = c[section] * (sample - s[section + 2]) + s[section];
                s[section] = sample;
                // As a sound dies away the values would reach the denormal range, where
                // arithmetic is many times slower.
                sample = MathF.Abs(output) < 1e-15f ? 0f : output;
            }
            s[section] = sample;
            return sample;
        }
    }
}
