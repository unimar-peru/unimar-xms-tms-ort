# GAPS.md — unimar-xms

> **Estado:** Activo | **Propietario:** Unimar S.A. | **Regla:** S-20
> **Pendientes:** 30 · **En curso:** 0 · **Cerrados:** 9 · **Total:** 39

Registro único de gaps y oportunidades de este satélite. Los contadores de arriba los recalcula el validador; no se editan a mano.

Se ordena y recalcula en cada commit, mediante el validador que provee el plugin `unimar-core`:

```bash
# La copia instalada la declara el cliente en installed_plugins.json: se lee
# de ahí, no del número mayor del caché, que nunca se recoge (ADR-0169 §2.6).
UNIMAR_CORE=$(node -e '
  const { resolve } = require("path");
  const registro = process.env.HOME + "/.claude/plugins/installed_plugins.json";
  let entradas = [];
  try { entradas = require(registro).plugins?.["unimar-core@unimar"] ?? []; } catch {}
  const aqui = process.cwd();
  const entrada = entradas.find((e) => e.projectPath && resolve(e.projectPath) === aqui)
    ?? entradas.find((e) => e.scope === "user")
    ?? entradas[0];
  if (!entrada?.installPath) {
    console.error("unimar-core no está instalado; ejecuta: claude plugin enable unimar-core@unimar");
    process.exit(1);
  }
  console.log(entrada.installPath);
')
node "$UNIMAR_CORE/scripts/validate-gaps.mjs" --fix
```

## Orden canónico

Los **pendientes van siempre primero**. Después: criticidad, luego complejidad — para que a igual criticidad se ataque antes lo barato.

## Reglas duras

- IDs únicos con formato `G-NNN`.
- La **dimensión** debe ser una casilla de [MADUREZ.md](./MADUREZ.md): el validador las deriva de su columna `Dim.`.
- Un gap **`Cerrado` exige evidencia**: commit, PR o ADR. El validador rechaza un cierre sin respaldo.
- Cada gap declara su **`Apertura`** en formato `AAAA-MM-DD`. Sin fecha no hay antigüedad, y sin antigüedad un gap envejece invisible.
- Cada casilla de madurez con nivel < 5 necesita **al menos un gap en su dimensión**. Lo comprueba `validate-correspondencia.mjs`.

## Registro

