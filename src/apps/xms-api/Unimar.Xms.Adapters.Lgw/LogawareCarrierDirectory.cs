using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Puerto: comprobar que un transportista existe en LOGAWARE como proveedor (PRO-01, <c>LGW-PRO-01</c>).</summary>
public interface ICarrierDirectory
{
    /// <summary>Si el documento del transportista existe en LOGAWARE; lanza si LOGAWARE no está disponible.</summary>
    Task<bool> ExistsAsync(string document, ProviderSession session, CancellationToken cancellationToken);
}

/// <summary>
/// PRO-01 (<c>LGW-PRO-01</c>), la consulta de proveedores del catálogo de LogAware: el transportista que XMS tiene mapeado debe
/// existir en LOGAWARE antes de enviar la orden. Sigue el patrón de CLI-01: caché diaria solo de los que existen; existe si
/// responde con éxito; no existe si responde 404 o un rechazo; otro error es indisponibilidad. La ruta y el cuerpo son
/// <b>propuesta</b> hasta tener el Swagger (B-02).
/// </summary>
public sealed class LogawareCarrierDirectory(LogawareApiClient client, LogawareRuntime runtime) : ICarrierDirectory
{
    private readonly LogawareExistenceCheck _check = new(
        client, runtime, new ExistenceLookup(LogawareCalls.Carrier, runtime.Options.Endpoints.Carrier, runtime.Options.CarrierCacheTtl, "el transportista"));

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string document, ProviderSession session, CancellationToken cancellationToken) =>
        _check.ExistsAsync(document, session, cancellationToken);
}
