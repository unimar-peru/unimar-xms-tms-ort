# Semillas y simulador

## Incremento 1 — semillas del broker

[`sembrar-eco.sh`](./sembrar-eco.sh) publica en `sil.job.event`, como `ServiceOrderSent` de SIL (D-055), **todos los casos** que un adaptador debe resolver, con el adaptador de eco `ECO-TST-00`; [`../e2e-eco.sh`](../e2e-eco.sh) las siembra y verifica el resultado. Son las mismas formas que las semillas de las pruebas (`Seeds.cs` en `Unimar.Xms.Presentation.IntegrationTest`).

| Caso | Qué envía | Desenlace esperado |
| :--- | :--- | :--- |
| Orden nueva | `v1` | acuse `aceptada`; correlación `Accepted` con el n.° de ORT |
| Duplicada | `v1` dos veces con el mismo `ce_id` | un solo acuse (inbox) |
| Versión menor o igual | `v2`, luego `v1` y `v2` | un solo acuse (guardia de versión) |
| Versión posterior | `v1`, luego `v2` | dos acuses |
| Anulación | emitida `v1`, anulada `v2` | dos acuses |
| Rechazo | modo `reject` | acuse `rechazada`, sin reintento |
| Modo desconocido | modo inexistente | acuse `rechazada` (`echo.mode.invalid`) |
| Contrato ajeno | `ce_type` que el grupo no consume | ignorado y confirmado, sin DLQ |
| Mensaje envenenado | cuerpo que no es JSON | `dlq.xms-eco-tst-00`, sin bloquear la partición |
| Reintento agotado | modo `fail` | 3 reintentos en sitio y a la DLQ |
| Tercero caído | modo `unavailable` | circuit breaker abierto y DLQ por infraestructura |

El `transactionId` de las semillas es `TX-2026-SEMBRADA` (el alfabeto de los localizadores no tiene I, L, O ni U) y debe reaparecer en el baggage y en las cabeceras del acuse y en la correlación; el rastro se filtra por `unimar.adapter.code` exacto (`ECO-TST-00`), por familia (`ECO-TST`) y por sistema (`ECO`).

## Incremento 2 — semillas de `LGW-ORT-06` y simulador de LOGAWARE

- [`lgw-ort06-homologacion.sql`](./lgw-ort06-homologacion.sql) carga (idempotente) las equivalencias SIL → LOGAWARE de XMS, la proyección de lugares de MDM y los mapeos de cliente y transportista (D-061, tablas `xms_lgw_ort06.Sil_Logaware_Clientes` y `Sil_Logaware_Transportistas`), con **datos ficticios**; es la **única fuente** que usan dev-infra y las pruebas de extremo a extremo.
- [`sembrar-lgw-ort06.sh`](./sembrar-lgw-ort06.sh) carga esas tablas y publica en `sil.job.event` todos los casos del adaptador como `ServiceOrderSent`; con `XMS_SEMILLAS_MAPA` anotan el `ce_id` de cada envío, que es la clave del acuse (D-057); [`../e2e-lgw-ort06.sh`](../e2e-lgw-ort06.sh) levanta todo (infraestructura, esquema, simulador y host), siembra y verifica.
- [`lgw-ort06-homologacion-unitst.sql`](./lgw-ort06-homologacion-unitst.sql) son **datos de pruebas del entorno UNITST de LOGAWARE** (test-api, prueba en vivo del 2026-12-18): centro de costo `OPE`, unidad `CNT` y tipo de servicio `EXPO` (los del Excel v0.2), cliente 20104420282 y transportista 20601258481. Da de baja, sin borrarlas, las equivalencias de tipo y categoría de carga hacia «General» y las ficticias, para que viajen el producto y el tipo de producto de SIL. Se carga a mano después de la semilla anterior, solo para probar contra UNITST; de las pruebas automáticas, solo una la usa, para comprobar esa baja.
- **Ninguna de estas semillas se carga en QA, UAT ni PRODUCCIÓN.** Allí la homologación oficial la carga `Unimar.Xms.Migrator seed`, con [`lgw-ort06-homologacion-oficial.sql`](../../../src/apps/xms-api/Unimar.Xms.Migrator/Seed/lgw-ort06-homologacion-oficial.sql).
- [`../simulador-logaware.sh`](../simulador-logaware.sh) levanta el simulador, con el contrato real (APIs bajo `/test-api`, LO-01 por `PUT` en la raíz con la compañía `UNITST`, orden plana validada contra el esquema del Swagger y bloqueo tras 3 inicios de sesión fallidos) (`up`, `down`, `status`, `reset`, `expirar`). El escenario de cada orden lo elige su `erpCodigo`: `SIM-REJECT-…`, `SIM-PLANNED-…`, `SIM-500-…`, `SIM-500ONCE-…`, `SIM-TIMEOUT-…`, `SIM-LATE-…`, `SIM-NONUM-…`, `SIM-GARBAGE-…`, `SIM-429-…` (429 con `Retry-After` de 1 s la primera vez y acepta después; `Simulator__RetryAfter`, `Simulator__RetryAfterAsDate` y `Simulator__OmitRetryAfter` cambian la cabecera); cualquier otro se acepta.

