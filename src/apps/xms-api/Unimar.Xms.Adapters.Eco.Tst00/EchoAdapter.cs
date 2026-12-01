using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Eco.Tst00;

/// <summary>Cómo responde el eco; se pide en <c>sentOrder.echo.mode</c> del <c>ServiceOrderSent</c>. Sin modo, acepta.</summary>
public enum EchoMode
{
    /// <summary>Acepta y devuelve un n.° de ORT de prueba.</summary>
    Accept = 0,

    /// <summary>Rechaza por decisión del «tercero»: no se reintenta.</summary>
    Reject = 1,

    /// <summary>Falla como fallo de la orden: se reintenta en sitio y, agotado el techo, va a la DLQ.</summary>
    Fail = 2,

    /// <summary>Simula que el tercero no está disponible: alimenta el circuit breaker.</summary>
    Unavailable = 3,

    /// <summary>Falla sin remedio: directa a la DLQ.</summary>
    Permanent = 4,
}

/// <summary>El «tercero» del eco decidió rechazar.</summary>
public sealed class EchoBusinessException(string message) : Exception(message);

/// <summary>El «tercero» del eco no está disponible.</summary>
public sealed class EchoUnavailableException(string message) : Exception(message);

/// <summary>El «tercero» del eco falla sin remedio.</summary>
public sealed class EchoPermanentException(string message) : Exception(message);

/// <summary>Módulo del adaptador de eco <c>ECO-TST-00</c>: un adaptador sin tercero que prueba el núcleo.</summary>
public sealed class EchoAdapterModule : IAdapterModule, IProviderCallBudgetSource
{
    /// <summary>El eco no hace llamadas HTTP; declara una (el mínimo) para que su tope de orden también cuente (D-035).</summary>
    public const int MaxCallsPerOrder = 1;

    /// <inheritdoc />
    public AdapterCode Code => AdapterCatalog.EchoTest;

    /// <inheritdoc />
    public ProviderCallBudget CallBudget(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var settings = services.GetRequiredService<AdapterSettingsCatalog>().For(Code);
        return new ProviderCallBudget(Code, TimeSpan.Zero, "(sin limitador)", settings.CallTimeout, MaxCallsPerOrder, settings.OrderTimeout);
    }

    /// <inheritdoc />
    public AdapterComponents Create(IServiceProvider services) =>
        new(new EchoValidator(), new EchoHomologator(), new EchoPrecheck(), new EchoTranslator(), new EchoSession(), new EchoGateway(), new EchoErrorClassifier());
}

/// <summary>Sin reglas que aplicar: toda orden es válida.</summary>
public sealed class EchoValidator : IOrderValidator
{
    /// <inheritdoc />
    public Result<OrderRequest> Validate(OrderRequest request) => Result<OrderRequest>.Success(request);
}

/// <summary>El eco no tiene nada que verificar con un tercero.</summary>
public sealed class EchoPrecheck : IProviderPrecheck
{
    /// <inheritdoc />
    public Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken) =>
        Task.FromResult(Result<OrderRequest>.Success(request));
}

/// <summary>Sin equivalencias que aplicar: devuelve la solicitud tal cual.</summary>
public sealed class EchoHomologator : IOrderHomologator
{
    /// <inheritdoc />
    public Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(Result<OrderRequest>.Success(request));
}

/// <summary>Traduce la solicitud a una llamada de eco: la operación y el modo pedido.</summary>
public sealed class EchoTranslator : IOrderTranslator
{
    /// <summary>Error de un modo de eco desconocido (rechazo de validación, sin llamar).</summary>
    public static readonly Error UnknownMode = new("echo.mode.invalid", "El modo de eco pedido no existe.");

    /// <inheritdoc />
    public Result<ProviderCall> Translate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var mode = ModeOf(request.Data);
        if (mode is null)
        {
            return Result<ProviderCall>.Failure(UnknownMode);
        }

        var operation = request.Action == OrderAction.Cancel ? "cancel" : "upsert";
        var body = JsonSerializer.Serialize(new
        {
            orderId = request.Receipt.OrderId.Value,
            version = request.Receipt.Version.Value,
            mode = mode.Value.ToString(),
        });
        return Result<ProviderCall>.Success(new ProviderCall(operation, body));
    }

    private static EchoMode? ModeOf(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } root
            || !root.TryGetProperty("sentOrder", out var order)
            || order.ValueKind != JsonValueKind.Object
            || !order.TryGetProperty("echo", out var echo)
            || echo.ValueKind != JsonValueKind.Object
            || !echo.TryGetProperty("mode", out var mode))
        {
            return EchoMode.Accept;
        }

        return mode.ValueKind == JsonValueKind.String && Enum.TryParse<EchoMode>(mode.GetString(), true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;
    }
}

/// <summary>El eco no exige sesión.</summary>
public sealed class EchoSession : IProviderSession
{
    /// <inheritdoc />
    public Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken) => Task.FromResult(ProviderSession.None);
}

/// <summary>El «tercero»: acepta con un n.° de ORT de prueba o falla según el modo pedido.</summary>
public sealed class EchoGateway : IProviderGateway
{
    /// <inheritdoc />
    public Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var document = JsonDocument.Parse(call.Body);
        var root = document.RootElement;
        var mode = Enum.Parse<EchoMode>(root.GetProperty("mode").GetString()!);
        var orderId = root.GetProperty("orderId").GetString();
        var version = root.GetProperty("version").GetInt64();
        return mode switch
        {
            EchoMode.Accept => Task.FromResult<IOrderOutcome>(new OrderAccepted($"ECO-{orderId}-{version}")),
            EchoMode.Reject => Task.FromException<IOrderOutcome>(new EchoBusinessException("eco: rechazo pedido")),
            EchoMode.Unavailable => Task.FromException<IOrderOutcome>(new EchoUnavailableException("eco: tercero no disponible")),
            EchoMode.Permanent => Task.FromException<IOrderOutcome>(new EchoPermanentException("eco: fallo permanente")),
            _ => Task.FromException<IOrderOutcome>(new InvalidOperationException("eco: fallo de la orden")),
        };
    }
}

/// <summary>Clasifica los errores del eco por tipo.</summary>
public sealed class EchoErrorClassifier : IErrorClassifier
{
    /// <inheritdoc />
    public ErrorClass Classify(Exception error) => error switch
    {
        EchoBusinessException => ErrorClass.Business,
        EchoUnavailableException => ErrorClass.Unavailable,
        EchoPermanentException => ErrorClass.Permanent,
        _ => ErrorClass.Unclassified,
    };
}
