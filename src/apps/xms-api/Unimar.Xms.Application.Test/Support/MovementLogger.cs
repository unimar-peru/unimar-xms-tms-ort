using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Observability;

namespace Unimar.Xms.Application.Test.Support;

/// <summary>Una línea capturada: nivel, texto, plantilla y el ámbito abierto al escribirla.</summary>
internal sealed record CapturedLine(LogLevel Level, string Message, string? Template, IReadOnlyDictionary<string, object>? Scope)
{
    /// <summary>Si es una línea de movimiento de negocio («Movimiento · …»).</summary>
    public bool IsMovement => Template?.StartsWith("Movimiento ·", StringComparison.Ordinal) == true;
}

/// <summary>
/// Registro en memoria para varias clases a la vez: <see cref="For{T}"/> da el <see cref="ILogger{T}"/> de cada una y todas escriben en
/// <see cref="Lines"/>, con el ámbito que estaba abierto.
/// </summary>
internal sealed class MovementLogger
{
    private readonly List<CapturedLine> _lines = [];
    private readonly Stack<IReadOnlyDictionary<string, object>?> _scopes = new();

    public IReadOnlyList<CapturedLine> Lines => _lines;

    /// <summary>Solo las líneas de movimiento, en orden.</summary>
    public IReadOnlyList<CapturedLine> Movements => [.. _lines.Where(l => l.IsMovement)];

    public ILogger<T> For<T>() => new Logger<T>(this);

    private sealed class Logger<T>(MovementLogger owner) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            owner._scopes.Push(state as IReadOnlyDictionary<string, object>);
            return new Release(owner);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var template = (state as IReadOnlyList<KeyValuePair<string, object?>>)?
                .FirstOrDefault(p => p.Key == "{OriginalFormat}").Value as string;
            var scope = owner._scopes.FirstOrDefault(s => s is not null);
            owner._lines.Add(new CapturedLine(logLevel, formatter(state, exception), template, scope));
        }
    }

    private sealed class Release(MovementLogger owner) : IDisposable
    {
        public void Dispose() => owner._scopes.Pop();
    }
}

/// <summary>Lectura de una línea de movimiento: «Movimiento · tipo · códigos · detalle».</summary>
internal static class MovementLines
{
    public static (string Kind, string Codes, string Detail) Parts(CapturedLine line)
    {
        var parts = line.Message.Split(" · ", 4);
        return (parts[1], parts[2], parts[3]);
    }

    public static string TransactionOf(CapturedLine line) => (string)line.Scope![AdapterAttributes.LogTransactionId];
}
