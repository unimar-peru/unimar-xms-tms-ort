using System.Text.Json;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Input;

/// <summary>
/// Traductor ACL de la entrada (D-055, D-056): lee la foto de <c>ServiceOrderSent</c> de SIL (AsyncAPI 0.8.0) y la lleva al modelo interno
/// de ORT-06 (<see cref="Ort06OrderData"/>). Lo que la foto no trae lo completa con los valores por omisión de <see cref="Ort06Defaults"/>
/// y la estimación de R-05. Lector tolerante: ignora lo que no usa; lo ilegible es un rechazo, no una excepción. La tabla de verdad está en
/// el contrato de LGW-ORT-06 §6. El código del cliente (<c>job.customer.code</c>) y el transportista terrestre
/// (<c>sentOrder.transport.carrier</c>) son propuesta a SIL (D-061): se leen como opcionales y funcionan el día que SIL los envíe.
/// </summary>
public static class ServiceOrderSentReader
{
    /// <summary>Estado de un grupo de contenedores vigente.</summary>
    public const string CurrentStatus = "CURRENT";

    /// <summary>Esquema del identificador tributario que XMS envía como RUC.</summary>
    public const string RucScheme = "PE-RUC";

    /// <summary>Tipo del documento de la carta de temperatura.</summary>
    public const string TemperatureLetter = "TEMPERATURE_LETTER";

    /// <summary>Lo que separa los textos que se juntan en las notas.</summary>
    public const string NotesSeparator = " · ";

    /// <summary>Los datos de la orden traducidos al modelo interno, o el error si la foto no se puede leer.</summary>
    public static Result<Ort06OrderData> Read(OrderRequest request, Ort06Options options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        if (request.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return Result<Ort06OrderData>.Failure(Ort06OrderDataReader.Unreadable);
        }

        try
        {
            var photo = data.Deserialize<SentPhoto>(Ort06OrderDataReader.Options);
            return photo?.SentOrder is null || photo.Job is null
                ? Result<Ort06OrderData>.Failure(Ort06OrderDataReader.Unreadable)
                : Result<Ort06OrderData>.Success(Translate(photo.Job, photo.SentOrder, options.Defaults));
        }
        catch (MissingOffsetException ex)
        {
            return Result<Ort06OrderData>.Failure(Ort06OrderDataReader.MissingOffset(ex.Path));
        }
        catch (JsonException)
        {
            return Result<Ort06OrderData>.Failure(Ort06OrderDataReader.Unreadable);
        }
    }

    private static Ort06OrderData Translate(JobPhoto job, OrderPhoto order, Ort06Defaults defaults)
    {
        var groups = (job.ContainerGroups ?? []).Where(IsCurrent).ToList();
        var transport = order.Transport ?? new TransportPhoto();
        var data = new Ort06OrderData
        {
            OperationType = job.OperationType,
            ShipmentType = CodeOf(job.ShipmentType),
            Expedient = job.Code,
            Booking = job.BookingNumber,
            Customer = new Ort06Customer { Code = job.Customer?.Code, Ruc = RucOf(job.Customer) },
            Carrier = CarrierOf(transport.Carrier),
            ServiceType = job.OperationType,
            Unit = order.Service?.UnitCode,
            CostCenter = CodeOf(job.Site),
            Refrigerated = groups.Exists(IsReefer),
            Containers = [.. groups.Select(Line)],
            Places = Places(job, transport),
            Appointments = Appointments(transport.FillingAt, job.CutOff, defaults),
            Notes = Notes(transport.Observations, job.Observations),
            Maritime = Maritime(job),
            Reefer = new Ort06Reefer { TemperatureLetter = HasTemperatureLetter(job.Documents) },
        };
        return WithProduct(data, groups);
    }

    // La categoría de carga es el tipo de producto y el tipo de carga, el producto. Los dos salen del mismo grupo, el primero vigente que
    // trae tipo de producto: ORT-06 admite un solo par por orden. Si falta alguno, la validación rechaza la orden.
    private static Ort06OrderData WithProduct(Ort06OrderData data, List<GroupPhoto> groups)
    {
        if (groups.Find(g => !string.IsNullOrWhiteSpace(g.ProductType?.Code)) is not { ProductType: { } type } group)
        {
            return data;
        }

        return data with
        {
            CargoType = TextNormalizer.Clean(group.Product?.Code),
            CargoTypeName = TextNormalizer.Clean(group.Product?.Name),
            CargoCategory = TextNormalizer.Clean(type.Code),
            CargoCategoryName = TextNormalizer.Clean(type.Name),
        };
    }

    private static string? CodeOf(CodeRef? reference) => reference?.Code;

