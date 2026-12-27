using NAudio.Wave;
using NAudioConsoleTest.Shared.Testing;

namespace NAudioConsoleTest.Windows.MediaFoundation.Tests;

internal sealed class EncodeToFlacTest : IConsoleTest
{
    public string Id => "EncodeToFlac";
    public string Description => "Encode an audio file to FLAC (Media Foundation, lossless)";
    public MenuPath? MenuLocation => new("Encode to FLAC", Group: "Encoding", Order: 3);
    public IReadOnlyList<TestParameter> Parameters => MediaFoundationEncodeHelper.LosslessParameters;

    public TestResult Run(TestContext ctx)
        => MediaFoundationEncodeHelper.RunLossless(ctx, "FLAC", ".flac", MediaFoundationEncoder.EncodeToFlac);
}
