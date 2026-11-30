namespace Unimar.Xms.Domain.Common;

/// <summary>
/// Resultado de una operación que puede fallar por entrada inválida sin lanzar excepciones (ADR-0041 §B: el flujo de
/// errores del stack .NET se basa en tipos de retorno).
/// Se crea solo con <see cref="Success"/> o <see cref="Failure"/>.
/// </summary>
public readonly struct Result<T>
{
    private readonly T? _value;
    private readonly Error _error;

    private Result(T? value, Error error, bool isSuccess)
    {
        _value = value;
        _error = error;
        IsSuccess = isSuccess;
    }

    /// <summary>Si la operación tuvo éxito.</summary>
    public bool IsSuccess { get; }

    /// <summary>Si la operación falló.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>El valor; leerlo tras un fallo es un error de programación.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Un resultado fallido no tiene valor.");

    /// <summary>El error; leerlo tras un éxito es un error de programación.</summary>
    public Error Error => IsFailure
        ? _error
        : throw new InvalidOperationException("Un resultado exitoso no tiene error.");

    /// <summary>Resultado exitoso con <paramref name="value"/>.</summary>
    public static Result<T> Success(T value) => new(value, default, isSuccess: true);

    /// <summary>Resultado fallido con <paramref name="error"/>.</summary>
    public static Result<T> Failure(Error error) => new(default, error, isSuccess: false);
}
