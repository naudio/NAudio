
using System.Diagnostics.CodeAnalysis;

namespace NAudioConsoleTest.Shared.Testing;

/// <summary>
/// Provides the way for registering a whole group of tests for a single API
/// exported by NAudio; All groups of tests register their tests in the
/// <see cref="Setup"/> method and then they register the instance itself
/// to the <see cref="TestRegistry"/>.
/// </summary>
public abstract class TestRegister
{
    private string categoryId;
    private readonly bool onSetup;
    private string? categoryTitleInMenu;
    private readonly List<IConsoleTest> tests;

    public TestRegister()
    {
        onSetup = false;
        categoryId = string.Empty;
        categoryTitleInMenu = string.Empty;
        tests = new List<IConsoleTest>(16);
        try
        {
            onSetup = true;
            Setup();
        }
        finally
        {
            onSetup = false;
            if (string.IsNullOrWhiteSpace(categoryId))
            {
                throw new InvalidOperationException("No valid category ID was registered!");
            }
            tests.TrimExcess();
            tests.Sort(static (c, s) => c.Id.CompareTo(s.Id));
        }
    }

    /// <summary>
    /// Set up the test register instance.
    /// </summary>
    protected abstract void Setup();

    /// <summary>Registers a console test.</summary>
    /// <param name="test">The test to register.</param>
    /// <exception cref="ArgumentNullException"><paramref name="test"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The method was not called through the <see cref="Setup"/> method.</exception>
    protected void RegisterConsoleTest(IConsoleTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        if (onSetup)
        {
            tests.Add(test);
        }
        else
        {
            throw new InvalidOperationException("The register is not in setup mode!");
        }
    }

    /// <summary>
    /// Sets the category ID of this register.
    /// </summary>
    /// <param name="category">The category ID.</param>
    /// <exception cref="ArgumentNullException"><paramref name="category"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The method was not called through the <see cref="Setup"/> method.</exception>
    protected void SetCategoryId(string category)
    {
        ArgumentNullException.ThrowIfNullOrWhiteSpace(category);
        if (onSetup)
        {
            categoryId = category;
        }
        else
        {
            throw new InvalidOperationException("The register is not in setup mode!");
        }
    }

    /// <summary>
    /// Sets the title of this register in interactive menu.
    /// </summary>
    /// <param name="title">The title of the register.</param>
    /// <exception cref="ArgumentNullException"><paramref name="title"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The method was not called through the <see cref="Setup"/> method.</exception>
    protected void SetCategoryMenuTitle(string title)
    {
        ArgumentNullException.ThrowIfNullOrEmpty(title);
        if (onSetup)
        {
            categoryTitleInMenu = title;
        }
        else
        {
            throw new InvalidOperationException("The register is not in setup mode!");
        }
    }

    /// <summary>
    /// Gets the ID of this register, indicating the category.
    /// </summary>
    public string CategoryId => categoryId;

    /// <summary>
    /// Gets all the tests that this register exports.
    /// </summary>
    public IEnumerable<IConsoleTest> Tests => tests;

    /// <summary>
    /// [Interactive menu only] <br />
    /// Gets the title of this register, under which the
    /// registered tests will show up in the interactive menu.
    /// </summary>
    public string CategoryTitleInMenu => categoryTitleInMenu ?? categoryId;

    /// <summary>
    /// Attempts to get the test of the specified ID.
    /// </summary>
    /// <param name="id">The ID of the test to retrieve.</param>
    /// <param name="test">The retrieved test.</param>
    /// <returns>A value whether lookup is successful.</returns>
    public bool TryGetTest(string id, [NotNullWhen(true)] out IConsoleTest? test)
    {
        ArgumentNullException.ThrowIfNull(id);
        foreach (var t in tests)
        {
            if (t.Id == id)
            {
                test = t;
                return true;
            }
        }
        test = null;
        return false;
    }
}