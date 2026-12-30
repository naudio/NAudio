using System.Runtime;
using System.Windows;
using NAudioDaw.Plugins;

namespace NAudioDaw;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args is [PluginScanner.Argument])
            PluginScanner.Run();
        // A blocking garbage collection pauses the audio thread too, so ask the runtime
        // to avoid them where it can.
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        base.OnStartup(e);
    }
}
