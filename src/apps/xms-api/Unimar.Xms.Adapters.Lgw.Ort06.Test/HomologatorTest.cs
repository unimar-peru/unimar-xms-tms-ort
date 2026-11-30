using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>Homologar (RF-XMS-004, CA-XMS-006 y 007): equivalencias de XMS y lugares de MDM; sin equivalencia no se envía y se dice cuál falta.</summary>
public sealed class HomologatorTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static Ort06Homologator Homologator(InMemoryCatalog catalog, Ort06Options? options = null) =>
        new(catalog, catalog, options ?? Samples.Options());

    private static async Task<HomologatedOrder> HomologateAsync(InMemoryCatalog? catalog = null, JsonObject? data = null, Ort06Options? options = null)
    {
        var result = await Homologator(catalog ?? Samples.Catalog(), options).HomologateAsync(Samples.Request(data ?? Samples.Data()), Cancel);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        return HomologatedOrderReader.Read(result.Value)!;
    }

    [Fact]
    public async Task Una_orden_con_todas_las_equivalencias_queda_resuelta_con_los_codigos_de_LOGAWARE()
    {
        var order = await HomologateAsync();

        order.ErpCodigo.Should().Be("SIM-ACC-001");
        order.CargoType.Should().Be(new CodeName("TC-REEFER", "Refrigerada"));
        order.CargoCategory.Should().Be(new CodeName("CAT-AGRO", "Agroindustrial"));
        order.ServiceTypeName.Should().Be("Exportación FCL");
        order.UnitName.Should().Be("Contenedor");
        order.CostCenterCode.Should().Be("CC-CALLAO");
    }

    [Fact]
    public async Task El_nombre_y_la_direccion_de_un_lugar_llegan_exactamente_iguales_en_cada_envio()
    {
        var first = await HomologateAsync();
        var second = await HomologateAsync();

        first.Places.Should().Be(second.Places);
        first.Places.FillingPlace.Name.Should().Be("PLANTA AGRO SUR");
        first.Places.FillingPlace.Address.Should().Be("Km 12 Panamericana Sur, Lurín", "ni se normaliza ni se trunca");
        first.Places.TemporaryDepot.Ubigeo.Should().Be("070101");
        first.Places.TemporaryDepot.ErpCode.Should().Be("DEP01");
    }

    [Fact]
    public async Task Se_consulta_por_lote_una_vez_las_equivalencias_y_una_vez_los_lugares()
    {
        var catalog = Samples.Catalog();

        await HomologateAsync(catalog);

        catalog.EquivalenceQueries.Should().Be(1, "sin N+1");
        catalog.LocationQueries.Should().Be(1);
    }

    [Theory]
    [InlineData(EquivalenceKind.CargoType, "REFRIGERADA", "tipo de carga")]
    [InlineData(EquivalenceKind.CargoCategory, "AGRO", "categoría de carga")]
    [InlineData(EquivalenceKind.ServiceType, "EXPO", "tipo de servicio")]
    [InlineData(EquivalenceKind.Unit, "CONTENEDOR", "unidad")]
    [InlineData(EquivalenceKind.CostCenter, "CALLAO", "centro de costo")]
    public async Task Sin_equivalencia_la_orden_no_se_envia_y_el_rechazo_dice_cual_falta(EquivalenceKind kind, string code, string label)
    {
        var result = await Homologator(Samples.Catalog().Without(kind, code)).HomologateAsync(Samples.Request(Samples.Data()), Cancel);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Message.Should().Contain(label).And.Contain($"«{code}»");
    }

    [Theory]
    [InlineData("DEP-CALLAO-01")]
    [InlineData("PLA-AGRO-01")]
    [InlineData("TER-APM-01")]
    public async Task Un_lugar_no_proyectado_desde_MDM_no_se_envia(string place)
    {
        var result = await Homologator(Samples.Catalog().WithoutPlace(place)).HomologateAsync(Samples.Request(Samples.Data()), Cancel);

        result.Error.Code.Should().Be("ort06.location.missing");
        result.Error.Message.Should().Contain(place).And.Contain("MDM");
    }

    [Fact]
    public async Task Todas_las_faltas_de_equivalencia_se_listan_juntas()
    {
        var catalog = Samples.Catalog().Without(EquivalenceKind.CargoType, "REFRIGERADA").Without(EquivalenceKind.CostCenter, "CALLAO").WithoutPlace("TER-APM-01");

        var result = await Homologator(catalog).HomologateAsync(Samples.Request(Samples.Data()), Cancel);

        result.Error.Message.Should().Contain("tipo de carga").And.Contain("centro de costo").And.Contain("TER-APM-01");
        result.Error.Flatten().Should().HaveCount(3);
        result.Error.Flatten().Select(e => e.Field).Should().BeEquivalentTo("tipoCarga", "centroCosto", "ubicaciones.terminal");
    }

    [Fact]
    public async Task Un_valor_homologado_que_no_cabe_en_LOGAWARE_se_rechaza_y_nunca_se_trunca()
    {
        var catalog = Samples.Catalog().WithEquivalence(EquivalenceKind.CargoType, new Equivalence("REFRIGERADA", "TC", new string('N', 21)))
            .WithPlace(new LocationDetail("PLA-AGRO-01", new string('P', 61), "Dir", "150119", "0", "0", null));

        var result = await Homologator(catalog).HomologateAsync(Samples.Request(Samples.Data()), Cancel);

        result.Error.Code.Should().Be("ort06.contract.length");
        result.Error.Message.Should().Contain("tipo de carga").And.Contain("PLA-AGRO-01");
    }

    [Fact]
    public async Task El_centro_de_costo_acepta_hasta_30_caracteres_de_codigo_y_el_servicio_solo_pesa_por_su_nombre()
    {
        var catalog = Samples.Catalog()
            .WithEquivalence(EquivalenceKind.CostCenter, new Equivalence("CALLAO", new string('C', 30), new string('n', 90)))
            .WithEquivalence(EquivalenceKind.ServiceType, new Equivalence("EXPO", new string('T', 40), "Exportación FCL"));

        var order = await HomologateAsync(catalog);

        order.CostCenterCode.Should().HaveLength(30);
    }

    [Fact]
    public async Task Los_textos_se_normalizan_y_lo_que_SIL_no_trae_toma_el_valor_por_omision()
    {
        var data = Samples.Mutate(d =>
        {
            d.Remove("prioridad");
            d.Remove("valorReferencial");
            d.Remove("tipoServicio");
        });

        var order = await HomologateAsync(data: data);

        order.Booking.Should().Be("BKG 123456", "mayúsculas y recorte (R-11)");
        order.Expedient.Should().Be("EXP-2026-0001");
        order.Notes.Should().Be("Carga delicada");
        order.Priority.Should().Be("BAJA");
        order.CargoValue.Should().Be(1m);
        order.Modality.Should().Be("L");
        order.ServiceTypeName.Should().BeNull();
        order.Contact!.Mobile.Should().Be("999123456", "celular sin guiones");
        order.Contact.Name.Should().Be("Juan Perez");
    }

    [Fact]
    public async Task La_prioridad_de_SIL_se_pasa_a_mayusculas_y_el_valor_se_redondea_a_dos_decimales()
    {
        var order = await HomologateAsync();

        order.Priority.Should().Be("MEDIA");
        order.CargoValue.Should().Be(150000.51m, "redondeo a dos decimales, medio hacia arriba");
    }

    [Fact]
    public async Task El_peso_declarado_manda_y_el_ausente_se_estima_por_tipo_con_marca_de_peso_estimado()
    {
        var order = await HomologateAsync();

        order.Lines.Should().HaveCount(2);
        order.Lines[0].Should().Be(new CargoLine("40RH", 2, 52000.5m, 134.6m));
        order.Lines[1].Should().Be(new CargoLine("20GP", 1, 18000m, 33.2m), "peso estimado de la tabla y capacidad nominal del tipo (R-05)");
        order.WeightEstimated.Should().BeTrue();
    }

    [Fact]
    public async Task Con_todos_los_pesos_declarados_no_hay_marca_de_estimado()
    {
        var data = Samples.Mutate(d => d["contenedores"]![1]!["pesoKg"] = 21000);

        (await HomologateAsync(data: data)).WeightEstimated.Should().BeFalse();
    }

    [Fact]
    public async Task Sin_fin_de_cita_la_ventana_usa_la_tolerancia_configurada()
    {
        var order = await HomologateAsync(options: Samples.Options(o => o.WindowTolerance = TimeSpan.FromMinutes(45)));

        order.Windows.DepotPickup.End.Should().Be(order.Windows.DepotPickup.Start.AddMinutes(45));
        order.Windows.Filling.End.Should().Be(DateTimeOffset.Parse("2026-12-01T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture), "si SIL trae el fin, se respeta");
    }

    [Fact]
    public async Task La_anulacion_no_necesita_homologar_y_pasa_tal_cual()
    {
        var cancel = Samples.Request(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" } }, OrderAction.Cancel);

        var result = await Homologator(Samples.Catalog()).HomologateAsync(cancel, Cancel);

        result.Value.Should().BeSameAs(cancel);
    }

    [Fact]
    public async Task Una_orden_sin_data_legible_se_rechaza()
    {
        var result = await Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(data: null), Cancel);

        result.Error.Code.Should().Be("ort06.data.unreadable");
    }

    [Fact]
    public async Task La_homologacion_rechaza_argumentos_nulos()
    {
        var act = () => Homologator(Samples.Catalog()).HomologateAsync(null!, Cancel);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("a\u0007b ", "ab")]
    [InlineData(" Abc ", "Abc")]
    public void El_normalizador_quita_controles_y_recorta(string? input, string? expected)
    {
        TextNormalizer.Clean(input).Should().Be(expected);
        TextNormalizer.Upper(input).Should().Be(expected?.ToUpperInvariant());
    }

    [Theory]
    [InlineData("999-123 456", "999123456")]
    [InlineData(null, null)]
    public void El_celular_conserva_solo_digitos(string? input, string? expected)
    {
        TextNormalizer.Digits(input).Should().Be(expected);
    }
}
