# Historia de Usuario US-XMS-008 — Llamar a ORT-06 sin duplicar la orden

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-008`
> **PRD Origen:** `PRD-XMS-001`
> **Adaptador:** `LGW-ORT-06`
> **Fase:** 1 — Concepción y Descubrimiento
> **Alcance:** local
> **Estado:** Borrador
> **Plantilla canónica:** `plantilla-historia-usuario` (Hub de Plantillas del estándar, S-01)

---

## Tabla de navegación

| Sección | Qué contiene |
|---|---|
| [1. Descripción Funcional](#1-descripción-funcional) | La historia en lenguaje de negocio |
| [2. Actores y Stakeholders](#2-actores-y-stakeholders) | Actor principal, secundarios y diagrama de interacción |
| [3. Criterios de Aceptación (BDD/Gherkin)](#3-criterios-de-aceptación-bddgherkin) | Lo verificable |
| [4. Especificación Funcional y de Negocio](#4-especificación-funcional-y-de-negocio) | Prioridad, alcance, requisitos, reglas y requisitos técnicos aislados |
| [5. Definición de Preparación (DoR)](#5-definición-de-preparación-dor) | Condiciones para iniciar Sprint Planning |
| [6. Historial de Cambios](#6-historial-de-cambios) | Versión, fecha, autor |

## Historia: `US-XMS-008` — Llamar a ORT-06 sin duplicar la orden

**Identificador:** `US-XMS-008`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-008
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que un mismo mensaje procesado más de una vez, o repetido por un reintento, no cree una segunda orden en LOGAWARE
**Para** que LOGAWARE tenga una sola orden por solicitud pese a las reentregas y los reintentos.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Equipo de XMS (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Opera el adaptador de LOGAWARE y es dueño de su traducción, sesión, resiliencia, correlación y rastro. |
| **Canal de interacción** | Operación técnica del adaptador; no tiene pantalla de negocio |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| SIL (sistema) | Publica una orden por solicitud | Una sola orden por solicitud |
| LOGAWARE TMS (tercero) | Sobrescribe si recibe la misma clave | Recibir la clave estable del enlace |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant KFK as Kafka (bus)
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    KFK->>XMS: Entrega el mensaje
    XMS->>LGW: Llama a ORT-06 con erpCodigo
    Note over XMS,LGW: Reintento o reentrega: el mismo erpCodigo
    XMS->>LGW: Repite la llamada con el mismo erpCodigo
    LGW-->>XMS: Sigue una sola orden
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-133](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-133.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica LOGAWARE tras un reintento | Cuando un mensaje se repite | Existe una sola orden con ese `erpCodigo` |
| 2 | Verifica el enlace | En cada llamada | El enlace es el `erpCodigo` y el número de ORT, no el identificador de transacción |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-014:**

- **Dado que** un reintento del mismo mensaje
- **Cuando** XMS llama de nuevo
- **Entonces** LOGAWARE no tiene una segunda orden con el mismo `erpCodigo`

**Escenario 2 — CA-XMS-025:**

- **Dado que** una llamada a LOGAWARE
- **Cuando** XMS la envía
- **Entonces** el enlace con su orden es el `erpCodigo` y el número de ORT, no el identificador de transacción

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que ninguna reentrega ni reintento duplique la orden (RR-XMS-03).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** El bus entrega al menos una vez y LOGAWARE sobrescribe con la misma clave; el adaptador debe ser idempotente (RNF-XMS-02).
- **Incluye:** RF-XMS-008, solo para `EXPO` en contenedores FCL.
- **No incluye:** La mecánica de idempotencia (almacén de mensajes procesados, ventanas), que va a `docs/02-diseno`.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-008 | Llamar a ORT-06 sin duplicar | Un mismo mensaje procesado más de una vez o repetido por un reintento no crea una segunda orden. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-03 | El `erpCodigo` es la clave estable de la orden y no es el identificador de transacción: reenviar la misma clave actualiza, una clave nueva crea otra | Excel R-01, M-01; PRD-SIL-002 RN-ORT-04 y RN-ORT-15 |
| RN-XMS-04 | Idempotencia: procesar el mismo mensaje más de una vez produce el mismo resultado que procesarlo una vez; un mensaje de la misma versión ya procesada no vuelve a llamar a LOGAWARE (propuesta) | ADR-0033; guía de mensajería de la suite |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Respuesta perdida tras crear la orden | XMS no recibe la respuesta pero LOGAWARE ya creó | El reintento usa la misma clave y actualiza; por validar con LogAware |
| Tensión con D-045 | La clave de correlación de SIL es el ID de operación | Fijar el formato del `erpCodigo` (TN-XMS-02, decisión del propietario) |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Formato del `erpCodigo` por validar (SP-XMS-02).
- **Dependencias:** Swagger de ORT-06 (B-02); formato del `erpCodigo` (TN-XMS-02); mecánica de idempotencia en la Fase 2.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** La mecánica de idempotencia depende de la Fase 2.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: llamada idempotente | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: orden enviada por `erpCodigo` | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Idempotencia por `erpCodigo` (RN-XMS-03, RN-XMS-04).
- Mecanismo de deduplicación: dependencia hacia `docs/02-diseno`.
- **Volumen, disponibilidad y tiempo de respuesta:** no medido; la fuente no los declara.
- **Diseño:** campos del mensaje, contratos y umbrales van a `docs/02-diseno`.

### 5. Definición de Preparación (DoR)

Antes de llevar la historia a Sprint Planning, confirma:

- [x] El título, identificador, actor, necesidad y valor de negocio son claros.
- [ ] La prioridad está acordada y el alcance incluye explícitamente lo que queda fuera.
- [x] Los requisitos funcionales y las reglas de negocio son comprensibles; las reglas inexistentes declaran **No aplica**.
- [x] Cada criterio de aceptación describe un resultado observable y verificable.
- [x] Los flujos alternativos y de excepción están descritos o declaran **No aplica**.
- [x] Los supuestos y las dependencias de negocio están identificados o declaran **No aplica**.
- [x] El equipo puede proponer una talla relativa y señalar incertidumbres relevantes.
- [ ] No quedan preguntas de negocio que impidan estimar o aceptar la historia (PRD-XMS-001 sigue en Borrador, con decisiones abiertas en §8.2 y §8.3).

### 6. Historial de Cambios

| Versión | Fecha | Autor | Cambios |
| :--- | :--- | :--- | :--- |
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-008, CA-XMS-014, CA-XMS-025) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
