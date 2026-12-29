using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Adapters.Lgw.RateLimiting;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Cliente HTTP resiliente de LOGAWARE: un plazo por llamada, errores de red y plazo agotado convertidos en
/// <see cref="LogawareUnavailableException"/>, una actividad por llamada con el código de la llamada interna
/// (<c>LGW-LO-01</c>, <c>LGW-CLI-01</c>, <c>LGW-PRO-01</c>) y su métrica. No escribe cuerpos, cabeceras ni tokens en ningún registro (S-43, S-34).
/// El reintento no vive aquí: es el del consumidor (D-008). El circuito del adaptador (D-010) sí: con <paramref name="breaker"/>
/// cada llamada HTTP real es una muestra (éxito, o fallo si es corte, plazo agotado, 403, 404, 408, 429, 5xx o un inicio de sesión rechazado) y un acierto de caché del
/// llamador nunca llega aquí, así que no diluye la proporción. Con el circuito abierto lanza <see cref="CircuitOpenException"/>.
/// Con <see cref="RateLimiter"/> (D-033) cada llamada pide su turno ANTES del circuito y del plazo HTTP: esperar el turno no es una
/// muestra del circuito ni gasta el plazo de la llamada; pasado el tope de espera falla como <see cref="LogawareUnavailableException"/>
/// (reintento en sitio, D-008) sin tocar el circuito. Un 429 pausa el limitador con su <c>Retry-After</c> y sigue contando como fallo del circuito.
/// Circuito y limitador son los de la shell Resilience (D-045) con el código del adaptador como clave.
/// Con <see cref="Quota"/> cada llamada, reintentos incluidos, se cuenta en el cupo por hora antes que nada; sin cupo falla al momento, sin
/// salir ni esperar. La que se contó y no salió (circuito abierto, sin turno) se descuenta, y un 429 cierra el cupo.
/// </summary>
public sealed class LogawareTransport(HttpClient http, TimeSpan timeout, IKeyedCircuitBreaker? breaker = null)
{
    /// <summary>Limitador de llamadas del adaptador (D-033, D-045); <c>null</c> deja las llamadas sin límite (pruebas del transporte).</summary>
    public ICallRateLimiter? RateLimiter { get; init; }

    /// <summary>Pausa del limitador por un 429; <c>null</c> no pausa (pruebas del transporte).</summary>
    public IRateLimitPause? RateLimitPause { get; init; }

    /// <summary>Cupo de llamadas por hora a LOGAWARE; <c>null</c> no cuenta (pruebas del transporte).</summary>
    public CallQuota? Quota { get; init; }

    /// <summary>Registro de las esperas agotadas y las pausas por 429 (sin secretos ni datos personales); por omisión, ninguno.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;

    /// <summary>Reloj con que se convierte un <c>Retry-After</c> en fecha a duración.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// Envía la llamada con su método a su URL absoluta y devuelve la respuesta sin interpretar. El cuerpo JSON viaja solo si
    /// <see cref="LogawareRequest.Json"/> no es <c>null</c>, también en un <c>GET</c> (CLI-01 lo exige: <c>{"identificador": …}</c>).
    /// </summary>
    public async Task<RawReply> SendAsync(LogawareCall call, LogawareRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(request);
        using var activity = XmsTelemetry.Source.StartActivity("xms.provider.call");
        Tag(activity, call);
        var outcome = "network";
        TimeSpan? counted = null;
        try
        {
            counted = TakeQuota(call);
            await WaitForTurnAsync(call, cancellationToken).ConfigureAwait(false);
            var reply = await ExchangeAsync(call, request, cancellationToken).ConfigureAwait(false);
            outcome = $"{reply.Status / 100}xx";
            if (reply.Status == TooManyRequests)
            {
                Quota?.Close(reply.RetryAfter);
                Pause(call, reply.RetryAfter);
            }

            return reply;
        }
        catch (LogawareUnavailableException error) when (error.InnerException is CallQuotaExhaustedException)
        {
            outcome = "quota_exhausted";
            throw;
        }
        catch (LogawareUnavailableException error) when (error.InnerException is RateLimitWaitExceededException)
        {
            outcome = "rate_wait_exhausted";
            ReturnQuota(counted);
            throw;
        }
        catch (LogawareUnavailableException error) when (error.InnerException is OperationCanceledException)
        {
            outcome = "timeout";
            throw;
        }
        catch (CircuitOpenException)
        {
            outcome = "open";
            ReturnQuota(counted);
            throw;
        }
        finally
        {
            activity?.SetTag("xms.call.outcome", outcome);
            XmsTelemetry.ProviderCalls.Add(1, [.. AdapterAttributes.Tags(call.Code), new("xms.call.outcome", outcome), new("xms.call.parent", call.Parent.ToString())]);
        }
    }

    private const int TooManyRequests = 429;

    private TimeSpan? TakeQuota(LogawareCall call)
    {
        try
        {
            return Quota?.Take();
        }
        catch (CallQuotaExhaustedException error)
        {
            throw new LogawareUnavailableException($"{call.Code}: no queda cupo de llamadas a LOGAWARE.", error);
        }
    }

