using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// La tabla de verdad del traductor ACL de la entrada (contrato de LGW-ORT-06 §6, D-055 y D-056) con el ejemplo del AsyncAPI 0.8.0 de SIL
/// (<c>asyncapi-expediente-sil-001.yaml</c> de <c>unimar-scm</c>) como fixture, fila por fila.
/// </summary>
public sealed class ServiceOrderSentReaderTest
{
    private static JsonObject Fixture() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "service-order-sent-0.8.0.json")))!.AsObject();

    private static Ort06OrderData Read(JsonObject? photo = null, Ort06Options? options = null) =>
        ServiceOrderSentReader.Read(Samples.Request(photo ?? Fixture()), options ?? Samples.Options()).Value;

    [Fact]
    public void Identidad_cliente_y_clasificacion_salen_del_expediente_y_la_orden()
    {
        var data = Read();

        data.OperationType.Should().Be("EXPO");
        data.ServiceType.Should().Be("EXPO");
        data.ShipmentType.Should().Be("FCL");
        data.Expedient.Should().Be("EXP-00012");
        data.Booking.Should().Be("255123456");
        data.Customer!.Ruc.Should().Be("20512345678");
        data.Customer.Code.Should().Be("CLI-000245", "el código del cliente se lee si viene (propuesta a SIL, D-061)");
        data.Customer.Contact.Should().BeNull("el contacto del cliente no está en la foto (D-056)");
        data.Carrier.Should().BeNull("job.carrier es la naviera, no el transportista; el ejemplo no trae transport.carrier");
        data.CostCenter.Should().Be("CALLAO");
        data.Unit.Should().Be("CNT");
        data.CargoCategory.Should().Be("FRUTA");
        data.CargoCategoryName.Should().Be("Fruta fresca");
        data.CargoType.Should().Be("PALTA-HASS");
        data.CargoTypeName.Should().Be("Palta Hass");
        data.Refrigerated.Should().BeTrue();
        data.Priority.Should().BeNull("la prioridad y el valor los pone Defaults (D-016)");
        data.CargoValue.Should().BeNull();
    }

    [Fact]
    public void Los_contenedores_vigentes_van_con_tipo_ISO_tamano_mas_tipo_y_sin_peso_ni_volumen()
    {
        var photo = Fixture();
        var groups = photo["job"]!["containerGroups"]!.AsArray();
        groups.Add(new JsonObject
        {
            ["position"] = 2, ["status"] = "REMOVED", ["containerCount"] = 9,
            ["containerType"] = new JsonObject { ["code"] = "GP" }, ["containerSize"] = new JsonObject { ["code"] = "20" },
        });

        var line = Read(photo).Containers.Should().ContainSingle("el grupo retirado no se manda").Subject;

        line.IsoType.Should().Be("40RH");
        line.Quantity.Should().Be(2);
        line.WeightKg.Should().BeNull("el peso lo estima R-05 por tipo");
        line.VolumeM3.Should().BeNull("el volumen lo estima R-05 por tipo");
    }

    [Fact]
    public void Los_lugares_son_la_direccion_del_deposito_el_lugar_de_llenado_y_la_institucion_portuaria()
    {
        var places = Read().Places!;

        places.TemporaryDepot.Should().Be("DEP-000012-01");
        places.TemporaryDepotName.Should().Be("Depósito Unimar Callao", "el nombre es el del depósito, no el de la dirección (F-053)");
        places.TemporaryDepotAddress.Should().Be("Av. Néstor Gambetta 1265, Ventanilla");
        places.TemporaryDepotUbigeo.Should().Be("070106");
        places.FillingPlace.Should().Be("LL-0007");
        places.Port.Should().Be("PECLL-DPWORLD");
    }

    [Fact]
    public void Sin_direccion_del_deposito_ni_institucion_portuaria_se_usan_el_deposito_y_el_puerto_de_embarque()
    {
        var photo = Fixture();
        photo["sentOrder"]!["transport"]!["emptyContainerDepotAddress"] = null;
        photo["job"]!["portInstitution"] = null;

        var places = Read(photo).Places!;

        places.TemporaryDepot.Should().Be("DEP-000012");
        places.TemporaryDepotName.Should().BeNull("sin dirección elegida, el lugar proyectado ya es el depósito");
        places.TemporaryDepotAddress.Should().BeNull();
        places.Port.Should().Be("PECLL");
    }

    [Fact]
    public void Las_citas_que_SIL_no_trae_se_estiman_desde_el_llenado_y_el_ingreso_no_pasa_del_cut_off()
    {
        var citas = Read().Appointments!;
        var filling = DateTimeOffset.Parse("2026-12-01T08:00:00-05:00", System.Globalization.CultureInfo.InvariantCulture);

        citas.Filling!.Start.Should().Be(filling);
        citas.DepotPickup!.Start.Should().Be(filling.AddHours(-4));
        citas.PortEntry!.Start.Should().Be(filling.AddHours(6));
        citas.CutOff.Should().Be(DateTimeOffset.Parse("2026-12-03T18:00:00-05:00", System.Globalization.CultureInfo.InvariantCulture));

        var tight = ServiceOrderSentReader.Appointments(filling, filling.AddHours(2), new Ort06Defaults());
        tight.PortEntry!.Start.Should().Be(filling.AddHours(2), "el ingreso a puerto se acota al cut-off");
    }

    [Fact]
    public void Notas_datos_maritimos_y_carta_de_temperatura()
    {
        var data = Read();

        data.Notes.Should().Be("Ingresar por la puerta 3. · Carga refrigerada; precinto de la naviera.");
        data.Maritime!.ShippingLine.Should().Be("Seaboard Marine");
        data.Maritime.Vessel.Should().Be("NAVIPAC CALLAO");
        data.Maritime.Voyage.Should().Be("19N");
        data.Maritime.PortOfLoading.Should().Be("PECLL");
        data.Maritime.PortOfDischarge.Should().Be("NLRTM");
        data.Maritime.Etd.Should().NotBeNull();
        data.Reefer!.TemperatureLetter.Should().BeTrue();
        data.Reefer.Temperature.Should().BeNull("la temperatura reefer no está en la foto (D-056)");
    }

    [Fact]
    public void Un_cliente_sin_RUC_peruano_queda_sin_RUC_y_sin_codigo_la_validacion_lo_rechaza()
    {
        var photo = Fixture();
        photo["job"]!["customer"]!["taxIdentifier"] = new JsonObject { ["type"] = "NL-VAT", ["number"] = "NL123", ["countryCode"] = "NL" };
        photo["job"]!["customer"]!.AsObject().Remove("code");

        Read(photo).Customer!.Ruc.Should().BeNull();
        new Ort06Validator(Samples.Options()).Validate(Samples.Request(photo)).Error.Flatten()
            .Should().Contain(e => e.Code == "ort06.field.required" && e.Field == "cliente");
    }

    [Fact]
    public void Un_cliente_sin_codigo_se_identifica_por_su_RUC_y_uno_sin_RUC_por_su_codigo()
    {
        var withoutCode = Fixture();
        withoutCode["job"]!["customer"]!.AsObject().Remove("code");
        var withoutRuc = Fixture();
        withoutRuc["job"]!["customer"]!["taxIdentifier"] = null;

        Read(withoutCode).Customer.Should().Be(new Ort06Customer { Ruc = "20512345678" });
        Read(withoutRuc).Customer.Should().Be(new Ort06Customer { Code = "CLI-000245" });
    }

    [Fact]
    public void El_transportista_terrestre_se_lee_de_transport_carrier_con_codigo_y_RUC_y_no_de_job_carrier()
    {
        var photo = Fixture();
        photo["sentOrder"]!["transport"]!["carrier"] = new JsonObject
        {
            ["code"] = "TRA-0001",
            ["name"] = "Transportes de prueba",
            ["taxIdentifier"] = new JsonObject { ["type"] = "PE-RUC", ["number"] = "20512345671", ["countryCode"] = "PE" },
        };
        var onlyCode = Fixture();
        onlyCode["sentOrder"]!["transport"]!["carrier"] = new JsonObject { ["code"] = "TRA-0002" };

        Read(photo).Carrier.Should().Be(new Ort06Carrier { Code = "TRA-0001", Ruc = "20512345671" });
        Read(onlyCode).Carrier.Should().Be(new Ort06Carrier { Code = "TRA-0002" });
        Read().Maritime!.ShippingLine.Should().Be("Seaboard Marine", "job.carrier sigue siendo la naviera");
    }

    [Fact]
    public void El_ejemplo_de_SIL_pasa_la_validacion_con_los_valores_por_omision_y_deja_el_modelo_interno_como_data()
    {
        // El RUC del ejemplo (20512345678) no cumple el dígito verificador de R-09, pero aquí no se comprueba: ese cliente tiene fila
        // en XMS y viaja el de la fila; cuál comprobar lo sabe la homologación (D-061).
        var photo = Fixture();
        photo["dispatch"]!["senderEmail"] = Unimar.Xms.TestSupport.SilPhoto.SenderEmail;
        var result = new Ort06Validator(Samples.Options(o => o.ContainerSpecs["40RH"] = new ContainerSpec { NominalVolumeM3 = 67.3m, EstimatedWeightKg = 29000m }))
            .Validate(Samples.Request(photo, erp: "OS-00012-01-03"));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        Ort06OrderDataReader.Read(result.Value).Value.Places!.FillingPlace.Should().Be("LL-0007");
    }

    [Fact]
    public void Un_instante_sin_zona_o_una_foto_ilegible_es_un_rechazo_y_no_una_excepcion()
    {
        var photo = Fixture();
        photo["sentOrder"]!["transport"]!["fillingAt"] = "2026-12-01T08:00:00";

        ServiceOrderSentReader.Read(Samples.Request(photo), Samples.Options()).Error.Code.Should().Be(Ort06OrderDataReader.AppointmentOffsetCode);
        ServiceOrderSentReader.Read(Samples.Request(new JsonObject { ["job"] = 7 }), Samples.Options()).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
        ServiceOrderSentReader.Read(Samples.Request(new JsonObject()), Samples.Options()).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
        ServiceOrderSentReader.Read(Samples.Request(data: null), Samples.Options()).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
    }

    [Fact]
    public void Las_opciones_rechazan_desfases_de_citas_nulos_o_de_mas_de_un_dia()
    {
        Samples.Options(o => o.Defaults.EmptyPickupLead = TimeSpan.Zero).Problems().Should().Contain(p => p.Contains("EmptyPickupLead", StringComparison.Ordinal));
        Samples.Options(o => o.Defaults.PortEntryLead = TimeSpan.FromDays(2)).Problems().Should().Contain(p => p.Contains("PortEntryLead", StringComparison.Ordinal));
    }
}
