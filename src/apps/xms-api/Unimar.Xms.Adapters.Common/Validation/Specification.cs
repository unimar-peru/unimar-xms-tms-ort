using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Common.Validation;

/// <summary>
/// Especificación (patrón Specification): una regla pequeña sobre un candidato que devuelve todos los errores que encuentra.
/// Se combinan con <see cref="And"/> (acumula) y <see cref="Then"/> (la siguiente solo corre si esta pasa). Así las reglas
/// baratas y puras corren antes que las que consultan algo, y el rechazo lista todo lo que falta, no solo lo primero.
/// </summary>
/// <typeparam name="T">Candidato que se evalúa.</typeparam>
public abstract class Specification<T>
{
    /// <summary>Regla de un solo error: se cumple si <paramref name="satisfied"/> da verdadero.</summary>
    public static Specification<T> Rule(Func<T, bool> satisfied, Error error) =>
        new DelegateSpecification<T>(candidate => satisfied(candidate) ? [] : [error]);

    /// <summary>Regla que decide sus propios errores (por ejemplo, uno por cada línea inválida).</summary>
    public static Specification<T> From(Func<T, IReadOnlyList<Error>> check) => new DelegateSpecification<T>(check);

    /// <summary>Todos los errores del candidato; vacío si lo satisface.</summary>
    public abstract IReadOnlyList<Error> Check(T candidate);

    /// <summary>Si el candidato satisface la especificación.</summary>
    public bool IsSatisfiedBy(T candidate) => Check(candidate).Count == 0;

    /// <summary>Esta y <paramref name="other"/>; los errores de ambas se acumulan.</summary>
    public Specification<T> And(Specification<T> other) => new DelegateSpecification<T>(
        candidate => [.. Check(candidate), .. other.Check(candidate)]);

    /// <summary>Esta y, solo si pasa, <paramref name="next"/>; sirve para no evaluar lo caro o lo que depende de lo anterior.</summary>
    public Specification<T> Then(Specification<T> next) => new DelegateSpecification<T>(candidate =>
    {
        var errors = Check(candidate);
        return errors.Count > 0 ? errors : next.Check(candidate);
    });

    /// <summary>El candidato, o un único error que resume todos los hallazgos (<see cref="ErrorSummary"/>).</summary>
    public Result<T> Validate(T candidate)
    {
        var errors = Check(candidate);
        return errors.Count == 0 ? Result<T>.Success(candidate) : Result<T>.Failure(ErrorSummary.Combine(errors));
    }

    private sealed class DelegateSpecification<TCandidate>(Func<TCandidate, IReadOnlyList<Error>> check) : Specification<TCandidate>
    {
        public override IReadOnlyList<Error> Check(TCandidate candidate) => check(candidate);
    }
}

/// <summary>Resume varios errores en uno solo para el rechazo que vuelve a SIL: el código del primero y todos los motivos; conserva cada hallazgo en <see cref="Error.Findings"/>.</summary>
public static class ErrorSummary
{
    /// <summary>Un error con el código del primer hallazgo y los mensajes de todos, en orden, separados por «; ».</summary>
    public static Error Combine(IReadOnlyList<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            throw new ArgumentException("No hay errores que resumir.", nameof(errors));
        }

        return errors.Count == 1
            ? errors[0]
            : new Error(errors[0].Code, string.Join("; ", errors.Select(error => error.Message)), errors[0].Field) { Findings = [.. errors] };
    }
}
