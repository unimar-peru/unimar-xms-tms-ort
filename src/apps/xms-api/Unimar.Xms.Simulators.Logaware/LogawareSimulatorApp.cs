using System.Reflection;
using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// El simulador de LOGAWARE como aplicación web mínima: <c>POST /api/Login/Login-01</c> (LO-01),
/// <c>POST /api/Customer/Customer-01</c> (CLI-01), <c>POST /api/Provider/Provider-01</c> (PRO-01) y
/// <c>POST /api/TransportOrder/TransportOrder-06</c> (ORT-06). Las rutas de LO-01, CLI-01 y PRO-01 son <b>propuesta</b> del
/// adaptador (el PDF v3 solo documenta la de ORT-06): se cierran contra el Swagger (B-02). Los
/// endpoints <c>/sim/*</c> son de control y consulta para pruebas y para quien opera el entorno local.
/// </summary>
public static class LogawareSimulatorApp
{
    /// <summary>Ruta de LO-01 (propuesta).</summary>
    public const string LoginPath = "/api/Login/Login-01";

    /// <summary>Ruta de CLI-01 (propuesta).</summary>
    public const string CustomerPath = "/api/Customer/Customer-01";

    /// <summary>Ruta de PRO-01, la consulta de proveedores con que se comprueba el transportista (propuesta).</summary>
    public const string CarrierPath = "/api/Provider/Provider-01";

    /// <summary>Documento con el que CLI-01 y PRO-01 responden 500: el fallo técnico de una consulta de maestros.</summary>
    public const string FailingDocument = "20555555555";

    /// <summary>Ruta de ORT-06 (consta en el PDF v3).</summary>
    public const string TransportOrderPath = "/api/TransportOrder/TransportOrder-06";

    /// <summary>Arma la aplicación sin iniciarla; <paramref name="urls"/> son las direcciones donde escuchará.</summary>
    public static WebApplication Create(SimulatorOptions options, TimeProvider time, params string[] urls)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(urls);
        var state = new SimulatorState(time);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(state);
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
            {
                state.RecordArrival(context.Request.Path.Value!);
            }

