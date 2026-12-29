# Historia Funcional — XMS: adaptador de LOGAWARE por ORT-06 (`LGW-ORT-06`)

> **Artefacto:** Historia Funcional
> **Identificador:** `FS-XMS-001`
> **PRD Origen:** `PRD-XMS-001`
> **Fase:** 2 — Diseño y Arquitectura
> **Alcance:** local
> **Estado:** Borrador
> **Versión:** 0.1.2
> **Adaptador:** `LGW-ORT-06` (solo `EXPO` con contenedor completo y solo la ida)
> **Plantilla canónica:** `plantilla-historia-funcional` (Hub de Plantillas del estándar, S-01)
> **Generado por el alta:** 2026-11-17 · [ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)
> **Entradas:** [PRD-XMS-001](../01-concepcion/prd-xms-001.es.md) v0.1.4 · [Visión de producto](../01-concepcion/vision-producto-xms.es.md) · [Backlog ágil](../01-concepcion/backlog-agil-xms-001.es.md) · historias de usuario [US-XMS-001](../01-concepcion/historia-usuario-xms-001.es.md) a [US-XMS-015](../01-concepcion/historia-usuario-xms-015.es.md)
> **Documentos hermanos:** [Blueprint técnico](./blueprint-xms-001.es.md) (el «cómo») · [Plan de implementación](./plan-implementacion-xms-001.es.md) · [Catálogo de adaptadores](./catalogo-adaptadores-xms.es.md)

---

## Tabla de navegación

