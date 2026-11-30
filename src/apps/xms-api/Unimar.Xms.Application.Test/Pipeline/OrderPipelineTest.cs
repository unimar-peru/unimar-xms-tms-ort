using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Pipeline;

public sealed class OrderPipelineTest
{
    private static readonly IServiceProvider Services = Samples.EmptyServices;

    private static OrderPipeline Pipeline(AdapterComponents components, CountingBreaker? breaker = null, AdapterCode? code = null)
    {
        var runtime = new AdapterRuntime(
            new AdapterRegistry(AdapterCatalog.Registrations), [new TestModule(code ?? Samples.Eco, components)], Services);
        return new OrderPipeline(
            runtime,
            [new HomologateStep(), new TranslateStep(), new CallProviderStep()],
            [new TelemetryBehavior(), new CircuitBreakerBehavior(breaker ?? new CountingBreaker())]);
    }

    [Fact]
    public async Task Una_orden_valida_recorre_los_tres_pasos_y_se_acepta()
    {
        var gateway = new DelegateGateway();

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway })).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeOfType<OrderAccepted>().Which.OrtNumber.Should().Be("ORT-1");
        gateway.Sent.Should().Be(1);
    }

    [Fact]
    public async Task Un_fallo_de_homologacion_rechaza_con_el_dato_que_falta_sin_llamar_al_tercero()
    {
        var gateway = new DelegateGateway();
        var homologator = new DelegateHomologator(_ => Result<OrderRequest>.Failure(new Error("ubigeo.missing", "Falta el UBIGEO.")));

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Homologator = homologator })).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeEquivalentTo(new OrderRejected("ubigeo.missing", "Falta el UBIGEO.", RejectionOrigin.XmsHomologation));
        gateway.Sent.Should().Be(0);
    }

    [Fact]
    public async Task Un_fallo_de_traduccion_rechaza_sin_llamar_al_tercero()
    {
        var gateway = new DelegateGateway();
        var translator = new DelegateTranslator(_ => Result<ProviderCall>.Failure(new Error("contract.invalid", "Contrato inválido.")));

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Translator = translator })).RunAsync(Samples.Request(), CancellationToken.None);

        var rejected = outcome.Should().BeOfType<OrderRejected>().Subject;
        rejected.Code.Should().Be("contract.invalid");
        rejected.Origin.Should().Be(RejectionOrigin.XmsValidation);
        gateway.Sent.Should().Be(0);
    }

    [Fact]
    public async Task La_homologacion_puede_reemplazar_la_solicitud_que_ve_el_traductor()
    {
        OrderRequest? seen = null;
        var changed = Samples.Request(version: 9);
        var homologator = new DelegateHomologator(_ => Result<OrderRequest>.Success(changed));
        var translator = new DelegateTranslator(request =>
        {
            seen = request;
            return Result<ProviderCall>.Success(new ProviderCall("op", "{}"));
        });

        await Pipeline(Samples.Components(new ComponentOverrides { Homologator = homologator, Translator = translator })).RunAsync(Samples.Request(), CancellationToken.None);

        seen.Should().BeSameAs(changed);
    }

    [Fact]
    public async Task El_circuit_breaker_solo_protege_el_paso_que_llama_al_tercero()
    {
        var breaker = new CountingBreaker();

        await Pipeline(Samples.Components(), breaker).RunAsync(Samples.Request(), CancellationToken.None);

        breaker.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Si_el_adaptador_protege_sus_llamadas_HTTP_la_tuberia_no_cuenta_sus_pasos_en_el_breaker()
    {
        var breaker = new CountingBreaker { Open = true };
        var gateway = new DelegateGateway();
        var components = Samples.Components(new ComponentOverrides { Gateway = gateway }) with { OwnsCircuitBreaker = true };

        var outcome = await Pipeline(components, breaker).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeOfType<OrderAccepted>();
        breaker.Calls.Should().Be(0, "un paso no es una llamada HTTP: contarlo diluye la proporción de fallos");
        gateway.Sent.Should().Be(1);
    }

    [Fact]
    public async Task Con_el_circuito_abierto_la_llamada_no_se_intenta_y_el_fallo_es_de_infraestructura()
    {
        var gateway = new DelegateGateway();

        var run = () => Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway }), new CountingBreaker { Open = true }).RunAsync(Samples.Request(), CancellationToken.None);

        await run.Should().ThrowAsync<CircuitOpenException>();
        gateway.Sent.Should().Be(0);
    }

    private static OrderPipeline FailingWith(ErrorClass kind) =>
        Pipeline(Samples.Components(new ComponentOverrides
        {
            Gateway = new DelegateGateway(_ => Task.FromException<IOrderOutcome>(new InvalidOperationException("boom"))),
            Classifier = new DelegateClassifier(_ => kind),
        }));

    [Fact]
    public async Task Un_error_de_negocio_del_tercero_rechaza_la_orden_sin_reintento()
    {
        var outcome = await FailingWith(ErrorClass.Business).RunAsync(Samples.Request(), CancellationToken.None);

        var rejected = outcome.Should().BeOfType<OrderRejected>().Subject;
        rejected.Code.Should().Be(CallProviderStep.BusinessRejection);
        rejected.Origin.Should().Be(RejectionOrigin.Provider);
    }

    [Fact]
    public async Task Un_error_de_disponibilidad_se_relanza_como_fallo_de_infraestructura()
    {
        var run = () => FailingWith(ErrorClass.Unavailable).RunAsync(Samples.Request(), CancellationToken.None);

        (await run.Should().ThrowAsync<ProviderUnavailableException>()).Which.Adapter.Should().Be(Samples.Eco);
    }

    [Fact]
    public async Task Un_error_permanente_se_relanza_para_ir_directo_a_la_DLQ()
    {
        var run = () => FailingWith(ErrorClass.Permanent).RunAsync(Samples.Request(), CancellationToken.None);

        await run.Should().ThrowAsync<PermanentOrderException>();
    }

    [Fact]
    public async Task Un_error_sin_clasificar_se_relanza_tal_cual_como_fallo_de_la_orden()
    {
        var run = () => FailingWith(ErrorClass.Unclassified).RunAsync(Samples.Request(), CancellationToken.None);

        await run.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
    }

    [Fact]
    public async Task La_cancelacion_no_se_clasifica_se_propaga()
    {
        var gateway = new DelegateGateway(_ => Task.FromException<IOrderOutcome>(new OperationCanceledException()));
        var classifier = new DelegateClassifier(_ => ErrorClass.Business);

        var run = () => Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Classifier = classifier })).RunAsync(Samples.Request(), CancellationToken.None);

        await run.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Una_orden_para_un_adaptador_sin_modulo_es_permanente()
    {
        var request = Samples.Request(adapter: AdapterCode.Parse("LGW-ORT-06"));

        var run = () => Pipeline(Samples.Components()).RunAsync(request, CancellationToken.None);

        await run.Should().ThrowAsync<PermanentOrderException>().WithMessage("*LGW-ORT-06*");
    }

    [Fact]
    public async Task Un_paso_de_llamada_sin_traduccion_previa_es_un_error_de_programacion()
    {
        var step = new CallProviderStep();

        var run = () => step.ExecuteAsync(new PipelineState(Samples.Request()), Samples.Components(), CancellationToken.None);

        await run.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void Los_pasos_se_nombran_para_la_traza()
    {
        new IPipelineStep[] { new HomologateStep(), new TranslateStep(), new CallProviderStep() }
            .Select(step => step.Name).Should().Equal("homologate", "translate", "call");
    }
}
