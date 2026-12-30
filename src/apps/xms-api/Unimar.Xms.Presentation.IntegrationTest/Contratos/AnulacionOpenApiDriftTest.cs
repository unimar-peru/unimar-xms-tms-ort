using System.Reflection;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Unimar.Xms.Presentation.Endpoints.Tms;
using Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

namespace Unimar.Xms.Presentation.IntegrationTest.Contratos;

/// <summary>Prueba de deriva (D-058): el endpoint de anulación y <c>docs/02-diseno/openapi-anulacion-tms-xms-001.yaml</c> dicen lo mismo.</summary>
public sealed class AnulacionOpenApiDriftTest
{
    private const string Operation = "paths:/api/v1/tms/order-cancellations:post";

    private static IConfiguration Contract() => new ConfigurationBuilder()
        .AddYamlFile(Path.GetFullPath(Path.Combine(SolutionLayout.RootDirectory(), "..", "..", "..", "docs", "02-diseno", "openapi-anulacion-tms-xms-001.yaml")), optional: false)
        .Build();

    private static IEnumerable<string> JsonNames(Type type) =>
        type.GetProperties().Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name);

    [Fact]
    public void La_ruta_la_cabecera_y_las_respuestas_son_las_del_contrato()
    {
        var contract = Contract();

        contract.GetSection("paths").GetChildren().Select(c => c.Key).Should().ContainSingle().Which.Should().Be(OrderCancellationEndpoints.Path);
        contract[$"{Operation}:parameters:0:name"].Should().Be(OrderCancellationEndpoints.IdempotencyKeyHeader);
        contract.GetSection($"{Operation}:responses").GetChildren().Select(c => c.Key).Should().BeEquivalentTo("200", "400", "401", "403", "409", "422", "503");
        contract[$"{Operation}:responses:503:headers:Retry-After:schema:type"].Should().Be("integer");
        contract["security:0:umsClientToken:0"].Should().Be(Security.ServiceAuthentication.TmsOrderCancelPermission);
    }

    [Fact]
    public void El_cuerpo_de_la_peticion_y_el_de_la_respuesta_son_los_del_contrato()
    {
        var contract = Contract();

        contract.GetSection("components:schemas:CancellationReply:properties").GetChildren().Select(c => c.Key)
            .Should().BeEquivalentTo(JsonNames(typeof(OrderCancellationEndpoints.CancellationReply)));
        contract.GetSection("components:schemas:CancellationRequest:properties").GetChildren().Select(c => c.Key)
            .Should().Contain(JsonNames(typeof(OrderCancellationEndpoints.CancellationBody)));
        contract.GetSection("components:schemas:CancellationRequest:required").GetChildren().Select(c => c.Value)
            .Should().BeEquivalentTo("dispatchId", "serviceOrderCode", "action");
        contract["components:schemas:CancellationRequest:properties:senderEmail:type:1"].Should().Be("null", "el correo de quien anula es opcional");
        contract["components:schemas:CancellationRequest:properties:action:const"].Should().Be(OrderCancellationEndpoints.CancelAction);
    }
}
