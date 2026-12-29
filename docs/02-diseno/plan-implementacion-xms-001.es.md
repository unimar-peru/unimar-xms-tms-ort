# Plan de implementación de XMS — base del broker y primer adaptador (LOGAWARE, ORT-06)

> **Artefacto:** Plan de implementación (documento de diseño)
> **Identificador:** `PLAN-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador
> **Versión:** 0.4.10
> **Plantilla canónica:** sin plantilla canónica (el estándar `unimar-core` 1.116.0 no trae plantilla de plan de implementación; las que existen son de plan de performance y de despliegue)
> **Deriva de:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md), [visión de producto](../01-concepcion/vision-producto-xms.es.md) y [backlog](../01-concepcion/backlog-agil-xms-001.es.md)
> **Documento hermano:** [Catálogo de adaptadores de XMS](./catalogo-adaptadores-xms.es.md) (propuesta)

---

## Resumen ejecutivo

XMS arranca vacío. Se construye en **tres incrementos progresivos**, cada uno probable por sí solo y con el repositorio en verde al terminar:

| Incremento | Qué entrega | Talla |
| :--- | :--- | :--- |
| **0 — Cimientos** | Solución .NET 10, capas y pruebas de arquitectura, puertas locales (S-23), análisis estático (S-37), salud y observabilidad base | M |
| **1 — Broker mínimo** | Consumo ordenado con inbox, correlación, resultados por outbox, reintento y DLQ, núcleo componible probado con un adaptador de eco | L |
| **2 — LOGAWARE por ORT-06** | Adaptador `LGW-ORT-06` al 100 % en cinco pasos (2a a 2e) contra un simulador propio, con cierre contra el sandbox como compuerta final | L |

- **Se reutiliza, no se reinventa:** los paquetes `Unimar.Shells.Net.*` del feed `unimar` (mismas versiones que unilog), la base de build y las puertas de unilog, y su infraestructura local.
- **Una sola app `xms-api`** con cada adaptador como proyecto: un solo host de broker.
- **Cada adaptador lleva un código estable** (`SIS`, `SIS-FAM`, `SIS-FAM-NN`; el primero es `LGW-ORT-06`) del que salen configuración, proyecto, grupo de consumo, DLQ, trazas, correlación y alertas (el topic de salida es por agregado y lleva el código como atributo).
- **Diseño:** SOLID, Clean Architecture, Clean Code, patrones solo donde resuelven un problema real, componentes reutilizables y reglas de dependencia impuestas por pruebas.
- **«100 %» del adaptador** significa los 15 RF-XMS y 25 CA-XMS del PRD cumplidos con prueba trazable, contrato probado contra el ejemplo del PDF v3 y el simulador, resiliencia, seguridad, observabilidad y runbook. Si LogAware no entrega el sandbox, el adaptador queda «100 % contra simulador, cierre condicional».
- **Sin fechas** (S-24: el tablero posee el tiempo): solo orden por dependencias y talla. Cada incremento arranca con un «adelante» expreso del propietario, en su propia rama desde `develop`.

**Decidido por el propietario el 2026-11-17** ([D-008 a D-011](../../DECISIONS.md#decisiones-locales)): reintento **en sitio** (sin topics de reintento), topics por agregado de integración con el adaptador como atributo, circuit breaker en memoria como divergencia declarada de ADR-0011 ([ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md), `Borrador`) y homologaciones repartidas entre XMS y MDM.

**Lo que sigue abierto (propuesta):** que SIL fije su topic y sus `ce_type` de entrada, el registro del agregado de salida en el catálogo de eventos de la suite, la política de sesión de LOGAWARE, el techo de tiempo y el número de particiones (valores por medir) y la aceptación de ADR-XMS-001 (ver Riesgos).

## Contexto

El PRD-XMS-001 (15 RF, 25 CA), sus 15 historias, su backlog y la visión v0.2.0 existen en este repositorio. Del código solo existe el workspace Nx vacío en `src/` ([D-002](../../DECISIONS.md#decisiones-locales) del triaje S-18 `Extend`). Este plan ordena cómo construirlo. **No contiene código**: describe estructura, orden y criterios de salida.

## Qué se reutiliza de unilog y qué se crea

Rutas verificadas en el repositorio `unimar-unilog` (en GitHub, `unimar-scm`, rama `develop`) el 2026-11-17.

| Reutilizar (copiar y adaptar, o consumir) | Origen en unilog | Para qué en XMS |
| :--- | :--- | :--- |
| Paquetes `Unimar.Shells.Net.Messaging` y `.Messaging.Kafka` (0.1.0), `.Messaging.Outbox.EfCore.SqlServer` (0.1.0), `Confluent.Kafka` 2.16.0, `Polly.Core` 8.7.0 | [`src/Directory.Packages.props`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/Directory.Packages.props), feed `unimar` en [`src/NuGet.Config`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/NuGet.Config) | Outbox, relay, inbox, consumidor ordenado con reintento y DLQ |
| Paquetes `Unimar.Shells.Net.Bootstrapper`, `.Aop.Aspects`, `.Aop.Aspects.Logger.Serilog`, `.Aop.DI`, `.Ddd`, `.Ddd.ValueObjects` (1.0.0) | `Directory.Packages.props` (mismo archivo); uso en [`MdmApiServiceBootstrappers.cs`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/apps/mdm-api/Unimar.Mdm.Presentation/Bootstrapping/MdmApiServiceBootstrappers.cs) | Arranque por bloques, aspectos de registro y reintento, objetos de valor |
| Base de build y analizadores | [`src/Directory.Build.props`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/Directory.Build.props), `src/Directory.Packages.props`, [`src/SonarLint.xml`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/SonarLint.xml), [`global.json`](https://github.com/unimar-peru/unimar-scm/blob/develop/global.json), [`src/dotnet-tools.json`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/dotnet-tools.json), [`src/.editorconfig`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/.editorconfig) | Advertencias como error, SonarAnalyzer, auditoría NuGet, `packages.lock.json` (S-37, ADR-0066 §3.1) |
| Capas Clean Architecture y solución por app | [`src/apps/sil-api`](https://github.com/unimar-peru/unimar-scm/tree/develop/src/apps/sil-api) (versión pequeña del patrón) | Estructura de `xms-api` |
| Observabilidad: `PiiSanitizerEnricher`, `FunctionalTransactionMiddleware`, `ActivityTraceEnricher` | [`src/apps/mdm-api/Unimar.Mdm.Presentation/Observability/`](https://github.com/unimar-peru/unimar-scm/tree/develop/src/apps/mdm-api/Unimar.Mdm.Presentation/Observability) | `transactionId`, `traceId`, etapa; sin PII (ADR-0096, S-34) |
| Consumo con inbox y DLQ | [`SilMessaging.cs`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/apps/sil-api/Unimar.Sil.Infrastructure/Messaging/SilMessaging.cs) (`AddOrderedConsumer`) | Consumo de la orden de SIL |
| Esquema por contexto, Migrator explícito | [`MdmSchemas.cs`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/apps/mdm-api/Unimar.Mdm.Infrastructure/Persistence/MdmSchemas.cs), [`Unimar.Mdm.Migrator`](https://github.com/unimar-peru/unimar-scm/tree/develop/src/apps/mdm-api/Unimar.Mdm.Migrator) | Esquemas `xms_*` en SQL Server |
| Puertas locales | [`scripts/verify-local.sh`](https://github.com/unimar-peru/unimar-scm/blob/develop/scripts/verify-local.sh), [`.husky/pre-push`](https://github.com/unimar-peru/unimar-scm/blob/develop/.husky/pre-push), [`scripts/coverage-dotnet.sh`](https://github.com/unimar-peru/unimar-scm/blob/develop/scripts/coverage-dotnet.sh) | S-23: pre-push real y cobertura (el umbral lo declara cada satélite) |
| Infraestructura local | [`scripts/dev-infra/`](https://github.com/unimar-peru/unimar-scm/tree/develop/scripts/dev-infra) (Kafka, OTel Collector, Tempo, Loki, Prometheus, Grafana); su [README](https://github.com/unimar-peru/unimar-scm/blob/develop/scripts/dev-infra/README.md) ya cita `xms-acl` como `service.name` | Desarrollo y E2E locales |
| Pruebas | xunit.v3 4.0.2, Microsoft Testing Platform ([`global.json`](https://github.com/unimar-peru/unimar-scm/blob/develop/global.json)), `Testcontainers.MsSql` y `.Kafka` 4.15.0, [`suelos-pruebas.txt`](https://github.com/unimar-peru/unimar-scm/blob/develop/src/apps/sil-api/suelos-pruebas.txt) | Pirámide de pruebas |

> Las versiones son las que declara hoy `develop` de unilog; XMS adopta **las mismas** y las actualiza junto con ese repositorio. Un cambio frente a la primera redacción del plan: el Bootstrapper, AOP y Ddd están en 1.0.0 y solo la mensajería y el outbox en 0.1.0.

**Se crea:** solución `Unimar.Xms.slnx`, un proyecto por capa y por adaptador, el simulador de LOGAWARE, las tablas de homologación y de correlación, los manifiestos de topics de XMS, el gestor de token, el traductor ORT-06 y su documentación.

## Codificación de adaptadores

Cada adaptador se identifica solo o agrupado con un código estable que sigue los códigos de API del proveedor. La gramática completa, las reglas de altas y el registro viven en el [catálogo de adaptadores](./catalogo-adaptadores-xms.es.md); aquí solo lo necesario para leer el plan.

| Nivel | Formato | Ejemplo |
| :--- | :--- | :--- |
| Sistema | `<SIS>` | `LGW` (LOGAWARE) |
| Familia | `<SIS>-<FAM>` | `LGW-ORT` (órdenes de transporte) |
| **Adaptador** | `<SIS>-<FAM>-<NN>` | **`LGW-ORT-06`** |

- **El código no lleva dirección ni modo:** entrada o salida, y por evento, cron o lotes, son atributos del adaptador.
- **`LGW-LO-01` y `LGW-CLI-01` no son adaptadores:** son llamadas del proveedor que usa `LGW-ORT-06`, codificadas para trazarlas dentro del adaptador.
- **Propuesta a `unimar_arch`:** añadir `unimar.adapter.code`, `.family` y `.system` al vocabulario de ADR-0096 §2.1 (ADR `Aceptado`, hoy no los incluye). Hasta que se acepte, son convención local.

Convenciones propuestas (detalle y estado en el catálogo): configuración `Xms:Adapters:LGW-ORT-06:*`; proyecto `Unimar.Xms.Adapters.Lgw.Ort06`; topic de salida `xms.entrega-orden-transporte.evento` (por agregado de integración; el adaptador viaja en el atributo `unimar.adapter.code`, no en el topic; [D-009](../../DECISIONS.md#decisiones-locales)); grupo de consumo `xms-lgw-ort-06` y DLQ `dlq.xms-lgw-ort-06` por adaptador; tabla de correlación con columna `adapter_code`.

## Principios de diseño y de código

Todo diseño y todo código de XMS parte de **SOLID, Clean Architecture y Clean Code**, usa patrones solo donde resuelven un problema real y busca componentización y reutilización. Se apoya en la skill `diseno-de-codigo` (abstracción justificada con evidencia, regla de tres, YAGNI) y en [ADR-0056](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0056-convenciones-nombre-diseno-empresarial.es.md) (`Aceptado`): D3 reglas de Clean Code y D4 umbrales (función de 50 líneas o menos, 3 parámetros o menos, complejidad 10 o menos, anidamiento 3 o menos).

| Principio | Cómo se aplica en XMS |
| :--- | :--- |
| **SRP** | Una clase, un motivo de cambio: traducir, validar, homologar, autenticar, llamar, clasificar errores y publicar son piezas separadas |
| **OCP** | Un adaptador nuevo se **añade** (proyecto y registro del código) sin modificar el núcleo ni los otros adaptadores |
| **LSP** | Todo adaptador cumple el mismo contrato del puerto; el núcleo no pregunta qué adaptador es |
| **ISP** | Puertos pequeños (traducir, homologar, sesión, publicar resultado, clasificar error), no una interfaz gorda `IAdapter` |
| **DIP** | El núcleo y los casos de uso dependen de puertos; Kafka, EF, HTTP y Polly viven en Infrastructure tras esos puertos |
| **Clean Architecture** | `Domain` ← `Application` ← `Infrastructure` y `Presentation`; el dominio sin EF ni Kafka (ADR-0041); la dependencia solo apunta hacia adentro |
| **Clean Code** | Nombres que dicen la intención, funciones cortas, errores como valores (`Result`), sin números ni textos mágicos |

**Patrones previstos, cada uno con su razón:**

| Patrón | Dónde | Razón |
| :--- | :--- | :--- |
| Puertos y adaptadores (hexagonal) | Todo el broker | Aislar el contrato del tercero |
| Anti-Corruption Layer y Translator | Cada adaptador | El formato de ORT-06 no sale del adaptador (D-087 de `unimar-scm`) |
| Pipeline / Chain of Responsibility | Validar, homologar, traducir, llamar | Pasos componibles, ordenados y probables solos |
| Specification | Reglas de validación | Reglas pequeñas, combinables y reutilizables |
| Strategy | Alta, reenvío y anulación; clasificación de errores | Variar la regla sin tocar al llamante |
| Factory y registro por `AdapterCode` | Resolver el adaptador por su código | Sin `switch` por sistema |
| Decorator (registro por `LoggerAspect` de `Aop`; etapa y métricas con `StageAspect` y `AopMetrics`, D-044; span con el adaptador y circuit breaker como comportamientos propios) | Registro, medición, circuit breaker | Preocupaciones transversales fuera de la lógica |
| Ciclo de vida común del adaptador (sin Template Method) | `AdapterRuntime` y `OrderProcessor` | Lo común una vez; lo propio en cada adaptador |
| Outbox, Inbox / Idempotent Receiver | Resultados y consumo | Entrega al menos una vez sin duplicar |
| Circuit Breaker (Polly; el reintento es del bloque de mensajería y no hay bulkhead) | Llamadas a terceros, tras un puerto | Una caída de LOGAWARE no tumba a los demás |
| Value Object (`sealed class` que hereda de `ValueObject<TValue>` de `Unimar.Shells.Net.Ddd`, ADR-0247 §2.4.1, D-041) | `AdapterCode`, `OrderId`, `ErpCodigo`, `TransactionId`, `OrderVersion` | Validez desde la construcción |
| Repository | Correlación, homologación, bandeja de entrada | Persistencia detrás de un puerto |

Regla de tres: una pieza se escribe en el adaptador y solo sube a un nivel más general cuando la necesita un segundo adaptador; no se crean abstracciones por adelantado.

**Cómo se hace cumplir** (no depende de la memoria de nadie): pruebas de arquitectura que fallan si una capa depende de otra en sentido contrario o si el dominio referencia infraestructura; analizadores con los umbrales de ADR-0056 D4 como `bloquea` (S-37); revisión de diseño en cada PR con el criterio de `diseno-de-codigo`; implementa `unimar-dev-backend-dotnet` y revisa `unimar-architect`.

## Componentes

```mermaid
flowchart TB
  subgraph Host["Host xms-api"]
    PRES["Unimar.Xms.Presentation"]
  end
  INFRA["Unimar.Xms.Infrastructure"]
  APP["Unimar.Xms.Application"]
  DOM["Unimar.Xms.Domain"]
  COM["Unimar.Xms.Adapters.Common"]
  LGW["Unimar.Xms.Adapters.Lgw"]
  ORT["Unimar.Xms.Adapters.Lgw.Ort06"]

  PRES -->|"depende de"| APP
  PRES -->|"compone"| INFRA
  PRES -->|"compone"| ORT
  INFRA -->|"depende de"| APP
  APP -->|"depende de"| DOM
  COM -->|"depende de"| APP
  LGW -->|"depende de"| COM
  ORT -->|"depende de"| LGW
