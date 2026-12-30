using System;
using NAudio.Effects;
using NAudio.Wave;

namespace NAudioDaw.Engine;

/// <summary>The reverb and delay that every track can send to, and the limiter that the whole mix goes through.</summary>
internal sealed class MasterSection
{
    /// <summary>The reverb and delay rest once nothing has been sent to them for this long.</summary>
    private const int RestSeconds = 60;

    private readonly DelayEffect delay = new();
    private readonly EffectUnit reverbUnit;
    private readonly EffectUnit delayUnit;
    private readonly EffectUnit limiterUnit;
    private readonly SendBus reverbBus;
    private readonly SendBus delayBus;

    public MasterSection(Project project)
    {
        reverbUnit = EffectCatalog.Make(project.Reverb, project.SampleRate);
        delay.Tempo = project.Tempo;
        delayUnit = EffectCatalog.MakeDelay(delay);
        limiterUnit = EffectCatalog.Make(project.Limiter, project.SampleRate);
        reverbBus = new SendBus(reverbUnit) { IdleTimeoutFrames = RestSeconds * project.SampleRate };
        delayBus = new SendBus(delayUnit) { IdleTimeoutFrames = RestSeconds * project.SampleRate };
        var format = WaveFormat.CreateIeeeFloatWaveFormat(project.SampleRate, 2);
        reverbBus.Configure(format, Mixer.MaxFrames);
        delayBus.Configure(format, Mixer.MaxFrames);
        // That went back to the default settings.
        reverbUnit.Start(EffectCatalog.GetSettings(project.Reverb));
        delayUnit.Start(EffectCatalog.GetSettings(project.Delay));
    }

    public PeakMeter Left { get; } = new();

    public PeakMeter Right { get; } = new();

    public MasterPlan MakePlan(Project project) => new(this, project.Tempo,
        new EffectPlan(project.Reverb.Id, reverbUnit, EffectCatalog.GetSettings(project.Reverb)),
        new EffectPlan(project.Delay.Id, delayUnit, EffectCatalog.GetSettings(project.Delay)),
        new EffectPlan(project.Limiter.Id, limiterUnit, EffectCatalog.GetSettings(project.Limiter)));

    public void Apply(MasterPlan plan)
    {
        delay.Tempo = plan.Tempo;
        plan.Reverb.Apply();
        plan.Delay.Apply();
        plan.Limiter.Apply();
    }

    /// <summary>Gets empty buffers for what the tracks send.</summary>
    public Sends Prepare(int frames) => new(reverbBus.PrepareSend(frames), delayBus.PrepareSend(frames));

    /// <summary>Adds the reverb and delay to the mix.</summary>
    public void Return(Span<float> mix, in Sends sends)
    {
        reverbBus.ProcessReturn(mix, mix.Length / 2, sends.HasReverb);
        delayBus.ProcessReturn(mix, mix.Length / 2, sends.HasDelay);
    }

    /// <summary>Limits the finished mix, and measures it.</summary>
    public void Finish(Span<float> mix)
    {
        limiterUnit.Process(mix);
        var (left, right) = (0f, 0f);
        for (var i = 0; i < mix.Length; i += 2)
        {
            // Silence is still silent, whatever the effects added to keep going.
            mix[i] = DropFloor(mix[i]);
            mix[i + 1] = DropFloor(mix[i + 1]);
            left = MathF.Max(left, MathF.Abs(mix[i]));
            right = MathF.Max(right, MathF.Abs(mix[i + 1]));
        }
        Left.Add(left);
        Right.Add(right);

        static float DropFloor(float sample) => MathF.Abs(sample) < 100 * EffectUnit.Floor ? 0f : sample;
    }
}

/// <summary>What the tracks send to the reverb and delay.</summary>
internal ref struct Sends(Span<float> reverb, Span<float> delay)
{
    public Span<float> Reverb { get; } = reverb;

    public Span<float> Delay { get; } = delay;

    public bool HasReverb { get; set; }

    public bool HasDelay { get; set; }
}
