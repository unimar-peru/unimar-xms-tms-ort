# PRD-XMS-001 — Adaptador de XMS hacia LOGAWARE TMS por ORT-06

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.5-042139?style=flat-square" alt="Versión">
  <img src="https://img.shields.io/badge/Plantilla-plantilla--prd%200.2.0-003c6b?style=flat-square" alt="Plantilla">
</p>

> **Artefacto:** PRD
> **Identificador:** `PRD-XMS-001`
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-prd` (Hub de Plantillas del estándar, S-01)
> **Generado por el alta:** 2026-11-17 · [ADR-0149](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0149-scaffolding-artefactos-alta-satelite.es.md)
> **Plantilla instanciada:** vista publicada 0.2.0, fuente `plantilla-prd-fuente.es.md`, plugin `unimar-core` 1.116.0
> **PRD hermano (la otra mitad de la misma integración):** [PRD-SIL-002](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/prd-sil-002.es.md), en el repositorio `unimar-scm` (SIL). Vive en la rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse. PRD-SIL-002 define la **ida desde SIL** (qué emite SIL y qué hace con la respuesta); este PRD define **el adaptador de XMS** que está en medio
> **Decisiones que lo fundamentan** (todas de `unimar-scm`, vigentes en `develop`): [D-014](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (SIL comunica la orden al TMS por el ACL de XMS), [D-045](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (una orden por solicitud, sin N° de contenedor), [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (Kafka y ACL en XMS; todo tercero se alcanza solo por ahí) y [D-019](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (sin tareas automáticas). ADR de `unimar_arch` en estado `Aceptado`: [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md) (integración entre sistemas por eventos y XMS), [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) (bus Kafka de la suite), [ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md) (outbox) y [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) (trazabilidad). [ADR-SIL-001](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-001-integracion-sil-tms-logaware.es.md) está en `Borrador` y **no es vinculante**
> **Fuente de los datos de ORT-06:** UNILOG_ORT06_Especificacion_Integracion v0.1, 12-nov-2026 (confidencial, no versionado en ningún repositorio). Citada como «Excel» con hoja y ID: `M-xx` matriz (hoja 5), `R-xx` reglas (hoja 6), `B-xx` brechas (hoja 8), `F-xx` campos de ORT-06 (hoja 4), con la misma numeración de hojas que usa PRD-SIL-002

---

**Ilustración (ejemplo, no un caso real).** Un jueves, SIL publica en el bus la orden de una exportación en contenedores. XMS la lee, comprueba que el cliente exista en LOGAWARE y que cada depósito y terminal tenga su equivalencia, la traduce y la envía a ORT-06. En medio del envío la sesión con LOGAWARE vence: el sistema avisa que ya no hay sesión y, **sin que nadie lo note**, XMS se autentica de nuevo y repite la orden con la misma clave. LOGAWARE contesta «recibida, número de ORT» y XMS se lo devuelve a SIL con el mismo identificador de transacción con que salió. Si en cambio LOGAWARE estuviera caído, la orden esperaría en una cola de errores con una alerta, no se perdería ni se enviaría dos veces. Este PRD dice, en lenguaje de negocio, **qué debe hacer ese adaptador**, qué decisiones faltan y qué espera de LogAware. **No diseña el mensaje ni la mecánica:** contratos, campos, reintentos y umbrales van a `docs/02-diseno`.

## Tabla de Navegación

| Sección | Contenido |
| :--- | :--- |
| [1. Metadatos](#1-metadatos) | Identidad, versión, aprobadores y convenciones |
| [2. Resumen Ejecutivo](#2-resumen-ejecutivo) | Problema, valor, criterio de éxito y vista conceptual |
| [3. Contexto y Problema](#3-contexto-y-problema) | Qué hace hoy XMS y por qué este adaptador necesita decisiones de negocio |
| [4. Objetivos y Métricas de Éxito](#4-objetivos-y-métricas-de-éxito) | Metas verificables, sin fechas |
| [5. Alcance](#5-alcance) | Dentro, fuera, mapa conceptual, requisitos y criterios |
| [6. Actores y Casos de Uso de Alto Nivel](#6-actores-y-casos-de-uso-de-alto-nivel) | Quién interviene y qué cambia para cada uno |
| [7. Reglas de Negocio Explícitas](#7-reglas-de-negocio-explícitas) | Lo que el adaptador impone |
| [8. Restricciones, Supuestos y Dependencias](#8-restricciones-supuestos-y-dependencias) | Límites, supuestos, dependencias y tensiones con lo decidido |
| [9. Riesgos de Negocio](#9-riesgos-de-negocio) | Riesgos y mitigación |
| [10. Criterios de Aceptación del PRD](#10-criterios-de-aceptación-del-prd) | Condiciones de aprobación |
| [11. Trazabilidad](#11-trazabilidad) | Requisito → regla → decisión → historia |
| [12. Glosario](#12-glosario) | Términos |
| [13. Historial de Cambios](#13-historial-de-cambios) | Versiones |

## 1. Metadatos

- **Identificador:** `PRD-XMS-001`
- **Producto:** XMS — Broker e integrador de sistemas de la suite (adaptador de LOGAWARE TMS)
- **Suite:** Suite UNIMAR — XMS es la única vía de la suite hacia sistemas externos (D-087)
- **Sistema:** XMS
- **Código del adaptador:** `LGW-ORT-06` (grupo `LGW-ORT`, sistema `LGW`), según el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md). El código sigue el código de API del proveedor y no lleva dirección ni modo (son atributos del adaptador); `LGW-LO-01` (autenticación) y `LGW-CLI-01` (comprobación del cliente) son llamadas del proveedor que usa el adaptador, no adaptadores aparte. La extensión de esta codificación al vocabulario de [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) es _propuesta_ a `unimar_arch`
- **Versión:** 0.1.5
- **Estado:** Borrador
- **Autor(es):** Producto XMS — aarroyo; redacción con el agente `unimar-pm`
- **Aprobador de Negocio:** por designar — dueño del proceso de transporte de UNILOG (Callao y Piura), el mismo que aprueba PRD-SIL-002
- **Aprobador de Arquitectura:** por designar — Arquitectura de integración, con el Architecture Board
- **Fecha de Aprobación:** — (pendiente de la puerta «Aprobación de Negocio»)
- **Iniciativa en el tablero SDLC:** `PRD-XMS-001`, **por registrar** (el satélite aún no tiene índice de iniciativas, S-25); fechas y avance real viven en el tablero

**Convenciones de este PRD.**

- `RF-XMS-NNN` son requisitos funcionales; `CA-XMS-NNN`, criterios de aceptación de negocio; `RN-XMS-NN`, reglas; `RNF-XMS-NN`, no funcionales; `SP-XMS-NN`, supuestos; `RR-XMS-NN`, riesgos; `TN-XMS-NN`, tensiones con lo ya decidido.
- **Propuesta** o **por validar** marca lo que el Excel declara «Propuesta» o «Por confirmar», o lo que sale de este PRD y ni LogAware ni el propietario han confirmado. No es decisión.
- **El adaptador** es la pieza de XMS (el ACL de LOGAWARE, D-087) que lee los eventos de SIL, valida, homologa, traduce, llama a ORT-06 y devuelve el resultado a SIL.
- **La ida** es todo lo que SIL envía para crear, cambiar o anular la orden más la respuesta síncrona de ORT-06 (acuse con número de ORT o rechazo con errores). PRD-SIL-002 la ve desde SIL; este PRD la ve desde el adaptador.
- Las cifras citan hoja y ID del Excel (SD-05). Lo que el Excel no dice figura «no medido». Los umbrales de reintento, espera y pausa **no tienen fuente** y son _propuesta_ de Fase 2.
- **Identificador de transacción** (`transactionId`): el que acompaña una acción de punta a punta; no es la clave de la orden (RN-XMS-03). Su estándar es [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md), `Aceptado`; lo que solo sale de [ADR-0095](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0095-trazabilidad-transaccional-extremo-a-extremo.es.md), `Borrador`, es _propuesta_.
- Las historias de usuario de XMS que desarrollan estos requisitos son [US-XMS-001](./historia-usuario-xms-001.es.md) a [US-XMS-015](./historia-usuario-xms-015.es.md), una por requisito (ver §11).

## 2. Resumen Ejecutivo

SIL deja la orden de transporte de una exportación en el bus Kafka de la suite y no llama nunca a LOGAWARE: el único camino es el adaptador de XMS (D-014, D-087). Ese adaptador es hoy una pieza **sin definir**, y el Excel de integración del 12-nov-2026 muestra que no puede ser un reenvío mudo. LOGAWARE **crea maestros por su cuenta** si un nombre no coincide, **sobrescribe** la orden si se reenvía la misma clave, **rechaza** cambios sobre una orden planificada y **cierra la sesión cada 20 minutos sin renovarla** (hoja 6, R-01, R-07, R-08; hoja 8, B-09, B-17; hoja 4, F-001). Si XMS solo traduce y envía, aparecen duplicados, órdenes pisadas por mensajes viejos y rechazos que nadie ve.

Este PRD fija, solo para **LOGAWARE por ORT-06** (código del adaptador: `LGW-ORT-06`, grupo `LGW-ORT`, sistema `LGW`, según el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md)), y solo para **`EXPO` con contenedor completo**, qué debe hacer el adaptador: leer, descartar lo obsoleto, validar y homologar, traducir, autenticarse y mantener la sesión, llamar sin duplicar, devolver acuse o rechazo a SIL, reintentar solo lo técnico, protegerse con un corte automático, dejar lo no entregado en una cola de errores con alerta, correlacionar cada orden y dejar rastro de extremo a extremo.

Criterio de éxito: toda orden `EXPO` válida que SIL publica llega a LOGAWARE una sola vez, SIL recibe siempre acuse o rechazo, y ninguna falla se pierde ni queda sin alerta. SAP, SUNAT, VUCE/SENASA, GPS y navieras, y el retorno desde LOGAWARE, son **PRD posteriores**.

**Vista conceptual.**

![Recorrido de la orden de exportación: SIL la crea y la publica en Kafka, el adaptador de XMS la lee, la valida, la traduce y la envía a la API ORT-06 de LOGAWARE, y el acuse o el rechazo vuelve a SIL; un mismo identificador de transacción acompaña todo el trayecto hasta LOGAWARE, que se enlaza por el código de la orden](./anexos/integracion-sil-logaware-ort06.svg)

El diagrama es el mismo de PRD-SIL-002; aquí interesa la columna del centro:

- **Kafka entrega la orden** y no pierde mensajes; XMS la lee con su propio grupo de consumo y puede recibirla más de una vez (ADR-0249; guía de mensajería de la suite).
- **El adaptador la lee y la valida:** descarta lo que ya quedó viejo, comprueba datos obligatorios, cliente y equivalencias, y no llama a LOGAWARE si algo falla.
- **El adaptador la traduce y se identifica:** convierte la orden al formato de LOGAWARE y, antes, se autentica; la sesión dura 20 minutos y para seguir XMS vuelve a autenticarse (F-001).
- **LOGAWARE la registra** y contesta en el acto: acuse con número de ORT o rechazo con sus motivos.
- **El adaptador devuelve el resultado a SIL** por el bus, con el mismo identificador de transacción, y guarda la correspondencia entre ese identificador, el código de la orden y el número de ORT.
- **Si LOGAWARE falla**, el adaptador reintenta con espera creciente, pausa las llamadas si la falla se sostiene y, agotado el intento, deja la orden en la cola de errores con una alerta.

> **Sin compromisos de calendario (S-24).** Este PRD declara el **qué** y el **por qué**. El calendario, los hitos y el avance los posee el **tablero SDLC**.

## 3. Contexto y Problema

- **Situación actual.**
  - D-087 y ADR-0097 fijan que todo tercero se alcanza **solo** por un ACL alojado en XMS, de entrada o de salida; D-014 fija que SIL comunica la orden de transporte al TMS por ese ACL. Hoy **no existe** especificación de lo que el adaptador debe hacer: el repositorio de XMS acaba de crearse (D-001 de este satélite).
  - D-045 fija la forma de la orden: una por solicitud, con el booking como referencia, tipo y cantidad de carga y sin N° de contenedor.
  - El Excel ORT-06 v0.1 (12-nov-2026) llama «Broker» a XMS y le asigna las reglas de homologación, validación previa, correlación y autenticación (hoja 6, R-07, R-08, R-09, R-14, R-15; hoja 4, F-001). Es **borrador**: de 59 elementos de negocio de la matriz, 9 están «Confirmado (LogAware)», 21 «Por confirmar (SIL)», 4 «Por confirmar (LogAware)», 23 «Por confirmar (ambos)» y 2 «Sin correspondencia» (hoja 2, sección 2, según PRD-SIL-002 §3). No se dispone del Swagger de ORT-06 (B-02).
- **Problema.**
  1. **LOGAWARE crea maestros solos.** Un nombre mal escrito de ubicación, tipo de servicio, categoría, tipo de carga o unidad genera duplicados sin control; la validación del adaptador es la **única defensa** (R-07, R-08, B-17).
  2. **Reenviar sobrescribe.** Un reenvío tardío o desordenado revierte datos nuevos (B-09), y el bus entrega **al menos una vez**: el mismo mensaje puede llegar dos veces.
  3. **La sesión vence cada 20 minutos y no se renueva sola.** LOGAWARE no soporta refresh token, «cada 20 minutos estaremos desconectados» (F-001). Sin una política, una orden se pierde o se rechaza por una causa que no es del negocio.
  4. **Las fallas del TMS y los rechazos de negocio se parecen** y no se tratan igual: reintentar un rechazo de negocio no lo arregla y no reintentar una caída pierde la orden. El Excel no trae catálogo de códigos de error (B-08).
  5. **Sin correlación, nada se concilia.** El número de ORT debe guardarse junto a la clave de la orden (R-15), y la respuesta no lo documenta de forma consistente (B-15).
  6. **Decisiones sin dueño:** cómo se comporta la sesión ante cuatro preguntas abiertas a LogAware (§8.2).
  - **Métrica base:** **no medida.** No hay órdenes enviadas ni tasas de rechazo o de falla que contar; todo está en desarrollo.
- **Oportunidad.** Fijar estas reglas antes de construir evita descubrir cada una como una orden duplicada, un maestro repetido en LOGAWARE o una caída silenciosa en operación, y deja el patrón listo para los demás adaptadores de terceros (SAP, SUNAT, VUCE/SENASA, GPS, navieras), cada uno con su PRD.
- **Audiencia afectada.** El planificador de SIL, que depende de recibir acuse o rechazo; soporte y operaciones de TI, que atienden las fallas; el equipo de XMS, dueño del adaptador; LogAware, como proveedor; y el propietario del producto, que decide lo abierto. Qué cambia para cada uno está en §6.

## 4. Objetivos y Métricas de Éxito

Cada métrica se comprueba con una consulta sobre la tabla de correlación (RF-XMS-014), la cola de errores (RF-XMS-013) y el rastro de operación (RF-XMS-015). La ventana es relativa a la puesta en marcha del adaptador, nunca una fecha. **Ninguna meta numérica tiene línea base medida:** la fuente no trae volúmenes, tiempos ni tasas de falla, así que toda meta distinta de «0» es _por validar_ con el propietario. Los objetivos O1 a O7 se sustentan en reglas de la fuente (R-01, R-07, R-08, R-14, B-09, B-17, F-001); O8 y O9 salen del estándar de trazabilidad (ADR-0096, `Aceptado`).

| Objetivo | Métrica | Valor Inicial | Meta | Ventana de medición |
| --- | --- | --- | --- | --- |
| O1. Una orden por solicitud, sin duplicados | Solicitudes con más de una orden viva en LOGAWARE por reenvío o reentrega del bus | No medido | 0 | Desde la primera orden enviada |
| O2. Todo mensaje válido termina con resultado | Mensajes válidos sin acuse ni rechazo publicado a SIL y sin estar en la cola de errores | No medido | 0 | En todo momento |
| O3. Lo que no cumple no llega a LOGAWARE | Llamadas con maestro sin homologar, cliente inexistente o dato obligatorio vacío (R-08, R-09, R-14) | No medido | 0 | En todo momento |
| O4. Un mensaje viejo no pisa uno nuevo | Órdenes cuyos datos retrocedieron por un mensaje de versión menor (B-09) | No medido | 0 | En todo momento |
| O5. La sesión vencida no se nota | Órdenes rechazadas o perdidas por sesión vencida (F-001) | No medido | 0 (por validar) | En todo momento |
| O6. Toda falla queda visible | Mensajes en la cola de errores sin alerta a soporte | No medido | 0 | En todo momento |
| O7. Una caída de LOGAWARE no se propaga | Pausas del corte automático que afectaron a otros adaptadores de la suite | No medido | 0 (por validar) | En todo momento |
| O8. Toda orden se puede seguir de extremo a extremo | Órdenes de las que no se reconstruye la vida (alta, cambios, anulación, acuse o rechazo) desde su identificador de transacción, `erpCodigo` o número de ORT | No medido | 0 (por validar) | En todo momento |
| O9. Lo propuesto queda decidido | Valores de este PRD marcados «propuesta» o «por validar» al aprobarlo | Todos (ver §8) | 0 | Al aprobar el PRD |

## 5. Alcance

### 5.1 Dentro del Alcance

Decisión del propietario: **solo el adaptador de LOGAWARE por ORT-06**, solo la ida y solo `EXPO` con contenedor completo.

- **Consumir** los eventos de la orden de servicio de SIL desde Kafka (RF-XMS-001) y **descartar** los de versión menor (RF-XMS-002).
- **Validar** (datos obligatorios, fechas, peso y volumen, RUC válido y existente en LOGAWARE por CLI-01) y **homologar** ubicaciones, tipo de servicio, tipo y categoría de carga, unidad y centro de costo (RF-XMS-003, RF-XMS-004; R-07, R-08, R-09, R-14).
- **Traducir** la orden al formato de ORT-06: alta, reenvío completo y anulación «C» (RF-XMS-005, RF-XMS-006; R-02).
- **Autenticarse con LO-01** y mantener una sesión vigente pese a que el token dura 20 minutos y no se renueva solo (RF-XMS-007; F-001).
- **Llamar a ORT-06** de forma idempotente por `erpCodigo` (RF-XMS-008; R-01).
- **Publicar hacia SIL**, por Kafka, el acuse con el número de ORT o el rechazo (RF-XMS-009, RF-XMS-010; R-14, R-15, B-15).
- **Resiliencia:** reintentos con espera creciente, corte automático (circuit breaker) y cola de errores con alerta (RF-XMS-011 a RF-XMS-013).
- **Correlación** transactionId ↔ `erpCodigo` ↔ número de ORT (RF-XMS-014; R-15) y **observabilidad** de extremo a extremo según ADR-0096 (RF-XMS-015).

### 5.2 Fuera del Alcance

- **Los demás sistemas externos:** SAP, SUNAT, VUCE/SENASA, GPS, navieras y cualquier otro. Cada uno tendrá su PRD posterior; este adaptador no los toca.
- **ORT-07 (adjuntos).** Son documentos que se envían **después** del OK de ORT-06 (R-12, M-04, M-39). PRD posterior.
- **ORT-03 (consulta de la orden y sus contenedores)** y la conciliación periódica que R-15 apoya en ella. PRD posterior de retorno.
- **Los eventos de viaje** EV-07, EV-08, EV-10 y EV-17 y todo lo que vuelva de LOGAWARE a SIL fuera del acuse o rechazo síncrono.
- **Los webhooks de entrada** y la entrada de terceros del borde de red (D-087).
- **Otros tipos de operación:** `IMPO`, `BL-DIRECTO`, `TRANSPORTE` y `DISTRIBUCION`; y, dentro de `EXPO`, la carga suelta y rodante: las plantillas del Excel cubren **solo contenedores FCL** (R-03, R-04; ver SP-XMS-08).
- **Alta de clientes en LOGAWARE** (CLI-02) y de maestros: el adaptador solo verifica y rechaza (RN-XMS-08).
- **El contenido de la orden:** qué datos exige el negocio y cómo se completan los que faltan (peso estimado, valores por defecto) lo define PRD-SIL-002 (RF-ORT-011, RF-ORT-012); ver TN-XMS-05.
- **Mecánica de diseño:** contratos de los mensajes, campos de ORT-06, tablas de equivalencias, política de versionado, umbrales de reintento y pausa, formato de fechas, catálogo de errores y el mecanismo técnico de trazabilidad. Van a `docs/02-diseno` (ver §8.2).

### 5.3 Mapa Conceptual

```mermaid
graph LR
    subgraph Personas[Quién interviene]
        P(("Planificador de SIL"))
        T(("Soporte y TI"))
    end
    subgraph SIL[SIL]
        S[Orden de la solicitud EXPO]
        E[Estado de la solicitud: acuse o rechazo]
    end
    subgraph XMS[XMS: adaptador de LOGAWARE]
        K[Bus Kafka]
        V[Descartar lo viejo, validar y homologar]
        A[Traducir, autenticarse y llamar]
        R[Reintentar, pausar y cola de errores]
        C[Correlación y rastro]
    end
    subgraph TMS[LOGAWARE TMS]
        O[ORT-06: alta, cambio, anulación]
    end

    S -->|publica| K
    K --> V
    V -->|válida| A
    V -->|no válida: rechazo con motivo| K
    A -->|llamada| O
    O -->|acuse con número o rechazo| A
    A -->|falla técnica| R
    A --> C
    A -->|resultado| K
    K --> E
    P -->|confirma y corrige| S
    C -->|rastro por identificador| T
    R -->|alerta| T