```

Las flechas van de quien depende hacia de quien se depende: **solo hacia adentro**. `Presentation` es la raíz de composición y por eso conoce a `Infrastructure` y a los adaptadores; ninguna capa interna los conoce a ellos. Una prueba de arquitectura lo hace cumplir.

| Componente | Contenido | Quién lo reutiliza |
| :--- | :--- | :--- |
| `Unimar.Xms.Domain` | Núcleo semántico: `AdapterCode`, correlación, versión, resultado | Todo XMS |
| `Unimar.Xms.Application` | Puertos, casos de uso y comportamientos de la tubería | Todo XMS |
| `Unimar.Xms.Infrastructure` | Kafka, outbox, inbox, EF, Polly, observabilidad | Todo XMS |
| `Unimar.Xms.Adapters.Common` | Gestor de sesión genérico, cliente HTTP resiliente, clasificador de errores base, homologador genérico | Todos los adaptadores |
| `Unimar.Xms.Adapters.Lgw` | Lo común a todo LOGAWARE (grupo `LGW`): sesión LO-01, cliente HTTP, errores propios | `LGW-ORT-06` hoy; `LGW-ORT-03`, `LGW-ORT-07` mañana |
| `Unimar.Xms.Adapters.Lgw.Ort06` | Solo lo propio de ORT-06: traductor, validaciones y contrato | Nadie más |

## Orden de los incrementos

```mermaid
flowchart LR
  I0["Incremento 0 Cimientos"] --> I1["Incremento 1 Broker minimo"]
  I1 --> P2A["2a Validacion y homologacion"]
  P2A --> P2B["2b Traduccion"]
  P2B --> P2C["2c Sesion y llamada"]
  P2C --> P2D["2d Resultados y resiliencia"]
  P2D --> P2E["2e Endurecimiento"]
  SBX["Sandbox de LogAware"] -.->|"compuerta final"| P2E
  SIM["Simulador propio"] -.->|"prueba 2a a 2d"| P2A
