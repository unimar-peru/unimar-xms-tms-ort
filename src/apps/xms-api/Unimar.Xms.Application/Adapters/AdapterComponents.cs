using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Adapters;

/// <summary>Las piezas pequeñas con que un adaptador completa la tubería: cada una, tras su puerto (SOLID, ISP).</summary>
/// <param name="Validator">Reglas de la orden antes de llamar al tercero.</param>
/// <param name="Homologator">Equivalencias de códigos del dominio de SIL al del tercero.</param>
/// <param name="Prechecker">Comprobaciones previas que exigen llamar al tercero.</param>
/// <param name="Translator">Traducción al contrato del tercero.</param>
/// <param name="Session">Sesión con el tercero.</param>
/// <param name="Gateway">Llamada al tercero.</param>
/// <param name="Classifier">Clasificación de los errores de la llamada.</param>
public sealed record AdapterComponents(
    IOrderValidator Validator,
    IOrderHomologator Homologator,
    IProviderPrecheck Prechecker,
    IOrderTranslator Translator,
    IProviderSession Session,
    IProviderGateway Gateway,
    IErrorClassifier Classifier)
{
    /// <summary>
    /// El adaptador protege él mismo cada llamada HTTP real al tercero con el circuit breaker (puerto
    /// <see cref="Unimar.Shells.Net.Resilience.IKeyedCircuitBreaker"/>): la tubería no vuelve a contar sus pasos, que mezclan llamadas reales con aciertos
    /// de caché. Sin esto (adaptador sin HTTP, como el eco) el breaker envuelve los pasos que llaman al tercero.
    /// </summary>
    public bool OwnsCircuitBreaker { get; init; }
}

/// <summary>
/// Módulo de un adaptador: su código y la fábrica de sus piezas. El host exige que cada módulo tenga fila en el registro
/// (<see cref="AdapterCatalog"/>) y que su código sea único; no hay <c>switch</c> por sistema.
/// </summary>
public interface IAdapterModule
{
    /// <summary>Código estable del adaptador.</summary>
    AdapterCode Code { get; }

    /// <summary>Construye las piezas del adaptador con los servicios del host.</summary>
    AdapterComponents Create(IServiceProvider services);
}
