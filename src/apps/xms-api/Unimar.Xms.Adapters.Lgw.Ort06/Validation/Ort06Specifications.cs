using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>
/// Las reglas de validación previa de ORT-06 (R-14, RF-XMS-003) como especificaciones pequeñas y combinables. Las puras corren
/// antes que cualquier consulta; un error no consume la API de LOGAWARE y vuelve a SIL con el motivo (RNF-XMS-06).
/// </summary>
public static class Ort06Specifications
{
    /// <summary>Campo del cliente en los rechazos: su código SIL o, de respaldo, su RUC de SIL (D-061).</summary>
    public const string CustomerField = "cliente";

    /// <summary>Campo del transportista terrestre en los rechazos: su código SIL o, de respaldo, su RUC de SIL (D-061).</summary>
    public const string CarrierField = "transportista";

    private const string PortOfLoadingField = "maritimo.pol";

    /// <summary>La especificación completa de la acción pedida.</summary>
    public static Specification<Ort06Candidate> For(OrderAction action) => action == OrderAction.Cancel ? Cancellation : Upsert;

    /// <summary>
    /// Alta y reenvío completo: todo lo obligatorio, las citas coherentes y el cliente identificado (código o RUC de SIL). Que el documento
    /// sea un RUC válido lo comprueba la homologación, que es quien sabe si viaja el de su mapeo en XMS o el de SIL (D-061).
    /// </summary>
    public static Specification<Ort06Candidate> Upsert { get; } = Order
        .And(OrderScheduleSpecifications.Schedule)
        .And(ContactMail);

    /// <summary>
    /// Anulación «C»: lo que hace falta para armar la misma orden del alta, que LOGAWARE pide íntegra, y un correo de contacto. El orden de
    /// las citas no se mira: la orden ya se aceptó y unas citas que hoy no servirían para un alta no impiden anularla.
    /// </summary>
    public static Specification<Ort06Candidate> Cancellation { get; } = Order
        .And(OrderScheduleSpecifications.Present)
        .And(ContactMail)
        .And(Specification<Ort06Candidate>.Rule(
            c => c.Data.CancelReason is null || c.Data.CancelReason.Length <= Ort06Limits.Notes,
            new Error("ort06.cancel.reason.length", $"El motivo de anulación excede {Ort06Limits.Notes} caracteres.")));

    // Lo común al alta y a la anulación: lo que hace falta para armar la orden entera.
    private static Specification<Ort06Candidate> Order => Identity
        .And(Customer)
        .And(Carrier)
        .And(Operation)
        .And(Customs)
        .And(Catalogs)
        .And(Texts)
        .And(Refrigeration)
        .And(OrderCargoSpecifications.Lines)
        .And(Places);

    // LOGAWARE rechaza con un 400 el alta y la anulación sin correo de contacto: se rechaza aquí, sin gastar cupo. El motivo no cita el
    // correo recibido (S-34).
    private static Specification<Ort06Candidate> ContactMail => Specification<Ort06Candidate>.From(candidate =>
    {
        var (request, data, options) = candidate;
        if (!options.RequireContactMail || HeaderContact.Of(data, request.SenderEmail, options.DefaultContact)?.Mail is not null)
        {
            return [];
        }

        var who = request.Action == OrderAction.Cancel ? "anula" : "transfirió";
        return [new Error("ort06.contact.mail.missing", $"El usuario que {who} la orden no tiene un correo válido registrado.", "contacto.correo")];
    });

    private static Specification<Ort06Candidate> Identity => Specification<Ort06Candidate>.From(candidate =>
    {
        var erp = candidate.Request.Receipt.ErpCodigo?.Value;
        if (string.IsNullOrWhiteSpace(erp))
        {
            return [new Error("ort06.erp.missing", "Falta el erpCodigo (N.° de solicitud): es la clave de la orden en LOGAWARE.", "erpCodigo")];
        }

        return erp.Length > Ort06Limits.ErpCodigo
            ? [new Error("ort06.erp.length", $"El erpCodigo excede {Ort06Limits.ErpCodigo} caracteres.", "erpCodigo")]
            : [];
    });

    // clienteDctoIdentidadNumero es obligatorio en ORT-06: hace falta su RUC de SIL
    // o, si tiene mapeo en XMS, su código; que el código tenga fila lo sabe la homologación (D-061). Cada dato mide lo que su columna en la
    // tabla de mapeo.
    private static Specification<Ort06Candidate> Customer => Specification<Ort06Candidate>.From(candidate =>
    {
        var customer = candidate.Data.Customer;
        var errors = new List<Error>();
        if (PartyKey.Of(customer?.Code, customer?.Ruc) is null)
        {
            errors.Add(new Error("ort06.field.required", "Falta el RUC del cliente: SIL debe enviar su identificador tributario de tipo PE-RUC o, si el cliente tiene mapeo en XMS, su código.", CustomerField));
        }

        Limit(errors, customer?.Code, new FieldLimit("cliente.codigo", Ort06Limits.SilCode));
        Limit(errors, customer?.Ruc, new FieldLimit("cliente.ruc", Ort06Limits.SilTaxId));
        return errors;
    });

