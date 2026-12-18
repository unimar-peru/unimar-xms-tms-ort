using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Puerto: comprobar que un transportista existe en LOGAWARE como proveedor (PRO-01, <c>LGW-PRO-01</c>).</summary>
public interface ICarrierDirectory
{
    /// <summary>Si el documento del transportista existe en LOGAWARE; lanza si LOGAWARE no está disponible.</summary>
    Task<bool> ExistsAsync(string document, ProviderSession session, CancellationToken cancellationToken);
}

/// <summary>
/// PRO-01 (<c>LGW-PRO-01</c>), la consulta de proveedores de LOGAWARE: el transportista que XMS tiene mapeado debe existir en
/// LOGAWARE antes de enviar la orden. Contrato real (Swagger y prueba en vivo del 2026-12-18): <c>GET /api/Supplier/Supplier-01</c>
/// <b>sin cuerpo</b>, que lista todos los proveedores (<c>proveedorGUID</c>, <c>numero</c>, <c>nombre</c>, <c>erpCodigo</c>,
/// <c>identificador</c>, <c>propiedad</c>, <c>tipo</c>); XMS filtra por <c>identificador</c>. Sigue el patrón de CLI-01: caché diaria
/// solo de los que existen; un rechazo de la consulta es un error de protocolo y otro error es indisponibilidad.
/// </summary>
public sealed class LogawareCarrierDirectory(LogawareApiClient client, LogawareRuntime runtime) : ICarrierDirectory
{
    private readonly LogawareExistenceCheck _check = new(
        client,
        runtime,
        new ExistenceLookup(
            LogawareCalls.Carrier,
            HttpMethod.Get,
            runtime.Options.Endpoints.Carrier,
            _ => null,
            runtime.Options.CarrierCacheTtl,
            "el transportista"));

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string document, ProviderSession session, CancellationToken cancellationToken) =>
        _check.ExistsAsync(document, session, cancellationToken);
}
