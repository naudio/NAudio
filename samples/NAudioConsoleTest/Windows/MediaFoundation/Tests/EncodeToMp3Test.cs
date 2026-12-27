using NAudio.Wave;
using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest.Windows.MediaFoundation.Tests;

internal sealed class EncodeToMp3Test : IConsoleTest
{
    public string Id => "EncodeToMp3";
    public string Description => "Encode an audio file to MP3 (Media Foundation)";
    public MenuPath? MenuLocation => new("Encode to MP3", Group: "Encoding", Order: 0);
    public IReadOnlyList<TestParameter> Parameters => MediaFoundationEncodeHelper.LossyParameters;

    public TestResult Run(TestContext ctx)
        => MediaFoundationEncodeHelper.RunLossy(ctx, "MP3", ".mp3", MediaFoundationEncoder.EncodeToMp3);
}
