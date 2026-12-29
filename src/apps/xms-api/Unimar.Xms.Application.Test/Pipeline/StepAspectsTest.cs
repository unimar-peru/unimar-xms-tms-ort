using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Aop;
using Unimar.Shells.Net.Aop.Aspects;
using Unimar.Xms.Application.Aop;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using ShellLogger = Unimar.Shells.Net.Aop.Aspects.ILogger;

namespace Unimar.Xms.Application.Test.Pipeline;

/// <summary>D-043: los pasos de la tubería llevan <c>LoggerAspect</c> por proxy y el registro no lleva el contenido de la orden.</summary>
public sealed class StepAspectsTest
{
    private static readonly Type[] StepTypes = [typeof(ValidateStep), typeof(HomologateStep), typeof(PrecheckStep), typeof(TranslateStep), typeof(CallProviderStep)];

    private static ServiceProvider Provider(RecordingAopLogger sink)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddXmsAop();
        services.AddKeyedSingleton<ShellLogger>(typeof(IXmsLogger), sink);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    [Fact]
    public void Todo_paso_declara_LoggerAspect_sin_argumentos_ni_retorno_y_sobre_el_sink_de_XMS()
    {
        foreach (var step in StepTypes)
        {
            var attribute = step.GetMethod(nameof(IPipelineStep.ExecuteAsync))!.GetCustomAttribute<LoggerAspectAttribute>();

            attribute.Should().NotBeNull(step.Name);
            attribute!.Type.Should().Be(typeof(IXmsLogger));
            attribute.LogArguments.Should().BeEmpty("el argumento es la orden: lleva datos personales (ADR-0193)");
            attribute.LogReturn.Should().BeFalse();
            attribute.LogException.Should().BeFalse("la única línea de error la emite el borde (ADR-0096 §2.5)");
        }
    }

    [Fact]
    public void Todo_paso_declara_su_etapa_con_el_mismo_nombre_que_expone_Name()
    {
        foreach (var step in StepTypes)
        {
            var stage = step.GetMethod(nameof(IPipelineStep.ExecuteAsync))!.GetCustomAttribute<StageAspectAttribute>();

            stage.Should().NotBeNull(step.Name);
            stage!.Name.Should().Be(((IPipelineStep)Activator.CreateInstance(step)!).Name);
            stage.DataKey.Should().Be(AdapterAttributes.Stage, "la línea de error del borde lee la etapa de esa clave (ADR-0096)");
        }
    }

    [Fact]
    public async Task Un_paso_fallido_alimenta_las_metricas_de_etapa_de_la_shell()
    {
        // El listener recibe medidas de todo el proceso, también de pruebas que corren a la vez: hace falta una colección concurrente.
        var measurements = new System.Collections.Concurrent.ConcurrentQueue<(string Instrument, string? Stage, string? ErrorType)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == AopMetrics.MeterName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
#pragma warning disable S107 // La firma del callback de MeterListener tiene cuatro parámetros.
        listener.SetMeasurementEventCallback<double>((i, _, tags, _) => measurements.Enqueue((i.Name, Tag(tags, AopMetrics.StageTag), Tag(tags, "error.type"))));
        listener.SetMeasurementEventCallback<long>((i, _, tags, _) => measurements.Enqueue((i.Name, Tag(tags, AopMetrics.StageTag), Tag(tags, "error.type"))));
#pragma warning restore S107
        listener.Start();
        using var provider = Provider(new RecordingAopLogger());
        var homologate = provider.GetServices<IPipelineStep>().ToArray()[1];
        var components = Samples.Components(new ComponentOverrides { Homologator = new AsyncThrowingHomologator() });

        await FluentActions.Awaiting(() => homologate.ExecuteAsync(new PipelineState(Samples.Request()), components, CancellationToken.None))
            .Should().ThrowAsync<TimeoutException>();

        measurements.Should().Contain((AopMetrics.DurationInstrumentName, "homologate", "TimeoutException"));
        measurements.Should().Contain((AopMetrics.FailuresInstrumentName, "homologate", "TimeoutException"));
    }

