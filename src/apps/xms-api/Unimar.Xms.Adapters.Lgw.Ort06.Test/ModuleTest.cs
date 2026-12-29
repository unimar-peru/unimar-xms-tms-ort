using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>El módulo del adaptador: apagado por omisión, valida su configuración al encenderse y se registra sin tocar el núcleo.</summary>
public sealed class ModuleTest
{
    private static ServiceProvider Provider(bool enabled, Ort06Options options)
    {
        var catalog = Samples.Catalog();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new AdapterSettingsCatalog(Settings(enabled)));
        services.AddSingleton<IKeyedCircuitBreaker>(new PassThroughBreaker());
        services.AddLogawareOrt06Adapter(options);
        services.AddSingleton<IEquivalenceCatalog>(catalog);
        services.AddSingleton<ILocationDirectory>(catalog);
        services.AddSingleton<IPartyMappings>(catalog);
        return services.BuildServiceProvider();
    }

    private static XmsOptions Settings(bool enabled) => new()
    {
        Adapters = new Dictionary<string, AdapterSettings>(StringComparer.OrdinalIgnoreCase) { ["LGW-ORT-06"] = new() { Enabled = enabled } },
    };

    [Fact]
    public void El_modulo_declara_el_codigo_LGW_ORT_06_y_tiene_fila_en_el_registro()
    {
        var module = new Ort06AdapterModule();

        module.Code.ToString().Should().Be("LGW-ORT-06");
        new AdapterRegistry(AdapterCatalog.Registrations).Require(module.Code).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Apagado_no_pide_credenciales_ni_URL_y_sus_piezas_fallan_con_el_motivo_si_se_usan()
    {
        using var provider = Provider(enabled: false, new Ort06Options());

        var components = new Ort06AdapterModule().Create(provider);

        components.Validator.Invoking(v => v.Validate(Samples.Request(Samples.Data()))).Should().Throw<InvalidOperationException>().WithMessage("*apagado*");
        await components.Homologator.Invoking(h => h.HomologateAsync(Samples.Request(Samples.Data()), CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>();
        await components.Prechecker.Invoking(p => p.CheckAsync(Samples.Request(Samples.Data()), ProviderSession.None, CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>();
        components.Translator.Invoking(t => t.Translate(Samples.Request(Samples.Data()))).Should().Throw<InvalidOperationException>();
        await components.Session.Invoking(s => s.AcquireAsync(CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>();
        await components.Gateway.Invoking(g => g.SendAsync(new ProviderCall("x", "{}"), ProviderSession.None, CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>();
        components.Classifier.Classify(new InvalidOperationException()).Should().Be(ErrorClass.Unclassified);
    }

    [Fact]
    public void Encendido_con_una_configuracion_invalida_falla_al_armarse_sin_incluir_secretos()
    {
        using var provider = Provider(enabled: true, new Ort06Options { BaseUrl = string.Empty });

        var act = () => new Ort06AdapterModule().Create(provider);

        act.Should().Throw<InvalidOperationException>().WithMessage("*LGW-ORT-06*BaseUrl*");
    }

    [Fact]
    public void Encendido_con_una_configuracion_valida_arma_las_siete_piezas()
    {
        var options = Samples.Options(o =>
        {
            o.BaseUrl = "http://localhost:18080/test-api";
            o.LoginUrl = "http://localhost:18080/lms-mobile/api/LoginWebAPI";
            o.Credentials = new LogawareCredentials { UsernameRef = "env:XMS_LGW_USER", PasswordRef = "env:XMS_LGW_PASSWORD", CompanyCodeRef = "env:XMS_LGW_COMPANY" };
        });
        using var provider = Provider(enabled: true, options);

        var components = new Ort06AdapterModule().Create(provider);

        components.Should().NotBeNull();
        components.Validator.Should().BeOfType<Validation.Ort06Validator>();
        components.Homologator.Should().BeOfType<Homologation.Ort06Homologator>();
        components.Prechecker.Should().BeOfType<Ort06Prechecker>();
        components.Translator.Should().BeOfType<Translation.Ort06Translator>();
        components.Session.Should().BeOfType<LogawareSession>();
        components.Gateway.Should().BeOfType<Ort06Gateway>();
        components.Classifier.Should().BeOfType<LogawareErrorClassifier>();
        components.OwnsCircuitBreaker.Should().BeTrue("el circuito mide las llamadas HTTP, no los pasos de la tubería");
    }

    [Fact]
    public void El_alta_registra_el_modulo_y_la_configuracion_sin_duplicarlos()
    {
        var services = new ServiceCollection();
        var options = new Ort06Options();

        services.AddLogawareOrt06Adapter(options);
        services.AddLogawareOrt06Adapter(options);

        services.Where(d => d.ServiceType == typeof(IAdapterModule)).Should().ContainSingle();
        services.BuildServiceProvider().GetRequiredService<Ort06Options>().Should().BeSameAs(options);
        FluentActions.Invoking(() => services.AddLogawareOrt06Adapter(null!)).Should().Throw<ArgumentNullException>();
        _ = typeof(ILogger);
    }

    [Fact]
    public void Las_reglas_de_texto_de_ORT_06_van_antes_que_las_comunes()
    {
        var catalog = LogawareErrorCatalog.With(Ort06ErrorRules.Rules);

        catalog.Match(["La orden ya está planificada"])!.Code.Should().Be(Ort06ErrorRules.AlreadyPlanned);
        catalog.Match(["El cliente no existe"])!.Code.Should().Be(Ort06ErrorRules.CustomerNotFound);
        catalog.Match(["Token vencido"])!.Code.Should().Be("lgw.auth.expired");
    }

    [Fact]
    public void El_modulo_declara_su_presupuesto_de_llamada_con_la_espera_del_limitador_y_el_plazo_HTTP()
    {
        var options = new Ort06Options { RateLimit = { MaxWait = TimeSpan.FromSeconds(12) } };
        using var provider = Provider(enabled: true, options);

        var budget = ((IProviderCallBudgetSource)new Ort06AdapterModule()).CallBudget(provider);

        budget.Adapter.ToString().Should().Be("LGW-ORT-06");
        budget.Wait.Should().Be(TimeSpan.FromSeconds(12));
        budget.WaitKey.Should().Be("Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait");
        budget.CallTimeout.Should().Be(TimeSpan.FromSeconds(30), "el plazo de la llamada es el de AdapterSettings");
        budget.Total.Should().Be(TimeSpan.FromSeconds(42));
        budget.MaxCallsPerOrder.Should().Be(5, "LO-01, CLI-01, PRO-01, ORT-06 y, ante un 401, la renovación (LO-01) y el reenvío de la llamada rechazada");
        budget.OrderTimeout.Should().Be(TimeSpan.FromSeconds(90), "el tope por omisión de la orden (D-035)");
        budget.WorstCasePerOrder.Should().Be(TimeSpan.FromSeconds(210));
        budget.Effective.Should().Be(TimeSpan.FromSeconds(90));
    }
}
