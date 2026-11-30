using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Adapters;

/// <summary>
/// Filtro por código exacto o por prefijo de grupo: <c>LGW-ORT-06</c> (exacto), <c>LGW-ORT</c> (familia) o <c>LGW</c>
/// (sistema). Sirve para agrupar el rastro, la correlación y las alertas por adaptador o por grupo.
/// </summary>
public sealed record AdapterSelector
{
    private const char Separator = '-';
    private const int MaxLevels = 3;

    private readonly string[] _segments;

    private AdapterSelector(string[] segments) => _segments = segments;

    /// <summary>Cuántos niveles fija el selector: 1 sistema, 2 familia, 3 adaptador exacto.</summary>
    public int Levels => _segments.Length;

    /// <summary>Si el selector apunta a un único adaptador.</summary>
    public bool IsExact => Levels == MaxLevels;

    /// <summary>Valida y crea el selector.</summary>
    public static Result<AdapterSelector> Create(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return Result<AdapterSelector>.Failure(AdapterCodeErrors.Empty);
        }

        var segments = value.Split(Separator);
        return IsValid(segments)
            ? Result<AdapterSelector>.Success(new AdapterSelector(segments))
            : Result<AdapterSelector>.Failure(AdapterCodeErrors.InvalidSelector);
    }

    /// <summary>Selector que apunta exactamente a <paramref name="code"/>.</summary>
    public static AdapterSelector ForCode(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return new AdapterSelector([code.System, code.Family, code.Number]);
    }

    /// <summary>Si <paramref name="code"/> cae bajo este código o prefijo, nivel por nivel (<c>LGW</c> no casa <c>LGWX</c>).</summary>
    public bool Matches(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        string[] target = [code.System, code.Family, code.Number];
        return _segments.Zip(target).All(pair => string.Equals(pair.First, pair.Second, StringComparison.Ordinal));
    }

    /// <inheritdoc />
    public bool Equals(AdapterSelector? other) =>
        other is not null && _segments.SequenceEqual(other._segments, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() =>
        _segments.Aggregate(0, (hash, segment) => HashCode.Combine(hash, StringComparer.Ordinal.GetHashCode(segment)));

    /// <summary>El selector en su forma de texto.</summary>
    public override string ToString() => string.Join(Separator, _segments);

    private static bool IsValid(string[] segments) => segments.Length switch
    {
        1 => AdapterCode.IsLetters(segments[0]),
        2 => AdapterCode.IsLetters(segments[0]) && AdapterCode.IsLetters(segments[1]),
        MaxLevels => AdapterCode.IsLetters(segments[0]) && AdapterCode.IsLetters(segments[1])
            && AdapterCode.IsNumber(segments[2]),
        _ => false,
    };
}
