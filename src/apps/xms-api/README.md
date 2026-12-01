# xms-api — servicio .NET de XMS

Backend de **XMS**, el broker que integra la suite con sistemas externos, sobre .NET 10 LTS con Clean Architecture y Minimal APIs ([D-003](../../../DECISIONS.md#decisiones-locales)). Es una sola app y un solo host; cada adaptador es un proyecto más. El Incremento 0 dejó los cimientos (capas, pruebas de arquitectura, salud, observabilidad y puertas locales); el **Incremento 1** (broker mínimo, sin lógica de LOGAWARE) añade el consumo de Kafka por adaptador, la correlación, la publicación por outbox y el adaptador de eco `ECO-TST-00` ([plan](../../../docs/02-diseno/plan-implementacion-xms-001.es.md)). El **Incremento 2** añade el adaptador `LGW-ORT-06` (LOGAWARE, ORT-06) con su simulador: validación, homologación, traducción, sesión LO-01, llamada, resiliencia y rastro, «100 % contra simulador, cierre condicional».

## Estructura

| Proyecto | Capa | Depende de |
| :--- | :--- | :--- |
| `Unimar.Xms.Domain` | Dominio con un solo paquete NuGet, `Unimar.Shells.Net.Ddd` (ADR-0247 §2.4.1, D-041): `AdapterCode`, `TransactionId`, `OrderId`, `ErpCodigo`, `OrderVersion` (Value Objects que heredan de `ValueObject<TValue>`), `OrderCorrelation` (correlación y guardia de versión), `Result` y `Error` | solo el paquete `Unimar.Shells.Net.Ddd` |
| `Unimar.Xms.Application` | Registro y módulos de adaptador, **tubería de pasos con comportamientos transversales propios** (registro por `LoggerAspect` y etapa y métricas por `StageAspect` de `Aop`, D-043 y D-044; span con el adaptador y circuit breaker como comportamientos propios), puertos (validar, homologar, verificar, traducir, sesión `IProviderSession`, llamar `IProviderGateway`, clasificar error, publicar resultado, circuit breaker, correlación, equivalencias `IEquivalenceCatalog` y lugares `ILocationDirectory`), caso de uso `OrderProcessor`, contratos de SIL y de salida | Domain (y los contratos del bloque de mensajería, sin transporte) |
| `Unimar.Xms.Infrastructure` | EF Core + SQL Server (`XmsDbContext`, migraciones), outbox/inbox/relay y consumo Kafka sobre `Unimar.Shells.Net.Messaging*`, clasificador de fallos | Application |
| `Unimar.Xms.Adapters.Eco.Tst00` | Adaptador de eco `ECO-TST-00`: prueba que el núcleo es componible sin ningún tipo de LOGAWARE | Application |
| `Unimar.Xms.Adapters.Common` | Piezas comunes a todo adaptador: especificaciones de validación (`Specification`) y gestor de sesión genérico (un solo inicio de sesión a la vez, renovación proactiva y reactiva) | Application |
| `Unimar.Xms.Adapters.Lgw` | Lo común a todo LOGAWARE: sesión LO-01, cliente HTTP resiliente, catálogo de errores por código y texto, comprobación del cliente por CLI-01 y secretos por referencia | Common |
| `Unimar.Xms.Adapters.Lgw.Ort06` | Adaptador `LGW-ORT-06`: lectura de la orden de SIL, validación, homologación, traductor a ORT-06 (ACL), verificación del RUC y pasarela | Lgw |
| `Unimar.Xms.Simulators.Logaware` | **Herramienta de prueba** (no es adaptador ni producto): simulador de LOGAWARE con todos los escenarios y el contrato del PDF v3 ejecutable | nada |
| `Unimar.Xms.Migrator` | Comando de despliegue que migra la base (`migrate`, `status`) | Infrastructure |
| `Unimar.Xms.Tools.DlqReplay` | **Herramienta de operación** (D-032, no entra al servicio): repite en su topic de origen las órdenes de `dlq.xms-<código>` con la misma clave y todas las cabeceras; simulacro por omisión. Se usa con [`scripts/ops/reprocesar-dlq.sh`](../../../scripts/ops/README.md) | Application |
| `Unimar.Xms.Presentation` | Host: `Program`, bootstrappers, archivos de configuración por adaptador, `GET /health`, `GET /health/ready` (sonda de disponibilidad real: base y, si hay Kafka, su metadata; propuesta en el estándar, D-038), observabilidad | Application, Infrastructure, adaptadores |
| `Unimar.Xms.*.Test` | Pruebas unitarias y de arquitectura de cada proyecto | su proyecto |
| `Unimar.Xms.Infrastructure.IntegrationTest` | SQL Server real (Testcontainers): migración, correlación, unicidad, concurrencia | Infrastructure |
| `Unimar.Xms.Tools.DlqReplay.IntegrationTest` | Kafka real (Testcontainers): clave y cabeceras preservadas, marca `xms-replay`, simulacro, tope, orden por clave | Tools.DlqReplay |
| `Unimar.Xms.Presentation.IntegrationTest` | Reglas de capas leídas de los `.csproj`, configuración JSON/YAML y **el eco de extremo a extremo con Kafka y SQL Server reales** | Presentation |

La dependencia solo apunta hacia adentro; las pruebas de arquitectura fallan si el dominio referencia infraestructura, Kafka, EF Core o HTTP, si un adaptador depende de algo más que de Application, si el núcleo contiene un tipo de LOGAWARE, o si un proyecto de adaptador no tiene su código en el registro.

## Cómo funciona el broker

1. **Consumo.** Cada adaptador **encendido** (`Xms:Adapters:<CÓDIGO>:Enabled`) tiene su grupo `xms-<código>` sobre `sil.job.event` (`ServiceOrderSent` de SIL, [D-055](../../../DECISIONS.md#decisiones-locales)), con orden por clave (id del expediente); atiende solo los envíos a su sistema destino (`LGW-ORT-06` → `LOGAWARE_TMS`). El host exige que cada adaptador encendido tenga módulo y fila en el registro; si no, no arranca.
2. **Dos transacciones cortas y la llamada fuera** ([D-027](../../../DECISIONS.md#decisiones-locales)). (1) Reservar: la correlación se abre o se actualiza con la guardia de versión y se confirma, en una transacción corta. (2) Llamar con la tubería del adaptador, **sin ninguna transacción ni conexión de base abierta**. (3) Cerrar: la marca del inbox (por `ce_id`), el desenlace y la fila del outbox se confirman juntos, en otra transacción corta. Una orden que cae entre (1) y (3) queda «en curso» y su reentrega la retoma; un vigilante la detecta y alerta ([D-028](../../../DECISIONS.md#decisiones-locales)).
3. **Tubería.** Validar, homologar, verificar con el tercero, traducir y llamar (cada paso tras su puerto; solo «verificar» y «llamar» llaman al tercero), envueltos por telemetría, registro y circuit breaker. En `LGW-ORT-06` el circuito lo aplica el adaptador a cada llamada HTTP real (el comportamiento de la tubería solo actúa con el eco); el reintento no es de la tubería: es el reintento en sitio del bloque de mensajería (paso 5). Un fallo deja la etapa en la excepción (`unimar.stage`) para la única línea de error del borde. Un rechazo de negocio es un resultado, no una excepción: se publica `rechazada` y no se reintenta.
4. **Resultado.** El relay publica el acuse de ADR-0304 en `xms.tms-order.event` (clave = `dispatchId`, `ce_type` `xms.tms-order.accepted`, `.rejected`, `.failed` antes de la DLQ, o `.cancelled` tras la anulación síncrona de `POST /api/v1/tms/order-cancellations`; [D-057](../../../DECISIONS.md#decisiones-locales), [D-058](../../../DECISIONS.md#decisiones-locales)), con `unimar.adapter.code/.family/.system` y el baggage W3C con el `transactionId` en las cabeceras.
5. **Fallos.** De la orden: 3 reintentos en sitio y a `dlq.xms-<código>` (la partición sigue). Del tercero (indisponible o circuito abierto): infraestructura, no cuenta contra el techo y pausa el consumo. Permanentes (mensaje mal formado): directos a la DLQ.

## Configuración por adaptador (D-012)

Un archivo por adaptador en `Unimar.Xms.Presentation/config/adapters/<CÓDIGO>.json` (por defecto) o `.yaml`/`.yml` (opcional), con el mismo modelo `Xms:Adapters:<CÓDIGO>:*` (`Enabled`, `CallTimeout`, `OrderTimeout` (tope de tiempo total de una orden, D-035), `CircuitBreaker:{FailureRatio, MinimumThroughput, SamplingDuration, BreakDuration}`). Un adaptador usa un solo formato; dos archivos del mismo código hacen fallar el arranque. Precedencia: archivo < variables de entorno < línea de comandos. La base llega por `ConnectionStrings__Xms` y Kafka por `Messaging__Kafka__BootstrapServers`; ninguna credencial va en archivos (S-43).

### `LGW-ORT-06`

Config en `Unimar.Xms.Presentation/config/adapters/LGW-ORT-06.json` (apagado por omisión; lo enciende el entorno con `Xms__Adapters__LGW-ORT-06__Enabled` y `...__BaseUrl`). Con adaptadores encendidos el host **exige** `Messaging:Kafka:BootstrapServers` y falla al arrancar si falta (`Xms:AllowInertConsumer=true` lo permite solo en desarrollo y pruebas, con advertencia en el registro); las opciones inválidas (`CallTimeout`, `CircuitBreaker:*`, `WindowTolerance`, `Defaults`, `ContainerSpecs`, `Endpoints`) también fallan al arrancar con su clave, y `BaseUrl` exige `https` salvo loopback (D-038). Las credenciales de LO-01 llegan **por referencia** (`Credentials:UsernameRef` y `PasswordRef` con `env:NOMBRE` o `file:/ruta`); un valor suelto hace fallar la validación. Las tablas de equivalencia y los lugares de MDM viven en `xms_homologation` (semillas de ejemplo en `scripts/dev-infra/semillas/lgw-ort06-homologacion.sql`). Contrato, matriz de pruebas y runbook: [contrato](../../../docs/02-diseno/contrato-lgw-ort06-xms-001.es.md), [matriz RF → CA → prueba](../../../docs/02-diseno/matriz-rf-ca-prueba-xms-001.es.md) y [runbook](../../../docs/05-entrega/runbook-xms-lgw-ort06.es.md).

## Añadir un adaptador

Un adaptador nuevo es un proyecto (con su módulo `IAdapterModule`) más **tres puntos de contacto con el núcleo y el host**: una fila en `AdapterCatalog` (en `Application`, que refleja el catálogo de adaptadores), una línea en `AdaptersBootstrapper` y una `ProjectReference` en `Unimar.Xms.Presentation`; además, la lista de la prueba `AdaptadoresRegistradosTest`. La tubería y los demás adaptadores no cambian. Los adaptadores del mismo proveedor hoy **no comparten** sesión, limitador ni breaker: ver la condición de salida de [ADR-XMS-001](../../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md).

## Código de adaptador

`<SIS>-<FAM>-<NN>` (por ejemplo `LGW-ORT-06`), con filtro por código exacto o por prefijo (`LGW-ORT`, `LGW`). El registro vive en `AdapterCatalog` y refleja el [catálogo de adaptadores](../../../docs/02-diseno/catalogo-adaptadores-xms.es.md) (propuesta). El atributo `unimar.adapter.code` en trazas y logs es **propuesta**, no estándar.

## Uso

Desde la raíz del repositorio:

```bash
dotnet build src/apps/xms-api/Unimar.Xms.slnx          # compila con SonarAnalyzer y avisos como error
dotnet test --solution src/apps/xms-api/Unimar.Xms.slnx # pruebas (Microsoft.Testing.Platform)
bash scripts/verify-local.sh fast                       # solución completa + build
bash scripts/verify-local.sh prepush                    # secretos, dependencias, build, pruebas y cobertura >= 80 %
bash scripts/coverage-dotnet.sh src/apps/xms-api --ci   # cobertura de Domain + Application
dotnet run --project src/apps/xms-api/Unimar.Xms.Presentation --launch-profile http
bash scripts/dev-infra/dev-infra.sh up                  # Kafka + SQL Server + observabilidad locales
bash scripts/dev-infra/migrar-local.sh                  # esquema, con el Migrator oficial
bash scripts/dev-infra/e2e-eco.sh                       # E2E local del eco: semillas, DLQ, correlación y rastro (el pre-push lo corre solo, D-037)
bash scripts/dev-infra/simulador-logaware.sh up         # LOGAWARE simulado en un proceso local (usuario y clave «simulador»)
bash scripts/dev-infra/e2e-lgw-ort06.sh                 # E2E local de LGW-ORT-06 contra el simulador: todos los casos
bash scripts/ops/reprocesar-dlq.sh --ayuda              # repetir órdenes de la cola de errores (simulacro por omisión; D-032)
```

Con Nx, desde `src/`: `npx nx run xms-api:build`, `:test`, `:coverage` o `:serve`.

Requisitos: Docker para las pruebas de integración (sin él se saltan con el motivo) y para el E2E (sin él el gate `e2e` del pre-push FALLA, D-037); SDK de .NET 10 (`global.json` en la raíz fija la banda 10.0 y Microsoft Testing Platform), `gitleaks` para el gate de secretos y, para los paquetes `Unimar.Shells.Net.*`, credencial del feed `unimar` (variable `NuGetPackageSourceCredentials_unimar`; nunca se versiona) o la caché local de NuGet.

## Observabilidad

Servicio `xms-acl`, espacio `xms`. Se exporta por OTLP solo si hay `Observability__Tracing__OtlpEndpoint` (ver [dev-infra](../../../scripts/dev-infra/README.md)). El `transactionId` (`TX-AAAA-XXXXXXXX`) de una petición HTTP lo **acuña** XMS y no adopta el del baggage `unimar.transaction.id` ni el de `X-Transaction-Id` ([ADR-0284](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0284-el-transaction-id-lo-acuna-el-primer-servidor-de-la-suite-y-no-se-adopta-nada-que-llegue-de-fuera.es.md), [D-040](../../../DECISIONS.md#decisiones-locales)); si el de fuera es válido queda como `parentTransactionId` en el log; va en la traza, el baggage y cada registro. `/health` no es una transacción funcional. El consumo de Kafka adopta el localizador del baggage del mensaje (o acuña uno si no llega ninguno válido) y lo propaga en el baggage del resultado.

**Rastro por adaptador** (`unimar.adapter.code/.family/.system`, **propuesta** D-006): están en las actividades (`xms.order.process`, `xms.pipeline.step`), en las métricas (`xms.orders.processed`, `xms.orders.discarded`, `unimar.aop.duration`/`unimar.aop.failures` por etapa (Meter `Unimar.Shells.Net.Aop`, D-044), `xms.orders.stale` del vigilante de órdenes huérfanas [D-028](../../../DECISIONS.md#decisiones-locales), `xms.order.phase.duration` y `xms.db.transactions.open` [D-029](../../../DECISIONS.md#decisiones-locales); y las de la shell `Resilience` (Meter `Unimar.Shells.Net.Resilience`, con la etiqueta `resilience.key` = código del adaptador): `unimar.resilience.circuit.opened` y `unimar.resilience.ratelimit.wait/.waited/.exhausted/.paused`, [D-045](../../../DECISIONS.md#decisiones-locales)), en cada línea de log (`adapterCode`, `adapterFamily`, `adapterSystem`, para filtrar por código exacto o por prefijo), en el cuerpo y las cabeceras del mensaje y en las columnas de la tabla de correlación. Las métricas del bloque de mensajería llevan el prefijo `xms.kafka.*` y `xms.outbox.*`; las alertas locales están en `scripts/dev-infra/prometheus/alertas-xms.yml`.

## Borde HTTP

Fuera de `Development`, XMS solo atiende los hosts declarados en `AllowedHosts` (con `*`, vacío o sin declarar **no arranca**), redirige HTTP a HTTPS con 308 si conoce su puerto HTTPS y emite HSTS con rampa ([ADR-0258](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0258-fuera-de-la-estacion-la-api-se-sirve-solo-por-https-con-sus-hosts-declarados.es.md), [D-040](../../../DECISIONS.md#decisiones-locales)). Las sondas `/health` y `/health/ready` pasan por el mismo filtro: el orquestador debe mandar un `Host` declarado. Un fallo de arranque sale enmascarado (cadenas de conexión y credenciales como `[REDACTED]`, [ADR-0193](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0193-el-dato-personal-no-llega-al-log.es.md)). El detalle de operación está en el [runbook](../../../docs/05-entrega/runbook-xms-lgw-ort06.es.md#13-borde-http-hosts-declarados-y-https-d-040).

## Cobertura y suelos

Cobertura mínima de líneas del 80 % sobre Domain + Application ([D-007](../../../DECISIONS.md#decisiones-locales), valor de `unimar-unilog` adoptado como decisión local propuesta) y, además, **sobre los adaptadores** por separado ([D-025](../../../DECISIONS.md#decisiones-locales)). `suelos-pruebas.txt` fija el mínimo de pruebas por proyecto y solo se sube.
