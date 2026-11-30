namespace Unimar.Xms.Adapters.Lgw.RateLimiting;

/// <summary>Lectura de <c>Retry-After</c> (RFC 9110 §10.2.3): número de segundos o fecha HTTP, convertido a una duración.</summary>
internal static class RetryAfterHeader
{
    /// <summary>La duración pedida, o <c>null</c> si la cabecera no vino o no es válida. Una fecha pasada es duración cero.</summary>
    public static TimeSpan? Read(HttpResponseMessage response, TimeProvider time)
    {
        var header = response.Headers.RetryAfter;
        if (header is null)
        {
            return null;
        }

        if (header.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        return header.Date is { } date ? Max(date - time.GetUtcNow(), TimeSpan.Zero) : null;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;
}
