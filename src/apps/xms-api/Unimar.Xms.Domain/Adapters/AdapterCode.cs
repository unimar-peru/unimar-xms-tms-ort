using Unimar.Shells.Net.Ddd;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Adapters;

/// <summary>
/// Código estable de un adaptador, <c>&lt;SIS&gt;-&lt;FAM&gt;-&lt;NN&gt;</c> (D-006, catálogo de adaptadores), por ejemplo
/// <c>LGW-ORT-06</c>. Value Object de la shell (<see cref="ValueObject{TValue}"/>, ADR-0247 §2.4.1) que solo existe válido: se
/// crea con <see cref="Create"/> o <see cref="Parse"/>. La igualdad es por valor (el código completo). No lleva dirección
/// ni modo: son atributos del adaptador. Los largos de letras (2 a 5) son
/// una propuesta local, porque el catálogo solo dice «letras mayúsculas ASCII».
/// </summary>
public sealed class AdapterCode : ValueObject<string>
{
    private const char Separator = '-';
    private const int PartCount = 3;
    private const int MinLetters = 2;
    private const int MaxLetters = 5;
    private const int NumberLength = 2;

    private AdapterCode(string system, string family, string number)
        : base(string.Concat(system, Separator, family, Separator, number))
    {
        System = system;
        Family = family;
        Number = number;
    }

    /// <summary>El código completo: <c>LGW-ORT-06</c>.</summary>
    public string Value => GetValue();

    /// <summary>Sistema, grupo mayor (<c>LGW</c>).</summary>
    public string System { get; }

    /// <summary>Familia dentro del sistema (<c>ORT</c>).</summary>
    public string Family { get; }

    /// <summary>Número del adaptador, dos dígitos (<c>06</c>).</summary>
    public string Number { get; }

    /// <summary>Nivel de grupo del sistema: <c>LGW</c>.</summary>
    public string SystemGroup => System;

    /// <summary>Nivel de grupo de la familia: <c>LGW-ORT</c>.</summary>
    public string FamilyGroup => string.Concat(System, Separator, Family);

    /// <summary>Valida y crea el código; una entrada inválida devuelve el error, no lanza.</summary>
    public static Result<AdapterCode> Create(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return Result<AdapterCode>.Failure(AdapterCodeErrors.Empty);
        }

        var parts = value.Split(Separator);
        if (parts.Length != PartCount)
        {
            return Result<AdapterCode>.Failure(AdapterCodeErrors.Format);
        }

        var error = FirstError(parts[0], parts[1], parts[2]);
        return error is { } found
            ? Result<AdapterCode>.Failure(found)
            : Result<AdapterCode>.Success(new AdapterCode(parts[0], parts[1], parts[2]));
    }

    /// <summary>Como <see cref="Create"/>, para constantes del código; una entrada inválida lanza.</summary>
    public static AdapterCode Parse(string value)
    {
        var result = Create(value);
        return result.IsSuccess
            ? result.Value
            : throw new FormatException($"{result.Error.Code}: {result.Error.Message}");
    }

    internal static bool IsLetters(string text) =>
        text.Length is >= MinLetters and <= MaxLetters && text.All(char.IsAsciiLetterUpper);

    internal static bool IsNumber(string text) =>
        text.Length == NumberLength && text.All(char.IsAsciiDigit);

    private static Error? FirstError(string system, string family, string number)
    {
        if (!IsLetters(system))
        {
            return AdapterCodeErrors.InvalidSystem;
        }

        if (!IsLetters(family))
        {
            return AdapterCodeErrors.InvalidFamily;
        }

        return IsNumber(number) ? null : AdapterCodeErrors.InvalidNumber;
    }

    /// <summary>El código en minúsculas y con guiones, apto para nombres de grupo y de DLQ: <c>lgw-ort-06</c>.</summary>
    public string Slug => ToString().ToLowerInvariant();

    /// <summary>El código en su forma de texto: <c>LGW-ORT-06</c>.</summary>
    public override string ToString() => Value;

    /// <inheritdoc />
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
