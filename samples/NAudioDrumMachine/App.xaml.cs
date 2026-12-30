using System.Runtime;
using System.Windows;

namespace NAudioDrumMachine;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // A blocking garbage collection pauses the audio thread too, so ask the runtime
        // to avoid them where it can.
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        base.OnStartup(e);
    }
}
