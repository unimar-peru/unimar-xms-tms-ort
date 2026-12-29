using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Los adaptadores del catálogo de XMS (CAT-XMS-001, propuesta). Un adaptador nuevo se añade aquí con su fila ANTES de
/// crear su proyecto. <c>LGW-LO-01</c>, <c>LGW-CLI-01</c> y <c>LGW-PRO-01</c> son llamadas internas de <c>LGW-ORT-06</c>, no adaptadores;
/// <c>LGW-ORT-03</c> y <c>LGW-ORT-07</c> están reservados y no se registran hasta construirse.
/// </summary>
public static class AdapterCatalog
{
    /// <summary>Adaptador de LOGAWARE para la API ORT-06 (órdenes de transporte), PRD-XMS-001.</summary>
    public static readonly AdapterCode LogawareOrt06 = AdapterCode.Parse("LGW-ORT-06");

    /// <summary>
    /// Adaptador de eco, de prueba: consume un evento real, lo correlaciona y publica un acuse sin llamar a ningún tercero.
    /// Nunca se enciende en producción (<c>Xms:Adapters:ECO-TST-00:Enabled</c> es falso por omisión).
    /// </summary>
    public static readonly AdapterCode EchoTest = AdapterCode.Parse("ECO-TST-00");

    /// <summary>Código del TMS de LOGAWARE en el registro de sistemas de MDM (<c>dispatch.targetSystem.code</c>).</summary>
    public const string LogawareTms = "LOGAWARE_TMS";

    /// <summary>Sistema destino ficticio del adaptador de eco: solo lo usan las pruebas.</summary>
    public const string EchoTestSystem = "ECO_TEST";

    /// <summary>Las filas del registro.</summary>
    public static IReadOnlyList<AdapterRegistration> Registrations { get; } =
    [
        new AdapterRegistration(
            LogawareOrt06,
            "ORT-06: crear, cambiar o anular la orden de transporte",
            AdapterDirection.Outbound,
            AdapterMode.ByEvent,
            AdapterStatus.InConstruction,
            "PRD-XMS-001")
        {
            TargetSystem = LogawareTms,
            ProviderName = "LOGAWARE",
        },
        new AdapterRegistration(
            EchoTest,
            "ECO-TST-00: eco de pruebas, sin tercero",
            AdapterDirection.Outbound,
            AdapterMode.ByEvent,
            AdapterStatus.InConstruction,
            "PRD-XMS-001")
        {
            TargetSystem = EchoTestSystem,
            ProviderName = "eco de pruebas",
        },
    ];

    /// <summary>El sistema destino que atiende <paramref name="code"/>, o <c>null</c> si no está en el registro (D-055).</summary>
    public static string? TargetSystemOf(AdapterCode code) =>
        Registrations.FirstOrDefault(registration => registration.Code == code)?.TargetSystem;

    /// <summary>El nombre del tercero de <paramref name="code"/> para el log; el código si la fila no lo trae.</summary>
    public static string ProviderNameOf(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Registrations.FirstOrDefault(registration => registration.Code == code)?.ProviderName ?? code.ToString();
    }
}
