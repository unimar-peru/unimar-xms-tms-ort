using Unimar.Xms.TestSupport;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Infrastructure.Messaging;
using Unimar.Xms.Presentation.IntegrationTest.Arquitectura;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>El límite de llamadas y el plazo del manejador con que arranca el host de prueba de LOGAWARE (D-033, D-034).</summary>
/// <param name="PermitsPerSecond">Llamadas por segundo en régimen sostenido.</param>
/// <param name="Burst">Ráfaga del cubo de fichas.</param>
/// <param name="MaxWait">Tope de espera de una llamada por su turno.</param>
/// <param name="HandlerTimeout">Plazo del manejador del bloque de mensajería: debe cubrir <paramref name="MaxWait"/> + plazo HTTP + margen.</param>
public sealed record LogawareLimits(double PermitsPerSecond, int Burst, TimeSpan MaxWait, TimeSpan HandlerTimeout)
{
    /// <summary>Tope de la orden (D-035); sin indicarlo, el plazo del manejador menos 15 s.</summary>
    public TimeSpan? OrderTimeout { get; init; }

    /// <summary>El cupo por ventana. Por omisión no estorba: las pruebas de ráfaga hacen más de 60 llamadas.</summary>
    public (int Limit, TimeSpan Window) Quota { get; init; } = (100_000, TimeSpan.FromHours(1));

    /// <summary><c>max.poll.interval.ms</c> del consumidor.</summary>
    public TimeSpan MaxPollInterval { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>El host de XMS con <c>LGW-ORT-06</c> encendido contra el simulador de LOGAWARE, con esperas y circuito cortos.</summary>
public sealed class LogawareHostFactory(string bootstrapServers, string connectionString, RunningSimulator simulator, LogawareLimits? limits = null) : XmsHostFactory(bootstrapServers, connectionString)
{
    public const int RateLimitPerSecond = 10;
    public const int RateLimitBurst = 3;

    /// <summary>Por omisión: 10 por segundo, ráfaga 3, espera de hasta 30 s y manejador de 60 s (30 + 5 de plazo HTTP + 10 de margen = 45 s).</summary>
    public static readonly LogawareLimits Default = new(RateLimitPerSecond, RateLimitBurst, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));

    private readonly LogawareLimits _limits = limits ?? Default;

    protected override IReadOnlyDictionary<string, string> AdapterSettings() => new Dictionary<string, string>
    {
        ["Xms:Adapters:LGW-ORT-06:Enabled"] = "true",
        // Como en LOGAWARE: las APIs bajo /test-api y LO-01 en su propia URL.
        ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = simulator.ApiBaseUrl,
        ["Xms:Adapters:LGW-ORT-06:LoginUrl"] = simulator.LoginUrl,
        ["Xms:Adapters:LGW-ORT-06:CallTimeout"] = "00:00:05",
        // El breaker mide llamadas HTTP reales: sesión, CLI-01 y PRO-01 sin caché (PRO-01 solo si la orden trae transportista) y ORT-06. Con 4 de muestra mínima, un solo 5xx no abre el
        // circuito (la orden que se recupera sigue acertando) y tres intentos fallidos seguidos sí.
        ["Xms:Adapters:LGW-ORT-06:CircuitBreaker:MinimumThroughput"] = "4",
        ["Xms:Adapters:LGW-ORT-06:CircuitBreaker:SamplingDuration"] = "00:00:01",
        ["Xms:Adapters:LGW-ORT-06:CircuitBreaker:BreakDuration"] = "00:00:00.600",
        // D-036: candado de líder con latidos de un segundo (sin esperas inútiles de relevo en cada arranque de la prueba).
        ["Xms:Adapters:LGW-ORT-06:Leader:AcquireInterval"] = "00:00:01",
        ["Xms:Adapters:LGW-ORT-06:Leader:HeartbeatInterval"] = "00:00:01",
        ["Xms:Adapters:LGW-ORT-06:Leader:HeartbeatTimeout"] = "00:00:01",
        // Límite de llamadas a LOGAWARE (D-033): 10 por segundo y ráfaga de 3, por debajo de lo que el consumidor de una partición
        // alcanzaría solo: la ráfaga de 60 órdenes de la prueba del limitador se mide en segundos y las demás pruebas (una o dos órdenes) ni lo notan. La pausa por omisión (429 sin Retry-After) es corta.
        ["Xms:Adapters:LGW-ORT-06:RateLimit:PermitsPerSecond"] = _limits.PermitsPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Xms:Adapters:LGW-ORT-06:RateLimit:Burst"] = _limits.Burst.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait"] = _limits.MaxWait.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
        ["Xms:Adapters:LGW-ORT-06:RateLimit:DefaultPause"] = "00:00:02",
        ["Xms:Adapters:LGW-ORT-06:Quota:Limit"] = _limits.Quota.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Xms:Adapters:LGW-ORT-06:Quota:Window"] = _limits.Quota.Window.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
        ["Xms:Adapters:LGW-ORT-06:Quota:PauseWithoutRetryAfter"] = "00:00:02",
        ["Messaging:Kafka:MaxPollInterval"] = _limits.MaxPollInterval.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
        // D-034: el plazo del manejador es explícito y mayor que MaxWait + CallTimeout + margen (el arranque lo exige).
        ["Messaging:Kafka:HandlerTimeout"] = _limits.HandlerTimeout.ToString("c", System.Globalization.CultureInfo.InvariantCulture),
        // D-035: el tope de la orden (90 s por omisión) haría exigir un manejador de más de 100 s; se fija por debajo del manejador menos el margen.
        ["Xms:Adapters:LGW-ORT-06:OrderTimeout"] = (_limits.OrderTimeout ?? _limits.HandlerTimeout - TimeSpan.FromSeconds(15)).ToString("c", System.Globalization.CultureInfo.InvariantCulture),
    };
}

