using System.Text.Json.Serialization;
using Unimar.Shells.Net.Messaging;

namespace Unimar.Xms.Application.Homologation;

/// <summary>
/// Contrato de entrada de la proyección de lugares (D-011): el estado de una Party de MDM, dueño del dato, en su topic compactado. XMS solo
/// lee lo que necesita para los lugares de una orden ORT-06: los establecimientos con su dirección y UBIGEO y los lugares de llenado con sus
/// coordenadas. Lo demás del cuerpo se ignora.
/// </summary>
public static class MdmPartyStateContract
{
    /// <summary>Topic compactado del estado de la Party (ADR-0249 D4).</summary>
    public const string Topic = "mdm.party.state";

    /// <summary><c>ce_type</c> con el que MDM publica el estado (igual que el topic, como lo consume SIL).</summary>
    public const string EventType = "mdm.party.state";

    /// <summary>
    /// Grupo propio de la proyección, sin adaptador: solo lo consume el líder y se lee desde el principio si no tiene offset. Repetir un
    /// mensaje no cambia nada, así que reiniciar su offset reconstruye la proyección. Su DLQ es <c>dlq.xms-mdm-locations</c>.
    /// </summary>
    public const string ConsumerGroup = "xms-mdm-locations";

    /// <summary>Rol de MDM del depósito: solo sus establecimientos se proyectan por su propio código (D-052).</summary>
    public const string WarehouseKeeperRole = "WAREHOUSE_KEEPER";
}

/// <summary>El estado de una Party de MDM tal como XMS lo lee (lector tolerante: lo que no está aquí se ignora).</summary>
public sealed record MdmPartyState : IIntegrationEvent
{
    [JsonPropertyName("mdmReferenceId")]
    public Guid? MdmReferenceId { get; init; }

    [JsonPropertyName("code")]
    public string? Code { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("roles")]
    public IReadOnlyList<MdmPartyRole>? Roles { get; init; }

    [JsonPropertyName("establishments")]
    public IReadOnlyList<MdmEstablishment>? Establishments { get; init; }
}

public sealed record MdmPartyRole
{
    [JsonPropertyName("roleTypeCode")]
    public string? RoleTypeCode { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("validFrom")]
    public DateOnly? ValidFrom { get; init; }

    [JsonPropertyName("validTo")]
    public DateOnly? ValidTo { get; init; }
}

public sealed record MdmEstablishment
{
    [JsonPropertyName("mdmReferenceId")]
    public Guid? MdmReferenceId { get; init; }

    [JsonPropertyName("code")]
    public string? Code { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("address")]
    public MdmAddress? Address { get; init; }

    [JsonPropertyName("isPrincipal")]
    public bool IsPrincipal { get; init; }

    [JsonPropertyName("isActive")]
    public bool IsActive { get; init; }

    [JsonPropertyName("isClosed")]
    public bool IsClosed { get; init; }

    [JsonPropertyName("fillingSites")]
    public IReadOnlyList<MdmFillingSite>? FillingSites { get; init; }
}

public sealed record MdmAddress
{
    [JsonPropertyName("line1")]
    public string? Line1 { get; init; }

    [JsonPropertyName("district")]
    public string? District { get; init; }

    [JsonPropertyName("ubigeo")]
    public string? Ubigeo { get; init; }
}

public sealed record MdmFillingSite
{
    [JsonPropertyName("mdmReferenceId")]
    public Guid? MdmReferenceId { get; init; }

    [JsonPropertyName("code")]
    public string? Code { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("validFrom")]
    public DateOnly? ValidFrom { get; init; }

    [JsonPropertyName("validTo")]
    public DateOnly? ValidTo { get; init; }

    [JsonPropertyName("location")]
    public MdmCoordinates? Location { get; init; }
}

public sealed record MdmCoordinates
{
    [JsonPropertyName("latitude")]
    public decimal? Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public decimal? Longitude { get; init; }
}