            await next().ConfigureAwait(false);
        });
        MapLogin(app, options, state);
        MapLookup(app, new Lookup(CustomerPath, options.KnownCustomers, "cliente", "El cliente no existe en LOGAWARE.", options), state);
        MapLookup(app, new Lookup(CarrierPath, options.KnownCarriers, "proveedor", "El proveedor no existe en LOGAWARE.", options), state);
        MapTransportOrder(app, options, state);
        MapControl(app, state);
        TestUms.Map(app, time);
        return app;
    }

    private static void MapLogin(WebApplication app, SimulatorOptions options, SimulatorState state) =>
        app.MapPost(LoginPath, async (HttpRequest request) =>
        {
            var body = await Body.ReadAsync(request).ConfigureAwait(false);
            var valid = body is { } json
                && json.TryGetProperty("usuario", out var user) && user.GetString() == options.Username
                && json.TryGetProperty("clave", out var password) && password.GetString() == options.Password;
            if (!valid)
            {
                return Replies.Error(StatusCodes.Status401Unauthorized, "Credenciales inválidas.");
            }

            var token = state.IssueToken(options.TokenLifetime);
            return options.InformExpiry
                ? Results.Json(new { token, expiraEn = (int)options.TokenLifetime.TotalSeconds })
                : Results.Json(new { token });
        });

    // CLI-01 y PRO-01 tienen la misma forma (propuesta): existe si el documento es conocido; 404 si no; 500 con el documento que falla.
    private static void MapLookup(WebApplication app, Lookup lookup, SimulatorState state) =>
        app.MapPost(lookup.Path, async (HttpRequest request) =>
        {
            var body = await Body.ReadAsync(request).ConfigureAwait(false);
            if (Auth.Check(request, new SimCall(body, lookup.Options, state)) is { } denied)
            {
                return denied;
            }

            var document = body is { } json && json.TryGetProperty("numeroIdentificacion", out var value) ? value.GetString() : null;
            if (document == FailingDocument)
            {
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }

            return document is not null && lookup.Known.Contains(document)
                ? Results.Json(new Dictionary<string, object> { ["resultado"] = true, [lookup.Entity] = new { numeroIdentificacion = document } })
                : Replies.Error(StatusCodes.Status404NotFound, lookup.NotFound);
        });

    private static void MapTransportOrder(WebApplication app, SimulatorOptions options, SimulatorState state) =>
        app.MapPost(TransportOrderPath, async (HttpRequest request, CancellationToken cancellationToken) =>
        {
            var body = await Body.ReadAsync(request).ConfigureAwait(false);
            if (Auth.Check(request, new SimCall(body, options, state)) is { } denied)
            {
                return denied;
            }

            return await OrderHandler.HandleAsync(new SimCall(body, options, state), cancellationToken).ConfigureAwait(false);
        });

    private static void MapControl(WebApplication app, SimulatorState state)
    {
        app.MapGet("/health", () => Results.Ok());
        app.MapGet("/sim/state", () => Results.Json(new { logins = state.Logins, orders = state.Orders, arrivals = state.Arrivals.Count, rateLimited = state.RateLimitedAt.Count }));
        app.MapPost("/sim/expire-tokens", () =>
        {
            state.ExpireAllTokens();
            return Results.NoContent();
        });
        app.MapPost("/sim/recover", (string? erp) =>
        {
            state.Recover(string.IsNullOrWhiteSpace(erp) ? null : erp);
            return Results.NoContent();
        });
        app.MapPost("/sim/reset", () =>
        {
            state.Reset();
            return Results.NoContent();
        });
        app.MapGet("/sim/example", () => Results.Text(Example(), "application/json"));
    }

    /// <summary>El «Ejemplo de solicitud» de la versión actualizada del PDF v3 (v0.2 de la interfaz), sin modificar.</summary>
    public static string Example()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("pdf-v3-ejemplo-solicitud.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>Una consulta de existencia de maestros del simulador (CLI-01, PRO-01).</summary>
/// <param name="Path">Ruta.</param>
/// <param name="Known">Documentos que reconoce.</param>
/// <param name="Entity">Nombre del objeto de la respuesta.</param>
/// <param name="NotFound">Mensaje del 404.</param>
/// <param name="Options">Parámetros del simulador (autenticación).</param>
internal sealed record Lookup(string Path, HashSet<string> Known, string Entity, string NotFound, SimulatorOptions Options);

/// <summary>Lo que el manejador de ORT-06 necesita de una llamada.</summary>
/// <param name="Body">Cuerpo JSON.</param>
/// <param name="Options">Parámetros del simulador.</param>
/// <param name="State">Estado en memoria.</param>
internal sealed record SimCall(JsonElement? Body, SimulatorOptions Options, SimulatorState State);

/// <summary>Lectura del cuerpo y respuestas comunes.</summary>
internal static class Body
{
    public static async Task<JsonElement?> ReadAsync(HttpRequest request)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body).ConfigureAwait(false);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal static class Replies
{
    public static IResult Error(int status, params string[] messages) => Results.Json(new { resultado = false, errores = messages }, statusCode: status);
}

/// <summary>Autenticación del simulador: el token viaja en <c>Authorization: Bearer</c> o en el campo <c>token</c> del cuerpo.</summary>
internal static class Auth
{
    public static IResult? Check(HttpRequest request, SimCall call)
    {
        var header = request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : null;
        if (token is null && call.Body is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("token", out var field))
        {
            token = field.GetString();
        }

        return call.State.IsValid(token) ? null : Denied(call.Options);
    }

    public static IResult Denied(SimulatorOptions options) => options.AuthFailure == AuthFailureStyle.TextOnly
        ? Results.Json(new { resultado = false, errores = new[] { "Token inválido o vencido." } })
        : Replies.Error(StatusCodes.Status401Unauthorized, "Token inválido o vencido.");
}