    // El transportista es opcional; si SIL lo envía, debe poder mapearse: con su código o su RUC (D-061).
    private static Specification<Ort06Candidate> Carrier => Specification<Ort06Candidate>.From(candidate =>
    {
        if (candidate.Data.Carrier is not { } carrier)
        {
            return [];
        }

        var errors = new List<Error>();
        if (PartyKey.Of(carrier.Code, carrier.Ruc) is null)
        {
            errors.Add(new Error("ort06.field.required", "El transportista llegó sin código ni RUC (identificador tributario PE-RUC): no se puede mapear.", CarrierField));
        }

        Limit(errors, carrier.Code, new FieldLimit("transportista.codigo", Ort06Limits.SilCode));
        Limit(errors, carrier.Ruc, new FieldLimit("transportista.ruc", Ort06Limits.SilTaxId));
        return errors;
    });

    // Guarda temprana: rechaza antes de consultar nada lo que ninguna plantilla de tramos atiende (D-052). Usa los mismos
    // predicados que la Factory (RoutePredicates); sin líneas de carga, el rechazo lo da la regla de carga, no esta.
    private static Specification<Ort06Candidate> Operation => Specification<Ort06Candidate>.From(candidate =>
    {
        var profile = HomologatedOrderBuilder.ProfileOf(candidate.Data);
        var hasCargo = profile.Cargo != CargoClass.Unspecified;
        return !hasCargo || RoutePredicates.IsSupported(profile) ? [] : [RouteTemplateSelector.Unsupported(profile)];
    });

    // Como un tipo de contenedor sin ficha: LOGAWARE rechaza la orden sin su aduana, así que se rechaza aquí, sin gastar la llamada y
    // diciendo qué falta configurar. Una operación que ninguna plantilla atiende ya la rechaza la regla anterior.
    private static Specification<Ort06Candidate> Customs => Specification<Ort06Candidate>.From(candidate =>
    {
        var (data, options) = (candidate.Data, candidate.Options);
        var port = data.Maritime?.PortOfLoading;
        var errors = new List<Error>();
        if (options.AdditionalDataToSend.Contains(AdditionalDataKeys.CustomsOffice) && options.CustomsOfficeOf(port) is null)
        {
            errors.Add(string.IsNullOrWhiteSpace(port)
                ? new Error("ort06.field.required", "Falta el puerto de embarque: de él sale el código de aduana.", PortOfLoadingField)
                : new Error("ort06.customs.office.missing", $"No hay código de aduana configurado para el puerto de embarque «{QuotedValue.Of(port)}».", PortOfLoadingField));
        }

        if (options.AdditionalDataToSend.Contains(AdditionalDataKeys.CustomsRegime)
            && RoutePredicates.IsSupported(HomologatedOrderBuilder.ProfileOf(data))
            && options.CustomsRegimeOf(data.OperationType) is null)
        {
            errors.Add(new Error("ort06.customs.regime.missing", $"No hay régimen aduanero configurado para el tipo de operación «{QuotedValue.Of(data.OperationType)}».", "tipoOperacion"));
        }

        return errors;
    });

    // Solo aplica con carga refrigerada: una temperatura que no es número no se manda en `temperatura` ni se descarta en silencio.
    private static Specification<Ort06Candidate> Refrigeration => Specification<Ort06Candidate>.Rule(
        c => c.Data.Refrigerated is not true || c.Data.Reefer?.Temperature is null || Ort06Temperature.TryParse(c.Data.Reefer.Temperature, out _),
        new Error("ort06.reefer.temperature.invalid", "La temperatura de la carga refrigerada debe ser un número en °C con hasta dos decimales.", "reefer.temperatura"));

    private static Specification<Ort06Candidate> Catalogs => Specification<Ort06Candidate>.From(candidate =>
    {
        var data = candidate.Data;
        var errors = new List<Error>();
        Require(errors, data.CargoType, "tipoCarga");
        Require(errors, data.CargoCategory, "categoriaCarga");
        Require(errors, data.CostCenter, "centroCosto");
        if (data.Priority is { } priority && priority.ToUpperInvariant() is not ("ALTA" or "MEDIA" or "BAJA"))
        {
            errors.Add(new Error("ort06.priority.invalid", "La prioridad debe ser ALTA, MEDIA o BAJA.", "prioridad"));
        }

        if (data.CargoValue is { } value && (value < 1m || value > Ort06Limits.CargoValue))
        {
            errors.Add(new Error("ort06.value.range", "El valor referencial de la carga debe estar entre 1 y 999999999.99 PEN."));
        }

        return errors;
    });

