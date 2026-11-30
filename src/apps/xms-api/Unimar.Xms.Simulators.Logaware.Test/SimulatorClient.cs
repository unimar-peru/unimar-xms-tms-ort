using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>Cliente de pruebas del simulador: habla HTTP real contra el simulador en proceso.</summary>
internal sealed class SimulatorClient(RunningSimulator simulator, SimulatorOptions options) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri(simulator.BaseUrl) };

    public async Task<string> LoginAsync()
    {
        var reply = await PostAsync(LogawareSimulatorApp.LoginPath, JsonSerializer.Serialize(new { usuario = options.Username, clave = options.Password }), null);
        using var document = JsonDocument.Parse(reply.Body);
        return document.RootElement.GetProperty("token").GetString()!;
    }

    public async Task<Reply> PostAsync(string path, string json, string? bearer)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var retryAfter = response.Headers.TryGetValues("Retry-After", out var values) ? values.Single() : null;
        return new Reply((int)response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), retryAfter);
    }

    public Task<Reply> OrderAsync(string json, string? bearer) => PostAsync(LogawareSimulatorApp.TransportOrderPath, json, bearer);

    public void Dispose() => _http.Dispose();

    internal sealed record Reply(int Status, string Body, string? RetryAfter = null)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    }
}

/// <summary>Cuerpos de ORT-06 para las pruebas: una orden mínima válida según el PDF v3 y la anulación.</summary>
internal static class Orders
{
    public static string Valid(string erp, Action<Dictionary<string, object?>>? change = null)
    {
        var header = new Dictionary<string, object?>
        {
            ["clienteDctoIdentidadNumero"] = "20100412447", ["erpCodigo"] = erp, ["ftlltl"] = "F", ["valor"] = 1500.5m,
            ["categoriaCargaCodigoERP"] = "CAT-1", ["categoriaCargaNombre"] = "Categoria", ["tipoCargaCodigoERP"] = "TC-1",
            ["tipoCargaNombre"] = "Tipo", ["prioridadNombre"] = "BAJA", ["centroCostoCodigo"] = "CC-1", ["puntoaPunto"] = false,
            ["entregaTotalUnViaje"] = true, ["fechaInicioReq"] = "2026-01-15T08:30:00", ["fechaFinReq"] = "2026-01-15T18:30:00",
            ["carga"] = new object[] { new { nombre = "Contenedor 40RH", undCantidadNombre = "Contenedor", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
            ["recojo"] = new object[] { new { localRecojoNombre = "Deposito", localRecojoDireccion = "Av 1", localRecojoUbigeo = "070101", localRecojoLatitud = "-12.05", ortRECLocalLongitud = "-77.1", ventanaHorariaInicio = "2026-01-15T08:30", ventanaHorariaFin = "2026-01-15T09:30" } },
            ["entrega"] = new object[] { new { localEntregaNombre = "Planta", localEntregaDireccion = "Av 2", localEntregaUbigeo = "070101", localEntregaLatitud = "-12.0", localEntregaLongitud = "-77.0", ventanaHorariaInicio = "2026-01-15T12:00", ventanaHorariaFin = "2026-01-15T13:00" } },
            ["plan"] = new object[]
            {
                new
                {
                    localRecojoNombre = "Deposito", localRecojoVentanaHorariaInicio = "2026-01-15T08:30", localRecojoVentanaHorariaFin = "2026-01-15T09:30",
                    localEntregaNombre = "Planta", localEntregaVentanaHorariaInicio = "2026-01-15T12:00:00", localEntregaVentanaHorariaFin = "2026-01-15T13:00:00",
                    cargas = new object[] { new { nombre = "Contenedor 40RH", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
                },
            },
        };
        change?.Invoke(header);
        return JsonSerializer.Serialize(new { cabecera = new[] { header } });
    }

    public static string Cancel(string erp) => JsonSerializer.Serialize(new { cabecera = new[] { new { clienteDctoIdentidadNumero = "20100412447", erpCodigo = erp, evento = "C", notas = "motivo" } } });
}
