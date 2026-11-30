using FluentAssertions;

namespace Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

/// <summary>
/// Reglas de Clean Architecture (ADR-0041) leídas de los .csproj: la dependencia solo apunta hacia adentro, el dominio solo
/// tiene la shell Ddd, y la convención de nombres es <c>Unimar.Xms.*</c>.
/// </summary>
public sealed class CapasTest
{
    private static readonly string[] Domain = ["Unimar.Xms.Domain"];
    private const string DomainPackage = "Unimar.Shells.Net.Ddd";
    private static readonly string[] Application = ["Unimar.Xms.Application"];
    private static readonly string[] Infrastructure = ["Unimar.Xms.Infrastructure"];

    private static readonly string[] ForbiddenInApplication =
        ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Confluent.Kafka", "Serilog", "OpenTelemetry", "Polly"];

    private static IReadOnlyDictionary<string, ProjectInfo> ByName() =>
        SolutionLayout.Projects().ToDictionary(p => p.Name);

    [Fact]
    public void La_solucion_tiene_las_cuatro_capas_y_una_prueba_por_capa()
    {
        var names = ByName().Keys;

        names.Should().Contain([
            "Unimar.Xms.Domain", "Unimar.Xms.Application", "Unimar.Xms.Infrastructure", "Unimar.Xms.Presentation",
            "Unimar.Xms.Domain.Test", "Unimar.Xms.Application.Test", "Unimar.Xms.Infrastructure.Test",
            "Unimar.Xms.Infrastructure.IntegrationTest", "Unimar.Xms.Presentation.IntegrationTest",
            "Unimar.Xms.Migrator", "Unimar.Xms.Migrator.Test", "Unimar.Xms.Adapters.Eco.Tst00", "Unimar.Xms.Adapters.Eco.Tst00.Test",
            "Unimar.Xms.Adapters.Common", "Unimar.Xms.Adapters.Common.Test", "Unimar.Xms.Adapters.Lgw", "Unimar.Xms.Adapters.Lgw.Test",
            "Unimar.Xms.Adapters.Lgw.Ort06", "Unimar.Xms.Adapters.Lgw.Ort06.Test", "Unimar.Xms.Simulators.Logaware", "Unimar.Xms.Simulators.Logaware.Test",
            "Unimar.Xms.Tools.DlqReplay", "Unimar.Xms.Tools.DlqReplay.Test", "Unimar.Xms.Tools.DlqReplay.IntegrationTest",
        ]);
    }

    [Fact]
    public void Todo_proyecto_sigue_la_convencion_de_nombres_Unimar_Xms()
    {
        ByName().Keys.Should().OnlyContain(name => name.StartsWith("Unimar.Xms.", StringComparison.Ordinal));
    }

    [Fact]
    public void Domain_no_referencia_proyectos_y_su_unico_paquete_es_la_shell_Ddd()
    {
        var domain = ByName()["Unimar.Xms.Domain"];

        domain.ProjectReferences.Should().BeEmpty();
        domain.PackageReferences.Should().BeEquivalentTo(
            [DomainPackage],
            "los Value Objects heredan de Unimar.Shells.Net.Ddd (ADR-0247 §2.4.1) y nada más entra al dominio (ADR-0041)");
    }

