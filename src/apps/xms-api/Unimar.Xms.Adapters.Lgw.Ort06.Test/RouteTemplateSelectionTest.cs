using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Factory.Impl;
using Unimar.Shells.Net.Factory.Interfaces;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// Selección de la plantilla de tramos con Unimar.Shells.Net.Factory (D-052): exactamente una plantilla; cero es un rechazo previo que
/// nombra el tipo; más de una es una falla de configuración. Y la convención: cada plantilla tiene su regla y su registro.
/// </summary>
public sealed class RouteTemplateSelectionTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddLogawareOrt06Adapter(Samples.Options());
        return services.BuildServiceProvider();
    }

    private static async Task<HomologatedOrder> OrderAsync(Action<JsonObject>? change = null)
    {
        var catalog = Samples.Catalog();
        var result = await new Ort06Homologator(catalog, catalog, Samples.Options()).HomologateAsync(Samples.Request(Samples.Mutate(change ?? (_ => { }))), Cancel);
        return HomologatedOrderReader.Read(result.Value)!;
    }

    [Fact]
    public async Task Exportacion_con_contenedores_elige_la_plantilla_de_embarque_de_contenedores()
    {
        using var provider = Provider();

        var template = new RouteTemplateSelector(provider.GetRequiredService<IFactory>()).Select(await OrderAsync());

        template.IsSuccess.Should().BeTrue();
        template.Value.Should().BeOfType<ExportFclTemplate>();
    }

    [Fact]
    public async Task La_orden_homologada_lleva_el_perfil_de_operacion_que_decide_la_plantilla()
    {
        var order = await OrderAsync(d => d["tipoOperacion"] = " expo ");

        order.Profile.Should().Be(new OperationProfile("EXPO", CargoClass.Containers), "el tipo va en mayúsculas y los contenedores declaran la clase de carga");
    }

    public static TheoryData<string?, CargoClass> UnsupportedProfiles => new()
    {
        { "IMPO", CargoClass.Containers },
        { "CARGA-SUELTA", CargoClass.Unspecified },
        { "EXPO", CargoClass.Unspecified },
        { null, CargoClass.Containers },
    };

    [Theory]
    [MemberData(nameof(UnsupportedProfiles))]
    public async Task Sin_plantilla_para_el_perfil_es_un_rechazo_previo_que_nombra_el_tipo(string? type, CargoClass cargo)
    {
        using var provider = Provider();
        var order = (await OrderAsync()) with { Profile = new OperationProfile(type, cargo) };

        var template = new RouteTemplateSelector(provider.GetRequiredService<IFactory>()).Select(order);

        template.IsFailure.Should().BeTrue();
        template.Error.Code.Should().Be("ort06.operation.unsupported");
        template.Error.Message.Should().Contain($"«{type}»").And.Contain(cargo.ToString());
        template.Error.Field.Should().Be("tipoOperacion");
    }

    [Fact]
    public async Task El_traductor_rechaza_un_tipo_sin_plantilla_antes_de_armar_el_cuerpo()
    {
        using var provider = Provider();
        var homologated = await new Ort06Homologator(Samples.Catalog(), Samples.Catalog(), Samples.Options())
            .HomologateAsync(Samples.Request(Samples.Mutate(d => d["tipoOperacion"] = "IMPO")), Cancel);

        var call = Ort06Translator.Create(provider.GetRequiredService<IFactory>()).Translate(homologated.Value);

        call.IsFailure.Should().BeTrue();
        call.Error.Code.Should().Be("ort06.operation.unsupported");
        call.Error.Message.Should().Contain("IMPO");
    }

    [Fact]
    public void La_validacion_temprana_rechaza_el_mismo_tipo_con_el_mismo_codigo_y_sin_consultar_nada()
    {
        var verdict = new Ort06Validator(Samples.Options()).ValidateModel(Samples.Request(Samples.Mutate(d => d["tipoOperacion"] = "IMPO")));

        verdict.IsFailure.Should().BeTrue();
        verdict.Error.Code.Should().Be("ort06.operation.unsupported");
        verdict.Error.Message.Should().Contain("IMPO");
    }

    [Fact]
    public async Task Dos_reglas_que_se_solapan_son_una_falla_de_configuracion_y_no_un_rechazo_de_la_orden()
    {
        var factory = new Unimar.Shells.Net.Factory.Impl.Factory(
            new FactorySetupProvider([new OverlappingRules()]),
            new FactoryCreator(type => Activator.CreateInstance(type)!));

        var order = await OrderAsync();

        new RouteTemplateSelector(factory).Invoking(selector => selector.Select(order))
            .Should().Throw<InvalidOperationException>().WithMessage("*se solapan*2 plantillas*ExportFclTemplate*AnotherTemplate*");
    }

    [Fact]
    public void Toda_plantilla_de_tramos_tiene_su_regla_en_la_fuente_de_la_Factory_y_su_registro_en_el_modulo()
    {
        var templates = typeof(IRouteTemplate).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IRouteTemplate).IsAssignableFrom(type))
            .ToList();
        var ruled = new Ort06RouteRules().Source().Items.Select(item => item.ImplementationType).ToList();
        using var provider = Provider();

        templates.Should().NotBeEmpty();
        ruled.Should().BeEquivalentTo(templates, "cada IRouteTemplate tiene exactamente una regla en Ort06RouteRules y no hay reglas huérfanas");
        templates.Should().OnlyContain(type => provider.GetService(type) != null, "la Factory pide cada plantilla por su tipo concreto al contenedor");
    }

    public static TheoryData<string?, CargoClass> Profiles => new()
    {
        { "EXPO", CargoClass.Containers },
        { "EXPO", CargoClass.Unspecified },
        { "IMPO", CargoClass.Containers },
        { "IMPO", CargoClass.Unspecified },
        { null, CargoClass.Containers },
        { "expo", CargoClass.Containers },
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task La_guarda_temprana_y_la_Factory_coinciden_en_que_perfiles_atienden(string? type, CargoClass cargo)
    {
        using var provider = Provider();
        var profile = new OperationProfile(type, cargo);
        var order = (await OrderAsync()) with { Profile = profile };

        var selected = provider.GetRequiredService<IFactory>().Create<HomologatedOrder, IRouteTemplate>(order);

        RoutePredicates.IsSupported(profile).Should().Be(selected.Length == 1, "la validación no puede dejar pasar ni bloquear lo que la Factory decide");
    }

    private sealed class OverlappingRules : AbstractFactorySetupSource
    {
        public OverlappingRules()
        {
            For<HomologatedOrder, IRouteTemplate>().Create<ExportFclTemplate>().When(order => RoutePredicates.IsContainerExport(order.Profile));
            For<HomologatedOrder, IRouteTemplate>().Create<AnotherTemplate>().When(order => RoutePredicates.IsContainerExport(order.Profile));
        }
    }

    public sealed class AnotherTemplate : IRouteTemplate
    {
        public RouteLayout Build(HomologatedOrder order) => new([], [], []);
    }
}
