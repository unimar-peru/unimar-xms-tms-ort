# Historia de Usuario US-XMS-010 — Publicar el rechazo hacia SIL sin reintentarlo

<p align="right">
  <img src="https://img.shields.io/badge/UNIMAR%20S.A.-Operador_Log%C3%ADstico_Aduanero-0f3e67?style=for-the-badge&logoColor=white" alt="Unimar S.A.">
  <img src="https://img.shields.io/badge/Estado-Borrador-825500?style=flat-square" alt="Estado">
  <img src="https://img.shields.io/badge/Versi%C3%B3n-0.1.1-042139?style=flat-square" alt="Versión">
</p>

> **Artefacto:** Historia de Usuario
> **Identificador:** `US-XMS-010`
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

## Historia: `US-XMS-010` — Publicar el rechazo hacia SIL sin reintentarlo

**Identificador:** `US-XMS-010`
**PRD Origen:** [`PRD-XMS-001`](./prd-xms-001.es.md)
**Requisito:** RF-XMS-010
**Épica / Feature:** No aplica por ahora; el satélite aún no define épicas ni features para este PRD.
**Estado:** Borrador

### 1. Descripción Funcional

**Como** Planificador de SIL (SUPUESTO, SP-XMS-09)
**Quiero** que cuando LOGAWARE, o el propio adaptador antes de llamar, rechace la orden, SIL reciba el rechazo con sus errores y no se reintente
**Para** corregir el dato y reenviar sin esperar a nadie y sin que un reintento repita lo que no se va a arreglar.

### 2. Actores y Stakeholders

#### 2.1 Actor Principal

| Campo | Descripción |
|---|---|
| **Nombre** | Planificador de SIL (SUPUESTO, SP-XMS-09) |
| **Tipo** | Usuario Interno |
| **Descripción** | Confirma, corrige o anula solicitudes `EXPO` y necesita saber si la orden llegó a LOGAWARE o por qué no. |
| **Canal de interacción** | Pantallas de planificación de SIL (aviso, observación o estado de la solicitud) |

#### 2.2 Actores Secundarios

| Actor | Rol en esta historia | Necesidad |
|---|---|---|
| SIL (sistema) | Registra el rechazo y lo muestra | Ver los errores para corregir |
| LOGAWARE TMS (tercero) | Rechaza por una regla (dato faltante u orden ya planificada) | Que no se le repita lo rechazado |

#### 2.3 Diagrama de Interacción

```mermaid
sequenceDiagram
    actor P as Planificador de SIL
    participant SIL as SIL
    participant XMS as Adaptador de XMS
    participant LGW as LOGAWARE TMS
    XMS->>LGW: Llama a ORT-06
    LGW-->>XMS: Rechazo por una regla
    XMS-->>SIL: Publica el rechazo con los errores
    Note over XMS: No reintenta un rechazo de negocio
    SIL-->>P: Muestra el aviso para corregir
```

> SIL nunca llama a LOGAWARE directamente: el camino es SIL, Kafka con outbox, adaptador de XMS y ORT-06 (RN-XMS-01, [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales)).

