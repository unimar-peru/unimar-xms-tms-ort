using Unimar.Xms.Simulators.Logaware;

// Simulador de LOGAWARE como proceso (scripts/dev-infra/simulador-logaware.sh). Configuración: sección «Simulator» o variables
// Simulator__TokenLifetime, Simulator__AuthFailure, Simulator__OrtNumberInReply, Simulator__LockAfterFailedLogins, etc. La dirección
// por LGW_SIM_URL (por omisión http://127.0.0.1:18080): LO-01 en <url>/lms-mobile/api/LoginWebAPI y las APIs bajo <url>/test-api.
var options = new SimulatorOptions();
new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build().GetSection("Simulator").Bind(options);
var url = Environment.GetEnvironmentVariable("LGW_SIM_URL") ?? $"{Uri.UriSchemeHttp}://127.0.0.1:18080";
var app = LogawareSimulatorApp.Create(options, TimeProvider.System, url);
await app.RunAsync();
