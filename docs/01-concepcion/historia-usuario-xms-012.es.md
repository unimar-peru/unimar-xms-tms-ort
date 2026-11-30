# Historia de Usuario US-XMS-012 — Pausar las llamadas con un corte automático (circuit breaker)

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-012`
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

## Historia: `US-XMS-012` — Pausar las llamadas con un corte automático (circuit breaker)

**Identificador:** `US-XMS-012`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-012
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Equipo de XMS (SUPUESTO, SP-XMS-09)
**Quiero** que si LOGAWARE falla de forma sostenida el adaptador pause las llamadas sin perder mensajes y las retome cuando responda
**Para** proteger a LOGAWARE y al adaptador sin afectar a los demás adaptadores de la suite.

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
| LOGAWARE TMS (tercero) | Está caído de forma sostenida | No recibir llamadas inútiles |
| Otros adaptadores de XMS (sistemas) | Siguen funcionando | No ser afectados por la pausa |

#### 2.3 Diagrama de Interacción

```mermaid
stateDiagram-v2
    [*] --> Cerrado
    Cerrado --> Abierto: Falla sostenida de LOGAWARE
    Abierto --> Prueba: LOGAWARE puede haber vuelto
    Prueba --> Cerrado: Responde bien
    Prueba --> Abierto: Sigue fallando
    note right of Abierto: Los mensajes esperan sin perderse
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Verifica la pausa | Cuando la falla es sostenida | Las llamadas se pausan y los mensajes esperan |
| 2 | Verifica la reanudación | Cuando LOGAWARE responde | Las llamadas se retoman |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-019:**

- **Dado que** una falla sostenida de LOGAWARE
- **Cuando** XMS la detecta
- **Entonces** pausa las llamadas, los mensajes esperan sin perderse y las llamadas se retoman cuando LOGAWARE responde

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Should (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que una caída de LOGAWARE no se propague (objetivo O7).

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** Reintentar sin freno satura a un sistema caído y gasta el límite de llamadas (RNF-XMS-05, RNF-XMS-06).
- **Incluye:** RF-XMS-012, solo para LOGAWARE por ORT-06.
- **No incluye:** Los umbrales y tiempos de la pausa, que son propuesta de la Fase 2, y el aislamiento entre adaptadores, por validar en Fase 2.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-012 | Pausar las llamadas con un corte automático | Ante una falla sostenida, XMS pausa las llamadas sin perder mensajes y las retoma cuando LOGAWARE responde; no afecta a otros adaptadores. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-11 | La falla técnica se reintenta con espera creciente, se protege con un corte automático y, si no se resuelve, termina en una cola de errores con alerta; ningún mensaje se descarta. Los umbrales son propuesta de Fase 2 | Excel F-001, B-08; ADR-0096 §2.8; ADR-0036 |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| La falla no cesa | LOGAWARE sigue caído tras la pausa | Los mensajes esperan o pasan a la cola de errores (US-XMS-013) |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** Los umbrales de la pausa son propuesta; el aislamiento entre adaptadores se valida en Fase 2 (RNF-XMS-05).
- **Dependencias:** US-XMS-011 (reintentos); umbrales en la Fase 2.

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** M (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Es Should por depender de umbrales por validar.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: resiliencia | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: estado del corte automático | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- El corte es por tercero y no afecta a otros adaptadores (RNF-XMS-05, por validar).
- Umbrales de la pausa: dependencia hacia `docs/02-diseno`.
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-012, CA-XMS-019) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
