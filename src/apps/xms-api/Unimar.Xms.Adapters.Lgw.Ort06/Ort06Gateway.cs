using System.Text.Json;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Puerto «llamar» de ORT-06 (RF-XMS-008, CA-XMS-014): <c>POST /api/TransportOrder/TransportOrder-06</c>. No duplica: la clave es el
/// <c>erpCodigo</c> (upsert) y repetir la llamada tras un error de autenticación o un reintento lleva el mismo cuerpo. Un rechazo
/// de LOGAWARE es un <b>resultado</b> con sus errores (no se reintenta); lo técnico es una excepción que clasifica el adaptador.
/// </summary>
public sealed class Ort06Gateway(LogawareApiClient client, LogawareRuntime runtime, ILogger<Ort06Gateway> logger) : IProviderGateway
{
    /// <inheritdoc />
    public async Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(session);
        var endpoint = new LogawareCall(runtime.Adapter, runtime.Adapter, runtime.Options.Endpoints.TransportOrder);
        var reply = await client.PostAsync(new LogawareCommand(endpoint, call.Body), session, cancellationToken).ConfigureAwait(false);
        return reply.Kind switch
        {
            ReplyKind.Success => Accepted(reply),
            ReplyKind.Business => Rejected(reply),
            ReplyKind.Transient => throw new LogawareUnavailableException($"{runtime.Adapter}: LOGAWARE no pudo atender la orden (HTTP {reply.Status})."),
            _ => throw new LogawareProtocolException($"{runtime.Adapter}: la respuesta de LOGAWARE no es interpretable (HTTP {reply.Status})."),
        };
    }

    /// <summary>Máximo de errores de LOGAWARE que viajan en el rechazo.</summary>
    internal const int MaxErrors = 50;

    /// <summary>Largo máximo del mensaje de cada error que viaja a SIL.</summary>
    internal const int MaxMessageLength = 480;

    // ACL: aquí se traducen los errores[] de ORT-06 al formato propio de XMS; ningún tipo de LOGAWARE sale del adaptador.
    private static OrderRejected Rejected(LogawareReply reply) => new(reply.Code, reply.Reason, RejectionOrigin.Provider)
    {
        Errors = [.. reply.Messages.Take(MaxErrors).Select(message => new Error(reply.Code, Truncate(message)))],
    };

    private static string Truncate(string message) => message.Length <= MaxMessageLength ? message : message[..MaxMessageLength];

    private OrderAccepted Accepted(LogawareReply reply)
    {
        var number = Number(reply);
        if (number is null)
        {
            // B-15: el número de ORT debe venir en la respuesta; sin él se publica igual y se alerta a soporte (CA-XMS-016).
            XmsTelemetry.AcceptedWithoutNumber.Add(1, AdapterAttributes.Tags(runtime.Adapter));
            logger.LogWarning("Alerta: LOGAWARE aceptó la orden sin número de ORT en la respuesta (B-15).");
        }

        return new OrderAccepted(number);
    }

    private static string? Number(LogawareReply reply)
    {
        if (reply.Body is not { ValueKind: JsonValueKind.Object } body || !body.TryGetProperty("numero", out var value))
        {
            return null;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
