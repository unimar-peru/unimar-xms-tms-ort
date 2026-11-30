using System.Diagnostics.CodeAnalysis;
using Unimar.Shells.Net.Ddd;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Orders;

/// <summary>
/// Versión comparable de una orden (RF-XMS-002): crece con cada cambio y decide qué mensaje es el vigente. La fija SIL como
/// emisor (propuesta SP-XMS-01). Una versión menor o igual a la ya aplicada se descarta sin efecto.
/// </summary>
// S1210 pide sobrecargar ==, != y Equals; ADR-0247 §2.4.4 lo prohíbe en un VO (sombrearía la igualdad por valor de la shell).
[SuppressMessage("Major Code Smell", "S1210:Equals and the comparison operators should be overridden when implementing IComparable",
    Justification = "La igualdad por valor es la de ValueObject<TValue> (ADR-0247 §2.4.4); sobrecargarla sombrea la shell (S3875).")]
public sealed class OrderVersion : ValueObject<long>, IComparable<OrderVersion>
{
    /// <summary>Error de una versión menor que 1.</summary>
    public static readonly Error Invalid = new("order.version.invalid", "La versión de la orden debe ser un entero mayor o igual a 1.");

    private OrderVersion(long value)
        : base(value)
    {
    }

    /// <summary>El número de versión.</summary>
    public long Value => GetValue();

    /// <summary>Valida y crea la versión.</summary>
    public static Result<OrderVersion> Create(long value) =>
        value >= 1 ? Result<OrderVersion>.Success(new OrderVersion(value)) : Result<OrderVersion>.Failure(Invalid);

    /// <summary>Si esta versión es estrictamente posterior a la ya aplicada (<c>null</c> si no hay ninguna).</summary>
    public bool IsNewerThan(OrderVersion? applied) => applied is null || Value > applied.Value;

    /// <summary>Compara dos versiones: la mayor es la posterior.</summary>
    public static bool operator <(OrderVersion left, OrderVersion right) => left.CompareTo(right) < 0;

    /// <summary>Compara dos versiones.</summary>
    public static bool operator >(OrderVersion left, OrderVersion right) => left.CompareTo(right) > 0;

    /// <summary>Compara dos versiones.</summary>
    public static bool operator <=(OrderVersion left, OrderVersion right) => left.CompareTo(right) <= 0;

    /// <summary>Compara dos versiones.</summary>
    public static bool operator >=(OrderVersion left, OrderVersion right) => left.CompareTo(right) >= 0;

    /// <inheritdoc />
    public int CompareTo(OrderVersion? other) => other is null ? 1 : Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