```

### 5.4 Requisitos funcionales

Prioridad: **Must** para lo que el adaptador necesita para existir; **Should** para lo que depende de una decisión abierta o de un umbral por validar. Las historias que los desarrollan son US-XMS-001 a US-XMS-015, una por requisito (§11). Ningún requisito fija campos ni mecánica técnica.

| ID | Requisito | Criterio de aceptación de negocio (resumen verificable) | Reglas | Prioridad |
| :--- | :--- | :--- | :--- | :--- |
| RF-XMS-001 | Consumir los eventos de la orden de servicio de SIL desde Kafka | XMS toma cada evento del bus con su propio grupo de consumo; SIL nunca llama directo; un evento recibido dos veces produce una sola orden | RN-XMS-01, RN-XMS-04 | Must |
| RF-XMS-002 | Descartar mensajes de versión menor | Un mensaje con versión menor a la ya procesada de la misma orden se descarta con registro y no llega a LOGAWARE | RN-XMS-05 | Must |
| RF-XMS-003 | Validar antes de llamar | El adaptador no llama a LOGAWARE si falta un dato obligatorio, las fechas son incoherentes, el peso o volumen no es mayor que cero, o el RUC no es válido o no existe en LOGAWARE (CLI-01); el motivo vuelve a SIL como rechazo | RN-XMS-06, RN-XMS-08 | Must |
| RF-XMS-004 | Homologar ubicaciones y catálogos | Cada ubicación, tipo de servicio, unidad y centro de costo se traduce con su equivalencia; sin equivalencia no se envía y el rechazo dice cuál falta (tipo y categoría de carga: excepción de RN-XMS-07) | RN-XMS-07 | Must |
| RF-XMS-005 | Traducir el alta y el reenvío completo a ORT-06 | Una orden válida se convierte al formato de ORT-06 con el `erpCodigo` de la solicitud; un cambio viaja completo con la misma clave y actualiza, no crea otra | RN-XMS-03, RN-XMS-16 | Must |
| RF-XMS-006 | Traducir la anulación | La anulación de la solicitud llega a LOGAWARE como anulación «C» de la misma orden, con su motivo donde LogAware lo confirme | RN-XMS-03, RN-XMS-10 | Must |
| RF-XMS-007 | Autenticarse con LO-01 y mantener la sesión vigente | La sesión con LOGAWARE nunca vence a mitad de una orden sin recuperarse: XMS vuelve a autenticarse sin intervención de nadie; con un solo inicio de sesión a la vez (propuesta) | RN-XMS-09 | Must |
| RF-XMS-008 | Llamar a ORT-06 sin duplicar | Un mismo mensaje procesado más de una vez, o repetido por un reintento, no crea una segunda orden en LOGAWARE | RN-XMS-03, RN-XMS-04 | Must |
| RF-XMS-009 | Publicar el acuse hacia SIL | Si LOGAWARE acepta, SIL recibe por Kafka el número de ORT con el `erpCodigo` y el identificador de transacción; si la respuesta no trae número, se alerta (B-15, por validar) | RN-XMS-12, RN-XMS-14 | Must |
| RF-XMS-010 | Publicar el rechazo hacia SIL | Si LOGAWARE rechaza, o XMS rechazó antes de llamar, SIL recibe el rechazo con los errores; el rechazo de negocio no se reintenta | RN-XMS-10, RN-XMS-15 | Must |
| RF-XMS-011 | Reintentar las fallas técnicas con espera creciente | Un corte o una demora de LOGAWARE se reintenta con espera creciente y, si se resuelve, el flujo sigue normal; los umbrales son propuesta | RN-XMS-11 | Must |
| RF-XMS-012 | Pausar las llamadas con un corte automático (circuit breaker) | Si LOGAWARE falla de forma sostenida, XMS pausa las llamadas sin perder mensajes y las retoma cuando responde; no afecta a otros adaptadores | RN-XMS-11 | Should |
| RF-XMS-013 | Dejar lo no entregado en una cola de errores con alerta | Agotados los reintentos, el mensaje queda en la cola de errores, conserva su identificador y avisa a soporte; no se descarta | RN-XMS-11, RN-XMS-15 | Must |
| RF-XMS-014 | Correlacionar cada orden | Cada orden aceptada deja una correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora | RN-XMS-13 | Must |
| RF-XMS-015 | Seguir cada operación de extremo a extremo | El identificador de transacción se adopta, nunca se regenera y acompaña la orden desde SIL hasta el acuse o rechazo publicado; con él, el `erpCodigo` o el número de ORT se reconstruye la vida de la orden; un fallo deja una línea de error con etapa y causa probable | RN-XMS-14 | Must |

### 5.5 Criterios de aceptación de negocio

| ID | Criterio | Requisito |
| :--- | :--- | :--- |
| CA-XMS-001 | **Dado** un evento de orden publicado por SIL, **cuando** XMS lo procesa, **entonces** lo lee del bus y no existe llamada directa de SIL a LOGAWARE | RF-XMS-001 |
| CA-XMS-002 | **Dado** el mismo evento entregado dos veces por el bus, **entonces** se procesa una sola vez y existe una sola orden en LOGAWARE | RF-XMS-001, RF-XMS-008 |
| CA-XMS-003 | **Dado** que la versión 2 de una orden ya se procesó y llega después la versión 1, **entonces** la 1 se descarta con registro, no se llama a LOGAWARE y la orden conserva los datos de la 2 | RF-XMS-002 |
| CA-XMS-004 | **Dado** una orden con un dato obligatorio vacío, fechas incoherentes o peso o volumen no mayor que cero, **entonces** no sale ninguna llamada a LOGAWARE y SIL recibe un rechazo con el motivo | RF-XMS-003 |
| CA-XMS-005 | **Dado** un RUC con dígito verificador inválido o que no existe en LOGAWARE, **entonces** no sale ninguna llamada a ORT-06 y SIL recibe un rechazo que lo dice | RF-XMS-003 |
| CA-XMS-006 | **Dado** una ubicación, tipo de servicio, unidad o centro de costo sin equivalencia, **entonces** la orden no se envía y el rechazo dice cuál falta; ninguno de esos datos viaja sin homologar (tipo y categoría de carga: excepción de RN-XMS-07) | RF-XMS-004 |
| CA-XMS-007 | **Dado** una ubicación homologada, **entonces** su nombre y su dirección llegan a LOGAWARE exactamente iguales en cada envío | RF-XMS-004 |
| CA-XMS-008 | **Dado** una orden válida de alta, **entonces** LOGAWARE la recibe con el N.° de solicitud como `erpCodigo` y sin N° de contenedor | RF-XMS-005 |
| CA-XMS-009 | **Dado** una orden ya enviada y corregida en SIL, **entonces** el adaptador la reenvía completa con el mismo `erpCodigo` y LOGAWARE la actualiza sin crear otra | RF-XMS-005 |
| CA-XMS-010 | **Dado** una solicitud anulada en SIL, **entonces** LOGAWARE recibe la anulación «C» de la misma orden y el motivo no se pierde | RF-XMS-006 |
| CA-XMS-011 | **Dado** una sesión vencida o por vencer, **cuando** llega una orden, **entonces** XMS se autentica de nuevo, la orden se envía y ni SIL ni el planificador notan el corte | RF-XMS-007 |
| CA-XMS-012 | **Dado** varias órdenes que llegan a la vez con la sesión por renovar, **entonces** se hace un solo inicio de sesión (propuesta) | RF-XMS-007 |
| CA-XMS-013 | **Dado** un error de autenticación al llamar, **entonces** XMS se autentica de nuevo una sola vez y repite la llamada con el mismo `erpCodigo`; si el error persiste, se trata como falla técnica | RF-XMS-007, RF-XMS-011 |
| CA-XMS-014 | **Dado** un reintento del mismo mensaje, **entonces** LOGAWARE no tiene una segunda orden con el mismo `erpCodigo` | RF-XMS-008 |
| CA-XMS-015 | **Dado** una aceptación de LOGAWARE, **entonces** SIL recibe por Kafka el número de ORT, el `erpCodigo` y el identificador de transacción | RF-XMS-009 |
| CA-XMS-016 | **Dado** una aceptación sin número de ORT, **entonces** se registra y se alerta a soporte | RF-XMS-009 |
| CA-XMS-017 | **Dado** un rechazo de LOGAWARE por una regla (dato faltante u orden ya planificada), **entonces** SIL recibe el rechazo con los errores y XMS no reintenta | RF-XMS-010 |
| CA-XMS-018 | **Dado** una falla técnica de LOGAWARE (corte o tiempo agotado), **entonces** XMS reintenta con espera creciente y, si LOGAWARE responde, el flujo sigue normal | RF-XMS-011 |
| CA-XMS-019 | **Dado** una falla sostenida de LOGAWARE, **entonces** XMS pausa las llamadas, los mensajes esperan sin perderse y las llamadas se retoman cuando LOGAWARE responde | RF-XMS-012 |
| CA-XMS-020 | **Dado** un mensaje cuyos reintentos se agotaron, **entonces** queda en la cola de errores con su identificador y soporte recibe una alerta; no se descarta | RF-XMS-013 |
| CA-XMS-021 | **Dado** una orden aceptada, **entonces** existe una correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora | RF-XMS-014 |
| CA-XMS-022 | **Dado** un identificador de transacción, un `erpCodigo` o un número de ORT, **entonces** se reconstruye la vida de la orden en XMS: lectura, validación, llamada, acuse o rechazo | RF-XMS-014, RF-XMS-015 |
| CA-XMS-023 | **Dado** un mensaje de SIL con identificador de transacción, **entonces** el adaptador lo adopta, no lo regenera y lo devuelve con el acuse o el rechazo | RF-XMS-015 |
| CA-XMS-024 | **Dado** un fallo en cualquier etapa, **entonces** queda una sola línea de error con la etapa y la causa probable | RF-XMS-015 |
| CA-XMS-025 | **Dado** una llamada a LOGAWARE, **entonces** el enlace con su orden es el `erpCodigo` y el número de ORT, no el identificador de transacción | RF-XMS-015, RF-XMS-008 |

### 5.6 Requisitos no funcionales de negocio

| ID | Requisito | Respaldo |
| :--- | :--- | :--- |
| RNF-XMS-01 | **Ruta única.** SIL nunca llama a LOGAWARE directamente: el evento va por el bus a XMS y XMS llama a ORT-06; toda respuesta vuelve por el mismo camino | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales); [ADR-0097](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0097-integracion-entre-sistemas-suite-eventos-xms.es.md); [ADR-0249](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0249-plataforma-de-eventos-kafka-de-la-suite.es.md) |
| RNF-XMS-02 | **Ninguna orden se pierde.** Un mensaje válido termina en acuse, en rechazo o en la cola de errores; nunca desaparece. La entrega es «al menos una vez», por eso el adaptador es idempotente | [ADR-0033](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0033-patron-transactional-outbox.es.md) (outbox); guía de mensajería de la suite, apartado de entrega |
| RNF-XMS-03 | **Resiliencia, en lenguaje de negocio.** (1) Ninguna orden se pierde. (2) La sesión con LOGAWARE dura 20 minutos y no se renueva sola: XMS vuelve a autenticarse, transparente para el usuario. (3) Reenviar no duplica la orden. (4) Un mensaje viejo no pisa uno nuevo. (5) Un rechazo de negocio no se reintenta y se muestra en SIL. (6) Una falla técnica se reintenta con espera creciente, el corte automático protege a LOGAWARE y al adaptador, y lo que no se entrega queda en una cola de errores con alerta. Los umbrales (intentos, esperas, pausa) son _propuesta_ de Fase 2 | Excel F-001, R-01, B-09; [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) §2.8 (lo opcional es el mecanismo, no la garantía) |
| RNF-XMS-04 | **Trazabilidad.** Cada lectura, validación, llamada, acuse, rechazo, reintento y alerta deja constancia de qué orden, qué versión y cuándo, con su identificador de transacción (RF-XMS-015), y se puede conciliar con lo que LOGAWARE tiene | Tabla de correlación del Excel (R-15); ADR-0096 |
| RNF-XMS-05 | **Aislamiento.** Una falla o una pausa del adaptador de LOGAWARE no afecta a los demás adaptadores de XMS ni a SIL | Corte automático por tercero (RF-XMS-012); [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (un ACL por tercero); _por validar_ en Fase 2 |
| RNF-XMS-06 | **Sin llamadas en vano.** Lo que no cumple se rechaza antes de llamar, para no gastar el límite de llamadas por API de LOGAWARE, 60 llamadas por hora (SP-XMS-10, D-078) | Excel R-14 |
| RNF-XMS-07 | **Credenciales a resguardo.** Las credenciales de LO-01 y el token no aparecen en registros, avisos ni mensajes de rechazo | _Propuesta_; por validar con Seguridad en Fase 2 (sin ADR citado) |
| RNF-XMS-08 | **Idioma.** Los avisos, rechazos y la documentación están en español | SD-08 |

## 6. Actores y Casos de Uso de Alto Nivel

Las personas de uso son **SUPUESTO** (SP-XMS-09): se infieren de PRD-SIL-002 y del encargo de XMS en D-087, sin entrevistas.

| Actor | Necesidad | Caso de uso de alto nivel | Qué cambia para este actor | Prioridad |
| --- | --- | --- | --- | --- |
| Planificador de SIL (SUPUESTO) | Saber que su orden llegó a LOGAWARE o por qué no | Confirmar, corregir o anular la solicitud y ver el acuse o el rechazo | Recibe siempre un resultado, con número de ORT o con el motivo del rechazo; ya no depende de un tercer sistema mudo ni de llamar a nadie | Must |
| Soporte y operaciones de TI (SUPUESTO) | Averiguar qué pasó con una orden y atender las fallas | Seguir una orden por su identificador de transacción, `erpCodigo` o número de ORT; atender la cola de errores | Pasa de revisar cada sistema por separado a seguir un solo identificador, y recibe una alerta cuando algo queda sin entregar | Must |
| Equipo de XMS (SUPUESTO) | Operar el adaptador sin perder ni duplicar órdenes | Mantener la traducción, las equivalencias (si se le asignan), la sesión con LOGAWARE y la cola de errores | Es dueño del adaptador completo: traducción, sesión, resiliencia, correlación y rastro | Must |
| LOGAWARE TMS (tercero) | Recibir órdenes válidas, una sola vez | Aceptar o rechazar cada llamada de ORT-06 | Recibe órdenes completas, sin duplicados, con la sesión siempre vigente y sin recibir el identificador de transacción | Must |
| SIL (sistema) | Entregar una orden y saber qué pasó | Publicar la orden y registrar el acuse o el rechazo | Su orden se entrega o se rechaza con motivo; el adaptador absorbe las fallas del TMS | Must |
| Propietario del producto | Decidir lo abierto y aprobar el alcance | Resolver las tensiones de §8.3, el dueño de las homologaciones y los valores «propuesta» | Aprueba un alcance acotado (solo LOGAWARE por ORT-06, solo `EXPO`) con las decisiones pendientes a la vista | Must |

## 7. Reglas de Negocio Explícitas

| ID | Regla | Respaldo |
| :--- | :--- | :--- |
| RN-XMS-01 | **XMS es la única vía hacia LOGAWARE.** El camino es SIL → Kafka (outbox) → adaptador de XMS → ORT-06; SIL nunca llama directo y toda respuesta vuelve por el mismo camino | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales); ADR-0097; ADR-0249 |
| RN-XMS-02 | Este PRD cubre solo el adaptador de LOGAWARE por ORT-06, solo la ida y solo `EXPO` con contenedor completo; SAP, SUNAT, VUCE/SENASA, GPS, navieras, ORT-07, ORT-03, los eventos de viaje y los webhooks son PRD posterior | Decisión del propietario; Excel R-03, R-04 |
| RN-XMS-03 | **El `erpCodigo` es la clave estable de la orden y no es el identificador de transacción.** Es el N.° de solicitud (con o sin prefijo de sociedad, máximo 20 caracteres, propuesta de formato), no se reutiliza y no cambia entre reenvíos: reenviar la misma clave **actualiza**, una clave nueva **crea** otra. El identificador de transacción es **por acción** (alta, modificación y anulación son transacciones distintas): usarlo como clave duplicaría la orden | Excel R-01, M-01; PRD-SIL-002 RN-ORT-04 y RN-ORT-15 |
| RN-XMS-04 | **Idempotencia.** Procesar el mismo mensaje más de una vez produce el mismo resultado que procesarlo una vez; el bus entrega al menos una vez, así que el adaptador lo tolera. Un mensaje de la misma versión ya procesada no vuelve a llamar a LOGAWARE (propuesta) | ADR-0033; guía de mensajería de la suite (entrega al menos una vez, consumidor idempotente); Excel R-01 |
| RN-XMS-05 | **Un mensaje de versión menor se descarta.** Lo más reciente de SIL manda sobre lo ya enviado, aunque llegue antes; el descarte queda registrado. La versión de la orden la entrega SIL (propuesta; la mecánica es de Fase 2) | Excel B-09 (regla de negocio); PRD-SIL-002 RN-ORT-07, RF-ORT-010 |
| RN-XMS-06 | **La validación previa bloquea el envío.** Un dato obligatorio vacío, un maestro sin homologar, fechas incoherentes (retiro < llenado < ingreso a puerto ≤ cut-off), peso o volumen no mayor que cero, o un cliente no válido **no llega a LOGAWARE**; el error vuelve a SIL con el motivo y no consume la API | Excel R-14, R-06, R-05, R-08 |
| RN-XMS-07 | **Homologación estricta.** Ubicaciones, tipo de servicio, unidad y centro de costo se envían solo con su equivalencia; cada ubicación viaja siempre con el mismo nombre y la misma dirección. LOGAWARE crea esos maestros solo si no coinciden, y esta validación es la **única defensa** contra duplicados. **Excepción, solo en `LGW-ORT-06`:** la categoría de carga (tipo de producto) y el tipo de carga (producto) viajan con el código y el nombre de SIL; su equivalencia es opcional y, si está vigente, manda | Excel R-07, R-08, B-17; [D-073](../../DECISIONS.md#decisiones-locales) |
| RN-XMS-08 | **Cliente válido.** El RUC tiene 11 dígitos con dígito verificador válido y existe en LOGAWARE (CLI-01, con caché diaria). Si no existe, la orden se rechaza con ese motivo: el alta del cliente (CLI-02 o en el TMS) está fuera del alcance de este adaptador | Excel R-09, M-05 |
| RN-XMS-09 | **La sesión se renueva volviendo a autenticarse.** El token de LO-01 dura 20 minutos y LOGAWARE no soporta refresh token, así que XMS debe autenticarse de nuevo. _Propuesta, por validar con LogAware:_ hacerlo antes de que venza (alrededor de 15 minutos); ante un error de autenticación, volver a autenticarse **una sola vez** y repetir la llamada con el mismo `erpCodigo`; un solo inicio de sesión a la vez. Las cuatro preguntas abiertas a LogAware están en §8.2 | Excel F-001; SP-XMS-05 |
| RN-XMS-10 | **El rechazo de negocio no se reintenta.** Un dato faltante, una orden ya planificada (LOGAWARE rechaza entonces el cambio y la anulación por API) o un error de homologación vuelven a SIL como rechazo y no se repiten. Solo se reintenta una **falla técnica**. Distinguir una de otra depende del catálogo de errores (B-08, por validar) | Excel R-02, R-14, B-07, B-08; PRD-SIL-002 RN-ORT-05 |
| RN-XMS-11 | **La falla técnica se reintenta con espera creciente, se protege con un corte automático y termina, si no se resuelve, en una cola de errores con alerta.** Ningún mensaje se descarta. Los umbrales (intentos, esperas, pausa del corte automático) son _propuesta_ y se fijan en Fase 2; el adaptador no promete más de lo que LOGAWARE permite | Excel F-001, B-08; ADR-0096 §2.8; [ADR-0036](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0036-estrategia-entrega-bus-mensajes-fifo-dlq.es.md) (estrategia de entrega con reintentos y cola de mensajes fallidos) |
| RN-XMS-12 | **El acuse se publica siempre.** Si LOGAWARE acepta, SIL recibe el número de ORT (10 caracteres según el PDF v3) con el `erpCodigo`; si la respuesta no lo trae, se alerta | Excel R-15, B-15 |
| RN-XMS-13 | **Cada orden se correlaciona.** Se guarda la correspondencia entre identificador de transacción, `erpCodigo` y número de ORT, con fecha y hora, alimentada con la respuesta de ORT-06. La conciliación periódica con ORT-03 es del PRD posterior de retorno | Excel R-15 |
| RN-XMS-14 | **Toda operación se puede seguir de extremo a extremo.** El identificador de transacción se adopta si ya existe y solo se crea si falta; nunca se regenera; acompaña la orden hasta el acuse o rechazo publicado. Con él, el `erpCodigo` o el número de ORT se reconstruye la vida de la orden, y un fallo deja una línea de error con etapa y causa probable. LOGAWARE **no recibe** el identificador. _Propuesta, por confirmar con LogAware (B-01):_ llevar el último identificador en «Datos adicionales». El mecanismo (aspectos, contexto, cabeceras) es de Fase 2: lo obligatorio es la garantía, no la técnica | [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) (`Aceptado`); [ADR-0095](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0095-trazabilidad-transaccional-extremo-a-extremo.es.md) (`Borrador`: lo que solo sale de él es _propuesta_) |
| RN-XMS-15 | **Sin tareas de negocio.** El adaptador informa a SIL el resultado de cada orden (acuse o rechazo) y SIL lo muestra como aviso u observación; XMS no crea tareas ni bandejas para el Coordinador. La cola de errores y su alerta son de **operación técnica** (soporte y TI) y no una tarea de negocio | [D-019](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) (contra Excel R-02, B-07; ver TN-XMS-04) |
| RN-XMS-16 | **XMS traduce y no inventa.** El adaptador no completa datos de negocio por su cuenta; los valores por defecto que ORT-06 exige (R-16) los define PRD-SIL-002 y su lugar de aplicación queda por decidir (TN-XMS-05). La conversión de formato sí es suya: _propuesta_, SIL emite el instante y el adaptador lo pasa a hora local de Lima (B-18, sin confirmar) | Excel R-06, R-16, B-18; PRD-SIL-002 TN-ORT-08 |

## 8. Restricciones, Supuestos y Dependencias

- **Restricciones técnicas:** la ruta es Kafka y el ACL de XMS (RN-XMS-01). LOGAWARE es una caja negra con su propia API y su propia sesión de 20 minutos; XMS no controla sus rechazos, sus maestros ni sus caídas (D-014).
- **Restricciones de gobierno:** ADR-SIL-001 está en `Borrador` y no es vinculante; toda decisión técnica nueva requiere un ADR aceptado en `unimar_arch` (S-06). Lo no decidido se escribe «propuesta». Este PRD cita solo ADR en estado `Aceptado` (ADR-0033, ADR-0036, ADR-0096, ADR-0097, ADR-0249), verificados en el plugin `unimar-core` 1.116.0; ADR-0095 está en `Borrador` y solo funda propuestas.
- **Restricción del alcance:** el propietario fijó solo el adaptador de LOGAWARE por ORT-06.

### 8.1 Supuestos

Todo lo que sigue es **propuesta** o **por validar** en el Excel (hojas 1, 4, 5 y 6; B-xx de la hoja 8) o sale de este PRD. Cada supuesto es un gap por registrar (SD-07).

| ID | Supuesto | Fuente |
| :--- | :--- | :--- |
| SP-XMS-01 | SIL entrega en cada mensaje de la orden una versión comparable, el `erpCodigo` y el identificador de transacción | PRD-SIL-002 RF-ORT-010, RF-ORT-013; ADR-SIL-001 (`Borrador`) |
| SP-XMS-02 | Formato del `erpCodigo`: N.° de solicitud sola o «{Sociedad}-{NroSol}», máximo 20 caracteres | R-01; hoja 1 («Decisión sobre erpCodigo con o sin prefijo») |
| SP-XMS-03 | La respuesta de ORT-06 trae el número de ORT (`numero`) en cada alta y actualización | B-15 |
| SP-XMS-04 | Planificar la orden es el límite de cambios y anulaciones: es lo que dice LogAware (P-38, P-72) y **no está respaldado por el Swagger** | R-02; B-02, B-07 |
| SP-XMS-05 | Las cifras de la política de sesión (renovar a ~15 minutos, un reintento de autenticación, un solo inicio de sesión a la vez) son _propuesta_ y dependen de las cuatro preguntas del token (§8.2) | F-001 |
| SP-XMS-06 | LOGAWARE crea automáticamente categoría, tipo de carga, tipo de servicio, unidad y locales; si puede desactivarse queda por preguntar | B-17 |
| SP-XMS-07 | Zona horaria del TMS America/Lima y formatos de fecha aceptados por campo | R-06; B-18 |
| SP-XMS-08 | Carga suelta y rodante de `EXPO` quedan fuera: las plantillas del Excel son solo de contenedores FCL | R-03, R-04; D-045 |
| SP-XMS-09 | Las personas de uso y su frecuencia | PRD-SIL-002; D-087 |
| SP-XMS-10 | LOGAWARE impone un límite de llamadas por API, **60 llamadas por hora** (área usuaria, 2026-12-28), que XMS cumple con un cupo por hora (D-078). Por confirmar con LogAware: si es por API o en total y qué responde al pasarse | R-14 («consumo del límite por API»); ver pregunta 4 del token |
| SP-XMS-11 | Solo 9 de 59 elementos de la matriz están confirmados por LogAware; «Campo SIL» está «Por identificar» en todos | Hoja 2, sección 2; B-04 |
| SP-XMS-12 | El catálogo de errores de ORT-06 permitirá distinguir un rechazo de negocio de una falla técnica; hoy las respuestas son mensajes de texto | B-08 |

### 8.2 Dependencias

| Dependencia | Qué necesita este PRD | Estado |
| :--- | :--- | :--- |
| **LogAware: Swagger y especificación de ORT-06** (B-02) | Valores permitidos, códigos de error y respuesta real | **Bloqueo externo**; sin esto el PRD no puede darse por definitivo |
| **LogAware: «Datos adicionales»** (B-01) | Confirmar la asignación de posiciones y si puede llevar el último identificador de transacción (propuesta) | **Bloqueo externo** |
| **LogAware: catálogo de errores** (B-08) | Códigos para distinguir rechazo de negocio y falla técnica | Por pedir |
| **LogAware: número de ORT en la respuesta** (B-15) | Confirmar que ORT-06 devuelve `numero` en cada alta y actualización | Por pedir |
| **LogAware: las cuatro preguntas del token** | (1) ¿Qué responde LOGAWARE cuando se llama con un token vencido (código y mensaje)? (2) ¿Dónde expira el token en LO-01: la respuesta trae la hora de vencimiento? (3) ¿Un nuevo inicio de sesión invalida el token anterior? (4) ¿Cuál es el límite de llamadas de LO-01? De ellas dependen la política de renovación y el «un solo inicio de sesión a la vez» | Por preguntar; todo lo de RN-XMS-09 es _propuesta_ hasta tenerlas |
| **UNILOG: modelo de datos de SIL** (B-04) | Entidades y campos físicos de origen de la orden; hoy «Campo SIL» está por identificar en todo el mapeo | Pendiente; lo responde UNILOG |
| **PRD-SIL-002 (SIL)** | El contenido y la versión de la orden, el estado «Rechazada por TMS» (propuesta), los valores por defecto (RF-ORT-011) y el registro del acuse en SIL | Borrador, [rama sin fusionar](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/prd-sil-002.es.md) |
| **Dueño de las homologaciones** | El Excel las deja «en el Broker» (R-08); desde D-087 «Broker» es XMS; **Decidido el 2026-11-17 ([D-011](../../DECISIONS.md#decisiones-locales)):** las equivalencias SIL → LOGAWARE (tipo de servicio, tipo y categoría de carga, unidad, centro de costo) son de XMS; los datos de lugar (UBIGEO, coordenadas, dirección) son de MDM y XMS los proyecta | **Resuelto** (TN-XMS-01) |
| Diseño en Fase 2 (`docs/02-diseno`) | Equivalencias de ubicaciones (B-03), tipos de servicio sin código ERP (B-10), validación contra tablas (B-17), zona horaria y formatos (B-18), mecánica de versionado (B-09), contratos de los mensajes de ida y de acuse o rechazo | Pendiente; solo se **citan**, este PRD no las resuelve |
| Diseño en Fase 2: mecanismo de trazabilidad y resiliencia | Cómo viaja el identificador de transacción (aspectos con Shell.Aop, contexto, cabeceras de mensaje), cómo se renueva la sesión, política de reintentos, umbrales del corte automático, gestión y reproceso de la cola de errores y alertas (RNF-XMS-03, RN-XMS-14). No va en el PRD: ADR-0096 §2.8, lo opcional es el mecanismo, no la garantía | Pendiente; solo se **cita** |
| Retorno (PRD posterior) | ORT-03, eventos EV-07, EV-08, EV-10, EV-17, conciliación y adjuntos ORT-07 | Fuera de alcance |
| Otros adaptadores de XMS (PRD posteriores) | SAP, SUNAT, VUCE/SENASA, GPS y navieras, cada uno con su PRD | Fuera de alcance |
| [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) y ADR-0097 | Topic, outbox y ACL en XMS | Vigente |

### 8.3 Tensiones con lo ya decidido

Este PRD las **declara y no las resuelve**; cada una requiere decisión del propietario y, si es técnica, un ADR aceptado en `unimar_arch`.

| ID | Lo decidido | Lo que dice el Excel o este PRD | Qué queda abierto |
| :--- | :--- | :--- | :--- |
| TN-XMS-01 | **D-087:** XMS aloja el ACL; el Excel las llama «Broker» | R-08 deja las tablas de equivalencias «mantenidas en el Broker»; el contraste de arquitectura de PRD-SIL-002 apunta a que catálogos y lugares viven en MDM (por verificar) | **Resuelta (D-011):** las equivalencias son de XMS y los datos de lugar, de MDM, que XMS proyecta; el adaptador las consume tras un puerto |
| TN-XMS-02 | **D-045:** la clave de correlación es el ID de operación de SIL | La clave de ORT-06 es el N.° de solicitud, máximo 20 caracteres, con posible prefijo de sociedad (R-01, M-01) | Fijar el formato del `erpCodigo` (SP-XMS-02); es la misma tensión que TN-ORT-02 y TN-ORT-03 de PRD-SIL-002 |
| TN-XMS-03 | **ADR-SIL-001 D6** (`Borrador`): el ACL correlaciona ID de operación y contenedor con el viaje | La correlación de este PRD es orden ↔ `erpCodigo` ↔ número de ORT, sin contenedor (D-045, R-15); el contenedor vuelve por conciliación (ORT-03) | La correlación con el contenedor es del PRD de retorno; no se decide aquí |
| TN-XMS-04 | **D-019:** sin tareas automáticas; solo observaciones y avisos | R-02 y B-07 proponen una tarea para el Coordinador y una bandeja de excepciones | El adaptador no crea tareas (RN-XMS-15); la cola de errores es operación técnica. Falta cerrarlo con el Excel y confirmar que la cola de errores y su alerta no contradicen D-019 |
| TN-XMS-05 | **PRD-SIL-002:** SIL define el contenido y los valores por defecto de la orden | R-16 y R-05 asignan al Broker la conversión de lo que ORT-06 exige y SIL no tiene | Decidir si los valores por defecto (modalidad, valor, categoría, prioridad, peso estimado) los pone SIL antes de publicar o los pone el adaptador marcándolos como estimados |
| TN-XMS-06 | **PRD-SIL-001, contratos de API:** SIL emite instantes en UTC | R-06 usa hora local de Lima sin zona (B-18) | _Propuesta:_ SIL emite el instante y el adaptador lo convierte; sin confirmar con LogAware |

## 9. Riesgos de Negocio

| ID | Riesgo | Probabilidad | Impacto | Mitigación |
| --- | --- | --- | --- | --- |
| RR-XMS-01 | LogAware no entrega el Swagger ni confirma «Datos adicionales» ni responde las cuatro preguntas del token, y el PRD no puede cerrarse (B-01, B-02) | Media | Alto | Escalar con el proveedor; mantener todo lo dependiente como «por validar» |
| RR-XMS-02 | La sesión vence a mitad de una orden o varios inicios de sesión simultáneos invalidan el token del otro (pregunta 3 abierta) | Media | Alto | RN-XMS-09 como propuesta; un solo inicio de sesión a la vez; validar con LogAware antes de cerrar el diseño |
| RR-XMS-03 | Un reintento o una reentrega del bus duplica la orden en LOGAWARE | Media | Alto | Idempotencia por `erpCodigo` (RN-XMS-03, RN-XMS-04); criterio CA-XMS-002 y CA-XMS-014 |
| RR-XMS-04 | Un mensaje tardío revierte datos nuevos (B-09) | Media | Alto | RN-XMS-05; diseño de la mecánica en Fase 2 |
| RR-XMS-05 | LOGAWARE crea maestros duplicados por un nombre mal escrito (B-17) | Media | Medio | Validación previa y homologación estricta (RN-XMS-06, RN-XMS-07); decisión del dueño de las homologaciones |
| RR-XMS-06 | Sin catálogo de errores no se distingue rechazo de negocio de falla técnica y se reintenta lo que no debe o se descarta lo que sí (B-08) | Alta | Medio | Pedir el catálogo; mientras tanto, tratar como rechazo de negocio solo lo que LOGAWARE responda con un motivo de regla, por validar |
| RR-XMS-07 | La cola de errores se llena y nadie la atiende: la alerta llega y no hay dueño ni procedimiento | Media | Alto | Definir en Fase 2 quién atiende y cómo se reprocesa; es decisión abierta del propietario |
| RR-XMS-08 | Una caída de LOGAWARE detiene a otros adaptadores de XMS o a SIL | Baja | Alto | Aislamiento por tercero y corte automático (RNF-XMS-05); por validar en Fase 2 |
| RR-XMS-09 | Las tensiones de §8.3 se resuelven en documentos distintos y se contradicen con PRD-SIL-002 | Media | Alto | Enmienda coordinada de ambos PRD, contrastada antes de propagar |
| RR-XMS-10 | Se construye sobre un Excel borrador con «Campo SIL» por identificar (B-04) | Alta | Medio | Dependencia explícita (§8.2); modelo de datos de SIL en Fase 2 |

## 10. Criterios de Aceptación del PRD

El PRD se considera aprobado cuando:

- [ ] El Aprobador de Negocio y el de Arquitectura están designados y validan el resumen ejecutivo.
- [ ] El propietario confirmó que el alcance es solo el adaptador de LOGAWARE por ORT-06, solo la ida y solo `EXPO`, y que los demás sistemas externos, ORT-07, ORT-03, los eventos de viaje y los webhooks son PRD posterior.
- [ ] LogAware entregó el Swagger de ORT-06 (B-02), confirmó «Datos adicionales» (B-01) y respondió las cuatro preguntas del token, o el propietario aceptó aprobar sin ello.
- [ ] Cada tensión de §8.3 tiene decisión del propietario y, si es técnica, un ADR aceptado en `unimar_arch`.
- [x] Está decidido quién mantiene las homologaciones (XMS las equivalencias; MDM los datos de lugar, que XMS proyecta; D-011).
- [ ] Cada supuesto de §8.1 tiene su gap registrado en [GAPS.md](../../GAPS.md).
- [ ] Cada requisito RF-XMS-001 a RF-XMS-015 traza a una regla de §7, a un criterio de §5.5 y a su historia asignada.
- [ ] Las reglas de §7 no se contradicen con las de PRD-SIL-002.
- [ ] Cada riesgo de §9 tiene mitigación con responsable.

## 11. Trazabilidad

### 11.1 Requisito → regla → decisión → historia

Cada requisito tiene su historia de usuario `US-XMS-NNN` (la misma numeración que `RF-XMS-NNN`), redactada en Borrador con talla propuesta; el orden de construcción está en el [backlog ágil](./backlog-agil-xms-001.es.md).

| Requisito | Regla | Decisión | Historia | Reglas del Excel |
| :--- | :--- | :--- | :--- | :--- |
| RF-XMS-001 | RN-XMS-01, 04 | D-087; ADR-0097; ADR-0249; ADR-0033 | [US-XMS-001](./historia-usuario-xms-001.es.md) | R-01 |
| RF-XMS-002 | RN-XMS-05 | Propuesta (B-09) | [US-XMS-002](./historia-usuario-xms-002.es.md) | B-09 |
| RF-XMS-003 | RN-XMS-06, 08 | D-087 (G-025 de `unimar-scm` amplía el ACL con validación previa) | [US-XMS-003](./historia-usuario-xms-003.es.md) | R-05, R-06, R-09, R-14, M-05 |
| RF-XMS-004 | RN-XMS-07 | D-087; dueño repartido entre XMS y MDM (TN-XMS-01, D-011) | [US-XMS-004](./historia-usuario-xms-004.es.md) | R-07, R-08, B-17 |
| RF-XMS-005 | RN-XMS-03, 16 | D-045; D-087 | [US-XMS-005](./historia-usuario-xms-005.es.md) | R-01, R-02, R-03, R-04, R-06, R-16 |
| RF-XMS-006 | RN-XMS-03, 10 | Propuesta (B-12) | [US-XMS-006](./historia-usuario-xms-006.es.md) | R-02, M-43, B-12 |
| RF-XMS-007 | RN-XMS-09 | Propuesta (F-001); cuatro preguntas a LogAware | [US-XMS-007](./historia-usuario-xms-007.es.md) | F-001 |
| RF-XMS-008 | RN-XMS-03, 04 | D-045 (tensión TN-XMS-02) | [US-XMS-008](./historia-usuario-xms-008.es.md) | R-01, B-09 |
| RF-XMS-009 | RN-XMS-12, 14 | D-087 | [US-XMS-009](./historia-usuario-xms-009.es.md) | R-15, B-15 |
| RF-XMS-010 | RN-XMS-10, 15 | D-019; D-014 | [US-XMS-010](./historia-usuario-xms-010.es.md) | R-02, R-14, B-07, B-08 |
| RF-XMS-011 | RN-XMS-11 | ADR-0036; ADR-0096 §2.8; umbrales propuesta | [US-XMS-011](./historia-usuario-xms-011.es.md) | F-001, B-08 |
| RF-XMS-012 | RN-XMS-11 | ADR-0096 §2.8; umbrales propuesta | [US-XMS-012](./historia-usuario-xms-012.es.md) | F-001 |
| RF-XMS-013 | RN-XMS-11, 15 | ADR-0036; D-019 (tensión TN-XMS-04) | [US-XMS-013](./historia-usuario-xms-013.es.md) | B-07, B-08 |
| RF-XMS-014 | RN-XMS-13 | D-087 | [US-XMS-014](./historia-usuario-xms-014.es.md) | R-15 |
| RF-XMS-015 | RN-XMS-14 | [ADR-0096](https://github.com/unimar-peru/unimar_arch/blob/main/reference/architecture/adrs/core/0096-contrato-trazabilidad-funcional-narrativa.es.md) `Aceptado`; ADR-0095 `Borrador` (propuesta) | [US-XMS-015](./historia-usuario-xms-015.es.md) | R-01, M-01, B-01 |

### 11.2 Hacia el resto de la cadena

| Artefacto | Relación con este PRD |
| :--- | :--- |
| [PRD-SIL-002](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/prd-sil-002.es.md) (en `unimar-scm`, rama sin fusionar) | PRD hermano: SIL emite la orden y registra el acuse o el rechazo; este PRD cubre el adaptador de XMS en medio. Sus requisitos RF-ORT-001 a RF-ORT-013 son el contrapunto |
| [ADR-SIL-001](https://github.com/unimar-peru/unimar-scm/blob/develop/reference/architecture/adrs/SIL-001-integracion-sil-tms-logaware.es.md) | `Borrador`; su D6 describe las responsabilidades del ACL de LOGAWARE y está en tensión con la correlación sin contenedor (TN-XMS-03) |
| [Guía de mensajería de la suite](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/guia-mensajeria-suite-001.es.md) | Topics, outbox y consumidor idempotente que el adaptador usa |
| [Fit-gap técnico de LOGAWARE](https://github.com/unimar-peru/unimar-scm/blob/develop/docs/02-diseno/fit-gap-tecnico-logaware.es.md) | Evidencia de LO-01 como credencial de sistema y de las capacidades de LOGAWARE |
| [Historias de usuario US-XMS-001 a US-XMS-015](./historia-usuario-xms-001.es.md) y [Backlog ágil](./backlog-agil-xms-001.es.md) | Una historia por requisito, en Borrador, y el orden de construcción en cuatro sprints propuestos, sin fechas |
| PRD posteriores de XMS | Retorno de LOGAWARE y adjuntos (ORT-03, eventos, ORT-07) y un PRD por cada otro sistema externo; por crear |
| `docs/02-diseno` (Fase 2) | Contratos de mensajes, equivalencias, versionado, errores, sesión, resiliencia y mecanismo de trazabilidad; por crear |

### 11.3 Fuente

**Anexo.** UNILOG_ORT06_Especificacion_Integracion v0.1, 12-nov-2026 (confidencial, no versionado). Hojas citadas: 1 (Léame), 2 (Resumen), 4 (Estructura de ORT-06, `F-xx`), 5 (Matriz de mapeo, `M-xx`), 6 (Reglas, `R-xx`) y 8 (Brechas, `B-xx`). Clasificación de las brechas en este PRD:

| Tipo | Brechas |
| :--- | :--- |
| Requisito de negocio de este PRD | B-09 (regla del mensaje obsoleto), B-07 y B-12 (como los trata el adaptador), decisión del `erpCodigo` (R-01) |
| Dependencia de diseño (Fase 2), solo citada | B-03, B-08, B-10, B-15, B-17, B-18 y la mecánica de B-09 |
| Bloqueo externo de LOGAWARE | B-01, B-02; las cuatro preguntas del token |
| De UNILOG (SIL) | B-04; B-05, B-06 y B-14 son de PRD-SIL-002 |
| Del retorno, fuera de alcance | B-11 |

## 12. Glosario

- **ORT-06:** API de LOGAWARE para dar de alta, actualizar o anular una orden de transporte; en «ORT-06», ORT es la orden de transporte y 06 el número de la interfaz en la especificación.
- **ORT / OPT:** orden de transporte (el pedido) y operación de transporte (el viaje); una ORT puede repartirse en varias OPT (Excel, hoja 1).
- **LO-01:** API de LOGAWARE que abre la sesión por credenciales y entrega el token; el token dura 20 minutos y no se renueva solo (F-001).
- **CLI-01:** API de LOGAWARE para consultar clientes y sus locales; el adaptador la usa para comprobar que el RUC exista antes de enviar (R-09).
- **erpCodigo:** referencia del sistema externo y clave de idempotencia de ORT-06: el N.° de solicitud, que no cambia entre reenvíos; su formato es _propuesta_. **No** es el identificador de transacción.
- **transactionId (identificador de transacción):** código que acompaña una acción (alta, modificación o anulación) por todos los sistemas, para reconstruir qué pasó. Es por acción, no por orden; LOGAWARE no lo recibe.
- **Acuse:** respuesta de ORT-06 que acepta la orden y devuelve el número de ORT; XMS lo publica hacia SIL.
- **Rechazo de negocio:** rechazo por una regla (dato faltante, maestro sin homologar, orden ya planificada); no se reintenta y vuelve a SIL con sus motivos.
- **Falla técnica:** caída o demora del sistema (corte, tiempo agotado, sesión que no se recupera); se reintenta con espera creciente.
- **Cola de errores:** lugar donde queda lo que no se pudo entregar tras reintentar, con una alerta para que soporte lo atienda; nada se descarta.
- **Circuit breaker (corte automático):** interruptor que pausa las llamadas a un sistema que está fallando, para no saturarlo ni gastar intentos, y las retoma cuando responde, como el fusible de una casa que corta antes de que se queme el cableado.
- **Idempotencia:** repetir una misma orden produce el mismo resultado que enviarla una vez; reenviar no duplica.
- **ACL (capa anticorrupción):** capa de XMS que traduce entre los sistemas de la suite y un tercero y es la única vía hacia él; así el lenguaje del tercero no contamina al resto (D-087).
- **Adaptador:** la pieza del ACL de XMS dedicada a un tercero; aquí, el de LOGAWARE por ORT-06 (`LGW-ORT-06`).
- **Código de adaptador:** identificador del adaptador con la forma `<SIS>-<FAM>-<NN>`: sistema (`LGW` = LOGAWARE), familia (`LGW-ORT`) y número del código de API del proveedor (`LGW-ORT-06`). No lleva dirección ni modo; son atributos. Ver el [catálogo de adaptadores](../02-diseno/catalogo-adaptadores-xms.es.md).
- **Homologar:** traducir un valor de SIL a su equivalente en LOGAWARE con una tabla; sin equivalencia no se envía, salvo la excepción de RN-XMS-07.
- **Planificada:** orden que LOGAWARE ya asignó a un viaje; desde ahí rechaza cambios y anulación por API (SP-XMS-04).
- **Mensaje obsoleto:** reenvío anterior en el tiempo (de versión menor) que llega después de uno más reciente.
- **EXPO:** tipo de operación de exportación (Embarque); **FCL:** contenedor completo, única carga cubierta por las plantillas del Excel.
- **XMS:** nombre único de lo que antes se llamaba «software Broker de UNIMAR» (D-087); en el Excel, «Broker».

## 13. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| --- | --- | --- | --- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-pm` | Versión inicial, la mitad de XMS de la integración de PRD-SIL-002: solo el adaptador de LOGAWARE por ORT-06 y solo `EXPO`; 15 requisitos funcionales, 25 criterios, 16 reglas, 8 requisitos no funcionales, 12 supuestos, 6 tensiones con lo ya decidido y 10 riesgos; política de sesión de 20 minutos con las cuatro preguntas a LogAware; historias de XMS por asignar |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | §11: sustituye «Por asignar» por los enlaces a US-XMS-001 a US-XMS-015 y ajusta el texto que decía que las historias no existían |
| 0.1.2 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Declara el código del adaptador `LGW-ORT-06` en metadatos y resumen, y añade «Código de adaptador» al glosario; sin cambios de requisitos, criterios ni reglas |
| 0.1.3 | 2026-11-17 | aarroyo, con el agente `unimar-architect` | TN-XMS-01 resuelta por el propietario (D-011): equivalencias de XMS, datos de lugar de MDM; se corrige lo que decía «por decidir». Sin cambios de requisitos, criterios ni reglas |
| 0.1.4 | 2026-12-23 | Redacción técnica, con el agente `unimar-tech-writer` | RN-XMS-07, CA-XMS-006, RF-XMS-004 y glosario: en `LGW-ORT-06`, categoría y tipo de carga viajan con el código y el nombre de SIL y su equivalencia es opcional (D-073) |
| 0.1.5 | 2026-12-28 | Redacción técnica, con el agente `unimar-tech-writer` | RNF-XMS-06 y SP-XMS-10: LOGAWARE admite 60 llamadas por hora y XMS lo cumple con un cupo (D-078) |

---

<p align="center">
  <img src="https://img.shields.io/badge/Licencia-MIT-0f3e67?style=flat-square" alt="Licencia MIT">
  <img src="https://img.shields.io/badge/Mantenedor-Architecture_Board-042139?style=flat-square" alt="Mantenedor">
</p>

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
