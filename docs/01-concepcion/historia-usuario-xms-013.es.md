# Historia de Usuario US-XMS-013 — Dejar lo no entregado en una cola de errores con alerta

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-013`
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

## Historia: `US-XMS-013` — Dejar lo no entregado en una cola de errores con alerta

**Identificador:** `US-XMS-013`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-013
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Soporte y operaciones de TI (SUPUESTO, SP-XMS-09)
**Quiero** que el mensaje cuyos reintentos se agotaron quede en una cola de errores con su identificador y que yo reciba una alerta
**Para** que ninguna orden se pierda en silencio y pueda atenderla.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Soporte y operaciones de TI (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Averigua qué pasó con una orden y atiende lo que quedó sin entregar. |
| **Canal de interacción** | Herramientas de operación técnica de XMS; el detalle es de la Fase 2 |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| Equipo de XMS (SUPUESTO) | Dueño del adaptador | Saber qué quedó sin entregar |
| Planificador de SIL (SUPUESTO) | Espera el resultado de su orden | Saber que su orden no se perdió |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor T as Soporte y operaciones de TI
    participant XMS as Adaptador de XMS
    participant COLA as Cola de errores
    XMS->>XMS: Agota los reintentos
    XMS->>COLA: Deja el mensaje con su identificador
    XMS-->>T: Alerta
    T->>COLA: Atiende el mensaje
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Recibe la alerta | Cuando se agotan los reintentos | Sabe qué mensaje quedó sin entregar |
| 2 | Atiende la cola de errores | Después de la alerta | Localiza el mensaje por su identificador |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-020:**

- **Dado que** un mensaje cuyos reintentos se agotaron
- **Cuando** XMS lo procesa
- **Entonces** queda en la cola de errores con su identificador y soporte recibe una alerta; no se descarta

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que toda falla quede visible (objetivo O6).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** Sin cola ni alerta una caída de LOGAWARE pierde órdenes en silencio (RNF-XMS-02, RR-XMS-07).
- **Incluye:** RF-XMS-013, solo para LOGAWARE por ORT-06.
- **No incluye:** Quién atiende la cola y el procedimiento de reproceso, decisiones abiertas para la Fase 2 (RR-XMS-07), y el mecanismo de alerta.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-013 | Dejar lo no entregado en una cola de errores con alerta | Agotados los reintentos, el mensaje queda en la cola de errores, conserva su identificador y avisa a soporte; no se descarta. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-11 | La falla técnica se reintenta con espera creciente, se protege con un corte automático y, si no se resuelve, termina en una cola de errores con alerta; ningún mensaje se descarta. Los umbrales son propuesta de Fase 2 | Excel F-001, B-08; ADR-0096 §2.8; ADR-0036 |
| RN-XMS-15 | Sin tareas de negocio: el adaptador informa a SIL el resultado de cada orden y no crea tareas ni bandejas para el Coordinador; la cola de errores y su alerta son operación técnica | D-019 (ver TN-XMS-04) |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Cola sin atender | Nadie atiende la alerta | Riesgo abierto (RR-XMS-07): dueño y procedimiento por definir en Fase 2 |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** La cola de errores es operación técnica y no una tarea de negocio (TN-XMS-04, por confirmar).
- **Dependencias:** Dueño y procedimiento de reproceso (propietario); US-XMS-011.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** La talla puede cambiar si la gestión y el reproceso resultan parte de la historia.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: resiliencia | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: cola de errores | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Ningún mensaje se descarta (RNF-XMS-02).
- La cola y su alerta son operación técnica, no tarea del Coordinador (RN-XMS-15, D-019).
- Gestión y reproceso: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-013, CA-XMS-020) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
