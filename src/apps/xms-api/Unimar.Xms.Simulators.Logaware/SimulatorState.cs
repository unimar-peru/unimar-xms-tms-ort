using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>Una orden tal como el simulador la guarda: una por <c>erpCodigo</c> (upsert), con cuántas veces se envió.</summary>
/// <param name="ErpCodigo">Clave de la orden.</param>
/// <param name="Number">N.° de ORT asignado, de 10 dígitos como los de LOGAWARE (<c>2026120009</c>).</param>
/// <param name="Submissions">Cuántas veces llegó (alta más reenvíos).</param>
/// <param name="Cancelled">Si se anuló con el evento «C».</param>
public sealed record SimOrder(string ErpCodigo, string Number, int Submissions, bool Cancelled);

/// <summary>Una llamada que llegó al simulador: a qué ruta y cuánto después de arrancar (reloj real, no el comprimido).</summary>
/// <param name="At">Tiempo desde el inicio del simulador.</param>
/// <param name="Path">Ruta de la llamada (LO-01, CLI-01 u ORT-06).</param>
public sealed record Arrival(TimeSpan At, string Path);

/// <summary>Estado en memoria del simulador: tokens, órdenes y contadores. Seguro para uso concurrente.</summary>
public sealed class SimulatorState(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SimOrder> _orders = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _attempts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _bodies = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Arrival> _arrivals = new();
    private readonly ConcurrentQueue<TimeSpan> _rateLimited = new();
    private readonly long _origin = Stopwatch.GetTimestamp();
    private long _logins;
    private int _failedLogins;
    private long _sequence;
    private readonly ConcurrentDictionary<string, bool> _recovered = new(StringComparer.Ordinal);
    private volatile bool _recoveredAll;

    /// <summary>Si LOGAWARE «se restableció» para esa orden: el escenario <c>500</c> deja de fallar y se acepta (ver <see cref="Recover"/>).</summary>
    public bool IsRecovered(string erpCodigo) => _recoveredAll || _recovered.ContainsKey(erpCodigo);

    /// <summary>
    /// Restablece LOGAWARE: el escenario <c>500</c> deja de devolver HTTP 500, para esa orden o, sin <paramref name="erpCodigo"/>, para
    /// todas. Sirve para probar la repetición desde la cola de errores (el motivo del fallo ya se corrigió).
    /// </summary>
    public void Recover(string? erpCodigo = null)
    {
        if (erpCodigo is null)
        {
            _recoveredAll = true;
            return;
        }

        _recovered[erpCodigo] = true;
    }

    /// <summary>La hora actual del reloj del simulador.</summary>
    public DateTimeOffset UtcNow => time.GetUtcNow();

    /// <summary>Anota que llegó una llamada a una de las tres APIs, con su hora real: sirve para medir el ritmo con que el cliente llama.</summary>
    public void RecordArrival(string path) => _arrivals.Enqueue(new Arrival(Stopwatch.GetElapsedTime(_origin), path));

    /// <summary>Anota que se respondió un 429 (escenario <c>429</c>), con su hora real.</summary>
    public void RecordRateLimited() => _rateLimited.Enqueue(Stopwatch.GetElapsedTime(_origin));

    /// <summary>Las llamadas recibidas, en orden de llegada.</summary>
    public IReadOnlyList<Arrival> Arrivals => [.. _arrivals];

    /// <summary>Cuándo se respondió cada 429, en orden.</summary>
    public IReadOnlyList<TimeSpan> RateLimitedAt => [.. _rateLimited];

    /// <summary>
    /// Lo más que llegó en cualquier ventana de duración <paramref name="window"/> (opcionalmente solo de una ruta y solo después de
    /// <paramref name="since"/>): el ritmo máximo observado.
    /// </summary>
    public int MostArrivalsIn(TimeSpan window, string? path = null, TimeSpan? since = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        var times = _arrivals.Where(a => (path is null || a.Path == path) && (since is null || a.At > since)).Select(a => a.At).Order().ToList();
        var most = 0;
        var first = 0;
        for (var last = 0; last < times.Count; last++)
        {
            while (times[last] - times[first] >= window)
            {
                first++;
            }

            most = Math.Max(most, last - first + 1);
        }

        return most;
    }

    /// <summary>Cuántos inicios de sesión se hicieron.</summary>
    public long Logins => Interlocked.Read(ref _logins);

    /// <summary>Las órdenes recibidas.</summary>
    public IReadOnlyCollection<SimOrder> Orders => [.. _orders.Values.OrderBy(o => o.Number, StringComparer.Ordinal)];

    /// <summary>
    /// Emite un token nuevo con la vigencia dada, con forma de JWT (cabecera, carga con <c>exp</c> y firma aleatoria en base64url) como el
    /// de LOGAWARE: el adaptador toma el vencimiento del <c>exp</c>. La firma no es verificable; el simulador reconoce sus tokens por su lista.
    /// </summary>
    public string IssueToken(TimeSpan lifetime)
    {
        var expiresAt = time.GetUtcNow() + lifetime;
        var header = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));
        var payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new
        {
            jti = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
            iss = "simulador-logaware",
            exp = expiresAt.ToUnixTimeSeconds(),
        }));
        var token = $"{header}.{payload}.{Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24))}";
        _tokens[token] = expiresAt;
        Interlocked.Increment(ref _logins);
        return token;
    }

    /// <summary>Si el token existe y no venció.</summary>
    public bool IsValid(string? token) =>
        token is not null && _tokens.TryGetValue(token, out var expiresAt) && time.GetUtcNow() < expiresAt;

    /// <summary>Cuántos inicios de sesión fallidos seguidos van (uno con éxito los pone a cero).</summary>
    public int FailedLogins => Volatile.Read(ref _failedLogins);

    /// <summary>Anota un inicio de sesión fallido y devuelve cuántos van seguidos.</summary>
    public int RecordFailedLogin() => Interlocked.Increment(ref _failedLogins);

    /// <summary>Un inicio de sesión con éxito: los fallidos vuelven a cero.</summary>
    public void RecordSuccessfulLogin() => Interlocked.Exchange(ref _failedLogins, 0);

    /// <summary>Invalida todos los tokens (simula el vencimiento del lado de LOGAWARE).</summary>
    public void ExpireAllTokens() => _tokens.Clear();

    /// <summary>Anota que llegó una llamada de ORT-06 con esa clave y guarda su cuerpo (cualquiera sea su desenlace).</summary>
    public void RecordCall(string erpCodigo, string body)
    {
        _calls.AddOrUpdate(erpCodigo, 1, (_, count) => count + 1);
        _bodies[erpCodigo] = body;
    }

    /// <summary>Cuántas llamadas de ORT-06 llegaron con esa clave (incluye las rechazadas y las fallidas).</summary>
    public int CallsOf(string erpCodigo) => _calls.GetValueOrDefault(erpCodigo);

    /// <summary>El cuerpo de la última llamada de ORT-06 con esa clave, tal como llegó.</summary>
    public string? LastBodyOf(string erpCodigo) => _bodies.GetValueOrDefault(erpCodigo);

    /// <summary>Cuenta un intento sobre la clave y devuelve el número de intento (1, 2...).</summary>
    public int Attempt(string key) => _attempts.AddOrUpdate(key, 1, (_, count) => count + 1);

    /// <summary>Crea la orden o la actualiza si ya existe (upsert por <c>erpCodigo</c>): el n.° de ORT no cambia.</summary>
    public SimOrder Upsert(string erpCodigo)
    {
        return _orders.AddOrUpdate(
            erpCodigo,
            key => new SimOrder(key, $"202612{Interlocked.Increment(ref _sequence):0000}", 1, false),
            (_, current) => current with { Submissions = current.Submissions + 1 });
    }

    /// <summary>La orden anulada, o <c>null</c> si no existe.</summary>
    public SimOrder? Cancel(string erpCodigo)
    {
        if (!_orders.TryGetValue(erpCodigo, out var current))
        {
            return null;
        }

        var cancelled = current with { Cancelled = true };
        _orders[erpCodigo] = cancelled;
        return cancelled;
    }

    /// <summary>La orden, si existe.</summary>
    public SimOrder? Find(string erpCodigo) => _orders.GetValueOrDefault(erpCodigo);

    /// <summary>Deja el simulador como nuevo.</summary>
    public void Reset()
    {
        _tokens.Clear();
        _orders.Clear();
        _attempts.Clear();
        _calls.Clear();
        _bodies.Clear();
        Interlocked.Exchange(ref _logins, 0);
        Interlocked.Exchange(ref _failedLogins, 0);
        Interlocked.Exchange(ref _sequence, 0);
        _recovered.Clear();
        _recoveredAll = false;
        _arrivals.Clear();
        _rateLimited.Clear();
    }
}
