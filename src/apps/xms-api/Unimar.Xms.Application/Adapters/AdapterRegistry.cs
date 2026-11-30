using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Adapters;

/// <summary>Registro en memoria, construido una vez con el catálogo; el código completo es único (<see cref="AdapterCode"/>).</summary>
public sealed class AdapterRegistry : IAdapterRegistry
{
    /// <summary>Error de un código que no consta en el registro.</summary>
    public static readonly Error NotRegistered = new(
        "adapter.not_registered", "El código no consta en el registro de adaptadores.");

    private readonly Dictionary<AdapterCode, AdapterRegistration> _byCode;

    /// <summary>Crea el registro; un código repetido es un error de configuración y lanza al arrancar.</summary>
    public AdapterRegistry(IEnumerable<AdapterRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        _byCode = registrations.ToDictionary(registration => registration.Code);
        All = [.. _byCode.Values.OrderBy(registration => registration.Code.ToString(), StringComparer.Ordinal)];
    }

    /// <inheritdoc />
    public IReadOnlyList<AdapterRegistration> All { get; }

    /// <inheritdoc />
    public Result<AdapterRegistration> Require(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _byCode.TryGetValue(code, out var registration)
            ? Result<AdapterRegistration>.Success(registration)
            : Result<AdapterRegistration>.Failure(NotRegistered);
    }

    /// <inheritdoc />
    public IReadOnlyList<AdapterRegistration> Find(AdapterSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return [.. All.Where(registration => selector.Matches(registration.Code))];
    }
}
