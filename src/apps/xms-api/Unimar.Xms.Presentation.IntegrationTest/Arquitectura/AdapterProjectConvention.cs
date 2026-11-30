using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

/// <summary>
/// Convención del catálogo: el proyecto de un adaptador es <c>Unimar.Xms.Adapters.&lt;Sis&gt;.&lt;Fam&gt;&lt;NN&gt;</c>
/// (<c>Unimar.Xms.Adapters.Lgw.Ort06</c> es <c>LGW-ORT-06</c>). Los proyectos de un solo segmento tras <c>Adapters</c>
/// (<c>Common</c>, <c>Lgw</c>) son piezas comunes, no adaptadores.
/// </summary>
internal static class AdapterProjectConvention
{
    private const string Prefix = "Unimar.Xms.Adapters.";
    private const int NumberLength = 2;

    public static bool IsAdapterProject(string projectName) =>
        projectName.StartsWith(Prefix, StringComparison.Ordinal)
        && !projectName.EndsWith(".Test", StringComparison.Ordinal)
        && !projectName.EndsWith(".IntegrationTest", StringComparison.Ordinal)
        && projectName[Prefix.Length..].Split('.').Length == 2;

    /// <summary>El código que el nombre del proyecto declara; falla si el nombre no sigue la convención.</summary>
    public static Domain.Common.Result<AdapterCode> CodeOf(string projectName)
    {
        var parts = projectName[Prefix.Length..].Split('.');
        var familyAndNumber = parts[1];
        var family = familyAndNumber[..Math.Max(0, familyAndNumber.Length - NumberLength)];
        var number = familyAndNumber[Math.Max(0, familyAndNumber.Length - NumberLength)..];
        return AdapterCode.Create($"{parts[0].ToUpperInvariant()}-{family.ToUpperInvariant()}-{number}");
    }
}
