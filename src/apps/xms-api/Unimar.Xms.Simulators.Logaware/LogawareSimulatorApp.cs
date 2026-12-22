using System.Reflection;
using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// El simulador de LOGAWARE como aplicación web mínima, con el transporte del contrato real (Swagger y prueba en vivo del
/// 2026-12-18): <c>PUT /lms-mobile/api/LoginWebAPI</c> (LO-01, en la raíz, como el host de inicio de sesión de LOGAWARE) y, bajo
/// <see cref="SimulatorOptions.ApiPathBase"/> (<c>/test-api</c>), <c>GET /api/Client/Client-01</c> (CLI-01),
/// <c>GET /api/Supplier/Supplier-01</c> (PRO-01) y <c>POST /api/TransportOrder/TransportOrder-06</c> (ORT-06), con el sobre
/// <c>{"errors", "data", "isSuccess"}</c>. El cuerpo de ORT-06 es la orden plana del Swagger y se valida contra su esquema
/// (<see cref="OrtContract"/>). Los endpoints <c>/sim/*</c> son de control y consulta para pruebas y para quien opera el entorno local;
/// <c>/sim/example</c> sirve una orden de ejemplo con los datos del entorno de pruebas de LOGAWARE (UNITST) y <c>/sim/swagger</c> el
/// extracto del Swagger con que se valida.
/// </summary>
public static class LogawareSimulatorApp
{
    /// <summary>Ruta de LO-01, en la raíz (fuera del prefijo de las APIs).</summary>
    public const string LoginPath = "/lms-mobile/api/LoginWebAPI";

    /// <summary>Ruta de CLI-01, relativa al prefijo de las APIs.</summary>
    public const string CustomerPath = "/api/Client/Client-01";

    /// <summary>Ruta de PRO-01, la consulta de proveedores con que se comprueba el transportista, relativa al prefijo de las APIs.</summary>
    public const string CarrierPath = "/api/Supplier/Supplier-01";

    /// <summary>Documento con el que CLI-01 responde 500: el fallo técnico de una consulta de maestros.</summary>
    public const string FailingDocument = "20555555555";

    /// <summary>Ruta de ORT-06, relativa al prefijo de las APIs.</summary>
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
        // Las llegadas se anotan con la ruta relativa al prefijo de las APIs (CustomerPath, CarrierPath, TransportOrderPath) y la de LO-01.
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (path.StartsWithSegments(options.ApiPathBase, StringComparison.Ordinal, out var rest) && rest.StartsWithSegments("/api", StringComparison.Ordinal))
            {
                state.RecordArrival(rest.Value!);
            }
            else if (path.Equals(LoginPath, StringComparison.Ordinal))
            {
                state.RecordArrival(LoginPath);
            }