    private static string? Tag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string key)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == key)
            {
                return tag.Value as string;
            }
        }

        return null;
    }

    [Fact]
    public void Los_pasos_se_registran_con_proxy_transient_porque_Aop_rechaza_los_singleton()
    {
        var services = new ServiceCollection().AddXmsAop();

        services.Where(d => d.ServiceType == typeof(IPipelineStep)).Should().HaveCount(5)
            .And.OnlyContain(d => d.Lifetime == ServiceLifetime.Transient);
        services.AddXmsAop().Count(d => d.ServiceType == typeof(IPipelineStep)).Should().Be(5, "registrar dos veces no duplica");
    }

    [Fact]
    public async Task Ejecutar_un_paso_por_el_proxy_aplica_el_aspecto_y_no_entrega_los_argumentos_al_sink()
    {
        var sink = new RecordingAopLogger();
        using var provider = Provider(sink);
        var step = provider.GetServices<IPipelineStep>().First();

        var state = await step.ExecuteAsync(new PipelineState(Samples.Request()), Samples.Components(), CancellationToken.None);

        state.Finished.Should().BeFalse();
        step.Name.Should().Be("validate");
        sink.Entries.Should().ContainSingle().Which.Should().Be("ValidateStep.ExecuteAsync");
        sink.ArgumentCounts.Should().Equal(0);
        sink.Exits.Should().Be(1);
    }

    [Fact]
    public async Task Una_excepcion_antes_y_despues_del_await_llega_con_su_tipo_original()
    {
        var sink = new RecordingAopLogger();
        using var provider = Provider(sink);
        var steps = provider.GetServices<IPipelineStep>().ToArray();

        // ValidateStep llama al validador de forma síncrona: lanza ANTES del primer await. Desde Aop 1.1.1 (unimar-shells#G-107)
        // el proxy ya no lo envuelve en TargetInvocationException: llega con su tipo original.
        var before = Samples.Components(new ComponentOverrides { Validator = new DelegateValidator(_ => throw new TimeoutException("antes")) });
        await FluentActions.Awaiting(() => steps[0].ExecuteAsync(new PipelineState(Samples.Request()), before, CancellationToken.None))
            .Should().ThrowExactlyAsync<TimeoutException>("el proxy de Aop 1.1.1 relanza la excepción original");
        var runtime = new Unimar.Xms.Application.Adapters.AdapterRuntime(
            new Unimar.Xms.Application.Adapters.AdapterRegistry(Unimar.Xms.Application.Adapters.AdapterCatalog.Registrations),
            [new TestModule(Samples.Eco, before)], Samples.EmptyServices);
        await FluentActions.Awaiting(() => new OrderPipeline(runtime, steps, []).RunAsync(Samples.Request(), CancellationToken.None))
            .Should().ThrowAsync<TimeoutException>("el clasificador de la tubería ve el tipo real");

        // HomologateStep espera al homologador: lanza DESPUÉS de ceder.
        var after = Samples.Components(new ComponentOverrides { Homologator = new AsyncThrowingHomologator() });
        await FluentActions.Awaiting(() => steps[1].ExecuteAsync(new PipelineState(Samples.Request()), after, CancellationToken.None))
            .Should().ThrowAsync<TimeoutException>();
        sink.Exceptions.Should().Be(0, "LogException = false: el aspecto no registra el error, lo hace el borde");
    }

    private sealed class AsyncThrowingHomologator : IOrderHomologator
    {
        public async Task<Unimar.Xms.Domain.Common.Result<Unimar.Xms.Application.Orders.OrderRequest>> HomologateAsync(Unimar.Xms.Application.Orders.OrderRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw new TimeoutException("después");
        }
    }

    private sealed class RecordingAopLogger : ShellLogger
    {
        public List<string> Entries { get; } = [];
        public List<int> ArgumentCounts { get; } = [];
        public int Exits;
        public int Exceptions;

        public void OnEntry(IJoinPoint joinPoint, Argument[] arguments, string requestId)
        {
            Entries.Add($"{joinPoint.TargetType.Name}.{joinPoint.MethodInfo.Name}");
            ArgumentCounts.Add(arguments.Length);
        }

        public void OnExit(IJoinPoint joinPoint, Return @return, string requestId, long duration) => Exits++;
        public void OnExit(IJoinPoint joinPoint, string requestId, long duration) => Exits++;
        public void OnExit(IJoinPoint joinPoint, Return @return, string requestId) => Exits++;
        public void OnExit(IJoinPoint joinPoint, string requestId) => Exits++;
        public void OnException(IJoinPoint joinPoint, string requestId, Exception ex) => Exceptions++;
    }
}
