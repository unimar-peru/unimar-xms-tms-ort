using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Un tercero ya mapeado: la llave con que lo envió SIL y su mapeo vigente a LOGAWARE.</summary>
/// <param name="Key">Código SIL o, de respaldo, RUC de SIL.</param>
/// <param name="Mapping">La fila vigente de la tabla de mapeo.</param>
public sealed record ResolvedParty(PartyKey Key, PartyMapping Mapping);

/// <summary>El cliente y el transportista de la orden, ya mapeados de lo que envía SIL al tercero de LOGAWARE (D-061).</summary>
/// <param name="Customer">Cliente (siempre).</param>
/// <param name="Carrier">Transportista terrestre, si SIL lo envía.</param>
public sealed record ResolvedParties(ResolvedParty Customer, ResolvedParty? Carrier);

/// <summary>Lo que se buscó de un tercero y lo que se encontró.</summary>
/// <param name="Kind">Cliente o transportista.</param>
/// <param name="Key">La llave; <c>null</c> si SIL no envió ni código ni RUC.</param>
/// <param name="Mapping">El mapeo vigente; <c>null</c> si no hay.</param>
public sealed record PartyLookup(PartyKind Kind, PartyKey? Key, PartyMapping? Mapping);

/// <summary>
/// El mapeo de cliente y transportista de ORT-06 (D-061): busca en la tabla propia de XMS por el código SIL si el evento lo trae y, si no,
/// por el RUC de SIL; sin fila vigente el rechazo es <c>ort06.homologation.missing</c> y nunca viaja el dato de SIL sin mapear. Los
/// mensajes citan la llave de SIL, nunca el documento de LOGAWARE (S-34).
/// </summary>
public sealed class Ort06PartyResolver(IPartyMappings mappings)
{
    /// <summary>Código del rechazo de un tercero sin mapeo vigente (el mismo que el de una equivalencia que falta).</summary>
    public const string MissingCode = "ort06.homologation.missing";

    /// <summary>La ruta de los mapeos del adaptador: de SIL a LOGAWARE.</summary>
    public static PartyMappingRoute RouteFor(AdapterCode adapter) => new(adapter, PartySystems.Sil, PartySystems.Logaware);

    /// <summary>Busca el tercero por su llave; sin llave no consulta.</summary>
    public async Task<PartyLookup> FindAsync(AdapterCode adapter, PartyLookup wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (wanted.Key is not { } key)
        {
            return wanted;
        }

        var mapping = await mappings.ResolveAsync(new PartyMappingQuery(RouteFor(adapter), wanted.Kind, key), cancellationToken).ConfigureAwait(false);
        return wanted with { Mapping = mapping };
    }

    /// <summary>El tercero mapeado, o <c>null</c> con su hallazgo en <paramref name="missing"/>.</summary>
    public static ResolvedParty? Resolve(List<Error> missing, PartyLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(lookup);
        if (lookup is { Key: { } key, Mapping: { } mapping })
        {
            return new ResolvedParty(key, mapping);
        }

        var label = Label(lookup.Kind);
        var message = lookup.Key is { } wanted
            ? $"Sin mapeo vigente del {label} con {Describe(wanted)}: XMS no sabe a qué {label} de LOGAWARE corresponde y no envía el dato de SIL sin mapear."
            : $"Sin código ni RUC del {label}: no se puede mapear a LOGAWARE.";
        missing.Add(new Error(MissingCode, message, FieldOf(lookup.Kind)));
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
}