**Historias hermanas en SIL** (repositorio `unimar-scm`, rama `feature/prd-sil-002-ort06`, **aún sin fusionar a `develop`**: el enlace puede dejar de resolver al fusionarse): [US-SIL-139](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-139.es.md), [US-SIL-140](https://github.com/unimar-peru/unimar-scm/blob/feature/prd-sil-002-ort06/docs/01-concepcion/historia-usuario-sil-140.es.md).

#### 2.4 Interacciones del Actor Principal

| # | Interacción | Momento del proceso | Resultado esperado |
|---|---|---|---|
| 1 | Lee los errores del rechazo | Cuando llega el rechazo | Sabe qué corregir |
| 2 | Corrige y reenvía | Tras corregir | Se genera una nueva operación sobre la misma orden |

### 3. Criterios de Aceptación (BDD/Gherkin)

**Escenario 1 — CA-XMS-017:**

- **Dado que** un rechazo de LOGAWARE por una regla (dato faltante u orden ya planificada)
- **Cuando** XMS lo recibe
- **Entonces** SIL recibe el rechazo con los errores y XMS no reintenta

### 4. Especificación Funcional y de Negocio

*Describe qué necesita ocurrir y por qué, sin decidir cómo se implementará.*

#### 4.1 Prioridad y Valor de Negocio

- **Prioridad:** Must (PRD-XMS-001 §5.4).
- **Valor de negocio esperado:** que ningún rechazo quede mudo y que no se reintente lo que no tiene arreglo técnico.

#### 4.2 Contexto y Alcance

- **Situación o necesidad:** Un rechazo de negocio y una falla técnica se parecen y no se tratan igual; el Excel no trae catálogo de errores (B-08, PRD-XMS-001 §3).
- **Incluye:** RF-XMS-010, solo para `EXPO` en contenedores FCL.
- **No incluye:** El catálogo de errores y la regla técnica que distingue rechazo de negocio de falla técnica, que van a `docs/02-diseno` (B-08); el estado «Rechazada por TMS» es de PRD-SIL-002.

#### 4.3 Requisitos Funcionales

| ID | Requisito funcional | Resultado observable |
|---|---|---|
| RF-XMS-010 | Publicar el rechazo hacia SIL | Si LOGAWARE rechaza, o XMS rechazó antes de llamar, SIL recibe el rechazo con los errores; el rechazo de negocio no se reintenta. |

#### 4.4 Reglas de Negocio

| ID | Regla de negocio | Respaldo |
|---|---|---|
| RN-XMS-10 | El rechazo de negocio no se reintenta: vuelve a SIL con sus motivos; solo se reintenta una falla técnica. Distinguirlas depende del catálogo de errores (B-08, por validar) | Excel R-02, R-14, B-07, B-08; PRD-SIL-002 RN-ORT-05 |
| RN-XMS-15 | Sin tareas de negocio: el adaptador informa a SIL el resultado de cada orden y no crea tareas ni bandejas para el Coordinador; la cola de errores y su alerta son operación técnica | D-019 (ver TN-XMS-04) |

#### 4.5 Flujos Alternativos y de Excepción

| Flujo | Condición | Comportamiento esperado |
|---|---|---|
| Rechazo antes de llamar | El adaptador rechaza por validación u homologación | El rechazo vuelve a SIL igual que uno de LOGAWARE (US-XMS-003, US-XMS-004) |
| Sin catálogo de errores | No se distingue rechazo de falla técnica | Por validar (RR-XMS-06): se trata como rechazo solo lo que LOGAWARE responda con un motivo de regla |

#### 4.6 Supuestos y Dependencias de Negocio

- **Supuestos:** El catálogo de errores permitirá distinguir rechazo de falla técnica (SP-XMS-12).
- **Dependencias:** Catálogo de errores de LogAware (B-08); PRD-SIL-002 (estado «Rechazada por TMS», propuesta).

#### 4.7 Talla Relativa

- **Talla propuesta por el equipo:** S (propuesta de la analista, por confirmar con el equipo)
- **Observación o incertidumbre que puede cambiar la talla:** Sin catálogo de errores, la clasificación sigue siendo propuesta.

#### 4.8 Dominio y Contexto (Bounded Context)

| Campo | Valor | Fundamento |
| :--- | :--- | :--- |
| **Bounded Context** | Adaptador de LOGAWARE en XMS: respuesta hacia SIL | [D-087](https://github.com/unimar-peru/unimar-scm/blob/develop/DECISIONS.md#decisiones-locales) |
| **Módulo / Aggregate** | Por definir en la Fase 2: rechazo de la orden | PRD-XMS-001 §8.2 |

#### 4.9 Restricciones Técnicas

- Sin tareas de negocio: el rechazo vuelve como aviso u observación (RN-XMS-15, D-019).
- Clasificación de errores: dependencia hacia `docs/02-diseno` (B-08).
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
| 0.1.0 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Versión inicial desde PRD-XMS-001 §5.4 y §5.5 (RF-XMS-010, CA-XMS-017) |
| 0.1.1 | 2026-11-17 | aarroyo, con el agente `unimar-analyst` | Cabecera: declara el código del adaptador `LGW-ORT-06`, según el catálogo de adaptadores (sin cambios de requisitos, criterios ni reglas) |

---

<p align="center">
  <strong>© Unimar S.A.</strong> · RUC 20100412447 · Operador Logístico Aduanero desde 1978
</p>
