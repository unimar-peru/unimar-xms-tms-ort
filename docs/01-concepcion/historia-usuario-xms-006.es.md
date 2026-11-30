# Historia de Usuario US-XMS-006 — Traducir la anulación a ORT-06

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-006`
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

## Historia: `US-XMS-006` — Traducir la anulación a ORT-06

**Identificador:** `US-XMS-006`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-006
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que la anulación de una solicitud llegue a LOGAWARE como anulación «C» de la misma orden, con su motivo donde LogAware lo confirme
**Para** que una solicitud anulada en SIL no siga viva en LOGAWARE.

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
| SIL (sistema) | Emite la anulación con su motivo | Que la orden quede anulada |
| LOGAWARE TMS (tercero) | Acepta o rechaza la anulación | Recibir la anulación de la misma orden |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    SIL->>XMS: Solicitud anulada, con motivo
    XMS->>LGW: Anulación «C» de la misma orden (mismo erpCodigo)
    LGW-->>XMS: Acepta o rechaza según el estado de la orden
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-136](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-136.es.md), [US-SIL-140](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-140.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Anula la solicitud en SIL | Cuando el cliente cancela | La orden de LOGAWARE queda anulada |
| 2 | Verifica el motivo | Tras la anulación | El motivo no se pierde |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-010:**

- **Dado que** una solicitud anulada en SIL
- **Cuando** XMS la traduce y la envía
- **Entonces** LOGAWARE recibe la anulación «C» de la misma orden y el motivo no se pierde

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que una anulación llegue a la misma orden y no deje órdenes vivas por error.

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** La anulación viaja a ORT-06 como «C» (R-02, M-43, B-12); LogAware rechaza la anulación de una orden planificada (PRD-XMS-001 §3).
- **Incluye:** RF-XMS-006, solo para `EXPO` en contenedores FCL.
- **No incluye:** El campo del motivo (B-12) y el manejo del rechazo por orden ya planificada (US-XMS-010), que van a `docs/02-diseno`.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-006 | Traducir la anulación | La anulación llega como anulación «C» de la misma orden, con su motivo donde LogAware lo confirme. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-03 | El `erpCodigo` es la clave estable de la orden y no es el identificador de transacción: reenviar la misma clave actualiza, una clave nueva crea otra | Excel R-01, M-01; PRD-SIL-002 RN-ORT-04 y RN-ORT-15 |
| RN-XMS-10 | El rechazo de negocio no se reintenta: vuelve a SIL con sus motivos; solo se reintenta una falla técnica. Distinguirlas depende del catálogo de errores (B-08, por validar) | Excel R-02, R-14, B-07, B-08; PRD-SIL-002 RN-ORT-05 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Orden ya planificada | LOGAWARE rechaza la anulación por API | Rechazo de negocio, no se reintenta y vuelve a SIL (US-XMS-010) |
| Motivo sin campo confirmado | LogAware no confirma dónde va el motivo (B-12) | Por validar con LogAware; el motivo no se pierde en SIL |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Planificar la orden es el límite de la anulación, no respaldado por el Swagger (SP-XMS-04).
- **Dependencias:** Swagger de ORT-06 y campo del motivo (B-02, B-12).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** S (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** El campo del motivo de anulación sigue sin confirmar con LogAware (B-12).

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: traducción | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: anulación de la orden | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- La anulación viaja con la misma clave que el alta (RN-XMS-03).
- Campo del motivo: dependencia hacia `docs/02-diseno` (B-12).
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-006, CA-XMS-010) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
