using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>
/// Cliente de pruebas del simulador: habla HTTP real contra el simulador en proceso con el contrato real de LOGAWARE. LO-01 es un
/// <c>PUT</c> en la raíz (<see cref="RunningSimulator.LoginUrl"/>) y las APIs cuelgan de <see cref="RunningSimulator.ApiBaseUrl"/>.
/// </summary>
internal sealed class SimulatorClient(RunningSimulator simulator, SimulatorOptions options) : IDisposable
{
    private readonly HttpClient _http = new();

    /// <summary>Inicia sesión con las credenciales del simulador y devuelve el token.</summary>
    public async Task<string> LoginAsync()
    {
        var reply = await LoginAsync(JsonSerializer.Serialize(new { UserName = options.Username, Password = options.Password, CompanyCode = options.CompanyCode }));
        return reply.Json.GetProperty("Token").GetString()!;
    }

    /// <summary>LO-01 con el cuerpo dado, tal cual.</summary>
    public Task<Reply> LoginAsync(string json) => SendAsync(Request(HttpMethod.Put, new Uri(simulator.LoginUrl), json), null);

    /// <summary>Un <c>GET</c> a una ruta de la API (relativa al prefijo), con o sin cuerpo y token.</summary>
    public Task<Reply> GetAsync(string path, string? json, string? bearer) => SendAsync(Request(HttpMethod.Get, Api(path), json), bearer);

    public Task<Reply> OrderAsync(string json, string? bearer) => SendAsync(Request(HttpMethod.Post, Api(LogawareSimulatorApp.TransportOrderPath), json), bearer);

    public void Dispose() => _http.Dispose();

    private Uri Api(string path) => new(simulator.ApiBaseUrl + path);

    private static HttpRequestMessage Request(HttpMethod method, Uri uri, string? json) => new(method, uri)
    {
        Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private async Task<Reply> SendAsync(HttpRequestMessage message, string? bearer)
    {
        using var request = message;
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var retryAfter = response.Headers.TryGetValues("Retry-After", out var values) ? values.Single() : null;
        return new Reply((int)response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), retryAfter);
    }

    internal sealed record Reply(int Status, string Body, string? RetryAfter = null)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;

        /// <summary>Los mensajes de <c>errors</c> del sobre.</summary>
        public IReadOnlyList<string> Errors => [.. Json.GetProperty("errors").EnumerateArray().Select(e => e.GetString()!)];
    }
}

/// <summary>Cuerpos de ORT-06 para las pruebas: una orden plana mínima válida según el esquema del Swagger y la anulación.</summary>
internal static class Orders
{
    public static string Valid(string erp, Action<Dictionary<string, object?>>? change = null)
    {
        var order = new Dictionary<string, object?>
        {
            ["clienteDctoIdentidadNumero"] = "20100412447", ["erpCodigo"] = erp, ["contactoMail"] = "operaciones@unimar.example", ["ftlltl"] = "F", ["valor"] = 1500.5m,
            ["categoriaCargaCodigoERP"] = "CAT-1", ["categoriaCargaNombre"] = "Categoria", ["tipoCargaCodigoERP"] = "TC-1",
            ["tipoCargaNombre"] = "Tipo", ["prioridadNombre"] = "BAJA", ["centroCostoCodigo"] = "CC-1", ["puntoaPunto"] = false,
            ["entregaTotalUnViaje"] = true, ["fechaInicioReq"] = "2026-01-15T08:30:00", ["fechaFinReq"] = "2026-01-15T18:30:00",
            ["cargas"] = new object[] { new { nombre = "Contenedor 40RH", undCantidadNombre = "Contenedor", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
            ["localRecojos"] = new object[] { new { localRecojoNombre = "Deposito", localRecojoDireccion = "Av 1", localRecojoUbigeo = "070101", localRecojoLatitud = "-12.05", localRecojoLongitud = "-77.1", ventanaHorariaInicio = "2026-01-15T08:30", ventanaHorariaFin = "2026-01-15T09:30" } },
            ["lugarEntregas"] = new object[] { new { localEntregaNombre = "Planta", localEntregaDireccion = "Av 2", localEntregaUbigeo = "070101", localEntregaLatitud = "-12.0", localEntregaLongitud = "-77.0", ventanaHorariaInicio = "2026-01-15T12:00", ventanaHorariaFin = "2026-01-15T13:00" } },
            ["planes"] = new object[]
            {
                new
                {
                    localRecojoNombre = "Deposito", localRecojoVentanaHorariaInicio = "2026-01-15T08:30", localRecojoVentanaHorariaFin = "2026-01-15T09:30",
                    localEntregaNombre = "Planta", localEntregaVentanaHorariaInicio = "2026-01-15T12:00:00", localEntregaVentanaHorariaFin = "2026-01-15T13:00:00",
                    cargas = new object[] { new { nombre = "Contenedor 40RH", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
                },
            },
        };
        change?.Invoke(order);
        return JsonSerializer.Serialize(order);
    }

    /// <summary>La anulación como la pide LOGAWARE: la orden completa con el evento «C».</summary>
    public static string Cancel(string erp, Action<Dictionary<string, object?>>? change = null) => Valid(erp, order =>
    {
        (order["evento"], order["notas"]) = ("C", "motivo");
        change?.Invoke(order);
    });

    /// <summary>Una anulación solo con la clave, el cliente y el motivo: LOGAWARE la rechaza.</summary>
    public static string ShortCancel(string erp) => JsonSerializer.Serialize(new { clienteDctoIdentidadNumero = "20100412447", erpCodigo = erp, evento = "C", notas = "motivo" });
}
