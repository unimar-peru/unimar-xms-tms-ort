using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

namespace Unimar.Xms.Presentation.IntegrationTest.Contratos;

/// <summary>
/// Prueba de deriva (D-057): el acuse que XMS serializa y el contrato que publica (<c>docs/02-diseno/asyncapi-acuse-tms-xms-001.yaml</c>)
/// dicen lo mismo: topic, <c>ce_type</c>, resultados y campos del cuerpo. Si uno cambia sin el otro, falla.
/// </summary>
public sealed class AcuseAsyncApiDriftTest
{
    private static IConfiguration Contract() => new ConfigurationBuilder()
        .AddYamlFile(Path.GetFullPath(Path.Combine(SolutionLayout.RootDirectory(), "..", "..", "..", "docs", "02-diseno", "asyncapi-acuse-tms-xms-001.yaml")), optional: false)
        .Build();

    private static IEnumerable<string> List(IConfiguration contract, string key) =>
        contract.GetSection(key).GetChildren().Select(child => child.Value!);

    [Fact]
    public void El_topic_y_los_ce_type_son_los_del_contrato()
    {
        var contract = Contract();

        contract["channels:xmsTmsOrderEvent:address"].Should().Be(TmsOrderAcknowledgementContract.Topic);
        List(contract, "components:schemas:CloudEventsHeaders:properties:ce_type:enum").Should().BeEquivalentTo(
            TmsOrderAcknowledgementContract.AcceptedType, TmsOrderAcknowledgementContract.RejectedType,
            TmsOrderAcknowledgementContract.FailedType, TmsOrderAcknowledgementContract.CancelledType);
        contract["components:schemas:CloudEventsHeaders:properties:ce_source:const"].Should().Be("xms");
    }

    [Fact]
    public void Los_campos_del_cuerpo_y_los_resultados_son_los_del_contrato()
    {
        var contract = Contract();
        var schema = "components:schemas:TmsOrderAcknowledgement";
        var acknowledgement = new TmsOrderFailed { DispatchId = Guid.NewGuid(), TargetSystem = new TmsOrderTarget("LOGAWARE_TMS", Guid.NewGuid()), OccurredAt = DateTimeOffset.UnixEpoch };
        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(acknowledgement, IntegrationMessageRegistry.SerializerOptions));

        var fields = serialized.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        fields.Should().BeEquivalentTo(contract.GetSection($"{schema}:properties").GetChildren().Select(c => c.Key));
        fields.Should().BeEquivalentTo(List(contract, $"{schema}:required"), "el cuerpo viaja completo, sin omitir nulos");
        contract.GetSection($"{schema}:properties:targetSystem:properties").GetChildren().Select(c => c.Key)
            .Should().BeEquivalentTo(serialized.RootElement.GetProperty("targetSystem").EnumerateObject().Select(p => p.Name));
        List(contract, $"{schema}:properties:result:enum").Should().BeEquivalentTo(
            TmsOrderResults.Accepted, TmsOrderResults.Rejected, TmsOrderResults.Failed, TmsOrderResults.Cancelled);
        contract[$"{schema}:properties:schemaVersion:const"].Should().Be(TmsOrderAcknowledgementContract.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        contract[$"{schema}:properties:reason:maxLength"].Should().Be("500");
        contract[$"{schema}:properties:reasonCode:maxLength"].Should().Be("60");
        contract[$"{schema}:properties:externalReference:maxLength"].Should().Be("60");
    }
}
