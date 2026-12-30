using System;
using NAudioSamples.Shared;

namespace NAudioDrumMachine.ViewModels;

/// <summary>Binds a knob to a setting, which may use a different scale.</summary>
public sealed class KnobViewModel : ObservableObject
{
    private readonly Func<double> get;
    private readonly Action<double> set;
    private readonly Func<string> describe;

    public KnobViewModel(string name, double minimum, double maximum, double defaultValue,
        Func<double> get, Action<double> set, Func<string> describe)
    {
        Name = name;
        Minimum = minimum;
        Maximum = maximum;
        DefaultValue = defaultValue;
        this.get = get;
        this.set = set;
        this.describe = describe;
    }

    /// <summary>A knob whose value is multiplied by the same amount for each part of a turn, as suits times and frequencies.</summary>
    public static KnobViewModel Logarithmic(string name, float minimum, float maximum, float defaultValue,
        Func<float> get, Action<float> set, Func<string> describe)
    {
        var range = Math.Log(maximum / minimum);
        return new KnobViewModel(name, 0, 1, ToPosition(defaultValue), () => ToPosition(get()), x => set(ToValue(x)), describe);

        double ToPosition(float value) => Math.Log(value / minimum) / range;

        // The ends are exact, as that is where a filter or the decay is off.
        float ToValue(double position) => position switch
        {
            <= 0 => minimum,
            >= 1 => maximum,
            _ => (float)(minimum * Math.Exp(position * range)),
        };
    }

    public string Name { get; }

    public double Minimum { get; }

    public double Maximum { get; }

    public double DefaultValue { get; }

    public double Value
    {
        get => get();
        set
        {
            set(value);
            Refresh();
            Changed?.Invoke();
        }
    }

    public string Text => describe();

    public event Action? Changed;

    /// <summary>Shows the present value, after something other than the knob has changed it.</summary>
    public void Refresh()
    {
        Notify(nameof(Value));
        Notify(nameof(Text));
    }
}