```

Cada flecha sólida es una dependencia de construcción. El simulador se construye desde 2a y crece con cada paso; el sandbox de LogAware es una dependencia externa que solo condiciona el cierre de 2e.

## Incrementos

> **Nota (2026-12-01):** la integración con SIL se cortó a sus contratos reales ([D-055](../../DECISIONS.md#decisiones-locales) a [D-058](../../DECISIONS.md#decisiones-locales)): la entrada es `ServiceOrderSent` en `sil.job.event`, la salida el acuse de ADR-0304 en `xms.tms-order.event` ([AsyncAPI](./asyncapi-acuse-tms-xms-001.yaml)) y la anulación es síncrona ([OpenAPI](./openapi-anulacion-tms-xms-001.yaml)). Las menciones a `sil.solicitud.evento` y `xms.entrega-orden-transporte.evento` de este documento quedan como historia del diseño.


### Incremento 0 — Cimientos del repositorio (talla M)

- **Esqueleto de capas y pruebas de arquitectura** que hacen cumplir los principios desde el primer commit (dependencias solo hacia adentro, dominio sin infraestructura, nombres por convención).
- **Codificación:** tipo `AdapterCode` (valor con sistema, familia y número, validado) y registro de adaptadores; prueba de arquitectura que falla si un adaptador no tiene código registrado o su proyecto, configuración, grupo de consumo o DLQ no siguen la convención.
- Solución .NET 10 en `src/apps/xms-api/` (`Unimar.Xms.Domain`, `.Application`, `.Infrastructure`, `.Presentation`, `.Migrator` y un proyecto de pruebas por capa) dentro del workspace Nx (`@nx/dotnet` oficial en versión exacta; ADR-0066 prohíbe `@nx-dotnet/core`).
- Copiar y adaptar la base de build de unilog; `NuGet.Config` con el feed `unimar` y `packages.lock.json`.
- **Puertas S-23:** `scripts/verify-local.sh` (modos fast, prepush y full; el E2E real corre al final de prepush y full, D-037), gitleaks con baseline, `dotnet list --vulnerable`, cobertura con el umbral que declare el satélite, commitlint; cableado en `.husky/pre-push`. Sustituir los comandos de `CONTRIBUTING.md` por los reales y añadir el job de build y pruebas a `gobernanza.yml` (hoy es un marcador).
- **S-37:** fila `dotnet` en el bloque de análisis estático de `DECISIONS.md` (`bloquea`, umbrales del estándar) con su configuración e invocación reales.
- Salud (`GET /health`, mismo patrón que unilog) y `GET /health/ready`, la sonda de disponibilidad real (base y, si Kafka está configurado, su metadata; sin LOGAWARE ni estado del líder; propuesta en el estándar, [D-038](../../DECISIONS.md#decisiones-locales)).
- Observabilidad base: Serilog, OTLP (servicio `xms-acl`), `PiiSanitizerEnricher`, `transactionId` del mensaje adoptado y nunca regenerado (por HTTP, acuñado: D-040).
- `dev-infra` local (Kafka y OTel de unilog; SQL Server como contenedor aparte) y semillas mínimas.
- **Salida:** `bash scripts/verify-local.sh prepush` en verde con una app que arranca, responde `/health` y emite una traza con `transactionId`.

### Incremento 1 — Broker mínimo (talla L)

Solo lo necesario para que cualquier adaptador funcione; **sin lógica de LOGAWARE**.

- Host de consumo con grupo propio y `AddOrderedConsumer` (clave = id de la orden), **inbox idempotente** marcado en la misma transacción que el resultado y **guardia de versión** en una transacción previa de reserva, con la llamada al tercero entre ambas ([D-027](../../DECISIONS.md#decisiones-locales)) (RF-XMS-001, 002).
- **Tabla de correlación** en `xms_correlation` (esquema por contexto, sin claves foráneas cruzadas): `transactionId`, `erpCodigo` y n.° de ORT (RF-XMS-014).
- **Publicación de resultados por outbox y relay** hacia SIL en el topic `xms.entrega-orden-transporte.evento` (tipo `evento`, clave = id de la orden, `ce_type` `xms.entrega-orden-transporte.aceptada` y `.rechazada`, `unimar.adapter.code` en el mensaje), según [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) D4 y D6 (`Aceptado`). Lo que XMS consume es el topic `sil.solicitud.evento` con `ce_type` `sil.solicitud.orden-transporte-emitida` y `.anulada`: **propuesta a SIL**, que los fija como emisor; XMS filtra por `ce_type` exacto e ignora y confirma el resto (D6).
- **Reintento en sitio y DLQ** según ADR-0249 D10 ([D-008](../../DECISIONS.md#decisiones-locales)): el consumo es ordenado por orden, así que se reintenta **en sitio**, sin topics `reintento.*`. Techo de 3 reintentos más un tope de tiempo por orden (valor por medir, por debajo de `max.poll.interval.ms`); agotado el techo, la orden va a `dlq.xms-lgw-ort-06` (30 días, cabecera con error, grupo, intentos y traza) con alerta si DLQ > 0 y la partición sigue. Durante la espera se **pausa la partición y se sigue llamando a `poll`**; con el circuit breaker abierto se pausan todas las particiones; un fallo de infraestructura no cuenta contra el techo de la orden, solo el fallo propio de la orden; el rechazo de negocio no se reintenta. Manifiestos Strimzi de los topics en el repo, sin autocreación.
- **Circuit breaker en memoria** tras un puerto (`Polly.Core`), acoplado al consumo (el circuito abierto pausa las particiones), con `LoggerAspect` para el registro, `StageAspect` para la etapa y las métricas (D-044) y un comportamiento propio para el breaker. Es una **divergencia declarada de [ADR-0011](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0011-patrones-resiliencia-tolerancia-fallos.es.md)** (`Aceptado`, exige estado en Redis compartido), formalizada en [ADR-XMS-001](../../reference/architecture/adrs/XMS-001-estado-del-circuit-breaker-en-memoria-con-una-sola-replica.es.md) (`Aceptado` desde su fusión en `main`, [D-010](../../DECISIONS.md#decisiones-locales)); no se presenta como cumplimiento. Propagación del `transactionId` por cabeceras (W3C Trace Context y Baggage).
- **Configuración por adaptador mínima:** opciones por entorno que cada adaptador declara (sin interfaz; el módulo con interfaz es visión objetivo, H4).
- **Núcleo componible:** los puertos (traducir, homologar, sesión, publicar resultado, clasificar error) y la tubería de pasos con sus comportamientos transversales quedan definidos y probados con el adaptador de eco; ningún tipo de LOGAWARE entra al núcleo.
- **Codificación en el broker:** todo adaptador se registra con su código al arrancar y el host lo exige; cada registro, traza, métrica, mensaje y fila de correlación lleva `unimar.adapter.code`; el grupo de consumo y la DLQ nacen del código, y el topic de salida lo lleva como atributo. Una prueba lo verifica.
- **Salida:** un **adaptador de eco** (código de prueba, por ejemplo `ECO-TST-00`) consume un evento real de Kafka, lo correlaciona y publica un acuse; su rastro se filtra por código exacto y por prefijo; pruebas de integración con Testcontainers (Kafka y SQL Server) y E2E local con `dev-infra`.

#### Avance del Incremento 1

Construido en la rama del incremento (sin fechas, S-24). Lo que sigue sin verificar o sin decidir está nombrado como tal; no se da por cerrado.

| Pieza del incremento | Estado | Dónde |
| :--- | :--- | :--- |
| Host de consumo Kafka con grupo propio por adaptador, consumo ordenado por clave, inbox idempotente en la transacción de cierre y guardia de versión en la de reserva, con la llamada fuera de toda transacción (D-027) (RF-XMS-001, 002) | Construido y probado con Kafka y SQL Server reales | `Unimar.Xms.Infrastructure/Messaging`, `Unimar.Xms.Application/Orders`, `OrderCorrelation` |
| Tabla de correlación `xms_correlation` y Migrator explícito (RF-XMS-014) | Construido y probado con SQL Server real | `Persistence/`, `Unimar.Xms.Migrator` |
| Resultado por outbox y relay en `xms.entrega-orden-transporte.evento` (D-009) | Construido y probado con Kafka real; la fila del catálogo de eventos (ADR-0249 D15) sigue pendiente | `OutboxResultPublisher`, `src/infra/kafka` |
| Reintento en sitio, DLQ por adaptador y alerta; manifiestos Strimzi (D-008) | Construido (reintento y DLQ del bloque de mensajería); tope de tiempo **por orden** no expresado por el bloque (ver Riesgos) | `XmsMessaging`, `scripts/dev-infra/prometheus/alertas-xms.yml` |
| Repetición de las órdenes de la cola de errores (D-032): herramienta de operación con simulacro por omisión, filtros, tope, clave y cabeceras preservadas y marca `xms-replay` | Construido y probado con Kafka real y de extremo a extremo con el simulador; el responsable es operación de TI | `Unimar.Xms.Tools.DlqReplay`, `scripts/ops/reprocesar-dlq.sh` |
| Circuit breaker en memoria sobre la shell `Resilience` (`IKeyedCircuitBreaker`, D-010, D-045) y fallos de infraestructura que pausan el consumo | Construido y probado (unitario y E2E) | `AdapterCircuitPolicy`, `CircuitBreakerBehavior`, `XmsFailureClassifier` |
| Núcleo componible: puertos, tubería de pasos y comportamientos transversales; Value Objects | Construido; los Value Objects heredan de `Unimar.Shells.Net.Ddd` (D-041) | `Unimar.Xms.Application/Pipeline`, `Unimar.Xms.Domain` |
| Registro de adaptadores por código al arrancar, exigido por el host; `unimar.adapter.*` en logs, trazas, métricas, mensajes y correlación | Construido y probado | `AdapterRuntime`, `AdapterAttributes` |
| Configuración por adaptador, JSON o YAML (D-012) | Construido y probado | `Presentation/Configuration` |
| Adaptador de eco `ECO-TST-00` y semillas de todos los casos | Construido; E2E con Testcontainers y E2E local con `dev-infra` | `Unimar.Xms.Adapters.Eco.Tst00`, `scripts/dev-infra` |
| Aspectos `Aop.Aspects` para registro y reintento | **Adoptado** (D-043, D-044): `LoggerAspect` y `StageAspect` por proxy en cada paso; el reintento es el del bloque de mensajería; `Pipeline/Behaviors.cs` conserva solo el span con el adaptador (G-013) | `Application/Aop/`, `Pipeline/Steps.cs` |

### Incremento 2 — Adaptador de LOGAWARE por ORT-06 al 100 % (talla L, en pasos)

| Paso | Contenido | RF-XMS | CA-XMS |
| :--- | :--- | :--- | :--- |
| **2a** Validación y homologación | Validar antes de llamar; tablas de equivalencia SIL → LOGAWARE de XMS (ubicaciones, tipo de servicio, tipo y categoría de carga, unidad, centro de costo; UBIGEO, coordenadas y dirección los proyecta XMS desde MDM, D-011) y comprobación del RUC (`LGW-CLI-01`); rechazo con el dato que falta | 003, 004 | 004–007 |
| **2b** Traducción | Alta y reenvío completo a ORT-06 (clave `erpCodigo`, booking, expediente, tramos, líneas de carga, fechas de Lima) y anulación «C» | 005, 006 | 008–010 |
| **2c** Sesión y llamada | Gestor de token con `LGW-LO-01`: un solo inicio de sesión a la vez, re-autenticación antes de vencer (~15 min, propuesta) y **una sola vez** ante error de autenticación; llamada a ORT-06 sin duplicar | 007, 008 | 002, 011–014, 025 |
| **2d** Resultados y resiliencia | Acuse con n.° de ORT, rechazo, reintento con espera creciente, circuit breaker, cola de errores con alerta, correlación y seguimiento E2E | 009–015 | 015–025 |
| **2e** Endurecimiento | Seguridad (secretos por referencia, nunca en código ni logs), cobertura, runbook de operación, contraste con el sandbox y el Swagger de LogAware | todos | todos |

- **Diseño por componentes:** lo común a todo LOGAWARE (sesión, cliente HTTP, errores) nace en `Unimar.Xms.Adapters.Lgw` y solo lo propio de ORT-06 en `Unimar.Xms.Adapters.Lgw.Ort06`. Los pasos 2a a 2d son piezas de una **tubería** (validar, homologar, traducir, llamar, resultado) con cada paso tras su puerto, de modo que `LGW-ORT-03` o `LGW-ORT-07` reutilicen sesión, cliente y homologación sin copiar código.
- **Código del adaptador `LGW-ORT-06`** (grupo `LGW-ORT`, sistema `LGW`): sus llamadas internas llevan `LGW-LO-01` y `LGW-CLI-01` en la traza. El simulador lleva el mismo código con sufijo de prueba. Cada prueba de contrato y de E2E comprueba que el rastro sale con el código correcto, filtrable por `LGW-ORT-06`, `LGW-ORT` y `LGW`.
- **Simulador de LOGAWARE** (proyecto propio, también en `dev-infra`): LO-01 con vencimiento (reloj comprimible en pruebas), ORT-06 con éxito, error de negocio, 401, 5xx, tiempo agotado y respuesta tardía; datos de ejemplo del PDF v3 (hoja 6 del Excel citado en el PRD). **Las semillas y el simulador cubren todos los casos** y son parte del terminado de cada paso.
- **Pruebas:** unitarias, de contrato (ejemplo del PDF v3), de integración con contenedores y E2E con el simulador. Cada CA tiene al menos una prueba trazada.
- **Salida del incremento:** matriz RF → CA → prueba al 100 %, `verify-local prepush` en verde, runbook y la compuerta del sandbox registrada (cumplida o «condicional»).

#### Avance del Incremento 2

Construido en la rama del incremento (sin fechas, S-24). **Estado: «100 % contra simulador, cierre condicional»**: los 15 RF y los 25 CA tienen prueba trazada en la [matriz RF → CA → prueba](./matriz-rf-ca-prueba-xms-001.es.md), pero el contraste con el sandbox y el Swagger de LogAware **no se hizo** (compuerta pendiente, D-005).

| Paso | Estado | Dónde |
| :--- | :--- | :--- |
| **2a** Validación y homologación (RF-XMS-003 y 004, CA 004 a 007) | Construido y probado: especificaciones pequeñas y combinables; tablas de equivalencia y proyección de lugares en SQL Server (`xms_homologation`) tras puertos; RUC con dígito verificador y existencia por CLI-01 después de homologar; el rechazo lista todo lo que falta | `Adapters.Common/Validation`, `Adapters.Lgw.Ort06/Validation` y `/Homologation`, `Infrastructure/Homologation`, `Application/Homologation` |
| **2b** Traducción (RF-XMS-005 y 006, CA 008 a 010) | Construido y probado contra el «Ejemplo de solicitud» del PDF v3 y su tabla de obligatorios: alta y reenvío completo con plantilla de exportación FCL, anulación «C» con el motivo en `notas`, fechas de Lima en el formato de cada campo; ver el [contrato](./contrato-lgw-ort06-xms-001.es.md) | `Adapters.Lgw.Ort06/Translation` |
| **2c** Sesión y llamada (RF-XMS-007 y 008, CA 002, 011 a 014 y 025) | Construido y probado: un solo inicio de sesión a la vez, renovación proactiva (15 min, parámetro) y recuperación reactiva una sola vez; llamada por `erpCodigo` sin duplicar; credenciales por referencia | `Adapters.Common/Sessions`, `Adapters.Lgw` (sesión, cliente, errores, CLI-01) y `Adapters.Lgw.Ort06/Ort06Gateway` |
| **2d** Resultados y resiliencia (RF-XMS-009 a 015, CA 015 a 025) | Construido y probado con Kafka y SQL Server reales: acuse (con alerta si no trae número), rechazo con errores, clasificación por HTTP y texto (punto de ajuste explícito), reintento en sitio, circuit breaker, DLQ con alerta, correlación, `transactionId` y etapa del fallo en la única línea de error | `Adapters.Lgw`, `Presentation/Observability/StageEnricher`, `scripts/dev-infra/prometheus/alertas-xms.yml` |
| **2e** Endurecimiento (parcial) | Secretos por referencia, cobertura de los adaptadores en la puerta, [runbook](../05-entrega/runbook-xms-lgw-ort06.es.md) y semillas. **Pendiente:** el contraste con el sandbox y con el Swagger de LogAware | `scripts/coverage-dotnet.sh`, `docs/05-entrega` |
| Simulador de LOGAWARE y semillas | Construido: LO-01 con vencimiento (reloj inyectable), CLI-01 y ORT-06 con éxito, rechazo, orden planificada, 401 por HTTP o texto, 5xx, tiempo agotado, respuesta tardía, aceptación sin número y respuesta que no es JSON; semillas SQL de homologación; E2E local con `dev-infra` | `Unimar.Xms.Simulators.Logaware`, `scripts/dev-infra` |
| Aspectos `Aop.Aspects` | **Adoptados** para el registro, la etapa y las métricas ([D-043](../../DECISIONS.md#decisiones-locales), [D-044](../../DECISIONS.md#decisiones-locales)) | `Application/Aop/`, `Application/Pipeline/Behaviors.cs` |

**Cambios al núcleo del Incremento 1** (todos compatibles con el eco, que sigue verde): tubería de cinco pasos y puertos nuevos ([D-017](../../DECISIONS.md#decisiones-locales)); `OrderAccepted` y la correlación admiten un acuse sin número de ORT; la etapa del fallo en `Exception.Data`; el catálogo registra `LGW-ORT-06` «en construcción».

### Después (fuera de este plan)

Módulo de configuración con interfaz, programador de cron y lotes, Monitor de Integraciones y más adaptadores (H2 a H5 de la visión). Cada uno tendrá su PRD y su plan.

## Trazabilidad RF-XMS y CA-XMS a incremento y paso

Verificada contra [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) (§ requisitos funcionales y criterios de aceptación). «Base» es el incremento 1; cuando un RF se completa en 2d, se indica ambos.

| RF-XMS | CA-XMS (del PRD) | Incremento / paso |
| :--- | :--- | :--- |
| 001 Consumir eventos de SIL | 001, 002 | I1 (consumo e inbox); 002 se completa en 2c |
| 002 Descartar versión menor | 003 | I1 (guardia de versión) |
| 003 Validar antes de llamar | 004, 005 | 2a |
| 004 Homologar ubicaciones y catálogos | 006, 007 | 2a |
| 005 Traducir alta y reenvío | 008, 009 | 2b |
| 006 Traducir anulación | 010 | 2b |
| 007 Autenticarse con LO-01 | 011, 012, 013 | 2c |
| 008 Llamar sin duplicar | 002, 014, 025 | 2c |
| 009 Publicar acuse | 015, 016 | 2d (base de outbox en I1) |
| 010 Publicar rechazo | 017 | 2d (base de outbox en I1) |
| 011 Reintentar con espera creciente | 013, 018 | 2d (política base en I1) |
| 012 Circuit breaker | 019 | 2d (mecanismo base en I1) |
| 013 Cola de errores con alerta | 020 | 2d (DLQ base en I1) |
| 014 Correlacionar cada orden | 021, 022 | 2d (tabla en I1) |
| 015 Seguir cada operación de extremo a extremo | 022, 023, 024, 025 | 2d (`transactionId` adoptado desde I0 e I1) |

El paso 2e cierra todos los RF y CA con endurecimiento y contraste con el sandbox; 25 de 25 CA tienen paso asignado, y esa es la comprobación de la salida del incremento 2.

## Definición de terminado por incremento

Común a todos: pruebas con el umbral de cobertura que declare el satélite, analizadores en `bloquea`, validadores del estándar en verde y `bash scripts/verify-local.sh prepush` en verde.

| Incremento | Terminado cuando |
| :--- | :--- |
| **0** | La app arranca, responde `/health` y emite una traza con `transactionId`; pruebas de arquitectura en verde; fila `dotnet` de S-37 declarada con invocación cableada; **semillas mínimas** cargan en SQL Server local |
| **1** | El adaptador de eco completa el ciclo con Kafka real; **semillas del broker cubren todos los casos**: orden nueva, duplicada, de versión menor, mensaje envenenado hacia la DLQ y reintento agotado; el rastro se filtra por código exacto y por prefijo |
| **2a** | Semillas con **todas** las homologaciones (con equivalencia y sin ella, por cada catálogo) y todos los motivos de rechazo; el simulador responde la comprobación del RUC en sus dos resultados |
| **2b** | Contrato probado contra el ejemplo del PDF v3; semillas de alta, reenvío y anulación; el simulador acepta y rechaza por contrato |
| **2c** | El simulador cubre vencimiento de sesión, 401, inicio de sesión concurrente y respuesta tardía; semillas y pruebas para cada ruta de re-autenticación |
| **2d** | El simulador cubre éxito, error de negocio, 5xx, corte y tiempo agotado; semillas de cada resultado, de la apertura del circuito y de la DLQ con alerta |
| **2e** | Matriz RF → CA → prueba al 100 %; runbook; secretos por referencia verificados; compuerta del sandbox registrada |

## Dependencias externas y cómo se protege el plan

| Dependencia | Efecto | Protección |
| :--- | :--- | :--- |
| LogAware: Swagger de ORT-06 (B-02) y «Datos adicionales» (B-01) | Condiciona 2b y 2e | Simulador del PDF v3; supuestos marcados «propuesta»; reserva de re-trabajo en 2e |
| Las cuatro preguntas del token (respuesta con token vencido, expiración en LO-01, un inicio de sesión invalida el anterior, límite de LO-01) | Condiciona 2c | Estrategia dual (proactiva y reactiva) sin depender de la respuesta; parámetros por configuración |
| Catálogo de errores de ORT-06 (B-08) | Condiciona la clasificación en 2d | Clasificar por código HTTP y texto; punto de ajuste explícito |
| Datos de lugar de MDM (UBIGEO, coordenadas, dirección) | Condiciona 2a | Las equivalencias SIL → LOGAWARE son de XMS ([D-011](../../DECISIONS.md#decisiones-locales)); los datos de lugar son de MDM y XMS los proyecta tras el puerto `IHomologationLookup`. Mecanismo y nombre del topic o de la API de MDM: por confirmar con MDM |
| UNILOG: B-04 (modelo del expediente) y formato del `erpCodigo` | Condiciona 2b | Contrato de entrada del adaptador explícito y con pruebas de contrato |

## Riesgos y puntos a vigilar

- **Paquetes en incubación:** `Unimar.Shells.Net.Messaging*` y el outbox están en 0.1.0; el outbox de MDM tiene pendiente abierto en unilog (G-312 en su registro de gaps; su alcance exacto, por validar). Mitigar con pruebas de integración del relay desde I1 y alineación con el equipo de `unimar-shells`.
- **Reintento en sitio y partición pausada:** una orden envenenada demora a las de su misma partición hasta agotar su techo (tres reintentos y el tope de tiempo). Es el coste conocido del orden por clave (D10). Mitigación: alerta por lag y por edad del mensaje más antiguo, y particiones fijadas al crear el topic de SIL (propuesta: 6, las fija SIL como emisor; valor por medir). Una espera bloqueante sin `poll` provoca rebalance y duplicados: la pausa de partición es obligatoria.
- **Breaker en memoria frente a ADR-0011:** divergencia declarada en ADR-XMS-001. Condición de salida: más de una réplica del host, o un breaker compartido entre adaptadores; al cumplirse se pasa a estado compartido o se revisa el ADR. Con una réplica, el breaker local y el distribuido se comportan igual. Desde [D-036](../../DECISIONS.md#decisiones-locales) «una réplica» deja de ser una nota: un candado de líder en SQL Server hace que consuma UNA réplica por adaptador (la segunda es respaldo en espera), de modo que el limitador, el breaker y el token de sesión siguen siendo válidos por proceso; la condición de salida (más de una réplica **activa**) sigue sin cumplirse, y P-04 sigue abierto.
- **Agregado de salida sin registro:** `entrega-orden-transporte` aplica ADR-0249 D4 y D6, pero ningún ADR lo nombra; sin su fila en el catálogo de eventos (D15) la plataforma no aplica el topic ni su ACL. Y XMS depende de que SIL fije `sil.solicitud.evento`, la clave, la versión comparable y la marca de anulación (SP-XMS-01).
- **Value Objects con la shell Ddd — resuelto por [D-041](../../DECISIONS.md#decisiones-locales) (Incremento 1):** [ADR-0247](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/dotnet/0247-que-atributo-de-un-agregado-es-un-value-object.es.md) §2.4 (`Aceptado`) manda construirlos con `Unimar.Shells.Net.Ddd` y el [stack autorizado](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/stack-tecnologico-autorizado-dotnet.es.md) §3.1 admite esa familia en `Domain`. Los cinco VO (`AdapterCode`, `TransactionId`, `OrderId`, `ErpCodigo`, `OrderVersion`) nacieron como `record` y el propietario rechazó esa divergencia; heredan ahora de `ValueObject<TValue>`, con `Create` que devuelve `Result`, y `Domain` tiene un solo paquete, `Unimar.Shells.Net.Ddd`, que su prueba de arquitectura hace cumplir. Queda abierta, sin respaldo formal y pendiente de decisión del propietario, la divergencia con ADR-0041 §B y §C sobre FluentValidation y PactNet (D-041).
- **Tope de tiempo por orden — resuelto por [D-035](../../DECISIONS.md#decisiones-locales):** el bloque de mensajería acota cada intento (`HandlerTimeout`) pero no expone un tope de tiempo total por orden, y una orden de `LGW-ORT-06` hace hasta cuatro llamadas. XMS lo resuelve en el adaptador: `Xms:Adapters:<código>:OrderTimeout` (propuesta de 90 s, por medir), con un `CancellationToken` ligado a `TimeProvider` que corta la llamada en vuelo y clasifica la orden como indisponibilidad reintentable. El `HandlerTimeout` ya no es el valor por omisión del paquete (30 s): XMS lo fija explícito (120 s, con `MaxPollInterval` de 10 min que exige el bloque) y el host no arranca si no supera el menor entre `OrderTimeout` y (`RateLimit:MaxWait` + `CallTimeout`) × llamadas por orden, más el margen ([D-034](../../DECISIONS.md#decisiones-locales), [D-035](../../DECISIONS.md#decisiones-locales)).
- **Llamada al tercero dentro de la transacción del inbox — resuelto por [D-027](../../DECISIONS.md#decisiones-locales):** el bloque ejecutaba el manejador dentro de la transacción que marca el inbox; con LOGAWARE eso retenía una conexión por orden. Ahora la orden se reserva «en curso» en una transacción corta, se llama sin transacción ni conexión de base y se cierra (inbox, correlación y outbox) en otra. Una orden «en curso» huérfana por una caída se retoma con la reentrega y repite la llamada, idempotente por `erpCodigo`. Si la reentrega no llega, el vigilante de órdenes huérfanas ([D-028](../../DECISIONS.md#decisiones-locales)) la detecta, la cuenta en `xms.orders.stale` y dispara `XmsOrdenEnCursoHuerfana`; retomarla es decisión de operación (runbook 4.5).
- **Circuito abierto y órdenes que esperan detrás:** con el circuito de un adaptador abierto, las órdenes siguientes de la partición fallan como infraestructura y, agotado `Messaging:Kafka:InfrastructureProbeLimit`, el bloque las manda a la DLQ aunque sean válidas (visto en la prueba E2E con esperas cortas). Condición de operación: el límite de sondeos por la espera de reintento (`RetryMaxDelay`) debe superar `CircuitBreaker:BreakDuration` del adaptador; con los valores por omisión (10 sondeos, espera hasta 30 s, apertura de 30 s) se cumple. Por medir al fijar los valores de cada entorno.
- **Aspectos `Aop.Aspects`:** adoptados para el registro por [D-043](../../DECISIONS.md#decisiones-locales), que retira la decisión anterior de no adoptarlos; la medición y la marca de etapa siguen como comportamiento propio hasta que la shell las cubra.
- **El breaker contaba pasos, no llamadas HTTP (Incremento 2) — resuelto por [D-026](../../DECISIONS.md#decisiones-locales):** «verificar» en caché contaba como éxito y diluía la proporción de fallos (una caída sostenida llegaba a 50 %), así que con `FailureRatio` por encima de 0,5 el circuito no abría. Ahora el circuito vive en el transporte HTTP de LOGAWARE y solo cuentan las llamadas reales.
- **Llamada a LOGAWARE dentro de la transacción del inbox (confirmado en el Incremento 2) — resuelto por [D-027](../../DECISIONS.md#decisiones-locales):** la llamada HTTP (hasta `CallTimeout`, 30 s) corría con la transacción del inbox abierta y retenía una conexión por orden. Ahora corre sin transacción ni conexión de base; una prueba con SQL Server real y el simulador lo comprueba. El efecto sobre el pool y la duración de las dos transacciones cortas ya se miden ([D-029](../../DECISIONS.md#decisiones-locales): métricas `xms.order.phase.duration` y `xms.db.transactions.open` y una prueba de carga con un pool de 4 y 40 órdenes dentro de la llamada); queda pendiente la medición con volumen real de LOGAWARE en un entorno con carga.
- **Llamadas a LOGAWARE sin freno (Incremento 2) — resuelto por [D-033](../../DECISIONS.md#decisiones-locales):** una carga masiva de SIL o la repetición de la cola de errores podían golpear a LOGAWARE sin límite, y la caché de CLI-01 solo mitigaba una de las tres llamadas. Ahora un cubo de fichas por adaptador, en el transporte y tras un puerto, hace esperar a cada llamada su turno (sin contar para el circuit breaker ni gastar el plazo HTTP), con tope de espera, pausa por 429 con `Retry-After`, métricas y alerta. **Los valores son propuesta, por confirmar con LogAware (SP-XMS-10):** LogAware no ha informado ningún límite.
- **Carga de la proyección de lugares de MDM (resuelta en la rama `feat/correcciones-revision-suite`, propuesta):** el grupo `xms-mdm-locations` consume `mdm.party.state` desde el principio, bajo su propio candado de líder (`xms.mdm-locations`, como D-036), y crea o actualiza en `xms_homologation.Locations` la Party por su código, los establecimientos de los depósitos (`WAREHOUSE_KEEPER`) y los lugares de llenado, con dirección, UBIGEO, coordenadas y vigencia; el código ERP se conserva. Lo encontró la revisión RV-SUITE-001 (RS-13) de `unimar-scm`: un depósito nuevo de MDM se rechazaba con `ort06.location.missing`. Cada lugar se guarda también por su id de MDM en `xms_homologation.MdmLocations`, y la orden lo busca por el id que envía SIL: dos Parties con el mismo código no se pisan. **Límites:** un lugar de llenado toma la dirección de su establecimiento, porque MDM no le publica una propia; y las instalaciones portuarias siguen cargándose por SQL (`mdm.port-institution.state` no trae dirección).
- **Rutas y formatos de LO-01 y CLI-01 por analogía:** el PDF v3 solo documenta ORT-06. Si el Swagger las contradice, cambian la configuración y los lectores, no el núcleo.
- **Nx:** ADR-0066 pone el workspace en la raíz y XMS lo tiene en `src/` (S-18 `Extend`, D-002); revisar al integrar `@nx/dotnet`.
- **ADR-0041 dice «.NET 8+»** y ADR-0066 cita .NET 10; .NET 10 LTS queda como decisión local en D-003.
- **Salud y readiness (CP-03) y Apicurio** siguen sin decidirse en el estándar: se tratan como propuesta (la sonda `ready` ya no es un stub: D-038).
- **El pre-push de XMS crecerá** con .NET (en unilog es largo): dejar los gates caros al final del hook.

## Candidatos a decisión y a gap (sin numerar)

**Decisiones locales confirmadas por el propietario** (ya registradas en [`DECISIONS.md`](../../DECISIONS.md#decisiones-locales)): D-003 runtime y `xms-api`; D-004 paquetes `Unimar.Shells.Net.*`; D-005 simulador y sandbox; D-006 codificación de adaptadores; D-008 reintento en sitio; D-009 topics por agregado de integración; D-010 circuit breaker en memoria (divergencia de ADR-0011); D-011 homologaciones repartidas.

**Decisiones locales del Incremento 2, tomadas al construir y pendientes de que el propietario las confirme:** D-017 tubería de cinco pasos; D-018 componentes de `LGW-ORT-06`; D-019 sesión de LOGAWARE y credenciales por referencia; D-020 clasificación de errores; D-021 homologaciones en SQL Server; D-022 contrato de `data` de SIL y de ORT-06 propuesto; D-023 simulador como herramienta de prueba; D-024 etapa del fallo y sin aspectos; D-025 cobertura de los adaptadores.

**Siguen como propuesta** (cada una exige un ADR `Aceptado` de `unimar_arch` o un ADR por proponer allí, S-06): formato de la configuración por adaptador; topic y `ce_type` de entrada de SIL; registro del agregado de salida en el catálogo de eventos; política de la sesión de LOGAWARE; estrategia de clasificación de errores.

**Candidatos a gap, sin numerar** (el propietario decide gap por gap): B-01 y B-02 sin respuesta de LogAware; catálogo de errores (B-08); adición de `unimar.adapter.*` al vocabulario de ADR-0096; deuda de la divergencia de ADR-0011 (breaker en memoria) con su condición de salida; fila del catálogo de eventos (D15) para el topic de salida; ADR-0133, 0172 y 0216 en `Borrador` mientras sostienen decisiones de XMS.

## Verificación de este documento

`validate-docs`, `validate-ubicacion-artefactos`, `validate-cadena-artefactos`, `validate-criterios`, `validate-triaje` y markdownlint con la configuración del repositorio; enlaces relativos resueltos; enlaces a unilog por URL absoluta; sin cifras sin fuente. La verificación de cada incremento se hace al construirlo.

## Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Borrador inicial: plan aprobado por el propietario, con trazabilidad, componentes, diagramas y definición de terminado |
| 0.2.0 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Decisiones D-008 a D-011: reintento en sitio sin topics `reintento.*` (cierra el riesgo de ADR-0249 D10), topic de salida por agregado y entrada propuesta a SIL, circuit breaker en memoria como divergencia de ADR-0011 (ADR-XMS-001) y homologaciones repartidas entre XMS y MDM |
| 0.3.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Avance del Incremento 1 (broker mínimo): tabla de lo construido y de lo pendiente, y riesgos nuevos (Value Objects frente a ADR-0247, tope de tiempo por orden, llamada al tercero dentro de la transacción del inbox, aspectos Aop). Decisiones D-012 a D-016 |
| 0.4.0 | 2026-11-17 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Avance del Incremento 2 (`LGW-ORT-06` al 100 % contra simulador, cierre condicional): tabla por paso, cambios al núcleo, riesgos nuevos (breaker que cuenta pasos, llamada dentro de la transacción del inbox, proyección de lugares sin alimentar, rutas por analogía), Aop con razón y decisiones D-017 a D-025 |
| 0.4.1 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Herramienta de repetición de la cola de errores (D-032): fila en el avance del Incremento 1 |
| 0.4.2 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Límite de llamadas a LOGAWARE (D-033): riesgo resuelto y valores propuestos por confirmar con LogAware (SP-XMS-10) |
| 0.4.3 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | `HandlerTimeout` explícito y validado al arrancar frente a `RateLimit:MaxWait` + `CallTimeout` + margen (D-034) |
| 0.4.4 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Tope de tiempo por orden y presupuesto de llamadas por orden (D-035): riesgo resuelto; `HandlerTimeout` 120 s y `MaxPollInterval` 10 min |
| 0.4.5 | 2026-11-18 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Candado de líder por adaptador (D-036): la nota de «una réplica» del breaker en memoria pasa de costumbre a regla impuesta; la segunda réplica es respaldo en espera y P-04 sigue abierto |
| 0.4.6 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Bordes que fallan cerrado (D-038): `GET /health/ready` real en lugar del stub, arranque que exige Kafka con adaptadores encendidos, citas con zona obligatoria y `https` obligatorio |
| 0.4.7 | 2026-11-19 | aarroyo, con el agente `unimar-architect` | Patrones y riesgo de Value Objects alineados con el código (D-039, superado en lo de los VO por D-041): sin `Aop`, sin Template Method, sin reintento propio de la tubería, VO como `record` propios en esa versión; ADR-XMS-001 `Aceptado` |
| 0.4.8 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Value Objects con la shell Ddd (D-041): el riesgo pasa a resuelto, `Domain` con un solo paquete y el ADR local de VO retirado; se deja abierta la divergencia de FluentValidation y PactNet |
| 0.4.10 | 2026-12-23 | Desarrollo, con el agente `unimar-dev-backend-dotnet` | La proyección de lugares de MDM guarda el id del lugar: se retira el límite del código repetido entre Parties |
| 0.4.9 | 2026-11-19 | aarroyo, con el agente `unimar-dev-backend-dotnet` | Aop adoptado para el registro de cada paso (D-043); los textos «sin `Aop`» se corrigen |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
