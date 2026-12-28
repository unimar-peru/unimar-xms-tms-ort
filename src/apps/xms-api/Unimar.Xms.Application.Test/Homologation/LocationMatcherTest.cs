using FluentAssertions;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Application.Test.Homologation;

/// <summary>
/// La regla de búsqueda de un lugar (D-011): por su id de MDM; sin id, por su código solo si no hay duda de la empresa. Nunca puede salir la
/// dirección de otra empresa por compartir el código.
/// </summary>
public sealed class LocationMatcherTest
{
    private const string Code = "0000001";

    private static readonly Guid CompanyA = Guid.NewGuid();
    private static readonly Guid CompanyB = Guid.NewGuid();

    private static LocationDetail Detail(string name, string? erp = null) => new(Code, name, $"Dirección de {name}", "150101", "0", "0", erp);

    private static ReferencedLocation Projected(Guid owner, string name, bool active = true) => new(Guid.NewGuid(), owner, active, Detail(name));

    private static CodedLocation Coded(string name, bool active = true, string? erp = null) => new(active, Detail(name, erp));

    [Fact]
    public void Con_id_gana_el_lugar_con_ese_id_aunque_el_codigo_sea_de_otra_empresa_en_la_tabla_por_codigo()
    {
        var a = Projected(CompanyA, "A");
        var b = Projected(CompanyB, "B");

        LocationMatcher.Match(new(Code, a.ReferenceId), [a, b], Coded("B")).Detail.Should().Be(a.Detail);
        LocationMatcher.Match(new(Code, b.ReferenceId), [a, b], Coded("B")).Detail.Should().Be(b.Detail);
    }

    [Fact]
    public void Un_id_sin_proyectar_con_un_codigo_que_es_de_otro_lugar_de_MDM_no_se_resuelve()
    {
        var match = LocationMatcher.Match(new(Code, Guid.NewGuid()), [Projected(CompanyB, "B")], Coded("B"));

        match.Should().Be(new LocationMatch(LocationOutcome.CodeOfAnotherPlace));
    }

    [Fact]
    public void Un_lugar_dado_de_baja_no_se_resuelve_por_su_codigo_con_el_vigente_de_otra_empresa()
    {
        var closed = Projected(CompanyA, "A", active: false);

        LocationMatcher.Match(new(Code, closed.ReferenceId), [closed, Projected(CompanyB, "B")], Coded("B"))
            .Should().Be(new LocationMatch(LocationOutcome.Missing));
    }

    [Fact]
    public void Un_lugar_que_solo_tiene_codigo_se_resuelve_por_el_con_id_y_sin_id()
    {
        var seeded = Coded("Terminal", erp: "TER01");

        LocationMatcher.Match(new(Code, Guid.NewGuid()), [], seeded).Should().Be(new LocationMatch(LocationOutcome.Found, seeded.Detail));
        LocationMatcher.Match(new(Code), [], seeded).Should().Be(new LocationMatch(LocationOutcome.Found, seeded.Detail));
        LocationMatcher.Match(new(Code), [], Coded("Terminal", active: false)).Outcome.Should().Be(LocationOutcome.Missing);
        LocationMatcher.Match(new(Code), [], null).Outcome.Should().Be(LocationOutcome.Missing);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sin_id_un_codigo_de_varias_empresas_es_ambiguo_aunque_solo_uno_este_vigente(bool bothActive)
    {
        var match = LocationMatcher.Match(new(Code), [Projected(CompanyA, "A", bothActive), Projected(CompanyB, "B")], Coded("B"));

        match.Should().Be(new LocationMatch(LocationOutcome.Ambiguous));
    }

    [Fact]
    public void Sin_id_dos_lugares_de_la_misma_empresa_con_el_mismo_codigo_no_son_ambiguos()
    {
        var match = LocationMatcher.Match(new(Code), [Projected(CompanyA, "Local"), Projected(CompanyA, "Planta")], Coded("Planta"));

        match.Detail!.Name.Should().Be("Planta", "como hasta ahora, gana el último que proyectó la empresa");
    }

    [Fact]
    public void El_codigo_ERP_acompana_al_id_solo_si_el_codigo_es_de_una_empresa()
    {
        var a = Projected(CompanyA, "A");

        LocationMatcher.Match(new(Code, a.ReferenceId), [a], Coded("A", erp: "ERP-1")).Detail.Should().Be(Detail("A", "ERP-1"));
        LocationMatcher.Match(new(Code, a.ReferenceId), [a, Projected(CompanyB, "B")], Coded("B", erp: "ERP-1")).Detail!.ErpCode
            .Should().BeNull("se carga por código y no se sabe de cuál de las dos es");
    }
}
