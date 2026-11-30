# Historia de Usuario US-XMS-011 — Reintentar las fallas técnicas con espera creciente

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-011`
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

## Historia: `US-XMS-011` — Reintentar las fallas técnicas con espera creciente

**Identificador:** `US-XMS-011`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-011
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que un corte o una demora de LOGAWARE se reintente con espera creciente y que, si se resuelve, el flujo siga normal
**Para** que una caída pasajera de LOGAWARE no pierda la orden ni moleste al planificador.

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
| LOGAWARE TMS (tercero) | Cae o se demora de forma pasajera | No ser saturado con reintentos inmediatos |
| Planificador de SIL (SUPUESTO) | No nota la caída pasajera | Recibir el resultado cuando LOGAWARE responda |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    XMS->>LGW: Llama a ORT-06
    LGW--xXMS: Corte o tiempo agotado
    XMS->>XMS: Espera creciente
    XMS->>LGW: Reintenta con el mismo erpCodigo
    LGW-->>XMS: Responde y el flujo sigue normal
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica el reintento | Cuando LOGAWARE no responde | XMS reintenta con espera creciente |
| 2 | Verifica la recuperación | Cuando LOGAWARE vuelve | El flujo sigue normal |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-018:**

- **Dado que** una falla técnica de LOGAWARE (corte o tiempo agotado)
- **Cuando** XMS la detecta
- **Entonces** reintenta con espera creciente y, si LOGAWARE responde, el flujo sigue normal

**Escenario 2 — CA-XMS-013:**

- **Dado que** un error de autenticación al llamar
- **Cuando** XMS lo recibe
- **Entonces** se autentica de nuevo una sola vez y repite la llamada con el mismo `erpCodigo`; si el error persiste, se trata como falla técnica

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que una falla técnica pasajera no se propague (RNF-XMS-03).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** Reintentar un rechazo de negocio no lo arregla y no reintentar una caída pierde la orden (PRD-XMS-001 §3, B-08).
- **Incluye:** RF-XMS-011, solo para LOGAWARE por ORT-06.
- **No incluye:** Los umbrales (intentos, esperas), que son propuesta de la Fase 2.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-011 | Reintentar las fallas técnicas con espera creciente | Un corte o una demora de LOGAWARE se reintenta con espera creciente y, si se resuelve, el flujo sigue normal. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-11 | La falla técnica se reintenta con espera creciente, se protege con un corte automático y, si no se resuelve, termina en una cola de errores con alerta; ningún mensaje se descarta. Los umbrales son propuesta de Fase 2 | Excel F-001, B-08; ADR-0096 §2.8; ADR-0036 |
| RN-XMS-10 | El rechazo de negocio no se reintenta: vuelve a SIL con sus motivos; solo se reintenta una falla técnica. Distinguirlas depende del catálogo de errores (B-08, por validar) | Excel R-02, R-14, B-07, B-08; PRD-SIL-002 RN-ORT-05 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Reintentos agotados | LOGAWARE no responde tras los intentos | El mensaje pasa a la cola de errores (US-XMS-013) |
| Falla sostenida | LOGAWARE sigue fallando | Se pausan las llamadas (US-XMS-012) |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Los umbrales de reintento no tienen fuente y son propuesta (PRD-XMS-001 §1).
- **Dependencias:** Catálogo de errores (B-08); umbrales en la Fase 2.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Sin catálogo de errores no se distingue lo reintentable.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: resiliencia | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: política de reintentos | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Solo se reintenta una falla técnica (RN-XMS-10).
- Umbrales de reintento y espera: dependencia hacia `docs/02-diseno` (ADR-0036, ADR-0096 §2.8).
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-011, CA-XMS-018, CA-XMS-013) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
