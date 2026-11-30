using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using Unimar.Shells.Net.Ddd;

namespace Unimar.Xms.Domain.Common;

/// <summary>
/// Localizador legible de la transacción funcional, <c>TX-AAAA-XXXXXXXX</c> (ADR-0096 §2.2): comunicable por voz o
/// chat, no un UUID. Los ocho caracteres son aleatorios (alfabeto de Crockford, sin I, L, O ni U). Mismo formato que el
/// de las demás APIs de la suite, para que un localizador adoptado sea válido en todas. Un localizador entrante se
/// adopta con <see cref="Create"/>; <see cref="Next"/> solo se usa cuando no llega ninguno válido (nunca se regenera).
/// </summary>
public sealed class TransactionId : ValueObject<string>
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const string Prefix = "TX-";
    private const int YearLength = 4;
    private const int SuffixLength = 8;
    private const int TotalLength = 3 + YearLength + 1 + SuffixLength;
    private static readonly SearchValues<char> AlphabetSet = SearchValues.Create(Alphabet);

    /// <summary>Error de un localizador con forma inválida.</summary>
    public static readonly Error Invalid = new("transaction.id.invalid", "El localizador debe tener la forma TX-AAAA-XXXXXXXX.");

    private TransactionId(string value)
        : base(value)
    {
    }

    /// <summary>El localizador en su forma de texto.</summary>
    public string Value => GetValue();

    /// <summary>Adopta un localizador entrante si tiene la forma esperada.</summary>
    public static Result<TransactionId> Create(string? candidate) =>
        IsWellFormed(candidate)
            ? Result<TransactionId>.Success(new TransactionId(candidate!))
            : Result<TransactionId>.Failure(Invalid);

    /// <summary>Acuña un localizador nuevo: solo cuando la entrada no trae uno válido.</summary>
    public static TransactionId Next(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        Span<char> suffix = stackalloc char[SuffixLength];
        for (var i = 0; i < suffix.Length; i++)
        {
            suffix[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new TransactionId(string.Create(CultureInfo.InvariantCulture, $"{Prefix}{time.GetUtcNow().Year:D4}-{suffix}"));
    }

    /// <summary>Si el texto tiene la forma <c>TX-AAAA-XXXXXXXX</c>.</summary>
    public static bool IsWellFormed(string? candidate) =>
        candidate is { Length: TotalLength }
        && candidate.StartsWith(Prefix, StringComparison.Ordinal)
        && candidate[Prefix.Length + YearLength] == '-'
        && !candidate.AsSpan(Prefix.Length, YearLength).ContainsAnyExceptInRange('0', '9')
        && !candidate.AsSpan(Prefix.Length + YearLength + 1).ContainsAnyExcept(AlphabetSet);

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <inheritdoc />
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
