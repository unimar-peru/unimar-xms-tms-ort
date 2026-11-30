using Unimar.Xms.Simulators.Logaware;

// Simulador de LOGAWARE como proceso (scripts/dev-infra/simulador-logaware.sh). Configuración: sección «Simulator» o variables
// Simulator__TokenLifetime, Simulator__AuthFailure, etc. La dirección por LGW_SIM_URL (por omisión http://127.0.0.1:18080).
var options = new SimulatorOptions();
new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build().GetSection("Simulator").Bind(options);
var url = Environment.GetEnvironmentVariable("LGW_SIM_URL") ?? $"{Uri.UriSchemeHttp}://127.0.0.1:18080";
var app = LogawareSimulatorApp.Create(options, TimeProvider.System, url);
await app.RunAsync();
