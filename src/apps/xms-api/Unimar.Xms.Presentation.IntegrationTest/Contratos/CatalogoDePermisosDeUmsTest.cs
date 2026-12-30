using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Unimar.Xms.Presentation.IntegrationTest.Arquitectura;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Security;

namespace Unimar.Xms.Presentation.IntegrationTest.Contratos;

/// <summary>
/// Prueba de deriva (unimar_arch#ADR-0290 D2.4 b): <c>ums/xms-suite.json</c>, el catálogo que carga UMS, declara el sistema de XMS y
/// exactamente los permisos que exigen sus rutas. Si dejan de coincidir, UMS no arranca con la entrada de SIL (ADR-0308 D3.4) o XMS responde 403.
/// </summary>
public sealed class CatalogoDePermisosDeUmsTest(XmsApiFactory factory) : IClassFixture<XmsApiFactory>
{
    [Fact]
    public async Task El_manifiesto_declara_el_sistema_y_justo_los_permisos_que_exigen_las_rutas()
    {
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(SolutionLayout.RootDirectory(), "ums", "xms-suite.json"), TestContext.Current.CancellationToken));

        var required = await PermissionsRequiredByRoutesAsync();

        required.Should().NotBeEmpty("la anulación exige un permiso");
        DeclaredPermissions(manifest.RootElement).Should().BeEquivalentTo(required);
        manifest.RootElement.GetProperty("suite").GetProperty("code").GetString()
            .Should().Be(factory.Services.GetRequiredService<IOptions<ServiceClientsSettings>>().Value.SystemSuite);
    }

    // Se leen de las políticas de las rutas del host, no de la constante: es lo que de verdad se valida.
    private async Task<IReadOnlyCollection<string>> PermissionsRequiredByRoutesAsync()
    {
        var policies = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        var names = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>())
            .Select(data => data.Policy)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var policy = await policies.GetPolicyAsync(name);
            permissions.UnionWith(policy!.Requirements.OfType<ServiceCallerRequirement>().Select(requirement => requirement.Permission));
        }

        return permissions;
    }

    // UMS compone el permiso como «recurso.acción» en minúsculas.
    private static List<string> DeclaredPermissions(JsonElement manifest) =>
        [.. from module in manifest.GetProperty("modules").EnumerateArray()
            from resource in module.GetProperty("domainResources").EnumerateArray()
            from action in resource.GetProperty("actions").EnumerateArray()
            select $"{resource.GetProperty("code").GetString()}.{action.GetString()}".ToLowerInvariant()];
}
