using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Un tercero ya resuelto: la llave con que lo envió SIL y el documento que viaja a LOGAWARE.</summary>
/// <param name="Key">Código SIL o RUC de SIL: el dato con que se resolvió.</param>
/// <param name="Document">El documento que viaja a LOGAWARE.</param>
/// <param name="Mapped">Si el documento sale de una fila vigente de XMS; si no, es el RUC de SIL (solo el cliente).</param>
public sealed record ResolvedParty(PartyKey Key, string Document, bool Mapped);

/// <summary>El cliente y el transportista de la orden, con el documento que viaja a LOGAWARE (D-061).</summary>
/// <param name="Customer">Cliente (siempre).</param>
/// <param name="Carrier">Transportista terrestre, si SIL lo envía.</param>
public sealed record ResolvedParties(ResolvedParty Customer, ResolvedParty? Carrier);

/// <summary>Lo que se buscó de un tercero y lo que se encontró.</summary>
/// <param name="Kind">Cliente o transportista.</param>
/// <param name="Key">La llave; <c>null</c> si SIL no envió ni código ni RUC.</param>
/// <param name="Mapping">El mapeo vigente; <c>null</c> si no hay.</param>
public sealed record PartyLookup(PartyKind Kind, PartyKey? Key, PartyMapping? Mapping)
{
    /// <summary>El RUC de SIL que viaja si el tercero no tiene fila; <c>null</c> si no lo trae o si el tercero exige su fila (transportista).</summary>
    public string? SilRuc { get; init; }
}

/// <summary>
/// El documento del cliente y del transportista en ORT-06 (D-061). La fila vigente de la tabla propia de XMS manda: se busca por el código
/// SIL si el evento lo trae y, si no, por el RUC de SIL. La fila del <b>cliente</b> es opcional: si no hay por código se busca por RUC y,
/// sin ninguna, viaja el RUC de SIL. La del <b>transportista</b> es obligatoria: sin ella el rechazo es
/// <c>ort06.homologation.missing</c>. Los mensajes citan la llave de SIL, nunca el documento de una fila (S-34).
/// </summary>
public sealed class Ort06PartyResolver(IPartyMappings mappings)
{
    /// <summary>Código del rechazo de un tercero sin documento que enviar (el mismo que el de una equivalencia que falta).</summary>
    public const string MissingCode = "ort06.homologation.missing";

    /// <summary>La ruta de los mapeos del adaptador: de SIL a LOGAWARE.</summary>
    public static PartyMappingRoute RouteFor(AdapterCode adapter) => new(adapter, PartySystems.Sil, PartySystems.Logaware);

    /// <summary>Busca el tercero por su llave y, si admite el RUC de SIL y no hay fila por código, por su RUC; sin llave no consulta.</summary>
    public async Task<PartyLookup> FindAsync(AdapterCode adapter, PartyLookup wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (wanted.Key is not { } key)
        {
            return wanted;
        }

        var route = RouteFor(adapter);
        var mapping = await mappings.ResolveAsync(new PartyMappingQuery(route, wanted.Kind, key), cancellationToken).ConfigureAwait(false);
        if (mapping is null && key.Type == PartyKeyType.SilCode && PartyKey.Of(null, wanted.SilRuc) is { } byRuc)
        {
            key = byRuc;
            mapping = await mappings.ResolveAsync(new PartyMappingQuery(route, wanted.Kind, key), cancellationToken).ConfigureAwait(false);
        }

        return mapping is null ? wanted : wanted with { Key = key, Mapping = mapping };
    }

    /// <summary>El tercero con el documento que viaja, o <c>null</c> con su hallazgo en <paramref name="missing"/>.</summary>
    public static ResolvedParty? Resolve(List<Error> missing, PartyLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(lookup);
        if (lookup is { Key: { } key, Mapping: { } mapping })
        {
            return new ResolvedParty(key, mapping.TargetDocument, Mapped: true);
        }

        if (PartyKey.Of(null, lookup.SilRuc) is { } ruc)
        {
            return new ResolvedParty(ruc, ruc.Value, Mapped: false);
        }

        missing.Add(new Error(MissingCode, MissingMessage(lookup), FieldOf(lookup.Kind)));
        return null;
    }

    /// <summary>La llave de SIL citable en un mensaje («código SIL «X»» o «RUC de SIL «X»»), acotada; va tras «con».</summary>
    public static string Describe(PartyKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Type == PartyKeyType.SilCode
            ? $"código SIL «{QuotedValue.Of(key.Value)}»"
            : $"RUC de SIL «{QuotedValue.Of(key.Value)}»";
    }

    /// <summary>El campo del rechazo: <c>cliente</c> o <c>transportista</c>.</summary>
    public static string FieldOf(PartyKind kind) => kind == PartyKind.Customer ? Ort06Specifications.CustomerField : Ort06Specifications.CarrierField;

    /// <summary>El nombre del tercero en los mensajes.</summary>
    public static string Label(PartyKind kind) => kind == PartyKind.Customer ? "cliente" : "transportista";

    private static string MissingMessage(PartyLookup lookup)
    {
        var label = Label(lookup.Kind);
        if (lookup.Key is not { } key)
        {
            return $"Sin código ni RUC del {label}: no se puede identificar en LOGAWARE.";
        }

        return lookup.Kind == PartyKind.Customer
            ? $"El cliente con {Describe(key)} no trae RUC (identificador tributario PE-RUC) ni tiene mapeo vigente en XMS: hace falta uno de los dos para identificarlo en LOGAWARE."
            : $"Sin mapeo vigente del {label} con {Describe(key)}: XMS no sabe a qué {label} de LOGAWARE corresponde y no envía el dato de SIL sin mapear.";
    }
}
