
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace NAudioConsoleTest.Shared.Diagnostics;

/// <summary>
/// Provides a piece of collected diagnostic information.
/// </summary>
public sealed record CollectedInfoPiece : IEnumerable<KeyValuePair<string, string>>
{
    private readonly string description;
    private readonly IReadOnlyDictionary<string, string> properties;

    public CollectedInfoPiece(string FriendlyDescription, IReadOnlyDictionary<string, string> Properties)
    {
        ArgumentNullException.ThrowIfNull(Properties);
        ArgumentNullException.ThrowIfNull(FriendlyDescription);
        properties = Properties;
        description = FriendlyDescription;
    }

    public string FriendlyDescription => description;

    public IEnumerable<string> PropertyNames => properties.Keys;

    IEnumerator IEnumerable.GetEnumerator() => properties.GetEnumerator();

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => properties.GetEnumerator();

    public bool TryGetProperty(string name, [MaybeNullWhen(false)] out string value) => properties.TryGetValue(name, out value);
}