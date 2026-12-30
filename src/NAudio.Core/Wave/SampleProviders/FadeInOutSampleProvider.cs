using System;
using System.Threading;

namespace NAudio.Wave.SampleProviders;

/// <summary>
/// Sample Provider to allow fading in and out
/// </summary>
public class FadeInOutSampleProvider : ISampleProvider
{
    private enum FadeState
    {
        Silence,
        FadingIn,
        FullVolume,
        FadingOut,
    }

    private readonly Lock lockObject = new();
    private readonly ISampleProvider source;
    private int fadeSamplePosition;
    private int fadeSampleCount;
    private float fadeStartVolume;
    private float volume; // as of the last sample read
    private FadeState fadeState;

    /// <summary>
    /// Creates a new FadeInOutSampleProvider
    /// </summary>
    /// <param name="source">The source stream with the audio to be faded in or out</param>
    /// <param name="initiallySilent">If true, we start faded out</param>
    public FadeInOutSampleProvider(ISampleProvider source, bool initiallySilent = false)
    {
        this.source = source;
        fadeState = initiallySilent ? FadeState.Silence : FadeState.FullVolume;
        volume = initiallySilent ? 0.0f : 1.0f;
    }

    /// <summary>
    /// Requests that a fade-in begins (will start on the next call to Read).
    /// If a fade is already in progress, this one carries on from the current volume.
    /// Otherwise it starts from silence.
    /// </summary>
    /// <param name="fadeDurationInMilliseconds">Duration of fade in milliseconds. If 0, the volume changes straight away</param>
    public void BeginFadeIn(double fadeDurationInMilliseconds)
    {
        lock (lockObject)
        {
            fadeSamplePosition = 0;
            fadeSampleCount = (int)((fadeDurationInMilliseconds * source.WaveFormat.SampleRate) / 1000);
            // At full volume there is nothing to fade in from, so start again from silence.
            if (fadeState == FadeState.FullVolume)
                volume = 0.0f;
            fadeStartVolume = volume;
            fadeState = FadeState.FadingIn;
        }
    }

    /// <summary>
    /// Requests that a fade-out begins (will start on the next call to Read).
    /// It starts from the current volume, which may be part way through another fade.
    /// </summary>
    /// <param name="fadeDurationInMilliseconds">Duration of fade in milliseconds. If 0, the volume changes straight away</param>
    public void BeginFadeOut(double fadeDurationInMilliseconds)
    {
        lock (lockObject)
        {
            fadeSamplePosition = 0;
            fadeSampleCount = (int)((fadeDurationInMilliseconds * source.WaveFormat.SampleRate) / 1000);
            fadeStartVolume = volume;
            fadeState = FadeState.FadingOut;
        }
    }

    /// <summary>
    /// Raised once when a fade-in started via <see cref="BeginFadeIn"/> reaches full volume.
    /// Fires from the <see cref="Read"/> call on which the transition happens, after the
    /// internal lock has been released, so handlers may safely call back into
    /// <see cref="BeginFadeIn"/> / <see cref="BeginFadeOut"/> (e.g. to schedule a fade-out).
    /// </summary>
    public event EventHandler? FadeInComplete;

    /// <summary>
    /// Raised once when a fade-out started via <see cref="BeginFadeOut"/> reaches silence.
    /// Fires from the <see cref="Read"/> call on which the transition happens, after the
    /// internal lock has been released, so handlers may safely call back into
    /// <see cref="BeginFadeIn"/> / <see cref="BeginFadeOut"/> (e.g. to signal stop, or start
    /// a cross-fade into the next source).
    /// </summary>
    public event EventHandler? FadeOutComplete;

    /// <summary>
    /// Reads samples from this sample provider into a span
    /// </summary>
    public int Read(Span<float> buffer)
    {
        int sourceSamplesRead = source.Read(buffer);
        bool fadeInCompleted = false;
        bool fadeOutCompleted = false;
        lock (lockObject)
        {
            if (fadeState == FadeState.FadingIn)
            {
                FadeIn(buffer, sourceSamplesRead);
                fadeInCompleted = fadeState == FadeState.FullVolume;
            }
            else if (fadeState == FadeState.FadingOut)
            {
                FadeOut(buffer, sourceSamplesRead);
                fadeOutCompleted = fadeState == FadeState.Silence;
            }
            else if (fadeState == FadeState.Silence)
            {
                buffer.Clear();
            }
        }
        // Fire outside the lock so a handler that calls BeginFadeIn/BeginFadeOut doesn't deadlock.
        if (fadeInCompleted) FadeInComplete?.Invoke(this, EventArgs.Empty);
        if (fadeOutCompleted) FadeOutComplete?.Invoke(this, EventArgs.Empty);
        return sourceSamplesRead;
    }

    private void FadeOut(Span<float> buffer, int sourceSamplesRead)
    {
        int sample = 0;
        while (sample < sourceSamplesRead)
        {
            volume = fadeSamplePosition < fadeSampleCount
                ? fadeStartVolume * (1.0f - (fadeSamplePosition / (float)fadeSampleCount))
                : 0.0f;
            for (int ch = 0; ch < source.WaveFormat.Channels; ch++)
            {
                buffer[sample++] *= volume;
            }
            fadeSamplePosition++;
            if (fadeSamplePosition > fadeSampleCount)
            {
                fadeState = FadeState.Silence;
                buffer.Slice(sample, sourceSamplesRead - sample).Clear();
                break;
            }
        }
    }

    private void FadeIn(Span<float> buffer, int sourceSamplesRead)
    {
        int sample = 0;
        while (sample < sourceSamplesRead)
        {
            volume = fadeSamplePosition < fadeSampleCount
                ? fadeStartVolume + (1.0f - fadeStartVolume) * (fadeSamplePosition / (float)fadeSampleCount)
                : 1.0f;
            for (int ch = 0; ch < source.WaveFormat.Channels; ch++)
            {
                buffer[sample++] *= volume;
            }
            fadeSamplePosition++;
            if (fadeSamplePosition > fadeSampleCount)
            {
                fadeState = FadeState.FullVolume;
                break;
            }
        }
    }

    /// <summary>
    /// WaveFormat of this SampleProvider
    /// </summary>
    public WaveFormat WaveFormat => source.WaveFormat;
}
