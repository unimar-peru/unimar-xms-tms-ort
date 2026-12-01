using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Eco.Tst00.Test;

public sealed class EchoAdapterTest
{
    private static OrderRequest Request(string? dataJson, OrderAction action = OrderAction.Upsert) => new(
        new OrderReceipt(
            AdapterCatalog.EchoTest,
            OrderId.Create("ORD-9").Value,
            OrderVersion.Create(4).Value,
            TransactionId.Create("TX-2026-ABCDEFGH").Value,
            null),
        action,
        dataJson is null ? null : JsonDocument.Parse(dataJson).RootElement)
    {
        MessageId = Guid.NewGuid(),
    };

    [Fact]
    public void El_modulo_declara_el_codigo_ECO_TST_00_y_entrega_las_cinco_piezas()
    {
        var module = new EchoAdapterModule();

        module.Code.ToString().Should().Be("ECO-TST-00");
        var components = module.Create(new ServiceCollection().BuildServiceProvider());
        components.Homologator.Should().BeOfType<EchoHomologator>();
        components.Translator.Should().BeOfType<EchoTranslator>();
        components.Session.Should().BeOfType<EchoSession>();
        components.Gateway.Should().BeOfType<EchoGateway>();
        components.Classifier.Should().BeOfType<EchoErrorClassifier>();
    }

    [Fact]
    public void El_modulo_declara_una_llamada_por_orden_con_el_plazo_y_el_tope_de_la_configuracion()
    {
        var settings = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = { ["ECO-TST-00"] = new AdapterSettings { CallTimeout = TimeSpan.FromSeconds(10), OrderTimeout = TimeSpan.FromSeconds(30) } },
        });
        using var provider = new ServiceCollection().AddSingleton(settings).BuildServiceProvider();

        var budget = ((IProviderCallBudgetSource)new EchoAdapterModule()).CallBudget(provider);

        budget.Adapter.Should().Be(AdapterCatalog.EchoTest);
        budget.MaxCallsPerOrder.Should().Be(1);
        budget.Wait.Should().Be(TimeSpan.Zero);
        budget.CallTimeout.Should().Be(TimeSpan.FromSeconds(10));
        budget.OrderTimeout.Should().Be(TimeSpan.FromSeconds(30));
        budget.Effective.Should().Be(TimeSpan.FromSeconds(10), "min(30, 10 × 1)");
    }

    [Fact]
    public void AddEchoAdapter_registra_el_modulo_una_sola_vez()
    {
        var services = new ServiceCollection().AddEchoAdapter().AddEchoAdapter();
        using var provider = services.BuildServiceProvider();

        provider.GetServices<IAdapterModule>().Should().ContainSingle().Which.Code.Should().Be(AdapterCatalog.EchoTest);
    }

    [Fact]
    public async Task La_homologacion_no_cambia_nada()
    {
        var request = Request(null);

        (await new EchoHomologator().HomologateAsync(request, TestContext.Current.CancellationToken)).Value.Should().BeSameAs(request);
        new EchoValidator().Validate(request).Value.Should().BeSameAs(request);
        (await new EchoPrecheck().CheckAsync(request, ProviderSession.None, TestContext.Current.CancellationToken)).Value.Should().BeSameAs(request);
    }

    [Theory]
    [InlineData(null, "Accept")]
    [InlineData("""{"otra":1}""", "Accept")]
    [InlineData("""{"sentOrder":{"echo":{}}}""", "Accept")]
    [InlineData("""{"sentOrder":{"echo":{"mode":"reject"}}}""", "Reject")]
    [InlineData("""{"sentOrder":{"echo":{"mode":"FAIL"}}}""", "Fail")]
    [InlineData("""{"sentOrder":{"echo":{"mode":"unavailable"}}}""", "Unavailable")]
    [InlineData("""{"sentOrder":{"echo":{"mode":"permanent"}}}""", "Permanent")]
    public void El_traductor_lee_el_modo_pedido(string? data, string mode)
    {
        var call = new EchoTranslator().Translate(Request(data));

        call.IsSuccess.Should().BeTrue();
        call.Value.Operation.Should().Be("upsert");
        JsonDocument.Parse(call.Value.Body).RootElement.GetProperty("mode").GetString().Should().Be(mode);
    }

    [Theory]
    [InlineData("""{"sentOrder":{"echo":{"mode":"nope"}}}""")]
    [InlineData("""{"sentOrder":{"echo":{"mode":7}}}""")]
    [InlineData("""{"sentOrder":{"echo":{"mode":"99"}}}""")]
    public void Un_modo_desconocido_se_rechaza_en_la_traduccion(string data)
    {
        new EchoTranslator().Translate(Request(data)).Error.Should().Be(EchoTranslator.UnknownMode);
    }

    [Fact]
    public void La_anulacion_se_traduce_como_cancel()
    {
        new EchoTranslator().Translate(Request(null, OrderAction.Cancel)).Value.Operation.Should().Be("cancel");
    }

    [Fact]
    public async Task El_eco_no_exige_sesion()
    {
        (await new EchoSession().AcquireAsync(CancellationToken.None)).Should().Be(ProviderSession.None);
    }

    [Fact]
    public async Task Aceptar_devuelve_un_numero_de_ORT_de_prueba_derivado_de_la_orden_y_la_version()
    {
        var call = new EchoTranslator().Translate(Request(null)).Value;

        var outcome = await new EchoGateway().SendAsync(call, ProviderSession.None, CancellationToken.None);

        outcome.Should().Be(new OrderAccepted("ECO-ORD-9-4"));
    }

    [Theory]
    [InlineData("reject", typeof(EchoBusinessException), ErrorClass.Business)]
    [InlineData("unavailable", typeof(EchoUnavailableException), ErrorClass.Unavailable)]
    [InlineData("permanent", typeof(EchoPermanentException), ErrorClass.Permanent)]
    [InlineData("fail", typeof(InvalidOperationException), ErrorClass.Unclassified)]
    public async Task Cada_modo_falla_con_su_excepcion_y_el_clasificador_la_reconoce(string mode, Type exception, ErrorClass kind)
    {
        var call = new EchoTranslator().Translate(Request($$$$"""{"sentOrder":{"echo":{"mode":"{{{{mode}}}}"}}}""")).Value;

        var thrown = await Record.ExceptionAsync(() => new EchoGateway().SendAsync(call, ProviderSession.None, CancellationToken.None));

        thrown.Should().BeOfType(exception);
        new EchoErrorClassifier().Classify(thrown!).Should().Be(kind);
    }
}