    private static Specification<Ort06Candidate> Places => Specification<Ort06Candidate>.From(candidate =>
    {
        var errors = new List<Error>();
        Require(errors, candidate.Data.Places?.TemporaryDepot, "ubicaciones.depositoTemporal");
        Require(errors, candidate.Data.Places?.FillingPlace, "ubicaciones.planta");
        Require(errors, candidate.Data.Places?.Port, "ubicaciones.terminal");
        return errors;
    });

    private static Specification<Ort06Candidate> Texts => Specification<Ort06Candidate>.From(candidate =>
    {
        var data = candidate.Data;
        var errors = new List<Error>();
        foreach (var (name, value) in SilCodes(data))
        {
            Limit(errors, value, new FieldLimit(name, Ort06Limits.SilCode));
        }

        Limit(errors, data.Places?.TemporaryDepotName, new FieldLimit("ubicaciones.depositoTemporalNombre", HomologationLimits.PlaceName));
        Limit(errors, data.Places?.TemporaryDepotAddress, new FieldLimit("ubicaciones.depositoTemporalDireccion", HomologationLimits.PlaceAddress));
        Limit(errors, data.Places?.TemporaryDepotUbigeo, new FieldLimit("ubicaciones.depositoTemporalUbigeo", HomologationLimits.PlaceUbigeo));
        Limit(errors, data.Booking, new FieldLimit("booking", Ort06Limits.Reference));
        Limit(errors, data.Expedient, new FieldLimit("expediente", Ort06Limits.Reference));
        Limit(errors, data.Notes, new FieldLimit("notas", Ort06Limits.Notes));
        Limit(errors, data.Customer?.Contact?.Name, new FieldLimit("cliente.contacto.nombre", Ort06Limits.ContactShort));
        Limit(errors, data.Customer?.Contact?.Mobile, new FieldLimit("cliente.contacto.celular", Ort06Limits.ContactShort));
        Limit(errors, data.Customer?.Contact?.Mail, new FieldLimit("cliente.contacto.correo", Ort06Limits.ContactMail));
        // Solo se mide lo que viaja: un dato que no se envía no puede rechazar la orden.
        foreach (var (_, name, value) in AdditionalTexts(data).Where(text => candidate.Options.AdditionalDataToSend.Contains(text.Key)))
        {
            Limit(errors, value, new FieldLimit(name, Ort06Limits.AdditionalData));
        }

        return errors;
    });

    private static IEnumerable<(string Field, string? Value)> SilCodes(Input.Ort06OrderData data)
    {
        yield return ("tipoCarga", data.CargoType);
        yield return ("categoriaCarga", data.CargoCategory);
        yield return ("centroCosto", data.CostCenter);
        yield return ("tipoServicio", data.ServiceType);
        yield return ("unidad", data.Unit);
        yield return ("ubicaciones.depositoTemporal", data.Places?.TemporaryDepot);
        yield return ("ubicaciones.planta", data.Places?.FillingPlace);
        yield return ("ubicaciones.terminal", data.Places?.Port);
    }

    private static IEnumerable<(string Key, string Field, string? Value)> AdditionalTexts(Input.Ort06OrderData data)
    {
        yield return (AdditionalDataKeys.ShippingLine, "maritimo.naviera", data.Maritime?.ShippingLine);
        yield return (AdditionalDataKeys.Vessel, "maritimo.nave", data.Maritime?.Vessel);
        yield return (AdditionalDataKeys.Voyage, "maritimo.viaje", data.Maritime?.Voyage);
        yield return (AdditionalDataKeys.PortOfLoading, PortOfLoadingField, data.Maritime?.PortOfLoading);
        yield return (AdditionalDataKeys.PortOfDischarge, "maritimo.pod", data.Maritime?.PortOfDischarge);
        yield return (AdditionalDataKeys.DepotAppointment, "maritimo.citaDeposito", data.Maritime?.DepotAppointmentNumber);
        yield return (AdditionalDataKeys.PortAppointment, "maritimo.citaPuerto", data.Maritime?.PortAppointmentNumber);
        yield return (AdditionalDataKeys.Temperature, "reefer.temperatura", data.Reefer?.Temperature);
        yield return (AdditionalDataKeys.Ventilation, "reefer.ventilacion", data.Reefer?.Ventilation);
    }

    internal static void Require(List<Error> errors, string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new Error("ort06.field.required", $"Falta el dato obligatorio «{field}».", field));
        }
    }

    private static void Limit(List<Error> errors, string? value, FieldLimit limit)
    {
        if (value is not null && value.Trim().Length > limit.Max)
        {
            errors.Add(new Error("ort06.field.length", $"«{limit.Field}» excede {limit.Max} caracteres.", limit.Field));
        }
    }

    private sealed record FieldLimit(string Field, int Max);
}