            await next().ConfigureAwait(false);
        });
        MapLogin(app, options, state);
        var api = app.MapGroup(options.ApiPathBase);
        MapCustomers(api, options, state);
        MapCarriers(api, options, state);
        MapTransportOrder(api, options, state);
        MapControl(app, state);
        TestUms.Map(app, time);
        return app;
    }

    // LO-01 real: PUT con {UserName, Password, CompanyCode} en PascalCase; responde 200 también al rechazar, con Successful falso.
    // La forma del rechazo (Errors con un texto, Token nulo) y el bloqueo tras LockAfterFailedLogins fallos seguidos son SUPUESTO:
    // no se probó un rechazo contra LOGAWARE para no bloquear la cuenta.
    private static void MapLogin(WebApplication app, SimulatorOptions options, SimulatorState state) =>
        app.MapPut(LoginPath, async (HttpRequest request) =>
        {
            if (IsLocked(options, state))
            {
                return Results.Json(new LoginReply([LockedMessage], null, null, null, false), Replies.PascalCase);
            }

            var body = await Body.ReadAsync(request).ConfigureAwait(false);
            var valid = body is { ValueKind: JsonValueKind.Object } json
                && Text(json, "UserName") == options.Username
                && Text(json, "Password") == options.Password
                && Text(json, "CompanyCode") == options.CompanyCode;
            if (!valid)
            {
                state.RecordFailedLogin();
                return Results.Json(new LoginReply(["Usuario, clave o compañía incorrectos."], null, null, null, false), Replies.PascalCase);
            }

            state.RecordSuccessfulLogin();
            var token = state.IssueToken(options.TokenLifetime);
            var service = $"{request.Scheme}://{request.Host}{options.ApiPathBase}";
            return Results.Json(new LoginReply([], token, options.Username, service, true), Replies.PascalCase);
        });

    // CLI-01 real: GET con {"identificador": RUC} en el cuerpo (un cuerpo vacío o {} lista todos); data es una lista, vacía si no hay.
    private static void MapCustomers(RouteGroupBuilder api, SimulatorOptions options, SimulatorState state) =>
        api.MapGet(CustomerPath, async (HttpRequest request) =>
        {
            var body = await Body.ReadAsync(request).ConfigureAwait(false);
            if (Auth.Check(request, new SimCall(body, options, state)) is { } denied)
            {
                return denied;
            }

            var document = body is { ValueKind: JsonValueKind.Object } json ? Text(json, "identificador") : null;
            if (document == FailingDocument)
            {
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }

            var customers = options.KnownCustomers
                .Where(known => document is null || known == document)
                .Order(StringComparer.Ordinal)
                .Select(known => new
                {
                    numero = Number(known),
                    nombre = Names.GetValueOrDefault(known, $"CLIENTE {known}"),
                    erpCodigo = known,
                    identificador = known,
                    locales = Array.Empty<object>(),
                    contratos = Array.Empty<object>(),
                    encargados = Array.Empty<object>(),
                });
            return Replies.Ok(customers.ToArray());
        });

    // PRO-01 real: GET sin cuerpo; lista todos los proveedores y el cliente filtra por identificador.
    private static void MapCarriers(RouteGroupBuilder api, SimulatorOptions options, SimulatorState state) =>
        api.MapGet(CarrierPath, (HttpRequest request) =>
        {
            if (Auth.Check(request, new SimCall(null, options, state)) is { } denied)
            {
                return denied;
            }

            var suppliers = options.KnownCarriers
                .Order(StringComparer.Ordinal)
                .Select(known => new
                {
                    proveedorGUID = Guid.Empty,
                    numero = Number(known),
                    nombre = Names.GetValueOrDefault(known, $"PROVEEDOR {known}"),
                    erpCodigo = known,
                    identificador = known,
                    propiedad = "T",
                    tipo = "C",
                });
            return Replies.Ok(suppliers.ToArray());
        });

    /// <summary>Mensaje de LO-01 con la cuenta bloqueada (SUPUESTO: LOGAWARE no ha dicho cómo avisa del bloqueo).</summary>
    public const string LockedMessage = "Cuenta bloqueada por intentos fallidos.";

    private static bool IsLocked(SimulatorOptions options, SimulatorState state) =>
        options.LockAfterFailedLogins > 0 && state.FailedLogins >= options.LockAfterFailedLogins;

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Number(string document) => $"2026{document[^6..]}";

    // Los nombres de los maestros del entorno de pruebas de LOGAWARE (UNITST), tal como los devolvió la prueba en vivo del 2026-12-18.
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["20104420282"] = "AGROINDUSTRIAS AIB S.A",
        ["20601258481"] = "N TRANS S.A.C.",
        ["20609452693"] = "LOGISTICA HERELSA S.A.C.",
    };

    private static void MapTransportOrder(RouteGroupBuilder api, SimulatorOptions options, SimulatorState state) =>
        api.MapPost(TransportOrderPath, async (HttpRequest request, CancellationToken cancellationToken) =>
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
        app.MapGet("/sim/state", () => Results.Json(new { logins = state.Logins, failedLogins = state.FailedLogins, orders = state.Orders, arrivals = state.Arrivals.Count, rateLimited = state.RateLimitedAt.Count }));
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
        app.MapGet("/sim/swagger", () => Results.Text(OrtContract.Swagger(), "application/json"));
    }

    /// <summary>Nombre del recurso incrustado con la orden de ejemplo.</summary>
    public const string ExampleResource = "ejemplo-ort06-unitst.json";

    /// <summary>
    /// Una orden de ORT-06 de ejemplo, plana y válida contra el esquema del Swagger, con los datos del entorno de pruebas de LOGAWARE
    /// (UNITST): cliente 20104420282, transportista 20601258481, centro de costo OPE, locales DPW y PLANTA CHINCHA, unidad «Unidades» y
    /// tipo y categoría «General». Los códigos ERP de tipo y categoría van como <c>POR-CONFIRMAR</c>: en UNITST el catálogo los trae
    /// nulos y el Swagger los exige (pregunta abierta a LOGAWARE).
    /// </summary>
    public static string Example()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ExampleResource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>La respuesta de LO-01, con los nombres del contrato real (PascalCase).</summary>
internal sealed record LoginReply(string[] Errors, string? Token, string? UserName, string? URLService, bool Successful);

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

/// <summary>El sobre real de las APIs de LOGAWARE: <c>{"errors": […], "data": …, "isSuccess": …}</c>.</summary>
internal static class Replies
{
    /// <summary>Opciones JSON sin política de nombres: LO-01 responde en PascalCase.</summary>
    public static readonly JsonSerializerOptions PascalCase = new() { PropertyNamingPolicy = null };

    public static IResult Ok(object? data) => Results.Json(new { errors = Array.Empty<string>(), data, isSuccess = true });

    public static IResult Accepted() => Results.Json(new { errors = Array.Empty<string>(), isSuccess = true });

    public static IResult Accepted(string ortNumero) => Results.Json(new { errors = Array.Empty<string>(), ortNumero, isSuccess = true });

    public static IResult Error(int status, params string[] messages) => Results.Json(new { errors = messages, isSuccess = false }, statusCode: status);
}

/// <summary>Autenticación del simulador: el token viaja solo en <c>Authorization: Bearer</c> (el Swagger declara el esquema Bearer).</summary>
internal static class Auth
{
    public static IResult? Check(HttpRequest request, SimCall call)
    {
        var header = request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : null;
        return call.State.IsValid(token) ? null : Denied(call.Options);
    }

    public static IResult Denied(SimulatorOptions options) => options.AuthFailure == AuthFailureStyle.TextOnly
        ? Replies.Error(StatusCodes.Status200OK, "Token inválido o vencido.")
        : Results.StatusCode(StatusCodes.Status401Unauthorized);
}
