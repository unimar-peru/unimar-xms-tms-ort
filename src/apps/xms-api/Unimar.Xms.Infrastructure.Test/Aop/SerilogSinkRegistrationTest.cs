using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Unimar.Shells.Net.Aop.Aspects;
using Unimar.Shells.Net.Aop.DI;
using Unimar.Xms.Application.Aop;
using Unimar.Shells.Net.Aop.Aspects.Logger.Serilog;

namespace Unimar.Xms.Infrastructure.Test.Aop;

[CollectionDefinition(nameof(SerilogGlobalCollection), DisableParallelization = true)]
public sealed class SerilogGlobalCollection;

/// <summary>D-044 / ADR-0193 (SerilogLogger de la shell 1.1.0 sobre el logger del host): el registro por aspecto lleva tipo, método y duración, nunca el contenido de los argumentos.</summary>
[Collection(nameof(SerilogGlobalCollection))]
public sealed class SerilogSinkRegistrationTest
{
    private const string Secret = "20100412447-DNI-45678912";

    public interface IProbe
    {
        Task<string> RunAsync(string secret);
    }

    public sealed class Probe : IProbe
    {
        [LoggerAspect(Type = typeof(IXmsLogger), LogDuration = true, LogException = false, LogArguments = [])]
        public Task<string> RunAsync(string secret) => Task.FromResult(secret);
    }

    private sealed class Capture : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    [Fact]
    public async Task El_sink_de_la_shell_registra_la_llamada_sin_el_valor_del_argumento()
    {
        var capture = new Capture();
        var previous = Log.Logger;
        // El logger estático NO debe usarse (preserveStaticLogger): se deja uno que falla la prueba si recibe algo.
        var stray = new Capture();
        Log.Logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(stray).CreateLogger();
        try
        {
            var services = new ServiceCollection();
            services.AddSingleton<Serilog.ILogger>(new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(capture).CreateLogger());
            services.AddAop();
            services.AddKeyedTransient<Unimar.Shells.Net.Aop.Aspects.ILogger, SerilogLogger>(typeof(IXmsLogger));
            services.AddAopProxy<IProbe, Probe>(ServiceLifetime.Transient);
            using var provider = services.BuildServiceProvider();

            var result = await provider.GetRequiredService<IProbe>().RunAsync(Secret);

            result.Should().Be(Secret);
            stray.Events.Should().BeEmpty("el sink escribe por el logger del host, no por el estático");
            capture.Events.Should().NotBeEmpty();
            capture.Events.Select(e => e.RenderMessage()).Should().Contain(m => m.Contains("Probe", StringComparison.Ordinal));
            capture.Events.Should().AllSatisfy(e =>
            {
                e.RenderMessage().Should().NotContain(Secret);
                e.Properties.Values.Select(v => v.ToString()).Should().NotContain(v => v.Contains(Secret, StringComparison.Ordinal));
            });
        }
        finally
        {
            Log.Logger = previous;
        }
    }
}