| Sección | Qué contiene |
| :--- | :--- |
| [1. Resumen ejecutivo](#1-resumen-ejecutivo) | Qué hace el adaptador y para quién |
| [2. Contexto y actores](#2-contexto-y-actores) | Quién interviene y qué hace cada uno |
| [3. Precondiciones](#3-precondiciones) | Lo que debe cumplirse antes del primer envío |
| [4. Flujo principal](#4-flujo-principal) | De la orden publicada al acuse devuelto, paso a paso |
| [5. Flujos alternativos y de excepción](#5-flujos-alternativos-y-de-excepción) | Qué pasa cuando algo no sale bien y qué ve el usuario |
| [6. Reglas de negocio aplicables](#6-reglas-de-negocio-aplicables) | RN-XMS que gobiernan el flujo |
| [7. Estados de la orden](#7-estados-de-la-orden) | Mirada de XMS y correspondencia con SIL |
| [8. Datos de negocio que intervienen](#8-datos-de-negocio-que-intervienen) | Qué información viaja, sin campos técnicos |
| [9. Escenarios de aceptación](#9-escenarios-de-aceptación) | Dado/Cuando/Entonces trazados a CA-XMS |
| [10. Diagramas](#10-diagramas) | Actividad, estados e interacción |
| [11. Trazabilidad](#11-trazabilidad) | RF-XMS → paso del flujo → historia |
| [12. Supuestos y pendientes](#12-supuestos-y-pendientes) | Lo no confirmado y quién lo decide |
| [13. Glosario](#13-glosario) | Términos |
| [14. Historial de Cambios](#14-historial-de-cambios) | Versiones |

**Convenciones.** _Propuesta_ o _por validar_ marca lo que ni LogAware ni el propietario han confirmado: no es decisión. Esta historia describe **qué** hace el adaptador y **qué ve** cada persona; el **cómo** (contratos, campos, mecánica de reintentos, sesión y trazas) está en el [blueprint técnico](./blueprint-xms-001.es.md). Los criterios son los CA-XMS-001 a 025 del PRD: aquí no se inventa ninguno. «Excel» es la especificación de integración ORT-06 v0.1 del 12-nov-2026 (reglas `R-xx`, matriz `M-xx`, brechas `B-xx`, campo `F-001`), citada como en el PRD.

---

## 1. Resumen ejecutivo

Cuando SIL publica la orden de una exportación (`EXPO`, contenedor completo), un adaptador de XMS la toma del bus, descarta lo que ya quedó viejo, comprueba que esté completa y que cada cliente, ubicación y catálogo tenga su equivalencia en LOGAWARE, la traduce al formato de ORT-06, se identifica ante LOGAWARE si hace falta, la envía y devuelve a SIL el acuse con el número de ORT, o el rechazo con su motivo, con **el mismo identificador de transacción** con que salió.

Lo que garantiza, en una línea cada una:

- **Una sola orden por solicitud:** reenviar o recibir dos veces el mismo mensaje no duplica nada.
- **Un mensaje viejo no pisa a uno nuevo.**
- **Lo que no cumple no llega a LOGAWARE:** vuelve a SIL con el dato que falta.
- **La sesión vencida no se nota:** XMS se autentica de nuevo solo, una vez.
- **Un rechazo de negocio no se reintenta;** una falla técnica sí, con espera creciente, y si no se resuelve queda en una cola de errores con alerta a soporte.
- **Ninguna orden se pierde** y cada una se puede seguir de extremo a extremo.

Criterio de éxito del PRD: toda orden `EXPO` válida llega a LOGAWARE una sola vez, SIL recibe siempre acuse o rechazo y ninguna falla queda sin alerta. Alcance: solo el adaptador de LOGAWARE por ORT-06; SAP, SUNAT, VUCE/SENASA, GPS, navieras, ORT-07, ORT-03, eventos de viaje y webhooks son PRD posterior (RN-XMS-02).

## 2. Contexto y actores

**Contexto.** XMS es la única vía de la suite hacia sistemas externos ([D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)): SIL nunca llama a LOGAWARE. LOGAWARE crea maestros por su cuenta si un nombre no coincide, sobrescribe la orden si se reenvía la misma clave, rechaza cambios sobre una orden ya planificada y cierra la sesión cada 20 minutos sin renovarla (Excel R-01, R-07, R-08, B-09, B-17, F-001); por eso el adaptador no puede ser un reenvío mudo (PRD §3).

| Actor | Rol | Qué hace en esta historia | Qué ve o recibe |
| :--- | :--- | :--- | :--- |
| **Planificador de SIL** (supuesto, SP-XMS-09) | Principal | Confirma, corrige o anula la solicitud en SIL | Acuse con número de ORT o rechazo con el motivo, como aviso u observación de la solicitud |
| **Soporte y operaciones de TI** (supuesto) | Secundario | Sigue una orden por su identificador y atiende la cola de errores | Alerta cuando algo queda sin entregar; rastro de extremo a extremo |
| **Equipo de XMS** (supuesto) | Secundario | Es dueño del adaptador: traducción, sesión, resiliencia, correlación y rastro | Alertas del adaptador; correspondencia orden ↔ número de ORT |
| **LOGAWARE TMS** | Tercero | Acepta o rechaza cada llamada; se identifica con una sesión de 20 minutos | Órdenes completas, sin duplicados, sin el identificador de transacción |
| **SIL** (sistema) | Secundario | Publica la orden y registra el acuse o el rechazo | Resultado siempre, con el mismo identificador de transacción |
| **Propietario del producto** | Decisor | Resuelve lo abierto (§12) y aprueba el alcance | Decisiones pendientes a la vista |

El planificador no interactúa con XMS: su único canal es SIL. XMS no crea tareas ni bandejas para el Coordinador ([D-019](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales), RN-XMS-15).

## 3. Precondiciones

1. SIL publicó en el bus la orden de la solicitud con su **versión**, el **N.° de solicitud** (clave de la orden, `erpCodigo`) y el **identificador de transacción** (SP-XMS-01, propuesta de SIL).
2. El tipo de operación es `EXPO` con contenedor completo; la orden no lleva N.° de contenedor (D-045).
3. Existen las **equivalencias** de ubicaciones, tipo de servicio, tipo y categoría de carga, unidad y centro de costo; quién las mantiene está **decidido** (D-011): las equivalencias son de XMS y los datos de lugar, de MDM, que XMS proyecta; esto no cambia lo que hace el adaptador.
4. El cliente existe en LOGAWARE (se verifica en el paso 4, no antes).
5. El adaptador dispone de las credenciales de LOGAWARE; no aparecen en registros ni avisos (RNF-XMS-07, propuesta).

## 4. Flujo principal

**Camino feliz: alta de una orden `EXPO`.** Cada paso indica el requisito del PRD que lo respalda.

| Paso | Quién | Qué ocurre | Requisito |
| :--- | :--- | :--- | :--- |
| 1 | Planificador de SIL | Confirma la solicitud; SIL publica la orden en el bus con su versión, su clave y su identificador de transacción | RN-XMS-01 |
| 2 | XMS | Toma el mensaje del bus con su propio grupo de lectura; SIL no llama a LOGAWARE | RF-XMS-001 |
| 3 | XMS | Comprueba que la versión no sea menor que la ya procesada de esa orden; si es menor, la descarta (§5.7); si el mensaje ya se procesó, no vuelve a llamar (§5.6) | RF-XMS-002, RF-XMS-008 |
| 4 | XMS | **Valida:** datos obligatorios, fechas coherentes, peso y volumen mayores que cero, RUC con dígito verificador válido y existente en LOGAWARE | RF-XMS-003 |
| 5 | XMS | **Homologa:** cada ubicación, tipo de servicio, unidad y centro de costo recibe su equivalencia (tipo y categoría de carga: excepción de RN-XMS-07); la ubicación viaja siempre con el mismo nombre y dirección | RF-XMS-004 |
| 6 | XMS | **Traduce** la orden al formato de ORT-06 con el N.° de solicitud como clave y sin N.° de contenedor | RF-XMS-005 |
| 7 | XMS | Si no hay sesión vigente con LOGAWARE, **se autentica** (un solo inicio de sesión a la vez, propuesta) | RF-XMS-007 |
| 8 | XMS | **Llama a ORT-06**; la clave de la orden evita que un reintento cree otra | RF-XMS-008 |
| 9 | LOGAWARE | Registra la orden y responde en el acto: acuse con el **número de ORT** | RF-XMS-009 |
| 10 | XMS | Guarda la correspondencia identificador de transacción ↔ clave de la orden ↔ número de ORT, con fecha y hora | RF-XMS-014 |
| 11 | XMS | **Publica el acuse hacia SIL** por el bus, con el número de ORT, la clave y el mismo identificador de transacción | RF-XMS-009, RF-XMS-015 |
| 12 | SIL | Registra el acuse; el planificador ve la solicitud con su número de ORT | PRD-SIL-002 (por validar) |

**Resultado:** una sola orden en LOGAWARE, SIL con acuse, y el rastro completo de la orden disponible para soporte (RF-XMS-015).

**Cambio y anulación.** Un cambio corregido en SIL sigue el mismo flujo: el adaptador reenvía la orden **completa** con la misma clave y LOGAWARE la actualiza (CA-XMS-009). Una anulación sigue los pasos 2 a 3 y 7 a 12 con una traducción de anulación de la misma orden (§5.8, CA-XMS-010).

## 5. Flujos alternativos y de excepción

Cada flujo termina en uno de tres resultados: acuse, rechazo o cola de errores. Ninguno termina en silencio (RNF-XMS-02).

### 5.1 Validación fallida (rechazo previo)

- **Cuándo:** falta un dato obligatorio, las fechas son incoherentes, el peso o el volumen no es mayor que cero, o el RUC no es válido o no existe en LOGAWARE (paso 4).
- **Qué hace XMS:** no llama a LOGAWARE y publica a SIL un **rechazo con el dato que falta o es inválido**. No consume la API (RNF-XMS-06).
- **Qué ve el usuario:** en SIL, aviso u observación de la solicitud con el motivo; el planificador corrige y confirma de nuevo.
- **Criterios:** CA-XMS-004, CA-XMS-005. **Reglas:** RN-XMS-06, RN-XMS-08.

### 5.2 Homologación fallida (rechazo previo)

- **Cuándo:** una ubicación, tipo de servicio, unidad o centro de costo no tiene equivalencia (paso 5; tipo y categoría de carga: excepción de RN-XMS-07).
- **Qué hace XMS:** no envía; nunca viaja un nombre sin homologar, porque LOGAWARE crearía un maestro duplicado (B-17). Publica un rechazo que **dice cuál equivalencia falta**.
- **Qué ve el usuario:** aviso en SIL con el nombre del dato sin equivalencia; el arreglo es de quien mantiene las equivalencias (§12), no del planificador.
- **Criterios:** CA-XMS-006, CA-XMS-007. **Reglas:** RN-XMS-07.

### 5.3 Rechazo de negocio de LOGAWARE

- **Cuándo:** LOGAWARE responde con un motivo de regla (dato faltante, orden ya planificada) en el paso 9.
- **Qué hace XMS:** publica el rechazo a SIL con los errores y **no reintenta**: repetir no lo arregla (RN-XMS-10). Distinguirlo de una falla técnica depende del catálogo de errores de LogAware (B-08, por validar).
- **Qué ve el usuario:** la solicitud queda en «Rechazada por TMS» (_propuesta_, depende de PRD-SIL-002) con el motivo.
- **Criterio:** CA-XMS-017 (depende de LogAware). **Reglas:** RN-XMS-10, RN-XMS-15.

### 5.4 Sesión vencida

- **Cuándo:** la sesión con LOGAWARE venció o está por vencer al llegar la orden, o LOGAWARE responde con error de autenticación al llamar.
- **Qué hace XMS:** se autentica de nuevo y envía la orden con la misma clave. Si el error de autenticación sigue, lo trata como falla técnica (§5.5). _Propuesta, por validar con LogAware:_ renovar antes del vencimiento y repetir **una sola vez**.
- **Qué ve el usuario:** **nada**: ni SIL ni el planificador notan el corte.
- **Criterios:** CA-XMS-011, CA-XMS-012, CA-XMS-013 (dependen de las cuatro preguntas del token). **Reglas:** RN-XMS-09.

### 5.5 Falla técnica de LOGAWARE

- **Cuándo:** LOGAWARE no responde, responde con un corte o agota el tiempo (paso 8 o 9).
- **Qué hace XMS:** (1) reintenta con **espera creciente**; si LOGAWARE responde, el flujo sigue normal (§4 desde el paso 9). (2) Si la falla se sostiene, **pausa las llamadas** (corte automático): los mensajes esperan sin perderse y se retoman cuando LOGAWARE responde; no afecta a otros adaptadores. (3) Agotados los reintentos, deja el mensaje en la **cola de errores** con su identificador y avisa a soporte.
- **Qué ve el usuario:** el planificador **no recibe resultado todavía**; la orden no figura como rechazada. Soporte recibe una alerta y atiende la cola. **Es operación técnica, no una tarea de negocio** (D-019, RN-XMS-15). El reproceso lo hace operación de TI con la herramienta `scripts/ops/reprocesar-dlq.sh` ([D-032](../../DECISIONS.md#decisiones-locales)); la guardia y el umbral de alerta siguen **por decidir** (RR-XMS-07).
- **Criterios:** CA-XMS-018, CA-XMS-019, CA-XMS-020 (los umbrales son propuesta de Fase 2). **Reglas:** RN-XMS-11.

### 5.6 Mensaje repetido

- **Cuándo:** el bus entrega al menos una vez, así que el mismo mensaje puede llegar dos veces, o un reintento repite la llamada.
- **Qué hace XMS:** lo procesa una sola vez; la clave de la orden (`erpCodigo`) evita una segunda orden en LOGAWARE.
- **Qué ve el usuario:** nada; hay una sola orden y un solo acuse.
- **Criterios:** CA-XMS-002, CA-XMS-014, CA-XMS-025. **Reglas:** RN-XMS-03, RN-XMS-04.

### 5.7 Mensaje obsoleto

- **Cuándo:** llega un mensaje de versión menor a la ya procesada de la misma orden (paso 3).
- **Qué hace XMS:** lo **descarta con registro** y no llama a LOGAWARE; la orden conserva los datos de la versión mayor.
- **Qué ve el usuario:** nada; el dato vigente sigue siendo el más reciente.
- **Criterio:** CA-XMS-003. **Reglas:** RN-XMS-05.

### 5.8 Cambio o anulación con la orden ya planificada

- **Cuándo:** el planificador corrige o anula en SIL una orden que LOGAWARE ya planificó. SIL no lo sabe de antemano: la condición es del TMS y llega como rechazo (contraste de arquitectura, C4).
- **Qué hace XMS:** envía el cambio o la anulación; LOGAWARE lo rechaza y el adaptador publica el **rechazo a SIL sin reintentar** (§5.3). _Supuesto:_ planificar es el límite de cambios, lo dice LogAware y **no está respaldado por el Swagger** (SP-XMS-04).
- **Qué ve el usuario:** aviso en SIL de que el cambio o la anulación no fue aceptado por el TMS; no se crea una tarea (D-019).
- **Criterios:** CA-XMS-017 (depende de LogAware). **Reglas:** RN-XMS-10.

### 5.9 Anulación

- **Qué hace XMS:** la anulación de la solicitud en SIL llega a LOGAWARE como anulación de **la misma orden**; el motivo se envía donde LogAware lo confirme (B-12, por validar). El resultado vuelve a SIL como acuse o rechazo.
- **Qué ve el usuario:** la solicitud anulada con su resultado.
- **Criterio:** CA-XMS-010 (el motivo depende de LogAware). **Reglas:** RN-XMS-03.

### 5.10 Aceptación sin número de ORT

- **Cuándo:** LOGAWARE acepta pero la respuesta no trae el número (B-15).
- **Qué hace XMS:** lo registra y **alerta a soporte**; no inventa el número.
- **Criterio:** CA-XMS-016 (depende de LogAware). **Reglas:** RN-XMS-12.

## 6. Reglas de negocio aplicables

| Regla | Qué impone | Pasos y flujos |
| :--- | :--- | :--- |
| RN-XMS-01 | XMS es la única vía hacia LOGAWARE; SIL nunca llama directo | 1, 2 |
| RN-XMS-02 | Solo LOGAWARE por ORT-06, solo la ida, solo `EXPO` con contenedor completo | Alcance |
| RN-XMS-03 | La clave de la orden es estable y no es el identificador de transacción; reenviar actualiza, clave nueva crea | 6, 8; §5.6, §5.9 |
| RN-XMS-04 | Idempotencia: procesar dos veces equivale a procesar una | 3, 8; §5.6 |
| RN-XMS-05 | Un mensaje de versión menor se descarta | 3; §5.7 |
| RN-XMS-06 | La validación previa bloquea el envío y no consume la API | 4; §5.1 |
| RN-XMS-07 | Homologación estricta; ubicación siempre con el mismo nombre y dirección | 5; §5.2 |
| RN-XMS-08 | Cliente válido y existente en LOGAWARE; el alta del cliente está fuera de alcance | 4; §5.1 |
| RN-XMS-09 | La sesión se renueva volviendo a autenticarse (política _propuesta_) | 7; §5.4 |
| RN-XMS-10 | El rechazo de negocio no se reintenta; solo la falla técnica | 9; §5.3, §5.8 |
| RN-XMS-11 | Falla técnica: espera creciente, corte automático, cola de errores con alerta | §5.5 |
| RN-XMS-12 | El acuse se publica siempre; sin número, se alerta | 11; §5.10 |
| RN-XMS-13 | Cada orden se correlaciona (identificador ↔ clave ↔ número de ORT) | 10 |
| RN-XMS-14 | Toda operación se sigue de extremo a extremo; el identificador se adopta, nunca se regenera | 1, 11 |
| RN-XMS-15 | Sin tareas de negocio; la cola de errores es operación técnica | §5.3, §5.5, §5.8 |
| RN-XMS-16 | XMS traduce y no inventa datos de negocio | 6 |

## 7. Estados de la orden

**Desde la mirada de XMS.** Son estados del adaptador, no del negocio; el diagrama está en [§10.2](#102-estados-de-la-orden-en-xms).

| Estado en XMS | Significado | Sale a |
| :--- | :--- | :--- |
| Recibida | XMS tomó el mensaje del bus | Descartada, Rechazada previamente o Lista para enviar |
| Descartada | Versión menor a la ya procesada, o mensaje ya procesado | Final (con registro) |
| Rechazada previamente | No pasó la validación o la homologación; no se llamó a LOGAWARE | Final (rechazo publicado a SIL) |
| Lista para enviar | Validada, homologada y traducida | En envío |
| En envío | Llamada a LOGAWARE en curso, con reintentos si hay falla técnica | Aceptada, Rechazada por LOGAWARE o En cola de errores |
| Aceptada | LOGAWARE respondió con acuse y número de ORT | Final (acuse publicado a SIL); puede recibir un cambio o una anulación |
| Rechazada por LOGAWARE | Rechazo de negocio, no se reintenta | Final (rechazo publicado a SIL) |
| En cola de errores | Reintentos agotados; con alerta a soporte | En envío (reproceso, por decidir) |
| Anulada | LOGAWARE aceptó la anulación | Final |

**Correspondencia con los estados de SIL (_propuesta_, por validar con PRD-SIL-002).** El modelo de dominio de SIL deriva el estado de la orden de transporte como «Sin orden», «Pendiente», «Emitida», «Entrega fallida» y «Retirada»; falta «Rechazada por TMS» (contraste de arquitectura, C2).

| Estado en XMS | Estado visible en SIL (propuesta) |
| :--- | :--- |
| Aceptada | «Emitida» (con el número de ORT) |
| Rechazada previamente, Rechazada por LOGAWARE | «Rechazada por TMS» (nuevo, con el motivo) |
| En cola de errores, En envío | Sigue «Pendiente»; sin resultado aún, SIL no muestra rechazo |
| Anulada | «Retirada» |
| Descartada | Sin cambio |

## 8. Datos de negocio que intervienen

Nivel de negocio; los campos de ORT-06 y su traducción están en el [blueprint](./blueprint-xms-001.es.md). El contenido y los valores por defecto de la orden los define PRD-SIL-002 (TN-XMS-05).

| Dato | Para qué sirve en este flujo |
| :--- | :--- |
| N.° de solicitud (clave de la orden) | Une la orden en SIL, en XMS y en LOGAWARE; no cambia entre reenvíos |
| Versión de la orden | Decide si un mensaje es nuevo, repetido u obsoleto |
| Identificador de transacción | Acompaña la acción de punta a punta; **no** lo recibe LOGAWARE |
| Cliente (RUC) | Se verifica en LOGAWARE; sin cliente, rechazo previo |
| Ubicaciones (origen, destino, depósito, terminal) | Se homologan; viajan siempre con el mismo nombre y dirección |
| Tipo de servicio, unidad, centro de costo | Se homologan; sin equivalencia, rechazo previo |
| Tipo y categoría de carga | Viajan con el código y el nombre de SIL; su equivalencia es opcional (excepción de RN-XMS-07, [D-073](../../DECISIONS.md#decisiones-locales)) |
| Booking, cantidad y tipo de carga, peso y volumen | Contenido mínimo de la orden; peso y volumen mayores que cero |
| Fechas de retiro, llenado, ingreso a puerto y cut-off | Deben ser coherentes (retiro < llenado < ingreso a puerto ≤ cut-off) |
| Motivo de anulación | Viaja con la anulación donde LogAware lo confirme (B-12) |
| Número de ORT | Lo devuelve LOGAWARE; vuelve a SIL con la clave y el identificador |
| Correspondencia y rastro | Permiten reconstruir la vida de la orden y conciliar con LOGAWARE |

## 9. Escenarios de aceptación

Trazados a los CA-XMS del PRD, sin criterios nuevos. **[LA]** marca los que dependen de LogAware (Swagger, catálogo de errores, número de ORT, las cuatro preguntas del token) y no pueden darse por definitivos hasta tenerlos.

| Escenario | Dado | Cuando | Entonces | CA |
| :--- | :--- | :--- | :--- | :--- |
| E-01 Lectura por el bus | un evento de orden publicado por SIL | XMS lo procesa | lo lee del bus y no hay llamada directa de SIL a LOGAWARE | CA-XMS-001 |
| E-02 Entrega doble | el mismo evento entregado dos veces por el bus | XMS lo procesa | se procesa una vez y hay una sola orden en LOGAWARE | CA-XMS-002 |
| E-03 Mensaje obsoleto | la versión 2 ya procesada y llega después la versión 1 | XMS recibe la 1 | se descarta con registro, no se llama a LOGAWARE y la orden conserva los datos de la 2 | CA-XMS-003 |
| E-04 Datos inválidos | una orden con dato obligatorio vacío, fechas incoherentes o peso o volumen no mayor que cero | XMS la valida | no sale llamada a LOGAWARE y SIL recibe un rechazo con el motivo | CA-XMS-004 |
| E-05 RUC inválido | un RUC con dígito verificador inválido o inexistente en LOGAWARE | XMS la valida | no sale llamada a ORT-06 y SIL recibe un rechazo que lo dice | CA-XMS-005 |
| E-06 Sin equivalencia | una ubicación, tipo de servicio, unidad o centro de costo sin equivalencia | XMS homologa | la orden no se envía y el rechazo dice cuál falta | CA-XMS-006 |
| E-07 Ubicación estable | una ubicación homologada | se envía en cualquier ocasión | su nombre y dirección llegan exactamente iguales | CA-XMS-007 |
| E-08 Alta | una orden válida de alta | XMS la envía | LOGAWARE la recibe con el N.° de solicitud como clave y sin N.° de contenedor | CA-XMS-008 |
| E-09 Cambio | una orden ya enviada y corregida en SIL | XMS la reenvía | va completa con la misma clave y LOGAWARE la actualiza sin crear otra | CA-XMS-009 |
| E-10 Anulación **[LA]** | una solicitud anulada en SIL | XMS la envía | LOGAWARE recibe la anulación de la misma orden y el motivo no se pierde | CA-XMS-010 |
| E-11 Sesión vencida **[LA]** | una sesión vencida o por vencer | llega una orden | XMS se autentica de nuevo, la orden se envía y nadie nota el corte | CA-XMS-011 |
| E-12 Varias órdenes a la vez **[LA]** | varias órdenes simultáneas con la sesión por renovar | XMS las procesa | se hace un solo inicio de sesión (propuesta) | CA-XMS-012 |
| E-13 Error de autenticación **[LA]** | un error de autenticación al llamar | XMS llama | se autentica una sola vez y repite la llamada con la misma clave; si persiste, es falla técnica | CA-XMS-013 |
| E-14 Reintento sin duplicar | un reintento del mismo mensaje | XMS llama | LOGAWARE no tiene una segunda orden con la misma clave | CA-XMS-014 |
| E-15 Acuse **[LA]** | una aceptación de LOGAWARE | XMS responde | SIL recibe el número de ORT, la clave y el identificador de transacción | CA-XMS-015 |
| E-16 Aceptación sin número **[LA]** | una aceptación sin número de ORT | XMS la recibe | se registra y se alerta a soporte | CA-XMS-016 |
| E-17 Rechazo de negocio **[LA]** | un rechazo de LOGAWARE por una regla (dato faltante u orden ya planificada) | XMS lo recibe | SIL recibe el rechazo con los errores y XMS no reintenta | CA-XMS-017 |
| E-18 Falla técnica **[LA]** | un corte o tiempo agotado de LOGAWARE | XMS llama | reintenta con espera creciente y, si responde, el flujo sigue normal | CA-XMS-018 |
| E-19 Falla sostenida | una falla sostenida de LOGAWARE | XMS sigue llamando | pausa las llamadas, los mensajes esperan sin perderse y se retoman al responder LOGAWARE | CA-XMS-019 |
| E-20 Reintentos agotados | un mensaje con los reintentos agotados | termina el último intento | queda en la cola de errores con su identificador y soporte recibe una alerta; no se descarta | CA-XMS-020 |
| E-21 Correspondencia | una orden aceptada | XMS la registra | existe la correspondencia identificador ↔ clave ↔ número de ORT con fecha y hora | CA-XMS-021 |
| E-22 Rastro | un identificador, una clave o un número de ORT | soporte consulta | se reconstruye la vida de la orden en XMS | CA-XMS-022 |
| E-23 Identificador adoptado | un mensaje de SIL con identificador de transacción | XMS lo procesa | lo adopta, no lo regenera y lo devuelve con el acuse o el rechazo | CA-XMS-023 |
| E-24 Línea de error | un fallo en cualquier etapa | ocurre | queda una sola línea de error con la etapa y la causa probable | CA-XMS-024 |
| E-25 Enlace con la orden | una llamada a LOGAWARE | XMS la envía | el enlace con su orden es la clave y el número de ORT, no el identificador de transacción | CA-XMS-025 |

## 10. Diagramas

### 10.1 Flujo principal con sus ramas de excepción

```mermaid
flowchart TD
    A["SIL publica la orden EXPO en el bus"] --> B["XMS lee el mensaje"]
    B --> C{"Mensaje ya procesado o version menor?"}
    C -->|"Si"| D["Se descarta con registro"]
    C -->|"No"| E{"Datos completos, fechas coherentes, RUC valido y existente?"}
    E -->|"No"| R1["Rechazo previo a SIL con el dato que falta"]
    E -->|"Si"| F{"Cada ubicacion y catalogo tiene equivalencia?"}
    F -->|"No"| R1
    F -->|"Si"| G["Traduce la orden al formato de ORT-06"]
    G --> H{"Hay sesion vigente con LOGAWARE?"}
    H -->|"No"| I["Se autentica en LOGAWARE"]
    H -->|"Si"| J["Llama a ORT-06 con la clave de la orden"]
    I --> J
    J --> K{"Respuesta de LOGAWARE"}
    K -->|"Sesion vencida"| L["Se autentica de nuevo, una sola vez"]
    L --> J
    K -->|"Falla tecnica"| M["Reintenta con espera creciente"]
    M --> N{"Se resuelve?"}
    N -->|"Si"| J
    N -->|"No, reintentos agotados"| Q["Cola de errores con alerta a soporte"]
    K -->|"Rechazo de negocio"| R2["Rechazo a SIL, sin reintento"]
    K -->|"Acuse con numero de ORT"| O["Guarda la correspondencia orden y numero de ORT"]
    O --> P["Publica el acuse a SIL con el mismo identificador de transaccion"]
    R1 --> S["SIL muestra aviso o estado en la solicitud"]
    R2 --> S
    P --> S
```

### 10.2 Estados de la orden en XMS

```mermaid
stateDiagram-v2
    state "Recibida" as REC
    state "Descartada" as DES
    state "Rechazada previamente" as RPV
    state "Lista para enviar" as LPE
    state "En envio" as ENV
    state "Aceptada" as ACE
    state "Rechazada por LOGAWARE" as RLG
    state "En cola de errores" as COL
    state "Anulada" as ANU

    [*] --> REC
    REC --> DES : "version menor o mensaje repetido"
    REC --> RPV : "validacion u homologacion fallida"
    REC --> LPE : "validada, homologada y traducida"
    LPE --> ENV : "llamada a LOGAWARE"
    ENV --> ACE : "acuse con numero de ORT"
    ENV --> RLG : "rechazo de negocio"
    ENV --> COL : "reintentos agotados"
    COL --> ENV : "reproceso (por decidir)"
    ACE --> REC : "cambio o anulacion de SIL"
    ACE --> ANU : "anulacion aceptada"
    DES --> [*]
    RPV --> [*]
    RLG --> [*]
    ANU --> [*]
```

### 10.3 Interacción entre los actores

```mermaid
sequenceDiagram
    actor PL as Planificador de SIL
    participant SIL as SIL
    participant BUS as Bus Kafka
    participant XMS as Adaptador XMS LGW-ORT-06
    participant LGW as LOGAWARE ORT-06
    actor SOP as Soporte y TI

    PL->>SIL: Confirma la solicitud
    SIL->>BUS: Publica la orden
    BUS->>XMS: Entrega el mensaje
    XMS->>XMS: Descarta lo obsoleto, valida y homologa
    XMS->>LGW: Se autentica si hace falta
    XMS->>LGW: Envia la orden con su clave
    alt Acuse
        LGW-->>XMS: Aceptada con numero de ORT
        XMS->>BUS: Acuse con el mismo identificador de transaccion
        BUS->>SIL: Registra el acuse
        SIL-->>PL: Muestra el numero de ORT
    else Rechazo de negocio
        LGW-->>XMS: Rechazada con sus motivos
        XMS->>BUS: Rechazo sin reintento
        BUS->>SIL: Registra el rechazo
        SIL-->>PL: Muestra el motivo
    else Falla tecnica sostenida
        XMS->>SOP: Alerta: mensaje en la cola de errores
    end
```

## 11. Trazabilidad

| Requisito | Paso o flujo | Criterios | Historia de usuario |
| :--- | :--- | :--- | :--- |
| RF-XMS-001 | Paso 2 | CA-XMS-001, 002 | [US-XMS-001](../01-concepcion/historia-usuario-xms-001.es.md) |
| RF-XMS-002 | Paso 3; §5.7 | CA-XMS-003 | [US-XMS-002](../01-concepcion/historia-usuario-xms-002.es.md) |
| RF-XMS-003 | Paso 4; §5.1 | CA-XMS-004, 005 | [US-XMS-003](../01-concepcion/historia-usuario-xms-003.es.md) |
| RF-XMS-004 | Paso 5; §5.2 | CA-XMS-006, 007 | [US-XMS-004](../01-concepcion/historia-usuario-xms-004.es.md) |
| RF-XMS-005 | Paso 6; cambio en §4 | CA-XMS-008, 009 | [US-XMS-005](../01-concepcion/historia-usuario-xms-005.es.md) |
| RF-XMS-006 | §5.9 | CA-XMS-010 | [US-XMS-006](../01-concepcion/historia-usuario-xms-006.es.md) |
| RF-XMS-007 | Paso 7; §5.4 | CA-XMS-011, 012, 013 | [US-XMS-007](../01-concepcion/historia-usuario-xms-007.es.md) |
| RF-XMS-008 | Paso 8; §5.6 | CA-XMS-002, 014, 025 | [US-XMS-008](../01-concepcion/historia-usuario-xms-008.es.md) |
| RF-XMS-009 | Pasos 9 y 11; §5.10 | CA-XMS-015, 016 | [US-XMS-009](../01-concepcion/historia-usuario-xms-009.es.md) |
| RF-XMS-010 | §5.1 a §5.3, §5.8 | CA-XMS-017 | [US-XMS-010](../01-concepcion/historia-usuario-xms-010.es.md) |
| RF-XMS-011 | §5.5 | CA-XMS-013, 018 | [US-XMS-011](../01-concepcion/historia-usuario-xms-011.es.md) |
| RF-XMS-012 | §5.5 | CA-XMS-019 | [US-XMS-012](../01-concepcion/historia-usuario-xms-012.es.md) |
| RF-XMS-013 | §5.5 | CA-XMS-020 | [US-XMS-013](../01-concepcion/historia-usuario-xms-013.es.md) |
| RF-XMS-014 | Paso 10 | CA-XMS-021, 022 | [US-XMS-014](../01-concepcion/historia-usuario-xms-014.es.md) |
| RF-XMS-015 | Pasos 1 y 11; todos los flujos | CA-XMS-022, 023, 024, 025 | [US-XMS-015](../01-concepcion/historia-usuario-xms-015.es.md) |

El orden de construcción está en el [backlog ágil](../01-concepcion/backlog-agil-xms-001.es.md); la traducción a diseño técnico, en el [blueprint](./blueprint-xms-001.es.md).

## 12. Supuestos y pendientes

Cada uno es un gap por registrar (SD-07); aquí solo se nombran.

| Pendiente | Qué bloquea | Quién decide o responde |
| :--- | :--- | :--- |
| **B-01** «Datos adicionales» sin etiqueta: si pueden llevar el último identificador de transacción (propuesta) | La correlación con el lado de LOGAWARE | LogAware |
| **B-02** Swagger de ORT-06: valores permitidos, códigos de error y respuesta real | El cierre de todos los criterios marcados **[LA]** | LogAware |
| **B-08** Catálogo de errores: separar rechazo de negocio de falla técnica | §5.3 y §5.5; sin él, se trata como rechazo solo lo que traiga un motivo de regla (por validar) | LogAware |
| **B-15** El número de ORT en cada alta y actualización | Pasos 9 y 11; §5.10 | LogAware |
| **Cuatro preguntas del token:** (1) qué responde LOGAWARE ante un token vencido; (2) dónde expira y si la respuesta trae la hora de vencimiento; (3) si un nuevo inicio de sesión invalida el anterior; (4) límite de llamadas del inicio de sesión | Toda la política de §5.4 (renovar antes de vencer, un solo intento, un solo inicio a la vez) | LogAware |
| **Dueño de las homologaciones** (TN-XMS-01): **resuelto, D-011** (equivalencias de XMS; datos de lugar de MDM) | Quién corrige un rechazo por §5.2: el mantenedor de equivalencias operado por el negocio, por confirmar | Propietario del producto |
| **Estado «Rechazada por TMS»** y registro del acuse en SIL | La correspondencia de §7 | PRD-SIL-002 (SIL) |
| **Dueño y procedimiento de la cola de errores** (RR-XMS-07) | Cierre de §5.5 | Propietario del producto |
| **Umbrales** de reintento, espera y pausa | Sin fuente; son propuesta de Fase 2 | Diseño, blueprint |
| **B-04** Modelo de datos de SIL; **B-09** versionado; **B-12** motivo de anulación; **B-17** creación automática de maestros | Datos de §8 y flujos §5.7, §5.9 | UNILOG y LogAware |

**Supuestos de esta historia:** las personas de uso son inferidas, sin entrevistas (SP-XMS-09); planificar es el límite de cambios y anulaciones (SP-XMS-04); el catálogo de errores permitirá distinguir rechazo de negocio y falla técnica (SP-XMS-12). Solo 9 de 59 elementos de la matriz están confirmados por LogAware (SP-XMS-11).

## 13. Glosario

| Término | Significado |
| :--- | :--- |
| Adaptador | La pieza de XMS que habla con LOGAWARE (`LGW-ORT-06`) |
| Acuse | Respuesta de LOGAWARE que acepta la orden y trae el número de ORT |
| Clave de la orden (`erpCodigo`) | N.° de solicitud; estable entre reenvíos |
| Corte automático | Pausa de las llamadas a LOGAWARE cuando la falla se sostiene |
| Cola de errores | Lugar donde queda lo no entregado, con alerta a soporte |
| Homologar | Traducir un dato de SIL a su equivalencia en LOGAWARE |
| ORT-06 | API de LOGAWARE para crear, cambiar y anular la orden de transporte |
| Número de ORT | Identificador de la orden en LOGAWARE |
| Identificador de transacción | El que acompaña una acción de punta a punta; no es la clave de la orden |

## 14. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Primera redacción de la Historia Funcional de XMS para `LGW-ORT-06` (solo `EXPO`, solo la ida), desde PRD-XMS-001 v0.1.2: flujo principal, diez flujos alternativos y de excepción, estados, escenarios trazados a CA-XMS-001 a 025, diagramas y trazabilidad RF-XMS → paso |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | Dueño de las homologaciones decidido (D-011): se corrige lo que decía «por decidir»; entradas a PRD-XMS-001 v0.1.3 |
| 0.1.2 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | Paso 5, §5.2, datos y E-06: en `LGW-ORT-06`, categoría y tipo de carga viajan con el código y el nombre de SIL y su equivalencia es opcional (D-073) |

---

<p align="center">
  <img src="https://img.shields.io/badge/Licencia-MIT-0f3e67?style=flat-square" alt="Licencia MIT">
  <img src="https://img.shields.io/badge/Mantenedor-Architecture_Board-042139?style=flat-square" alt="Mantenedor">
</p>

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