/// <summary>Un lugar proyectado: lo que se guarda por su id de MDM y por su código (el código ERP no viene de este topic y se conserva).</summary>
public sealed record ProjectedLocation(string Code, string Name, string Address, string Ubigeo, string Latitude, string Longitude, bool Active)
{
    /// <summary>Id del lugar en MDM; sin él, el lugar solo se guarda por su código.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>Id en MDM de la empresa dueña del lugar.</summary>
    public Guid? OwnerId { get; init; }
}

/// <summary>
/// De una Party de MDM a los lugares que una orden ORT-06 puede nombrar (D-011, RV-SUITE-001 RS-13 de <c>unimar-scm</c>). Antes nada alimentaba
/// la proyección y toda orden con un lugar que no estuviera en la siembra se rechazaba (<c>ort06.location.missing</c>):
/// <list type="bullet">
/// <item>la propia Party, por su código: el depósito cuando SIL no envía la dirección elegida; con la dirección de su establecimiento
/// principal (o el primero vigente);</item>
/// <item>cada establecimiento de un depósito (rol <c>WAREHOUSE_KEEPER</c>): la dirección elegida del depósito. Los de otras Parties no se
/// proyectan: ninguna orden los nombra;</item>
/// <item>cada lugar de llenado: la planta, con la dirección y el UBIGEO de su establecimiento y sus coordenadas.</item>
/// </list>
/// Cada uno lleva su id de MDM y el de su Party: el código solo es único dentro de ella. Vigente es lo activo de una Party activa (un
/// establecimiento cerrado o un lugar fuera de su vigencia, no). Función pura.
/// </summary>
public static class MdmPartyLocations
{
    /// <summary>Tope del nombre del lugar en ORT-06 (<c>HomologationLimits</c>).</summary>
    public const int NameMaxLength = 60;

    /// <summary>Tope de la dirección del lugar en ORT-06 (<c>HomologationLimits</c>).</summary>
    public const int AddressMaxLength = 200;

    private const string ActiveStatus = "Active";

    public static IReadOnlyList<ProjectedLocation> From(MdmPartyState party, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(party);
        if (string.IsNullOrWhiteSpace(party.Code))
        {
            return [];
        }

        var context = new PartyContext(party, today);

        // El orden decide qué lugar queda por código si la Party lo repite: el último, así que un lugar de llenado gana a un establecimiento.
        return [.. PartyLocation(context), .. WarehouseLocations(context), .. FillingSiteLocations(context)];
    }

    /// <summary>La Party y lo que se decide una vez por mensaje: si está activa y su día de vigencia.</summary>
    private sealed record PartyContext(MdmPartyState Party, DateOnly Today)
    {
        public bool Active { get; } = string.Equals(Party.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<MdmEstablishment> Establishments { get; } = Party.Establishments ?? [];
    }

    /// <summary>De dónde sale un lugar: su id y el de su Party, su código, su nombre y su dirección.</summary>
    private sealed record Source(Guid? Id, Guid? OwnerId, string Code)
    {
        public string? Name { get; init; }

        public MdmAddress? Address { get; init; }
    }

    /// <summary>La Party por su código, con la dirección de su establecimiento principal vigente (o, sin vigente, el principal o el primero).</summary>
    private static IEnumerable<ProjectedLocation> PartyLocation(PartyContext context)
    {
        var all = context.Establishments;
        var main = all.Where(Current).OrderByDescending(e => e.IsPrincipal).FirstOrDefault()
            ?? all.FirstOrDefault(e => e.IsPrincipal) ?? all.FirstOrDefault();
        return main is null
            ? []
            : [Location(new Source(context.Party.MdmReferenceId, context.Party.MdmReferenceId, context.Party.Code!) { Name = context.Party.Name, Address = main.Address }, (null, null), context.Active && Current(main))];
    }

    /// <summary>Cada establecimiento de un depósito por su código: la dirección elegida del depósito.</summary>
    private static IEnumerable<ProjectedLocation> WarehouseLocations(PartyContext context) =>
        IsWarehouseKeeper(context.Party, context.Today)
            ? context.Establishments
                .Where(e => !string.IsNullOrWhiteSpace(e.Code))
                .Select(e => Location(new Source(e.MdmReferenceId, context.Party.MdmReferenceId, e.Code!) { Name = e.Name, Address = e.Address }, (null, null), context.Active && Current(e)))
            : [];

