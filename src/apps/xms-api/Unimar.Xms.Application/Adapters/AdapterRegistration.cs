using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Adapters;

/// <summary>Estados del ciclo de vida de un adaptador en el catálogo.</summary>
public enum AdapterStatus
{
    Reserved,
    InDesign,
    InConstruction,
    Active,
    Retired,
}

/// <summary>Sentido del adaptador respecto de XMS: atributo, no parte del código.</summary>
public enum AdapterDirection
{
    Inbound,
    Outbound,
}

/// <summary>Cómo se dispara el adaptador: atributo, no parte del código.</summary>
public enum AdapterMode
{
    ByEvent,
    Scheduled,
    Batch,
}

/// <summary>Una fila del registro de adaptadores del catálogo (CAT-XMS-001).</summary>
/// <param name="Code">Código estable y único.</param>
/// <param name="ProviderApi">API del proveedor que adapta.</param>
/// <param name="Direction">Sentido respecto de XMS.</param>
/// <param name="Mode">Modo de disparo.</param>
/// <param name="Status">Estado en el ciclo de vida.</param>
/// <param name="Prd">Identificador del PRD que lo define.</param>
public sealed record AdapterRegistration(
    AdapterCode Code,
    string ProviderApi,
    AdapterDirection Direction,
    AdapterMode Mode,
    AdapterStatus Status,
    string Prd)
{
    /// <summary>
    /// Código del sistema destino que atiende el adaptador en el registro de sistemas de MDM (<c>dispatch.targetSystem.code</c> del
    /// <c>ServiceOrderSent</c>, D-055). Un envío a otro sistema se ignora en el grupo de este adaptador.
    /// </summary>
    public string? TargetSystem { get; init; }

    /// <summary>Nombre del tercero en las líneas de negocio del log («Orden aceptada por LOGAWARE»); sin él se usa el código.</summary>
    public string? ProviderName { get; init; }
}
