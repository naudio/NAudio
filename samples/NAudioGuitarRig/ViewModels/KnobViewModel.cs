using NAudio.Effects;
using NAudioSamples.Shared;

namespace NAudioGuitarRig.ViewModels;

/// <summary>Binds a knob to an effect parameter.</summary>
public sealed class KnobViewModel : ObservableObject
{
    private readonly EffectParameter parameter;

    public KnobViewModel(EffectParameter parameter)
    {
        this.parameter = parameter;
    }

    public string Name => parameter.Name.ToUpperInvariant();

    public double Minimum => parameter.Minimum;

    public double Maximum => parameter.Maximum;

    public double DefaultValue => parameter.DefaultValue;

    public double Value
    {
        get => parameter.Value;
        set
        {
            parameter.Value = (float)value;
            Refresh();
        }
    }

    /// <summary>Shows the present value, after something other than the knob has changed it.</summary>
    public void Refresh()
    {
        Notify(nameof(Value));
        Notify(nameof(Text));
    }

    public string Text => parameter.Unit switch
    {
        "dB" => $"{parameter.Value:+0.0;-0.0;0.0} dB",
        "ms" => $"{parameter.Value:0} ms",
        "" => $"{parameter.Value:0.0}",
        var unit => $"{parameter.Value:0.0} {unit}",
    };
}
