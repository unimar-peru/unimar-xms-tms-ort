using Unimar.Shells.Net.Bootstrapper.Interface;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>Errores como application/problem+json (RFC 9457) en toda la API, incluidas las excepciones no controladas.</summary>
public sealed class ProblemDetailsBootstrapper(IServiceCollection services) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        Result.AddProblemDetails();
    }
}
