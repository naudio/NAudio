
using System.Collections;

namespace NAudioConsoleTest.Shared.Diagnostics;

/// <summary>
/// Provides information whether a <see cref="IDiagnosticCollector.Collect"/> operation is successful or not.
/// </summary>
public sealed class CollectionResult : IEnumerable<CollectedInfoPiece>
{
    private string? errorInfo;
    private IEnumerable<CollectedInfoPiece> pieces;

    private CollectionResult()
    {
        pieces = [];
        errorInfo = null;
    }

    public static CollectionResult CreateSuccessResult(params CollectedInfoPiece[] pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        CollectionResult cr = new();
        cr.pieces = pieces;
        return cr;
    }

    public static CollectionResult CreateSuccessResult(IEnumerable<CollectedInfoPiece> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        CollectionResult cr = new();
        cr.pieces = pieces;
        return cr;
    }

    public static CollectionResult CreateErrorResult(string? errorInfo)
    {
        CollectionResult cr = new();
        cr.errorInfo = errorInfo ?? string.Empty;
        return cr;
    }

    public static CollectionResult FromFactoryMethod(Func<IEnumerable<CollectedInfoPiece>> factory)
    {
        try
        {
            return CreateSuccessResult(factory());
        }
        catch (Exception ex)
        {
            return CreateErrorResult(ex.ToString());
        }
    }

    public string ErrorInfo
    {
        get
        {
            if (errorInfo is null)
            {
                throw new InvalidOperationException("This is a successful result, no error data exist.");
            }
            else
            {
                return errorInfo;
            }
        }
    }

    public bool IsSuccess => errorInfo is null;

    public bool IsError => errorInfo is not null;

    IEnumerator IEnumerable.GetEnumerator() => pieces.GetEnumerator();

    public IEnumerator<CollectedInfoPiece> GetEnumerator() => pieces.GetEnumerator();
}