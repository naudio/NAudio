
using System.Collections.Immutable;
using System.Runtime.InteropServices;

using NAudioConsoleTest.Shared;
using NAudioConsoleTest.Shared.Testing;

using Spectre.Console;

namespace NAudioConsoleTest;

internal static class Program
{
    // ASIO drivers are COM objects that require the calling thread to be in an STA apartment.
    // Without [STAThread] the first AsioDevice.Open call fails on most native drivers.
    [STAThread]
    private static int Main(string[] args)
    {
        // The menu uses Unicode glyphs (▶ ↑ ↓ •). Without UTF-8 output the default OEM code page
        // (e.g. CP437) mangles them — ▶ becomes "?" and • encodes to byte 0x07 (BEL), beeping on
        // every redraw. Force UTF-8 so they render correctly and silently.
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* e.g. output redirected */ }

        TestRegistration.RegisterAll();

        if (CliDispatcher.TryHandle(args, out var cliExitCode))
            return cliExitCode;

        var banner = new Rows(
            new FigletText("NAudio").Color(Color.Blue),
            new Markup("[dim]Interactive Audio Test Harness[/]"),
            new Markup($"[dim]Test Machine info: {Markup.Escape(RuntimeInformation.OSDescription)} - {Markup.Escape(RuntimeInformation.ProcessArchitecture.ToString())} - {Markup.Escape(Environment.MachineName)}[/]"),
            new Text(string.Empty)
        );

        var registerList = TestRegistry.AllRegisters;

        Dictionary<string, string> categoryMappings = new(registerList.Count);

        foreach (var register in TestRegistry.AllRegisters)
        {
            categoryMappings.Add(register.CategoryTitleInMenu, register.CategoryId);
        }

        categoryMappings.TrimExcess();

        var mainGroup = new Menu.Group(string.Empty, BuildMainGroupTab(categoryMappings));

        while (true)
        {
            var choice = Menu.Show("Main Menu", banner, mainGroup);

            switch (choice)
            {
                case null: // Escape at the top level exits the app.
                case "Exit":
                    return 0;
                default:
                    MenuRenderer.Show(categoryMappings[choice]);
                    break;
            }
        }
    }

    private static ImmutableArray<string> BuildMainGroupTab(IDictionary<string, string> categoryMappings)
    {
        ImmutableArray<string>.Builder group = ImmutableArray.CreateBuilder<string>();

        group.AddRange(categoryMappings.Keys);

        group.Add("Exit");

        return group.DrainToImmutable();
    }
}
