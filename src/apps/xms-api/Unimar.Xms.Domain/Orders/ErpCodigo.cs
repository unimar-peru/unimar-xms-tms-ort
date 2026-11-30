using Unimar.Shells.Net.Ddd;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Orders;

/// <summary>
/// Código de la orden en el ERP del tercero (<c>erpCodigo</c>, clave de la llamada a ORT-06). Su formato lo fija UNILOG
/// (B-04); mientras tanto solo se exige un texto legible, acotado y sin espacios en los extremos.
/// </summary>
public sealed class ErpCodigo : ValueObject<string>
{
    /// <summary>Largo máximo (propuesta local).</summary>
    public const int MaxLength = 64;

    /// <summary>Error de un código inválido.</summary>
    public static readonly Error Invalid = new("erp.codigo.invalid", "El erpCodigo es obligatorio, de hasta 64 caracteres y sin espacios en los extremos.");

    private ErpCodigo(string value)
        : base(value)
    {
    }

    /// <summary>El código.</summary>
    public string Value => GetValue();

    /// <summary>Valida y crea el código.</summary>
    public static Result<ErpCodigo> Create(string? value) =>
        TextRules.IsIdentifier(value, MaxLength)
            ? Result<ErpCodigo>.Success(new ErpCodigo(value!))
            : Result<ErpCodigo>.Failure(Invalid);

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <inheritdoc />
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