    /// <summary>Cada lugar de llenado por su código, con la dirección de su establecimiento y sus coordenadas.</summary>
    private static IEnumerable<ProjectedLocation> FillingSiteLocations(PartyContext context) =>
        context.Establishments.SelectMany(establishment => (establishment.FillingSites ?? [])
            .Where(site => !string.IsNullOrWhiteSpace(site.Code))
            .Select(site => Location(
                new Source(site.MdmReferenceId, context.Party.MdmReferenceId, site.Code!) { Name = site.Name, Address = establishment.Address },
                (site.Location?.Latitude, site.Location?.Longitude),
                context.Active && Current(establishment) && CurrentSite(site, context.Today))));

    private static bool Current(MdmEstablishment establishment) => establishment.IsActive && !establishment.IsClosed;

    private static bool CurrentSite(MdmFillingSite site, DateOnly today) =>
        string.Equals(site.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase) && Within((site.ValidFrom, site.ValidTo), today);

    private static bool IsWarehouseKeeper(MdmPartyState party, DateOnly today) =>
        (party.Roles ?? []).Any(r =>
            string.Equals(r.RoleTypeCode, MdmPartyStateContract.WarehouseKeeperRole, StringComparison.Ordinal)
            && string.Equals(r.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase)
            && Within((r.ValidFrom, r.ValidTo), today));

    private static bool Within((DateOnly? From, DateOnly? To) validity, DateOnly today) =>
        (validity.From is null || validity.From <= today) && (validity.To is null || validity.To >= today);

    private static ProjectedLocation Location(Source source, (decimal? Latitude, decimal? Longitude) point, bool active) =>
        new(
            source.Code,
            Cut(string.IsNullOrWhiteSpace(source.Name) ? source.Code : source.Name.Trim(), NameMaxLength),
            Cut(AddressText(source.Address), AddressMaxLength),
            source.Address?.Ubigeo?.Trim() ?? string.Empty,
            Coordinate(point.Latitude),
            Coordinate(point.Longitude),
            active)
        {
            ReferenceId = source.Id,
            OwnerId = source.OwnerId,
        };

    /// <summary>
    /// La dirección de un lugar en una línea: «Línea 1, distrito», como la siembra de la homologación; sin distrito, solo la línea. Pública para
    /// que quien reciba la dirección por otra vía la escriba igual.
    /// </summary>
    public static string AddressText(MdmAddress? address)
    {
        var line = address?.Line1?.Trim() ?? string.Empty;
        var district = address?.District?.Trim();
        return string.IsNullOrEmpty(district) || line.Length == 0 ? line : $"{line}, {district}";
    }

    /// <summary>Coordenada como texto invariante; «0» si no existe, como la tabla.</summary>
    private static string Coordinate(decimal? value) =>
        value is { } v ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0";

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}

/// <summary>Puerto de escritura de la proyección de lugares (D-011).</summary>
public interface ILocationProjectionStore
{
    /// <summary>
    /// Guarda o actualiza cada lugar por su id de MDM, si lo trae con el de su empresa, y por su código; si el código se repite, por código
    /// queda el último.
    /// </summary>
    Task UpsertAsync(IReadOnlyList<ProjectedLocation> locations, CancellationToken cancellationToken);
}

/// <summary>Proyecta los lugares de cada estado de Party que llega de MDM. Repetir un mensaje deja la misma fila: no necesita inbox.</summary>
public sealed class MdmPartyLocationsHandler(ILocationProjectionStore store, TimeProvider time) : IIntegrationEventHandler<MdmPartyState>
{
    public Task HandleAsync(MdmPartyState message, IntegrationMessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var locations = MdmPartyLocations.From(message, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        return locations.Count == 0 ? Task.CompletedTask : store.UpsertAsync(locations, cancellationToken);
    }
}
