using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Pipeline;

/// <summary>Los pasos nuevos del Incremento 2: validar y verificar con el tercero (RF-XMS-003), y el orden de la tubería de cinco pasos.</summary>
public sealed class ValidationAndPrecheckStepsTest
{
    private static OrderPipeline Pipeline(AdapterComponents components, CountingBreaker? breaker = null)
    {
        var runtime = new AdapterRuntime(
            new AdapterRegistry(AdapterCatalog.Registrations), [new TestModule(Samples.Eco, components)], Samples.EmptyServices);
        return new OrderPipeline(
            runtime,
            ProxiedSteps.Create(),
            [new TelemetryBehavior(), new CircuitBreakerBehavior(breaker ?? new CountingBreaker())]);
    }

    [Fact]
    public void Solo_los_pasos_que_llaman_al_tercero_pasan_por_el_circuit_breaker()
    {
        IPipelineStep[] steps = [new ValidateStep(), new HomologateStep(), new PrecheckStep(), new TranslateStep(), new CallProviderStep()];

        steps.Select(s => s.Name).Should().Equal("validate", "homologate", "precheck", "translate", "call");
        steps.Where(s => s.CallsProvider).Select(s => s.Name).Should().Equal("precheck", "call");
    }

    [Fact]
    public async Task Una_orden_valida_recorre_los_cinco_pasos_y_el_breaker_solo_ve_los_dos_que_llaman()
    {
        var breaker = new CountingBreaker();
        var gateway = new DelegateGateway();
        var prechecker = new DelegatePrecheck();

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Prechecker = prechecker }), breaker).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeOfType<OrderAccepted>();
        prechecker.Checks.Should().Be(1);
        breaker.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Una_validacion_fallida_rechaza_sin_homologar_verificar_ni_llamar()
    {
        var gateway = new DelegateGateway();
        var prechecker = new DelegatePrecheck();
        var validator = new DelegateValidator(_ => Result<OrderRequest>.Failure(new Error("peso.invalid", "El peso debe ser mayor que cero.")));

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Prechecker = prechecker, Validator = validator })).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeEquivalentTo(new OrderRejected("peso.invalid", "El peso debe ser mayor que cero.", RejectionOrigin.XmsValidation));
        gateway.Sent.Should().Be(0);
        prechecker.Checks.Should().Be(0);
    }

    [Fact]
    public async Task Una_validacion_con_varios_errores_los_lleva_todos_en_el_rechazo()
    {
        var summary = new Error("a", "Uno; Dos") { Findings = [new Error("a", "Uno", "x"), new Error("b", "Dos", "y")] };
        var validator = new DelegateValidator(_ => Result<OrderRequest>.Failure(summary));

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Validator = validator })).RunAsync(Samples.Request(), CancellationToken.None);

        var rejected = outcome.Should().BeOfType<OrderRejected>().Subject;
        rejected.Origin.Should().Be(RejectionOrigin.XmsValidation);
        rejected.Errors.Select(e => e.Code).Should().Equal("a", "b");
        rejected.Errors.Select(e => e.Field).Should().Equal("x", "y");
    }

    [Fact]
    public async Task Una_verificacion_fallida_con_el_tercero_rechaza_sin_llamar_a_la_API_principal()
    {
        var gateway = new DelegateGateway();
        var prechecker = new DelegatePrecheck(_ => Result<OrderRequest>.Failure(new Error("customer.not_found", "El cliente no existe.")));

        var outcome = await Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway, Prechecker = prechecker })).RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeEquivalentTo(new OrderRejected("customer.not_found", "El cliente no existe.", RejectionOrigin.Provider));
        gateway.Sent.Should().Be(0);
    }

    [Fact]
    public async Task Un_error_de_la_verificacion_se_clasifica_como_el_de_la_llamada()
    {
        var failing = new ThrowingPrecheck(new TimeoutException("tiempo"));
        var components = Samples.Components(new ComponentOverrides { Prechecker = failing, Classifier = new DelegateClassifier(_ => ErrorClass.Unavailable) });

        var act = () => Pipeline(components).RunAsync(Samples.Request(), CancellationToken.None);

        await act.Should().ThrowAsync<ProviderUnavailableException>();
    }

    [Fact]
    public async Task Un_error_de_negocio_de_la_verificacion_rechaza_y_uno_sin_clasificar_se_relanza()
    {
        var business = Samples.Components(new ComponentOverrides { Prechecker = new ThrowingPrecheck(new InvalidOperationException("x")), Classifier = new DelegateClassifier(_ => ErrorClass.Business) });
        var unclassified = Samples.Components(new ComponentOverrides { Prechecker = new ThrowingPrecheck(new InvalidOperationException("boom")) });

        (await Pipeline(business).RunAsync(Samples.Request(), CancellationToken.None)).Should().BeOfType<OrderRejected>().Which.Code.Should().Be(CallProviderStep.BusinessRejection);
        await FluentActions.Awaiting(() => Pipeline(unclassified).RunAsync(Samples.Request(), CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
    }

    [Fact]
    public async Task Un_fallo_deja_la_etapa_donde_ocurrio_para_la_linea_de_error_del_borde()
    {
        var components = Samples.Components(new ComponentOverrides { Prechecker = new ThrowingPrecheck(new InvalidOperationException("boom")) });

        var error = (await FluentActions.Awaiting(() => Pipeline(components).RunAsync(Samples.Request(), CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>()).Which;

        error.Data[AdapterAttributes.Stage].Should().Be("precheck");
    }

    [Fact]
    public async Task La_etapa_se_marca_una_sola_vez_y_no_se_pisa()
    {
        var gateway = new DelegateGateway(_ => throw new InvalidOperationException("falla en la llamada"));

        var error = (await FluentActions.Awaiting(() => Pipeline(Samples.Components(new ComponentOverrides { Gateway = gateway })).RunAsync(Samples.Request(), CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>()).Which;

        error.Data[AdapterAttributes.Stage].Should().Be("call");
        error.Data.Count.Should().Be(1);
    }

    private sealed class ThrowingPrecheck(Exception error) : IProviderPrecheck
    {
        public Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken) => throw error;
    }
}