/// <summary>
/// El broker real (Kafka y SQL Server en contenedores) con el simulador de LOGAWARE en proceso y las semillas de homologación del repositorio
/// (<c>scripts/dev-infra/semillas/lgw-ort06-homologacion.sql</c>, una sola fuente). Colección aparte de la del eco: así los acuses de
/// los dos adaptadores no se mezclan en el topic compartido.
/// </summary>
public class LogawareBrokerEnvironment : BrokerEnvironment
{
    public const string LogawareDeadLetterTopic = "dlq.xms-lgw-ort-06";
    public const string UserVariable = "XMS_LGW_USER";
    public const string PasswordVariable = "XMS_LGW_PASSWORD";
    public const string CompanyVariable = "XMS_LGW_COMPANY";

    private readonly ConcurrentDictionary<string, int> _openTransactionsWhenCalled = new(StringComparer.Ordinal);

    public RunningSimulator Simulator { get; private set; } = null!;

    /// <summary>
    /// Transacciones de usuario abiertas en la base de XMS (de cualquier sesión que no sea el relay ni esta consulta) en el instante en
    /// que ORT-06 recibió la orden de este <c>erpCodigo</c>; <c>null</c> si nunca la recibió. Debe ser 0: la llamada al tercero no
    /// retiene una conexión con transacción (D-027).
    /// </summary>
    public int? OpenTransactionsWhenCalled(string erpCodigo) =>
        _openTransactionsWhenCalled.TryGetValue(erpCodigo, out var open) ? open : null;

