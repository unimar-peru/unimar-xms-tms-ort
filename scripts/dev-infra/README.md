# dev-infra — Kafka, SQL Server y observabilidad de XMS en tu Docker local

Entorno **de pruebas local**, no el despliegue de la suite. Adaptado de `scripts/dev-infra` de `unimar-unilog` (misma pila y mismas versiones de imagen), sin lo que XMS no usa todavía (Redis, Apicurio, Kafbat UI, kafka-exporter, Alloy) y con SQL Server 2022 añadido. Aplica el estándar: bus [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) (`Aceptado`) y observabilidad [ADR-0094](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0094-observabilidad-tablero-otel-pino-prometheus.es.md) y [ADR-0193](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0193-el-dato-personal-no-llega-al-log.es.md).

```bash
bash scripts/dev-infra/dev-infra.sh up      # también: down | status | logs [servicio] | reset (borra datos) | instancia
XMS_SQL_SA_PASSWORD=solo-para-validar docker compose -f scripts/dev-infra/docker-compose.yml config -q   # valida el compose sin levantar nada
```

| Pieza | Puerto de la instancia predeterminada (variable) | Para qué |
| :--- | :--- | :--- |
| Kafka 4.3 (KRaft, 1 nodo) | `9092` (`XMS_KAFKA_PORT`) | Bus. **Sin autocreación**: los topics salen de [`topics.txt`](./topics.txt) |
| SQL Server 2022 | `1433` (`XMS_SQL_PORT`) | La base de XMS (correlación, inbox y outbox). La clave de `sa` la genera `dev-infra.sh up` al azar en `scripts/dev-infra/.env` (ignorado por git, S-43) |
| OTel Collector | `4317` gRPC · `4318` HTTP (`XMS_OTLP_GRPC_PORT`, `XMS_OTLP_HTTP_PORT`) | **Único destino OTLP** de `xms-api` |
| Tempo · Loki · Prometheus | `3200` · `3100` · `9090` (`XMS_TEMPO_PORT`, `XMS_LOKI_PORT`, `XMS_PROMETHEUS_PORT`) | Trazas · logs · métricas |
| Grafana | `3000` (`XMS_GRAFANA_PORT`; `admin`/`admin`) | Datasources provisionados; salto traza a log |
| Host de XMS del E2E · simulador de LOGAWARE | `5199` y `5200` (`XMS_E2E_PUERTO`) · `18080` (`LGW_SIM_PORT`) | Procesos locales de los E2E, no contenedores |

Los puertos de la instancia predeterminada son los de `unimar-unilog`: no levantes las dos pilas a la vez, cambia los puertos con las variables de la tabla o usa una instancia propia (siguiente sección).

## Instancias: un juego de infraestructura por worktree ([D-054](../../DECISIONS.md#decisiones-locales))

Nombres, volumen y puertos salen de un único punto, [`lib-instancia.sh`](./lib-instancia.sh), que usan `dev-infra.sh`, `lib-esperas.sh`, `migrar-local.sh`, el simulador, las semillas, los dos E2E y `scripts/verify-local.sh`. Lo gobierna una variable opcional, `XMS_DEV_INFRA_ID` (`[a-z0-9]{1,12}`):

| | Sin `XMS_DEV_INFRA_ID` (predeterminada) | `XMS_DEV_INFRA_ID=<id>` |
| :--- | :--- | :--- |
| Proyecto Compose | `xms-dev` | `xms-dev-<id>` |
| Contenedores | `xms-kafka`, `xms-kafka-init`, `xms-sqlserver`, `xms-*` | `xms-<id>-kafka`, `xms-<id>-kafka-init`, `xms-<id>-sqlserver`, `xms-<id>-*` |
| Volumen de SQL Server | `xms-dev_xms-sqlserver-data` | `xms-dev-<id>_xms-sqlserver-data` (todos los volúmenes, dentro de su proyecto) |
| Puertos del host | los de la tabla de arriba | bloque propio (fórmula abajo) |
| PID y log del simulador | `$TMPDIR/xms-simulador-logaware.{pid,log}` | `$TMPDIR/xms-<id>-simulador-logaware.{pid,log}` |

**Sin definirla, todo es como antes**: quien trabaja en el checkout principal no nota nada. `up`, `down`, `status`, `logs` y `reset` actúan **solo sobre su instancia**; `dev-infra.sh instancia` imprime cuál es y sus puertos, y `dev-infra.sh up` y cada E2E lo imprimen al empezar.