| Caso | Qué envía | Desenlace esperado |
| :--- | :--- | :--- |
| Nueva | `v1` válida | acuse `aceptada` con n.° de ORT; LOGAWARE recibe 1 orden |
| Duplicada | `v1` dos veces con el mismo `ce_id` | un solo acuse (inbox); LOGAWARE no se vuelve a llamar |
| Versión menor o igual | `v2`, luego `v1` y `v2` | un solo acuse |
| Reenvío | `v1` y `v2` con la misma clave | dos acuses con el mismo n.° de ORT; 1 orden en LOGAWARE |
| Anulación | emitida `v1`, anulada `v2` | dos acuses; la orden queda anulada («C») |
| Rechazo de negocio | escenario `REJECT` | `rechazada` con los errores de LOGAWARE, sin reintento |
| Orden planificada | alta `v1` y cambio `v2` | `v1` aceptada, `v2` rechazada (`lgw.ort06.already_planned`) |
| Aceptación sin número | escenario `NONUM` | `aceptada` con ORT nula (la respuesta documentada por el Swagger); el contador lo registra y la alerta es informativa |
| Falla técnica que se recupera | escenario `500ONCE` | `aceptada` tras reintentar |
| LOGAWARE excede su límite (429 con `Retry-After`) | escenario `429` (`LIMITE` en la semilla) | el limitador pausa a todos los llamadores y la orden queda `aceptada` tras la pausa (D-033) |
| LOGAWARE caído | escenario `500` | circuit breaker y DLQ por infraestructura |
| LOGAWARE no responde (`LENTA` en la semilla) | escenario `TIMEOUT` | el tope de la orden (`OrderTimeout`, D-035) corta la llamada: indisponibilidad reintentable, DLQ por infraestructura y ningún vencimiento del manejador (el E2E fija `OrderTimeout` 4 s < `CallTimeout` 5 s < `HandlerTimeout` 20 s) |
| Respuesta que no es JSON | escenario `GARBAGE` | reintento en sitio (3) y DLQ |
| Respuesta tardía | escenario `LATE` | `aceptada` pese a la demora |
| Carga seca sin transportista ni reefer (`SECA`) | `refrigerada` falso, sin `transportista` ni `reefer` | `aceptada`; ORT-06 sin `aireAcondicionado`, `temperatura` ni `transportistaDctoIdentidadNumero` (v0.2) |
| Booking de más de 20 caracteres (`BOOKINGLARGO`) | `booking` largo | `aceptada`; `cargas[].dctoRef` (20 caracteres en el seguimiento de UNILOG) se omite y el booking viaja completo en `dctoReferenciaB` |
| Tipo de operación sin plantilla de tramos (`IMPO`) | `tipoOperacion` `IMPO` | `rechazada` con `ort06.operation.unsupported`, sin llamar (selección por Factory, D-052) |
| Temperatura que no es número (`TEMPMALA`) | carga refrigerada con `reefer.temperatura` «abc» | `rechazada` con `ort06.reefer.temperature.invalid`, sin llamar |
| Dato obligatorio vacío, cliente mapeado a un RUC inválido, cliente o transportista mapeado a un documento que LOGAWARE no conoce (CLI-01 / PRO-01), cliente sin mapeo ni PE-RUC (`SINMAPEO`), sin equivalencia, lugar dado de baja, valor que no cabe | un caso por cada uno | `rechazada` con su código, sin llamar a ORT-06 |
| Cliente sin código SIL (`SOLORUC`) y transportista terrestre en `transport.carrier` (`CONTRANSP`, propuesta a SIL) | mapeo por RUC de SIL; mapeo por código | `aceptada`; viajan los documentos de las tablas de mapeo: con fila vigente, manda la fila (D-061) |
| Cliente con el mapeo dado de baja (`CLIENTEBAJA`) | código `CLI-BAJA` y un RUC sin fila que LOGAWARE conoce | `aceptada`; la fila no cuenta y viaja el RUC de SIL |
| Mensaje envenenado y contrato ajeno | cuerpo que no es JSON; `ce_type` ajeno | DLQ sin bloquear la partición; ignorado y confirmado |

El vencimiento del token se prueba con `simulador-logaware.sh expirar` (o con `Simulator__TokenLifetime=00:00:30`).

Cada semilla cubre todos los casos de su paso y es parte de su terminado ([plan de implementación](../../../docs/02-diseno/plan-implementacion-xms-001.es.md)).