    private async Task SampleOpenTransactionsAsync(string erpCodigo, CancellationToken cancellationToken)
    {
        await using var db = CreateContext();
        var relay = XmsMessaging.OutboxRelayApplicationName;
        var open = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value]
            FROM sys.dm_tran_session_transactions t
            JOIN sys.dm_exec_sessions s ON s.session_id = t.session_id
            WHERE s.is_user_process = 1 AND s.session_id <> @@SPID AND s.database_id = DB_ID() AND s.program_name <> {relay}
            """).SingleAsync(cancellationToken);
        _openTransactionsWhenCalled[erpCodigo] = open;
    }

    protected override string[] TopicsToCreate => [ServiceOrderSentContract.Topic, TmsOrderAcknowledgementContract.Topic, LogawareDeadLetterTopic, MdmPartyStateContract.Topic, "dlq." + MdmPartyStateContract.ConsumerGroup];

    public override async ValueTask InitializeAsync()
    {
        // El simulador responde con la forma real (ortNumero en la raíz): el acuse lo lleva y las pruebas lo comparan; la aceptación sin
        // número la ejerce el escenario NONUM.
        Simulator = await RunningSimulator.StartAsync(new SimulatorOptions { LateDelay = TimeSpan.FromMilliseconds(200), RetryAfter = TimeSpan.FromSeconds(2), OnOrderReceived = SampleOpenTransactionsAsync });
        // Las credenciales llegan por referencia (env:), como en producción; el simulador solo acepta estas, de prueba.
        Environment.SetEnvironmentVariable(UserVariable, "simulador");
        Environment.SetEnvironmentVariable(PasswordVariable, "simulador");
        Environment.SetEnvironmentVariable(CompanyVariable, "UNITST");
        await base.InitializeAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Simulator.DisposeAsync();
    }

    protected override XmsHostFactory CreateHost() => new LogawareHostFactory(BootstrapServers, ConnectionString, Simulator);

    protected override async Task SeedAsync()
    {
        var script = Path.GetFullPath(Path.Combine(SolutionLayout.RootDirectory(), "..", "..", "..", "scripts", "dev-infra", "semillas", "lgw-ort06-homologacion.sql"));
        await using var db = CreateContext();
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(script));
    }
}

[CollectionDefinition(Name)]
public sealed class LogawareBrokerCollection : ICollectionFixture<LogawareBrokerEnvironment>
{
    public const string Name = "LogawareBroker";
}

/// <summary>
/// El mismo entorno con el limitador al límite (2 llamadas por segundo, ráfaga 1, espera de 0,3 s: una orden agota la espera al pedir su
/// segunda llamada) y un plazo de manejador explícito que lo cubre (D-034). Colección aparte: es otro host, con su Kafka y su SQL Server.
/// </summary>
public sealed class LogawareWaitExhaustedBrokerEnvironment : LogawareBrokerEnvironment
{
    public static readonly LogawareLimits Limits = new(PermitsPerSecond: 2, Burst: 1, MaxWait: TimeSpan.FromMilliseconds(300), HandlerTimeout: TimeSpan.FromSeconds(20));

    protected override XmsHostFactory CreateHost() => new LogawareHostFactory(BootstrapServers, ConnectionString, Simulator, Limits);
}

// Sin paralelismo: esta colección agota a propósito la espera del limitador y el Meter de XmsTelemetry es estático y compartido por todos los
// hosts del proceso; en paralelo, sus contadores «exhausted» (mismo adaptador LGW-ORT-06) se colaban en las pruebas de LogawareBroker.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LogawareWaitExhaustedBrokerCollection : ICollectionFixture<LogawareWaitExhaustedBrokerEnvironment>
{
    public const string Name = "LogawareWaitExhaustedBroker";
}

/// <summary>El mismo entorno con la base como nace en QA, UAT o PRODUCCIÓN: recién migrada y solo con la homologación oficial, sin semillas de prueba.</summary>
public sealed class LogawareOfficialSeedBrokerEnvironment : LogawareBrokerEnvironment
{
    protected override async Task SeedAsync()
    {
        var script = Path.Combine(SolutionLayout.RootDirectory(), "Unimar.Xms.Migrator", "Seed", "lgw-ort06-homologacion-oficial.sql");
        await using var db = CreateContext();
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(script));
    }
}

[CollectionDefinition(Name)]
public sealed class LogawareOfficialSeedBrokerCollection : ICollectionFixture<LogawareOfficialSeedBrokerEnvironment>
{
    public const string Name = "LogawareOfficialSeedBroker";
}

/// <summary>
/// El mismo entorno con un cupo de 6 llamadas cada 50 s (56 con la espera del limitador y el plazo HTTP) y un <c>max.poll.interval.ms</c> de 49 s,
/// menor que la espera: si el consumidor dejara de sondear mientras espera cupo, el bróker lo expulsaría. Colección aparte: es otro host.
/// </summary>
public sealed class LogawareQuotaBrokerEnvironment : LogawareBrokerEnvironment
{
    public static readonly LogawareLimits Limits = new(PermitsPerSecond: 10, Burst: 5, MaxWait: TimeSpan.FromSeconds(1), HandlerTimeout: TimeSpan.FromSeconds(12))
    {
        OrderTimeout = TimeSpan.FromSeconds(1.9),
        Quota = (6, TimeSpan.FromSeconds(50)),
        MaxPollInterval = TimeSpan.FromSeconds(49),
    };

    protected override XmsHostFactory CreateHost() => new LogawareHostFactory(BootstrapServers, ConnectionString, Simulator, Limits);
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LogawareQuotaBrokerCollection : ICollectionFixture<LogawareQuotaBrokerEnvironment>
{
    public const string Name = "LogawareQuotaBroker";
}

/// <summary>
/// Las semillas del E2E de LGW-ORT-06: las mismas formas que publica <c>scripts/dev-infra/semillas/sembrar-lgw-ort06.sh</c>. El cliente
/// CLI-0001 tiene mapeo en <c>lgw-ort06-homologacion.sql</c> (D-061); la orden de ejemplo no trae transportista terrestre.
/// </summary>
public static class LogawareSeeds
{
    public static string NewOrderId() => $"ORD-{Guid.NewGuid():N}";

    /// <summary>Un <c>erpCodigo</c> de hasta 20 caracteres cuyo escenario elige el simulador (<c>SIM-&lt;ESCENARIO&gt;-xxxxxxxx</c>).</summary>
    public static string Erp(string scenario) => $"SIM-{scenario}-{Guid.NewGuid().ToString("N")[..8]}";

    public static JsonObject Data(Action<JsonObject>? change = null)
    {
        var data = JsonNode.Parse("""
            {
              "tipoOperacion": "EXPO",
              "expediente": "exp-2026-0001",
              "booking": "bkg 123456",
              "cliente": { "codigo": "CLI-0001", "ruc": "20100412447", "contacto": { "nombre": "Juan Perez", "correo": "jperez@cliente.pe", "celular": "999-123-456" } },
              "tipoCarga": "PALTA-HASS", "tipoCargaNombre": "Palta Hass", "categoriaCarga": "AGRO", "categoriaCargaNombre": "Agro", "tipoServicio": "EXPO", "centroCosto": "CALLAO",
              "prioridad": "media", "valorReferencial": 150000.5, "refrigerada": true,
              "contenedores": [ { "tipoIso": "40RH", "cantidad": 2, "pesoKg": 52000.5 }, { "tipoIso": "20GP", "cantidad": 1, "pesoKg": 21000 } ],
              "ubicaciones": { "depositoTemporal": "DEP-CALLAO-01", "planta": "PLA-AGRO-01", "terminal": "TER-APM-01" },
              "citas": {
                "retiroVacio": { "inicio": "2026-12-01T13:00:00Z" },
                "llenado": { "inicio": "2026-12-01T18:00:00Z", "fin": "2026-12-01T20:30:00Z" },
                "ingresoPuerto": { "inicio": "2026-12-02T14:00:00Z" },
                "cutOff": "2026-12-02T22:00:00Z"
              },
              "notas": "Carga delicada",
              "maritimo": { "naviera": "msc", "nave": "msc anna", "viaje": "fx123a", "etd": "2026-12-04T05:00:00Z", "pol": "pecll", "pod": "nlrtm" },
              "reefer": { "temperatura": "-0.5", "ventilacion": "15", "coldTreatment": true }
            }
            """)!.AsObject();
        change?.Invoke(data);
        return data;
    }

    /// <summary>Una versión de la orden con sus datos; sin datos, la orden de ejemplo.</summary>
    public sealed record OrderVersion(long Number, JsonObject? Payload = null)
    {
        /// <summary>El correo de quien transfiere; nulo, el evento no lo trae.</summary>
        public string? SenderEmail { get; init; } = SilPhoto.SenderEmail;
    }

    public static SilEvent Issued(string order, string erp, long version) => Issued(order, erp, new OrderVersion(version));

    public static SilEvent Issued(string order, string erp, OrderVersion version) =>
        new(ServiceOrderSentContract.EventType, SilPhoto.JobId(order), SilPhoto.Json(SilPhoto.Build(new SilPhotoSpec
        {
            OrderId = order, Erp = erp, RequestVersion = version.Number, Order = version.Payload ?? Data(), SenderEmail = version.SenderEmail,
        })))
        {
            Order = order,
        };
}