| ID | Gap u Oportunidad | Criticidad | Complejidad | Estado | Dimensión | Evidencia | Apertura |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| G-021 | Obtener de LogAware las URLs base y las credenciales de LO-01 de sus ambientes UAT y PRODUCCIÓN, y de la plataforma de eventos los clústeres Kafka con sus certificados por ambiente: sin ellos LGW-ORT-06 no puede encenderse fuera de Development, y la guarda de arranque (D-051) rechaza una URL local o de simulador | Alta | Baja | Pendiente | Arq-Confiabilidad | — | 2026-11-23 |
| G-019 | Decidir el almacén de secretos de UAT y PRODUCCIÓN (ADR aceptado en `unimar_arch`): hoy XMS solo exige que `ConnectionStrings__Xms`, `Messaging__Kafka__*` y las referencias `env:`/`file:` de LO-01 lleguen por entorno o archivo montado (D-051); falta elegir quién los guarda, rota y audita (secret manager) y cómo se inyectan | Alta | Media | Pendiente | Arq-Seguridad | — | 2026-11-23 |
| G-031 | R-06 incumplida: `ServiceOrderSent` de SIL no trae las citas de retiro del vacío ni de ingreso a puerto (ni contacto del cliente, peso, volumen ni temperatura reefer). Por decisión del propietario del 2026-12-01 XMS las completa con valores por omisión (retiro = llenado − 4 h, ingreso = llenado + 6 h acotado al cut-off, peso y volumen estimados de R-05; D-056) y SIL no se amplía; decidir si SIL las incorpora a la foto o si el negocio acepta la estimación | Alta | Media | Pendiente | SDLC-Diseno | — | 2026-12-01 |
| G-035 | `POST /api/v1/tms/order-cancellations` (D-058) no autentica al llamador: es servicio interno de la suite y no pasa por el borde de usuarios, pero hoy cualquiera con red hasta `xms-api` puede pedir una anulación. Decidir la autenticación servicio a servicio (token de cliente de UMS o mTLS) con un ADR de `unimar_arch` y aplicarla junto con SIL | Alta | Media | Pendiente | Arq-Seguridad | — | 2026-12-01 |
| G-012 | Declarar destino gobernado, retención y protección de log, métrica y traza de `xms-api` en UAT y producción (S-36): hoy solo `scripts/dev-infra` retiene 7 días en local y el destino real lo opera otro | Media | Baja | Pendiente | Arq-Operacion | — | 2026-11-18 |
| G-013 | Proponer a `unimar-shells` etiquetas dinámicas por llamada en `StageAspect`/`AopMetrics` (p. ej. un código de adaptador): hoy `unimar.aop.duration`/`failures` no distinguen adaptador y `TelemetryBehavior` conserva un span propio `xms.pipeline.step` con `unimar.adapter.*` (D-044); al existir, retirar ese comportamiento | Media | Baja | Pendiente | Arq-Operacion | — | 2026-11-20 |
| G-016 | Cubrir el `SqlServerLeaderLock` de la shell con prueba de integración contra SQL Server real (G-094 de `unimar-shells`): al adoptar `Leadership` XMS retiró `CandadoDeLiderSqlServerTest` y hoy solo lo ejercen `DosReplicasDeExtremoAExtremoTest` y `e2e-lgw-ort06.sh` (paso 8); contribuir esa prueba a la shell o recuperarla en XMS si se detecta una regresión que el E2E no vea (D-046) | Media | Baja | Pendiente | Arq-Mantenibilidad | — | 2026-11-20 |
| G-023 | Ajustar R-04 de la hoja 5 de reglas del Excel de integración: ya no distingue «Lleno» y «Vacío»; la carga es una línea por tipo y clase de contenedor manifestado en la OTR, igual en `carga[]` y en `plan[].cargas[]` de cada tramo (D-052). El Excel no se edita desde este repositorio | Media | Baja | Pendiente | SDLC-Diseno | — | 2026-11-23 |
| G-027 | Decidir con el propietario las divergencias entre el seguimiento v0.2 y lo construido: `puntoaPunto` «True por defecto» (F-022) frente a `false` con dos recojos; peso y volumen «enviar 1» (F-047, F-048) frente a la estimación por tipo ISO (R-05); centro de costo «CeCo Varios» por defecto (F-017) frente a la homologación del centro de SIL; prioridad fija BAJA (F-015) frente a la de SIL | Media | Baja | Pendiente | SDLC-Diseno | — | 2026-11-23 |
| G-028 | Elevar a ADR aceptado en `unimar_arch` lo que D-052 deja como propuesta si toca el estándar: selección de la plantilla de tramos con `Unimar.Shells.Net.Factory` y XMS arma siempre dos tramos (SIL no define planes). No se crea el ADR desde este repositorio (S-06) | Media | Baja | Pendiente | SDLC-Diseno | — | 2026-11-23 |
| G-034 | ADR-0304 está `Aceptado` en `main` de `unimar_arch` pero no viene en el plugin `unimar-core` 1.116.0 que este satélite consume: D-057 y D-058 lo citan por enlace y los nombres del topic y de los `ce_type` del acuse (D3) siguen como **propuesta**. Al publicarse en el plugin, subir la versión y retirar la marca de propuesta si D3 se cierra | Media | Baja | Pendiente | Arq-Mantenibilidad | — | 2026-12-01 |
| G-036 | Proponer a `unimar-shells` un gancho previo a la DLQ en `KafkaConsumerHost` (por ejemplo `IDeadLetterObserver`): hoy XMS replica `ConsumerFailurePolicy` en `FailureAcknowledgingProcessor` para publicar el acuse `failed` antes de la DLQ (D-057); es exacto para lo permanente y el techo de la orden, pero en fallos de infraestructura cuenta junto lo que la shell separa en sondas y puede adelantar el `failed` | Media | Baja | Pendiente | Arq-Confiabilidad | — | 2026-12-01 |
| G-037 | B-15: una aceptación de LOGAWARE sin número de ORT sale como `accepted` con `externalReference` nulo (el contrato lo permite y XMS alerta a soporte), pero el consumidor de SIL exige la referencia en `ACCEPTED` y manda ese acuse a `dlq.sil-xms-dispatch`. Acordar con SIL si lo acepta sin ORT o si XMS lo publica de otra forma | Media | Baja | Pendiente | SDLC-Diseno | — | 2026-12-01 |
| G-039 | El ejemplo del AsyncAPI 0.8.0 de SIL trae un RUC de cliente (`20512345678`) con dígito verificador inválido, que XMS rechaza por R-09; y sus códigos (categoría `FRUTA`, unidad `CNT`, lugares `DEP-000012-01`, `LL-0007`, `PECLL-DPWORLD`) solo resuelven si existen en las equivalencias y la proyección de lugares de XMS del entorno. Avisar a SIL para corregir el ejemplo y alinear las semillas de los entornos compartidos (las locales ya los llevan) | Media | Baja | Pendiente | SDLC-Diseno | — | 2026-12-01 |
| G-001 | Declarar y cablear gitleaks, dependencias y firma de webhooks del ACL | Media | Media | Pendiente | Arq-Seguridad | — | 2026-11-17 |
| G-002 | Fijar presupuestos de latencia y rendimiento del ACL | Media | Media | Pendiente | Arq-Rendimiento | — | 2026-11-17 |
| G-003 | Declarar el comportamiento degradado ante cada sistema externo (S-42) | Media | Media | Pendiente | Arq-Confiabilidad | — | 2026-11-17 |
| G-004 | Instrumentar logs, métricas y trazas con destino gobernado | Media | Media | Pendiente | Arq-Operacion | — | 2026-11-17 |
| G-005 | Cablear analizador estático .NET con umbrales de ADR-0056 D4 | Media | Media | Pendiente | Arq-Mantenibilidad | — | 2026-11-17 |
| G-006 | Aprobar el PRD de XMS | Media | Media | Pendiente | SDLC-Concepcion | — | 2026-11-17 |
| G-007 | Diseñar el contrato del ACL y sus mensajes | Media | Media | Pendiente | SDLC-Diseno | — | 2026-11-17 |
| G-008 | Crear la solución .NET y la primera capa del ACL | Media | Media | Pendiente | SDLC-Construccion | — | 2026-11-17 |
| G-009 | Definir pruebas de contrato por sistema externo | Media | Media | Pendiente | SDLC-Validacion | — | 2026-11-17 |
| G-010 | Definir despliegue por entorno y manifiesto | Media | Media | Pendiente | SDLC-Entrega | — | 2026-11-17 |
| G-024 | `paquetes[]` de ORT-06 se omite (F-085 a F-092 y F-106 a F-109, «No soportado») hasta que SIL capture contenedores individuales (N.° de contenedor, precintos, tipo de unidad); al existir, añadirlo a la cabecera común con su prueba (D-052) | Media | Media | Pendiente | SDLC-Diseno | — | 2026-11-23 |
| G-025 | Campos de la v0.2 «Por confirmar» o «Pendiente» que dependen de LogAware o del negocio de SIL: dónde cargar la temperatura (F-096), categoría y tipo de carga (F-010 a F-013), moneda del presupuesto y sus indicadores automáticos (F-097, F-028 a F-036; hoy `Budget` vacío), contactos de la cabecera (F-018 a F-020), ventana horaria de `fechaInicioReq`/`fechaFinReq` (F-024, F-025) y UBIGEO del recojo (F-056) | Media | Media | Pendiente | SDLC-Diseno | — | 2026-11-23 |
| G-020 | Desplegar `xms-api` en UAT y PRODUCCIÓN: no existe despliegue de ninguno de los dos ambientes (manifiesto, orquestador, borde TLS, migrador previo) ni se conocen los hosts públicos y de sonda que van en `AllowedHosts`, por lo que `appsettings.Uat.json` y `appsettings.Production.json` lo dejan vacío y el host no arranca hasta que el entorno lo inyecte (D-051); completa G-010 con el alcance por ambiente | Media | Alta | Pendiente | SDLC-Entrega | — | 2026-11-23 |
| G-011 | `npm audit` de `src` avisa 1 vulnerabilidad moderada (minimatch, por `nx` 23.3.0) sin arreglo aplicable hoy: el único ofrecido baja a nx 17.2.8, que rompe el workspace; revisar al publicarse un nx corregido | Baja | Baja | Pendiente | Arq-Seguridad | — | 2026-11-17 |
| G-014 | Proponer a `unimar-shells` una forma de reconocer el plazo agotado en `ICircuitFailureClassifier` sin referenciar Polly: el clasificador recibe `Polly.Timeout.TimeoutRejectedException` y `AdapterCircuitPolicy.CountsAsFailure` lo nombra, lo que ADR-0216 D4 pide evitar; al existir (p. ej. entregar `CallTimeoutException` o un marcador propio), retirar esa referencia (D-045) | Baja | Baja | Pendiente | Arq-Mantenibilidad | — | 2026-11-20 |
| G-038 | `[xms_correlation].[Dispatches]` guarda la foto completa de cada `ServiceOrderSent` (datos de empresas, sin datos personales) y `[Cancellations]` el resultado de cada anulación, sin política de retención ni purga (D-058); fijar cuánto se conservan y purgar lo vencido | Baja | Baja | Pendiente | Arq-Operacion | — | 2026-12-01 |
| G-022 | Confirmar con SIL el dato adicional del servicio de transporte que trae el **depósito temporal** (`ubicaciones.depositoTemporal`, propuesta que reemplaza a `depositoVacios`) y si `citas.retiroVacio` pasa a llamarse por el depósito temporal; hoy el contrato de entrada, el simulador y las semillas lo llevan como propuesta (D-052). Cerrado: SIL ya lo trae en `ServiceOrderSent` como depósito de vacíos de la orden (`sentOrder.transport.emptyContainerDepotAddress`, si no `emptyContainerDepot`) y el ACL lo lee de ahí; la cita de retiro del vacío no llega y se estima (D-055, D-056, G-031) | Alta | Baja | Cerrado | SDLC-Diseno | D-056; commit 13a1153 | 2026-11-23 |
| G-029 | El pre-push se colgó 1 h 40 min en `e2e-eco.sh`: espera de `healthy` sin tope y sin mirar `unhealthy`, con la causa (`Login failed for user 'sa'` por una clave distinta en el volumen compartido entre worktrees) oculta tras `>/dev/null`. Cerrado: esperas con tope y causa en `lib-esperas.sh`, detección previa en `dev-infra.sh up`, tope global por E2E en `verify-local.sh` y pruebas con shim (D-053) | Alta | Baja | Cerrado | Arq-Operacion | D-053; `scripts/dev-infra/lib-esperas.sh`, `scripts/dev-infra/pruebas/pruebas-esperas.sh` (corre en `verify-local.sh scripts`) | 2026-11-23 |
| G-033 | El acuse `FAILED` de ADR-0304 D2.2 no existía: una entrega que agotaba sus reintentos iba a la DLQ sin decirle nada al emisor, que la veía como publicada sin acuse. Cerrado: el acuse `xms.tms-order.failed` sale por el outbox antes de la DLQ (`FailureAcknowledgingProcessor`, D-057); la precisión en fallos de infraestructura queda en G-036 | Alta | Media | Cerrado | Arq-Confiabilidad | D-057; commit db455a8 | 2026-12-01 |
| G-015 | Proponer a `unimar-shells` un indicador observable del estado de la elección (`leadership.held` por recurso, 1 si este proceso tiene el candado) en `Leadership`, y con él retirar `LeaderIndicator` y `xms.leader.held` y apuntar la alerta `XmsAdaptadorSinLider` a la métrica de la shell. Cerrado: la shell publicó `Leadership` 0.1.1 con el gauge `leadership.held` y `LeaderElection : IDisposable` (commit 8c848e3 de `unimar-shells`); XMS la adopta, retira ambos y la alerta lee `leadership_held{leadership_resource=~"xms:leader:.*"}` (D-048) | Media | Baja | Cerrado | Arq-Operacion | D-048 (enmienda D-046); `unimar-shells` commit 8c848e3, paquete `Unimar.Shells.Net.Leadership` 0.1.1 | 2026-11-20 |
| G-026 | Proponer a `unimar-shells` el arreglo de `Unimar.Shells.Net.Factory.Installer` 1.1.0: `AddTransient<T, T>()` (el ejemplo del README) registra el servicio apuntando a sí mismo y la resolución no termina (consume CPU sin lanzar). Cerrado: la shell corrigió el registro y publicó `Factory` e `Installer` 1.1.1 (commit 18f36ca, PR #123 de `unimar-shells`, G-100 allí); XMS sube a 1.1.1 y retira la advertencia del módulo (D-052) | Media | Baja | Cerrado | Arq-Mantenibilidad | D-052; `unimar-shells` commit 18f36ca (PR #123, G-100 allí); paquetes `Factory` e `Installer` 1.1.1 publicados en el feed `unimar` | 2026-11-23 |
| G-030 | Aislar la infraestructura de dev-infra por worktree (p. ej. `XMS_DEV_INFRA_ID` que prefije el nombre del proyecto Compose, los contenedores `xms-*`, el volumen y los puertos): hoy proyecto `xms-dev`, contenedores y volúmenes se comparten entre worktrees, así que dos checkouts pisan la infraestructura y la clave de `sa` del otro (G-029). Cerrado: `scripts/dev-infra/lib-instancia.sh` es el único punto que calcula proyecto, contenedores, volumen y puertos por `XMS_DEV_INFRA_ID` (sin él, todo como antes; con él, `xms-dev-<id>`, `xms-<id>-*` y un bloque de puertos `21000 + 20 × (cksum(id) mod 400)`), y `verify-local.sh` deriva un id propio solo en un worktree secundario (D-054). Probado sin Docker (shim y `docker compose config`, que no arranca nada); la verificación con Docker real la hace el E2E del pre-push | Media | Media | Cerrado | Arq-Operacion | D-054; `scripts/dev-infra/lib-instancia.sh`, `scripts/dev-infra/pruebas/pruebas-instancia.sh` (corre en `verify-local.sh scripts`, `fast`, `prepush` y `full`), `scripts/dev-infra/docker-compose.yml` | 2026-11-23 |
| G-032 | Los nombres de la integración con SIL estaban en español frente a ADR-0249 v1.2.0 (D4/D6 en inglés): entrada `sil.solicitud.evento` con `sil.solicitud.orden-transporte-emitida/-anulada` y salida `xms.entrega-orden-transporte.evento` con `.aceptada/.rechazada`. Cerrado: un solo corte sin doble publicación (D16 §2) a `sil.job.event`/`sil.job.service-order-sent` y `xms.tms-order.event` con `xms.tms-order.*`; Messaging 0.2.0 de la shell, que admite los nombres en inglés (D-055, D-057) | Media | Media | Cerrado | Arq-Mantenibilidad | D-055, D-057; commits 99cb8ba y db455a8 | 2026-12-01 |
| G-017 | Proponer a `unimar-shells` que `ISessionTokenProvider.ExecuteAsync` acepte un token ya adquirido: el pipeline de XMS entrega un `ProviderSession` con el token que tomó antes, y `LogawareApiClient` lo usaba en el primer intento y solo después recurría a `Invalidate` y `GetTokenAsync` para el único reintento a mano. Cerrado: la shell publicó `Sessions` 0.1.2 con la sobrecarga `ExecuteAsync(acquiredToken, call, ct)` (commit 4ed7991, PR #122 de `unimar-shells`); XMS la adopta, `PostAsync` traduce el 401 a `CredentialRejectedException` dentro de la llamada y desaparece el reintento propio (D-050). Sin cambio de suelos: las pruebas de `ApiClientTest` siguen todas | Baja | Baja | Cerrado | Arq-Mantenibilidad | D-050 (enmienda D-047 y D-049); `unimar-shells` commit 4ed7991 (PR #122), paquete `Unimar.Shells.Net.Sessions` 0.1.2 | 2026-11-22 |
| G-018 | Proponer a `unimar-shells` el registro de varias sesiones por contenedor (por nombre) en `Sessions`: `AddSessionTokenProvider<TFactory>` registraba una sola y XMS necesita una por adaptador de LOGAWARE, por lo que construía `SessionTokenProvider` a mano en `LogawareConnection`. Cerrado: la shell publicó `Sessions` 0.1.1 con sesiones por nombre (servicios con clave, `ISessionTokenProviders`; commit dc24aab, PR #120 de `unimar-shells`); XMS la adopta, registra una sesión por adaptador con su código como nombre y retira la construcción manual (D-049). Ficha del suelo a la baja: `Adapters.Common.Test` pasó de 15 a 7 porque las 8 pruebas de `SessionManagerTest` se retiraron con el código y la shell las cubre (`SessionTokenProviderTests`) | Baja | Baja | Cerrado | Arq-Mantenibilidad | D-049 (enmienda D-047); `unimar-shells` commit dc24aab (PR #120), paquete `Unimar.Shells.Net.Sessions` 0.1.1 | 2026-11-21 |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
