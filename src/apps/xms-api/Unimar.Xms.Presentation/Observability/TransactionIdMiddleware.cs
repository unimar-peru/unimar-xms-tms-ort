using System.Diagnostics;
using Serilog.Context;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Asigna el <c>transactionId</c> de cada petición HTTP entrante (ADR-0096 §2.1.5, precisado por ADR-0284 D2): ACUÑA
/// siempre el suyo y no adopta nada que llegue de fuera —baggage W3C <c>unimar.transaction.id</c> ni cabecera
/// <c>X-Transaction-Id</c>—. Si el localizador entrante es válido, solo se guarda como <c>parentTransactionId</c>
/// (propiedad del log y atributo de la traza), para enlazar el relato sin poder suplantarlo; si no es válido se descarta
/// sin registrarlo. El propio queda en la traza (<c>unimar.transaction.id</c>), en el baggage (reemplaza al entrante), en la cabecera de
/// respuesta y en cada línea de log. Las sondas <c>/health</c> no son transacciones funcionales y se excluyen. Nunca
/// registra la cadena de consulta.
/// </summary>
/// <remarks>
/// XMS no tiene todavía zona de confianza declarada (ADR-0284 D1): ningún llamador HTTP lo es, así que no se adopta de
/// ninguno. El consumo de Kafka es otra cosa y no pasa por aquí: el mensaje de SIL ya trae su <c>transactionId</c> y se
/// adopta (ADR-0096 §2.1.5, D-014). El enlace de traza (<i>span link</i>, ADR-0284 V2) no está construido: queda
/// declarado como no verificado.
/// </remarks>
public sealed class TransactionIdMiddleware(RequestDelegate next, TimeProvider time)
{
    private const string LogProperty = "transactionId";
    private const string ParentLogProperty = "parentTransactionId";
    private const string ParentTagName = "unimar.transaction.parent.id";

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await next(context);
            return;
        }

        var transactionId = TransactionLocator.Next(time);
        var parentTransactionId = TransactionLocator.FromRequest(context.Request);
        context.Items[TransactionLocator.ItemKey] = transactionId;
        context.Response.OnStarting(static state =>
        {
            var (response, id) = ((HttpResponse, string))state;
            response.Headers[TransactionLocator.HeaderName] = id;
            return Task.CompletedTask;
        }, (context.Response, transactionId));

        var activity = Activity.Current;
        activity?.SetTag(TransactionLocator.TagName, transactionId);
        // SetBaggage reemplaza el valor entrante de la misma clave: el baggage ajeno no sigue su camino hacia fuera.
        activity?.SetBaggage(TransactionLocator.TagName, transactionId);

        using (LogContext.PushProperty(LogProperty, transactionId))
        {
            if (parentTransactionId is null)
            {
                await next(context);
                return;
            }

            activity?.SetTag(ParentTagName, parentTransactionId);
            using (LogContext.PushProperty(ParentLogProperty, parentTransactionId))
            {
                await next(context);
            }
        }
    }
}
