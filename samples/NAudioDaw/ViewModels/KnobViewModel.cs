using System;
using NAudioSamples.Shared;

namespace NAudioDaw.ViewModels;

/// <summary>A knob for something in the project. The project holds the value.</summary>
public sealed class KnobViewModel(string name, double minimum, double maximum, Func<float> get, Action<float> set, Func<float, string> format, double defaultValue = 0) : ObservableObject
{
    public string Name => name;

    public double Minimum => minimum;

    public double Maximum => maximum;

    public double DefaultValue => defaultValue;

    public double Value
    {
        get => get();
        set
        {
            if ((float)value != get())
                set((float)value);
        }
    }

    public string Text => format(get());

    public void Refresh() => Notify("");

    public static string FormatDecibels(float value) => value <= Engine.Project.SilentDb ? "Off" : $"{value:+0.0;-0.0;0.0} dB";

    public static string FormatPan(float value) => MathF.Round(value * 100) switch
    {
        0 => "Centre",
        < 0 and var left => $"{-left}% L",
        var right => $"{right}% R",
    };
}
