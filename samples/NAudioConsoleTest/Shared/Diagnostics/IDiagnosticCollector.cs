
namespace NAudioConsoleTest.Shared.Diagnostics;

/// <summary>
/// Provides a way for collecting diagnostic information.
/// </summary>
public interface IDiagnosticCollector
{
    /// <summary>
    /// Collects the diagnostics.
    /// </summary>
    /// <returns>A result value indicating whether the diagnostics were successfully retrieved.</returns>
    CollectionResult Collect();

    /// <summary>
    /// Provides a description of what this collector collects. <br />
    /// Used as a title header when exporting diagnostics as a Markdown document.
    /// </summary>
    string Description { get; }

    /// <summary>
    /// Defines the platform requirement(s) that the collector requires for running.
    /// </summary>
    PlatformRequirement PlatformRequirement { get; }
}