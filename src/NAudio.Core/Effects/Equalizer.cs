using System;
using System.Collections.Generic;
using System.Diagnostics;
using NAudio.Dsp;
using NAudio.Wave;

namespace NAudio.Effects;

/// <summary>
/// Multi-band parametric equaliser. Each <see cref="EqualizerBand"/> is an
/// independent biquad (peaking, shelf, pass, notch, band-pass or all-pass) applied
/// per channel. Edit the bands and call <see cref="Update"/> to retune — changes
/// crossfade so they never click, even while audio is flowing.
/// </summary>
public class Equalizer : AudioEffect
{
    private readonly List<EqualizerBand> bands;
    private CrossfadingBiQuadFilter[,]? filters;
    private int channels;
    private int crossfadeSamples = 1;
    private int crossfadeRemaining;
    private volatile bool updatePending;
    // what each band's filters were last tuned to, to tell which bands have changed since
    private BandSettings[] tuned = [];

    /// <summary>
    /// Creates an equaliser with the given bands. The list is taken by reference so
    /// editing a band and calling <see cref="Update"/> takes effect.
    /// </summary>
    public Equalizer(params EqualizerBand[] bands)
    {
        ArgumentNullException.ThrowIfNull(bands);
        this.bands = new List<EqualizerBand>(bands);
    }

    /// <summary>
    /// The bands, in processing order.
    /// </summary>
    public IReadOnlyList<EqualizerBand> Bands => bands;

    /// <summary>
    /// Re-applies the current band settings, crossfading from the old response to
    /// the new one. Call after changing any band's properties. The change is made by
    /// the next <see cref="AudioEffect.Process"/>, or once any crossfade already in
    /// progress has finished, so this can be called as often as you like, from any
    /// thread, and never allocates. Bands that haven't changed cost nothing extra.
    /// </summary>
    public void Update()
    {
        if (filters != null)
            updatePending = true;
    }

    /// <summary>
    /// Works out what all the bands do together at some frequencies, such as to draw a response curve. This isn't the
    /// same as the gains of the bands, because neighbouring bands overlap.
    /// </summary>
    /// <param name="frequencies">Frequencies in Hz, from 0 to half the sample rate.</param>
    /// <param name="gainsDb">Receives the gain in decibels at each frequency. It can be negative infinity, as at the
    /// centre of a notch.</param>
    /// <remarks>
    /// This uses the current settings of the bands, even if <see cref="Update"/> hasn't been called for them yet, and
    /// leaves out <see cref="AudioEffect.Mix"/> and <see cref="AudioEffect.Bypass"/>. It doesn't affect any audio that is
    /// being processed. The response depends on the sample rate, so <see cref="AudioEffect.Configure"/> has to be called first.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The equaliser hasn't been configured.</exception>
    public void GetResponse(ReadOnlySpan<float> frequencies, Span<float> gainsDb)
    {
        if (gainsDb.Length < frequencies.Length)
            throw new ArgumentException("There must be room for a gain for each frequency.", nameof(gainsDb));
        var sampleRate = SampleRate;
        foreach (var frequency in frequencies)
        {
            if (!(frequency >= 0 && frequency <= sampleRate * 0.5f))
                throw new ArgumentOutOfRangeException(nameof(frequencies), frequency, "Frequencies must be from 0 to half the sample rate.");
        }
        gainsDb = gainsDb[..frequencies.Length];
        gainsDb.Clear();
        foreach (var band in bands)
        {
            // not the filters that are playing, which could be part way through a change
            var filter = CreateFilter(new BandSettings(band));
            for (var i = 0; i < frequencies.Length; i++)
                gainsDb[i] += (float)(10 * Math.Log10(filter.GetPowerGain(2 * Math.PI * frequencies[i] / sampleRate)));
        }
    }

    /// <inheritdoc />
    protected override void OnConfigure(WaveFormat format)
    {
        channels = format.Channels;
        crossfadeSamples = Math.Max(1, format.SampleRate / 100);
        updatePending = false;
        crossfadeRemaining = 0;
        tuned = new BandSettings[bands.Count];
        filters = new CrossfadingBiQuadFilter[channels, bands.Count];
        for (var band = 0; band < bands.Count; band++)
        {
            tuned[band] = new BandSettings(bands[band]);
            for (var ch = 0; ch < channels; ch++)
            {
                filters[ch, band] = new CrossfadingBiQuadFilter(
                    CreateFilter(tuned[band]), CreateFilter(tuned[band]), crossfadeSamples);
            }
        }
    }