    [Fact]
    public void Application_solo_depende_de_Domain_y_sin_tecnologia()
    {
        var application = ByName()["Unimar.Xms.Application"];

        application.ProjectReferences.Should().BeEquivalentTo(Domain);
        foreach (var forbidden in ForbiddenInApplication)
        {
            application.PackageReferences.Should().NotContain(p => p.StartsWith(forbidden, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Infrastructure_solo_depende_de_Application()
    {
        ByName()["Unimar.Xms.Infrastructure"].ProjectReferences.Should().BeEquivalentTo(Application);
    }

    [Fact]
    public void Presentation_es_la_raiz_de_composicion_y_ninguna_capa_interna_la_referencia()
    {
        var all = ByName();

        var adapters = all.Keys.Where(AdapterProjectConvention.IsAdapterProject).ToList();
        all["Unimar.Xms.Presentation"].ProjectReferences.Should().BeSubsetOf([.. Application, .. Infrastructure, .. adapters]);
        var internas = all.Values.Where(p => p.Name is "Unimar.Xms.Domain" or "Unimar.Xms.Application" or "Unimar.Xms.Infrastructure");
        internas.Should().OnlyContain(p => !p.ProjectReferences.Contains("Unimar.Xms.Presentation"));
    }

    [Fact]
    public void Las_piezas_comunes_dependen_en_cadena_hacia_Application_y_ninguna_capa_interna_las_conoce()
    {
        var all = ByName();

        all["Unimar.Xms.Adapters.Common"].ProjectReferences.Should().BeEquivalentTo(Application);
        all["Unimar.Xms.Adapters.Lgw"].ProjectReferences.Should().BeEquivalentTo("Unimar.Xms.Adapters.Common");
        var internas = all.Values.Where(p => p.Name is "Unimar.Xms.Domain" or "Unimar.Xms.Application" or "Unimar.Xms.Infrastructure");
        internas.SelectMany(p => p.ProjectReferences).Should().NotContain("Unimar.Xms.Adapters.Common", "Unimar.Xms.Adapters.Lgw");
    }

    [Fact]
    public void Un_adaptador_depende_de_un_solo_proyecto_Application_o_la_pieza_comun_de_su_sistema_y_ninguna_capa_interna_lo_conoce()
    {
        var all = ByName();
        var adapters = all.Values.Where(p => AdapterProjectConvention.IsAdapterProject(p.Name)).ToList();

        adapters.Should().NotBeEmpty();
        foreach (var adapter in adapters)
        {
            var system = adapter.Name.Split('.')[3];
            var shared = $"Unimar.Xms.Adapters.{system}";
            var expected = all.ContainsKey(shared) ? shared : Application[0];
            adapter.ProjectReferences.Should().Equal([expected], "{0} se apoya en los puertos del núcleo, directamente o por la pieza común de su sistema, no en infraestructura", adapter.Name);
        }

        var internas = all.Values.Where(p => p.Name is "Unimar.Xms.Domain" or "Unimar.Xms.Application" or "Unimar.Xms.Infrastructure");
        internas.SelectMany(p => p.ProjectReferences).Should().NotContain(adapters.Select(a => a.Name));
    }

    [Fact]
    public void Los_adaptadores_y_sus_piezas_comunes_no_traen_tecnologia_de_infraestructura()
    {
        string[] forbidden = ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Confluent.Kafka", "Serilog", "OpenTelemetry", "Polly", "Unimar.Shells.Net.Messaging.Kafka", "Unimar.Shells.Net.Messaging.Outbox"];
        var pieces = ByName().Values.Where(p => p.Name.StartsWith("Unimar.Xms.Adapters.", StringComparison.Ordinal)
            && !p.Name.EndsWith(".Test", StringComparison.Ordinal));

        foreach (var piece in pieces)
        {
            foreach (var package in forbidden)
            {
                piece.PackageReferences.Should().NotContain(p => p.StartsWith(package, StringComparison.Ordinal), "{0} no importa {1}: eso vive en Infrastructure", piece.Name, package);
            }
        }
    }

    [Fact]
    public void El_simulador_de_LOGAWARE_no_depende_de_ninguna_capa_y_solo_lo_usan_las_pruebas()
    {
        var all = ByName();

        all["Unimar.Xms.Simulators.Logaware"].ProjectReferences.Should().BeEmpty("es una herramienta de prueba autónoma");
        var users = all.Values.Where(p => p.ProjectReferences.Contains("Unimar.Xms.Simulators.Logaware")).Select(p => p.Name).ToList();
        users.Should().OnlyContain(name => name.EndsWith(".Test", StringComparison.Ordinal) || name.EndsWith(".IntegrationTest", StringComparison.Ordinal),
            "el simulador no entra al producto");
    }

    [Fact]
    public void El_migrador_depende_solo_de_Infrastructure_y_no_conoce_Presentation()
    {
        ByName()["Unimar.Xms.Migrator"].ProjectReferences.Should().BeEquivalentTo(Infrastructure);
    }

    [Fact]
    public void La_herramienta_de_repeticion_depende_solo_de_Application_y_ninguna_otra_capa_ni_proyecto_de_produccion_la_conoce()
    {
        var all = ByName();

        all["Unimar.Xms.Tools.DlqReplay"].ProjectReferences.Should().BeEquivalentTo(Application, "usa AdapterCode y los nombres de la DLQ; no toca Infrastructure ni Presentation");
        var production = all.Values.Where(p => !p.Name.EndsWith(".Test", StringComparison.Ordinal) && !p.Name.EndsWith(".IntegrationTest", StringComparison.Ordinal));
        production.SelectMany(p => p.ProjectReferences).Should().NotContain("Unimar.Xms.Tools.DlqReplay", "es una herramienta de operación, no entra al producto");
        var users = all.Values.Where(p => p.ProjectReferences.Contains("Unimar.Xms.Tools.DlqReplay")).Select(p => p.Name);
        users.Should().OnlyContain(name => name.EndsWith(".Test", StringComparison.Ordinal) || name.EndsWith(".IntegrationTest", StringComparison.Ordinal));
    }

    [Fact]
    public void El_nucleo_no_contiene_ningun_tipo_ni_espacio_de_nombres_de_LOGAWARE()
    {
        var assemblies = new[] { Unimar.Xms.Domain.DomainAssembly.Reference, Unimar.Xms.Application.ApplicationAssembly.Reference, Unimar.Xms.Infrastructure.InfrastructureAssembly.Reference };
        var names = assemblies
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => new[] { t.Name, t.Namespace ?? string.Empty })
            .Where(name => name.Contains("Logaware", StringComparison.OrdinalIgnoreCase) || name.Contains("Lgw", StringComparison.OrdinalIgnoreCase));

        names.Should().BeEmpty("lo propio de LOGAWARE vive en Unimar.Xms.Adapters.Lgw.*, nunca en el núcleo (plan de implementación)");
    }

    [Fact]
    public void Cada_proyecto_de_prueba_referencia_solo_el_proyecto_que_prueba()
    {
        var tests = ByName().Values.Where(p => p.Name.EndsWith(".Test", StringComparison.Ordinal)
            || p.Name.EndsWith(".IntegrationTest", StringComparison.Ordinal));

        foreach (var test in tests)
        {
            var tested = test.Name[..test.Name.LastIndexOf('.')];
            test.ProjectReferences.Should().Contain(tested, "{0} prueba su proyecto", test.Name);
            test.ProjectReferences.Should().BeSubsetOf([tested, "Unimar.Xms.Simulators.Logaware", "Unimar.Xms.Tools.DlqReplay"], "{0} prueba una sola capa; a lo sumo usa el simulador de LOGAWARE como doble de prueba y la herramienta de repetición de la cola de errores en su E2E", test.Name);
        }
    }

    [Fact]
    public void Ninguna_capa_interna_referencia_a_otra_hacia_afuera()
    {
        var all = ByName();

        all["Unimar.Xms.Domain"].ProjectReferences.Should().NotIntersectWith([.. Application, .. Infrastructure]);
        all["Unimar.Xms.Application"].ProjectReferences.Should().NotIntersectWith(Infrastructure);
    }
}
