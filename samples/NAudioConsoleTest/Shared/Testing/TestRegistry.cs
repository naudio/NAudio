
namespace NAudioConsoleTest.Shared.Testing;

/// <summary>
/// Central registry of every <see cref="TestRegister"/> in the harness. Tests are hand-registered
/// here (no reflection scan) so the list stays explicit and trim-friendly. Both the menu builder
/// and the CLI dispatch read from <see cref="All"/>.
/// </summary>
public static class TestRegistry
{
    private static readonly Dictionary<string, TestRegister> tests = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(TestRegister register)
    {
        ArgumentNullException.ThrowIfNull(register);
        if (!tests.TryAdd(register.CategoryId, register))
        {
            throw new InvalidOperationException($"Duplicate test register id: {register.CategoryId}");
        }
    }

    public static bool TryGet(string id, out IConsoleTest test, out TestRegister register)
    {
        ArgumentNullException.ThrowIfNull(id);
        int index = id.IndexOf('.');
        if (index > -1 && tests.TryGetValue(id.Remove(index), out register!) && register.TryGetTest(id.Substring(index + 1), out test!))
        {
            return true;
        }
        else
        {
            test = null!;
            register = null!;
            return false;
        }
    }

    public static IEnumerable<IConsoleTest> All
    {
        get
        {
            foreach (var tr in tests.Values)
            {
                foreach (var test in tr.Tests)
                {
                    yield return test;
                }
            }
        }
    }

    public static IReadOnlyCollection<TestRegister> AllRegisters => tests.Values;
}
