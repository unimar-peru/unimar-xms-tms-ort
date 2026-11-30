using Unimar.Shells.Net.Ddd;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Orders;

/// <summary>
/// Identificador de la orden en SIL: es la clave del mensaje en Kafka (ADR-0249 D4) y el eje del orden de consumo. Su forma
/// concreta la fija SIL (propuesta SP-XMS-01); aquí solo se exige un texto legible, acotado y sin espacios en los extremos.
/// </summary>
public sealed class OrderId : ValueObject<string>
{
    /// <summary>Largo máximo, el de la clave de mensaje del outbox.</summary>
    public const int MaxLength = 128;

    /// <summary>Error de un identificador inválido.</summary>
    public static readonly Error Invalid = new("order.id.invalid", "El id de la orden es obligatorio, de hasta 128 caracteres y sin espacios en los extremos.");

    private OrderId(string value)
        : base(value)
    {
    }

    /// <summary>El identificador.</summary>
    public string Value => GetValue();

    /// <summary>Valida y crea el identificador.</summary>
    public static Result<OrderId> Create(string? value) =>
        TextRules.IsIdentifier(value, MaxLength)
            ? Result<OrderId>.Success(new OrderId(value!))
            : Result<OrderId>.Failure(Invalid);

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <inheritdoc />
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
