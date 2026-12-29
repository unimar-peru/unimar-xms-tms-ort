using System.Text.Json.Serialization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Input;

// La foto de ServiceOrderSent (AsyncAPI 0.8.0 de SIL) tal como la lee el ACL: solo lo que se traduce a ORT-06 (D-056). Los nombres JSON
// son los de SIL; lo demás se ignora. Los instantes exigen zona (D-038): un texto sin offset es un rechazo, nunca la zona del servidor.

/// <summary>La raíz del mensaje: el expediente y la orden enviada.</summary>
internal sealed record SentPhoto
{
    public JobPhoto? Job { get; init; }

    public OrderPhoto? SentOrder { get; init; }
}

/// <summary>El expediente (<c>job</c>).</summary>
internal sealed record JobPhoto
{
    public string? Code { get; init; }

    public string? OperationType { get; init; }

    public CodeRef? ShipmentType { get; init; }

    public string? BookingNumber { get; init; }

    public CodeRef? Site { get; init; }

    public PartyPhoto? Customer { get; init; }

    public CodeRef? Carrier { get; init; }

    public CodeRef? Vessel { get; init; }

    public VoyagePhoto? Voyage { get; init; }

    public CodeRef? PortOfLoading { get; init; }

    public CodeRef? PortInstitution { get; init; }

    public CodeRef? PortOfDischarge { get; init; }

    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? CutOff { get; init; }

    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? Sailing { get; init; }

    public string? Observations { get; init; }

    public IReadOnlyList<GroupPhoto>? ContainerGroups { get; init; }

    public IReadOnlyList<DocumentPhoto>? Documents { get; init; }
}

/// <summary>Un código de MDM con su nombre; la nave y la naviera llegan con nombre.</summary>
internal sealed record CodeRef
{
    public string? Code { get; init; }

    public string? Name { get; init; }
}

/// <summary>Un lugar de MDM: su id, único en toda la suite, y su código, que solo es único dentro de su empresa.</summary>
internal sealed record PlaceRef
{
    public Guid? MdmReferenceId { get; init; }

    public string? Code { get; init; }

    public string? Name { get; init; }
}

/// <summary>
/// Un tercero: su código SIL y su identificador tributario. El código (<c>job.customer.code</c>, <c>transport.carrier.code</c>) es
/// propuesta a SIL (D-061): opcional, sin él se busca por el identificador tributario.
/// </summary>
internal sealed record PartyPhoto
{
    public string? Code { get; init; }

    public TaxPhoto? TaxIdentifier { get; init; }
}

/// <summary>El identificador tributario: esquema y número.</summary>
internal sealed record TaxPhoto
{
    public string? Type { get; init; }

    public string? Number { get; init; }
}

/// <summary>El viaje digitado.</summary>
internal sealed record VoyagePhoto
{
    public string? Number { get; init; }
}

/// <summary>Un grupo de contenedores declarado.</summary>
internal sealed record GroupPhoto
{
    public string? Status { get; init; }

    public int? ContainerCount { get; init; }

    public CodeRef? ContainerType { get; init; }

    public CodeRef? ContainerSize { get; init; }

    public CodeRef? ProductType { get; init; }

    public CodeRef? Product { get; init; }
}

/// <summary>Los metadatos de un documento del expediente.</summary>
internal sealed record DocumentPhoto
{
    public string? Type { get; init; }

    public string? Status { get; init; }
}

/// <summary>La orden enviada (<c>sentOrder</c>).</summary>
internal sealed record OrderPhoto
{
    public string? Code { get; init; }

    public ServicePhoto? Service { get; init; }

    public TransportPhoto? Transport { get; init; }
}

/// <summary>El servicio de la orden: su unidad.</summary>
internal sealed record ServicePhoto
{
    public string? UnitCode { get; init; }
}

/// <summary>La dirección elegida del depósito de vacíos: un establecimiento de MDM con la foto de su ubicación.</summary>
internal sealed record AddressPhoto
{
    public Guid? MdmReferenceId { get; init; }

    public string? Code { get; init; }

    public string? Name { get; init; }

    public string? AddressLine1 { get; init; }

    public string? District { get; init; }

    public string? Ubigeo { get; init; }
}

/// <summary>Los datos de transporte de la orden.</summary>
internal sealed record TransportPhoto
{
    public PlaceRef? EmptyContainerDepot { get; init; }

    public AddressPhoto? EmptyContainerDepotAddress { get; init; }

    public PlaceRef? FillingPlace { get; init; }

    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? FillingAt { get; init; }

    public string? Observations { get; init; }

    /// <summary>El transportista terrestre (propuesta a SIL, D-061); no es <c>job.carrier</c>, la naviera.</summary>
    public PartyPhoto? Carrier { get; init; }
}