**Fórmula del bloque** (determinista, sin estado): `ranura = cksum(id) mod 400` y `base = 21000 + 20 × ranura`. Dentro del bloque: `+0` Kafka · `+1` SQL Server · `+2` OTLP gRPC · `+3` OTLP HTTP · `+4` Loki · `+5` Tempo · `+6` Prometheus · `+7` Grafana · `+8` host del E2E (`+9`, su segunda réplica) · `+10` simulador; `+11` a `+19` quedan libres. Todos los bloques caen en `[21000, 28999]`: fuera de los puertos que la suite levanta en local (los predeterminados de aquí; en `unimar-unilog`, `scripts/dev-infra` —9092, 9308, 8081, 8082, 6380, 3100, 3200, 4317, 4318, 12345, 9090, 3000—, `e2e-integracion` —5393, 6393, 5365, 5280, 6392—, `mdm-dev` y `ums-mock` —2476, 5265, 5180, 4200, 5155—; en `unimar-ums`, su compose local —14330, 6379, 4319, 8889, 13133, 5293, 5173— y 2466) y por debajo de los rangos efímeros de Linux (32768+) y macOS (49152+). Un puerto explícito (`XMS_*_PORT`, `XMS_E2E_PUERTO`, `LGW_SIM_PORT`) **siempre manda**. Dos ids distintos caen en la misma ranura con probabilidad 1/400: el E2E lo detecta (puerto ocupado) y basta con elegir otro id.

**De dónde sale el id**, en este orden: el entorno (definido y **vacío** fuerza la predeterminada) · `scripts/dev-infra/.env` (una línea `XMS_DEV_INFRA_ID=<id>`, cómoda para fijarlo en un worktree) · **en el pre-push**, derivado del worktree · la predeterminada.

**En el pre-push** (`scripts/verify-local.sh`): en el **checkout principal** se usa la predeterminada, como siempre; en un **worktree secundario** de git (su `git-dir` no es el común) se deriva `XMS_DEV_INFRA_ID=wt<cksum de la ruta del worktree>`, estable y distinto por worktree, para que **dos pre-push de worktrees distintos no se pisen** (proyecto, contenedores, volumen, clave de `sa` y puertos propios). Al terminar, el E2E borra esa instancia derivada con sus volúmenes (`reset`): es solo del pre-push y no deja datos huérfanos por worktree; la predeterminada, o una elegida a mano, solo se detiene (`down`), como antes.

```bash
XMS_DEV_INFRA_ID=wt2 bash scripts/dev-infra/dev-infra.sh up          # instancia propia, a mano
XMS_DEV_INFRA_ID=wt2 bash scripts/dev-infra/dev-infra.sh instancia   # qué proyecto y qué puertos
XMS_DEV_INFRA_ID=wt2 bash scripts/dev-infra/e2e-eco.sh               # el E2E contra esa instancia
bash scripts/verify-local.sh instancia                               # qué instancia usará el E2E de tu pre-push aquí
docker compose ls -a | grep xms-dev                                  # instancias de esta máquina (borra las que sobren con su reset)
```

Para arrancar el host de XMS a mano contra una instancia, toma sus valores de `dev-infra.sh instancia`: `Messaging__Kafka__BootstrapServers=localhost:<Kafka>`, la cadena de SQL Server con `localhost,<SQL Server>` y, para LGW-ORT-06, `Xms__Adapters__LGW-ORT-06__BaseUrl=http://127.0.0.1:<simulador>/test-api`, `Xms__Adapters__LGW-ORT-06__LoginUrl=http://127.0.0.1:<simulador>/lms-mobile/api/LoginWebAPI` y `XMS_LGW_COMPANY=UNITST` (el `appsettings.Development.json` apunta al 18080 de la predeterminada; las APIs del simulador cuelgan de `/test-api` y LO-01 de la raíz, como en LOGAWARE).

**Pruebas sin Docker** ([`pruebas/pruebas-instancia.sh`](./pruebas/pruebas-instancia.sh), en el gate `scripts` de `verify-local.sh`): sin id, nombres y puertos de siempre; con id, nombres prefijados y puertos del bloque; id inválido, código 2 con el motivo; puertos explícitos y `.env`; el id derivado solo en un worktree secundario; ninguna de las 400 ranuras choca con los puertos reservados; `dev-infra.sh`, `esperar_sql`, el migrador y el simulador actúan solo sobre su instancia (con un `docker` y un `dotnet` falsos); ningún script nombra a mano contenedores, volumen ni puertos; y `docker compose config` (interpola, no arranca nada) con y sin id.

## Contrato de telemetría

- **Solo OTLP neutral al Collector.** `xms-api` exporta si se le da el endpoint: `Observability__Tracing__OtlpEndpoint=http://localhost:4317` (en otra instancia, su puerto OTLP gRPC). Nunca directo a Tempo, Loki o Prometheus; cambiar de backend es editar [`otel/collector.yml`](./otel/collector.yml).
- **Identidad:** `service.name=xms-acl` (`<sistema>-<componente>` en minúsculas) y `service.namespace=xms`.
- **Correlación:** W3C Trace Context y Baggage. El `transactionId` (`unimar.transaction.id`) se adopta si llega y solo se crea si falta; va en la traza, en el baggage y en cada registro de log.
- **Sin dato personal ni credenciales** (ADR-0193): el Collector borra `authorization`, `cookie`, `url.query` y `db.query.text`; el servicio además redacta los campos sensibles antes de que el registro salga.
- **Retención:** 7 días, solo local.

## Mensajería y E2E

