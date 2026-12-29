using System.Text.Json;
using Microsoft.Extensions.Logging;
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
            // Aquí solo consta el hecho: esta pasarela también atiende reenvíos y anulaciones, y no se sabe si LOGAWARE repite el número en
            // ellos. Si falta de verdad (XMS tampoco lo conocía) lo decide, avisa y cuenta el cierre de la orden (OrderCompletion).
            logger.LogInformation("LOGAWARE aceptó sin número de ORT: la respuesta no trae ortNumero.");
        }

        return new OrderAccepted(number);
    }

    // El número viene en la raíz como ortNumero: {"errors":[],"ortNumero":"2026120009","isSuccess":true} (respuesta real de UNITST del
    // 2026-12-22; el Swagger no lo documenta). No se busca en ningún otro campo: un texto cualquiera de data pasaría por número de ORT.
    private static string? Number(LogawareReply reply) =>
        reply.Body is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty("ortNumero", out var number) ? Text(number) : null;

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
