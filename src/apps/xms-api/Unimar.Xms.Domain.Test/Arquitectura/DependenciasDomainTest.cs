using System.Reflection;
using FluentAssertions;
using Unimar.Shells.Net.Ddd;

namespace Unimar.Xms.Domain.Test.Arquitectura;

public sealed class DependenciasDomainTest
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Unimar.Xms.Application", "Unimar.Xms.Infrastructure", "Unimar.Xms.Presentation",
        "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Confluent.Kafka", "System.Net.Http",
        "Serilog", "OpenTelemetry", "Polly", "MediatR", "Unimar.Shells",
    ];

    // Única shell permitida (ADR-0247 §2.4.1, ADR-0171 §2.1): las clases base de los Value Objects.
    private const string AllowedShell = "Unimar.Shells.Net.Ddd";

    [Fact]
    public void Domain_no_referencia_infraestructura_kafka_ef_ni_http()
    {
        var referencias = DomainAssembly.Reference
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        foreach (var prefijo in ForbiddenPrefixes)
        {
            referencias.Should().NotContain(
                nombre => nombre.StartsWith(prefijo, StringComparison.Ordinal) && nombre != AllowedShell,
                "el dominio no depende de {0} (ADR-0041)",
                prefijo);
        }
    }

    [Fact]
    public void Domain_solo_referencia_de_la_familia_Unimar_Shells_la_shell_Ddd()
    {
        var shells = DomainAssembly.Reference
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(nombre => nombre.StartsWith("Unimar.Shells", StringComparison.Ordinal));

        shells.Should().BeEquivalentTo([AllowedShell], "los Value Objects heredan de la shell Ddd y de ninguna otra");
    }

    [Fact]
    public void Todo_tipo_publico_de_Domain_vive_bajo_el_espacio_de_nombres_Unimar_Xms_Domain()
    {
        var fuera = DomainAssembly.Reference
            .GetExportedTypes()
            .Where(t => t.Namespace is null || !t.Namespace.StartsWith("Unimar.Xms.Domain", StringComparison.Ordinal));

        fuera.Should().BeEmpty();
    }

    [Fact]
    public void Todo_Value_Object_hereda_de_la_shell_es_sellado_y_con_constructor_privado()
    {
        var valueObjects = DomainAssembly.Reference
            .GetExportedTypes()
            .Where(t => IsSubclassOfValueObject(t))
            .ToList();

        valueObjects.Should().NotBeEmpty("el dominio tiene Value Objects (ADR-0247 §2.4.1, comprobación A5)");
        valueObjects.Where(t => !t.IsSealed).Should().BeEmpty("el VO concreto es sealed");
        valueObjects.Where(t => t.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
            .Should().BeEmpty("el VO concreto tiene el constructor privado y se crea con su fábrica");
    }

    // Comprobación A6 de ADR-0247 §3.1: ningún VO artesanal (IEquatable<T> o Equals propio sin heredar de la shell). Cada
    // excepción lleva su razón: no son atributos de un agregado, son valores de error o cargas de entrada.
    private static readonly Dictionary<string, string> AllowedValueTypes = new()
    {
        ["Error"] = "valor de error del Result propio (ADR-0041 §B), no un atributo de un agregado",
        ["AdapterSelector"] = "filtro de consulta por sistema, familia o adaptador, no un atributo de un agregado",
        ["OrderReceipt"] = "carga de entrada de la correlación (record posicional), no un atributo de un agregado",
    };

    [Fact]
    public void Ningun_tipo_de_Domain_es_un_Value_Object_artesanal()
    {
        var artesanales = DomainAssembly.Reference
            .GetExportedTypes()
            .Where(t => !IsSubclassOfValueObject(t) && !AllowedValueTypes.ContainsKey(t.Name))
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEquatable<>))
                || t.GetMethod(nameof(object.Equals), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, [typeof(object)]) is not null)
            .Select(t => t.Name);

        artesanales.Should().BeEmpty("un VO sin la shell queda fuera de su mecanismo (ADR-0247 §2.4.1, comprobación A6)");
    }

    private static bool IsSubclassOfValueObject(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ValueObject<>))
            {
                return true;
            }
        }

        return false;
    }
}