    private static Ort06Places Places(JobPhoto job, TransportPhoto transport)
    {
        var places = new Ort06Places
        {
            TemporaryDepot = transport.EmptyContainerDepot?.Code,
            TemporaryDepotId = transport.EmptyContainerDepot?.MdmReferenceId,
            FillingPlace = transport.FillingPlace?.Code,
            FillingPlaceId = transport.FillingPlace?.MdmReferenceId,
            Port = CodeOf(job.PortInstitution) ?? CodeOf(job.PortOfLoading),
        };
        return transport.EmptyContainerDepotAddress is { Code: not null } address
            ? WithChosenAddress(places, address, transport.EmptyContainerDepot?.Name)
            : places;
    }

    // Con dirección elegida, el código es el de la dirección, que solo es único dentro de su empresa, y su nombre no dice de qué depósito es
    // (F-053). Por eso el nombre, la dirección y el UBIGEO van aparte, de la foto de SIL. Dirección y UBIGEO van juntos o no van: con la foto
    // incompleta se usa la proyección de MDM entera. La dirección se escribe con la misma función que la proyección.
    private static Ort06Places WithChosenAddress(Ort06Places places, AddressPhoto address, string? depotName)
    {
        var text = MdmPartyLocations.AddressText(new MdmAddress { Line1 = address.AddressLine1, District = address.District });
        var complete = text.Length > 0 && !string.IsNullOrWhiteSpace(address.Ubigeo);
        return places with
        {
            TemporaryDepot = address.Code,
            TemporaryDepotId = address.MdmReferenceId,
            TemporaryDepotName = TextNormalizer.Clean(depotName) ?? (complete ? TextNormalizer.Clean(address.Name) : null),
            TemporaryDepotAddress = complete ? text : null,
            TemporaryDepotUbigeo = complete ? address.Ubigeo!.Trim() : null,
        };
    }

    private static Ort06Maritime Maritime(JobPhoto job) => new()
    {
        ShippingLine = job.Carrier?.Name,
        Vessel = job.Vessel?.Name,
        Voyage = job.Voyage?.Number,
        Etd = job.Sailing,
        PortOfLoading = job.PortOfLoading?.Code,
        PortOfDischarge = job.PortOfDischarge?.Code,
    };

    /// <summary>
    /// Las citas que SIL no trae (D-056): el retiro del vacío, <c>EmptyPickupLead</c> antes del llenado; el ingreso a puerto,
    /// <c>PortEntryLead</c> después, sin pasar del cut-off. Sin llenado no hay nada que estimar.
    /// </summary>
    public static Ort06Appointments Appointments(DateTimeOffset? fillingAt, DateTimeOffset? cutOff, Ort06Defaults defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        if (fillingAt is not { } filling)
        {
            return new Ort06Appointments { CutOff = cutOff };
        }

        var portEntry = filling + defaults.PortEntryLead;
        if (cutOff is { } limit && portEntry > limit)
        {
            portEntry = limit;
        }

        return new Ort06Appointments
        {
            DepotPickup = new Ort06Window { Start = filling - defaults.EmptyPickupLead },
            Filling = new Ort06Window { Start = filling },
            PortEntry = new Ort06Window { Start = portEntry },
            CutOff = cutOff,
        };
    }

    private static bool IsCurrent(GroupPhoto group) =>
        group.Status is null || string.Equals(group.Status, CurrentStatus, StringComparison.OrdinalIgnoreCase);

    private static bool IsReefer(GroupPhoto group) =>
        group.ContainerType?.Code?.Trim() is { Length: > 0 } type && char.ToUpperInvariant(type[0]) == 'R';

    private static Ort06ContainerLine Line(GroupPhoto group)
    {
        var size = group.ContainerSize?.Code?.Trim();
        var type = group.ContainerType?.Code?.Trim();
        var iso = string.IsNullOrEmpty(size) || string.IsNullOrEmpty(type) ? null : (size + type).ToUpperInvariant();
        return new Ort06ContainerLine { IsoType = iso, Quantity = group.ContainerCount };
    }

    // Sin transport.carrier no hay transportista (job.carrier es la naviera): no se envía transportistaDctoIdentidadNumero (D-061).
    private static Ort06Carrier? CarrierOf(PartyPhoto? carrier) =>
        carrier is null ? null : new Ort06Carrier { Code = carrier.Code, Ruc = RucOf(carrier) };

    private static string? RucOf(PartyPhoto? party) =>
        party?.TaxIdentifier is { } tax && string.Equals(tax.Type, RucScheme, StringComparison.OrdinalIgnoreCase) ? tax.Number : null;

    private static string? Notes(params string?[] texts)
    {
        var parts = texts.Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text!.Trim()).ToArray();
        return parts.Length == 0 ? null : string.Join(NotesSeparator, parts);
    }

    private static bool HasTemperatureLetter(IReadOnlyList<DocumentPhoto>? documents) =>
        (documents ?? []).Any(d => string.Equals(d.Type, TemperatureLetter, StringComparison.OrdinalIgnoreCase)
            && (d.Status is null || string.Equals(d.Status, CurrentStatus, StringComparison.OrdinalIgnoreCase)));
}
