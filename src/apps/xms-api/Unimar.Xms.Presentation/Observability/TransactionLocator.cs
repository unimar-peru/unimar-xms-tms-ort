using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Localizador legible de la transacción funcional, <c>TX-AAAA-XXXXXXXX</c> (ADR-0096 §2.2): comunicable por voz o
/// chat, no un UUID. Los ocho caracteres son aleatorios (alfabeto de Crockford, sin I, L, O ni U). Mismo formato que
/// el de las demás APIs de la suite, para que un localizador que viaja entre componentes de la suite sea válido en todos. La forma y la acuñación viven en
/// <see cref="TransactionId"/> (dominio), porque el consumo de Kafka también adopta y acuña localizadores.
/// </summary>
public static class TransactionLocator
{
    /// <summary>Atributo OpenTelemetry y clave de baggage.</summary>
    public const string TagName = "unimar.transaction.id";

    /// <summary>Cabecera de petición y de respuesta con el localizador.</summary>
    public const string HeaderName = "X-Transaction-Id";

    /// <summary>Clave en <see cref="HttpContext.Items"/>.</summary>
    public const string ItemKey = "unimar.transaction.id";

    /// <summary>Acuña un localizador nuevo: el de toda petición HTTP entrante (ADR-0284 D2).</summary>
    public static string Next(TimeProvider time) => TransactionId.Next(time).Value;

    /// <summary>
    /// Si el candidato tiene la forma esperada. Por HTTP no habilita adoptarlo (ADR-0284 D2): solo a enlazarlo como padre.
    /// </summary>
    public static bool IsValid(string? candidate) => TransactionId.IsWellFormed(candidate);

    /// <summary>
    /// El localizador que trae la petición, si es válido: primero el baggage W3C <c>unimar.transaction.id</c> y, si no,
    /// la cabecera <c>X-Transaction-Id</c>. <c>null</c> si no trae ninguno válido. Es un dato de fuera, no de confianza.
    /// </summary>
    public static string? FromRequest(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidate = FromBaggage(request) ?? request.Headers[HeaderName].ToString();
        return IsValid(candidate) ? candidate : null;
    }

    /// <summary>El localizador de la petición en curso, si el middleware ya lo asignó.</summary>
    public static string? Current(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items.TryGetValue(ItemKey, out var value) ? value as string : null;
    }

    // El baggage se lee de la cabecera y no del Activity: así vale aunque el propagador no lo haya extraído.
    private static string? FromBaggage(HttpRequest request)
    {
        foreach (var header in request.Headers["baggage"])
        {
            var value = ValueOf(header ?? string.Empty);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    private static string? ValueOf(string baggageHeader)
    {
        foreach (var member in baggageHeader.Split(','))
        {
            var pair = member.Split(';', 2)[0].Split('=', 2);
            if (pair.Length == 2 && pair[0].Trim() == TagName)
            {
                return Uri.UnescapeDataString(pair[1].Trim());
            }
        }

        return null;
    }
}
