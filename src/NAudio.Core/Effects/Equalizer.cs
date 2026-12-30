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
    private volatile bool updatePending;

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
    /// thread, and never allocates.
    /// </summary>
    public void Update()
    {
        if (filters != null)
            updatePending = true;
    }

    /// <inheritdoc />
    protected override void OnConfigure(WaveFormat format)
    {
        channels = format.Channels;
        crossfadeSamples = Math.Max(1, format.SampleRate / 100);
        updatePending = false;
        filters = new CrossfadingBiQuadFilter[channels, bands.Count];
        for (var band = 0; band < bands.Count; band++)
        {
            for (var ch = 0; ch < channels; ch++)
            {
                filters[ch, band] = new CrossfadingBiQuadFilter(
                    CreateFilter(bands[band]), CreateFilter(bands[band]), crossfadeSamples);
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
            // every filter crossfades in step, so any one of them speaks for all
            if (updatePending && !filters[0, 0].IsCrossfading)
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
        if (filters == null || bands.Count == 0)
            return;
        // go straight to the latest settings, rather than back to the ones before a crossfade
        var isChanging = updatePending || filters[0, 0].IsCrossfading;
        updatePending = false;
        for (var band = 0; band < bands.Count; band++)
        {
            for (var ch = 0; ch < channels; ch++)
            {
                if (isChanging)
                    Tune(filters[ch, band].Active, bands[band]);
                filters[ch, band].Reset();
            }
        }
    }

    private void BeginUpdate(CrossfadingBiQuadFilter[,] filters)
    {
        updatePending = false; // first, so that a change made during this isn't missed
        for (var band = 0; band < bands.Count; band++)
        {
            for (var ch = 0; ch < channels; ch++)
            {
                var filter = filters[ch, band];
                Tune(filter.Standby, bands[band]);
                filter.Standby.CopyStateFrom(filter.Active);
                filter.BeginCrossfade();
            }
        }
    }

    private BiQuadFilter CreateFilter(EqualizerBand band)
    {
        var filter = BiQuadFilter.PeakingEQ(SampleRate, SampleRate * 0.25f, 1f, 0f);
        Tune(filter, band);
        return filter;
    }

    private void Tune(BiQuadFilter filter, EqualizerBand band)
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
}
