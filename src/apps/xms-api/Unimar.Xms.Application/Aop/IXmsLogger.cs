using Unimar.Shells.Net.Aop.Aspects;

namespace Unimar.Xms.Application.Aop;

/// <summary>
/// Marcador que elige el sink de logging de XMS al decorar un método con
/// <c>[LoggerAspect(Type = typeof(IXmsLogger), ...)]</c> (ADR-0171 §2.2). Infrastructure lo respalda con el sink Serilog de la
/// shell. Política de PII (ADR-0193): los atributos llevan <c>LogArguments = []</c> y no piden el retorno, así que el
/// registro lleva el tipo, el método y la duración, nunca el contenido de la orden.
/// </summary>
public interface IXmsLogger : ILogger;
