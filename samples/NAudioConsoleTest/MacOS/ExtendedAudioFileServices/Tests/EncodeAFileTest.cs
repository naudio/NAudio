

using NAudio.MacOS.AudioToolbox;
using NAudio.Wave;

using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest.MacOS.ExtendedAudioFileServices.Tests;

internal sealed class EncodeAFileTest : IConsoleTest
{
    public string Id => "EncodeAFile";

    public string Description => "Encode any file of any format supported by the Extended Audio File Services.";

    public MenuPath? MenuLocation => new("Encode any audio file", Group: "Encoding");

    public IReadOnlyList<TestParameter> Parameters => [
        new("input", typeof(string), Required: true, Help: "input audio file path", IsFilePath: true, FileCategory: "audio"),
        new("fileType", typeof(string), Required: true, Help: "output audio file type", ChoiceProvider: () => AudioFileLibraryInformation.SupportedWritableMimeTypes),
        new("output", typeof(string), Required: false, Help: "output file path (auto if blank)"),
        new("emitIeeeFloatSamples", typeof(bool), Required: false, Default: false, Help: "should the writer emit floating-point samples if possible?")
    ];

    public TestResult Run(TestContext context)
    {
        var file = context.Get<string>("input");
        context.TryGet<string>("output", out var outputFile);
        outputFile = string.IsNullOrWhiteSpace(outputFile)
            ? Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(file))!,
                Path.GetFileNameWithoutExtension(file) + $"_encoded")
            : outputFile!;

        if (!File.Exists(file))
        {
            return TestResult.Fail($"Input not found: {file}");
        }

        using (var reader = ExtendedAudioFileReaderFromURL.CreateFromFile(file))
        {
            PrintInputInfo(file, reader, outputFile);

            Encode(context.Interactive, context.Get<string>("fileType"), () =>
            {
                context.TryGet("emitIeeeFloatSamples", out bool emitIeeeFloatSamples);
                using var writer = ExtendedAudioFileWriter.CreateToFilePath(outputFile, new()
                {
                    ProvidingFormat = reader.WaveFormat,
                    FileType = context.Get<string>("fileType"),
                    EmitIEEEFloatSamples = emitIeeeFloatSamples
                }, true);

                int read;
                byte[] buffer = new byte[reader.WaveFormat.AverageBytesPerSecond];

                while ((read = reader.Read(buffer)) > 0)
                {
                    writer.Write(buffer, 0, read);
                }
            });
        }

        return Finalise(outputFile);
    }

    private static void PrintInputInfo(string inputPath, ExtendedAudioFileServicesReader reader, string outputPath)
    {
        AnsiConsole.MarkupLine($"[grey]Input:[/]        {Markup.Escape(Path.GetFileName(inputPath))}");
        AnsiConsole.MarkupLine($"[grey]Input format:[/] {reader.WaveFormat}");
        AnsiConsole.MarkupLine($"[grey]Duration:[/]     {reader.TotalTime:hh\\:mm\\:ss\\.fff}");
        AnsiConsole.MarkupLine($"[grey]Output:[/]       {Markup.Escape(outputPath)}");
    }

    private static void Encode(bool interactive, string formatName, Action encode)
    {
        // Spectre's Status spinner needs a real terminal; fall back to a plain inline run
        // when invoked from CLI/CI.
        if (interactive)
        {
            AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .Start($"Encoding to {formatName}...", _ => encode());
        }
        else
        {
            encode();
        }
    }

    private static TestResult Finalise(string outputPath)
    {
        var outputInfo = new FileInfo(outputPath);
        using var verifyReader = ExtendedAudioFileReaderFromURL.CreateFromFile(outputPath);
        AnsiConsole.MarkupLine($"[grey]Output size:[/]     {outputInfo.Length:N0} bytes");
        AnsiConsole.MarkupLine($"[grey]Output format:[/]   {verifyReader.WaveFormat}");
        AnsiConsole.MarkupLine($"[grey]Output duration:[/] {verifyReader.TotalTime:hh\\:mm\\:ss\\.fff}");

        var diag = new Dictionary<string, string>
        {
            ["outputPath"] = outputPath,
            ["outputBytes"] = outputInfo.Length.ToString(),
            ["outputDurationMs"] = verifyReader.TotalTime.TotalMilliseconds.ToString("F0"),
        };

        return TestResult.Pass($"Encoded {outputInfo.Length:N0} bytes", diag);
    }
}