    private void ReturnQuota(TimeSpan? counted)
    {
        if (counted is { } call)
        {
            Quota?.Return(call);
        }
    }

    private async Task WaitForTurnAsync(LogawareCall call, CancellationToken cancellationToken)
    {
        if (RateLimiter is null)
        {
            return;
        }

        RateLimitWaitExceededException? exhausted = null;
        try
        {
            await RateLimiter.WaitForTurnAsync(AdapterCircuitPolicy.KeyOf(call.Parent), cancellationToken).ConfigureAwait(false);
        }
        catch (RateLimitWaitExceededException error)
        {
            exhausted = error;
        }

        if (exhausted is not null)
        {
            Logger.LogWarning(
                "La espera del limitador de llamadas de {Adapter} agotó el tope de {MaxWaitSeconds} s para la llamada {Call} (transactionId {TransactionId}): se reintenta en sitio.",
                call.Parent,
                exhausted.MaxWait.TotalSeconds,
                call.Code,
                Activity.Current?.GetBaggageItem(AdapterAttributes.TransactionId) ?? "-");
            throw new LogawareUnavailableException($"{call.Code}: el límite de llamadas a LOGAWARE no dio turno dentro del tope de espera.", exhausted);
        }
    }

    private void Pause(LogawareCall call, TimeSpan? retryAfter)
    {
        if (RateLimitPause is null)
        {
            return;
        }

        RateLimitPause.Pause(AdapterCircuitPolicy.KeyOf(call.Parent), retryAfter);
        Logger.LogWarning(
            "LOGAWARE respondió 429: {Adapter} pausa sus llamadas ({Source}).",
            call.Parent,
            retryAfter is null ? "pausa por omisión" : $"Retry-After {retryAfter.Value.TotalSeconds:0.##} s");
    }

    // Una indisponibilidad (corte, plazo, 408, 429, 5xx) es un fallo para el circuito; el llamador sigue recibiendo la misma
    // excepción o la misma respuesta que sin circuito.
    private async Task<RawReply> ExchangeAsync(LogawareCall call, LogawareRequest request, CancellationToken cancellationToken)
    {
        if (breaker is null)
        {
            return await TimedAsync(call, request, cancellationToken).ConfigureAwait(false);
        }

        RawReply? outage = null;
        LogawareUnavailableException? failure = null;
        try
        {
            Func<CancellationToken, Task<RawReply>> probe = async token =>
            {
                try
                {
                    var reply = await TimedAsync(call, request, token).ConfigureAwait(false);
                    if (!IsOutage(call, reply))
                    {
                        return reply;
                    }

                    outage = reply;
                    throw new ProviderUnavailableException(call.Parent);
                }
                catch (LogawareUnavailableException error)
                {
                    failure = error;
                    throw new ProviderUnavailableException(call.Parent, error);
                }
            };
            return await breaker.ExecuteAsync(AdapterCircuitPolicy.KeyOf(call.Parent), probe, cancellationToken).ConfigureAwait(false);
        }
        catch (ProviderUnavailableException) when (outage is not null)
        {
            return outage;
        }
        catch (ProviderUnavailableException error)
        {
            throw failure ?? new LogawareUnavailableException($"{call.Code}: LOGAWARE no respondió dentro del plazo.", error);
        }
        catch (CallTimeoutException error)
        {
            throw new LogawareUnavailableException($"{call.Code}: LOGAWARE no respondió dentro del plazo.", error);
        }
    }

    // Los mismos casos que D-020 llama indisponibilidad: un inicio de sesión rechazado lo es siempre; 403 y 404 también en toda
    // llamada. En las consultas de maestros reales (CLI-01, PRO-01) «no existe» es una lista «data» vacía con HTTP 200, así que un
    // 404 es una ruta mal configurada, no una respuesta de negocio.
    private static bool IsOutage(LogawareCall call, RawReply reply) => call.Code == LogawareCalls.Login
        ? !reply.IsSuccess
        : reply.Status is 403 or 404 or 408 or 429 or >= 500;

    private async Task<RawReply> TimedAsync(LogawareCall call, LogawareRequest request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            return await TransmitAsync(call, request, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LogawareUnavailableException($"{call.Code}: LOGAWARE no respondió dentro del plazo.", error);
        }
        catch (HttpRequestException error)
        {
            throw new LogawareUnavailableException($"{call.Code}: no se pudo conectar con LOGAWARE.", error);
        }
    }

    private async Task<RawReply> TransmitAsync(LogawareCall call, LogawareRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(call.Method, call.Target);
        if (request.Json is not null)
        {
            message.Content = new StringContent(request.Json, Encoding.UTF8, "application/json");
        }

        if (!string.IsNullOrEmpty(request.BearerToken))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.BearerToken);
        }

        using var response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        return new RawReply(status, body, status == TooManyRequests ? RetryAfterHeader.Read(response, Time) : null);
    }

    private static void Tag(Activity? activity, LogawareCall call)
    {
        if (activity is null)
        {
            return;
        }

        foreach (var (key, value) in AdapterAttributes.Tags(call.Code))
        {
            activity.SetTag(key, value);
        }

        activity.SetTag("xms.call.parent", call.Parent.ToString());
        activity.SetTag("http.request.method", call.Method.Method);
    }
}