    /// <inheritdoc />
    protected override void ProcessBlock(Span<float> buffer)
    {
        Debug.Assert(filters is not null, "Configure must be called before ProcessBlock.");

        var bandCount = bands.Count;
        if (bandCount == 0)
            return;
        for (var i = 0; i + channels <= buffer.Length; i += channels)
        {
            // the bands that are crossfading all do so in step
            if (crossfadeRemaining > 0)
                crossfadeRemaining--;
            if (updatePending && crossfadeRemaining == 0)
                BeginUpdate(filters);

            for (var ch = 0; ch < channels; ch++)
            {
                var sample = buffer[i + ch];
                for (var band = 0; band < bandCount; band++)
                    sample = filters[ch, band].Transform(sample);
                buffer[i + ch] = sample;
            }
        }
    }

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        if (filters == null)
            return;
        // go straight to the latest settings, rather than back to the ones before a crossfade
        var isPending = updatePending;
        updatePending = false;
        crossfadeRemaining = 0;
        for (var band = 0; band < bands.Count; band++)
        {
            if (isPending)
                tuned[band] = new BandSettings(bands[band]);
            for (var ch = 0; ch < channels; ch++)
            {
                Tune(filters[ch, band].Active, tuned[band]);
                filters[ch, band].Reset();
            }
        }
    }

    private void BeginUpdate(CrossfadingBiQuadFilter[,] filters)
    {
        updatePending = false; // first, so that a change made during this isn't missed
        for (var band = 0; band < bands.Count; band++)
        {
            var settings = new BandSettings(bands[band]);
            if (settings == tuned[band])
                continue;
            tuned[band] = settings;
            crossfadeRemaining = crossfadeSamples;
            for (var ch = 0; ch < channels; ch++)
            {
                var filter = filters[ch, band];
                Tune(filter.Standby, settings);
                filter.Standby.CopyStateFrom(filter.Active);
                filter.BeginCrossfade();
            }
        }
    }

    private BiQuadFilter CreateFilter(in BandSettings band)
    {
        var filter = BiQuadFilter.PeakingEQ(SampleRate, SampleRate * 0.25f, 1f, 0f);
        Tune(filter, band);
        return filter;
    }

    private void Tune(BiQuadFilter filter, in BandSettings band)
    {
        var sampleRate = SampleRate;
        var frequency = Clamp(band.Frequency, 1f, sampleRate * 0.5f - 1f);
        var q = band.Q <= 0f ? 0.707f : band.Q;
        var slope = band.ShelfSlope <= 0f ? 1f : band.ShelfSlope;
        switch (band.Type)
        {
            case EqualizerBandType.LowShelf:
                filter.SetLowShelf(sampleRate, frequency, slope, band.GainDb);
                break;
            case EqualizerBandType.HighShelf:
                filter.SetHighShelf(sampleRate, frequency, slope, band.GainDb);
                break;
            case EqualizerBandType.LowPass:
                filter.SetLowPassFilter(sampleRate, frequency, q);
                break;
            case EqualizerBandType.HighPass:
                filter.SetHighPassFilter(sampleRate, frequency, q);
                break;
            case EqualizerBandType.Notch:
                filter.SetNotchFilter(sampleRate, frequency, q);
                break;
            case EqualizerBandType.BandPass:
                filter.SetBandPassFilterConstantPeakGain(sampleRate, frequency, q);
                break;
            case EqualizerBandType.AllPass:
                filter.SetAllPassFilter(sampleRate, frequency, q);
                break;
            default:
                filter.SetPeakingEq(sampleRate, frequency, q, band.GainDb);
                break;
        }
    }

    private static float Clamp(float value, float min, float max)
        => value < min ? min : value > max ? max : value;

    /// <summary>A copy of a band's settings at one moment.</summary>
    private readonly record struct BandSettings(EqualizerBandType Type, float Frequency, float Q, float GainDb, float ShelfSlope)
    {
        public BandSettings(EqualizerBand band)
            : this(band.Type, band.Frequency, band.Q, band.GainDb, band.ShelfSlope)
        {
        }
    }
}