Los topics de [`topics.txt`](./topics.txt) son: `sil.job.event` (entrada, el topic de evento del expediente de SIL, aquí solo para el entorno local, D-055), `xms.tms-order.event` (salida, el acuse de ADR-0304, D-057) y una DLQ por adaptador (`dlq.xms-<código>`; para repetir sus órdenes, [`scripts/ops/reprocesar-dlq.sh`](../ops/README.md)). Los manifiestos Strimzi de lo que XMS posee viven en [`src/infra/kafka`](../../src/infra/kafka/README.md). El Prometheus local carga las alertas de [`prometheus/alertas-xms.yml`](./prometheus/alertas-xms.yml) (DLQ con mensajes, circuit breaker abierto, outbox con fallidos o antiguo, lag de consumo, órdenes huérfanas «en curso»).

```bash
bash scripts/dev-infra/dev-infra.sh up           # Kafka + SQL Server + observabilidad
bash scripts/dev-infra/migrar-local.sh           # esquema con el Migrator oficial (también: status)
bash scripts/dev-infra/e2e-eco.sh                # E2E del eco: infraestructura, migración, host, semillas, verificación
bash scripts/dev-infra/semillas/sembrar-eco.sh   # solo las semillas, contra un host ya en marcha
```

```bash
bash scripts/dev-infra/simulador-logaware.sh up  # simulador de LOGAWARE (Incremento 2); también: down | status | reset | expirar
bash scripts/dev-infra/e2e-lgw-ort06.sh          # E2E de LGW-ORT-06: infraestructura, esquema, simulador, host, semillas y verificación
```

**El E2E es puerta del pre-push** ([D-037](../../DECISIONS.md#decisiones-locales)): `bash scripts/verify-local.sh e2e` corre ambos E2E (sin `--conservar`), exige Docker (sin él falla, no se omite), limpia la infraestructura aunque falle y comprueba que los puertos del host del E2E y del simulador (5199 y 18080 en la predeterminada) quedan libres. En un worktree secundario corre en su propia instancia (ver [Instancias](#instancias-un-juego-de-infraestructura-por-worktree-d-054)). `prepush` lo ejecuta al final y lo omite, avisándolo, si el push solo toca documentación; `full` lo corre siempre.

## Esperas con tope y qué hacer cuando fallan ([D-053](../../DECISIONS.md#decisiones-locales))

Ninguna espera es infinita ni silenciosa: [`lib-esperas.sh`](./lib-esperas.sh) la comparten `dev-infra.sh`, `migrar-local.sh`, el simulador y los E2E, y `verify-local.sh` pone un tope global por E2E.

| Código | Significa | Tope (variable, segundos) |
| :--- | :--- | :--- |
| 3 | SQL Server no llegó a `healthy`: `unhealthy`, el contenedor salió o venció el tope; se imprimen el estado y `docker logs --tail 20 <prefijo>-sqlserver` (`xms-sqlserver` en la predeterminada) | `XMS_ESPERA_SQL_S` = 240 |
| 4 | `<prefijo>-kafka-init` (`xms-kafka-init`) no terminó con salida 0 (se muestra su log) | `XMS_ESPERA_KAFKA_INIT_S` = 120 |
| 5 | un `/health` no respondió o su proceso murió (se muestra el final de su log); el testigo `FIN` o el relevo del candado no llegaron | `XMS_ESPERA_HTTP_S` = 90 · `XMS_ESPERA_TESTIGO_S` = 180/240 · `XMS_ESPERA_RELEVO_S` = 90 |
| 124 | el E2E entero pasó del tope global (`verify-local.sh` muestra `docker ps -a` y la salud) | `XMS_E2E_TOPE_S` = 1200 |

**Causa típica del código 3: `Login failed for user 'sa'`.** SQL Server fija la clave de `sa` al inicializar el volumen, y **el volumen y los contenedores de una instancia se comparten entre todos los worktrees y checkouts que la usan** (la predeterminada, `xms-dev_xms-sqlserver-data` y `xms-*`, la usan todos los que no definen `XMS_DEV_INFRA_ID`): si otro checkout creó el volumen con otra clave, la de tu `scripts/dev-infra/.env` no abre sesión. `dev-infra.sh up` lo detecta antes de levantar (volumen o contenedor existentes sin clave en `.env`, o SQL en marcha cuya clave no abre sesión) y se detiene; **nunca borra nada solo**. Procedimiento:

```bash
bash scripts/dev-infra/dev-infra.sh reset && bash scripts/dev-infra/dev-infra.sh up   # borra los datos locales de TODA la infraestructura de la instancia
```

El mensaje trae el `XMS_DEV_INFRA_ID=<id>` delante cuando la instancia no es la predeterminada. Reglas de convivencia: **un solo usuario por instancia a la vez** (no corras un E2E mientras otro checkout usa la misma), y ante una clave distinta, `reset` o una instancia propia ([G-030](../../GAPS.md#registro), cerrado por D-054). El pre-push de un worktree secundario ya usa la suya.

**Pruebas de los scripts de espera y de la instancia** (sin Docker, con un `docker` y un `curl` falsos en el `PATH`): `bash scripts/verify-local.sh scripts` (también corren en `fast`, `prepush` y `full`).

Las semillas y el simulador están descritos en [`semillas/`](./semillas/README.md).
