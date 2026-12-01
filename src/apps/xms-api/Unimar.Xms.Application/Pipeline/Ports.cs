using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Pipeline;

/// <summary>Lo que se envía al tercero: la operación y el cuerpo ya traducido a su contrato.</summary>
/// <param name="Operation">Nombre de la operación del tercero.</param>
/// <param name="Body">Cuerpo en el formato del tercero (por omisión, JSON sobre REST; D-012).</param>
public sealed record ProviderCall(string Operation, string Body);

/// <summary>Sesión con el tercero; vacía si el tercero no la exige.</summary>
/// <param name="Token">Credencial de la sesión: nunca se escribe en logs ni en trazas (S-43).</param>
public sealed record ProviderSession(string? Token = null)
{
    /// <summary>Sin sesión.</summary>
    public static readonly ProviderSession None = new();
}

/// <summary>Cómo se trata un error de la llamada al tercero.</summary>
public enum ErrorClass
{
    /// <summary>El error es una decisión de negocio del tercero: la orden se rechaza y no se reintenta.</summary>
    Business = 0,

    /// <summary>El tercero no está disponible: fallo de infraestructura, alimenta el circuit breaker.</summary>
    Unavailable = 1,

    /// <summary>La orden no se puede procesar nunca: directa a la DLQ.</summary>
    Permanent = 2,

    /// <summary>No se sabe: se trata como fallo de la orden y se reintenta en sitio.</summary>
    Unclassified = 3,
}

/// <summary>
/// Puerto «validar»: reglas de la orden contra el contrato del tercero, sin llamarlo y sin tocar ninguna base (RF-XMS-003).
/// Un fallo rechaza la orden con el motivo.
/// </summary>
public interface IOrderValidator
{
    /// <summary>Devuelve la solicitud tal cual si es válida, o el motivo del rechazo.</summary>
    Result<OrderRequest> Validate(OrderRequest request);
}

/// <summary>
/// Puerto «homologar»: equivalencias del dominio de SIL al del tercero (D-011). Consulta las tablas de equivalencia, por eso
/// es asíncrono. Un fallo rechaza la orden con el dato que falta.
/// </summary>
public interface IOrderHomologator
{
    /// <summary>Devuelve la solicitud homologada o el dato que falta.</summary>
    Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Puerto «verificar con el tercero»: comprobaciones previas que exigen llamarlo (el RUC existe en LOGAWARE, CLI-01). Va
/// después de validar y homologar para no gastar llamadas en vano (RNF-XMS-06). Un fallo rechaza la orden.
/// </summary>
public interface IProviderPrecheck
{
    /// <summary>Devuelve la solicitud tal cual si el tercero la admite, o el motivo del rechazo.</summary>
    Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken);
}

/// <summary>Puerto «traducir»: de la solicitud al contrato del tercero. Un fallo rechaza la orden.</summary>
public interface IOrderTranslator
{
    /// <summary>Devuelve la llamada traducida o el error de contrato.</summary>
    Result<ProviderCall> Translate(OrderRequest request);
}

/// <summary>Puerto «sesión»: la credencial con que se llama al tercero.</summary>
public interface IProviderSession
{
    /// <summary>Obtiene una sesión vigente.</summary>
    Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken);
}

/// <summary>Puerto «llamar»: la llamada al tercero y su desenlace.</summary>
public interface IProviderGateway
{
    /// <summary>Envía la llamada; devuelve aceptación o rechazo, o lanza si el tercero falla.</summary>
    Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken);
}

/// <summary>Puerto «clasificar error»: decide qué hacer con una excepción de la llamada.</summary>
public interface IErrorClassifier
{
    /// <summary>Clasifica la excepción.</summary>
    ErrorClass Classify(Exception error);
}

/// <summary>
/// Deja el acuse de ADR-0304 (D-057) en el outbox como parte del cambio en curso; NO guarda ni publica: lo confirma el
/// <c>SaveChanges</c> de la transacción corta y lo publica el relay.
/// </summary>
public interface IResultPublisher
{
    /// <summary>Añade el acuse al cambio en curso con los atributos del adaptador y el localizador en las cabeceras.</summary>
    void Stage(TmsOrderAcknowledgement acknowledgement, AcknowledgementTrace trace);
}

/// <summary>Lo que el acuse lleva en las cabeceras para la traza (nunca en el cuerpo): el adaptador y el localizador.</summary>
/// <param name="Adapter">Adaptador que procesó la entrega.</param>
/// <param name="Transaction">Localizador de la transacción.</param>
public sealed record AcknowledgementTrace(Domain.Adapters.AdapterCode Adapter, Domain.Common.TransactionId Transaction);
