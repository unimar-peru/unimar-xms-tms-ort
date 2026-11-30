using FluentAssertions;
using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Common.Test;

public sealed class SpecificationTest
{
    private static readonly Error Positive = new("n.positive", "Debe ser positivo.");
    private static readonly Error Even = new("n.even", "Debe ser par.");

    private static Specification<int> IsPositive => Specification<int>.Rule(n => n > 0, Positive);

    private static Specification<int> IsEven => Specification<int>.Rule(n => n % 2 == 0, Even);

    [Fact]
    public void Una_regla_satisfecha_no_devuelve_errores()
    {
        IsPositive.Check(4).Should().BeEmpty();
        IsPositive.IsSatisfiedBy(4).Should().BeTrue();
    }

    [Fact]
    public void Una_regla_incumplida_devuelve_su_error()
    {
        IsPositive.Check(-1).Should().ContainSingle().Which.Should().Be(Positive);
        IsPositive.IsSatisfiedBy(-1).Should().BeFalse();
    }

    [Fact]
    public void And_acumula_los_errores_de_las_dos_reglas()
    {
        IsPositive.And(IsEven).Check(-3).Should().Equal(Positive, Even);
    }

    [Fact]
    public void Then_no_evalua_la_siguiente_si_la_primera_falla()
    {
        var evaluated = false;
        var next = Specification<int>.From(_ =>
        {
            evaluated = true;
            return [];
        });

        IsPositive.Then(next).Check(-1).Should().ContainSingle();
        evaluated.Should().BeFalse("la regla cara no corre si la barata ya falló");
        IsPositive.Then(next).Check(1).Should().BeEmpty();
        evaluated.Should().BeTrue();
    }

    [Fact]
    public void Validate_devuelve_el_candidato_si_pasa_y_un_solo_error_resumido_si_no()
    {
        IsPositive.And(IsEven).Validate(2).Value.Should().Be(2);

        var failed = IsPositive.And(IsEven).Validate(-3);

        failed.IsFailure.Should().BeTrue();
        failed.Error.Code.Should().Be("n.positive", "el código es el del primer hallazgo");
        failed.Error.Message.Should().Be("Debe ser positivo.; Debe ser par.");
    }

    [Fact]
    public void El_resumen_conserva_cada_hallazgo_con_su_campo_y_el_orden()
    {
        var errors = new[] { new Error("a", "A", "uno"), new Error("b", "B", "dos"), new Error("c", "C") };

        var summary = ErrorSummary.Combine(errors);

        summary.Code.Should().Be("a");
        summary.Field.Should().Be("uno");
        summary.Flatten().Should().Equal(errors);
    }

    [Fact]
    public void Un_solo_error_se_resume_tal_cual_y_sin_errores_no_hay_resumen()
    {
        ErrorSummary.Combine([Positive]).Should().Be(Positive);
        FluentActions.Invoking(() => ErrorSummary.Combine([])).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ErrorSummary.Combine(null!)).Should().Throw<ArgumentNullException>();
    }
}
