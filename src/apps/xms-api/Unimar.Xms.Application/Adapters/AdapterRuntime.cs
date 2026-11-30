using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Adapters;

/// <summary>Un adaptador listo para trabajar: su fila del registro y sus piezas.</summary>
/// <param name="Registration">Fila del registro.</param>
/// <param name="Components">Piezas de la tubería.</param>
public sealed record AdapterBinding(AdapterRegistration Registration, AdapterComponents Components)
{
    /// <summary>Tope de tiempo total de una orden del adaptador (D-035); <c>null</c> si el host no tiene configuración (pruebas).</summary>
    public OrderDeadline? Deadline { get; init; }
}

/// <summary>
/// Registro de adaptadores por código al arrancar (Factory por <see cref="AdapterCode"/>). Falla al construirse si un módulo
/// no tiene fila en el registro o si dos módulos declaran el mismo código: sin fila no hay adaptador.
/// </summary>
public sealed class AdapterRuntime
{
    /// <summary>Error de un código sin módulo registrado.</summary>
    public static readonly Error NoModule = new("adapter.module.missing", "No hay un módulo de adaptador registrado con ese código.");

    private readonly Dictionary<AdapterCode, AdapterBinding> _bindings = [];

    /// <summary>Construye los adaptadores a partir de los módulos y del registro.</summary>
    public AdapterRuntime(IAdapterRegistry registry, IEnumerable<IAdapterModule> modules, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(services);
        var settings = services.GetService<AdapterSettingsCatalog>();
        var time = services.GetService<TimeProvider>() ?? TimeProvider.System;
        foreach (var module in modules)
        {
            var registration = registry.Require(module.Code);
            if (registration.IsFailure)
            {
                throw new InvalidOperationException($"El módulo {module.GetType().Name} declara {module.Code}, que no consta en el registro de adaptadores.");
            }

            if (!_bindings.TryAdd(module.Code, new AdapterBinding(registration.Value, module.Create(services)) { Deadline = settings is null ? null : new OrderDeadline(module.Code, settings.For(module.Code).OrderTimeout, time) }))
            {
                throw new InvalidOperationException($"Dos módulos de adaptador declaran el mismo código {module.Code}.");
            }
        }
    }

    /// <summary>Los códigos con módulo.</summary>
    public IReadOnlyCollection<AdapterCode> Codes => _bindings.Keys;

    /// <summary>El adaptador del código, o el error si no hay módulo.</summary>
    public Result<AdapterBinding> Resolve(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _bindings.TryGetValue(code, out var binding)
            ? Result<AdapterBinding>.Success(binding)
            : Result<AdapterBinding>.Failure(NoModule);
    }

    /// <summary>
    /// El host exige que cada adaptador encendido en la configuración tenga módulo: un código escrito de más o de menos
    /// debe fallar al arrancar, no pasar en silencio.
    /// </summary>
    public IReadOnlyList<AdapterBinding> RequireEnabled(AdapterSettingsCatalog settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var missing = settings.Configured.Where(code => !_bindings.ContainsKey(code) && settings.For(code).Enabled).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"{NoModule.Message} Códigos: {string.Join(", ", missing)}.");
        }

        return [.. settings.Enabled().Select(code => _bindings[code])];
    }
}
