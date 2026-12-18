using System.Text.Json;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Puerto «llamar» de ORT-06 (RF-XMS-008, CA-XMS-014): <c>POST /api/TransportOrder/TransportOrder-06</c> bajo la URL base (con su prefijo). No duplica: la clave es el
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
        var endpoint = new LogawareCall(runtime.Adapter, runtime.Adapter, HttpMethod.Post, runtime.Routes.Api(runtime.Options.Endpoints.TransportOrder));
        var reply = await client.SendAsync(new LogawareCommand(endpoint, call.Body), session, cancellationToken).ConfigureAwait(false);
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
            // El Swagger documenta la aceptación de ORT-06 como {"isSuccess": true}, sin número de ORT (B-15, pregunta abierta a
            // LOGAWARE): se publica con ORT nula, que SIL admite. El contador sigue midiendo cuántas llegan sin número; el registro
            // baja a Information porque es la respuesta documentada, no una anomalía.
            XmsTelemetry.AcceptedWithoutNumber.Add(1, AdapterAttributes.Tags(runtime.Adapter));
            logger.LogInformation("LOGAWARE aceptó la orden sin número de ORT en la respuesta (respuesta documentada de ORT-06, B-15): se publica con ORT nula.");
        }

        return new OrderAccepted(number);
    }

    // Dónde puede venir el número, en orden: data.numero (data objeto), data (texto) o numero en la raíz. Ninguno está documentado:
    // se leen los tres por si LOGAWARE lo añade, sin inventar uno solo.
    private static string? Number(LogawareReply reply)
    {
        if (reply.Body is not { ValueKind: JsonValueKind.Object } body)
        {
            return null;
        }

        if (body.TryGetProperty("data", out var data))
        {
            var fromData = data.ValueKind switch
            {
                JsonValueKind.Object when data.TryGetProperty("numero", out var nested) => Text(nested),
                JsonValueKind.String or JsonValueKind.Number => Text(data),
                _ => null,
            };
            if (fromData is not null)
            {
                return fromData;
            }
        }

        return body.TryGetProperty("numero", out var root) ? Text(root) : null;
    }

    private static string? Text(JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
